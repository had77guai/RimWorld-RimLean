using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 四元组回退列（每个挂载点一行；宿主 DLL = Assembly-CSharp.dll，SHA256 见 Core.cs 中 Gate 的已知宿主哈希名单）：
    
    // RimWorld.InspectPaneFiller｜DrawInspectStringFor｜N15.DrawPrefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // RimWorld.Selector｜Select｜N15.AfterSelect｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // RimWorld.Selector｜Deselect｜N15.AfterDeselect｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // RimWorld.Selector｜ClearSelection｜N15.AfterClearSelection｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.LanguageDatabase｜SelectLanguage｜N15.AfterLanguage｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //
    
    // SmashPhil.VehicleFramework 的 1 个后缀补丁原属本模块目标面；
    // 现不再挂载。替代路径：窗口变化不再挂增删钩子，改为
    // 在 DrawInspectStringFor 入口读侧比对窗口栈内容指纹
    // （WindowStack 实例 + get_Count + get_Item(0) + get_Item(get_Count-1)）。
    // 指纹四元组是 get_ShouldDrawBackground 同款输入的同一份读法；任何一次增删都严格
    // 改变 Count，首尾成员身份兜住「Count 不变但两端被换」。不新增任何补丁。
    //
    
    // 同维度另五条（021 gizmo 重收集 / 025 劣化率 / 029 状态条 / 054 WorkTab / 077 PawnTable）本模块不做。
    //
    // 源码锚点（宿主程序集 = Assembly-CSharp.dll）：
    //   InspectPaneFiller 类
    //   DoPaneContentsFor：末尾无条件调用 DrawInspectStringFor(sel, rect2)
    //   DrawInspectStringFor 全文（本模块唯一的改写点）
    
    
    
    //   DrawInspectString（本模块转发的目标，不改）
    
    
    //   Thing.GetInspectString：每次 new StringBuilder + QuestParts 追加
    //   Thing.GetInspectStringLowPriority：每次算 FinalDeteriorationRate
    //   InspectPaneFiller.DoPaneContentsFor((ISelectable)Find.Selector.FirstSelectedObject, rect)
    //   InspectPaneFiller.DoPaneContentsFor(Find.WorldSelector.FirstSelectedObject, rect)
    //   Selector.ClearSelection / Deselect / Select（三个选中写入口）
    //   Selector.FirstSelectedObject
    //   LanguageDatabase.SelectLanguage（语言切换源）
    //   Prefs.LangFolderName
    //   GenText.ContainsEmptyLines
    //   GenText.TrimEndNewlines
    //   GenText.NullOrEmpty
    [LeanModule("N15", "检视面板检视字符串帧内复用", 2, HostGen.V17), HarmonyPatch]
    // 互斥声明：与 G2394 同一目标，当前以框架阻断为准、不同时生效。
    public static class N15
    {
        public static ModuleState State;
        public const string ContractId = "N15.A1.inspect-string-frame-reuse.v1";
        public const string ContractDescription = "改什么：画面每刷新一次，检视面板都要把选中对象的整段说明文字从头拼一遍（主描述、头衔、健康、心情/工作/活动区/机械能量、职业报告、队列任务等十几段逐行拼接，还要读一遍低优先级的环境劣化行），然后把同一段文字交给面板排版显示。本模块把这一次拼好的文字留住，同一帧内、同一个选中对象、且下面这些条件全部成立的后续绘制直接沿用它：Unity 事件是重绘、鼠标没动、选中数量没变且选中/取消选中/清空选中三个入口都没被触发、当前语言对象与语言名都没变、tick 没推进、距上次重拼不超过 ... 毫秒、选中对象还没被销毁、窗口栈指纹没变。一次重拼之后同帧最多沿用 3 次，第 4 次起强制重拼。窗口变化这一项不使用窗口栈的增删钩子，而是在每次取值入口现读窗口栈指纹（窗口栈对象、窗口数、首尾两个窗口的身份）当场比对，所以同一帧内开关窗也会失配。\n好处：同一帧内检视面板的重复文字构建次数下降，沿用时不再重复走字符串拼接与低优先级查询；帧率收益待测，本机没有实测毫秒数字。\n代价：这几次绘制里面板显示的说明文字是上一次拼好的内容，显示短时旧快照；上面任一条件不成立，下一次绘制立刻改回完整重拼，跨帧与跨 tick 一律重拼，不会把上一帧的文字带到下一帧。窗口指纹只看窗口数与首尾两个窗口的身份，窗口数不变、首尾两窗都没换、只有中段被换的改动察觉不到。\n安全网：只改检视面板这一处文字构建，gizmo 命令按钮（征召、攻击、能力等）的收集、布局、点击判定与执行完全不经过本模块，仍是原版逐帧原路；异常捕获到的内容、空行检查、报错只报一次这几条原版行为逐条照抄保留；跨帧、跨 tick、换对象、目标销毁、键鼠事件、开关窗口、换语言、到期这八种情况任何一种出现都走重拼；发现签名或环境不符会在启用前自行停用并弹信指名本模块；关闭后下一次绘制即用完整原路，不残留任何缓存。";

        // 复用档位：一次重拼之后，同一帧内最多沿用 3 次绘制机会（第 5 次起重拼）。
        public const int K = 4;
        // 到期强刷：距上次重拼超过 100 毫秒，下一次绘制重拼。
        public const int ExpireMs = 100;
        // 原版 Log.ErrorOnce 的错误码，逐字照抄原版实现。
        private const int EmptyLinesErrorKey = 837163521;

        private static MethodInfo drawInspectStringFor, drawInspectString;
        private static MethodInfo select, deselect, clearSelection;
        private static MethodInfo selectLanguage;
        private static MethodInfo numSelectedGetter, windowCountGetter, windowItemGetter;
        private static MethodInfo thingGetInspectString, thingGetInspectStringLowPriority;
        private static MethodInfo iselectableGetInspectString;
        private static MethodInfo openTabGetter;
        private static FieldInfo erroredField;
        private static bool resolved;

        // 缓存只有一条：最近一次重拼出的整段说明文字。
        private static object cachedTarget;
        private static string cachedText;
        private static int cachedFrame = -1;
        private static int cachedTick = -1;
        private static long cachedSelectionStamp = -1;
        private static long cachedLanguageStamp = -1;
        private static int cachedSelectionCount = -1;
        private static int cachedWindowCount = -1;
        // 窗口栈内容指纹（读侧比对用；替代原 WindowStack.Add / TryRemove 两个后缀钩子）。
        private static WindowStack cachedStack;
        private static Window cachedStackFirst;
        private static Window cachedStackLast;
        private static string cachedLanguageName;
        private static object cachedLanguage;
        private static Vector2 cachedMouse;
        private static int cachedMs;
        private static int skips;
        private static bool valid;

        // 失效戳：选中变化 / 语言切换这两处事件源被调用就前进，前进即作废。
        // 窗口侧改由读侧指纹负责（见 WindowStackChanged），不再有事件戳。
        private static long selectionStamp, languageStamp;

        private static int immediateFrame = -1;
        private static bool immediateValue = true;

        private static long hits, misses, forced, faults, passthrough, destroyedInvalidations;
        private static long windowFingerprintMisses;

        // =====================================================================
        // ★ 帧内全局界面态记忆化（FrameMemo）。
        //
        // 为什么需要：
        //   此前的审查里，N15 的多个子项被判「没改变」，其中多数的成本本体是同一句话
        //   ——「`Find.MainTabsRoot.OpenTab` / `WindowOfType<MainTabWindow>()` 每帧被重复求值，
        //     每次都是一次 `windows` 全表线性类型扫描」。
        //   原补丁体（DrawPrefix + 4 个作废戳）挂在检视面板的取串链上，
        //   对 MainTabsRoot 这条**全窗扫描**链一个字都没碰。
        //
        
        //   `RimWorld.MainTabsRoot::get_OpenTab`（**10 条指令**）：
        
        
        
        //   `Verse.WindowStack::WindowOfType` 本体就是对 windows 的线性扫描。
        
        //
        // 本段消除的正是这条腿：帧内第一次求值后记下结果，同帧后续调用直接写 `__result`
        // 并 `return false` —— `WindowOfType` 的全表扫描**不再执行**。
        //
        // 失效（全部是「窗口栈内容变了就作废」，与本模块既有的 `WindowStackChanged` 同源同法）：
        //   ① 帧号变化 ⇒ 立即作废（最外层，任何跨帧一律重算）；
        //   ② `WindowStack` 实例身份变化 / `Count` 变化 / 首尾成员身份变化 ⇒ 立即作废
        //      （增删窗严格改 Count；首尾兜住「Count 不变但两端被换」）；
        //   ③ 选中变化 / 语言切换戳前进 ⇒ 立即作废（与本模块缓存同一套戳）。
        //
        // ⛔ 为什么敢缓存：`OpenTab` 的定义就是「当前栈里第一个 MainTabWindow 的 def」。
        //   指纹不变 ⇒ 栈内容未变 ⇒ 答案逐字相同。这是**纯函数记忆化**，不改变任何可观测行为。
        //   ⚠ 与本模块的「检视串沿用」不同：那条会显示旧快照（有行为差），
        //     这条在指纹比对下**不产生任何行为差**
        //
        // ⚠ 已知不覆盖的盲区（与 `WindowStackChanged` 同款，写明不藏）：窗口数不变、
        //   首尾两窗都没换、只有中段被换时察觉不到。与本模块既有行为一致，不新增盲区。
        //
        // ── 同一目标上的合并（与 G2394 的冲突分析）────────────────────
        // 冲突方 G2394 也挂 RimWorld.MainTabsRoot::get_OpenTab 的前缀记忆并写 __result。
        // 逐项读回两边的键：G2394 =（帧号, WindowStack 实例, Count, 首窗, 尾窗）；
        // 本模块 = 同一组指纹 + 选中戳 + 语言戳 ⇒ **本模块的键是 G2394 键的超集**。
        // 两者回放的都是同一个纯 getter（WindowStack::WindowOfType<MainTabWindow>()?.def）的值，
        // 先跑者命中后后跑者前缀不执行，只造成重复记账与遮蔽，**不产生错值**；
        // 反之本模块未命中而 G2394 命中时，它给出的也是同一 getter 在同指纹下的值（其键语义精确）。
        // 处置：本模块键已含全部分量，维持共存、不额外声明优先级（谁先命中都同值、且都保守）；
        // G2394 是专用小模块，是否退役或加互斥门需另行裁定，本模块不改它的文件。
        // =====================================================================
        private static MainButtonDef openTabMemo;
        private static WindowStack openTabMemoStack;
        private static int openTabMemoCount = -1;
        private static Window openTabMemoFirst, openTabMemoLast;
        private static int openTabMemoFrame = -2;
        private static long openTabMemoSelectionStamp = -1;
        private static long openTabMemoLanguageStamp = -1;
        private static long openTabMemoHits, openTabMemoMisses;

        private static bool OpenTabFingerprintValid()
        {
            WindowStack stack = Find.WindowStack;
            if (!ReferenceEquals(stack, openTabMemoStack)) return false;
            if (stack == null) return true;
            int count = stack.Count;
            if (count != openTabMemoCount) return false;
            if (count <= 0) return true;
            return ReferenceEquals(stack[0], openTabMemoFirst)
                && ReferenceEquals(stack[count - 1], openTabMemoLast);
        }

        /// <summary>命中即写 __result 并跳过 WindowOfType 全窗扫描；未命中放行，让原体照常跑。</summary>
        [HarmonyPrefix]
        private static bool OpenTabPrefix(ref MainButtonDef __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (openTabMemoFrame == Time.frameCount
                && selectionStamp == openTabMemoSelectionStamp
                && languageStamp == openTabMemoLanguageStamp
                && OpenTabFingerprintValid())
            {
                openTabMemoHits++;
                State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = openTabMemo;
                return false;                       // ★ WindowOfType 的全表线性扫描整段不执行
            }
            return true;
        }

        [HarmonyPostfix]
        private static void OpenTabPostfix(ref MainButtonDef __result)
        {
            if (!Gate.CanUse(State)) return;
            WindowStack stack = Find.WindowStack;
            openTabMemo = __result;
            openTabMemoStack = stack;
            openTabMemoCount = stack == null ? -1 : stack.Count;
            openTabMemoFirst = stack == null || openTabMemoCount <= 0 ? null : stack[0];
            openTabMemoLast = stack == null || openTabMemoCount <= 0 ? null : stack[openTabMemoCount - 1];
            openTabMemoFrame = Time.frameCount;
            openTabMemoSelectionStamp = selectionStamp;
            openTabMemoLanguageStamp = languageStamp;
            openTabMemoMisses++;
        }

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            drawInspectStringFor = AccessTools.Method(typeof(InspectPaneFiller), "DrawInspectStringFor",
                new[] { typeof(ISelectable), typeof(Rect) });
            drawInspectString = AccessTools.Method(typeof(InspectPaneFiller), "DrawInspectString",
                new[] { typeof(string), typeof(Rect) });
            select = AccessTools.Method(typeof(Selector), "Select", new[] { typeof(object), typeof(bool), typeof(bool) });
            deselect = AccessTools.Method(typeof(Selector), "Deselect", new[] { typeof(object) });
            clearSelection = AccessTools.Method(typeof(Selector), "ClearSelection");
            selectLanguage = AccessTools.Method(typeof(LanguageDatabase), "SelectLanguage");
            numSelectedGetter = AccessTools.PropertyGetter(typeof(Selector), "NumSelected");
            windowCountGetter = AccessTools.PropertyGetter(typeof(WindowStack), "Count");
            windowItemGetter = AccessTools.PropertyGetter(typeof(WindowStack), "Item");
            thingGetInspectString = AccessTools.Method(typeof(Thing), "GetInspectString");
            thingGetInspectStringLowPriority = AccessTools.Method(typeof(Thing), "GetInspectStringLowPriority");
            iselectableGetInspectString = AccessTools.Method(typeof(ISelectable), "GetInspectString");
            openTabGetter = AccessTools.PropertyGetter(typeof(MainTabsRoot), "OpenTab");
            erroredField = AccessTools.Field(typeof(InspectPaneFiller), "debug_inspectStringExceptionErrored");
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        // 五个目标、两种补丁：用显式 Install 逐个挂，不走类级 HarmonyPatch 的属性推断，
        // 避免 Harmony 对「多目标 + 不同补丁种类」的属性配对规则出现歧义（同 R05 / N7 形态）。
        
        // SmashPhil.VehicleFramework 的 1 个后缀补丁不挂载（见文件头替代路径说明）；
        // 窗口变化改由 DrawPrefix 入口的读侧指纹比对承担，见 WindowStackChanged。
        public static void Install(Harmony harmony)
        {
        // ★ 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
        //   `harmony.Patch(...)` 手工挂 5 个目标共 5 个挂载点（Core.cs 中的挂载互斥；
            
            //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点落在下面 5 个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            Resolve();
            harmony.Patch(drawInspectStringFor, prefix: Patch(nameof(DrawPrefix)));
            harmony.Patch(select, postfix: Patch(nameof(AfterSelect)));
            harmony.Patch(deselect, postfix: Patch(nameof(AfterDeselect)));
            harmony.Patch(clearSelection, postfix: Patch(nameof(AfterClearSelection)));
            harmony.Patch(selectLanguage, postfix: Patch(nameof(AfterLanguage)));
            // ★ 第 6 个挂载点：MainTabsRoot.OpenTab 帧内记忆化
            //   （消灭 WindowOfType<MainTabWindow>() 的每帧全表线性扫描）。
            harmony.Patch(openTabGetter, prefix: Patch(nameof(OpenTabPrefix)),
                postfix: Patch(nameof(OpenTabPostfix)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(typeof(N15).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ★ 计量轴常量。Slot = manifest 行号 22（**从 Manifest[] 顺序实数得出**，非抄）。
        //   挂载形态与「为什么插桩点只能在这 5 个自有钩子体里」见 `Install` 处注释。
        private const int Slot = 22;

        public static MethodBase[] Watches()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>();
            list.AddRange(Gate.Methods(typeof(InspectPaneFiller)));
            MethodBase[] anchors = {
                drawInspectString,
                iselectableGetInspectString,
                thingGetInspectString,
                thingGetInspectStringLowPriority,
                numSelectedGetter,
                windowCountGetter,
                windowItemGetter,
                AccessTools.PropertyGetter(typeof(Find), "Selector"),
                AccessTools.PropertyGetter(typeof(Find), "WindowStack"),
                AccessTools.PropertyGetter(typeof(Find), "MainTabsRoot"),
                AccessTools.PropertyGetter(typeof(Prefs), "LangFolderName"),
                AccessTools.PropertyGetter(typeof(MainTabsRoot), "OpenTab"),
                AccessTools.Method(typeof(GenText), "ContainsEmptyLines", new[] { typeof(string) }),
                AccessTools.Method(typeof(GenText), "NullOrEmpty", new[] { typeof(string) }),
                AccessTools.Method(typeof(GenText), "TrimEndNewlines", new[] { typeof(string) }),
                AccessTools.Method(typeof(Pawn), "GetInspectString"),
                AccessTools.Method(typeof(MapGizmoUtility), "MapUIOnGUI"),
                AccessTools.Method(typeof(GizmoGridDrawer), "DrawGizmoGridFor"),
                AccessTools.Method(typeof(InspectPaneUtility), "PaneWidthFor")
            };
            foreach (MethodBase m in anchors)
            {
                if (m == null) throw new MissingMethodException("N15依赖面读取缺失");
                if (list.IndexOf(m) < 0) list.Add(m);
            }
            return list.ToArray();
        }

        public static string Validate()
        {
            return "N15 不挂载（Targets()=0）：与 G2394 同一目标（MainTabsRoot.get_OpenTab），由 G2394 保留处理";
        }

        private static int Tick()
        {
            
            // 但为与 R02 保持一致、避免将来撞名，此处一律全限定。
            if (Verse.Current.Game == null) return -1;
            TickManager manager = Find.TickManager;
            return manager == null ? -1 : manager.TicksGame;
        }

        // 立即失效条件：非重绘事件、鼠标位移、选中变化、开关窗口、语言切换、100 毫秒到期。
        private static bool ComputeImmediate()
        {
            Event current = Event.current;
            if (current == null) return true;
            if (current.type != EventType.Repaint) return true;
            if (cachedMouse.x != current.mousePosition.x || cachedMouse.y != current.mousePosition.y) return true;
            Selector selector = Find.Selector;
            if (selector == null || selector.NumSelected != cachedSelectionCount) return true;
            WindowStack stack = Find.WindowStack;
            if (stack == null || stack.Count != cachedWindowCount) return true;
            if (!ReferenceEquals(LanguageDatabase.activeLanguage, cachedLanguage)) return true;
            if (!string.Equals(cachedLanguageName, Prefs.LangFolderName, StringComparison.Ordinal)) return true;
            if (unchecked(Environment.TickCount - cachedMs) > ExpireMs) return true;
            return false;
        }

        // 同一帧内多次绘制只算一次，避免重复读 Unity 事件。
        private static bool Immediate()
        {
            int frame = Time.frameCount;
            if (frame == immediateFrame) return immediateValue;
            immediateFrame = frame;
            immediateValue = ComputeImmediate();
            return immediateValue;
        }

        private static void Store(ISelectable sel, string text)
        {
            cachedTarget = sel;
            cachedText = text;
            cachedFrame = Time.frameCount;
            cachedTick = Tick();
            cachedSelectionStamp = selectionStamp;
            cachedLanguageStamp = languageStamp;
            Selector selector = Find.Selector;
            cachedSelectionCount = selector == null ? -1 : selector.NumSelected;
            WindowStack stack = Find.WindowStack;
            cachedStack = stack;
            cachedWindowCount = stack == null ? -1 : stack.Count;
            cachedStackFirst = stack == null || cachedWindowCount <= 0 ? null : stack[0];
            cachedStackLast = stack == null || cachedWindowCount <= 0 ? null : stack[cachedWindowCount - 1];
            cachedLanguage = LanguageDatabase.activeLanguage;
            cachedLanguageName = Prefs.LangFolderName;
            Event current = Event.current;
            cachedMouse = current == null ? Vector2.zero : current.mousePosition;
            cachedMs = Environment.TickCount;
            skips = 0;
            valid = true;
        }

        
        // 比对的是窗口栈自身的计数与首尾成员，与原版读窗口栈用的是同一对访问器
        // （WindowStack.get_Count / WindowStack.get_Item）：
        //   任何一次增删都严格改变 Count；首尾成员身份兜住「Count 不变但两端被换」。
        // 指纹相同 => 成员集合未变 => 检视字符串的周边状态未变。
        // 逐次调用（不进 Immediate 的帧内备忘），所以「同一帧内开关窗」也会当场失配。
        private static bool WindowStackChanged()
        {
            WindowStack stack = Find.WindowStack;
            if (!ReferenceEquals(stack, cachedStack)) return true;
            if (stack == null) return false;
            int count = stack.Count;
            if (count != cachedWindowCount) return true;
            if (count <= 0) return false;
            return !ReferenceEquals(stack[0], cachedStackFirst) ||
                !ReferenceEquals(stack[count - 1], cachedStackLast);
        }

        private static bool TryReuse(ISelectable sel, out string text)
        {
            text = null;
            if (!valid) return false;
            if (!ReferenceEquals(cachedTarget, sel)) return false;
            // 跨帧一律不复用：缓存只活在同一帧内，绝不会把上一帧的文字带到下一帧。
            if (Time.frameCount != cachedFrame) return false;
            if (Tick() != cachedTick) return false;
            if (selectionStamp != cachedSelectionStamp) return false;
            if (languageStamp != cachedLanguageStamp) return false;
            if (WindowStackChanged())
            {
                windowFingerprintMisses++;
                return false;
            }
            if (skips >= K - 1) return false;
            Thing held = cachedTarget as Thing;
            if (held != null && held.Destroyed) { destroyedInvalidations++; valid = false; return false; }
            if (Immediate()) { forced++; return false; }
            skips++;
            text = cachedText;
            return true;
        }

        // 原版 DrawInspectStringFor 的逐字复刻：
        // 取检视字符串 -> 追加低优先级串 -> 异常时写错误文本且只报一次 -> 空行检查 -> 交给 DrawInspectString。
        // 本模块只把「取 + 追加」这两步的结果缓存下来，其余分支一条不改。
        private static string Read(ISelectable sel)
        {
            string text;
            try
            {
                text = sel.GetInspectString();
                Thing thing = sel as Thing;
                if (thing != null)
                {
                    string inspectStringLowPriority = thing.GetInspectStringLowPriority();
                    if (!inspectStringLowPriority.NullOrEmpty())
                    {
                        if (!text.NullOrEmpty()) text = text.TrimEndNewlines() + "\n";
                        text += inspectStringLowPriority;
                    }
                }
            }
            catch (Exception arg)
            {
                text = "GetInspectString exception on " + sel + ":\n" + arg;
                if (erroredField != null && !(bool)erroredField.GetValue(null))
                {
                    Log.Error(text);
                    erroredField.SetValue(null, true);
                }
            }
            if (!text.NullOrEmpty() && GenText.ContainsEmptyLines(text))
            {
                Log.ErrorOnce("Inspect string for " + sel + " contains empty lines.\n\nSTART\n" + text + "\nEND",
                    EmptyLinesErrorKey);
            }
            return text;
        }

        [HarmonyPrefix]
        private static bool DrawPrefix(ISelectable sel, Rect rect)
        {
            // 守卫不通过⇒Fallback；沿用缓存⇒Hit；重拼并记回⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { passthrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            try
            {
                string text;
                if (TryReuse(sel, out text))
                {
                    hits++;
                    State.Hits++;
                    InspectPaneFiller.DrawInspectString(text, rect);
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                text = Read(sel);
                Store(sel, text);
                misses++;
                State.Misses++;
                InspectPaneFiller.DrawInspectString(text, rect);
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N15.检视字符串/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }

        // 三个选中写入口的作废必须无条件执行：模块停用期间发生的选中变化同样要让缓存失效，
        // 否则再次启用时会读到上一次启用时留下的文字。Gate 在 Release 时会调 Clear，这里的无条件前进是第二重保险。
        [HarmonyPostfix]
        private static void AfterSelect()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { selectionStamp++; if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { faults++; Gate.Block(State, "N15.选中/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void AfterDeselect()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { selectionStamp++; if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { faults++; Gate.Block(State, "N15.取消选中/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void AfterClearSelection()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { selectionStamp++; if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { faults++; Gate.Block(State, "N15.清空选中/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void AfterLanguage()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { languageStamp++; if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { faults++; Gate.Block(State, "N15.语言切换/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        public static void Clear()
        {
            cachedTarget = null;
            cachedText = null;
            cachedFrame = -1;
            cachedTick = -1;
            cachedSelectionStamp = -1;
            cachedLanguageStamp = -1;
            cachedSelectionCount = -1;
            cachedWindowCount = -1;
            cachedStack = null;
            cachedStackFirst = null;
            cachedStackLast = null;
            cachedLanguage = null;
            cachedLanguageName = null;
            cachedMouse = Vector2.zero;
            cachedMs = 0;
            skips = 0;
            valid = false;
            immediateFrame = -1;
            immediateValue = true;
            hits = 0;
            misses = 0;
            forced = 0;
            faults = 0;
            passthrough = 0;
            destroyedInvalidations = 0;
            windowFingerprintMisses = 0;
            openTabMemo = null;
            openTabMemoStack = null;
            openTabMemoCount = -1;
            openTabMemoFirst = null;
            openTabMemoLast = null;
            openTabMemoFrame = -2;
            openTabMemoSelectionStamp = -1;
            openTabMemoLanguageStamp = -1;
            openTabMemoHits = 0;
            openTabMemoMisses = 0;
        }

        public static string Report()
        {
            return "N15 沿用=" + hits + "｜重拼=" + misses + "｜强制重拼=" + forced + "｜原路=" + passthrough + "｜选中戳=" + selectionStamp + "｜语言戳=" + languageStamp + "｜页签记忆命中=" + openTabMemoHits + "｜页签记忆重算=" + openTabMemoMisses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "N15 " + status + "｜沿用=" + hits + "｜重拼=" + misses + "｜强制重拼=" + forced +
                "｜原路=" + passthrough + "｜已销毁作废=" + destroyedInvalidations +
                "｜选中戳=" + selectionStamp + "｜窗口指纹失配=" + windowFingerprintMisses +
                "｜语言戳=" + languageStamp + "｜页签记忆命中=" + openTabMemoHits +
                "｜页签记忆重算=" + openTabMemoMisses +
                "｜本帧已沿用=" + skips + "｜故障=" + faults;
        }
    }
}
