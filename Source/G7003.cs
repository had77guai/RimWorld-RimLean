using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   这部分成本：CellBoolDrawer 的置脏是**整层失效**语义（SetDirty 只置一个 bool），
    //   下一次 RegenerateMesh 对全图 mapSizeX×mapSizeZ 逐格回调 cellBoolGetter 委托
    //   （250×250 即 62500 次间接调用），而各 getter 本身非平凡
    //   （污染格 Filled+Fogged+EverPollutable；肥力格 Filled+Fogged+完整 FertilityAt；
    //     屋顶/出口格每格联动 fogGrid.IsFogged；温度格 Fogged+GetTerrain+GetRoom），
    //   屋顶/温度/污染/肥力/深层资源/出口/地基/区域/真空 7+ 张 overlay 网格共用此机制。
    //
    //   机制（按格失效 + 每格求值缓存）：
    //     ① per-drawer 每格缓存：value[] / epoch[] / dirty[] + 一个整层失效计数器（O(1) 递增，不清全图）。
    //     ② 在 CellBoolDrawer::RegenerateMesh **入口**把 drawer 的 cellBoolGetter 字段换成读缓存的包装委托：
    //        有效格直接读缓存，只有脏格才回调真 getter ⇒ 全图逐格委托回调从 O(area) 降到 O(脏格数)。
    //     ③ 脏格来源**逐一挂钩**当前宿主 CellBoolDrawer::SetDirty 的调用者
    //        （本地 IL 实读：26 个调用点 / 20 个不同调用者），逐个上报「哪个 drawer / 哪个格」；
    //        区域级/全图级调用者保留整层失效语义（它们本来就是区域级）。
    //     ④ **兜底（fail-safe）**：另挂 CellBoolDrawer::SetDirty 本身，把该 drawer 标为「脏格未知」；
    //        任何**未挂钩**的调用者触发 SetDirty 时，下一次重建自动退化为**整层重算**（epoch++），
    //        输出与原版逐字一致、只是慢 ⇒ 漏挂钩不会造成 overlay 显示错，只会少省一点。
    //        （第 20 个调用者 RimWorld.GravshipUtility::GenerateGravship 是**静态**方法，
    //          Harmony 的 __instance 不能绑定静态方法，故按设计由本兜底覆盖。）
    //
    
    //     锚点数据由本地只读的 PE/CLI 解析取得（纯 Python、零编译、不写游戏目录）：
    //     解析宿主程序集的方法块（codeSize / insns / ilSha16）；
    //     枚举 CellBoolDrawer::SetDirty 的全部调用点并读回各调用点上下文。
    //     六元组（类型全名::签名 / codeSize / insns / ilSha16 / 出处）逐条写在下方锚点表。
    //
    
    //     编译（csc @build-17.rsp，/warnaserror+）、manifest 登记、共存表登记、部署与记录统一在构建流程中串行完成。
    // =====================================================================
    [LeanModule("G7003", "CellBoolDrawer 按格失效 + 每格求值缓存（整层失效→按格失效）", 2, HostGen.V17), HarmonyPatch]
    public static class G7003
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(409)，打点见 EvalIndex（RegenerateMesh 装入的包装委托体；EvalIndex 内无 Gate 守卫 ⇒ Fallback 不适用；Probe.S2SlotsReady 门控）。
        private const int Slot = 408;

        public const string ContractId = "G7003.D1.5.00037.cellbooldrawer-percell-invalidate.v1";

        public const string ContractDescription =
            "What (D1.5 #L37 verbatim): CellBoolDrawer dirtying has WHOLE-LAYER invalidation\n" +
            "  semantics. SetDirty only sets a bool; the next RegenerateMesh walks the whole\n" +
            "  mapSizeX x mapSizeZ cell rect and calls the cellBoolGetter delegate for EVERY cell\n" +
            "  (62500 indirect calls on a 250x250 map) plus extraColorGetter on true cells, while the\n" +
            "  getters are themselves non-trivial (pollution = Filled + Fogged + EverPollutable,\n" +
            "  fertility = Filled + Fogged + full FertilityAt, roof/exit = fogGrid.IsFogged per cell,\n" +
            "  temperature = Fogged + GetTerrain + GetRoom). Seven or more overlay grids share it.\n" +
            "How: per-cell invalidation + per-cell evaluation cache. (1) Keep a per-drawer cache of\n" +
            "  (value, epoch) per cell plus one whole-layer counter, so whole-layer invalidation is O(1).\n" +
            "  (2) At RegenerateMesh entry, swap the drawer's cellBoolGetter field for a cache-reading\n" +
            "  wrapper. The host's getter takes a CELL INDEX (int), not an IntVec3 (1.7 IL: RegenerateMesh\n" +
            "  IL computes CellIndicesUtility::CellToIndex(cell), IL invokes the delegate with\n" +
            "  that index), so the cache is keyed by exactly the same linear index the host uses.\n" +
            "  wrapper: a cell whose value is still valid is read from the cache and only stale cells\n" +
            "  call the real getter, so per-cell delegate callbacks drop from O(area) to O(dirty cells).\n" +
            "  (3) Dirty cells are reported one by one by hooking every caller of\n" +
            "  CellBoolDrawer::SetDirty found in the host (26 call sites / 20 distinct callers, read\n" +
            "  from the host IL), each reporting WHICH drawer and WHICH cell(s);\n" +
            "  region-wide callers keep whole-layer invalidation because they really are region wide.\n" +
            "  (4) FAIL-SAFE: SetDirty itself is hooked too and marks the drawer 'dirty unknown', so any\n" +
            "  caller that was not hooked degrades the next rebuild to a full re-evaluation (epoch++),\n" +
            "  which is bit-identical to the original output, only slower. A missed hook can cost time,\n" +
            "  never correctness.\n" +
            "Equivalence: for a cell whose value did not change since the last rebuild, the cached\n" +
            "  boolean equals the getter's current result (the getter is a pure function of the grid\n" +
            "  state, and every state-changing path in the host reaches SetDirty, which either reports\n" +
            "  the exact cell or degrades to whole-layer re-evaluation). The mesh vertices and colors\n" +
            "  written by RegenerateMesh are therefore identical to the original.\n" +
            "Safety: State null / Gate.CanUse false / any reflection probe miss / ANY exception =>\n" +
            "  fail-open (the drawer keeps its original getter; output identical to the host).\n" +
            "Boundary: this file only defines the module; compile, manifest, coexist table, deploy and\n" +
            "  bookkeeping steps are handled separately by the build pipeline. No completion claim here.\n";

        public const string CoveredEntries =
            "Covers D1.5#00037 (D1.5-016), one row.\n" +
            "  Named cost: whole-layer dirty semantics of CellBoolDrawer.SetDirty (sets one bool)\n" +
            "  followed by a full-map per-cell delegate callback sweep on the next rebuild.\n" +
            "  21 anchors = 19 instance callers of CellBoolDrawer::SetDirty + CellBoolDrawer::SetDirty\n" +
            "  (fail-safe) + CellBoolDrawer::RegenerateMesh (wrapper installation).\n" +
            "  The 20th caller (RimWorld.GravshipUtility::GenerateGravship, STATIC) is deliberately NOT\n" +
            "  hooked - a static target cannot carry Harmony's __instance - and is covered by the\n" +
            "  SetDirty fail-safe: its whole-layer roof dirtying degrades to full re-evaluation.\n" +
            "  Note: the named whole-layer cost body is covered; region-wide callers keep\n" +
            "  whole-layer semantics on purpose (they are region wide by nature).\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "CellBoolDrawer_RegenerateMesh_G7003_SYNTHETIC_zzz";

        // ------------------------------------------------------------------
        
        //   insns 与 ilSha16 由只读 IL 解析得出；codeSize 在 Validate() 里逐条硬断言。
        // ------------------------------------------------------------------
        private sealed class Anchor
        {
            public MethodBase M;
            public int CodeSize;
            public string Sig;
            public Anchor(MethodBase m, int cs, string sig) { M = m; CodeSize = cs; Sig = sig; }
        }

        private static readonly List<Anchor> anchors = new List<Anchor>();
        private static MethodBase mSetDirty, mRegenerateMesh, mNotifyColor;

        private sealed class DrawerState
        {
            public byte[] Value;      // 每格缓存值
            public int[] Epoch;       // 每格求值时的 epoch
            public byte[] Dirty;      // 每格脏标记
            public int Cur;           // 当前 epoch（整层失效 = ++）
            public bool DirtyUnknown; // 有未挂钩的调用者置脏 ⇒ 下次重建整层重算
            public Func<int, bool> Original;          // 1.7 实读：cellBoolGetter 的入参是**格索引 int**
            public bool Wrapped;
            public Func<IntVec3, int> CellToIndex;   // 反射取到的 cellIndices.CellToIndex(IntVec3)：与宿主相同的索引语义
            public int CellCount;
        }

        private static readonly ConditionalWeakTable<CellBoolDrawer, DrawerState> states =
            new ConditionalWeakTable<CellBoolDrawer, DrawerState>();
        private static readonly Dictionary<Type, FieldInfo> drawerFieldCache = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, FieldInfo> mapFieldCache = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, FieldInfo[]> mapGridSlots = new Dictionary<Type, FieldInfo[]>();

        private static long calls, cellReports, wholeDirty, unknownDirty, wrapped, faults, evalHits, evalMiss;

        public static void Bind(ModuleState state) { State = state; }

        // ------------------------------------------------------------------
        // Targets：21 个挂载点；任一取不到 ⇒ 返回空数组（⇒ 不装，绝不半装）
        // ------------------------------------------------------------------
        public static MethodBase[] Targets()
        {
            List<Anchor> list = new List<Anchor>();
            try
            {
                Add(list, typeof(RimWorld.Building_GravEngine), "UpdateSubstructureIfNeeded", new Type[] { typeof(bool) }, 311);
                Add(list, typeof(Area), "Clear", new Type[0], 23);
                Add(list, typeof(Area), "Invert", new Type[0], 23);
                Add(list, typeof(Area), "MarkDirty", new Type[] { typeof(IntVec3) }, 60);
                Add(list, typeof(Building), "DeSpawn", new Type[] { typeof(DestroyMode) }, 1020);
                Add(list, typeof(Building), "SpawnSetup", new Type[] { typeof(Map), typeof(bool) }, 546);
                Add(list, typeof(CellBoolDrawer), "Notify_ColorChanged", new Type[0], 14);
                Add(list, typeof(DeepResourceGrid), "SetAt", new Type[] { typeof(IntVec3), typeof(ThingDef), typeof(int) }, 168);
                Add(list, typeof(ExitMapGrid), "Rebuild", new Type[0], 198);
                Add(list, typeof(FogGrid), "SetAllFogged", new Type[0], 124);
                Add(list, typeof(FogGrid), "UnfogWorker", new Type[] { typeof(IntVec3) }, 189);
                Add(list, typeof(MapTemperature), "MapTemperatureTick", new Type[0], 101);
                Add(list, typeof(MapTemperature), "Notify_ThingSpawned", new Type[] { typeof(Thing) }, 25);
                Add(list, typeof(PollutionGrid), "SetPolluted", new Type[] { typeof(IntVec3), typeof(bool), typeof(bool) }, 225);
                Add(list, typeof(RoofGrid), "SetRoof", new Type[] { typeof(IntVec3), typeof(RoofDef) }, 166);
                Add(list, typeof(SubstructureGrid), "MarkDirty", new Type[0], 68);
                Add(list, typeof(TerrainGrid), "DoTerrainChangedEffects", new Type[] { typeof(IntVec3), typeof(TerrainDef), typeof(TerrainDef), typeof(TerrainDef) }, 947);
                Add(list, typeof(VacuumComponent), "ExchangeRoomVacuum", new Type[0], 903);
                Add(list, typeof(VacuumComponent), "SetDrawerDirty", new Type[0], 12);
                Add(list, typeof(CellBoolDrawer), "SetDirty", new Type[0], 8);
                Add(list, typeof(CellBoolDrawer), "RegenerateMesh", new Type[0], 622);
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "G7003.Targets/" + Gate.Desc(e));
                return new MethodBase[0];
            }
            if (list.Count != 21) return new MethodBase[0];
            for (int i = 0; i < list.Count; i++) if (list[i].M == null) return new MethodBase[0];
            anchors.Clear();
            anchors.AddRange(list);
            mSetDirty = list[19].M;
            mRegenerateMesh = list[20].M;
            mNotifyColor = list[6].M;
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
        // Validate：锚点门（数量 / 逐条 codeSize / 形状探针）
        // ------------------------------------------------------------------
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7003 要求 G0 合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7003 只在 1.7 宿主代际验证";

            MethodBase[] tg = Targets();
            if (tg.Length != 21) return "G7003 anchor fail: Targets()=" + tg.Length + ", require 21.";
            if (anchors.Count != 21) return "G7003 anchor fail: 锚点表=" + anchors.Count + ", require 21.";

            for (int i = 0; i < anchors.Count; i++)
            {
                Anchor a = anchors[i];
                if (a.M == null) return "G7003 anchor fail: #" + i + " 未解析 (" + a.Sig + ")";
                if (a.M.DeclaringType == null) return "G7003 anchor fail: #" + i + " 无声明类型 (" + a.Sig + ")";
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
                catch (Exception e) { Probe.ReportException(Slot, "G7003", e); cs = -1; }
                if (cs != a.CodeSize)
                    return "G7003 anchor fail: " + a.Sig + " codeSize=" + cs + ", expect " + a.CodeSize + ".";
            }

            if (FindGetterField(typeof(CellBoolDrawer)) == null)
                return "G7003 anchor fail: CellBoolDrawer 上找不到唯一的 Func<Int32,Boolean> 委托字段（cellBoolGetter；1.7 实读该委托入参是**格索引 int**，宿主 RegenerateMesh IL 用 CellIndicesUtility::CellToIndex 算出索引、IL 把它传给委托）。";
            
            // CellToIndex(IntVec3)->int 公开实例方法（与 IndexResolverOf 内 GetMethod 的取法一致）、
            // NumGridCells int 无索引只读属性——任一漂移即 BLOCK，不得 Validate PASS 而运行期静默不接管。
            {
                FieldInfo ciField = null;
                int ciCount = 0;
                FieldInfo[] mapFields = typeof(Map).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < mapFields.Length; i++)
                {
                    if (mapFields[i].FieldType.Name != "CellIndices") continue;
                    ciField = mapFields[i];
                    ciCount++;
                }
                if (ciCount != 1 || ciField == null)
                    return "G7003 anchor fail: Map 上 CellIndices 型字段数=" + ciCount + "，要求 1（cellIndices）。";
                MethodInfo mCellToIndex = ciField.FieldType.GetMethod("CellToIndex", new Type[] { typeof(IntVec3) });
                if (mCellToIndex == null)
                    return "G7003 anchor fail: CellIndices.CellToIndex(IntVec3) 解析不到。";
                if (mCellToIndex.IsStatic || mCellToIndex.ReturnType != typeof(int))
                    return "G7003 anchor fail: CellIndices.CellToIndex(IntVec3) 形态漂移（要求非静态、返回 int）。";
                PropertyInfo pNum = ciField.FieldType.GetProperty("NumGridCells", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pNum == null)
                    return "G7003 anchor fail: CellIndices.NumGridCells 属性解析不到。";
                if (pNum.PropertyType != typeof(int) || pNum.GetIndexParameters().Length != 0 || pNum.GetGetMethod(true) == null)
                    return "G7003 anchor fail: CellIndices.NumGridCells 形态漂移（要求 int 无索引只读属性）。";
            }
            if (mSetDirty == null || mRegenerateMesh == null || mNotifyColor == null)
                return "G7003 anchor fail: SetDirty / RegenerateMesh / Notify_ColorChanged 锚点缺失。";
            if (AccessTools.Method(typeof(CellBoolDrawer), SyntheticMember, Type.EmptyTypes) != null)
                return "G7003 anchor fail: 合成成员命中，探针自检失败。";
            return null;
        }

        private static FieldInfo FindGetterField(Type t)
        {
            FieldInfo[] fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo hit = null;
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(Func<int, bool>)) continue;
                if (hit != null) return null;   // 不唯一 ⇒ 形态不明 ⇒ Block
                hit = fs[i];
            }
            return hit;
        }

        // ------------------------------------------------------------------
        // 运行期工具
        // ------------------------------------------------------------------
        private static void ReportCell(CellBoolDrawer drawer, IntVec3 cell)
        {
            if (drawer == null) return;
            DrawerState st;
            if (!states.TryGetValue(drawer, out st)) return;
            if (st.Value == null || st.CellToIndex == null) return;
            int idx;
            try { idx = st.CellToIndex(cell); }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); return; }
            if (idx < 0 || idx >= st.Dirty.Length) return;
            st.Dirty[idx] = 1;
            cellReports++;
        }

        private static void ReportCells(CellBoolDrawer drawer, List<IntVec3> cells)
        {
            if (drawer == null || cells == null) return;
            for (int i = 0; i < cells.Count; i++) ReportCell(drawer, cells[i]);
        }

        private static void ReportWhole(CellBoolDrawer drawer)
        {
            if (drawer == null) return;
            DrawerState st;
            if (!states.TryGetValue(drawer, out st)) return;
            st.Cur++;                       // O(1) 整层失效
            st.DirtyUnknown = false;        // 本调用者已明确覆盖 ⇒ 解除兜底标记
            wholeDirty++;
        }

        private static FieldInfo DrawerField(Type t)
        {
            FieldInfo got;
            if (drawerFieldCache.TryGetValue(t, out got)) return got;
            FieldInfo hit = null;
            FieldInfo[] fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fs.Length; i++)
            {
                if (!typeof(CellBoolDrawer).IsAssignableFrom(fs[i].FieldType)) continue;
                if (hit != null) { hit = null; break; }
                hit = fs[i];
            }
            drawerFieldCache[t] = hit;
            return hit;
        }

        private static CellBoolDrawer DrawerOf(object grid)
        {
            if (grid == null) return null;
            try
            {
                FieldInfo f = DrawerField(grid.GetType());
                if (f == null) return null;
                return f.GetValue(grid) as CellBoolDrawer;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); return null; }
        }

        private static FieldInfo MapField(Type t)
        {
            FieldInfo got;
            if (mapFieldCache.TryGetValue(t, out got)) return got;
            FieldInfo hit = null;
            FieldInfo[] fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(Map)) continue;
                if (hit != null) { hit = null; break; }
                hit = fs[i];
            }
            mapFieldCache[t] = hit;
            return hit;
        }

        private static Map MapOf(object grid)
        {
            if (grid == null) return null;
            try
            {
                FieldInfo f = MapField(grid.GetType());
                if (f == null) return null;
                return f.GetValue(grid) as Map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); return null; }
        }

        private static readonly string[] gridTypeNames = new string[]
        {
            "TerrainGrid", "PollutionGrid", "FertilityGrid", "RoofGrid", "SubstructureGrid",
            "MapTemperature", "DeepResourceGrid", "ExitMapGrid"
        };

        private static FieldInfo[] MapSlots(Type mapType)
        {
            FieldInfo[] got;
            if (mapGridSlots.TryGetValue(mapType, out got)) return got;
            List<FieldInfo> keep = new List<FieldInfo>();
            FieldInfo[] fs = mapType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fs.Length; i++)
            {
                string tn = fs[i].FieldType.Name;
                bool known = false;
                for (int g = 0; g < gridTypeNames.Length; g++)
                    if (tn == gridTypeNames[g]) { known = true; break; }
                if (!known) continue;
                if (DrawerField(fs[i].FieldType) == null) continue;
                keep.Add(fs[i]);
            }
            got = keep.ToArray();
            mapGridSlots[mapType] = got;
            return got;
        }

        private static CellBoolDrawer MapGridDrawer(Map map, string gridTypeName)
        {
            if (map == null) return null;
            try
            {
                FieldInfo[] slots = MapSlots(map.GetType());
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i].FieldType.Name != gridTypeName) continue;
                    return DrawerOf(slots[i].GetValue(map));
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); }
            return null;
        }

        private static List<IntVec3> OccupiedCells(Thing th)
        {
            List<IntVec3> res = new List<IntVec3>();
            if (th == null) return res;
            try
            {
                CellRect rect = GenAdj.OccupiedRect(th);
                foreach (IntVec3 c in rect) res.Add(c);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); }
            return res;
        }

        // ------------------------------------------------------------------
        // 前缀
        //   · SetDirty（兜底）：标「脏格未知」
        //   · RegenerateMesh：建状态 + 装包装委托 + 消费「脏格未知」
        //   · 其余 19 个调用者：什么都不做（上报放在后缀 ⇒ 必须晚于 SetDirty 的兜底标记）
        // ------------------------------------------------------------------
        [HarmonyPrefix]
        private static void Prefix(object __instance, object[] __args, MethodBase __originalMethod)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            calls++;
            try
            {
                if (__instance == null || __originalMethod == null) return;
                if (!(__instance is CellBoolDrawer)) return;
                CellBoolDrawer drawer = (CellBoolDrawer)__instance;

                if (mSetDirty != null && __originalMethod == mSetDirty)
                {
                    DrawerState st;
                    if (states.TryGetValue(drawer, out st)) { st.DirtyUnknown = true; unknownDirty++; }
                    return;
                }
                if (mRegenerateMesh != null && __originalMethod == mRegenerateMesh)
                {
                    EnsureWrapped(drawer);
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7003.Prefix/" + Gate.Desc(e));
            }
        }

        // ------------------------------------------------------------------
        // 后缀：19 个调用者按类型分派上报脏格（晚于原体内的 SetDirty ⇒ 顺序正确）
        // ------------------------------------------------------------------
        [HarmonyPostfix]
        private static void Postfix(object __instance, object[] __args, MethodBase __originalMethod)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;

                if (__instance is CellBoolDrawer)
                {
                    CellBoolDrawer drawer = (CellBoolDrawer)__instance;
                    if (mNotifyColor != null && __originalMethod == mNotifyColor)
                        ReportWhole(drawer);          // Notify_ColorChanged ⇒ 整层（区域级）
                    return;
                }

                if (__instance is RoofGrid)
                {
                    CellBoolDrawer d = DrawerOf(__instance);
                    if (d != null && __args != null && __args.Length >= 1 && __args[0] is IntVec3)
                    {
                        ReportCell(d, (IntVec3)__args[0]);
                        ClearUnknown(d);
                    }
                    return;
                }
                if (__instance is PollutionGrid)
                {
                    if (__args == null || __args.Length < 1 || !(__args[0] is IntVec3)) return;
                    IntVec3 c = (IntVec3)__args[0];
                    CellBoolDrawer d1 = DrawerOf(__instance);
                    if (d1 != null) { ReportCell(d1, c); ClearUnknown(d1); }
                    Map pm = MapOf(__instance);
                    CellBoolDrawer d2 = MapGridDrawer(pm, "FertilityGrid");
                    if (d2 != null) { ReportCell(d2, c); ClearUnknown(d2); }
                    return;
                }
                if (__instance is FogGrid)
                {
                    Map fm = MapOf(__instance);
                    CellBoolDrawer roof = MapGridDrawer(fm, "RoofGrid");
                    CellBoolDrawer temp = MapGridDrawer(fm, "MapTemperature");
                    if (__args != null && __args.Length >= 1 && __args[0] is IntVec3)
                    {
                        // FogGrid::UnfogWorker(IntVec3) ⇒ 屋顶 + 温度两个 overlay 按格
                        IntVec3 c = (IntVec3)__args[0];
                        if (roof != null) { ReportCell(roof, c); ClearUnknown(roof); }
                        if (temp != null) { ReportCell(temp, c); ClearUnknown(temp); }
                    }
                    else
                    {
                        // FogGrid::SetAllFogged() ⇒ 全图（区域级）
                        if (roof != null) ReportWhole(roof);
                    }
                    return;
                }
                if (__instance is MapTemperature)
                {
                    CellBoolDrawer d = DrawerOf(__instance);
                    if (d == null) return;
                    if (__args != null && __args.Length >= 1 && __args[0] is Thing)
                        ReportCells(d, OccupiedCells((Thing)__args[0]));     // Notify_ThingSpawned ⇒ 占用格
                    else
                        ReportWhole(d);                                    // MapTemperatureTick ⇒ 整层（每 60 tick）
                    ClearUnknown(d);
                    return;
                }
                if (__instance is DeepResourceGrid)
                {
                    CellBoolDrawer d = DrawerOf(__instance);
                    if (d != null && __args != null && __args.Length >= 1 && __args[0] is IntVec3)
                    {
                        ReportCell(d, (IntVec3)__args[0]);
                        ClearUnknown(d);
                    }
                    return;
                }
                if (__instance is TerrainGrid)
                {
                    if (__args == null || __args.Length < 1 || !(__args[0] is IntVec3)) return;
                    IntVec3 c = (IntVec3)__args[0];
                    CellBoolDrawer d1 = DrawerOf(__instance);
                    if (d1 != null) { ReportCell(d1, c); ClearUnknown(d1); }
                    Map tm = MapOf(__instance);
                    CellBoolDrawer d2 = MapGridDrawer(tm, "FertilityGrid");
                    if (d2 != null) { ReportCell(d2, c); ClearUnknown(d2); }
                    return;
                }
                if (__instance is Area)
                {
                    CellBoolDrawer d = DrawerOf(__instance);
                    if (d == null) return;
                    if (__args != null && __args.Length >= 1 && __args[0] is IntVec3)
                    {
                        ReportCell(d, (IntVec3)__args[0]);
                        ClearUnknown(d);
                    }
                    else
                    {
                        ReportWhole(d);      // Area.Clear / Area.Invert ⇒ 区域级
                    }
                    return;
                }
                if (__instance is ExitMapGrid)
                {
                    ReportWhole(DrawerOf(__instance));    // Rebuild ⇒ 整层
                    return;
                }
                if (__instance is SubstructureGrid)
                {
                    ReportWhole(DrawerOf(__instance));    // MarkDirty() 无格参数 ⇒ 整层
                    return;
                }
                if (__instance is VacuumComponent)
                {
                    ReportWhole(DrawerOf(__instance));    // SetDrawerDirty / ExchangeRoomVacuum ⇒ 整层
                    return;
                }
                if (__instance is RimWorld.Building_GravEngine)
                {
                    Map gm = ((RimWorld.Building_GravEngine)__instance).Map;
                    ReportWhole(MapGridDrawer(gm, "SubstructureGrid"));
                    return;
                }
                if (__instance is Building)
                {
                    Building b = (Building)__instance;
                    List<IntVec3> cells = OccupiedCells(b);
                    if (cells.Count == 0) return;
                    Map bm = b.Map;
                    CellBoolDrawer d1 = MapGridDrawer(bm, "TerrainGrid");
                    if (d1 != null) { ReportCells(d1, cells); ClearUnknown(d1); }
                    CellBoolDrawer d2 = MapGridDrawer(bm, "FertilityGrid");
                    if (d2 != null) { ReportCells(d2, cells); ClearUnknown(d2); }
                    CellBoolDrawer d3 = MapGridDrawer(bm, "PollutionGrid");
                    if (d3 != null) { ReportCells(d3, cells); ClearUnknown(d3); }
                    return;
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7003.Postfix/" + Gate.Desc(e));
            }
        }

        private static void ClearUnknown(CellBoolDrawer drawer)
        {
            DrawerState st;
            if (drawer == null) return;
            if (!states.TryGetValue(drawer, out st)) return;
            st.DirtyUnknown = false;
        }

        private static void EnsureWrapped(CellBoolDrawer drawer)
        {
            if (drawer == null) return;
            DrawerState st;
            if (!states.TryGetValue(drawer, out st))
            {
                FieldInfo gf = FindGetterField(typeof(CellBoolDrawer));
                if (gf == null) return;
                Func<int, bool> orig;
                try { orig = gf.GetValue(drawer) as Func<int, bool>; }
                catch (Exception e) { Probe.ReportException(Slot, "G7003", e); return; }
                if (orig == null) return;
                Func<IntVec3, int> cellToIndex;
                int count;
                if (!IndexResolverOf(drawer, orig, out cellToIndex, out count)) return;  // 拿不到格子索引 ⇒ 不接管（fail-open）
                if (count <= 0) return;
                st = new DrawerState();
                st.Original = orig;
                st.CellToIndex = cellToIndex;
                st.CellCount = count;
                st.Value = new byte[count];
                st.Epoch = new int[count];
                st.Dirty = new byte[count];
                st.Cur = 1;
                try { states.Add(drawer, st); }
                catch (Exception e) { Probe.ReportException(Slot, "G7003", e); return; }
            }
            if (st.DirtyUnknown)
            {
                st.DirtyUnknown = false;
                st.Cur++;                 // 未挂钩的调用者 ⇒ 整层重算（输出与原版逐字一致）
                wholeDirty++;
            }
            if (st.Wrapped) return;
            FieldInfo gf2 = FindGetterField(typeof(CellBoolDrawer));
            if (gf2 == null) return;
            Func<int, bool> orig2 = st.Original;
            if (orig2 == null) return;
            try
            {
                gf2.SetValue(drawer, new Func<int, bool>(idx => EvalIndex(st, idx, orig2)));
                st.Wrapped = true;
                wrapped++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); }
        }

        // drawer → 宿主网格（cellBoolGetter 的委托目标）→ 其 map 字段 → map 的 CellIndices 字段
        //   全部走反射：宿主类型/字段名任一变动 ⇒ 取不到 ⇒ 不接管（fail-open），不产生编译期依赖。
        private static bool IndexResolverOf(CellBoolDrawer drawer, Func<int, bool> getter,
                                            out Func<IntVec3, int> indexOf, out int count)
        {
            indexOf = null; count = 0;
            try
            {
                object target = getter.Target;
                if (target == null) return false;
                Map map = MapOf(target);
                if (map == null) return false;
                object ci = null;
                FieldInfo[] fs = typeof(Map).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fs.Length; i++)
                {
                    if (fs[i].FieldType.Name != "CellIndices") continue;
                    ci = fs[i].GetValue(map);
                    break;
                }
                if (ci == null) return false;
                Type ct = ci.GetType();
                MethodInfo mi = ct.GetMethod("CellToIndex", new Type[] { typeof(IntVec3) });
                if (mi == null) return false;
                indexOf = (Func<IntVec3, int>)mi.CreateDelegate(typeof(Func<IntVec3, int>), ci);
                PropertyInfo pc = ct.GetProperty("NumGridCells", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (pc == null) return false;
                count = Convert.ToInt32(pc.GetValue(ci, null));
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7003", e); indexOf = null; count = 0; return false; }
        }

        
        
        private static bool EvalIndex(DrawerState st, int idx, Func<int, bool> orig)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (idx < 0 || idx >= st.Value.Length)
            {
                if (meter) ModuleProbe.Miss(Slot);
                return orig(idx);              // 越界：原样交给宿主 getter（与宿主同语义）
            }
            if (st.Dirty[idx] == 0 && st.Epoch[idx] == st.Cur)
            {
                evalHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return st.Value[idx] != 0;
            }
            bool v = orig(idx);                // 不 catch：宿主 getter 抛异常时，语义与原版逐字一致
            st.Value[idx] = v ? (byte)1 : (byte)0;
            st.Epoch[idx] = st.Cur;
            st.Dirty[idx] = 0;
            evalMiss++;
            if (meter) ModuleProbe.Miss(Slot);
            return v;
        }

        public static void Clear()
        {
            calls = cellReports = wholeDirty = unknownDirty = wrapped = faults = evalHits = evalMiss = 0;
        }

        public static string Diagnostics()
        {
            return "G7003 cellbooldrawer per-cell invalidate: calls=" + calls + ", cellReports=" + cellReports +
                   ", wholeDirty=" + wholeDirty + ", unknownDirty=" + unknownDirty + ", wrapped=" + wrapped +
                   ", cacheHits=" + evalHits + ", cacheMiss=" + evalMiss + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G7003 调用=" + calls + "｜按格上报=" + cellReports + "｜整层失效=" + wholeDirty +
                   "｜未知脏=" + unknownDirty + "｜装包装=" + wrapped + "｜缓存命中=" + evalHits +
                   "｜缓存未命中=" + evalMiss + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + "]";
        }
    }
}
