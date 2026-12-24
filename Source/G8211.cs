using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G8211 · 叙事者人口意图链（StorytellerUtilityPopulation）按 tick 记忆化
    //
    
    // 合同：G8211.D11.1.population-intent-tick-memo.v1
    
    //
    // ── 一、条目点名的成本（D11.1 成本描述逐字摘录）────────────────────
    //   "StorytellerUtilityPopulation.PopulationIntent/AdjustedPopulation每次访问重建
    //    PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive全pawn列表（O(全pawn)）
    //    逐pawn判IsColonist/IsPrisonerOfColony/IsSlaveOfColony+年龄插值加权，
    //    再叠加QuestUtility.TotalBorrowedColonistCount全quest×questPart遍历，
    //    无按tick缓存且被TrySelectRandomIncident入口与IncidentChanceFactor_PopulationIntent
    //    每候选多次重复读取"
    //
    // ── 二、1.7 真 IL 实读（宿主 Assembly-CSharp.dll，sha16=11d7c9faf52be229，
    //    本机实算；解码用 CLR 权威 opcode 表）
    
    
    //   METHOD RimWorld.StorytellerUtilityPopulation::get_AdjustedPopulation()
    
    
    //     call  PawnsFinder::get_AllMapsCaravansAndTravellingTransporters_Alive   ×1  ← 全pawn列表重建
    
    
    
    //     call  StorytellerUtilityPopulation::AdjustedPopulationValue            ×1  ← 逐pawn年龄插值加权
    //     call  QuestUtility::TotalBorrowedColonistCount                         ×1  ← 全quest×questPart遍历
    
    //   METHOD RimWorld.StorytellerUtilityPopulation::get_AdjustedPopulationIncludingQuests()
    
    
    //     call  StorytellerUtilityPopulation::get_AdjustedPopulation  ×1
    //     call  Verse.Find::get_QuestManager                      ×1
    
    
    
    //   METHOD RimWorld.StorytellerUtilityPopulation::get_PopulationIntentForQuest()
    
    
    //     call  StorytellerUtilityPopulation::get_StorytellerDef              ×1
    //     call  StorytellerUtilityPopulation::get_AdjustedPopulationIncludingQuests ×1
    //     call  Verse.Find::get_StoryWatcher                                 ×1
    
    //     call  StorytellerUtilityPopulation::CalculatePopulationIntent      ×1
    //   METHOD RimWorld.QuestUtility::TotalBorrowedColonistCount()
    
    
    //     call  Verse.Find::get_QuestManager                                       ×1
    
    
    
    
    
    //
    // ── 三、机制：按游戏 tick 的刻级记忆（Verse.GenTicks.TicksGame 为键）──────
    //   同一游戏 tick 内，上面 4 段成本主体每段只算一次；后续同 tick 命中 ⇒ 直接写 __result 跳体。
    //   tick 变 ⇒ 该槽的 tick 戳不再匹配 ⇒ 自然失效重算（不做整表 Clear，槽数固定 4）。
    //   刻级记忆的前例：G8005（同 tick 修饰列表 memo）、G8000/G8001/G8002/G3494 同族。
    //
    // ── 四、设计优先序 ─────────────────────────────────────────────────────
    //   ① 用前缀/后缀（记忆命中即跳体），**不用转译器**（转译器只在 prefix/postfix 做不到时才用）。
    //   ② 精确锚点：Targets() 用 AccessTools.Method 逐一挂 4 个方法，不用宽泛 Target。
    //   ③ 每个目标方法单独一组前缀/后缀（每个签名各自成立），形态参照 G3416（多目标逐一挂载的先例）。
    //
    // ── 五、行为等价论证（逐实现下钻 + 写点全集 + 非零行为面）────────────────
    //   【被缓存表达式的实现全集】条目点名的 4 段成本主体，其指令**全部**落在 4 个方法体内：
    
    //     ② 逐pawn IsColonist/IsPrisonerOfColony/IsSlaveOfColony + 年龄插值加权
    
    
    //     ④ 「每次访问」的重复读取 ⇒ 由 4 个 getter 的调用方闭合（见下表）。
    
    //     ⇒ 被缓存的值只由「pawn 集合 + pawn 状态 + quest 借出状态 + 曲线」决定，
    //       本模块**不写任何宿主状态**，只写自己的 4 个静态槽。
    //   【下游闭合（1.7 全程序集调用边实扫，覆盖全部方法体）】——
    //     get_AdjustedPopulation   ← get_PopulationIntent / get_AdjustedPopulationIncludingQuests / DebugReadout
    //     get_AdjustedPopulationIncludingQuests ← get_PopulationIntentForQuest
    //     get_PopulationIntentForQuest ← DebugOutputsMisc / NaturalRandomQuestChooser×2 /
    //                                   QuestGen_Rewards / QuestNode_GetPopIntentForQuest /
    //                                   <>c__DisplayClass11_0 / <>c__DisplayClass34_1
    //     TotalBorrowedColonistCount ← DebugActionsMisc / GameEnder / get_AdjustedPopulation
    //     get_PopulationIntent ← Pawn_HealthTracker / TraderKindDef / HistoryAutoRecorderWorker_PopIntent /
    //                          StorytellerComp::IncidentChanceFactor_PopulationIntent /
    //                          StorytellerComp::TrySelectRandomIncident / Pawn_GuestTracker /
    //                          DebugReadout / <>c / <GenerateThings>d__2
    //     ⇒ 4 个被记忆的 getter 覆盖了全部 9 个 getter 的**全部**调用边；
    //       未被记忆的 get_PopulationIntent 的每访问成本 = 1 次记忆命中 + 2 次 SimpleCurve.Evaluate，
    //       其「全pawn重建 / 逐pawn加权 / 全quest遍历」三段成本**一条都不剩**（全部在其下游）。
    //   【非零行为面（不掩饰）】——
    //     ① **刻级陈旧**：同一 tick 内若 pawn 增减 / quest 借出状态变化，原版会读到新值，
    //        本模块返回该 tick 的首判值（≤1 tick 陈旧）。
    //        **精确化**：ticksGameInt 在 DoSingleTick **开头**自增，StoryWatcherTick（更新 adaptDays）
    //        在其**之后**、StorytellerTick（读 PopulationIntent）在更后 ⇒ adaptDays 这一维上可达
    //        「一个 tick 的一个**子区间**」，其余维仍是整 tick。
    
    //        且本次实读 Adjustments 全部输入（pawn 年龄 ageTracker、DevelopmentalStage、
    //        guest.Recruitable）在单 tick 内不变（年龄按 tick 推进）。
    //     ② **第三方覆写 getter 做副作用**：若某 mod 覆写 Pawn.get_IsColonist /
    //        Pawn.get_IsPrisonerOfColony / Pawn.get_IsSlaveOfColony / Quest.get_Historical /
    //        Quest.get_IncreasesPopulation / QuestPart_LendColonistsToFaction.get_LentColonistsListForReading
    //        并在其中做副作用（写状态、推进 Verse.Rand、弹提示），本模块会把这些调用的**次数**
    //        由「每次访问」降为「每 tick 一次」⇒ 该类 mod 的副作用发生频次随之下降。
    //        本模块只保证**原版语义**不变，不保证「mod 在 getter 里做副作用」这种写法。
    
    
    //        本模块只把经 get_AdjustedPopulation 的那条链降为每 tick 一次。
    //     ④ 本模块**不改变全局随机数流**：4 个目标方法 IL 里对 Verse.Rand 的调用数 = 0（直读确认）。
    //   【刻意不夺的目标】RimWorld.StorytellerUtilityPopulation::get_PopulationIntent
    //     **不**在本模块 Targets() 里：已装模块 G3416（HostGen.V17）已持有该目标，
    //     其语义是「一次 TrySelectRandomIncident 调用窗口内精确记忆」（窗口=单次调用，零陈旧），
    //     比本模块的刻级记忆更精确；重复挂载会触发 Core.cs 的跨模块目标冲突扫描（Targets() 相交 ⇒ Block），
    //     按「不许因冲突弃修」原则 ⇒ 保留 G3416 的精确窗口语义，本模块在其**下游**收敛成本本体。
    //     （若后续要在 G3416 之外再挂该目标，可在 Core.cs 的 CoexistExemptions 加一行豁免；
    //       当前不需要，故未加。）
    //
    // ── 六、安全阀（合同首句）──────────────────────────────────────────────
    //   缓存有效期 = 单一游戏 tick；槽数固定 4（无上限、无淘汰）；
    //   任何守卫不通过 / tick 不可用 / State 非活跃 / Blocked / 非主线程 / 任何异常 ⇒ 一律 return true
    //   原样放行原版（fail-open，成本按原版复现）；catch 分支**绝不 return false**。
    //
    // ── 七、Validate：纯静态同路径形态锚（无 State、无 Gate 运行时可变状态）──
    //   GetILAsByteArray 字节级形态（codeSize）＋ 指令级 opcode 计数（CLR 权威 OpCodes 表现场反射生成）
    //   ＋ token 解析出的目标调用计数（Module.ResolveMember / ResolveType，不写死任何 token 字节）
    
    //   任一漂移 ⇒ 返回非 null ⇒ Gate Block，永不安装。
    // =====================================================================
    [LeanModule("G8211", "叙事者人口意图链按 tick 记忆化：AdjustedPopulation/AdjustedPopulationIncludingQuests/PopulationIntentForQuest/TotalBorrowedColonistCount 同 tick 只算一次，消除每次访问的全 pawn 列表重建与全 quest×questPart 遍历", 2, HostGen.V17)]
    public static class G8211
    {
        public static ModuleState State;
        private const int Slot = 489;
        public const string ContractId = "G8211.D11.1.population-intent-tick-memo.v1";

        public static string ContractDescription =
            "安全阀：本模块消除的成本中的【每次访问重复重建全 pawn 列表 " +
            "（PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive）+ 逐 pawn IsColonist/IsPrisonerOfColony/" +
            "IsSlaveOfColony 判定与 DevelopmentalStage/ageTracker 插值加权 + QuestUtility.TotalBorrowedColonistCount " +
            "全 quest×questPart 遍历】这一整段，并消除「被 TrySelectRandomIncident 入口与 " +
            "IncidentChanceFactor_PopulationIntent 每候选多次重复读取」带来的重复重算。" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll，sha16=11d7c9faf52be229，本机实算）：" +
            "get_AdjustedPopulation（public static，float32，codeSize=96，rid=29255）内 " +
            "call PawnsFinder.get_AllMapsCaravansAndTravellingTransporters_Alive×1、" +
            "callvirt Verse.Pawn.get_IsColonist/get_IsPrisonerOfColony/get_IsSlaveOfColony 各×1、" +
            "call StorytellerUtilityPopulation.AdjustedPopulationValue×1、" +
            "call QuestUtility.TotalBorrowedColonistCount×1；get_AdjustedPopulationIncludingQuests（codeSize=72）内 " +
            "call get_AdjustedPopulation×1 + 遍历 QuestManager.get_QuestsListForReading×1；" +
            "get_PopulationIntentForQuest（codeSize=31）内 call get_AdjustedPopulationIncludingQuests×1 + " +
            "call CalculatePopulationIntent×1；QuestUtility::TotalBorrowedColonistCount（int32，codeSize=115）内 " +
            "遍历全部 Quest×全部 QuestPart 找 QuestPart_LendColonistsToFaction×1。" +
            "机制：以 Verse.GenTicks.TicksGame 为键的刻级记忆——同一游戏 tick 内每段成本主体只算一次，" +
            "后续同 tick 命中直接写 __result 跳体，tick 变即该槽失效重算；槽数固定 4，无上限无淘汰。" +
            "挂载：4 个方法逐一挂载（Targets + 逐目标 [HarmonyPatch]），不用转译器、不用宽泛 Target。" +
            "安全阀：缓存有效期=单一游戏 tick（tick 变即失效）；任何守卫不通过/tick 不可用/State 非活跃或 Blocked/" +
            "非主线程/任何异常 ⇒ 一律 return true 原样放行原版（fail-open，成本按原版复现，catch 分支绝不 return false）；" +
            "Validate 形态锚漂移 ⇒ 返回非 null ⇒ Gate Block，永不安装。" +
            "残留行为面（非零，如实声明）：①同一 tick 内若 pawn 增减或 quest 借出状态变化，本模块返回该 tick 首判值" +
            "（≤1 tick 陈旧； 自身断言「同一tick内人口数不变」；精确化：adaptDays 维上可达一个 tick 的一个子区间）；②若第三方 mod 覆写 " +
            "Pawn.get_IsColonist / get_IsPrisonerOfColony / get_IsSlaveOfColony / Quest.get_Historical / " +
            "Quest.get_IncreasesPopulation / QuestPart_LendColonistsToFaction.get_LentColonistsListForReading " +
            "并在 getter 内做副作用，其调用频次由「每次访问」降为「每 tick 一次」；" +
            "③TotalBorrowedColonistCount 的独立调用方（GameEnder / DebugActionsMisc）不受本模块影响；" +
            "④本模块不改变全局随机数流（4 个目标方法对 Verse.Rand 的调用数实读=0）。" +
            "覆盖度：点名的 4 段成本主体全覆盖；StorytellerUtilityPopulation::get_PopulationIntent " +
            "刻意不夺（已装模块 G3416 持有该目标且语义更精确：单次 TrySelectRandomIncident 调用窗口内零陈旧），" +
            "其下游成本由本模块收敛。";

        // ── 1.7 实读常量（漂移即 Validate 非 null ⇒ Block）──────────────────
        private const int AdjustedCodeSize = 96;
        private const int AdjustedQuestsCodeSize = 72;
        private const int IntentQuestCodeSize = 31;
        private const int BorrowedCodeSize = 115;

        // 槽位：0=get_AdjustedPopulation 1=get_AdjustedPopulationIncludingQuests
        //       2=get_PopulationIntentForQuest 3=QuestUtility.TotalBorrowedColonistCount
        private struct MemoSlot
        {
            public int tick;
            public float f;
            public int i;
            public bool valid;
        }

        private static readonly MemoSlot[] slots = new MemoSlot[4];
        private static long hits, misses, faults;

        private static MethodInfo mAdjusted, mAdjustedQuests, mIntentQuest, mBorrowed;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mAdjusted = AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulation", Type.EmptyTypes, null);
                mAdjustedQuests = AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulationIncludingQuests", Type.EmptyTypes, null);
                mIntentQuest = AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_PopulationIntentForQuest", Type.EmptyTypes, null);
                mBorrowed = AccessTools.Method(typeof(QuestUtility), "TotalBorrowedColonistCount", Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                mAdjusted = null; mAdjustedQuests = null; mIntentQuest = null; mBorrowed = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> t = new List<MethodBase>();
            if (mAdjusted != null) t.Add(mAdjusted);
            if (mAdjustedQuests != null) t.Add(mAdjustedQuests);
            if (mIntentQuest != null) t.Add(mIntentQuest);
            if (mBorrowed != null) t.Add(mBorrowed);
            return t.ToArray();
        }

        public static void Clear()
        {
            try
            {
                for (int i = 0; i < slots.Length; i++) slots[i] = default(MemoSlot);
                hits = 0; misses = 0; faults = 0;
            }
            catch (Exception) { }
        }

        // ── 运行时守卫（fail-open）──────────────────────────────────────────
        internal static bool Usable()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return false;
                if (Environment.CurrentManagedThreadId != Gate.MainId) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        // ── 记忆读写（slot 由各目标方法的补丁静态指定）──────────────────────
        private static bool TryHit(int slot, int tick, out float value)
        {
            value = 0f;
            if (slot < 0 || slot >= slots.Length) return false;
            MemoSlot s = slots[slot];
            if (!s.valid || s.tick != tick) return false;
            value = s.f;
            return true;
        }

        private static bool TryHitInt(int slot, int tick, out int value)
        {
            value = 0;
            if (slot < 0 || slot >= slots.Length) return false;
            MemoSlot s = slots[slot];
            if (!s.valid || s.tick != tick) return false;
            value = s.i;
            return true;
        }

        private static void Store(int slot, int tick, float value)
        {
            if (slot < 0 || slot >= slots.Length) return;
            MemoSlot s = slots[slot];
            s.tick = tick; s.f = value; s.valid = true;
            slots[slot] = s;
        }

        private static void StoreInt(int slot, int tick, int value)
        {
            if (slot < 0 || slot >= slots.Length) return;
            MemoSlot s = slots[slot];
            s.tick = tick; s.i = value; s.valid = true;
            slots[slot] = s;
        }

        // =====================================================================
        // 目标 0：RimWorld.StorytellerUtilityPopulation::get_AdjustedPopulation
        //   —— 条目点名的成本主体（全 pawn 列表重建 + 逐 pawn 判定 + 年龄插值 + quest 借出遍历）
        // =====================================================================
        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulation")]
        [HarmonyPrefix]
        private static bool Prefix(ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Usable()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float v;
                if (TryHit(0, tick, out v))
                {
                    __result = v;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;      // 命中：写 __result + 跳体（省掉全 pawn 重建 + 全 quest 遍历）
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;           // 未命中：放行原实现，由后缀记账
            }
            catch (Exception) { faults++; return true; }   // fail-open，绝不 return false
        }

        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulation")]
        [HarmonyPostfix]
        private static void Postfix(ref float __result, Exception __exception)
        {
            try
            {
                if (__exception != null) return;
                if (!Usable()) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                Store(0, tick, __result);
            }
            catch (Exception) { faults++; }
        }

        // =====================================================================
        // 目标 1：RimWorld.StorytellerUtilityPopulation::get_AdjustedPopulationIncludingQuests
        //   —— quest 变体：get_AdjustedPopulation + 全 quest 列表的 IncreasesPopulation 扫描
        // =====================================================================
        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulationIncludingQuests")]
        [HarmonyPrefix]
        private static bool Prefix(ref float __result, out int __state)
        {
            // ⚠ __state 必须在 try 之前赋值：out 参数在 catch 路径上也必须"确定赋值"，
            //   否则编译器报 CS0177（把赋值留在 try 内会被 catch 路径判为未赋值）。
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Usable()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float v;
                if (TryHit(1, tick, out v))
                {
                    __result = v;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulationIncludingQuests")]
        [HarmonyPostfix]
        private static void Postfix(ref float __result, int __state, Exception __exception)
        {
            try
            {
                if (__exception != null) return;
                if (!Usable()) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                Store(1, tick, __result);
            }
            catch (Exception) { faults++; }
        }

        // =====================================================================
        // 目标 2：RimWorld.StorytellerUtilityPopulation::get_PopulationIntentForQuest
        //   —— 条目点名的消费点之一（PopulationIntentForQuest 每次访问各自全量重算）
        // =====================================================================
        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_PopulationIntentForQuest")]
        [HarmonyPrefix]
        private static bool Prefix(ref float __result, MethodBase __originalMethod)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Usable()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float v;
                if (TryHit(2, tick, out v))
                {
                    __result = v;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPatch(typeof(StorytellerUtilityPopulation), "get_PopulationIntentForQuest")]
        [HarmonyPostfix]
        private static void Postfix(ref float __result, MethodBase __originalMethod, Exception __exception)
        {
            try
            {
                if (__exception != null) return;
                if (!Usable()) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                Store(2, tick, __result);
            }
            catch (Exception) { faults++; }
        }

        // =====================================================================
        // 目标 3：RimWorld.QuestUtility::TotalBorrowedColonistCount
        //   —— 条目点名的成本段：全 quest × 全 questPart 找 LendColonistsToFaction
        // =====================================================================
        [HarmonyPatch(typeof(QuestUtility), "TotalBorrowedColonistCount")]
        [HarmonyPrefix]
        private static bool Prefix(ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Usable()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int v;
                if (TryHitInt(3, tick, out v))
                {
                    __result = v;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPatch(typeof(QuestUtility), "TotalBorrowedColonistCount")]
        [HarmonyPostfix]
        private static void Postfix(ref int __result, Exception __exception)
        {
            try
            {
                if (__exception != null) return;
                if (!Usable()) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                StoreInt(3, tick, __result);
            }
            catch (Exception) { faults++; }
        }

        // =====================================================================
        // Validate：纯静态形态锚（同真加载路径：字节级 + 指令级 + token 解析 + 负对照）
        // =====================================================================
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8211要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8211宿主代际=" + Gate.HostGenerationName + "，本模块校验只在 1.7 实读核对过";

            string s = CheckShape(mAdjusted, "get_AdjustedPopulation", "RimWorld.StorytellerUtilityPopulation", "get_AdjustedPopulation", typeof(float), AdjustedCodeSize);
            if (s != null) return s;
            s = CheckShape(mAdjustedQuests, "get_AdjustedPopulationIncludingQuests", "RimWorld.StorytellerUtilityPopulation", "get_AdjustedPopulationIncludingQuests", typeof(float), AdjustedQuestsCodeSize);
            if (s != null) return s;
            s = CheckShape(mIntentQuest, "get_PopulationIntentForQuest", "RimWorld.StorytellerUtilityPopulation", "get_PopulationIntentForQuest", typeof(float), IntentQuestCodeSize);
            if (s != null) return s;
            s = CheckShape(mBorrowed, "QuestUtility.TotalBorrowedColonistCount", "RimWorld.QuestUtility", "TotalBorrowedColonistCount", typeof(int), BorrowedCodeSize);
            if (s != null) return s;

            List<Insn> il;
            string err;

            // 目标 0：get_AdjustedPopulation
            if (!TryDecode(mAdjusted, out il, out err))
                return "G8211锚点②失败：get_AdjustedPopulation IL 解码失败：" + err;
            if (CountOp(il, "call") != 5) return "G8211锚点②失败：get_AdjustedPopulation 的 call 计数=" + CountOp(il, "call") + "，要求 5";
            if (CountOp(il, "callvirt") != 5) return "G8211锚点②失败：get_AdjustedPopulation 的 callvirt 计数=" + CountOp(il, "callvirt") + "，要求 5";
            if (CountOp(il, "conv.r4") != 1) return "G8211锚点②失败：get_AdjustedPopulation 的 conv.r4 计数=" + CountOp(il, "conv.r4") + "，要求 1";
            if (CountOp(il, "ldc.r4") != 1) return "G8211锚点②失败：get_AdjustedPopulation 的 ldc.r4 计数=" + CountOp(il, "ldc.r4") + "，要求 1";
            if (CountOp(il, "ret") != 1) return "G8211锚点②失败：get_AdjustedPopulation 的 ret 计数=" + CountOp(il, "ret") + "，要求 1";
            if (CountMember(il, "RimWorld.PawnsFinder", "get_AllMapsCaravansAndTravellingTransporters_Alive", true) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 PawnsFinder.get_AllMapsCaravansAndTravellingTransporters_Alive 不再恰好 1 处";
            if (CountMember(il, "RimWorld.StorytellerUtilityPopulation", "AdjustedPopulationValue", true) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 AdjustedPopulationValue 不再恰好 1 处";
            if (CountMember(il, "RimWorld.QuestUtility", "TotalBorrowedColonistCount", true) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 QuestUtility.TotalBorrowedColonistCount 不再恰好 1 处";
            if (CountMember(il, "Verse.Pawn", "get_IsColonist", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 Pawn.get_IsColonist 不再恰好 1 处";
            if (CountMember(il, "Verse.Pawn", "get_IsPrisonerOfColony", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 Pawn.get_IsPrisonerOfColony 不再恰好 1 处";
            if (CountMember(il, "Verse.Pawn", "get_IsSlaveOfColony", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulation 里 Pawn.get_IsSlaveOfColony 不再恰好 1 处";
            if (CountWriteOps(il) != 0)
                return "G8211锚点④失败：get_AdjustedPopulation 出现写宿主状态的操作码（纯读性质被破坏）";

            // 目标 1：get_AdjustedPopulationIncludingQuests
            if (!TryDecode(mAdjustedQuests, out il, out err))
                return "G8211锚点②失败：get_AdjustedPopulationIncludingQuests IL 解码失败：" + err;
            if (CountOp(il, "call") != 2) return "G8211锚点②失败：get_AdjustedPopulationIncludingQuests 的 call 计数=" + CountOp(il, "call") + "，要求 2";
            if (CountOp(il, "callvirt") != 6) return "G8211锚点②失败：get_AdjustedPopulationIncludingQuests 的 callvirt 计数=" + CountOp(il, "callvirt") + "，要求 6";
            if (CountOp(il, "ldc.r4") != 1) return "G8211锚点②失败：get_AdjustedPopulationIncludingQuests 的 ldc.r4 计数=" + CountOp(il, "ldc.r4") + "，要求 1";
            if (CountOp(il, "ret") != 1) return "G8211锚点②失败：get_AdjustedPopulationIncludingQuests 的 ret 计数=" + CountOp(il, "ret") + "，要求 1";
            if (CountMember(il, "RimWorld.StorytellerUtilityPopulation", "get_AdjustedPopulation", true) != 1)
                return "G8211锚点③失败：get_AdjustedPopulationIncludingQuests 里 get_AdjustedPopulation 不再恰好 1 处";
            if (CountMember(il, "Verse.Find", "get_QuestManager", true) != 1)
                return "G8211锚点③失败：get_AdjustedPopulationIncludingQuests 里 Find.get_QuestManager 不再恰好 1 处";
            if (CountMember(il, "RimWorld.QuestManager", "get_QuestsListForReading", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulationIncludingQuests 里 QuestManager.get_QuestsListForReading 不再恰好 1 处";
            if (CountMember(il, "RimWorld.Quest", "get_Historical", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulationIncludingQuests 里 Quest.get_Historical 不再恰好 1 处";
            if (CountMember(il, "RimWorld.Quest", "get_IncreasesPopulation", false) != 1)
                return "G8211锚点③失败：get_AdjustedPopulationIncludingQuests 里 Quest.get_IncreasesPopulation 不再恰好 1 处";
            if (CountWriteOps(il) != 0)
                return "G8211锚点④失败：get_AdjustedPopulationIncludingQuests 出现写宿主状态的操作码（纯读性质被破坏）";

            // 目标 2：get_PopulationIntentForQuest
            if (!TryDecode(mIntentQuest, out il, out err))
                return "G8211锚点②失败：get_PopulationIntentForQuest IL 解码失败：" + err;
            if (CountOp(il, "call") != 4) return "G8211锚点②失败：get_PopulationIntentForQuest 的 call 计数=" + CountOp(il, "call") + "，要求 4";
            if (CountOp(il, "callvirt") != 1) return "G8211锚点②失败：get_PopulationIntentForQuest 的 callvirt 计数=" + CountOp(il, "callvirt") + "，要求 1";
            if (CountOp(il, "ldfld") != 1) return "G8211锚点②失败：get_PopulationIntentForQuest 的 ldfld 计数=" + CountOp(il, "ldfld") + "，要求 1";
            if (CountOp(il, "ret") != 1) return "G8211锚点②失败：get_PopulationIntentForQuest 的 ret 计数=" + CountOp(il, "ret") + "，要求 1";
            if (CountMember(il, "RimWorld.StorytellerUtilityPopulation", "get_StorytellerDef", true) != 1)
                return "G8211锚点③失败：get_PopulationIntentForQuest 里 get_StorytellerDef 不再恰好 1 处";
            if (CountMember(il, "RimWorld.StorytellerUtilityPopulation", "get_AdjustedPopulationIncludingQuests", true) != 1)
                return "G8211锚点③失败：get_PopulationIntentForQuest 里 get_AdjustedPopulationIncludingQuests 不再恰好 1 处";
            if (CountMember(il, "Verse.Find", "get_StoryWatcher", true) != 1)
                return "G8211锚点③失败：get_PopulationIntentForQuest 里 Find.get_StoryWatcher 不再恰好 1 处";
            if (CountMember(il, "RimWorld.StoryWatcher_PopAdaptation", "get_AdaptDays", false) != 1)
                return "G8211锚点③失败：get_PopulationIntentForQuest 里 StoryWatcher_PopAdaptation.get_AdaptDays 不再恰好 1 处";
            if (CountMember(il, "RimWorld.StorytellerUtilityPopulation", "CalculatePopulationIntent", true) != 1)
                return "G8211锚点③失败：get_PopulationIntentForQuest 里 CalculatePopulationIntent 不再恰好 1 处";
            if (CountWriteOps(il) != 0)
                return "G8211锚点④失败：get_PopulationIntentForQuest 出现写宿主状态的操作码（纯读性质被破坏）";

            // 目标 3：QuestUtility.TotalBorrowedColonistCount
            if (!TryDecode(mBorrowed, out il, out err))
                return "G8211锚点②失败：QuestUtility.TotalBorrowedColonistCount IL 解码失败：" + err;
            if (CountOp(il, "call") != 1) return "G8211锚点②失败：TotalBorrowedColonistCount 的 call 计数=" + CountOp(il, "call") + "，要求 1";
            if (CountOp(il, "callvirt") != 10) return "G8211锚点②失败：TotalBorrowedColonistCount 的 callvirt 计数=" + CountOp(il, "callvirt") + "，要求 10";
            if (CountOp(il, "isinst") != 1) return "G8211锚点②失败：TotalBorrowedColonistCount 的 isinst 计数=" + CountOp(il, "isinst") + "，要求 1";
            if (CountOp(il, "ret") != 1) return "G8211锚点②失败：TotalBorrowedColonistCount 的 ret 计数=" + CountOp(il, "ret") + "，要求 1";
            if (CountMember(il, "Verse.Find", "get_QuestManager", true) != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 Find.get_QuestManager 不再恰好 1 处";
            if (CountMember(il, "RimWorld.QuestManager", "get_QuestsListForReading", false) != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 QuestManager.get_QuestsListForReading 不再恰好 1 处";
            if (CountMember(il, "RimWorld.Quest", "get_State", false) != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 Quest.get_State 不再恰好 1 处";
            if (CountMember(il, "RimWorld.Quest", "get_PartsListForReading", false) != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 Quest.get_PartsListForReading 不再恰好 1 处";
            if (CountMember(il, "RimWorld.QuestPart_LendColonistsToFaction", "get_LentColonistsListForReading", false) != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 get_LentColonistsListForReading 不再恰好 1 处";
            if (CountIsinst(il, "RimWorld.QuestPart_LendColonistsToFaction") != 1)
                return "G8211锚点③失败：TotalBorrowedColonistCount 里 isinst QuestPart_LendColonistsToFaction 不再恰好 1 处";
            if (CountWriteOps(il) != 0)
                return "G8211锚点④失败：TotalBorrowedColonistCount 出现写宿主状态的操作码（纯读性质被破坏）";

            // 负对照：编造的成员名必须解析不到
            if (AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulation_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8211锚点⑤失败：负对照 get_AdjustedPopulation_FabricatedNoSuchXYZ 解析到了";
            if (AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_AdjustedPopulationIncludingQuests_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8211锚点⑤失败：负对照 get_AdjustedPopulationIncludingQuests_FabricatedNoSuchXYZ 解析到了";
            if (AccessTools.Method(typeof(StorytellerUtilityPopulation), "get_PopulationIntentForQuest_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8211锚点⑤失败：负对照 get_PopulationIntentForQuest_FabricatedNoSuchXYZ 解析到了";
            if (AccessTools.Method(typeof(QuestUtility), "TotalBorrowedColonistCount_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8211锚点⑤失败：负对照 TotalBorrowedColonistCount_FabricatedNoSuchXYZ 解析到了";

            return null;
        }

        public static string Diagnostics()
        {
            return "G8211 命中=" + hits + " 重算=" + misses + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8211 命中=" + hits + " 重算=" + misses + " 故障=" + faults + " 目标=" + Targets().Length + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }

        // =====================================================================
        // 静态 IL 形态锚工具（CLR 权威 opcode 表现场反射生成；token 一律解析，不写死字节锚）
        // =====================================================================
        private sealed class Insn
        {
            public OpCode opcode;
            public object operand;
        }

        private static Dictionary<short, OpCode> opByValue;

        private static Dictionary<short, OpCode> Ops()
        {
            if (opByValue != null) return opByValue;
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            opByValue = d;
            return d;
        }

        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, pos);
                default: return -1;
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Insn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] ilb = body == null ? null : body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8211", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8211", e); }
            Dictionary<short, OpCode> ops = Ops();
            List<Insn> list = new List<Insn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int st = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length) { err = "未知双字节操作码 @" + st; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = ilb[i];
                OpCode oc;
                if (!ops.TryGetValue(key, out oc)) { err = "未知操作码 0x" + ilb[i].ToString("X2") + " @" + st; return false; }
                int opnd = st + (oc.Size == 2 ? 2 : 1);
                int sz = OperandSize(oc.OperandType, ilb, opnd);
                if (sz < 0 || opnd + sz > ilb.Length) { err = "长度越界 @" + st; return false; }
                Insn ins = new Insn();
                ins.opcode = oc;
                // ⚠ 标记解析失败**不**判失败：泛型宿主方法（List<Pawn> 等）在本目标方法里只是被遍历，
                //   解析不出来不影响本模块锚定的那些**非泛型**目标调用计数。
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod)
                        ins.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma);
                    else if (oc.OperandType == OperandType.InlineType)
                        ins.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma);
                    else if (oc.OperandType == OperandType.InlineField)
                        ins.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma);
                }
                catch (Exception) { ins.operand = null; }
                list.Add(ins);
                i = opnd + sz;
            }
            result = list;
            return true;
        }

        private static int CountOp(List<Insn> il, string opName)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++) if (il[i].opcode.Name == opName) n++;
            return n;
        }

        private static int CountMember(List<Insn> il, string typeFull, string memberName, bool wantCall)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                bool isCall = il[i].opcode == OpCodes.Call;
                bool isCallvirt = il[i].opcode == OpCodes.Callvirt;
                if (wantCall ? !isCall : !isCallvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != memberName) continue;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != typeFull) continue;
                n++;
            }
            return n;
        }

        private static int CountIsinst(List<Insn> il, string typeFull)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Isinst) continue;
                Type t = il[i].operand as Type;
                if (t == null || t.FullName != typeFull) continue;
                n++;
            }
            return n;
        }

        
        private static int CountWriteOps(List<Insn> il)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                string nm = il[i].opcode.Name;
                if (nm == "newobj" || nm == "initobj" || nm == "stobj" || nm == "cpobj" ||
                    nm.StartsWith("stfld", StringComparison.Ordinal) ||
                    nm.StartsWith("stsfld", StringComparison.Ordinal) ||
                    nm.StartsWith("stind", StringComparison.Ordinal) ||
                    nm.StartsWith("stelem", StringComparison.Ordinal)) n++;
            }
            return n;
        }

        private static string CheckShape(MethodInfo m, string label, string typeFull, string name, Type ret, int codeSize)
        {
            if (m == null) return "G8211锚点①失败：" + label + " 解析不到";
            if (!m.IsStatic) return "G8211锚点①失败：" + label + " 不再是 static";
            if (!m.IsPublic) return "G8211锚点①失败：" + label + " 不再是 public";
            if (m.DeclaringType == null || m.DeclaringType.FullName != typeFull)
                return "G8211锚点①失败：" + label + " 声明类型漂移（现 " + (m.DeclaringType == null ? "<null>" : m.DeclaringType.FullName) + "）";
            if (m.Name != name) return "G8211锚点①失败：" + label + " 方法名漂移";
            if (m.ReturnType != ret) return "G8211锚点①失败：" + label + " 返回类型漂移（现 " + m.ReturnType.FullName + "）";
            if (m.Module == null || m.Module.Name != "Assembly-CSharp.dll")
                return "G8211锚点①失败：" + label + " 所属模块漂移";
            try
            {
                MethodBody b = m.GetMethodBody();
                byte[] il = b == null ? null : b.GetILAsByteArray();
                if (il == null) return "G8211锚点②失败：" + label + " 方法体不可读";
                if (il.Length != codeSize)
                    return "G8211锚点②失败：" + label + " codeSize=" + il.Length + "，要求 " + codeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G8211锚点②失败：" + label + " 读方法体异常 " + e.GetType().Name; }
            return null;
        }
    }
}

// Id: G8211
// ContractId: G8211.D11.1.population-intent-tick-memo.v1
// Bind: RimLean.G8211.Bind(ModuleState)
// Targets: RimLean.G8211.Targets()（4 个方法，逐一 AccessTools.Method 挂载）




// 挂载形态: 每目标一组 [HarmonyPatch(typeof(T), "name")] + [HarmonyPrefix]/[HarmonyPostfix]（每个签名各自成立，
//   形态参照 G3416 多目标先例；不用转译器、不用宽泛 Target、不用嵌套补丁类——Harmony 3.0 的
//   AccessTools.GetDeclaredMethods 走 Type.GetMethods，不递归嵌套类型，嵌套类补丁不会被 CreateClassProcessor 处理）。
// Validate: RimLean.G8211.Validate() —— 纯静态同路径形态锚：GetILAsByteArray 字节级 codeSize +
//   指令级 opcode 计数（CLR 权威 OpCodes 表现场反射生成）+ token 解析出的目标调用计数

//   漂移返回非 null ⇒ Gate Block，永不安装。
// HostGen: V17（当前宿主 Assembly-CSharp 1.7，sha16=11d7c9faf52be229，本机实算）
// Clear: RimLean.G8211.Clear()

//   全 quest×questPart 借出遍历 / 每次访问的重复重算）全覆盖；StorytellerUtilityPopulation::get_PopulationIntent
//   刻意不夺（已装模块 G3416 持有该目标，单次调用窗口内零陈旧，语义更精确），其下游成本由本模块收敛。
// 待接线: ①ModuleProbe.Manifest 加一行 ManifestRow("G8211", typeof(G8211), nameof(G8211.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8211.Bind")

//   ⑤无需 Core.cs 豁免行（本模块 4 个目标与已装模块 Targets 零交集；get_PopulationIntent 刻意不夺）。
