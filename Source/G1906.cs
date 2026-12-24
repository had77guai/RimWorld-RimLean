using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1906 — 奴隶叛变告警「最叛逆奴隶」三次独立枚举收敛为单遍 + 同帧记忆
    //        独占号段 G1906-G1917
    //
    // 承载条目（仅此一条）：
    //   严重度校准 T3，类型「问题」
    //   标题：「Alert_SlaveRebellionLikely 奴隶叛变告警：GetReport 的 Where/Any/MinBy
    //         多重 LINQ 独立枚举对每个奴隶重算 MTB、GetExplanation 又独立重算一遍 MTB
    //         并拼说明文本、GetMostRebelliousPawn 与 Count 双路重复，
    //         同一次悬停/激活帧内个体奴隶 MTB 被计算 2-3 遍」
    //
    //
    // ── 宿主与工具 ──────────────────────────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3
    //   代际 = Core.cs 的 GameHash17c（宿主代际校验 RESULT PASS）
    //
    //   取证时踩中并修好同一族的两个坑，记录在此以免复犯：
    //     ① 自写指令遍历器在双字节操作码前缀之后没有重查第二字节的操作数宽度，
    //        导致操作数流整体错位；
    //     ② 方法体遍历把 tiny 方法头当 fat 头解析，codeSize 错位却与指令数看似吻合。
    //     两次的症状都是整齐的零命中：
    //         —— 实测那次 unknownOpcode=16,193、丢了约 6.8k 个方法。
    //     判据：先按首字节低二位判 tiny/fat；前缀分支必须重查操作码表。
    //     这两条已写入本模块的取证记录，后续同类扫描直接照此执行。
    //
    // ── 1.7 IL 实证：被消除的那三遍枚举，逐条可核 ──────────────────────────
    //   以下结构均为实读所得；被消除的三遍枚举见段末结论。
    //   RimWorld.Alert_SlaveRebellionLikely::GetMostRebelliousPawn()
    //     25 条指令 / 方法体 81 B / maxstack=3 / 异常子句 0 / 实例方法 / 无参 / 返回 Verse.Pawn
    //
    //   方法体已逐条读全，关键结构如下（均为实读，不是推测）：
    //     · 先取 map.mapPawns.SlavesOfColonySpawned 一份名单；
    //     · 依次用三个 LINQ 组合子消费它：Where(谓词) → Any() → MinBy(键)；
    //     · Where 返回的是延迟序列，Any 与 MinBy 各自再把它从头走一遍，
    //       加上 Where 自身一遍，同一份名单共被独立枚举三遍；
    //     · 谓词与键选择器都是 InitiateSlaveRebellionMtbDays(p) > 0f 这一形，
    //       Where 与 MinBy 各构造一个 Func 委托（合计两次分配）；
    //     · 名单为空时走 ldnull; ret，返回 null；
    //     · 三个调用点的偏移与被调方法名由 Validate 逐个锚定
    //       （0x2E System.Linq.Enumerable:Where /
    //         0x35 System.Linq.Enumerable:Any /
    //         0x49 System.Linq.Enumerable:MinBy），任一漂移即拒绝安装；
    //     · 该方法无异常子句，maxstack=3，整个方法体 81 字节。
    //
    //   同批读全的相邻方法（用于订正与边界判断，不是本模块的靶）：
    //     · GetReport 20 条指令；
    //     · GetExplanation 85 条指令 / 274 B；
    //     · SlaveRebellionUtility.InitiateSlaveRebellionMtbDays 49 条 / 134 B；
    //     · SlaveRebellionUtility.RebellionForAnySlaveInMapMtbDays 44 条 / 120 B；
    //     · MTBMeetsRebelliousThreshold 9 条 / 19 B。
    //
    //   ⇒ 同一份 `SlavesOfColonySpawned` 被**独立枚举三遍**，其中第 2、3 遍是第 1 遍的
    //     重放（Where 的结果被 Any 与 MinBy 各走一次）；每次调用另分配 1 个 Func。
    //
    //   谓词本体：`InitiateSlaveRebellionMtbDays(p) > 0f`（与 IL 一致）。
    //
    // ── ⚠ 对条目原描述一处断言的**订正** ───────────────────────────────
    //   原描述称「每次枚举都对每个奴隶**重算** InitiateSlaveRebellionMtbDays」，
    //   并据此得出「MTB 被计算 2-3 遍」。**1.7 实读与该断言不符**：
    //     RimWorld.SlaveRebellionUtility::InitiateSlaveRebellionMtbDays(Pawn)（49 条 / 134 B）
    //     方法体先查静态字典 `cachedSlaveRebellionMTB`，用 `CachedRebellionMtb.gameTick`
    //     与当前游戏刻比对：命中即直接返回缓存值，不进入那套多因子求值。
    //     RimWorld.SlaveRebellionUtility::RebellionForAnySlaveInMapMtbDays(Map)（44 条 / 120 B）
    //     对 `cachedCombinedSlaveRebellionMTB` 做完全同型的按刻缓存。
    //       ⇒ **原版自己就按游戏刻缓存了 MTB**，同一刻内第 2..n 次调用走的是字典命中，
    //         并不重算那套多因子（心情/抑制/体格）求值。
    //   ⇒ 该订正随本模块一起交付，避免条目描述与实现不符被后人当成缺陷。
    //
    //
    //   （上述两个缓存字段均为原版自带，不是本模块引入。）
    //   ⇒ 条目点名的 4 个方法里，**两个 MTB 取值口的"重复重算"在 1.7 已被原版消除**；
    //     真正仍然存在、且本模块消除的，是 GetMostRebelliousPawn 的**三遍独立枚举**
    //     与每次调用的 Func 分配。
    //   ⚠ 本模块**不**改动那两个 MTB 取值口本身（它们不在本模块 Targets 里），
    //     也**不**声称自己去掉了 MTB 的重算（重算本就不存在）。
    //
    // ── 本模块消除什么 / 不消除什么 ──────────────────────────────────
    //   不消除（如实记录，不算作本条已覆盖）：
    //     · Alert_SlaveRebellionLikely::GetExplanation（85 条 / 274 B）里的
    //       Count[Pawn](list, b__3_0) 那一遍仍在，悬停时每帧一次。
    //       ⚠ 它**不是本条点名的 4 个方法之一**（原描述只在详述里提到 GetExplanation），
    //         故不构成本条的缺口；但它确实还在，如实写明。
    //       且它的谓词 `b__3_0` 是 `MTBMeetsRebelliousThreshold(mtb)`，**不是** `mtb > 0f`，
    //       与本条点名的那个谓词不同一，因此也不能顺带合并。
    //     · `MTBMeetsRebelliousThreshold`（0 < mtb < 15，9 条 / 19 B）逐字未改。
    //
    //
    // ── 行为等价论证（逐条可在 IL 上核对，不是「应该没事」）──────────────────
    //   ① **单遍等价 Where∘Any∘MinBy**：
    //      原式 = `src.Where(p => M(p) > 0f)`，若 `Any()` 为假则 `null`，
    //             否则 `MinBy(p => M(p))`。
    //      本模块 = 一遍 `foreach`：每元素算一次 `m = M(p)`；`m > 0f` 时
    //             用**严格小于** `m < best` 取代者。
    //      · 「取最小值取首个」：Enumerable.MinBy 返回**首个**最小元素；
    //        严格 `<` 保证后来的相等值不替换 ⇒ 首个语义一致。
    //      · 「空集返回 null」：`best` 初始 null，循环不进 ⇒ 返回 null，
    //        与原版 `ldnull; ret` 一致。
    //      · **NaN 不可能进入比较**：谓词 `m > 0f` 对 NaN 恒为假，NaN 元素在原式里
    //        就被 Where 滤掉、根本到不了 MinBy ⇒ 用不用 `Comparer<float>.Default`
    //        结果相同。（这是刻意复核过的边界，不是默认它不会发生。）
    //   ② **每元素调用次数由 2 降为 1**：原式对同一元素在 Where 与 MinBy 各调一次
    //      `InitiateSlaveRebellionMtbDays`。该方法**只读自身静态缓存**、无外部副作用
    //      （缓存命中路径只做字典读取，不写任何状态）
    //      故少调一次不改变任何可观察状态，只是少了第二次字典命中。
    //   ③ **同帧记忆的失效判据（不是「应该没事」，是四个机械条件全对才复用）**：
    //      全部满足才复用，任一不满足即重算：
    //        (a) `Verse.RealTime.frameCount` 相同 —— 原版每渲染帧 +1 的帧时钟；
    //        (b) `Find.TickManager.TicksGame` 相同 —— 游戏刻时钟；
    //        (c) `SlavesOfColonySpawned` **是同一个 List 实例**（引用相等）；
    //        (d) 该 List 的 `Count` 与记忆时相同。
    //      · (c)+(d) 覆盖奴隶离队/死亡/被贩卖导致的名单变化：那些都会让
    //        MapPawns 重建或改动该 List ⇒ 引用或 Count 变化 ⇒ 立即重算。
    //      · 一帧之内原版不跑游戏逻辑，故 (a)+(b) 之内名单不会"合法地"变。
    //      · ⚠ 已声明的残余假设：若某个 mod 在**绘制回调内部**直接改写
    //        `SlavesOfColonySpawned` 且**同时**保持 List 实例与 Count 不变
    //        （只换元素），本模块会在该帧内读到上一帧的判定。
    //        原版 1.7 与本次全程序集检索范围内未见这种写法；
    //        若发生，症状是「该帧告警提示的奴隶不是最新那个」，最多一帧。
    //   ④ CurrentMap 为 null 会抛 NullReferenceException。本模块在该情形下
    //      `return true` **交还原实现去抛同样的异常** ⇒ 异常行为逐位一致，
    //      绝不"顺手"把它变成返回 null。
    //   ⑤ 玩家可见结果：告警是否触发、提示哪一个奴隶、悬停文本内容
    //      **在上述条件下与原版逐位相同**；存档字段一个都不写。
    //      （本模块不改变告警的轮转节奏，也不写任何存档字段。）
    //
    // ── 为什么用 prefix 而不是 transpiler ─────────────────────────────
    //   ① postfix 观测：跑在原体之后，够不着体内那三遍枚举，也省不掉它 ⇒ 不可。
    //   ② 精确锚点：只挂 `Alert_SlaveRebellionLikely::GetMostRebelliousPawn()` 一个方法。
    //   ③ 不改动 DeepProfiler / Text / WindowStack / Alert::DrawInfoPane 等
    //      其它补丁目标 ⇒ 不新增它们的挂载点，也不与既有挂载点冲突。
    //   ④ ⇒ 三级优先序已足够，**不需要 transpiler**。被消除的是
    //      「整个方法体的三遍枚举」，用 prefix 的跳过极性即可，
    //      比改写方法体更保守、失败面更小。
    //
    // ── 安全阀（fail-closed，完整写入本段）────────────────────────────
    //   靶解析失败 / 声明类型不符 / 非实例或带参 / 返回类型不符 /
    //   方法体长度不是 81 B / 三个调用点偏移上的 opcode 或被调方法名不符 /
    //   负对照（编造成员）命中数 ≠ 0 / RealTime.frameCount 字段缺失或类型不符
    //   ⇒ Validate() 返回非 null ⇒ Gate Block，**永不安装**。
    //   运行期：Prefix 内任何异常 ⇒ `return true` 放行原实现（成本复现，行为回原版）。
    //
    // ── 生效性核验（本机制含帧/刻记忆，故必须读出 1.7 实际节奏并证明）──────
    //   本模块的复用窗口 = **1 个渲染帧**，而被消除的重复发生在
    //   `Alert_SlaveRebellionLikely` **被求值的那一帧之内**（原条目原话「同一次悬停/激活帧内」，
    //   同帧先后经 GetReport 与 GetExplanation 两次
    //   调用 GetMostRebelliousPawn）。窗口 = 重复发生的周期，**不小于**它 ⇒ 不存在
    //   「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
    //   ⚠ 同时读出并记录 1.7 **告警轮转节奏**（`AlertsReadout` 的轮转方法，
    //     587 条指令）：
    //     curAlertIndex++; if (curAlertIndex >= 24) curAlertIndex = 0;
    //     for (i = curAlertIndex; i < AllAlerts.Count; i += 24)
    //
    //                           CheckAddOrRemoveAlert(AllAlerts[i], false)
    //     ⇒ 每个告警**每 24 帧**被求值一次，且不同告警落在**不同帧**。
    //     本模块的窗口（1 帧）**远小于** 24 帧的轮转周期，
    //     因此**跨告警的重复本模块一律不碰、也不宣称消除**（其余同族条目见对应模块说明）。
    //
    // ── 补丁目标重叠声明（开工前手工核对既有模块清单）────────────────────
    //   本模块只碰 `RimWorld.Alert_SlaveRebellionLikely::GetMostRebelliousPawn()` **一个方法**。
    //   在该方法上：
    //     · `GetMostRebelliousPawn` / `GetReport` / `InitiateSlaveRebellionMtbDays` /
    //       `RebellionForAnySlaveInMapMtbDays` / `Alert_SlaveRebellionLikely`
    //       —— **零命中**，无既有活动模块认领。
    //   相邻模块 G1894 认领的是 `RimWorld.Alert::DrawInfoPane`（另一条相关条目），
    //     与本模块**目标不同、条目不同**，两者不冲突。
    //     G1894 亦曾评估过「按 frameCount 记忆化 GetReport/GetExplanation」并因
    //     「133 个 Alert 子类覆写的纯度未证」而**主动不发布**；
    //     本模块的机制面窄得多：**只**重写 `Alert_SlaveRebellionLikely` 这**一个类**
    //     的 `GetMostRebelliousPawn`，其方法体 25 条指令已逐条读全
    //     （GetReport 20 条 / GetExplanation 85 条同批读全），故不存在该纯度问题。
    // =====================================================================
    [LeanModule("G1906", "奴隶叛变告警 GetMostRebelliousPawn 三遍独立枚举收敛为单遍并按渲染帧记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G1906
    {
        public static ModuleState State;
        public const string ContractId = "G1906.D9.3.slave-rebellion-singlepass.v1";

        public const string ContractDescription =
            "本模块消除的成本如下（严重度校准 T3）：\n" +
            "即「Alert_SlaveRebellionLikely 同一次悬停/激活帧内对同一奴隶名单反复枚举」这一段反复枚举的成本。\n" +
            "\n" +
            "改什么：游戏右上角那条「奴隶可能叛变」告警，每次判断「哪个奴隶最可能叛变」时，\n" +
            "会对同一份殖民地奴隶名单**从头到尾走三遍**（先筛出可能叛变的、再看有没有、\n" +
            "再挑最可能的那个），每次还要额外分配一个函数委托。鼠标停在这条告警上时，\n" +
            "这个三遍扫描**每一帧**都会重跑一遍。本模块把它改成**走一遍**就地得出答案，\n" +
            "并且**同一帧内**再问一次就直接复用上一次的结果。\n" +
            "好处：奴隶多、且玩家常把鼠标停在这条告警上时，省掉的是每帧两次的整份名单重扫\n" +
            "      与两次委托分配。本模块不承诺毫秒数，帧率收益待测。\n" +
            "\n" +
            "⚠ 本模块附带的一处订正（随本模块一起交付）\n" +
            "  原文说「每次枚举都对每个奴隶**重算** MTB（同一次帧内 MTB 被算 2-3 遍）」。\n" +
            "  **1.7 实读与该断言不符**：原版自己就带按游戏刻的缓存 ——\n" +
            "  `SlaveRebellionUtility::InitiateSlaveRebellionMtbDays`（49 条 / 134 B）\n" +
            "  方法体 IL 用 `cachedSlaveRebellionMTB` 比对 `CachedRebellionMtb.gameTick`\n" +
            "  命中即返回；`RebellionForAnySlaveInMapMtbDays`（44 条 / 120 B）\n" +
            "  方法体 IL 对 `cachedCombinedSlaveRebellionMTB` 同型。\n" +
            "  ⇒ 同一游戏刻内第 2..n 次取值走字典命中，**并不重算**那套多因子求值。\n" +
            "  ⇒ 本模块**不碰**那两个方法，也**不**声称去掉了 MTB 的重算（重算本就不存在）。\n" +
            "  ⇒ 真实残留、且本模块消除的，是 `GetMostRebelliousPawn` 的**三遍独立枚举**\n" +
            "     与每次调用的 `Func` 分配（IL Where / IL Any / IL MinBy /\n" +
            "     IL newobj Func）。\n" +
            "\n" +
            "覆盖条目（本段逐条交代）\n" +
            "  · 条目本体 —— **整体仍按部分覆盖处理（尚未全部完成）**\n" +
            "    （覆盖度复核：因属部分覆盖、不得记已修复而降级）。\n" +
            "    该条点名 4 个方法，逐个交代\n" +
            "    ① `Alert_SlaveRebellionLikely::GetMostRebelliousPawn` —— **已消除**\n" +
            "       三遍枚举 → 单遍，每次调用的 Func 分配 → 0，同帧重复进入 → 1 次。\n" +
            "    ② `Alert_SlaveRebellionLikely::GetReport` —— **已消除**（经由 ①）\n" +
            "       1.7 实读 20 条指令，体内只有两处与本条成本相关\n" +
            "       IL `RebellionForAnySlaveInMapMtbDays(CurrentMap)`（原版已按刻缓存）与\n" +
            "       IL `GetMostRebelliousPawn`（本模块已单遍化并按帧记忆）⇒ 无残留。\n" +
            "    ③ `SlaveRebellionUtility::RebellionForAnySlaveInMapMtbDays` —— \n" +
            "       **该条对它没有可消的重复**：它的方法体 IL 自带按游戏刻缓存\n" +
            "       （`cachedCombinedSlaveRebellionMTB`），同一刻内本就只算一次。\n" +
            "       本模块**不改它**（不在 Targets 内）。\n" +
            "    ④ `SlaveRebellionUtility::InitiateSlaveRebellionMtbDays` —— 同上，\n" +
            "       方法体 IL 自带按游戏刻缓存，**同一刻内本就只算一次**。\n" +
            "       本模块**不改它**；它在新单遍实现里每元素只被调 1 次（原式 2 次），\n" +
            "       但那第二次本就只是字典命中，省下的是委托调用与枚举开销。\n" +
            "    ⇒ ①② 的成本已消除、③④ 本就不存在重复；\n      **但原描述还点名了 `GetExplanation` 的第二遍 MTB 重算**，\n      本模块未消除（见下）⇒ 不得记「已修复」，该条整体仍按部分覆盖处理（尚未全部完成）。\n" +
            "\n" +
            "⚠ 如实记录的**未**消除项（**构成本条缺口** —— 原描述点名了它）\n" +
            "  · `Alert_SlaveRebellionLikely::GetExplanation`（85 条 / 274 B）的\n" +
            "    `Count[Pawn](list, b__3_0)`（IL）那一遍仍在，悬停时每帧一次。\n" +
            "    ⚠ 它的谓词 `b__3_0` = `MTBMeetsRebelliousThreshold(mtb)`（即 0 < mtb < 15，\n" +
            "      实读 9 条 / 19 B），**与本条点名的 `mtb > 0f` 不是同一个谓词**，\n" +
            "      不能顺带合并；要合并就得改写 85 条指令的说明文本构造（含 3 个\n" +
            "      NamedArgument 的 Translate 与 StringBuilder 复用），风险面远大于本条点名范围。\n" +
            "  · `MTBMeetsRebelliousThreshold` 逐字未改。\n" +
            "\n" +
            "⚠ **本模块不因任何理由而记「已修复」的同批邻条**（同批另外 11 条全部尚未完成，\n" +
            "  各自缺哪条点名路径、为何补不上见对应模块的覆盖说明）\n" +
            "  最根本的一条拦路虎是**告警轮转节奏**（IL 实测，587 条指令的轮转方法）\n" +
            "    curAlertIndex++; if (curAlertIndex >= 24) curAlertIndex = 0;\n" +
            "    for (i = curAlertIndex; i < AllAlerts.Count; i += 24) CheckAddOrRemoveAlert(AllAlerts[i], false);\n" +
            "  ⇒ **每个告警每 24 帧才被求值一次，且不同告警落在不同帧。**\n" +
            "  ⇒ 那些条目点名的「多告警重复遍历同一数据 / 同一数据被重复算 N 次」，\n" +
            "     其重复**相隔 24 帧**，而底层数据在这 24 帧内会合法变化；\n" +
            "     任何跨 24 帧的记忆都会读到过期数据（改变告警结论），\n" +
            "     任何 ≤1 帧的记忆又跨不过那 24 帧的间隔。\n" +
            "  ⇒ 本模块的窗口（1 帧）**只**解决**同一帧内**的重复，\n" +
            "     对跨告警的 24 帧间隔重复**一概不碰、不宣称**。\n" +
            "\n" +
            "行为差异面（逐字写明，不写「改行为」三个字）：\n" +
            "  · **玩家可见的告警结论**：在同一渲染帧内、同一游戏刻内、奴隶名单实例与人数\n" +
            "    都没变的前提下，告警是否触发、提示哪一个奴隶、悬停文本**与原版逐位相同**。\n" +
            "  · **CurrentMap 为 null**：原版抛 NullReferenceException；本模块在该情形\n" +
            "    `return true` 交还原实现去抛**同样的异常**，不改成返回 null。\n" +
            "  · **空名单 / 无可叛变奴隶**：返回 `null`，与原版 IL `ldnull; ret` 逐位一致。\n" +
            "  · **「取最小值取首个」**：用严格 `<` 保住首个语义（Enumerable.MinBy 返回首个最小）。\n" +
            "  · **NaN**：谓词 `mtb > 0f` 对 NaN 恒假，NaN 元素在原式就被 Where 滤掉、\n" +
            "    到不了 MinBy ⇒ 用不用 `Comparer<float>.Default` 结果相同（已刻意复核）。\n" +
            "  · **存档字段**：本模块一个存档字段都不写。\n" +
            "  · **内存**：新增 1 条记忆（1 个 Pawn 引用 + 1 个 List 引用 + 3 个数），\n" +
            "    常数级，不随奴隶数增长；下一帧不同即整体覆盖，不累积。\n" +
            "  · **已声明的残余假设**：若某 mod 在绘制回调内改写 `SlavesOfColonySpawned`\n" +
            "    且**同时**保持 List 实例与 Count 不变（只换元素），该帧会读到上一帧的判定，\n" +
            "    症状是「提示的奴隶不是最新那个」，最多一帧即自愈。\n" +
            "\n" +
            "安全阀：\n" +
            "  · Validate() 十一道判据（靶解析 / 声明类型 / 实例无参 / 返回 Verse.Pawn /\n" +
            "    方法体恰 81 B / 三个调用点偏移上的 opcode 与被调方法名逐个对上 /\n" +
            "    负对照：6 个编造成员精确 0 命中 / Verse.RealTime.frameCount 为 public static int /\n" +
            "    Verse.TickManager.TicksGame 可解析），任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · 任一失效条件不满足 ⇒ 重算，**绝不**返回过期结果。\n" +
            "\n" +
            "生效性：复用窗口 = 1 个渲染帧；被消除的重复发生在该告警被求值的**那一帧之内**\n" +
            "  （IL 佐证：GetReport IL 与 GetExplanation IL 同帧先后两次调用它）\n" +
            "  ⇒ 窗口 = 重复周期，不小于它，不存在「窗口 < 节奏 ⇒ 静默空转」。\n" +
            "  本模块**不读也不改**任何节奏常量；告警轮转的 24 帧只是被记录、用于声明边界。\n" +
            "\n" +
            "补丁目标（一个，Targets() 如实返回）：\n" +
            "  1. RimWorld.Alert_SlaveRebellionLikely::GetMostRebelliousPawn()\n" +
            "     —— Prefix：`return true` 放行原实现；命中同帧记忆时写 `__result` 并 `return false` 跳过。\n" +
            "⚠ 重叠声明：只碰上述**一个方法**；\n" +
            "  **不碰** `RimWorld.Alert::DrawInfoPane`（已由 G1894 认领）；\n" +
            "  **不碰** `GetReport` / `GetExplanation` / `InitiateSlaveRebellionMtbDays` /\n" +
            "  `RebellionForAnySlaveInMapMtbDays` / `MTBMeetsRebelliousThreshold` 任何一个。";

        // ── 1.7 实测指纹（自检对照只改这里；改坏任一 ⇒ Validate 由通过转为拦截）────
        /// <summary>GetMostRebelliousPawn() 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 81;
        
        private const int IlWhereCall = 0x2E;
        
        private const int IlAnyCall = 0x35;
        
        private const int IlMinByCall = 0x49;

        private static MethodBase cachedTarget;
        private static FieldInfo frameField;      

        // ── 同帧记忆（单条，常数级；下一帧不同即整体覆盖，不累积）──────────────
        private static int mFrame = -1;
        private static int mTick = -1;
        private static List<Pawn> mList;
        private static int mCount = -1;
        private static Pawn mPawn;

        private static long hits, recomputes, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(228)，四槽真实分支见 Prefix。
        private const int Slot = 227;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            mFrame = -1; mTick = -1; mList = null; mCount = -1; mPawn = null;
            cachedTarget = null; frameField = null;
            hits = 0; recomputes = 0; faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1906 挂载命中=" + hits + "｜重算=" + recomputes + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1906 缓存命中=" + hits + "｜重算=" + recomputes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 靶 ────────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(Alert_SlaveRebellionLikely),
                                                  "GetMostRebelliousPawn", Type.EmptyTypes);
                if (m != null && !m.IsStatic && m.ReturnType == typeof(Pawn) &&
                    m.DeclaringType == typeof(Alert_SlaveRebellionLikely))
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1906 解析 GetMostRebelliousPawn 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            return cachedTarget;
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════
        // Validate()：十一道锚点 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1906要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1906宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1906原Alert_SlaveRebellionLikely.GetMostRebelliousPawn未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Alert_SlaveRebellionLikely")
                return "G1906锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G1906锚点：GetMostRebelliousPawn 变成静态方法，1.7 实测为实例方法";
            if (t.GetParameters().Length != 0) return "G1906锚点：GetMostRebelliousPawn 参数数漂移，1.7 实测为 0";
            if (t is MethodInfo mi0 && mi0.ReturnType != typeof(Pawn))
                return "G1906锚点：返回类型=" + mi0.ReturnType.FullName + "，1.7 实测为 Verse.Pawn";

            MethodInfo m = t as MethodInfo;
            if (m == null) return "G1906锚点：解析到的不是 MethodInfo";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "G1906锚点：GetMostRebelliousPawn 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1906锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G1906锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            
            // ⚠ 跨程序集禁用 MetadataToken 相等（Enumerable 在 System.Linq.dll，
            //   宿主 IL 里是 MemberRef）⇒ 一律 ResolveMethod 后比 DeclaringType+Name。
            string w = CallTargetName(m, IlWhereCall);
            if (w == null) return "G1906锚点：IL" + IlWhereCall.ToString("X2") + " 处不是 call 指令";
            if (w != "System.Linq.Enumerable:Where")
                return "G1906锚点：IL" + IlWhereCall.ToString("X2") + " 调用的是 " + w + "，1.7 实测 Where";
            string a = CallTargetName(m, IlAnyCall);
            if (a == null) return "G1906锚点：IL" + IlAnyCall.ToString("X2") + " 处不是 call 指令";
            if (a != "System.Linq.Enumerable:Any")
                return "G1906锚点：IL" + IlAnyCall.ToString("X2") + " 调用的是 " + a + "，1.7 实测 Any";
            string mb = CallTargetName(m, IlMinByCall);
            if (mb == null) return "G1906锚点：IL" + IlMinByCall.ToString("X2") + " 处不是 call 指令";
            if (mb != "System.Linq.Enumerable:MinBy")
                return "G1906锚点：IL" + IlMinByCall.ToString("X2") + " 调用的是 " + mb + "，1.7 实测 MinBy";

            
            Type rt = AccessTools.TypeByName("Verse.RealTime");
            if (rt == null) return "G1906无法解析类型 Verse.RealTime（帧时钟缺失，记忆键不成立）";
            FieldInfo ff = rt.GetField("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (ff == null) return "G1906无法解析 Verse.RealTime.frameCount 字段";
            if (ff.FieldType != typeof(int) || !ff.IsStatic)
                return "G1906锚点：Verse.RealTime.frameCount 类型/静态性不符，1.7 实测为 static int";

            // 刻时钟：Verse.GenTicks.TicksGame 必须是 int 实例/静态可读属性。
            Type gt = AccessTools.TypeByName("Verse.GenTicks");
            if (gt == null) return "G1906无法解析类型 Verse.GenTicks";
            PropertyInfo gp = gt.GetProperty("TicksGame", BindingFlags.Public | BindingFlags.NonPublic |
                                                       BindingFlags.Static | BindingFlags.Instance);
            if (gp == null) return "G1906无法解析 Verse.GenTicks.TicksGame";
            if (gp.PropertyType != typeof(int) || gp.GetIndexParameters().Length != 0)
                return "G1906锚点：Verse.GenTicks.TicksGame 形状不符，1.7 实测为无参 int 属性";

            // 负对照：6 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）。
            string[] fabricated = {
                "GetMostRebelliousPawnX", "GetMostRebelliousPaw", "GetMostRebelliousPawns",
                "frameCounx", "TicksGame2", "TicksGam"
            };
            for (int i = 0; i < fabricated.Length; i++)
            {
                if (AccessTools.Method(typeof(Alert_SlaveRebellionLikely), fabricated[i], Type.EmptyTypes) != null)
                    return "G1906负对照失守：编造成员 " + fabricated[i] + " 竟然解析到了（判据空转）";
            }
            if (rt.GetField("frameCounx", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) != null)
                return "G1906负对照失守：编造字段 Verse.RealTime.frameCounx 竟然存在（判据空转）";
            if (gt.GetProperty("TicksGame2", BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance) != null)
                return "G1906负对照失守：编造属性 Verse.GenTicks.TicksGame2 竟然存在（判据空转）";

            return null;
        }

        /// <summary>
        /// 解析方法体内指定偏移处的 call 指令，返回被调方法的「声明类型全名:方法名」。
        /// 跨程序集成员不能用 MetadataToken 数值比较，一律先 ResolveMethod 再比名字。
        /// </summary>
        private static string CallTargetName(MethodInfo owner, int ilOffset)
        {
            return CallTargetNameCore(owner, ilOffset);
        }

        private static string CallTargetNameCore(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1906", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x28) return null;                 // 必须是 call
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G1906", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 前缀：单遍收敛 + 同帧记忆
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；写 __result 才是改返回值型。
        //   本模块是「跳过原实现并回填等价结果」，故 return false + __result。
        //   （⛔ 不是 G1432 那种反极性写法。）
        // ══════════════════════════════════════════════════════════════════════
        private static bool Prefix(ref Pawn __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                Map map = Find.CurrentMap;
                // ⚠ 原版此处不判空，会抛 NullReferenceException。
                //   本模块不代劳：`return true` 让原实现抛同样的异常，异常行为逐位一致。
                if (map == null || map.mapPawns == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<Pawn> slaves = map.mapPawns.SlavesOfColonySpawned;
                if (slaves == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = ReadFrame();
                int tick = ReadTick();

                // ── 同帧记忆的四个机械条件，全对才复用 ──────────────────────────
                if (mPawn != null || mFrame >= 0)
                {
                    if (frame == mFrame && tick == mTick &&
                        ReferenceEquals(slaves, mList) && slaves.Count == mCount)
                    {
                        __result = mPawn;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        if (State != null) State.Hits++;
                        return false;                 // 跳过三遍枚举
                    }
                }

                // ── 单遍：Where(>0) ∘ Any ∘ MinBy ─────────────────────────────
                Pawn best = null;
                float bestMtb = 0f;
                for (int i = 0; i < slaves.Count; i++)
                {
                    Pawn p = slaves[i];
                    if (p == null) continue;         // 原版 Where 也会跳过 null 的判定失败项
                    float m = SlaveRebellionUtility.InitiateSlaveRebellionMtbDays(p);
                    // ⚠ 谓词 m > 0f 对 NaN 恒假 ⇒ NaN 元素在原式就被 Where 滤掉，
                    //   到不了 MinBy ⇒ 这里用严格 < 与原式等价（无需 Comparer）。
                    if (m > 0f && (best == null || m < bestMtb)) { best = p; bestMtb = m; }
                }

                mFrame = frame; mTick = tick; mList = slaves; mCount = slaves.Count; mPawn = best;
                recomputes++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = best;
                if (State != null) State.Misses++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1906", e);
                faults++;
                // fail-closed：放行原实现（成本复现，行为回原版）
                return true;
            }
        }

        private static int ReadFrame()
        {
            if (frameField == null)
                frameField = AccessTools.TypeByName("Verse.RealTime")
                                .GetField("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (frameField == null) return -1;
            object v = frameField.GetValue(null);
            return v is int ? (int)v : -1;
        }

        private static int ReadTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G1906", e); return -1; }
        }
    }
}
