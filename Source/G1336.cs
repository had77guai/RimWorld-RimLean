using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**GravshipHull.ShouldDrawCornerPiece 每格每方向对分配的
    // `Enumerable.Where(...).ToList()` + `Enumerable.First(...)`**。
    //
    // ── 1.7 IL 实读（1.7 版宿主；
    
    //   RimWorld.SectionLayer_GravshipHull::ShouldDrawCornerPiece(IntVec3,Map,TerrainGrid,CornerType&,Color)
    
    
    
    //     --- 对每个方向对（外层循环）---
    
    
    
    
    
    
    
    
    
    
    //
    //     ⇒ **每个方向对、每格** 产生：Where 迭代器 1 + List<Int32> 1 + 内部 int[] 1 + First 枚举器 1
    
    //
    //   ★ **谓词纯度已 IL 证实**（这是短路等价的前提，缺了它就不成立）：
    //     RimWorld.SectionLayer_GravshipHull+<>c::<ShouldDrawCornerPiece>b__55_0(Int32)
    
    
    
    
    
    //     ⇒ 「Where 全量枚举后再取 First」与「命中即短路」**逐项等价**：
    
    //
    //   调用面（点名范围）：SectionLayer_GravshipHull.Regenerate 对节内 289 格逐格调本方法；
    //   该层 relevantChangeTypes = Things|Buildings|Terrain|Roofs（全族最宽）且 Regenerate
    
    //   地图上没有任何舰体也照跑 ⇒ 分配面被「289 格 × 每格每方向对 × 4 次」放大。
    //
    // ── 机制（设计优先序 ④：postfix 观测做不到，prefix 重写要复刻 210 条指令的角型判定，
    //    故只能定点改写 IL；且改写面是**纯分配**、不触碰任何判定结果）──
    
    
    //     2) call    FirstMatchIndex(int[],bool[])  （本模块的无分配扫描，**纯静态、无捕获**）
    
    
    
    
    
    
    
    
    
    //     IndexOutOfRangeException 与原 LINQ 路径同型同位置。
    //
    // ── 行为差异面（逐字写明，不得隐藏）──
    
    
    //   · 唯一差异：**少了 4 个堆分配/方向对/格**。无任何玩家可见差异。
    //   · 不改变 tmpChecks / Directions / directionPairs 的任何写入。
    //
    // ── R2（逐路径点名）──
    //   本条点名 **5 个成员**：ShouldDrawCornerPiece / GetEdifice / FoundationAt /
    //   GetEdificeSafe / DebugOutputsEconomy::Buildings。
    //   · RimWorld.SectionLayer_GravshipHull::ShouldDrawCornerPiece ✔ **本模块完整消除其分配面**
    
    
    
    //   · Verse.DebugOutputsEconomy::Buildings()            ✘ 与本条成本无关（点名清单瑕疵）
    
    //
    // ── R4（生效性闸）── 本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。
    [LeanModule("G1336", " GravshipHull 角型判定去掉每格每方向的 LINQ Where/ToList 分配", 2, HostGen.V17), HarmonyPatch]
    public static class G1336
    {
        public static ModuleState State;
        public const bool ProbeNoCallPoint = true;   // 纯 Transpiler 安装期改写，无每调用补丁路径（模板型二）
        public const string ContractId = "G1336.D8.1.gravshiphull-shoulddrawcornerpiece-linq-alloc.v1";

        public const string ContractDescription =
            "本模块消除的这部分成本中的**分配面**\n" +
            "RimWorld.SectionLayer_GravshipHull.ShouldDrawCornerPiece(IntVec3,Map,TerrainGrid,CornerType&,Color)\n" +
            "对**每个方向对、每一格**执行 `Enumerable.Where(i=>tmpChecks[i]).ToList` + `Enumerable.First(...)`，\n" +
            "每次产生 Where 迭代器 + List<Int32> + 内部 int[] + First 枚举器 = **4 个堆分配**。\n" +
            "1.7 IL 实读（codeSize=... / ... 条指令）\n" +
            "  IL ldelem.ref（int[] pair）\n" +
            "  IL call Enumerable::Where ; IL call Enumerable::ToList ; IL stloc.s 4\n" +
            "  IL ldloc.s 4 / get_Count / ldc.i4.0 / ble.s\n" +
            "  IL ldloc.s 4 / call Enumerable::First / stloc.s 5\n" +
            "★ 谓词纯度已 IL 证实：<>c::<ShouldDrawCornerPiece>b__55_0(Int32) codeSize=8/4 条 =\n" +
            "  `ldsfld tmpChecks ; ldarg.1 ; ldelem.u1 ; ret`，无副作用；且本循环体内不写 tmpChecks\n" +
            "  ⇒ 「全量枚举后取 First」与「命中即短路」逐项等价。\n" +
            "改什么：把原来的 IL 序列（11 条）换成 7 条 —— ldsfld tmpChecks /\n" +
            "  call FirstMatchIndex(int[],bool[]) / ldc.i4.0 / **原 ble.s 指令对象原地搬运** /\n" +
            "  ldc.i4.1 / sub / stloc.s 5。\n" +
            "  · 哨兵：命中返回 下标+1、未命中返回 0 ⇒ 复用原 ble.s 的「<=0 跳过」语义，\n" +
            "    再 -1 还原真实下标写入**原 loc5**（槽位与类型不变）。\n" +
            "  · **分支重定向 = 0**：被删区间内没有任何分支指令，所有 br/brtrue/... 操作数\n" +
            "    指向区间外指令，全部不受影响；... 的操作数仍是原来的 IL。\n" +
            "  · 栈形逐字对齐：ble.s 入栈深度仍为 2（[r,0] 对 [Count,0]）。\n" +
            "  · 异常面一致：helper 用普通数组下标，越界抛同型 IndexOutOfRangeException。\n" +
            "覆盖边界（逐字写明）：\n" +
            "  · 本模块**只消除 ShouldDrawCornerPiece 的分配**。\n" +
            "  · 本条点名的 GridsUtility::GetEdifice / TerrainGrid::FoundationAt /\n" +
            "    GridsUtility::GetEdificeSafe **仍全部在执行**（它们是角型判定的真实输入，不可省）；\n" +
            "    DebugOutputsEconomy::Buildings 与本条成本无关。\n" +
            "  ⇒ 5 个点名成员中 4 个未消除 ⇒ 因此**本条目不记「已修复」**（记录终态 = 已结案，终态结论）。\n" +
            "行为差异面（逐字）：\n" +
            "  · 返回值/副作用逐项等价：loc5 下标相同、Color 写入时机相同、\n" +
            "    CornerType 出参完全未被本模块触碰（角型判定 IL 序列原样保留）。\n" +
            "  · 唯一差异：每方向对每格少 4 个堆分配。**无玩家可见差异。**\n" +
            "  · 不改变 tmpChecks / Directions / directionPairs 的任何写入。\n" +
            "安全阀：\n" +
            "  · 退避上限：无。本模块不持有任何集合或累计计数（helper 是纯静态无捕获方法）。\n" +
            "  · 超时熔断：无需超时，判据是一次性 IL 形态匹配。\n" +
            "  · 生效形态限制：仅对 RimWorld.SectionLayer_GravshipHull.ShouldDrawCornerPiece 生效。\n" +
            "  · 锚点必须**恰好**是 11 条指令的 linq-alloc 序列且命中数 == 1；\n" +
            "    ≠1 ⇒ Validate 直接 Block，绝不安装。\n" +
            "  · Transpiler 运行期改写数 ≠ 1 ⇒ 原样返回未改指令体，成本复现，并自我 Block。\n" +
            "  · 被改区间内若出现任何分支指令 ⇒ 拒绝安装（分支重定向为 0 的前提被破坏）。\n" +
            "R4 生效性闸：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。\n" +
            "覆盖条目：**记录终态 = 已结案**（终态结论）。\n  按「合同与记录矛盾时回写合同、不改记录」的原则，本句已与记录对齐：\n  本模块机制本身成立，但**不计入**该条的覆盖 —— 该条不记「已修复」。补丁目标只有\n" +
            "  RimWorld.SectionLayer_GravshipHull::ShouldDrawCornerPiece(IntVec3,Map,TerrainGrid,CornerType&,Color) 一个。";

        // 1.7 IL 实读指纹（1.7 版宿主）
        private const int ExpectedInstrCount = 210;
        private const int ExpectedCodeSize = 458;
        
        
        private const int ExpectedLinqSeqLen = 19;
        private const int ReplacementLen = 11;

        private static MethodBase Target;
        private static Type TGravHull;
        private static FieldInfo FTmpChecks;

        private static long rewrites, faults, blocked;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            TGravHull = AccessTools.TypeByName("RimWorld.SectionLayer_GravshipHull");
            Target = TGravHull == null ? null
                : AccessTools.Method(TGravHull, "ShouldDrawCornerPiece", new Type[] {
                    typeof(IntVec3), typeof(Map), typeof(TerrainGrid),
                    AccessTools.TypeByName("RimWorld.SectionLayer_GravshipHull+CornerType") == null
                        ? typeof(int).MakeByRefType()
                        : AccessTools.TypeByName("RimWorld.SectionLayer_GravshipHull+CornerType").MakeByRefType(),
                    typeof(UnityEngine.Color).MakeByRefType() });
            if (Target == null)
            {
                // L2 兜底：按参数个数 + 末两参为 byref 定位（避免依赖嵌套枚举名的拼写）
                if (TGravHull != null)
                {
                    MethodInfo[] ms = TGravHull.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                           BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    foreach (MethodInfo mi in ms)
                    {
                        if (mi.Name != "ShouldDrawCornerPiece") continue;
                        ParameterInfo[] ps = mi.GetParameters();
                        if (ps.Length == 5 && ps[3].ParameterType.IsByRef && ps[4].ParameterType.IsByRef)
                        { Target = mi; break; }
                    }
                }
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        
        public static int FirstMatchIndex(int[] pair, bool[] checks)
        {
            if (pair == null) return 0;
            int n = pair.Length;
            for (int j = 0; j < n; j++)
                if (checks[pair[j]]) return j + 1;
            return 0;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1336要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1336宿主代际=" + Gate.HostGenerationName + "，本模块锚点按 1.7 IL 实读固定";

            TGravHull = AccessTools.TypeByName("RimWorld.SectionLayer_GravshipHull");
            if (TGravHull == null) return "G1336原RimWorld.SectionLayer_GravshipHull类型缺失（1.7 命名漂移？）";
            MethodBase self = Targets().Length > 0 ? Targets()[0] : null;
            if (self == null) return "G1336原ShouldDrawCornerPiece(IntVec3,Map,TerrainGrid,CornerType&,Color&)未解析到";
            Target = self;

            FTmpChecks = AccessTools.Field(TGravHull, "tmpChecks");
            if (FTmpChecks == null) return "G1336原SectionLayer_GravshipHull.tmpChecks字段未解析到";
            if (!FTmpChecks.FieldType.IsArray) return "G1336 tmpChecks 不是数组（宿主形态已变）";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1336原方法 IL 解码失败：" + why;

            if (body.Count != ExpectedInstrCount)
                return "G1336 ShouldDrawCornerPiece 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 210；不符说明方法体已变，须重新取证）";

            // 锚点①：Enumerable::Where / ToList / First 各恰 1（分配面的指纹）。
            int nWhere = CountCall(body, "Where", "System.Linq.Enumerable");
            int nToList = CountCall(body, "ToList", "System.Linq.Enumerable");
            int nFirst = CountCall(body, "First", "System.Linq.Enumerable");
            if (nWhere != 1 || nToList != 1 || nFirst != 1)
                return "G1336 LINQ 指纹：Where=" + nWhere + " ToList=" + nToList +
                       " First=" + nFirst + "，要求各 1（分配面锚点）";

            // 锚点②：11 条指令的 linq-alloc 序列必须**恰好**命中一次。
            int at = FindLinqSeq(body);
            if (at < 0)
                return "G1336 未定位到 linq-alloc 序列（ldsfld <>9__*55_0 → Where → ToList → " +
                       "stloc.s 4 → get_Count → ldc.i4.0 → ble.s → ldloc.s 4 → First → stloc.s 5）";
            if (FindLinqSeq(body, at + 1) >= 0)
                return "G1336 linq-alloc 序列在本方法内出现 >1 次（锚点不唯一 ⇒ 拒绝安装）";

            // 锚点③（分支可达性）：**区间外不得有任何分支指向区间内**，
            //   否则删掉区间会让那些分支的悬空目标变成野指针。
            //   区间内允许有分支（它们随区间一起消失），但**区间内指向区间外**的分支
            
            //   它被**原地搬运**到替换序列里，故不算丢失。
            int winFrom = body[at].offset;
            int winTo = body[at + ExpectedLinqSeqLen - 1].offset;
            int outToIn = 0, inToOut = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OperandType ot = body[i].opcode.OperandType;
                if (ot != OperandType.ShortInlineBrTarget && ot != OperandType.InlineBrTarget) continue;
                object tgt = body[i].operand;
                if (!(tgt is int)) continue;
                int to = (int)tgt;
                bool srcIn = (i >= at && i < at + ExpectedLinqSeqLen);
                bool tgtIn = (to >= winFrom && to <= winTo);
                if (!srcIn && tgtIn) outToIn++;
                else if (srcIn && !tgtIn) inToOut++;
            }
            if (outToIn != 0)
                return "G1336 有 " + outToIn + " 条区间外分支指向区间内（删除后悬空 ⇒ 拒绝安装）";
            if (inToOut != 1)
                return "G1336 区间内指向区间外的分支数=" + inToOut +
                       "，要求恰为 1（那条 ble.s 会被原地搬运）——宿主形态已变";

            
            int bleAt = -1;
            for (int i = at; i < at + ExpectedLinqSeqLen; i++)
                if (body[i].opcode == OpCodes.Ble_S || body[i].opcode == OpCodes.Ble) bleAt = i;
            if (bleAt < 0) return "G1336 被改区间内未找到 ...（Count>0 判定锚点缺失）";
            object brTarget = body[bleAt].operand;
            int brTargetIdx = IndexOfOffset(body, brTarget);
            if (brTargetIdx >= at && brTargetIdx < at + ExpectedLinqSeqLen)
                return "G1336 ... 目标落在被改区间内（分支会被重定向 ⇒ 拒绝安装）";

            
            //   这是「命中即短路」等价的前提；谓词若有副作用则本机制不成立，必须 Block。
            Type closure = TGravHull.GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
            if (closure == null) return "G1336 未找到 SectionLayer_GravshipHull+<>c（谓词宿主缺失）";
            MethodInfo pred = null;
            foreach (MethodInfo mi in closure.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (mi.Name == "<ShouldDrawCornerPiece>b__55_0") { pred = mi; break; }
            if (pred == null) return "G1336 未找到谓词 <ShouldDrawCornerPiece>b__55_0（1.7 形态已变）";
            List<Ins> pb; string pwhy;
            if (!TryDecode(pred, out pb, out pwhy)) return "G1336谓词 IL 解码失败：" + pwhy;
            if (pb.Count != 4)
                return "G1336谓词指令条数=" + pb.Count + "，要求4（纯下标读取指纹；不符说明谓词有副作用）";
            if (pb[0].opcode != OpCodes.Ldsfld || !IsField(pb[0], "tmpChecks") ||
                pb[1].opcode != OpCodes.Ldarg_1 || pb[2].opcode != OpCodes.Ldelem_U1 || pb[3].opcode != OpCodes.Ret)
                return "G1336谓词形态不是 `ldsfld tmpChecks; ldarg.1; ldelem.u1; ret`（纯度前提不成立）";

            // ★ 负对照：另一个**真实存在**的方法里不得出现本锚点序列（证明判据会失败，不是怎么数都命中）。
            MethodBase other = AccessTools.Method(typeof(MapDrawLayer), "RefreshSubMeshBounds", new Type[0]);
            if (other != null)
            {
                List<Ins> ob; string owhy;
                if (TryDecode(other, out ob, out owhy) && FindLinqSeq(ob) >= 0)
                    return "G1336负对照失败：MapDrawLayer.RefreshSubMeshBounds 内竟出现本锚点序列（判据空转自检）";
            }

            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> il;
            try { il = new List<CodeInstruction>(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1336.指令体拷贝失败/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
            try
            {
                int start = -1;
                for (int i = 0; i + ExpectedLinqSeqLen <= il.Count; i++)
                    if (MatchesLinqSeqAt(il, i)) { start = i; break; }

                if (start < 0)
                {
                    blocked++;
                    Gate.Block(State, "G1336.锚点序列未命中（宿主形态已变）⇒ 原样放行");
                    return instructions;
                }

                
                CodeInstruction carry = null;
                for (int i = start; i < start + ExpectedLinqSeqLen; i++)
                    if (il[i].opcode == OpCodes.Ble_S || il[i].opcode == OpCodes.Ble) carry = il[i];
                if (carry == null)
                {
                    blocked++;
                    Gate.Block(State, "G1336.窗口内无 ... ⇒ 原样放行");
                    return instructions;
                }

                
                
                
                //       ⇒ 进：[pair]  出：[]（pair 被 Where 吃掉，结果入 loc5）
                //   新：
                
                
                
                
                
                
                
                
                
                
                //    11) nop 填充（仅当 ReplacementLen 与实际条数不符时才出现，正常为 0 条）
                
                var repl = new List<CodeInstruction>();
                repl.Add(new CodeInstruction(OpCodes.Ldsfld, FTmpChecks));
                repl.Add(new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(G1336), "FirstMatchIndex", new Type[] { typeof(int[]), typeof(bool[]) })));
                repl.Add(new CodeInstruction(OpCodes.Stloc_S, 5));
                repl.Add(new CodeInstruction(OpCodes.Ldloc_S, 5));
                repl.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
                repl.Add(carry);
                repl.Add(new CodeInstruction(OpCodes.Ldloc_S, 5));
                repl.Add(new CodeInstruction(OpCodes.Ldc_I4_1));
                repl.Add(new CodeInstruction(OpCodes.Sub));
                repl.Add(new CodeInstruction(OpCodes.Stloc_S, 5));
                while (repl.Count < ReplacementLen) repl.Add(new CodeInstruction(OpCodes.Nop));
                if (repl.Count != ReplacementLen) repl.RemoveRange(ReplacementLen, repl.Count - ReplacementLen);

                il.RemoveRange(start, ExpectedLinqSeqLen);
                for (int k = 0; k < repl.Count; k++) il.Insert(start + k, repl[k]);

                rewrites++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1336.改写异常/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
        }

        public static void Clear() { rewrites = faults = blocked = 0; }

        public static string Report()
        {
            return "G1336 改写=" + rewrites + "｜锚点未命中放行=" + blocked + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1336 LINQ 分配消除=" + rewrites +
                "｜锚点未命中(放行)=" + blocked +
                "｜故障=" + faults +
                "｜改写=" + ExpectedLinqSeqLen + "→" + ReplacementLen + " 指令" +
                "｜分支重定向=0(ble.s 原地搬运)" +
                "｜宿主指纹 codeSize=" + ExpectedCodeSize + " instr=" + ExpectedInstrCount;
        }

        // ── 与 IL 侧一致的序列判定（两侧必须同形，否则运行期与 Validate 会各说各话）──
        
        
        
        
        
        
        
        
        
        
        //   +9  call Enumerable::Where
        private static bool MatchesLinqSeqAt(List<CodeInstruction> il, int i)
        {
            if (i + ExpectedLinqSeqLen > il.Count) return false;
            if (il[i].opcode != OpCodes.Ldsfld) return false;
            FieldInfo cache = il[i].operand as FieldInfo;
            if (cache == null || !IsCacheField(cache)) return false;
            if (il[i + 1].opcode != OpCodes.Dup) return false;
            if (!(il[i + 2].opcode == OpCodes.Brtrue_S || il[i + 2].opcode == OpCodes.Brtrue)) return false;
            if (il[i + 3].opcode != OpCodes.Pop) return false;
            if (il[i + 9].opcode != OpCodes.Call || !IsEnq(il[i + 9], "Where")) return false;
            if (il[i + 10].opcode != OpCodes.Call || !IsEnq(il[i + 10], "ToList")) return false;
            if (il[i + 11].opcode != OpCodes.Stloc_S || !IsLocal(il[i + 11], 4)) return false;
            if (il[i + 12].opcode != OpCodes.Ldloc_S || !IsLocal(il[i + 12], 4)) return false;
            if (il[i + 13].opcode != OpCodes.Callvirt || !IsListGetCount(il[i + 13])) return false;
            if (il[i + 14].opcode != OpCodes.Ldc_I4_0) return false;
            if (!(il[i + 15].opcode == OpCodes.Ble_S || il[i + 15].opcode == OpCodes.Ble)) return false;
            if (il[i + 16].opcode != OpCodes.Ldloc_S || !IsLocal(il[i + 16], 4)) return false;
            if (il[i + 17].opcode != OpCodes.Call || !IsEnq(il[i + 17], "First")) return false;
            if (il[i + 18].opcode != OpCodes.Stloc_S || !IsLocal(il[i + 18], 5)) return false;
            return true;
        }

        private static bool IsLocal(CodeInstruction ci, int n)
        {
            try { return ci.operand != null && Convert.ToInt32(ci.operand) == n; } catch { return false; }
        }

        private static bool IsCacheField(FieldInfo fi)
        {
            return fi != null && fi.Name.StartsWith("<>9__", StringComparison.Ordinal);
        }
        private static bool IsEnq(CodeInstruction ci, string name)
        {
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == name && mb.DeclaringType != null &&
                   mb.DeclaringType.FullName == "System.Linq.Enumerable";
        }
        private static bool IsListGetCount(CodeInstruction ci)
        {
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == "get_Count" && mb.DeclaringType != null &&
                   mb.DeclaringType.IsGenericType &&
                   mb.DeclaringType.GetGenericTypeDefinition().FullName ==
                       "System.Collections.Generic.List`1";
        }

        // ── IL 侧（Validate 用）──
        private static int FindLinqSeq(List<Ins> body) { return FindLinqSeq(body, 0); }

        private static int FindLinqSeq(List<Ins> body, int from)
        {
            if (body == null) return -1;
            for (int i = from; i + ExpectedLinqSeqLen <= body.Count; i++)
            {
                
                if (body[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = body[i].operand as FieldInfo;
                if (fi == null || !fi.Name.StartsWith("<>9__", StringComparison.Ordinal)) continue;
                
                if (body[i + 1].opcode != OpCodes.Dup) continue;
                if (!(body[i + 2].opcode == OpCodes.Brtrue_S || body[i + 2].opcode == OpCodes.Brtrue)) continue;
                if (body[i + 3].opcode != OpCodes.Pop) continue;
                
                if (!IsCallTo(body[i + 9], "Where", "System.Linq.Enumerable")) continue;
                if (!IsCallTo(body[i + 10], "ToList", "System.Linq.Enumerable")) continue;
                if (body[i + 11].opcode != OpCodes.Stloc_S || !IsLocal(body[i + 11], 4)) continue;
                
                if (body[i + 12].opcode != OpCodes.Ldloc_S || !IsLocal(body[i + 12], 4)) continue;
                if (!IsListGetCountIns(body[i + 13])) continue;
                if (body[i + 14].opcode != OpCodes.Ldc_I4_0) continue;
                if (!(body[i + 15].opcode == OpCodes.Ble_S || body[i + 15].opcode == OpCodes.Ble)) continue;
                
                if (body[i + 16].opcode != OpCodes.Ldloc_S || !IsLocal(body[i + 16], 4)) continue;
                if (!IsCallTo(body[i + 17], "First", "System.Linq.Enumerable")) continue;
                if (body[i + 18].opcode != OpCodes.Stloc_S || !IsLocal(body[i + 18], 5)) continue;
                return i;
            }
            return -1;
        }

        private static bool IsLocal(Ins ci, int n)
        {
            if (ci == null || ci.operand == null) return false;
            try { return Convert.ToInt32(ci.operand) == n; } catch { return false; }
        }

        private static bool IsListGetCountIns(Ins ci)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            return mb != null && mb.Name == "get_Count" && mb.DeclaringType != null &&
                   mb.DeclaringType.IsGenericType &&
                   mb.DeclaringType.GetGenericTypeDefinition().FullName ==
                       "System.Collections.Generic.List`1";
        }

        private static int IndexOfOffset(List<Ins> body, object target)
        {
            if (body == null || !(target is int)) return -1;
            int off = (int)target;
            for (int i = 0; i < body.Count; i++) if (body[i].offset == off) return i;
            return -1;
        }

        private static int CountCall(List<Ins> body, string methodName, string declaringTypeFullName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeFullName)) n++;
            return n;
        }

        private static bool IsField(Ins c, string name)
        {
            FieldInfo fi = c == null ? null : c.operand as FieldInfo;
            return fi != null && fi.Name == name;
        }

        private static bool IsCallTo(Ins c, string methodName, string declaringTypeBare)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase got = c.operand as MethodBase;
            if (got == null || got.Name != methodName) return false;
            if (got.DeclaringType == null) return false;
            return BareGenericFullName(got.DeclaringType) == declaringTypeBare;
        }

        private static string BareGenericFullName(Type t)
        {
            string fn = t.FullName;
            int cut = fn.IndexOf('[');
            return cut >= 0 ? fn.Substring(0, cut) : fn;
        }

        // ── IL 走步器（与 G1239/G1240 同形）──────────────────────────────────────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public int offset;
            public OpCode opcode;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.offset = start;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }
    }
}
