using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「PollutionGrid.SetPolluted 每格多重级联脏化与效果器生成，扩散类事件按格线性放大」
    //
    // 合同首句（逐字，禁写「预计提升 X%」）：
    
    //   扩散类事件按格线性放大』成本面。
    //
    // ── 1.7 宿主现场（只读 IL 实读；Assembly-CSharp.dll 1.7，2026-11-14）──
    
    
    
    
    
    
    
    
    
    
    
    //                       : List<IntVec3>::Contains(cell)  ← ★ O(n) 线性去重扫描
    //                       : List<IntVec3>::Add(cell)
    
    //   ⇒ 六项级联逐条已核（①~⑦），其中 ③ 的 9 邻格扩脏与 ★ 的线性去重扫描是两处**可消除**的成本。
    //
    
    
    
    
    
    
    //             cell + GenAdj::AdjacentCells[i] → GenGrid::InBounds → MapDrawer::SectionAt(c) → dirtyFlags |= flag
    
    //   ⇒ 8 邻格绝大多数落在中心格所在的同一 section（section 边长 17）⇒ 宿主把同一个 Section 对象的
    //     dirtyFlags 用同一个 flag OR 了 9 次（OR 幂等 ⇒ 结果不变，但每次都要一次 SectionAt）。
    //
    
    
    
    //     ⇒ **整数除法**（C# 截断向零）后 FloorToInt ⇒ 等价于 (x/17, z/17)；
    //       而 MapDrawer::SectionAt(cell) = sections[cell.x/17, cell.z/17]
    
    //
    // ── 全程序集字段实读（pollutedCellsThisTick 的全部触达面）──
    //   pollutedCellsThisTick 只被 3 个方法触碰：.ctor（建表）/ SetPolluted（Contains + Add）/ PollutionTick（读 + Clear）。
    //   ⇒ 写入者只有 SetPolluted；清空者在 PollutionTick 末尾 ⇒ 镜像可按「条数不一致即重建」自愈。
    //   SetPolluted 的调用者实测 7 个：GridsUtility::Pollute、GridsUtility::Unpollute、
    //     PollutionUtility::GrowPollutionAt、CompPollutionPump::Pump、GravshipPlacementUtility::ClearArea、
    //     PolluteRect/UnpolluteRect 的编译器闭包。
    //
    // ── 消除手段（两处，均在 SetPolluted 体内改写；不新增任何宿主改写目标）──
    //   ① 本 tick 污染表去重扫描：宿主用 List<IntVec3>.Contains 线性扫描 ⇒ 单 tick n 格批量 ⇒ O(n²)。
    //      本模块把该调用换成 HashSet 镜像的 O(1) 判存，并把同一处的 List.Add 换成镜像同步的 Add
    //      ⇒ O(n²) → O(n)。镜像与宿主 List 同生命周期；每次解析前按「条数是否相等」核对，不等即按 List 重建
    //      ⇒ 宿主在 PollutionTick 末尾 Clear 之后镜像自动作废重建，不会读到陈旧集合。
    //   ② Terrain 级联脏化的 8 邻域扩脏去重：中心 section 与 globalDirtyFlags 仍由宿主自己做
    //      （regenAdjacentCells=false ⇒ 宿主只做这两件）；8 邻域扩脏由本模块做，
    
    //      ⇒ 跳过不改变任何 section 的 dirtyFlags 与 globalDirtyFlags 最终值。
    //
    // ── 不得改变项 ──
    //   (1) SetPolluted 的可观察副作用逐项不变：BoolGrid 写入、dirty 标志、MapMeshDirty 覆盖的 section 集合、
    //       两个 CellBoolDrawer.SetDirty、WaterBodyTracker.Notify_PollutionChanged、
    //       pollutedCellsThisTick 的成员与顺序、Biotech 门与「值未变早退」；
    //   (2) MapMeshDirty 的 ProgramState 早退与 sections==null 早退语义逐条复刻；
    //   (3) 本模块不挂 MapDrawer::MapMeshDirty（现有 10 个模块共同挂载的全图最热共享方法）；
    
    
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    
    //       两者任一变化即由 Validate() 的锚点断言 Block（不装 ⇒ 原版原样）。
    //   (b) ① 的镜像常驻每图一份 HashSet（大小 = 该 tick 被污染格数），tick 末随宿主 Clear 后重建。
    //   (c) 本模块挂 Verse.PollutionGrid::SetPolluted（与 G7003 模块挂载同一方法）⇒ 须 Core.cs 共存豁免（见 report）。
    //   (d) 点名的「逐格 Spawn 污染 Effecter 挂入 effecterMaintainer 维护 45 tick」属宿主**视觉行为**本体，
    //       改数量/位置/参数即改画面 ⇒ 本模块不消除，只如实登记（见 CoveredEntries）。
    //   (e) coreclr JIT 下 transpiler 的运行期行为无人验证 ⇒ 运行期生效须由真加载器实际加载验证。
    // =====================================================================
    [LeanModule("G7010", "PollutionGrid.SetPolluted 级联脏化去重 + 本 tick 污染表 O(n²) 线性去重扫描消除", 2, HostGen.V17), HarmonyPatch]
    public static class G7010
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(417)，打点见 ContainsThisTick/AddThisTick/MapMeshDirtyDedup 三个 Transpiler 替换体（无 Gate 守卫 ⇒ Fallback 不适用；Probe.S2SlotsReady 门控）。
        private const int Slot = 416;
        public const string ContractId = "G7010.D1.5.00055.pollution-setpolluted-cascade-dedup.v1";

        public const string ContractDescription =
            "本模块消除『PollutionGrid.SetPolluted 每格多重级联脏化与效果器生成、扩散类事件按格线性放大』成本面。\n" +
            "How（两处，均在 SetPolluted 体内改写，不新增任何宿主改写目标）\n" +
            "  ① 本 tick 污染表去重扫描：宿主用 List<IntVec3>.Contains 做线性去重 ⇒ 单 tick n 格批量 ⇒ O(n²)。\n" +
            "     本模块把该调用换成 HashSet 镜像的 O(1) 判存（镜像与宿主 List 同生命周期，每次解析前按条数核对并重建），\n" +
            "     并把同一处的 List.Add 换成镜像同步的 Add ⇒ O(n²) → O(n)。\n" +
            "  ② Terrain 级联脏化的 8 邻域扩脏去重：宿主 MapMeshDirty(cell, Terrain, regenAdjacentCells:true, false)\n" +
            "     对「中心格 + 8 个界内邻格」各调一次 SectionAt 并 OR 同一个 flag；8 个邻格绝大多数落在中心格所在的\n" +
            "     同一 section（section 边长 17）⇒ 宿主把同一个 Section 对象的 dirtyFlags OR 了 9 次。\n" +
            "     本模块把该调用换成等价的去重版：中心 section 与 globalDirtyFlags 仍由宿主自己做（regenAdjacentCells=false），\n" +
            "     8 邻域扩脏由本模块做，但**与中心格同 section 下标**的邻格跳过——\n" +
            "     宿主 SectionAt(c) 取的是 sections[c.x/17, c.z/17]，与中心格同下标 ⇒ 必是同一个 Section 对象 ⇒\n" +
            "     宿主那一次 OR 是幂等的 ⇒ 跳过不改变任何 section 的 dirtyFlags 与 globalDirtyFlags 最终值。\n" +
            "Why 等价\n" +
            "  ① 镜像存的就是宿主 List 的成员集合，判存结果与 List.Contains 逐格比较同结果（IntVec3 相等语义同为 x/z）；\n" +
            "     镜像与 List 条数不一致（宿主在 PollutionTick 末尾 Clear）⇒ 立刻按 List 重建 ⇒ 不会读到陈旧集合。\n" +
            "  ② section 去重的判据是**数组下标相同**（而非 botLeft 之类可漂移的量）⇒ 同下标必同对象 ⇒ 跳过的 OR 必是幂等 OR。\n" +
            "不得改变：SetPolluted 的全部可观察副作用（BoolGrid 写入、dirty 标志、MapMeshDirty 覆盖的 section 集合、\n" +
            "  两个 CellBoolDrawer.SetDirty、WaterBodyTracker.Notify_PollutionChanged、pollutedCellsThisTick 的成员与顺序、\n" +
            "  Biotech 门与「值未变早退」）；MapMeshDirty 的 ProgramState/sections 早退语义逐条复刻。\n" +
            "残留差异（behavior_risk = MEDIUM）：② 依赖宿主 SectionCoordsAt 的下标公式与公开常量 Section.Size（=17），\n" +
            "  两者任一变化即由 Validate 锚点断言 Block；① 镜像常驻每图一份 HashSet（随 tick 末 Clear 重建）；\n" +
            "  与 G7003 模块同挂 PollutionGrid::SetPolluted ⇒ 须共存豁免；点名的逐格效果器生成属视觉行为本体，不消除；\n" +
            "  JIT 未实机验证。\n" +
            "边界： D1.5 施工分片-A2 的产物；未编译、未部署、未入账（编译与四道验证由上层统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00055（= DD25）—— 覆盖范围：\n" +
            "  成本本体 = Verse.PollutionGrid::SetPolluted(IntVec3,bool,bool)（codeSize=225 / insns=80）体内的：\n" +
            "  ① 「以 pollutedCellsThisTick.Contains 线性扫描去重」⇒ 单 tick 批量 n 格时 O(n²)；\n" +
            "  ② 「MapMeshDirty(Terrain, regenAdjacentCells:true)（9 邻格 section 扩脏）」中同一 section 被重复 OR 的部分。\n" +
            "  消除：① 的 Contains 调用在读侧**归零**（换为 HashSet 镜像 O(1) 判存）；\n" +
            "        ② 的 8 邻域 SectionAt 调用在同 section 的格上**归零**（同下标跳过）。\n" +
            "【点名方法 · 不作为改写目标者及依据】\n" +
            "  Verse.MapDrawer::MapMeshDirty()（1.7 侧两重载：2 参 codeSize=50 / 4 参 codeSize=294）：\n" +
            "    本模块**不挂**该方法（它是全图最热共享方法，现有 10 个模块共同挂载）；改写只发生在 SetPolluted 体内的**调用点**，\n" +
            "    不新增改写目标 ⇒ 改写面不扩大。被点名的 MapMeshDirty 成本面在 SetPolluted 这一条路径上被 ② 覆盖。\n" +
            "  Verse.PollutionGrid::PollutionTick()（codeSize=267 / insns=89）：\n" +
            "    本模块**不挂**。其体内与本条目相关的两块均不可由本模块消除：\n" +
            "    (a)「对当 tick 污染格逐格 Spawn 污染 Effecter 挂入 effecterMaintainer 维护 45 tick」= 每污染格一次效果器生成，\n" +
            "       属宿主**视觉行为**本体（改数量/位置/参数即改画面）⇒ 不可消除，只能如实登记为残留；\n" +
            "    (b)「dirty 时还取 TotalPollutionPercent 写回世界瓦片」= DD26 / D1.5#00057 的点名面（LINQ 全图扫描）\n" +
            "       ⇒ 属 G7011 模块的面，本模块**不得挂**。\n" +
            "    另：该方法同时是 D1.5#00057 的点名方法 ⇒ 挂它必然与 G7011 模块相撞（事实已写进 report，交上层确认）。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsSetPolluted = 225;
        private const int InsSetPolluted = 80;
        private const int CsMapMeshDirty4 = 294;
        private const int InsMapMeshDirty4 = 118;
        private const int CsSectionCoordsAt = 36;
        private const int InsSectionCoordsAt = 14;
        private const int SmallScanLimit = 16;
        // section 边长：取宿主公开常量 Verse.Section.Size（1.7 实测 = 17）。
        
        private static readonly int SectionSize = Section.Size;
        private const string SyntheticMember = "SetPolluted_G7010_SYNTHETIC_zzz";

        private static MethodInfo mSetPolluted, mMapMeshDirty4, mSectionCoordsAt;
        private static MethodInfo miContainsThisTick, miAddThisTick, miMapMeshDirtyDedup;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long rewrites, dedupSkips, hostDelegates, rebuilds, faults;

        // ── 本 tick 污染表镜像（与宿主 List 同生命周期；条数不一致即重建）──
        private static readonly ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>> s_mirrors =
            new ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>>();

        private static readonly ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>>.CreateValueCallback s_newMirror =
            delegate(List<IntVec3> key) { return new HashSet<IntVec3>(); };

        public static void Bind(ModuleState state) { State = state; }

        // ── 类级目标绑定（本模块只有一个目标；转译器据此绑定到 SetPolluted）──
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Targets（冲突探针按本方法枚举真实补丁目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mSetPolluted = AccessTools.Method(typeof(PollutionGrid), "SetPolluted", new Type[] { typeof(IntVec3), typeof(bool), typeof(bool) });
            if (mSetPolluted != null) list.Add(mSetPolluted);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                mMapMeshDirty4 = AccessTools.Method(typeof(MapDrawer), "MapMeshDirty",
                    new Type[] { typeof(IntVec3), typeof(ulong), typeof(bool), typeof(bool) });
                mSectionCoordsAt = AccessTools.Method(typeof(MapDrawer), "SectionCoordsAt", new Type[] { typeof(IntVec3) });
                miContainsThisTick = AccessTools.Method(typeof(G7010), "ContainsThisTick",
                    new Type[] { typeof(List<IntVec3>), typeof(IntVec3) });
                miAddThisTick = AccessTools.Method(typeof(G7010), "AddThisTick",
                    new Type[] { typeof(List<IntVec3>), typeof(IntVec3) });
                miMapMeshDirtyDedup = AccessTools.Method(typeof(G7010), "MapMeshDirtyDedup",
                    new Type[] { typeof(MapDrawer), typeof(IntVec3), typeof(ulong), typeof(bool), typeof(bool) });
                if (mSetPolluted == null || mMapMeshDirty4 == null || mSectionCoordsAt == null ||
                    miContainsThisTick == null || miAddThisTick == null || miMapMeshDirtyDedup == null)
                {
                    resolveDiagnostic = "成员缺失（SetPolluted / MapMeshDirty(4参) / SectionCoordsAt / 本模块三个替换方法）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        // ── ① 本 tick 污染表：O(1) 判存 ──
        public static bool ContainsThisTick(List<IntVec3> cells, IntVec3 cell)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (cells == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                int n = cells.Count;
                if (n <= SmallScanLimit)
                {
                    // 小规模直接线性扫（与宿主 List.Contains 同复杂度，常数更小 ⇒ 不引入查表开销）
                    for (int i = 0; i < n; i++) if (cells[i] == cell) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }
                HashSet<IntVec3> mirror = MirrorOf(cells);
                if (mirror.Count != n) { RebuildMirror(cells, mirror); rebuilds++; }
                if (meter) ModuleProbe.Hit(Slot);
                return mirror.Contains(cell);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7010.判存/" + Gate.Desc(e));
                throw;   // ★ 与宿主同：宿主此处抛异常，本模块原样外抛，不吞不改
            }
        }

        // ── ① 本 tick 污染表：镜像同步写入 ──
        public static void AddThisTick(List<IntVec3> cells, IntVec3 cell)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (cells == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                cells.Add(cell);
                HashSet<IntVec3> mirror = MirrorOf(cells);
                if (mirror.Count == cells.Count - 1) mirror.Add(cell);
                else { RebuildMirror(cells, mirror); rebuilds++; }
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7010.写入/" + Gate.Desc(e));
                throw;   // ★ 与宿主同：宿主此处抛异常，本模块原样外抛，不吞不改
            }
        }

        private static HashSet<IntVec3> MirrorOf(List<IntVec3> cells)
        {
            // GetValue 对非 null 键必返回非 null 值（缺失时用 s_newMirror 现建）⇒ 无需二次兜底
            return s_mirrors.GetValue(cells, s_newMirror);
        }

        private static void RebuildMirror(List<IntVec3> cells, HashSet<IntVec3> mirror)
        {
            mirror.Clear();
            int n = cells.Count;
            for (int i = 0; i < n; i++) mirror.Add(cells[i]);
        }

        
        public static void MapMeshDirtyDedup(MapDrawer drawer, IntVec3 cell, ulong flag, bool regenAdjacent, bool alsoSections)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (drawer == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!regenAdjacent || alsoSections)
            {
                // 无邻域扩脏（或宿主还要做 3×3 邻接 section 扩脏）⇒ 原样交给宿主
                drawer.MapMeshDirty(cell, flag, regenAdjacent, alsoSections);
                hostDelegates++;
                if (meter) ModuleProbe.Miss(Slot);
                return;
            }
            if (Current.ProgramState != ProgramState.Playing)
            {
                // 宿主在非 Playing 态早退 ⇒ 原样交给宿主（由它早退）
                drawer.MapMeshDirty(cell, flag, regenAdjacent, alsoSections);
                hostDelegates++;
                if (meter) ModuleProbe.Miss(Slot);
                return;
            }
            Section center;
            try { center = drawer.SectionAt(cell); }
            catch (NullReferenceException)
            {
                // sections == null ⇒ 宿主早退 ⇒ 原样交给宿主（由它早退）
                drawer.MapMeshDirty(cell, flag, regenAdjacent, alsoSections);
                hostDelegates++;
                if (meter) ModuleProbe.Miss(Slot);
                return;
            }
            if (center == null || center.map == null)
            {
                drawer.MapMeshDirty(cell, flag, regenAdjacent, alsoSections);
                hostDelegates++;
                if (meter) ModuleProbe.Miss(Slot);
                return;
            }
            Map map = center.map;

            // ① 中心 section + globalDirtyFlags：仍由宿主自己做（regenAdjacentCells=false ⇒ 宿主只做这两件）
            drawer.MapMeshDirty(cell, flag, false, false);

            // ② 8 邻域扩脏：宿主对每个界内邻格调 SectionAt(c) 并 OR 同一 flag。
            
            //    ⇒ 宿主那一次 OR 落在同一对象上、幂等 ⇒ 跳过不改变任何 dirtyFlags 最终值。
            IntVec3[] adj = GenAdj.AdjacentCells;
            if (adj == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            int lim = adj.Length < 8 ? adj.Length : 8;
            int size = SectionSize;
            int cx = cell.x / size;
            int cz = cell.z / size;
            for (int i = 0; i < lim; i++)
            {
                IntVec3 c = cell + adj[i];
                if (!GenGrid.InBounds(c, map)) continue;
                if (c.x / size == cx && c.z / size == cz) { dedupSkips++; continue; }
                Section sn = drawer.SectionAt(c);
                if (sn == null) continue;
                sn.dirtyFlags |= flag;
            }
            if (meter) ModuleProbe.Hit(Slot);
        }

        // ── Transpiler：只改写 SetPolluted 体内那三类调用点 ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // D0 修复(类别5, MEDIUM): 先 IL.Copy 快照备份, 只改副本; 两遍判定全过后才统一落改写,
            // 锚点不符/catch 一律返回未改备份, 禁就地改写入参(防别名混合流)。
            List<CodeInstruction> backup = IL.Copy(instructions);
            List<CodeInstruction> body = IL.Copy(backup);
            if (State != null && State.Blocked) return backup;
            if (!EnsureResolved()) return backup;
            try
            {
                int nContains = 0, nAdd = 0, nMesh = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb == null) continue;
                    if (IsListCall(mb, "Contains")) nContains++;
                    else if (IsListCall(mb, "Add")) nAdd++;
                    else if (IsMapMeshDirty4(mb)) nMesh++;
                }
                // 判据四重：Contains 恰 1 + Add 恰 1 + 四参 MapMeshDirty 恰 2 ⇒ 缺一即原样放行
                if (nContains != 1 || nAdd != 1 || nMesh != 2) return backup;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb == null) continue;
                    if (IsListCall(mb, "Contains"))
                    {
                        body[i].opcode = OpCodes.Call;   
                        body[i].operand = miContainsThisTick;
                        rewrites++;
                    }
                    else if (IsListCall(mb, "Add"))
                    {
                        body[i].opcode = OpCodes.Call;
                        body[i].operand = miAddThisTick;
                        rewrites++;
                    }
                    else if (IsMapMeshDirty4(mb))
                    {
                        body[i].opcode = OpCodes.Call;
                        body[i].operand = miMapMeshDirtyDedup;
                        rewrites++;
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7010.改写/" + Gate.Desc(e));
                return backup;   // 失败返回未改副本, 绝不返回混合流
            }
            return body;
        }

        private static bool IsListCall(MethodBase mb, string name)
        {
            if (mb == null || mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null || dt.Name != "List" + (char)96 + "1") return false;
            try
            {
                Type[] ga = ((MethodInfo)mb).GetGenericArguments();
                return ga.Length == 1 && ga[0] == typeof(IntVec3);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7010", e); return false; }
        }

        private static bool IsMapMeshDirty4(MethodBase mb)
        {
            if (mb == null || mb.Name != "MapMeshDirty") return false;
            if (mb.DeclaringType != typeof(MapDrawer)) return false;
            return mb.GetParameters().Length == 4;
        }

        // ── Validate：锚点断言；任一不符即 Block（不装 ⇒ 原版原样）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7010要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7010仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G7010 anchor fail: Targets()=" + tg.Length + "，要求1（SetPolluted）";
            if (!EnsureResolved()) return "G7010 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mSetPolluted) != CsSetPolluted)
                return "G7010 anchor fail: SetPolluted codeSize=" + S062IlScan.CodeSize(mSetPolluted) + "，要求" + CsSetPolluted + "，Block.";
            if (S062IlScan.CountInstructions(mSetPolluted) != InsSetPolluted)
                return "G7010 anchor fail: SetPolluted 指令数=" + S062IlScan.CountInstructions(mSetPolluted) + "，要求" + InsSetPolluted + "，Block.";

            // 改写面断言：体内恰 1 条 List::Contains、1 条 List::Add、2 条四参 MapMeshDirty。
            if (S062IlScan.CountCall(mSetPolluted, "Contains", "List") != 1)
                return "G7010 anchor fail: SetPolluted 体内 List::Contains≠1，Block.";
            if (S062IlScan.CountCall(mSetPolluted, "Add", "List") != 1)
                return "G7010 anchor fail: SetPolluted 体内 List::Add≠1，Block.";
            if (S062IlScan.CountCall(mSetPolluted, "MapMeshDirty", "MapDrawer") != 2)
                return "G7010 anchor fail: SetPolluted 体内 MapMeshDirty≠2，Block.";
            if (S062IlScan.CountField(mSetPolluted, "pollutedCellsThisTick", "PollutionGrid") != 2)
                return "G7010 anchor fail: SetPolluted 体内 pollutedCellsThisTick 触达数≠2，Block.";
            if (S062IlScan.CountCall(mSetPolluted, "Notify_PollutionChanged", "WaterBodyTracker") != 1)
                return "G7010 anchor fail: SetPolluted 体内 Notify_PollutionChanged≠1，Block.";
            if (S062IlScan.CountCall(mSetPolluted, "SetDirty", "CellBoolDrawer") != 2)
                return "G7010 anchor fail: SetPolluted 体内 CellBoolDrawer::SetDirty≠2，Block.";
            if (S062IlScan.CountField(mSetPolluted, "dirty", "PollutionGrid") != 1)
                return "G7010 anchor fail: SetPolluted 体内 dirty 触达数≠1，Block.";

            // 宿主 MapMeshDirty(4参) 形状断言：中心 1 次 SectionAt + 邻域循环 1 次 SectionAt、InBounds 恰 1、
            // dirtyFlags 触达恰 2、globalDirtyFlags 触达恰 1。
            if (S062IlScan.CodeSize(mMapMeshDirty4) != CsMapMeshDirty4)
                return "G7010 anchor fail: MapMeshDirty(4参) codeSize=" + S062IlScan.CodeSize(mMapMeshDirty4) + "，要求" + CsMapMeshDirty4 + "，Block.";
            if (S062IlScan.CountInstructions(mMapMeshDirty4) != InsMapMeshDirty4)
                return "G7010 anchor fail: MapMeshDirty(4参) 指令数=" + S062IlScan.CountInstructions(mMapMeshDirty4) + "，要求" + InsMapMeshDirty4 + "，Block.";
            if (S062IlScan.CountCall(mMapMeshDirty4, "SectionAt", "MapDrawer") != 2)
                return "G7010 anchor fail: MapMeshDirty(4参) 体内 SectionAt≠2（中心+邻域），Block.";
            if (S062IlScan.CountCall(mMapMeshDirty4, "InBounds", "GenGrid") != 1)
                return "G7010 anchor fail: MapMeshDirty(4参) 体内 InBounds≠1，Block.";
            
            //     ⇒ 中心 section 2 条（读+写）+ 邻域循环 2 条（读+写）+ 3×3 邻接 section 分支 2 条（读+写）= 6
            if (S062IlScan.CountField(mMapMeshDirty4, "dirtyFlags", "Section") != 6)
                return "G7010 anchor fail: MapMeshDirty(4参) 体内 Section::dirtyFlags 触达≠6，Block.";
            if (S062IlScan.CountField(mMapMeshDirty4, "globalDirtyFlags", "MapDrawer") != 2)
                return "G7010 anchor fail: MapMeshDirty(4参) 体内 globalDirtyFlags 触达≠2，Block.";

            
            if (S062IlScan.CodeSize(mSectionCoordsAt) != CsSectionCoordsAt)
                return "G7010 anchor fail: SectionCoordsAt codeSize=" + S062IlScan.CodeSize(mSectionCoordsAt) + "，要求" + CsSectionCoordsAt + "，Block.";
            if (S062IlScan.CountInstructions(mSectionCoordsAt) != InsSectionCoordsAt)
                return "G7010 anchor fail: SectionCoordsAt 指令数=" + S062IlScan.CountInstructions(mSectionCoordsAt) + "，要求" + InsSectionCoordsAt + "，Block.";
            if (S062IlScan.CountOp(mSectionCoordsAt, "div") != 2)
                return "G7010 anchor fail: SectionCoordsAt 体内 div≠2（整数除法面变了），Block.";
            if (S062IlScan.CountCall(mSectionCoordsAt, "FloorToInt", "Mathf") != 2)
                return "G7010 anchor fail: SectionCoordsAt 体内 Mathf::FloorToInt≠2，Block.";
            if (SectionSize != 17)
                return "G7010 anchor fail: Verse.Section.Size≠17，Block.";

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(PollutionGrid), SyntheticMember, new Type[0]) != null)
                return "G7010 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            rewrites = dedupSkips = hostDelegates = rebuilds = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7010 改写点=" + rewrites + "｜同section跳过=" + dedupSkips +
                   "｜原样转交宿主=" + hostDelegates + "｜镜像重建=" + rebuilds +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7010 改写点=" + rewrites + "｜同section跳过=" + dedupSkips + "｜原样转交宿主=" + hostDelegates +
                   "｜镜像重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }

        // 【需上层登记】（施工分片不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7010", typeof(G7010), nameof(G7010.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7010.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免要求（本模块与 G7003 模块同挂 PollutionGrid::SetPolluted）：
        
        //       "Verse.PollutionGrid::SetPolluted(Verse.IntVec3,bool,bool)" }, "<共存依据>"),
        //     共存依据：G7003 在该方法上只有 Postfix（读 CellBoolDrawer 状态并把脏格上报到自有簿记），
        //       G7010 在该方法上只有 Transpiler（把 List::Contains/Add 与四参 MapMeshDirty 的**调用点**换成等价实现）；
        //       G7010 不改 CellBoolDrawer 状态、不改 grid 布尔值、不改 dirty 标志 ⇒ 与 G7003 的读集互不相交。
        //  4) behavior_risk = MEDIUM（见 BehaviorRisk 常量）。
    }
}
