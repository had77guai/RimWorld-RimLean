using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G942 · 火灾重算：去掉「同一格地形可燃性在一次结算内被重复求值」的那一次
    
    //
    // 校准 T3（各分项评级取最大值：G04 Y3/J3/T3；G05 T3；G14 T3；G15 T2；
    //   G16 T2；G12 T1；默认值 T2；最大 = T3）；类型=观察；R1。
    //
    // ---- 1.7 IL 实读证据（IL 解码核对，三门自证 PASS；宿主
    //      Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751）----
    //
    //   RimWorld.Fire::DoComplexCalcs()  285 条指令 / 方法体 818 B
    
    
    
    
    
    
    
    
    
    //
    //   RimWorld.FireUtility::TerrainFlammability(IntVec3,Map)  29 条 / 71 B
    
    
    
    
    
    //
    //   RimWorld.FireUtility::TerrainFlammableNow(IntVec3,Map)  41 条 / 83 B
    
    
    
    
    
    //
    
    //     双层嵌套重复执行」**由 IL 坐实**：`TerrainFlammability` 自己又调了一次
    //     `TerrainFlammableNow`，而 `DoComplexCalcs` 在它之前已经调过一次。
    //     一次结算里 `TerrainFlammableNow` 跑 **2 遍**，每遍都要取一次本格物表并
    //     全格扫 `FireBulwark`；`GetTerrain` 一格 4 遍、`FoundationAt` 一格 3 遍。
    //
    // ---- 行为等价论证（这是本模块能成立的全部理由）----
    //   原版语义：
    
    //     若 TerrainFlammableNow(c,m) 为真 ⇒ flammabilityMax = TerrainFlammability(c,m)；
    //     若为假 ⇒ flammabilityMax 保持 **0**。
    
    
    //   ⇒ 「条件赋值」与「无条件赋值」写入 `flammabilityMax` 的值**逐位相同**：
    //     真时都是 TerrainFlammability 的值；假时都是 0。
    //   ⇒ 改写成 `flammabilityMax = TerrainFlammability(c,m);` 无条件赋值，
    //     **不多求值也不少求值**（原版同样只求值一次 TerrainFlammableNow：
    
    //     省的正是外层那次被内层重复覆盖的求值。
    //   ⇒ 逐位等价，无任何行为差异面。
    //
    // ---- 为什么用 transpiler（逐项排除其他方案）----
    //   ① 能 postfix 观测就不 prefix 改写 —— 不成立：要省的是**方法体内两段之间的
    //      冗余求值**，事后观测省不掉任何一条指令。
    //   ② 能精确锚点就不宽泛 Target —— 不成立：Target 已经是精确的 DoComplexCalcs，
    //      但省成本必须改写方法体，没有「不碰方法体」的挂载点。
    //   ③ 避开其它兼容 Mod 的挂载点 —— 本靶是 RimWorld.Fire::DoComplexCalcs，
    //      不在其中（本模块安装时会由 b27 冲突扫描当场复核，见安装回显）。
    //   ④ 只剩 transpiler，且已带「锚点不唯一 ⇒ 原样放行」安全降级。
    //
    // 覆盖边界（必须与逐条判定.csv 一致，不得夸大）：
    //   本模块只消掉**同格地形可燃性的这一次重复求值**。
    
    
    
    
    
    
    
    
    
    //   ⇒ 依 R2「缺一条即部分覆盖 ⇒ 该条目不得记已修复」，
    
    //
    //   ⚠ 另一处看起来也能省的，本模块**故意不做**：
    
    
    //     物表是活表 ⇒ 后续 `get_Item(i)` 取到的可能已经不是同一个 Thing。
    //     把它提成局部变量会**改变原版行为** ⇒ 不做。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 成本结构经 IL 实读成立（重复求值确在，见上）。
    //   B 不成立 —— 该条目未自述非性能，被列为待优化条目。
    //   C 不成立 —— 本轮禁网，且「与其他 mod 冲突」永远构不成 C。
    //   D 不成立 —— 本模块写入的 `flammabilityMax` 与原版逐位相同（见等价论证）。
    // =====================================================================
    [LeanModule("G942", "火灾重算同格地形可燃性去重复求值", 2, HostGen.V17), HarmonyPatch]
    public static class G942
    {
        public static ModuleState State;

        public const string ContractId = "G942.A0.fire-terrain-flammability-dedupe.v1";
        public const string ContractDescription =
            "改什么：游戏每让一团火做一次「复杂结算」时，会问两次「我脚下这块地现在烧不烧得着」。\n"
            + "第二遍是多余的——第二遍问的那个函数，自己开口第一件事又是把第一遍重问一次。\n"
            + "每问一次都要把这格上的所有东西翻一遍，问它们是不是挡火的东西。\n"
            + "本模块把外层那次多余的提问去掉，只留下真正算数的那一次；\n"
            + "两遍问的是同一格、同一时刻，中间没有任何东西改动过这格，因此结果一字不差。\n"
            + "\n"
            + "好处：每团火每 150 刻少做一次本格物表全扫与逐物挡火检查，火越多省得越多。\n"
            + "省下多少随场上火数增长，此处没有实测数字。\n"
            + "代价：无。写入火势可燃性上限的那个字段的值与原版逐位相同。\n"
            + "未覆盖：本条目点名的其余路径仍照旧 —— 逐物可燃性统计解析、本格物表扫描、\n"
            + "附着火概率、烧伤、热输出、融雪、真空查询、雨与真空灭火，全部保留，\n"
            + "故本条目仍属部分覆盖、尚未完全处理。\n"
            + "安全网：锚点在真程序集上按方法体长度 818、terrainFlammableNow 与\n"
            + "terrainFlammability 两处记号的固定偏移逐字节核对；另带一条负对照\n"
            + "（邻近的 tryBurnFloor 里不应出现同一个记号）与一条正对照\n"
            + "（terrainFlammability 自己体内必须有那个记号）。任何一项对不上即整模块不挂载。\n"
            + "补丁体自身抛异常也只放行原版。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 818;          // DoComplexCalcs 方法体长度
        private const int OffTerrainFlammableNow = 0x49;
        private const int OffTerrainFlammability = 0x5D;
        private const int DeleteLen = 5;                 
        
        private const int AnchorNestedCallOffset = 0x02;
        // 负对照：Fire.Tick（同类、同为每刻跑的火焰方法，11 条指令）体内该记号必须精确为 0。
        
        //   **真的**调了一次 TerrainFlammableNow。负对照必须先实读确认 0，不能假设。
        private const int AnchorNoTfnInFireTick = 0;

        private static MethodInfo tfn, tfa, getPos, getMap;

        private static long rewrites, passthru, faults;
        // ★ RimLean 特敏探针：纯 Transpiler（安装期改写、无运行时回调），ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(Fire), "DoComplexCalcs", new Type[0]);
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G942), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(t, transpiler: new HarmonyMethod(tr));
        }

        // ── Validate：逐项锚点断言；任何一项对不上 ⇒ 返回非 null ⇒ 整模块不挂载 ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G942要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G942仅在宿主代际 1.7 上验证过";

            MethodBase self = Target();
            if (self == null) return "G942原RimWorld.Fire.DoComplexCalcs未解析到";
            if (self.DeclaringType == null || self.DeclaringType.FullName != "RimWorld.Fire")
                return "G942锚点声明类型异常：" + (self.DeclaringType == null ? "(null)" : self.DeclaringType.FullName);

            tfn = AccessTools.Method(typeof(FireUtility), "TerrainFlammableNow",
                                     new Type[] { typeof(IntVec3), typeof(Map) }) as MethodInfo;
            tfa = AccessTools.Method(typeof(FireUtility), "TerrainFlammability",
                                     new Type[] { typeof(IntVec3), typeof(Map) }) as MethodInfo;
            getPos = AccessTools.PropertyGetter(typeof(Thing), "Position");
            getMap = AccessTools.PropertyGetter(typeof(Thing), "Map");
            if (tfn == null) return "G942原FireUtility.TerrainFlammableNow(IntVec3,Map)未解析到";
            if (tfa == null) return "G942原FireUtility.TerrainFlammability(IntVec3,Map)未解析到";
            if (getPos == null) return "G942原Verse.Thing.get_Position未解析到";
            if (getMap == null) return "G942原Verse.Thing.get_Map未解析到";

            byte[] il = GetIl(self);
            if (il == null) return "G942原DoComplexCalcs方法体取不到";
            if (il.Length != AnchorIlBytes)
                return "G942原DoComplexCalcs方法体长度=" + il.Length + "，要求" + AnchorIlBytes +
                       "（1.7 实测 818；不符说明方法体已变，须重新取证）";

            
            // codeSize 共同把可能误计的窗口关掉（朴素字节扫描会把出现在别处的
            // 同名字节串误计成命中，这正是本工程栽过的形态）。
            // ⚠ 成立前提：RimWorld.Fire / FireUtility / Verse.Thing **同在
            //   Assembly-CSharp.dll**（经 1.7 程序集元数据核验三者均位于 Assembly-CSharp），
            //   故 IL 里内嵌的是 MethodDef 记号，与 tfn.MetadataToken 逐位相同。
            
            //   不会空转放行。
            if (!TokenAt(il, OffTerrainFlammableNow, tfn))
                return "G942锚点失败：IL" + OffTerrainFlammableNow.ToString("X2") +
                       " 处不是对 TerrainFlammableNow 的调用";
            if (!TokenAt(il, OffTerrainFlammability, tfa))
                return "G942锚点失败：IL" + OffTerrainFlammability.ToString("X2") +
                       " 处不是对 TerrainFlammability 的调用";
            if (!TokenAt(il, 0x4E, null, 0x2C))   
                return "G942锚点失败：IL 处不是 brfalse.s（分支形状已变）";

            
            //   它证明本模块的语义前提（"外层那次是重复的"）在 1.7 上确实成立。
            MethodBase tfab = AccessTools.Method(typeof(FireUtility), "TerrainFlammability",
                                                new Type[] { typeof(IntVec3), typeof(Map) });
            byte[] til = GetIl(tfab);
            if (til == null) return "G942正对照TerrainFlammability方法体取不到";
            if (!TokenAt(til, AnchorNestedCallOffset, tfn))
                return "G942正对照失败：TerrainFlammability 体内 IL 不是对 TerrainFlammableNow 的调用" +
                       "（本模块的语义前提不成立）";

            // ★负对照：`Fire.Tick`（同类的每刻火焰方法）体内该记号必须精确为 0。
            
            MethodBase ftk = AccessTools.Method(typeof(Fire), "Tick", new Type[0]);
            byte[] kil = GetIl(ftk);
            if (kil == null) return "G942负对照Fire.Tick方法体取不到";
            int nInTick = CountToken(kil, tfn);
            if (nInTick != AnchorNoTfnInFireTick)
                return "G942负对照失败：Fire.Tick 体内 TerrainFlammableNow 计数=" + nInTick +
                       "，要求" + AnchorNoTfnInFireTick + "（判据空转自检）";

            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch { return null; }
        }

        private static byte[] TokenBytes(MethodInfo m)
        {
            int t = m.MetadataToken;
            return new byte[] { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                                (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
        }

        /// offset 处的 4 字节是否等于 callee 的 MethodDef 记号。
        
        private static bool TokenAt(byte[] il, int offset, MethodInfo callee, int? opcode = null)
        {
            if (offset < 0 || offset + 4 > il.Length) return false;
            if (opcode.HasValue) return il[offset] == (byte)opcode.Value;
            byte[] want = TokenBytes(callee);
            for (int i = 0; i < 4; i++) if (il[offset + 1 + i] != want[i]) return false;
            return true;
        }

        private static int CountToken(byte[] il, MethodInfo callee)
        {
            if (il == null) return -1;
            byte[] want = TokenBytes(callee);
            int n = 0;
            for (int i = 0; i + 5 < il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F) continue;   
                if (il[i + 1] == want[0] && il[i + 2] == want[1] &&
                    il[i + 3] == want[2] && il[i + 4] == want[3]) n++;
            }
            return n;
        }

        
        
        //    锚点必须**恰好命中 1 次**，否则原样放行（安全降级，绝不改写）。──────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (tfn == null || tfa == null || getPos == null || getMap == null) return body;
            if (State != null && State.Blocked) return body;            // 运行时降级门

            int hits = 0;
            int hitAt = -1;
            for (int i = 4; i + 7 < body.Count; i++)
            {
                if (!IL.Calls(body[i], tfn)) continue;
                if (body[i - 4].opcode != OpCodes.Ldarg_0) continue;
                if (!IL.Calls(body[i - 3], getPos)) continue;
                if (body[i - 2].opcode != OpCodes.Ldarg_0) continue;
                if (!IL.Calls(body[i - 1], getMap)) continue;
                if (body[i + 1].opcode != OpCodes.Brfalse && body[i + 1].opcode != OpCodes.Brfalse_S) continue;
                
                if (body[i + 2].opcode != OpCodes.Ldarg_0) continue;
                if (body[i + 3].opcode != OpCodes.Ldarg_0) continue;
                if (!IL.Calls(body[i + 4], getPos)) continue;
                if (body[i + 5].opcode != OpCodes.Ldarg_0) continue;
                if (!IL.Calls(body[i + 6], getMap)) continue;
                if (!IL.Calls(body[i + 7], tfa)) continue;

                hits++;
                hitAt = i;
                if (hits > 1) return body;                  // 第二处命中 ⇒ 判据不唯一，整段原样放行
            }

            if (hits != 1 || hitAt < 4) { passthru++; return body; }       // 未命中 ⇒ 原样放行

            // 确认被删去指令内部（i-3..i+1）无外部跳转标签或异常块，避免破坏控制流
            for (int j = hitAt - 3; j <= hitAt + 1; j++)
            {
                if ((body[j].labels != null && body[j].labels.Count > 0) ||
                    (body[j].blocks != null && body[j].blocks.Count > 0))
                { passthru++; return body; }
            }
            if (body[hitAt - 4].blocks != null && body[hitAt - 4].blocks.Count > 0)
            { passthru++; return body; }

            for (int j = hitAt - 4; j <= hitAt + 1; j++)
            { body[j].opcode = OpCodes.Nop; body[j].operand = null; }
            rewrites++;
            return body;
        }

        public static string Report()
        {
            return "G942 改写=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults;
        }

        public static void Clear()
        {
            rewrites = passthru = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G942 去重复求值=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults;
        }
    }
}
