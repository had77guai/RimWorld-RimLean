// ============================================================================
// G9251 · RimWorld.ActivityWorker::GetInspectString(Verse.ThingWithComps, System.Text.StringBuilder)

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-COMP_ACTIVITY_INSPECT_STRING

// ============================================================================


//   形参名逐字 thing / sb。方法体调用序（令牌实解）：GetComp(MethodSpec)、DefaultInterpolatedStringHandler..ctor、
//   Translator::Translate、AppendLiteral、CompActivity::get_ActivityLevel、GenText::ToStringPercent、
//   AppendFormatted、ActivityWorker::GetChangeRatePerDay、GenText::ToStringPercentSigned，最终把整串 Append 到 sb。
//   每次检视刷新都重跑两次 Translate + 两次百分比格式化 + 插值 handler 的临时分配，输出串却只由
//   (comp 实例, ActivityLevel 原值, GetChangeRatePerDay 原值, activeLanguage, Prefs.DevMode) 决定。
//

//   · GetInspectString 为实例方法（非静态）：本模块 Prefix/Postfix 首参必须带 __instance；
//   · GetChangeRatePerDay 归属 ActivityWorker 本身：实例、public、float 返回、单参 Verse.ThingWithComps；
//   · CompActivity::ActivityLevel 为实例 float 属性（get_ActivityLevel）；


//
// 【做法】Prefix 先以原值（不格式化）算键并查 ConditionalWeakTable<CompActivity, FragState>：
//   命中则 sb.Append(cached) 后 return false 跳过原体（零 Translate、零插值、零临时串）；
//   未命中则 return true 放行原版，Postfix 以 __state 记录的 sb 起始长度切出原版追加段存入缓存。
//   每 600 次命中抽 1 次影子校验：该次改走原版（return true），Postfix 比对原版追加段与缓存串，
//   不一致（Ordinal）即自禁用（selfDisabled，后续恒回落原生）。任一异常一律 return true / 静默回落。
//
// 【严格等价性（6 维）】
//   返回值：sb 末尾追加字符序列与原版整串逐字相等（缓存段即原版在未命中帧真实写出的段）；
//   像素渲染：检视行文本、换行不变；RNG：全方法零 Rand；线程：检视面板严格主线程，与原版同线程；

//   序列化：纯内存派生串，不入 ExposeData；键值用 float.Equals 原值比对（比原版格式化取整更严，
//   只会多重建、不会错命中）。残余成本：每调用仍须 get_ActivityLevel 与 GetChangeRatePerDay 各一次（零格式化零分配）。
//
// 【安装形态】本类自带 Install(Harmony) 手工挂载，在类上不写 [HarmonyPatch] 目标特性、
//   方法上不写 [HarmonyPrefix]/[HarmonyPostfix]，避免属性驱动路径在无目标时抛
//   HarmonyException「Patching exception in method null」。安装序与 Core 一致：有 Install(Harmony) 先调用它。
// ============================================================================

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9251", "活动检视字符串片段缓存", 2, HostGen.V17)]
    public static class G9251
    {
        public static ModuleState State;
        private const int Slot = 674;

        public const string ContractId = "G9251.ActivityWorker.GetInspectStringFragCache.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.ActivityWorker::GetInspectString(Verse.ThingWithComps,System.Text.StringBuilder)@0x060098B3；" +
            "按 (CompActivity 实例, ActivityLevel 原值, GetChangeRatePerDay 原值, LanguageDatabase.activeLanguage, Prefs.DevMode) 为键，" +
            "经 ConditionalWeakTable 缓存原版写出的最终字符串片段；命中时 Prefix 直接 sb.Append(cached) 并跳过原体，消除每帧两次 Translate、" +
            "两次百分比格式化与插值临时分配，追加字符序列与原版逐字相等；未命中放行原版并由 Postfix 切段存入；每 600 次命中影子校验一次，" +
            "不一致自禁用；任意异常一律回落原生执行。触发面 ON_DEMAND：仅检视面板悬停该 Thing 时调用。Validate 以运行时反射成员与 IL 令牌在场性自校准，" +
            "GetChangeRatePerDay/get_ActivityLevel 令牌缺失即拒绝安装。";

        private sealed class FragState
        {
            public string cached;
            public float level;
            public float rate;
            public LoadedLanguage lang;
            public bool devMode;
        }

        private sealed class Capture
        {
            public bool isShadow;
            public CompActivity comp;
            public string expected;
            public float level;
            public float rate;
            public LoadedLanguage lang;
            public bool devMode;
            public int startLength;
        }

        private static readonly ConditionalWeakTable<CompActivity, FragState> Cache =
            new ConditionalWeakTable<CompActivity, FragState>();

        private static MethodInfo targetMethod;
        private static MethodInfo rateMethod;
        private static MethodInfo levelGetter;
        private static FieldInfo activeLangField;
        private static MethodInfo devGetter;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static string resolveError;
        private static bool resolved;

        // 运行时读数：全部由真实执行路径累加，不做自报。
        private static long installs;
        private static long hitsServed;
        private static long stores;
        private static long shadowChecks;
        private static long shadowFailures;
        private static long guardedFallbacks;
        private static bool selfDisabled;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // 不按方法名假定单一重载：逐个核对形参类型、返回值与静态极性后绑定（实际形态见文件头）。
                MethodInfo[] workerMethods = typeof(ActivityWorker).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < workerMethods.Length; i++)
                {
                    MethodInfo m = workerMethods[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (targetMethod == null && m.Name == "GetInspectString" && !m.IsStatic
                        && m.ReturnType == typeof(void) && ps.Length == 2
                        && ps[0].ParameterType == typeof(ThingWithComps)
                        && ps[1].ParameterType == typeof(StringBuilder))
                    {
                        targetMethod = m;
                        continue;
                    }
                    if (rateMethod == null && m.Name == "GetChangeRatePerDay" && !m.IsStatic
                        && m.ReturnType == typeof(float) && ps.Length == 1
                        && ps[0].ParameterType == typeof(ThingWithComps))
                    {
                        rateMethod = m;
                    }
                }
                PropertyInfo levelProp = typeof(CompActivity).GetProperty("ActivityLevel",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                levelGetter = levelProp != null ? levelProp.GetGetMethod(true) : null;
                activeLangField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo devProp = typeof(Prefs).GetProperty("DevMode",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                devGetter = devProp != null ? devProp.GetGetMethod(true) : null;
                prefixMethod = typeof(G9251).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9251).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：本类不带属性驱动的目标声明，必须显式手工挂载本模块的 Prefix/Postfix。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null || postfixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: new HarmonyMethod(postfixMethod));
            installs++;
        }

        private static bool ContainsToken(byte[] il, int token)
        {
            if (il == null || il.Length < 4) return false;
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) return true;
            }
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9251 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9251 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9251 目标方法缺失 GetInspectString(ThingWithComps,StringBuilder) 实例形态";
            if (targetMethod.IsStatic) return "G9251 目标方法必须是实例方法（实际为实例 void(thing,sb)，静态绑定会整体错位）";
            if (targetMethod.ReturnType != typeof(void)) return "G9251 目标方法必须返回 void";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 2) return "G9251 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(ThingWithComps) || hp[1].ParameterType != typeof(StringBuilder))
                return "G9251 目标形参类型漂移：应当是 (ThingWithComps, StringBuilder)";
            if (hp[0].Name != "thing" || hp[1].Name != "sb")
                return "G9251 目标形参名漂移：期望 (thing, sb)，实际 (" + hp[0].Name + ", " + hp[1].Name + ")";
            if (rateMethod == null) return "G9251 依赖方法缺失 ActivityWorker.GetChangeRatePerDay(ThingWithComps) 实例 float";
            if (rateMethod.IsStatic) return "G9251 GetChangeRatePerDay 必须是实例方法（实际静态极性不符）";
            if (levelGetter == null) return "G9251 依赖属性缺失 CompActivity.ActivityLevel";
            if (levelGetter.IsStatic || levelGetter.ReturnType != typeof(float))
                return "G9251 ActivityLevel getter 形态漂移：应当是实例 float";
            if (activeLangField == null) return "G9251 依赖字段缺失 LanguageDatabase.activeLanguage";
            if (!activeLangField.IsStatic) return "G9251 activeLanguage 必须是静态字段（实际 IsStatic=True）";
            if (devGetter == null) return "G9251 依赖属性缺失 Prefs.DevMode";
            if (!devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9251 DevMode getter 形态漂移：应当是静态 bool";
            if (prefixMethod == null) return "G9251 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9251 Prefix 必须返回 bool（false 跳过原体）";
            if (postfixMethod == null) return "G9251 Postfix 方法签名异常";
            if (postfixMethod.ReturnType != typeof(void)) return "G9251 Postfix 必须返回 void";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9251 目标 IL 读取失败：" + err;
            if (codeSize <= 0) return "G9251 目标 IL 长度异常：" + codeSize;
            // 自校准：期望值直接由方法体本身推导（两关键调用的元数据令牌必须实际出现在目标 IL 中），不硬编码历史计数。
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9251 目标方法体缺失，无法自校准";
            if (!ContainsToken(il, rateMethod.MetadataToken))
                return "G9251 自校准失败：目标 IL 未调用 GetChangeRatePerDay，结构已漂移";
            if (!ContainsToken(il, levelGetter.MetadataToken))
                return "G9251 自校准失败：目标 IL 未读取 ActivityLevel，结构已漂移";
            return null;
        }

        // 实例方法补丁：首参 __instance；形参名按宿主实际签名逐字 thing / sb；__state 用 ref 向 Postfix 传递捕获现场。
        private static bool Prefix(ActivityWorker __instance, ThingWithComps thing, StringBuilder sb, ref Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active || selfDisabled) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || thing == null || sb == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                CompActivity comp = thing.GetComp<CompActivity>();
                if (comp == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float level = comp.ActivityLevel;
                float rate = __instance.GetChangeRatePerDay(thing);
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;
                FragState frag;
                if (Cache.TryGetValue(comp, out frag) && frag != null && frag.cached != null
                    && frag.level.Equals(level) && frag.rate.Equals(rate)
                    && ReferenceEquals(frag.lang, lang) && frag.devMode == devMode)
                {
                    hitsServed++;
                    if (hitsServed % 600 == 0)
                    {
                        // 影子抽检：本帧改走原版，Postfix 对拍原版追加段与缓存串。
                        Capture cap = new Capture();
                        cap.isShadow = true;
                        cap.comp = comp;
                        cap.expected = frag.cached;
                        cap.startLength = sb.Length;
                        __state = cap;
                        if (meter) ModuleProbe.Miss(Slot); return true;
                    }
                    sb.Append(frag.cached);
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }
                Capture miss = new Capture();
                miss.isShadow = false;
                miss.comp = comp;
                miss.level = level;
                miss.rate = rate;
                miss.lang = lang;
                miss.devMode = devMode;
                miss.startLength = sb.Length;
                __state = miss;
                if (meter) ModuleProbe.Miss(Slot); return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9251", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(ActivityWorker __instance, ThingWithComps thing, StringBuilder sb, Capture __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active || selfDisabled) return;
            if (__state == null || sb == null || __state.comp == null) return;
            try
            {
                int start = __state.startLength;
                if (start < 0 || sb.Length < start) return;
                string segment = sb.ToString(start, sb.Length - start);
                if (__state.isShadow)
                {
                    shadowChecks++;
                    if (!string.Equals(segment, __state.expected, StringComparison.Ordinal))
                    {
                        shadowFailures++;
                        selfDisabled = true;
                    }
                    return;
                }
                FragState frag = Cache.GetOrCreateValue(__state.comp);
                frag.cached = segment;
                frag.level = __state.level;
                frag.rate = __state.rate;
                frag.lang = __state.lang;
                frag.devMode = __state.devMode;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9251", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9251 installs=" + installs + " hits=" + hitsServed + " stores=" + stores
                + " shadowChecks=" + shadowChecks + " shadowFails=" + shadowFailures
                + " fallbacks=" + guardedFallbacks + " disabled=" + selfDisabled
                + " active=" + (State != null && State.Active);
        }
    }
}
