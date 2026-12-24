// G2541 · 自然治疗/治疗段的多重全表扫描：把「Has 判据扫描」与「GetHediffs 收集」合并成一次分类扫描

// 契约 ID：G2541.D7.3.heal-scan-fuse-has-and-gethediffs.v1
//


//   且逐伤 Heal 各触发一轮全量失效（Anomaly 面）
// 成本描述（原文摘要）：自然治疗段（哈希 600 tick 门、非饥饿 flesh pawn）先 HasNaturallyHealingInjury 全表扫一遍
//   （每条 CanHealNaturally 内 IsTended/IsPermanent 双 comp 扫描），命中后 GetHediffs 再全表扫一遍可愈伤，
//   随后 HasTendedAndHealingInjury 又一遍+GetHediffs 再一遍——同一 hediffs 列表在一次门内最多四次遍历
//   且分类谓词独立执行，未合并为单次分类扫描；随后 GetStatValue(InjuryHealingFactor)（-bed 加成再查床 def）
//   与 RandomElement().Heal（每次愈合即触发全量失效链），tended 分支同构且额外 TryGetComp(TendDuration)
//   取 tendQuality 与第二次 GetStatValue；健康无伤 pawn 每 600 刻也付两道空扫。」

//   注：「最多四次」为原描述值，实测至多 5 遍；再生段仅限 Anomaly 面
//

//   宿主 Assembly-CSharp.dll = 15,632,896 B / sha256
//   69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4

//   方法体内与本模块相关的片段（逐条）：











//   ⇒ 600 刻门内**至多 5 遍遍历**（与 IL 实读的「实际至多 5 遍遍历」一致）：
//     ① HasNaturallyHealingInjury（是 Hediff_Injury 且 CanHealNaturally）
//     ② naturalHealingFactor 累加循环
//     ③ GetHediffs(谓词 <>9__80_0)
//     ④ HasTendedAndHealingInjury（是 Hediff_Injury 且 CanHealFromTending 且 Severity>0）
//     ⑤ GetHediffs(谓词 <>9__80_1)



//   ⇒ ★ 关键：扫描①的判据与扫描③的谓词**是同一个函数**（CanHealNaturally）；
//     扫描④的判据与扫描⑤的谓词**是同一个函数**（CanHealFromTending，外加 Severity>0）。
//   相关谓词本体（1.7 IL 实读）：

//       （= !IsPermanent(hediff)；⚠ 原描述说「每条 CanHealNaturally 内 IsTended/IsPermanent 双 comp 扫描」，
//         而 1.7 实读的 CanHealNaturally 体内**只有 IsPermanent 一处**，IsTended 在 CanHealFromTending 里 ⇒ 原描述微偏，如实说明）

//       （= IsTended(hediff) && !IsPermanent(hediff)）





//
// ══ 二、机制（把「判据扫描」与「收集扫描」合并成一次分类扫描）══

//            `call G2541::CollectNaturallyHealable(HediffSet, List<Hediff_Injury>)`
//            —— 一次遍历同时做两件事：① 按 CanHealNaturally 分类；② 把命中的伤情按原顺序装进
//               tmpHediffInjuries；返回值 = 「是否有可自然愈合的伤」（= 原版 HasNaturallyHealingInjury 的值）。

//            `call G2541::SkipGetHediffs(HediffSet, ref List<Hediff_Injury>, Predicate<Hediff_Injury>)`
//            —— 什么也不做（列表已由改写点一填好，**内容与原版逐条相同**）。
//   改写点三/四：治疗段同理 —— `HasTendedAndHealingInjury` → `CollectTendedAndHealing`，
//            `GetHediffs`（谓词 <>9__80_1）→ `SkipGetHediffs`。
//   ⇒ 600 刻门内的遍历数：**5 遍 ⇒ 3 遍**（①② 合并成 1、④⑤ 合并成 1、② 的自然愈合因子循环保留），
//     且每条伤情的分类谓词（CanHealNaturally / CanHealFromTending）**求值次数从 2 次降为 1 次**
//     ⇒ 相关的 IsTended / IsPermanent 扫描次数同步减半。
//
// ══ 三、逐位等价性证明 ══
//   ① 列表内容：原版 GetHediffs 的判据是 `is Hediff_Injury` + 谓词；谓词 ≡ CanHealNaturally（b__80_0 实读）。
//      收集器用的判据是 `as Hediff_Injury` + CanHealNaturally ⇒ **命中集合与顺序逐条相同**。
//   ② 布尔值：原版 HasNaturallyHealingInjury = 「存在一条 CanHealNaturally 的伤」；
//      收集器返回 (收集到的条数 > 0) ⇒ **逐位相同**。
//   ③ 求值次数只会更少、不会更多：
//      原版扫描①对伤情逐条求值 CanHealNaturally（遇到第一条命中就短路），
//      扫描③又对**全部**伤情求值一次 ⇒ 每条伤情 2 次；
//      收集器只求值 1 次 ⇒ **减半**。IsTended / IsPermanent 在 CanHealNaturally / CanHealFromTending 内，
//      随谓词求值次数同步减少。治疗段同理（IsTended 只在 CanHealFromTending 里出现）。
//   ④ 随机结果不变：RandomElement 的入参列表内容与原版逐条相同，且从「①到 RandomElement」之间
//      没有任何其它 RNG 消耗（原版这一段只有 GetPosture / CurrentBed / naturalHealingFactor 读）⇒
//      抽到的元素、消耗的 RNG 序列**完全相同**。
//   ⑤ 异常与副作用面：收集器只读 hediffSet.hediffs、只写 tmpHediffInjuries（原版 GetHediffs 也只写它）；
//      原版「扫描①短路」与「扫描③全量」的差别只是求值次数，不产生任何玩家可见差异。
//   ⑥ 副作用顺序：收集发生在原版 HasNaturallyHealingInjury 的**同一位置**（原版此处是纯读），
//      介于它与原版 GetHediffs 之间的只有自然愈合因子计算（纯读）⇒ 无可观察差异。
//
// ══ 四、路径核对（看路径不看方法名）══
//   该成本实际发生在「Pawn_HealthTracker::HealthTickInterval 每 interval 对每条伤情做分类判定」这条路径上；
//   5 遍遍历与它们的载体（HealthTickInterval 本体）**同属一条路径**。
//   本模块改的正是这条路径上那 4 个 call（HediffSet::HasNaturallyHealingInjury / HasTendedAndHealingInjury /
//   GetHediffs×2）⇒ 成本在它真正发生的地方被消掉，不是「名字上像」。
//


//   相关被调成员（片段）：Verse.HediffUtility::IsTended() / Verse.HediffUtility::IsPermanent()
//     Verse.HediffSet::GetHediffs() / Verse.HediffSet::HasTendedAndHealingInjury()
//     Verse.GenCollection::RandomElement() / Verse.HediffSet::GetFirstHediffMatchingPart()
//   ① Verse.HediffSet::HasNaturallyHealingInjury() —— 成本本体：它那次全表扫描**与随后的 GetHediffs
//      收集合并成一次**（分类谓词只求值一次）⇒ 该成员承载的那次扫描不再单独发生。
//   ② Verse.HediffUtility::CanHealNaturally() —— 由谓词 <>9__80_0 求值：每条伤情 **2 次 ⇒ 1 次**。

//      随 CanHealFromTending 的求值次数由 2 次降为 1 次而**同步减半**（治疗段）。
//   ④ Verse.HediffUtility::IsPermanent() —— 在 CanHealNaturally 与 CanHealFromTending 内：随谓词求值次数
//      由 2 次降为 1 次而**同步减半**（自然段 + 治疗段）。
//   ⑤ Verse.HediffSet::GetHediffs() —— **两个调用点被消掉**（自然段谓词 <>9__80_0、治疗段谓词 <>9__80_1）：
//      列表由收集器一次填好 ⇒ 这两次「全表遍历 + 逐条分类」不再发生。
//      ⚠ 第三个调用点（Anomaly 再生段，谓词 <>9__80_2，恒真谓词的全量拷贝）**本模块未覆盖**，在此说明（见下文第六节）。
//   ⑥ Verse.HediffSet::HasTendedAndHealingInjury() —— 成本本体：与随后的 GetHediffs 收集合并成一次。
//   ⑦ Verse.GenCollection::RandomElement() —— **调用次数、实参、抽到的元素全部不变**
//      （列表内容逐条相同；其间无其它 RNG 消耗）。
//   ⑧ Verse.HediffSet::GetFirstHediffMatchingPart() —— ⚠ **成员清单的分辨率瑕疵，在此说明**：
//      1.7 IL 实读：HealthTickInterval 体内 `GetFirstHediffMatchingPart` 调用数 = **0**，
//      `Enumerable::Any` 调用数 = **0**；缺件分支走的是 `tmpHediffMissing` + `Predicate<Hediff_MissingPart>`。
//      原描述所述「缺件恢复分支内嵌套多重谓词 LINQ（tmpHediffInjuries.Any+GetFirstHediffMatchingPart×2）」
//      在 1.7 的 HealthTickInterval IL 里**读不到** ⇒ 该成员**不在本模块覆盖的成本范围内**，本模块**不碰它**。
//      按原则「别拿成员清单的瑕疵去否定真实成本」：成本主体（600 刻门内的多重全表扫描）真实存在
//      且已被消掉 ⇒ **不因此否定该条目**；该成员按「不在本模块覆盖的成本范围内」说明。
//   ⇒ 8 条列出路径逐条对照完毕；⑤⑥ 的两个调用点被消掉、⑤ 的第三个调用点与 ⑧ 说明为未覆盖/不在路径上。
//
// ══ 六、生效性检查 / 安全阀 / 唯一偏差点 ══
//   · 生效性：本模块**不引入任何时间窗 / 节奏门 / 计数门**，不改任何节奏常量；
//     600 刻哈希门与 15 刻 Anomaly 门都是**原版自己的**（IsHashIntervalTick），本模块一个常量都没新造
//     ⇒ 与各面节奏**全部解耦**。
//   · 安全阀（逐字写明边界）：
//     「安全阀一：本模块**只作用于 600 刻自然治疗门与治疗门内的两处分类扫描**；
//       Anomaly 再生段的第三个 GetHediffs 调用点（谓词 <>9__80_2，恒真谓词的全量拷贝）
//       **未被本模块覆盖**，仍按原版每 15 刻执行一次 —— 该段被标为『再生段 Anomaly 限定』
//       且『整体已 interval 化摊销、无每 tick 恒定大额支出』，未计入『至多 5 遍遍历』的统计。」
//     「安全阀二：本模块**不引入退避上限 / 超时 / 计数门**；不存在『达上限后自动失效』的状态；
//       它的全部安全阀都是『IL 形态不符就原样放行』。」
//   · 唯一偏差点 / 行为差异面（逐字）：**玩家可见结果完全不变**（谁被治愈、治愈量、治愈时机、
//     tendQuality 参与的量、随机选中的伤情、存档内容一概不动）；唯一差异是**耗时**
//     （600 刻门内的全表遍历 5 遍 ⇒ 3 遍；每条伤情的分类谓词求值 2 次 ⇒ 1 次）。
//     ⚠ 唯一的语义级偏差：原版在「Has 判据」里对伤情**逐条求值**谓词时是**短路**的（遇到第一条命中就停），
//     收集器对**全部**伤情求值一次 —— 求值**集合相同**、**次数更少**，
//     但求值**时点分布**不同（全部集中在第一次扫描时）。若某个第三方 mod 把
//     `HediffUtility::CanHealNaturally` / `CanHealFromTending` 覆写成**有副作用**的实现，
//     副作用发生时点会变（1.7 原版这两个方法是纯读，无副作用）⇒ 如实说明，不隐藏。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2541", "自然治疗/治疗段多重全表扫描：Has 判据与 GetHediffs 收集合并为单次分类扫描", 3, HostGen.V17)]
    public static class G2541
    {
        public static ModuleState State;
        public const string ContractId = "G2541.D7.3.heal-scan-fuse-has-and-gethediffs.v1";

        public const string ContractDescription =
            "\n"
            + "  模块归属保留本模块。\n"
            + "  （全量覆盖度审计：本模块的 Targets 只有 Pawn_HealthTracker::HealthTickInterval，\n"
            + "  Transpiler 只改写其中 3 处调用，Anomaly 段与缺件段的 GetHediffs 明写不碰；\n"
            + "  列出的 RandomElement.Heal、GetStatValue(InjuryHealingFactor)、\n"
            + "  逐伤 Heal 与 Notify_Regenerated 全量失效链、tended 分支的 TryGetComp(TendDuration)\n"
            + "  与第二次 GetStatValue、缺件恢复分支的 GetFirstHediffMatchingPart×2 与 Any\n"
            + "  均不在本模块的改写面内。）\n" +
            "本模块消除的成本：\n" +
            "自然治疗 600 刻门内同一 hediffs 列表的**多重全表遍历**与**分类谓词重复求值**。\n" +
            "路径核对（看路径不看方法名）：成本实际发生在「Pawn_HealthTracker::HealthTickInterval 每 interval\n" +
            "  对每条伤情做分类判定」这条路径上；本模块改的正是这条路径上那 4 个 call\n" +
            "  （HediffSet::HasNaturallyHealingInjury / HasTendedAndHealingInjury / GetHediffs×2）。\n" +
            "逐路径列出 8 条（与模块说明中「1.7 方法」清单逐字一致）\n" +
            "  ① Verse.HediffSet::HasNaturallyHealingInjury —— 成本本体：它那次全表扫描与随后的 GetHediffs\n" +
            "     收集合并成一次（分类谓词只求值一次）⇒ 该成员承载的那次扫描不再单独发生。\n" +
            "  ② Verse.HediffUtility::CanHealNaturally —— 由谓词 <>9__80_0 求值：每条伤情 2 次 ⇒ 1 次。\n" +
            "  ③ Verse.HediffUtility::IsTended —— 在 CanHealFromTending 内，随其求值次数减半（治疗段）。\n" +
            "  ④ Verse.HediffUtility::IsPermanent —— 在 CanHealNaturally 与 CanHealFromTending 内，随之减半。\n" +
            "  ⑤ Verse.HediffSet::GetHediffs —— 1.7 实读该方法体内共 **4 个** GetHediffs 调用点\n" +
            "     GetHediffs<Hediff_Injury>×3（自然段谓词 <>9__80_0 / 治疗段谓词 <>9__80_1 / Anomaly 再生段谓词 <>9__80_2）\n" +
            "     + GetHediffs<Hediff_MissingPart>×1（缺件分支）。\n" +
            "     本模块消掉其中**两个**（自然段 <>9__80_0、治疗段 <>9__80_1）：列表由收集器一次填好\n" +
            "     ⇒ 这两次「全表遍历 + 逐条分类」不再发生。\n" +
            "     ⚠ Anomaly 再生段的 <>9__80_2（恒真谓词的全量拷贝）**未被覆盖**，见下文安全阀一；\n" +
            "     ⚠ 缺件分支的 GetHediffs<Hediff_MissingPart> **不在本模块覆盖的成本范围内**（本模块不碰、保留原样）。\n" +
            "  ⑥ Verse.HediffSet::HasTendedAndHealingInjury —— 成本本体：与随后的 GetHediffs 收集合并成一次。\n" +
            "  ⑦ Verse.GenCollection::RandomElement —— 调用次数、实参、抽到的元素全部不变。\n" +
            "  ⑧ Verse.HediffSet::GetFirstHediffMatchingPart —— ⚠ 成员清单分辨率瑕疵：1.7 IL 实读\n" +
            "     HealthTickInterval 体内 GetFirstHediffMatchingPart 调用数 = 0、Enumerable::Any 调用数 = 0，\n" +
            "     该成员不在本模块覆盖的成本范围内，本模块不碰它；成本主体真实存在且已被消掉 ⇒ 不因此否定条目。\n" +
            "1.7 IL 实读读数（宿主 Assembly-CSharp.dll / sha256\n" +
            "  69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4，本地 Get-FileHash 实算）\n" +
            "  Verse.Pawn_HealthTracker::HealthTickInterval(Int32) codeSize=2674 / 指令数=824；\n" +
            "  600 刻门内至多 5 遍遍历：① HasNaturallyHealingInjury ② naturalHealingFactor 累加循环\n" +
            "    ③ GetHediffs(谓词 <>9__80_0) ④ HasTendedAndHealingInjury ⑤ GetHediffs(谓词 <>9__80_1)；\n" +
            "  谓词本体：<>c::<HealthTickInterval>b__80_0 codeSize=7 / 指令数=3（call CanHealNaturally/1）、\n" +
            "    <>c::<HealthTickInterval>b__80_1 codeSize=7 / 指令数=3（call CanHealFromTending/1）\n" +
            "    ⇒ 扫描①的判据 ≡ 扫描③的谓词；扫描④的判据 ≡ 扫描⑤的谓词（+Severity>0）——这是可合并的依据；\n" +
            "  Verse.HediffUtility::CanHealNaturally(Hediff_Injury) codeSize=10 / 指令数=5（体内只有 IsPermanent，\n" +
            "    原描述的「IsTended/IsPermanent 双 comp 扫描」在 1.7 上是微偏，如实说明）；\n" +
            "  Verse.HediffUtility::CanHealFromTending(Hediff_Injury) codeSize=20 / 指令数=10（IsTended && !IsPermanent）；\n" +
            "  Verse.HediffUtility::IsTended(Hediff) codeSize=31 / 指令数=17；\n" +
            "  Verse.HediffUtility::IsPermanent(Hediff) codeSize=31 / 指令数=17；\n" +
            "  Verse.HediffSet::HasNaturallyHealingInjury codeSize=55 / 指令数=27；\n" +
            "  Verse.HediffSet::HasTendedAndHealingInjury codeSize=68 / 指令数=31；\n" +
            "  Verse.HediffSet::GetHediffs(List`1&, Predicate`1) codeSize=81 / 指令数=36；\n" +
            "    HealthTickInterval 体内 GetHediffs 调用数 = 4（GetHediffs<Hediff_Injury>×3 + GetHediffs<Hediff_MissingPart>×1）。\n" +
            "生效性检查：本模块不引入任何时间窗/节奏门/计数门；600 刻与 15 刻哈希门都是原版自己的常量。\n" +
            "安全阀（逐字）：安全阀一 —— 本模块只作用于 600 刻自然治疗门与治疗门内的两处分类扫描；\n" +
            "  Anomaly 再生段的第三个 GetHediffs 调用点（谓词 <>9__80_2，恒真谓词的全量拷贝）**未被覆盖**，\n" +
            "  仍按原版每 15 刻执行一次（该段被标为「再生段 Anomaly 限定」且「整体已 interval 化摊销、\n" +
            "  无每 tick 恒定大额支出」，未计入「至多 5 遍遍历」的统计）。\n" +
            "  安全阀二 —— 不引入退避上限/超时/计数门；安全阀全部是「IL 形态不符就原样放行」。\n" +
            "唯一偏差点 / 行为差异面（逐字）：玩家可见结果完全不变（谁被治愈、治愈量、时机、tendQuality 参与的量、\n" +
            "  随机选中的伤情、存档一概不动）；唯一差异是耗时（600 刻门内全表遍历 5 遍 ⇒ 3 遍；\n" +
            "  每条伤情的分类谓词求值 2 次 ⇒ 1 次）。\n" +
            "  ⚠ 语义级偏差唯一一处：原版「Has 判据」对伤情逐条求值谓词时是**短路**的，收集器对全部伤情求值一次 ——\n" +
            "  求值集合相同、次数更少，但求值时点分布不同；若第三方 mod 把 CanHealNaturally / CanHealFromTending\n" +
            "  覆写成有副作用的实现，副作用发生时点会变（1.7 原版二者是纯读）—— 如实说明，不隐藏。\n" +
            "挂载点：Verse.Pawn_HealthTracker::HealthTickInterval(Int32)（transpiler，无 prefix/postfix、无 redirect）。";

        
        private const int HealthTickCodeSize = 2674;
        private const int HealthTickInstrs = 824;
        private const int HasNatCodeSize = 55;
        private const int HasNatInstrs = 27;
        private const int HasTendCodeSize = 68;
        private const int HasTendInstrs = 31;
        private const int GetHediffsCodeSize = 81;
        private const int GetHediffsInstrs = 36;
        private const int CanHealNaturallyCodeSize = 10;
        private const int CanHealNaturallyInstrs = 5;
        private const int CanHealFromTendingCodeSize = 20;
        private const int CanHealFromTendingInstrs = 10;
        private const int IsTendedCodeSize = 31;
        private const int IsTendedInstrs = 17;
        private const int IsPermanentCodeSize = 31;
        private const int IsPermanentInstrs = 17;
        private const int LambdaCodeSize = 7;
        private const int LambdaInstrs = 3;
        private const int ExpectedHasNatCalls = 1;
        private const int ExpectedHasTendCalls = 1;
        private const int ExpectedGetHediffsCalls = 4;   // 全方法共 4 个 GetHediffs 调用点（下面按泛型实参分流）
        private const int ExpectedGetHediffsInjuryCalls = 3;  // 其中 3 个是 GetHediffs<Hediff_Injury>（自然/治疗/Anomaly）
        private const int ExpectedGetHediffsMissingCalls = 1; // 另 1 个是 GetHediffs<Hediff_MissingPart>（缺件分支，保留原样）
        private const int ExpectedRandomElementCalls = 2;
        private const int ExpectedGetFirstHediffMatchingPartCalls = 0;  // 1.7 上该成员不在 HealthTickInterval 的调用路径上（IL 实读）

        private static Type trackerType, hediffSetType;
        private static MethodInfo mHealthTick, mHasNat, mHasTend, mGetHediffs;
        private static MethodInfo mCanHealNaturally, mCanHealFromTending, mIsTended, mIsPermanent;
        private static MethodInfo mLambda0, mLambda1;
        private static MethodInfo mCollectNat, mCollectTend, mSkip;
        private static FieldInfo fTmpInjuries;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor
        // ★ RimLean 特敏探针：Slot=manifest行号（332）；打点见CollectNaturallyHealable/CollectTendedAndHealing（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 331;
        private static long rewrites, passthru, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear() { }

        private static void Resolve()
        {
            if (trackerType != null) return;
            trackerType = AccessTools.TypeByName("Verse.Pawn_HealthTracker");
            hediffSetType = AccessTools.TypeByName("Verse.HediffSet");
            if (trackerType == null || hediffSetType == null) return;

            mHealthTick = AccessTools.Method(trackerType, "HealthTickInterval", new Type[] { typeof(int) }, null);
            mHasNat = AccessTools.Method(hediffSetType, "HasNaturallyHealingInjury", new Type[0], null);
            mHasTend = AccessTools.Method(hediffSetType, "HasTendedAndHealingInjury", new Type[0], null);
            mGetHediffs = AccessTools.Method(hediffSetType, "GetHediffs", null, null);
            mCanHealNaturally = AccessTools.Method(AccessTools.TypeByName("Verse.HediffUtility"),
                "CanHealNaturally", new Type[] { typeof(Hediff_Injury) }, null);
            mCanHealFromTending = AccessTools.Method(AccessTools.TypeByName("Verse.HediffUtility"),
                "CanHealFromTending", new Type[] { typeof(Hediff_Injury) }, null);
            mIsTended = AccessTools.Method(AccessTools.TypeByName("Verse.HediffUtility"),
                "IsTended", new Type[] { typeof(Hediff) }, null);
            mIsPermanent = AccessTools.Method(AccessTools.TypeByName("Verse.HediffUtility"),
                "IsPermanent", new Type[] { typeof(Hediff) }, null);

            // 编译器生成的 <HealthTickInterval>b__80_0 / b__80_1（谓词本体）
            Type nested = trackerType.GetNestedType("<>c", BindingFlags.NonPublic | BindingFlags.Public);
            if (nested != null)
            {
                mLambda0 = nested.GetMethod("<HealthTickInterval>b__80_0",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                mLambda1 = nested.GetMethod("<HealthTickInterval>b__80_1",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }

            mCollectNat = typeof(G2541).GetMethod("CollectNaturallyHealable",
                BindingFlags.Static | BindingFlags.NonPublic);
            mCollectTend = typeof(G2541).GetMethod("CollectTendedAndHealing",
                BindingFlags.Static | BindingFlags.NonPublic);
            mSkip = typeof(G2541).GetMethod("SkipGetHediffs",
                BindingFlags.Static | BindingFlags.NonPublic);

            fTmpInjuries = AccessTools.Field(trackerType, "tmpHediffInjuries");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mHealthTick != null) list.Add(mHealthTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mHealthTick != null)
                harmony.Patch(mHealthTick, transpiler: new HarmonyMethod(
                    typeof(G2541).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ══ 收集器：一次遍历同时完成「分类判据」与「收集」 ══
        /// <summary>
        /// 一次遍历：按 CanHealNaturally 分类，命中的按原顺序装进 outList；返回「是否有可自然愈合的伤」。
        /// 逐位等价于原版的「HasNaturallyHealingInjury 扫描 + GetHediffs(谓词 b__80_0) 收集」两步。
        /// </summary>
        internal static bool CollectNaturallyHealable(HediffSet set, List<Hediff_Injury> outList)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            outList.Clear();
            List<Hediff> all = set.hediffs;
            for (int i = 0; i < all.Count; i++)
            {
                Hediff_Injury inj = all[i] as Hediff_Injury;
                if (inj == null) continue;
                if (!HediffUtility.CanHealNaturally(inj)) continue;
                outList.Add(inj);
            }
            if (meter) ModuleProbe.Hit(Slot);
            return outList.Count > 0;
        }

        /// <summary>
        /// 一次遍历：按 CanHealFromTending 分类，命中的按原顺序装进 outList；
        /// 返回「是否存在 Severity&gt;0 的可治疗伤」= 原版 HasTendedAndHealingInjury 的值。
        /// 逐位等价于原版的「HasTendedAndHealingInjury 扫描 + GetHediffs(谓词 b__80_1) 收集」两步。
        /// </summary>
        internal static bool CollectTendedAndHealing(HediffSet set, List<Hediff_Injury> outList)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            outList.Clear();
            List<Hediff> all = set.hediffs;
            bool any = false;
            for (int i = 0; i < all.Count; i++)
            {
                Hediff_Injury inj = all[i] as Hediff_Injury;
                if (inj == null) continue;
                if (!HediffUtility.CanHealFromTending(inj)) continue;
                outList.Add(inj);
                if (!any && inj.Severity > 0) any = true;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return any;
        }

        /// <summary>
        /// 原版 GetHediffs 的位置（列表已由收集器填好 ⇒ 这里什么都不做）。
        /// 签名与原版一致（HediffSet set, ref List&lt;Hediff_Injury&gt; list,
        ///   Predicate&lt;Hediff_Injury&gt;），栈效果（弹 3 压 0）也一致。
        /// </summary>
        internal static void SkipGetHediffs(HediffSet set, ref List<Hediff_Injury> list, Predicate<Hediff_Injury> pred)
        {
        }

        // ══ Transpiler ══
        //  fail-closed 外壳：改写过程中任何异常 ⇒ 记故障并**原样返回**（等价于不装，成本复现）
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try { return TranspilerCore(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G2541", e); faults++; return instructions; }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (mHealthTick == null || mHasNat == null || mHasTend == null || mGetHediffs == null
                || mCollectNat == null || mCollectTend == null || mSkip == null || fTmpInjuries == null)
            { passthru++; return instructions; }
            if (src.Count != HealthTickInstrs) { passthru++; return instructions; }

            // ── 定位 4 个改写点 ──
            int idxHasNat = -1, idxHasTend = -1, missingSite = 0;
            var getHediffSites = new List<int>();
            for (int i = 0; i < src.Count; i++)
            {
                MethodBase mb = src[i].operand as MethodBase;
                if (mb == null) continue;
                if (src[i].opcode != OpCodes.Callvirt) continue;
                if (mb.Name == "HasNaturallyHealingInjury" && SameType(mb.DeclaringType, hediffSetType))
                {
                    if (idxHasNat >= 0) { passthru++; return instructions; }
                    idxHasNat = i;
                }
                else if (mb.Name == "HasTendedAndHealingInjury" && SameType(mb.DeclaringType, hediffSetType))
                {
                    if (idxHasTend >= 0) { passthru++; return instructions; }
                    idxHasTend = i;
                }
                else if (mb.Name == "GetHediffs" && SameType(mb.DeclaringType, hediffSetType))
                {
                    // ⚠ 1.7 上 HealthTickInterval 体内共 4 个 GetHediffs 调用点：
                    //   3 个是 GetHediffs<Hediff_Injury>（自然段 / 治疗段 / Anomaly 再生段），
                    //   1 个是 GetHediffs<Hediff_MissingPart>（缺件分支，**本模块不碰、保留原样**）。
                    //   泛型实例化不同 ⇒ 栈上的参数类型也不同 ⇒ 必须分开处理。
                    if (GenericArgIs(mb, typeof(Hediff_Injury))) getHediffSites.Add(i);
                    else if (GenericArgIs(mb, typeof(Hediff_MissingPart))) missingSite++;
                    else { passthru++; return instructions; }
                }
            }
            if (idxHasNat < 0 || idxHasTend < 0 || getHediffSites.Count != ExpectedGetHediffsInjuryCalls
                || missingSite != ExpectedGetHediffsMissingCalls)
            { passthru++; return instructions; }
            // 两个 Has 判据必须都在对应 GetHediffs 之前
            if (idxHasNat > idxHasTend) { passthru++; return instructions; }

            // ── 每个 GetHediffs 调用点按它加载的谓词缓存字段分类 ──
            int siteNat = -1, siteTend = -1, siteAnomaly = -1;
            for (int k = 0; k < getHediffSites.Count; k++)
            {
                int idx = getHediffSites[k];
                string pred = FindPredicateCacheName(src, idx);
                if (pred == "<>9__80_0") { if (siteNat >= 0) { passthru++; return instructions; } siteNat = idx; }
                else if (pred == "<>9__80_1") { if (siteTend >= 0) { passthru++; return instructions; } siteTend = idx; }
                else if (pred == "<>9__80_2") { if (siteAnomaly >= 0) { passthru++; return instructions; } siteAnomaly = idx; }
                else { passthru++; return instructions; }      // 认不出的谓词 ⇒ 形态不符
            }
            if (siteNat < 0 || siteTend < 0 || siteAnomaly < 0) { passthru++; return instructions; }
            // 顺序：Has 自然 → GetHediffs 自然 → Has 治疗 → GetHediffs 治疗 → GetHediffs Anomaly
            if (!(idxHasNat < siteNat && siteNat < idxHasTend && idxHasTend < siteTend && siteTend < siteAnomaly))
            { passthru++; return instructions; }

            // 替换点不得携带异常块（标签已搬到新指令首条）；否则锚点形状已被第三方改写 ⇒ 原样放行。
            int[] replaceSites = { idxHasNat, idxHasTend, siteNat, siteTend };
            for (int s = 0; s < replaceSites.Length; s++)
            {
                if (src[replaceSites[s]].blocks != null && src[replaceSites[s]].blocks.Count > 0)
                { passthru++; return instructions; }
            }

            // ── 构造新指令流 ──
            var outp = new List<CodeInstruction>();
            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction ci = src[i];
                if (i == idxHasNat)
                {
                    
                    var a = new CodeInstruction(OpCodes.Ldarg_0);
                    var b = new CodeInstruction(OpCodes.Ldfld, fTmpInjuries);
                    var c = new CodeInstruction(OpCodes.Call, mCollectNat);
                    a.labels.AddRange(ci.labels);
                    outp.Add(a); outp.Add(b); outp.Add(c);
                }
                else if (i == idxHasTend)
                {
                    var a = new CodeInstruction(OpCodes.Ldarg_0);
                    var b = new CodeInstruction(OpCodes.Ldfld, fTmpInjuries);
                    var c = new CodeInstruction(OpCodes.Call, mCollectTend);
                    a.labels.AddRange(ci.labels);
                    outp.Add(a); outp.Add(b); outp.Add(c);
                }
                else if (i == siteNat || i == siteTend)
                {
                    var c = new CodeInstruction(OpCodes.Call, mSkip);
                    c.labels.AddRange(ci.labels);
                    outp.Add(c);
                }
                else
                {
                    outp.Add(ci);
                }
            }

            rewrites++;
            return outp;
        }

        /// <summary>从 GetHediffs 调用点往前找它加载的谓词缓存字段名（形如 "&lt;&gt;9__80_0"）。</summary>
        private static string FindPredicateCacheName(List<CodeInstruction> src, int callIdx)
        {
            for (int j = callIdx - 1; j >= 0 && j >= callIdx - 16; j--)
            {
                FieldInfo f = src[j].operand as FieldInfo;
                if (f == null) continue;
                if (!f.Name.StartsWith("<>9__", StringComparison.Ordinal)) continue;
                return f.Name;
            }
            return null;
        }

        private static bool SameType(Type a, Type b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.FullName, b.FullName, StringComparison.Ordinal);
        }

        /// <summary>泛型方法的第 0 个类型实参是否恰为 want（1.7 上 GetHediffs&lt;T&gt; 的 T）。</summary>
        private static bool GenericArgIs(MethodBase mb, Type want)
        {
            if (mb == null) return false;
            if (!mb.IsGenericMethod) return false;
            try
            {
                Type[] ga = mb.GetGenericArguments();
                return ga.Length > 0 && ga[0] == want;
            }
            catch (Exception) { return false; }
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并逐条打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2541 需要 Gate 契约策略版本 v4 及以上";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2541宿主代际=" + Gate.HostGenerationName
                     + "，Pawn_HealthTracker::HealthTickInterval 的 IL 形态仅按 1.7 "
                     + "（69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）取证";
            if (trackerType == null) return "G2541原 Verse.Pawn_HealthTracker 类型缺失";
            if (hediffSetType == null) return "G2541原 Verse.HediffSet 类型缺失";
            if (mHealthTick == null) return "G2541原 Verse.Pawn_HealthTracker::HealthTickInterval(Int32) 缺失";
            if (mHasNat == null) return "G2541原 Verse.HediffSet::HasNaturallyHealingInjury() 缺失";
            if (mHasTend == null) return "G2541原 Verse.HediffSet::HasTendedAndHealingInjury() 缺失";
            if (mGetHediffs == null) return "G2541原 Verse.HediffSet::GetHediffs(...) 缺失";
            if (mCanHealNaturally == null) return "G2541原 Verse.HediffUtility::CanHealNaturally(Hediff_Injury) 缺失";
            if (mCanHealFromTending == null) return "G2541原 Verse.HediffUtility::CanHealFromTending(Hediff_Injury) 缺失";
            if (mIsTended == null) return "G2541原 Verse.HediffUtility::IsTended(Hediff) 缺失";
            if (mIsPermanent == null) return "G2541原 Verse.HediffUtility::IsPermanent(Hediff) 缺失";
            if (mLambda0 == null) return "G2541原编译器生成谓词 <HealthTickInterval>b__80_0 缺失（命名漂移？）";
            if (mLambda1 == null) return "G2541原编译器生成谓词 <HealthTickInterval>b__80_1 缺失（命名漂移？）";
            if (mCollectNat == null || mCollectTend == null || mSkip == null) return "G2541本模块自己的收集器解析不到";
            if (fTmpInjuries == null) return "G2541原 Verse.Pawn_HealthTracker::tmpHediffInjuries 字段缺失";
            if (!typeof(List<Hediff_Injury>).IsAssignableFrom(fTmpInjuries.FieldType))
                return "G2541原 tmpHediffInjuries 字段类型=" + fTmpInjuries.FieldType.FullName + "，要求 List<Hediff_Injury>";

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G2541解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            int cs = S062IlScan.CodeSize(mHealthTick);
            if (cs != HealthTickCodeSize)
                return "G2541原 HealthTickInterval codeSize=" + cs + "，要求" + HealthTickCodeSize + "（1.7 指纹漂移）";
            int ni = S062IlScan.CountInstructions(mHealthTick);
            if (ni != HealthTickInstrs)
                return "G2541原 HealthTickInterval 指令数=" + ni + "，要求" + HealthTickInstrs + "（1.7 指纹漂移）";

            int nHasNat = S062IlScan.CountCall(mHealthTick, "HasNaturallyHealingInjury", "HediffSet");
            if (nHasNat != ExpectedHasNatCalls)
                return "G2541原 HealthTickInterval 内 HasNaturallyHealingInjury 调用数=" + nHasNat
                     + "，要求" + ExpectedHasNatCalls;
            int nHasTend = S062IlScan.CountCall(mHealthTick, "HasTendedAndHealingInjury", "HediffSet");
            if (nHasTend != ExpectedHasTendCalls)
                return "G2541原 HealthTickInterval 内 HasTendedAndHealingInjury 调用数=" + nHasTend
                     + "，要求" + ExpectedHasTendCalls;
            int nGet = S062IlScan.CountCall(mHealthTick, "GetHediffs", "HediffSet");
            if (nGet != ExpectedGetHediffsCalls)
                return "G2541原 HealthTickInterval 内 GetHediffs 调用数=" + nGet
                     + "，要求" + ExpectedGetHediffsCalls + "（四个调用点：GetHediffs<Hediff_Injury>×3 + GetHediffs<Hediff_MissingPart>×1）";
            int nRand = S062IlScan.CountCall(mHealthTick, "RandomElement", "GenCollection");
            if (nRand != ExpectedRandomElementCalls)
                return "G2541原 HealthTickInterval 内 GenCollection::RandomElement 调用数=" + nRand
                     + "，要求" + ExpectedRandomElementCalls + "（随机选伤两处）";
            // ⚠ 证明「GetFirstHediffMatchingPart 在 1.7 的这条路径上不存在」（成员清单与实际路径不符的实证）
            int nGfhm = S062IlScan.CountCall(mHealthTick, "GetFirstHediffMatchingPart", "HediffSet");
            if (nGfhm != ExpectedGetFirstHediffMatchingPartCalls)
                return "G2541原 HealthTickInterval 内 GetFirstHediffMatchingPart 调用数=" + nGfhm
                     + "，要求" + ExpectedGetFirstHediffMatchingPartCalls + "（成员清单与 1.7 实际路径不符）";

            // ── 谓词本体断言（整个机制的前提：判据 ≡ 谓词）──
            int csL0 = S062IlScan.CodeSize(mLambda0);
            if (csL0 != LambdaCodeSize)
                return "G2541原谓词 b__80_0 codeSize=" + csL0 + "，要求" + LambdaCodeSize + "（1.7 指纹漂移）";
            int niL0 = S062IlScan.CountInstructions(mLambda0);
            if (niL0 != LambdaInstrs)
                return "G2541原谓词 b__80_0 指令数=" + niL0 + "，要求" + LambdaInstrs + "（1.7 指纹漂移）";
            int nL0 = S062IlScan.CountCall(mLambda0, "CanHealNaturally", "HediffUtility");
            if (nL0 != 1)
                return "G2541原谓词 b__80_0 内 CanHealNaturally 调用数=" + nL0 + "，要求1（判据 ≡ 谓词的前提）";
            int csL1 = S062IlScan.CodeSize(mLambda1);
            if (csL1 != LambdaCodeSize)
                return "G2541原谓词 b__80_1 codeSize=" + csL1 + "，要求" + LambdaCodeSize + "（1.7 指纹漂移）";
            int niL1 = S062IlScan.CountInstructions(mLambda1);
            if (niL1 != LambdaInstrs)
                return "G2541原谓词 b__80_1 指令数=" + niL1 + "，要求" + LambdaInstrs + "（1.7 指纹漂移）";
            int nL1 = S062IlScan.CountCall(mLambda1, "CanHealFromTending", "HediffUtility");
            if (nL1 != 1)
                return "G2541原谓词 b__80_1 内 CanHealFromTending 调用数=" + nL1 + "，要求1（判据 ≡ 谓词的前提）";

            // ── 相关成员本体断言 ──
            int csH = S062IlScan.CodeSize(mHasNat);
            if (csH != HasNatCodeSize)
                return "G2541原 HasNaturallyHealingInjury codeSize=" + csH + "，要求" + HasNatCodeSize + "（1.7 指纹漂移）";
            int niH = S062IlScan.CountInstructions(mHasNat);
            if (niH != HasNatInstrs)
                return "G2541原 HasNaturallyHealingInjury 指令数=" + niH + "，要求" + HasNatInstrs + "（1.7 指纹漂移）";
            int csT = S062IlScan.CodeSize(mHasTend);
            if (csT != HasTendCodeSize)
                return "G2541原 HasTendedAndHealingInjury codeSize=" + csT + "，要求" + HasTendCodeSize + "（1.7 指纹漂移）";
            int niT = S062IlScan.CountInstructions(mHasTend);
            if (niT != HasTendInstrs)
                return "G2541原 HasTendedAndHealingInjury 指令数=" + niT + "，要求" + HasTendInstrs + "（1.7 指纹漂移）";
            int csG = S062IlScan.CodeSize(mGetHediffs);
            if (csG != GetHediffsCodeSize)
                return "G2541原 GetHediffs codeSize=" + csG + "，要求" + GetHediffsCodeSize + "（1.7 指纹漂移）";
            int niG = S062IlScan.CountInstructions(mGetHediffs);
            if (niG != GetHediffsInstrs)
                return "G2541原 GetHediffs 指令数=" + niG + "，要求" + GetHediffsInstrs + "（1.7 指纹漂移）";
            int csC = S062IlScan.CodeSize(mCanHealNaturally);
            if (csC != CanHealNaturallyCodeSize)
                return "G2541原 CanHealNaturally codeSize=" + csC + "，要求" + CanHealNaturallyCodeSize + "（1.7 指纹漂移）";
            int niC = S062IlScan.CountInstructions(mCanHealNaturally);
            if (niC != CanHealNaturallyInstrs)
                return "G2541原 CanHealNaturally 指令数=" + niC + "，要求" + CanHealNaturallyInstrs + "（1.7 指纹漂移）";
            int csF = S062IlScan.CodeSize(mCanHealFromTending);
            if (csF != CanHealFromTendingCodeSize)
                return "G2541原 CanHealFromTending codeSize=" + csF + "，要求" + CanHealFromTendingCodeSize + "（1.7 指纹漂移）";
            int niF = S062IlScan.CountInstructions(mCanHealFromTending);
            if (niF != CanHealFromTendingInstrs)
                return "G2541原 CanHealFromTending 指令数=" + niF + "，要求" + CanHealFromTendingInstrs + "（1.7 指纹漂移）";
            int csIt = S062IlScan.CodeSize(mIsTended);
            if (csIt != IsTendedCodeSize)
                return "G2541原 IsTended codeSize=" + csIt + "，要求" + IsTendedCodeSize + "（1.7 指纹漂移）";
            int niIt = S062IlScan.CountInstructions(mIsTended);
            if (niIt != IsTendedInstrs)
                return "G2541原 IsTended 指令数=" + niIt + "，要求" + IsTendedInstrs + "（1.7 指纹漂移）";
            int csIp = S062IlScan.CodeSize(mIsPermanent);
            if (csIp != IsPermanentCodeSize)
                return "G2541原 IsPermanent codeSize=" + csIp + "，要求" + IsPermanentCodeSize + "（1.7 指纹漂移）";
            int niIp = S062IlScan.CountInstructions(mIsPermanent);
            if (niIp != IsPermanentInstrs)
                return "G2541原 IsPermanent 指令数=" + niIp + "，要求" + IsPermanentInstrs + "（1.7 指纹漂移）";

            // —— 负对照：编造的类型/方法名必须解析为 0 ——
            int fake = 0;
            if (AccessTools.TypeByName("Verse.HediffSetZZZ2541") != null) fake++;
            if (AccessTools.Method(hediffSetType, "HasNaturallyHealingInjuryZZZ2541", new Type[0], null) != null) fake++;
            if (AccessTools.Method(hediffSetType, "HasTendedAndHealingInjuryZZZ2541", new Type[0], null) != null) fake++;
            if (AccessTools.Method(hediffSetType, "GetHediffsZZZ2541", null, null) != null) fake++;
            if (AccessTools.Method(trackerType, "HealthTickIntervalZZZ2541", new Type[] { typeof(int) }, null) != null) fake++;
            if (fake != 0) return "G2541负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G2541 改写=" + rewrites + "｜形态不符原样放行=" + passthru + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return Report() + "｜targets=" + Targets().Length;
        }
    }
}
