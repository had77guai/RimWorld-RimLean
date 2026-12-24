using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // 四元组回退列（每个补丁目标一行；宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单）：
    // Verse.Message｜get_ShouldDrawBackground｜N7.BackgroundPrefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.WindowStack｜InsertAtCorrectPositionInList｜N7.AfterInsert｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // Verse.WindowStack｜TryRemove｜N7.AfterRemove｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //
    
    // 源码行锚（Assembly-CSharp 源码行号，分块读）：
    
    //   源码行 265981         if (ShouldDrawBackground) —— 位于 Message.Draw 交给 ImmediateWindow 的委托体内，每条消息每次绘制一次
    //   源码行 265971-266029  Message.Draw 全文（ImmediateWindow + 捕获闭包）
    //   源码行 266134-266138  MessagesDoGUI 对 liveMessages（上限 12）逐条 Draw
    //   源码行 277841-277876  WindowStack.ImmediateWindow（线性扫描 windows 列表 + requests 登记）
    //   源码行 277391-277394  Window.CausesMessageBackground 基类恒 false
    //   源码行 277713 / 277926 / 278020  全文件仅三处 windows 列表成员变更写入点
    [LeanModule("N7", "消息背景判定帧内合并（与 G2329 同靶：键集合并后由本模块独占判定）", 2, HostGen.V17), HarmonyPatch]
    public static class N7
    {
        public static ModuleState State;
        public const string ContractId = "N7.A0.message-background-frame-memo.v1";
        public const string ContractDescription = "改什么：把原版「每条消息每次绘制都遍历整个窗口栈、对每个窗口虚调用 CausesMessageBackground」这一步，改成窗口栈成员不变时同一帧只算一次，同帧其余消息直接复用这一次的结论。\n好处：窗口栈不增不减时，每帧多条消息的多次全栈遍历与虚调用合并成一次；收益待测，本机没有实测毫秒数字。\n代价：窗口栈每增删一个非即时窗就作废重算，窗口频繁开关时命中率下降；悬停 tooltip 期间即时窗进出频繁，这段时间的命中数会下降。\n安全网：启用前逐个核证每一个窗口子类对 CausesMessageBackground 的实现是常量返回，发现任意一个实现含非常量逻辑、或即时窗不再是恒 false，模块在启用前自行停用并弹信说明；窗口栈成员一有增删立刻作废缓存；本模块不改动任何窗口，也不改动消息的绘制内容与文字。";

        
        private const byte LdcI4_0 = 0x16;
        private const byte LdcI4_1 = 0x17;
        private const byte Ret = 0x2A;

        private const int BodyNotConstant = 0;
        private const int BodyConstFalse = 1;
        private const int BodyConstTrue = 2;

        private static MethodInfo getter, insert, remove;
        private static bool resolved;

        // 缓存：帧号 + 成员变更戳同时相等才复用。戳是单调自增的，任何成员变更都让它前进，
        // 因此同一戳下的窗口栈成员集合与上一次求值时逐项相同。
        private static int cachedFrame = -1;
        private static long cachedStamp = -1;
        // 键集合并（见 BackgroundPrefix 上方说明）：并入 G2329 的两个键分量。
        private static int cachedProgramState = int.MinValue;
        private static int cachedWindowCount = int.MinValue;
        private static bool cachedValue;
        private static long stamp;

        private static long hits, misses, faults;
        private static long insertInvalidations, removeInvalidations, immediateSkips;
        private static long framesSeen, lastFrame = -1;
        private static int overrideCount, trueOverrideCount;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            PropertyInfo property = typeof(Message).GetProperty("ShouldDrawBackground",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            getter = property == null ? null : property.GetGetMethod(true);
            insert = AccessTools.Method(typeof(WindowStack), "InsertAtCorrectPositionInList");
            remove = AccessTools.Method(typeof(WindowStack), "TryRemove", new[] { typeof(Window), typeof(bool) });
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { getter, insert, remove };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 三个目标、三种补丁：用显式 Install 逐个挂，不走类级 HarmonyPatch 的属性推断，
        // 避免 Harmony 对「多目标 + 不同补丁种类」的属性配对规则出现歧义（同 R05 形态）。
        public static void Install(Harmony harmony)
        {
            // ★ 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 3 个目标共 3 个挂载点（Core.cs:3694 的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点落在下面 3 个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            MethodBase[] t = Targets();
            harmony.Patch(t[0], prefix: Patch(nameof(BackgroundPrefix)));
            harmony.Patch(t[1], postfix: Patch(nameof(AfterInsert)));
            harmony.Patch(t[2], postfix: Patch(nameof(AfterRemove)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(typeof(N7).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ★ 计量轴常量。Slot = manifest 行号 14（**从 Manifest[] 顺序实数得出**，非抄）。
        //   挂载形态（显式 Install ⇒ `[HarmonyPatch]` 是死特性）与插桩点位置见 `Install` 处注释。
        //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
        private const int Slot = 14;

        public static MethodBase[] Watches()
        {
            MethodBase[] extra = Gate.Methods(typeof(Message));
            var list = new List<MethodBase>();
            list.AddRange(extra);
            MethodBase[] anchors = new MethodBase[] {
                AccessTools.Method(typeof(Window), "CausesMessageBackground"),
                AccessTools.PropertyGetter(typeof(WindowStack), "Count"),
                AccessTools.PropertyGetter(typeof(WindowStack), "Item"),
                AccessTools.Method(typeof(WindowStack), "ImmediateWindow"),
                AccessTools.Method(typeof(WindowStack), "Add"),
                AccessTools.Method(typeof(WindowStack), "TryRemove", new[] { typeof(Type), typeof(bool) }),
                AccessTools.Method(typeof(WindowStack), "RemoveWindowsOfType"),
                AccessTools.Method(typeof(WindowStack), "Notify_ClickedInsideWindow"),
                AccessTools.PropertyGetter(typeof(Current), "ProgramState"),
                AccessTools.PropertyGetter(typeof(Find), "WindowStack") };
            foreach (MethodBase m in anchors)
            {
                if (m == null) throw new MissingMethodException("N7依赖面读取缺失");
                if (list.IndexOf(m) < 0) list.Add(m);
            }
            return list.ToArray();
        }

        private static int ConstantBody(MethodBase method)
        {
            if (method == null) return BodyNotConstant;
            MethodBody body;
            try { body = method.GetMethodBody(); }
            catch (Exception) { return BodyNotConstant; }
            if (body == null || body.ExceptionHandlingClauses.Count != 0) return BodyNotConstant;
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != 2 || il[1] != Ret) return BodyNotConstant;
            if (il[0] == LdcI4_0) return BodyConstFalse;
            if (il[0] == LdcI4_1) return BodyConstTrue;
            return BodyNotConstant;
        }

        // 核证前提：窗口栈里每个窗口对 CausesMessageBackground 的返回值只取决于「它是哪个类」，
        // 不取决于任何其它状态。只要这条成立，判定结果就只由窗口栈的成员集合决定，
        // 而成员集合的每一处写入点都在本模块的监视之下。
        private static string AuditOverrides()
        {
            overrideCount = 0;
            trueOverrideCount = 0;
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int a = 0; a < assemblies.Length; a++)
            {
                Assembly assembly = assemblies[a];
                if (assembly == null || assembly.IsDynamic) continue;
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (Exception) { continue; }
                for (int i = 0; i < types.Length; i++)
                {
                    Type type = types[i];
                    if (type == null || !typeof(Window).IsAssignableFrom(type)) continue;
                    MethodInfo method = type.GetMethod("CausesMessageBackground",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (method == null) continue;
                    int kind = ConstantBody(method);
                    if (kind == BodyNotConstant) return "N7窗口子类含非常量实现：" + type.FullName;
                    overrideCount++;
                    if (kind == BodyConstTrue) trueOverrideCount++;
                    // 即时窗的进出被本模块跳过不作废；它必须恒 false，否则这个跳过不成立。
                    if (type == typeof(ImmediateWindow) && kind != BodyConstFalse)
                        return "N7即时窗判定不是恒false：" + type.FullName;
                }
            }
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N7要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N7游戏二进制版本未认证";
            if (getter == null) return "N7原ShouldDrawBackground取值器缺失";
            if (insert == null) return "N7原InsertAtCorrectPositionInList签名缺失";
            if (remove == null) return "N7原TryRemove签名缺失";
            if (!getter.IsStatic || getter.ReturnType != typeof(bool) || getter.GetParameters().Length != 0)
                return "N7原ShouldDrawBackground签名不符";
            MethodInfo causes = AccessTools.Method(typeof(Window), "CausesMessageBackground");
            if (causes == null || !causes.IsVirtual || causes.ReturnType != typeof(bool) ||
                causes.GetParameters().Length != 0 || ConstantBody(causes) != BodyConstFalse)
                return "N7原窗口虚判定签名或常量性不符";
            if (AccessTools.PropertyGetter(typeof(WindowStack), "Count") == null ||
                AccessTools.PropertyGetter(typeof(WindowStack), "Item") == null)
                return "N7窗口栈读取口缺失";
            FieldInfo windows = AccessTools.Field(typeof(WindowStack), "windows");
            if (windows == null || !windows.IsPrivate) return "N7窗口栈存储未封闭";
            if (AccessTools.Field(typeof(RealTime), "frameCount") == null) return "N7帧号字段缺失";
            return AuditOverrides();
        }

        // 原版取值：逐字照抄 源码行 265886-265898 的三段逻辑（非游戏中恒 true；游戏中全栈 OR）。
        private static bool Original()
        {
            if (Current.ProgramState != ProgramState.Playing) return true;
            WindowStack stack = Find.WindowStack;
            for (int i = 0; i < stack.Count; i++)
            {
                if (stack[i].CausesMessageBackground()) return true;
            }
            return false;
        }

        // ── 同靶键集合并（冲突复核时实读确认）────────────────────────────
        // 冲突方 G2329 与本模块同挂 Verse.Message::get_ShouldDrawBackground 的 prefix，双方都写 __result。
        // 本模块前缀在 Gate.CanUse 下恒跳体（命中读缓存、未命中也算一遍 Original()），故谁先跑谁独占判定。
        
        // 两者互补而非包含 ⇒ 本模块把 G2329 的两个分量并入自己的键，得到并集键（上界更严、不会更松），
        // 并以 [HarmonyPriority(Priority.First)] 保证并集键先判（G2329 未声明优先级 = Normal），
        // 使「先跑者键更弱」的形态在结构上不可能出现。G2329 的后缀仍会记账，但不再影响取值。
        [HarmonyPriority(Priority.First)]
        [HarmonyPrefix]
        private static bool BackgroundPrefix(ref bool __result)
        {
            // ★ 探针计量：守卫假⇒Fallback；缓存命中⇒Hit；缓存未命中⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int frame = RealTime.frameCount;
                if (frame != lastFrame) { framesSeen++; lastFrame = frame; }
                // 并集键：帧号 + 成员变更戳 + ProgramState + 窗口数（后两项来自 G2329）。
                int programState = (int)Current.ProgramState;
                WindowStack keyStack = Find.WindowStack;
                int windowCount = keyStack == null ? -1 : keyStack.Count;
                if (cachedFrame == frame && cachedStamp == stamp
                    && cachedProgramState == programState && cachedWindowCount == windowCount)
                {
                    hits++;
                    State.Hits++;
                    __result = cachedValue;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                bool value = Original();
                misses++;
                State.Misses++;
                cachedFrame = frame;
                cachedStamp = stamp;
                cachedProgramState = programState;
                cachedWindowCount = windowCount;
                cachedValue = value;
                __result = value;
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N7.背景判定/" + Gate.Desc(e));
                return true;
            }
        }

        // 作废必须无条件执行：模块停用期间发生的成员变更同样要让缓存失效，
        // 否则再次启用时会读到上一次启用时留下的结论。Gate 在 Release 时会调 Clear，
        // 这里的无条件前进是第二重保险。
        [HarmonyPostfix]
        private static void AfterInsert(Window window)
        {
            // ★ 探针计量：独立「每调用点」。本钩子**无条件作废**（不看模块是否启用），
            //   故唯一的两条出路是：即时窗跳过（早退，不推进戳）⇒ Fallback；其余⇒Hit。
            //   ⚠ 本钩子**没有「尝试但未命中」分支**（它不做查表，只推进失效戳）⇒ 不插 Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (window != null && window.GetType() == typeof(ImmediateWindow))
                {
                    immediateSkips++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    return;
                }
                stamp++;
                insertInvalidations++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N7.窗口栈插入/" + Gate.Desc(e));
            }
        }

        [HarmonyPostfix]
        private static void AfterRemove(Window window)
        {
            // ★ 探针计量：同上，独立「每调用点」。即时窗跳过⇒Fallback；其余⇒Hit；无 Miss 分支。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (window != null && window.GetType() == typeof(ImmediateWindow))
                {
                    immediateSkips++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    return;
                }
                stamp++;
                removeInvalidations++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N7.窗口栈移除/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            cachedFrame = -1;
            cachedStamp = -1;
            cachedProgramState = int.MinValue;
            cachedWindowCount = int.MinValue;
            cachedValue = false;
            hits = 0;
            misses = 0;
            faults = 0;
            insertInvalidations = 0;
            removeInvalidations = 0;
            immediateSkips = 0;
            framesSeen = 0;
            lastFrame = -1;
        }

        public static string Report()
        {
            return "N7 命中=" + hits + "｜重算=" + misses + "｜帧=" + framesSeen + "｜插入作废=" + insertInvalidations + "｜移除作废=" + removeInvalidations + "｜即时窗跳过=" + immediateSkips + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "N7 " + status + "｜命中=" + hits + "｜重算=" + misses + "｜帧=" + framesSeen +
                "｜插入作废=" + insertInvalidations + "｜移除作废=" + removeInvalidations +
                "｜即时窗跳过=" + immediateSkips + "｜戳=" + stamp +
                "｜窗口子类实现=" + overrideCount + " 其中恒true=" + trueOverrideCount +
                "｜故障=" + faults;
        }
    }
}
