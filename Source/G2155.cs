using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2155 — 教义「建筑需求」告警的 BuildingPresent 按游戏刻记忆
    //        切片 S200_2 · 维度 D9.3 · 批号 B40 · 独占号段 G2155-G2158
    //
    // 承载条目（**本模块只承载这一条**，见交付目录 逐条判定记录）：
    
    //   条目标题：「Ideo 建筑系告警同周期三处独立求值（Precept_Building.GetAlerts 与
    //              Alert_IdeoBuildingMissing/Disrespected.GetReport 互不共享 BuildingPresent
    //              LINQ 判定）、Targets 逐 colonist Colorize 字符串分配、房间需求统计与每 20 帧建筑重扫」
    //
    // ⚠⚠ **终态是按部分覆盖处理（尚未全部完成），不是「已修复」**。本模块只消除该条 10 个点名成员里的 **1 个**
    //   （IdeoBuildingPresenceDemand::BuildingPresent），另 9 个未消除 —— 按部分覆盖禁令，
    //   条目不得记已修复。逐条缺口见 逐条判定记录 的「机制说明」列。
    //
    // ── 宿主与工具（本模块现场实算，非抄文档）────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23
    //   代际 = Core.cs 的 GameHash17d（当前代际，哈希逐字节相符）
    //   RimWorld.dll 284,672 B（Verse.* 在 Assembly-CSharp.dll，不在 RimWorld.dll —— 两个真程序集都扫）
    
    
    
    //
    // ── 1.7 IL 实证：被消除的那次重复求值 ─────────────────────────────────
    //   RimWorld.IdeoBuildingPresenceDemand::BuildingPresent(Verse.Map)
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ **每次调用 = 2 次堆分配 + 一次 ThingsOfDef 全量列表 LINQ 遍历。**
    //
    // ── 「同一记忆窗口内确实重复求值」的逐路径证明（不是「都经过它」）───────
    
    //   2,365,653 指令）得 BuildingPresent 共 **6** 个静态调用点：
    //     ① <GetAlerts>d__13::MoveNext        ← Precept_Building::GetAlerts 的迭代器真身
    
    
    //     ④ Thought_IdeoMissingBuilding::CurrentStateInternal
    //     ⑤ Thought_IdeoDisrespectedBuilding::CurrentStateInternal
    //     ⑥ Precept_Building::SituationThoughtsToAdd
    //   其中 **①②③ 三处落在同一次 AlertsReadoutUpdate 调用之内**：
    
    
    
    //     - ① 是 `Precept_Building::GetAlerts` 的 `<GetAlerts>d__13::MoveNext`。
    
    
    
    
    //     - 这三处的上游是 AlertsReadoutUpdate 的 precept 面：
    
    //       ⇒ 同一渲染帧内先 GetAlerts（①）再逐条 CheckAddOrRemoveAlert→Recalculate→GetReport（②③）。
    //   ⇒ ②③ 是 ① 的**重放**：同一渲染帧、同一 demand、同一 map、同一 ThingDef 源，
    //      每 20 帧把同一份 ThingsOfDef 列表 LINQ 走 3 遍、分配 6 次。
    //
    // ── R4 生效性核对（本机制含刻记忆，必须读出 1.7 实际节奏并证明）──────────
    //   节奏常量（本模块**亲自**从 1.7 IL 读出，不套用其他分片）：
    
    
    
    //       ⇒ quest / precept / scenario / signalAction 四个批量面周期均为 **20 渲染帧**、同帧对齐。
    
    //   本模块的复用窗口 = **1 个游戏刻（GenTicks.TicksGame）**。
    //   被消除的 ②③ 与 ① 的间隔 = **同一渲染帧内**（上面 IL 已证）。
    //   ⇒ 渲染帧 ≥ 游戏刻（1 帧内至少 0 刻、1 刻至多跨 1~2 帧），
    //     而**一次方法调用之内 TicksGame 不推进**（主线程单线程，刻只在帧间的游戏更新里推进），
    //     故 ①②③ 必然读到同一个 TicksGame ⇒ **窗口(=1 刻) ≥ 重复间隔(=同帧)**，
    //     不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
    //   ⚠ 刻推进时键必然失配 ⇒ 一律重算，**绝不**返回过期结果。
    //
    // ── 为什么**不是**跨刻记忆（边界写死）────────────────────────────────
    //   本模块只复用**同一游戏刻内**的值。跨刻复用会读到过期建筑状态并改变告警结论，
    //   故不做 —— 与同维 G1906 对 24 帧轮转重复的处理同一原则。
    //
    // ── 本模块消除什么 / 不消除什么（与逐条判定记录 必须一致）──────────────
    //   消除：同一游戏刻内对**同一 (demand, map)** 的 BuildingPresent 重复求值
    //        —— 每 20 帧由 3 次降为 1 次，即省掉 2 次 ThingsOfDef 全量 LINQ 遍历
    //        与 4 次堆分配（闭包 + Func 各 2 次）。
    //   不消除（如实记录，**不**构成本条已覆盖）：
    //     · ① 本身每次调用仍 new 一个 `<GetAlerts>d__13` 迭代器对象（未消除）。
    //     · Alert_IdeoBuildingMissing::Targets 的逐殖民者 `ColoredText.Colorize` 字符串分配（未碰）。
    
    
    //     · `ListerThings::ThingsOfDef` 方法体逐字未改，只是调用次数由 3 降到 1。
    //     · `AlertsReadout::CheckAddOrRemoveAlert` 未碰（其无条件 Recalculate 与
    
    //     · `ExpectationsUtility::CurrentExpectationFor`（17 个静态调用点）未碰。
    //     · `IdeoBuildingPresenceDemand::NumRequirementsMet` 未碰 ——
    
    //         本就无可消的重复。
    //     · `QuestGen_Misc::Alert` 未碰 —— 全程序集仅 1 个静态调用者
    //       （QuestNode_Root_Bossgroup::RunInt），是告警**构造点**，不承载本条每周期成本。
    //
    // ── 行为差异面（逐条写明，不写「改行为」三个字）────────────────────────
    //   · **玩家可见的告警结论**：同一游戏刻、同一 (demand, map) 下，本模块返回的是
    //     **本刻第一次真算**的结果。该真值由**原版方法体自己算出**（未命中即 `return true`
    //     放行原体，结果由原缀记下），本模块**不重写、不近似、不改写**任何判定逻辑
    //     ⇒ 告警是否触发、悬停文本在本刻内与原版**逐位相同**。
    //   · **换图（Find.CurrentMap 切换）**：记忆键含 map 引用，换图即失配必重算 ⇒ 不受影响。
    //   · **换教义 / 换 Faction.OfPlayer**：记忆键含 demand 实例与刻，跨刻必重算 ⇒ 不受影响。
    
    //     本模块在该情形 `return true`，交还原实现抛**同样的异常**，不改成返回 false。
    //   · **Find.TickManager 为 null / TicksGame 不可读**：`return true` 放行原实现，
    //     **且拒绝记账**（不把 -1 之类的不可用刻当成记忆键，否则会无限期复用旧值）。
    //   · **Prefix 内任何异常**：`return true` 放行原实现（fail-closed，成本复现）。
    //   · **Postfix 内任何异常**：吞掉且不记账（最坏是这一刻多算一次，成本复现）。
    //   · **存档字段**：本模块一个存档字段都不写。
    //   · **内存**：`memo` 字典每游戏刻整体 Clear 一次 ⇒ 常数级，
    //     上界 = 一个刻内被问过的 demand 数（数个到数十），不随运行时间累积、
    //     也不持有 demand 的强引用跨刻（Clear 后即释放）。
    //   · **已声明的残余假设**：若某 mod 在**同一个游戏刻内**、于非游戏逻辑
    //     （绘制回调 / 它自己的 MonoBehaviour.Update）里增删建筑，本刻后续的 BuildingPresent
    //     会读到本刻较早的判定。症状 = 告警晚一个游戏刻反映该变化，下一刻自愈。
    //     这是**逐刻缓存家族的共同前提**，原版的 `NumRequirementsMet` 用的是同一个前提。
    //
    // 安全阀：
    //   · Validate() 十三道判据（靶解析 / 声明类型 / 非静态 / 恰 1 参且为 Verse.Map /
    
    
    //     Verse.GenTicks.TicksGame 为无参 int 属性 /
    //     负对照：6 个编造成员 + 2 个编造字段/属性必须精确 0 命中），
    //     任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Prefix 内任何异常 ⇒ `return true` 放行原实现。
    //   · 记忆键三要素（demand 实例 / map 引用 / TicksGame）缺一即重算。
    //
    // ⚠ 目标冲突声明：本模块只碰 `RimWorld.IdeoBuildingPresenceDemand::BuildingPresent` **一个方法**。
    //   开工前已核 `Source\G*.cs` 全量 187 个文件与 `b50` 解析靶表：
    //   `IdeoBuildingPresenceDemand` / `BuildingPresent` / `Precept_Building` /
    //   `Alert_IdeoBuildingMissing` / `Alert_IdeoBuildingDisrespected` / `AlertsReadout` /
    //   `CheckAddOrRemoveAlert` —— **零命中**，无既有活模块认领。
    //   同维 G1906 挂 `Alert_SlaveRebellionLikely::GetMostRebelliousPawn`、
    //   G1894 挂 `Alert::DrawInfoPane`、G482 挂 `Alert::get_Height` 与 `Text::CalcHeight`
    //   —— 靶与条目均与本模块不同，不冲突。
    // =====================================================================
    [LeanModule("G2155", "教义建筑需求告警 BuildingPresent 按游戏刻记忆（同周期 3 次求值收敛为 1 次）", 2, HostGen.V17), HarmonyPatch]
    public static class G2155
    {
        public static ModuleState State;
        public const string ContractId = "G2155.D9.3.ideo-building-present-tickmemo.v1";

        public const string ContractDescription =
            "本模块消除的重复求值成本：\n" +
            "点名的「同一 IdeoBuildingPresenceDemand 在一次告警流水线里被独立求值三次」那一段成本\n" +
            "中的**重复部分**（3 次里的第 2、第 3 次）。\n" +
            "\n" +
            "改什么：开启教义 DLC 且地图上建有教义要求的建筑时，屏幕右上角会出现\n" +
            "「缺少教义建筑」这类告警。原版判断「这座要求的建筑在不在」时，\n" +
            "每 20 帧要把整张地图上该类建筑的列表**从头过滤三遍**，每遍还额外分配\n" +
            "一个闭包和一个委托对象 —— 三遍问的是同一个问题、同一时刻的同一份地图。\n" +
            "本模块把它收敛为**一个游戏刻内只真算一遍**，第二、三遍直接复用第一遍的真值。\n" +
            "本模块**不重写判定逻辑**：没算过的那一遍仍然由**原版方法体自己算**，\n" +
            "本模块只负责把原版算出来的真值记住、在同一游戏刻内复用。\n" +
            "好处：多教义 / 大型 mod 教义包（precept 数量多）时省下的是每 20 帧两遍\n" +
            "      全列表过滤与四次堆分配。本模块不承诺毫秒数，帧率收益待测。\n" +
            "\n" +
            "覆盖边界（本段只列**真正证明已消除**的成员，**不含**任何未消除项）\n" +
            "  · `RimWorld.IdeoBuildingPresenceDemand::BuildingPresent(Map)` —— **已消除重复**\n" +
            "    同一游戏刻、同一 (demand, map) 下由每周期 3 次降为 1 次；\n" +
            "    省掉 2 次 `ListerThings::ThingsOfDef` 全量 LINQ 遍历 + 2 次闭包分配 + 2 次 Func 分配。\n" +
            "  · `RimWorld.Precept_Building::GetAlerts` —— **连带受益**：其迭代器 `<GetAlerts>d__13::MoveNext`\n" +
            "    里那一次求值成为本刻的「首算」，后两次直接命中本模块记忆。\n" +
            "  · `Verse.ListerThings::ThingsOfDef` —— **连带受益**：被调次数由每周期 3 次降为 1 次\n" +
            "    （方法体逐字未改）。\n" +
            "\n" +
            "⚠ 如实记录的**未**消除项（它们是本条仍未全部完成（按部分覆盖处理）的原因）\n" +
            "  · `Precept_Building::GetAlerts` 的 `<GetAlerts>d__13` 迭代器对象**每次调用仍 new**。\n" +
            "  · `Verse.ColoredText::Colorize`（`Alert_IdeoBuildingMissing::Targets` 逐殖民者字符串分配）未碰；\n" +
            "    Colorize 全程序集 384 个静态调用点，属全库共用件，无本条可独占面。\n" +
            "  · `RimWorld.AlertsReadout::CheckAddOrRemoveAlert` 未碰（无条件 Recalculate 与\n" +
            "    List.Contains/Remove 线性维护均不消，理由见 逐条判定记录  行）。\n" +
            "  · `RimWorld.ExpectationsUtility::CurrentExpectationFor(Map)` 未碰（17 个静态调用点）。\n" +
            "  · `RimWorld.Alert_IdeoBuildingDisrespected::GetReport` 的 BuildingPresent 已消，\n" +
            "    但 IL `AppliesTo` 与 IL `RequirementsSatisfied` 仍全量扫描。\n" +
            "  · `RimWorld.IdeoBuildingPresenceDemand::RequirementsSatisfied(Map)` 未碰（52 条指令，仍每次\n" +
            "    `ThingsOfDef` 全量遍历）。\n" +
            "  · `RimWorld.IdeoBuildingPresenceDemand::NumRequirementsMet` 未碰 —— 实读它**自带**按刻缓存\n" +
            "    （IL `get_TickManager` / IL `get_TicksGame`），**本就无可消的重复**。\n" +
            "  · `RimWorld.QuestGen.QuestGen_Misc::Alert` 未碰 —— 全程序集仅 1 个静态调用者\n" +
            "    （`QuestNode_Root_Bossgroup::RunInt`），是告警**构造点**，不承载本条每周期重复成本。\n" +
            "    此为**点名清单瑕疵**；按「点名的某个成员与断言无关 = 点名清单的缺陷，\n" +
            "    不等于缺陷不存在」，不用它销本条。\n" +
            "\n" +
            "行为差异面\n" +
            "  · 同一游戏刻内、同一 (demand, map) 的返回值与原版**逐位相同** —— 本模块不重算、不近似。\n" +
            "  · map 为 null ⇒ 原版抛 NullReferenceException；本模块 `return true` 交还原实现抛同样的异常。\n" +
            "  · TicksGame 不可读 ⇒ `return true` 且**拒绝记账**（绝不以不可用刻为键无限期复用旧值）。\n" +
            "  · 换图 / 换刻 ⇒ 键失配必重算。\n" +
            "  · 存档字段一个都不写。\n" +
            "  · 已声明残余假设：若某 mod 在**同一游戏刻内**于非游戏逻辑里增删建筑，本刻后续读到本刻\n" +
            "    较早的判定，症状为告警晚一个游戏刻反映，下一刻自愈（原版 `NumRequirementsMet` 同此前提）。\n" +
            "\n" +
            "安全阀\n" +
            "  · Validate 十三道锚点判据（含 6 个编造成员 + 2 个编造成员负对照），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现；\n" +
            "  · 记忆键三要素（demand 实例 / map 引用 / TicksGame）缺一即重算，绝不返回过期结果。\n" +
            "\n" +
            "生效性（R4）：复用窗口 = 1 个游戏刻；被消除的重复发生在**单次 AlertsReadoutUpdate 调用之内**\n" +
            "  （IL 实证：GetAlerts 的 <GetAlerts>d__13::MoveNext、Alert_IdeoBuildingMissing::GetReport IL、\n" +
            "  Alert_IdeoBuildingDisrespected::GetReport IL 三处同处 precept 面这一次调用），\n" +
            "  而主线程单线程执行期间 TicksGame 不推进 ⇒ 窗口 ≥ 重复间隔，不存在「窗口 < 节奏 ⇒ 静默空转」。\n" +
            "  本模块**不读也不改**任何节奏常量；20 渲染帧的批量面周期与 24 渲染帧的静态轮转步长\n" +
            "  只是被记录、用于声明边界（数值均由本模块从 1.7 IL 亲自读出）。\n" +
            "\n" +
            "补丁目标（一个，Targets 如实返回，供 b27 冲突校验按真实身份比对）\n" +
            "  1. RimWorld.IdeoBuildingPresenceDemand::BuildingPresent(Verse.Map)\n" +
            "     —— Prefix：未命中 `return true` 放行原实现；命中同刻记忆时写 `__result` 并\n" +
            "        `return false` 跳过原体。\n" +
            "     —— Postfix：仅当 Prefix 放行了原实现时，把原版算出的真值记进记忆（无返回值）。\n" +
            "⚠ 目标冲突声明：只碰上述**一个方法**；**不碰** `Precept_Building::GetAlerts`、\n" +
            "  `AlertsReadout::CheckAddOrRemoveAlert`、`RequirementsSatisfied`、`NumRequirementsMet`、\n" +
            "  `Alert_IdeoBuildingMissing::GetReport`、`Alert_IdeoBuildingDisrespected::GetReport` 任何一个。";

        // ── 1.7 实测指纹（毒丸对照只改这里；改坏任一 ⇒ Validate 由 PASS 转 blocked）────
        /// <summary>BuildingPresent(Map) 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 64;
        
        private const int IlThingsOfDefCall = 0x29;
        
        private const int IlLdftn = 0x2F;
        
        private const int IlFuncNewObj = 0x35;
        
        private const int IlAnyCall = 0x3A;

        private struct MemoSlot
        {
            public int Tick;
            public Map Map;
            public bool Value;
        }

        private static MethodBase cachedTarget;

        // ── 按刻记忆（每游戏刻整体清空 ⇒ 常数级，不跨刻持有 demand 强引用）────────────
        private static readonly Dictionary<IdeoBuildingPresenceDemand, MemoSlot> memo =
            new Dictionary<IdeoBuildingPresenceDemand, MemoSlot>();
        private static int memoTick = -1;

        private static long hits, stores, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(249)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。嵌套记忆struct已改名MemoSlot避与const Slot撞名（私有机械改名，逻辑未动）。
        private const int Slot = 248;

        public static void Clear()
        {
            memo.Clear(); memoTick = -1;
            cachedTarget = null;
            hits = 0; stores = 0; faults = 0;
        }

        public static string Report()
        {
            return "G2155 记忆命中=" + hits + "｜记入真值=" + stores + "｜故障=" + faults + "｜当刻条目=" + memo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2155 记忆命中=" + hits + "｜记入真值=" + stores +
                   "｜故障=" + faults + "｜当刻条目=" + memo.Count;
        }

        // ── 靶 ────────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(IdeoBuildingPresenceDemand),
                                                  "BuildingPresent", new Type[] { typeof(Map) });
                if (m != null && !m.IsStatic && m.ReturnType == typeof(bool) &&
                    m.DeclaringType == typeof(IdeoBuildingPresenceDemand))
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G2155 解析 BuildingPresent 失败/" + Gate.Desc(ex);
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
        // Validate()：十三道锚点 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2155要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2155宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G2155原IdeoBuildingPresenceDemand.BuildingPresent未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.IdeoBuildingPresenceDemand")
                return "G2155锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G2155锚点：BuildingPresent 变成静态方法，1.7 实测为实例方法";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1)
                return "G2155锚点：BuildingPresent 参数数=" + ps.Length + "，1.7 实测为 1";
            if (ps[0].ParameterType != typeof(Map))
                return "G2155锚点：BuildingPresent 参数类型=" + ps[0].ParameterType.FullName +
                       "，1.7 实测为 Verse.Map";
            MethodInfo m = t as MethodInfo;
            if (m == null) return "G2155锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(bool))
                return "G2155锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 bool";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G2155锚点：BuildingPresent 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G2155锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G2155锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            
            if (il[0x00] != 0x73)
                return "G2155锚点：IL opcode=0x" + il[0x00].ToString("X2") + "，1.7 实测 0x73(newobj 闭包)";
            if (il[IlThingsOfDefCall] != 0x6F)
                return "G2155锚点：IL opcode=0x" + il[IlThingsOfDefCall].ToString("X2") + "，1.7 实测 0x6F(callvirt)";
            if (il[IlLdftn] != 0xFE || il[IlLdftn + 1] != 0x06)
                return "G2155锚点：IL opcode=0x" + il[IlLdftn].ToString("X2") + " 0x" +
                       il[IlLdftn + 1].ToString("X2") + "，1.7 实测 0xFE 0x06(ldftn)";
            if (il[IlFuncNewObj] != 0x73)
                return "G2155锚点：IL opcode=0x" + il[IlFuncNewObj].ToString("X2") + "，1.7 实测 0x73(newobj Func)";
            if (il[IlAnyCall] != 0x28)
                return "G2155锚点：IL opcode=0x" + il[IlAnyCall].ToString("X2") + "，1.7 实测 0x28(call)";

            
            // ⚠ 跨程序集成员禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）
            //   ⇒ 一律 ResolveMethod 后比 DeclaringType.FullName + Name。
            string td = CallTargetName(m, IlThingsOfDefCall);
            if (td == null) return "G2155锚点：IL 处的 callvirt 记号解析不出方法（仪器问题）";
            if (td != "Verse.ListerThings:ThingsOfDef")
                return "G2155锚点：IL 调用的是 " + td + "，1.7 实测 Verse.ListerThings:ThingsOfDef";

            // 刻时钟：Verse.GenTicks.TicksGame 必须是无参 int 属性。
            Type gt = AccessTools.TypeByName("Verse.GenTicks");
            if (gt == null) return "G2155无法解析类型 Verse.GenTicks（刻时钟缺失，记忆键不成立）";
            PropertyInfo gp = gt.GetProperty("TicksGame", BindingFlags.Public | BindingFlags.NonPublic |
                                                       BindingFlags.Static | BindingFlags.Instance);
            if (gp == null) return "G2155无法解析 Verse.GenTicks.TicksGame";
            if (gp.PropertyType != typeof(int) || gp.GetIndexParameters().Length != 0)
                return "G2155锚点：Verse.GenTicks.TicksGame 形状不符，1.7 实测为无参 int 属性";

            // 负对照：6 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）。
            string[] fabricatedMethods = {
                "BuildingPresen", "BuildingPresent2", "BuildingPresents",
                "NumRequirementsMe", "RequirementsSatisfie", "TicksGame2"
            };
            for (int i = 0; i < fabricatedMethods.Length; i++)
            {
                if (AccessTools.Method(typeof(IdeoBuildingPresenceDemand), fabricatedMethods[i],
                                      new Type[] { typeof(Map) }) != null)
                    return "G2155负对照失守：编造成员 " + fabricatedMethods[i] + " 竟然解析到了（判据空转）";
            }
            
            //   走到此处时 PropertyType 必为 int，原写法恒假，该负对照永不触发、只空转自检。
            //   现与下方 TicksGame3 写成一致的无条件负对照。
            if (gt.GetProperty("TicksGame2", BindingFlags.Public | BindingFlags.NonPublic |
                                             BindingFlags.Static | BindingFlags.Instance) != null)
                return "G2155负对照失守：编造属性 Verse.GenTicks.TicksGame2 竟然存在（判据空转）";
            // 编造字段负对照（独立于上面的属性负对照，两条都必须成立）
            if (gt.GetProperty("TicksGame3", BindingFlags.Public | BindingFlags.NonPublic |
                                              BindingFlags.Static | BindingFlags.Instance) != null)
                return "G2155负对照失守：编造属性 Verse.GenTicks.TicksGame3 竟然存在（判据空转）";

            return null;
        }

        /// <summary>
        
        
        /// </summary>
        private static string CallTargetName(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G2155", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x28 && il[ilOffset] != 0x6F) return null;
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G2155", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        /// <summary>读当前游戏刻；不可用时返回 -1（调用方据此拒绝记账）。</summary>
        private static int ReadTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G2155", e); return -1; }
        }

        // ══════════════════════════════════════════════════════════════════════
        // 前缀：同刻记忆命中才跳过原体
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体并采用 __result**；
        //   返回 true 则原体照跑并覆写 __result。
        //   本模块只在「命中记忆」时写 __result + return false；
        //   所有守卫 / 未命中 / catch 一律 return true（fail-safe 回原版，绝不吐 default 错值）。
        //   （⛔ 不是 G1432 那种反极性写法；catch 里更**不能** return false ——
        //     那会让同靶后缀把这个 false 当成原版真值记进记忆，一次异常就永久钉死该节点。）
        // ══════════════════════════════════════════════════════════════════════
        private static bool Prefix(IdeoBuildingPresenceDemand __instance, Map map,
                                   ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                
                //   本模块不代劳：return true 让原实现抛同样的异常，异常行为逐位一致。
                if (__instance == null || map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int tick = ReadTick();
                // ⚠ 刻不可用 ⇒ 既不读记忆也**不记账**：绝不能用 -1 这种固定键无限期复用旧值。
                if (tick < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (tick != memoTick)
                {
                    // 刻推进 ⇒ 整体作废（常数级，不跨刻持有 demand 强引用，不累积）
                    memo.Clear();
                    memoTick = tick;
                }

                MemoSlot s;
                if (memo.TryGetValue(__instance, out s) &&
                    s.Tick == tick && ReferenceEquals(s.Map, map))
                {
                    __result = s.Value;
                    hits++;
                    if (State != null) State.Hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                 // 命中同刻记忆 ⇒ 跳过原体的 LINQ 遍历 + 2 次分配
                }

                // 未命中 ⇒ 放行原实现（判定逻辑逐字由原版执行），结果由 Postfix 记下
                if (State != null) State.Misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2155", e);
                faults++;
                // fail-closed：放行原实现（成本复现，行为回原版）
                return true;
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // 后缀：只在原实现真的跑过之后记账
        // ⚠ 无返回值 ⇒ 原体执行完毕后必定执行，不会吞掉任何东西。
        //   Prefix 若 return false 跳过了原体，本后缀仍会执行；此时 __result 是前缀写的记忆值，
        //   而该值必然与本刻首次真算一致 ⇒ 再记一次是幂等的（写回同一个槽）。
        // ══════════════════════════════════════════════════════════════════════
        private static void Postfix(IdeoBuildingPresenceDemand __instance, Map map, bool __result)
        {
            try
            {
                if (__instance == null || map == null) return;
                int tick = ReadTick();
                if (tick < 0) return;
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                MemoSlot s;
                s.Tick = tick; s.Map = map; s.Value = __result;
                memo[__instance] = s;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2155", e);
                // 记账失败只是「这一刻多算一次」，成本复现；绝不因此影响返回值。
                faults++;
            }
        }
    }
}
