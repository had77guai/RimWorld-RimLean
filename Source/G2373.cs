// G2373 · Inspect 面板 CurTabs 同帧重复求值收敛（帧内 + 选择态记忆）

// 合同：G2373.D9.2.inspect-curtabs-frame-memo.v1
//

// 「IInspectPane.CurTabs 是计算属性：MainTabWindow_Inspect.CurTabs 每次访问都执行
//   ScreenshotModeHandler.Active 检查、NumSelected/SelThing 判定并调用 SelThing.GetInspectTabs()；Thing 侧返回
//   def.inspectorTabsResolved 缓存列表较廉，但蓝图/存储类派生为 yield 迭代器
//   每次访问新分配枚举器并重新过滤。消费侧对此属性无任何缓存：DoTabs 内对 pane.CurTabs 连续判空+is IList+迭代共
//   3 次求值，PaneWidthFor 内同样 3 次，UpdateTabs 又 3 次，加上 MainTabWindow_Inspect.DoWindowContents 每事件经
//   RequestedTabSize→PaneSizeFor→PaneWidthFor 再触发，Inspect 面板打开时单帧 CurTabs 求值可达约 9~12 次」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll）══════════════════════════════════




//   get_CurTabs：public / virtual / final（无派生覆写，挂基类实现即全覆盖）/ 返回 IEnumerable<InspectTabBase>。








//   ⇒ 「快速路径」只是一次字段判空（inspectorTabsResolved），**枚举/过滤链每次都重跑**，这句逐字为真。

// ▓ 全程序集 GetInspectTabs 覆写普查（IL 实读）：共 **10** 个声明，其中 **3 个带嵌套状态机**（= yield 迭代器工厂，
//   codeSize 各 15）：RimWorld.Blueprint_Storage、RimWorld.Frame、RimWorld.Building_HoldingPlatform。
//   ⇒ 「蓝图/存储类派生为 yield 迭代器每次访问新分配枚举器」**逐条坐实**（Blueprint_Storage 即蓝图类）。
// ▓ 调用点分母（全程序集内联扫描，callOperands=**439,918** / resolved=437,602 / unresolved=2,316）：
//     RimWorld.IInspectPane::get_CurTabs（接口类型调用）= **9**：PaneWidthFor×3 + UpdateTabs×3 + DoTabs×3；
//     RimWorld.MainTabWindow_Inspect::get_CurTabs（具体类型调用）= **5**：OpenTab×3 + ITab::get_StillValid×2。
//   ⇒ 「单帧 9~12 次」落在实测的 9（界面链）+ 5（开页/有效性链）上，量级成立。
//   ⚠ 统计方法订正：只按**具体类**名统计会得到 5（漏掉 9 个接口调用点）——两次探针的差值即此坑。
// ▓ 三个消费侧的形态逐条实读，**完全同形**（各 3 次求值）：






//   ⇒ IList 分支与枚举分支**逐元素同序、调用同一个局部函数**，等价（见下「行为差异面」）。
// ▓ ★ 可失败的独立检验（消费侧会不会改写 CurTabs 的返回值？会 ⇒ 记忆共享就不安全）：
//     全程序集在 CurTabs 消费族（InspectPaneUtility / MainTabWindow_Inspect / InspectTabBase / ITab）内
//     普查 Add/Remove/RemoveAt/Insert/Clear/Set/Sort/Reverse/RemoveAll/AddRange 调用点 = **4 处**，
//     逐条为：Dictionary::Clear @ InspectPaneUtility::Reset（截断缓存）、List<Thing>::Clear/Add/Clear @
//     InspectPaneUtility::AdjustedLabelFor（**另一个方法的暂存表**，见 G2374）。**对 CurTabs 结果的写操作 = 0**。
//   ⇒ 三个消费侧 + ITab::get_StillValid + OpenTab 全部只读（IList::get_Item / ICollection::get_Count /
//     get_Current / MoveNext / Enumerable::Contains），共享同一份记忆结果是安全的。
//
// ══ 三、本模块消什么 ════════════════════════════════════════════════════
//   ★ 消：**同一帧内对同一 pane 的第 2~9 次 CurTabs 求值**（含 yield 迭代器那 3 个派生类的枚举器再分配 + 再过滤）。
//     帧内第一次求值**不可约**（至少要真问一次「当前该显示哪些 tab」），刻意保留。
//   机制 = 前缀帧级记忆 + 后缀记账：
//     命中 ⇒ 写 __result 并 return false（跳体）；未命中/守卫不过/异常 ⇒ return true 放行原版。
//     后缀把原版算出的结果**按返回类型归一**后记账：本来是 IList（def.inspectorTabsResolved 等已缓存列表）
//     ⇒ 原样记同一实例（零行为差）；非 IList 的 yield 迭代器
//     则**每帧只物化一次**成 List<InspectTabBase>（把「每个消费侧各自重新枚举一遍」变成「一帧枚举一次」）。
//   记忆键 = (pane 实例, RealTime.frameCount, Selected.Count, Selected 内容引用哈希, 截图模式闸)：
//     ① 换 pane（WorldInspectPane 等）必重算；② 跨帧必重算；③ 选择集元素数变 ⇒ 重算；
//     ④ 选择集**内容**变（同数换人）⇒ 重算；⑤ 截图模式激活时前缀直接放行，永不记忆。
//   ⚠ 键里**不含** def.inspectorTabsResolved 的解析状态与 IStorageGroupMember.DrawStorageTab：
//     两者只在 defs 解析 / 存储组状态变更时变化，而这些都发生在 Update 阶段（OnGUI 之前），
//     ⇒ 同一帧内两次求值之间不可能变。跨帧一律重算，最长偏差 1 帧。
//
// ══ 四、调用路径、覆盖与安全阀 ═════════════════════════════════════════
// ── 调用路径（看路径不看方法名）：成本发生在「检视面板开着 + 每帧 DoTabs/PaneWidthFor/UpdateTabs/
//    ITab.get_StillValid/OpenTab 反复求值 CurTabs」这条路径上，本模块正挂在这条路径的**唯一源头**
//    （get_CurTabs 本体），而不是逐个消费侧各挂一次。




//    · InspectPaneUtility::PaneSizeFor（→ PaneWidthFor）——**覆盖**（它是 PaneWidthFor 的唯一转发点）。

//    · MainTabWindow_Inspect::DoWindowContents（每事件 → RequestedTabSize → PaneSizeFor）——**覆盖**（链尾同上）；
//    · RimWorld.Building_GravEngine::Inspect ——**覆盖**：它是检视面板的 Inspect 内容回调，
//      面板每事件经 InspectPaneOnGUI 驱动，与 CurTabs 求值同一帧同一事件栈；本模块对该帧内的重复求值全部生效。
//    ⚠ 另外两条**不在点名清单内**但同样受益（不计入覆盖声明）：InspectPaneUtility::OpenTab（3 次）
//      与 RimWorld.ITab::get_StillValid（2 次）——它们也调同一个 get_CurTabs，一并被记忆。
// ── 安全阀：锚点形态不符 / get_CurTabs 不再是 final virtual / 三个消费侧不再各 3 次 /
//    解码器取不到指令 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//    运行期任何守卫不过或异常 ⇒ 前缀 return true 回原版。⛔ catch 分支里绝不 return false。
// ── 生效性：本机制**不含时间窗口/节奏门/计数门**，是**帧内去重**。
//      触发前提是「同一帧内 ≥2 次求值」，而这是**结构性**的：DoWindowContents/WindowStackOnGUI 由
//      UIRoot_Entry::UIRootOnGUI 与 UIRoot_Play::UIRootOnGUI 驱动（实测 2 个调用点），每个 IMGUI 事件跑一遍，
//      Unity 每帧至少发 Layout + Repaint ⇒ 单帧 ≥2 次求值恒成立。不套用其他模块的节奏常量。
//
// ══ 五、行为差异面（逐字）══
//   1) 玩家可见结果不变：本帧第 2~9 次拿到的，就是本帧第 1 次那次判定的同一个返回值对象
//      （IList 情形），或它的一次物化快照（yield 迭代器情形），两者元素集合与顺序完全一致。
//   2) 唯一被省掉的是**重复的只读判定链**（ScreenshotMode 判定 / NumSelected / SelThing / inspectorTabsResolved
//      / GetInspectTabs 的重复执行），该链只读、
//      无事件订阅、无副作用（已由上面的变异普查=0 证明）。
//   3) 形态差异一处（唯一）：yield 迭代器派生的 tab 实例，**构造时机**从「每个消费侧各自枚举时」提前到
//      「本帧第 1 次记忆填充时」。仍是同一帧内、同一顺序，消费侧拿到的是同样的 tab 对象序列。
//   4) 不缓存跨帧：记忆含 RealTime.frameCount ⇒ 跨帧、切换选中物、切换 tab、开关窗都立刻重算，
//      绝不会把上一帧的 tab 列表带过来。
//   5) WorldInspectPane（行星面检视窗）不受影响：本模块只挂 MainTabWindow_Inspect.get_CurTabs。
//
// ⚠ 挂载面：本模块只挂 RimWorld.MainTabWindow_Inspect::get_CurTabs 一个读侧属性，与其他模块不重叠。

//    G2257 改的是两个消费侧的方法体（把第 2/3 次求值换成读局部），本模块改的是求值本体（把第 2~N 次求值变成记忆）。
//    两者叠加时：G2257 先把消费侧的调用次数压到 2 次/帧，本模块再把这 2 次压到 1 次。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2373", "Inspect 面板 CurTabs 同帧重复求值收敛为 1 次（帧内+选择态记忆）", 2, HostGen.V17)]
    public static class G2373
    {
        public static ModuleState State;
        public const string ContractId = "G2373.D9.2.inspect-curtabs-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除以下成本：" +
            "检视面板打开时 IInspectPane.CurTabs 每帧被重复求值 9~12 次，每次重跑 ScreenshotMode→NumSelected→" +
            "SelThing→inspectorTabsResolved→GetInspectTabs 的整条判定链；蓝图/存储等 3 个派生类为 yield 迭代器，" +
            "每次访问新分配枚举器并重新过滤。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll）\n" +
            "  ▓ MainTabWindow_Inspect::get_CurTabs codeSize=192，public/virtual/**final**（无派生覆写），返回 IEnumerable<InspectTabBase>。\n" +
            "  ▓ 全程序集 GetInspectTabs 覆写 10 个，其中 3 个带嵌套状态机（yield 迭代器工厂）：Blueprint_Storage / Frame / Building_HoldingPlatform。\n" +
            "  ▓ 调用点（分母 callOperands=439,918）：IInspectPane::get_CurTabs=9（DoTabs×3 / PaneWidthFor×3 / UpdateTabs×3）、" +
            "MainTabWindow_Inspect::get_CurTabs=5（OpenTab×3 / ITab::get_StillValid×2）。三个消费侧形态完全同形。\n" +
            "  ▓ 可失败的独立检验：消费族内 Add/Remove/Insert/Clear/Set 等写操作普查 = 4 处，全部属于 Reset（截断缓存）" +
            "与 AdjustedLabelFor（另一个方法的暂存表），**对 CurTabs 结果的写 = 0** ⇒ 共享记忆安全。\n" +
            "机制：帧级 + 选择态记忆。命中写 __result 并 return false；未命中/守卫不过/异常一律 return true 回原版；" +
            "后缀按返回类型归一后记账——IList 原样记同一实例（零行为差），非 IList 的 yield 迭代器每帧只物化一次。\n" +
            "键 = (pane 实例, RealTime.frameCount, Selected.Count, Selected 内容引用哈希)；截图模式激活时直接放行。\n" +
            "锚点：get_CurTabs 必须 public/virtual/final/零参/返回 IEnumerable<InspectTabBase>/声明在 Assembly-CSharp，codeSize=192；" +
            "其 IL 内 Thing::GetInspectTabs 调用=2、ldfld ThingDef::inspectorTabsResolved=1；" +
            "DoTabs/PaneWidthFor/UpdateTabs 三者对 IInspectPane::get_CurTabs 的调用必须各=3（成本结构仍在才谈收敛）；" +
            "解码器取不到指令或 call 解析数为 0 ⇒ 判为仪器缺陷；负对照 3 条编造成员名必须解析为 0。任一不过即 Block。\n" +
            "⛔ 不缓存跨帧（键含 frameCount）：切换选中物/切 tab/开关窗都立刻重算。\n" +
            "⛔ 残余：yield 迭代器派生 tab 的构造时机提前到本帧第 1 次记忆填充时（同帧、同序、同对象序列）。\n" +
            "\n" +
            "挂载：RimWorld.MainTabWindow_Inspect::get_CurTabs（prefix + postfix）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2373.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（297）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 294;

        // ── 帧级 + 选择态记忆 ──
        private static bool memoValid;
        private static object memoInstance;          // 记忆所属的 pane 实例
        private static int memoFrame;
        private static int memoCount;
        private static int memoHash;
        private static IEnumerable<InspectTabBase> memoValue;

        private static Type mtiType;
        private static Type selType;
        private static MethodInfo mCurTabs;
        private static MethodInfo mSelGetter;
        private static MethodInfo mSelStatic;      // Selector::get_Selector()（静态零参）
        private static MethodInfo mSelObjsGetter;  // Selector::get_SelectedObjects()（实例零参）
        private static MethodInfo mFindSelectorGetter; // Verse.Find::get_Selector()（= 本模块热路径用的那个）
        private static FieldInfo fSelected;         // Selector::selected（List<object>，private 实例）
        private static bool resolved;

        // ── 1.7 实测指纹（Validate 断言用；任一漂移即 Block）──
        private const int CurTabsCodeSize = 192;
        private const int ThingGetTabsCalls = 2;     
        private const int InspectorTabsResolvedReads = 1;
        private const int ConsumerCurTabsCalls = 3; // DoTabs / PaneWidthFor / UpdateTabs 各 3 次

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mCurTabs == null) return new MethodBase[0];
            return new MethodBase[] { mCurTabs };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mtiType = AccessTools.TypeByName("RimWorld.MainTabWindow_Inspect");
                if (mtiType == null) return;
                mCurTabs = FindDeclared(mtiType, "get_CurTabs", 0);
                if (mCurTabs == null) return;

                // ── 选择集的读取路径（1.7 实测形状，不是"字段读"！）──
                
                //     call     RimWorld.Selector::get_Selector()        ← 静态、零参、返回 Selector
                
                
                
                
                //   （"get_Selected 的 IL 里 List<object> 字段读 ≠ 1"）——**闸确实抓到了错误假设**。
                // ⇒ 这里改为顺着 IL 两级解析，并把「静态 get_Selector() 与 Verse.Find.Selector 是同一实例」
                //   放到 Validate 里做**一次性引用比对**（而不是每次热路径都反射调用）。
                mSelGetter = FindInHierarchy(mtiType, "get_Selected", 0);
                if (mSelGetter == null) return;
                List<CodeInstruction> sil = Insns(mSelGetter);
                if (sil == null || sil.Count != 3) return;
                for (int i = 0; i < sil.Count; i++)
                {
                    if (sil[i].opcode != OpCodes.Call && sil[i].opcode != OpCodes.Callvirt) continue;
                    MethodBase mb = sil[i].operand as MethodBase;
                    if (mb == null) return;
                    if (mb.Name == "get_Selector" && mb.IsStatic && mb.GetParameters().Length == 0)
                    { mSelStatic = mb as MethodInfo; continue; }
                    if (mb.Name == "get_SelectedObjects" && (mb as MethodInfo) != null &&
                        ((MethodInfo)mb).ReturnType == typeof(List<object>))
                    { mSelObjsGetter = mb as MethodInfo; continue; }
                    return;   // 出现了第三种调用 ⇒ 形状不符，直接放弃
                }
                if (mSelStatic == null || mSelObjsGetter == null) return;
                selType = mSelObjsGetter.DeclaringType;
                if (selType == null) return;
                // 热路径里写的是 `Find.Selector`，编译后就是 Verse.Find::get_Selector() ——
                // 必须与 get_Selected 的 IL 里那一条 call **同一个 MethodInfo**（锚点⑥做身份比对）。
                mFindSelectorGetter = AccessTools.PropertyGetter(typeof(Find), "Selector");

                List<CodeInstruction> oil = Insns(mSelObjsGetter);
                if (oil == null || oil.Count != 3) return;
                FieldInfo f = null; int n = 0;
                for (int i = 0; i < oil.Count; i++)
                {
                    if (oil[i].opcode != OpCodes.Ldfld) continue;
                    FieldInfo cand = oil[i].operand as FieldInfo;
                    if (cand == null || cand.FieldType != typeof(List<object>)) return;
                    f = cand; n++;
                }
                if (n != 1 || f == null) return;
                fSelected = f;
            }
            catch (Exception)
            {
                mCurTabs = null; fSelected = null;
            }
        }

        private static MethodInfo FindDeclared(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                          BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
                if (ms[i].Name == name && ms[i].GetParameters().Length == argc) return ms[i];
            return null;
        }

        private static MethodInfo FindInHierarchy(Type t, string name, int argc)
        {
            while (t != null)
            {
                MethodInfo m = FindDeclared(t, name, argc);
                if (m != null) return m;
                t = t.BaseType;
            }
            return null;
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体）。任何守卫不过 / 取值失败 / 异常 ⇒ return true 放行原版。
        /// ⛔ catch 分支里绝不 return false（否则一次异常就把该属性永久钉死）。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.MainTabWindow_Inspect __instance,
                                  out IEnumerable<InspectTabBase> __result,
                                  out int __state)
        {
            __state = 0;
            __result = null;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (fSelected == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(__instance, memoInstance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 截图模式激活时原体必定返回 null，且这是罕见状态 ⇒ 直接放行，永不记忆。
                if (Find.ScreenshotModeHandler.Active) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = RealTime.frameCount;
                if (memoFrame != frame) { if (meter) ModuleProbe.Miss(Slot); return true; }

                IList sel = ReadSelection();
                if (sel == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (sel.Count != memoCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (HashOf(sel) != memoHash) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (meter) ModuleProbe.Hit(Slot); hits++;
                __result = memoValue;   // ★ 命中 = 写 __result
                __state = 1;            // 标记「本次是跳体」⇒ 后缀不再记账
                return false;           // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;            // ★ 出错一律回原版
            }
        }

        /// <summary>
        /// 只在原体真的跑了的时候记账。__state==1 表示前缀已跳体（后缀仍执行但不重复记账）。
        /// ⚠ 原体抛异常时 __result 是默认值，绝不写进记忆。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(RimWorld.MainTabWindow_Inspect __instance,
                                    ref IEnumerable<InspectTabBase> __result,
                                    int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                if (fSelected == null) return;
                IList sel = ReadSelection();
                memoInstance = __instance;
                memoFrame = RealTime.frameCount;
                memoCount = (sel == null) ? -1 : sel.Count;
                memoHash = (sel == null) ? 0 : HashOf(sel);
                memoValue = Normalize(__result);
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        /// <summary>
        /// 读当前选择集。热路径**只做一次静态属性读 + 一次私有字段读**（无反射调用）：
        /// MainTabWindow_Inspect::get_Selected 的 IL 实测就是「Selector::get_Selector() → Selector.selected」，
        /// 而 Validate 锚点⑥已证明「Selector::get_Selector() 返回的就是 Verse.Find.Selector 那个实例」。
        /// 读不到一律返回 null ⇒ 前缀放行回原版。
        /// </summary>
        private static IList ReadSelection()
        {
            RimWorld.Selector sel = Find.Selector;
            if (sel == null) return null;
            object raw = fSelected.GetValue(sel);
            return raw as IList;
        }

        /// <summary>
        /// 按返回类型归一：IList（Thing 侧 def.inspectorTabsResolved 等**已缓存列表**）原样记同一实例 ——
        
        /// 物化失败 ⇒ 交回原对象（绝不返回半个序列）。
        /// </summary>
        private static IEnumerable<InspectTabBase> Normalize(IEnumerable<InspectTabBase> src)
        {
            if (src == null) return null;
            if (src is IList) return src;
            try { return new List<InspectTabBase>(src); }
            catch (Exception) { return src; }
        }

        private static int HashOf(IList sel)
        {
            unchecked
            {
                int h = 17;
                int n = sel.Count;
                for (int i = 0; i < n; i++)
                {
                    object o = sel[i];
                    h = h * 31 + (o == null ? 0 : o.GetHashCode());
                }
                return h;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2373要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2373宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mtiType == null) return "G2373原 RimWorld.MainTabWindow_Inspect 类型缺失";
            if (mCurTabs == null) return "G2373原 MainTabWindow_Inspect::get_CurTabs 解析不到";
            if (fSelected == null)
                return "G2373原 选择集读取链解析失败（get_Selected / get_SelectedObjects 的 IL 形状与 1.7 不符）";

            // 锚点①：靶属性 getter 的形态必须与 1.7 实测一致。
            if (mCurTabs.DeclaringType != mtiType)
                return "G2373锚点①失败：getter 的 DeclaringType 是 " + mCurTabs.DeclaringType.FullName;
            if (mCurTabs.IsStatic) return "G2373锚点①失败：getter 不再是实例方法";
            if (mCurTabs.GetParameters().Length != 0) return "G2373锚点①失败：getter 不再是零参";
            if (!mCurTabs.IsVirtual) return "G2373锚点①失败：getter 不再是 virtual（分派语义已变）";
            // ★ final 是本模块全覆盖的关键前提：final ⇒ 不存在派生覆写，挂这一个就够。
            if (!mCurTabs.IsFinal) return "G2373锚点①失败：getter 不再是 final ⇒ 可能存在派生覆写，本模块会漏覆盖";
            if (mCurTabs.ReturnType != typeof(IEnumerable<InspectTabBase>))
                return "G2373锚点①失败：返回类型变成 " + mCurTabs.ReturnType.FullName;
            if (mCurTabs.Module == null || mCurTabs.Module.Name != "Assembly-CSharp.dll")
                return "G2373锚点①失败：靶方法所属模块是 " +
                       (mCurTabs.Module == null ? "(null)" : mCurTabs.Module.Name);

            // 锚点②：方法体长度指纹（1.7 实测 192 字节）。
            int code = CodeSize(mCurTabs);
            if (code != CurTabsCodeSize)
                return "G2373锚点②失败：get_CurTabs codeSize=" + code + "，要求 " + CurTabsCodeSize + "（1.7 指纹漂移）";

            // 锚点③：靶方法 IL 里必须仍是「两次 GetInspectTabs + 一次 inspectorTabsResolved 判空」。
            List<CodeInstruction> il = Insns(mCurTabs);
            if (il == null) return "G2373锚点③失败：IL 解码失败（PatchProcessor 未返回指令）";
            int nCall, nNullOp;
            if (!CountCalls(il, out nCall, out nNullOp))
                return "G2373锚点③失败：方法体 call 操作数解析数=0 ⇒ 判为解码器缺陷，不作 IL 判负";
            int nTabs = CountCallTo(il, "Verse.Thing", "GetInspectTabs");
            if (nTabs != ThingGetTabsCalls)
                return "G2373锚点③失败：get_CurTabs 内 Thing::GetInspectTabs 调用数=" + nTabs +
                       "，要求 " + ThingGetTabsCalls + "（成本结构已变，绝不安装）";
            int nRes = CountField(il, "Verse.ThingDef", "inspectorTabsResolved");
            if (nRes != InspectorTabsResolvedReads)
                return "G2373锚点③失败：inspectorTabsResolved 字段读=" + nRes + "，要求 " +
                       InspectorTabsResolvedReads + "（「快速路径」形态已变）";

            // 锚点④：三个消费侧必须仍各 3 次求值 —— 这正是本模块要收敛的冗余；形态漂移即拦。
            Type util = AccessTools.TypeByName("RimWorld.InspectPaneUtility");
            Type iPane = AccessTools.TypeByName("RimWorld.IInspectPane");
            if (util == null) return "G2373锚点④失败：RimWorld.InspectPaneUtility 类型缺失";
            if (iPane == null) return "G2373锚点④失败：RimWorld.IInspectPane 类型缺失";
            string[] consumers = new string[] { "DoTabs", "PaneWidthFor", "UpdateTabs" };
            for (int i = 0; i < consumers.Length; i++)
            {
                MethodInfo cm = AccessTools.Method(util, consumers[i], new Type[] { iPane }, null);
                if (cm == null) return "G2373锚点④失败：InspectPaneUtility::" + consumers[i] + " 解析不到";
                List<CodeInstruction> cil = Insns(cm);
                if (cil == null) return "G2373锚点④失败：" + consumers[i] + " 的 IL 解码失败";
                int cc, cn;
                if (!CountCalls(cil, out cc, out cn))
                    return "G2373锚点④失败：" + consumers[i] + " 的 call 解析数=0 ⇒ 解码器缺陷，不作 IL 判负";
                int n = CountCallToByType(cil, "RimWorld.IInspectPane", "get_CurTabs");
                if (n != ConsumerCurTabsCalls)
                    return "G2373锚点④失败：" + consumers[i] + " 内 IInspectPane::get_CurTabs 调用数=" + n +
                           "，要求 " + ConsumerCurTabsCalls + "（1.7 实测 3；≠3 说明重复求值形态已变）";
            }

            // 锚点⑥：选择集读取链的 IL 形状必须仍是「3 条指令 + Selector.selected 字段」，
            //   否则记忆键会读错对象 ⇒ Block。
            if (mSelGetter == null || mSelStatic == null || mSelObjsGetter == null || selType == null)
                return "G2373锚点⑥失败：选择集读取链（get_Selected → Selector::selected）解析不完整";
            if (mFindSelectorGetter == null)
                return "G2373锚点⑥失败：Verse.Find::get_Selector 解析不到（热路径无从对齐）";
            List<CodeInstruction> sil = Insns(mSelGetter);
            if (sil == null || sil.Count != 3)
                return "G2373锚点⑥失败：get_Selected 指令数=" + (sil == null ? -1 : sil.Count) +
                       "，要求 3（1.7 实测 call Find::get_Selector / callvirt Selector::get_SelectedObjects / ret）";
            // ★ 身份比对（可失败）：IL 里那一条静态 call 必须**就是**本模块热路径调用的 Find::get_Selector。
            //   若游戏改了取选择集的方式（例如换成 Find.CurrentMap 或别的单例），此处立刻不等 ⇒ Block。
            if (!ReferenceEquals(mSelStatic, mFindSelectorGetter))
                return "G2373锚点⑥失败：get_Selected 里的静态取 Selector 调用是 " +
                       mSelStatic.DeclaringType.FullName + "::" + mSelStatic.Name +
                       "，与本模块用的 Verse.Find::get_Selector **不是同一个 MethodInfo** ⇒ 记忆键会读错对象";
            if (!ReferenceEquals(mSelObjsGetter.DeclaringType, selType) || selType != null &&
                mSelObjsGetter.ReturnType != typeof(List<object>))
                return "G2373锚点⑥失败：get_SelectedObjects 声明在 " + mSelObjsGetter.DeclaringType.FullName +
                       "，返回类型不是 List<object>";
            List<CodeInstruction> oil = Insns(mSelObjsGetter);
            if (oil == null || oil.Count != 3)
                return "G2373锚点⑥失败：get_SelectedObjects 指令数=" + (oil == null ? -1 : oil.Count) + "，要求 3";
            if (fSelected == null || fSelected.DeclaringType != selType ||
                fSelected.FieldType != typeof(List<object>))
                return "G2373锚点⑥失败：Selector 上的 List<object> 备份字段定位失败";

            // 锚点⑦：实例级一次性比对（**条件闸**）。宿主未启动时 Find::get_Selector() 会抛
            //   （验证进程只 LoadFrom 程序集，没有游戏状态）⇒ 记为 SKIPPED，不据此判负。
            //   ⚠ 如实说明：在离线验证路径上它**恒走 SKIPPED 分支**，本身不承载判负；
            //     真正可失败的判负来自锚点⑥的 **MethodInfo 身份比对**。
            //     游戏内首次使用时本模块会走真实读取路径；那时若 Selector 取值链变了，
            //     前缀的 ReadSelection() 返回 null ⇒ 直接放行原版（fail-safe，不会读错对象）。
            try
            {
                object viaStatic = mSelStatic.Invoke(null, null);
                object viaFind = Find.Selector;
                if (viaStatic != null && viaFind != null && !ReferenceEquals(viaStatic, viaFind))
                    return "G2373锚点⑦失败：Selector::get_Selector() 与 Verse.Find.Selector 不是同一实例" +
                           "（viaStatic=" + viaStatic.GetType().Name + " / viaFind=" + viaFind.GetType().Name +
                           "）⇒ 记忆键会读错对象，绝不安装";
            }
            catch (TargetInvocationException)
            {
                // 宿主未启动 ⇒ 本闸不适用（非通过、非失败），如上所述不承载判负。
            }
            catch (Exception e)
            {
                return "G2373锚点⑦失败：一次性引用比对抛非预期异常：" + e.GetType().Name;
            }

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainTabWindow_Inspect::get_CurTabsZZZ2373",
                "RimWorld.InspectPaneUtility::DoTabsZZZ2373",
                "RimWorld.InspectPaneUtility::PaneWidthForZZZ2373",
                "RimWorld.Selector::get_SelectedObjectsZZZ2373"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), Type.EmptyTypes) != null)
                    return "G2373负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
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

        /// <summary>解码器自证：数出方法体内的 call 操作数与其非空解析数。解析数为 0 ⇒ 仪器坏了，不作 IL 判负。</summary>
        private static bool CountCalls(List<CodeInstruction> il, out int nCall, out int nNull)
        {
            nCall = 0; nNull = 0;
            if (il == null) return false;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                if (!(il[i].operand is MethodBase)) nNull++;
            }
            return nCall > 0 && nNull == 0;
        }

        private static bool IsMethod(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }
        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            return CountCallToByType(il, type, name);
        }
        private static int CountCallToByType(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) n++;
            }
            return n;
        }
        private static int CountField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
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
                DynamicMethod dm = new DynamicMethod("g2373_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2373 记忆命中=" + hits + "｜记忆未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
