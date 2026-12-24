using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.PathFinderMapData.Notify_CellDelta(CellRect) 把通知到的矩形
    // **无条件、无去重、无上限**地 Add 进 cellRectDeltas 列表，导致列表随「通知次数」增长，
    // 而列表只在 GatherData 里被清空 —— 于是长时间不产生寻路请求时列表无界累积，
    // 下次寻路时要在主线程一次性逐矩形展开全部格子。
    //
    
    // 边界越界 0 / 187,935 条分支目标全部落在指令边界上）：
    //   Notify_CellDelta(CellRect)  只有 5 条指令，是一条干净的尾巴：
    
    
    
    //   ★ 对照组：同一个类的另一个重载 Notify_CellDelta(IntVec3) **已经**做了去重——
    
    
    
    
    //   ⇒ 同一个类里两条路径，一条已去重、一条没有。本条点名的缺陷描述「无去重/合并」在 1.7 成立。
    //
    // 同步安全性（本模块上线前的硬门，实测全程序集 cellRectDeltas 字段引用共 **3** 处，
    // 分母 = 72,641 个可解码方法体）：
    
    
    
    //   没有任何第三处写这个列表 ⇒ 伴随的去重集合只可能在这两处失同步。
    
    //   前无分支守卫）⇒ 每当列表被清空，本模块的伴随集合也在同一 tick 被清空。
    //
    // 改什么：
    //   · Prefix(PathFinderMapData __instance, CellRect rect)：矩形已在伴随集合里 ⇒ __skip=true
    //     （这一次的 List.Add 不发生）；不在 ⇒ 记入伴随集合并**原样执行**原方法。
    //   · Finalizer(GatherData)：清空伴随集合（D0 类别6 修复：原 Postfix 在原版抛异常时
    //     不执行、Pending 残留上一轮矩形误拦下轮同矩形；Finalizer 成功与异常路径都执行，
    //     且原样回传 __exception 不吞异常）。
    
    
    //     **不会**被清空。本模块的 Finalizer 仍会清伴随集合 —— 这是**故意**选的方向：
    //     清多了的最坏后果只是「下一次同矩形通知重新入列一次」，即退回原版行为（多一个重复项）；
    //     反过来若清少了，就会**漏掉一次真实的 delta** ⇒ 寻路成本网格陈旧 ⇒ 改寻路结果。
    //     两个方向不对称，所以宁可多算一次重复，也绝不漏。
    //
    // 为什么去重不改变行为：GatherData 是**逐矩形**把格子展开进 cellDeltaSet（一个 HashSet），
    // 再由这个集合统一生效。同一个矩形被展开两次与一次，结果完全一致（HashSet 幂等），
    
    // ⇒ 去掉重复的矩形条目，**不丢任何一条 delta**，只去掉重复劳动。
    //
    // ⚠ 每张地图一份集合：PathFinderMapData 是每 Map 一个实例，而 CellRect 只是坐标。
    //   若用**全局单例**集合，A 图的矩形会压制 B 图的同坐标矩形 ⇒ 丢掉 B 图真实发生的
    //   成本变化 ⇒ 改 B 图寻路结果。故用 ConditionalWeakTable 按实例挂（弱键，地图销毁不泄漏）。
    //
    // R1（看路径不看方法名）：本条点名的成员分落两条子路径：
    //   子路径①(rect 通知)：ReservationAdded/Removed、HaulEnrouteAdded/Released、BuildingChanged
    //     等事件 → GenAdj.OccupiedRect → Notify_CellDelta(CellRect) → cellRectDeltas。
    //     本模块在此挂载补丁，消除该路径上的**重复入列**。
    //   子路径②(展开消费)：PathFinderTick / FindPathNow → GatherData。
    //     本模块在该路径上只做**伴随集合的同步清空**，不改展开逻辑、不改生效时机。
    //   ⇒ 见下方「覆盖边界」的诚实标注：本条为**部分覆盖**。
    //
    // R3（安全阀）：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // R4（生效性闸）：本机制**不含**时间窗口 / 节奏门 / 计数门——它的判据是「这个矩形是否已
    //   在本次待处理集合里」，与 tick 节奏、帧节奏、计数阈值都无关，故 R4 不适用。
    //   特此写明「无窗口」，避免下游误套别片的节奏常量。
    [LeanModule("G253", "寻路网格 delta 矩形去重累积去除", 2, HostGen.V17), HarmonyPatch]
    public static class G253
    {
        public static ModuleState State;
        public const string ContractId = "G253.D3.1.cellrectdeltas-dedup-accumulation.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.1-DD2-036）\n" +
            "Verse.PathFinderMapData.Notify_CellDelta(CellRect) 把通知到的矩形**无条件、无去重、\n" +
            "无上限**地 Add 进 cellRectDeltas 列表，而该列表只在 GatherData 里被清空。\n" +
            "1.7 IL 实测（按方法体字节流逐条解码，全程序集 90,... 个方法体 / 2,...,... 条指令，未知操作码 0、\n" +
            "边界越界 0、...,... 条分支目标全部落在指令边界）：该方法体只有 5 条指令 =\n" +
            "  IL ldfld cellRectDeltas / IL callvirt List<CellRect>::Add / IL ret\n" +
            "对照组：同类的 Notify_CellDelta(IntVec3) **已经**用 cellDeltaSet(HashSet) 做了去重\n" +
            "（IL Add，IL brfalse 跳过 List.Add）。同一类里一条去重、一条不去重。\n" +
            "同步安全性硬门（实测全程序集 cellRectDeltas 字段引用共 3 处，分母 72,641 个方法体）\n" +
            "  ① Notify_CellDelta(CellRect)@IL = 唯一 Add 点\n" +
            "  ② GatherData@IL = 枚举   ③ GatherData@IL = 唯一 Clear 点（IL）\n" +
            "  且该 Clear 是直线路径（前无分支守卫）⇒ 列表清空与伴随集合清空在同一时刻发生。\n" +
            "改什么\n" +
            "  · Prefix(Notify_CellDelta(CellRect))：矩形已在伴随集合里 ⇒ __skip=true（本次不 Add）；\n" +
            "    不在 ⇒ 记入伴随集合并**原样执行**原方法。\n" +
            "  · Finalizer(GatherData)：清空伴随集合（原版抛异常时也执行，原样回传异常不吞）。\n" +
            "为什么去重不改行为：GatherData 是逐矩形把格子展开进 cellDeltaSet（HashSet）后统一生效，\n" +
            "  同一矩形展开两次与一次结果完全一致（HashSet 幂等）⇒ 去掉重复项不丢任何 delta。\n" +
            "为什么 Finalizer 一律清空（而不是精确对齐 Clear）：GatherData 有一条同 tick 二次调用的早退\n" +
            "  路径（IL 比 lastGatherTick，相等则 IL leave 返回 false），那条路上列表**不**\n" +
            "  被清空。此时清多了的最坏后果只是下一次同矩形通知重新入列一次＝原版行为；\n" +
            "  清少了则会**漏掉一条真实 delta**＝寻路成本陈旧＝改寻路结果。两个方向不对称，\n" +
            "  故宁可多一次重复，也绝不漏。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块消除的是「重复入列」：同一矩形被反复通知时不再让列表按通知次数增长。\n" +
            "  · 本模块**不**给 cellRectDeltas 设上限。「不设上限」这一半**未被消除**\n" +
            "    真正**不同**的矩形仍会各占一个槽位并逐格展开。要消除它只能丢弃最早的矩形，\n" +
            "    那是丢真实 delta ⇒ 直接改寻路成本网格 ⇒ 行为风险 HIGH，故本机制不做。\n" +
            "  · 因此本条属**部分覆盖**，条目不记「已修复」。\n" +
            "  · 每张地图一份伴随集合（ConditionalWeakTable 弱键）：CellRect 只是坐标，若用全局\n" +
            "    单例集合会让 A 图的矩形压制 B 图的同坐标矩形 ⇒ 丢掉 B 图真实的成本变化。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态门\n" +
            "    （未启用 ⇒ 原样执行；否则按集合成员判定）。\n" +
            "  · 超时熔断：无需超时。判据是一个 HashSet 的成员查询，无挂起状态。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**，故不存在与其他挂载点\n" +
            "    争抢导致有效跳过率塌陷的可能。\n" +
            "  · 异常路径清理：Prefix 内出现任何异常 ⇒ 自我 Block 并让原方法**原样执行**\n" +
            "    （去重失效即退回原版行为，不丢 delta），绝不在半更新状态下继续。\n" +
            "  · 生效形态限制：仅对 Notify_CellDelta(CellRect) 与 GatherData 两个挂载点生效。\n" +
            "  · 锚点命中数不等于 1（形状变了 / 出现第二个 Add 或第二个 Clear）⇒ Validate 直接\n" +
            "    Block 本模块，补丁不装，成本复现（fail-closed）。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——判据是「矩形是否已在本次待处理\n" +
            "  集合内」，与 tick/帧节奏与计数阈值无关，R4 不适用。显式写明「无窗口」，以免下游误套\n" +
            "  别片的节奏常量（本批已发生过 7 个模块窗口小于实际节奏而一次都不触发的静默空转）。\n";

        private const int ExpectedNotifyRectInstr = 5;
        private const int ExpectedNotifyVecInstr = 32;
        private const int ExpectedGatherInstr = 129;

        private static MethodBase NotifyRect;
        private static MethodBase NotifyVec;
        private static MethodBase Gather;
        private static FieldInfo FCellRectDeltas;
        private static MethodBase MRectListAdd;
        private static MethodBase MRectListClear;
        private static MethodBase MVecSetAdd;

        // 每实例一份待处理矩形集合。弱键 ⇒ 地图被 Dispose 后条目可回收。
        private static readonly ConditionalWeakTable<PathFinderMapData, HashSet<CellRect>> Pending =
            new ConditionalWeakTable<PathFinderMapData, HashSet<CellRect>>();

        // ★ RimLean 特敏探针：Slot=manifest行号（85）；打点见Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 84;
        private static long calls, dupSkip, kept, syncs, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static HashSet<CellRect> Of(PathFinderMapData inst)
        {
            HashSet<CellRect> s = Pending.GetValue(inst, _ => new HashSet<CellRect>());
            return s;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            NotifyRect = AccessTools.Method(typeof(PathFinderMapData), "Notify_CellDelta", new Type[] { typeof(CellRect) });
            Gather = AccessTools.Method(typeof(PathFinderMapData), "GatherData", new Type[] { typeof(IEnumerable<PathRequest>) });
            if (NotifyRect != null) list.Add(NotifyRect);
            if (Gather != null) list.Add(Gather);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 逐靶挂载 ────────────────────────────────────────────────────────────
        // ⚠⚠ 为什么不能用 CreateClassProcessor：[HarmonyTargetMethods] 返回的是**两个**靶
        //   （Notify_CellDelta(CellRect) 与 GatherData），而 ClassProcessor 会把类里
        //   **每一个** [HarmonyPrefix]/[HarmonyPostfix]/[HarmonyFinalizer] 都挂到**每一个**靶上。
        //   Prefix 的 `CellRect rect` 只在 Notify_CellDelta 上存在 ⇒ 实测报错
        //   「Parameter "rect" not found in ... GatherData(...)」。
        //   本仓的既有写法就是逐靶 harmony.Patch（与 G1508 同一形状），Core.cs:3694-3696
        
        public static void Install(Harmony harmony)
        {
            MethodBase[] tgs = Targets();
            foreach (MethodBase m in tgs)
            {
                if (m == NotifyRect) harmony.Patch(NotifyRect, prefix: P(nameof(Prefix)));
                else if (m == Gather) harmony.Patch(Gather, finalizer: P(nameof(GatherDataFinalizer)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G253).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G253要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G253宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            NotifyRect = AccessTools.Method(typeof(PathFinderMapData), "Notify_CellDelta", new Type[] { typeof(CellRect) });
            if (NotifyRect == null) return "G253原Verse.PathFinderMapData.Notify_CellDelta(CellRect)缺失（补丁靶不存在）";
            NotifyVec = AccessTools.Method(typeof(PathFinderMapData), "Notify_CellDelta", new Type[] { typeof(IntVec3) });
            if (NotifyVec == null) return "G253原Notify_CellDelta(IntVec3)缺失（负对照宿主）";
            Gather = AccessTools.Method(typeof(PathFinderMapData), "GatherData", new Type[] { typeof(IEnumerable<PathRequest>) });
            if (Gather == null) return "G253原Verse.PathFinderMapData.GatherData()缺失（伴随集合同步点）";

            FCellRectDeltas = AccessTools.Field(typeof(PathFinderMapData), "cellRectDeltas");
            if (FCellRectDeltas == null) return "G253原PathFinderMapData.cellRectDeltas字段缺失（去重对象不存在）";
            if (FCellRectDeltas.FieldType != typeof(List<CellRect>))
                return "G253原cellRectDeltas 字段类型=" + FCellRectDeltas.FieldType.FullName + "，要求 List<CellRect>";

            MRectListAdd = AccessTools.Method(typeof(List<CellRect>), "Add", new Type[] { typeof(CellRect) });
            if (MRectListAdd == null) return "G253原List<CellRect>.Add(CellRect)缺失（去重锚点不存在）";
            MRectListClear = AccessTools.Method(typeof(List<CellRect>), "Clear", new Type[0]);
            if (MRectListClear == null) return "G253原List<CellRect>.Clear()缺失（同步锚点不存在）";
            MVecSetAdd = AccessTools.Method(typeof(HashSet<IntVec3>), "Add", new Type[] { typeof(IntVec3) });
            if (MVecSetAdd == null) return "G253原HashSet<IntVec3>.Add(IntVec3)缺失（负对照宿主成员）";

            // ★ 锚点①：Notify_CellDelta(CellRect) 内 List<CellRect>.Add 必须恰为 1。
            List<G240.Ins> body; string why;
            if (!TryDecode(NotifyRect, out body, out why)) return "G253原Notify_CellDelta(CellRect) IL 解码失败：" + why;
            if (body.Count != ExpectedNotifyRectInstr)
                return "G253原Notify_CellDelta(CellRect) 指令条数=" + body.Count + "，要求" + ExpectedNotifyRectInstr;
            int nAdd = CountCall(body, MRectListAdd, OpCodes.Call) + CountCall(body, MRectListAdd, OpCodes.Callvirt);
            if (nAdd != 1)
                return "G253原Notify_CellDelta(CellRect) 内 List<CellRect>.Add 命中数=" + nAdd + "，要求1（去重锚点）";
            int nAddRd = CountCall(body, MRectListAdd, OpCodes.Call);
            if (nAddRd != 0)
                return "G253负对照失败：Notify_CellDelta(CellRect) 内 List<CellRect>.Add 的 **call** 命中数=" + nAddRd +
                       "，要求0（原版是 callvirt ⇒ 证明该计数器能返回 0）";
            int nFldRd = CountField(body, FCellRectDeltas, OpCodes.Ldfld);
            if (nFldRd != 1)
                return "G253原Notify_CellDelta(CellRect) 内 cellRectDeltas 字段读命中数=" + nFldRd + "，要求1";

            // ★ 锚点②：GatherData 内 List<CellRect>.Clear 必须**恰为 1**（伴随集合的唯一同步点）。
            List<G240.Ins> gbody;
            if (!TryDecode(Gather, out gbody, out why)) return "G253原GatherData IL 解码失败：" + why;
            if (gbody.Count != ExpectedGatherInstr)
                return "G253原GatherData 指令条数=" + gbody.Count + "，要求" + ExpectedGatherInstr;
            int nClear = CountCall(gbody, MRectListClear, OpCodes.Call) + CountCall(gbody, MRectListClear, OpCodes.Callvirt);
            if (nClear != 1)
                return "G253原GatherData 内 List<CellRect>.Clear 命中数=" + nClear +
                       "，要求1（伴随集合唯一同步点；出现第二个清空点会让去重漏 delta）";
            int nFldG = CountField(gbody, FCellRectDeltas, OpCodes.Ldfld);
            if (nFldG != 2)
                return "G253原GatherData 内 cellRectDeltas 字段读命中数=" + nFldG +
                       "，要求2（枚举 1 + Clear 1；数目变了说明写面也变了，须重新取证）";

            // ★ 负对照①：另一个重载 Notify_CellDelta(IntVec3) 里**没有** List<CellRect>.Add
            //   （它加的是 IntVec3 列表）⇒ 证明同一个计数器在同一个类上会返回 0。
            List<G240.Ins> vbody;
            if (!TryDecode(NotifyVec, out vbody, out why)) return "G253负对照 Notify_CellDelta(IntVec3) IL 解码失败：" + why;
            if (vbody.Count != ExpectedNotifyVecInstr)
                return "G253负对照 Notify_CellDelta(IntVec3) 指令条数=" + vbody.Count + "，要求" + ExpectedNotifyVecInstr;
            int nAddVec = CountCall(vbody, MRectListAdd, OpCodes.Call) + CountCall(vbody, MRectListAdd, OpCodes.Callvirt);
            if (nAddVec != 0)
                return "G253负对照失败：Notify_CellDelta(IntVec3) 内 List<CellRect>.Add 命中数=" + nAddVec + "，要求0";

            // ★ 负对照②：IntVec3 重载里 HashSet<IntVec3>.Add 恰为 1（正向证明计数器在工作），
            //   而同一个方法里 List<CellRect>.Clear 必为 0（反向证明它能返回 0）。
            int nVecSet = CountCall(vbody, MVecSetAdd, OpCodes.Call) + CountCall(vbody, MVecSetAdd, OpCodes.Callvirt);
            if (nVecSet != 1)
                return "G253负对照失败：Notify_CellDelta(IntVec3) 内 HashSet<IntVec3>.Add 命中数=" + nVecSet +
                       "，要求1（原版已去重的对照组）";
            int nClearVec = CountCall(vbody, MRectListClear, OpCodes.Call) + CountCall(vbody, MRectListClear, OpCodes.Callvirt);
            if (nClearVec != 0)
                return "G253负对照失败：Notify_CellDelta(IntVec3) 内 List<CellRect>.Clear 命中数=" + nClearVec + "，要求0";

            return null;
        }

        // ── Prefix：重复矩形不再入列 ───────────────────────────────────────────
        [HarmonyPrefix]
        private static bool Prefix(PathFinderMapData __instance, CellRect rect)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }        // 运行时降级门：原样执行
            try
            {
                HashSet<CellRect> s = Of(__instance);
                if (s.Contains(rect)) { dupSkip++; if (meter) ModuleProbe.Hit(Slot); return false; }  // 跳过原体 = 本次 List.Add 不发生
                s.Add(rect);
                kept++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                              // 不在集合里 ⇒ 原样执行原方法
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G253.去重门/" + Gate.Desc(e));
                // fail-closed：去重失效 ⇒ 退回原版行为（多一个重复项），绝不半更新。
                return true;                              // ⚠ catch 一律放行原体，绝不 return false
            }
        }

        // ── Finalizer：与 GatherData 的 Clear 同步（方向见 ContractDescription 的不对称性说明）──
        // D0 修复（类别6）：原 Postfix 在 GatherData 原版抛异常时不执行，Pending 镜像残留
        // 上一轮矩形而误拦下轮同矩形 Notify。改 Finalizer 后成功与异常路径都恰好执行一次；
        // 原样回传 __exception ⇒ 异常照原样抛出，绝不吞异常、绝不改原版异常。
        [HarmonyFinalizer]
        private static Exception GatherDataFinalizer(PathFinderMapData __instance, Exception __exception)
        {
            if (!Gate.CanUse(State)) return __exception;
            try
            {
                HashSet<CellRect> s = Pending.GetValue(__instance, _ => new HashSet<CellRect>());
                if (s.Count > 0) { syncs++; s.Clear(); }
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G253.同步门/" + Gate.Desc(e)); } catch { }
                // 同步失败时的后果已被刻意设计成「多一次重复」而非「漏 delta」，故只记不抛。
            }
            return __exception;
        }

        public static void Clear()
        {
            calls = dupSkip = kept = syncs = faults = 0;
        }

        public static string Report()
        {
            return "G253 通知入口=" + calls + "｜重复矩形被拦下=" + dupSkip + "｜新矩形照常入列=" + kept + "｜伴随集合同步清空=" + syncs + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G253 通知入口=" + calls + "｜重复矩形被拦下=" + dupSkip +
                "｜新矩形照常入列=" + kept + "｜伴随集合同步清空=" + syncs + "｜故障=" + faults +
                "｜Notify_CellDelta(CellRect) 指令条数指纹=" + ExpectedNotifyRectInstr +
                "｜GatherData 指令条数指纹=" + ExpectedGatherInstr;
        }

        // ── IL 走步器（与 G240/G241/G252 同一份实现）──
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

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G253", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G253", e); }
            List<G240.Ins> list = new List<G240.Ins>();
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
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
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

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        private static int CountField(List<G240.Ins> body, FieldInfo want, OpCode kind)
        {
            return G240.CountField(body, want, kind);
        }
    }
}
