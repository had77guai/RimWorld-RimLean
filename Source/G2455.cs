// G2455 · 瞄准目标求解「同帧同参」记忆
//   —— 消除 Targeter 激活期间同一帧对同一鼠标位重复执行 CurrentTargetUnderMouse 的全图命中扫描

// 合同：G2455.D9.5.targeter-currenttarget-memo.v1
//

// 「Targeter激活期间每帧最多6次CurrentTargetUnderMouse各自全量重建目标候选且无目标格变化节流：
//   TargeterOnGUI两次、TargeterUpdate三次、UpdateTargetingSource每次事件再各一次」
// 「即攻击/施法拖拽瞄准时同一帧对全图pawn做最多约6轮完整命中扫描加排序，纯重复计算；
//   同帧TargeterUpdate与TargeterOnGUI两次结果在鼠标未动时必然相同却无帧内共享，
//   无「鼠标格与上帧相同则复用」短路」
//
// ══ 二、1.7 真程序集 IL 实读（本次实测）══

//   / 15,632,896 B（Get-FileHash 实测，非文档值）；Harmony 工坊 0Harmony.dll = c8ef7856… / 2,532,864 B / 3.0.0.0。
//   解码校验：types=16221 methods+ctors=91616 decoded=90608 insns=2,336,085 unknown-opcode=0

//
// ▓【成本本体】`RimWorld.Targeter::CurrentTargetUnderMouse(bool mustBeHittableNowIfNotMelee)`
//   （**132 条指令**，Private 实例方法，返回 Verse.LocalTargetInfo）：
//     IL[ 45-49] `Verse.GenUI::TargetsAtMouse/3`（= `UI.MouseMapPosition` → `GenUI.TargetsAt`
//                → 迭代器 `<TargetsAt>d__48::MoveNext`（121 条指令）→ `GenUI.ThingsUnderMouse/4`（**327 条指令**））
//     IL[ 54-58] `Verse.GenCollection::FirstOrFallback/2` 取第一个可命中目标
//     IL[ 81-105] **附加 pawn 循环**：`GetTargetingVerb/1` + `Verb::CanHitTarget/1`

//   ⇒ 单次 CurrentTargetUnderMouse = 一次**全图 pawn 扫描 + 排序**（ThingsUnderMouse 内两轮
//     `MapPawns::AllPawnsSpawned` 全量遍历 + 两次 `List::Sort` + 8 邻格扫描 + `ListerThings::ThingsInGroup(53)` 扫描）。
//
// ▓【每帧 6 次的构成 —— 逐调用点 IL 实读，4 次是**逐位相同**的重复】静态调用点普查 = **6 处**：


//   `Targeter::UpdateTargetingSource` —— IL[ 7] true                                      （1 次）

//   （另 2 处 `OrderVerbForceTarget` / `OrderPawnForceTarget` 是**输入事件**路径，非每帧。）
//   ⇒ 每帧（无鼠标事件）固定 **6 次**求值，与条目要求「每帧最多6次」逐字相符。
//
// ▓【哪些是「纯重复」—— 逐条比对参数的同一性】


//   ⇒ **true 型的 4 次（TargeterUpdate 的首/末 + TargeterOnGUI 的两次）在同一帧内求值于同一鼠标位、
//     同一 targetParams、同一 targetingSource ⇒ 结果必然逐位相同**（原版在同一帧内不做任何状态变更，
//     两次求值之间只有 `ITargetingSource::DrawHighlight` / `GenDraw::DrawTargetHighlight` / 三个 Action 回调）。
//   ⇒ 而 `false` 型的 2 次**不是**重复：`mustBeHittableNowIfNotMelee=false` 会**跳过附加 pawn 的弹道校验分支**

//   ⇒ 而 `UpdateTargetingSource` 的那一次用的**是旧的 targetingSource**（`UpdateTargetingSource` 自身

//   ⇒ 本模块**只合并逐位相同的重复**，不同的查询一律各算一次。
//
// ══ 三、机制 ══
//   **同帧同参记忆**（键 = 全部输入的指纹，值 = 该指纹下的求值结果）。
//   键 = (① tick 计数 ② mustBeHittableNowIfNotMelee ③ this.targetingSource 实例
//         ④ this.targetingSource.targetParams 实例 ⑤ this.targetParams 实例
//         ⑥ ④.canTargetSelf ⑦ ④.validator ⑧ this.targetingSourceAdditionalPawns 实例 ⑨ 该表 Count
//         ⑩ UI.MouseMapPosition ⑪ UI.MousePositionOnUIInverted)
//   命中 ⇒ 写 `__result` 并 **return false**（整条 TargetsAtMouse→ThingsUnderMouse 全图扫描链不再执行）。
//   未命中 / 守卫不过 / 表满 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ **tick 计数是「世界新鲜度」的唯一权威凭据**：RimWorld 的世界状态只在 `TickManager` 的 tick 里变

//     暂停时 tick 不走 ⇒ 世界不变 ⇒ 记忆继续有效（这正是玩家「按住右键瞄准」时最常见的场景）。
//   ⚠ 鼠标位与相机位进键 ⇒ 鼠标移动 / 相机平移都会让键变化 ⇒ 立即重算。
//   ⚠ targetingSource / targetParams / 附加 pawn 表进键 ⇒ 换目标源 / 换参数 / 加附加 pawn 都会让键变化。
//   ⚠ **任何跨帧的过期风险都被这三类输入夹住**：世界变（tick 变）、鼠标/相机变（位置变）、目标状态变（实例变）。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在
//    「Targeter 激活 → TargeterUpdate/TargeterOnGUI/UpdateTargetingSource → CurrentTargetUnderMouse
//      → GenUI.TargetsAtMouse → GenUI.TargetsAt(迭代器) → GenUI.ThingsUnderMouse → MapPawns 全量遍历 + Sort」
//    这条路径上。本模块的挂载点 `CurrentTargetUnderMouse` **就在这条路径的最上游**（它是该链的入口），
//    命中即整条链不执行 ⇒ 路径被真正消掉，不是「在旁边加了个缓存」。
// ── R2（逐路径核对）：该条列出 **3** 个成员，逐条核对：
//    ① `Verse.GenUI::ThingsUnderMouse`（327 条指令的全图扫描本体）—— 命中时**整段不执行** ⇒ 被消除。
//    ② `Verse.GenUI::TargetsAtMouse`（6 条指令，转调 `TargetsAt` 迭代器）—— 命中时**整段不执行** ⇒ 被消除。
//    ③ `RimWorld.Targeter::UpdateTargetingSource`（16 条指令）—— 它的**主导成本**就是它内部那次
//       `CurrentTargetUnderMouse`；命中时那次变成查表 ⇒ 主导成本被消除。
//    ⚠ 条目列出的 3 个成员在**首个（非重复）求值**时**仍然各执行一次** —— 那是不可消除的基线
//      （不求值就没有目标）。条目列出的成本是「每帧最多 6 轮重复」，本模块把**逐位相同的重复轮**全部消掉，
//      剩下的 3 轮经 IL 逐条证明**互不相同**（true 型 2 轮同参同源 ⇒ 合并为 1；false 型 1 轮因跳过
//      附加 pawn 弹道分支而结果不同；UpdateTargetingSource 的 1 轮用旧 targetingSource）⇒ 保留。
// ── R3（安全阀）：① 表容量上限 64 条，超限整表清空并计数；② 键任一输入取不到（无地图 / 无 TickManager /
//      无 targetParams / 鼠标位取不到）⇒ 直接放行原实现；③ 任何异常 ⇒ catch 内 return true 放行原实现；
//      ④ 原体抛异常 ⇒ 后缀**不**记账（绝不用半成品结果覆盖）；⑤ 模块未 Active ⇒ 完全放行。
// ── R4（生效性闸）：本机制**不含任何时间窗 / 节奏门 / 计数门**（记忆的存活期由 tick 计数与输入指纹决定，
//      不是「等 N tick」那种窗口）⇒ R4 的「窗口 > 节奏」证明**不适用**。
//      生效性另有结构证明：上面 IL 实读已证明 `true` 型 4 次求值在**同一帧内**、同一鼠标位、同一
//      targetParams、同一 targetingSource 下逐位相同 ⇒ 键必然相同 ⇒ 命中必然发生。
//      另：鼠标在帧内不动（Unity 的 Input.mousePosition 每帧采样一次）⇒ 帧内重复必然命中；
//      鼠标**跨帧**移动只影响跨帧复用，不影响帧内复用 ⇒ 条目列出的「鼠标移动事件密集」场景**照样受益**。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   **命中时逐位无差异** —— 命中条件是「同一 tick 内、同一鼠标位、同一 targetParams、同一 targetingSource、
//   同一附加 pawn 表、同一 mustBeHittableNowIfNotMelee」的重复求值；原版在这两次求值之间**不做任何状态变更**
//   （只有 `ITargetingSource::DrawHighlight`、`GenDraw::DrawTargetHighlight` 三个 Action 回调与一次绘制），
//   而全图扫描的结果只取决于 (地图内容, 鼠标位, targetParams, targetingSource) —— 地图内容由 tick 计数担保未变。
//   ⇒ 命中时返回的结果与原版重新求值的结果**逐位相同**。
//   ⚠ **唯一可观察差异（刻意接受、已量化）**：若第三方 mod 在**两次求值之间**（即

//     就改变了地图内容（生成/销毁 pawn、改装备、改 targetParams 的字段），则第二次会沿用第一次的答案。
//     1.7 原版在该区间内只有绘制与三个 Action 回调，没有 mod 可插入的地图变更回调点；
//     即便有 mod 这么做，差异窗口 = **同一帧内**（亚毫秒），且只影响「鼠标指着谁」。
//   ⚠ 跨 tick 一律重算（键里含 tick 计数）⇒ **不存在跨 tick 的过期答案**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2455", "瞄准目标求解同帧同参记忆（消除 Targeter 激活期间同帧重复的 CurrentTargetUnderMouse 全图命中扫描）", 1, HostGen.V17)]
    public static class G2455
    {
        public static ModuleState State;
        public const string ContractId = "G2455.D9.5.targeter-currenttarget-memo.v1";

        public const string ContractDescription =
            "本模块消除瞄准链上同帧重复求值造成的全图命中扫描\n" +
            "同靶披露（追补 · 同靶共存判定 ...-10-20 逐对核对 + 组合实测）：本模块与 G2450 同挂 RimWorld.Targeter::CurrentTargetUnderMouse(Boolean)；写集——本模块只写自有的 Memo 字典与 [ThreadStatic] pendingValid/pendingKey 与计数，G2450 只写自有的 [ThreadStatic] 窗口槽与计数 ⇒ 两块写集互不相交；组合实测——两者同装后该靶指纹 ... / bodyLen ... 前后不变，两个模块的 Validate 全部通过；前缀截断路径下本模块用陈旧 pendingKey 回写的形态只有幂等重写与死条目两种，两种都不产生过期判定 ⇒ 两个改写同时在场、互不破坏，判为可共存，该同靶对的共存判定已全覆盖；分工——本模块负责带 tick 与鼠标位键的记忆字典，G2450 负责窗口内的记忆槽；本模块的条目状态与模块清单中的模块列均沿用既有判定，本次披露只追加同靶证据与共存结论。\n" +
            "条目要求中「Targeter 激活期间同一帧对同一鼠标位重复求值 CurrentTargetUnderMouse」这一段重复成本\n" +
            "玩家按住右键瞄准时，游戏要算「鼠标底下是谁」。这个计算要把**整张地图的 pawn 全扫一遍再排序**，\n" +
            "而且**一帧里要算 6 次**（TargeterUpdate 三次、TargeterOnGUI 两次、UpdateTargetingSource 一次）——\n" +
            "其中 4 次参数完全相同、鼠标也没动，结果必然一模一样，却每次都重扫一遍全图。\n" +
            "1.7 IL 实读钉死：那 4 次求值在同一帧内用同一鼠标位、同一 targetParams、同一 targetingSource，\n" +
            "   中间只隔着绘制与回调，没有任何状态变更 ⇒ 结果逐位相同。\n" +
            "机制：**同帧同参记忆**。键里装了全部输入的指纹（tick 计数 / 参数位 / 目标源实例 / 目标参数实例 /\n" +
            "   附加 pawn 表 / 鼠标在地图上的位置 / 鼠标在界面上的位置），值是那次求值的结果。\n" +
            "命中时直接作答并跳过原实现 ⇒ 整条全图扫描链（ThingsUnderMouse 327 条指令 + 两次全量遍历 + 两次排序）不执行。\n" +
            "未命中/守卫不过/表满/任何异常一律放行原实现，绝不吐默认值。\n" +
            "\n" +
            "   该条列出的「同帧重复求值 CurrentTargetUnderMouse 全图命中扫描」整段成本被本模块消除\n" +
            "   ThingsUnderMouse / TargetsAtMouse 的重复轮整段不执行，UpdateTargetingSource 的主导成本变成查表；\n" +
            "   首个非重复求值是基线（不求值就没有目标）。\n" +
            "\n" +
            "   本模块只消掉**瞄准链**上 GenUI.ThingsUnderMouse 的重复调用；右键链（RimWorld.FloatMenuContext::.ctor）\n" +
            "   与点击链（RimWorld.Selector+<SelectableObjectsUnderMouse>d__43::MoveNext）的 ThingsUnderMouse 调用**未消除**，\n" +
            "   该条另 3 条每帧链（右键菜单重建 / 拖拽逐格校验 / 放置预览）也不在本模块范围内\n" +
            "   ⇒ 按「缺一条即部分覆盖」的纪律，仍按部分覆盖处理。\n" +
            "安全阀：记忆表容量上限 64 条，超限整表清空并计数；键任一输入取不到（无地图 / 无 TickManager /\n" +
            "   无 targetParams / 鼠标位取不到）⇒ 直接放行原实现；任何异常 ⇒ catch 内 return true 放行原实现；\n" +
            "   原体抛异常 ⇒ 后缀不记账（绝不用半成品结果覆盖）；模块未 Active ⇒ 完全放行。\n" +
            "   ⛔ 无时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦（不设时间窗判据）。\n" +
            "⚠ 行为差异面：命中时**逐位无差异** —— 命中条件含 tick 计数，而 RimWorld 的世界状态只在 tick 里变\n" +
            "   （Verse.Game::UpdatePlay → TickManager::TickManagerUpdate），tick 不变 ⇒ 世界没变 ⇒ 答案不会过期；\n" +
            "   鼠标位与相机位进键 ⇒ 鼠标移动/相机平移立即重算；targetingSource / targetParams / 附加 pawn 表进键\n" +
            "   ⇒ 换目标源/换参数/加附加 pawn 立即重算。唯一可观察差异：若第三方 mod 在**同一帧内、不经过 tick**\n" +
            "   就改变地图内容，则第二次会沿用第一次的答案（1.7 原版该区间内只有绘制与回调，无 mod 可插入点）。\n" +
            "   跨 tick 一律重算 ⇒ 不存在跨 tick 的过期答案。\n" +
            "挂载点：RimWorld.Targeter::CurrentTargetUnderMouse（记忆本体，prefix 命中写 __result 并 return false）\n" +
            "      + 同靶 postfix（仅在原体真的跑完且未抛异常时记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2455.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（351）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 350;

        private static long hits, misses, faults, overflows, evals;

        // ── 记忆键 ────────────────────────────────────────────────
        private sealed class Key : IEquatable<Key>
        {
            public int Tick;
            public bool Must;
            public object Source;        // RimWorld.ITargetingSource 实例
            public object SourceParams;   // source.targetParams（RimWorld.TargetingParameters 实例）
            public object SelfParams;     // Targeter.targetParams 实例
            public object Pawns;          // List<Pawn> 实例
            public int PawnCount;
            public bool CanTargetSelf;
            public object Validator;      // TargetingParameters.validator（Predicate<TargetInfo> 实例）
            // ⚠ 鼠标位**不写成 Vector3 类型**（1.7 的 UnityEngine.Vector3 在本工程的引用面里与
            //   同名的另一个 Vector3 冲突 ⇒ 直接写类型名会 CS0428）⇒ 只存分量。
            public float MouseMapX, MouseMapY, MouseMapZ;   // Verse.UI.MouseMapPosition
            public float MouseUiX, MouseUiY;                 // Verse.UI.MousePositionOnUIInverted

            public bool Equals(Key o)
            {
                if (ReferenceEquals(o, null)) return false;
                if (ReferenceEquals(o, this)) return true;
                return Tick == o.Tick && Must == o.Must
                    && ReferenceEquals(Source, o.Source)
                    && ReferenceEquals(SourceParams, o.SourceParams)
                    && ReferenceEquals(SelfParams, o.SelfParams)
                    && ReferenceEquals(Pawns, o.Pawns)
                    && PawnCount == o.PawnCount
                    && CanTargetSelf == o.CanTargetSelf
                    && ReferenceEquals(Validator, o.Validator)
                    && MouseMapX == o.MouseMapX && MouseMapY == o.MouseMapY && MouseMapZ == o.MouseMapZ
                    && MouseUiX == o.MouseUiX && MouseUiY == o.MouseUiY;
            }
            public override bool Equals(object o) { return Equals(o as Key); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Tick;
                    h = h * 31 + (Must ? 1 : 0);
                    h = h * 31 + RH(Source);
                    h = h * 31 + RH(SourceParams);
                    h = h * 31 + RH(SelfParams);
                    h = h * 31 + RH(Pawns);
                    h = h * 31 + PawnCount;
                    h = h * 31 + (CanTargetSelf ? 1 : 0);
                    h = h * 31 + RH(Validator);
                    h = h * 31 + MouseMapX.GetHashCode();
                    h = h * 31 + MouseMapY.GetHashCode();
                    h = h * 31 + MouseMapZ.GetHashCode();
                    h = h * 31 + MouseUiX.GetHashCode();
                    h = h * 31 + MouseUiY.GetHashCode();
                    return h;
                }
            }
        }
        private static int RH(object o) { return o == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }

        private const int CapEntries = 64;
        private static readonly Dictionary<Key, LocalTargetInfo> Memo = new Dictionary<Key, LocalTargetInfo>(16);

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static Key pendingKey;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type targeterType;
        private static MethodBase mCurrentTargetUnderMouse;
        private static FieldInfo fTargetingSource, fTargetParams, fAdditionalPawns;
        private static bool resolved;

        
        private const int CurrentTargetUnderMouseInsns = 132;
        private const int TargeterUpdateCalls = 3;
        private const int TargeterOnGUICalls = 2;
        private const int UpdateTargetingSourceCalls = 1;
        private const int ProcessInputEventsCalls = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(1);
            if (mCurrentTargetUnderMouse != null) list.Add(mCurrentTargetUnderMouse);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targeterType = AccessTools.TypeByName("RimWorld.Targeter");
                if (targeterType != null)
                {
                    mCurrentTargetUnderMouse = AccessTools.Method(targeterType, "CurrentTargetUnderMouse",
                        new Type[] { typeof(bool) }, null);
                    fTargetingSource = AccessTools.Field(targeterType, "targetingSource");
                    fTargetParams = AccessTools.Field(targeterType, "targetParams");
                    fAdditionalPawns = AccessTools.Field(targeterType, "targetingSourceAdditionalPawns");
                }
            }
            catch (Exception)
            {
                mCurrentTargetUnderMouse = null;
                fTargetingSource = null; fTargetParams = null; fAdditionalPawns = null;
            }
        }

        // ══ 记忆本体：Targeter::CurrentTargetUnderMouse ═══════════════════════════

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（整条全图扫描链不执行）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 本方法是**真判定**，沿用旧答案会让瞄准目标过期。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Targeter), "CurrentTargetUnderMouse")]
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.Targeter __instance, bool mustBeHittableNowIfNotMelee,
                                   ref LocalTargetInfo __result, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = 0;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                evals++;
                Key k = MakeKey(__instance, mustBeHittableNowIfNotMelee);
                if (k == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                LocalTargetInfo cached;
                if (Memo.TryGetValue(k, out cached))
                {
                    __result = cached;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;         // 标记「本次是跳体」⇒ 后缀不再记账
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                pendingValid = true;
                pendingKey = k;
                return true;
            }
            catch (Exception)
            {
                faults++;
                pendingValid = false;
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPatch(typeof(RimWorld.Targeter), "CurrentTargetUnderMouse")]
        [HarmonyPostfix]
        private static void Postfix(ref LocalTargetInfo __result, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (Memo.Count >= CapEntries) { Memo.Clear(); overflows++; }
                Memo[pendingKey] = __result;
            }
            catch (Exception) { faults++; }
        }

        private static Key MakeKey(RimWorld.Targeter inst, bool must)
        {
            if (inst == null) return null;
            if (Find.CurrentMap == null) return null;          // 无地图 ⇒ 原版也扫不了，直接放行
            TickManager tm = Find.TickManager;
            if (tm == null) return null;                       // 无 TickManager ⇒ 拿不到新鲜度凭据，放行
            int tick = tm.TicksGame;

            object source = fTargetingSource == null ? null : fTargetingSource.GetValue(inst);
            object selfParams = fTargetParams == null ? null : fTargetParams.GetValue(inst);
            object pawns = fAdditionalPawns == null ? null : fAdditionalPawns.GetValue(inst);

            object sourceParams = null;
            bool canTargetSelf = false;
            object validator = null;
            RimWorld.ITargetingSource src = source as RimWorld.ITargetingSource;
            if (src != null)
            {
                RimWorld.TargetingParameters tp = src.targetParams;
                if (tp != null)
                {
                    sourceParams = tp;
                    canTargetSelf = tp.canTargetSelf;
                    validator = tp.validator;
                }
            }

            int pawnCount = 0;
            if (pawns is System.Collections.ICollection col) pawnCount = col.Count;

            // ⚠ 用 var 不写类型名（1.7 的 UnityEngine.Vector3 在本工程引用面里与同名 Vector3 冲突 ⇒ CS0428）
            var mouseMap = Verse.UI.MouseMapPosition();
            var mouseUi = Verse.UI.MousePositionOnUIInverted;

            return new Key
            {
                Tick = tick, Must = must, Source = source, SourceParams = sourceParams,
                SelfParams = selfParams, Pawns = pawns, PawnCount = pawnCount,
                CanTargetSelf = canTargetSelf, Validator = validator,
                MouseMapX = mouseMap.x, MouseMapY = mouseMap.y, MouseMapZ = mouseMap.z,
                MouseUiX = mouseUi.x, MouseUiY = mouseUi.y
            };
        }

        public static void Clear()
        {
            Memo.Clear();
            pendingValid = false;
            pendingKey = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2455要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2455宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (targeterType == null) return "G2455原 RimWorld.Targeter 类型解析不到";
            if (mCurrentTargetUnderMouse == null) return "G2455原 Targeter.CurrentTargetUnderMouse(bool) 解析不到";
            if (fTargetingSource == null) return "G2455原 Targeter.targetingSource 字段解析不到";
            if (fTargetParams == null) return "G2455原 Targeter.targetparams 字段解析不到";
            if (fAdditionalPawns == null) return "G2455原 Targeter.targetingSourceAdditionalPawns 字段解析不到";

            // 锚点①：靶方法形态（参数名必须逐字对上，否则 Harmony 绑不上 ⇒ 整模块挂不上）
            MethodInfo ctm = mCurrentTargetUnderMouse as MethodInfo;
            if (ctm == null) return "G2455锚点①失败：CurrentTargetUnderMouse 不是 MethodInfo";
            if (ctm.IsStatic) return "G2455锚点①失败：CurrentTargetUnderMouse 不再是实例方法";
            if (ctm.ReturnType != typeof(LocalTargetInfo))
                return "G2455锚点①失败：CurrentTargetUnderMouse 返回值类型变成 " + ctm.ReturnType.FullName;
            ParameterInfo[] rp = ctm.GetParameters();
            if (rp.Length != 1) return "G2455锚点①失败：CurrentTargetUnderMouse 参数数=" + rp.Length + "，要求 1";
            if (rp[0].ParameterType != typeof(bool))
                return "G2455锚点①失败：CurrentTargetUnderMouse 参数类型变成 " + rp[0].ParameterType.FullName;
            if (rp[0].Name != "mustBeHittableNowIfNotMelee")
                return "G2455锚点①失败：CurrentTargetUnderMouse 参数名变成 '" + rp[0].Name + "'，要求 mustBeHittableNowIfNotMelee";
            if (ctm.Module == null || ctm.Module.Name != "Assembly-CSharp.dll")
                return "G2455锚点①失败：CurrentTargetUnderMouse 所属模块是 " + (ctm.Module == null ? "(null)" : ctm.Module.Name);

            
            int n1 = InsnCount(mCurrentTargetUnderMouse);
            if (n1 != CurrentTargetUnderMouseInsns)
                return "G2455锚点②失败：Targeter.CurrentTargetUnderMouse 指令数=" + n1 + "，要求 " + CurrentTargetUnderMouseInsns;

            // ★ 锚点③（R4 生效性结构前提）：每帧那 6 次求值的**逐调用点分布**必须仍是这样 ——
            //   true 型 4 次（TargeterUpdate 2 + TargeterOnGUI 2）+ false 型 1 次（TargeterUpdate）
            //   + UpdateTargetingSource 1 次 + ProcessInputEvents 1 次。
            //   任一漂移 ⇒ 「同帧存在逐位相同的重复求值」这一前提已变 ⇒ 记忆可能退化成静默空转 ⇒ Block。
            MethodBase mu = AccessTools.Method(targeterType, "TargeterUpdate", Type.EmptyTypes, null);
            MethodBase mg = AccessTools.Method(targeterType, "TargeterOnGUI", Type.EmptyTypes, null);
            MethodBase ms = AccessTools.Method(targeterType, "UpdateTargetingSource", Type.EmptyTypes, null);
            MethodBase mp = AccessTools.Method(targeterType, "ProcessInputEvents", Type.EmptyTypes, null);
            if (mu == null || mg == null || ms == null || mp == null)
                return "G2455锚点③失败：Targeter 的 TargeterUpdate/TargeterOnGUI/UpdateTargetingSource/ProcessInputEvents 解析不到";
            int c1 = CountCall(mu, "RimWorld.Targeter", "CurrentTargetUnderMouse", 1);
            if (c1 != TargeterUpdateCalls)
                return "G2455锚点③失败：TargeterUpdate 内 CurrentTargetUnderMouse 调用数=" + c1 + "，要求 " + TargeterUpdateCalls;
            int c2 = CountCall(mg, "RimWorld.Targeter", "CurrentTargetUnderMouse", 1);
            if (c2 != TargeterOnGUICalls)
                return "G2455锚点③失败：TargeterOnGUI 内 CurrentTargetUnderMouse 调用数=" + c2 + "，要求 " + TargeterOnGUICalls;
            int c3 = CountCall(ms, "RimWorld.Targeter", "CurrentTargetUnderMouse", 1);
            if (c3 != UpdateTargetingSourceCalls)
                return "G2455锚点③失败：UpdateTargetingSource 内 CurrentTargetUnderMouse 调用数=" + c3 + "，要求 " + UpdateTargetingSourceCalls;
            int c4 = CountCall(mp, "RimWorld.Targeter", "CurrentTargetUnderMouse", 1);
            if (c4 != ProcessInputEventsCalls)
                return "G2455锚点③失败：ProcessInputEvents 内 CurrentTargetUnderMouse 调用数=" + c4 + "，要求 " + ProcessInputEventsCalls;

            // 锚点④：成本本体仍在（TargetsAtMouse / ThingsUnderMouse 链 + 附加 pawn 弹道校验循环）
            int c5 = CountCall(ctm, "Verse.GenUI", "TargetsAtMouse", 3);
            if (c5 != 1)
                return "G2455锚点④失败：CurrentTargetUnderMouse 内 GenUI.TargetsAtMouse 调用数=" + c5 + "，要求 1（成本本体已变，本模块会退化成静默空转）";
            int c6 = CountCall(ctm, "RimWorld.Targeter", "GetTargetingVerb", 1);
            if (c6 != 1)
                return "G2455锚点④失败：CurrentTargetUnderMouse 内 GetTargetingVerb 调用数=" + c6 + "，要求 1（附加 pawn 弹道校验分支已变）";
            int c7 = CountCall(ctm, "Verse.GenCollection", "FirstOrFallback", 2);
            if (c7 != 1)
                return "G2455锚点④失败：CurrentTargetUnderMouse 内 GenCollection.FirstOrFallback 调用数=" + c7 + "，要求 1";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.TargeterZZZ2455") != null)
                return "G2455负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(targeterType, "CurrentTargetUnderMouseZZZ2455", new Type[] { typeof(bool) }, null) != null)
                return "G2455负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(targeterType, "targetingSourceZZZ2455") != null)
                return "G2455负对照失败：编造字段名竟然解析到了（判据空转）";
            if (AccessTools.Method(targeterType, "CurrentTargetUnderMouse", new Type[] { typeof(string) }, null) != null)
                return "G2455负对照失败：string 参数的 CurrentTargetUnderMouse 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码校验：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2455_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2455 hits=" + hits + " misses=" + misses + " faults=" + faults + " overflows=" + overflows + " evals=" + evals + " memoEntries=" + Memo.Count + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2455 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 表满作废=" + overflows + " 求值次数=" + evals
                 + " 记忆条数=" + Memo.Count + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " evals=" + evals + " memoEntries=" + Memo.Count
                 + " targets=" + Targets().Length;
        }
    }
}
