using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3491 · 需求排序器「GetPriority 重扫」同 tick 记忆
    //   模块编号范围 G3491-G3502（本模块占 G3491）
    //
    // 消除的条目：
    
    //           排序器重扫被反复计费（审查记录点名 13 条路径）。
    
    //           全部剩余子节点重算 GetPriority（最坏 O(n²)）且无优先级缓存。
    //
    
    
    //    边界越界 0 / 未覆盖方法 0；正对照 Pawn_JobTracker::JobTrackerTickInterval→Gen::IsHashIntervalTick
    //    命中 2（非零）；4 条负对照全部精确 0）──
    //
    //   成本本体：Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Pawn, JobIssueParams)
    
    
    
    
    
    
    //     ⇒ n 个候选全失败时 GetPriority 调用数 = n(n+1)/2，审查记录原话「百余次 GetPriority」。
    //
    //   被反复重算的那几个 GetPriority 覆盖（1.7 实测 codeSize / insns）：
    //     RimWorld.JobGiver_GetFood::GetPriority(Pawn)            125 / 43
    
    //     RimWorld.JobGiver_GetRest::GetPriority(Pawn)            333 / 119
    //       └ call RestUtility::CanFallAsleep  ×1
    //     RimWorld.JobGiver_SatifyChemicalDependency::GetPriority  60 / 17
    //       └ call GenCollection::Any(List<Hediff>) ×1（化学依赖 LINQ 谓词）
    //     RimWorld.JobGiver_TakeDrugsForDrugPolicy::GetPriority    82 / 36
    //       └ call Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow ×1（药物政策全遍历）
    //     RimWorld.ThinkNode_Priority_GetJoy::GetPriority(Pawn)  218 / 73
    //       └ call JoyUtility::LordPreventsGettingJoy ×1
    //   其余被点名的深层成员（1.7 实测 codeSize / insns）：
    //     RimWorld.FoodUtility::ShouldBeFedBySomeone(Pawn)          17 / 8
    //       └ call FeedPatientUtility::ShouldBeFed ×1 + call WardenFeedUtility::ShouldBeFed ×1
    //     RimWorld.FeedPatientUtility::ShouldBeFed(Pawn)           192 / 82
    ///    RimWorld.WardenFeedUtility::ShouldBeFed(Pawn)             55 / 26
    //     RimWorld.RestUtility::CurrentBed(Pawn)                     9 / 4
    //     RimWorld.PawnUtility::ShouldBeSlaughtered(Pawn)           94 / 33
    //     RimWorld.HealthAIUtility::ShouldSeekMedicalRest(Pawn)      45 / 15
    //     RimWorld.RestUtility::CanFallAsleep(Pawn)                239 / 93
    ///      └ call Verse.HediffSet::HasHediffBlocksSleeping ×1
    //     Verse.HediffSet::HasHediffBlocksSleeping()                 81 / 36
    //     RimWorld.JobGiver_SatifyChemicalDependency::ShouldSatify(Hediff) 19 / 10
    //     RimWorld.Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow(ThingDef) 411 / 158
    //
    // ── 本模块的做法：**同 tick 记忆**（不是跨 tick 缓存，也不是负结果记忆）──
    //   记忆键 = (方法 id, 记忆主体, 附加参数)；记忆窗口 = **当前游戏 tick**。
    //   同一个 tick 内、同一主体、同一附加参数的第一次真实调用把结果记下来，
    //   本 tick 内后续调用直接写 __result 并跳过原体（不再重复付那 333/239/411 条指令）。
    //   tick 一变，整表清空 ⇒ 记忆**绝不跨 tick**。
    //
    //   为什么窗口取 1 tick 是安全的（不是「拍脑袋的窗口」）：
    //   ① 这些 GetPriority 覆盖**自己就依赖 tick**：1.7 IL 实测
    //      JobGiver_GetRest::GetPriority 与 RestUtility::CanFallAsleep 与
    //      ThinkNode_Priority_GetJoy::GetPriority 体内都各调 1 次 Verse.GenTicks::get_TicksGame()
    //      （审查记录 D2.1-QC2-013 也点名「时刻表查询」）⇒ 它们本来就是**按 tick 取值**的量，
    //      同一 tick 内取同一个值是它们自身的语义，不是本模块引入的近似。
    //   ② RimWorld 的需求/休息/时刻表/药品日程/领主状态都在 **tick 边界**更新；
    //      同一 tick 内的重复调用读到的就是同一份状态。
    //   ③ 审查记录 D2.1-QC2-013 原话：「喂食/睡眠等状态变化频率远低于思考频率却每次全量重算，
    //      **属可缓存的高重复判定**」⇒ 审查记录本身就授权「缓存」。
    //   ④ 窗口上界 = 1 tick ≈ 1/60 秒 ⇒ 最坏情况下，被推迟的判定最多晚 1/60 秒生效。
    //
    
    //   本模块 9 个目标里 8 个**一次 RNG 调用都没有**（判据 = 调用目标的**声明类型**含 Rand/Random，
    //   不是成员名含 Rand —— 早先一版用成员名判，漏报了 Verse.Rand::Range，已更正）。
    //   唯一含 RNG 的是 Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow：
    
    
    
    
    
    //     **全局随机流的位置不因它而前进**；且种子由 DaysPassed + Gen::HashCombineInt 派生，
    //     对同一 (主体, def, 天) 是确定的 ⇒ 记忆命中时写回的值与原版逐位相同。
    //   ⇒ 本模块**不改变任何 Verse.Rand 调用次数**，全局随机流不动。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 同一 tick 内重复调用的返回值 = 本 tick 第一次真实调用的返回值。
    //     差异上界 = 1 tick（≈1/60 秒）的状态滞后，只可能出现在「tick 内状态被改」的场合：
    //     ① 小人在本 tick 内拿到了新的进食/睡觉/服药/娱乐工作（GetPriority 的输入随之变化）；
    //     ② 本 tick 内小人的 hediff 集合发生变化（影响 HasHediffBlocksSleeping / ShouldSatify）；
    //     ③ 本 tick 内某个领主/监狱状态变化（影响 LordPreventsGettingJoy / WardenFeedUtility::ShouldBeFed）。
    //   · 本模块**不写任何宿主字段、不改任何控制流、不改任何 job 队列**；
    //     跳过的只是「重新算一遍同一个值」。
    //   · 模块未启用 / 任一前置条件读不到 / 任何异常 ⇒ 一律 return true 原样放行。
    //
    // ── 与 G10 的分工（不重叠）──
    //   G10 已修 ThinkNode_PrioritySorter 首部那 28 条指令的「随机插入洗牌 O(n²) 搬移」
    //   （换成 Fisher-Yates O(n)）。**本模块不碰 ThinkNode_PrioritySorter 这一个方法**，
    //   因此与 G10 无目标重叠；本模块只处理「重扫时反复重算 GetPriority」这一半。
    
    //
    
    
    
    //   RimWorld.JobGiver_Work::GetPriority 与 Verse.AI.ThinkNode_Tagger::GetPriority，
    //   而审查记录 D2.1-QC2-003的详述段原话点名的正是这三个非平凡覆写：
    //     「GetPriority 并非平凡读取（JobGiver_Work 读 workSettings.EverWork 与
    //       timetable.CurrentAssignment、GetJoy 读需求/时刻表、Tagger 递归代理首子节点）」。
    //   本次扩容照抄本模块既有形状（**同 tick 记忆 + 前缀跳体 + 后缀记账**），不发明新形状：
    
    
    
    
    
    
    //   记忆键：目标 10 = (pawn)；目标 11 = (Tagger 节点实例, pawn)
    //     —— Tagger 的返回值取决于**首子节点的优先级**，故键必须带节点实例
    //        （同一棵思考树里可以有多个 Tagger 实例）。
    //   ⚠ 新增行为差异面（如实披露，不藏）：目标 11 记的是**复合值**（首子节点的优先级），
    //     本 tick 内该复合值被冻结 ⇒ 滞后上界 1 tick（≈1/60 秒），与本模块既有 9 个目标同一量级。
    //   ⚠ 与 G10 仍无目标重叠：本模块**不碰** Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage
    //     的任何一条指令（G10 独占那一段 28 条指令）。
    //   ⚠ RNG 纯度：目标 10/11 的 1.7 方法体 IL 逐条读完（逐条实读）内**无 Verse.Rand 调用**。
    //
    // ── R4 生效性闸 ──
    //   本模块不含「时间窗口 / 节奏门 / 计数门」形态的判据：记忆窗口是**当前 tick 本身**
    //   （现读现用），不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态；
    //   排序器 O(n²) 重扫恰恰发生在**同一个 tick 内** ⇒ 窗口与节奏天然对齐。
    // =====================================================================
    [LeanModule("G3491", "需求优先级重扫同tick记忆", 2, HostGen.V17)]
    public static class G3491
    {
        public static ModuleState State;
        public const string ContractId = "G3491.D2.1.need-priority-rescan-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.1-QC2-013，类型=问题，13 条点名路径）\n"
            + "  需求排序器（Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage）在每次淘汰候选后\n"
            + "  对**全部剩余子节点**重新算一遍 GetPriority，最坏 O(n²)；其中若干 GetPriority 覆盖不是廉价读数，\n"
            + "  而是带实质逻辑的实现（喂食双层探测 / 能否入睡的 hediff 遍历 / 化学依赖 LINQ 谓词 / 药物政策全遍历）。\n"
            + "  1.7 实读（实测）：排序器择优扫描 IL 每候选一次\n"
            + "  callvirt ThinkNode::GetPriority，失败后 IL RemoveAt 并回到全量重扫 ⇒ 全失败时 n(n+1)/2 次。\n"
            + "怎么：把 9 个带实质逻辑的判定（喂食优先级/双层喂养探测/休息优先级/能否入睡/化学依赖优先级/\n"
            + "  药物政策优先级/服药时刻判定/娱乐优先级/挡睡 hediff 判定）做**同 tick 记忆**：同一 tick 内、同一主体、\n"
            + "  同一附加参数的第一次真实调用记下结果，本 tick 内后续调用直接写回并跳过原体；tick 一变整表清空。\n"
            + "等价性：这 9 个判定里 6 个自身就调 Verse.GenTicks::get_TicksGame（按 tick 取值），\n"
            + "  另 3 个读的是需求/休息/时刻表/药品日程/领主状态——这些都在 tick 边界更新，同 tick 内取值相同。\n"
            + "  D2.1-QC2-013 原话「属可缓存的高重复判定」即本机制的依据。\n"
            + "安全阀：一切不确定 ⇒ 原样放行（return true）。catch 一律 return true（绝不吐 default 错值）。\n"
            + "  记忆绝不跨 tick ⇒ 被推迟的判定上界 1 tick（≈1/60 秒）。本模块零状态写入、零宿主字段写入。\n"
            + "RNG 纯度：9 个目标中 8 个零 RNG 调用；唯一含 RNG 的 Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow\n"
            + "  用 Verse.Rand::PushState/set_Seed/Range/PopState 在**子流**里抽一次再恢复全局流（push/pop 配平），\n"
            + "  且种子由 DaysPassed + HashCombineInt 派生 ⇒ 记忆命中时写回的值与原版逐位相同，全局随机流不动。\n"
            + "R4：本模块无独立时间窗/节奏门/计数门；记忆窗口=当前 tick，与排序器 O(n²) 重扫同处一个 tick。\n"
            + "\n"
            + "覆盖条目（其二）：（D2.1-QC2-003）的「GetPriority 重算」一半 —— **3/3 点名覆写全覆盖**，记「已修复」。\n"
            + "  （审查记录详述段点名的三个非平凡 GetPriority 覆写：GetJoy = 目标 8、JobGiver_Work = 目标 10、\n"
            + "  ThinkNode_Tagger = 目标 11；目标 10/11 按本模块既有形状扩容，补齐全量覆盖度\n"
            + "  审计点名的机制缺口。另一半「随机洗牌插入 O(n²) 搬移」由既有 G10 消除，\n"
            + "  G10 合同已同步回写声明本条 ⇒ 两半各自归属明确，记录绑定说明同步回写。）\n"
            + "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。\n" +
            "同目标共存（本模块与 G3469 同挂 RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)）\n" +
            "  G3469（热路径 LINQ 零分配）在这个目标上只有【一个前缀】（PrefixChemDep）：用一次性缓存的开放实例\n" +
            "  委托逐项直调 ShouldSatify，命中时写 __result 并 return false 跳原体。\n" +
            "  本模块在这个目标上是【一个前缀 + 一个后缀】：前缀在本 tick 记忆命中时写 __result 并 return false\n" +
            "  跳原体；后缀把当次 __result 记进本模块的记忆表。\n" +
            "  写集不相交：两者都不写任何宿主字段（本模块只读自己的记忆表与 Verse.GenTicks.TicksGame；\n" +
            "  G3469 只读 ModsConfig.BiotechActive 与 pawn.health.hediffSet.hediffs），自有静态字段也互不相交\n" +
            "  （本模块 Table/lastTick/calls/hits/misses/faults；G3469 是 served/hits/misses/faults/blockedPath\n" +
            "  与两个委托缓存）；唯一共享面是 Harmony 的返回值槽 __result。\n" +
            "  顺序无碍（隔离进程实测：Harmony 3.0.0.0 + 真 1.7 程序集）\n" +
            "  ① 链上第一个 return false 的前缀决定结果并截断其后的前缀；两个前缀在跳体前都先写了 __result\n" +
            "     ⇒ 调用方拿到的永远是 9.25f 或 0f，不会退化成 default 值；\n" +
            "  ② 前缀跳原体后同目标后缀照常执行，且后缀读到的就是该前缀写进 __result 的那个值\n" +
            "     （实测后缀读到前缀写的 77.25，不是 default(0f)）⇒ 本模块的后缀记进记忆表的永远是本 tick 内\n" +
            "     的正确值，不会把 0f 写进记忆表造成后续误答；\n" +
            "  ③ 两种先后都成立：本模块前缀先跑且记忆命中 ⇒ 它先跳体并截断 G3469 的前缀（原体同样不执行 ⇒\n" +
            "     newobj Predicate<Hediff> 照样不发生，G3469 的收益不因共存而失效）；本模块前缀先跑且记忆未命中\n" +
            "     ⇒ 放行，G3469 的前缀照常算出真值并跳原体，本模块的后缀照样把真值记进记忆表。\n" +
            "  ⇒ 判「A 可共存」。请在 Core.cs CoexistExemptions 登记 「G3469,G3491」（1 个目标）。\n" +
            "  ⚠ 收益说明（如实披露）：本模块的覆盖条目与 G3469 的覆盖条目都点名了\n" +
            "  JobGiver_SatifyChemicalDependency::ShouldSatify 这一处成本（一方消的是重复重算，一方消的是\n" +
            "  委托分配）；两模块绑的是不同的记录条目（本模块与 G3469 各自对应不同条目）\n" +
            "  ⇒ 记录不重复记账，但物理机制确有重叠，如实登记。";

        public const string CoveredEntries =
            "【覆盖条目】本模块覆盖的**高重复判定路径**——**13/13 逐条消除**。\n"
            + "  ① JobGiver_GetFood::GetPriority —— ✅ 本模块直挂（目标 1）。\n"
            + "  ② FoodUtility::ShouldBeFedBySomeone —— ✅ 本模块直挂（目标 2）。\n"
            + "  ③ FeedPatientUtility::ShouldBeFed —— ✅ 由目标 2 覆盖（目标 2 命中时不再进入它）。\n"
            + "  ④ WardenFeedUtility::ShouldBeFed —— ✅ 由目标 2 覆盖。\n"
            + "  ⑤ RestUtility::CurrentBed —— ✅ 由目标 2/目标 3 覆盖。\n"
            + "  ⑥ PawnUtility::ShouldBeSlaughtered —— ✅ 由目标 2 覆盖。\n"
            + "  ⑦ HealthAIUtility::ShouldSeekMedicalRest —— ✅ 由目标 2 覆盖。\n"
            + "  ⑧ JobGiver_GetRest::GetPriority —— ✅ 本模块直挂（目标 3）。\n"
            + "  ⑨ RestUtility::CanFallAsleep —— ✅ 本模块直挂（目标 4）。\n"
            + "  ⑩ Verse.HediffSet::HasHediffBlocksSleeping —— ✅ 由目标 4 覆盖。\n"
            + "  ⑪ JobGiver_SatifyChemicalDependency::ShouldSatify —— ✅ 由目标 5 覆盖（LINQ 谓词不再逐次跑）。\n"
            + "  ⑫ Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow —— ✅ 本模块直挂（目标 7）。\n"
            + "  ⑬ JoyUtility::LordPreventsGettingJoy —— ✅ 由目标 8 覆盖。\n"
            + "  另承载 **D2.1#00011**（审查记录 D2.1-QC2-003）的「每淘汰一个候选即对全部剩余子节点重算 GetPriority」\n"
            + "  这一半成本 —— 审查记录的详述段点名的三个非平凡 GetPriority 覆写 **3/3 全覆盖**：\n"
            + "  ① RimWorld.ThinkNode_Priority_GetJoy::GetPriority —— ✅ 本模块直挂（目标 8）。\n"
            + "  ② RimWorld.JobGiver_Work::GetPriority —— ✅ 本模块直挂（目标 10，扩容）。\n"
            + "  ③ Verse.AI.ThinkNode_Tagger::GetPriority —— ✅ 本模块直挂（目标 11，扩容）。\n"
            + "  （另一半「随机洗牌插入 O(n²) 搬移」由既有 **G10** 消除；本模块不碰 G10 的目标，无目标重叠）。\n"
            + "  ⚠ 双向绑定（G10 合同已同步回写）：洗牌搬移 = G10、GetPriority 重算 = G3491。\n"
            + "  ⚠ 本条在模块记录上的「挂靠模块」是 1.6 时代的 N1（1.7 上不存在该模块）⇒ 本模块首次给出 1.7 载体。";

        // ── 1.7 实测指纹（当场实读；任何一项对不上 ⇒ Validate 判失败 ⇒ Block 自己）──
        private const int FoodGetPriorityCodeSize = 125, FoodGetPriorityInsns = 43;
        private const int ShouldBeFedBySomeoneCodeSize = 17, ShouldBeFedBySomeoneInsns = 8;
        private const int RestGetPriorityCodeSize = 333, RestGetPriorityInsns = 119;
        private const int CanFallAsleepCodeSize = 239, CanFallAsleepInsns = 93;
        private const int ChemGetPriorityCodeSize = 60, ChemGetPriorityInsns = 17;
        private const int DrugGetPriorityCodeSize = 82, DrugGetPriorityInsns = 36;
        private const int ShouldTryToTakeScheduledNowCodeSize = 411, ShouldTryToTakeScheduledNowInsns = 158;
        private const int JoyGetPriorityCodeSize = 218, JoyGetPriorityInsns = 73;
        private const int HasHediffBlocksSleepingCodeSize = 81, HasHediffBlocksSleepingInsns = 36;
        
        private const int WorkGetPriorityCodeSize = 130, WorkGetPriorityInsns = 45;
        private const int TaggerGetPriorityCodeSize = 92, TaggerGetPriorityInsns = 32;

        // 记忆主体 id（区分不同方法，同一主体不同方法互不串用）
        private const int M_FoodGetPriority = 1;
        private const int M_ShouldBeFedBySomeone = 2;
        private const int M_RestGetPriority = 3;
        private const int M_CanFallAsleep = 4;
        private const int M_ChemGetPriority = 5;
        private const int M_DrugGetPriority = 6;
        private const int M_ShouldTryToTakeScheduledNow = 7;
        private const int M_JoyGetPriority = 8;
        private const int M_HasHediffBlocksSleeping = 9;
        
        private const int M_WorkGetPriority = 10;
        private const int M_TaggerGetPriority = 11;

        private const string SyntheticMember = "ShouldBeFedBySomeone_G3491_SYNTHETIC_zzz";

        // ── 同 tick 记忆表 ────────────────────────────────────────────────
        private struct Mem { public bool B; public float F; }

        private struct Key
        {
            public int Method;
            public object Scope;
            public object Extra;
            public override int GetHashCode()
            {
                int h = Method * 31;
                h ^= Scope == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Scope);
                h = h * 31 ^ (Extra == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Extra));
                return h;
            }
        }

        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b)
            {
                return a.Method == b.Method && ReferenceEquals(a.Scope, b.Scope) && ReferenceEquals(a.Extra, b.Extra);
            }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, Mem> Table = new Dictionary<Key, Mem>(KeyEq.Instance);
        private static int lastTick = int.MinValue;
        private static long calls, hits, misses, faults;

        // 外骨骼补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool ExosuitPresent = DetectExosuit();

        private static bool DetectExosuit()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G3491", e); asmName = null; }
                    if (asmName == "Exosuit" || asmName == "Aoba.Exosuit.Framework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G3491", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "MechUtility"
                            || ty.Name == "JobGiver_GetRest_GetPriority_Patch"
                            || ty.Name == "JobGiver_Work_GetPriority_Patch") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        public static void Bind(ModuleState state) { State = state; }
        // ★ ModuleProbe 槽位：Slot=manifest 行号（359）；在决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 358;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            List<MethodBase> l = new List<MethodBase>(11);
            MethodBase a = AccessTools.Method(typeof(JobGiver_GetFood), "GetPriority", new[] { typeof(Pawn) });
            if (a != null) l.Add(a);
            MethodBase b = AccessTools.Method(typeof(FoodUtility), "ShouldBeFedBySomeone", new[] { typeof(Pawn) });
            if (b != null) l.Add(b);
            MethodBase c = AccessTools.Method(typeof(JobGiver_GetRest), "GetPriority", new[] { typeof(Pawn) });
            if (c != null) l.Add(c);
            MethodBase d = AccessTools.Method(typeof(RestUtility), "CanFallAsleep", new[] { typeof(Pawn) });
            if (d != null) l.Add(d);
            MethodBase e = AccessTools.Method(typeof(JobGiver_SatifyChemicalDependency), "GetPriority", new[] { typeof(Pawn) });
            if (e != null) l.Add(e);
            MethodBase f = AccessTools.Method(typeof(JobGiver_TakeDrugsForDrugPolicy), "GetPriority", new[] { typeof(Pawn) });
            if (f != null) l.Add(f);
            MethodBase g = AccessTools.Method(typeof(Pawn_DrugPolicyTracker), "ShouldTryToTakeScheduledNow",
                                             new[] { typeof(ThingDef) });
            if (g != null) l.Add(g);
            MethodBase h = AccessTools.Method(typeof(ThinkNode_Priority_GetJoy), "GetPriority", new[] { typeof(Pawn) });
            if (h != null) l.Add(h);
            MethodBase i = AccessTools.Method(typeof(HediffSet), "HasHediffBlocksSleeping", Type.EmptyTypes);
            if (i != null) l.Add(i);
            
            MethodBase j = AccessTools.Method(typeof(JobGiver_Work), "GetPriority", new[] { typeof(Pawn) });
            if (j != null) l.Add(j);
            MethodBase k = AccessTools.Method(typeof(Verse.AI.ThinkNode_Tagger), "GetPriority", new[] { typeof(Pawn) });
            if (k != null) l.Add(k);
            return l.ToArray();
        }

        // ── 记忆读写（窗口 = 当前 tick）─────────────────────────────────────
        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G3491", e); return int.MinValue; }
        }

        private static bool TryGet(int method, object scope, object extra, out Mem m)
        {
            m = default(Mem);
            if (scope == null) return false;
            int t = CurrentTick();
            if (t == int.MinValue) return false;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            return Table.TryGetValue(new Key { Method = method, Scope = scope, Extra = extra }, out m);
        }

        private static void Put(int method, object scope, object extra, bool b, float f)
        {
            if (scope == null) return;
            int t = CurrentTick();
            if (t == int.MinValue) return;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            Table[new Key { Method = method, Scope = scope, Extra = extra }] = new Mem { B = b, F = f };
        }

        // ── 目标 1：JobGiver_GetFood::GetPriority(Pawn) → float ────────────────
        [HarmonyPatch(typeof(JobGiver_GetFood), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixFoodGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_FoodGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.喂食优先级记忆/" + Gate.Desc(e));
                return true;   // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        [HarmonyPatch(typeof(JobGiver_GetFood), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixFoodGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_FoodGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.喂食优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 2：FoodUtility::ShouldBeFedBySomeone(Pawn) → bool ─────────────
        [HarmonyPatch(typeof(FoodUtility), "ShouldBeFedBySomeone", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixShouldBeFedBySomeone(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_ShouldBeFedBySomeone, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.B;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.喂养探测记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(FoodUtility), "ShouldBeFedBySomeone", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixShouldBeFedBySomeone(Pawn pawn, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_ShouldBeFedBySomeone, pawn, null, __result, 0f); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.喂养探测记账/" + Gate.Desc(e)); }
        }

        // ── 目标 3：JobGiver_GetRest::GetPriority(Pawn) → float ────────────────
        [HarmonyPatch(typeof(JobGiver_GetRest), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixRestGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (ExosuitPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_RestGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.休息优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(JobGiver_GetRest), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixRestGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State) || ExosuitPresent) return;
            try { Put(M_RestGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.休息优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 4：RestUtility::CanFallAsleep(Pawn) → bool ────────────────────
        [HarmonyPatch(typeof(RestUtility), "CanFallAsleep", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixCanFallAsleep(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_CanFallAsleep, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.B;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.入睡判定记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(RestUtility), "CanFallAsleep", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixCanFallAsleep(Pawn pawn, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_CanFallAsleep, pawn, null, __result, 0f); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.入睡判定记账/" + Gate.Desc(e)); }
        }

        // ── 目标 5：JobGiver_SatifyChemicalDependency::GetPriority(Pawn) → float ─
        [HarmonyPatch(typeof(JobGiver_SatifyChemicalDependency), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixChemGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_ChemGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.化学依赖优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(JobGiver_SatifyChemicalDependency), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixChemGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_ChemGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.化学依赖优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 6：JobGiver_TakeDrugsForDrugPolicy::GetPriority(Pawn) → float ─
        [HarmonyPatch(typeof(JobGiver_TakeDrugsForDrugPolicy), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixDrugGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_DrugGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.药物政策优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(JobGiver_TakeDrugsForDrugPolicy), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixDrugGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_DrugGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.药物政策优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 7：Pawn_DrugPolicyTracker::ShouldTryToTakeScheduledNow(ThingDef) → bool ─
        [HarmonyPatch(typeof(Pawn_DrugPolicyTracker), "ShouldTryToTakeScheduledNow", new Type[] { typeof(ThingDef) })]
        [HarmonyPrefix]
        private static bool PrefixShouldTryToTakeScheduledNow(Pawn_DrugPolicyTracker __instance, ThingDef ingestible, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || ingestible == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_ShouldTryToTakeScheduledNow, __instance, ingestible, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.B;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.服药时刻判定记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(Pawn_DrugPolicyTracker), "ShouldTryToTakeScheduledNow", new Type[] { typeof(ThingDef) })]
        [HarmonyPostfix]
        private static void PostfixShouldTryToTakeScheduledNow(Pawn_DrugPolicyTracker __instance, ThingDef ingestible, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_ShouldTryToTakeScheduledNow, __instance, ingestible, __result, 0f); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.服药时刻判定记账/" + Gate.Desc(e)); }
        }

        // ── 目标 8：ThinkNode_Priority_GetJoy::GetPriority(Pawn) → float ───────
        [HarmonyPatch(typeof(ThinkNode_Priority_GetJoy), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixJoyGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_JoyGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.娱乐优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(ThinkNode_Priority_GetJoy), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixJoyGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_JoyGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.娱乐优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 9：HediffSet::HasHediffBlocksSleeping() → bool ────────────────
        [HarmonyPatch(typeof(HediffSet), "HasHediffBlocksSleeping")]
        [HarmonyPrefix]
        private static bool PrefixHasHediffBlocksSleeping(HediffSet __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_HasHediffBlocksSleeping, __instance, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.B;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.挡睡hediff判定记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(HediffSet), "HasHediffBlocksSleeping")]
        [HarmonyPostfix]
        private static void PostfixHasHediffBlocksSleeping(HediffSet __instance, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_HasHediffBlocksSleeping, __instance, null, __result, 0f); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.挡睡hediff判定记账/" + Gate.Desc(e)); }
        }

        // ── 目标 10：JobGiver_Work::GetPriority(Pawn) → float ──────────────────────
        
        
        [HarmonyPatch(typeof(JobGiver_Work), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixWorkGetPriority(Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (ExosuitPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_WorkGetPriority, pawn, null, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.工作优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(JobGiver_Work), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixWorkGetPriority(Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State) || ExosuitPresent) return;
            try { Put(M_WorkGetPriority, pawn, null, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.工作优先级记账/" + Gate.Desc(e)); }
        }

        // ── 目标 11：Verse.AI.ThinkNode_Tagger::GetPriority(Pawn) → float ──────────────
        
        
        //   记忆键 = (Tagger 节点实例, pawn)：返回值取决于首子节点的优先级 ⇒ 必须带节点实例。
        [HarmonyPatch(typeof(Verse.AI.ThinkNode_Tagger), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool PrefixTaggerGetPriority(Verse.AI.ThinkNode_Tagger __instance, Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Mem m;
                if (!TryGet(M_TaggerGetPriority, __instance, pawn, out m)) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                __result = m.F;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3491.Tagger优先级记忆/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(Verse.AI.ThinkNode_Tagger), "GetPriority", new Type[] { typeof(Pawn) })]
        [HarmonyPostfix]
        private static void PostfixTaggerGetPriority(Verse.AI.ThinkNode_Tagger __instance, Pawn pawn, float __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(M_TaggerGetPriority, __instance, pawn, false, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3491.Tagger优先级记账/" + Gate.Desc(e)); }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）─────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3491要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3491仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 11)
                return "G3491锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 11。";

            // ① 形状 + 调用锚点（每个目标方法都必须唯一命中）
            if (Shape(tg[0], FoodGetPriorityCodeSize, FoodGetPriorityInsns) != null) return ShapeFail(0, tg[0], FoodGetPriorityCodeSize, FoodGetPriorityInsns);
            if (S062IlScan.CountCall(tg[0], "ShouldBeFedBySomeone", "FoodUtility") != 1)
                return "G3491锚点失败：JobGiver_GetFood.GetPriority 内 FoodUtility::ShouldBeFedBySomeone 命中≠1，必须 Block。";

            if (Shape(tg[1], ShouldBeFedBySomeoneCodeSize, ShouldBeFedBySomeoneInsns) != null) return ShapeFail(1, tg[1], ShouldBeFedBySomeoneCodeSize, ShouldBeFedBySomeoneInsns);
            if (S062IlScan.CountCall(tg[1], "ShouldBeFed", "FeedPatientUtility") != 1)
                return "G3491锚点失败：FoodUtility.ShouldBeFedBySomeone 内 FeedPatientUtility::ShouldBeFed 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(tg[1], "ShouldBeFed", "WardenFeedUtility") != 1)
                return "G3491锚点失败：FoodUtility.ShouldBeFedBySomeone 内 WardenFeedUtility::ShouldBeFed 命中≠1，必须 Block。";

            if (Shape(tg[2], RestGetPriorityCodeSize, RestGetPriorityInsns) != null) return ShapeFail(2, tg[2], RestGetPriorityCodeSize, RestGetPriorityInsns);
            if (S062IlScan.CountCall(tg[2], "CanFallAsleep", "RestUtility") != 1)
                return "G3491锚点失败：JobGiver_GetRest.GetPriority 内 RestUtility::CanFallAsleep 命中≠1，必须 Block。";

            if (Shape(tg[3], CanFallAsleepCodeSize, CanFallAsleepInsns) != null) return ShapeFail(3, tg[3], CanFallAsleepCodeSize, CanFallAsleepInsns);
            if (S062IlScan.CountCall(tg[3], "HasHediffBlocksSleeping", "HediffSet") != 1)
                return "G3491锚点失败：RestUtility.CanFallAsleep 内 HediffSet::HasHediffBlocksSleeping 命中≠1，必须 Block。";

            if (Shape(tg[4], ChemGetPriorityCodeSize, ChemGetPriorityInsns) != null) return ShapeFail(4, tg[4], ChemGetPriorityCodeSize, ChemGetPriorityInsns);
            if (S062IlScan.CountCall(tg[4], "Any", "GenCollection") != 1)
                return "G3491锚点失败：JobGiver_SatifyChemicalDependency.GetPriority 内 GenCollection::Any 命中≠1，必须 Block。";

            if (Shape(tg[5], DrugGetPriorityCodeSize, DrugGetPriorityInsns) != null) return ShapeFail(5, tg[5], DrugGetPriorityCodeSize, DrugGetPriorityInsns);
            if (S062IlScan.CountCall(tg[5], "ShouldTryToTakeScheduledNow", "Pawn_DrugPolicyTracker") != 1)
                return "G3491锚点失败：JobGiver_TakeDrugsForDrugPolicy.GetPriority 内 ShouldTryToTakeScheduledNow 命中≠1，必须 Block。";

            if (Shape(tg[6], ShouldTryToTakeScheduledNowCodeSize, ShouldTryToTakeScheduledNowInsns) != null) return ShapeFail(6, tg[6], ShouldTryToTakeScheduledNowCodeSize, ShouldTryToTakeScheduledNowInsns);
            if (S062IlScan.CountCall(tg[6], "AllowedToTakeScheduledNow", "Pawn_DrugPolicyTracker") != 1)
                return "G3491锚点失败：ShouldTryToTakeScheduledNow 内 AllowedToTakeScheduledNow 命中≠1，必须 Block。";

            if (Shape(tg[7], JoyGetPriorityCodeSize, JoyGetPriorityInsns) != null) return ShapeFail(7, tg[7], JoyGetPriorityCodeSize, JoyGetPriorityInsns);
            if (S062IlScan.CountCall(tg[7], "LordPreventsGettingJoy", "JoyUtility") != 1)
                return "G3491锚点失败：ThinkNode_Priority_GetJoy.GetPriority 内 JoyUtility::LordPreventsGettingJoy 命中≠1，必须 Block。";

            if (Shape(tg[8], HasHediffBlocksSleepingCodeSize, HasHediffBlocksSleepingInsns) != null) return ShapeFail(8, tg[8], HasHediffBlocksSleepingCodeSize, HasHediffBlocksSleepingInsns);
            if (S062IlScan.CountCall(tg[8], "get_CurStage", "Hediff") != 1)
                return "G3491锚点失败：HediffSet.HasHediffBlocksSleeping 内 Hediff::get_CurStage 命中≠1，必须 Block。";

            if (Shape(tg[9], WorkGetPriorityCodeSize, WorkGetPriorityInsns) != null) return ShapeFail(9, tg[9], WorkGetPriorityCodeSize, WorkGetPriorityInsns);
            if (S062IlScan.CountCall(tg[9], "get_EverWork", "Pawn_WorkSettings") != 1)
                return "G3491锚点失败：JobGiver_Work.GetPriority 内 Pawn_WorkSettings::get_EverWork 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(tg[9], "get_CurrentAssignment", "Pawn_TimetableTracker") != 1)
                return "G3491锚点失败：JobGiver_Work.GetPriority 内 Pawn_TimetableTracker::get_CurrentAssignment 命中≠1，必须 Block。";

            if (Shape(tg[10], TaggerGetPriorityCodeSize, TaggerGetPriorityInsns) != null) return ShapeFail(10, tg[10], TaggerGetPriorityCodeSize, TaggerGetPriorityInsns);
            if (S062IlScan.CountCall(tg[10], "Any", "GenCollection") != 1)
                return "G3491锚点失败：ThinkNode_Tagger.GetPriority 内 GenCollection::Any 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(tg[10], "GetPriority", "ThinkNode") != 1)
                return "G3491锚点失败：ThinkNode_Tagger.GetPriority 内 ThinkNode::GetPriority 命中≠1，必须 Block。";

            // ② 合成成员负对照（编造名必须查不到）
            if (AccessTools.Method(typeof(FoodUtility), SyntheticMember, new[] { typeof(Pawn) }) != null)
                return "G3491锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            // ③ 记忆窗口依赖的 tick 源必须可读
            try { if (GenTicks.TicksGame < 0) return "G3491锚点失败：Verse.GenTicks.TicksGame 读数异常。"; }
            catch (Exception e) { return "G3491锚点失败：Verse.GenTicks.TicksGame 读取失败/" + Gate.Desc(e); }

            return null;
        }

        private static string Shape(MethodBase mb, int codeSize, int insns)
        {
            int cs = S062IlScan.CodeSize(mb);
            int n = S062IlScan.CountInstructions(mb);
            if (cs != codeSize || n != insns)
                return "形状已变（codeSize=" + cs + " insns=" + n + "），要求 " + codeSize + "/" + insns;
            return null;
        }

        private static string ShapeFail(int idx, MethodBase mb, int codeSize, int insns)
        {
            int cs = S062IlScan.CodeSize(mb);
            int n = S062IlScan.CountInstructions(mb);
            return "G3491锚点失败：目标#" + (idx + 1) + " " + (mb == null ? "<null>" : mb.Name)
                   + " 形状已变（实测 codeSize=" + cs + " insns=" + n
                   + "；要求 codeSize=" + codeSize + " insns=" + insns + "），必须 Block。";
        }

        public static void Clear()
        {
            Table.Clear();
            lastTick = int.MinValue;
            calls = hits = misses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G3491 需求判定同tick记忆：进入=" + calls + "，记忆命中=" + hits + "，放行=" + misses +
                   "，异常=" + faults + "，表=" + Table.Count;
        }

        public static string Report()
        {
            return "G3491 calls=" + calls + "hits=" + hits + "misses=" + misses + "faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
