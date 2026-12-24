using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate 每帧无条件
    // foreach pawnTextureAtlases，对每个 PawnTextureAtlas 调 GC()；GC() 内 foreach
    // frameAssignments.Keys 对全部键逐 pawn 求 Verse.Thing.get_SpawnedOrAnyParentSpawned，
    // 把失活 pawn 的帧位归还 freeFrameSets。该全键扫描随图集数 × 每图集占用 pawn 数线性增长，
    // 而回收需求本身是低频事件。
    //
    // 1.7 IL 实读（两台仪器互证，指令数逐条相等）：
    //   仪器一 = 项目自带 IL 反汇编脚本（骨架，立即数留空）；仪器二 = 独立指令遍历脚本
    //   （内存方法体按指令边界解码、带立即数渲染）。GlobalTextureAtlasManagerUpdate = 22 / 22。
    
    
    
    
    
    
    
    //
    
    
    //   绝不并发、绝不部分执行，临时表的复用前提一字不变。
    // ⚠ 关键事实②：点名明细里的 Verse.ThingOwnerUtility::SpawnedOrAnyParentSpawned 在 1.7 上**不存在**
    //   （全程序集调用点实测 0，同一扫描器对两个刻意编造的负对照成员同样得 0）。真实成员是
    //   Verse.Thing::get_SpawnedOrAnyParentSpawned，全程序集 574 个调用点，其中在 GC() 内的恰好 1 个。
    
    // ⚠ 关键事实③：rebakeAtlas 分支**不在**本模块的节流范围内。命中该标志的帧本模块一字不改地跑原版全段，
    //   PortraitsCache.Clear 与 FreeAllRuntimeAtlases 照常发生（见 ContractDescription 的「覆盖边界」）。
    //
    // 路径覆盖（看路径不看方法名）：本条点名的 4 个成员里，成本实际发生在**同一条路径**上：
    
    
    
    //   本模块的补丁目标就是 GlobalTextureAtlasManagerUpdate 本身 = 这条路径上成本真正发生的那个节点。
    //   Game.UpdatePlay 是这条路径的**上游调用方**，不是成本点，不需要也不应该打补丁。
    //
    // 逐路径核对：逐条点名四条：
    //   GlobalTextureAtlasManagerUpdate✓（本模块的补丁目标，逐帧全键扫描整段消失）
    //   Game.UpdatePlay✓（其逐帧末尾的那一次调用不再展开扫描；上游调用方本身不产生本条成本）
    
    //     按其真实身份 Verse.Thing::get_SpawnedOrAnyParentSpawned 计，落在 GC() 内、被本模块消除✓
    //   RimWorld.PortraitsCache::Clear ✗ **本模块未消除**（它在 rebakeAtlas 低频分支上，
    //     本模块刻意不动该分支）—— 但它**不构成本条的目标成本**（原文的排除句把
    //     rebakeAtlas 低频路径划在缺陷之外）⇒ 按排除句规则，本条属**全覆盖**，
    
    //
    // 安全阀：见 ContractDescription「安全阀」段，逐字写明。
    // 生效性验证：本面节奏由本模块**独立实测**，不照抄既有结论：
    //   Verse.RealTime.Update()（IL 实读 43 条）首两条即 IL call UnityEngine.Time::get_frameCount / IL stsfld Verse.RealTime::frameCount
    
    //   ⇒ Verse.RealTime.frameCount 是 UnityEngine.Time.frameCount 的逐帧镜像，每渲染帧 +1。
    //   本模块的窗口 = 30 帧，节奏 = 1 帧 ⇒ 30 > 1，且节流点与节奏**共用同一个时钟**（同一个
    //   RealTime.frameCount），不存在「窗口按 A 计数、节奏按 B 计数」的错配。
    //   对照证据：同一条帧入口链上 RimWorld.ResolutionUtility.Update 的原生节流用的也是 30 帧周期（IL ldc.i4.s 30）。
    
    //   ⇒ 本模块的窗口与原版正面样本同周期。
    [LeanModule("G240", "pawn 纹理图集回收扫描的帧节流", 2, HostGen.V17), HarmonyPatch]
    public static class G240
    {
        public static ModuleState State;
        public const string ContractId = "G240.D1.1.pawn-texture-atlas-gc-scan-frame-throttle.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期目标方法。共存自检脚本会持续断言这个事实。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G422 共用 Verse.GlobalTextureAtlasManager::GlobalTextureAtlasManagerUpdate()。\n" +
            "本模块 = 前缀（整段跳体节流），G422 = 后缀（脏标记记账）。\n" +
            "两者被原体调用结构性隔开；实测前缀跳体时后缀仍会执行，\n" +
            "故在节流帧上 G422 的判据自然不成立 ⇒ 两种情况都不互相破坏。\n" +
            "依据：共存性审查记录；\n" +
            "同目标方法事实由共存自检脚本断言。\n";

        public const string ContractDescription =
            "本模块消除的成本：帧入口链末尾\n" +
            "GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate **每帧无条件**对 pawnTextureAtlases 列表里\n" +
            "每一个 PawnTextureAtlas 调 GC，而 GC 内是 frameAssignments.Keys 的**全键扫描**——对每个键的 pawn\n" +
            "求一次 Verse.Thing.get_SpawnedOrAnyParentSpawned，把已失活 pawn 占用的图集帧位归还 freeFrameSets。\n" +
            "1.7 IL 实读：Game.UpdatePlay 末尾 IL 唯一调用 GlobalTextureAtlasManagerUpdate；后者 IL 先\n" +
            "取 pawnTextureAtlases 并在循环体 IL 唯一调用 PawnTextureAtlas.GC；GC 内 IL 唯一调用\n" +
            "Thing.get_SpawnedOrAnyParentSpawned。该扫描的成本 = 图集数 × 每图集占用 pawn 数，**每帧**发生一次，\n" +
            "而「失活 pawn 的帧位回收」是低频事件。\n" +
            "改什么：只在「rebakeAtlas 标志为假 且 RealTime.frameCount % 30 != 0」时整段跳过该方法；\n" +
            "命中 30 帧周期的帧、以及任何 rebakeAtlas 为真的帧，一律**一字不改地跑原版全段**。\n" +
            "好处：省掉 29/30 帧的「枚举器分配 + 逐图集全键扫描」；驻留 pawn 上百时按帧位总数线性受益。\n" +
            "代价：新增开销仅为一次静态布尔字段读 + 一次 int 取模比较（同一帧入口链上原版\n" +
            "ResolutionUtility.Update 每帧也要读同一个 RealTime.frameCount 并取模）。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · **PortraitsCache::Clear 与 FreeAllRuntimeAtlases 不在本模块的节流范围内**。它们只在\n" +
            "    rebakeAtlas 为真时被调用，本模块在该情况下立即放行原版全段，两者的成本一字不减。\n" +
            "  · ⚠ **但这两者不构成本条的目标成本**——原文详述段明文写\n" +
            "    「**除 rebakeAtlas 标志处理（低频路径，触发时全 atlas 重建+PortraitsCache.Clear，造成单帧尖峰）外**，\n" +
            "    对 pawnTextureAtlases 列表中每一个…PawnTextureAtlas 逐个调用 GC」。\n" +
            "    按排除句规则，该路径被划在缺陷之外 ⇒ 它不算本条的目标成本。\n" +
            "  · ⇒ **结论：本条 4 个点名成员中，被排除句划掉的 1 个（PortraitsCache::Clear）本就不计入，\n" +
            "    实际的目标成本（每帧无条件遍历 pawnTextureAtlases 逐图集调 GC、GC 内全键扫描求\n" +
            "    SpawnedOrAnyParentSpawned）由本模块 29/30 帧整段消除 ⇒ 全覆盖成立。**\n" +
            "  · （订正：本段原先误判为部分覆盖，漏了排除句规则；\n" +
            "    现更正为全覆盖。）\n" +
            "  · 本模块**不**并发、**不**部分执行 PawnTextureAtlas.GC：tmpPawnsToFree 是静态共享临时表，\n" +
            "    原版靠「逐图集串行」复用它，本模块只整段跳过或整段执行，该前提不变。\n" +
            "  · 回收延迟上限 = 30 帧（@60FPS 约 0.5 秒）。这期间新 pawn 会多占图集帧位/多开图集，\n" +
            "    30 帧后的下一次整段执行把它们一次性归还。这是本模块唯一的行为面代价。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它没有「累计放行次数」可被耗尽，是一个\n" +
            "    「rebakeAtlas 假 且 不在 30 帧窗口 ⇒ 跳过；否则 ⇒ 全量执行」的无状态二选一。\n" +
            "  · 超时熔断：无需超时。判据是两个静态字段（rebakeAtlas / RealTime.frameCount）的即时读数，\n" +
            "    任何时刻都无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate 生效。\n" +
            "  · 上述任一锚点/字段读不到，或出现任何异常 ⇒ 立即放行原版全段并自我 Block（fail-closed），\n" +
            "    成本复现。\n" +
            "  · 模块未启用 / 非主线程（Gate.CanUse 为假）⇒ Prefix 一律返回 true 放行，成本复现。\n" +
            "生效性验证：本机制含时间窗口（30 帧），故给出本模块独立实测的节奏证明——\n" +
            "  Verse.RealTime.Update IL 实读：IL call UnityEngine.Time::get_frameCount /\n" +
            "  IL stsfld Verse.RealTime::frameCount ⇒ 本面节奏 = 每渲染帧 1 次；\n" +
            "  窗口 30 帧 > 节奏 1 帧（比值 30:1），且窗口与节奏**共用同一时钟字段**，不存在错配。\n" +
            "  对照：同链原生样本 ResolutionUtility.Update 的节流周期实测同为 30 帧（IL ldc.i4.s 30）。\n" +
            "\n" +
            "  两条点名的是**同一段成本**（GlobalTextureAtlasManagerUpdate 每帧无条件遍历 pawnTextureAtlases\n" +
            "  逐图集调 PawnTextureAtlas.GC，GC 内对 frameAssignments 全键逐 pawn 求 SpawnedOrAnyParentSpawned），\n" +
            "  入口方法与成本结构逐字相同 ⇒ 本模块一并消除。\n" +
            "   排除句见上方「覆盖边界」；另一处描述全文无排除句，但其目标成本本身即该每帧遍历\n" +
            "  （原文用「无条件」「每帧恒定支付」），FreeAllRuntimeAtlases/TryGetPawnFrameSet 属同代码块的\n" +
            "  rebake 低频分支成员，不在该「每帧」成本之内。\n" +
                        "  · **结论：全覆盖 ⇒ 本条目判为已修复。**\n" +
            "  补丁目标只有 Verse.GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate 一个。";

        // 本面节奏由 RealTime.frameCount 逐帧 +1 决定（见上方 R4 段），窗口取同链原版正面样本的 30 帧。
        private const int FrameWindow = 30;

        // 1.7 实测：GlobalTextureAtlasManagerUpdate 的指令条数（两台仪器逐条相等：22 / 22）。
        // 写成常量而不是「解码成功即可」：条数变了说明方法体已改，必须重新取证而非继续打补丁。
        private const int ExpectedInstrCount = 22;

        private static MethodBase Target;
        private static MethodBase MAtlasGC;
        private static MethodBase MPortraitsClear;
        private static FieldInfo FRebakeAtlas;
        private static FieldInfo FFrameCount;

        private static long calls, skipped, ranFull, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（82）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 81;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(GlobalTextureAtlasManager),
                "GlobalTextureAtlasManagerUpdate", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G240要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G240宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // ★ 自行解析（真程序集自证脚本直接调 Validate()，此时 Targets() 尚未执行）。
            MethodBase self = AccessTools.Method(typeof(GlobalTextureAtlasManager),
                "GlobalTextureAtlasManagerUpdate", new Type[0]);
            if (self == null) return "G240原GlobalTextureAtlasManager.GlobalTextureAtlasManagerUpdate()缺失";
            Target = self;

            MAtlasGC = AccessTools.Method(typeof(PawnTextureAtlas), "GC", new Type[0]);
            if (MAtlasGC == null) return "G240原Verse.PawnTextureAtlas.GC()缺失（逐帧扫描的被调方）";
            MPortraitsClear = AccessTools.Method(typeof(RimWorld.PortraitsCache), "Clear", new Type[0]);
            if (MPortraitsClear == null) return "G240原RimWorld.PortraitsCache.Clear()缺失（低频分支的产出）";

            FRebakeAtlas = AccessTools.Field(typeof(GlobalTextureAtlasManager), "rebakeAtlas");
            if (FRebakeAtlas == null || !FRebakeAtlas.IsStatic || FRebakeAtlas.FieldType != typeof(bool))
                return "G240原GlobalTextureAtlasManager.rebakeAtlas静态布尔字段缺失（低频分支判据失效）";
            FFrameCount = AccessTools.Field(typeof(RealTime), "frameCount");
            if (FFrameCount == null || !FFrameCount.IsStatic || FFrameCount.FieldType != typeof(int))
                return "G240原Verse.RealTime.frameCount静态int字段缺失（帧时钟失效）";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G240原方法 IL 解码失败：" + why;

            // 解码器自证 + 方法体指纹：条数必须等于两台仪器共同测出的 22。
            if (body.Count != ExpectedInstrCount)
                return "G240原方法指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 两台仪器实测 22；不符说明方法体已变，须重新取证）";

            
            int nGcVirt = CountCall(body, MAtlasGC, OpCodes.Callvirt);
            if (nGcVirt != 1)
                return "G240原方法内 PawnTextureAtlas.GC 的 callvirt 命中数=" + nGcVirt + "，要求1（逐帧扫描锚点）";

            // ★ 负对照①：同一个成员、同一个方法体，非虚调用写法（call）必须为 0。
            //   它证明本判据**能失败**：同一成员在两种调用写法下分别得 1 与 0，不是「怎么数都 1」。
            int nGcPlain = CountCall(body, MAtlasGC, OpCodes.Call);
            if (nGcPlain != 0)
                return "G240负对照失败：PawnTextureAtlas.GC 的非虚 call 命中数=" + nGcPlain + "，要求0";

            // ★ 负对照②：同一成员在**邻近真实方法** Game.UpdatePlay 里必须为 0。
            //   它证明计数器在别的方法上确实返回 0，而不是恒真。
            MethodBase upPlay = AccessTools.Method(typeof(Game), "UpdatePlay", new Type[0]);
            if (upPlay != null)
            {
                List<Ins> up; string why2;
                if (!TryDecode(upPlay, out up, out why2)) return "G240对照方法 Game.UpdatePlay IL 解码失败：" + why2;
                int nGcUp = CountCall(up, MAtlasGC, OpCodes.Callvirt) + CountCall(up, MAtlasGC, OpCodes.Call);
                if (nGcUp != 0)
                    return "G240负对照失败：Game.UpdatePlay 内的 PawnTextureAtlas.GC 命中数=" + nGcUp + "，要求0";
            }

            // 锚点②：低频分支的 PortraitsCache.Clear 恰为 1——确认它与逐帧扫描是**两段不同的代码**，
            // 从而坐实「本模块只节流后者」。
            int nClear = CountCall(body, MPortraitsClear, OpCodes.Call) + CountCall(body, MPortraitsClear, OpCodes.Callvirt);
            if (nClear != 1)
                return "G240原方法内 PortraitsCache.Clear 命中数=" + nClear + "，要求1（低频分支锚点）";

            // 锚点③：rebakeAtlas 必须既被读一次也被写回一次（读=判据、写=清标志）。
            int rds = CountField(body, FRebakeAtlas, OpCodes.Ldsfld);
            int wrs = CountField(body, FRebakeAtlas, OpCodes.Stsfld);
            if (rds != 1 || wrs != 1)
                return "G240原方法内 rebakeAtlas 读=" + rds + "/写=" + wrs + "，要求各1（低频分支判据锚点）";

            return null;
        }

        // ── Prefix：只在「非 rebake 帧 且 不在 30 帧窗口」时整段跳过 ──────────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 运行时降级门：未启用/非主线程 ⇒ 原样放行
            calls++;
            try
            {
                // 低频分支优先：rebakeAtlas 为真时本帧原版就要重建 atlas，一字不改地放行全段。
                if ((bool)FRebakeAtlas.GetValue(null)) { ranFull++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int fc = (int)FFrameCount.GetValue(null);
                if (fc % FrameWindow == 0) { ranFull++; if (meter) ModuleProbe.Miss(Slot); return true; }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G240.节流门/" + Gate.Desc(e));
                return true;                          // fail-closed：放行原版全段
            }
        }

        public static void Clear() { calls = skipped = ranFull = faults = 0; }

        public static string Diagnostics()
        {
            return "G240 图集更新调用=" + calls + "｜整段跳过=" + skipped +
                "｜整段执行(rebake帧或窗口帧)=" + ranFull + "｜故障=" + faults +
                "｜窗口=" + FrameWindow + "帧｜实测指令条数指纹=" + ExpectedInstrCount;
        }

        public static string Report()
        {
            return "G240 图集更新调用=" + calls + "｜整段跳过=" + skipped + "｜整段执行=" + ranFull + "｜故障=" + faults + "｜窗口帧数=" + FrameWindow + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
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
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int StepOfWidth(int opcodeSize, int operandWidth)
        {
            return opcodeSize + operandWidth;
        }

        
        
        
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;               
            t[0x1F] = 2;               
            t[0x22] = 5;               
            t[0x23] = 9;               
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G240", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G240", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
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
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        /// <summary>按「方法名 + 参数类型全名 + 调用写法」计数，**不比较 MetadataToken**。
        /// 跨程序集的定义侧 MethodDef 与引用侧 MemberRef 恒不相等，用 token 相等去数会恒得 0。</summary>
        internal static int CountCall(List<Ins> body, MethodBase want, OpCode kind)
        {
            if (body == null || want == null) return -1;
            ParameterInfo[] wp = want.GetParameters();
            string[] pnames = new string[wp.Length];
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != kind) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }

        internal static int CountField(List<Ins> body, FieldInfo want, OpCode kind)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != kind) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                n++;
            }
            return n;
        }
    }
}
