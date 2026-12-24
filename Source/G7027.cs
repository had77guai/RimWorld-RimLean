// G7027 · GlowGrid 读侧 exposesToVacuum 判定改为按格位缓存(transpiler)

//   改为 IL.Copy(instructions) 快照 pristine + IL.Copy(pristine) 工作副本只改副本, 失败/降级全路径返回未改副本 pristine(Core.cs 的 IL.Copy 同款)。
//   签名/锚点/Contract/Validate 语义不变。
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
    
    //   「GetAccumulatedGlowAt 每次辉光读取附带一次 terrainGrid.TerrainAt 查询（exposesToVacuum 判定）」
    //
    // ── 1.7 宿主现场（IL 实读，由本模块自行抽取）──
    
    
    
    
    
    
    
    
    
    
    
    //     tempGrid[ind] ?? (underGrid[ind] ?? (foundationGrid[ind] ?? (topGrid[ind] ?? Soil)))
    //     ⇒ 一次辉光读取的"真空判定"代价 = 1 次调用 + 最多 8 次数组读 + 1 次 def 字段读。
    
    
    
    //   ⇒ 三个点名读面最终都汇到同一个 int 版 GetAccumulatedGlowAt 的那一次 TerrainAt 查询上。
    //
    // ── 消除手段（只换「真空判定的取数方式」，不改辉光数值）──
    //   为每张图维护一张按格的真空标记字节数组（0=非真空 / 1=真空 / 2=未知），
    //   读面命中"已知"格 ⇒ 直接读 1 字节；命中"未知"格 ⇒ 走一次宿主 TerrainAt 现场取值并写回缓存。
    //   地形写入口（TerrainGrid 的 8 个逐格写 + 3 个整体写 + 3 个通知）把该格标记回"未知" ⇒ 下次读时现场重取。
    //   ⇒ 这部分成本（每次辉光读取附带的一次 TerrainAt 四级回退查询）在缓存命中时归零。
    //
    // ── 形状与降级 ──
    //   改写方式 = **类级转译器**（G7010 同形）：只把宿主体内那 6 条指令
    
    
    //   锚点计数 ≠ 1 ⇒ **NOP 放行**（原体逐字保留）并 Block 自己 ⇒ 不做半吊子改写。
    //
    // ── 等价性 ──
    
    //   ① 已知格：标记是在"该格最后一次地形写入之后"用宿主 TerrainAt 现场取值写回的；
    //   ② 未知格：当场调用宿主 TerrainAt 取值（与宿主原表达式同一条路径）；
    //   ③ 标记失效的唯一来源是地形写入，而 1.7 实读出的地形写入口已**逐个**挂上失效钩子
    //      （SetTerrain / SetUnderTerrain / SetFoundation / SetTempTerrain / RemoveTopLayer /
    //        RemoveFoundation / RemoveTempTerrain / RemoveGravshipTerrainUnsafe / Notify_TerrainBurned /
    //        Notify_TerrainDestroyed / Notify_FoundationDestroyed / ResetGrids / ExposeData / ExposeTerrainGrid）。
    //   ④ 真空判定为 true 时宿主返回 default(Color32)，本模块同样返回 true ⇒ 上层分支完全一致。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 每图新增一张 byte[Area] 的真空标记（250×250 约 62.5KB；400×400 约 160KB）——本模块的**新常驻内存**。
    //   (b) 索引换算用 z×width+x（与宿主 CellToIndex 同式），并在每图首次使用时与宿主 CellToIndex **实算对拍**；
    //       对拍不过即整图降级为"每次现场取值"（行为仍与宿主一致）。
    //   (c) 第三方 mod 若**绕过 TerrainGrid 的写方法**直接写 public 的 topGrid/foundationGrid 数组，
    //       本模块的标记不会被置回未知 ⇒ 该格真空判定可能陈旧（宿主直接改数组本身也是越界用法）。
    //   (d) 与现有 G7006 同属 Verse.GlowGrid 族：G7006 只写 GlowGrid 自身的脏位/灯表/累加辉光数组，
    //       本模块只写自建的标记数组 ⇒ **写集不相交**；两模块挂载目标集合交集为空（G7006 的 11 个目标方法 vs 本模块的 15 个）。
    //   (e) 转译器在本模块之外的宿主方法上一律 NOP 放行；JIT 运行期行为无人实机验证。
    // =====================================================================
    [LeanModule("G7027", "GlowGrid 读侧 exposesToVacuum 判定改为按格位缓存（读面免一次 terrainGrid.TerrainAt 四级回退）", 2, HostGen.V17)]
    public static class G7027
    {
        public static ModuleState State;
        public const string ContractId = "G7027.D1.5.00111.glowgrid-vacuum-flag-cache.v1";

        public const string ContractDescription =
            "本模块消除『GetAccumulatedGlowAt 每次辉光读取附带一次 terrainGrid.TerrainAt 查询（exposesToVacuum 判定）』成本面。\n" +
            "How：为每张图维护一张按格的真空标记字节数组（0=非真空 / 1=真空 / 2=未知）；\n" +
            "  类级转译器只把 GlowGrid::GetAccumulatedGlowAt(int,bool) 体内那 6 条指令\n" +
            "  （ldarg.0 / ldfld map / ldfld terrainGrid / ldarg.1 / callvirt TerrainAt / ldfld exposesToVacuum）\n" +
            "  换成 ldarg.0 / ldarg.1 / call 本模块静态方法，其余指令一字不动；\n" +
            "  命中『已知』格 ⇒ 直接读 1 字节（TerrainAt 查询归零）；命中『未知』格 ⇒ 现场走一次宿主 TerrainAt 取值并写回；\n" +
            "  地形写入口（8 个逐格写 + 3 个整体写 + 3 个通知）把该格标记回『未知』。\n" +
            "Why 等价：本模块返回的布尔值与宿主 ldfld exposesToVacuum 逐格相同——\n" +
            "  已知格的标记是在该格最后一次地形写入之后用宿主 TerrainAt 现场取值写回的；未知格当场走宿主同一条取值路径；\n" +
            "  标记失效的唯一来源是地形写入，而 1.7 实读出的全部地形写入口已逐个挂上失效钩子；\n" +
            "  真空判定为 true 时宿主返回 default(Color32)，本模块同样返回 true ⇒ 上层分支完全一致。\n" +
            "不得改变：GetAccumulatedGlowAt 的 IsCreated 早退、两张 NativeArray 的选择与取值、default(Color32) 的返回语义；\n" +
            "  GroundGlowAt / VisualGlowAt / GetAccumulatedGlowAt(IntVec3,bool) 的其余指令一字不动；\n" +
            "  宿主 TerrainGrid 的任何写语义与写顺序。\n" +
            "残留差异（behavior_risk = MEDIUM）：每图新增一张 byte[Area] 标记数组（250×250 约 62.5KB）；\n" +
            "  索引换算与宿主 CellToIndex 实算对拍，不过即整图降级为现场取值；\n" +
            "  第三方 mod 绕过 TerrainGrid 写方法直写 public 数组时标记可能陈旧；\n" +
            "  与现有 G7006 同属 GlowGrid 族但写集不相交、挂载目标交集为空（见豁免依据）；转译锚点找不到即 NOP 放行并 Block。\n" +
            "边界：D1.5 施工分支的产物；未编译、未部署、未登记（编译与四道验证由统一流程执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00111（校准条目 #L111 = DD53）—— 覆盖成本本体单面：\n" +
            "  这部分成本 = GlowGrid::GetAccumulatedGlowAt(int,bool) 体内那一次\n" +
            "  『map.terrainGrid.TerrainAt(index).exposesToVacuum』查询（TerrainAt 为 temp→under→foundation→top 四级回退，\n" +
            "  且每级各读两次数组 ⇒ 一次辉光读取最多 8 次数组读 + 1 次 def 字段读）。\n" +
            "  消除：缓存命中时该查询**归零**（读 1 字节标记）；未命中时仍走宿主同一条 TerrainAt 路径取值并写回。\n" +
            "【点名清单里本模块不挂的部分及理由】\n" +
            "  Verse.GlowGrid::GetAccumulatedGlowAt(IntVec3,bool)（RVA 0x68be3 codeSize=25）：它是 IntVec3 版入口，\n" +
            "    体内只做 CellToIndex 后转调 int 版；成本本体在 int 版 ⇒ 本模块不挂该重载（挂了也只是多一次无谓的改写）。\n" +
            "  Verse.GlowGrid::GroundGlowAt(IntVec3,bool,bool)（RVA 0x68c74 codeSize=141）与\n" +
            "  Verse.GlowGrid::VisualGlowAt(IntVec3)（RVA 0x68c6a codeSize=9）：\n" +
            "    二者都只是转调 int 版 GetAccumulatedGlowAt（IL / IL），其自身无 TerrainAt 查询 ⇒ 不挂。\n" +
            "  结论：三个读取面的**成本本体同源**（int 版那一次查询），一处消除即三面同时受益 ⇒ 这部分成本**全量覆盖**。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block，不装 ⇒ 原版原样）──
        private const int CsGetAccumulatedGlowAtIndex = 84;
        private const int CsTerrainAtIndex = 73;
        private const byte FlagNotVacuum = 0;
        private const byte FlagVacuum = 1;
        private const byte FlagUnknown = 2;

        // ── 锚点句柄 ──
        private static MethodInfo mGetAccumulatedGlowAt, mTerrainAt, miGetVacuumFlag;
        private static FieldInfo fGlowMap, fTerrainMap, fExposesToVacuum;
        private static MethodInfo mCellToIndex;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long cacheHits, cacheMisses, invalidations, rewrites, faults;

        /// <summary>每图的真空标记表。</summary>
        private sealed class MapState
        {
            public byte[] Flags;
            public bool Broken;
            public bool Checked;
        }

        private static readonly ConditionalWeakTable<Map, MapState> States =
            new ConditionalWeakTable<Map, MapState>();

        // 读面快路径：同一次辉光批量读取几乎都落在同一张图上 ⇒ 用一次引用比较省掉一次表查找。
        private static MapState sLastState;
        private static GlowGrid sLastGrid;

        private const int Slot = 423;
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实挂载目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mGetAccumulatedGlowAt = AccessTools.Method(typeof(GlowGrid), "GetAccumulatedGlowAt", new Type[] { typeof(int), typeof(bool) });
            mTerrainAt = AccessTools.Method(typeof(TerrainGrid), "TerrainAt", new Type[] { typeof(int) });
            if (mGetAccumulatedGlowAt != null) list.Add(mGetAccumulatedGlowAt);

            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "SetTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "SetUnderTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "SetFoundation", new Type[] { typeof(IntVec3), typeof(TerrainDef) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "SetTempTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "RemoveTopLayer", new Type[] { typeof(IntVec3), typeof(bool) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "RemoveFoundation", new Type[] { typeof(IntVec3), typeof(bool) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "RemoveTempTerrain", new Type[] { typeof(IntVec3), typeof(bool), typeof(bool) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "RemoveGravshipTerrainUnsafe", new Type[] { typeof(IntVec3), typeof(int) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "Notify_TerrainBurned", new Type[] { typeof(IntVec3) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "Notify_TerrainDestroyed", new Type[] { typeof(IntVec3) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "Notify_FoundationDestroyed", new Type[] { typeof(IntVec3) }));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "ResetGrids", new Type[0]));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "ExposeData", new Type[0]));
            AddIf(list, AccessTools.Method(typeof(TerrainGrid), "ExposeTerrainGrid", new Type[] { typeof(TerrainDef[]), typeof(string), typeof(TerrainDef) }));
            return list.ToArray();
        }

        private static void AddIf(List<MethodBase> list, MethodBase mb)
        {
            if (mb != null) list.Add(mb);
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGlowMap = AccessTools.Field(typeof(GlowGrid), "map");
                fTerrainMap = AccessTools.Field(typeof(TerrainGrid), "map");
                fExposesToVacuum = AccessTools.Field(typeof(TerrainDef), "exposesToVacuum");
                mCellToIndex = AccessTools.Method(typeof(CellIndices), "CellToIndex", new Type[] { typeof(IntVec3) });
                miGetVacuumFlag = AccessTools.Method(typeof(G7027), "GetVacuumFlag", new Type[] { typeof(GlowGrid), typeof(int) });
                if (fGlowMap == null || fTerrainMap == null || fExposesToVacuum == null || mCellToIndex == null || miGetVacuumFlag == null)
                {
                    resolveDiagnostic = "GlowGrid.map / TerrainGrid.map / TerrainDef.exposesToVacuum / CellIndices.CellToIndex / 本模块入口 任一缺失";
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

        
        public static bool GetVacuumFlag(GlowGrid grid, int index)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return DirectFlag(grid, index); }
                MapState st = sLastState;
                if (!ReferenceEquals(grid, sLastGrid))
                {
                    st = ResolveState(grid);
                    sLastGrid = grid;
                    sLastState = st;
                }
                if (st == null || st.Broken) { if (meter) ModuleProbe.Miss(Slot); return DirectFlag(grid, index); }
                byte f = st.Flags[index];
                if (f != FlagUnknown) { cacheHits++; if (meter) ModuleProbe.Hit(Slot); return f == FlagVacuum; }
                cacheMisses++; if (meter) ModuleProbe.Miss(Slot);
                return ComputeAndCache(st, grid, index);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.GetVacuumFlag/" + Gate.Desc(e));
                return DirectFlag(grid, index);
            }
        }

        /// <summary>宿主同款取值：现场走一次 TerrainAt（缓存不可用时的降级路径）。</summary>
        private static bool DirectFlag(GlowGrid grid, int index)
        {
            Map map = MapOfGlow(grid);
            if (map == null) return false;
            return ReadFlag(map.terrainGrid.TerrainAt(index));
        }

        private static bool ComputeAndCache(MapState st, GlowGrid grid, int index)
        {
            Map map = MapOfGlow(grid);
            if (map == null) { st.Broken = true; return false; }
            bool v = ReadFlag(map.terrainGrid.TerrainAt(index));
            st.Flags[index] = v ? FlagVacuum : FlagNotVacuum;
            return v;
        }

        private static bool ReadFlag(TerrainDef td)
        {
            if (td == null) return false;
            object o = fExposesToVacuum.GetValue(td);
            return o is bool && (bool)o;
        }

        private static MapState ResolveState(GlowGrid grid)
        {
            try
            {
                Map map = MapOfGlow(grid);
                if (map == null) return null;
                MapState st;
                if (!States.TryGetValue(map, out st))
                {
                    int area = map.Area;
                    if (area <= 0) return null;
                    st = new MapState();
                    st.Flags = new byte[area];
                    for (int i = 0; i < st.Flags.Length; i++) st.Flags[i] = FlagUnknown;
                    States.Add(map, st);
                }
                if (!st.Checked)
                {
                    st.Checked = true;
                    if (!CheckIndexFormula(map)) st.Broken = true;
                }
                return st;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.ResolveState/" + Gate.Desc(e));
                return null;
            }
        }

        /// <summary>与宿主 CellIndices.CellToIndex 实算对拍：对不上即整图降级为现场取值。</summary>
        private static bool CheckIndexFormula(Map map)
        {
            try
            {
                IntVec3 probe = new IntVec3(1, 0, 1);
                object host = mCellToIndex.Invoke(map.cellIndices, new object[] { probe });
                if (!(host is int)) return false;
                return (int)host == IndexOf(map, probe);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7027", e); return false; }
        }

        private static int IndexOf(Map map, IntVec3 c)
        {
            return c.z * map.Size.x + c.x;
        }

        private static Map MapOfGlow(GlowGrid grid)
        {
            if (grid == null || fGlowMap == null) return null;
            return fGlowMap.GetValue(grid) as Map;
        }

        private static Map MapOfTerrain(TerrainGrid tg)
        {
            if (tg == null || fTerrainMap == null) return null;
            return fTerrainMap.GetValue(tg) as Map;
        }

        // ── 失效钩子：地形写入 ⇒ 该格标记回"未知"（无条件执行，保证缓存永远不过期）──
        private static void InvalidateCell(TerrainGrid tg, IntVec3 c)
        {
            try
            {
                Map map = MapOfTerrain(tg);
                if (map == null) return;
                MapState st;
                if (!States.TryGetValue(map, out st)) return;
                if (st.Broken) return;
                int idx = IndexOf(map, c);
                if (idx < 0 || idx >= st.Flags.Length) return;
                st.Flags[idx] = FlagUnknown;
                invalidations++;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.失效/" + Gate.Desc(e));
            }
        }

        private static void InvalidateIndex(TerrainGrid tg, int index)
        {
            try
            {
                Map map = MapOfTerrain(tg);
                if (map == null) return;
                MapState st;
                if (!States.TryGetValue(map, out st)) return;
                if (st.Broken) return;
                if (index >= 0 && index < st.Flags.Length)
                {
                    st.Flags[index] = FlagUnknown;
                    invalidations++;
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.失效/" + Gate.Desc(e));
            }
        }

        private static void InvalidateAll(TerrainGrid tg)
        {
            try
            {
                Map map = MapOfTerrain(tg);
                if (map == null) return;
                MapState st;
                if (!States.TryGetValue(map, out st)) return;
                if (st.Broken) return;
                for (int i = 0; i < st.Flags.Length; i++) st.Flags[i] = FlagUnknown;
                invalidations++;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.整体失效/" + Gate.Desc(e));
            }
        }

        // ── 逐格地形写入口（形参名逐字对齐宿主）──
        [HarmonyPatch(typeof(TerrainGrid), "SetTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) })]
        private static void Postfix_SetTerrain(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "SetUnderTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) })]
        private static void Postfix_SetUnderTerrain(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "SetFoundation", new Type[] { typeof(IntVec3), typeof(TerrainDef) })]
        private static void Postfix_SetFoundation(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "SetTempTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) })]
        private static void Postfix_SetTempTerrain(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "RemoveTopLayer", new Type[] { typeof(IntVec3), typeof(bool) })]
        private static void Postfix_RemoveTopLayer(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "RemoveFoundation", new Type[] { typeof(IntVec3), typeof(bool) })]
        private static void Postfix_RemoveFoundation(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "RemoveTempTerrain", new Type[] { typeof(IntVec3), typeof(bool), typeof(bool) })]
        private static void Postfix_RemoveTempTerrain(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "RemoveGravshipTerrainUnsafe", new Type[] { typeof(IntVec3), typeof(int) })]
        private static void Postfix_RemoveGravshipTerrainUnsafe(TerrainGrid __instance, IntVec3 cell, int index)
        {
            InvalidateCell(__instance, cell);
            InvalidateIndex(__instance, index);
        }

        [HarmonyPatch(typeof(TerrainGrid), "Notify_TerrainBurned", new Type[] { typeof(IntVec3) })]
        private static void Postfix_Notify_TerrainBurned(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "Notify_TerrainDestroyed", new Type[] { typeof(IntVec3) })]
        private static void Postfix_Notify_TerrainDestroyed(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        [HarmonyPatch(typeof(TerrainGrid), "Notify_FoundationDestroyed", new Type[] { typeof(IntVec3) })]
        private static void Postfix_Notify_FoundationDestroyed(TerrainGrid __instance, IntVec3 c) { InvalidateCell(__instance, c); }

        // ── 整体地形写入口 ──
        [HarmonyPatch(typeof(TerrainGrid), "ResetGrids", new Type[0])]
        private static void Postfix_ResetGrids(TerrainGrid __instance) { InvalidateAll(__instance); }

        [HarmonyPatch(typeof(TerrainGrid), "ExposeData", new Type[0])]
        private static void Postfix_TerrainGridExposeData(TerrainGrid __instance) { InvalidateAll(__instance); }

        [HarmonyPatch(typeof(TerrainGrid), "ExposeTerrainGrid", new Type[] { typeof(TerrainDef[]), typeof(string), typeof(TerrainDef) })]
        private static void Postfix_ExposeTerrainGrid(TerrainGrid __instance) { InvalidateAll(__instance); }

        // ── 目标载体：GlowGrid::GetAccumulatedGlowAt(int,bool)（改写由下面的转译器完成）──
        [HarmonyPatch(typeof(GlowGrid), "GetAccumulatedGlowAt", new Type[] { typeof(int), typeof(bool) })]
        private static void Postfix_GetAccumulatedGlowAt(GlowGrid __instance)
        {
        }

        // ── 转译器：只改写宿主体内那 6 条指令；锚点计数 ≠ 1 ⇒ NOP 放行并 Block ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            
            //   全部失败/降级路径返回未改副本 pristine, 仅全锚点命中时返回 body。签名与锚点语义不变。
            List<CodeInstruction> pristine = IL.Copy(instructions);
            List<CodeInstruction> body = IL.Copy(pristine);
            if (State != null && State.Blocked) return pristine;
            if (!EnsureResolved()) return pristine;
            try
            {
                // ★ 本类含多个补丁方法，转译器会对**每一个**补丁方法各跑一次。
                //   故先用「体内是否读 exposesToVacuum 字段」识别目标方法（GlowGrid::GetAccumulatedGlowAt(int,bool)）；
                //   其余方法（TerrainGrid 的 14 个失效钩子）一律原样放行、**不计故障也不 Block**。
                int evReads = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    FieldInfo fi = body[i].operand as FieldInfo;
                    if (fi == null) continue;
                    if (fi.Name == "exposesToVacuum" && fi.DeclaringType == typeof(TerrainDef)) evReads++;
                }
                if (evReads == 0) return pristine;   // 不是目标方法 ⇒ NOP 放行
                if (evReads != 1)
                {
                    faults++;
                    if (State != null) Gate.Block(State, "G7027.转译锚点 exposesToVacuum 读数=" + evReads + "，要求1，Block.");
                    return pristine;
                }

                int hits = 0;
                int at = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb == null) continue;
                    if (mb.DeclaringType != typeof(TerrainGrid)) continue;
                    if (mb.Name != "TerrainAt") continue;
                    if (mb.GetParameters().Length != 1) continue;
                    if (mb.GetParameters()[0].ParameterType != typeof(int)) continue;
                    hits++;
                    at = i;
                }
                // 判据：TerrainAt(int32) 调用点恰 1 处；且前后四条指令与 1.7 实读逐字相符
                if (hits != 1 || at < 4) { faults++; if (State != null) Gate.Block(State, "G7027.转译锚点计数=" + hits + "，要求1，Block."); return pristine; }
                if (!AnchorMatches(body, at)) { faults++; if (State != null) Gate.Block(State, "G7027.转译锚点形状不符，Block."); return pristine; }

                
                
                body[at - 3].opcode = OpCodes.Ldarg_1;
                body[at - 3].operand = null;
                body[at - 2].opcode = OpCodes.Nop;
                body[at - 2].operand = null;
                body[at - 1].opcode = OpCodes.Nop;
                body[at - 1].operand = null;
                body[at].opcode = OpCodes.Call;
                body[at].operand = miGetVacuumFlag;
                body[at + 1].opcode = OpCodes.Nop;
                body[at + 1].operand = null;
                rewrites++;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7027.转译/" + Gate.Desc(e));
                return pristine; // 修订: 失败返回未改副本, 绝不返回半改写 body
            }
            return body;
        }

        
        private static bool AnchorMatches(List<CodeInstruction> body, int at)
        {
            if (at - 4 < 0 || at + 1 >= body.Count) return false;
            if (body[at - 4].opcode != OpCodes.Ldarg_0) return false;
            FieldInfo fm = body[at - 3].operand as FieldInfo;
            if (fm == null || fm.Name != "map" || fm.DeclaringType != typeof(GlowGrid)) return false;
            if (body[at - 3].opcode != OpCodes.Ldfld) return false;
            FieldInfo ft = body[at - 2].operand as FieldInfo;
            if (ft == null || ft.Name != "terrainGrid" || ft.DeclaringType != typeof(Map)) return false;
            if (body[at - 2].opcode != OpCodes.Ldfld) return false;
            if (body[at - 1].opcode != OpCodes.Ldarg_1) return false;
            if (body[at].opcode != OpCodes.Callvirt) return false;
            FieldInfo fe = body[at + 1].operand as FieldInfo;
            if (fe == null || fe.Name != "exposesToVacuum" || fe.DeclaringType != typeof(TerrainDef)) return false;
            if (body[at + 1].opcode != OpCodes.Ldfld) return false;
            return true;
        }

        // ── Validate：锚点断言 + 形状指纹；任一不符即 Block（不装 ⇒ 原版原样）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7027要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7027仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 15)
                return "G7027 anchor fail: Targets()=" + tg.Length + "，要求15（GlowGrid 1 + TerrainGrid 14）";
            if (!EnsureResolved()) return "G7027 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mGetAccumulatedGlowAt) != CsGetAccumulatedGlowAtIndex)
                return "G7027 anchor fail: GlowGrid::GetAccumulatedGlowAt(int,bool) codeSize=" + S062IlScan.CodeSize(mGetAccumulatedGlowAt) + "，要求" + CsGetAccumulatedGlowAtIndex + "，Block.";
            if (S062IlScan.CodeSize(mTerrainAt) != CsTerrainAtIndex)
                return "G7027 anchor fail: TerrainGrid::TerrainAt(int) codeSize=" + S062IlScan.CodeSize(mTerrainAt) + "，要求" + CsTerrainAtIndex + "，Block.";

            // 锚点计数：TerrainAt 调用点恰 1；exposesToVacuum 字段读恰 1
            if (S062IlScan.CountCall(mGetAccumulatedGlowAt, "TerrainAt", "TerrainGrid") != 1)
                return "G7027 anchor fail: GetAccumulatedGlowAt 内 TerrainAt 调用数=" + S062IlScan.CountCall(mGetAccumulatedGlowAt, "TerrainAt", "TerrainGrid") + "，要求1，Block.";
            if (S062IlScan.CountField(mGetAccumulatedGlowAt, "exposesToVacuum", "TerrainDef") != 1)
                return "G7027 anchor fail: GetAccumulatedGlowAt 内 exposesToVacuum 读数=" + S062IlScan.CountField(mGetAccumulatedGlowAt, "exposesToVacuum", "TerrainDef") + "，要求1，Block.";

            // 失效钩子必须齐全（少一个写入口 ⇒ 标记可能陈旧 ⇒ 宁可不装）
            string[] required = new string[]
            {
                "SetTerrain", "SetUnderTerrain", "SetFoundation", "SetTempTerrain",
                "RemoveTopLayer", "RemoveFoundation", "RemoveTempTerrain", "RemoveGravshipTerrainUnsafe",
                "Notify_TerrainBurned", "Notify_TerrainDestroyed", "Notify_FoundationDestroyed",
                "ResetGrids", "ExposeData", "ExposeTerrainGrid"
            };
            for (int i = 0; i < required.Length; i++)
            {
                bool found = false;
                for (int t = 0; t < tg.Length; t++)
                {
                    MethodBase mb = tg[t];
                    if (mb == null || mb.DeclaringType != typeof(TerrainGrid)) continue;
                    if (mb.Name == required[i]) { found = true; break; }
                }
                if (!found) return "G7027 anchor fail: TerrainGrid 失效钩子缺失 " + required[i] + "，Block.";
            }
            return null;
        }

        // ── 运行期读数（供外部探针取用；只读，不改行为）──
        public static string Readout()
        {
            return "G7027 hits=" + cacheHits + " misses=" + cacheMisses + " invalidations=" + invalidations
                 + " rewrites=" + rewrites + " faults=" + faults;
        }

        public static string Report()
        {
            return "G7027 hits=" + cacheHits + "｜misses=" + cacheMisses + "｜invalidations=" + invalidations + "｜rewrites=" + rewrites + "｜faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7027);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(TerrainGrid), "SetTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) });
            if (t0 != null) harmony.Patch(t0, postfix: new HarmonyMethod(self.GetMethod("Postfix_SetTerrain", BF)));
            MethodBase t1 = AccessTools.Method(typeof(TerrainGrid), "SetUnderTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_SetUnderTerrain", BF)));
            MethodBase t2 = AccessTools.Method(typeof(TerrainGrid), "SetFoundation", new Type[] { typeof(IntVec3), typeof(TerrainDef) });
            if (t2 != null) harmony.Patch(t2, postfix: new HarmonyMethod(self.GetMethod("Postfix_SetFoundation", BF)));
            MethodBase t3 = AccessTools.Method(typeof(TerrainGrid), "SetTempTerrain", new Type[] { typeof(IntVec3), typeof(TerrainDef) });
            if (t3 != null) harmony.Patch(t3, postfix: new HarmonyMethod(self.GetMethod("Postfix_SetTempTerrain", BF)));
            MethodBase t4 = AccessTools.Method(typeof(TerrainGrid), "RemoveTopLayer", new Type[] { typeof(IntVec3), typeof(bool) });
            if (t4 != null) harmony.Patch(t4, postfix: new HarmonyMethod(self.GetMethod("Postfix_RemoveTopLayer", BF)));
            MethodBase t5 = AccessTools.Method(typeof(TerrainGrid), "RemoveFoundation", new Type[] { typeof(IntVec3), typeof(bool) });
            if (t5 != null) harmony.Patch(t5, postfix: new HarmonyMethod(self.GetMethod("Postfix_RemoveFoundation", BF)));
            MethodBase t6 = AccessTools.Method(typeof(TerrainGrid), "RemoveTempTerrain", new Type[] { typeof(IntVec3), typeof(bool), typeof(bool) });
            if (t6 != null) harmony.Patch(t6, postfix: new HarmonyMethod(self.GetMethod("Postfix_RemoveTempTerrain", BF)));
            MethodBase t7 = AccessTools.Method(typeof(TerrainGrid), "RemoveGravshipTerrainUnsafe", new Type[] { typeof(IntVec3), typeof(int) });
            if (t7 != null) harmony.Patch(t7, postfix: new HarmonyMethod(self.GetMethod("Postfix_RemoveGravshipTerrainUnsafe", BF)));
            MethodBase t8 = AccessTools.Method(typeof(TerrainGrid), "Notify_TerrainBurned", new Type[] { typeof(IntVec3) });
            if (t8 != null) harmony.Patch(t8, postfix: new HarmonyMethod(self.GetMethod("Postfix_Notify_TerrainBurned", BF)));
            MethodBase t9 = AccessTools.Method(typeof(TerrainGrid), "Notify_TerrainDestroyed", new Type[] { typeof(IntVec3) });
            if (t9 != null) harmony.Patch(t9, postfix: new HarmonyMethod(self.GetMethod("Postfix_Notify_TerrainDestroyed", BF)));
            MethodBase t10 = AccessTools.Method(typeof(TerrainGrid), "Notify_FoundationDestroyed", new Type[] { typeof(IntVec3) });
            if (t10 != null) harmony.Patch(t10, postfix: new HarmonyMethod(self.GetMethod("Postfix_Notify_FoundationDestroyed", BF)));
            MethodBase t11 = AccessTools.Method(typeof(TerrainGrid), "ResetGrids", new Type[0]);
            if (t11 != null) harmony.Patch(t11, postfix: new HarmonyMethod(self.GetMethod("Postfix_ResetGrids", BF)));
            MethodBase t12 = AccessTools.Method(typeof(TerrainGrid), "ExposeData", new Type[0]);
            if (t12 != null) harmony.Patch(t12, postfix: new HarmonyMethod(self.GetMethod("Postfix_TerrainGridExposeData", BF)));
            MethodBase t13 = AccessTools.Method(typeof(TerrainGrid), "ExposeTerrainGrid", new Type[] { typeof(TerrainDef[]), typeof(string), typeof(TerrainDef) });
            if (t13 != null) harmony.Patch(t13, postfix: new HarmonyMethod(self.GetMethod("Postfix_ExposeTerrainGrid", BF)));
            MethodBase t14 = AccessTools.Method(typeof(GlowGrid), "GetAccumulatedGlowAt", new Type[] { typeof(int), typeof(bool) });
            if (t14 != null) harmony.Patch(t14, postfix: new HarmonyMethod(self.GetMethod("Postfix_GetAccumulatedGlowAt", BF)), transpiler: new HarmonyMethod(self.GetMethod("Transpiler", BF)));
        }
    }
}
