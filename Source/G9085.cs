// ============================================================================
// G9085 · Verse.ProfilerUI.ProfilerSettingsDrawer::InstrumentationStats()
//          插桩统计行：按（启用位 + 三个计数 + 区域）记忆整行文本，
//          键不变时不再每帧做三次 Int32::ToString 与两次 String::Concat
//


//




















//   实读计数：get_IsEnabled=1 / get_MutedMethodCount=1 / get_MatchedMethodCount=1 /


//   四个计数成员声明在 Waylith.Profiling.Instrumentation.ProfilerInstrumentation（均为静态属性）。
//
// ── 成本本体 ────────────────────────────────────────────────────────────────
//   该行文本是纯函数：输入只有 IsEnabled 与三个 int 计数（外加区域设置），输出完全确定。


//
// ── 机制 ────────────────────────────────────────────────────────────────────
//   Prefix 记忆化整行文本：键 =（IsEnabled, MutedMethodCount, MatchedMethodCount,
//   InstrumentedMethodCount, CultureInfo.CurrentCulture.Name）。
//   命中：写 __result、return false 跳体；未命中：return true 放行原版，Postfix 按同一键记账。
//
// ── 严格等价性论证 ──────────────────────────────────────────────────────────
//   1 文本：命中时写入的串就是原版在同一键上产出过的同一内容；字符串不可变、按值比较，
//           任何消费方读到的内容逐字相同（复用同一实例不可观测）。
//   2 只读：原方法只读四个静态属性，不写任何状态；本模块同样只读。
//   3 主线程独占（IMGUI 绘制），无 Rand 调用点、无枚举序改动、无存档写入。
//   4 失效：任一计数或区域变化 ⇒ 键不等 ⇒ 回原版重算，绝不返回近似值。
//   5 异常：Prefix 内 try/catch，出错一律 return true 交还原生执行。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 区域以 CultureInfo.CurrentCulture.Name 为键：若同一文化对象被就地改写
//     （NumberFormatInfo 变化而 Name 不变），记忆不会失效。
//   · 计数每帧都变时记忆恒不命中，此时只剩比较开销（无收益，但行为不变）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 成员缺失 / Validate 未过 / 任何异常 ⇒ 一律 return true 走原生；
//   Validate 在锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Waylith.Profiling.Instrumentation;

namespace RimLean
{
    [LeanModule("G9085", "插桩统计行的整行文本记忆化", 1, HostGen.V17)]
    public static class G9085
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（842）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 839;

        public const string ContractId = "G9085.VC-RH-PROFILER_SETTINGS_DRAWER.instrumentation-stats-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::InstrumentationStats@0x06003E8B"
            + "（1.7 实测：静态方法 / 无参 / 返回 System.String / codeSize=132 / 50 条指令）。"
            + "消除的成本：该行文本是（IsEnabled + 三个计数 + 区域）的纯函数，原版每帧重算，产生 3 次 Int32::ToString(string)"
            + "与 2 次 String::Concat（含 1 个 5 元素数组）。"
            + "做法：Prefix 以同一组输入为键记忆整行文本，命中即写 __result 并跳体；未命中放行原版、Postfix 记账。"
            + "行为严格等价依据：命中返回的是原版在同一键上产出的同一内容串（不可变、按值比较）；原方法只读、无副作用；"
            + "任一输入变化即失效重算；主线程、无 Rand、无存档写入。"
            + "安全阀：Gate 关闭、成员缺失、Validate 未过或任何异常 => return true 交还原生执行。"
            + "触发条件：性能分析器设置抽屉展开时每帧重绘（HOT_FRAME）。";

        // ── 实测锚点（改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 132;
        private const int TargetInsns = 50;
        private const int TargetIsEnabledCalls = 1;
        private const int TargetMutedCalls = 1;
        private const int TargetMatchedCalls = 1;
        private const int TargetInstrumentedCalls = 2;
        private const int TargetIntToStringCalls = 3;
        private const int TargetConcatCalls = 2;
        private const int TargetNewarr = 1;
        private const int TargetLdstr = 8;
        private const int TargetRet = 2;

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo isEnabledGetter;
        private static MethodInfo mutedGetter;
        private static MethodInfo matchedGetter;
        private static MethodInfo instrumentedGetter;
        private static Func<bool> enabledFn;
        private static Func<int> mutedFn;
        private static Func<int> matchedFn;
        private static Func<int> instrumentedFn;
        private static bool resolved;
        private static bool ready;

        // ── 记忆：键 = 决定文本的全部输入；值 = 原版产出的串本体 ──
        private static bool memoValid;
        private static bool memoEnabled;
        private static int memoMuted;
        private static int memoMatched;
        private static int memoInstrumented;
        private static string memoCulture;
        private static string memoText;

        // ── Prefix 与 Postfix 之间的当轮暂存（单线程主线程独占）──
        private static bool pendingValid;
        private static bool pendingEnabled;
        private static int pendingMuted;
        private static int pendingMatched;
        private static int pendingInstrumented;
        private static string pendingCulture;

        // ── 真实运行时读数（Report）──
        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long hits;
        private static long misses;
        private static long bypassed;
        private static long passes;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                targetMethod = AccessTools.Method(drawerType, "InstrumentationStats", Type.EmptyTypes);
                isEnabledGetter = AccessTools.PropertyGetter(typeof(ProfilerInstrumentation), "IsEnabled");
                mutedGetter = AccessTools.PropertyGetter(typeof(ProfilerInstrumentation), "MutedMethodCount");
                matchedGetter = AccessTools.PropertyGetter(typeof(ProfilerInstrumentation), "MatchedMethodCount");
                instrumentedGetter = AccessTools.PropertyGetter(typeof(ProfilerInstrumentation), "InstrumentedMethodCount");
                if (isEnabledGetter != null)
                    enabledFn = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), isEnabledGetter);
                if (mutedGetter != null)
                    mutedFn = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), mutedGetter);
                if (matchedGetter != null)
                    matchedFn = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), matchedGetter);
                if (instrumentedGetter != null)
                    instrumentedFn = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), instrumentedGetter);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                enabledFn = null;
                mutedFn = null;
                matchedFn = null;
                instrumentedFn = null;
                if (State != null) State.Reason = "G9085 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9085), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9085), "Postfix", null, null);
            if (pre == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: post != null ? new HarmonyMethod(post) : null);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9085 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9085 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9085 目标方法缺失：ProfilerSettingsDrawer::InstrumentationStats()";
            if (t.DeclaringType != drawerType)
                return "G9085 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 实测 mdStatic=True：静态靶，Prefix 不得绑 __instance / __0。
            if (!t.IsStatic)
                return "G9085 目标极性错误：实测 InstrumentationStats 为静态方法（mdStatic=True），Prefix 不得带 __instance";
            if (t.ReturnType != typeof(string))
                return "G9085 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.String";
            if (t.GetParameters().Length != 0)
                return "G9085 目标形参数异常：" + t.GetParameters().Length + "，实测 0（无参）";

            if (isEnabledGetter == null) return "G9085 反射成员缺失：ProfilerInstrumentation::IsEnabled";
            if (!isEnabledGetter.IsStatic) return "G9085 IsEnabled 极性错误：实测为静态属性";
            if (isEnabledGetter.ReturnType != typeof(bool)) return "G9085 IsEnabled 返回类型异常：" + isEnabledGetter.ReturnType;
            if (mutedGetter == null) return "G9085 反射成员缺失：ProfilerInstrumentation::MutedMethodCount";
            if (!mutedGetter.IsStatic) return "G9085 MutedMethodCount 极性错误：实测为静态属性";
            if (mutedGetter.ReturnType != typeof(int)) return "G9085 MutedMethodCount 返回类型异常：" + mutedGetter.ReturnType;
            if (matchedGetter == null) return "G9085 反射成员缺失：ProfilerInstrumentation::MatchedMethodCount";
            if (!matchedGetter.IsStatic) return "G9085 MatchedMethodCount 极性错误：实测为静态属性";
            if (matchedGetter.ReturnType != typeof(int)) return "G9085 MatchedMethodCount 返回类型异常：" + matchedGetter.ReturnType;
            if (instrumentedGetter == null) return "G9085 反射成员缺失：ProfilerInstrumentation::InstrumentedMethodCount";
            if (!instrumentedGetter.IsStatic) return "G9085 InstrumentedMethodCount 极性错误：实测为静态属性";
            if (instrumentedGetter.ReturnType != typeof(int)) return "G9085 InstrumentedMethodCount 返回类型异常：" + instrumentedGetter.ReturnType;
            if (enabledFn == null || mutedFn == null || matchedFn == null || instrumentedFn == null)
                return "G9085 运行期取值委托未建成（Delegate.CreateDelegate 失败）";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9085 锚点：InstrumentationStats codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9085 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cEnabled = S062IlScan.CountCall(t, "get_IsEnabled", "ProfilerInstrumentation");
            if (cEnabled != TargetIsEnabledCalls)
                return "G9085 锚点：get_IsEnabled=" + cEnabled + "，1.7 实测 " + TargetIsEnabledCalls;
            int cMuted = S062IlScan.CountCall(t, "get_MutedMethodCount", "ProfilerInstrumentation");
            if (cMuted != TargetMutedCalls)
                return "G9085 锚点：get_MutedMethodCount=" + cMuted + "，1.7 实测 " + TargetMutedCalls;
            int cMatched = S062IlScan.CountCall(t, "get_MatchedMethodCount", "ProfilerInstrumentation");
            if (cMatched != TargetMatchedCalls)
                return "G9085 锚点：get_MatchedMethodCount=" + cMatched + "，1.7 实测 " + TargetMatchedCalls;
            int cInstr = S062IlScan.CountCall(t, "get_InstrumentedMethodCount", "ProfilerInstrumentation");
            if (cInstr != TargetInstrumentedCalls)
                return "G9085 锚点：get_InstrumentedMethodCount=" + cInstr + "，1.7 实测 " + TargetInstrumentedCalls;
            int cToStr = S062IlScan.CountCall(t, "ToString", "Int32");
            if (cToStr != TargetIntToStringCalls)
                return "G9085 锚点：Int32::ToString=" + cToStr + "，1.7 实测 " + TargetIntToStringCalls;
            int cConcat = S062IlScan.CountCall(t, "Concat", "String");
            if (cConcat != TargetConcatCalls)
                return "G9085 锚点：String::Concat=" + cConcat + "，1.7 实测 " + TargetConcatCalls;
            int oNewarr = S062IlScan.CountOp(t, "newarr");
            if (oNewarr != TargetNewarr)
                return "G9085 锚点：newarr=" + oNewarr + "，1.7 实测 " + TargetNewarr;
            int oLdstr = S062IlScan.CountOp(t, "ldstr");
            if (oLdstr != TargetLdstr)
                return "G9085 锚点：ldstr=" + oLdstr + "，1.7 实测 " + TargetLdstr;
            int oRet = S062IlScan.CountOp(t, "ret");
            if (oRet != TargetRet)
                return "G9085 锚点：ret=" + oRet + "，1.7 实测 " + TargetRet;

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (AccessTools.Method(drawerType, "InstrumentationStatsX", Type.EmptyTypes) != null)
                return "G9085 负对照失守：编造方法 InstrumentationStatsX 竟然存在（判据空转）";
            if (S062IlScan.CountCall(t, "get_IsEnabled", "ProfilerInstrumentation") == 0)
                return "G9085 负对照失守：get_IsEnabled 计数为 0（判据空转）";

            // ── Prefix / Postfix 签名 ──
            MethodInfo pre = AccessTools.Method(typeof(G9085), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9085 Prefix 方法签名异常";
            if (ParamType(pre, "__instance") != null)
                return "G9085 Prefix 极性错误：静态靶不得注入 __instance";
            if (ParamType(pre, "__result") != typeof(string).MakeByRefType())
                return "G9085 Prefix 必须注入 ref string __result";
            if (ParamType(pre, "__state") != typeof(int).MakeByRefType())
                return "G9085 Prefix 必须注入 out int __state";
            MethodInfo post = AccessTools.Method(typeof(G9085), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9085 Postfix 方法签名异常";
            if (ParamType(post, "__result") != typeof(string).MakeByRefType())
                return "G9085 Postfix 必须注入 ref string __result";
            if (ParamType(post, "__state") != typeof(int))
                return "G9085 Postfix 必须注入 int __state";

            ready = true;
            return null;
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        // =================================================================
        // Prefix：键命中则接管，否则放行。
        
        //   catch 里绝不 return false。
        // =================================================================
        [HarmonyPrefix]
        private static bool Prefix(ref string __result, out int __state)
        {
            __state = 0;
            pendingValid = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || enabledFn == null || mutedFn == null || matchedFn == null || instrumentedFn == null)
            { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                bool enabled = enabledFn();
                int muted = mutedFn();
                int matched = matchedFn();
                int instrumented = instrumentedFn();
                string culture = CultureInfo.CurrentCulture.Name;
                if (memoValid && memoText != null
                    && enabled == memoEnabled
                    && muted == memoMuted
                    && matched == memoMatched
                    && instrumented == memoInstrumented
                    && string.Equals(culture, memoCulture, StringComparison.Ordinal))
                {
                    __result = memoText;
                    __state = 1;
                    hits++;
                    if (State != null) State.Hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                pendingEnabled = enabled;
                pendingMuted = muted;
                pendingMatched = matched;
                pendingInstrumented = instrumented;
                pendingCulture = culture;
                pendingValid = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9085", e);
                fallbacks++;
                pendingValid = false;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        // =================================================================
        // Postfix：只在原体真的跑过时记账（__state == 0）。
        // =================================================================
        [HarmonyPostfix]
        private static void Postfix(ref string __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (!pendingValid) return;
            pendingValid = false;
            if (__result == null) { memoValid = false; return; }
            memoEnabled = pendingEnabled;
            memoMuted = pendingMuted;
            memoMatched = pendingMatched;
            memoInstrumented = pendingInstrumented;
            memoCulture = pendingCulture;
            memoText = __result;
            memoValid = true;
            misses++;
            if (State != null) State.Misses++;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            bypassed = 0;
            passes = 0;
            fallbacks = 0;
            memoValid = false;
            memoText = null;
            pendingValid = false;
        }

        public static string Report()
        {
            return "G9085 命中=" + hits + "｜未命中=" + misses + "｜放行=" + passes
                 + "｜未启用=" + bypassed + "｜故障回落=" + fallbacks
                 + "｜记忆有效=" + memoValid + "｜靶数=" + Targets().Length;
        }
    }
}
