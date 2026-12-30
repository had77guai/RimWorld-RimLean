

// 合同：G2406.D9.2.nonimmediatedialog-frame-memo.v1
//

// 「DoButton（DCS:421404）尾部 421441-421444 对每个可见按钮每非 Layout 事件执行
//   Find.MainTabsRoot.OpenTab（实现为 WindowStack.WindowOfType<MainTabWindow> 全窗类型扫描，738161/277802-277812）
//   与 Find.WindowStack.NonImmediateDialogWindowOpen（又一次全窗扫描，逐窗 is ImmediateWindow+layer 比较，277582-277595），
//   两项结果对同帧所有按钮完全相同却每按钮重算，仅用于决定是否调 UIHighlighter.HighlightOpportunity（421443），
//   均可帧级缓存消除」
//
// ══ 二、本模块只消其中一段（另一半 OpenTab 已由既有 G2394 消掉）══

//     ✔ `MainTabsRoot.OpenTab` → WindowOfType<MainTabWindow> 全窗类型扫描
//        ⇒ **已由既有模块 G2394 全覆盖**（反射读产物 dll 确认其 Targets() 即 get_OpenTab，
//          运行时校验读数 `G2394 通过 (null) / 代际门放行`）。本模块不重复造轮子。

//        ⇒ **本模块 G2406 消除**（全程序集唯一调用点就是 MainButtonWorker::DoButton）。
//   ⇒ 因目标成本**只被部分消除**，本条目记为尚未完全覆盖（本模块照常登记 G2406），不记「已修复」。

//     ✘ 3 处 `Mouse::IsOver`（IL 实测 DoButton 内 Mouse.IsOver = 3 次），每次展开 `Mouse.get_IsInputBlockedNow`
//        （全程序集 7 个调用点，依赖**实时鼠标位置与 GUI 状态**，不可帧级记忆）；
//     ✘ `MainButtonWorker.get_Disabled` 的三组状态查询（IL 实测 DoButton 内 = 1 次）；

//
// ══ 三、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4




//   全程序集**仅 1 个声明**（无覆写）、**仅 1 个调用点** = `RimWorld.MainButtonWorker::DoButton`。
//   29 条指令的循环体形状：





//     （这五个数字就是本模块 Validate() 的锚点③常量，任一漂移即 Block 自己）。


//   解码器自证：GetTypes=16,221、decoded=90,608、fetch-fail=23、no-body=985、unknownOpcode=**0**、
//   正控制 8/9 非 0、负对照 **7/7 精确为 0**）：
//     · `get_NonImmediateDialogWindowOpen` = **1** 个调用点 = `MainButtonWorker::DoButton`；
//     · `MainButtonWorker::DoButton` 全程序集 = **1** 个调用点 = `MainButtonsRoot::DoButtons`，
//       而 `DoButtons` = 1 个调用点 = `MainButtonsOnGUI` = 1 个调用点 = `UIRoot_Play::UIRootOnGUI`。
//     ⇒ **成本只经这一条唯一路径传导**，底栏常驻 ⇒ 每帧 13~15 按钮 × 2 次以上非 Layout 事件

// ▓ ★ 对照组（同一份 IL 读数，证明「本条成本此前无人消」）：
//     · `get_OpenTab` = **22** 个调用点 → 已由 G2394 覆盖。
//     · `get_WindowsForcePause` = 3 个调用点 → 已由 G2381 覆盖。
//     · `get_AnySearchWidgetFocused` = 4 个调用点（全部在 KeyBindingDef 四属性里）→ **无人覆盖**。
//
// ══ 四、记忆键为什么是 (帧号, 栈实例, Count, 首元素, 尾元素) ══

//      ⚠ 帧号取 Verse.RealTime，**不是** UnityEngine.Time（Verse.RealTime 是 1.7 自身的帧计数权威面，
//        与既有 G2381/G2394 同源）。
//   ② 窗口栈实例引用 —— 换栈（新档/重开）立刻失效，绝不拿旧实例的答案答新实例。
//   ③ `Count` —— 本属性的两个输入 `Window::layer` 与「是不是 ImmediateWindow 实例」

//        `WindowStack::ImmediateWindow` / `WindowStack::AddNewImmediateWindow` /
//        `MainMenuDrawer.<DoMainMenuControls>b__24_2`；
//      三处**全都是「造一个窗口再挂上栈」**，必然改变 Count ⇒ Count 变即失效。
//   ④ 首尾元素引用 —— 兜住「Count 不变但两端被换」。
//   ⚠ 与既有 G2381（get_WindowsForcePause）、G2394（get_OpenTab）**完全同形**，不是本模块新引入的形态。
//
// ══ 五、路径判定 / 安全阀 / 生效性 ══
// ── 路径判定（看路径不看方法名）：成本只发生在「读 NonImmediateDialogWindowOpen」这条路径上，
//    而该属性全程序集只有 1 个调用点 ⇒ 挂求值本体一处即盖住全部。

//    OpenTab 段由 G2394 覆盖，IsOver×3 / Disabled 三组查询 / ButtonTextSubtle 悬停面**未覆盖**
//    ⇒ 依部分覆盖规则本条目记为尚未完全覆盖，本模块登记 G2406。
// ── 安全阀：形态/长度/IL 计数任一不符、记忆键读出面解析不到、负对照解析到了、
//    解码器 call 解析数为 0 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//    运行期任何守卫不过或抛异常 ⇒ 前缀 return true 放行原实现。⛔ catch 分支绝不 return false。
// ── 生效性：本机制**不含时间窗口/节奏门/计数门**，是**帧内去重**。
//    触发前提「同一帧 ≥2 次读该属性」是**结构性**的：底栏常驻 ⇒ 每帧每非 Layout 事件对每个
//    可见按钮各调一次 DoButton ⇒ 13~15 按钮 × ≥2 事件 ⇒ 每帧 ≥26 次恒成立。
//    不套用其他分片节奏常量；本模块也不读任何 tick 常量。
//
// ══ 六、行为差异面（逐字，供审查对照）══
//   1) 玩家可见结果不变：命中时写回的是**本帧第一次原版真算出的同一个 bool 值**（值类型，同值）。
//   2) 被省掉的只有**重复的只读计算**：该 getter 零写入、零副作用、零事件订阅（IL 实读），
//      故跳体不留下任何外部可观察差异。
//   3) 跨帧绝不缓存：记忆键含 RealTime.frameCount ⇒ 对话框/浮窗开关**下一帧立即正确**。
//   4) ⚠ 唯一可观察的差异（**同帧一帧滞后**，刻意接受）：同一帧内窗口栈发生
//      「Count 不变、首尾不变、但**中间某个窗被换成 ImmediateWindow 或 layer 被改写**」时，
//      指纹不失配，该帧后续读取会沿用上一次的答案。
//      可观察面 = 「主按钮是否调用 UIHighlighter.HighlightOpportunity（黄色高亮提示）」，
//      即高亮提示可能晚一帧出现/消失。
//      ⚠ 与既有 G2381 / G2394 的失效判据**完全同形**（帧 + 栈 Count + 首尾），非本模块新引入。
//   5) 只挂 `Verse.WindowStack::get_NonImmediateDialogWindowOpen` 一个 getter；
//      窗口栈本体、MainTabsRoot、Mouse、Widget 绘制全部不改。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2406", "WindowStack.NonImmediateDialogWindowOpen 帧内重复全窗 isinst+layer 扫描收敛为每帧一次（帧级记忆+窗口栈指纹作废）", 2, HostGen.V17)]
    public static class G2406
    {
        public static ModuleState State;
        public const string ContractId = "G2406.D9.2.nonimmediatedialog-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除一个性能条目点名的成本中的**一段**\n" +
            "MainButtonWorker.DoButton 尾部每按钮每非 Layout 事件都求值一次 WindowStack.NonImmediateDialogWindowOpen，" +
            "该派生属性每次求值都对整个窗口栈做「逐窗 is ImmediateWindow + 比 layer」的全窗线性扫描，" +
            "而它的结果对同帧所有按钮完全相同、只用来决定是否调 UIHighlighter.HighlightOpportunity。\n" +
            "1.7 IL 实读（Assembly-CSharp.dll 69cf3559…；Harmony 创意工坊版 0Harmony.dll c8ef7856… / 3.0.0.0，均实测）\n" +
            "  ▓ get_NonImmediateDialogWindowOpen codeSize=65、public 实例零参、返回 bool、**非 virtual**、全程序集仅 1 个声明。\n" +
            "  ▓ 循环体 = ldfld windows → get_Item → isinst Verse.ImmediateWindow → brtrue；" +
            "再 ldfld windows → get_Item → ldfld Verse.Window::layer → ldc.i4.1 → bne.un.s；循环条件 get_Count。\n" +
            "    逐字锚点计数：ldfld windows=3、get_Item=2、get_Count=1、isinst ImmediateWindow=1、ldfld layer=1。\n" +
            "  ▓ 本体零写入/零副作用/零事件订阅 ⇒ 跳体无外部可观察差异。\n" +
            "  ▓ 全程序集普查（分母 91,616 方法+ctor / 415,310 call·callvirt；解码器自证 unknownOpcode=0、负对照 7/7 精确为 0）\n" +
            "    get_NonImmediateDialogWindowOpen = **1** 个调用点 = MainButtonWorker::DoButton；\n" +
            "    DoButton → DoButtons → MainButtonsOnGUI → UIRootOnGUI，每层各只有 1 个调用点 ⇒ 成本只经这一条唯一路径。\n" +
            "    底栏常驻 ⇒ 每帧 13~15 按钮 × ≥2 次非 Layout 事件 ⇒ 每帧 ≥26 次重复全窗扫描，本模块压到每帧 1 次。\n" +
            "机制：帧级记忆。命中 ⇒ 写 __result 并 return false（整段 isinst+layer 扫描不执行）；" +
            "未命中/守卫不过/读值失败/异常一律 return true 放行原实现；后缀只在原体真跑过且未抛异常时记账。\n" +
            "键 = (RealTime.frameCount, WindowStack 实例, Count, 首元素, 尾元素)。\n" +
            "  依据：Window::layer 全程序集 15 处 stfld，12 处在 .ctor，3 处在运行期" +
            "（WindowStack::ImmediateWindow / AddNewImmediateWindow / MainMenuDrawer.<DoMainMenuControls>b__24_2），" +
            "三处都是「造窗再挂栈」⇒ 必改 Count ⇒ Count 变即失效。\n" +
            "⚠ 帧号用 Verse.RealTime.frameCount（static int）。\n" +
            "锚点：getter 必须 public 实例零参、返回 bool、声明在 Assembly-CSharp.dll、codeSize=65；\n" +
            "其 IL 内 ldfld WindowStack::windows=3、List<Window>.get_Item=2、get_Count=1、" +
            "isinst Verse.ImmediateWindow=1、ldfld Verse.Window::layer=1；\n" +
            "Verse.RealTime.frameCount 必须是 static int；Verse.WindowStack 的 Count/Item 取值器必须解析得到；" +
            "解码器 call 解析数为 0 ⇒ 判为解码器缺陷不作 IL 判负；负对照 4 条编造成员必须解析为 0。任一不过即 Block。\n" +
            "⚠ 覆盖关系（必读）： 点名的两段全局推导里，**OpenTab 段已由既有 G2394 全覆盖**" +
            "（反射读产物 dll 确认其 Targets 即 get_OpenTab；运行时校验读数 G2394 通过(null)/代际门放行），本模块不重复造轮子。\n" +
            "⚠ 残余成本（本模块不覆盖，如实声明）：① DoButton 内 Mouse::IsOver 实测 3 次，每次展开 " +
            "Mouse.get_IsInputBlockedNow（全程序集 7 个调用点，依赖实时鼠标位置与 GUI 状态，**不可帧级记忆**）；" +
            "② MainButtonWorker.get_Disabled 的三组状态查询（DoButton 内实测 1 次）；" +
            "③ Widgets::ButtonTextSubtle 内部悬停检测面（该重载 327+ 调用点，**无模块覆盖**（⚠ 订正：此前对 G2308 的交叉引用张冠李戴——实测 G2308 的靶是 Verse.TooltipHandler::TipRegion(Rect,TipSignal)，与本面无关））。\n" +
            "⇒ 因此本条目记为尚未完全覆盖，本模块登记 G2406。\n" +
            "⚠ 同形登记：本模块与既有 G2381（get_WindowsForcePause）、G2394（get_OpenTab）使用**完全相同**的" +
            "「帧 + 栈 Count + 首尾」失效判据；若后续裁定把窗口栈派生属性簇合并成一个模块，本模块可被其吸收，" +
            "届时本条目机制仍等价（合并与否属后续裁定范围，本模块不自行合并）。\n" +
            "挂载点：Verse.WindowStack::get_NonImmediateDialogWindowOpen（prefix 跳体写 __result + postfix 记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2406.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（306）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 303;

        // ── 帧级记忆 ──
        private static bool memoValid;
        private static int memoFrame;
        private static bool memoValue;
        private static object memoStack;
        private static int memoCount;
        private static object memoFirst;
        private static object memoLast;

        // ── 反射解析结果 ──
        private static Type wsType;
        private static MethodInfo mNonImmediate;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        // ── 1.7 实测指纹（Validate 断言用；任一漂移即 Block）──
        private const int NonImmCodeSize = 65;
        private const int WindowsFieldReads = 3;
        private const int GetItemCalls = 2;
        private const int GetCountCalls = 1;
        private const int IsImmediateChecks = 1;
        private const int LayerFieldReads = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mNonImmediate == null) return new MethodBase[0];
            return new MethodBase[] { mNonImmediate };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                wsType = AccessTools.TypeByName("Verse.WindowStack");
                if (wsType == null) return;
                mNonImmediate = AccessTools.PropertyGetter(wsType, "NonImmediateDialogWindowOpen");
                if (mNonImmediate == null) return;
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mNonImmediate = null; fFrameCount = null;
            }
        }

        /// <summary>
        
        /// 任何守卫不过 / 读值失败 / 异常 ⇒ return true，让原实现照跑并自己扫一次。
        /// ⛔ catch 分支里绝不 return false —— 那会把「记忆不可用」变成「返回上一次的判定」。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, out int __state)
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
                if (count > 0)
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
        private static void Postfix(ref bool __result, int __state, Exception __exception, bool __runOriginal)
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
            memoValue = false;
            memoStack = null;
            memoCount = -1;
            memoFirst = null;
            memoLast = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2406要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2406宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (wsType == null) return "G2406原 Verse.WindowStack 类型缺失";
            if (mNonImmediate == null) return "G2406原 WindowStack::NonImmediateDialogWindowOpen 取值器解析不到";
            if (fFrameCount == null) return "G2406原 Verse.RealTime.frameCount 字段缺失";
            if (!fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G2406原 Verse.RealTime.frameCount 不再是 static int（帧号读出面变了）";

            // 锚点①：靶方法形态必须与 1.7 实测一致。
            if (mNonImmediate.DeclaringType != wsType)
                return "G2406锚点①失败：取值器的 DeclaringType 是 " + mNonImmediate.DeclaringType.FullName;
            if (mNonImmediate.IsStatic) return "G2406锚点①失败：取值器不再是实例方法";
            if (mNonImmediate.GetParameters().Length != 0) return "G2406锚点①失败：取值器不再是零参";
            if (mNonImmediate.ReturnType != typeof(bool))
                return "G2406锚点①失败：返回值类型变成 " + mNonImmediate.ReturnType.FullName;
            if (!mNonImmediate.IsSpecialName) return "G2406锚点①失败：取值器 IsSpecialName 为假";
            if (mNonImmediate.IsVirtual)
                return "G2406锚点①失败：取值器变成 virtual（可能存在子类覆写，记忆键会失真）";
            if (mNonImmediate.Module == null || mNonImmediate.Module.Name != "Assembly-CSharp.dll")
                return "G2406锚点①失败：靶方法所属模块是 " +
                       (mNonImmediate.Module == null ? "(null)" : mNonImmediate.Module.Name);

            
            int code = CodeSize(mNonImmediate);
            if (code != NonImmCodeSize)
                return "G2406锚点②失败：codeSize=" + code + "，要求 " + NonImmCodeSize + "（1.7 指纹漂移）";

            
            List<CodeInstruction> il = Insns(mNonImmediate);
            if (il == null) return "G2406锚点③失败：IL 解码失败（PatchProcessor 未返回指令）";
            int nCall, nNullOp;
            if (!CountCalls(il, out nCall, out nNullOp))
                return "G2406锚点③失败：方法体 call 操作数解析数=0 ⇒ 判为解码器缺陷，不作 IL 判负";
            int nWin = CountFieldOp(il, "Verse.WindowStack", "windows", "ldfld");
            if (nWin != WindowsFieldReads)
                return "G2406锚点③失败：内 windows 字段读取数=" + nWin + "，要求 " + WindowsFieldReads + "（1.7 实测 3）";
            int nItem = CountListMethod(il, "Verse.Window", "get_Item");
            if (nItem != GetItemCalls)
                return "G2406锚点③失败：内 List<Window>.get_Item 调用数=" + nItem + "，要求 " + GetItemCalls + "（1.7 实测 2）";
            int nCnt = CountListMethod(il, "Verse.Window", "get_Count");
            if (nCnt != GetCountCalls)
                return "G2406锚点③失败：内 List<Window>.get_Count 调用数=" + nCnt + "，要求 " + GetCountCalls + "（1.7 实测 1）";
            int nIsInst = CountIsInst(il, "Verse.ImmediateWindow");
            if (nIsInst != IsImmediateChecks)
                return "G2406锚点③失败：内 isinst Verse.ImmediateWindow 次数=" + nIsInst +
                       "，要求 " + IsImmediateChecks + "（1.7 实测 1；=0 说明成本结构已变）";
            int nLayer = CountFieldOp(il, "Verse.Window", "layer", "ldfld");
            if (nLayer != LayerFieldReads)
                return "G2406锚点③失败：内 Verse.Window::layer 读取数=" + nLayer +
                       "，要求 " + LayerFieldReads + "（1.7 实测 1）";

            // 锚点④：本模块的记忆键读取面必须都还在。
            if (AccessTools.PropertyGetter(wsType, "Count") == null)
                return "G2406锚点④失败：Verse.WindowStack::Count 取值器解析不到";
            if (AccessTools.PropertyGetter(wsType, "Item") == null)
                return "G2406锚点④失败：Verse.WindowStack::Item 索引器取值器解析不到";
            if (AccessTools.TypeByName("Verse.ImmediateWindow") == null)
                return "G2406锚点④失败：Verse.ImmediateWindow 类型解析不到（isinst 判据失效）";
            if (AccessTools.TypeByName("Verse.RealTime") == null)
                return "G2406锚点④失败：Verse.RealTime 类型解析不到";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            // ⚠ 每条必须是 `Type::Member` 形状：sep = IndexOf(':')，若某条漏了冒号，
            
            string[] fakes = new string[] {
                "Verse.WindowStack::get_NonImmediateDialogWindowOpenZZZ2406",
                "Verse.WindowStack::get_WindowsForcePauseZZZ2406",
                "Verse.WindowStack::get_AnySearchWidgetFocusedZZZ2406",
                "Verse.RealTime::frameCountZZZ2406"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].IndexOf(':');
                if (sep < 0)
                    return "G2406负对照失败：负对照条目本身格式错误（缺 '::'）" + fakes[i] + "（判据空转）";
                string tn = fakes[i].Substring(0, sep);
                string mn = fakes[i].Substring(sep + 2);
                Type ft = AccessTools.TypeByName(tn);
                if (ft == null) continue;
                if (AccessTools.Method(ft, mn, Type.EmptyTypes, null) != null)
                    return "G2406负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                if (FindField(ft, mn) != null)
                    return "G2406负对照失败：编造字段 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            
            string[] fakeTypes = new string[] { "Verse.ImmediateWindowZZZ2406", "Verse.WindowStackZZZ2406" };
            for (int i = 0; i < fakeTypes.Length; i++)
            {
                if (AccessTools.TypeByName(fakeTypes[i]) != null)
                    return "G2406负对照失败：编造类型 " + fakeTypes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static FieldInfo FindField(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo[] fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < fs.Length; i++) if (fs[i].Name == name) return fs[i];
            return null;
        }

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

        /// <summary>解码器自证：数出方法体内的 call 操作数与其非空解析数。解析数为 0 ⇒ 解码器坏了，不作 IL 判负。</summary>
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

        private static int CountIsInst(List<CodeInstruction> il, string typeFullName)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Isinst) continue;
                Type t = il[i].operand as Type;
                if (t != null && string.Equals(t.FullName, typeFullName, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        /// <summary>
        /// 数 List&lt;T&gt;::get_Item / get_Count 的调用数，按**声明类型**上的元素类型 T 精确匹配。
        /// ⚠⚠ 实测坑：`List&lt;Window&gt;.get_Item` 的泛型参数在 DeclaringType 上，不在方法上
        /// ⇒ `MethodBase.IsGenericMethod` 为 false；若按 IsGenericMethod 过滤会**恒得 0**（静默假零）。
        /// 正解：取 `DeclaringType.IsGenericType` + `DeclaringType.GetGenericArguments()[0]`。
        /// </summary>
        private static int CountListMethod(List<CodeInstruction> il, string elemType, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsListMethod(il[i], elemType, name)) n++;
            }
            return n;
        }

        private static bool IsListMethod(CodeInstruction ci, string elemType, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            if (!dt.FullName.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal)) return false;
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
                DynamicMethod dm = new DynamicMethod("g2406_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Diagnostics()
        {
            return "G2406 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 记忆值=" + memoValue
                 + " 记忆栈Count=" + memoCount;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2406 命中=" + hits + "｜重算记账=" + misses + "｜故障=" + faults + "｜记忆有效=" + memoValid + "｜记忆值=" + memoValue + "｜记忆Count=" + memoCount + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
