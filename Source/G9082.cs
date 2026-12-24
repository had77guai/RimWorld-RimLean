// ============================================================================
// G9082 · Verse.ProfilerUI.ProfilerSettingsDrawer::DrawBody(float,float)
//          设置抽屉正文：闭包与整数/单精度文本复用
//


//
// ── 1.7 IL 实读（逐条解码 767 字节 / 231 条指令）────────────


//   结构（按原指令序归纳，不是按源码猜）：























//   十个 lambda 的方法体已逐个解码过：全部是「读闭包字段 prefs/frames/fps → 写 ProfilerPrefsData 某个公开字段」，
//   例如 b__0 = prefs.startOnBoot = (prefs.startOnBoot == false)，b__2 = prefs.historyCapacity = c.frames，

//   ——委托被同步调用后即丢弃，不被保存。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   Prefix 按原指令序整体重放 DrawBody，并：
//     ① 不再分配闭包对象：改用一个静态的「当轮 captured prefs」字段，语义等同闭包捕获的引用；
//     ② 不再每次点击都 new Action：十个 Action 在 Validate 里各建一次并缓存（原版每次命中都分配）；
//     ③ FrameProfiler.HistoryCapacity.ToString() 与 (1000f / session.BudgetMs).ToString("0", inv) 各按值缓存，
//        同一事件内第二次取用不再分配字符串（值变了即重算，故不是脏缓存）。
//
// ── 为什么等价（逐条对 IL 核对）──────────────────────────────────────────────
//   · 控件调用次序、实参（含 ref y 游标推进、ref capacityDraft/fpsDraft 的原地写回）与返回值判定逐条照抄；
//   · 闭包捕获的 prefs 是「进入时取的引用」，缓存 Action 读的是同一个静态引用，逐字段写入对象与值都与原版一致；
//   · 委托从不逃逸（Change 同步 Invoke 后丢弃），复用同一实例无观测差异；
//   · 文本缓存以「值」为键：HistoryCapacity 为 int 精确比较；FPS 文本以 float 精确比较，值变化即重算；
//   · 主线程独占（IMGUI），静态暂存在调用结束时复位；重入时直接放行原版。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 字符串缓存按 CurrentCulture 判失效（Int32::ToString() 受它影响）；若文化对象在同一实例上被原地改写，缓存不会失效。
//   · FPS 文本以 float 相等为键：NaN 永不命中（退化为每次都重算，仍正确）；±0 视为相等（仅当 BudgetMs 为 ±∞ 时才可能触达）。
//   · 异常回落：重放途中宿主自身抛异常时 catch 后 return true 会让原版再执行一遍，属纪律要求的 fail-safe 方向。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 成员缺失 / 未通过 Validate / 重入 / 任何异常 ⇒ 一律 return true 交还原生执行；
//   Validate 在锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;
using Waylith.Profiling.Instrumentation;

namespace RimLean
{
    [LeanModule("G9082", "设置抽屉正文的闭包与数值文本复用", 1, HostGen.V17)]
    public static class G9082
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（839）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 838;

        public const string ContractId = "G9082.VC-RH-PROFILER_SETTINGS_DRAWER.drawbody-alloc-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::DrawBody(float,float)@0x06003E88"
            + "（1.7 实测 codeSize=767 / 231 条指令 / 实例方法 / 形参 w,y / 返回 System.Single）。\n"
            + "消除的成本：每次调用一次的闭包分配、每次命中一次的 10 个 Action 分配，以及每事件 4 次数值转字符串"
            + "（FrameProfiler.HistoryCapacity 两次、1000f/session.BudgetMs 两次）。\n"
            + "做法：Prefix 按原指令序整体重放 DrawBody；闭包改为静态捕获引用、Action 改为一次性缓存、数值文本按值缓存。\n"
            + "行为严格等价依据：控件调用次序与实参逐条照抄（含 ref 游标与 ref 草稿字符串的原地写回）、"
            + "十个 lambda 的写入目标与写入值逐个复刻、委托不逃逸（宿主 Change 同步 Invoke 后丢弃）、文本缓存以值为键。\n"
            + "安全阀：Gate 关闭、成员缺失、未通过 Validate、重入或任何异常 => return true 交还原生执行。\n"
            + "触发条件：性能分析器设置抽屉展开时的每帧 OnGUI 重绘（HOT_FRAME）。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 767;
        private const int TargetSectionCalls = 4;
        private const int TargetCheckboxCalls = 8;
        private const int TargetFieldCalls = 2;
        private const int TargetDrawTargetsCalls = 1;
        private const int TargetChangeCalls = 10;
        private const int TargetFoldChangedCalls = 1;
        private const int TargetPrefsCurrentCalls = 1;
        private const int TargetBudgetCalls = 2;
        private const int TargetSessionReads = 2;
        
        private const int TargetCapacityDraftAddr = 1;
        private const int TargetCapacityDraftWrites = 1;
        
        private const int TargetFpsDraftAddr = 1;
        private const int TargetFpsDraftWrites = 1;

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo sectionMethod;
        private static MethodInfo checkboxMethod;
        private static MethodInfo fieldMethod;
        private static MethodInfo drawTargetsMethod;
        private static MethodInfo changeMethod;
        private static MethodInfo foldChangedMethod;
        private static MethodInfo budgetGetter;
        private static FieldInfo capacityDraftField;
        private static FieldInfo fpsDraftField;
        private static FieldInfo sessionField;

        private static AccessTools.FieldRef<ProfilerSettingsDrawer, string> capacityDraftRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, string> fpsDraftRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, ProfilerSession> sessionRef;

        private delegate void SectionFn(ref float y, float w, string title);
        private delegate bool CheckboxFn(ProfilerSettingsDrawer inst, ref float y, float w, string label, bool value, bool enabled);
        private delegate bool FieldFn(ref float y, float w, string label, string unit, string control, ref string draft, string applied);
        private delegate void DrawTargetsFn(ProfilerSettingsDrawer inst, ref float y, float w, bool enabled);
        private delegate void ChangeFn(Action change);
        private delegate void FoldChangedFn(ProfilerSettingsDrawer inst);

        private static SectionFn sectionFn;
        private static CheckboxFn checkboxFn;
        private static FieldFn fieldFn;
        private static DrawTargetsFn drawTargetsFn;
        private static ChangeFn changeFn;
        private static FoldChangedFn foldChangedFn;

        // 十个缓存的委托：与闭包 lambda 一一对应，只在 Validate 里各建一次。
        private static Action actStartOnBoot, actKeepRunning, actCapacity, actAllocTracking, actMainThreadOnly;
        private static Action actIgnoreThrottle, actInstrumentation, actAutoMute, actFps, actFoldRecursion;

        // 闭包字段的等价载体：当轮捕获的 prefs 引用 + out 参数暂存。
        private static ProfilerPrefsData activePrefs;
        private static int pendingFrames;
        private static float pendingFps;

        // 数值文本缓存（以值为键；值变了即重算，不是脏缓存）。
        private static bool capValid;
        private static int capKey;
        private static string capText;
        private static CultureInfo capCulture;
        private static bool fpsValid;
        private static float fpsKey;
        private static string fpsText;

        private static bool resolved;
        private static bool ready;
        private static bool inFlight;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long hits, bypassed, passes, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                // 不按方法名假定单一重载：逐个按精确签名取，取不到即 null（Validate 报 BLOCK）。
                targetMethod = AccessTools.Method(drawerType, "DrawBody", new[] { typeof(float), typeof(float) });
                sectionMethod = AccessTools.Method(drawerType, "Section", new[] { typeof(float).MakeByRefType(), typeof(float), typeof(string) });
                checkboxMethod = AccessTools.Method(drawerType, "Checkbox", new[] { typeof(float).MakeByRefType(), typeof(float), typeof(string), typeof(bool), typeof(bool) });
                fieldMethod = AccessTools.Method(drawerType, "Field", new[] { typeof(float).MakeByRefType(), typeof(float), typeof(string), typeof(string), typeof(string), typeof(string).MakeByRefType(), typeof(string) });
                drawTargetsMethod = AccessTools.Method(drawerType, "DrawTargets", new[] { typeof(float).MakeByRefType(), typeof(float), typeof(bool) });
                changeMethod = AccessTools.Method(drawerType, "Change", new[] { typeof(Action) });
                foldChangedMethod = AccessTools.Method(drawerType, "OnFoldRecursionChanged", Type.EmptyTypes);
                capacityDraftField = AccessTools.Field(drawerType, "capacityDraft");
                fpsDraftField = AccessTools.Field(drawerType, "fpsDraft");
                sessionField = AccessTools.Field(drawerType, "session");
                if (sessionField != null)
                    budgetGetter = AccessTools.PropertyGetter(sessionField.FieldType, "BudgetMs");
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9082 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁，不依赖类处理器（无 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9082), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9082 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9082 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9082 目标方法缺失：ProfilerSettingsDrawer::DrawBody(float,float)";
            if (t.DeclaringType != drawerType)
                return "G9082 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9082 目标极性错误：DrawBody 实测为实例方法，Prefix 必须用 __instance";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float))
                return "G9082 目标签名异常：要求 (System.Single w, System.Single y)";
            if (ps[0].Name != "w" || ps[1].Name != "y")
                return "G9082 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "，实测 w/y（Harmony 按名绑定，防静默零挂载）";
            if (t.ReturnType != typeof(float))
                return "G9082 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Single";

            if (sectionMethod == null) return "G9082 私有静态方法 Section(ref float,float,string) 缺失";
            if (!sectionMethod.IsStatic) return "G9082 Section 极性不符：实测为静态方法";
            if (checkboxMethod == null) return "G9082 私有实例方法 Checkbox(ref float,float,string,bool,bool) 缺失";
            if (checkboxMethod.IsStatic) return "G9082 Checkbox 极性不符：实测为实例方法";
            if (fieldMethod == null) return "G9082 私有静态方法 Field(ref float,float,string,string,string,ref string,string) 缺失";
            if (!fieldMethod.IsStatic) return "G9082 Field 极性不符：实测为静态方法";
            if (drawTargetsMethod == null) return "G9082 私有实例方法 DrawTargets(ref float,float,bool) 缺失";
            if (drawTargetsMethod.IsStatic) return "G9082 DrawTargets 极性不符：实测为实例方法";
            if (changeMethod == null) return "G9082 私有静态方法 Change(System.Action) 缺失";
            if (!changeMethod.IsStatic) return "G9082 Change 极性不符：实测为静态方法";
            if (foldChangedMethod == null) return "G9082 私有实例方法 OnFoldRecursionChanged() 缺失";
            if (foldChangedMethod.IsStatic) return "G9082 OnFoldRecursionChanged 极性不符：实测为实例方法";

            if (capacityDraftField == null) return "G9082 宿主字段 capacityDraft 缺失";
            if (capacityDraftField.IsStatic) return "G9082 宿主字段 capacityDraft 极性不符：应为实例字段";
            if (capacityDraftField.FieldType != typeof(string)) return "G9082 宿主字段 capacityDraft 类型漂移：" + capacityDraftField.FieldType;
            if (fpsDraftField == null) return "G9082 宿主字段 fpsDraft 缺失";
            if (fpsDraftField.IsStatic) return "G9082 宿主字段 fpsDraft 极性不符：应为实例字段";
            if (fpsDraftField.FieldType != typeof(string)) return "G9082 宿主字段 fpsDraft 类型漂移：" + fpsDraftField.FieldType;
            if (sessionField == null) return "G9082 宿主字段 session 缺失";
            if (sessionField.IsStatic) return "G9082 宿主字段 session 极性不符：应为实例字段";
            if (budgetGetter == null) return "G9082 属性 " + sessionField.FieldType.FullName + "::BudgetMs 缺失";
            if (budgetGetter.ReturnType != typeof(float)) return "G9082 BudgetMs 返回类型异常：" + budgetGetter.ReturnType;

            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9082 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9082 无法读取目标 IL";
            if (il.Length != TargetCodeSize)
                return "G9082 锚点：DrawBody codeSize=" + il.Length + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";

            int cSection = CountToken(t, sectionMethod.MetadataToken, 0x28);
            if (cSection != TargetSectionCalls) return "G9082 锚点：call Section=" + cSection + "，期望 " + TargetSectionCalls;
            int cCheckbox = CountToken(t, checkboxMethod.MetadataToken, 0x28);
            if (cCheckbox != TargetCheckboxCalls) return "G9082 锚点：call Checkbox=" + cCheckbox + "，期望 " + TargetCheckboxCalls;
            int cField = CountToken(t, fieldMethod.MetadataToken, 0x28);
            if (cField != TargetFieldCalls) return "G9082 锚点：call Field=" + cField + "，期望 " + TargetFieldCalls;
            int cTargets = CountToken(t, drawTargetsMethod.MetadataToken, 0x28);
            if (cTargets != TargetDrawTargetsCalls) return "G9082 锚点：call DrawTargets=" + cTargets + "，期望 " + TargetDrawTargetsCalls;
            int cChange = CountToken(t, changeMethod.MetadataToken, 0x28);
            if (cChange != TargetChangeCalls) return "G9082 锚点：call Change=" + cChange + "，期望 " + TargetChangeCalls;
            int cFold = CountToken(t, foldChangedMethod.MetadataToken, 0x28);
            if (cFold != TargetFoldChangedCalls) return "G9082 锚点：call OnFoldRecursionChanged=" + cFold + "，期望 " + TargetFoldChangedCalls;
            MethodInfo currentGetter = AccessTools.PropertyGetter(typeof(ProfilerPrefs), "Current");
            if (currentGetter == null) return "G9082 属性 ProfilerPrefs::Current 缺失";
            int cCurrent = CountToken(t, currentGetter.MetadataToken, 0x28);
            if (cCurrent != TargetPrefsCurrentCalls) return "G9082 锚点：call ProfilerPrefs::get_Current=" + cCurrent + "，期望 " + TargetPrefsCurrentCalls;
            
            int cBudget = CountToken(t, budgetGetter.MetadataToken, 0x6F);
            if (cBudget != TargetBudgetCalls) return "G9082 锚点：call get_BudgetMs=" + cBudget + "，期望 " + TargetBudgetCalls;
            int cSession = CountToken(t, sessionField.MetadataToken, 0x7B);
            if (cSession != TargetSessionReads) return "G9082 锚点：ldfld session=" + cSession + "，期望 " + TargetSessionReads;
            int addrCap = CountToken(t, capacityDraftField.MetadataToken, 0x7C);
            if (addrCap != TargetCapacityDraftAddr) return "G9082 锚点：ldflda capacityDraft=" + addrCap + "，期望 " + TargetCapacityDraftAddr;
            int writeCap = CountToken(t, capacityDraftField.MetadataToken, 0x7D);
            if (writeCap != TargetCapacityDraftWrites) return "G9082 锚点：stfld capacityDraft=" + writeCap + "，期望 " + TargetCapacityDraftWrites;
            int addrFps = CountToken(t, fpsDraftField.MetadataToken, 0x7C);
            if (addrFps != TargetFpsDraftAddr) return "G9082 锚点：ldflda fpsDraft=" + addrFps + "，期望 " + TargetFpsDraftAddr;
            int writeFps = CountToken(t, fpsDraftField.MetadataToken, 0x7D);
            if (writeFps != TargetFpsDraftWrites) return "G9082 锚点：stfld fpsDraft=" + writeFps + "，期望 " + TargetFpsDraftWrites;

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(drawerType, "DrawBodyX", new[] { typeof(float), typeof(float) }) != null)
                return "G9082 负对照失守：编造方法 DrawBodyX 竟然存在（判据空转）";
            if (CountToken(t, sessionField.MetadataToken, 0x7D) != 0)
                return "G9082 负对照失守：stfld session 非零（字段极性判据空转）";

            MethodInfo pre = typeof(G9082).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9082 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool)) return "G9082 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            bool hasInstance = false, hasW = false, hasY = false, hasResult = false;
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name == "__instance" && pp[i].ParameterType == drawerType) hasInstance = true;
                if (pp[i].Name == "w" && pp[i].ParameterType == typeof(float)) hasW = true;
                if (pp[i].Name == "y" && pp[i].ParameterType == typeof(float)) hasY = true;
                if (pp[i].Name == "__result" && pp[i].ParameterType == typeof(float).MakeByRefType()) hasResult = true;
            }
            if (!hasInstance || !hasW || !hasY || !hasResult)
                return "G9082 Prefix 签名不完整（需 __instance / float w / float y / ref float __result）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                capacityDraftRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, string>("capacityDraft");
                fpsDraftRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, string>("fpsDraft");
                sessionRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, ProfilerSession>("session");
                sectionFn = (SectionFn)Delegate.CreateDelegate(typeof(SectionFn), sectionMethod);
                checkboxFn = (CheckboxFn)Delegate.CreateDelegate(typeof(CheckboxFn), checkboxMethod);
                fieldFn = (FieldFn)Delegate.CreateDelegate(typeof(FieldFn), fieldMethod);
                drawTargetsFn = (DrawTargetsFn)Delegate.CreateDelegate(typeof(DrawTargetsFn), drawTargetsMethod);
                changeFn = (ChangeFn)Delegate.CreateDelegate(typeof(ChangeFn), changeMethod);
                foldChangedFn = (FoldChangedFn)Delegate.CreateDelegate(typeof(FoldChangedFn), foldChangedMethod);
                actStartOnBoot = ActStartOnBoot;
                actKeepRunning = ActKeepRunning;
                actCapacity = ActCapacity;
                actAllocTracking = ActAllocTracking;
                actMainThreadOnly = ActMainThreadOnly;
                actIgnoreThrottle = ActIgnoreThrottle;
                actInstrumentation = ActInstrumentation;
                actAutoMute = ActAutoMute;
                actFps = ActFps;
                actFoldRecursion = ActFoldRecursion;
            }
            catch (Exception ex)
            {
                return "G9082 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (capacityDraftRef == null || fpsDraftRef == null || sessionRef == null || sectionFn == null
                || checkboxFn == null || fieldFn == null || drawTargetsFn == null || changeFn == null || foldChangedFn == null)
                return "G9082 运行期句柄建立失败：存在 null 句柄";
            if (actStartOnBoot == null || actKeepRunning == null || actCapacity == null || actAllocTracking == null
                || actMainThreadOnly == null || actIgnoreThrottle == null || actInstrumentation == null
                || actAutoMute == null || actFps == null || actFoldRecursion == null)
                return "G9082 运行期句柄建立失败：存在 null 委托";

            ready = true;
            return null;
        }

        // ── 十个 lambda 的等价复刻：写的是同一对象、同一字段、同一值 ──────────
        private static void ActStartOnBoot() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.startOnBoot = !p.startOnBoot; }
        private static void ActKeepRunning() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.keepRunningWhenClosed = !p.keepRunningWhenClosed; }
        private static void ActCapacity() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.historyCapacity = pendingFrames; }
        private static void ActAllocTracking() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.allocTracking = !p.allocTracking; }
        private static void ActMainThreadOnly() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.mainThreadOnly = !p.mainThreadOnly; }
        private static void ActIgnoreThrottle() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.ignoreThrottle = !p.ignoreThrottle; }
        private static void ActInstrumentation() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.instrumentation = !p.instrumentation; }
        private static void ActAutoMute() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.autoMuteTrivial = !p.autoMuteTrivial; }
        private static void ActFps() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.budgetMs = 1000f / pendingFps; }
        private static void ActFoldRecursion() { ProfilerPrefsData p = activePrefs; if (p == null) return; p.foldRecursion = !p.foldRecursion; }

        // 整数文本缓存：Int32::ToString() 受 CurrentCulture 影响，故文化对象变了也重算。
        private static string CapacityText(int value)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            if (!capValid || value != capKey || !ReferenceEquals(culture, capCulture))
            {
                capValid = true;
                capKey = value;
                capCulture = culture;
                capText = value.ToString();
            }
            return capText;
        }

        // FPS 文本缓存：格式与提供程序与原版逐字相同（"0" + InvariantCulture）。
        private static string FpsText(float value)
        {
            if (!fpsValid || !(value == fpsKey))
            {
                fpsValid = true;
                fpsKey = value;
                fpsText = value.ToString("0", CultureInfo.InvariantCulture);
            }
            return fpsText;
        }

        // 整体重放：与原版逐段对应，差异只在①闭包②Action 复用③数值文本缓存。
        [HarmonyPrefix]
        private static bool Prefix(ProfilerSettingsDrawer __instance, float w, float y, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || __instance == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (inFlight) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 重入：不接管，交还原版
            inFlight = true;
            try
            {
                ProfilerPrefsData prefs = ProfilerPrefs.Current;
                activePrefs = prefs;
                float ly = y;

                sectionFn(ref ly, w, "CAPTURE");
                if (checkboxFn(__instance, ref ly, w, "Start on boot", prefs.startOnBoot, true)) changeFn(actStartOnBoot);
                if (checkboxFn(__instance, ref ly, w, "Keep running when closed", prefs.keepRunningWhenClosed, true)) changeFn(actKeepRunning);

                ref string capacityDraft = ref capacityDraftRef(__instance);
                if (fieldFn(ref ly, w, "Ring buffer", "frames", "Capacity", ref capacityDraft, CapacityText(FrameProfiler.HistoryCapacity)))
                {
                    if (int.TryParse(capacityDraft.Replace(" ", "").Replace(",", ""), out pendingFrames))
                    {
                        changeFn(actCapacity);
                        capacityDraft = CapacityText(FrameProfiler.HistoryCapacity); // 重置只在解析成功分支（与宿主同段，同型顺带对齐）
                    }
                }

                if (checkboxFn(__instance, ref ly, w, "Allocation tracking", prefs.allocTracking, FrameProfiler.AllocationTrackingSupported)) changeFn(actAllocTracking);
                if (checkboxFn(__instance, ref ly, w, "Main thread only", prefs.mainThreadOnly, true)) changeFn(actMainThreadOnly);
                if (checkboxFn(__instance, ref ly, w, "Ignore throttle", prefs.ignoreThrottle, true)) changeFn(actIgnoreThrottle);

                sectionFn(ref ly, w, "INSTRUMENTATION");
                bool supported = ProfilerInstrumentation.IsSupported;
                if (checkboxFn(__instance, ref ly, w, "Enabled", prefs.instrumentation, supported)) changeFn(actInstrumentation);
                drawTargetsFn(__instance, ref ly, w, supported);
                if (checkboxFn(__instance, ref ly, w, "Auto-mute trivial scopes", prefs.autoMuteTrivial, true)) changeFn(actAutoMute);

                sectionFn(ref ly, w, "TIMELINE");
                ProfilerSession session = sessionRef(__instance);
                ref string fpsDraft = ref fpsDraftRef(__instance);
                if (fieldFn(ref ly, w, "FPS target", "fps", "Fps", ref fpsDraft, FpsText(1000f / session.BudgetMs)))
                {
                    if (float.TryParse(fpsDraft.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out pendingFps) && pendingFps > 0f)
                    {
                        changeFn(actFps);
                        fpsDraft = FpsText(1000f / session.BudgetMs); // 重置只在解析成功分支（与宿主同段）
                    }
                }

                sectionFn(ref ly, w, "CALL TREE");
                if (checkboxFn(__instance, ref ly, w, "Fold recursion", prefs.foldRecursion, true))
                {
                    changeFn(actFoldRecursion);
                    foldChangedFn(__instance);
                }

                __result = ly + 14f;
                hits++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9082", e);
                fallbacks++;
                return true;   // fail-safe：交还原生执行
            }
            finally
            {
                activePrefs = null;
                inFlight = false;
            }
        }

        // 记号锚点：只认「给定 opcode 后紧跟 4 字节 token」的指令，按 token 精确比对。
        // 跨程序集成员的 token 与本地 MethodDef 不是同一编号空间，故只用于同程序集成员。
        private static int CountToken(MethodBase host, int token, byte opcode)
        {
            if (host == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte[] want = { (byte)(token & 0xFF), (byte)((token >> 8) & 0xFF), (byte)((token >> 16) & 0xFF), (byte)((token >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        public static void Clear()
        {
            hits = 0;
            bypassed = 0;
            passes = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9082 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
