// G2446 · RimWorld.Selector 选择集 List<object> 的 O(n) 线性扫描改 HashSet 镜像（IsSelected / DeselectInternal 查询 O(1)）

// 合同：G2446.D9.5.selector-selection-hashset-mirror.v1
//

// 「RimWorld.Selector.selected 为 List<object>（MaxNumSelected 上限 200），无并行 HashSet 索引：
//   IsSelected即selected.Contains线性扫描（736886-736889），DeselectInternal同样Contains+Remove（736903-736909）；
//   SelectedPawns属性每次get都Clear静态tmpSelectedPawns并遍历selected全表is-Pawn过滤重建（736703-736713/736717）；
//   AnyPawnSelected线性扫（736761-736774）。
//   该属性被右键/瞄准/浮菜单每帧路径反复消费：HandleMapClicks右键分支先调SelectedPawns.Any()白建列表再传GetOptions
//   （736815-736821，同一次点击内至少两次全量重建…）；
//   Targeter.ConfirmStillValid每帧对caster、targetingSource.Caster及targetingSourceAdditionalPawns逐个调IsSelected
//   （737849-737872），多选+瞄准态时每帧数百次线性比较；Pawn.Tick在隐藏判定通过时也调Find.Selector.IsSelected(this)
//   线性查找以自动取消隐藏物选中（208956-208960）——袭击期间大量隐藏敌人+大量选中时每tick每pawn一次最长200元素
//   引用比较扫描，属跨tick/选中双规模放大的隐藏成本。」
//

// ▓ 宿主 Assembly-CSharp.dll = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 / 15,632,896 B




//   ⇒ 原文「IsSelected即selected.Contains线性扫描」在 1.7 **逐字为真**。

//   Thing::Destroy/DeSpawn/DeSpawnOrDeselect、PawnRenderer::DrawDebug、各 gizmo 绘制等）。


//   ⇒ 原文「DeselectInternal同样Contains+Remove」为真；**Contains 是一次线性扫描，Remove 自己还要再扫一遍**。

//   is-Pawn 过滤重建；全程序集 **21 个调用点**（FloatMenuMap::DoWindowContents/StillValid/PreOptionChosen、

//   各调一次 get_SelectedPawns** ⇒ 原文「同一次点击内至少两次全量重建」在 1.7 **逐字为真**。
//

//   为 `RimWorld.Selector.selected`（private 实例 List<object>）维护一份 **HashSet<object> 镜像**，
//   把 `IsSelected`（每帧数十~数百次）与 `DeselectInternal` 的 Contains 从 O(n) 变成 O(1)。
//   镜像维护点 = `selected` 的**全部**写点（IL 普查钉死，锚点③见下文）：
//     · SelectInternal 成功选中 ⇒ 镜像 Add
//     · DeselectInternal 移出   ⇒ 镜像 Remove（HashSet.Remove 与 List.Remove 条件相同 ⇒ 逐位等价）
//     · ClearSelection 全清     ⇒ 镜像 Clear
//   查询前做一次 **元素数对账**（镜像.Count vs selected.Count）：对不上就整表重建 ⇒ 任何漏掉的写点都会在
//   下一个查询前被自愈，**不会把过期答案交给宿主**。
//   ⚠ HashSet<object> 与 List<object>.Contains 用的是**同一个** EqualityComparer<object>.Default
//     ⇒ 语义逐位相同（没有改成引用相等 ⇒ 不会把游戏里自定义了 Equals 的对象判错）。
//   ⚠ 未命中 / 守卫不过 / 任何异常 ⇒ 一律 return true 放行原实现，**绝不吐默认值**。
//
// ══ 四、覆盖边界（如实登记；本模块属部分覆盖，不宣称已完全消除）══


//   **get_SelectedPawns 的「每次访问 Clear+重建静态 tmpSelectedPawns」本模块不覆盖** ——
//   原文自己点明「SelectedPawns返回静态共享列表存在别名风险：FloatMenuContext构造器与GetOptions多选分支
//   直接对同一引用执行RemoveAll原地删改（723603），同帧内任何对该属性的再次get都得到被污染的结果」；
//   IL 普查确认：那 384 处 RemoveAll 调用点**无一**作用于 `selected`（作用于 `get_SelectedPawns` 返回的
//   **静态 tmpSelectedPawns**）⇒ 要省掉这次重建，就必须让「上一个调用者对共享静态列表的原地污染」继续保留下来
//   （否则同帧内后续 get 的结果会从「被污染」变成「未污染」）⇒ **那是语义改变，不是省成本** ⇒ 不做。
//   ⇒ 按「点名缺一条即部分覆盖」的纪律，本模块（G2446）只作部分覆盖、不宣称完全消除。
//
// ══ 五、锚点断言（Validate；任一不过 ⇒ 返回非 null ⇒ Gate Block，模块永不安装）══




//   ③ ★ **写点穷举普查**：`selected` 是 **private** 字段 ⇒ 1.7 原版程序集里**只有 RimWorld.Selector 自己的 IL 能改它**


//        - 作用于 selected 的 `List::Add` / `List::Remove` / `List::Clear` 必须**各恰好 1 处**，
//          且分别落在 SelectInternal / DeselectInternal / ClearSelection 三个方法里。
//        - **任何别的写方法（RemoveAll / RemoveAt / Insert / set_Item / Sort …）出现即 Block。**
//      ⇒ 这条断言就是「镜像不会失同步」的机械证明：写点被穷举出来了。
//   ④ 负对照：编造的类型名/方法名/字段名必须解析不到；`RimWorld.Selector` 上一个同名但参数数不同的方法必须解析不到。
//
// ══ 六、行为差异面（如实登记）══
//   ① **外部 mod 直接改写 `RimWorld.Selector.SelectedObjects` 返回的活列表，且元素数不变**（Remove 一个 + Add 一个换人）时，
//      本模块的镜像与真列表可能不一致 ⇒ IsSelected 可能给出过期答案（选中高亮 / 隐藏物自动取消选中会略有出入）。
//      1.7 原版程序集内**不存在**这种写法（写点已被锚点③穷举；`selected` 是 private，外部只能通过公开属性拿到引用）。
//      元素数**变了**的外部改写（Add / Remove / Clear）会被对账当场发现并整表重建 ⇒ 不受影响。
//   ② 选中新对象时若游戏走的是错误分支（null / 不是 Thing-Zone-Plan / 已 Destroyed / world pawn），
//      SelectInternal 会提前 return 而**不**把对象加进 selected；本模块的后缀仍会往镜像里 Add ⇒ 元素数对不上
//      ⇒ 下一次查询前整表重建 ⇒ 自愈（宿主拿到的永远是重建后的真值）。
//   ③ 本模块**只改查询复杂度**，不改任何选择集内容、顺序、绘制与通知行为。
//
// ══ 七、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本发生在「读选择集」这条路径上（IsSelected / DeselectInternal 的 Contains），
//    本模块直接挂在这两个方法上 ⇒ 路径必经。
// ── R2（逐路径点名）：本模块覆盖 IsSelected 与 DeselectInternal 的 Contains 段；**DeselectInternal 的 Remove 段、
//    get_SelectedPawns 的重建段、AnyPawnSelected 的扫描段不覆盖**（见上文覆盖边界）⇒ 缺一条 ⇒ 属部分覆盖。
// ── R3（安全阀必须写进合同）：安全阀 = 「元素数对账 + 整表重建」与「任何异常一律放行原实现」；
//    对账不过时本模块当帧不做任何优化（退化成原版 O(n)），**成本复现**，行为与原版一致。
// ── R4（生效性闸）：本模块**不含**时间窗 / 节奏门 / 计数门 ⇒ 无「窗口 < 节奏」的空转风险；
//    命中的判据是「镜像与真列表元素数一致」，而写点已被锚点③穷举 ⇒ 命中即等价。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2446", "RimWorld.Selector 选择集 List<object> 的 O(n) 线性扫描改 HashSet 镜像（IsSelected/DeselectInternal 查询 O(1)）", 3, HostGen.V17)]
    public static class G2446
    {
        public static ModuleState State;
        public const string ContractId = "G2446.D9.5.selector-selection-hashset-mirror.v1";

        public static string ContractDescription =
        "其余点名成员（逐条）：RimWorld.Building_GravEngine::Inspect | RimWorld.Selector::SelectorOnGUI | RimWorld.MainTabsRoot::SetCurrentTab | RimWorld.InvisibilityUtility::IsHiddenFromPlayer。\n" +
        "同目标方法说明（2026-10-20 逐对核对 + 组合实测）：本模块与 G2447、G2448 同挂同一方法——本模块与 G2447 同挂 RimWorld.Selector::SelectInternal(Object,Boolean,Boolean)，本模块与 G2448 同挂 RimWorld.Selector::DeselectInternal(Object)；写集——本模块在这两个目标方法上只写自有的 HashSet 镜像，G2447 是打补丁期转译器、其判定只读不写游戏状态，G2448 只写宿主那一个 SelectionDrawer.selectTimes 字典 ⇒ 三块写集互不相交；组合实测——G2446+G2447+G2448 三者同装后 SelectInternal 指纹 242 / bodyLen 637、DeselectInternal 指纹 11 / bodyLen 28 均前后不变，三个模块的 Validate 全部 PASS ⇒ 两个改写同时在场、互不破坏，判可共存，该组合的共存核对已全覆盖；分工——本模块负责选择集镜像的建立与对账（免掉 Contains+Remove 的线性扫描），G2447 负责跨图清理循环入口的同图短路，G2448 负责把已损毁对象从 SelectTimes 逐键清理；本模块的判定结论沿用既有结论，本次说明只追加同一目标方法的证据与共存结论。\n" +
            "本模块消除该优化项点名的成本\n" +
            "RimWorld.Selector 把选择集放在一个 List<object> 里，没有并行索引，于是 IsSelected 就是一次\n" +
            "List<object>.Contains 的线性扫描（1.7 IL 实读：5 条指令，静态 call 37 处 + callvirt 34 处），\n" +
            "DeselectInternal 同样先 Contains 再 Remove；而这两处正是每帧路径上的高频读点\n" +
            "Targeter.ConfirmStillValid 每帧对 caster / targetingSource.Caster / 追加目标逐个问一遍，\n" +
            "Verse.Pawn.Tick 每 tick 每个 pawn 问一次（隐藏物自动取消选中），各 gizmo 绘制还要再问。\n" +
            "选择集上限 200（RimWorld.Selector.MaxNumSelected），于是每次问都是最长 200 次引用比较。\n" +
            "机制：为 selected 维护一份 HashSet<object> 镜像，把 IsSelected 与 DeselectInternal 的 Contains\n" +
            "改成 O(1) 查表；镜像的写点就是 selected 的**全部**写点（Add@SelectInternal / Remove@DeselectInternal /\n" +
            "Clear@ClearSelection，已被 IL 普查穷举，见下文锚点③）。\n" +
            "每次查询前做元素数对账，对不上就整表重建 ⇒ 漏掉的写点会在下一次查询前自愈，绝不把过期答案交给宿主。\n" +
            "安全阀：元素数对账不过 ⇒ 当帧不做任何优化（退化成原版 O(n)），成本复现、行为与原版一致；\n" +
            "任何异常 ⇒ 一律放行原实现，绝不吐默认值。HashSet<object> 与 List<object>.Contains 用同一个\n" +
            "EqualityComparer<object>.Default ⇒ 语义逐位相同。\n" +
            "覆盖边界（如实登记）：该条点名 8 个成员，本模块**只覆盖其中 2 个的一部分** ——\n" +
            "IsSelected 的线性扫描被完全消除；DeselectInternal 只消掉了 Contains 那一半，\n" +
            "List::Remove 自己还要再扫一遍下标；get_SelectedPawns 的「每次访问 Clear+重建静态 tmpSelectedPawns」\n" +
            "**不覆盖** —— 自己写明那个静态共享列表会被调用方原地 RemoveAll 污染，省掉重建就会改变\n" +
            "「同帧内再次 get 拿到被污染结果」这一语义，那是语义改变而不是省成本。\n" +
            "⇒ 按「点名缺一条即部分覆盖」的纪律，本模块（G2446）只作部分覆盖、不宣称完全消除。\n" +
            "1.7 IL 实读读数：宿主 Assembly-CSharp.dll sha256=69cf3559…（15,632,896 B，实测）、\n" +
            "Harmony 工坊 0Harmony.dll c8ef7856…（3.0.0.0）；IsSelected codeSize=13/insns=5、\n" +
            "DeselectInternal codeSize=28/insns=11、SelectInternal codeSize=637/insns=242、ClearSelection codeSize=28/insns=8。\n" +
            "挂载点：RimWorld.Selector.IsSelected（prefix 查表作答）、RimWorld.Selector.DeselectInternal（prefix 免掉 Contains + 后缀同步镜像）、\n" +
            "RimWorld.Selector.SelectInternal（后缀加镜像）、RimWorld.Selector.ClearSelection（后缀清镜像）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2446.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（345）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 344;

        private static long hits, misses, rebuilds, faults, skips;

        // ── 镜像 ────────────────────────────────────────────────────
        private static readonly HashSet<object> Mirror = new HashSet<object>();

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type selType;
        private static FieldInfo fSelected;
        private static MethodBase mIsSelected, mDeselectInternal, mSelectInternal, mClearSelection;
        private static bool resolved;

        
        private const int IsSelectedCodeSize = 13;
        private const int IsSelectedInsns = 5;
        private const int DeselectInternalCodeSize = 28;
        private const int DeselectInternalInsns = 11;
        private const int SelectInternalCodeSize = 637;
        private const int SelectInternalInsns = 242;
        private const int ClearSelectionCodeSize = 28;
        private const int ClearSelectionInsns = 8;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(4);
            if (mIsSelected != null) list.Add(mIsSelected);
            if (mDeselectInternal != null) list.Add(mDeselectInternal);
            if (mSelectInternal != null) list.Add(mSelectInternal);
            if (mClearSelection != null) list.Add(mClearSelection);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                selType = AccessTools.TypeByName("RimWorld.Selector");
                if (selType == null) return;
                mIsSelected = AccessTools.Method(selType, "IsSelected", new Type[] { typeof(object) }, null);
                mDeselectInternal = AccessTools.Method(selType, "DeselectInternal", new Type[] { typeof(object) }, null);
                mSelectInternal = AccessTools.Method(selType, "SelectInternal",
                    new Type[] { typeof(object), typeof(bool), typeof(bool) }, null);
                mClearSelection = AccessTools.Method(selType, "ClearSelection", Type.EmptyTypes, null);
                fSelected = FindSelectedField(selType);
            }
            catch (Exception)
            {
                selType = null; fSelected = null;
                mIsSelected = null; mDeselectInternal = null; mSelectInternal = null; mClearSelection = null;
            }
        }

        /// <summary>
        /// 取 `RimWorld.Selector.selected`（private 实例 List&lt;object&gt;）。
        /// ⚠ 不用 nameof/字符串直取字段名 —— 字段名漂移时必须**解析不到**（由 Validate 判负），
        ///   而不是取到同名字段的别的东西。
        /// </summary>
        private static FieldInfo FindSelectedField(Type t)
        {
            if (t == null) return null;
            FieldInfo f = null;
            try
            {
                f = t.GetField("selected", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }
            catch (Exception) { f = null; }
            if (f == null) return null;
            if (f.IsStatic) return null;
            if (f.FieldType != typeof(List<object>)) return null;
            return f;
        }

        // ══ 镜像维护 ═══════════════════════════════════════════════

        /// <summary>读当前选择集（可能是 null）。</summary>
        private static List<object> SelectedList(RimWorld.Selector sel)
        {
            if (sel == null || fSelected == null) return null;
            try { return fSelected.GetValue(sel) as List<object>; }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// 元素数对账：镜像与真列表元素数一致 ⇒ 镜像可信；不一致 ⇒ 整表重建。
        /// ⚠ 重建后立即返回 true —— 宁可多做一次 O(n)，也绝不把过期答案交给宿主。
        /// </summary>
        private static bool EnsureMirror(RimWorld.Selector sel)
        {
            List<object> list = SelectedList(sel);
            if (list == null) return false;
            if (Mirror.Count != list.Count)
            {
                Mirror.Clear();
                for (int i = 0; i < list.Count; i++) Mirror.Add(list[i]);
                rebuilds++;
            }
            return true;
        }

        // ══ 补丁 ═══════════════════════════════════════════════════

        /// <summary>
        /// IsSelected：查镜像 O(1) 作答。
        /// 命中 = 写 __result + return false（跳过原体的 List::Contains 线性扫描）。
        /// 未命中 / 守卫不过 / 异常 ⇒ return true 放行原实现。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "IsSelected")]
        [HarmonyPrefix]
        private static bool PrefixIsSelected(RimWorld.Selector __instance, object __0, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureMirror(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = Mirror.Contains(__0);
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;     // fail-safe：宁可多扫一次，也绝不给过期答案
            }
        }

        /// <summary>
        /// DeselectInternal：镜像说「不在选择集里」⇒ 原体那次 Contains 必然是 false ⇒ 整段可省。
        /// ⚠ 只在**镜像与真列表对账通过**时才敢省（EnsureMirror 失败 ⇒ 放行）。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "DeselectInternal")]
        [HarmonyPrefix]
        private static bool PrefixDeselectInternal(RimWorld.Selector __instance, object __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureMirror(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (Mirror.Contains(__0)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 在集内 ⇒ 交回原体（含 Remove 的那次扫描）
                if (meter) ModuleProbe.Hit(Slot);
                skips++;
                return false;                            // 不在集内 ⇒ 原体的 Contains 必为 false ⇒ 整段无效果
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        /// <summary>DeselectInternal 后缀：把对象移出镜像（HashSet.Remove 与 List.Remove 条件相同 ⇒ 等价）。</summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "DeselectInternal")]
        [HarmonyPostfix]
        private static void PostfixDeselectInternal(RimWorld.Selector __instance, object __0, Exception __exception)
        {
            if (State == null || !State.Active) return;
            try
            {
                if (__exception != null) return;        // 原体抛异常 ⇒ 不动镜像（保守）
                if (__instance == null) return;
                Mirror.Remove(__0);
            }
            catch (Exception) { faults++; }
        }

        /// <summary>
        /// SelectInternal 后缀：把新选中的对象加进镜像。
        /// ⚠ 错误分支（null / 不是 Thing-Zone-Plan / 已 Destroyed / world pawn）会提前 return 而**不**加进 selected，
        ///   此时镜像会多一个元素 ⇒ 元素数对账当场发现 ⇒ 下一次查询前整表重建（自愈）。
        /// ⚠ 已经选中的对象走「IsSelected 为真 ⇒ 跳过 Add」分支 ⇒ HashSet.Add 对已在集内的元素是空操作 ⇒ 计数不变。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "SelectInternal")]
        [HarmonyPostfix]
        private static void PostfixSelectInternal(RimWorld.Selector __instance, object __0, Exception __exception)
        {
            if (State == null || !State.Active) return;
            try
            {
                if (__exception != null) return;
                if (__instance == null) return;
                Mirror.Add(__0);
                misses++;
            }
            catch (Exception) { faults++; }
        }

        /// <summary>ClearSelection 后缀：整表清空（与 selected.Clear() 一一对应）。</summary>
        [HarmonyPatch(typeof(RimWorld.Selector), "ClearSelection")]
        [HarmonyPostfix]
        private static void PostfixClearSelection(RimWorld.Selector __instance, Exception __exception)
        {
            if (State == null || !State.Active) return;
            try
            {
                if (__exception != null) return;
                Mirror.Clear();
            }
            catch (Exception) { faults++; }
        }

        // ══ 锚点断言 ═══════════════════════════════════════════════

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2446要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2446宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (selType == null) return "G2446原 RimWorld.Selector 类型解析不到";
            if (fSelected == null) return "G2446原 RimWorld.Selector.selected（private List<object>）解析不到";
            if (mIsSelected == null) return "G2446原 RimWorld.Selector.IsSelected(object) 解析不到";
            if (mDeselectInternal == null) return "G2446原 RimWorld.Selector.DeselectInternal(object) 解析不到";
            if (mSelectInternal == null) return "G2446原 RimWorld.Selector.SelectInternal(object,bool,bool) 解析不到";
            if (mClearSelection == null) return "G2446原 RimWorld.Selector.ClearSelection() 解析不到";

            // 锚点①：目标方法形态
            MethodInfo mi = mIsSelected as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G2446锚点①失败：IsSelected 返回值类型变成 " + (mi == null ? "(null)" : mi.ReturnType.FullName);
            if (mIsSelected.IsStatic) return "G2446锚点①失败：IsSelected 不再是实例方法";
            if (mIsSelected.IsVirtual) return "G2446锚点①失败：IsSelected 变成 virtual（动态分派面变了）";
            if (mIsSelected.GetParameters().Length != 1) return "G2446锚点①失败：IsSelected 参数数变成 " + mIsSelected.GetParameters().Length;
            
            //   实测 Harmony 3.0 的 AccessTools.Method 在参数类型对不上时**仍会返回**该名字的方法
            
            //   ⇒ 负对照只用「编造的名字」；签名面用**正向断言**（参数类型必须逐字是 object）。
            if (mIsSelected.GetParameters()[0].ParameterType != typeof(object))
                return "G2446锚点①失败：IsSelected 参数类型变成 " + mIsSelected.GetParameters()[0].ParameterType.FullName;
            if (mDeselectInternal.IsStatic) return "G2446锚点①失败：DeselectInternal 不再是实例方法";
            if (mDeselectInternal.GetParameters().Length != 1) return "G2446锚点①失败：DeselectInternal 参数数变成 " + mDeselectInternal.GetParameters().Length;
            if (mDeselectInternal.GetParameters()[0].ParameterType != typeof(object))
                return "G2446锚点①失败：DeselectInternal 参数类型变成 " + mDeselectInternal.GetParameters()[0].ParameterType.FullName;
            if (mSelectInternal.GetParameters().Length != 3) return "G2446锚点①失败：SelectInternal 参数数变成 " + mSelectInternal.GetParameters().Length;
            if (mClearSelection.GetParameters().Length != 0) return "G2446锚点①失败：ClearSelection 参数数变成 " + mClearSelection.GetParameters().Length;

            
            int c = CodeSize(mIsSelected);
            if (c != IsSelectedCodeSize) return "G2446锚点②失败：IsSelected codeSize=" + c + "，要求 " + IsSelectedCodeSize;
            List<CodeInstruction> il = Insns(mIsSelected);
            if (il == null || il.Count != IsSelectedInsns)
                return "G2446锚点②失败：IsSelected 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + IsSelectedInsns;
            c = CodeSize(mDeselectInternal);
            if (c != DeselectInternalCodeSize) return "G2446锚点②失败：DeselectInternal codeSize=" + c + "，要求 " + DeselectInternalCodeSize;
            il = Insns(mDeselectInternal);
            if (il == null || il.Count != DeselectInternalInsns)
                return "G2446锚点②失败：DeselectInternal 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + DeselectInternalInsns;
            c = CodeSize(mSelectInternal);
            if (c != SelectInternalCodeSize) return "G2446锚点②失败：SelectInternal codeSize=" + c + "，要求 " + SelectInternalCodeSize;
            il = Insns(mSelectInternal);
            if (il == null || il.Count != SelectInternalInsns)
                return "G2446锚点②失败：SelectInternal 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + SelectInternalInsns;
            c = CodeSize(mClearSelection);
            if (c != ClearSelectionCodeSize) return "G2446锚点②失败：ClearSelection codeSize=" + c + "，要求 " + ClearSelectionCodeSize;
            il = Insns(mClearSelection);
            if (il == null || il.Count != ClearSelectionInsns)
                return "G2446锚点②失败：ClearSelection 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + ClearSelectionInsns;

            // 锚点③：★ 写点穷举（镜像不失同步的机械证明）
            string w = CensusWrites();
            if (w != null) return "G2446锚点③失败：" + w;

            // 负对照：真正编造的成员名必须解析不到
            if (AccessTools.TypeByName("RimWorld.SelectorZZZ2446") != null)
                return "G2446负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(selType, "IsSelectedZZZ2446", new Type[] { typeof(object) }, null) != null)
                return "G2446负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(selType, "DeselectInternalZZZ2446", new Type[] { typeof(object) }, null) != null)
                return "G2446负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.TypeByName("Verse.SelectorZZZ2446") != null)
                return "G2446负对照失败：编造类型解析到了（判据空转）";
            if (selType.GetField("selectedZZZ2446", BindingFlags.Instance | BindingFlags.NonPublic) != null)
                return "G2446负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        /// <summary>
        /// ★ 写点穷举普查：`selected` 是 private 字段 ⇒ 1.7 原版程序集里只有 RimWorld.Selector 自己的 IL 能改它。
        /// 扫 RimWorld.Selector 的全部方法（DeclaredOnly）：
        
        ///   · 作用于 selected 的 List::Add / List::Remove / List::Clear 必须各恰好 1 处，
        ///     且分别落在 SelectInternal / DeselectInternal / ClearSelection 里；
        ///   · 任何别的写方法（RemoveAll / RemoveAt / Insert / set_Item / Sort …）出现即判负。
        /// 返回 null = 通过；返回非 null = 失败原因。
        /// </summary>
        private static string CensusWrites()
        {
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase[] all;
            try
            {
                all = selType.GetMethods(F);
                ConstructorInfo[] cs = selType.GetConstructors(F);
                var l = new List<MethodBase>(all.Length + cs.Length);
                l.AddRange(all);
                l.AddRange(cs);
                all = l.ToArray();
            }
            catch (Exception) { return "扫 RimWorld.Selector 方法失败（仪器坏了 ⇒ 按判负处理）"; }

            int stfld = 0;
            int nAdd = 0, nRemove = 0, nClear = 0, nOther = 0;
            string otherWho = "";
            string addWho = "", remWho = "", clrWho = "";
            foreach (MethodBase m in all)
            {
                List<CodeInstruction> il = Insns(m);
                if (il == null) return "读 " + m.Name + " 的 IL 失败（仪器坏了 ⇒ 按判负处理）";
                string who = m.DeclaringType.FullName + "::" + m.Name;
                for (int i = 0; i < il.Count; i++)
                {
                    CodeInstruction ci = il[i];
                    // 字段写点
                    FieldInfo fi = ci.operand as FieldInfo;
                    if (ci.opcode == OpCodes.Stfld && fi != null &&
                        fi.DeclaringType == selType && fi.Name == "selected")
                    {
                        stfld++;
                        if (who != selType.FullName + "::.ctor") otherWho = otherWho + " stfld@" + who;
                        continue;
                    }
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodBase callee = ci.operand as MethodBase;
                    if (callee == null) continue;
                    if (callee.DeclaringType == null) continue;
                    if (!TypeMatches(callee.DeclaringType, "System.Collections.Generic.List`1")) continue;
                    string cn = callee.Name;
                    if (cn != "Add" && cn != "Remove" && cn != "Clear" &&
                        cn != "RemoveAll" && cn != "RemoveAt" && cn != "Insert" &&
                        cn != "set_Item" && cn != "Sort" && cn != "Reverse" && cn != "TrimExcess")
                        continue;
                    
                    bool onSelected = false;
                    for (int j = i - 1; j >= 0 && j >= i - 4; j--)
                    {
                        FieldInfo fj = il[j].operand as FieldInfo;
                        if (fj == null) continue;
                        if (fj.DeclaringType == selType && fj.Name == "selected") { onSelected = true; }
                        break;
                    }
                    if (!onSelected) continue;
                    if (cn == "Add") { nAdd++; addWho = who; }
                    else if (cn == "Remove") { nRemove++; remWho = who; }
                    else if (cn == "Clear") { nClear++; clrWho = who; }
                    else { nOther++; otherWho = otherWho + " " + cn + "@" + who; }
                }
            }
            if (stfld != 1) return "selected 的 stfld 写点=" + stfld + "，要求恰好 1（.ctor 赋值）" + otherWho;
            if (nAdd != 1) return "selected 的 List::Add 写点=" + nAdd + "，要求恰好 1" + otherWho;
            if (nRemove != 1) return "selected 的 List::Remove 写点=" + nRemove + "，要求恰好 1" + otherWho;
            if (nClear != 1) return "selected 的 List::Clear 写点=" + nClear + "，要求恰好 1" + otherWho;
            if (nOther != 0) return "selected 出现了额外写方法" + otherWho;
            if (!addWho.EndsWith("::SelectInternal")) return "selected 的 Add 写点落在 " + addWho + "，要求 SelectInternal";
            if (!remWho.EndsWith("::DeselectInternal")) return "selected 的 Remove 写点落在 " + remWho + "，要求 DeselectInternal";
            if (!clrWho.EndsWith("::ClearSelection")) return "selected 的 Clear 写点落在 " + clrWho + "，要求 ClearSelection";
            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int CodeSize(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                return b.GetILAsByteArray().Length;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>
        /// 取原方法指令。⚠ Harmony 3.0 **没有** AccessTools.GetInstructions ⇒ 走
        /// HarmonyLib.PatchProcessor.GetOriginalInstructions（1.7 Harmony 环境的已知事实）。
        /// </summary>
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
                DynamicMethod dm = new DynamicMethod("g2446_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参
        /// （`System.Collections.Generic.List`1[[System.Object, ...]]`），与 `System.Collections.Generic.List`1`
        /// 做字符串全等比较**永远为假** ⇒ 判据会静默读成 0。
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

        public static string Report()
        {
            return "G2446 hits=" + hits + " misses=" + misses + " skips=" + skips + " rebuilds=" + rebuilds + " faults=" + faults + " mirror=" + Mirror.Count + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2446 命中=" + hits + " 放行=" + misses + " 跳过Contains=" + skips
                 + " 整表重建=" + rebuilds + " 故障=" + faults + " 镜像=" + Mirror.Count
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " skips=" + skips
                 + " rebuilds=" + rebuilds + " faults=" + faults + " mirror=" + Mirror.Count
                 + " targets=" + Targets().Length;
        }
    }
}
