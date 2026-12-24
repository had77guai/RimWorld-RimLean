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
    
    //   「SubstructureGrid overlay 每真格遍历全部引力引擎、MarkDirty 每次全量遍历殖民建筑，成本=格数×引擎数」
    //
    // 合同首句（逐字，禁写「预计提升 X%」）：
    
    //   MarkDirty 每次全量遍历殖民建筑』成本面。
    //
    // ── 1.7 宿主现场（IL 实读）──
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ overlay 每真格成本 = 引擎数 次 HashSet 查询（格数 × 引擎数）；
    
    //
    // ── 消除手段（两半都做，均保持行为等价）──
    //   【上半 · overlay 每格遍历全部引擎】
    //     维护「全部引擎 ValidSubstructure 的并集」（格索引 HashSet<int>）：
    //       · 引擎列表：与宿主同款——**每 tick 刷新一次** AllBuildingsColonistOfClass<Building_GravEngine>；
    //       · 并集：仅在 ①引擎列表内容变化 ②任一引擎的 ValidSubstructure 被重算 时重建；
    //       · 每格查询 = 并集.Contains(index)（**1 次查找**）取代宿主的「引擎数次查找」。
    //     Why 等价：宿主输出是布尔「∃ 引擎 ∈ 列表：cell ∈ engine.ValidSubstructure」，
    //       且非子结构格一律 Disconnected；并集构建时**只收子结构格**（与宿主 IsSubstructure 判定同款）
    //       ⇒ 并集.Contains(index) 与宿主逐引擎试探逐格相同。
    //   【下半 · MarkDirty 全量遍历殖民建筑】
    //     维护**殖民引力引擎登记表**（每 ListerBuildings 实例一份）：
    //       · 初值 = AllBuildingsColonistOfClass<Building_GravEngine>() 的逐字结果（懒初始化，一次 O(殖民建筑数)）；
    //       · 此后由 Verse.ListerBuildings::Add / Remove 两个钩子实时维护。
    //     Why 等价（1.7 全程序集实读）：
    //       ① 宿主 MarkDirty 的语义 = {b ∈ allBuildingsColonist : b is Building_GravEngine} 中每个 b
    //          置 substructureDirty = true，随后 get_Drawer().SetDirty()；
    //       ② allBuildingsColonist 是 **[Public, InitOnly] 只读字段**（成员面实读）⇒ 其成员只能经
    //          List API 变更，而**唯一触碰它的两个入口**是 ListerBuildings::Add / Remove
    //          （IL 实读：Add 的调用者 = Building::SpawnSetup / Building::SetFaction；
    
    //            Notify_FactionRemoved 只动 allBuildingsNonColonist 且经 Thing::SetFaction 转出）；
    //       ③ 登记表 ≡ 该集合（Add 时按宿主同款判定：引力引擎 且 Faction == Faction.OfPlayer；
    //          Remove 时无条件摘除），且**新鲜度与宿主现扫一致**（宿主每次现扫当前列表，登记表实时跟随事件）；
    //       ④ 顺序等价：宿主先标脏全部引擎、再 get_Drawer().SetDirty()；本模块同序；
    //       ⑤ 成本：宿主 O(殖民建筑数) → 本模块 O(引力引擎数)。
    //
    // ── 与已装模块的目标重叠事实（交主流程登记，本模块不自行假设豁免）──
    //   **Verse.GlowGrid / SubstructureGrid::MarkDirty 与已装的 G7003 目标重叠**：
    //   G7003 在该目标上挂的是 **void 前缀**（Harmony 的 void 前缀永不跳原体）⇒ 宿主 MarkDirty 的
    //   「全量遍历殖民建筑」**照跑**，G7003 在该目标上只做观测（登记整层失效）⇒ 该成本此前**未被消除**。
    //   本模块按既有裁定补挂该目标（写集与 G7003 不相交：G7003 只写自己的缓存表，本模块只写引擎的
    //   substructureDirty 与自身登记表）⇒ **需在 Core.cs 登记 (G7003, G7014) 共存豁免**。
    //
    // ── 不得改变项 ──
    //   (1) overlay 每格输出的颜色（Connected / Disconnected）与宿主逐格相同；
    //   (2) overlay 引擎列表的刷新节奏（每 tick 一次）与宿主逐字一致；
    //   (3) MarkDirty 的效果集合（被置脏的引擎集合）与宿主逐对象相同，置脏顺序与副作用顺序同宿主；
    //   (4) 各引擎的 ValidSubstructure 内容一字不改（只读不改）；
    //   (5) **不挂 Verse.TerrainGrid::DoTerrainChangedEffects**（它是 MarkDirty 的触发方，不是成本本体）；
    //   (6) 不挂 Verse.GlowGrid::DirtyCell / Verse.MapDrawer::MapMeshDirty（目标面边界：归 G7006 / G7004）。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 登记表依赖 ListerBuildings::Add / Remove 覆盖全部成员变更；若换代后出现第三条成员变更路径，
    //       登记表会漏一个引擎 ⇒ 该引擎不会被置脏（残留差异面，Validate 端按形状指纹拦截）。
    //   (b) 宿主 Add 的「自然岩早退」分支对引力引擎不适用（引力引擎的 def.building.isNaturalRock 恒为 false）。
    //   (c) overlay 的并集是快照，失效到重建之间存在窗口（≤ 一次并集重建）。
    //   (d) 未使用转译器；coreclr JIT 下 prefix/postfix 的运行期行为无人验证。
    // =====================================================================
    [LeanModule("G7014", "SubstructureGrid overlay 每真格遍历全部引力引擎 + MarkDirty 全量遍历殖民建筑（两半都改为 O(引擎数)）", 2, HostGen.V17)]
    public static class G7014
    {
        public static ModuleState State;
        public const string ContractId = "G7014.D1.5.00071.substructure-overlay-engine-union.v2";

        public const string ContractDescription =
            "消除的成本：SubstructureGrid overlay 每真格遍历全部引力引擎、MarkDirty 每次全量遍历殖民建筑。\n" +
            "How（两半都做，均行为等价）\n" +
            "  上半 · overlay：维护『全部引擎 ValidSubstructure 的并集』（格索引 HashSet<int>）；\n" +
            "    引擎列表与宿主同款每 tick 刷新一次 AllBuildingsColonistOfClass<Building_GravEngine>；\n" +
            "    并集仅在 ①引擎列表内容变化 ②任一引擎 UpdateSubstructureIfNeeded 被调 时重建；\n" +
            "    每格查询 = 并集.Contains(index)（**1 次查找**）取代宿主的『引擎数次 HashSet 查询』。\n" +
            "  下半 · MarkDirty：维护『殖民引力引擎登记表』（每 ListerBuildings 实例一份）；\n" +
            "    初值 = AllBuildingsColonistOfClass<Building_GravEngine> 的逐字结果（懒初始化一次）；\n" +
            "    此后由 Verse.ListerBuildings::Add / Remove 两个钩子实时维护；\n" +
            "    MarkDirty 前缀：逐引擎置 substructureDirty = true（substructureDirty 是 Public 字段），\n" +
            "      再 get_Drawer.SetDirty（与宿主同序），然后跳原体 ⇒ 省掉宿主那次 O(殖民建筑数) 的全量遍历。\n" +
            "Why 等价\n" +
            "  上半：宿主输出是布尔「∃ 引擎 ∈ 列表：cell ∈ engine.ValidSubstructure」且非子结构格一律 Disconnected；\n" +
            "    并集构建时只收子结构格（与宿主 IsSubstructure 判定同款）⇒ 逐格相同。\n" +
            "  下半：allBuildingsColonist 是 [Public, InitOnly] 只读字段，其成员只能经 ListerBuildings::Add / Remove 变更\n" +
            "    （1.7 全程序集实读：Add 的调用者 = Building::SpawnSetup / Building::SetFaction；\n" +
            "      Remove 的调用者 = Building::DeSpawn / Building::SetFaction；Notify_FactionRemoved 只动 nonColonist）；\n" +
            "    登记表 ≡ {b ∈ allBuildingsColonist : b is Building_GravEngine}，且新鲜度与宿主现扫一致；\n" +
            "    置脏顺序与副作用顺序同宿主 ⇒ 逐对象等价。\n" +
            "目标重叠事实：本模块挂 Verse.SubstructureGrid::MarkDirty，与已装的 G7003 目标重叠；\n" +
            "  G7003 在该目标上是 **void 前缀**（Harmony 的 void 前缀永不跳原体）⇒ 宿主原遍历照跑，\n" +
            "  即该成本此前未被 G7003 消除 ⇒ 需在 Core.cs 登记 (G7003, G7014) 共存豁免（本模块不自行假设豁免已存在）。\n" +
            "不得改变：overlay 每格输出颜色；overlay 引擎列表刷新节奏；MarkDirty 被置脏的引擎集合与副作用顺序；\n" +
            "  各引擎 ValidSubstructure 内容（只读）；不挂 Verse.TerrainGrid::DoTerrainChangedEffects；\n" +
            "  不挂 Verse.GlowGrid::DirtyCell 与 Verse.MapDrawer::MapMeshDirty（归 G7006 / G7004）。\n" +
            "残留差异（behavior_risk = MEDIUM）：登记表依赖 Add / Remove 覆盖全部成员变更（换代若有第三条路径则漏一个引擎）；\n" +
            "  宿主 Add 的自然岩早退分支对引力引擎不适用；overlay 并集是快照（窗口 ≤ 一次并集重建）；\n" +
            "  未用转译器；JIT 运行期行为无人验证。\n" +
            "边界：独立实现产物；未编译、未部署、未纳入交付清单（编译与完整验证由工程主流程统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00071（= DD33）—— 覆盖成本本体的两半：\n" +
            "  上半：RimWorld.SubstructureGrid::CellBoolDrawerGetExtraColorInt(int32)（codeSize=189）内\n" +
            "    『每个真格遍历全部引力引擎调 ValidSubstructureAt ⇒ 格数 × 引擎数』。\n" +
            "  下半：RimWorld.SubstructureGrid::MarkDirty()（codeSize=68）内\n" +
            "    『AllBuildingsColonistOfClass<Building_GravEngine>() 全量遍历殖民建筑 ⇒ 地格数 × 殖民建筑数』。\n" +
            "【清单里本模块不挂的部分及理由】\n" +
            "  RimWorld.Building_GravEngine::ValidSubstructureAt(IntVec3)（codeSize=13）：只读查询（HashSet.Contains），不改。\n" +
            "  Verse.TerrainGrid::DoTerrainChangedEffects(IntVec3,TerrainDef×3)（codeSize=947）：它是 MarkDirty 的**触发方**\n" +
            "    （1.7 实读：DoTerrainChangedEffects → SubstructureGrid::MarkDirty），不是成本本体 ⇒ 不挂；\n" +
            "    本模块对 MarkDirty 的加速对该触发路径自动生效。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsCellBoolDrawerGetExtraColorInt = 189;
        private const int CsValidSubstructureAt = 13;
        private const int CsMarkDirty = 68;
        private const int CsListerAdd = 266;   // Verse.ListerBuildings::Add 的 body 尺寸（1.7 实读）
        private const string SyntheticMember = "CellBoolDrawerGetExtraColorInt_G7014_SYNTHETIC_zzz";

        private static MethodInfo mCellBoolDrawerGetExtraColorInt, mValidSubstructureAt, mMarkDirty,
            mUpdateSubstructureIfNeeded, mListerAdd, mListerRemove;
        private static MethodInfo mAllGravEngines, mValidSubstructureGetter, mCellToIndex, mFoundationAt, mIsSubstructure;
        private static FieldInfo fSubstructureMap, fConnectedColor, fDisconnectedColor;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long unionBuilds, hits, misses, fallbacks, faults, invalidations,
            markDirtyCalls, markDirtyEngines, registryAdds, registryRemoves, registryInits;

        private sealed class SubState
        {
            public Map Map;
            public int EnginesTick = -1;
            public bool UnionDirty = true;
            public List<Building_GravEngine> Engines = new List<Building_GravEngine>();
            public readonly HashSet<int> Union = new HashSet<int>();
        }

        /// <summary>殖民引力引擎登记表（每 ListerBuildings 实例一份）。</summary>
        private sealed class Registry
        {
            public bool Initialized;
            public bool Doubt;   // 登记表不可信 ⇒ MarkDirty 一律放行宿主原体
            public readonly List<Building_GravEngine> Engines = new List<Building_GravEngine>();
        }

        private static readonly ConditionalWeakTable<SubstructureGrid, SubState> States =
            new ConditionalWeakTable<SubstructureGrid, SubState>();

        private static readonly ConditionalWeakTable<ListerBuildings, Registry> Registries =
            new ConditionalWeakTable<ListerBuildings, Registry>();

        private static SubState StateOf(SubstructureGrid g)
        {
            if (g == null) return null;
            return States.GetValue(g, delegate { return new SubState(); });
        }

        private static Registry RegistryOf(ListerBuildings l)
        {
            if (l == null) return null;
            return Registries.GetValue(l, delegate { return new Registry(); });
        }

        private const int Slot = 420;
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突检查按本方法枚举真实目标面）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mCellBoolDrawerGetExtraColorInt = AccessTools.Method(typeof(SubstructureGrid), "CellBoolDrawerGetExtraColorInt", new Type[] { typeof(int) });
            mMarkDirty = AccessTools.Method(typeof(SubstructureGrid), "MarkDirty", new Type[0]);
            mUpdateSubstructureIfNeeded = AccessTools.Method(typeof(Building_GravEngine), "UpdateSubstructureIfNeeded", new Type[] { typeof(bool) });
            mListerAdd = AccessTools.Method(typeof(ListerBuildings), "Add", new Type[] { typeof(Building) });
            mListerRemove = AccessTools.Method(typeof(ListerBuildings), "Remove", new Type[] { typeof(Building) });
            if (mCellBoolDrawerGetExtraColorInt != null) list.Add(mCellBoolDrawerGetExtraColorInt);
            if (mMarkDirty != null) list.Add(mMarkDirty);
            if (mUpdateSubstructureIfNeeded != null) list.Add(mUpdateSubstructureIfNeeded);
            if (mListerAdd != null) list.Add(mListerAdd);
            if (mListerRemove != null) list.Add(mListerRemove);
            return list.ToArray();
        }

        // ── 反射句柄 ──
        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fSubstructureMap = AccessTools.Field(typeof(SubstructureGrid), "map");
                fConnectedColor = AccessTools.Field(typeof(GravshipUtility), "ConnectedSubstructureColor");
                fDisconnectedColor = AccessTools.Field(typeof(GravshipUtility), "DisconnectedSubstructureColor");
                mAllGravEngines = MakeAllGravEngines();
                mValidSubstructureGetter = AccessTools.PropertyGetter(typeof(Building_GravEngine), "ValidSubstructure");
                mValidSubstructureAt = AccessTools.Method(typeof(Building_GravEngine), "ValidSubstructureAt", new Type[] { typeof(IntVec3) });
                mCellToIndex = AccessTools.Method(typeof(CellIndices), "CellToIndex", new Type[] { typeof(IntVec3) });
                mFoundationAt = AccessTools.Method(typeof(TerrainGrid), "FoundationAt", new Type[] { typeof(int) });
                mIsSubstructure = AccessTools.PropertyGetter(typeof(TerrainDef), "IsSubstructure");
                if (fSubstructureMap == null || fConnectedColor == null || fDisconnectedColor == null
                    || mAllGravEngines == null || mValidSubstructureGetter == null || mValidSubstructureAt == null || mCellToIndex == null
                    || mFoundationAt == null || mIsSubstructure == null)
                {
                    resolveDiagnostic = "SubstructureGrid/GravshipUtility/ListerBuildings/CellIndices/TerrainGrid 的字段或方法面缺失";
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

        private static MethodInfo MakeAllGravEngines()
        {
            MethodInfo[] all = typeof(ListerBuildings).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "AllBuildingsColonistOfClass") continue;
                if (!all[i].IsGenericMethodDefinition) continue;
                return all[i].MakeGenericMethod(typeof(Building_GravEngine));
            }
            return null;
        }

        // ── 补丁 1：overlay 每格回调（并集查表取代逐引擎试探）──
        [HarmonyPatch(typeof(SubstructureGrid), "CellBoolDrawerGetExtraColorInt", new Type[] { typeof(int) })]
        private static bool Prefix_CellBoolDrawerGetExtraColorInt(SubstructureGrid __instance, int index, ref Color __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                SubState st = StateOf(__instance);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (st.Map == null)
                {
                    st.Map = fSubstructureMap.GetValue(__instance) as Map;
                    if (st.Map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                if (!EnsureUnion(st, st.Map)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool connected = st.Union.Contains(index);
                if (connected) hits++; else misses++;
                __result = (Color)fConnectedColor.GetValue(null);
                if (!connected) __result = (Color)fDisconnectedColor.GetValue(null);
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过宿主的「逐引擎试探」循环
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7014.overlay 并集查表/前置/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 补丁 2：MarkDirty（登记表取代宿主「全量遍历殖民建筑」）──
        //   宿主语义：{b ∈ allBuildingsColonist : b is Building_GravEngine} 中每个 b 置 substructureDirty = true，
        //             随后 get_Drawer().SetDirty()。本模块逐对象等价，只把 O(殖民建筑数) 换成 O(引力引擎数)。
        [HarmonyPatch(typeof(SubstructureGrid), "MarkDirty", new Type[0])]
        private static bool Prefix_MarkDirty(SubstructureGrid __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Map map = fSubstructureMap.GetValue(__instance) as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ListerBuildings lister = map.listerBuildings;
                if (lister == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Registry reg = RegistryOf(lister);
                if (reg == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureRegistry(lister, reg)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 登记表不可信 ⇒ 放行原体
                List<Building_GravEngine> engines = reg.Engines;
                for (int i = 0; i < engines.Count; i++)
                {
                    Building_GravEngine e = engines[i];
                    if (e == null) continue;
                    e.substructureDirty = true;     // Public 字段（成员面实读：Public 字段，非属性）
                }
                markDirtyCalls++;
                markDirtyEngines += engines.Count;
                __instance.Drawer.SetDirty();         // 与宿主同序：先标脏全部引擎，再置 drawer 脏
                if (meter) ModuleProbe.Hit(Slot);
                return false;                         // 跳过宿主的 O(殖民建筑数) 全量遍历
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7014.MarkDirty 加速/前置/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 补丁 3：引擎子结构集合重算（overlay 并集失效）──
        [HarmonyPatch(typeof(Building_GravEngine), "UpdateSubstructureIfNeeded", new Type[] { typeof(bool) })]
        private static void Postfix_UpdateSubstructureIfNeeded(Building_GravEngine __instance, bool regenerateSectionLayers)
        {
            try
            {
                Map map = __instance.Map;
                if (map == null) return;
                SubstructureGrid sg = map.substructureGrid;
                if (sg == null) return;
                SubState st = StateOf(sg);
                if (st == null) return;
                st.UnionDirty = true;
                invalidations++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7014.引擎集合变更/后置/" + Gate.Desc(e));
            }
        }

        // ── 补丁 4：ListerBuildings::Add（登记表新增；宿主侧 allBuildingsColonist 的唯一入口之一）──
        [HarmonyPatch(typeof(ListerBuildings), "Add", new Type[] { typeof(Building) })]
        private static void Postfix_ListerAdd(ListerBuildings __instance, Building b)
        {
            try
            {
                if (b == null) return;
                Building_GravEngine e = b as Building_GravEngine;
                if (e == null) return;
                
                if (b.Faction != Faction.OfPlayer) return;
                Registry reg = RegistryOf(__instance);
                if (reg == null || reg.Doubt) return;
                reg.Engines.Add(e);
                registryAdds++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7014.登记表新增/后置/" + Gate.Desc(e));
            }
        }

        // ── 补丁 5：ListerBuildings::Remove（登记表移除；宿主侧 allBuildingsColonist 的唯一入口之二）──
        [HarmonyPatch(typeof(ListerBuildings), "Remove", new Type[] { typeof(Building) })]
        private static void Postfix_ListerRemove(ListerBuildings __instance, Building b)
        {
            try
            {
                if (b == null) return;
                Building_GravEngine e = b as Building_GravEngine;
                if (e == null) return;
                Registry reg = RegistryOf(__instance);
                if (reg == null || reg.Doubt) return;
                if (reg.Engines.Remove(e)) registryRemoves++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7014.登记表移除/后置/" + Gate.Desc(e));
            }
        }

        // ── overlay 并集维护 ──
        private static bool EnsureUnion(SubState st, Map map)
        {
            int tick = 0;
            try
            {
                TickManager tm = Find.TickManager;
                if (tm != null) tick = tm.TicksGame;
            }
            catch (Exception) { tick = 0; }

            if (st.EnginesTick != tick)
            {
                st.EnginesTick = tick;
                object srcObj = mAllGravEngines.Invoke(map.listerBuildings, null);
                IEnumerable<Building_GravEngine> src = srcObj as IEnumerable<Building_GravEngine>;
                List<Building_GravEngine> fresh = new List<Building_GravEngine>();
                if (src != null)
                {
                    foreach (Building_GravEngine e in src) if (e != null) fresh.Add(e);
                }
                if (!SameEngines(st.Engines, fresh)) st.UnionDirty = true;
                st.Engines = fresh;
            }

            if (!st.UnionDirty) return true;

            st.Union.Clear();
            for (int i = 0; i < st.Engines.Count; i++)
            {
                Building_GravEngine e = st.Engines[i];
                object setObj = mValidSubstructureGetter.Invoke(e, null);
                HashSet<IntVec3> set = setObj as HashSet<IntVec3>;
                if (set == null) continue;
                foreach (IntVec3 c in set)
                {
                    object idxObj = mCellToIndex.Invoke(map.cellIndices, new object[] { c });
                    int idx = Convert.ToInt32(idxObj);
                    if (idx < 0) continue;
                    if (!IsSubstructureCell(map, idx)) continue;   // 与宿主同款：非子结构格一律 Disconnected
                    st.Union.Add(idx);
                }
            }
            st.UnionDirty = false;
            unionBuilds++;
            return true;
        }

        // ── 登记表维护 ──
        private static bool EnsureRegistry(ListerBuildings lister, Registry reg)
        {
            if (reg.Doubt) return false;
            if (reg.Initialized) return true;
            try
            {
                object srcObj = mAllGravEngines.Invoke(lister, null);
                IEnumerable<Building_GravEngine> src = srcObj as IEnumerable<Building_GravEngine>;
                List<Building_GravEngine> fresh = new List<Building_GravEngine>();
                if (src != null)
                {
                    foreach (Building_GravEngine e in src) if (e != null) fresh.Add(e);
                }
                reg.Engines.Clear();
                reg.Engines.AddRange(fresh);
                reg.Initialized = true;
                registryInits++;
                return true;
            }
            catch (Exception ex)
            {
                reg.Doubt = true;   // 登记表不可信 ⇒ MarkDirty 一律放行原体（宁可无收益，不可少标一个引擎）
                faults++;
                Gate.Block(State, "G7014.登记表初始化/" + Gate.Desc(ex));
                return false;
            }
        }

        private static bool SameEngines(List<Building_GravEngine> a, List<Building_GravEngine> b)
        {
            if (a == null || b == null) return false;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static bool IsSubstructureCell(Map map, int index)
        {
            object tdObj = mFoundationAt.Invoke(map.terrainGrid, new object[] { index });
            if (tdObj == null) return false;
            object v = mIsSubstructure.Invoke(tdObj, null);
            return v is bool && (bool)v;
        }

        // ── Validate：锚点断言 + 形状指纹；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7014要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7014仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 5)
                return "G7014 anchor fail: Targets()=" + tg.Length + "，要求5（CellBoolDrawerGetExtraColorInt / MarkDirty / UpdateSubstructureIfNeeded / ListerBuildings::Add / ListerBuildings::Remove）";
            if (!EnsureResolved()) return "G7014 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mCellBoolDrawerGetExtraColorInt) != CsCellBoolDrawerGetExtraColorInt)
                return "G7014 anchor fail: CellBoolDrawerGetExtraColorInt codeSize=" + S062IlScan.CodeSize(mCellBoolDrawerGetExtraColorInt) + "，要求" + CsCellBoolDrawerGetExtraColorInt + "，Block.";
            if (S062IlScan.CodeSize(mValidSubstructureAt) != CsValidSubstructureAt)
                return "G7014 anchor fail: ValidSubstructureAt codeSize=" + S062IlScan.CodeSize(mValidSubstructureAt) + "，要求" + CsValidSubstructureAt + "，Block.";
            if (S062IlScan.CodeSize(mMarkDirty) != CsMarkDirty)
                return "G7014 anchor fail: SubstructureGrid::MarkDirty codeSize=" + S062IlScan.CodeSize(mMarkDirty) + "，要求" + CsMarkDirty + "，Block.";
            if (S062IlScan.CodeSize(mListerAdd) != CsListerAdd)
                return "G7014 anchor fail: ListerBuildings::Add codeSize=" + S062IlScan.CodeSize(mListerAdd) + "，要求" + CsListerAdd + "，Block.";

            // 成员归属实读：五个靶必须真声明在各自宿主类型上。
            if (mCellBoolDrawerGetExtraColorInt.DeclaringType != typeof(SubstructureGrid) ||
                mMarkDirty.DeclaringType != typeof(SubstructureGrid))
                return "G7014 anchor fail: SubstructureGrid 两个锚点的归属声明类型不符，Block.";
            if (mUpdateSubstructureIfNeeded.DeclaringType != typeof(Building_GravEngine) ||
                mValidSubstructureAt.DeclaringType != typeof(Building_GravEngine))
                return "G7014 anchor fail: Building_GravEngine 两个锚点的归属声明类型不符，Block.";
            if (mListerAdd.DeclaringType != typeof(ListerBuildings) ||
                mListerRemove.DeclaringType != typeof(ListerBuildings))
                return "G7014 anchor fail: ListerBuildings 两个锚点的归属声明类型不符，Block.";

            // 负对照：编造成员名必须解析不到（判据空转检测）。
            if (AccessTools.Method(typeof(SubstructureGrid), SyntheticMember, new Type[] { typeof(int) }) != null)
                return "G7014 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            unionBuilds = hits = misses = fallbacks = faults = invalidations = 0;
            markDirtyCalls = markDirtyEngines = registryAdds = registryRemoves = registryInits = 0;
        }

        public static string Diagnostics()
        {
            return "G7014 并集重建=" + unionBuilds + "｜并集命中=" + hits + "｜未命中=" + misses +
                   "｜MarkDirty调用=" + markDirtyCalls + "｜MarkDirty置脏引擎数=" + markDirtyEngines +
                   "｜登记表增=" + registryAdds + "｜登记表减=" + registryRemoves + "｜登记表初始化=" + registryInits +
                   "｜退回原体=" + fallbacks + "｜失效=" + invalidations + "｜故障=" + faults +
                   "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        // ── 可证伪的检验用读数（供测试验证使用）──
        /// <summary>返回该图 overlay 并集当前的格数；-1 = 无缓存状态。</summary>
        public static int UnionCellCount(SubstructureGrid grid)
        {
            if (grid == null) return -1;
            SubState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return -1;
            return st.Union.Count;
        }

        /// <summary>overlay 并集是否处于待重建状态。</summary>
        public static bool UnionDirty(SubstructureGrid grid)
        {
            if (grid == null) return false;
            SubState st = null;
            if (!States.TryGetValue(grid, out st) || st == null) return false;
            return st.UnionDirty;
        }

        /// <summary>返回该图的殖民引力引擎登记表条目数；-1 = 无登记表状态（未初始化）。</summary>
        public static int RegistryEngineCount(ListerBuildings lister)
        {
            if (lister == null) return -1;
            Registry reg = null;
            if (!Registries.TryGetValue(lister, out reg) || reg == null) return -1;
            return reg.Engines.Count;
        }

        /// <summary>登记表是否处于「不可信」状态（true ⇒ MarkDirty 一律放行宿主原体）。</summary>
        public static bool RegistryDoubt(ListerBuildings lister)
        {
            if (lister == null) return true;
            Registry reg = null;
            if (!Registries.TryGetValue(lister, out reg) || reg == null) return true;
            return reg.Doubt;
        }

        // 【需主流程登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7014", typeof(G7014), nameof(G7014.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7014.Bind"),
        //  2) build-17.rsp 追加行（带双引号绝对路径）：
        
        //  3) Core.cs 共存表：**本模块与已装的 G7003 同挂 Verse.RimWorld.SubstructureGrid::MarkDirty()**
        //     （G7003 在该目标上是 void 前缀 ⇒ 只观测、不跳原体 ⇒ 与本模块写集不相交）
        //     ⇒ 需登记 (G7003, G7014) 共存豁免 1 行（本模块不自行假设豁免已存在）。
        //     其余 4 个靶（SubstructureGrid::CellBoolDrawerGetExtraColorInt /
        //     Building_GravEngine::UpdateSubstructureIfNeeded / ListerBuildings::Add / ListerBuildings::Remove）
        //     与已装模块实测零目标重叠。
        

        public static string Report()
        {
            return "G7014 并集重建=" + unionBuilds + "｜并集命中=" + hits + "｜未命中=" + misses + "｜MarkDirty调用=" + markDirtyCalls + "｜MarkDirty置脏引擎数=" + markDirtyEngines + "｜登记表增=" + registryAdds + "｜登记表减=" + registryRemoves + "｜登记表初始化=" + registryInits + "｜退回原体=" + fallbacks + "｜失效=" + invalidations + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7014);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(SubstructureGrid), "CellBoolDrawerGetExtraColorInt", new Type[] { typeof(int) });
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_CellBoolDrawerGetExtraColorInt", BF)));
            MethodBase t1 = AccessTools.Method(typeof(SubstructureGrid), "MarkDirty", new Type[0]);
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_MarkDirty", BF)));
            MethodBase t2 = AccessTools.Method(typeof(Building_GravEngine), "UpdateSubstructureIfNeeded", new Type[] { typeof(bool) });
            if (t2 != null) harmony.Patch(t2, postfix: new HarmonyMethod(self.GetMethod("Postfix_UpdateSubstructureIfNeeded", BF)));
            MethodBase t3 = AccessTools.Method(typeof(ListerBuildings), "Add", new Type[] { typeof(Building) });
            if (t3 != null) harmony.Patch(t3, postfix: new HarmonyMethod(self.GetMethod("Postfix_ListerAdd", BF)));
            MethodBase t4 = AccessTools.Method(typeof(ListerBuildings), "Remove", new Type[] { typeof(Building) });
            if (t4 != null) harmony.Patch(t4, postfix: new HarmonyMethod(self.GetMethod("Postfix_ListerRemove", BF)));
        }
    }
}
