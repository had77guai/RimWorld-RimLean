using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    
    //   「TempTerrainManager 移除队列存读档时整体出队重建」
    //
    // ── 1.7 宿主现场（IL 实读）──
    //   RimWorld.TempTerrainManager 字段面（5 字段）：
    
    //     private Map map；private FreezeManager freezeManager；private int32 cycleIndex；
    //     private PriorityQueue<TerrainRemoveTick,int32> terrainToRemove；  ← 本模块唯一接触的宿主队列
    
    
    
    //                       Scribe_Collections.Look<List<int32> >(ref ticks ,"terrainToRemoveTicks" ,LookMode.Value)
    
    
    //   ⇒ 宿主每次 ExposeData 调用都付一次「N 次 Dequeue + N 次 Enqueue」的堆往返；
    //     一个存读档周期内 ExposeData 共被调用 4 次（1.7 实读）：
    
    
    
    
    
    
    
    
    
    //     ⇒ 谓词 = (Count>0) && (Peek().tick <= TicksGame)；宿主移除且仅移除 tick<=TicksGame 的项。
    
    //
    // ── 本模块的消除手段（宿主 PriorityQueue 为唯一权威；本模块不维护任何镜像副本）──
    //   存档 Saving：用 PriorityQueue<TElement,TPriority>.UnorderedItems（.NET 公开 API）
    
    //     对宿主队列做**非破坏性 O(N)** 快照 → 按 tick 升序产出两个存档列表；
    //     **宿主队列一个元素都不动**（原版是「整体出队 → 写档 → 整体回填」，本模块两段都不做）。
    //   读档 LoadingVars：两个列表读回后，用反射把宿主队列**恢复为与读档数据逐条相同**：
    //     Clear() + 逐条 Enqueue(TerrainRemoveTick{cell=cells[i],tick=ticks[i]}, ticks[i])，
    //     **i 的推进顺序与宿主回填循环逐字一致** ⇒ 堆内部状态与原版读档后逐字相同。
    //   ResolvingCrossRefs(3) / PostLoadInit(4)：宿主在此二模式下的两次 Scribe 调用皆为空操作
    
    //      Scribe_Collections.Look(List)：mode!=1 且 mode!=2 ⇒ 只处理 LookMode.Reference，本处 LookMode.Value ⇒ 无操作），
    //     本模块只跳过「整体出队 + 整体回填」这一段 ⇒ 队列内容原样保留。
    //
    // ── 不得改变项 ──
    //   (1) 宿主 PriorityQueue 的元素集合：存档时不被本模块改动；读档时被恢复成与读档数据逐条相同；
    //   (2) TempTerrainManager.Tick 的移除循环一字不改（本模块**不对 Tick 打补丁**）；
    //   (3) 两个存档节点名 terrainToRemoveCells / terrainToRemoveTicks、元素类型与 LookMode(Value) 一字不改；
    //   (4) cycleIndex / freezeManager 两个 Scribe 键与 PostLoadInit 的 freezeManager 补建一字不改；
    //   (5) 移除顺序按 tick 升序（与宿主最小堆出队序一致）。
    //
    // ── 残留差异（behavior_risk = LOW）──
    //   (a) **同 tick 并列项的相对先后**：宿主写档时按最小堆出队序（同 tick 的堆内并列序）；
    //       本模块按 tick 升序 + 快照序（同 tick 的并列序可能不同）。
    //       ⇒ 只影响**不同格之间** RemoveTempTerrain 的调用先后（逐格独立操作，互不影响）；
    //       且原版自身在「出队→回填」之后同 tick 并列序同样会翻转（原版对同 tick 并列序本就不稳定）。
    //   (b) 宿主 PriorityQueue 的**堆内部布局**在存档后与原版不同：原版会被「出队→回填」重排，本模块原样保留。
    //       ⇒ 只影响 (a) 所说的同 tick 并列出队序；元素集合与主序（按 tick 升序）完全相同。
    // =====================================================================
    [LeanModule("G7025", "TempTerrainManager 移除队列存读档整体出队重建改为宿主队列非破坏性快照 + 读档原样回填（存/读档 O(N log N) → O(N)）", 2, HostGen.V17)]
    public static class G7025
    {
        public static ModuleState State;
        public const string ContractId = "G7025.D1.5.00101.tempterrain-queue-save-roundtrip.v2";

        public const string ContractDescription =
            "本模块消除『TempTerrainManager 移除队列存读档时整体出队重建』成本面。\n" +
            "How：宿主 TempTerrainManager::ExposeData 每被调用一次，就把私有 PriorityQueue<TerrainRemoveTick,int32> 整体出队成两个 List、\n" +
            "  再逐条回填回堆（每次 Dequeue/Enqueue 均 O(log N)）——一个存读档周期内 ExposeData 被调用 4 次（Saving / LoadingVars /\n" +
            "  ResolvingCrossRefs / PostLoadInit），即 4 轮「N 次 Dequeue + N 次 Enqueue」的堆往返。\n" +
            "  本模块只接管 ExposeData 一个方法\n" +
            "  ① 存档：用 PriorityQueue.UnorderedItems（.NET 公开 API）对宿主队列做**非破坏性 O(N) 快照**，按 tick 升序直接产出\n" +
            "     terrainToRemoveCells / terrainToRemoveTicks 两个存档列表；宿主队列一个元素都不动（不整体出队、不整体回填）。\n" +
            "  ② 读档：两个列表读回后，用反射把**宿主队列恢复为与读档数据逐条相同**（Clear + 逐条 Enqueue，i 的推进顺序与宿主\n" +
            "     回填循环逐字一致）——读档后宿主队列与原版读档后逐字相同 ⇒ 存档带来的待移除临时地形照常生效。\n" +
            "  ③ ResolvingCrossRefs / PostLoadInit：宿主在此二模式下的两次 Scribe 调用皆为空操作，本模块只跳过出队+回填两段。\n" +
            "Why 等价\n" +
            "  读档后宿主队列 = 读档列表逐条 Enqueue 的结果，与原版「整体出队（空队列）→ 读列表 → 逐条回填」的净效果逐条相同（元素相同、\n" +
            "  入队顺序相同 ⇒ 堆内部状态逐字相同）；\n" +
            "  存档时本模块不触碰宿主队列，原版则把队列「出队→回填」重排一次——元素集合与主序（按 tick 升序）完全相同，\n" +
            "  仅同 tick 并列项的相对先后与堆内部布局可能不同（逐格独立操作，不影响可观察结果）；\n" +
            "  移除谓词与时点由宿主 Tick 原体负责，本模块**不对 Tick 打补丁** ⇒ 移除语义一字未改。\n" +
            "反射面（据实登记）：本模块只读取宿主私有字段 PriorityQueue 的持有者 terrainToRemove（取队列实例），\n" +
            "  并只调用该队列对象**自身公开**的 Enqueue / Clear / get_Count / UnorderedItems；\n" +
            "  本模块**不写** terrainToRemove 字段本身，不改宿主任何其他字段，也不改 TerrainGrid。\n" +
            "不得改变：两个存档节点名、元素类型、LookMode(Value)；cycleIndex / freezeManager 两个 Scribe 键；PostLoadInit 的 freezeManager 补建；\n" +
            "  TempTerrainManager.Tick 的移除循环；移除顺序（按 tick 升序）。\n" +
            "残留差异（behavior_risk = LOW）：同 tick 多条移除计划的相对先后（宿主堆内并列序 vs 本模块快照序）只影响不同格之间\n" +
            "  RemoveTempTerrain 的调用先后；宿主队列在存档后的堆内部布局与原版不同（原版会被出队→回填重排）——两者都只改同 tick 并列序。\n" +
            "边界： D1.5 交付产物；未编译、未部署、未落账（编译与四道验证另行统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00101（DD48）—— 覆盖成本本体单面：\n" +
            "  『存/读档时整体出队重建』＝ ExposeData 内的 N 次 PriorityQueue.Dequeue（每次 O(log N)）+ N 次 Enqueue（每次 O(log N)）\n" +
            "  ⇒ 宿主一次 ExposeData 调用付 2N·O(log N) 的堆往返；一个存读档周期 ExposeData 被调用 4 次 ⇒ 合计 8N·O(log N)。\n" +
            "  本模块把该往返整体去掉（宿主队列在存/读档两侧都不被整体出队或整体回填）：\n" +
            "  存档侧用 UnorderedItems 的非破坏性 O(N) 快照产出列表；读档侧只把读到的列表逐条回填回宿主队列（这正是原版必须做、\n" +
            "  且不做就会导致『读档后待移除临时地形永不生效』的那一段，本模块按原版同样的顺序逐条做）。\n" +
            "【目标清单里本模块不打补丁的部分及理由】\n" +
            "  RimWorld.TempTerrainManager::Tick()：本模块**不打补丁**（移除谓词与移除时点一字不改，由宿主原体负责）。\n" +
            "  RimWorld.TempTerrainManager::QueueRemoveTerrain(IntVec3,int)：本模块**不打补丁**（入队照常执行）。\n" +
            "  ⇒ 本模块只对 TempTerrainManager::ExposeData 一个方法打补丁。";

        public const string BehaviorRisk = "LOW";

        // ── 宿主形状指纹（1.7 实测；不符即 Block，不装 ⇒ 原版原样）──
        private const int CsExposeData = 246;
        private const string LabelCycleIndex = "cycleIndex";
        private const string LabelFreezeManager = "freezeManager";
        private const string LabelCells = "terrainToRemoveCells";
        private const string LabelTicks = "terrainToRemoveTicks";
        private const string LabelQueue = "terrainToRemove";

        // ── 锚点句柄 ──
        private static MethodInfo mExposeData;
        private static FieldInfo fCycleIndex, fFreezeManager, fMap, fQueue;
        private static Type tTick;                       // RimWorld.TerrainRemoveTick（宿主 internal ⇒ 只能反射）
        private static FieldInfo fTickCell, fTickOf;     // 该结构体的 public 字段 cell / tick
        private static MethodInfo mEnqueue, mClear, mGetCount;
        private static PropertyInfo pUnorderedItems;     // PriorityQueue<,>.UnorderedItems（.NET 公开 API）
        private static FieldInfo fTupleItem1;            // ValueTuple<,>.Item1（快照项的元素槽）
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long saves, loads, restores, snapshots, faults;

        /// <summary>快照项：tick 升序排列；同 tick 时按快照序（Ord）定序 ⇒ 写档结果确定。</summary>
        private struct QueueItem
        {
            public int Tick;
            public IntVec3 Cell;
            public int Ord;
        }

        private const int Slot = 420;
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突检测按本方法枚举真实补丁目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mExposeData = AccessTools.Method(typeof(TempTerrainManager), "ExposeData", new Type[0]);
            if (mExposeData != null) list.Add(mExposeData);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                if (mExposeData == null)
                    mExposeData = AccessTools.Method(typeof(TempTerrainManager), "ExposeData", new Type[0]);
                fCycleIndex = AccessTools.Field(typeof(TempTerrainManager), LabelCycleIndex);
                fFreezeManager = AccessTools.Field(typeof(TempTerrainManager), LabelFreezeManager);
                fMap = AccessTools.Field(typeof(TempTerrainManager), "map");
                fQueue = AccessTools.Field(typeof(TempTerrainManager), LabelQueue);
                if (fCycleIndex == null || fFreezeManager == null || fMap == null || fQueue == null)
                {
                    resolveDiagnostic = "TempTerrainManager 字段缺失（cycleIndex / freezeManager / map / terrainToRemove）";
                    resolved = 2; return false;
                }

                // 宿主队列的运行时类型：PriorityQueue<RimWorld.TerrainRemoveTick,int32>（闭合泛型）
                Type qType = fQueue.FieldType;
                Type[] genArgs = qType.GetGenericArguments();
                if (genArgs.Length != 2)
                {
                    resolveDiagnostic = "terrainToRemove 字段类型不是双参泛型（实为 " + qType.FullName + "）";
                    resolved = 2; return false;
                }
                tTick = genArgs[0];
                fTickCell = tTick.GetField("cell");
                fTickOf = tTick.GetField("tick");
                if (fTickCell == null || fTickOf == null)
                {
                    resolveDiagnostic = "TerrainRemoveTick 的 cell / tick 字段不可解析";
                    resolved = 2; return false;
                }

                mEnqueue = qType.GetMethod("Enqueue", new Type[] { tTick, genArgs[1] });
                mClear = qType.GetMethod("Clear", new Type[0]);
                mGetCount = qType.GetMethod("get_Count", new Type[0]);
                pUnorderedItems = qType.GetProperty("UnorderedItems");
                if (mEnqueue == null || mClear == null || mGetCount == null)
                {
                    resolveDiagnostic = "PriorityQueue 的 Enqueue / Clear / get_Count 不可解析";
                    resolved = 2; return false;
                }
                if (pUnorderedItems == null)
                {
                    resolveDiagnostic = "PriorityQueue::UnorderedItems 不存在（非破坏性快照能力缺失）";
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

        // ── 非破坏性快照：O(N) 读出宿主队列的 (tick, cell)，不 Dequeue、不改宿主队列 ──
        private static bool TrySnapshotQueue(object queue, List<QueueItem> outItems)
        {
            outItems.Clear();
            object coll = pUnorderedItems.GetValue(queue, null);
            if (coll == null) return false;
            IEnumerable seq = coll as IEnumerable;
            if (seq == null) return false;
            IEnumerator en = seq.GetEnumerator();
            int ord = 0;
            while (en.MoveNext())
            {
                object item = en.Current;
                if (item == null) return false;
                FieldInfo item1 = fTupleItem1;
                if (item1 == null)
                {
                    item1 = item.GetType().GetField("Item1", BindingFlags.Public | BindingFlags.Instance);
                    if (item1 == null) return false;
                    fTupleItem1 = item1;
                }
                object elem = item1.GetValue(item);          // 装箱的 TerrainRemoveTick
                if (elem == null) return false;
                object cellObj = fTickCell.GetValue(elem);
                object tickObj = fTickOf.GetValue(elem);
                if (cellObj == null || tickObj == null) return false;
                QueueItem qi = new QueueItem();
                qi.Tick = (int)tickObj;
                qi.Cell = (IntVec3)cellObj;
                qi.Ord = ord++;
                outItems.Add(qi);
            }
            // 快照条数必须与宿主队列一致，否则快照不可信（不写档、交回宿主原体）
            int hostCount = (int)mGetCount.Invoke(queue, null);
            if (hostCount != outItems.Count) return false;
            snapshots++;
            return true;
        }

        private static int CompareQueueItem(QueueItem a, QueueItem b)
        {
            if (a.Tick != b.Tick) return a.Tick.CompareTo(b.Tick);
            return a.Ord.CompareTo(b.Ord);
        }

        // ── 读档回填：把宿主队列恢复成与读档数据逐条相同（顺序与宿主回填循环逐字一致）──
        private static bool TryRestoreQueue(object queue, List<IntVec3> cells, List<int> ticks)
        {
            // 健壮性修复: 回填前先快照宿主队列原状; 中途异常时按快照重建后原样上抛,
            //   避免 Clear 已执行、部分 Enqueue 已落地的半恢复队列随外层 catch 放行宿主原体后被二次回填污染。
            //   快照失败不阻断回填(退回原行为: 无备份直接回填)。
            List<QueueItem> backup = null;
            try
            {
                var snapBefore = new List<QueueItem>();
                if (TrySnapshotQueue(queue, snapBefore)) backup = snapBefore;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7025", e); backup = null; }
            try
            {
                mClear.Invoke(queue, null);
                int n = cells.Count;
                for (int i = 0; i < n; i++)
                {
                    object elem = Activator.CreateInstance(tTick);       // 装箱的 TerrainRemoveTick
                    fTickCell.SetValue(elem, cells[i]);
                    fTickOf.SetValue(elem, ticks[i]);
                    mEnqueue.Invoke(queue, new object[] { elem, ticks[i] });
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G7025", e);
                if (backup != null)
                {
                    try
                    {
                        mClear.Invoke(queue, null);
                        for (int i = 0; i < backup.Count; i++)
                        {
                            object elem = Activator.CreateInstance(tTick);
                            fTickCell.SetValue(elem, backup[i].Cell);
                            fTickOf.SetValue(elem, backup[i].Tick);
                            mEnqueue.Invoke(queue, new object[] { elem, backup[i].Tick });
                        }
                    }
                    catch (Exception ex) { Probe.ReportException(Slot, "G7025", ex); /* 重建再失败: 吞掉重建异常, 仍上抛原始回填异常 */ }
                }
                throw;
            }
            restores++;
            return true;
        }

        // ── 补丁：ExposeData 前缀（Saving / LoadingVars / ResolvingCrossRefs / PostLoadInit 四种模式接管）──
        [HarmonyPatch(typeof(TempTerrainManager), "ExposeData", new Type[0])]
        private static bool Prefix_ExposeData(TempTerrainManager __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            LoadSaveMode mode;
            try { mode = Scribe.mode; }
            catch (Exception e) { Probe.ReportException(Slot, "G7025", e); return true; }
            // ⚠ 1.7 实读：Verse.LoadSaveMode 成员为 Inactive(0)/Saving(1)/LoadingVars(2)/ResolvingCrossRefs(3)/PostLoadInit(4)
            //   （旧版的 Loading / Collecting 在 1.7 已改名）—— 名字写错 ⇒ 编译不过，务必逐字。
            if (mode == LoadSaveMode.Inactive) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 交回宿主原体
            // 健壮性修复: 接管前原值快照; catch 放行宿主原体前恢复已写回字段, 避免半接管状态被宿主原体读到。
            int origCycleIndex = 0;
            FreezeManager origFreezeManager = null;
            bool fieldsCaptured = false;
            // P0-1 (T19 2B): Saving 模式下从首次 Scribe 写入起置位; 一旦置位, catch
            //   绝不 return true 放行宿主原体在同一流重跑 (已写元素会重复落盘 = 存档损坏),
            //   改为记录异常 + Gate.Block 后原样上抛, 由存档上层中止本次保存。
            bool savingWriteStarted = false;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object queue = fQueue.GetValue(__instance);
                if (queue == null) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 队列不在（形状异常）⇒ 交回宿主原体

                // ── 预检：在做任何 Scribe 调用之前，先把「本模块要写/要读的东西」准备好；
                //    预检不过就交回宿主原体，避免出现「宿主原体又做一遍同样的 Scribe 调用」的重复读档。
                var snap = new List<QueueItem>();
                if (mode == LoadSaveMode.Saving)
                {
                    if (!TrySnapshotQueue(queue, snap)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 快照不可信 ⇒ 交回宿主原体（行为不缺项）
                }

                
                //   此刻尚未写回任何字段, 直接交回宿主原体即可)。
                origCycleIndex = (int)fCycleIndex.GetValue(__instance);
                origFreezeManager = fFreezeManager.GetValue(__instance) as FreezeManager;
                fieldsCaptured = true;

                int cycleIndex = origCycleIndex;
                // P0-1: Saving 的首次 Scribe 写入就在下一行 —— 调用前先置位。Scribe 无事务,
                //   调用中途抛异常时流里可能已落半个元素, 调用方无法区分「抛前未写」与「抛时已写」,
                //   故保守按「已开始写入」处理 (见 catch)。
                if (mode == LoadSaveMode.Saving) savingWriteStarted = true;
                Scribe_Values.Look(ref cycleIndex, LabelCycleIndex, 0, false);
                fCycleIndex.SetValue(__instance, cycleIndex);

                // ⚠ 必须用**宿主类型的强类型局部变量**调用 Scribe_Deep.Look<T>：
                //   T 由泛型实参推断，若用 object 局部变量则 T=object ⇒ 深查表按 object 查不到
                //   ⇒ freezeManager 读档会落空（宿主原体是 Look<FreezeManager>）⇒ 这里强类型。
                FreezeManager freezeManager = fFreezeManager.GetValue(__instance) as FreezeManager;
                Scribe_Deep.Look(ref freezeManager, LabelFreezeManager, new object[0]);
                fFreezeManager.SetValue(__instance, freezeManager);

                if (mode == LoadSaveMode.PostLoadInit)
                {
                    // 宿主在 PostLoadInit 里只做三件事：整体出队 + 整体回填（净效果＝队列不变）＋ freezeManager 补建。
                    // 本模块跳过前两段（队列原样保留），只复刻第三件。
                    if (freezeManager == null)
                    {
                        object map = fMap.GetValue(__instance);
                        if (map != null)
                            fFreezeManager.SetValue(__instance, CreateFreezeManager(map));
                    }
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                var cells = new List<IntVec3>();
                var ticks = new List<int>();

                if (mode == LoadSaveMode.Saving)
                {
                    // 快照已按 tick 升序排好（宿主最小堆出队序同为 tick 升序）⇒ 直接产出两个存档列表。
                    snap.Sort(CompareQueueItem);
                    for (int i = 0; i < snap.Count; i++)
                    {
                        cells.Add(snap[i].Cell);
                        ticks.Add(snap[i].Tick);
                    }
                    Scribe_Collections.Look(ref cells, LabelCells, LookMode.Value, new object[0]);
                    Scribe_Collections.Look(ref ticks, LabelTicks, LookMode.Value, new object[0]);
                    saves++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;   // 跳过宿主原 ExposeData（宿主队列不被触碰 ⇒ 整体出队/回填消失）
                }

                if (mode == LoadSaveMode.LoadingVars)
                {
                    // 两个列表由 Scribe 读回 ⇒ 逐条回填进宿主队列（宿主队列是唯一权威）。
                    Scribe_Collections.Look(ref cells, LabelCells, LookMode.Value, new object[0]);
                    Scribe_Collections.Look(ref ticks, LabelTicks, LookMode.Value, new object[0]);
                    TryRestoreQueue(queue, cells, ticks);
                    loads++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // ResolvingCrossRefs(3)：宿主此模式下 Scribe_Values.Look / Scribe_Deep.Look / Scribe_Collections.Look
                //   三处皆为空操作（1.7 IL 实读），其方法体实际只剩「整体出队 + 整体回填」这一段（净效果＝队列不变）。
                //   本模块跳过这一段 ⇒ 队列内容原样保留（读档时已按原版回填好）。
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                // P0-1 (T19 2B): Saving 已开始写入时同流已有(半)元素 —— 放行宿主原体整跑
                //   会把同样元素在同一流再写一遍 (重复元素 = 存档损坏)。故禁止 return true:
                //   记录异常 + Block 后原样上抛, 本次保存由上层中止, 完整性由「保存失败」兜底
                //   而不是「静默坏档」。精确流回滚不可证安全 (Scribe 无事务/流位置快照接口不可靠), 不采用。
                if (savingWriteStarted)
                {
                    Probe.ReportException(Slot, "G7025", e);
                    Gate.Block(State, "G7025.ExposeData 前缀 Saving 已开始写入后异常, 禁止同流放行原体/" + Gate.Desc(e));
                    throw;
                }
                // 健壮性修复: 已 SetValue 写回的 cycleIndex / freezeManager 先恢复接管前原值,
                //   再放行宿主原体整跑一遍 ExposeData, 避免宿主读到半接管状态。此路径仅当
                //   Saving 尚未开始写入或非 Saving 模式到达: 流上没有本模块写出的元素,
                //   原体整跑不会重复写本模块的元素。恢复失败只跳过不阻断放行。
                if (fieldsCaptured)
                {
                    try
                    {
                        fCycleIndex.SetValue(__instance, origCycleIndex);
                        fFreezeManager.SetValue(__instance, origFreezeManager);
                    }
                    catch (Exception ex) { Probe.ReportException(Slot, "G7025", ex); /* 恢复失败: 保持原放行语义, 不再叠加处理 */ }
                }
                Gate.Block(State, "G7025.ExposeData 前缀/" + Gate.Desc(e));
                return true;    // ★ 放行宿主原体：原版存档路径照常，行为不缺项
            }
        }

        /// <summary>PostLoadInit 时补建 FreezeManager（宿主原体同款）；用反射以免宿主 ctor 可见性变化导致编译不过。</summary>
        private static object CreateFreezeManager(object map)
        {
            Type t = typeof(Map).Assembly.GetType("Verse.FreezeManager");
            if (t == null) return null;
            return Activator.CreateInstance(t,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[] { map }, null);
        }

        // ── Validate：锚点断言 + 形状指纹；任一不符即 Block（不装 ⇒ 原版原样）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7025要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7025仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G7025 anchor fail: Targets()=" + tg.Length + "，要求1（TempTerrainManager::ExposeData）";
            if (!EnsureResolved()) return "G7025 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mExposeData) != CsExposeData)
                return "G7025 anchor fail: TempTerrainManager::ExposeData codeSize=" + S062IlScan.CodeSize(mExposeData) + "，要求" + CsExposeData + "，Block.";

            // 存档节点名必须逐字存在（否则存档键会变 ⇒ 破坏存档兼容）
            if (S062IlScan.CountLdstr(mExposeData, LabelCells) != 1)
                return "G7025 anchor fail: ExposeData 内 ldstr " + LabelCells + " 次数=" + S062IlScan.CountLdstr(mExposeData, LabelCells) + "，要求1，Block.";
            if (S062IlScan.CountLdstr(mExposeData, LabelTicks) != 1)
                return "G7025 anchor fail: ExposeData 内 ldstr " + LabelTicks + " 次数=" + S062IlScan.CountLdstr(mExposeData, LabelTicks) + "，要求1，Block.";
            if (S062IlScan.CountLdstr(mExposeData, LabelCycleIndex) != 1)
                return "G7025 anchor fail: ExposeData 内 ldstr " + LabelCycleIndex + " 次数=" + S062IlScan.CountLdstr(mExposeData, LabelCycleIndex) + "，要求1，Block.";
            if (S062IlScan.CountLdstr(mExposeData, LabelFreezeManager) != 1)
                return "G7025 anchor fail: ExposeData 内 ldstr " + LabelFreezeManager + " 次数=" + S062IlScan.CountLdstr(mExposeData, LabelFreezeManager) + "，要求1，Block.";

            // 宿主队列的 Dequeue/Enqueue 必须仍在宿主 ExposeData 里（否则成本结构与断言不符 ⇒ 本模块前提不成立）
            if (S062IlScan.CountCall(mExposeData, "Dequeue", "PriorityQueue" + (char)96 + "2") < 1)
                return "G7025 anchor fail: ExposeData 内 PriorityQueue::Dequeue 次数<1（成本结构与断言不符），Block.";
            if (S062IlScan.CountCall(mExposeData, "Enqueue", "PriorityQueue" + (char)96 + "2") < 1)
                return "G7025 anchor fail: ExposeData 内 PriorityQueue::Enqueue 次数<1（成本结构与断言不符），Block.";

            // ★ 新增：读档回填路径的三项前提必须全部可解析（否则读档后宿主队列恢复不了 ⇒ 行为回归）
            if (fQueue == null)
                return "G7025 anchor fail: 宿主私有字段 " + LabelQueue + " 不可解析（读档回填路径不可用），Block.";
            if (mEnqueue == null)
                return "G7025 anchor fail: PriorityQueue::Enqueue 不可解析（读档回填路径不可用），Block.";
            if (mClear == null)
                return "G7025 anchor fail: PriorityQueue::Clear 不可解析（读档回填路径不可用），Block.";
            if (tTick == null || fTickCell == null || fTickOf == null)
                return "G7025 anchor fail: TerrainRemoveTick 的 cell / tick 字段不可解析（读档回填路径不可用），Block.";
            if (pUnorderedItems == null)
                return "G7025 anchor fail: PriorityQueue::UnorderedItems 不存在（非破坏性快照能力缺失），Block.";

            return null;
        }

        // ── 运行期读数（供探针取用；只读，不改行为）──
        public static string Readout()
        {
            return "G7025 saves=" + saves + " loads=" + loads + " restores=" + restores
                 + " snapshots=" + snapshots + " faults=" + faults;
        }

        public static string Report()
        {
            return "G7025 saves=" + saves + "｜loads=" + loads + "｜restores=" + restores + "｜snapshots=" + snapshots + "｜faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7025);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(TempTerrainManager), "ExposeData", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_ExposeData", BF)));
        }
    }
}
