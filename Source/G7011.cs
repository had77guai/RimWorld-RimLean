using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「PollutionGrid.AllPollutableCells/TotalPollutionPercent 每次求值 LINQ 全图扫描并物化列表」
    //
    // 成本描述首句（逐字，禁写「预计提升 X%」）：
    
    //   本模块消除『PollutionGrid.AllPollutableCells 每次求值 LINQ 全图扫描并物化列表、TotalPollutionPercent 仅为取 Count 也付整面扫描』成本面。
    //
    // ── 1.7 宿主现场（IL 实读，只读探针自跑；证据：IL 四网格全量）──
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 集合内容 = {c ∈ map.AllCells | EverPollutable(c)}，**只随「地形放置」与「建筑占位」变化**。
    //
    // ── 消除手段 ──
    //   每个 PollutionGrid 实例维护一份缓存（列表 + 计数）：
    //   · get_AllPollutableCells 前缀：缓存有效 ⇒ 直接返回缓存列表并跳原体（LINQ 全图扫描整面消除）；
    //     缓存无效 ⇒ 用**同一 map.AllCells 源、同一 EverPollutable 谓词、同一顺序**的紧凑循环填一次缓存后跳原体。
    //   · get_TotalPollutionPercent 前缀：缓存有效 ⇒ 直接返回 grid.TrueCount / 缓存计数并跳原体；
    //     缓存无效 ⇒ **放行原体**（原体内部调 get_AllPollutableCells ⇒ 由上面的前缀填好缓存）。
    //   失效面（3 个通知锚点，任一发生即把该图缓存标记失效，下次读取时重算一次）：
    //   · Verse.MapEvents::Notify_TerrainChanged(IntVec3)（1.7 全程序集实读：TerrainGrid::DoTerrainChangedEffects
    //     与 TerrainGrid::SetUnderTerrain 两处均发此通知 ⇒ 地形变更必过此点）；
    //   · Verse.ThingGrid::Register(Thing)（物件登记 ⇒ 建筑占位变化）；
    //   · Verse.ThingGrid::Deregister(Thing,bool)（物件注销 ⇒ 建筑占位变化）。
    //
    // ── 不得改变项 ──
    //   (1) 可污染格集合的**内容与顺序**（= map.AllCells 顺序下 EverPollutable 为真的格）；
    //   (2) EverPollutable 谓词本体一字不改（仍调用宿主原方法）；
    //   (3) grid.TrueCount 取值与除法语义（含 Count==0 时的浮点除零行为）；
    //   (4) SetPolluted / PollutionTick / PolluteMapToPercent 的调用与载荷一字不改；
    //   (5) **不挂 Verse.PollutionGrid::SetPolluted**（挂载边界：该目标归 G7010）。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 缓存未命中时本模块用紧凑循环而非 LINQ（结果集与顺序相同、分配更少）；
    //   (b) 若宿主存在**不经 Notify_TerrainChanged** 的地形写入路径（本次 1.7 全程序集实读未发现），
    //       缓存可能滞后一版（声明为已知边界）；
    //   (c) 若宿主 EverPollutable 非公开且委托创建被拒 ⇒ 退回放行原体（无收益、无害）；
    //   (d) 跨程序集 token 替换 / 转译器**未使用**；coreclr JIT 下 prefix 的运行期行为无人验证。
    // =====================================================================
    [LeanModule("G7011", "PollutionGrid 可污染格集合缓存（AllPollutableCells/TotalPollutionPercent 的全图 LINQ 扫描改为按需一次）", 2, HostGen.V17)]
    public static class G7011
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest行号(418)，四槽打点见 Prefix_get_AllPollutableCells/Prefix_get_TotalPollutionPercent（Probe.S2SlotsReady 门控）。
        private const int Slot = 417;
        public const string ContractId = "G7011.D1.5.00057.pollution-pollutable-cells-cache.v1";

        public const string ContractDescription =
            "本模块消除『PollutionGrid.AllPollutableCells 每次求值 LINQ 全图扫描并物化列表、TotalPollutionPercent 仅为取 Count 也付整面扫描』成本面。\n" +
            "How：每个 PollutionGrid 实例维护一份『可污染格』缓存（列表 + 计数）。\n" +
            "  get_AllPollutableCells 前缀：缓存有效 ⇒ 直接返回缓存列表并跳原体（LINQ 全图扫描整面消除）；\n" +
            "    缓存无效 ⇒ 用同一 map.AllCells 源、同一 EverPollutable 谓词、同一顺序的紧凑循环填一次缓存后跳原体。\n" +
            "  get_TotalPollutionPercent 前缀：缓存有效 ⇒ 直接返回 grid.TrueCount / 缓存计数并跳原体；\n" +
            "    缓存无效 ⇒ 放行原体（原体内部调 get_AllPollutableCells ⇒ 由上面的前缀把缓存填好）。\n" +
            "失效面（3 个通知锚点，任一发生即把该图缓存标记失效，下次读取时重算一次）\n" +
            "  MapEvents::Notify_TerrainChanged(IntVec3) / ThingGrid::Register(Thing) / ThingGrid::Deregister(Thing,bool)。\n" +
            "Why 等价：集合内容 = {c ∈ map.AllCells | EverPollutable(c)}，只随『地形放置』与『建筑占位』变化；\n" +
            "  两者变化必过上述三处通知 ⇒ 缓存失效 ⟺ 集合可能变化 ⇒ 任一读取点拿到的都是集合当前真值，\n" +
            "  与原版『每次读取都重算』逐格同序同值。\n" +
            "不得改变：可污染格集合的内容与顺序；EverPollutable 谓词本体；grid.TrueCount 取值与除法语义；\n" +
            "  SetPolluted / PollutionTick / PolluteMapToPercent 的调用与载荷；不挂 PollutionGrid::SetPolluted（归 G7010）。\n" +
            "残留差异（behavior_risk = MEDIUM）：缓存未命中时用紧凑循环而非 LINQ（集合与顺序相同）；\n" +
            "  若存在不经 Notify_TerrainChanged 的地形写入路径则缓存可能滞后一版（已知边界）；\n" +
            "  谓词委托创建被拒时退回放行原体（无收益无害）；未用转译器；JIT 运行期行为无人验证。\n" +
            "边界：未编译、未部署、未验证。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00057 —— 成本本体单面：\n" +
            "  Verse.PollutionGrid::get_AllPollutableCells()（codeSize=57）内的 Clear+AddRange(map.AllCells.Where(EverPollutable)) 全图 LINQ 扫描与物化；\n" +
            "  Verse.PollutionGrid::get_TotalPollutionPercent()（codeSize=26）内『仅为取 Count 也付整面扫描』。\n" +
            "【点名清单里本模块不挂的部分及理由】\n" +
            "  Verse.PollutionGrid::EverPollutable(IntVec3)（codeSize=65）：谓词本体，只读不改，仍调宿主原方法。\n" +
            "  Verse.GridsUtility::GetEdifice(IntVec3,Map)（codeSize=13）：只读访问器（map.edificeGrid[cell]），不改。\n" +
            "  Verse.PollutionGrid::PollutionTick()（codeSize=267）：dirty→get_TotalPollutionPercent 调用点自动受益，不改其控制流。\n" +
            "  Verse.PollutionGrid::SetPolluted(IntVec3,bool,bool)（codeSize=225）：按挂载边界不挂（归 G7010）。\n" +
            "  Verse.PollutionUtility::PolluteMapToPercent(Map,float32,int32)：调用方，自动受益。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsGetAllPollutableCells = 57;
        private const int CsGetTotalPollutionPercent = 26;
        private const int CsEverPollutable = 65;
        private const string SyntheticMember = "AllPollutableCells_G7011_SYNTHETIC_zzz";

        // ── 锚点句柄 ──
        private static MethodInfo mGetAllPollutableCells, mGetTotalPollutionPercent, mEverPollutable,
            mNotifyTerrainChanged, mThingGridRegister, mThingGridDeregister;
        private static MethodInfo mBoolGridTrueCount, mMapAllCells;
        private static FieldInfo fPollutionMap, fPollutionGrid, fMapEventsMap, fThingGridMap;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long recomputes, hits, fallbacks, faults, invalidations;

        private sealed class PollState
        {
            public bool Valid;
            public int Count;
            public readonly List<IntVec3> Cells = new List<IntVec3>();
        }

        private static readonly ConditionalWeakTable<PollutionGrid, PollState> States =
            new ConditionalWeakTable<PollutionGrid, PollState>();

        private static PollState StateOf(PollutionGrid g)
        {
            if (g == null) return null;
            return States.GetValue(g, delegate { return new PollState(); });
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实挂载目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mGetAllPollutableCells = AccessTools.Method(typeof(PollutionGrid), "get_AllPollutableCells", new Type[0]);
            mGetTotalPollutionPercent = AccessTools.Method(typeof(PollutionGrid), "get_TotalPollutionPercent", new Type[0]);
            mEverPollutable = AccessTools.Method(typeof(PollutionGrid), "EverPollutable", new Type[] { typeof(IntVec3) });
            mNotifyTerrainChanged = AccessTools.Method(typeof(MapEvents), "Notify_TerrainChanged", new Type[] { typeof(IntVec3) });
            mThingGridRegister = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            mThingGridDeregister = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            if (mGetAllPollutableCells != null) list.Add(mGetAllPollutableCells);
            if (mGetTotalPollutionPercent != null) list.Add(mGetTotalPollutionPercent);
            if (mNotifyTerrainChanged != null) list.Add(mNotifyTerrainChanged);
            if (mThingGridRegister != null) list.Add(mThingGridRegister);
            if (mThingGridDeregister != null) list.Add(mThingGridDeregister);
            return list.ToArray();
        }

        // ── 反射句柄 ──
        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fPollutionMap = AccessTools.Field(typeof(PollutionGrid), "map");
                fPollutionGrid = AccessTools.Field(typeof(PollutionGrid), "grid");
                fMapEventsMap = FindMapField(typeof(MapEvents));
                fThingGridMap = FindMapField(typeof(ThingGrid));
                mBoolGridTrueCount = AccessTools.PropertyGetter(typeof(BoolGrid), "TrueCount");
                mMapAllCells = AccessTools.PropertyGetter(typeof(Map), "AllCells");
                if (fPollutionMap == null || fPollutionGrid == null || fMapEventsMap == null || fThingGridMap == null)
                {
                    resolveDiagnostic = "PollutionGrid/MapEvents/ThingGrid 的字段面缺失（map/grid）";
                    resolved = 2; return false;
                }
                if (mEverPollutable == null)
                {
                    resolveDiagnostic = "PollutionGrid::EverPollutable(IntVec3) 解析不到（谓词锚点缺失）";
                    resolved = 2; return false;
                }
                if (mBoolGridTrueCount == null || mMapAllCells == null)
                {
                    resolveDiagnostic = "BoolGrid::TrueCount 或 Map::AllCells 取不到";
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

        /// <summary>取某个宿主类上唯一指向 Verse.Map 的字段（优先名为 map 的，否则取第一个 Map 型字段）。</summary>
        private static FieldInfo FindMapField(Type t)
        {
            FieldInfo named = AccessTools.Field(t, "map");
            if (named != null && named.FieldType == typeof(Map)) return named;
            FieldInfo[] all = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++) if (all[i].FieldType == typeof(Map)) return all[i];
            return null;
        }

        // ── 缓存填充（与宿主同源同谓词同顺序）──
        private static bool Recompute(PollutionGrid pg, PollState st)
        {
            Map map = fPollutionMap.GetValue(pg) as Map;
            if (map == null) return false;
            object allObj = mMapAllCells.Invoke(map, null);
            IEnumerable<IntVec3> all = allObj as IEnumerable<IntVec3>;
            if (all == null) return false;
            Func<IntVec3, bool> pred;
            try
            {
                pred = (Func<IntVec3, bool>)Delegate.CreateDelegate(typeof(Func<IntVec3, bool>), pg, mEverPollutable);
            }
            catch (Exception)
            {
                pred = null;
            }
            if (pred == null) { fallbacks++; return false; }
            st.Cells.Clear();
            List<IntVec3> src = all as List<IntVec3>;
            if (src != null)
            {
                for (int i = 0; i < src.Count; i++)
                {
                    IntVec3 c = src[i];
                    if (pred(c)) st.Cells.Add(c);
                }
            }
            else
            {
                foreach (IntVec3 c in all)
                {
                    if (pred(c)) st.Cells.Add(c);
                }
            }
            st.Count = st.Cells.Count;
            st.Valid = true;
            recomputes++;
            return true;
        }

        // ── 补丁 1：AllPollutableCells（缓存命中 ⇒ 跳过 LINQ 全图扫描）──
        [HarmonyPatch(typeof(PollutionGrid), "get_AllPollutableCells", new Type[0])]
        private static bool Prefix_get_AllPollutableCells(PollutionGrid __instance, ref List<IntVec3> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                PollState st = StateOf(__instance);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!st.Valid)
                {
                    if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!Recompute(__instance, st)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 填不出来 ⇒ 原样放行
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = st.Cells;
                return false;   // 跳过原体的 Clear + Where + AddRange 全图扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7011.可污染格/前置/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 补丁 2：TotalPollutionPercent（缓存命中 ⇒ 只做一次除法）──
        [HarmonyPatch(typeof(PollutionGrid), "get_TotalPollutionPercent", new Type[0])]
        private static bool Prefix_get_TotalPollutionPercent(PollutionGrid __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                PollState st = StateOf(__instance);
                if (st == null || !st.Valid) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 未命中 ⇒ 放行原体（顺带把缓存填好）
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object gridObj = fPollutionGrid.GetValue(__instance);
                if (gridObj == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int trueCount = (int)mBoolGridTrueCount.Invoke(gridObj, null);
                __result = (float)trueCount / (float)st.Count;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过原体的 get_AllPollutableCells 全图扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7011.污染百分比/前置/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 失效面：地形变更通知 ──
        [HarmonyPatch(typeof(MapEvents), "Notify_TerrainChanged", new Type[] { typeof(IntVec3) })]
        private static void Postfix_Notify_TerrainChanged(MapEvents __instance, IntVec3 cell)
        {
            InvalidateMap(MapOf(fMapEventsMap, __instance));
        }

        // ── 失效面：物件登记（建筑占位变化）──
        [HarmonyPatch(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) })]
        private static void Postfix_ThingGrid_Register(ThingGrid __instance, Thing t)
        {
            InvalidateMap(MapOf(fThingGridMap, __instance));
        }

        // ── 失效面：物件注销（建筑占位变化）──
        [HarmonyPatch(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) })]
        private static void Postfix_ThingGrid_Deregister(ThingGrid __instance, Thing t, bool doEvenIfDespawned)
        {
            InvalidateMap(MapOf(fThingGridMap, __instance));
        }

        private static Map MapOf(FieldInfo mapField, object owner)
        {
            if (mapField == null || owner == null) return null;
            return mapField.GetValue(owner) as Map;
        }

        private static void InvalidateMap(Map map)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (map == null) return;
                PollutionGrid pg = map.pollutionGrid;
                if (pg == null) return;
                PollState st = StateOf(pg);
                if (st == null) return;
                if (st.Valid) { st.Valid = false; invalidations++; }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7011.缓存失效/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言 + 形状指纹；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7011要求 ContractPolicyVersion v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7011仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 5)
                return "G7011 anchor fail: Targets()=" + tg.Length + "，要求5（get_AllPollutableCells / get_TotalPollutionPercent / Notify_TerrainChanged / ThingGrid::Register / ThingGrid::Deregister）";
            if (!EnsureResolved()) return "G7011 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mGetAllPollutableCells) != CsGetAllPollutableCells)
                return "G7011 anchor fail: get_AllPollutableCells codeSize=" + S062IlScan.CodeSize(mGetAllPollutableCells) + "，要求" + CsGetAllPollutableCells + "，Block.";
            if (S062IlScan.CodeSize(mGetTotalPollutionPercent) != CsGetTotalPollutionPercent)
                return "G7011 anchor fail: get_TotalPollutionPercent codeSize=" + S062IlScan.CodeSize(mGetTotalPollutionPercent) + "，要求" + CsGetTotalPollutionPercent + "，Block.";
            if (mEverPollutable == null) return "G7011 anchor fail: EverPollutable 解析不到，Block.";
            if (S062IlScan.CodeSize(mEverPollutable) != CsEverPollutable)
                return "G7011 anchor fail: EverPollutable codeSize=" + S062IlScan.CodeSize(mEverPollutable) + "，要求" + CsEverPollutable + "，Block.";

            // 成员归属实读：三个锚点必须真声明在 PollutionGrid 上。
            if (mGetAllPollutableCells.DeclaringType != typeof(PollutionGrid) ||
                mGetTotalPollutionPercent.DeclaringType != typeof(PollutionGrid) ||
                mEverPollutable.DeclaringType != typeof(PollutionGrid))
                return "G7011 anchor fail: PollutionGrid 三个锚点的归属声明类型不符，Block.";
            if (mNotifyTerrainChanged.DeclaringType != typeof(MapEvents) ||
                mThingGridRegister.DeclaringType != typeof(ThingGrid) ||
                mThingGridDeregister.DeclaringType != typeof(ThingGrid))
                return "G7011 anchor fail: 失效锚点的归属声明类型不符，Block.";

            // 负对照：编造成员名必须解析不到（判据空转检测）。
            if (AccessTools.Method(typeof(PollutionGrid), SyntheticMember, new Type[0]) != null)
                return "G7011 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            recomputes = hits = fallbacks = faults = invalidations = 0;
        }

        public static string Diagnostics()
        {
            return "G7011 重算=" + recomputes + "｜命中=" + hits + "｜退回原体=" + fallbacks +
                   "｜失效=" + invalidations + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7011 重算=" + recomputes + "｜命中=" + hits + "｜退回原体=" + fallbacks +
                   "｜失效=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 能失败的检验用读数（交给测试验证工程师）──
        /// <summary>返回缓存中的可污染格数量；-1 = 该实例无缓存状态。</summary>
        public static int CachedPollutableCount(PollutionGrid grid)
        {
            if (grid == null) return -1;
            PollState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return -1;
            return st.Valid ? st.Count : -1;
        }

        /// <summary>缓存是否有效（true = 当前缓存即最新真值）。</summary>
        public static bool CacheValid(PollutionGrid grid)
        {
            if (grid == null) return false;
            PollState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return false;
            return st.Valid;
        }

        // 【集成登记项】（不修改 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7011", typeof(G7011), nameof(G7011.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7011.Bind"),
        //  2) build-17.rsp 追加行（带双引号绝对路径）：
        
        //  3) Core.cs 共存表：本模块与 G7013 共挂 Verse.MapEvents::Notify_TerrainChanged(IntVec3)、
        //     Verse.ThingGrid::Register(Verse.Thing)、Verse.ThingGrid::Deregister(Verse.Thing,System.Boolean) 三个目标方法
        //     ⇒ 需登记 (G7011,G7013) 共存豁免 3 行（否则 Core.cs 未登记的重叠仍然 Block）。
        

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7011);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(PollutionGrid), "get_AllPollutableCells", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_get_AllPollutableCells", BF)));
            MethodBase t1 = AccessTools.Method(typeof(PollutionGrid), "get_TotalPollutionPercent", new Type[0]);
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_get_TotalPollutionPercent", BF)));
            MethodBase t2 = AccessTools.Method(typeof(MapEvents), "Notify_TerrainChanged", new Type[] { typeof(IntVec3) });
            if (t2 != null) harmony.Patch(t2, postfix: new HarmonyMethod(self.GetMethod("Postfix_Notify_TerrainChanged", BF)));
            MethodBase t3 = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            if (t3 != null) harmony.Patch(t3, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Register", BF)));
            MethodBase t4 = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            if (t4 != null) harmony.Patch(t4, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Deregister", BF)));
        }
    }
}
