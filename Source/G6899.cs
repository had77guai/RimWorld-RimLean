using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G6899 · 心情聚合链上「子 pawn/关系枚举」的**同轮 memo**
    
    //   成本锚：D7.2 条目
    //
    // ── 原文（本模块要消除的那句成本，逐字）──────────────────────────
    //   「Thought.MoodOffset 末段调用 def.Worker.MoodMultiplier(pawn)，若干 override 在其中做逐 pawn 枚举：
    //     如 ThoughtWorker_Precept_ChildNotInGrowthVat/ChildInGrowthVat 的 MoodMultiplier 每次调用
    //     ChildrenNotInGrowthVatCount/ChildrenInGrowthVatCount 遍历 pawn.relations 的全部子女做
    //     MapHeld/发育期/容器判定；这些求值处于聚合乘数内，同一 tick 内同一 worker 对同一 pawn 的
    //     枚举被重复执行多次（分组求值每轮各一次），无 memo。」
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 56399b61…60ccd21）──
    
    
    
    
    //   ② 枚举本体（6 个 worker，全部「Mathf.Min(stackLimit, 计数)」形态）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ③ **重复的结构**（这才是「被重复执行多次」的来源，本模块消除的就是它）：
    
    //        → GetDistinctMoodThoughtGroups(tmpTotalMoodOffsetThoughts)
    
    //             → 逐对 GroupsWith 去重
    //        → 对每个分组：MoodOffsetOfGroup(group)
    //             → GetMoodThoughts(group, tmpThoughts) → **又**调 GetAllMoodThoughts ⇒ **全部想法再算一遍**
    
    //      ⇒ 设分组数 G、想法数 N：同一 (worker, pawn) 的枚举在一轮 TotalMoodOffset 里被跑 **G+2 次**
    //        （GetAllMoodThoughts 1 次 + 每轮分组各 1 次 + 组内循环 1 次）——「分组求值每轮各一次」即此。
    //      ⇒ UI 三条路径同形：NeedsCardUtility::DrawThoughtGroup / PawnNeedsUIUtility::GetThoughtGroupsInDisplayOrder
    //        / CaravanNeedsTabUtility::CustomMoodNeedTooltip 也都是「GetMoodThoughts + MoodOffsetOfGroup」。
    //      ⇒ 调用点普查（全程序集 123,635 方法 / 560,435 调用点）：
    //        Thought::MoodOffset 的直接调用点共 17 处；**走「逐条 MoodOffset」批量求值的根**只有 5 个：
    //        ThoughtHandler::TotalMoodOffset、ThoughtHandler::GetMoodThoughtsFor、NeedsCardUtility::DrawThoughtGroup、
    //        PawnNeedsUIUtility::GetThoughtGroupsInDisplayOrder、CaravanNeedsTabUtility::CustomMoodNeedTooltip。
    //        其余调用点（MentalBreaker::RandomFinalStraw、CompAbilityEffect_Counsel::Apply、
    //        IndividualThoughtToAdd::get_LabelCap、MoteMaker::MakeMoodThoughtBubble 等）都是**单次**求值，
    //        不构成重复 ⇒ 本模块不挂它们（挂了也没有收益）。
    //
    // ── 本模块的做法：同轮 memo（键 = (pawn 实例, worker 实例)）────────────────
    //   · 「一轮」= 上面那 5 个求值根之一的一次调用（进入即开轮、退出即关轮）。
    //     轮内**只读**（见下方等价性论证）⇒ 同一 (worker, pawn) 的乘数在一轮内恒定。
    //   · 命中 = 写 __result + return false（跳掉原体 ⇒ **那一次枚举根本不发生**）；未命中 = return true（原体照跑）。
    //   · Postfix 把原体算出来的乘数存进记忆（存的是原体自己算的值，本模块从不参与运算）。
    //   · 轮内该 (worker,pawn) 只枚举 1 次；**最外层**求值根退出时记忆即作废
    
    
    
    
    //     ⇒ 若关轮靠 postfix，求值根一抛异常，作用域就永久不闭合 ⇒「轮外每次重算」这条安全阀失效。
    //     ⇒ 关轮改挂 finalizer（finally 语义，异常路径必跑）⇒ 深度必配平。
    
    //     `ThoughtWorker_YoungstersMoodBase::MoodMultiplier` 这个覆写被 `ThoughtWorker_YoungstersHappy` 与
    //     `ThoughtWorker_YoungstersSad` **两个子类共用**，而两者的 `MoodRange()` 返回值不同
    //     （归一 sha e9f4dd315f7f3119 vs fee448a5c5408470）⇒ 两个子类的乘数**本不相等**。
    //     ⇒ 键用 (pawn, worker 实例)（每个 ThoughtDef 一个实例）后天然分开；用「类槽」会回放错值。
    //
    // ── 等价性论证（逐条）──────────────────────────────────────────────
    //   · 轮内被记忆的量 = 6 个 worker 的 MoodMultiplier(pawn)，其输入只有：
    //     pawn.relations.Children 名单、子女的 Dead/MapHeld/DevelopmentalStage/ParentHolder、
    //     子女的奴隶状态与 hediff、地图上的自由殖民者名单、def.stackLimit。
    //   · 一轮之内（TotalMoodOffset / DrawThoughtGroup / GetThoughtGroupsInDisplayOrder /
    //     CustomMoodNeedTooltip / GetMoodThoughtsFor）游戏**没有写**这些量：
    //     其余 4 个是 UI 读路径（GetMoodThoughts / MoodOffsetOfGroup 只读 + 画字）。
    //   · **轮内唯一的状态写入**是 `Thought_Situational::RecalculateState()`（写 curStageIndex / reason）：
    
    //     ⇒ 它要么不发生，要么发生在该想法**第一次求值之前**且**一轮内至多一次**
    //     ⇒ 不影响任何被记忆的输入（pawn.relations / 地图名单 / 奴隶状态 / hediff 均不被它触及）。
    //   ⇒ 同一轮内同一 (worker, pawn) 的乘数**逐位相同** ⇒ 回放值与原体当次重算值逐位相同。
    //
    // ── 行为差异面（穷举，不掩饰）────────────────────────────────────────
    //   · 回放的是**原体自己算出来的那个 float**（原模块从不参与运算）⇒ 无数值误差。
    //   · 唯一可能有差别的情形：**一轮之内**上述输入发生了变化（子女在同一次求值中途死亡/被奴役/进保育舱、
    //     殖民地人员在同一次求值中途进出）。此时本轮后续求值沿用本轮首次求值的结果，下一轮（下一个求值根
    //     进入时记忆即清空）恢复原版行为 ⇒ 差异最多持续**一轮**，只影响该 pawn 的心情乘数与那几条想法的
    //     标签文字（标签走 PostProcessLabel→MoodMultiplier，本模块同样覆盖，见「覆盖边界」）。
    //   · 不写任何游戏字段、不改控制流、不动 RNG 流、不影响存档。
    //
    // ── ⚠ 覆盖边界（必须让 owner 知道；逐路径点名）────────────────
    //   ✅ 覆盖：点名的 2 条路径都在同一条链上、都被本模块挂载点命中：
    //      「RimWorld.Thought::MoodOffset()」是**调用方**（成本发生在它下游的 worker 乘数里）；
    //      「RimWorld.ThoughtWorker_Precept_ChildNotInGrowthVat::ChildrenNotInGrowthVatCount()」是**枚举本体**。
    //      本模块挂在两者之间的 MoodMultiplier 上 ⇒ 该路径上的**重复枚举**被消除（每轮 1 次而非 G+2 次）。
    //   ✅ 覆盖：「其余 MoodMultiplier 覆写约 9 处……逐集合枚举型覆写在多子女/多奴隶场景下放大明显」
    
    //      **逐集合枚举型**的有 6 个（上面 ② 的六个）⇒ 6 个全挂；
    //      其余 4 个经 IL 实读**不是**枚举型，故不在本条点名面内：
    
    
    //        ThoughtWorker_PyromaniacNearFlames（call NumFiresNear，**火力格扫描，不是子 pawn/关系枚举**）、
    //        ThoughtWorker_CubeSculptures（HasHediff + GetFirstHediff + Sculptures，无集合枚举）。
    //   ✅ 覆盖：所有「批量求值」的根（5 个）都开了轮 ⇒ 聚合面与三条 UI 面的重复**全部**消除。
    //   ⚠ 未覆盖（**不是**本条所列成本，明确写出以免被误读为全覆盖）：
    //      ① 标签生成路径 ThoughtWorker_X::PostProcessLabel → MoodMultiplier(pawn)
    
    //         本模块**不**为它单独开轮 ⇒ 该路径上的枚举仍按原版次数发生（不回归、无收益）。
    //         ⚠ 点名的两条路径都在 MoodOffset 链上，PostProcessLabel 不是 MoodOffset ⇒ 不属本条点名面。
    //      ② 单次求值点（MentalBreaker / Counsel / IndividualThoughtToAdd / MoteMaker / get_Icon 等）：
    //         本来就只算一次，挂了也无重复可消 ⇒ 刻意不挂。
    //      ③ 前述「其余 MoodMultiplier 覆写约 9 处……多为轻量」中的非枚举型 4 个（见上）⇒ 刻意不挂。
    //
    // ── 安全阀（全部 fail-safe）──────────────────────────────────────────
    //   · **三个前缀**（WorkerPrefix / NullifiedPrefix / InstPrefix）的任何异常 ⇒ catch ⇒ return true
    //     ⇒ 原体照跑（绝不吐 default 错值）**并 Gate.Block 永久停用本模块**。
    //   · **三个后缀与两个作用域钩子**（WorkerPostfix / NullifiedPostfix / InstPostfix / ScopePrefix /
    //     ScopeFinalizer）的异常**只计数**（faults++）**不 Block**：后缀只写记忆表、作用域钩子只动轮号与深度，
    //     两者都不改变原体的返回值 ⇒ 无需停用模块（且各自被 try 包住，不会外溢到宿主）。
    //   · 记忆只在「轮内」有效；轮外（没有任何求值根在跑）每次都重算 ⇒ 不会读到跨轮陈旧值。
    //   · 每个求值根进入时记忆**整体作废**（轮号 +1）⇒ 上一轮遗留的条目绝不会被复用，
    //     也顺带保证「求值根抛异常导致轮未关闭」这种异常情形不会留下永久生效的旧记忆。
    //   · Validate() 在真程序集上断言 31 个挂载点的 codeSize/指令数与关键调用数；任一不符即 Block 自己。
    //   · 负对照：5 条编造成员名（另加 6 条 worker 合成名）必须解析为精确 0。
    // =====================================================================
    [LeanModule("G6899", "心情/意见聚合：同一 (worker,pawn) 的子 pawn 关系枚举与 ThoughtNullified 五链查，在一轮分组求值内只跑一次", 2, HostGen.V17)]
    public static class G6899
    {
        public static ModuleState State;
        public const string ContractId = "G6899.D7.2.mood-worker-child-enumeration-memo.v3";

        public const string ContractDescription =
            "本模块消除**三条**条目点名的成本（起三条）\n" +
            "  【一】（评级 T2，类型=问题）\n" +
            "  「MoodOffset 末段调用 def.Worker.MoodMultiplier(pawn)，若干 override 在其中做逐 pawn 枚举……\n" +
            "    同一 tick 内同一 worker 对同一 pawn 的枚举被重复执行多次（分组求值每轮各一次），无 memo。」\n" +
            "  【三】（评级 T3，类型=观察）\n" +
            "  「MoodOffset/OpinionOffset 内嵌 GetStatValue：每想法每次求值触达 stats 系统……同一 stat 对同一 pawn\n" +
            "    被重复求值多次」。本模块把 **1.7 上全部 9 个 `MoodOffset` 实现**（基类 + 8 个覆写）按\n" +
            "    **thought 实例**记忆化 ⇒ 每条想法的 MoodOffset 在一轮内只求值一次 ⇒ 其内的\n" +
            "    ThoughtNullified 五连查 + GetStatValue + Worker.MoodMultiplier **全部只发生一次**。\n" +
            "    该条点名方法 2 个（RimWorld.Thought::MoodOffset | RimWorld.Thought_SituationalSocial::OpinionOffset）\n" +
            "    ⇒ **两个都在这 9 个覆写里** ⇒ 全覆盖。\n" +
            "  【二】（评级 T1，类型=问题）\n" +
            "  「MoodOffset 每次求值都跑 ThoughtNullified 五链查证（trait/hediff/tale/precept/gene），\n" +
            "    除 hediff 百分比外无 pawn+def 级缓存」「该结果对固定 pawn+def 短时间内不变却在 TotalMoodOffset 内\n" +
            "    被重复求值(1+组数)次，且 Thought_Memory.MoodOffset 先调一次 ThoughtNullified、base.MoodOffset 内又调一次\n" +
            "    ——单次求值跑两遍五链查」「缓存粒度停在 hediffSet 层而非 pawn+def 层」。\n" +
            "什么（1.7 IL 实读，宿主 sha256 56399b61…60ccd21）\n" +
            "  · RimWorld.Thought::MoodOffset codeSize=... / 81 条：IL 取 def，IL callvirt\n" +
            "    RimWorld.ThoughtWorker::MoodMultiplier(pawn)  ← 点名的那个虚调用。\n" +
            "  · 6 个「逐集合枚举型」MoodMultiplier 覆写（Mathf.Min(stackLimit, 计数) 形态）\n" +
            "    Precept_ChildNotInGrowthVat(25/9)→ChildrenNotInGrowthVatCount(116/47)、\n" +
            "    Precept_ChildInGrowthVat(25/9)→ChildrenInGrowthVatCount(108/44)、\n" +
            "    ChildInGrowthVat(25/9)→ChildrenInGrowthVatCount(102/42)、\n" +
            "    YoungstersMoodBase(25/9)→ChildrenWithMoodInColony(246/79)、\n" +
            "    MyChildEnslaved(24/8)→ChildrenEnslavedCount(48/14)、\n" +
            "    BabySick(25/9)→BabiesSickCount(71/33)。\n" +
            "  · 重复的结构：ThoughtHandler::TotalMoodOffset(70/28) → GetDistinctMoodThoughtGroups →\n" +
            "    GetAllMoodThoughts（逐条 MoodOffset）→ 逐组 MoodOffsetOfGroup → GetMoodThoughts →\n" +
            "    **又**一次 GetAllMoodThoughts → 组内循环再一次 MoodOffset\n" +
            "    ⇒ 设分组数 G、想法数 N，同一 (worker,pawn) 的枚举在一轮里被跑 **G+2 次**（「分组求值每轮各一次」）。\n" +
            "  · 全程序集调用点普查（123,635 方法 / 560,435 调用点）显示「批量逐条求值」的根只有 5 个\n" +
            "    ThoughtHandler::TotalMoodOffset、ThoughtHandler::GetMoodThoughtsFor、\n" +
            "    NeedsCardUtility::DrawThoughtGroup、PawnNeedsUIUtility::GetThoughtGroupsInDisplayOrder、\n" +
            "    CaravanNeedsTabUtility::CustomMoodNeedTooltip（其余调用点都是单次求值，不构成重复）。\n" +
            "怎么\n" +
            "  · 「一轮」= **最外层**求值根的一次调用：进入即开轮（轮号 +1、记忆作废），退出即关轮（记忆清空）。\n" +
            "    ⚠ **1.7 的求值根会嵌套**（`TotalMoodOffset` 逐组调 `MoodOffsetOfGroup`；`TotalOpinionOffset` 逐组调\n" +
            "    `OpinionOffsetOfGroup`）⇒ **嵌套进入不清记忆**（内层是外层的子窗口，同一只读假设 ⇒ 记忆继续有效），\n" +
            "    只在最外层进入/退出时作废 ⇒ 同一 (worker,pawn)/(pawn,def)/thought 在**一轮聚合内只求值一次**。\n" +
            "    （订正：原实现「每次进入根都作废」⇒ 每组都清一遍 ⇒ 同一输入仍被重求值 (G+1) 次，收益远小于承诺。）\n" +
            "    ⚠ **关轮挂 `[HarmonyFinalizer]`（finally 语义，异常路径也必跑），不挂 postfix**\n" +
            "      Harmony 包装 = try{prefix; original; postfix} catch{记异常} finally{finalizer} ⇒ 原体抛异常时\n" +
            "      **postfix 不执行** ⇒ 若关轮靠 postfix，求值根一抛异常作用域就永久不闭合（「轮外每次重算」失效）。\n" +
            "      改挂 finalizer 后深度必配平；轮号在进入与退出各 +1 ⇒ 轮外一律读不到旧值。\n" +
            "  · 记忆键 = **(pawn 实例, worker 实例)**（两段都按引用相等）。命中 = 写 __result + return false ⇒ **跳掉原体，\n" +
            "    那一次子 pawn/关系枚举根本不发生**；未命中 = return true ⇒ 原体照跑。\n" +
            "  · Postfix 把**原体自己算出来的**乘数存进记忆（本模块从不参与运算 ⇒ 无数值误差）。\n" +
            "  · 【第三张记忆表】thought 家族（MoodOffset + OpinionOffset）：\n" +
            "    键 = **(实例, 被补丁方法的 MetadataToken)**（实例按引用相等，token 按精确相等）。\n" +
            "    ⚠ 键里**必须**带方法 token：基类 `Thought::MoodOffset` 与派生覆写**作用在同一实例上**\n" +
            "      （派生原体内部 `call base.MoodOffset`）⇒ 若只用实例作键，基类写入的「基类级值」与派生覆写\n" +
            "      写入的「覆写级值」会**同键共存**；派生原体若在基类返回后抛异常，派生后缀不跑 ⇒ 同键残留\n" +
            "      基类级值 ⇒ 回放的层级不对 ⇒ 取值错误（复核记录 L-7 ⇒ v3 改键）。\n" +
            "    挂载点 = 1.7 上**全部 9 个** `MoodOffset()` 实现（Thought 233/81、Thought_Memory 90/40、\n" +
            "    Thought_DecreeUnmet 95/33、Thought_Counselled 7/3、Thought_Situational_KillThirst 56/17、\n" +
            "    Thought_Situational_GeneticChemicalDependency 154/50、Thought_Situational_Recluse 35/11、\n" +
            "    Thought_Situational_Precept_SlavesInColony 25/9、Thought_PsychicHarmonizer 116/38）\n" +
            "    **＋全部 8 个** `OpinionOffset()` 实现（Thought_SituationalSocial 104/38、Thought_MemorySocial 53/19、\n" +
            "    Thought_MemorySocialCumulative 62/20、Thought_Incestuous 43/14、Thought_HardWorkerVsLazy 87/31、\n" +
            "    Thought_TeetotalerVsChemicalInterest 78/27、Thought_ChemicalInterestVsTeetotaler 103/32、\n" +
            "    Thought_Tale 145/50）⇒ 命中即跳原体 ⇒ **那一遍「整个求值」都不跑**（含其内的五链查 +\n" +
            "    GetStatValue + 乘数）。⚠ 拿不到方法身份（`__originalMethod` 为 null）时**不记忆**（安全退化 ⇒\n" +
            "    永不用错层级；探针读 `退化=` 计数）。\n" +
            "    轮内稳定性（逐个覆写核对）：读的都是 CurStage / moodPowerFactor / moodOffset / age / DurationTicks /\n" +
            "    hediff 严重度 / 基因表 / 奴隶计数 / Need.CurLevel / 想法链状态 ⇒ 轮内不变 ⇒ 回放值逐位相同。\n" +
            "    ⚠ 唯一差异：基类第一分支 `CurStage == null` 会 `Log.Error` 并返回 0f ⇒ 本模块把它也记忆化，\n" +
            "    同一轮内该错误从 (1+组数) 次降为 1 次（**只影响日志条数，返回值恒 0 ⇒ 数值零差异**）。\n" +
            "  · 1.7 IL 实读）：\n" +
            "    `ThoughtHandler::TotalOpinionOffset` → `GetDistinctSocialThoughtGroups`（内含 `GetSocialThoughts` +\n" +
            "    两两 `GroupsWith` + `RemoveAt`）→ 逐组 `OpinionOffsetOfGroup`；而 `OpinionOffsetOfGroup` 内\n" +
            "    **又**调一次 `GetSocialThoughts`（全量重扫）并对每个社交想法调**两次**\n" +
            "    `ISocialThought::OpinionOffset`（IL 与 IL）⇒ 同一 (pawn,def) 的五链查与同一想法的\n" +
            "    意见偏移在一轮里被重复求值 (1+组数) 次 ⇒ 把 8 个 OpinionOffset 实现也纳入同一张\n" +
            "    记忆表 ⇒ 收敛为 1 次（D7.2-021 点名的 `Thought_SituationalSocial::OpinionOffset` 在其中）。\n" +
            "  · 【第二条】五链查记忆：键 = **(pawn 实例, def 实例)**，挂在\n" +
            "    `RimWorld.ThoughtUtility::ThoughtNullified(Verse.Pawn,RimWorld.ThoughtDef)`（codeSize=68 / 38 条，静态）\n" +
            "    ⇒ 命中即跳原体 ⇒ **那一遍 trait/hediff/tale/precept/gene 五链查根本不跑**。\n" +
            "    1.7 IL 实读）：该方法 6 个链\n" +
            "    （NeverNullified / NullifyingTrait / NullifyingHediff / NullifyingTale / NullifyingPrecept / NullifyingGene）\n" +
            "    **全程只读**（无 stfld）；hediff 的 pct 段在 `Verse.HediffSet::ThoughtNullifyingHediff`：读 4 个 hediffSet 级\n" +
            "    缓存字段 + `GetFirstHediffOfDef` 全 hediff 扫描 + **`Rand::PushState` → `set_Seed` → `get_Value` →\n" +
            "    `Rand::PopState`（配对！）** ⇒ 固定种子掷点**不推进全局随机流** ⇒ 记忆化不改变随机流，回放值与原体逐位相同。\n" +
            "    求值根新增 2 个意见面：`ThoughtHandler::TotalOpinionOffset`(68/30) 与\n" +
            "    `ThoughtHandler::OpinionOffsetOfGroup`(301/107) —— 意见面与心情面同形（逐组重扫全部社交想法 ⇒\n" +
            "    同一 (pawn,def) 的五链查被重复求值 (1+组数) 次），D7.2-002 明写了\n" +
            "    `Thought_SituationalSocial::OpinionOffset` 那一侧 ⇒ 意见面也开轮。\n" +
            "  · ⚠ 键里**必须**带 worker 实例、不能只按 worker 的类槽：`ThoughtWorker_YoungstersMoodBase::MoodMultiplier`\n" +
            "    被 YoungstersHappy / YoungstersSad **两个子类共用**，而两者的 `MoodRange()` 返回值不同\n" +
            "    （归一 sha e9f4dd315f7f3119 vs fee448a5c5408470）⇒ 两个子类的乘数本不相等\n" +
            "    ⇒ 用类槽会把第二个子类的乘数回放成第一个的值（心情数值错误）。\n" +
            "等价性：一轮之内被记忆的输入（子女名单/Dead/MapHeld/发育期/容器、奴隶状态、hediff、地图自由殖民者\n" +
            "  名单、stackLimit、worker 实例自身的 def 与 MoodRange）游戏**没有写**；其余 4 个是 UI 读路径\n" +
            "  ⇒ 同一轮内同一 (pawn, worker 实例) 的乘数逐位相同，回放值 = 原体重算值。\n" +
            "  ⚠ **轮内状态写入的穷举核对（补证，针对「轮内不变」这一断言）**：\n" +
            "    ① 1.7 IL 实读\n" +
            "       轮内**唯一**的状态写入是\n" +
            "       `Thought_Situational::RecalculateState()`（写 `curStageIndex` 与 `reason`）\n" +
            "       它由 `SituationalThoughtHandler` 的三条路径触发：\n" +
            "       · `AppendMoodThoughts(List)`（`GetAllMoodThoughts` 内，**只在 thoughtsDirty 为真时**才调\n" +
            "         `UpdateAllMoodThoughts`，而后者**入口即把 thoughtsDirty 清零** ⇒ **一轮内至多一次**）；\n" +
            "       · `AppendMoodThoughts(ThoughtDef,List)`（**无条件**重算，但只经 `GetMoodThoughtsFor` 触发 ——\n" +
            "         `GetMoodThoughtsFor` 本身是本模块的**求值根**（自成一轮），且 `TotalMoodOffset` 的 IL\n" +
            "         实读**没有**调它 ⇒ 不会嵌在聚合轮内）；\n" +
            "       · `CheckRecalculateSocialThoughts`（意见面；由 `CachedSocialThoughts::lastRecalculationTick`\n" +
            "         **按 tick 节流** ⇒ 一轮内至多一次，且发生在该想法第一次求值**之前**）。\n" +
            "    ② 把 thoughtsDirty 置真的唯一入口是 `Notify_SituationalThoughtsDirty`；全程序集调用点普查\n" +
            "       （分母 123,635 方法 / 560,435 调用点）\n" +
            "       得 **13 处**，全部是游戏事件（HediffSet.AddDirect / Hediff.set_Severity / Pawn.DeSpawn /\n" +
            "       Pawn.SetFaction / TryStartMentalState / RecacheIdeoComponents / UpdateStyleDominanceThoughtIndex /\n" +
            "       Notify_PawnKilled / GainedOrLostDirectRelation / TraitSet.GainTrait / TraitSet.RemoveTrait /\n" +
            "       Notify_Reformed / RecordTale）⇒ **没有一处在聚合链内** ⇒ 该标志在轮内不会翻转。\n" +
            "    ③ 求值顺序：`GetAllMoodThoughts` 先在 IL 求值**记忆**想法的 MoodOffset，再在 IL 调 append；\n" +
            "       情境想法进入列表后由调用方逐条求值 ⇒ **任何一次重算都发生在该想法第一次求值之前**。\n" +
            "    ⇒ 结论：一轮内被记忆的每一项输入都恒定 ⇒ 回放值与原体重算值**逐位相同**。\n" +
            "    ⚠ 残留风险（写明）：若某个 mod 的 `Thought_Situational::CurrentStateInternal()` 依赖「聚合过程中会变的量」\n" +
            "    （原版 1.7 无此路径），则该想法的回放值可能落后一态 ⇒ 差异最多持续**一轮**（下一轮记忆清空后恢复原版）。\n" +
            "行为差异面：回放的是原体算出的那个 float ⇒ 无数值误差。唯一差别是「一轮之内」输入发生变化\n" +
            "  （子女同一次求值中途死亡/被奴役/进保育舱、殖民地人员中途进出）时，本轮后续求值沿用本轮首次\n" +
            "  求值结果，下一轮即恢复原版 ⇒ 差异最多持续一轮，只影响该 pawn 的心情乘数与相关标签文字。\n" +
            "  不写任何游戏字段、不改控制流、不动 RNG 流、不影响存档。\n" +
            "覆盖边界：点名的 2 条路径同属一条链（Thought::MoodOffset 是调用方，ChildrenNotInGrowthVatCount\n" +
            "  是枚举本体），本模块挂在两者之间的 MoodMultiplier 上 ⇒ 该链上的重复枚举被消除；\n" +
            "  「其余覆写约 9 处……逐集合枚举型覆写」一句经 1.7 全量实读 ⇒ 6 个枚举型全挂，\n" +
            "  另 4 个（基类 / RecentConquest / PyromaniacNearFlames（火力格扫描，非子 pawn 关系枚举）/ CubeSculptures）\n" +
            "  经 IL 实读不是枚举型 ⇒ 不在本条点名面内，刻意不挂。\n" +
            "  ⚠ 覆盖的**精确边界**（不要读成「所有重复都没了」）：\n" +
            "  ① **聚合面**（ThoughtHandler::TotalMoodOffset，即点名的「分组求值每轮各一次」）：\n" +
            "     一轮内同一 (pawn, worker 实例) 的枚举 **G+2 次 → 1 次** ⇒ 完全消除。\n" +
            "  ② **UI 面**（DrawThoughtGroup / GetThoughtGroupsInDisplayOrder / CustomMoodNeedTooltip）：\n" +
            "     这三个是**按分组逐个调用**的（每组一次调用）⇒ 每次调用自成一轮 ⇒ **轮间不复用** ⇒\n" +
            "     **跨分组的「同一想法重算」不消除**（同一想法在第 k 组的那次调用里仍会被重算一次）。\n" +
            "     轮内真正被消除的是**标签链那一份**：1.7 IL 实读 `DrawThoughtGroup`内\n" +
            "     `Thought::get_LabelCap`（IL）→ `PostProcessLabel` → `MoodMultiplier(pawn)` 会把同一\n" +
            "     (pawn,worker) 的子 pawn 枚举**再跑一遍**，而该想法的 `MoodOffset` 在同一次调用内刚跑过 ⇒\n" +
            "     本模块的 worker 记忆把这次重复消掉（UI 面上每个组标签 1 次枚举）。\n" +
            "  ③ 标签生成链 ThoughtWorker_X::PostProcessLabel → MoodMultiplier：**发生在轮内的那部分会被记忆**\n" +
            "     （分组去重的 GroupsWith→get_LabelCap 就在轮内），**轮外的那部分照旧**（不回归、无收益）。\n" +
            "  ④ **未覆盖**：ThoughtWorker_RelatedChildMoodBase::CurrentStateInternal → ChildrenWithMoodInColony\n" +
            "     （情境想法「当前状态」链，同形枚举但不经 MoodMultiplier ⇒ 本模块不挂）；\n" +
            "     以及单次求值点（MentalBreaker/Counsel/IndividualThoughtToAdd/MoteMaker/get_Icon 等）—— 本就只算一次。\n" +
            "安全阀：**三个前缀**（MoodMultiplier / ThoughtNullified / MoodOffset·OpinionOffset 前缀）的任何异常 ⇒\n" +
            "  catch ⇒ **return true ⇒ 原体照跑**（绝不吐 default 错值）**同时 `Gate.Block`\n" +
            "  ⇒ 本模块被永久停用并给 owner 发停用信（成本复现）** —— owner 须知：模块清单页会显示「已禁用」。\n" +
            "  **三个后缀与两个作用域钩子**的异常**只计数不 Block**（后缀只写记忆表、作用域钩子只动轮号与深度，\n" +
            "  都不改变原体返回值 ⇒ 无需停用模块）。\n" +
            "  记忆只在轮内有效，轮外每次重算；每个求值根进入时记忆整体作废、退出时（finalizer）再作废一次\n" +
            "  ⇒ 跨轮绝不复用（含求值根抛异常的情形：finalizer 必跑 ⇒ 作用域必闭合）。\n" +
            "⚠ 两条已知的**失效路径**（都不改变任何数值，只是收益消失，必须让 owner 知道）：\n" +
            "  ① **非主线程 / 审计模式**：`Gate.CanUse` 要求 `Thread.CurrentThread.ManagedThreadId == Gate.MainId`\n" +
            "     且不在审计态 ⇒ 若聚合求值发生在非主线程（1.7 的心情聚合与 UI 读路径都在主线程，正常不会），\n" +
            "     本模块**静默失效**：前缀一律放行 ⇒ 原体照跑 ⇒ 无收益、无危害、无报错。\n" +
            "  ② **finalizer 未跑 ⇒ 轮外可能读到旧值**：关轮挂 `[HarmonyFinalizer]`（finally 语义，正常返回与\n" +
            "     抛异常路径都必跑）⇒ 唯一能让它不跑的情形是**进程被强杀 / AppDomain 卸载**（此时静态记忆表\n" +
            "     随进程一起消失 ⇒ 不存在跨进程的陈旧值）；若模块在轮内被 `Gate.Block` 停用，后续 `CanUse` 为\n" +
            "     false ⇒ 前缀一律放行 ⇒ 记忆不再被读 ⇒ 行为回到原版。\n" +
            "  前缀形参一律用**位置名 __0**（Harmony 按形参名绑定：1.7 宿主形参名实测为 `p`，按名写 `pawn` 会\n" +
            "  在挂载时报 Parameter \"pawn\" not found ⇒ 位置名与宿主改名无关）。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 触发条件是「同一 (worker,pawn) 在同一轮内被求值多次」，\n" +
            "  该重复由 IL 结构（G+2 次）直接证明，不依赖任何节奏常量 ⇒ 无静默空转可能。\n" +
            "失败生效门：31 个挂载点的 codeSize/指令数/关键调用数任一不符 ⇒ Validate() 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **三条已修复 + 一条部分覆盖**：\n" +
            "  ⓪ **D7.2#00005**（D7.2-001，T1）—— **部分覆盖 ⇒ 不记「已修复」，\n" +
            "     记「部分覆盖」**：该条点名方法 6 个（TotalMoodOffset / GetDistinctMoodThoughtGroups /\n" +
            "     MoodOffsetOfGroup / GetAllMoodThoughts / ThoughtNullified / GetMoodThoughts），本模块覆盖其中 5 个\n" +
            "     （「重复求值 MoodOffset」那条链全部消除）；**未覆盖**的是 `GetDistinctMoodThoughtGroups` 的\n" +
            "     **O(N²) 两两 GroupsWith 去重** ——\n" +
            "     【部分覆盖的理由 · 行为差异面（三条同时成立）】\n" +
            "     ① 未被消除的那部分所列成本，指名到方法：RimWorld.ThoughtHandler::GetDistinctMoodThoughtGroups()\n" +
            "        的**两两 `GroupsWith` 虚调用去重**（1.7 IL：O(N²) 次 callvirt GroupsWith + List::RemoveAt 搬移）。\n" +
            "     ② 消除它只能改成 O(N) 分组，而**分组等价键无法安全构造**：1.7 上 `GroupsWith` 共 **9 个实现**\n" +
            "        （1.7 IL 全量实读），\n" +
            "        判据各不相同 ——\n" +
            "        · 基类 `Thought::GroupsWith` =「同 def 且（同 CurStageIndex 或 def.stagesStack）」；\n" +
            "        · `Thought_Memory::GroupsWith` =「other 是 Thought_Memory 且 基类成立 且（同 otherPawn 或\n" +
            "          **LabelCap 字符串相等**）」；\n" +
            "        · `Thought_MemorySocial::GroupsWith` =「Thought_Memory 判据 且 **otherPawn 相等**」；\n" +
            "        · `Thought_SituationalSocial::GroupsWith` =「基类成立 且 **otherPawn 相等**」；\n" +
            "        · `Thought_PsychicRitualGuilt::GroupsWith` =「Thought_Memory 判据 且 **ritualDef 相等**」；\n" +
            "        · `Thought_PsychicHarmonizer::GroupsWith` =「**harmonizer 实例相等** 且 Thought_Memory 判据」；\n" +
            "        · `Thought_IdeoMissingBuilding::GroupsWith` =「**demand 相等**」；\n" +
            "        · `Thought_IdeoDisrespectedBuilding::GroupsWith` =「**demand 相等** 且 非 QuestLodger」；\n" +
            "        · `Thought_IdeoRoleEmpty::GroupsWith` =「**Role 相等**」。\n" +
            "        ⚠ 关键：三个 Ideo 覆写比的是 **demand / Role**（**不是 def**）⇒ 两个**不同 def** 的想法仍可同组\n" +
            "        ⇒ 分组等价键无法由 def 推出；`Thought_Memory` 比的是 **LabelCap 字符串**（运行时文本）⇒ 更推不出\n" +
            "        ⇒ 任何 O(N) 改写都会漏判 ⇒ 本条记为部分覆盖（行为风险 HIGH）。\n" +
            "        ⇒ 任何漏判都会让**本应同组的两个想法被拆开、或本该分开的两组被合并**。\n" +
            "     ③ 不可接受的依据（玩家可见后果，不是「性能会退化」）：**组数变化 ⇒ 心情数值变化** ——\n" +
            "        `MoodOffsetOfGroup` 的返回值是「加权合计 ×（合计 / 组内条数）」，组数一变，玩家看到的\n" +
            "        心情偏移与心情面板里的**想法分组显示**就与原版不同。\n" +
            "  ① **D7.2#00025**（D7.2-021，T3，类型=观察）：\n" +
            "     点名方法 2 个：`RimWorld.Thought::MoodOffset()` | `RimWorld.Thought_SituationalSocial::OpinionOffset()`\n" +
            "     ⇒ 前者在 9 个 `MoodOffset()` 实现里、后者在 8 个 `OpinionOffset()` 实现里（两个面\n" +
            "     **共用同一张记忆表**，键 = (实例, 方法 token)）⇒ **全覆盖** ⇒ 记「已修复」。\n" +
            "  ② **D7.2#00035**（D7.2-031，T2，类型=问题）：\n" +
            "     点名方法 2 个：RimWorld.Thought::MoodOffset() | RimWorld.ThoughtWorker_Precept_ChildNotInGrowthVat::ChildrenNotInGrowthVatCount()\n" +
            "     两条同属一条成本链：Thought::MoodOffset → ThoughtWorker::MoodMultiplier → ChildrenNotInGrowthVatCount → 遍历子女。\n" +
            "     本模块挂在链中间的 MoodMultiplier 上：命中即跳原体 ⇒ 链尾的「遍历 pawn.relations 的全部子女」\n" +
            "     在**聚合面的一轮内**对同一 (pawn, worker 实例) 只发生 1 次（原版 G+2 次）⇒ 该链点名的成本被消除。\n" +
            "     同一机制同时覆盖「其余 MoodMultiplier 覆写……逐集合枚举型覆写」一句所指的 **6 个**同形覆写\n" +
            "     （本模块的 6 个枚举型挂载点**全部挂载**，已逐个实读核对）。\n" +
            "  ③ **D7.2#00006**（D7.2-002，T1）——\n" +
            "     点名的成本 = 「MoodOffset 每次求值都跑 ThoughtNullified 五链查证……该结果对固定 pawn+def 短时间内不变\n" +
            "     却在 TotalMoodOffset 内被重复求值(1+组数)次，且单次求值跑两遍五链查；缓存粒度停在 hediffSet 层而非 pawn+def 层」。\n" +
            "     本模块挂在五链查本体 `RimWorld.ThoughtUtility::ThoughtNullified(Verse.Pawn,RimWorld.ThoughtDef)` 上，\n" +
            "     键 = (pawn 实例, def 实例) ⇒ **点名缺的那个「pawn+def 级缓存」由本模块补上**：\n" +
            "       · 心情面（TotalMoodOffset 一轮内）：同一 (pawn,def) 的五链查 **(1+组数) 次 → 1 次**；\n" +
            "       · 单次求值「跑两遍」（Thought_Memory.MoodOffset 一次 + base.MoodOffset 一次）⇒ 第二遍命中记忆 ⇒ 只跑一遍；\n" +
            "       · 意见面（TotalOpinionOffset / OpinionOffsetOfGroup，同形结构）同样收敛。\n" +
            "     ⚠ 说明：该条标题含「**除** hediff 百分比外**无** pawn+def 级缓存」——该句是\n" +
            "       **对缓存现状的描述**（现存缓存只到 hediffSet 层），**不是**把 pct 段划出缺陷范围；即便按\n" +
            "       排除句处理（pct 段不算本条所列成本），本模块仍是**超集**（连 pct 段一起记忆化，且经 IL 证明\n" +
            "       `Rand::PushState/PopState` 配对 ⇒ 不改变全局随机流）⇒ 不影响判定。\n" +
            "【未覆盖路径（已逐条写明，不得被读成全覆盖）】\n" +
            "  ① ThoughtWorker_RelatedChildMoodBase::CurrentStateInternal → ChildrenWithMoodInColony：\n" +
            "     同形枚举，但不经 MoodMultiplier ⇒ 本模块不挂（情境想法「当前状态」链）。\n" +
            "  ② 标签生成链 ThoughtWorker_X::PostProcessLabel → MoodMultiplier(pawn)：**轮内**的那部分会被记忆，\n" +
            "     **轮外**（面板/提示单独取标签）照旧。\n" +
            "  ③ 单次求值点（MentalBreaker::RandomFinalStraw / CompAbilityEffect_Counsel::Apply /\n" +
            "     IndividualThoughtToAdd::get_LabelCap / MoteMaker::MakeMoodThoughtBubble / Thought::get_Icon /\n" +
            "     Thought_MemorySocial::get_VisibleInNeedsTab 等直接调用点中的其余各点）：本就只算一次。\n" +
            "  ④ 4 个非枚举型 MoodMultiplier 覆写（基类 / RecentConquest / PyromaniacNearFlames / CubeSculptures）。\n" +
            "  ⑤ UI 面按分组逐个调用 ⇒ 跨分组的重复不消除（每次调用自成一轮）。\n" +
            "【双向绑定】本模块**不**承载其它条目的成本；其挂载点为 6 个 worker 的 MoodMultiplier 覆写 +\n" +
            "  1 个五链查本体（ThoughtUtility::ThoughtNullified）+ **9 个 MoodOffset 实现** +\n" +
            "  **8 个 OpinionOffset 实现** +\n" +
            "  7 个求值根（ThoughtHandler::TotalMoodOffset /\n" +
            "  GetMoodThoughtsFor / TotalOpinionOffset / OpinionOffsetOfGroup、NeedsCardUtility::DrawThoughtGroup、\n" +
            "  PawnNeedsUIUtility::GetThoughtGroupsInDisplayOrder、CaravanNeedsTabUtility::CustomMoodNeedTooltip）＝ 31 个，\n" +
            "  与既有模块的挂载点是否相撞以冲突扫描实测为准。";

        // ── 1.7 指纹（宿主 sha256 56399b61…60ccd21）──
        // 6 个枚举型 worker 的 MoodMultiplier：指令数 / codeSize
        private static readonly int[] WkInsns = { 9, 9, 9, 9, 8, 9 };
        private static readonly int[] WkSizes = { 25, 25, 25, 25, 24, 25 };
        // 各自的计数方法：指令数 / codeSize
        private static readonly int[] CtInsns = { 47, 44, 42, 79, 14, 33 };
        private static readonly int[] CtSizes = { 116, 108, 102, 246, 48, 71 };
        private static readonly string[] WkTypes =
        {
            "RimWorld.ThoughtWorker_Precept_ChildNotInGrowthVat",
            "RimWorld.ThoughtWorker_Precept_ChildInGrowthVat",
            "RimWorld.ThoughtWorker_ChildInGrowthVat",
            "RimWorld.ThoughtWorker_YoungstersMoodBase",
            "RimWorld.ThoughtWorker_MyChildEnslaved",
            "RimWorld.ThoughtWorker_BabySick"
        };
        private static readonly string[] WkCounts =
        {
            "ChildrenNotInGrowthVatCount", "ChildrenInGrowthVatCount", "ChildrenInGrowthVatCount",
            "ChildrenWithMoodInColony", "ChildrenEnslavedCount", "BabiesSickCount"
        };
        // 7 个「求值根」：类型全名 + 方法名 + 指令数 + codeSize
        //   0-4 = 心情面（TotalMoodOffset / GetMoodThoughtsFor / DrawThoughtGroup /
        //           GetThoughtGroupsInDisplayOrder / CustomMoodNeedTooltip）
        
        
        private static readonly string[] RootTypes =
        {
            "RimWorld.ThoughtHandler",
            "RimWorld.ThoughtHandler",
            "RimWorld.NeedsCardUtility",
            "RimWorld.PawnNeedsUIUtility",
            "RimWorld.Planet.CaravanNeedsTabUtility",
            "RimWorld.ThoughtHandler",
            "RimWorld.ThoughtHandler"
        };
        private static readonly string[] RootNames =
        {
            "TotalMoodOffset", "GetMoodThoughtsFor", "DrawThoughtGroup",
            "GetThoughtGroupsInDisplayOrder", "CustomMoodNeedTooltip",
            "TotalOpinionOffset", "OpinionOffsetOfGroup"
        };
        private static readonly int[] RootInsns = { 28, 38, 444, 67, 81, 30, 107 };
        private static readonly int[] RootSizes = { 70, 94, 1366, 181, 229, 68, 301 };

        
        
        
        //   NullifyingHediff / NullifyingTale / NullifyingPrecept / NullifyingGene），**全程只读**。
        private const int NullifiedCodeSize = 68;
        private const int NullifiedInsns = 38;
        private static MethodInfo s_nullified;

        
        
        
        //   键 = **thought 实例**（引用相等）：实例决定派发到哪个覆写 ⇒ 一张表即可覆盖 9 个覆写。
        //   轮内稳定性（逐个覆写核对）：读的都是 CurStage / moodPowerFactor / moodOffset / age /
        //   DurationTicks / hediff 严重度 / 基因表 / 奴隶计数 / Need.CurLevel / 想法链状态
        //   ⇒ 轮内（一次聚合求值）都不变 ⇒ 回放值与原体重算值逐位相同。
        private static readonly string[] MoTypes =
        {
            "RimWorld.Thought",
            "RimWorld.Thought_Memory",
            "RimWorld.Thought_DecreeUnmet",
            "RimWorld.Thought_Counselled",
            "RimWorld.Thought_Situational_KillThirst",
            "RimWorld.Thought_Situational_GeneticChemicalDependency",
            "RimWorld.Thought_Situational_Recluse",
            "RimWorld.Thought_Situational_Precept_SlavesInColony",
            "RimWorld.Thought_PsychicHarmonizer"
        };
        private static readonly int[] MoSizes = { 233, 90, 95, 7, 56, 154, 35, 25, 116 };
        private static readonly int[] MoInsns = { 81, 40, 33, 3, 17, 50, 11, 9, 38 };
        private static MethodInfo[] s_mo = new MethodInfo[9];
        
        
        //     原文写明「更对主客体双 pawn 各取一次 GetStatValue」⇒ 意见面同样要记忆化）
        private static readonly string[] OpTypes =
        {
            "RimWorld.Thought_SituationalSocial",
            "RimWorld.Thought_MemorySocial",
            "RimWorld.Thought_MemorySocialCumulative",
            "RimWorld.Thought_Incestuous",
            "RimWorld.Thought_HardWorkerVsLazy",
            "RimWorld.Thought_TeetotalerVsChemicalInterest",
            "RimWorld.Thought_ChemicalInterestVsTeetotaler",
            "RimWorld.Thought_Tale"
        };
        private static readonly int[] OpSizes = { 104, 53, 62, 43, 87, 78, 103, 145 };
        private static readonly int[] OpInsns = { 38, 19, 20, 14, 31, 27, 32, 50 };
        private static MethodInfo[] s_op = new MethodInfo[8];

        private const string Synthetic = "_G6899_SYNTHETIC_zzz";

        // ── 记忆 ────────────────────────────────────────────────────────────
        private struct MemoSlot { public int Pass; public float Value; }

        /// <summary>
        /// 记忆键 = **(pawn 实例, worker 实例)**，两段都用**引用相等**。
        
        ///    Verse.Pawn::Equals(Pawn) 是 override（判据 =「同 def.defName 且同 thingIDNumber」，46 B / 16 条）、
        ///    Verse.Thing::GetHashCode 也是 override（返回 thingIDNumber，23 B / 10 条）
        ///    ⇒ 默认比较器每次查表要走**两个虚调用 + 两次字段解引用**，且 def 为 null 时会抛 NRE。
        
        ///    `ThoughtWorker_YoungstersMoodBase::MoodMultiplier` 是**抽象基类上的具体覆写**，被
        ///    `ThoughtWorker_YoungstersHappy` 与 `ThoughtWorker_YoungstersSad` **两个子类共用**
        ///    （元数据对照：两者的基类都是 YoungstersMoodBase；两者的 `MoodRange()` 归一 sha 不同
        ///      = e9f4dd315f7f3119 vs fee448a5c5408470 ⇒ 返回的 FloatRange 不同）
        ///    而基类的 `ChildrenWithMoodInColony` 调的是**虚** `MoodRange()` ⇒ 两个子类的乘数**本不相等**。
        ///    ⇒ 若键只用「worker 类的槽」，同轮内第二个子类的乘数会被回放成第一个的值（心情数值错误）。
        ///    ⇒ 键改为 (pawn 实例, worker 实例) 后：每个 ThoughtDef 一个 worker 实例（ThoughtDef.Worker 懒创建并缓存），
        ///    两个子类是两个实例 ⇒ 键天然分开 ⇒ 语义回到「同一个 (pawn, def) 的同一个乘数」。
        /// </summary>
        private struct MemoKey
        {
            public Pawn Pawn;
            public ThoughtWorker Worker;
        }

        private sealed class MemoKeyComparer : IEqualityComparer<MemoKey>
        {
            public bool Equals(MemoKey a, MemoKey b)
            {
                return ReferenceEquals(a.Pawn, b.Pawn) && ReferenceEquals(a.Worker, b.Worker);
            }
            public int GetHashCode(MemoKey k)
            {
                int h = k.Pawn == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Pawn);
                int w = k.Worker == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Worker);
                return h * 31 + w;
            }
        }

        private static readonly Dictionary<MemoKey, MemoSlot> s_cache =
            new Dictionary<MemoKey, MemoSlot>(new MemoKeyComparer());

        
        /// <summary>键 = (pawn 实例, def 实例)，两段都按引用相等（def 是单例，引用相等即「同一个 def」）。</summary>
        private struct NullifiedKey
        {
            public Pawn Pawn;
            public ThoughtDef Def;
        }

        private sealed class NullifiedKeyComparer : IEqualityComparer<NullifiedKey>
        {
            public bool Equals(NullifiedKey a, NullifiedKey b)
            {
                return ReferenceEquals(a.Pawn, b.Pawn) && ReferenceEquals(a.Def, b.Def);
            }
            public int GetHashCode(NullifiedKey k)
            {
                int h = k.Pawn == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Pawn);
                int d = k.Def == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Def);
                return h * 31 + d;
            }
        }

        private static readonly Dictionary<NullifiedKey, MemoSlot> s_nullCache =
            new Dictionary<NullifiedKey, MemoSlot>(new NullifiedKeyComparer());

        
        private sealed class ThoughtRefComparer : IEqualityComparer<Thought>
        {
            public bool Equals(Thought a, Thought b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Thought t)
            {
                return t == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t);
            }
        }

        /// <summary>
        /// thought 家族（`MoodOffset` / `OpinionOffset`）的记忆键 = **(实例, 被补丁方法的 MetadataToken)**。
        /// 为什么要带方法 token：基类 `Thought::MoodOffset` 与 8 个派生覆写**作用在同一实例上**
        /// （派生原体内部 `call base.MoodOffset`）⇒ 若只用实例作键，基类写入的「基类级值」会与派生覆写写入的
        /// 「覆写级值」**同键共存**；派生原体若在基类返回后抛异常，派生 postfix 不跑 ⇒ 同键残留基类级值
        /// ⇒ 后续回放的值层级不对（两轮复核 L-7）。
        /// 拿不到方法身份（`__originalMethod` 为 null）时**不记忆**（安全退化 ⇒ 永不用错层级）。
        /// </summary>
        private struct InstKey
        {
            public object Instance;
            public int Method;
        }

        private sealed class InstKeyComparer : IEqualityComparer<InstKey>
        {
            public bool Equals(InstKey a, InstKey b)
            {
                return ReferenceEquals(a.Instance, b.Instance) && a.Method == b.Method;
            }
            public int GetHashCode(InstKey k)
            {
                int i = k.Instance == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Instance);
                return i * 31 + k.Method;
            }
        }

        private static readonly Dictionary<InstKey, MemoSlot> s_instCache =
            new Dictionary<InstKey, MemoSlot>(new InstKeyComparer());
        private static long instServed, instHits, instMisses, instGuarded, instCaptured;
        private static int s_depth;      // 求值根嵌套深度
        private static int s_pass;       // 轮号：每进一个求值根 +1（记忆作废）
        private static long served, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(374)，打点见 WorkerPrefix/NullifiedPrefix/InstPrefix 三核心前缀（Hook 委托至此，不重复计）（Probe.S2SlotsReady 门控）。
        private const int Slot = 371;
        private static long nullServed, nullHits, nullMisses;

        private static MethodInfo[] s_wk = new MethodInfo[6];
        private static MethodInfo[] s_ct = new MethodInfo[6];
        private static MethodInfo[] s_root = new MethodInfo[7];
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            for (int i = 0; i < WkTypes.Length; i++)
            {
                Type t = AccessTools.TypeByName(WkTypes[i]);
                if (t == null) continue;
                MethodInfo m = AccessTools.Method(t, "MoodMultiplier", new Type[] { typeof(Pawn) });
                if (m == null || m.DeclaringType != t) continue;   // 必须就是本类自己声明的覆写
                s_wk[i] = m;
                MethodInfo c = AccessTools.Method(t, WkCounts[i], new Type[] { typeof(Pawn) });
                if (c == null || c.DeclaringType != t) continue;
                s_ct[i] = c;
            }
            for (int i = 0; i < RootTypes.Length; i++)
            {
                Type t = AccessTools.TypeByName(RootTypes[i]);
                if (t == null) continue;
                MethodInfo m = null;
                switch (i)
                {
                    case 0: m = AccessTools.Method(t, RootNames[i], Type.EmptyTypes); break;
                    case 1: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(ThoughtDef), typeof(List<Thought>) }); break;
                    case 2: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(UnityEngine.Rect), typeof(Thought), typeof(Pawn) }); break;
                    case 3: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(Need_Mood), typeof(List<Thought>) }); break;
                    case 4: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(Need_Mood) }); break;
                    case 5: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(Pawn) }); break;
                    case 6: m = AccessTools.Method(t, RootNames[i], new Type[] { typeof(ISocialThought), typeof(Pawn) }); break;
                }
                if (m == null || m.DeclaringType != t) continue;
                s_root[i] = m;
            }
            {
                
                Type tu = AccessTools.TypeByName("RimWorld.ThoughtUtility");
                if (tu != null)
                {
                    MethodInfo mn = AccessTools.Method(tu, "ThoughtNullified",
                        new Type[] { typeof(Pawn), typeof(ThoughtDef) });
                    if (mn != null && mn.IsStatic) s_nullified = mn;
                }
            }
            
            for (int i = 0; i < MoTypes.Length; i++)
            {
                Type t = AccessTools.TypeByName(MoTypes[i]);
                if (t == null) continue;
                MethodInfo m = AccessTools.Method(t, "MoodOffset", Type.EmptyTypes);
                if (m == null || m.DeclaringType != t) continue;   // 必须就是本类自己声明的覆写
                s_mo[i] = m;
            }
            
            for (int i = 0; i < OpTypes.Length; i++)
            {
                Type t = AccessTools.TypeByName(OpTypes[i]);
                if (t == null) continue;
                MethodInfo m = AccessTools.Method(t, "OpinionOffset", Type.EmptyTypes);
                if (m == null || m.DeclaringType != t) continue;
                s_op[i] = m;
            }
        }

        // ── Targets：23 个挂载点（6 worker 乘数 + 1 五链查 + 9 MoodOffset 实现 + 7 求值根）──
        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            for (int i = 0; i < s_wk.Length; i++) if (s_wk[i] != null) list.Add(s_wk[i]);
            if (s_nullified != null) list.Add(s_nullified);
            for (int i = 0; i < s_mo.Length; i++) if (s_mo[i] != null) list.Add(s_mo[i]);
            for (int i = 0; i < s_op.Length; i++) if (s_op[i] != null) list.Add(s_op[i]);
            for (int i = 0; i < s_root.Length; i++) if (s_root[i] != null) list.Add(s_root[i]);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            for (int i = 0; i < s_wk.Length; i++)
            {
                if (s_wk[i] == null) continue;
                harmony.Patch(s_wk[i], prefix: P(nameof(WorkerPrefixHook)), postfix: P(nameof(WorkerPostfixHook)));
            }
            if (s_nullified != null)
                harmony.Patch(s_nullified, prefix: P(nameof(NullifiedPrefix)), postfix: P(nameof(NullifiedPostfix)));
            for (int i = 0; i < s_mo.Length; i++)
            {
                if (s_mo[i] == null) continue;
                harmony.Patch(s_mo[i], prefix: P(nameof(MoodOffsetPrefix)), postfix: P(nameof(MoodOffsetPostfix)));
            }
            for (int i = 0; i < s_op.Length; i++)
            {
                if (s_op[i] == null) continue;
                harmony.Patch(s_op[i], prefix: P(nameof(OpinionOffsetPrefix)), postfix: P(nameof(OpinionOffsetPostfix)));
            }
            for (int i = 0; i < s_root.Length; i++)
            {
                if (s_root[i] == null) continue;
                harmony.Patch(s_root[i], prefix: P(nameof(ScopePrefix)), finalizer: P(nameof(ScopeFinalizer)));
            }
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G6899).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ── 求值根：开轮 / 关轮 ─────────────────────────────────────────────
        
        //   Harmony 的包装是 `try { prefix; original; postfix } catch { 记异常 } finally { finalizer }`
        
        //   ⇒ 若关轮挂在 postfix 上，求值根一抛异常，作用域就**永久不闭合** ⇒
        //     「轮外每次重算」这条安全阀失效（轮外也会吃到上一轮的旧值）。
        //   ⇒ 关轮改挂 finalizer（finally 语义，**异常路径也必跑**），并让 postfix 不参与深度记账。
        //   ⇒ 深度用 finalizer 配平：进入 ++、退出 --（finalizer 必到 ⇒ 深度不会卡住）。
        private static bool ScopePrefix(out bool __state)
        {
            __state = false;
            try
            {
                if (!Gate.CanUse(State)) return true;

                //   1.7 的求值根**会嵌套**：`TotalMoodOffset`（根）内部逐组调 `MoodOffsetOfGroup`（也是根），
                //   `TotalOpinionOffset`（根）内部同样逐组调 `OpinionOffsetOfGroup`（也是根）。
                //   ⇒ 若每次进入根都作废记忆，**每一组都会把上一组的记忆清空**，
                //     同一 (pawn,worker)/(pawn,def)/thought 在一轮聚合里仍会被重新求值 (G+1) 次
                //     （原版 G+2 次）⇒ 收益只剩「组内那一遍」，**远小于**合同承诺的「每轮 1 次」。
                //   ⇒ 改为：**嵌套进入不清记忆**（内层是外层的子窗口，同一只读假设 ⇒ 记忆继续有效），
                //     只在最外层进入时作废。
                if (s_depth == 0)
                {
                    s_pass++;
                    s_cache.Clear();
                    s_nullCache.Clear();
                    s_instCache.Clear();
                }
                s_depth++;
                __state = true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6899", e); faults++; }
            return true;
        }

        /// <summary>关轮（finalizer：正常返回与抛异常**都会**执行）。</summary>
        private static void ScopeFinalizer(Exception __exception, bool __state)
        {
            try
            {
                // 仅配平本次前缀真正进入的那一次；守卫拒绝的根不在主线程轮内，不配平主线程深度
                if (!__state) return;
                if (s_depth > 0) s_depth--;
                // 最外层退出 ⇒ 作废本轮记忆（轮外一律重算）
                if (s_depth <= 0)
                {
                    s_depth = 0;
                    s_pass++;
                    s_cache.Clear();
                    s_nullCache.Clear();
                    s_instCache.Clear();
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6899", e); faults++; }
        }

        // ── worker 乘数：命中即跳原体（枚举不发生）───────────────────────────
        /// <summary>
        /// 键 = (pawn 实例, worker 实例)。⚠ worker 实例**不能**用「声明类」代替：
        /// `ThoughtWorker_YoungstersMoodBase::MoodMultiplier` 被 YoungstersHappy / YoungstersSad 两个子类共用，
        /// 而两者的 `MoodRange()` 不同 ⇒ 同一 (pawn, 声明类) 的两个子类乘数**本不相等**。
        /// </summary>
        private static bool WorkerPrefix(Pawn pawn, ThoughtWorker worker, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                served++;
                if (s_depth <= 0 || pawn == null || worker == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                MemoSlot s;
                MemoKey key = new MemoKey { Pawn = pawn, Worker = worker };
                if (s_cache.TryGetValue(key, out s) && s.Pass == s_pass)
                {
                    __result = s.Value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;              // 命中 ⇒ 跳原体 ⇒ 本次枚举不发生
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;                   // 未命中 ⇒ 原体照跑
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6899.MoodMultiplier/" + Gate.Desc(e));
                return true;                   // ⛔ 原样放行
            }
        }

        private static void WorkerPostfix(Pawn pawn, ThoughtWorker worker, ref float __result, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                if (s_depth <= 0 || pawn == null || worker == null) return;
                // 前缀命中时原体被跳过，postfix 仍会跑，读到的 __result 就是前缀回放的那个值 ⇒ 覆写无害。
                MemoKey key = new MemoKey { Pawn = pawn, Worker = worker };
                s_cache[key] = new MemoSlot { Pass = s_pass, Value = __result };
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6899", e); faults++; }
        }

        // 前缀/后缀（6 个挂载点共用同一对）
        // ⚠ 形参名：Harmony **按名字**绑定前缀形参。1.7 真程序集实测宿主形参名是 `p`
        //   （探针回显：Parameter "pawn" not found in virtual System.Single
        //    RimWorld.ThoughtWorker_Precept_ChildNotInGrowthVat::MoodMultiplier(Verse.Pawn p)）
        //   ⇒ 用**位置名 __0**（Harmony 2.x 位置绑定），宿主改名也不会失配。
        // ⚠ `__instance` 声明为共同基类 RimWorld.ThoughtWorker（6 个挂载点都派生自它）⇒ 拿到的是**真实实例**，
        //   记忆键因此能区分「共用同一覆写的两个子类」。
        private static bool WorkerPrefixHook(Pawn __0, ref float __result, ThoughtWorker __instance)
        {
            return WorkerPrefix(__0, __instance, ref __result);
        }
        private static void WorkerPostfixHook(Pawn __0, ref float __result, ThoughtWorker __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            WorkerPostfix(__0, __instance, ref __result, __runOriginal);
        }

        
        //   键 = (pawn 实例, def 实例)；命中 = 写 __result + return false ⇒ 五链查一次都不跑。
        
        //     `ThoughtNullified` 的 6 个链（NeverNullified / NullifyingTrait / NullifyingHediff /
        
        //     hediff 的 pct 段在 `Verse.HediffSet::ThoughtNullifyingHediff` 里：
        //     读 4 个 hediffSet 级缓存字段 + `GetFirstHediffOfDef` 全 hediff 扫描 +
        //     **`Rand::PushState` → `set_Seed` → `get_Value` → `Rand::PopState`（配对！）**
        //     ⇒ 固定种子掷点**不推进全局随机流**（PushState/PopState 恢复原状态）
        //     ⇒ 记忆化**不改变全局随机流**，回放值与原体重算值逐位相同。
        private static bool NullifiedPrefix(Pawn __0, ThoughtDef __1, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                nullServed++;
                if (s_depth <= 0 || __0 == null || __1 == null) { if (meter) ModuleProbe.Miss(Slot); nullMisses++; return true; }
                MemoSlot s;
                NullifiedKey key = new NullifiedKey { Pawn = __0, Def = __1 };
                if (s_nullCache.TryGetValue(key, out s) && s.Pass == s_pass)
                {
                    __result = s.Value != 0f;
                    if (meter) ModuleProbe.Hit(Slot);
                    nullHits++;
                    return false;              // 命中 ⇒ 跳原体 ⇒ 五链查不发生
                }
                if (meter) ModuleProbe.Miss(Slot);
                nullMisses++;
                return true;                   // 未命中 ⇒ 原体照跑
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6899.ThoughtNullified/" + Gate.Desc(e));
                return true;                   // ⛔ 原样放行
            }
        }

        private static void NullifiedPostfix(Pawn __0, ThoughtDef __1, ref bool __result, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                if (s_depth <= 0 || __0 == null || __1 == null) return;
                NullifiedKey key = new NullifiedKey { Pawn = __0, Def = __1 };
                s_nullCache[key] = new MemoSlot { Pass = s_pass, Value = (__result ? 1f : 0f) };
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6899", e); faults++; }
        }

        
        //   命中 = 写 __result + return false ⇒ 那一遍「整个 MoodOffset 求值」都不跑
        //   （含基类里的 ThoughtNullified 五连查 + GetStatValue + Worker.MoodMultiplier）。
        //   ⚠ 行为差异（只影响日志条数，不影响任何数值）：基类第一分支 `CurStage == null` 时会 `Log.Error`
        //     并返回 0f；本模块把它也记忆化 ⇒ 同一轮内该错误从 (1+组数) 次降为 1 次。
        //     该分支的**返回值恒为 0**，与记忆回放的值逐位相同 ⇒ 数值零差异。
        private static bool MoodOffsetPrefix(Thought __instance, ref float __result, MethodInfo __originalMethod)
        {
            return InstPrefix(__instance, ref __result, __originalMethod, "MoodOffset");
        }

        private static void MoodOffsetPostfix(Thought __instance, ref float __result, MethodInfo __originalMethod, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            InstPostfix(__instance, ref __result, __originalMethod, "MoodOffset", __runOriginal);
        }

        
        private static bool OpinionOffsetPrefix(Thought __instance, ref float __result, MethodInfo __originalMethod)
        {
            return InstPrefix(__instance, ref __result, __originalMethod, "OpinionOffset");
        }

        private static void OpinionOffsetPostfix(Thought __instance, ref float __result, MethodInfo __originalMethod, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            InstPostfix(__instance, ref __result, __originalMethod, "OpinionOffset", __runOriginal);
        }

        /// <summary>thought 家族记忆的通用前缀（键 = 实例 + 方法 token）。</summary>
        private static bool InstPrefix(object instance, ref float __result, MethodInfo original, string what)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                instServed++;
                if (s_depth <= 0 || instance == null) { if (meter) ModuleProbe.Miss(Slot); instMisses++; return true; }
                if (original == null) { if (meter) ModuleProbe.Fallback(Slot); instGuarded++; return true; }   // 拿不到方法身份 ⇒ 不记忆（安全退化）
                MemoSlot s;
                InstKey key = new InstKey { Instance = instance, Method = original.MetadataToken };
                if (s_instCache.TryGetValue(key, out s) && s.Pass == s_pass)
                {
                    __result = s.Value;
                    if (meter) ModuleProbe.Hit(Slot);
                    instHits++;
                    return false;              // 命中 ⇒ 跳原体 ⇒ 整个求值都不发生
                }
                if (meter) ModuleProbe.Miss(Slot);
                instMisses++;
                return true;                   // 未命中 ⇒ 原体照跑
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6899." + what + "/" + Gate.Desc(e));
                return true;                   // ⛔ 原样放行
            }
        }

        private static void InstPostfix(object instance, ref float __result, MethodInfo original, string what, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                if (s_depth <= 0 || instance == null || original == null) return;
                InstKey key = new InstKey { Instance = instance, Method = original.MetadataToken };
                s_instCache[key] = new MemoSlot { Pass = s_pass, Value = __result };
                instCaptured++;            // 捕获计数：后缀真正写表的次数（探针据此证明写入路径有效）
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6899", e); faults++; }
        }

        // 6 组薄封装（每个挂载点一个槽位；不用运行时类型推断，避免派生类歧义）
        // ⚠ 形参名：Harmony **按名字**绑定前缀形参。1.7 真程序集实测宿主形参名是 `p`
        //   （探针回显：Parameter "pawn" not found in virtual System.Single
        //    RimWorld.ThoughtWorker_Precept_ChildNotInGrowthVat::MoodMultiplier(Verse.Pawn p)）
        //   ⇒ 用**位置名 __0**（Harmony 2.x 位置绑定），宿主改名也不会失配。

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G6899要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G6899宿主代际=" + Gate.HostGenerationName + "，形态仅按 1.7（56399b61…60ccd21）取证";

            // ① 6 个 worker 乘数：形状 + 「恰好调一次计数方法」+「恰好调一次 Mathf.Min」
            for (int i = 0; i < s_wk.Length; i++)
            {
                if (s_wk[i] == null)
                    return "G6899锚点失败：" + WkTypes[i] + "::MoodMultiplier 未解析到，必须 Block。";
                if (s_ct[i] == null)
                    return "G6899锚点失败：" + WkTypes[i] + "::" + WkCounts[i] + " 未解析到（枚举本体锚点丢失），必须 Block。";
                int sz = S062IlScan.CodeSize(s_wk[i]);
                int ins = S062IlScan.CountInstructions(s_wk[i]);
                if (sz != WkSizes[i] || ins != WkInsns[i])
                    return "G6899锚点失败：" + WkTypes[i] + "::MoodMultiplier 形状已变（codeSize=" + sz +
                           " insns=" + ins + "），要求 " + WkSizes[i] + "/" + WkInsns[i] + "，必须 Block。";
                int cs = S062IlScan.CodeSize(s_ct[i]);
                int ci = S062IlScan.CountInstructions(s_ct[i]);
                if (cs != CtSizes[i] || ci != CtInsns[i])
                    return "G6899锚点失败：" + WkTypes[i] + "::" + WkCounts[i] + " 形状已变（codeSize=" + cs +
                           " insns=" + ci + "），要求 " + CtSizes[i] + "/" + CtInsns[i] + "，必须 Block。";
                int nc = S062IlScan.CountCall(s_wk[i], WkCounts[i], WkTypes[i].Substring(WkTypes[i].LastIndexOf('.') + 1));
                if (nc != 1)
                    return "G6899锚点失败：" + WkTypes[i] + "::MoodMultiplier 内 " + WkCounts[i] +
                           " 调用数=" + nc + "，要求 1（枚举本体不再被调用 ⇒ 形态漂移），必须 Block。";
                int nm = S062IlScan.CountCall(s_wk[i], "Min", "Mathf");
                if (nm != 1)
                    return "G6899锚点失败：" + WkTypes[i] + "::MoodMultiplier 内 Mathf.Min 调用数=" + nm +
                           "，要求 1，必须 Block。";
                ParameterInfo[] ps = s_wk[i].GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn))
                    return "G6899锚点失败：" + WkTypes[i] + "::MoodMultiplier 形参形状已变（个数=" + ps.Length +
                           "），要求 1 个 Pawn（位置绑定 __0 依赖此），必须 Block。";
            }

            // ② 7 个求值根：形状 + 「聚合根确实调 GetDistinctMoodThoughtGroups 与 MoodOffsetOfGroup」
            for (int i = 0; i < s_root.Length; i++)
            {
                if (s_root[i] == null)
                    return "G6899锚点失败：求值根 " + RootTypes[i] + "::" + RootNames[i] +
                           " 未解析到，必须 Block。";
                int sz = S062IlScan.CodeSize(s_root[i]);
                int ins = S062IlScan.CountInstructions(s_root[i]);
                if (sz != RootSizes[i] || ins != RootInsns[i])
                    return "G6899锚点失败：求值根 " + RootTypes[i] + "::" + RootNames[i] + " 形状已变（codeSize=" +
                           sz + " insns=" + ins + "），要求 " + RootSizes[i] + "/" + RootInsns[i] + "，必须 Block。";
            }
            int nDistinct = S062IlScan.CountCall(s_root[0], "GetDistinctMoodThoughtGroups", "ThoughtHandler");
            int nGroup = S062IlScan.CountCall(s_root[0], "MoodOffsetOfGroup", "ThoughtHandler");
            if (nDistinct != 1 || nGroup != 1)
                return "G6899锚点失败：TotalMoodOffset 内 GetDistinctMoodThoughtGroups=" + nDistinct +
                       " / MoodOffsetOfGroup=" + nGroup + "，要求各 1（分组求值结构已变 ⇒ 重复次数结论需重推），必须 Block。";
            // ②b 意见面：TotalOpinionOffset 内 GetDistinctSocialThoughtGroups / OpinionOffsetOfGroup 各 1
            int nDistinctS = S062IlScan.CountCall(s_root[5], "GetDistinctSocialThoughtGroups", "ThoughtHandler");
            int nGroupS = S062IlScan.CountCall(s_root[5], "OpinionOffsetOfGroup", "ThoughtHandler");
            if (nDistinctS != 1 || nGroupS != 1)
                return "G6899锚点失败：TotalOpinionOffset 内 GetDistinctSocialThoughtGroups=" + nDistinctS +
                       " / OpinionOffsetOfGroup=" + nGroupS + "，要求各 1（意见面分组求值结构已变），必须 Block。";

            
            if (s_nullified == null)
                return "G6899锚点失败：RimWorld.ThoughtUtility::ThoughtNullified 未解析到，必须 Block。";
            if (!s_nullified.IsStatic)
                return "G6899锚点失败：ThoughtNullified 非静态（1.7 实测为 static），必须 Block。";
            int nsz = S062IlScan.CodeSize(s_nullified);
            int nins = S062IlScan.CountInstructions(s_nullified);
            if (nsz != NullifiedCodeSize || nins != NullifiedInsns)
                return "G6899锚点失败：ThoughtNullified 形状已变（codeSize=" + nsz + " insns=" + nins +
                       "），要求 " + NullifiedCodeSize + "/" + NullifiedInsns + "，必须 Block。";
            string[] chains = { "NeverNullified", "NullifyingTrait", "NullifyingHediff",
                                "NullifyingTale", "NullifyingPrecept", "NullifyingGene" };
            for (int i = 0; i < chains.Length; i++)
            {
                int n = S062IlScan.CountCall(s_nullified, chains[i], "ThoughtUtility");
                if (n != 1)
                    return "G6899锚点失败：ThoughtNullified 内 " + chains[i] + " 调用数=" + n +
                           "，要求 1（五链查形态已变 ⇒ 覆盖结论需重推），必须 Block。";
            }
            ParameterInfo[] nps = s_nullified.GetParameters();
            if (nps.Length != 2 || nps[0].ParameterType != typeof(Pawn) || nps[1].ParameterType != typeof(ThoughtDef))
                return "G6899锚点失败：ThoughtNullified 形参形状已变（个数=" + nps.Length +
                       "），要求 (Pawn, ThoughtDef)（位置绑定 __0/__1 依赖此），必须 Block。";

            
            for (int i = 0; i < s_mo.Length; i++)
            {
                if (s_mo[i] == null)
                    return "G6899锚点失败：" + MoTypes[i] + "::MoodOffset 未解析到（或不是本类自己声明的覆写），必须 Block。";
                int msz = S062IlScan.CodeSize(s_mo[i]);
                int mins = S062IlScan.CountInstructions(s_mo[i]);
                if (msz != MoSizes[i] || mins != MoInsns[i])
                    return "G6899锚点失败：" + MoTypes[i] + "::MoodOffset 形状已变（codeSize=" + msz +
                           " insns=" + mins + "），要求 " + MoSizes[i] + "/" + MoInsns[i] + "，必须 Block。";
                if (s_mo[i].ReturnType != typeof(float))
                    return "G6899锚点失败：" + MoTypes[i] + "::MoodOffset 返回型=" + s_mo[i].ReturnType.Name +
                           "，要求 float，必须 Block。";
                ParameterInfo[] mps = s_mo[i].GetParameters();
                if (mps.Length != 0)
                    return "G6899锚点失败：" + MoTypes[i] + "::MoodOffset 形参个数=" + mps.Length +
                           "，要求 0，必须 Block。";
            }
            // ②e 基类的 MoodOffset 必须真的调 Worker.MoodMultiplier（成本本体锚点）
            int nWorkerMul = S062IlScan.CountCall(s_mo[0], "MoodMultiplier", "ThoughtWorker");
            if (nWorkerMul != 1)
                return "G6899锚点失败：Thought::MoodOffset 内 Worker.MoodMultiplier 调用数=" + nWorkerMul +
                       "，要求 1（成本本体不再被调用 ⇒ 形态漂移），必须 Block。";

            
            for (int i = 0; i < s_op.Length; i++)
            {
                if (s_op[i] == null)
                    return "G6899锚点失败：" + OpTypes[i] + "::OpinionOffset 未解析到（或不是本类自己声明的覆写），必须 Block。";
                int osz = S062IlScan.CodeSize(s_op[i]);
                int oins = S062IlScan.CountInstructions(s_op[i]);
                if (osz != OpSizes[i] || oins != OpInsns[i])
                    return "G6899锚点失败：" + OpTypes[i] + "::OpinionOffset 形状已变（codeSize=" + osz +
                           " insns=" + oins + "），要求 " + OpSizes[i] + "/" + OpInsns[i] + "，必须 Block。";
                if (s_op[i].ReturnType != typeof(float))
                    return "G6899锚点失败：" + OpTypes[i] + "::OpinionOffset 返回型=" + s_op[i].ReturnType.Name +
                           "，要求 float，必须 Block。";
            }

            // ③ 负对照：3 条编造成员名必须解析为 0
            int fake = 0;
            for (int i = 0; i < s_wk.Length; i++)
            {
                Type t = AccessTools.TypeByName(WkTypes[i]);
                if (t == null) continue;
                if (AccessTools.Method(t, "MoodMultiplier" + Synthetic, new Type[] { typeof(Pawn) }) != null) fake++;
            }
            {
                Type th = AccessTools.TypeByName("RimWorld.ThoughtHandler");
                if (th != null && AccessTools.Method(th, "TotalMoodOffset" + Synthetic, Type.EmptyTypes) != null) fake++;
                Type nc = AccessTools.TypeByName("RimWorld.NeedsCardUtility");
                if (nc != null && AccessTools.Method(nc, "DrawThoughtGroup" + Synthetic,
                        new Type[] { typeof(UnityEngine.Rect), typeof(Thought), typeof(Pawn) }) != null) fake++;
                Type tu = AccessTools.TypeByName("RimWorld.ThoughtUtility");
                if (tu != null && AccessTools.Method(tu, "ThoughtNullified" + Synthetic,
                        new Type[] { typeof(Pawn), typeof(ThoughtDef) }) != null) fake++;
                Type th2 = AccessTools.TypeByName("RimWorld.Thought_Memory");
                if (th2 != null && AccessTools.Method(th2, "MoodOffset" + Synthetic, Type.EmptyTypes) != null) fake++;
                Type th3 = AccessTools.TypeByName("RimWorld.Thought_SituationalSocial");
                if (th3 != null && AccessTools.Method(th3, "OpinionOffset" + Synthetic, Type.EmptyTypes) != null) fake++;
            }
            if (fake != 0) return "G6899负对照失败：编造成员解析数=" + fake + "，要求0";

            // ④ 补丁目标总数：31 个（6 worker 乘数 + 1 五链查 + 9 MoodOffset + 8 OpinionOffset + 7 求值根；少一个 ⇒ Block）
            if (Targets().Length != 31)
                return "G6899锚点失败：Targets() 返回 " + Targets().Length + " 个，要求 31。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = 0;
            nullServed = nullHits = nullMisses = 0;
            instServed = instHits = instMisses = instGuarded = instCaptured = 0;
            s_depth = 0; s_pass++;
            s_cache.Clear();
            s_nullCache.Clear();
            s_instCache.Clear();
        }

        public static string Report()
        {
            return "G6899 心情乘数同轮记忆：受理=" + served + "，命中=" + hits + "，放行=" + misses + "，异常=" + faults + " ｜ 五链查：受理=" + nullServed + "，命中=" + nullHits + "，放行=" + nullMisses + " ｜ thought 家族：受理=" + instServed + "，命中=" + instHits + "，放行=" + instMisses + "，退化=" + instGuarded + "，捕获=" + instCaptured + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6899 心情乘数同轮记忆：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + faults + "，轮号=" + s_pass +
                   " ｜ 五链查记忆：受理=" + nullServed + "，命中=" + nullHits + "，放行=" + nullMisses +
                   " ｜ thought 家族记忆（MoodOffset/OpinionOffset）：受理=" + instServed +
                   "，命中=" + instHits + "，放行=" + instMisses + "，退化=" + instGuarded +
                   "，捕获=" + instCaptured;
        }
    }
}
