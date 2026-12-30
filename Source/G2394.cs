// G2394 · MainTabsRoot.OpenTab 帧内重复「全窗类型扫描」收敛为每帧一次（帧级记忆 + 指纹作废）

// 合同：G2394.D9.2.opentab-frame-memo.v1
//

// 「OpenTab => Find.WindowStack.WindowOfType<MainTabWindow>()?.def 每次求值都执行
//   WindowStack.WindowOfType 泛型全窗类型扫描；grep 全库 19 处消费。…
//   同一帧内「当前打开页签」是低频变化量却按 事件×按钮 次数重扫，Inspect 页签常驻打开使全库对
//   OpenTab 的查询永远至少扫到第 1 窗命中，属结构性冗余/可缓存的每帧恒定重复推导」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4









//   ⇒ 本体只是「一次扫描 + 取 def」，**无任何写入、无副作用、无事件订阅**。






//    解码器自证：GetTypes=16,221、decoded/withBody=99.975%、正控制 4/4 非 0、负对照 11/11 精确为 0）：
//     · Verse.WindowStack::WindowOfType = **35** 个调用点；
//     · 其中 `WindowOfType<MainTabWindow>` 的 owner **有且仅有 1 个**：`RimWorld.MainTabsRoot::get_OpenTab`
//       （逐泛型实参普查，16 个不同实参实例，其余 15 个是 FloatMenu / IdeoUI 等别的类型）。
//     · `RimWorld.MainTabsRoot::get_OpenTab` = **30** 个调用点、**22 个不同 owner**。
//   ⇒ ★ OpenTab 的全部成本**只有一个汇点**：无论谁读，都必过这一个 getter。
//     这正是 R1「看路径不看方法名」允许只挂源头的理由。
// ▓ 30 个消费点里与点名清单对账（真/假各列出，IL 证据，非 grep）：
//     ✅ 真消费 OpenTab（本模块覆盖）：
//        MainTabsRoot::AutoCloseInspectionTabIfNothingSelected / SetCurrentTab / ToggleTab /
//        HandleLowPriorityShortcuts、MainButtonWorker::InterfaceTryActivate / DoButton、
//        Verse.GameInfo::GameInfoUpdate、Verse.TickManager::get_NotPlaying、
//        Verse.MouseoverReadout::get_ShouldShow、Verse.GizmoGridDrawer::DrawGizmoGrid、
//        RimWorld.MapGizmoUtility::MapUIOnGUI、RimWorld.Selector::SelectorOnGUI、
//        RimWorld.ITab::get_StillValid、RimWorld.InspectPaneUtility::OpenTab、…

//        **不据此判为已修复**、也不当作本模块的覆盖缺口）：
//        RimWorld.Building_GravEngine::Inspect(bool) —— 它所在的
//        `Building_GravEngine+<>c__DisplayClass74_0::<Inspect>b__0` 读的是 **get_TabWindow**，
//        不是 get_OpenTab；RimWorld.LessonAutoActivator::LessonAutoActivatorUpdate ——
//        全程序集无任何 get_OpenTab 读取；RimWorld.UIRoot_Play::UIRootOnGUI 本身不直接读，
//        但它**每事件驱动整条链**（UIRootOnGUI → MainButtonsRoot.MainButtonsOnGUI → DoButtons
//        → MainButtonWorker::DoButton → **get_OpenTab**），成本经链传导、同样被本模块消掉。
// ▓ ⚠⚠ 同靶声明（须合并裁定，已按「绝不允许因此弃修」的原则照常修复）：
//     既有模块 **N15**（RimLean.N15）**也在 `MainTabsRoot::get_OpenTab` 上挂了前缀记忆**。
//     用**反射读产物 dll**（非 grep 源码）确认：
//       · `N15.Targets()` 返回 6 项，第 6 项就是 `RimWorld.MainTabsRoot::get_OpenTab`；
//       · dll 内确有 `OpenTabPrefix` / `OpenTabPostfix` / `OpenTabFingerprintValid` 三个方法。
//     **但 N15 当前不会安装**：运行期校验实读 `N15 BLOCK: N15游戏二进制版本未认证`
//     且 `模块闸 DENY`（三参 LeanModule 重载 ⇒ Hosts 默认 V16，V16 & V17 == 0）。
//     ⇒ 该成本在当前 dll 上**仍然是活的**，本模块不是重复造轮子，而是在补一个已失效的承载方。
//     本模块与 N15 的机制同形（帧 + 窗口栈指纹），若日后重新启用 N15，两者共存也只是
//     「两个同键记忆表先后命中」，不产生互相错误的结果；但那属同靶合并的裁定范围。
// ⚠ 与本地私有 Mod 的 148 个补丁点**无重叠**：149 行补丁点清单逐行匹配
//   MainTabsRoot / OpenTab / WindowOfType / MainButtonDef / WindowStack / MapPawns /
//   ToggleMechTab 全部 **0 命中**。
// ⚠ 无转译器、无 IL 改写：只用 prefix + postfix，跳体在托管层完成。
//
// ══ 三、本模块消什么 ════════════════════════════════════════════════════
//   ★ 消：**同一帧内第 2~30 次** `WindowOfType<MainTabWindow>()` 的全窗线性扫描

//   计数依据（IL 实读，非估算）：get_OpenTab 全程序集 **30 个调用点**，其中
//     `MainButtonWorker::DoButton`（**每按钮每事件一次**，主按钮约 12~15 个）与
//     `MainTabsRoot::HandleLowPriorityShortcuts`（**每事件**）、`Selector::SelectorOnGUI`、
//     `MouseoverReadout::get_ShouldShow`、`GizmoGridDrawer::DrawGizmoGrid`、
//     `MapGizmoUtility::MapUIOnGUI`、`GameInfoUpdate`（每帧）等都在列。
//     Unity 每帧至少发 layout + repaint 两个事件 ⇒ 单帧几十次同质扫描。
//     本模块把它压到 **每帧 1 次真算**，其余走 O(1) 字段读。
//   帧内第一次**刻意保留**（至少要真扫一次；跨帧缓存才是行为改动，见「行为差异面」第 4 条）。
//   机制 = 前缀帧级记忆 + 后缀记账：
//     命中 ⇒ 写 __result 并 return false（跳体 ⇒ 整个 WindowOfType 扫描不执行）；
//     未命中 / 守卫不过 / 读值失败 / 异常 ⇒ 一律 return true 放行原实现。
//   记忆键 = (Verse.RealTime.frameCount, WindowStack **实例**, Count, 首元素, 尾元素)：
//     ① 跨帧必重算；② 换栈实例 ⇒ 重算；③ 任何一次增删严格改变 Count ⇒ 重算；
//     ④ 首尾成员身份兜住「Count 不变但两端被换」。
//     ⚠ 帧号取 `Verse.RealTime.frameCount`（UnityStubs 内**不存在** UnityEngine.Time，
//       用 Time.frameCount 会 CS0117）。
//
// ══ 四、R1/R2/R3/R4 ════════════════════════════════════════════════════
// ── R1（看路径不看方法名）：成本路径是「任何地方读当前页签」，本模块挂在该路径的
//    **唯一源头**（get_OpenTab 本体），而不是逐个消费侧各挂一次。
// ── R2（逐路径点名）：点名清单 8 个成员，逐条对账见「二、▓ 30 个消费点里与点名清单对账」。
//    5 个是真消费点且**同时**被覆盖（因为它们全走这一个 getter）；

//    亦不虚构「已覆盖」）。
// ── R3（安全阀）：锚点形态/长度/IL 计数任一不符、解码器 call 解析数为 0、负对照解析到了
//    ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//    运行期任何守卫不过或抛异常 ⇒ 前缀 return true 放行原实现。⛔ catch 分支里绝不 return false。
// ── R4（生效性闸）：本机制**不含时间窗口/节奏门/计数门**，是**帧内去重**。
//    触发前提「同一帧内 ≥2 次 get_OpenTab」是**结构性**的：Unity 每帧至少 layout+repaint，
//    每个事件里 DoButton 对每个主按钮各读一次 ⇒ 单帧 ≥2 次恒成立。
//    不套用其他模块的节奏常量；本模块也不读任何 tick 常量。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   1) 玩家可见结果不变：命中时写回的是**本帧第一次原版真算出的同一个 MainButtonDef 对象**
//      （同一引用，非副本、非重建）。


//   3) 跨帧绝不缓存：记忆键含 RealTime.frameCount ⇒ 关页签/开页签/切到别的页签**下一帧立即正确**。
//   4) ⚠ 唯一可观察的差异（**一帧滞后**，刻意接受）：同一帧内窗口栈发生「数量不变、首尾不变、
//      但中间某个 MainTabWindow 被换掉」的改动（例如 [.., Tab1, Dialog] → [.., Tab2, Dialog]）
//      时，指纹**不会失配**，该帧后续读取会拿到上一次的页签身份，影响面是
//      「按钮高亮 / AutoCloseInspectionTabIfNothingSelected 的判断晚一帧」。
//      ⚠ 这与既有 N15 的失效判据**完全同形**（N15 用 count+first+last），不是本模块新引入的形态。
//   5) 只挂 MainTabsRoot.get_OpenTab 一个 getter；窗口栈、页签窗口本体、按钮绘制全部不改。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2394", "MainTabsRoot.OpenTab 帧内重复全窗类型扫描收敛为每帧一次（帧级记忆+窗口栈指纹作废）", 2, HostGen.V17)]
    public static class G2394
    {
        public static ModuleState State;
        public const string ContractId = "G2394.D9.2.opentab-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除点名的成本：" +
            "MainTabsRoot.OpenTab 这个派生属性每次求值都执行 WindowStack.WindowOfType<MainTabWindow> 的" +
            "全窗线性类型扫描，而它在同一帧内被重复求值数十次（DoButtons 每按钮、HandleLowPriorityShortcuts 每事件、" +
            "SelectorOnGUI / MouseoverReadout / GizmoGridDrawer / GameInfoUpdate 等），全程序集 30 个调用点。\n" +
            "1.7 IL 实读（ 69cf3559…，Get-FileHash 实算；Harmony 工坊 0Harmony.dll c8ef7856… / 3.0.0.0）\n" +
            "  ▓ get_OpenTab codeSize=23、10 条指令：call Find::get_WindowStack → callvirt WindowOfType<MainTabWindow> → " +
            "brtrue → ldnull/ret，否则 ldfld MainTabWindow::def → ret。**本体零写入、零副作用**。\n" +
            "  ▓ WindowOfType<T> codeSize=74、29 条指令、泛型(1)：循环内每窗 2 次 List<Window>::get_Item + 1 次 isinst，\n" +
            "循环条件用 get_Count；未命中时初始化默认返回值后返回。成本随窗口数线性。\n" +
            "  ▓ 全程序集普查（分母 91,616 方法 / 415,310 call·callvirt；解码器自证正控制 4/4 非 0、负对照 11/11 精确 0）：" +
            "WindowOfType 共 35 个调用点，但 `WindowOfType<MainTabWindow>` 的 owner **有且仅有 1 个** = get_OpenTab；" +
            "get_OpenTab 共 30 个调用点 / 22 个 owner ⇒ **全部成本只经这一个汇点**。\n" +
            "机制：帧级记忆。命中 ⇒ 写 __result 并 return false（整个 WindowOfType 扫描不执行）；" +
            "未命中/守卫不过/读值失败/异常一律 return true 放行原实现；后缀只在原体真跑过且未抛异常时记账。\n" +
            "键 = (RealTime.frameCount, WindowStack 实例, Count, 首元素, 尾元素)。跨帧/换栈/增删/换两端 ⇒ 重算。\n" +
            "⚠ 帧号用 Verse.RealTime.frameCount（UnityStubs 内不存在 UnityEngine.Time）。\n" +
            "锚点：get_OpenTab 必须 public 实例零参、返回 RimWorld.MainButtonDef、声明在 Assembly-CSharp.dll、codeSize=23；" +
            "其 IL 内 callvirt WindowOfType=1、call Find::get_WindowStack=1、ldfld MainTabWindow::def=1；" +
            "WindowOfType 必须是 Verse.WindowStack 上的泛型(1) 方法且 codeSize=74、ldfld windows=2、List.get_Item=2、get_Count=1；" +
            "Verse.RealTime.frameCount 必须是 static int；WindowStack 的 Count/Item 读取口解析得到；" +
            "解码器 call 解析数为 0 ⇒ 判为仪器缺陷不作 IL 判负；负对照 4 条编造成员必须解析为 0。任一不过即 Block。\n" +
            "⚠ 同靶声明（须合并裁定）：既有 **N15** 也在 get_OpenTab 上挂前缀记忆（反射读产物 dll 确认其 Targets 第 6 项即此靶），" +
            "但 N15 现读数为 `BLOCK: 游戏二进制版本未认证` + `模块闸 DENY`（三参 LeanModule ⇒ Hosts 默认 V16）" +
            "⇒ **在当前 dll 上永不安装，该成本是活的**。本模块与 N15 机制同形；" +
            "若重新启用 N15，两者共存不产生互相错误的结果，但合并与否属同靶合并的裁定范围。\n" +
            "⚠ 残余成本（本模块不覆盖，如实声明）：① 每帧第一次的全窗扫描（不可约）；" +
            "② 指纹只取 count+首尾 ⇒ 同帧内「数量与两端均不变但中间页签被换」时会晚一帧生效（与 N15 同形）。\n" +
            "⚠ 点名 8 个成员里，Building_GravEngine::Inspect / LessonAutoActivatorUpdate / UIRoot_Play::UIRootOnGUI " +
            "在 1.7 IL 上不是本条成本的直接消费点（前者所在闭包读的是 get_TabWindow；后者靠事件链传导）。" +
            "按实测如实记录为点名清单瑕疵，不据此判为已修复。\n" +
            "补丁目标：RimWorld.MainTabsRoot::get_OpenTab（prefix 跳体写 __result + postfix 记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2394.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ 探针：Slot=manifest行号（303）；记录点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 300;

        // ── 帧级记忆 ──
        private static bool memoValid;
        private static int memoFrame;
        private static RimWorld.MainButtonDef memoValue;
        private static object memoStack;
        private static int memoCount;
        private static object memoFirst;
        private static object memoLast;

        // ── 反射解析结果 ──
        private static Type tabsRootType;
        private static MethodInfo mOpenTab;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        // ── 1.7 实测指纹（Validate 断言用；任一漂移即 Block）──
        private const int OpenTabCodeSize = 23;
        private const int WindowOfTypeCalls = 1;
        private const int GetWindowStackCalls = 1;
        private const int TabDefFieldReads = 1;
        private const int WotCodeSize = 74;
        private const int WotWindowsFieldReads = 3;
        private const int WotGetItemCalls = 2;
        private const int WotGetCountCalls = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mOpenTab == null) return new MethodBase[0];
            return new MethodBase[] { mOpenTab };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tabsRootType = AccessTools.TypeByName("RimWorld.MainTabsRoot");
                if (tabsRootType == null) return;
                mOpenTab = AccessTools.PropertyGetter(tabsRootType, "OpenTab");
                if (mOpenTab == null) return;
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mOpenTab = null; fFrameCount = null;
            }
        }

        private static FieldInfo FindField(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo[] fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < fs.Length; i++) if (fs[i].Name == name) return fs[i];
            return null;
        }

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体，WindowOfType 全窗扫描整段不执行）。
        /// 任何守卫不过 / 读值失败 / 异常 ⇒ return true，让原实现照跑并自己扫一次。
        /// ⛔ catch 分支里绝不 return false —— 那会把「记忆不可用」变成「返回上一次的页签」。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(ref RimWorld.MainButtonDef __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (RealTime.frameCount != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Verse.WindowStack stack = Find.WindowStack;
                if (stack == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(stack, memoStack)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = stack.Count;
                if (count != memoCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (count <= 0)
                {
                    // 空栈：原版此刻必定扫 0 个窗口返回 null。记忆值若也是 null 才是等价命中。
                    if (memoValue != null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                else
                {
                    if (!ReferenceEquals(stack[0], memoFirst)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!ReferenceEquals(stack[count - 1], memoLast)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __state = 1;              // 标记「本次是跳体」⇒ 后缀不再记账
                __result = memoValue;     // 写 __result + return false 才是「跳过原体并采用本值」
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;               // 出错一律放行原实现（fail-safe：宁可多扫一次，绝不给错值）
            }
        }

        /// <summary>
        /// 只在原体真的跑了的时候记账。__state==1 表示前缀已跳体（后缀仍执行但不重复记账）。
        /// ⚠ 原体抛异常时绝不用半成品结果覆盖记忆。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(ref RimWorld.MainButtonDef __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                Verse.WindowStack stack = Find.WindowStack;
                memoValue = __result;
                memoStack = stack;
                memoCount = (stack == null) ? -1 : stack.Count;
                memoFirst = (stack == null || memoCount <= 0) ? null : stack[0];
                memoLast = (stack == null || memoCount <= 0) ? null : stack[memoCount - 1];
                memoFrame = RealTime.frameCount;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoValue = null;
            memoStack = null;
            memoCount = -1;
            memoFirst = null;
            memoLast = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2394要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2394宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tabsRootType == null) return "G2394原 RimWorld.MainTabsRoot 类型缺失";
            if (mOpenTab == null) return "G2394原 MainTabsRoot::OpenTab 取值器解析不到";
            if (fFrameCount == null) return "G2394原 Verse.RealTime.frameCount 字段缺失";
            if (!fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G2394原 Verse.RealTime.frameCount 不再是 static int（帧号读出面变了）";

            // 锚点①：靶方法形态必须与 1.7 实测一致。
            if (mOpenTab.DeclaringType != tabsRootType)
                return "G2394锚点①失败：OpenTab 取值器的 DeclaringType 是 " + mOpenTab.DeclaringType.FullName;
            if (mOpenTab.IsStatic) return "G2394锚点①失败：OpenTab 取值器不再是实例方法";
            if (mOpenTab.GetParameters().Length != 0) return "G2394锚点①失败：OpenTab 取值器不再是零参";
            if (mOpenTab.ReturnType != typeof(RimWorld.MainButtonDef))
                return "G2394锚点①失败：OpenTab 返回类型变成 " + mOpenTab.ReturnType.FullName;
            if (!mOpenTab.IsSpecialName) return "G2394锚点①失败：OpenTab 取值器 IsSpecialName 为假";
            if (mOpenTab.Module == null || mOpenTab.Module.Name != "Assembly-CSharp.dll")
                return "G2394锚点①失败：靶方法所属模块是 " +
                       (mOpenTab.Module == null ? "(null)" : mOpenTab.Module.Name);

            
            int code = CodeSize(mOpenTab);
            if (code != OpenTabCodeSize)
                return "G2394锚点②失败：get_OpenTab codeSize=" + code + "，要求 " + OpenTabCodeSize + "（1.7 指纹漂移）";

            // 锚点③：靶方法 IL 里的成本结构必须仍是「一次 WindowOfType 扫描 + 取 def」。
            List<CodeInstruction> il = Insns(mOpenTab);
            if (il == null) return "G2394锚点③失败：IL 解码失败（PatchProcessor 未返回指令）";
            int nCall, nNullOp;
            if (!CountCalls(il, out nCall, out nNullOp))
                return "G2394锚点③失败：方法体 call 操作数解析数=0 ⇒ 判为解码器缺陷，不作 IL 判负";
            int nWot = CountCallTo(il, "Verse.WindowStack", "WindowOfType");
            if (nWot != WindowOfTypeCalls)
                return "G2394锚点③失败：get_OpenTab 内 WindowStack::WindowOfType 调用数=" + nWot +
                       "，要求 " + WindowOfTypeCalls + "（1.7 实测 1；=0 说明成本结构已变，>1 说明本模块漏消）";
            int nStack = CountCallTo(il, "Verse.Find", "get_WindowStack");
            if (nStack != GetWindowStackCalls)
                return "G2394锚点③失败：get_OpenTab 内 Find::get_WindowStack 调用数=" + nStack +
                       "，要求 " + GetWindowStackCalls + "（1.7 实测 1）";
            int nDef = CountFieldOp(il, "RimWorld.MainTabWindow", "def", "ldfld");
            if (nDef != TabDefFieldReads)
                return "G2394锚点③失败：get_OpenTab 内 MainTabWindow::def 读取数=" + nDef +
                       "，要求 " + TabDefFieldReads + "（1.7 实测 1）";

            // 锚点④：本模块消掉的那一趟扫描本体必须仍是「按窗口数线性」的形状。
            Type wsType = AccessTools.TypeByName("Verse.WindowStack");
            if (wsType == null) return "G2394锚点④失败：Verse.WindowStack 类型解析不到";
            MethodInfo wot = null;
            foreach (MethodInfo mi in wsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "WindowOfType" || !mi.IsGenericMethod) continue;
                if (mi.GetGenericArguments().Length != 1) continue;
                wot = mi; break;
            }
            if (wot == null) return "G2394锚点④失败：Verse.WindowStack 上泛型(1) 的 WindowOfType 解析不到";
            int wcode = CodeSize(wot);
            if (wcode != WotCodeSize)
                return "G2394锚点④失败：WindowOfType codeSize=" + wcode + "，要求 " + WotCodeSize + "（1.7 指纹漂移）";
            List<CodeInstruction> wil = Insns(wot);
            if (wil == null) return "G2394锚点④失败：WindowOfType 的 IL 解码失败";
            int wc, wn;
            if (!CountCalls(wil, out wc, out wn))
                return "G2394锚点④失败：WindowOfType 的 call 解析数=0 ⇒ 解码器缺陷，不作 IL 判负";
            int nWin = CountFieldOp(wil, "Verse.WindowStack", "windows", "ldfld");
            if (nWin != WotWindowsFieldReads)
                return "G2394锚点④失败：WindowOfType 内 windows 字段读取数=" + nWin +
                       "，要求 " + WotWindowsFieldReads + "（1.7 实测 3：循环体取表 1 + isinst 命中路径复读 1 + 循环条件取 Count 1）";
            int nItem = CountGenericListItem(wil, "Verse.Window");
            if (nItem != WotGetItemCalls)
                return "G2394锚点④失败：WindowOfType 内 List<Window>.get_Item 调用数=" + nItem +
                       "，要求 " + WotGetItemCalls + "（1.7 实测 2：isinst 一次 + unbox.any 一次）";
            int nCnt = CountGenericListCount(wil, "Verse.Window");
            if (nCnt != WotGetCountCalls)
                return "G2394锚点④失败：WindowOfType 内 List<Window>.get_Count 调用数=" + nCnt +
                       "，要求 " + WotGetCountCalls + "（1.7 实测 1：循环条件）";

            // 锚点⑤：本模块的记忆键读取面必须都还在。
            if (AccessTools.PropertyGetter(wsType, "Count") == null)
                return "G2394锚点⑤失败：Verse.WindowStack::Count 取值器解析不到";
            if (AccessTools.PropertyGetter(wsType, "Item") == null)
                return "G2394锚点⑤失败：Verse.WindowStack::Item 索引器取值器解析不到";
            if (AccessTools.TypeByName("RimWorld.MainTabWindow") == null)
                return "G2394锚点⑤失败：RimWorld.MainTabWindow 类型解析不到";
            Type realTimeType = AccessTools.TypeByName("Verse.RealTime");
            if (realTimeType == null) return "G2394锚点⑤失败：Verse.RealTime 类型解析不到";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainTabsRoot::get_OpenTabZZZ2394",
                "RimWorld.MainTabsRoot::SetCurrentTabZZZ2394",
                "Verse.WindowStack::WindowOfTypeZZZ2394",
                "Verse.RealTime::frameCountZZZ2394"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].IndexOf(':');
                string tn = fakes[i].Substring(0, sep);
                string mn = fakes[i].Substring(sep + 2);
                Type ft = AccessTools.TypeByName(tn);
                if (ft == null) continue;
                if (AccessTools.Method(ft, mn, Type.EmptyTypes, null) != null)
                    return "G2394负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                if (FindField(ft, mn) != null)
                    return "G2394负对照失败：编造字段 " + fakes[i] + " 竟然解析到了（判据空转）";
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
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) n++;
            }
            return n;
        }

        private static bool IsFieldOp(CodeInstruction ci, string type, string name, string op)
        {
            FieldInfo fi = ci == null ? null : ci.operand as FieldInfo;
            if (fi == null || fi.Name != name) return false;
            if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) return false;
            return string.Equals(ci.opcode.Name, op, StringComparison.Ordinal);
        }

        private static int CountFieldOp(List<CodeInstruction> il, string type, string name, string op)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) if (IsFieldOp(il[i], type, name, op)) n++;
            return n;
        }

        /// <summary>数 List&lt;T&gt;::get_Item / get_Count 的调用数，按实参类型 T 精确匹配（泛型实例在 IL 里是构造实例）。</summary>
        private static int CountGenericListItem(List<CodeInstruction> il, string elemType)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsListMethod(il[i], elemType, "get_Item")) n++;
            }
            return n;
        }

        private static int CountGenericListCount(List<CodeInstruction> il, string elemType)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsListMethod(il[i], elemType, "get_Count")) n++;
            }
            return n;
        }

        /// <summary>
        /// 数 List&lt;T&gt;::get_Item / get_Count 的调用数，按元素类型 T 精确匹配。
        /// ⚠⚠ 实测坑（首跑运行期校验抓到的）：`List&lt;Window&gt;.get_Item` 的泛型参数在
        /// **声明类型**上，不在方法上 ⇒ `MethodBase.IsGenericMethod` 为 **false**，
        /// 若按 `mi.IsGenericMethod` 过滤会**恒得 0**（静默假零）。
        /// 正解：取 `DeclaringType.IsGenericType` + `DeclaringType.GetGenericArguments()[0]`。
        /// </summary>
        private static bool IsListMethod(CodeInstruction ci, string elemType, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            if (!dt.FullName.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal))
                return false;
            Type[] ga = null;
            try { ga = dt.GetGenericArguments(); } catch (Exception) { return false; }
            if (ga == null || ga.Length != 1) return false;
            return string.Equals(ga[0].FullName, elemType, StringComparison.Ordinal);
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
                DynamicMethod dm = new DynamicMethod("g2394_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Diagnostics()
        {
            return "G2394 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 记忆栈Count=" + memoCount;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2394 命中=" + hits + "｜重算记账=" + misses + "｜故障=" + faults + "｜记忆有效=" + memoValid + "｜记忆帧=" + memoFrame + "｜记忆Count=" + memoCount + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
