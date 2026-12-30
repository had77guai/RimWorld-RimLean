using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    
    //   「FertilityGrid 名为网格实无任何缓存，每次查询现场复合 GetEdifice+TerrainAt+IsPolluted 三重读」
    //
    // 合同首句（逐字，禁写「预计提升 X%」）：
    
    //   GetEdifice + TerrainAt + IsPolluted 三重网格读』成本面。
    //
    // ── 1.7 宿主现场（IL 实读）──
    
    
    
    
    
    
    
    
    
    
    
    
    //   调用面（全程序集实读）：FertilityAt 被 WildPlantSpawner（每格调最多 4 次）、
    //     Plant::get_GrowthRateFactor_Fertility、FertilityGrid 自身两个 overlay 回调、
    //     GridsUtility::GetFertility、TerrainGrid::DoTerrainChangedEffects 等调用。
    //
    // ── 消除手段 ──
    //   逐格缓存「基础肥力 + 分支标记」，污染夹取**每次现读**（不缓存 ⇒ 无需污染失效面）：
    //     base/flag = (有建筑且 AffectsFertility) ? (建筑def.fertility, 建筑分支) : (TerrainAt(cell).fertility, 地形分支)
    //     最终值 = 建筑分支 ? base : (BiotechActive && IsPolluted(cell) ? Mathf.Min(base, 0.5f) : base)
    //   ⇒ 与宿主分支语义**逐字相同**（含『建筑分支不走污染夹取』这一细节）。
    //   缓存键 = 格坐标打包（不依赖 CellIndices 布局 ⇒ 无索引布局假设风险）。
    //   失效面（3 个通知锚点，与 G7011 同源）：MapEvents::Notify_TerrainChanged（地形变更）
    //     + ThingGrid::Register / Deregister（建筑占位变化）⇒ 代际戳（generation）整体失效，不清表。
    //
    // ── 不得改变项 ──
    //   (1) 建筑分支直接返回 def.fertility、**不套 0.5 夹取**这一语义逐字保留；
    //   (2) 地形分支的 Mathf.Min(base, 0.5f) 夹取与 BiotechActive 门逐字保留；
    //   (3) GetEdifice / TerrainAt / IsPolluted 的调用对象与参数逐字不变（仍调宿主原方法）；
    //   (4) FertilityAt 本体一字不改（仍走宿主原调用链）；
    //   (5) 不挂 Verse.PollutionGrid::SetPolluted（目标面边界：归 G7010）——
    //       本模块用「污染现读」规避了对污染写点的任何补丁点。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 缓存为「按查询格增长」的字典 ⇒ 内存随**被查询过的格数**增长（不是地图全尺寸）；
    //   (b) 若宿主存在不经 Notify_TerrainChanged 的地形写入路径 ⇒ 缓存可能滞后一版（已知边界）；
    //   (c) 未使用转译器；coreclr JIT 下 prefix 的运行期行为无人验证。
    // =====================================================================
    [LeanModule("G7013", "FertilityGrid 逐格肥力缓存（CalculateFertilityAt 的三重网格读降为缓存命中 + 污染单读）", 2, HostGen.V17)]
    public static class G7013
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot = manifest 行号 (420)，四类打点见 Prefix_CalculateFertilityAt（Probe.S2SlotsReady 门控）。
        private const int Slot = 417;
        public const string ContractId = "G7013.D1.5.00069.fertility-percell-cache.v1";

        public const string ContractDescription =
            "消除的成本：FertilityGrid.FertilityAt 每次查询现场复合 GetEdifice+TerrainAt+IsPolluted 三重网格读。\n" +
            "How：逐格缓存『基础肥力 + 分支标记』；污染夹取**每次现读**（IsPolluted 仍调宿主原方法）⇒ 无需污染失效面。\n" +
            "  base/flag = (有建筑 && AffectsFertility) ? (建筑def.fertility, 建筑分支) : (TerrainAt(cell).fertility, 地形分支)\n" +
            "  最终值 = 建筑分支 ? base : (BiotechActive && IsPolluted(cell) ? Mathf.Min(base, 0.5f) : base)\n" +
            "  ⇒ 与宿主分支语义逐字相同（含『建筑分支不走污染夹取』）。缓存键 = 格坐标打包（不依赖 CellIndices 布局）。\n" +
            "失效面（3 个通知锚点，与 G7011 同源）：MapEvents::Notify_TerrainChanged / ThingGrid::Register / ThingGrid::Deregister\n" +
            "  ⇒ 代际戳整体失效（不清表 ⇒ 失效本身 O(1)）。\n" +
            "Why 等价：GetEdifice/TerrainAt 的结果只随『建筑占位』与『地形放置』变化；两者变化必过上述三处通知；\n" +
            "  污染状态每次现读 ⇒ 污染变化无需失效 ⇒ 任一读取点的值与原版逐字相同。\n" +
            "不得改变：建筑分支直接返回 def.fertility 且不套 0.5 夹取；地形分支的夹取与 BiotechActive 门；\n" +
            "  GetEdifice/TerrainAt/IsPolluted 的调用对象与参数；FertilityAt 本体；不挂 PollutionGrid::SetPolluted（归 G7010）。\n" +
            "残留差异（behavior_risk = MEDIUM）：缓存内存随被查询格数增长；若存在不经 Notify_TerrainChanged 的地形写入\n" +
            "  路径则可能滞后一版（已知边界）；未用转译器；JIT 运行期行为无人验证。\n" +
            "边界：独立实现产物；未编译、未部署、未纳入交付清单（编译与完整验证由工程主流程统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00069（= DD32）—— 覆盖成本本体单面：\n" +
            "  RimWorld.FertilityGrid::CalculateFertilityAt(IntVec3)（codeSize=104）内的三重网格读\n" +
            "  （GridsUtility::GetEdifice + TerrainGrid::TerrainAt 四级回退 + PollutionGrid::IsPolluted）；\n" +
            "  上游 RimWorld.FertilityGrid::FertilityAt(IntVec3)（codeSize=8）调用点自动受益。\n" +
            "【清单里本模块不挂的部分及理由】\n" +
            "  Verse.GridsUtility::GetEdifice(IntVec3,Map)（codeSize=13）：只读访问器（map.edificeGrid[cell]），不改，仍调宿主原方法。\n" +
            "  RimWorld.WildPlantSpawner::WildPlantSpawnerTickInternal()（codeSize=371）：调用方，自动受益（每格调最多 4 次 ⇒ 缓存命中）。\n" +
            "  Verse.Triangulator::Area()（codeSize=106）：采样面来源，不改。\n" +
            "  RimWorld.WildPlantSpawner::GetDesiredPlantsCountAt(IntVec3,float32)：调用方，自动受益。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsFertilityAt = 8;
        private const int CsCalculateFertilityAt = 104;
        private const string SyntheticMember = "CalculateFertilityAt_G7013_SYNTHETIC_zzz";

        private static MethodInfo mFertilityAt, mCalculateFertilityAt, mNotifyTerrainChanged,
            mThingGridRegister, mThingGridDeregister;
        private static FieldInfo fFertilityMap, fMapEventsMap, fThingGridMap;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long hits, misses, fallbacks, faults, invalidations;

        private struct FEntry
        {
            public float Val;
            public byte Flag;   // 0 = 建筑分支, 1 = 地形分支
            public int Gen;
        }

        private sealed class FertilityState
        {
            public Map Map;
            public int Gen = 1;
            public readonly Dictionary<int, FEntry> Cache = new Dictionary<int, FEntry>();
        }

        private static readonly ConditionalWeakTable<FertilityGrid, FertilityState> States =
            new ConditionalWeakTable<FertilityGrid, FertilityState>();

        // T23 阶段2（P2B09-G7013-F01）：已见过的 FertilityState 弱引用登记表。
        // ConditionalWeakTable 不可枚举 ⇒ Clear() 若要遍历递增各图 Gen 必须另有登记面；
        // 弱引用登记在图/状态被回收后自动失效并在下次 Clear 时剪除，不引入强引用驻留。
        private static readonly List<WeakReference> AllStates = new List<WeakReference>();

        private static FertilityState StateOf(FertilityGrid g)
        {
            if (g == null) return null;
            FertilityState st;
            if (!States.TryGetValue(g, out st))
            {
                st = new FertilityState();
                States.Add(g, st);
                AllStates.Add(new WeakReference(st));
            }
            return st;
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突检查按本方法枚举真实目标面）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mFertilityAt = AccessTools.Method(typeof(FertilityGrid), "FertilityAt", new Type[] { typeof(IntVec3) });
            mCalculateFertilityAt = AccessTools.Method(typeof(FertilityGrid), "CalculateFertilityAt", new Type[] { typeof(IntVec3) });
            mNotifyTerrainChanged = AccessTools.Method(typeof(MapEvents), "Notify_TerrainChanged", new Type[] { typeof(IntVec3) });
            mThingGridRegister = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            mThingGridDeregister = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            if (mCalculateFertilityAt != null) list.Add(mCalculateFertilityAt);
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
                fFertilityMap = AccessTools.Field(typeof(FertilityGrid), "map");
                fMapEventsMap = FindMapField(typeof(MapEvents));
                fThingGridMap = FindMapField(typeof(ThingGrid));
                if (fFertilityMap == null || fMapEventsMap == null || fThingGridMap == null)
                {
                    resolveDiagnostic = "FertilityGrid/MapEvents/ThingGrid 的字段面缺失（map）";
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

        private static FieldInfo FindMapField(Type t)
        {
            FieldInfo named = AccessTools.Field(t, "map");
            if (named != null && named.FieldType == typeof(Map)) return named;
            FieldInfo[] all = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++) if (all[i].FieldType == typeof(Map)) return all[i];
            return null;
        }

        // ── 补丁 1：CalculateFertilityAt（缓存命中 ⇒ 只剩一次污染读）──
        [HarmonyPatch(typeof(FertilityGrid), "CalculateFertilityAt", new Type[] { typeof(IntVec3) })]
        private static bool Prefix_CalculateFertilityAt(FertilityGrid __instance, IntVec3 loc, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                FertilityState st = StateOf(__instance);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (st.Map == null)
                {
                    st.Map = fFertilityMap.GetValue(__instance) as Map;
                    if (st.Map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                Map map = st.Map;
                int key = (loc.x << 16) ^ (loc.z & 0xFFFF);
                FEntry e;
                bool hit = st.Cache.TryGetValue(key, out e) && e.Gen == st.Gen;
                if (!hit)
                {
                    Building ed = GridsUtility.GetEdifice(loc, map);
                    float b;
                    byte flag;
                    if (ed != null && ed.def != null && ed.def.AffectsFertility)
                    {
                        b = ed.def.fertility;
                        flag = 0;
                    }
                    else
                    {
                        TerrainDef td = map.terrainGrid.TerrainAt(loc);
                        if (td == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 宿主在此会 NRE ⇒ 原样放行
                        b = td.fertility;
                        flag = 1;
                    }
                    e = new FEntry { Val = b, Flag = flag, Gen = st.Gen };
                    st.Cache[key] = e;
                    misses++;
                }
                else hits++;
                float v = e.Val;
                if (e.Flag == 1 && ModsConfig.BiotechActive && map.pollutionGrid.IsPolluted(loc))
                    v = Mathf.Min(v, 0.5f);
                if (meter) ModuleProbe.Hit(Slot);
                __result = v;
                return false;   // 跳过宿主的三重网格读
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7013.肥力查询/前置/" + Gate.Desc(e));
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
                FertilityGrid fg = map.fertilityGrid;
                if (fg == null) return;
                FertilityState st = StateOf(fg);
                if (st == null) return;
                st.Gen++;
                if (st.Gen == int.MaxValue) { st.Gen = 1; }
                invalidations++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7013.缓存失效/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言 + 形状指纹；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7013要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7013仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 4)
                return "G7013 anchor fail: Targets()=" + tg.Length + "，要求4（CalculateFertilityAt / Notify_TerrainChanged / ThingGrid::Register / ThingGrid::Deregister）";
            if (!EnsureResolved()) return "G7013 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mFertilityAt) != CsFertilityAt)
                return "G7013 anchor fail: FertilityAt codeSize=" + S062IlScan.CodeSize(mFertilityAt) + "，要求" + CsFertilityAt + "，Block.";
            if (S062IlScan.CodeSize(mCalculateFertilityAt) != CsCalculateFertilityAt)
                return "G7013 anchor fail: CalculateFertilityAt codeSize=" + S062IlScan.CodeSize(mCalculateFertilityAt) + "，要求" + CsCalculateFertilityAt + "，Block.";

            // 成员归属实读：两个锚点必须真声明在 RimWorld.FertilityGrid 上。
            if (mFertilityAt.DeclaringType != typeof(FertilityGrid) ||
                mCalculateFertilityAt.DeclaringType != typeof(FertilityGrid))
                return "G7013 anchor fail: FertilityGrid 两个锚点的归属声明类型不符，Block.";
            if (mNotifyTerrainChanged.DeclaringType != typeof(MapEvents) ||
                mThingGridRegister.DeclaringType != typeof(ThingGrid) ||
                mThingGridDeregister.DeclaringType != typeof(ThingGrid))
                return "G7013 anchor fail: 失效锚点的归属声明类型不符，Block.";

            // 负对照：编造成员名必须解析不到（判据空转检测）。
            if (AccessTools.Method(typeof(FertilityGrid), SyntheticMember, new Type[0]) != null)
                return "G7013 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            hits = misses = fallbacks = faults = invalidations = 0;
            // T23 阶段2（P2B09-G7013-F01）：递增全部已登记状态的代际戳。调用时机由 Core 决定——
            // 重新激活回 Active 之前必先调 Clear（Core 切回 true 前清旁路期缓存的既有语义），
            // 换图/干净卸载路径同样经 Clear。模块停用（含软旁路期）期间 InvalidateMap 因
            // Gate.CanUse 门直接返回、不递增 Gen，地形/建筑变化不会失效旧缓存；本递增发生在
            // 「缓存可能变脏之后、Prefix 命中判定（e.Gen == st.Gen）之前」，保证重新启用后的
            // 首次查询不命中停用期残留的旧条目，按现行地形/建筑值重算。递增口径与 InvalidateMap 一致。
            for (int i = AllStates.Count - 1; i >= 0; i--)
            {
                FertilityState st = AllStates[i].Target as FertilityState;
                if (st == null) { AllStates.RemoveAt(i); continue; }
                st.Gen++;
                if (st.Gen == int.MaxValue) { st.Gen = 1; }
            }
        }

        public static string Diagnostics()
        {
            return "G7013 命中=" + hits + "｜未命中=" + misses + "｜退回原体=" + fallbacks +
                   "｜失效=" + invalidations + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7013 命中=" + hits + "｜未命中=" + misses + "｜退回原体=" + fallbacks +
                   "｜失效=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 可证伪的检验用读数（供测试验证使用）──
        /// <summary>返回该图肥力缓存中已算过的格数；-1 = 无缓存状态。</summary>
        public static int CachedCellCount(FertilityGrid grid)
        {
            if (grid == null) return -1;
            FertilityState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return -1;
            return st.Cache.Count;
        }

        /// <summary>该图缓存的当前代际号（每次失效 +1）。</summary>
        public static int CacheGeneration(FertilityGrid grid)
        {
            if (grid == null) return -1;
            FertilityState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return -1;
            return st.Gen;
        }

        // 【需主流程登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7013", typeof(G7013), nameof(G7013.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7013.Bind"),
        //  2) build-17.rsp 追加行（带双引号绝对路径）：
        
        //  3) Core.cs 共存表：本模块与 G7011 共挂 Verse.MapEvents::Notify_TerrainChanged(IntVec3)、
        //     Verse.ThingGrid::Register(Verse.Thing)、Verse.ThingGrid::Deregister(Verse.Thing,System.Boolean) 三个靶
        //     ⇒ 需登记 (G7011,G7013) 共存豁免 3 行（否则 Core.cs 未登记的重叠仍然 Block）。
        

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7013);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(FertilityGrid), "CalculateFertilityAt", new Type[] { typeof(IntVec3) });
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_CalculateFertilityAt", BF)));
            MethodBase t1 = AccessTools.Method(typeof(MapEvents), "Notify_TerrainChanged", new Type[] { typeof(IntVec3) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_Notify_TerrainChanged", BF)));
            MethodBase t2 = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            if (t2 != null) harmony.Patch(t2, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Register", BF)));
            MethodBase t3 = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            if (t3 != null) harmony.Patch(t3, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Deregister", BF)));
        }
    }
}
