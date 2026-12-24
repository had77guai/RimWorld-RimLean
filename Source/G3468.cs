using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3468 · JoinAutoJoinableCaravan 常驻子树的三条目标路径
    //       （FindCaravanToJoinFor + AnyColonistTryingToExitMap + AnyUndownedColonistSpawnedNearby）
    //
    //   模块编号段 G3468..G3479（本模块占 G3468）
    //
    //   ★ 扩容：G3468 由「只改写 FindCaravanToJoinFor 一个方法」
    //     扩到 **3 个目标**，把 D2.1-QC2-031 涉及的另外两条全殖民者扫描路径一并消掉
    //     ⇒ 本模块的覆盖范围由「部分路径」扩到「全部三条路径」。
    //     ⚠ 扩容后本模块由 Core 的 CreateClassProcessor 路径改为 **Install(Harmony) 路径**
    //       （沿用 G1432 / G1507 / G1907 的既有形状）：3 个目标的补丁方法名各不相同，
    //       靠方法名推断补丁种类不可靠；显式逐目标挂载（目标逐字取自 Targets()）最稳。
    //
    
    //   ① RimWorld.Planet.CaravanExitMapUtility::FindCaravanToJoinFor(Verse.Pawn)
    //   ② RimWorld.ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied(Verse.Pawn)
    //   ③ RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied(Verse.Pawn)
    //
    
    //    逐条方法签名核对均命中）──
    //   ① 目标方法 RimWorld.Planet.CaravanExitMapUtility::FindCaravanToJoinFor(Verse.Pawn)
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //          ⇒ 再过 MechWorkMode==Escort 的 GetOverseer 判定 / HostFaction 判定 ⇒ return caravan
    
    //
    //     实测锚点计数（已在真实宿主程序集上算过，见本模块 Validate() 的 5 条断言）：
    //     call ReachabilityUtility::CanReachMapEdge = 1     ← 本模块要省掉的那次查询
    //     call WorldObjectsHolder::get_Caravans        = 1     ← 本模块要读的商队表
    //     call WorldGrid::GetTileNeighbors            = 1     ← 本模块要复刻的邻接瓦片集合
    //     call Find::get_WorldObjects                 = 1
    //     field CaravanExitMapUtility::tmpNeighbors   = 3     ← 引擎的**共享静态**暂存表
    
    //
    //   ② 目标方法 RimWorld.ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied(Verse.Pawn)
    
    
    
    
    
    
    
    
    
    //     ⇒ **判定只依赖「图」**：pawn 只用来取 MapHeld，判定式里没有第二个 pawn 维度。
    //
    //   ③ 目标方法 RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied(Verse.Pawn)
    
    
    
    
    
    
    //     ⇒ 闭包谓词 <>c::<Satisfied>b__0_0 体长 **10 字节**：
    
    //     ⇒ **判定同样只依赖「图」**（pawn 只用来取 Spawned / Map）。
    //
    //   ★★ get_FreeColonistsSpawned 不是取值而是**每次重建**（1.7 实读）：
    
    //       → Faction::get_OfPlayer → MapPawns::FreeHumanlikesSpawnedOfFaction(Faction)
    
    //     → SpawnedPawnsInFaction(faction) → 逐个过滤 !IsSubhuman && HostFaction==null
    //     && RaceProps.Humanlike → 填回共享列表
    //     ⇒ 一次 Satisfied 调用的成本 = O(该图玩家派系已生成 pawn 数) + O(自由人类数)，
    //       且**同图 N 个 pawn 每轮各来一遍** ⇒ 即 O(pawn²/30tick) 的两两互查。
    //
    // ⚠⚠ tmpNeighbors 是**共享静态**：`CaravanExitMapUtility::AvailableExitTilesAt` 与
    //    `FindRandomStartingTileBasedOnExitDir`（两个重载）也在用它 ⇒ 本模块**绝不碰它**，
    //    改用自己的一份 List<PlanetTile>（见 neighborScratch）。
    //    语义等价性：原体算的邻接集合 = GetTileNeighbors(map.Tile) ∪ {map.Tile}；
    //    本模块用**同一个** Find.WorldGrid.GetTileNeighbors + 同一个 Add(tile) 复刻，
    
    //    ⇒ 每次都是干净的一份。
    //
    // ── 机制一（① FindCaravanToJoinFor）：只做「粗筛」，不做任何判定 ─────────
    //   前缀只问一个问题：**世界上的商队里，有没有一个落在 pawn 所在瓦片的邻接瓦片上？**
    //     · 没有 ⇒ 原版的循环体一次都不会把 `return caravan` 走通 ⇒ 原版**必然返回 null**；
    //            于是本模块写 __result = null 并跳过原体 —— **连 CanReachMapEdge 的 BFS 一起免掉**。
    //     · 有   ⇒ **原样放行**（return true），由原版自己做全部权威判定
    //            （autoJoinable / MechWorkMode==Escort 的 GetOverseer / HostFaction 三个条件）。
    //
    // ── 数值等价性（① 逐句）──
    
    
    //   本模块的粗筛集合与 tmpNeighbors **逐元素相同** ⇒
    
    //   ⛔ 本模块的粗筛**比原版宽松**（只看瓦片邻接，不看 autoJoinable / MechWorkMode / Faction）：
    //      宽松方向只会让本模块**多**判出候选从而放行原版，**绝不会**漏判 ⇒ 永不误返 null。
    //   ⇒ 两个分支的返回值与原版**逐位相同**。
    //
    // ── 机制二（②③ 两条 Satisfied）：按图记忆（per-map memo）──────────────────
    //   ②③ 的判定式都只吃「图」⇒ 同图 N 个 pawn 每轮各扫一遍是**纯重复**。
    //   本模块把「每次调用都扫一遍」换成「每 (图, 30 tick) 扫一遍」：
    //     · 记忆键 = (Map 实例, TicksGame)；窗口 = **30 tick**。
    //     · 命中 ⇒ 直接写 __result 并跳过原体 ⇒ 那一次 O(P) 列表重建 + O(F) 扫描整体不发生。
    //     · 未命中 ⇒ **当场重算**（逐字同源：同一 FreeColonistsSpawned、同一 CurJob/Downed），
    //       并把结果写回记忆。
    //
    // ── 记忆窗口的依据 = 引擎自己的求值节奏（1.7 IL 实读确认）────────────
    //   · 常量树求值入口 = Verse.AI.Pawn_JobTracker::DetermineNextConstantThinkTreeJob()
    //     → ThinkNode::TryIssueJobPackage
    //       （Verse.AI.ThinkNode_Conditional::TryIssueJobPackage 体内：
    
    //     程序集内**全量 IL 扫描**该方法 token，命中调用方恰 2 处：
    //       ① Verse.AI.Pawn_JobTracker::JobTrackerTickInterval(int32)
    //          —— 由 Verse.Pawn::TickInterval(int32) 调用 ⇒ **每 30 tick 一次**
    //       ② Verse.AI.Pawn_JobTracker::DetermineNextJob —— 换工作时随叫随到
    //   ⇒ 引擎侧对这条子树的判定本来就是「每 30 tick 复评一次 + 换工作时复评」。
    //   ⇒ 记忆窗口取 **30 tick**，与引擎自己的复评周期同值：
    //     不会出现「引擎已重新求值、记忆还压着旧值」的额外滞后阶数。
    //
    // ── 数值等价性（②③ 逐句）──
    //   ② 原体：map = pawn.MapHeld；map==null ⇒ false；
    //            否则遍历 map.mapPawns.FreeColonistsSpawned，
    //            任一 p.CurJob != null && p.CurJob.exitMapOnArrival ⇒ true，否则 false。
    //     本模块：**逐字同源**（同一 FreeColonistsSpawned、同一 CurJob、同一 exitMapOnArrival 字段），
    //            只把「每次调用都扫一遍」换成「每 (图,30tick) 扫一遍」。
    //   ③ 原体：!pawn.Spawned ⇒ false；
    //            否则 map.mapPawns.FreeColonistsSpawned.Any(p => !p.Downed)。
    //     本模块：**逐字同源**（同一 FreeColonistsSpawned、同一 Pawn.Downed），
    //            把 GenCollection::Any + 委托换成等价的直接循环。
    //   ⇒ 记忆窗口内，两条路径的返回值与原版**逐位相同**；窗口外最多滞后 29 tick。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · ② 的消费方：JoinAutoJoinableCaravan 子树里 ThinkNode_ConditionalAnyColonistTryingToExitMap
    //     （满足 ⇒ 同级 JobGiver_WanderMapEdge：走向图边缘待命）。
    //     记忆滞后 ⇒「有人开始撤离」最多晚 29 tick 被看到；「有人撤完了」最多多 29 tick 还在待命。
    //   · ③ 的消费方：Humanlike.xml:210（<invert>true</invert>）的「图上没有活着的殖民者 ⇒ 囚犯逃跑」。
    //     记忆滞后 ⇒ 囚犯最多晚 29 tick 逃跑。
    //   · **29 tick ≈ 0.48 秒（60 tps）**，且与引擎自己 30 tick 的复评周期同阶；
    //     引擎对单个 pawn 本来也要 30 tick 才复评一次 ⇒ 本模块**不引入新的滞后阶数**。
    //   · ②③ 两条原体**只读不写**（无字段写、无 RNG、无事件、无缓存）⇒ 跳过原体不丢任何副作用。
    //   · ①②③ 三条都不写任何宿主字段、不动 RNG 流（① 原体 Verse.Rand 调用数 = 0）。
    //
    // ── 生效性 ── 本机制**不含时间窗口 / 节奏门 / 计数门**：
    //   记忆键的 30 tick 是**复算周期**（到点即重算），不是「窗口内不生效」——
    //   每 30 tick 至少重算一次 ⇒ 不存在「一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 对三个目标各自断言 1.7 方法体形状与成本本体锚点计数，≠1 即 Block 自己。
    //   · pawn / map / mapPawns / FreeColonistsSpawned 任一为 null 或不可读 ⇒ 一律原样放行。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是默认值。
    //   · TicksGame 读不到（无 TickManager）⇒ 不记忆，当场现算。
    //   · 记忆条目跨读档失效：TicksGame 回退（entry.Tick > now）⇒ 该条目直接作废。
    //   · 本模块前缀**写 __result 并跳过原体** ⇒ 是主动改写型 ⇒ Gate.Passive() 判 False（按设计如此）；
    //     本模块无 postfix ⇒ ObservationPostfix() 不适用。
    // =====================================================================
    [LeanModule("G3468", "JoinAutoJoinableCaravan 常驻子树三条目标路径：FindCaravanToJoinFor 邻接粗筛 + 两条全殖民者扫描按图记忆", 2, HostGen.V17)]
    public static class G3468
    {
        public static ModuleState State;
        public const string ContractId = "G3468.D2.1.caravan-exit-join-neighbor-prescan.v2";

        public const string ContractDescription =
            "本模块消除性能问题 D2.1-QC2-031 涉及的 3 条成本\n"
            + "  ① RimWorld.Planet.CaravanExitMapUtility::FindCaravanToJoinFor(Verse.Pawn)\n"
            + "  ② RimWorld.ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied(Verse.Pawn)\n"
            + "  ③ RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied(Verse.Pawn)\n"
            + "什么（1.7 版本 IL 实读，宿主 RimWorld 1.7）\n"
            + "  ① FindCaravanToJoinFor static codeSize=238 / insns=92\n"
            + "     faction 门 → Spawned 门 → **ReachabilityUtility::CanReachMapEdge(pawn)（区域可达性查询）**\n"
            + "     → IsPocketMap 门 → GetTileNeighbors(map.Tile)∪{map.Tile} → 遍历 Find.WorldObjects.Caravans\n"
            + "     比对瓦片邻接 && autoJoinable → 再过 MechWorkMode==Escort 的 GetOverseer 与 HostFaction 判定\n"
            + "     ⇒ 返回 caravan；三个 ret 之外只有 IL 一条「返回 null」。\n"
            + "  ② AnyColonistTryingToExitMap::Satisfied codeSize=88 / insns=37\n"
            + "     map = pawn.MapHeld（null ⇒ false）→ map.mapPawns.get_FreeColonistsSpawned →\n"
            + "     逐个 get_CurJob → ldfld Job::exitMapOnArrival ⇒ 命中即 true。**判定只依赖图**。\n"
            + "  ③ AnyUndownedColonistSpawnedNearby::Satisfied codeSize=63 / insns=20\n"
            + "     !pawn.Spawned ⇒ false；否则 map.mapPawns.get_FreeColonistsSpawned\n"
            + "     .Any(闭包 <>c::<Satisfied>b__0_0)，闭包体长 10 字节 = **!Pawn::get_Downed**。\n"
            + "     **判定同样只依赖图**。\n"
            + "  ★★ get_FreeColonistsSpawned 每次调用都**重建共享列表**（FreeHumanlikesSpawnedOfFaction\n"
            + "     codeSize=113 / insns=47，含 List.Clear + SpawnedPawnsInFaction + 三重过滤）\n"
            + "     ⇒ 一次 Satisfied = O(该图玩家派系已生成 pawn 数) + O(自由人类数)。\n"
            + "为什么：原话「每只参与 pawn 每 30 tick 各扫一遍全体殖民者，聚合成 O(pawn²/30tick)\n"
            + "  的两两互查，无任何结果缓存或事件驱动失效」——②③ 的判定式**只吃图**，同图 N 个 pawn\n"
            + "  每轮各扫一遍是纯重复；① 的可达性查询发生在「有没有商队」的判定之前。\n"
            + "怎么\n"
            + "  ① 前缀只做**粗筛**：用同一个 Find.WorldGrid.GetTileNeighbors 复刻邻接瓦片集合，\n"
            + "     扫一遍 Find.WorldObjects.Caravans，看有没有商队落在邻接瓦片上。\n"
            + "     没有 ⇒ 原版循环体不可能 return caravan ⇒ 原版必返 null ⇒ 写 __result=null 并跳过原体\n"
            + "     （CanReachMapEdge 的 BFS 一起免掉）；有 ⇒ **原样放行**，由原版做全部权威判定。\n"
            + "  ②③ **按图记忆**：键 = (Map 实例, TicksGame)，窗口 = **30 tick**。\n"
            + "     命中 ⇒ 直接写 __result 并跳过原体（那次 O(P) 重建 + O(F) 扫描整体不发生）；\n"
            + "     未命中 ⇒ **当场重算**（逐字同源：同一 FreeColonistsSpawned、同一 CurJob/Downed）。\n"
            + "等价性\n"
            + "  ① 原版的 3 个 return caravan 全部以「caravan.Tile ∈ tmpNeighbors」为前提；本模块的邻接集合\n"
            + "     与 tmpNeighbors 逐元素相同 ⇒ 粗筛判无 ⇒ 原版必返 null。粗筛比原版**宽松**\n"
            + "     ⇒ 只会多判候选、只会放行原版，**永不误返 null**。\n"
            + "  ②③ 判定式与原体**逐字同源**（同一张 FreeColonistsSpawned、同一 CurJob、同一 Downed），\n"
            + "     只是把「每次调用都扫一遍」换成「每 (图,30tick) 扫一遍」⇒ 窗口内返回值逐位相同。\n"
            + "记忆窗口的依据（1.7 IL 实读）：常量树求值入口\n"
            + "  Pawn_JobTracker::DetermineNextConstantThinkTreeJob 的调用方全量扫描恰 2 处\n"
            + "  ① Pawn_JobTracker::JobTrackerTickInterval(int)（由 Pawn::TickInterval 调用）⇒ **每 30 tick 一次**；\n"
            + "  ② Pawn_JobTracker::DetermineNextJob（换工作时随叫随到）。\n"
            + "  ⇒ 引擎自己也是 30 tick 复评一次 ⇒ 记忆窗口取同值，不引入新的滞后阶数。\n"
            + "安全阀：pawn / map / mapPawns / FreeColonistsSpawned 任一为 null ⇒ 一律原样放行。\n"
            + "  catch 一律 return true（写 false 会跳过原体且 __result 仍是默认值）。\n"
            + "  TicksGame 读不到 ⇒ 不记忆、当场现算；TicksGame 回退（读档）⇒ 记忆条目直接作废。\n"
            + "  本模块零状态字段写入宿主、不动 RNG 流（① 原体 Verse.Rand 调用数 = 0）。\n"
            + "⚠ 边界（必须让玩家知道）\n"
            + "  ① 真的有一辆商队落在邻接瓦片上时，原版整段照跑（含 CanReachMapEdge）——\n"
            + "     那时可达性判定是决策必需，省掉就改了行为。本模块消除的是「白付」的那一段。\n"
            + "  ②③ 记忆窗口内与原版逐位相同；窗口外最多滞后 **29 tick（≈0.48 秒）**\n"
            + "     「有人开始撤离」最多晚 29 tick 被看到、「有人撤完了」最多多 29 tick 还在图边缘待命、\n"
            + "     囚犯最多晚 29 tick 逃跑。量级与引擎自己 30 tick 的复评周期同阶。\n"
            + "生效性：本模块不含时间窗口/节奏门/计数门 —— 30 tick 是复算周期，每 30 tick 至少重算一次。\n"
            + "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块覆盖 **D2.1#00039**（性能问题 D2.1-QC2-031）\n"
            + "  （扩容：G3468 由「只改写 FindCaravanToJoinFor 一个方法」扩到 3 个目标，\n"
            + "    把该问题涉及的 AnyColonistTryingToExitMap::Satisfied 全表扫描与\n"
            + "    AnyUndownedColonistSpawnedNearby 的闭包 LINQ Any 两条路径一并消掉。\n"
            + "    当时的覆盖范围审计判定的缺口即此两条，现已补齐。）\n"
            + "  ① CaravanExitMapUtility::FindCaravanToJoinFor —— ✅ 消除：当世界上没有任何商队落在\n"
            + "     pawn 所在瓦片的邻接瓦片上时，原版那一整套（CanReachMapEdge 区域 BFS + 世界网格邻接\n"
            + "     计算 + 商队表遍历 + autoJoinable/MechWorkMode/Faction 三道判定）整体不再发生，\n"
            + "     直接给出与原版逐位相同的 null。\n"
            + "     ⚠ 边界：邻接瓦片上确有商队时原版照跑（可达性判定是决策必需）。\n"
            + "  ② ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied —— ✅ 消除：\n"
            + "     原版每次调用都重建 FreeColonistsSpawned 共享列表并全表扫 CurJob.exitMapOnArrival；\n"
            + "     本模块改为按图记忆（键 = Map 实例 + TicksGame，窗口 30 tick = 引擎自身复评周期），\n"
            + "     窗口内返回值与原版逐位相同，命中时那次 O(P) 重建 + O(F) 扫描整体不再发生。\n"
            + "  ③ ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied —— ✅ 消除：\n"
            + "     原版每次调用都重建共享列表并用闭包 LINQ Any 扫 !Downed；本模块改为按图记忆，\n"
            + "     同上，窗口内返回值与原版逐位相同。\n"
            + "  ⚠ ②③ 的行为差异面：记忆窗口外最多滞后 29 tick（≈0.48 秒），量级与引擎 30 tick 复评周期同阶。\n"
            + "  ⛔ 本模块**不**覆盖 D2.1#00031（问题 QC2-024）等其它条目涉及的成本。";

        // ── 1.7 实测指纹（在真实宿主上实读核对）────
        private const int TargetCodeSize = 238;
        private const int TargetInsns = 92;
        private const int CanReachMapEdgeCalls = 1;
        private const int GetCaravansCalls = 1;
        private const int GetTileNeighborsCalls = 1;
        private const int TmpNeighborsFieldReads = 3;

        
        private const int ExitMapCodeSize = 88;
        private const int ExitMapInsns = 37;
        private const int ExitMapMapHeldCalls = 1;
        private const int ExitMapFreeColonistsCalls = 1;
        private const int ExitMapCurJobCalls = 1;
        private const int ExitMapFlagFieldReads = 1;

        
        private const int UndownedCodeSize = 63;
        private const int UndownedInsns = 20;
        private const int UndownedSpawnedCalls = 1;
        private const int UndownedMapCalls = 1;
        private const int UndownedFreeColonistsCalls = 1;
        private const int UndownedAnyCalls = 1;
        private const int UndownedClosureCodeSize = 10;
        private const int UndownedClosureDownedCalls = 1;

        /// <summary>
        /// 记忆窗口（tick）＝**引擎自己复评这条常驻子树的周期**：
        /// Pawn_JobTracker::JobTrackerTickInterval(int)（由 Pawn::TickInterval 调用）
        /// → DetermineNextConstantThinkTreeJob ⇒ 每 30 tick 一次。
        /// 取同值 ⇒ 记忆的复评节奏与引擎一致，不引入新的滞后阶数。
        /// </summary>
        private const int MemoWindowTicks = 30;

        private const string SyntheticMember = "FindCaravanToJoinFor_G3468_SYNTHETIC_zzz";

        private static long served, hits, misses, faults, blockedPath;
        private static long memoHit, memoMiss;

        /// <summary>本模块自用的邻接瓦片暂存表（⛔ 绝不碰引擎的 CaravanExitMapUtility.tmpNeighbors）。</summary>
        private static readonly List<RimWorld.Planet.PlanetTile> neighborScratch = new List<RimWorld.Planet.PlanetTile>(8);

        /// <summary>按图记忆条目（静态成员**一律不给初值** ⇒ 不新增 .cctor 面）。</summary>
        private sealed class MapMemo
        {
            public Map Map;
            public int Tick;
            public bool Value;
        }

        private static List<MapMemo> memoExit;
        private static List<MapMemo> memoUndowned;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（355）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 354;

        // ── Targets ────────────────────────────────────────────────────────────
        //   ① CaravanExitMapUtility::FindCaravanToJoinFor（既有）
        //   ② ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied
        //   ③ ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied
        public static MethodBase[] Targets()
        {
            List<MethodBase> list = new List<MethodBase>(3);

            MethodInfo t = AccessTools.Method(typeof(RimWorld.Planet.CaravanExitMapUtility),
                                             "FindCaravanToJoinFor", new Type[] { typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.Planet.CaravanExitMapUtility)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(RimWorld.Planet.Caravan)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn)) return new MethodBase[0];
            list.Add(t);

            // ②③ 只认「该类型自己声明的」Satisfied 覆写 —— 落到基类虚方法上会挂到所有子类
            MethodInfo e = DeclaredSatisfied(typeof(RimWorld.ThinkNode_ConditionalAnyColonistTryingToExitMap));
            if (e == null) return new MethodBase[0];
            list.Add(e);

            MethodInfo u = DeclaredSatisfied(typeof(RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby));
            if (u == null) return new MethodBase[0];
            list.Add(u);

            return list.ToArray();
        }

        /// <summary>取「该类型自己声明的」Satisfied(Pawn) 覆写；不是本类声明的一律 null（fail-closed）。</summary>
        private static MethodInfo DeclaredSatisfied(Type t)
        {
            if (t == null) return null;
            MethodInfo m = t.GetMethod("Satisfied", BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static,
                                       null, new Type[] { typeof(Pawn) }, null);
            if (m == null || m.DeclaringType != t) return null;
            
            //   1.7 IL 实读：ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied 体内
            
            
            if (m.IsStatic || m.IsGenericMethod || m.IsGenericMethodDefinition) return null;
            if (m.ReturnType != typeof(bool)) return null;
            return m;
        }

        /// <summary>闭包谓词 &lt;&gt;c::&lt;Satisfied&gt;b__0_0 —— ③ 的判定语义由它钉住。</summary>
        private static MethodInfo ClosurePredicate()
        {
            Type nested = typeof(RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby)
                .GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
            if (nested == null) return null;
            MethodInfo m = nested.GetMethod("<Satisfied>b__0_0", BindingFlags.Public | BindingFlags.NonPublic |
                                                             BindingFlags.Instance | BindingFlags.Static);
            if (m == null) return null;
            
            
            //   ⇒ 委托 = (target = 单例实例, method = 实例方法指针)。
            
            
            //   （已在验证中抓出并修正）。
            if (m.IsStatic || m.IsGenericMethod || m.IsGenericMethodDefinition) return null;
            if (m.ReturnType != typeof(bool)) return null;
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn)) return null;
            return m;
        }

        // ── ① Prefix：粗筛 ⇒ 命中即写 __result + return false；其余一律 return true ──
        //   ⚠ 方法级 [HarmonyPatch] 已移除：本模块走 **Install(Harmony)** 路径
        //     （3 个目标的补丁方法名各不相同；沿用 G1432 / G1507 / G1907 的既有形状）。
        //     目标逐字取自 Targets()（唯一真源）⇒ 目标集合与 Validate() 的断言同源。
        private static bool PrefixFindCaravanToJoinFor(Pawn pawn, ref RimWorld.Planet.Caravan __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                if (!pawn.Spawned) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }        // 原版此处直接返 null ⇒ 交回原版
                Map map = pawn.Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }          // 不确定 ⇒ 原样放行
                if (map.IsPocketMap) { __result = null; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }   // 口袋图原版早退：不在世界网格取邻域
                RimWorld.Planet.WorldObjectsHolder woh = Find.WorldObjects;
                if (woh == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }          // 世界未起 ⇒ 原样放行
                List<RimWorld.Planet.Caravan> caravans = woh.Caravans;
                if (caravans == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                if (caravans.Count == 0)
                {
                    // 世界上一辆商队都没有 ⇒ 原版循环体一次都不执行 ⇒ 原版必返 null
                    __result = null;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                RimWorld.Planet.WorldGrid grid = Find.WorldGrid;
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                RimWorld.Planet.PlanetTile tile = map.Tile;
                neighborScratch.Clear();
                grid.GetTileNeighbors(tile, neighborScratch);   // 实测 PackedListOfLists.GetList 首指令即 Clear()
                neighborScratch.Add(tile);                       // 与原体 tmpNeighbors 的构造逐字一致
                for (int i = 0; i < caravans.Count; i++)
                {
                    RimWorld.Planet.Caravan c = caravans[i];
                    if (c == null) continue;
                    if (neighborScratch.Contains(c.Tile))
                    { if (meter) ModuleProbe.Miss(Slot); return true; }                              // 有粗筛候选 ⇒ 交回原版做权威判定
                }
                // 没有任何商队落在邻接瓦片上 ⇒ 原版不可能 return caravan ⇒ 原版必返 null
                __result = null;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3468.FindCaravanToJoinFor/" + Gate.Desc(e));
                return true;                                       // ⛔ 原样放行，绝不吐错值
            }
        }

        // ── ② Prefix：ThinkNode_ConditionalAnyColonistTryingToExitMap::Satisfied ──
        //   原版：map=pawn.MapHeld（null⇒false）→ FreeColonistsSpawned 全表扫 CurJob.exitMapOnArrival。
        //   本模块：按图记忆（键 = Map 实例 + TicksGame，窗口 30 tick = 引擎自身复评周期）；
        //           窗口内直接写 __result 并跳过原体 ⇒ 那次 O(P) 列表重建 + O(F) 扫描整体不发生。
        private static bool PrefixAnyColonistTryingToExitMap(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                Map map = pawn.MapHeld;
                if (map == null)
                {
                    __result = false;                            
                    if (meter) ModuleProbe.Hit(Slot);
                    misses++;
                    return false;
                }
                int tick = CurrentTick();
                bool cached;
                if (tick >= 0 && MemoLookup(memoExit, map, tick, out cached))
                {
                    __result = cached;
                    memoHit++;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                MapPawns mp = map.mapPawns;
                if (mp == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }         // 不确定 ⇒ 原样放行
                List<Pawn> list = mp.FreeColonistsSpawned;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    Verse.AI.Job job = list[i].CurJob;
                    if (job != null && job.exitMapOnArrival) { found = true; break; }
                }
                if (tick >= 0)
                {
                    if (memoExit == null) memoExit = new List<MapMemo>(4);
                    MemoStore(memoExit, map, tick, found);
                }
                memoMiss++;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __result = found;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3468.AnyColonistTryingToExitMap/" + Gate.Desc(e));
                return true;                                       // ⛔ 原样放行，绝不吐错值
            }
        }

        // ── ③ Prefix：ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby::Satisfied ──
        //   原版：!pawn.Spawned⇒false；否则 FreeColonistsSpawned.Any(闭包 = !Pawn.Downed)。
        //   本模块：按图记忆（同 ②）；闭包语义由 Validate() 的闭包锚点钉住。
        private static bool PrefixAnyUndownedColonistSpawnedNearby(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                if (!pawn.Spawned)
                {
                    __result = false;                            
                    if (meter) ModuleProbe.Hit(Slot);
                    misses++;
                    return false;
                }
                Map map = pawn.Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }         // 不确定 ⇒ 原样放行
                int tick = CurrentTick();
                bool cached;
                if (tick >= 0 && MemoLookup(memoUndowned, map, tick, out cached))
                {
                    __result = cached;
                    memoHit++;
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                MapPawns mp = map.mapPawns;
                if (mp == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                List<Pawn> list = mp.FreeColonistsSpawned;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                    if (!list[i].Downed) { found = true; break; }
                if (tick >= 0)
                {
                    if (memoUndowned == null) memoUndowned = new List<MapMemo>(4);
                    MemoStore(memoUndowned, map, tick, found);
                }
                memoMiss++;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __result = found;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3468.AnyUndownedColonistSpawnedNearby/" + Gate.Desc(e));
                return true;                                       // ⛔ 原样放行，绝不吐错值
            }
        }

        // ── 按图记忆的三个小工具 ───────────────────────────────────────────
        private static int CurrentTick()
        {
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) return -1;
                return tm.TicksGame;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G3468", e);
                // 独立复核指出（代码与契约不一致）：
                
                
                // => 原「tm == null」分支永不可达 => 异常冒泡到调用方 catch => Gate.Block
                // => 本模块被永久禁用。此处本地兜住异常并返回 -1，
                // 兑现契约「TicksGame 读不到（无 TickManager）=> 不记忆、当场现算」。
                return -1;
            }
        }

        private static bool MemoLookup(List<MapMemo> list, Map map, int tick, out bool value)
        {
            value = false;
            if (list == null || map == null || tick < 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                MapMemo m = list[i];
                if (m == null || !ReferenceEquals(m.Map, map)) continue;
                if (m.Tick > tick) return false;                   // TicksGame 回退（读档）⇒ 该条目作废
                if (tick - m.Tick >= MemoWindowTicks) return false;
                value = m.Value;
                return true;
            }
            return false;
        }

        private static void MemoStore(List<MapMemo> list, Map map, int tick, bool value)
        {
            if (list == null || map == null || tick < 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                MapMemo m = list[i];
                if (m == null || !ReferenceEquals(m.Map, map)) continue;
                m.Tick = tick;
                m.Value = value;
                return;
            }
            // 过期条目清理（图被销毁后残留的条目不无限堆积）
            for (int i = list.Count - 1; i >= 0; i--)
            {
                MapMemo m = list[i];
                if (m == null || m.Tick > tick || tick - m.Tick >= MemoWindowTicks * 8) list.RemoveAt(i);
            }
            if (list.Count >= 16) list.RemoveAt(0);
            list.Add(new MapMemo { Map = map, Tick = tick, Value = value });
        }

        // ── 挂载：显式逐目标挂载（沿用 G1432 / G1507 / G1907 形态）────────────────
        //   目标**逐字取自 Targets()**（唯一真源）⇒ 目标集合与 Validate() 的断言同源、不增不减。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] ts = Targets();
            if (ts == null) return;
            for (int i = 0; i < ts.Length; i++)
            {
                MethodBase m = ts[i];
                if (m == null) continue;
                if (m.DeclaringType == typeof(RimWorld.Planet.CaravanExitMapUtility))
                    harmony.Patch(m, prefix: P(nameof(PrefixFindCaravanToJoinFor)));
                else if (m.DeclaringType == typeof(RimWorld.ThinkNode_ConditionalAnyColonistTryingToExitMap))
                    harmony.Patch(m, prefix: P(nameof(PrefixAnyColonistTryingToExitMap)));
                else if (m.DeclaringType == typeof(RimWorld.ThinkNode_ConditionalAnyUndownedColonistSpawnedNearby))
                    harmony.Patch(m, prefix: P(nameof(PrefixAnyUndownedColonistSpawnedNearby)));
            }
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G3468).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ── Validate：锚点断言（1.7 宿主程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G3468锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 3。";
            MethodInfo t = (MethodInfo)tg[0];
            MethodInfo e = (MethodInfo)tg[1];
            MethodInfo u = (MethodInfo)tg[2];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3468锚点失败：FindCaravanToJoinFor 形状已变（codeSize=" + S062IlScan.CodeSize(t) +
                       " insns=" + S062IlScan.CountInstructions(t) + "），要求 " + TargetCodeSize + "/" + TargetInsns +
                       "，必须 Block。";

            // ② 成本本体锚点：区域可达性查询恰好 1 处（省掉它就是本模块的全部收益）
            int nReach = S062IlScan.CountCall(t, "CanReachMapEdge", "ReachabilityUtility");
            if (nReach != CanReachMapEdgeCalls)
                return "G3468锚点失败：目标方法内 ReachabilityUtility::CanReachMapEdge 命中=" + nReach +
                       "，要求 " + CanReachMapEdgeCalls + "，必须 Block。";

            // ③ 商队表读取恰好 1 处（本模块读的就是它）
            int nCar = S062IlScan.CountCall(t, "get_Caravans", "WorldObjectsHolder");
            if (nCar != GetCaravansCalls)
                return "G3468锚点失败：目标方法内 WorldObjectsHolder::get_Caravans 命中=" + nCar +
                       "，要求 " + GetCaravansCalls + "，必须 Block。";

            // ④ 世界网格邻接计算恰好 1 处（本模块复刻的就是它）
            int nNb = S062IlScan.CountCall(t, "GetTileNeighbors", "WorldGrid");
            if (nNb != GetTileNeighborsCalls)
                return "G3468锚点失败：目标方法内 WorldGrid::GetTileNeighbors 命中=" + nNb +
                       "，要求 " + GetTileNeighborsCalls + "，必须 Block。";

            // ⑤ 引擎共享静态 tmpNeighbors 的字段读恰好 3 处
            //    （本模块刻意**不**用它；数变了说明形状变了 ⇒ 本模块的复刻前提失效）
            int nTmp = S062IlScan.CountField(t, "tmpNeighbors", "CaravanExitMapUtility");
            if (nTmp != TmpNeighborsFieldReads)
                return "G3468锚点失败：目标方法内 CaravanExitMapUtility::tmpNeighbors 引用=" + nTmp +
                       "，要求 " + TmpNeighborsFieldReads + "，必须 Block。";

            // ⑥ 全程序集同名方法只有 1 个（否则派生类覆写会让本补丁挂空）
            int sameName = 0;
            try
            {
                Type[] ts = typeof(RimWorld.Planet.CaravanExitMapUtility).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    Type tt = ts[i];
                    if (tt == null) continue;
                    MethodInfo[] ms = tt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name == "FindCaravanToJoinFor") sameName++;
                }
            }
            catch (Exception) { return "G3468锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (sameName != 1)
                return "G3468锚点失败：全程序集名为 FindCaravanToJoinFor 的方法=" + sameName +
                       " 个，要求 1（出现覆写则本补丁会挂在没人走的基类上），必须 Block。";

            // ⑦ ② AnyColonistTryingToExitMap::Satisfied 的形状与成本本体锚点
            if (S062IlScan.CodeSize(e) != ExitMapCodeSize || S062IlScan.CountInstructions(e) != ExitMapInsns)
                return "G3468锚点失败：AnyColonistTryingToExitMap::Satisfied 形状已变（codeSize=" +
                       S062IlScan.CodeSize(e) + " insns=" + S062IlScan.CountInstructions(e) +
                       "），要求 " + ExitMapCodeSize + "/" + ExitMapInsns + "，必须 Block。";
            int nMapHeld = S062IlScan.CountCall(e, "get_MapHeld", "Thing");
            if (nMapHeld != ExitMapMapHeldCalls)
                return "G3468锚点失败：AnyColonistTryingToExitMap::Satisfied 内 Verse.Thing::get_MapHeld 命中=" +
                       nMapHeld + "，要求 " + ExitMapMapHeldCalls + "，必须 Block。";
            int nFreeE = S062IlScan.CountCall(e, "get_FreeColonistsSpawned", "MapPawns");
            if (nFreeE != ExitMapFreeColonistsCalls)
                return "G3468锚点失败：AnyColonistTryingToExitMap::Satisfied 内 MapPawns::get_FreeColonistsSpawned 命中=" +
                       nFreeE + "，要求 " + ExitMapFreeColonistsCalls + "，必须 Block。";
            int nCurJob = S062IlScan.CountCall(e, "get_CurJob", "Pawn");
            if (nCurJob != ExitMapCurJobCalls)
                return "G3468锚点失败：AnyColonistTryingToExitMap::Satisfied 内 Verse.Pawn::get_CurJob 命中=" +
                       nCurJob + "，要求 " + ExitMapCurJobCalls + "，必须 Block。";
            int nFlag = S062IlScan.CountField(e, "exitMapOnArrival", "Job");
            if (nFlag != ExitMapFlagFieldReads)
                return "G3468锚点失败：AnyColonistTryingToExitMap::Satisfied 内 Job::exitMapOnArrival 引用=" +
                       nFlag + "，要求 " + ExitMapFlagFieldReads + "，必须 Block。";

            // ⑧ ③ AnyUndownedColonistSpawnedNearby::Satisfied 的形状与成本本体锚点
            if (S062IlScan.CodeSize(u) != UndownedCodeSize || S062IlScan.CountInstructions(u) != UndownedInsns)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby::Satisfied 形状已变（codeSize=" +
                       S062IlScan.CodeSize(u) + " insns=" + S062IlScan.CountInstructions(u) +
                       "），要求 " + UndownedCodeSize + "/" + UndownedInsns + "，必须 Block。";
            int nSpawned = S062IlScan.CountCall(u, "get_Spawned", "Thing");
            if (nSpawned != UndownedSpawnedCalls)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby::Satisfied 内 Verse.Thing::get_Spawned 命中=" +
                       nSpawned + "，要求 " + UndownedSpawnedCalls + "，必须 Block。";
            int nMap = S062IlScan.CountCall(u, "get_Map", "Thing");
            if (nMap != UndownedMapCalls)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby::Satisfied 内 Verse.Thing::get_Map 命中=" +
                       nMap + "，要求 " + UndownedMapCalls + "，必须 Block。";
            int nFreeU = S062IlScan.CountCall(u, "get_FreeColonistsSpawned", "MapPawns");
            if (nFreeU != UndownedFreeColonistsCalls)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby::Satisfied 内 MapPawns::get_FreeColonistsSpawned 命中=" +
                       nFreeU + "，要求 " + UndownedFreeColonistsCalls + "，必须 Block。";
            int nAny = S062IlScan.CountCall(u, "Any", "GenCollection");
            if (nAny != UndownedAnyCalls)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby::Satisfied 内 GenCollection::Any 命中=" +
                       nAny + "，要求 " + UndownedAnyCalls + "，必须 Block。";

            // ⑨ ③ 的闭包谓词钉定：<>c::<Satisfied>b__0_0 必须仍是 !Pawn::get_Downed
            //    （谓词一变，本模块的复刻就不再等价 ⇒ 必须 Block）
            MethodInfo closure = ClosurePredicate();
            if (closure == null)
                return "G3468锚点失败：AnyUndownedColonistSpawnedNearby 的闭包谓词 <>c::<Satisfied>b__0_0 缺失" +
                       "（命名漂移？），必须 Block。";
            if (S062IlScan.CodeSize(closure) != UndownedClosureCodeSize)
                return "G3468锚点失败：闭包谓词体长=" + S062IlScan.CodeSize(closure) +
                       "，要求 " + UndownedClosureCodeSize + "，必须 Block。";
            int nDowned = S062IlScan.CountCall(closure, "get_Downed", "Pawn");
            if (nDowned != UndownedClosureDownedCalls)
                return "G3468锚点失败：闭包谓词内 Verse.Pawn::get_Downed 命中=" + nDowned +
                       "，要求 " + UndownedClosureDownedCalls + "（谓词语义已变），必须 Block。";

            // ⑩ 合成成员负对照
            if (AccessTools.Method(typeof(RimWorld.Planet.CaravanExitMapUtility), SyntheticMember, new Type[0]) != null)
                return "G3468锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            memoHit = memoMiss = 0;
            neighborScratch.Clear();
            if (memoExit != null) memoExit.Clear();
            if (memoUndowned != null) memoUndowned.Clear();
        }

        public static string Diagnostics()
        {
            return "G3468 FindCaravanToJoinFor 邻接粗筛：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults +
                   "；按图记忆(窗口30tick)：命中=" + memoHit + "，重算=" + memoMiss;
        }

        public static string Report()
        {
            return "G3468 served=" + served + "hits=" + hits + "misses=" + misses + "faults=" + faults + "blockedPath=" + blockedPath + "memoHit=" + memoHit + "memoMiss=" + memoMiss + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
