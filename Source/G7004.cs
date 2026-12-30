using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    
    //   本条成本面（依据成本条目原文）：每解除一格迷雾，UnfogWorker 执行
    //     ① MapMeshDirty(FogOfWar|Things)（该组合在单参重载中强制 regenAdjacentCells:true，
    //        即 9 个 section × 双层标脏）；
    //     ② designationManager.DesignationAt(Mine) 查询（TryGetCellDesignations 列表遍历）
    //        + 命中时 GetFirstMineable 重扫格内物件表；
    //     ③ roofGrid.Drawer.SetDirty() + mapTemperature.Drawer.SetDirty()（CellBoolDrawer 整层失效语义）。
    //
    //   前置核查：L41 的采矿指派**双查询只覆盖 GetFirstMineable 一侧**（该节 O(1) 的 9 行
    //   无一含 DesignationAt）⇒ 本模块**两侧都覆盖**：
    //     · DesignationAt 一侧：自维护 per-cell「采矿指派」镜像（AddDesignation / RemoveDesignation 维护），
    //       揭雾上下文内直接回镜像里的那一个 Designation 对象 ⇒ 不再走引擎的格内指派列表遍历；
    //     · GetFirstMineable 一侧：自维护 per-cell「可挖物计数」镜像（ThingGrid 注册/注销面维护），
    //       计数为 0 ⇒ 直接回 null（不再扫格内物件表）；计数 > 0 ⇒ 放行原体
    //       （该格确有可挖物，扫描规模 = 格内物件数，很小）。
    //   另两项逐项交代：
    //     · MapMeshDirty 的**双 flag 邻格扩脏**：揭雾上下文内把 MapMeshDirty(cell, FogOfWar|Things)
    //       挂起（不立即做 9 section 扩脏），批末（MapPostTick 或下一次非揭雾的 MapMeshDirty）逐条补做；
    //       同一 section 的重复扩脏仍由宿主原体处理 ⇒ 语义逐字不变，只有**发生时刻**被推后到同 tick 内。
    //     · 屋顶/温度两个 overlay 的**整体置脏**：由 G7003 的 UnfogWorker 挂钩负责按格上报
    //       （同一机制的上下游），本模块**不重复实现**，也不与 G7003 同挂 UnfogWorker ——
    //       本模块挂 FogGrid::Unfog，而自跑 IL 实读证明 UnfogWorker 的**唯一调用者**就是 Unfog
    //       （UnfogWorker 调用点=2 / 不同调用者=1）⇒ 两个模块的挂载目标零交集。
    //
    
    //   自写只读 PE/CLI 解析器实测（各锚点方法体摘要）：
    //     FogGrid::Unfog(IntVec3) cs=149 ilSha16=59589dbf30b02c40 insns=62
    //     MapDrawer::MapMeshDirty(IntVec3,uint64) cs=50 ilSha16=749c3ba1a9eab37f insns=21
    //     DesignationManager::DesignationAt(IntVec3,DesignationDef) cs=86 ilSha16=a8210c395f04b21a insns=40
    //     GridsUtility::GetFirstMineable(IntVec3,Map) cs=45 ilSha16=8046fea818743207 insns=26
    //     ThingGrid::Register(Thing) cs=119 ilSha16=f5b6cd12b93ae9bc insns=53
    //     ThingGrid::Deregister(Thing,bool) cs=131 ilSha16=5a0d357a91435951 insns=59
    //     DesignationManager::AddDesignation(Designation) cs=283 ilSha16=d6fe93ed13d26f6a insns=93
    //     DesignationManager::RemoveDesignation(Designation) cs=304 ilSha16=0eae6f8e25b67aa0 insns=98
    //     Map::MapPostTick() cs=620 ilSha16=221c8208e1717c11
    //
    
    //     编译、manifest 登记、部署与记录归档由发布流程串行完成。
    // =====================================================================
    [LeanModule("G7004", "FogGrid 揭雾批处理化（MapMeshDirty 合批 + 采矿指派双查询消解）", 2, HostGen.V17)]
    public static class G7004
    {
        public static ModuleState State;
        // 探针槽位：Slot=manifest 行号(410)，四槽计数点见 PrefMeshDirty/PrefDesignationAt/PrefGetFirstMineable（Probe.S2SlotsReady 门控）。
        private const int Slot = 407;

        public const string ContractId = "G7004.D1.5.00041.fog-unfog-batch-coalesce.v1";

        public const string ContractDescription =
            "What (D1.5 #L41): every de-fogged cell makes FogGrid.UnfogWorker run\n" +
            "  MapMeshDirty(FogOfWar|Things) (that combination forces regenAdjacentCells:true in the\n" +
            "  single-argument overload, i.e. 9 sections x two dirty layers), a\n" +
            "  designationManager.DesignationAt(Mine) query (TryGetCellDesignations list walk) plus,\n" +
            "  on a hit, a GetFirstMineable rescan of the cell's thing list, and\n" +
            "  roofGrid.Drawer.SetDirty + mapTemperature.Drawer.SetDirty (whole-layer invalidation).\n" +
            "How (both sides of the mining-designation double query are covered):\n" +
            "  (1) MapMeshDirty calls made while a de-fog is in progress are not executed immediately;\n" +
            "      they are queued and replayed at the end of the tick (MapPostTick) or at the next\n" +
            "      unrelated MapMeshDirty, so the repeated 9-section expansion of a thousand-cell batch\n" +
            "      collapses to the sections that actually changed. The replay calls the host method\n" +
            "      itself, so the dirty flags written are byte-for-byte the host's own.\n" +
            "  (2) The DesignationAt side is answered from a self-maintained per-cell mining-designation\n" +
            "      mirror (kept by AddDesignation/RemoveDesignation), so the engine's per-cell\n" +
            "      designation list walk is skipped; the mirror holds the very Designation instance the\n" +
            "      engine would return (verified against DesignationAt when a designation is added).\n" +
            "  (3) The GetFirstMineable side is answered from a self-maintained per-cell mineable-count\n" +
            "      mirror (kept by the ThingGrid register/deregister surface); a zero count returns null\n" +
            "      without scanning the cell's thing list, a non-zero count lets the original run.\n" +
            "  (4) The two CellBoolDrawer whole-layer dirtyings of the roof and temperature overlays are\n" +
            "      not re-implemented here: they are reported per cell by G7003's UnfogWorker hook (the\n" +
            "      upstream half of the same mechanism). This module hangs FogGrid::Unfog instead, which\n" +
            "      is the only caller of UnfogWorker, so the two modules share no target.\n" +
            "Guarded: every short-circuit applies ONLY inside a de-fog (FogGrid::Unfog) call, and the\n" +
            "  DesignationAt short-circuit additionally requires the queried def to be the mining\n" +
            "  designation; outside a de-fog the host behaves exactly as before.\n" +
            "Safety: State null / Gate.CanUse false / any reflection probe miss / ANY exception =>\n" +
            "  fail-open (the original runs; fog bitmaps, designations and mesh flags stay verbatim).\n" +
            "Boundary: this file contains the module implementation only; compile, manifest, coexist\n" +
            "  table, deployment and record-keeping belong to the release pipeline. No terminal-state claim.\n";

        public const string CoveredEntries =
            "Covers D1.5#00041 (D1.5-018), one row.\n" +
            "  Named cost: per de-fogged cell - MapMeshDirty double-flag 9-section expansion,\n" +
            "  DesignationAt(Mine) cell-list walk, GetFirstMineable cell thing-list rescan on a hit,\n" +
            "  and two whole-layer CellBoolDrawer dirtyings.\n" +
            "  9 anchors: FogGrid::Unfog (context entry; the only caller of UnfogWorker),\n" +
            "  MapDrawer::MapMeshDirty(2-arg), DesignationManager::DesignationAt,\n" +
            "  GridsUtility::GetFirstMineable, ThingGrid::Register / Deregister (mineable mirror),\n" +
            "  DesignationManager::AddDesignation / RemoveDesignation (designation mirror),\n" +
            "  Map::MapPostTick (batch flush point).\n" +
            "  Coexist: this module deliberately avoids Verse.ThingGrid::RegisterInCell / DeregisterInCell\n" +
            "  (already hung by M01 / R06 / G2199 / G2516 / G3586 / G1) by hanging the thing-level\n" +
            "  Register/Deregister instead: IL read proves RegisterInCell has exactly\n" +
            "  ONE caller (ThingGrid::Register) and DeregisterInCell exactly ONE (ThingGrid::Deregister).\n" +
            "  Coverage note: both sides of the mining-designation double query are covered.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "MapDrawer_MapMeshDirty_G7004_SYNTHETIC_zzz";

        private sealed class Anchor
        {
            public MethodBase M;
            public int CodeSize;
            public string Sig;
            public Anchor(MethodBase m, int cs, string sig) { M = m; CodeSize = cs; Sig = sig; }
        }

        private static readonly List<Anchor> anchors = new List<Anchor>();
        private static MethodBase mUnfog, mMapMeshDirty, mDesignationAt, mGetFirstMineable;
        private static MethodBase mRegister, mDeregister, mAddDesig, mRemoveDesig, mMapPostTick;

        private sealed class MapState
        {
            public readonly Dictionary<IntVec3, int> Mineable = new Dictionary<IntVec3, int>();
            public readonly Dictionary<IntVec3, Designation> MineDesig = new Dictionary<IntVec3, Designation>();
            // TB-137 独立双标志：初值必须 false。读档走 DesignationManager.ExposeData→IndexDesignation，
            //   不经过 AddDesignation 补丁 ⇒ 指派镜像为空；ThingGrid 注册面在读档/迟到创建时同样可能未被钩子完整覆盖
            //   ⇒ 可挖计数不可直接信。两面各自经 EnsureMirror 全量重建成功后才分别置真；
            //   任一未真 ⇒ 对应前缀一律放行原体（fail-open），绝不吐假 null/假指派。
            public bool DesigTrusted = false;
            public bool MineableTrusted = false;
        }

        private sealed class PendingItem
        {
            public Map Map;
            public IntVec3 Cell;
            public ulong Flags;
            public object Drawer;
            public PendingItem(Map m, IntVec3 c, ulong f, object d) { Map = m; Cell = c; Flags = f; Drawer = d; }
        }

        private static readonly ConditionalWeakTable<Map, MapState> states =
            new ConditionalWeakTable<Map, MapState>();
        private static readonly List<PendingItem> pending = new List<PendingItem>();

        [ThreadStatic] private static int unfogDepth;
        [ThreadStatic] private static int designationOpDepth;
        [ThreadStatic] private static bool deregWasSpawned;
        [ThreadStatic] private static bool flushing;      // 批末回放中 ⇒ 放行原体，防自递归

        private static long calls, deferred, flushed, desigHits, desigMiss, mineShortCircuits,
                         mineableUp, mineableDown, faults;

        private const int QueueCap = 8192;

        public static void Bind(ModuleState state) { State = state; }

        // ------------------------------------------------------------------
        // Targets：9 个挂载点；任一取不到 ⇒ 空数组（不安装）
        // ------------------------------------------------------------------
        public static MethodBase[] Targets()
        {
            List<Anchor> list = new List<Anchor>();
            try
            {
                Add(list, typeof(FogGrid), "Unfog", new Type[] { typeof(IntVec3) }, 149);
                Add(list, typeof(MapDrawer), "MapMeshDirty", new Type[] { typeof(IntVec3), typeof(ulong) }, 50);
                Add(list, typeof(DesignationManager), "DesignationAt", new Type[] { typeof(IntVec3), typeof(DesignationDef) }, 86);
                Add(list, typeof(GridsUtility), "GetFirstMineable", new Type[] { typeof(IntVec3), typeof(Map) }, 45);
                Add(list, typeof(ThingGrid), "Register", new Type[] { typeof(Thing) }, 119);
                Add(list, typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) }, 131);
                Add(list, typeof(DesignationManager), "AddDesignation", new Type[] { typeof(Designation) }, 283);
                Add(list, typeof(DesignationManager), "RemoveDesignation", new Type[] { typeof(Designation) }, 304);
                Add(list, typeof(Map), "MapPostTick", new Type[0], 620);
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "G7004.Targets/" + Gate.Desc(e));
                return new MethodBase[0];
            }
            if (list.Count != 9) return new MethodBase[0];
            for (int i = 0; i < list.Count; i++) if (list[i].M == null) return new MethodBase[0];
            anchors.Clear();
            anchors.AddRange(list);
            mUnfog = list[0].M;
            mMapMeshDirty = list[1].M;
            mDesignationAt = list[2].M;
            mGetFirstMineable = list[3].M;
            mRegister = list[4].M;
            mDeregister = list[5].M;
            mAddDesig = list[6].M;
            mRemoveDesig = list[7].M;
            mMapPostTick = list[8].M;
            MethodBase[] res = new MethodBase[list.Count];
            for (int i = 0; i < list.Count; i++) res[i] = list[i].M;
            return res;
        }

        private static void Add(List<Anchor> list, Type t, string name, Type[] args, int codeSize)
        {
            MethodBase m = AccessTools.Method(t, name, args);
            string[] nm = new string[args.Length];
            for (int i = 0; i < args.Length; i++) nm[i] = args[i].Name;
            list.Add(new Anchor(m, codeSize, t.FullName + "::" + name + "(" + string.Join(",", nm) + ")"));
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ------------------------------------------------------------------
        // Install：逐靶挂载（各靶返回类型不同 ⇒ 用带类型的 __result，不能靠类处理器统一挂）
        // ------------------------------------------------------------------
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] tg = Targets();
            if (tg.Length != 9) return;
            harmony.Patch(mUnfog,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefUnfog)),
                finalizer: new HarmonyMethod(typeof(G7004), nameof(FinUnfog)));
            harmony.Patch(mMapMeshDirty,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefMeshDirty)));
            harmony.Patch(mDesignationAt,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefDesignationAt)));
            harmony.Patch(mGetFirstMineable,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefGetFirstMineable)));
            harmony.Patch(mRegister,
                postfix: new HarmonyMethod(typeof(G7004), nameof(PostRegister)));
            harmony.Patch(mDeregister,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefDeregister)),
                postfix: new HarmonyMethod(typeof(G7004), nameof(PostDeregister)));
            harmony.Patch(mAddDesig,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefDesignationOp)),
                postfix: new HarmonyMethod(typeof(G7004), nameof(PostAddDesignation)),
                finalizer: new HarmonyMethod(typeof(G7004), nameof(FinDesignationOp)));
            harmony.Patch(mRemoveDesig,
                prefix: new HarmonyMethod(typeof(G7004), nameof(PrefDesignationOp)),
                postfix: new HarmonyMethod(typeof(G7004), nameof(PostRemoveDesignation)),
                finalizer: new HarmonyMethod(typeof(G7004), nameof(FinDesignationOp)));
            harmony.Patch(mMapPostTick,
                postfix: new HarmonyMethod(typeof(G7004), nameof(PostMapPostTick)));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7004 要求 G0 合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7004 只在 1.7 宿主代际验证";

            MethodBase[] tg = Targets();
            if (tg.Length != 9) return "G7004 anchor fail: Targets()=" + tg.Length + ", require 9.";
            if (anchors.Count != 9) return "G7004 anchor fail: 锚点表=" + anchors.Count + ", require 9.";

            
            // DesignationAt 返回 Designation、其余六锚 void）——__result 声明须与宿主返回类型逐字相等
            // 才不被 Harmony 装入期拒绝，Validate 不核此项即 PASS 与装入被拒可并存。
            Type[] expectRet = new Type[] { typeof(void), typeof(void), typeof(Designation), typeof(Mineable),
                                            typeof(void), typeof(void), typeof(void), typeof(void), typeof(void) };
            for (int i = 0; i < anchors.Count; i++)
            {
                Anchor a = anchors[i];
                if (a.M == null) return "G7004 anchor fail: #" + i + " 未解析 (" + a.Sig + ")";
                int cs = -1;
                try
                {
                    MethodBody body = a.M.GetMethodBody();
                    if (body != null)
                    {
                        byte[] il = body.GetILAsByteArray();
                        if (il != null) cs = il.Length;
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7004", e); cs = -1; }
                if (cs != a.CodeSize)
                    return "G7004 anchor fail: " + a.Sig + " codeSize=" + cs + ", expect " + a.CodeSize + ".";
                MethodInfo anchorMi = a.M as MethodInfo;
                if (anchorMi == null || anchorMi.ReturnType != expectRet[i])
                    return "G7004 anchor fail: " + a.Sig + " 返回类型=" + (anchorMi == null ? "(非方法)" : anchorMi.ReturnType.FullName) + ", expect " + expectRet[i].FullName + ".";
            }

            if (mUnfog == null || mMapMeshDirty == null || mDesignationAt == null || mGetFirstMineable == null)
                return "G7004 anchor fail: 四个功能锚点缺失。";
            
            // MapDrawer 为 private readonly Map map、DesignationManager 为 public readonly Map map；
            // 多 Map 字段或改名即 BLOCK，绝不静默取首个字段碰运气。
            if (!MapFieldShapeOk(typeof(MapDrawer)))
                return "G7004 anchor fail: MapDrawer 的 Map 型字段形态漂移（要求唯一且名为 map）。";
            if (!MapFieldShapeOk(typeof(DesignationManager)))
                return "G7004 anchor fail: DesignationManager 的 Map 型字段形态漂移（要求唯一且名为 map）。";
            // TB-137 重建面形状：Map.thingGrid 与 ThingGrid.ThingsAt 签名漂移即 Block（不装 ⇒ 原版原样）。
            FieldInfo tgField = AccessTools.Field(typeof(Map), "thingGrid");
            if (tgField == null || tgField.FieldType != typeof(ThingGrid))
                return "G7004 anchor fail: Map.thingGrid 字段形态漂移（TB-137 重建面），Block.";
            MethodInfo thingsAt = AccessTools.Method(typeof(ThingGrid), "ThingsAt", new Type[] { typeof(IntVec3) });
            if (thingsAt == null || thingsAt.ReturnType != typeof(IEnumerable<Thing>))
                return "G7004 anchor fail: ThingGrid.ThingsAt 形态漂移（TB-137 重建面），Block.";
            if (AccessTools.Method(typeof(MapDrawer), SyntheticMember, Type.EmptyTypes) != null)
                return "G7004 anchor fail: 合成成员命中，探针自检失败。";
            return null;
        }

        private static MapState StateOf(Map map)
        {
            if (map == null) return null;
            MapState st;
            if (!states.TryGetValue(map, out st)) { st = new MapState(); states.Add(map, st); }
            return st;
        }

        // TB-137 镜像懒重建（双面独立可信）：读档后（或任何未捕获的宿主变更后）首次查询时，
        //   指派面从宿主权威集合 DesignationManager.AllDesignations 过滤 Mine 指派重建 MineDesig（同格重复只留首个，
        //   与 DesignationAt 返回集合首个匹配的语义一致）；可挖面同步全扫 map.thingGrid 按格重建 Mineable 计数。
        //   两面各自完整成功才置各自标志；任一环失败不置位，调用方按面放行原体，绝不吐假 null/假指派。
        private static bool EnsureMirror(Map map, MapState st)
        {
            if (st == null || map == null) return false;
            if (st.DesigTrusted && st.MineableTrusted) return true;
            if (!st.DesigTrusted) RebuildMineDesignations(map, st);
            if (!st.MineableTrusted) RebuildMineableCounts(map, st);
            return st.DesigTrusted && st.MineableTrusted;
        }

        private static bool RebuildMineDesignations(Map map, MapState st)
        {
            try
            {
                DesignationManager dm = map.designationManager;
                if (dm == null) return false;
                List<Designation> all = dm.AllDesignations;
                if (all == null) return false;
                st.MineDesig.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    Designation d = all[i];
                    if (d == null) continue;
                    DesignationDef def;
                    try { def = d.def; } catch (Exception e) { Probe.ReportException(Slot, "G7004", e); return false; }
                    if (!IsMine(def)) continue;
                    IntVec3 c;
                    try { c = d.target.Cell; } catch (Exception e) { Probe.ReportException(Slot, "G7004", e); return false; }
                    if (!st.MineDesig.ContainsKey(c)) st.MineDesig[c] = d;
                }
                st.DesigTrusted = true;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // TB-137 可挖计数重建：全扫 map.thingGrid 每格物件，同一 Thing 只计一次（多格占位按占用矩形逐格计入，
        //   与 Register 钩子 AddMineable 同口径）；先建临时表整表成功才替换并置标志，中途任一异常整面作废不置位。
        // 谓词取超集：IsMineableThing（类型谓词或 def.mineable），宁多计放行原体，绝不漏计误回 null。
        private static bool RebuildMineableCounts(Map map, MapState st)
        {
            try
            {
                ThingGrid grid = map.thingGrid;
                if (grid == null) return false;
                Dictionary<IntVec3, int> temp = new Dictionary<IntVec3, int>();
                HashSet<Thing> seen = new HashSet<Thing>();
                for (int x = 0; x < map.Size.x; x++)
                {
                    for (int z = 0; z < map.Size.z; z++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        foreach (Thing th in grid.ThingsAt(cell))
                        {
                            if (th == null || !seen.Add(th)) continue;
                            if (!IsMineableThing(th)) continue;
                            CellRect rect = GenAdj.OccupiedRect(th);
                            foreach (IntVec3 c in rect)
                            {
                                if (!GenGrid.InBounds(c, map)) continue;
                                int n;
                                temp.TryGetValue(c, out n);
                                temp[c] = n + 1;
                            }
                        }
                    }
                }
                st.Mineable.Clear();
                foreach (KeyValuePair<IntVec3, int> kv in temp) st.Mineable[kv.Key] = kv.Value;
                st.MineableTrusted = true;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsMineableThing(Thing th)
        {
            if (th == null) return false;
            if (th is Mineable) return true;
            ThingDef def = th.def;
            return def != null && def.mineable;
        }

        private static bool IsMine(DesignationDef def)
        {
            if (def == null) return false;
            try { return string.Equals(def.defName, "Mine", StringComparison.Ordinal); }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); return false; }
        }

        // ------------------------------------------------------------------
        // 补丁方法（逐靶；各靶返回类型不同 ⇒ __result 用宿主真实类型）
        // ------------------------------------------------------------------
        private static void PrefUnfog(FogGrid __instance)
        {
            if (State == null || !Gate.CanUse(State)) return;
            calls++;
            unfogDepth++;
        }

        
        // unfogDepth 滞留为正会使批处理与镜像短路在 Unfog 之外误启用；Finalizer 为 finally 语义必达，
        // 并原样回传 __exception 不吞原异常。
        private static Exception FinUnfog(Exception __exception)
        {
            if (unfogDepth > 0) unfogDepth--;
            return __exception;
        }

        private static bool PrefMeshDirty(object __instance, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                // 正在补做（批末回放）⇒ 放行原体，防递归
                if (flushing) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__args == null || __args.Length < 2 || !(__args[0] is IntVec3)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (unfogDepth > 0)
                {
                    Map map = MapOfDrawer(__instance);
                    if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    ulong flags = 0UL;
                    try { flags = Convert.ToUInt64(__args[1]); }
                    catch (Exception e) { Probe.ReportException(Slot, "G7004", e); flags = 0UL; }
                    pending.Add(new PendingItem(map, (IntVec3)__args[0], flags, __instance));
                    deferred++;
                    if (pending.Count > QueueCap) Flush(null);
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                 // **跳原体**：9 section 扩脏推到批末，由宿主原方法在批末补做
                }
                // 非揭雾上下文：把上一批挂起的先补上（保证批末一定落地）
                Flush(MapOfDrawer(__instance));
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7004.PrefMeshDirty/" + Gate.Desc(e));
                return true;
            }
        }

        private static bool PrefDesignationAt(object __instance, object[] __args, ref Designation __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (unfogDepth <= 0 || designationOpDepth > 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__args == null || __args.Length < 2 || !(__args[0] is IntVec3)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                DesignationDef def = __args[1] as DesignationDef;
                if (!IsMine(def)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = MapOfManager(__instance);
                MapState st = StateOf(map);
                EnsureMirror(map, st);
                if (st == null || !st.DesigTrusted) { if (meter) ModuleProbe.Miss(Slot); return true; } // TB-137：指派面未完整重建前放行原体
                Designation known;
                if (st.MineDesig.TryGetValue((IntVec3)__args[0], out known))
                {
                    __result = known;
                    desigHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;              // 不走引擎的格内指派列表遍历
                }
                __result = null;
                desigMiss++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                  // 该格没有采矿指派 ⇒ 原体也会返回 null
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7004.PrefDesignationAt/" + Gate.Desc(e));
                return true;                     // 异常 ⇒ 放行原体（fail-safe）
            }
        }

        
        
        private static bool PrefGetFirstMineable(object[] __args, ref Mineable __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (unfogDepth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__args == null || __args.Length < 1 || !(__args[0] is IntVec3)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = __args.Length >= 2 ? __args[1] as Map : null;
                MapState st = StateOf(map);
                EnsureMirror(map, st);
                if (st == null || !st.MineableTrusted) { if (meter) ModuleProbe.Miss(Slot); return true; } // TB-137：可挖面未完整重建前一律放行原体，绝不凭空回 null
                int n;
                if (!st.Mineable.TryGetValue((IntVec3)__args[0], out n)) n = 0;
                if (n <= 0)
                {
                    __result = null;
                    mineShortCircuits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;              // 不扫格内物件表
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;                    // 有可挖物 ⇒ 放行原体
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7004.PrefGetFirstMineable/" + Gate.Desc(e));
                return true;                     // 异常 ⇒ 放行原体（fail-safe）
            }
        }

        private static void PrefDeregister(object[] __args)
        {
            deregWasSpawned = false;
            if (State == null || !Gate.CanUse(State)) return;
            if (__args == null || __args.Length < 1) return;
            Thing th = __args[0] as Thing;
            if (th == null) return;
            try { deregWasSpawned = th.Spawned; } catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        private static void PostRegister(object[] __args)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try
            {
                if (__args == null || __args.Length < 1) return;
                AddMineable(__args[0] as Thing, 1);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        private static void PostDeregister(object[] __args)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try
            {
                if (__args == null || __args.Length < 1) return;
                if (deregWasSpawned) AddMineable(__args[0] as Thing, -1);
                deregWasSpawned = false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        private static void PrefDesignationOp()
        {
            designationOpDepth++;
        }

        
        // 抛异常时 Postfix 不跑，深度滞留会让镜像查询在指派操作之外误判上下文；Finalizer 必达并回传原异常。
        private static Exception FinDesignationOp(Exception __exception)
        {
            if (designationOpDepth > 0) designationOpDepth--;
            return __exception;
        }

        private static void PostAddDesignation(object[] __args)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try
            {
                if (__args != null && __args.Length >= 1)
                {
                    Designation d = __args[0] as Designation;
                    if (d != null) RecordMineDesignation(d);
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
            // designationOpDepth 递减已迁 FinDesignationOp（Finalizer），此处不再递减，防本体异常路径滞留。
        }

        private static void PostRemoveDesignation(object[] __args)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try
            {
                if (__args != null && __args.Length >= 1)
                {
                    Designation d = __args[0] as Designation;
                    if (d != null) ForgetMineDesignation(d);
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
            // designationOpDepth 递减已迁 FinDesignationOp（Finalizer），此处不再递减，防本体异常路径滞留。
        }

        private static void PostMapPostTick(object __instance)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try { Flush(__instance as Map); }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        // ------------------------------------------------------------------
        // 镜像维护
        // ------------------------------------------------------------------
        private static void AddMineable(Thing th, int delta)
        {
            if (th == null) return;
            try
            {
                if (!IsMineableThing(th)) return; // TB-137：与重建面同谓词（类型谓词或 def.mineable 超集），保 Trusted 计数可由钩子续维护
                Map map = th.Map;
                MapState st = StateOf(map);
                if (st == null) return;
                CellRect rect = GenAdj.OccupiedRect(th);
                foreach (IntVec3 c in rect)
                {
                    if (!GenGrid.InBounds(c, map)) continue;
                    int n;
                    st.Mineable.TryGetValue(c, out n);
                    n += delta;
                    if (n <= 0) st.Mineable.Remove(c);
                    else st.Mineable[c] = n;
                }
                if (delta > 0) mineableUp++; else mineableDown++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        private static void RecordMineDesignation(Designation d)
        {
            try
            {
                if (d == null) return;
                DesignationDef def = d.def;
                if (!IsMine(def)) return;
                Map map = MapOfDesignation(d);
                MapState st = StateOf(map);
                if (st == null) return;
                IntVec3 cell = d.target.Cell;
                // 宿主 AddDesignation 遇重复会 Log.Error 且**不添加** ⇒ 用宿主 DesignationAt 复核
                DesignationManager dm = null;
                try { dm = map.designationManager; } catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
                if (dm != null)
                {
                    Designation got = dm.DesignationAt(cell, def);
                    if (!ReferenceEquals(got, d)) return;
                }
                st.MineDesig[cell] = d;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        private static void ForgetMineDesignation(Designation d)
        {
            try
            {
                if (d == null) return;
                DesignationDef def = d.def;
                if (!IsMine(def)) return;
                Map map = MapOfDesignation(d);
                MapState st = StateOf(map);
                if (st == null) return;
                IntVec3 cell = d.target.Cell;
                Designation cur;
                if (st.MineDesig.TryGetValue(cell, out cur) && ReferenceEquals(cur, d))
                    st.MineDesig.Remove(cell);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
        }

        // ------------------------------------------------------------------
        // 挂起的 MapMeshDirty 批末落地（调用宿主原方法本身 ⇒ 脏位写法与宿主逐字一致）
        // ------------------------------------------------------------------
        private static void Flush(Map only)
        {
            if (pending.Count == 0) return;
            if (mMapMeshDirty == null) { pending.Clear(); return; }
            List<PendingItem> done = new List<PendingItem>();
            for (int i = 0; i < pending.Count; i++)
            {
                PendingItem it = pending[i];
                if (only != null && !ReferenceEquals(it.Map, only)) continue;
                done.Add(it);
            }
            if (done.Count == 0) return;
            pending.RemoveRange(0, 0);
            for (int i = pending.Count - 1; i >= 0; i--)
                for (int j = 0; j < done.Count; j++)
                    if (ReferenceEquals(pending[i], done[j])) { pending.RemoveAt(i); break; }
            bool prevFlushing = flushing;
            flushing = true;                      // 回放期间：前缀一律放行原体（防自递归）
            try
            {
                for (int i = 0; i < done.Count; i++)
                {
                    try
                    {
                        mMapMeshDirty.Invoke(done[i].Drawer, new object[] { done[i].Cell, done[i].Flags });
                        flushed++;
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
                }
            }
            finally { flushing = prevFlushing; }
        }

        
        //      多义返回 null（fail-open 放行原体）；Validate 另硬核对唯一且名为 map。 ----
        private static bool MapFieldShapeOk(Type t)
        {
            FieldInfo hit = null;
            int n = 0;
            FieldInfo[] fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(Map)) continue;
                hit = fs[i];
                n++;
            }
            return n == 1 && hit != null && hit.Name == "map";
        }

        private static FieldInfo MapFieldOf(Type t)
        {
            FieldInfo unique = null;
            int n = 0;
            FieldInfo named = null;
            int namedN = 0;
            FieldInfo[] fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(Map)) continue;
                unique = fs[i];
                n++;
                if (fs[i].Name == "map") { named = fs[i]; namedN++; }
            }
            if (namedN == 1) return named;
            if (n == 1) return unique;
            return null;
        }

        private static Map MapOfDrawer(object drawer)
        {
            if (drawer == null) return null;
            try
            {
                FieldInfo f = MapFieldOf(drawer.GetType());
                if (f == null) return null;
                return f.GetValue(drawer) as Map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
            return null;
        }

        // 1.7 实读：Verse.Designation.get_Map 是 **private**
        //   ⇒ C# 侧 d.Map 不可用；公开路径甲：Designation.designationManager（public field）
        //   → DesignationManager.map（public initonly field）⇒ d.designationManager.map。
        //   两者都判空（designationManager 可能为 null）。
        private static Map MapOfDesignation(Designation d)
        {
            if (d == null) return null;
            try
            {
                DesignationManager dm = d.designationManager;
                if (dm == null) return null;
                return dm.map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); return null; }
        }

        private static Map MapOfManager(object manager)
        {
            if (manager == null) return null;
            try
            {
                FieldInfo f = MapFieldOf(manager.GetType());
                if (f == null) return null;
                return f.GetValue(manager) as Map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7004", e); }
            return null;
        }

        public static void Clear()
        {
            calls = deferred = flushed = desigHits = desigMiss = mineShortCircuits =
                mineableUp = mineableDown = faults = 0;
            pending.Clear();
        }

        public static string Diagnostics()
        {
            return "G7004 fog unfog batch: calls=" + calls + ", meshDirtyDeferred=" + deferred +
                   ", meshDirtyFlushed=" + flushed + ", desigMirrorHit=" + desigHits +
                   ", desigMirrorMiss=" + desigMiss + ", mineableShortCircuit=" + mineShortCircuits +
                   ", mineableUp=" + mineableUp + ", mineableDown=" + mineableDown +
                   ", pending=" + pending.Count + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G7004 调用=" + calls + "｜挂起=" + deferred + "｜批末冲刷=" + flushed +
                   "｜镜像命中=" + desigHits + "｜镜像未命中=" + desigMiss + "｜可挖短路=" + mineShortCircuits +
                   "｜可挖增=" + mineableUp + "｜可挖减=" + mineableDown + "｜待冲刷=" + pending.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
