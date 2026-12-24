using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「LinkGrid.Notify_LinkerCreatedOrDestroyed 对物件每占格重扫 thingGrid 全列表聚合 linkFlags，
    //     无增量或延迟合并」
    //
    // 合同首句（逐字）：
    
    //
    // ── 1.7 宿主现场（本机只读 IL 实读）──
    
    
    
    
    
    
    
    //   ⇒ 写入值 = 该格内【全部】物 graphicData.linkFlags 的按位或
    //   ⇒ 是**只依赖该格内容**的纯函数（与被通知的物件本身无关）⇒ 可增量维护。
    //
    
    
    //     两者是宿主格内表**唯一**的增删入口（RegisterInCell / DeregisterInCell 的唯一调用者是 Register / Deregister ⇒ 挂这两个入口即覆盖全部增删）。
    
    //
    // ── 消除手段 ──
    //   自维护 per-cell 聚合结构：
    //     · 每格「带 linkFlags 的物清单」（只收 flags != None 的物）
    //     · 每格「宿主格内表条数」计数（供 O(1) 一致性闸用）
    //   增量维护点 = Register / Deregister 的**后缀**（格集推导与宿主同款：
    //     1×1 走 t.Position，多格走 GenAdj::OccupiedRect(t)；
    //     宿主 1×1 快路径与多格循环的格集一致已由 GenAdj::AdjustForRotation 的既有行为保证。
    
    //   Notify 的**前缀**：先做 O(1)/格 一致性核对（本格维护计数 == 宿主格内表 Count），
    //     全过则按维护结构直接写回 linkGrid[格] 并**跳过宿主全表扫描**（前缀返回 false）。
    //
    // ── 失败回退（等价性护栏）──
    //   ① 维护计数与宿主格内表 Count 不一致 ⇒ 判漂移 ⇒ 该图转「不可信」⇒ 之后一律放行宿主原体；
    //   ② 目标格越界（!GenGrid.InBounds）⇒ 放行宿主原体（保留宿主 ThingsListAt 的越界 ErrorOnce 日志）；
    //   ③ 任何异常 ⇒ faults++ + Gate.Block + 原样放行。
    //
    // ── 不得改变项 ──
    //   (1) linkGrid[格] 的最终值与宿主逐位相同（含「graphicData 为 null 者跳过」这条规则）；
    //   (2) 宿主 thingGrid 格内表的一切增删一字不改（本模块只读它，不写它）；
    //   (3) 宿主 Notify 的越界 ErrorOnce 日志保留（越界格一律交回宿主）；
    //   (4) 宿主 LinkFlagsAt 的读出值不变（写回的是同一格、同一个聚合值）。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) 首次建表一次性 O(全图格 + 全图物)（每图一次）；
    //   (b) 运行期改 def.graphicData.linkFlags 会让本格聚合陈旧（登记为已知边界）；
    //   (c) 一致性闸只看**条数**（O(1)）：若出现「加一物同时减一物、条数不变」的复合漂移则闸不响；
    //   (d) coreclr JIT 下前缀的运行期行为无人验证 ⇒ 运行期生效需真实加载器验证。
    // =====================================================================
    [LeanModule("G7008", "LinkGrid 每占格全表重扫消除（per-cell linkFlags 聚合增量维护 + O(1) 一致性闸）", 2, HostGen.V17)]
    public static class G7008
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=414，四槽打点见 Prefix_Notify_LinkerCreatedOrDestroyed（Probe.S2SlotsReady 门控）。
        private const int Slot = 414;
        public const string ContractId = "G7008.D1.5.00049.linkgrid-percell-flag-aggregate.v1";

        public const string ContractDescription =
            "本模块消除『LinkGrid 对物件每占格重扫 thingGrid 全列表聚合 linkFlags』成本面。\n" +
            "How：自维护 per-cell 的 linkFlags 聚合结构（本格『带 linkFlags 的物清单』+ 本格『宿主格内表条数』计数）。\n" +
            "  增量维护点 = Verse.ThingGrid::Register(Thing) / Deregister(Thing,bool) 的后缀（格集推导与宿主同款）。\n" +
            "  Verse.LinkGrid::Notify_LinkerCreatedOrDestroyed(Thing) 的前缀：先做 O(1)/格 一致性核对\n" +
            "  （本格维护计数 == 宿主格内表 Count），全过则按维护结构直接写回 linkGrid[格] 并跳过宿主全表扫描。\n" +
            "Why 等价：宿主写入值 = 该格内全部物 graphicData.linkFlags 的按位或（graphicData 为 null 者跳过），\n" +
            "  是只依赖该格内容的纯函数；维护结构逐条复刻『本格有哪些带 flag 的物』⇒ 聚合值与宿主逐位相同。\n" +
            "失败回退：维护计数与宿主格内表 Count 不一致 ⇒ 判漂移 ⇒ 该图转不可信、之后一律放行宿主原体；\n" +
            "  目标格越界 ⇒ 放行宿主原体（保留宿主 ThingsListAt 的越界 ErrorOnce 日志）；任何异常 ⇒ 原样放行。\n" +
            "不得改变：linkGrid[格] 的最终值、宿主 thingGrid 格内表的一切增删、宿主 Notify 的越界 ErrorOnce 日志、\n" +
            "  宿主 LinkFlagsAt 的读出值。\n" +
            "残留差异（behavior_risk = MEDIUM）：首次建表一次性 O(全图格+全图物)（每图一次）；\n" +
            "  运行期改 def.graphicData.linkFlags 会让本格聚合陈旧（已知边界）；\n" +
            "  一致性闸只看条数（O(1)），『加一同时减一条数不变』的复合漂移闸不响；JIT 未实机验证。\n" +
            "边界：未编译、未部署、未登记（编译与验证由集成方统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】#00049 —— 全量覆盖：\n" +
            "  成本本体 = Verse.LinkGrid::Notify_LinkerCreatedOrDestroyed(Thing)（codeSize=174 / insns=64）内\n" +
            "  对 thingGrid.ThingsListAt(cell) 的**每格整表逐项遍历**（即『每占格重扫 thingGrid 全列表』）。\n" +
            "  消除：per-cell 聚合增量维护 ⇒ 该方法体内 ThingsListAt 的调用与逐项遍历整面消除（宿主调用面不变）。\n" +
            "  同条点名的 GenAdj::OccupiedRect / ThingGrid::ThingsListAt / GenMath::Position 三个邻接方法中，\n" +
            "  前两个是本格集与取表入口（随本模块一并走到），GenMath::Position(Matrix4x4) 属图形绘制侧、不在本成本面内。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsRegister = 119;
        private const int InsRegister = 53;
        private const int CsDeregister = 131;
        private const int InsDeregister = 59;
        private const int CsNotify = 174;
        private const int InsNotify = 64;
        private const string SyntheticMember = "Notify_LinkerCreatedOrDestroyed_G7008_SYNTHETIC_zzz";

        private static MethodInfo mRegister, mDeregister, mNotify;
        private static FieldInfo fGridMap, fLinkMap, fLinkGrid, fThingGridArray;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long hits, fallbacks, faults, bootstraps, driftFallbacks, cellsWritten;
        private static long bearersAdded, bearersRemoved, countChecks;

        private sealed class LinkAgg
        {
            public Map Map;
            public ThingGrid Grid;
            public bool Bootstrapped;
            public bool Trusted = true;
            public int[] CellThingCount;
            public Dictionary<int, List<Thing>> Bearers;
        }

        // ⚠ ConditionalWeakTable 在 System.Runtime.CompilerServices；本文件用全限定名（避免与 Verse 侧同名类型撞）。
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, LinkAgg> States =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Map, LinkAgg>();

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实目标面）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mRegister = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            mDeregister = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            mNotify = AccessTools.Method(typeof(LinkGrid), "Notify_LinkerCreatedOrDestroyed", new Type[] { typeof(Thing) });
            if (mRegister != null) list.Add(mRegister);
            if (mDeregister != null) list.Add(mDeregister);
            if (mNotify != null) list.Add(mNotify);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGridMap = AccessTools.Field(typeof(ThingGrid), "map");
                fLinkMap = AccessTools.Field(typeof(LinkGrid), "map");
                fLinkGrid = AccessTools.Field(typeof(LinkGrid), "linkGrid");
                fThingGridArray = AccessTools.Field(typeof(ThingGrid), "thingGrid");
                if (fGridMap == null || fLinkMap == null || fLinkGrid == null || fThingGridArray == null)
                {
                    resolveDiagnostic = "成员缺失（ThingGrid.map / LinkGrid.map / LinkGrid.linkGrid / ThingGrid.thingGrid）";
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

        /// <summary>与宿主 ThingGrid::Register / Deregister 完全同款的格集推导：
        /// 1×1 走 t.Position，多格走 GenAdj::OccupiedRect(t)。</summary>
        private static CellRect CellsOf(Thing t)
        {
            ThingDef def = t.def;
            IntVec2 size = def.size;
            if (size.x == 1 && size.z == 1) return new CellRect(t.Position.x, t.Position.z, 1, 1);
            return GenAdj.OccupiedRect(t);
        }

        /// <summary>该物的 linkFlags 贡献（与宿主逐条规则相同：graphicData 为 null ⇒ 贡献 0）。</summary>
        private static LinkFlags FlagsOf(Thing t)
        {
            if (t == null) return LinkFlags.None;
            ThingDef def = t.def;
            if (def == null) return LinkFlags.None;
            GraphicData gd = def.graphicData;
            if (gd == null) return LinkFlags.None;
            return gd.linkFlags;
        }

        private static void AddBearer(LinkAgg st, int idx, Thing t)
        {
            List<Thing> lst;
            if (!st.Bearers.TryGetValue(idx, out lst) || lst == null)
            {
                lst = new List<Thing>(2);
                st.Bearers[idx] = lst;
            }
            lst.Add(t);
        }

        private static bool RemoveBearer(LinkAgg st, int idx, Thing t)
        {
            List<Thing> lst;
            if (!st.Bearers.TryGetValue(idx, out lst) || lst == null) return false;
            int at = lst.IndexOf(t);
            if (at < 0) return false;
            lst.RemoveAt(at);
            if (lst.Count == 0) st.Bearers.Remove(idx);
            return true;
        }

        /// <summary>本格聚合值 = 维护结构里本格全部带 flag 的物的 flags 按位或（无 ⇒ None）。</summary>
        private static LinkFlags AggregateOf(LinkAgg st, int idx)
        {
            List<Thing> lst;
            if (!st.Bearers.TryGetValue(idx, out lst) || lst == null || lst.Count == 0) return LinkFlags.None;
            LinkFlags agg = LinkFlags.None;
            for (int i = 0; i < lst.Count; i++) agg |= FlagsOf(lst[i]);
            return agg;
        }

        // ── 每图状态（首次使用时一次性建表）──
        private static LinkAgg StateFor(Map map)
        {
            if (map == null) return null;
            LinkAgg st = States.GetValue(map, delegate { return new LinkAgg(); });
            if (st.Map == null) st.Map = map;
            if (st.Grid == null) st.Grid = map.thingGrid;
            if (!st.Bootstrapped)
            {
                st.Bootstrapped = true;   // 先置位，避免建表过程中的重入
                try
                {
                    List<Thing>[] raw = fThingGridArray.GetValue(st.Grid) as List<Thing>[];
                    if (raw == null)
                    {
                        st.Trusted = false;
                        resolveDiagnostic = "ThingGrid.thingGrid 取不到（成员面异常）";
                    }
                    else
                    {
                        st.CellThingCount = new int[raw.Length];
                        st.Bearers = new Dictionary<int, List<Thing>>();
                        for (int i = 0; i < raw.Length; i++)
                        {
                            List<Thing> lst = raw[i];
                            if (lst == null || lst.Count == 0) continue;
                            st.CellThingCount[i] = lst.Count;
                            for (int j = 0; j < lst.Count; j++)
                            {
                                Thing t = lst[j];
                                if (FlagsOf(t) != LinkFlags.None) { AddBearer(st, i, t); bearersAdded++; }
                            }
                        }
                        bootstraps++;
                    }
                }
                catch (Exception e)
                {
                    faults++;
                    st.Trusted = false;
                    if (State != null) Gate.Block(State, "G7008.建表/" + Gate.Desc(e));
                }
            }
            return st;
        }

        // ── 补丁 1：宿主格内表【增】的后缀（维护计数 + 带 flag 物清单）──
        [HarmonyPatch(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) })]
        private static void Postfix_ThingGrid_Register(ThingGrid __instance, Thing t)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (t == null) return;
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null) return;
                LinkAgg st;
                if (!States.TryGetValue(map, out st) || st == null || !st.Bootstrapped || !st.Trusted) return;
                if (st.CellThingCount == null || st.Bearers == null) return;
                CellRect rect = CellsOf(t);
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        if (!GenGrid.InBounds(cell, map)) continue;   // 宿主对不界内的格：不加入
                        int idx = map.cellIndices.CellToIndex(cell);
                        if (idx < 0 || idx >= st.CellThingCount.Length) { st.Trusted = false; driftFallbacks++; return; }
                        st.CellThingCount[idx]++;
                        if (FlagsOf(t) != LinkFlags.None) { AddBearer(st, idx, t); bearersAdded++; }
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7008.注册后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 2：宿主格内表【删】的后缀（维护计数 + 带 flag 物清单）──
        [HarmonyPatch(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) })]
        private static void Postfix_ThingGrid_Deregister(ThingGrid __instance, Thing t, bool doEvenIfDespawned)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (t == null) return;
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null) return;
                LinkAgg st;
                if (!States.TryGetValue(map, out st) || st == null || !st.Bootstrapped || !st.Trusted) return;
                if (st.CellThingCount == null || st.Bearers == null) return;
                // 宿主早退：!Spawned && !doEvenIfDespawned ⇒ 不动任何格
                if (!t.Spawned && !doEvenIfDespawned) return;
                CellRect rect = CellsOf(t);
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        if (!GenGrid.InBounds(cell, map)) continue;   // 宿主对不界内的格：只 Log.Error，不删
                        int idx = map.cellIndices.CellToIndex(cell);
                        if (idx < 0 || idx >= st.CellThingCount.Length) { st.Trusted = false; driftFallbacks++; return; }
                        List<Thing> host = map.thingGrid.ThingsListAtFast(cell);
                        if (host == null) { st.Trusted = false; driftFallbacks++; return; }
                        int after = host.Count;
                        if (st.CellThingCount[idx] == after) continue;                 // 宿主没删（Contains 为假）
                        if (st.CellThingCount[idx] != after + 1) { st.Trusted = false; driftFallbacks++; return; }
                        st.CellThingCount[idx] = after;
                        if (RemoveBearer(st, idx, t)) bearersRemoved++;
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7008.注销后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 3：通知的前缀（整面消除宿主全表扫描）──
        [HarmonyPatch(typeof(LinkGrid), "Notify_LinkerCreatedOrDestroyed", new Type[] { typeof(Thing) })]
        private static bool Prefix_Notify_LinkerCreatedOrDestroyed(LinkGrid __instance, Thing linker)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (linker == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = fLinkMap == null ? null : fLinkMap.GetValue(__instance) as Map;
                if (map == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                LinkAgg st = StateFor(map);
                if (st == null || !st.Trusted || st.CellThingCount == null || st.Bearers == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                LinkFlags[] grid = fLinkGrid.GetValue(__instance) as LinkFlags[];
                if (grid == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CellRect rect = GenAdj.OccupiedRect(linker);   // 与宿主同款（宿主在此处无 1×1 分支）
                // ── 第一遍：O(1)/格 一致性核对 ──
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        if (!GenGrid.InBounds(cell, map)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 越界格交回宿主
                        int idx = map.cellIndices.CellToIndex(cell);
                        if (idx < 0 || idx >= grid.Length || idx >= st.CellThingCount.Length) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                        List<Thing> host = map.thingGrid.ThingsListAtFast(cell);
                        if (host == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                        countChecks++;
                        if (st.CellThingCount[idx] != host.Count)
                        {
                            st.Trusted = false; driftFallbacks++; fallbacks++;
                            if (meter) ModuleProbe.Miss(Slot);
                            return true;    // ⛔ 维护结构与宿主不一致 ⇒ 放行宿主原体
                        }
                    }
                }
                // ── 第二遍：按维护结构写回（宿主全表扫描整面消除）──
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        int idx = map.cellIndices.CellToIndex(new IntVec3(x, 0, z));
                        grid[idx] = AggregateOf(st, idx);
                        cellsWritten++;
                    }
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过宿主全表扫描
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7008.通知前缀/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行
            }
        }

        // ── Validate：锚点断言；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7008要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7008仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G7008 anchor fail: Targets()=" + tg.Length + "，要求3（Register / Deregister / Notify_LinkerCreatedOrDestroyed）";
            if (!EnsureResolved()) return "G7008 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mRegister) != CsRegister)
                return "G7008 anchor fail: Register codeSize=" + S062IlScan.CodeSize(mRegister) + "，要求" + CsRegister + "，Block.";
            if (S062IlScan.CountInstructions(mRegister) != InsRegister)
                return "G7008 anchor fail: Register 指令数=" + S062IlScan.CountInstructions(mRegister) + "，要求" + InsRegister + "，Block.";
            if (S062IlScan.CodeSize(mDeregister) != CsDeregister)
                return "G7008 anchor fail: Deregister codeSize=" + S062IlScan.CodeSize(mDeregister) + "，要求" + CsDeregister + "，Block.";
            if (S062IlScan.CountInstructions(mDeregister) != InsDeregister)
                return "G7008 anchor fail: Deregister 指令数=" + S062IlScan.CountInstructions(mDeregister) + "，要求" + InsDeregister + "，Block.";
            if (S062IlScan.CodeSize(mNotify) != CsNotify)
                return "G7008 anchor fail: Notify codeSize=" + S062IlScan.CodeSize(mNotify) + "，要求" + CsNotify + "，Block.";
            if (S062IlScan.CountInstructions(mNotify) != InsNotify)
                return "G7008 anchor fail: Notify 指令数=" + S062IlScan.CountInstructions(mNotify) + "，要求" + InsNotify + "，Block.";

            // 成本本体断言：Notify 体内取一次格内物表、逐格写回一次、且只写回一次。
            if (S062IlScan.CountCall(mNotify, "ThingsListAt", "ThingGrid") != 1)
                return "G7008 anchor fail: Notify 体内 ThingsListAt 调用数≠1，Block.";
            if (S062IlScan.CountCall(mNotify, "OccupiedRect", "GenAdj") != 1)
                return "G7008 anchor fail: Notify 体内 GenAdj::OccupiedRect 调用数≠1，Block.";
            if (S062IlScan.CountCall(mNotify, "GetEnumerator", "CellRect") != 1)
                return "G7008 anchor fail: Notify 体内 CellRect::GetEnumerator 调用数≠1，Block.";
            if (S062IlScan.CountField(mNotify, "linkGrid", "LinkGrid") != 1)
                return "G7008 anchor fail: Notify 体内 LinkGrid::linkGrid 字段访问数≠1，Block.";
            if (S062IlScan.CountOp(mNotify, "stelem.i4") != 1)
                return "G7008 anchor fail: Notify 体内 stelem.i4≠1，Block.";

            // 增量维护点断言：宿主格内表的增删只经 RegisterInCell / DeregisterInCell，
            // 而这两个方法的唯一调用者是 Register / Deregister ⇒ 挂这两个入口即覆盖全部增删。
            if (S062IlScan.CountCall(mRegister, "RegisterInCell", "ThingGrid") != 2)
                return "G7008 anchor fail: Register 体内 RegisterInCell 调用数≠2（1×1 快路径 1 + 多格循环 1），Block.";
            if (S062IlScan.CountCall(mDeregister, "DeregisterInCell", "ThingGrid") != 2)
                return "G7008 anchor fail: Deregister 体内 DeregisterInCell 调用数≠2，Block.";
            if (S062IlScan.CountCall(mRegister, "OccupiedRect", "GenAdj") != 1)
                return "G7008 anchor fail: Register 体内 GenAdj::OccupiedRect 调用数≠1，Block.";
            if (S062IlScan.CountCall(mDeregister, "OccupiedRect", "GenAdj") != 1)
                return "G7008 anchor fail: Deregister 体内 GenAdj::OccupiedRect 调用数≠1，Block.";

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(LinkGrid), SyntheticMember, new Type[0]) != null)
                return "G7008 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = faults = bootstraps = driftFallbacks = cellsWritten = 0;
            bearersAdded = bearersRemoved = countChecks = 0;
        }

        public static string Diagnostics()
        {
            return "G7008 接管通知=" + hits + "｜退回原体=" + fallbacks + "｜漂移退回=" + driftFallbacks +
                   "｜建表=" + bootstraps + "｜写回格数=" + cellsWritten + "｜一致性核对=" + countChecks +
                   "｜带flag物增=" + bearersAdded + "｜带flag物删=" + bearersRemoved +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7008 接管通知=" + hits + "｜退回原体=" + fallbacks + "｜漂移退回=" + driftFallbacks +
                   "｜建表=" + bootstraps + "｜写回格数=" + cellsWritten + "｜一致性核对=" + countChecks +
                   "｜带flag物增=" + bearersAdded + "｜带flag物删=" + bearersRemoved + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 能失败的检验用读数（交给测试验证工程师）──
        /// <summary>用宿主原规则（真扫格内物表）算出该格应聚合的 linkFlags，供逐格比对。</summary>
        public static LinkFlags HostAggregate(Map map, IntVec3 cell)
        {
            if (map == null) return LinkFlags.None;
            List<Thing> list = map.thingGrid.ThingsListAt(cell);
            if (list == null) return LinkFlags.None;
            LinkFlags agg = LinkFlags.None;
            for (int i = 0; i < list.Count; i++) agg |= FlagsOf(list[i]);
            return agg;
        }

        /// <summary>本模块为该格维护出的聚合值（未经宿主核对）。</summary>
        public static LinkFlags ModuleAggregate(Map map, IntVec3 cell)
        {
            if (map == null) return LinkFlags.None;
            LinkAgg st;
            if (!States.TryGetValue(map, out st) || st == null || st.CellThingCount == null) return LinkFlags.None;
            int idx = map.cellIndices.CellToIndex(cell);
            if (idx < 0 || idx >= st.CellThingCount.Length) return LinkFlags.None;
            return AggregateOf(st, idx);
        }

        /// <summary>本模块维护的本格计数（供与宿主格内表 Count 对照）。</summary>
        public static int ModuleCellCount(Map map, IntVec3 cell)
        {
            if (map == null) return -1;
            LinkAgg st;
            if (!States.TryGetValue(map, out st) || st == null || st.CellThingCount == null) return -1;
            int idx = map.cellIndices.CellToIndex(cell);
            if (idx < 0 || idx >= st.CellThingCount.Length) return -1;
            return st.CellThingCount[idx];
        }

        // 【集成登记】（本模块不修改 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7008", typeof(G7008), nameof(G7008.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7008.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免要求（本模块与挂同一方法的模块，运行时全量机械校验读数）：
        //     ⚠ 目标键格式 = Gate.TargetKey 的实际格式：DeclaringType.FullName + "::" + Name
        
        //       ⇒ 参数类型写【短名】（Thing / IntVec3 / Boolean），不是全名。
        //     · Verse.ThingGrid::Register(Thing)      —— 与 G7016、G7011 挂同一宿主方法 ⇒ 2 行
        //     · Verse.ThingGrid::Deregister(Thing,Boolean) —— 与 G7011 挂同一宿主方法 ⇒ 1 行
        //     · Verse.LinkGrid::Notify_LinkerCreatedOrDestroyed(Thing) —— 目前无模块挂此方法 ⇒ 无需豁免行。
        //     （完整 7 行清单与依据原文见模块集成说明。）
        //  4) behavior_risk = MEDIUM（见 BehaviorRisk 常量）。

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7008);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(ThingGrid), "Register", new Type[] { typeof(Thing) });
            if (t0 != null) harmony.Patch(t0, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Register", BF)));
            MethodBase t1 = AccessTools.Method(typeof(ThingGrid), "Deregister", new Type[] { typeof(Thing), typeof(bool) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_ThingGrid_Deregister", BF)));
            MethodBase t2 = AccessTools.Method(typeof(LinkGrid), "Notify_LinkerCreatedOrDestroyed", new Type[] { typeof(Thing) });
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_Notify_LinkerCreatedOrDestroyed", BF)));
        }
    }
}
