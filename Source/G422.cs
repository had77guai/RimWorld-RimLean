using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本（空图集不回收）：
    
    //   **只增不减**——放不下时无条件 new 一张 2048x2048 RenderTexture 图集并 Add 进去，
    //   而 PawnTextureAtlas.GC() 只把 frameSet 还回 freeFrameSets、**从不销毁空图集**。
    //   1.7 常量实测：AtlasSize=2048 / FrameSize=128 / FramesPerPawn=8 / PawnsHeldPerAtlas=32
    //   ⇒ 每张图集 1 张 2048^2 RenderTexture（2048*2048*4B ≈ 16 MB 显存）+ 32 组 mesh/uvRects。
    //   ⇒ 同屏渲染 pawn 峰值越高（敌袭/动物群/多地图叠加），历史峰值留下的空图集越堆越多，
    //     极端长游玩下是**多张 2048^2 常驻浪费**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B，
    
    // GlobalTextureAtlasManagerUpdate()：body=74B / **22 条指令**
    
    
    
    // PawnTextureAtlas.GC()：body=165B / 54 条指令
    //   foreach frameAssignments.Keys：!Thing.get_SpawnedOrAnyParentSpawned 的 pawn 进
    //   tmpPawnsToFree → 把其 frameSet Add 回 freeFrameSets + 从 frameAssignments Remove。
    //   ⚠ 全程**没有任何**对 atlas 本体（texture/mesh）的处置。
    // PawnTextureAtlas.Destroy()：body=118B / 48 条指令 —— 销毁 frameAssignments.Values 与
    //   freeFrameSets 里全部 frameSet 的 mesh、Clear 两个集合、最后 Destroy(texture)。
    //   这正是原版自己提供的回收原语（FreeAllRuntimeAtlases 用的就是它）。
    // PawnTextureAtlas..ctor()：body=393B / 135 条指令
    
    //   随后 while(uvRects.Count >= 8) 每轮造 1 个 PawnTextureAtlasFrameSet 并 Add 进
    //   freeFrameSets ⇒ **构造完成时 freeFrameSets.Count == 32 == PawnsHeldPerAtlas**。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // GlobalTextureAtlasManagerUpdate 的 **Postfix**（不是 Prefix、不是 Transpiler）：
    //   原版 foreach 已结束（枚举器已释放）⇒ 此时从 pawnTextureAtlases 里 RemoveAt 是安全的；
    //   挂在 Prefix 或 PawnTextureAtlas.GC 上都会在原版 foreach 存续期间改这张 List，
    //   直接抛 InvalidOperationException。
    
    //     frameAssignments.Count == 0  且  freeFrameSets.Count >= PawnsHeldPerAtlas
    //     ⇒ Destroy() + RemoveAt(i)。
    //   保留 0 号是为了让「同屏 pawn <= 32」的常见情形完全零churn（不销毁、不重建）。
    //
    // ── 看路径不看方法名────────────────────────────────────────────────
    //   本模块覆盖 TryGetPawnFrameSet / PawnTextureAtlas.GC / FreeAllRuntimeAtlases 三条路径。
    //   补丁点取在三者共同的**每帧驱动面** GlobalTextureAtlasManagerUpdate 上：
    //     ① TryGetPawnFrameSet —— 无需改它：回收后它照常在剩余图集里找不到就再 new，
    //        行为与原版「列表里有空图集」时完全一致，只是列表更短；
    //     ② PawnTextureAtlas.GC —— 它的产出（frameSet 归还）正是本机制的**输入**，不改它；
    //     ③ FreeAllRuntimeAtlases —— 换图/回主菜单的全清路径，不改它（本机制只处理
    //        「没有换图却堆了一堆空图集」这一子集，两者不冲突）。
    //
    // ── 逐路径覆盖：成本只有一项（空图集不回收），机制覆盖该路径。
    
    
    //
    // ── 安全阀：逐条写进 ContractDescription。
    //
    // ── 生效性校验：本机制**不含时间窗口 / 节奏门 / 计数门**，判据是纯状态条件
    //   （两张集合的 Count），与任何 tick 常量完全解耦，不存在「窗口 < 节奏 ⇒ 静默空转」。
    //   唯一需要注意的耦合是**跨模块**：G240 对同一方法挂 Prefix 做 30 帧节流，
    //   节流帧里原版 GC 不跑 ⇒ frameAssignments 不归还 ⇒ 本机制当帧自然不动作，
    //   回收推迟到下一个 GC 真正执行的帧。**这是时机差异，不是正确性差异**（判据每次现读）。
    [LeanModule("G422", "pawn 图集空图集回收", 2, HostGen.V17), HarmonyPatch]
    public static class G422
    {
        public static ModuleState State;
        public const string ContractId = "G422.D13.1.pawn-atlas-empty-recycle.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。该同靶事实由静态重叠检查持续断言。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G240 共用 Verse.GlobalTextureAtlasManager::GlobalTextureAtlasManagerUpdate()。\n" +
            "G240 = 前缀（整段跳体节流），本模块 = 后缀（脏标记记账）。\n" +
            "两者被原体调用结构性隔开；实测前缀跳体时后缀仍会执行，\n" +
            "故在节流帧上本模块的判据自然不成立 ⇒ 两种情况都不互相破坏。\n" +
            "依据：两者结构性隔离，互不依赖；\n" +
            "同靶事实由静态重叠检查断言。\n";

        public const string ContractDescription =
            "本模块消除空图集不回收的成本\n" +
            "Verse.GlobalTextureAtlasManager.pawnTextureAtlases 只增不减，空 PawnTextureAtlas\n" +
            "  （每张 = 1 张 2048x2048 RenderTexture ≈ 16 MB 显存 + 32 组 mesh/uvRects）永不销毁。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  GlobalTextureAtlasManagerUpdate body=74 / 22 条指令，IL callvirt PawnTextureAtlas.GC 命中数=1\n" +
            "  PawnTextureAtlas.GC  body=165 / 54 条指令：只把 frameSet 还回 freeFrameSets，不处置 atlas 本体\n" +
            "  PawnTextureAtlas.Destroy body=118 / 48 条指令：销毁全部 mesh + Clear 两集合 + Destroy(texture)\n" +
            "  PawnTextureAtlas..ctor body=393 / 135 条指令：new RenderTexture(2048,2048,24,..)，\n" +
            "    构造收尾时 freeFrameSets.Count == 32 == 常量 PawnsHeldPerAtlas\n" +
            "  常量实测 AtlasSize=2048 / FrameSize=128 / FramesPerPawn=8 / PawnsHeldPerAtlas=32\n" +
            "改什么：GlobalTextureAtlasManagerUpdate 的 **Postfix**（不改任何 IL）\n" +
            "  原版 foreach 已结束 ⇒ 倒序扫 pawnTextureAtlases，对 i>=1 且\n" +
            "    frameAssignments.Count == 0 且 freeFrameSets.Count >= PawnsHeldPerAtlas\n" +
            "  的图集调 Destroy 并 RemoveAt(i)。下标 0 永不回收（锚定图集，常见情形零 churn）。\n" +
            "行为差异面（会变的东西）\n" +
            "  ① 稳态（同屏 pawn <= 32）**完全无差异**：只有 1 张图集，下标 0 不动。\n" +
            "  ② 峰值过后再回到同一峰值：原版复用那批空图集，本模块改为重新 new ——\n" +
            "     代价是那段时间的一次性 VRAM 分配与 mesh 重建（每个 pawn 8 个 mesh），\n" +
            "     换来的是峰值之间不再常驻 N x 16 MB 显存。\n" +
            "  ③ 玩家可见面：**无**。Destroy 只在「没有任何 pawn 仍被该图集分配」时调用，\n" +
            "     活 pawn 的 uvRects/meshes/atlas 引用都在 frameAssignments 里，判据要求它为空。\n" +
            "安全阀\n" +
            "  1. 补丁靶缺失 / 指令条数 != 22 / callvirt PawnTextureAtlas.GC 命中数 != 1 ⇒\n" +
            "     校验方法返回非 null ⇒ Block 自己，模块不装；\n" +
            "  2. 判据自带负对照：同一成员用非虚 call 写法必须为 0、且在邻近真实方法\n" +
            "     Game.UpdatePlay 内必须为 0；任一不成立即 Block（证明判据能失败）；\n" +
            "  3. 三个私有字段（pawnTextureAtlases / frameAssignments / freeFrameSets）任一\n" +
            "     解析不到或类型不符 ⇒ 校验方法返回非 null ⇒ Block；\n" +
            "  4. 门未开（Gate.CanUse 假）⇒ Postfix 直接 return，一个字段都不碰；\n" +
            "  5. Postfix 体内**任何**异常都被吞掉并 Gate.Block，绝不向游戏主循环抛出；\n" +
            "  6. 不写任何玩家存档字段，不改任何 Def，不改 FreeAllRuntimeAtlases 全清路径。";

        // 1.7 实测指纹
        private const int ExpectedInstr = 22;

        private static int sweeps, recycled, skippedFaults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针：Slot=manifest行号(101)；计数见 Postfix(GlobalTextureAtlasManagerUpdate)：Entered=入口 / Fallback=State空或Gate假 / Miss=list空或仅锚定图集、及扫描完未回收到空图集 / Hit=本趟扫描回收到空图集(recycledAny)；catch异常不计。
        private const int Slot = 100;

        private static MethodBase Target;
        private static MethodBase MAtlasGC;
        private static FieldInfo FList, FAssignments, FFree;
        private static int PawnsPerAtlas;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(GlobalTextureAtlasManager),
                "GlobalTextureAtlasManagerUpdate", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言 + 负对照，**不依赖 Targets() 已跑过** ────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G422要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G422宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(GlobalTextureAtlasManager),
                "GlobalTextureAtlasManagerUpdate", new Type[0]);
            if (self == null) return "G422原Verse.GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate()缺失（补丁靶不存在）";
            Target = self;

            MAtlasGC = AccessTools.Method(typeof(PawnTextureAtlas), "GC", new Type[0]);
            if (MAtlasGC == null) return "G422原Verse.PawnTextureAtlas.GC()缺失（逐帧扫描的被调方）";

            FList = AccessTools.Field(typeof(GlobalTextureAtlasManager), "pawnTextureAtlases");
            if (FList == null || !FList.IsStatic || FList.FieldType != typeof(List<PawnTextureAtlas>))
                return "G422原GlobalTextureAtlasManager.pawnTextureAtlases静态List<PawnTextureAtlas>字段缺失（回收判据失效）";
            FAssignments = AccessTools.Field(typeof(PawnTextureAtlas), "frameAssignments");
            if (FAssignments == null || FAssignments.FieldType != typeof(Dictionary<Pawn, PawnTextureAtlasFrameSet>))
                return "G422原PawnTextureAtlas.frameAssignments字段缺失或类型不符（回收判据失效）";
            FFree = AccessTools.Field(typeof(PawnTextureAtlas), "freeFrameSets");
            if (FFree == null || FFree.FieldType != typeof(List<PawnTextureAtlasFrameSet>))
                return "G422原PawnTextureAtlas.freeFrameSets字段缺失或类型不符（回收判据失效）";

            // 常量：判据用 >= PawnsHeldPerAtlas，不写死 32，故这里只做存在性 + 取值
            FieldInfo fc = AccessTools.Field(typeof(PawnTextureAtlas), "PawnsHeldPerAtlas");
            if (fc == null) return "G422原PawnTextureAtlas.PawnHeldPerAtlas常量缺失";
            PawnsPerAtlas = Convert.ToInt32(fc.GetRawConstantValue());

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G422原GlobalTextureAtlasManagerUpdate IL 解码失败：" + why;
            if (body.Count != ExpectedInstr)
                return "G422原GlobalTextureAtlasManagerUpdate 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 22；不符说明方法体已变，须重新取证）";

            
            int nVirt = CountCall(body, MAtlasGC, OpCodes.Callvirt);
            if (nVirt != 1)
                return "G422原方法内 PawnTextureAtlas.GC 的 callvirt 命中数=" + nVirt + "，要求1（逐帧扫描锚点）";

            // ★负对照①：同一成员的非虚 call 写法必须为 0 —— 证明判据能失败
            int nPlain = CountCall(body, MAtlasGC, OpCodes.Call);
            if (nPlain != 0)
                return "G422负对照失败：PawnTextureAtlas.GC 的非虚 call 命中数=" + nPlain + "，要求0";

            // ★负对照②：同一成员在邻近真实方法 Game.UpdatePlay 内必须为 0
            MethodBase upPlay = AccessTools.Method(typeof(Game), "UpdatePlay", new Type[0]);
            if (upPlay != null)
            {
                List<G240.Ins> up; string why2;
                if (!TryDecode(upPlay, out up, out why2)) return "G422对照方法 Game.UpdatePlay IL 解码失败：" + why2;
                int nUp = CountCall(up, MAtlasGC, OpCodes.Callvirt) + CountCall(up, MAtlasGC, OpCodes.Call);
                if (nUp != 0)
                    return "G422负对照失败：Game.UpdatePlay 内的 PawnTextureAtlas.GC 命中数=" + nUp + "，要求0";
            }

            // ★负对照：确认解析到的是本补丁靶本体，不是同名别处成员
            if (self.Name != "GlobalTextureAtlasManagerUpdate" || self.DeclaringType != typeof(GlobalTextureAtlasManager))
                return "G422目标解析异常：补丁靶=" + (self.DeclaringType == null ? "null" : self.DeclaringType.FullName)
                       + "::" + self.Name;

            return null;
        }

        // ── Postfix：原版 foreach 结束后回收空图集 ─────────────────────────────
        [HarmonyPostfix]
        public static void Postfix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }   // 运行时降级门
            try
            {
                List<PawnTextureAtlas> list = FList.GetValue(null) as List<PawnTextureAtlas>;
                if (list == null || list.Count <= 1) { if (meter) ModuleProbe.Miss(Slot); return; }     // 只剩锚定图集 ⇒ 无事可做
                sweeps++;
                bool recycledAny = false;
                for (int i = list.Count - 1; i >= 1; i--)
                {
                    PawnTextureAtlas a = list[i];
                    if (a == null) { list.RemoveAt(i); continue; }
                    Dictionary<Pawn, PawnTextureAtlasFrameSet> asg =
                        FAssignments.GetValue(a) as Dictionary<Pawn, PawnTextureAtlasFrameSet>;
                    List<PawnTextureAtlasFrameSet> free =
                        FFree.GetValue(a) as List<PawnTextureAtlasFrameSet>;
                    if (asg == null || free == null) continue;
                    if (asg.Count != 0) continue;                                   // 仍有活 pawn 占用 ⇒ 不动
                    if (free.Count < PawnsPerAtlas) continue;                       // 槽位没还满 ⇒ 不动
                    a.Destroy();
                    list.RemoveAt(i);
                    recycled++;
                    recycledAny = true;
                    State.Hits++;
                }
                if (meter) { if (recycledAny) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            }
            catch (Exception ex)
            {
                skippedFaults++;
                Gate.Block(State, "G422.空图集回收/" + Gate.Desc(ex));
            }
        }

        public static void Clear() { sweeps = recycled = skippedFaults = 0; }

        public static string Report()
        {
            return "G422 扫描=" + sweeps + "｜回收空图集=" + recycled + "｜故障=" + skippedFaults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G422 扫描=" + sweeps + "｜回收空图集=" + recycled +
                "｜判据故障=" + skippedFaults + "｜PawnsHeldPerAtlas=" + PawnsPerAtlas +
                "｜指令条数指纹=" + ExpectedInstr;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode oc)
        {
            int n = 0;
            foreach (G240.Ins c in body)
                if (c.opcode == oc && c.operand is MethodBase mb && mb == want) n++;
            return n;
        }

        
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
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                d[(short)v] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G422", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G422", e); }
            List<G240.Ins> list = new List<G240.Ins>();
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
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G422", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G422", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G422", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
