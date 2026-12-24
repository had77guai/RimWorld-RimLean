using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    
    //
    //   合同首句（逐字，禁写「预计提升 X%」）：
    
    //
    // ── 1.7 宿主程序集现场取证（只读转储，未加载未执行）──────────────────────────
    
    //   sha16 ：82387f78262461e5（本地实算，与给定值一致）
    //
    
    
    //       ⇒ **真正的包围盒扫描在编译器生成的迭代器里**：
    
    
    
    
    
    
    
    
    //       ⇒ 产出顺序 = **z 外层、x 内层**，本模块的缓存列表逐字照此顺序建。
    //
    
    
    
    //       枚举器走完仍无命中 ⇒ Log.Error(region.ToString()) 并返回 extentsClose.RandomCell
    //
    
    
    
    
    //            用原始字节逐条确认，不凭记忆）
    
    //
    
    //       ⚠ **宿主自带缓存**：cachedCellCount 字段（1.7 实测 attrs=Private），首次 -1 ⇒ 算一次后写回。
    //       ⇒ 本模块对 get_CellCount **仅校验、不改**（既定要求）。
    //
    // ── 消除手段 ──
    //   外部 ConditionalWeakTable<Region, CellCache> 缓存该 Region 实例的 cell 列表
    //   （List<IntVec3> 按宿主产出顺序 + HashSet<IntVec3> 供 O(1) 归属判定）。
    //   首次按 extentsClose 包围盒逐格 GetRegionAt_NoRebuild_InvalidAllowed 比对算一次，
    //   之后同实例命中、零次再扫。
    //   **失效由「Region 重建即新实例」保证**：新键自动 miss；旧实例 valid=false ⇒ 不接管、回落原版。
    //
    // ── 不得改变项 ──
    //   ① get_Cells 的产出序列（成员与顺序）逐项相同（含 IntVec3 第二参恒 0）。
    //   ② get_AnyCell 的「CellRect 枚举顺序里第一个属于本 region 的 cell」。
    //   ③ get_RandomCell 的 **RNG 消耗**（每轮恰好一次 CellRect::get_RandomCell，最多 1000 轮，
    //      命中即停）—— 本模块逐字复刻该循环 ⇒ 全局随机流不动。
    //   ④ get_AnyCell 的兜底（枚举器走空 ⇒ Log.Error + extentsClose.RandomCell）**一字不改**：
    //      本模块在该情形下**不接管**，让原体自己跑。
    //   ⑤ get_CellCount 宿主自带缓存的写入（**不改**）。
    //
    // ── 同靶检查 ──
    
    //   RegionGrid::GetRegionAt_NoRebuild_InvalidAllowed 四个 MethodBase **0 命中** ⇒ **无重叠**。
    //   （当前唯一与 RegionGrid 相关的模块是 G2179，挂 RegionGrid::RoomRemoved(Room)，不同 MethodBase。）
    // =====================================================================
    [LeanModule("G6996", "Region cell list cached per region instance (bbox rescan removed)", 2, HostGen.V17)]
    public static class G6996
    {
        public static ModuleState State;
        public const string ContractId = "G6996.D3.3.00044.region-cell-list-cache.v1";

        public const string ContractDescription =
            "本模块消除『Region::get_Cells/get_AnyCell/RandomCell 每次重扫包围盒并逐格 GetRegionAt』成本面。\n"
            + "怎么：外部 ConditionalWeakTable<Region, CellCache> 缓存该 Region 实例的 cell 列表\n"
            + "  （List<IntVec3> 按宿主产出顺序 + HashSet<IntVec3> 供 O(1) 归属判定）。\n"
            + "  首次按 extentsClose 包围盒**逐格** GetRegionAt_NoRebuild_InvalidAllowed 比对算一次，\n"
            + "  之后同实例命中、零次再扫。\n"
            + "失效由『Region 重建即新实例』保证：新键自动 miss；旧实例 valid=false ⇒ 不接管、回落原版。\n"
            + "  （⚠ 本方案是**纯托管副作用表**，不改游戏类型定义，不涉及类型布局。）\n"
            + "三个入口都接：get_Cells（返回缓存列表）、get_AnyCell（用宿主 CellRect 枚举器顺序取首个命中）、\n"
            + "  get_RandomCell（逐字复刻 1000 轮随机循环，RNG 消耗与原版完全一致）。\n"
            + "get_CellCount 宿主自带 cachedCellCount 缓存 ⇒ **仅校验、不改**。\n"
            + "不得改变：get_Cells 的序列成员与顺序；get_AnyCell 的命中判定与兜底（Log.Error + RandomCell）；\n"
            + "  get_RandomCell 的 RNG 消耗轮数与命中即停；宿主任何字段写入（除本模块自己的表）。\n"
            + "安全阀：任一异常 ⇒ 一律 return true（原样放行）；缓存为空 ⇒ 不接管（让原体跑兜底）。\n";

        public const string CoveredEntries =
            "【覆盖条目】D3.3#00044 —— 全量覆盖：\n"
            + "  成本本体 = Verse.Region::get_Cells()（迭代器 MoveNext 每次全扫 extentsClose 包围盒）、\n"
            + "    Verse.Region::get_AnyCell()、Verse.Region::get_RandomCell()（各至多 1000 次归属判定）。\n"
            + "  消除：按 Region 实例缓存 cell 列表 ⇒ 扫描次数从『每次调用 × 包围盒格数』降到『每实例一次』。";

        public const string BehaviorRisk = "LOW";

        // ── 锚点句柄 ──
        private static MethodInfo mGetCells, mGetAnyCell, mGetRandomCell, mGetRegionAt;
        private static MethodInfo mGetCellCount;   // **仅校验、不改**
        private static int resolved;
        private static string resolveDiagnostic = "";

        // ── 1.7 实测指纹 ──
        private const int CodeSizeGetCells = 15;
        private const int CodeSizeGetAnyCell = 125;
        private const int CodeSizeGetRandomCell = 74;
        private const int CodeSizeGetCellCount = 133;
        private const int RandomCellTries = 1000;   
        private const string SyntheticMember = "get_Cells_G6996_SYNTHETIC_zzz";

        private sealed class CellCache
        {
            public List<IntVec3> Cells;
            public HashSet<IntVec3> Set;
        }

        private static ConditionalWeakTable<Region, CellCache> cacheTable = new ConditionalWeakTable<Region, CellCache>();
        private static readonly ConditionalWeakTable<Region, CellCache>.CreateValueCallback s_create = CreateCellCache;
        // ★ 模块计量探针：Slot=Manifest 行号(405)，四个计数槽的分支见各补丁方法。
        private const int Slot = 404;
        private static long calls, hits, misses, gridCalls, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo UniqueMethod(Type t, string name, Type[] ps)
        {
            int n = 0; MethodInfo found = null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != name) continue;
                ParameterInfo[] pars = mi.GetParameters();
                if (pars.Length != ps.Length) continue;
                bool ok = true;
                for (int j = 0; j < ps.Length; j++)
                    if (pars[j].ParameterType != ps[j]) { ok = false; break; }
                if (!ok) continue;
                n++; found = mi;
            }
            return n == 1 ? found : null;
        }

        public static MethodBase[] Targets()
        {
            mGetCells = UniqueMethod(typeof(Region), "get_Cells", new Type[0]);
            mGetAnyCell = UniqueMethod(typeof(Region), "get_AnyCell", new Type[0]);
            mGetRandomCell = UniqueMethod(typeof(Region), "get_RandomCell", new Type[0]);
            // 第 4 个锚点：**纯计数**用（前缀恒 return true），给「能失败的检验」提供可执行埋点
            //   —— 宿主逐格 GetRegionAt_NoRebuild_InvalidAllowed 调用数的直接读数。
            mGetRegionAt = UniqueMethod(typeof(RegionGrid), "GetRegionAt_NoRebuild_InvalidAllowed",
                new Type[] { typeof(IntVec3) });
            var list = new List<MethodBase>();
            if (mGetCells != null) list.Add(mGetCells);
            if (mGetAnyCell != null) list.Add(mGetAnyCell);
            if (mGetRandomCell != null) list.Add(mGetRandomCell);
            if (mGetRegionAt != null) list.Add(mGetRegionAt);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                mGetCellCount = UniqueMethod(typeof(Region), "get_CellCount", new Type[0]);
                if (mGetCellCount == null)
                { resolveDiagnostic = "Verse.Region::get_CellCount 缺失（仅校验对象）"; resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        /// <summary>
        /// 首次构建该 Region 实例的 cell 列表 —— **逐字照抄宿主 &lt;get_Cells&gt;d__31::MoveNext 的产出顺序**：
        /// z 外层（minZ..maxZ）、x 内层（minX..maxX）、cell = new IntVec3(x, 0, z)，
        /// 归属判定用 RegionGrid::GetRegionAt_NoRebuild_InvalidAllowed(cell) == region。
        /// </summary>
        private static CellCache CreateCellCache(Region region)
        {
            if (region == null) return null;
            try
            {
                Map map = region.Map;
                if (map == null || map.regionGrid == null) return null;
                CellRect ext = region.extentsClose;       // 1.7 实测 attrs=Public
                List<IntVec3> cells = new List<IntVec3>();
                HashSet<IntVec3> set = new HashSet<IntVec3>();
                for (int z = ext.minZ; z <= ext.maxZ; z++)
                {
                    for (int x = ext.minX; x <= ext.maxX; x++)
                    {
                        IntVec3 c = new IntVec3(x, 0, z);
                        if (map.regionGrid.GetRegionAt_NoRebuild_InvalidAllowed(c) == region)
                        {
                            cells.Add(c);
                            set.Add(c);
                        }
                    }
                }
                CellCache cc = new CellCache { Cells = cells, Set = set };
                return cc;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6996", e); return null; }
        }

        private static CellCache GetCache(Region region)
        {
            if (region == null) return null;
            try
            {
                // 旧实例失效：region 重建即新实例；旧实例 valid=false ⇒ 不接管、回落原版。
                if (!region.valid) return null;
                CellCache cc = cacheTable.GetValue(region, s_create);
                if (cc == null || cc.Cells == null || cc.Set == null) return null;
                return cc;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6996", e); return null; }
        }

        /// <summary>
        /// 用**宿主自己的 CellRect 枚举器**顺序找第一个属于本 region 的 cell。
        
        /// </summary>
        private static bool TryFirstInHostOrder(Region region, CellCache cc, out IntVec3 result)
        {
            result = default(IntVec3);
            try
            {
                CellRect ext = region.extentsClose;
                foreach (IntVec3 c in ext)
                {
                    if (cc.Set.Contains(c)) { result = c; return true; }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6996", e); }
            return false;
        }

        // ── 入口一：get_Cells ──
        [HarmonyPatch(typeof(Region), "get_Cells", new Type[0])]
        private static bool Prefix_GetCells(Region __instance, ref IEnumerable<IntVec3> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                CellCache cc = GetCache(__instance);
                if (cc == null || cc.Cells.Count == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = cc.Cells;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6996.cells 缓存替代/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行
            }
        }

        // ── 入口二：get_AnyCell ──
        [HarmonyPatch(typeof(Region), "get_AnyCell", new Type[0])]
        private static bool Prefix_GetAnyCell(Region __instance, ref IntVec3 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                CellCache cc = GetCache(__instance);
                if (cc == null || cc.Set.Count == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 r;
                // 找不到 ⇒ 不接管：让原体跑它自己的 Log.Error + extentsClose.RandomCell 兜底（一字不改）。
                if (!TryFirstInHostOrder(__instance, cc, out r)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = r;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6996.anyCell 缓存替代/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 入口三：get_RandomCell（RNG 消耗逐字复刻）──
        [HarmonyPatch(typeof(Region), "get_RandomCell", new Type[0])]
        private static bool Prefix_GetRandomCell(Region __instance, ref IntVec3 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                CellCache cc = GetCache(__instance);
                if (cc == null || cc.Set.Count == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CellRect ext = __instance.extentsClose;
                
                // 本模块逐字复刻 ⇒ RNG 调用次数与原版完全相同（命中判定等价：原版直接网格 == 本模块缓存归属集）。
                for (int i = 0; i < RandomCellTries; i++)
                {
                    IntVec3 c = ext.RandomCell;
                    if (cc.Set.Contains(c)) { __result = c; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                }
                
                IntVec3 any;
                if (!TryFirstInHostOrder(__instance, cc, out any)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = any;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6996.randomCell 缓存替代/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 第 4 锚点：**纯计数**，前缀恒 return true，不改任何返回值、不改任何副作用 ──
        [HarmonyPatch(typeof(RegionGrid), "GetRegionAt_NoRebuild_InvalidAllowed", new Type[] { typeof(IntVec3) })]
        private static bool Prefix_CountGetRegionAt()
        {
            if (!Gate.CanUse(State)) return true;
            gridCalls++;
            return true;   // ⛔ 恒放行：本锚点只提供计数
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6996要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6996仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 4)
                return "G6996锚点失败：Targets()=" + tg.Length + "，要求 4（3 功能锚 + 1 纯计数锚）。";
            if (mGetCells == null) return "G6996锚点失败：Verse.Region::get_Cells() 匹配数≠1。";
            if (mGetAnyCell == null) return "G6996锚点失败：Verse.Region::get_AnyCell() 匹配数≠1。";
            if (mGetRandomCell == null) return "G6996锚点失败：Verse.Region::get_RandomCell() 匹配数≠1。";
            if (mGetRegionAt == null) return "G6996锚点失败：Verse.RegionGrid::GetRegionAt_NoRebuild_InvalidAllowed(IntVec3) 匹配数≠1。";
            if (mGetCells.ReturnType != typeof(IEnumerable<IntVec3>)
                || mGetAnyCell.ReturnType != typeof(IntVec3)
                || mGetRandomCell.ReturnType != typeof(IntVec3)
                || mGetRegionAt.ReturnType != typeof(Region))
                return "G6996锚点失败：四个锚点的返回类型不符合 1.7 实测。";
            // 形状锚点：1.7 实测 codeSize（宿主换版即变 ⇒ 立即自 Block）。
            if (S062IlScan.CodeSize(mGetCells) != CodeSizeGetCells)
                return "G6996锚点失败：Region::get_Cells codeSize≠" + CodeSizeGetCells + "，必须 Block。";
            if (S062IlScan.CodeSize(mGetAnyCell) != CodeSizeGetAnyCell)
                return "G6996锚点失败：Region::get_AnyCell codeSize≠" + CodeSizeGetAnyCell + "，必须 Block。";
            if (S062IlScan.CodeSize(mGetRandomCell) != CodeSizeGetRandomCell)
                return "G6996锚点失败：Region::get_RandomCell codeSize≠" + CodeSizeGetRandomCell + "，必须 Block。";
            // get_CellCount：**仅校验、不改**（既定要求）——只断言存在与形状。
            if (!EnsureResolved())
                return "G6996锚点失败：" + resolveDiagnostic + "，必须 Block。";
            if (S062IlScan.CodeSize(mGetCellCount) != CodeSizeGetCellCount)
                return "G6996锚点失败：Region::get_CellCount codeSize≠" + CodeSizeGetCellCount + "（仅校验对象），必须 Block。";
            // 成本本体锚点：get_CellCount 内逐格扫描恰好 1 处 GetRegionAt_NoRebuild_InvalidAllowed。
            if (S062IlScan.CountCall(mGetCellCount, "GetRegionAt_NoRebuild_InvalidAllowed", "RegionGrid") != 1)
                return "G6996锚点失败：Region::get_CellCount 内 GetRegionAt_NoRebuild_InvalidAllowed 命中≠1，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(Region), SyntheticMember, new Type[0]) != null)
                return "G6996锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        public static string Report()
        {
            return "G6996 Region列表缓存: 入口=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜网格计数=" + gridCalls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            cacheTable = new ConditionalWeakTable<Region, CellCache>();
            calls = hits = misses = gridCalls = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6996 region cell 列表缓存：入口=" + calls + "，命中=" + hits + "，未命中=" + misses +
                   "，GetRegionAt 计数=" + gridCalls + "，异常=" + faults + "，resolved=" + resolved +
                   "，diag=" + resolveDiagnostic;
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G6996);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(Region), "get_Cells", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_GetCells", BF)));
            MethodBase t1 = AccessTools.Method(typeof(Region), "get_AnyCell", new Type[0]);
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("Prefix_GetAnyCell", BF)));
            MethodBase t2 = AccessTools.Method(typeof(Region), "get_RandomCell", new Type[0]);
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_GetRandomCell", BF)));
            MethodBase t3 = AccessTools.Method(typeof(RegionGrid), "GetRegionAt_NoRebuild_InvalidAllowed", new Type[] { typeof(IntVec3) });
            if (t3 != null) harmony.Patch(t3, prefix: new HarmonyMethod(self.GetMethod("Prefix_CountGetRegionAt", BF)));
        }
    }
}
