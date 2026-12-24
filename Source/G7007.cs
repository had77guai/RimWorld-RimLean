using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「CoverGrid 注册/注销无增量更新，对物件每占格全量重扫 thingGrid 列表取最高 fillPercent」
    //
    // 合同首句（逐字）：
    
    //
    // ── 1.7 宿主现场（本机只读 IL 实读）──
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 引擎并列规则 = 「仅严格大于才替换 ⇒ 并列取先出现者」，先出现 = thingGrid 格内列表顺序。
    //
    
    
    
    
    
    
    //     ⇒ List.Remove = **保序删除** ⇒ 存活者的相对次序恒等于注册序。
    //   ⇒ 结论：**「注册序」就是「格内表序」，且删除保序** ⇒ 用单调递增的注册序号做并列键，
    //     与引擎的「并列取先出现者」**逐条等价**。
    //
    // ── 消除手段 ──
    //   自维护 per-cell 候选结构（**max-heap**）：键 = (fillPercent 降序, 注册序号 升序) + 惰性删除。
    //   · RegisterInCell 前缀：确保本图镜像已建（首次建镜像时一次性从宿主 thingGrid 全量拷贝）；
    //     后缀：若界内则镜像追加该物（与宿主 List::Add 同序），并入堆。
    //   · DeregisterInCell 后缀：若界内则镜像保序移除，并把该候选标记为 dead（惰性）。
    //   · RecalculateCell 前缀：堆顶逐个出栈到暂存区，跳过 dead / 入参 / Destroyed / 未 Spawned /
    //     fillPercent ≤ 0.001 的项；命中的第一个即**并列取先出现者**的胜者；写回 innerArray 并跳体
    //     ⇒ 宿主的全表扫描整面消除（ThingsListAtFast 的元素遍历数归零）。
    //   ⇒ 候选集取自 **thingGrid 全量**（不是 CoverGrid 的 Fillage≠None 子集）：
    //     引擎门槛是 fillPercent > 0.001，而 ThingDef.Fillage 的门槛是 fillPercent ≥ 0.01；
    //     两者之间存在 (0.001, 0.01] 带，引擎会选它而 Fillage 子集不会 ⇒ 必须走 thingGrid 面。
    //
    // ── 失败回退（等价性护栏）──
    //   每次重算前做 O(1) 一致性核对：镜像条数必须等于宿主格内表条数，且末位元素必须同一引用；
    //   不一致 ⇒ **放行宿主原体**（本模块不接管该格）⇒ 行为逐字回到原版。
    //   ⇒ 模块中途启用、镜像漏项、宿主改版等一切漂移都落在这道闸上。
    //
    // ── 不得改变项 ──
    //   (1) 写回 innerArray 的 **Thing 引用**与宿主逐条规则算出的结果 ReferenceEquals 相同；
    //   (2) 无胜者时写回 null（宿主同）；
    //   (3) 跳过入参 / Destroyed / 未 Spawned / fillPercent ≤ 0.001 四条规则逐条照抄；
    //   (4) 并列取先出现者（注册序 = 格内表序）；
    //   (5) 宿主对 thingGrid 格内表的一切增删一字不改；CoverGrid.Register/DeRegister 不挂。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) fillPercent 取自 ThingDef（运行时不变）；若某 mod 运行期改 def.fillPercent，本模块的堆序会陈旧
    //       ⇒ 但一致性闸只看条数与末位，条数不变 ⇒ 不会回退。登记为已知边界。
    //   (b) 首次建镜像时一次性 O(全图格 + 全图物)（每图一次）。
    //   (c) 本模块挂 Verse.ThingGrid::RegisterInCell / DeregisterInCell（与 G2516、G2199 挂同一宿主方法）
    //       ⇒ 须 Core.cs 共存豁免。
    //   (d) coreclr JIT 下 prefix 的运行期行为无人验证 ⇒ 运行期生效需真实加载器验证。
    // =====================================================================
    [LeanModule("G7007", "CoverGrid 每占格全量重扫消除（per-cell max-heap 候选集 + 并列取先出现者等价）", 2, HostGen.V17)]
    public static class G7007
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=412，四槽打点见 Prefix_RecalculateCell（Probe.S2SlotsReady 门控）。
        private const int Slot = 412;
        public const string ContractId = "G7007.D1.5.00047.covergrid-percell-maxheap.v1";

        public const string ContractDescription =
            "本模块消除『CoverGrid 对物件每占格全量重扫 thingGrid 列表取最高 fillPercent』成本面。\n" +
            "How：自维护 per-cell 候选 max-heap（键 = fillPercent 降序 + 注册序号升序，惰性删除）。\n" +
            "  RegisterInCell / DeregisterInCell 的前缀后缀维护本图每格的候选镜像（镜像取自宿主 thingGrid 全量）；\n" +
            "  RecalculateCell 前缀按引擎逐条规则（跳过入参 / Destroyed / 未 Spawned / fillPercent≤0.001、\n" +
            "  仅严格大于才替换 ⇒ 并列取先出现者）从堆顶选出胜者，写回 innerArray 后跳体 ⇒ 全表扫描整面消除。\n" +
            "Why 等价：宿主格内表是「追加 + 保序删除」⇒ 存活者的相对次序恒等于注册序号 ⇒ 堆键的并列序与\n" +
            "  引擎的「并列取先出现者」逐条等价；候选集取自 thingGrid 全量而非 Fillage≠None 子集，\n" +
            "  故 (0.001,0.01] 的 fillPercent 带也被正确纳入。\n" +
            "失败回退：每次重算前 O(1) 核对镜像条数与末位引用，不一致 ⇒ 放行宿主原体（逐字回到原版行为）。\n" +
            "不得改变：写回 innerArray 的 Thing 引用、无胜者写 null、四条跳过规则、并列规则、\n" +
            "  thingGrid 格内表的一切增删（CoverGrid.Register/DeRegister 不挂）。\n" +
            "残留差异（behavior_risk = MEDIUM）：运行期改 def.fillPercent 会让堆序陈旧（登记为已知边界）；\n" +
            "  首次建镜像一次性 O(全图格+全图物)（每图一次）；与 G2516/G2199 同挂 ThingGrid 两个方法，须共存豁免；JIT 未实机验证。\n" +
            "边界：未编译、未部署、未登记（编译与验证由集成方统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】#00047 —— 全量覆盖：\n" +
            "  成本本体 = Verse.CoverGrid::RecalculateCell(IntVec3,Thing)（codeSize=132 / insns=55）内\n" +
            "  对 thingGrid.ThingsListAtFast(cell) 的**全列表逐项比较**（即「每占格全量重扫」）。\n" +
            "  消除：per-cell max-heap ⇒ 该方法体内 ThingsListAtFast 的**元素遍历数归零**（引擎调用面不变）。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsRegisterInCell = 101;
        private const int CsDeregisterInCell = 108;
        private const int CsRecalculateCell = 132;
        private const int InsRegisterInCell = 36;
        private const int InsDeregisterInCell = 42;
        private const int InsRecalculateCell = 55;
        private const float EngineMinFill = 0.001f;
        private const string SyntheticMember = "RecalculateCell_G7007_SYNTHETIC_zzz";

        private static MethodInfo mRegisterInCell, mDeregisterInCell, mRecalculateCell;
        private static FieldInfo fGridMap, fCoverMap, fInnerArray, fThingGridArray;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long hits, fallbacks, faults, bootstraps, mismatches, mirrorAdds, mirrorRemoves;

        private sealed class Cand
        {
            public Thing Thing;
            public float Fill;
            public long Seq;
            public bool Dead;
        }

        private sealed class Bucket
        {
            public readonly List<Thing> Mirror = new List<Thing>();
            public readonly List<Cand> Heap = new List<Cand>();
            public readonly Dictionary<Thing, Cand> Live = new Dictionary<Thing, Cand>();
        }

        private sealed class CoverState
        {
            public Map Map;
            public ThingGrid Grid;
            public bool Bootstrapped;
            public long Seq;
            public readonly Dictionary<IntVec3, Bucket> Buckets = new Dictionary<IntVec3, Bucket>();
            public readonly List<Cand> Stash = new List<Cand>();
        }

        private static readonly ConditionalWeakTable<Map, CoverState> States =
            new ConditionalWeakTable<Map, CoverState>();

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实目标面）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mRegisterInCell = AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            mDeregisterInCell = AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            mRecalculateCell = AccessTools.Method(typeof(CoverGrid), "RecalculateCell", new Type[] { typeof(IntVec3), typeof(Thing) });
            if (mRegisterInCell != null) list.Add(mRegisterInCell);
            if (mDeregisterInCell != null) list.Add(mDeregisterInCell);
            if (mRecalculateCell != null) list.Add(mRecalculateCell);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGridMap = AccessTools.Field(typeof(ThingGrid), "map");
                fCoverMap = AccessTools.Field(typeof(CoverGrid), "map");
                fInnerArray = AccessTools.Field(typeof(CoverGrid), "innerArray");
                fThingGridArray = AccessTools.Field(typeof(ThingGrid), "thingGrid");
                if (fGridMap == null || fCoverMap == null || fInnerArray == null || fThingGridArray == null)
                {
                    resolveDiagnostic = "成员缺失（ThingGrid.map / CoverGrid.map / CoverGrid.innerArray / ThingGrid.thingGrid）";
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

        // ── 每图状态（含一次性镜像建表）──
        private static CoverState StateFor(Map map)
        {
            if (map == null) return null;
            CoverState st = States.GetValue(map, delegate { return new CoverState(); });
            if (st.Map == null) st.Map = map;
            if (st.Grid == null) st.Grid = map.thingGrid;
            if (!st.Bootstrapped)
            {
                st.Bootstrapped = true;
                try
                {
                    List<Thing>[] grid = fThingGridArray.GetValue(st.Grid) as List<Thing>[];
                    if (grid != null)
                    {
                        for (int i = 0; i < grid.Length; i++)
                        {
                            List<Thing> lst = grid[i];
                            if (lst == null || lst.Count == 0) continue;
                            IntVec3 cell = map.cellIndices.IndexToCell(i);
                            Bucket b = BucketOf(st, cell);
                            for (int j = 0; j < lst.Count; j++)
                            {
                                Thing t = lst[j];
                                b.Mirror.Add(t);
                                Cand c = new Cand { Thing = t, Fill = FillOf(t), Seq = st.Seq++ };
                                b.Heap.Add(c);
                                SiftUp(b.Heap, b.Heap.Count - 1);
                                b.Live[t] = c;
                            }
                        }
                    }
                    bootstraps++;
                }
                catch (Exception e)
                {
                    faults++;
                    if (State != null) Gate.Block(State, "G7007.建镜像/" + Gate.Desc(e));
                }
            }
            return st;
        }

        private static float FillOf(Thing t)
        {
            if (t == null) return 0f;
            ThingDef def = t.def;
            if (def == null) return 0f;
            return def.fillPercent;
        }

        private static Bucket BucketOf(CoverState st, IntVec3 cell)
        {
            Bucket b;
            if (!st.Buckets.TryGetValue(cell, out b) || b == null)
            {
                b = new Bucket();
                st.Buckets[cell] = b;
            }
            return b;
        }

        // ── 堆序：fillPercent 降序、注册序号升序（NaN 一律排在后面且永不胜出）──
        private static bool Higher(Cand a, Cand b)
        {
            bool ag = a.Fill > b.Fill;
            bool bg = b.Fill > a.Fill;
            if (ag != bg) return ag;
            if (ag) return false;
            return a.Seq < b.Seq;
        }

        private static void SiftUp(List<Cand> heap, int i)
        {
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (!Higher(heap[i], heap[parent])) break;
                Cand tmp = heap[i]; heap[i] = heap[parent]; heap[parent] = tmp;
                i = parent;
            }
        }

        private static void SiftDown(List<Cand> heap, int i)
        {
            int n = heap.Count;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, best = i;
                if (l < n && Higher(heap[l], heap[best])) best = l;
                if (r < n && Higher(heap[r], heap[best])) best = r;
                if (best == i) break;
                Cand tmp = heap[i]; heap[i] = heap[best]; heap[best] = tmp;
                i = best;
            }
        }

        private static void HeapPop(List<Cand> heap)
        {
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            if (heap.Count > 0) SiftDown(heap, 0);
        }

        // ── 补丁 1：格内物表注册（镜像追加，与宿主 List::Add 同序）──
        [HarmonyPatch(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static void Prefix_RegisterInCell(ThingGrid __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null) return;
                CoverState st = StateFor(map);
                if (st == null) return;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7007.注册前缀/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static void Postfix_RegisterInCell(ThingGrid __instance, Thing t, IntVec3 c)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null || t == null) return;
                // 宿主对不界内的格是「Log.Warning + Destroy + 不加入」⇒ 此处必须同样不加入。
                if (!GenGrid.InBounds(c, map)) return;
                CoverState st = StateFor(map);
                if (st == null) return;
                Bucket b = BucketOf(st, c);
                b.Mirror.Add(t);
                Cand cand = new Cand { Thing = t, Fill = FillOf(t), Seq = st.Seq++ };
                b.Heap.Add(cand);
                SiftUp(b.Heap, b.Heap.Count - 1);
                b.Live[t] = cand;
                mirrorAdds++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7007.注册后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 2：格内物表注销（镜像保序移除 + 候选惰性失效）──
        [HarmonyPatch(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) })]
        private static void Postfix_DeregisterInCell(ThingGrid __instance, Thing t, IntVec3 c)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                Map map = fGridMap == null ? null : fGridMap.GetValue(__instance) as Map;
                if (map == null || t == null) return;
                if (!GenGrid.InBounds(c, map)) return;   // 宿主对不界内只 Log.Error，不删
                CoverState st = StateFor(map);
                if (st == null) return;
                Bucket b = BucketOf(st, c);
                b.Mirror.Remove(t);
                Cand cand;
                if (b.Live.TryGetValue(t, out cand))
                {
                    cand.Dead = true;
                    b.Live.Remove(t);
                }
                mirrorRemoves++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7007.注销后缀/" + Gate.Desc(e));
            }
        }

        // ── 补丁 3：重算（整面消除全表扫描）──
        [HarmonyPatch(typeof(CoverGrid), "RecalculateCell", new Type[] { typeof(IntVec3), typeof(Thing) })]
        private static bool Prefix_RecalculateCell(CoverGrid __instance, IntVec3 c, Thing ignoreThing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Map map = fCoverMap == null ? null : fCoverMap.GetValue(__instance) as Map;
                if (map == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CoverState st = StateFor(map);
                if (st == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing[] inner = fInnerArray.GetValue(__instance) as Thing[];
                if (inner == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int idx = map.cellIndices.CellToIndex(c);
                if (idx < 0 || idx >= inner.Length) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Bucket b = BucketOf(st, c);
                // ── O(1) 一致性核对：镜像条数 + 末位引用必须与宿主格内表一致 ──
                List<Thing> host = map.thingGrid.ThingsListAtFast(c);
                if (host == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (host.Count != b.Mirror.Count ||
                    (host.Count > 0 && !ReferenceEquals(host[host.Count - 1], b.Mirror[b.Mirror.Count - 1])))
                {
                    mismatches++;
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;    // ⛔ 镜像与宿主不一致 ⇒ 放行宿主原体
                }

                Thing winner = PickWinner(st, b, ignoreThing);
                inner[idx] = winner;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过宿主全表扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7007.重算/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行
            }
        }

        /// <summary>按引擎逐条规则选胜者：跳过入参 / Destroyed / 未 Spawned / fillPercent ≤ 0.001；
        /// 仅严格大于才替换 ⇒ 并列取先出现者（堆键的注册序号即表序）。</summary>
        private static Thing PickWinner(CoverState st, Bucket b, Thing skipThing)
        {
            st.Stash.Clear();
            Thing winner = null;
            while (b.Heap.Count > 0)
            {
                Cand top = b.Heap[0];
                if (top.Dead) { HeapPop(b.Heap); continue; }          // 已注销 ⇒ 永久丢弃
                if (top.Thing == skipThing) { st.Stash.Add(top); HeapPop(b.Heap); continue; }
                if (top.Thing.Destroyed) { st.Stash.Add(top); HeapPop(b.Heap); continue; }
                if (!top.Thing.Spawned) { st.Stash.Add(top); HeapPop(b.Heap); continue; }
                if (!(top.Fill > EngineMinFill)) { st.Stash.Add(top); HeapPop(b.Heap); continue; }
                winner = top.Thing;
                break;
            }
            for (int i = 0; i < st.Stash.Count; i++)
            {
                b.Heap.Add(st.Stash[i]);
                SiftUp(b.Heap, b.Heap.Count - 1);
            }
            st.Stash.Clear();
            return winner;
        }

        // ── Validate：锚点断言；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7007要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7007仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G7007 anchor fail: Targets()=" + tg.Length + "，要求3（RegisterInCell / DeregisterInCell / RecalculateCell）";
            if (!EnsureResolved()) return "G7007 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mRegisterInCell) != CsRegisterInCell)
                return "G7007 anchor fail: RegisterInCell codeSize=" + S062IlScan.CodeSize(mRegisterInCell) + "，要求" + CsRegisterInCell + "，Block.";
            if (S062IlScan.CodeSize(mDeregisterInCell) != CsDeregisterInCell)
                return "G7007 anchor fail: DeregisterInCell codeSize=" + S062IlScan.CodeSize(mDeregisterInCell) + "，要求" + CsDeregisterInCell + "，Block.";
            if (S062IlScan.CodeSize(mRecalculateCell) != CsRecalculateCell)
                return "G7007 anchor fail: RecalculateCell codeSize=" + S062IlScan.CodeSize(mRecalculateCell) + "，要求" + CsRecalculateCell + "，Block.";
            if (S062IlScan.CountInstructions(mRegisterInCell) != InsRegisterInCell)
                return "G7007 anchor fail: RegisterInCell 指令数=" + S062IlScan.CountInstructions(mRegisterInCell) + "，要求" + InsRegisterInCell + "，Block.";
            if (S062IlScan.CountInstructions(mDeregisterInCell) != InsDeregisterInCell)
                return "G7007 anchor fail: DeregisterInCell 指令数=" + S062IlScan.CountInstructions(mDeregisterInCell) + "，要求" + InsDeregisterInCell + "，Block.";
            if (S062IlScan.CountInstructions(mRecalculateCell) != InsRecalculateCell)
                return "G7007 anchor fail: RecalculateCell 指令数=" + S062IlScan.CountInstructions(mRecalculateCell) + "，要求" + InsRecalculateCell + "，Block.";

            // 成本本体断言：RecalculateCell 体内只取一次格内物表、只写回一次。
            if (S062IlScan.CountCall(mRecalculateCell, "ThingsListAtFast", "ThingGrid") != 1)
                return "G7007 anchor fail: RecalculateCell 体内 ThingsListAtFast 调用数≠1，Block.";
            if (S062IlScan.CountOp(mRecalculateCell, "stelem.ref") != 1)
                return "G7007 anchor fail: RecalculateCell 体内 stelem.ref≠1，Block.";

            // 判定规则断言：跳过入参 / Destroyed / 未 Spawned / 严格大于，四条各恰一处。
            if (S062IlScan.CountCall(mRecalculateCell, "get_Destroyed", "Thing") != 1)
                return "G7007 anchor fail: RecalculateCell 体内 get_Destroyed≠1，Block.";
            if (S062IlScan.CountCall(mRecalculateCell, "get_Spawned", "Thing") != 1)
                return "G7007 anchor fail: RecalculateCell 体内 get_Spawned≠1，Block.";
            if (S062IlScan.CountOp(mRecalculateCell, "beq.s") != 1)
                return "G7007 anchor fail: RecalculateCell 体内 beq.s≠1（跳过入参的判据变了），Block.";

            // 镜像序锚点：宿主格内表必须是「追加 + 保序删除」⇒ 注册序号 == 表序。
            if (S062IlScan.CountCall(mRegisterInCell, "Add", "List") != 1)
                return "G7007 anchor fail: RegisterInCell 体内 List::Add≠1，Block.";
            if (S062IlScan.CountCall(mDeregisterInCell, "Remove", "List") != 1)
                return "G7007 anchor fail: DeregisterInCell 体内 List::Remove≠1，Block.";

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(CoverGrid), SyntheticMember, new Type[0]) != null)
                return "G7007 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = faults = bootstraps = mismatches = mirrorAdds = mirrorRemoves = 0;
        }

        public static string Diagnostics()
        {
            return "G7007 接管重算=" + hits + "｜退回原体=" + fallbacks + "｜镜像不一致=" + mismatches +
                   "｜建镜像=" + bootstraps + "｜镜像增=" + mirrorAdds + "｜镜像删=" + mirrorRemoves +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7007 接管重算=" + hits + "｜退回原体=" + fallbacks + "｜镜像不一致=" + mismatches +
                   "｜建镜像=" + bootstraps + "｜镜像增=" + mirrorAdds + "｜镜像删=" + mirrorRemoves + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 能失败的检验用读数（交给测试验证工程师）──
        /// <summary>用宿主原规则（真扫格内物表）算出该格应选的 cover 引用，供逐格 ReferenceEquals 比对。</summary>
        public static Thing HostPickCover(Map map, IntVec3 cell, Thing skipThing)
        {
            if (map == null) return null;
            List<Thing> list = map.thingGrid.ThingsListAtFast(cell);
            if (list == null) return null;
            Thing best = null;
            float bestFill = EngineMinFill;
            for (int i = 0; i < list.Count; i++)
            {
                Thing t = list[i];
                if (t == null) continue;
                if (t == skipThing) continue;
                if (t.Destroyed) continue;
                if (!t.Spawned) continue;
                float f = FillOf(t);
                if (!(f > bestFill)) continue;
                best = t;
                bestFill = f;
            }
            return best;
        }

        /// <summary>本模块为该格选出的 cover 引用（未经宿主核对）。</summary>
        public static Thing ModulePickCover(Map map, IntVec3 cell, Thing skipThing)
        {
            if (map == null) return null;
            CoverState st = null;
            if (!States.TryGetValue(map, out st) || st == null) return null;
            Bucket b;
            if (!st.Buckets.TryGetValue(cell, out b) || b == null) return null;
            return PickWinner(st, b, skipThing);
        }

        // 【集成登记】（本模块不修改 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7007", typeof(G7007), nameof(G7007.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7007.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免要求（本模块与已装模块挂同一方法，运行时全量机械校验读数）：
        
        //       "Verse.ThingGrid::RegisterInCell(Thing,IntVec3)",
        //       "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "<仲裁依据>"),
        
        //       "Verse.ThingGrid::DeregisterInCell(Thing,IntVec3)" }, "<仲裁依据>"),
        //  4) behavior_risk = MEDIUM（见 BehaviorRisk 常量）。

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7007);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_RegisterInCell", BF)), postfix: new HarmonyMethod(self.GetMethod("Postfix_RegisterInCell", BF)));
            MethodBase t1 = AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_DeregisterInCell", BF)));
            MethodBase t2 = AccessTools.Method(typeof(CoverGrid), "RecalculateCell", new Type[] { typeof(IntVec3), typeof(Thing) });
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_RecalculateCell", BF)));
        }
    }
}
