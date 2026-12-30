// ============================================================================
// G9268 · RimWorld.CompTempControl::CompInspectStringExtra()

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-COMP_ACTIVITY_INSPECT_STRING

// ============================================================================




//     get_Props×1、inspectString 字段×1、get_TargetTemperature×1、ToStringTemperature×1、
//     Translate×5（目标温度回退名 + 电源关/高/低三态 + 电源模式标签）、get_PowerTrader×2、
//     get_Off×1、operatingAtHighPower 字段×1、CapitalizeFirst×1、StringBuilder 新建×1、
//     Concat×1、Append×2、AppendLine×1、插值 AppendFormatted×1 / AppendLiteral×1。







//   模式串三态由 PowerTrader.Off 与 operatingAtHighPower 决定。
//   每次检视刷新都重跑 StringBuilder 新建 + Concat + 至多五次 Translate + 温度格式化
//   + 插值处理器分配，输出串却只由下列键值决定。
//
// 【签名要点】
//   · CompInspectStringExtra 为实例虚重写（非静态）：Prefix/Postfix 首参必须带 __instance；

//   · CompTempControl.operatingAtHighPower 为 public bool 实例字段；
//   · CompTempControl.TargetTemperature 为 public virtual float 属性（键取虚 getter 原值）；
//   · CompTempControl.PowerTrader 为 public 只读属性（getter 内惰性取 CompPowerTrader）；
//   · CompPowerTrader.Off 为 public bool 属性；



//
// 【做法】ConditionalWeakTable<CompTempControl, Entry> 按键缓存原版算出的整串：
//   键 = (inspectString 引用, TargetTemperature 原值位模式, TemperatureMode,
//         activeLanguage 引用, 默认语言引用, DevMode, PowerTrader 存在, Off, operatingAtHighPower)。
//   命中则 Prefix 直接把缓存串写入 __result 并跳过原体（零新建、零译查、零格式化）；
//   未命中放行原版，Postfix 把原版真实返回值连同键快照存入（不自拼字符串，逐字等价由
//   构造保证，含 AppendLine 换行与 CapitalizeFirst 终态）。每 600 次命中抽 1 次影子校验：
//   该次改走原版，Postfix 以 Ordinal 比对，不一致即自禁用，后续恒回落原生。


//   取整（更严，只多重建不会错命中）；未命中走原版捕获而非手工重拼（G9251/G9254 已验证形态）。
//
// 【严格等价性（6 维）】
//   返回值：命中串即原版在未命中帧真实算出的串，键面覆盖原版全部输入源，逐字相等；
//   像素渲染：检视两行文本、换行不变；RNG：全方法零 Rand；线程：检视面板主线程同原版；

//   序列化：纯内存派生串，不入存档。残余成本：每调用仍须读 Props/温度虚 getter/
//   PowerTrader/Off/语言引用各一次（零格式化、零分配，除未命中帧外）。
//   注：PowerTrader getter 本身有惰性取组件副作用，与原版同路径同次序，不改变可观察行为。
//
// 【安装形态】本类自带 Install(Harmony) 手工挂载 Prefix/Postfix，不使用目标特性属性驱动，
//   避免无目标时 Harmony 抛 Patching exception in method null；安装序与 Core 一致：
//   有 Install(Harmony) 先调用它。
// ============================================================================

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9268", "温度控制检视字符串缓存", 2, HostGen.V17)]
    public static class G9268
    {
        public static ModuleState State;
        // 模块探针：Slot 为 manifest 行号(799)，四个计数槽的埋点见 Prefix（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 796;

        public const string ContractId = "G9268.CompTempControl.CompInspectStringExtraCache.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompTempControl::CompInspectStringExtra@0x0600A51C；" +
            "按（inspectString 引用、目标温度原值、温度显示模式、当前语言、默认语言、开发模式、电源组件存在、是否关机、是否高耗电）为键，" +
            "经 ConditionalWeakTable 缓存原版算出的检视串；命中时 Prefix 直接返回缓存串并跳过原体，消除 StringBuilder 新建、" +
            "Concat、多次 Translate、温度格式化与插值处理器分配，文本与原版逐字相等；未命中放行原版并由 Postfix 把真实返回值存入；" +
            "每 600 次命中影子校验一次，不一致自禁用；任意异常一律回落原生执行。触发面 ON_DEMAND：仅检视面板悬停该建筑时调用。" +
            "Validate 以运行时反射的成员属性与目标 IL 令牌在场性自校准，关键成员缺失即拒绝安装。";

        private sealed class Entry
        {
            public string cached;
            public string inspectRef;
            public int tempBits;
            public int tempMode;
            public LoadedLanguage lang;
            public LoadedLanguage langDefault;
            public bool devMode;
            public bool hasTrader;
            public bool off;
            public bool high;
        }

        private sealed class Capture
        {
            public bool isShadow;
            public string expected;
            public string inspectRef;
            public int tempBits;
            public int tempMode;
            public LoadedLanguage lang;
            public LoadedLanguage langDefault;
            public bool devMode;
            public bool hasTrader;
            public bool off;
            public bool high;
        }

        private static readonly ConditionalWeakTable<CompTempControl, Entry> Cache =
            new ConditionalWeakTable<CompTempControl, Entry>();

        private static MethodInfo targetMethod;
        private static MethodInfo propsGetter;
        private static FieldInfo inspectField;
        private static MethodInfo tempGetter;
        private static MethodInfo powerTraderGetter;
        private static MethodInfo offGetter;
        private static FieldInfo highField;
        private static MethodInfo translateMethod;
        private static MethodInfo toStringTempMethod;
        private static MethodInfo capitalizeMethod;
        private static FieldInfo activeLangField;
        private static FieldInfo defaultLangField;
        private static MethodInfo devGetter;
        private static MethodInfo tempModeGetter;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static string resolveError;
        private static bool resolved;

        // 运行时读数：全部由真实执行路径累加。
        private static long installs;
        private static long hitsServed;
        private static long misses;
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
                // 不按方法名假定单一重载：逐个核对形参类型、返回值与静态属性后绑定（运行时签名见文件头）。
                MethodInfo[] tempMethods = typeof(CompTempControl).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < tempMethods.Length; i++)
                {
                    MethodInfo m = tempMethods[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (targetMethod == null && m.Name == "CompInspectStringExtra" && !m.IsStatic
                        && m.ReturnType == typeof(string) && ps.Length == 0)
                    {
                        targetMethod = m;
                    }
                }
                PropertyInfo propsProp = typeof(CompTempControl).GetProperty("Props",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                propsGetter = propsProp != null ? propsProp.GetGetMethod(true) : null;
                inspectField = typeof(CompProperties_TempControl).GetField("inspectString",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo tempProp = typeof(CompTempControl).GetProperty("TargetTemperature",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                tempGetter = tempProp != null ? tempProp.GetGetMethod(true) : null;
                PropertyInfo traderProp = typeof(CompTempControl).GetProperty("PowerTrader",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                powerTraderGetter = traderProp != null ? traderProp.GetGetMethod(true) : null;
                PropertyInfo offProp = typeof(CompPowerTrader).GetProperty("Off",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                offGetter = offProp != null ? offProp.GetGetMethod(true) : null;
                highField = typeof(CompTempControl).GetField("operatingAtHighPower",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                MethodInfo[] translators = typeof(Translator).GetMethods(
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < translators.Length; i++)
                {
                    MethodInfo m = translators[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (translateMethod == null && m.Name == "Translate" && m.IsStatic
                        && m.ReturnType == typeof(TaggedString) && ps.Length == 1
                        && ps[0].ParameterType == typeof(string))
                    {
                        translateMethod = m;
                    }
                }
                MethodInfo[] genMethods = typeof(GenText).GetMethods(
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < genMethods.Length; i++)
                {
                    MethodInfo m = genMethods[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (toStringTempMethod == null && m.Name == "ToStringTemperature" && m.IsStatic
                        && m.ReturnType == typeof(string) && ps.Length == 2
                        && ps[0].ParameterType == typeof(float) && ps[1].ParameterType == typeof(string))
                    {
                        toStringTempMethod = m;
                        continue;
                    }
                    if (capitalizeMethod == null && m.Name == "CapitalizeFirst" && m.IsStatic
                        && m.ReturnType == typeof(string) && ps.Length == 1
                        && ps[0].ParameterType == typeof(string))
                    {
                        capitalizeMethod = m;
                    }
                }
                activeLangField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                defaultLangField = typeof(LanguageDatabase).GetField("defaultLanguage",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo devProp = typeof(Prefs).GetProperty("DevMode",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                devGetter = devProp != null ? devProp.GetGetMethod(true) : null;
                PropertyInfo modeProp = typeof(Prefs).GetProperty("TemperatureMode",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                tempModeGetter = modeProp != null ? modeProp.GetGetMethod(true) : null;
                prefixMethod = typeof(G9268).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9268).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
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

        
        private static int CountToken(byte[] il, MemberInfo member)
        {
            if (il == null || member == null) return -1;
            int token = member.MetadataToken;
            byte t0 = (byte)(token & 0xFF);
            byte t1 = (byte)((token >> 8) & 0xFF);
            byte t2 = (byte)((token >> 16) & 0xFF);
            byte t3 = (byte)((token >> 24) & 0xFF);
            bool isField = member is FieldInfo;
            int n = 0;
            for (int i = 0; i + 5 <= il.Length; i++)
            {
                byte op = il[i];
                if (isField)
                {
                    if (op != 0x7B && op != 0x7D && op != 0x7E && op != 0x80) continue;
                }
                else
                {
                    if (op != 0x28 && op != 0x6F && op != 0x73) continue;
                }
                if (il[i + 1] == t0 && il[i + 2] == t1 && il[i + 3] == t2 && il[i + 4] == t3) n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9268 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9268 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9268 目标方法缺失 CompInspectStringExtra() 实例形态";
            if (targetMethod.IsStatic) return "G9268 目标方法必须是实例方法（当前为实例虚重写 string()，静态绑定会整体错位）";
            if (targetMethod.ReturnType != typeof(string)) return "G9268 目标方法必须返回 string";
            if (targetMethod.GetParameters().Length != 0) return "G9268 目标方法应为无参";
            if (targetMethod.DeclaringType != typeof(CompTempControl))
                return "G9268 目标声明类型漂移：应当是 CompTempControl 本身，实际 " + targetMethod.DeclaringType;
            if (propsGetter == null) return "G9268 依赖属性缺失 CompTempControl.Props";
            if (propsGetter.IsStatic || propsGetter.ReturnType != typeof(CompProperties_TempControl))
                return "G9268 Props getter 形态漂移：应当是实例 CompProperties_TempControl";
            if (inspectField == null) return "G9268 依赖字段缺失 CompProperties_TempControl.inspectString";
            if (inspectField.IsStatic || inspectField.FieldType != typeof(string))
                return "G9268 inspectString 字段形态漂移：应当是实例 string";
            if (tempGetter == null) return "G9268 依赖属性缺失 CompTempControl.TargetTemperature";
            if (tempGetter.IsStatic || tempGetter.ReturnType != typeof(float))
                return "G9268 TargetTemperature getter 形态漂移：应当是实例 float";
            if (powerTraderGetter == null) return "G9268 依赖属性缺失 CompTempControl.PowerTrader";
            if (powerTraderGetter.IsStatic || powerTraderGetter.ReturnType != typeof(CompPowerTrader))
                return "G9268 PowerTrader getter 形态漂移：应当是实例 CompPowerTrader";
            if (offGetter == null) return "G9268 依赖属性缺失 CompPowerTrader.Off";
            if (offGetter.IsStatic || offGetter.ReturnType != typeof(bool))
                return "G9268 Off getter 形态漂移：应当是实例 bool";
            if (highField == null) return "G9268 依赖字段缺失 CompTempControl.operatingAtHighPower";
            if (highField.IsStatic || highField.FieldType != typeof(bool))
                return "G9268 operatingAtHighPower 形态漂移：应当是实例 bool";
            if (translateMethod == null) return "G9268 依赖方法缺失 Translator.Translate(string)";
            if (!translateMethod.IsStatic || translateMethod.ReturnType != typeof(TaggedString))
                return "G9268 Translate 形态漂移：应当是静态返回 TaggedString";
            if (toStringTempMethod == null) return "G9268 依赖方法缺失 GenText.ToStringTemperature(float,string)";
            if (!toStringTempMethod.IsStatic || toStringTempMethod.ReturnType != typeof(string))
                return "G9268 ToStringTemperature 形态漂移：应当是静态返回 string";
            if (capitalizeMethod == null) return "G9268 依赖方法缺失 GenText.CapitalizeFirst(string)";
            if (!capitalizeMethod.IsStatic || capitalizeMethod.ReturnType != typeof(string))
                return "G9268 CapitalizeFirst 形态漂移：应当是静态返回 string";
            if (activeLangField == null) return "G9268 依赖字段缺失 LanguageDatabase.activeLanguage";
            if (!activeLangField.IsStatic || activeLangField.FieldType != typeof(LoadedLanguage))
                return "G9268 activeLanguage 形态漂移：应当是静态 LoadedLanguage";
            if (defaultLangField == null) return "G9268 依赖字段缺失 LanguageDatabase.defaultLanguage";
            if (!defaultLangField.IsStatic || defaultLangField.FieldType != typeof(LoadedLanguage))
                return "G9268 defaultLanguage 形态漂移：应当是静态 LoadedLanguage";
            if (devGetter == null) return "G9268 依赖属性缺失 Prefs.DevMode";
            if (!devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9268 DevMode getter 形态漂移：应当是静态 bool";
            if (tempModeGetter == null) return "G9268 依赖属性缺失 Prefs.TemperatureMode";
            if (!tempModeGetter.IsStatic || !tempModeGetter.ReturnType.IsEnum)
                return "G9268 TemperatureMode getter 形态漂移：应当是静态枚举";
            if (prefixMethod == null) return "G9268 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9268 Prefix 必须返回 bool（false 跳过原体）";
            if (postfixMethod == null) return "G9268 Postfix 方法签名异常";
            if (postfixMethod.ReturnType != typeof(void)) return "G9268 Postfix 必须返回 void";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9268 目标 IL 读取失败：" + err;
            if (codeSize <= 0) return "G9268 目标 IL 长度异常：" + codeSize;
            // 自校准：期望值直接由运行时反射令牌推导（关键成员令牌必须实际出现在目标 IL 中），不硬编码历史计数。
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9268 目标方法体缺失，无法自校准";
            if (CountToken(il, propsGetter) < 1) return "G9268 自校准失败：目标 IL 未读 Props，结构已漂移";
            if (CountToken(il, inspectField) < 1) return "G9268 自校准失败：目标 IL 未读 inspectString，结构已漂移";
            if (CountToken(il, tempGetter) < 1) return "G9268 自校准失败：目标 IL 未读 TargetTemperature，结构已漂移";
            if (CountToken(il, toStringTempMethod) < 1) return "G9268 自校准失败：目标 IL 未调 ToStringTemperature，结构已漂移";
            if (CountToken(il, translateMethod) < 1) return "G9268 自校准失败：目标 IL 未调 Translate，结构已漂移";
            if (CountToken(il, powerTraderGetter) < 1) return "G9268 自校准失败：目标 IL 未读 PowerTrader，结构已漂移";
            if (CountToken(il, offGetter) < 1) return "G9268 自校准失败：目标 IL 未读 Off，结构已漂移";
            if (CountToken(il, highField) < 1) return "G9268 自校准失败：目标 IL 未读 operatingAtHighPower，结构已漂移";
            if (CountToken(il, capitalizeMethod) < 1) return "G9268 自校准失败：目标 IL 未调 CapitalizeFirst，结构已漂移";
            return null;
        }

        // 实例方法补丁：首参 __instance；__state 用 ref 向 Postfix 传递键快照现场。
        private static bool Prefix(CompTempControl __instance, ref string __result, ref Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (State == null || !State.Active || selfDisabled) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) return true;
            try
            {
                CompProperties_TempControl props = __instance.Props;
                string inspectRef = props == null ? null : props.inspectString;
                float temp = __instance.TargetTemperature;
                int tempBits = BitConverter.ToInt32(BitConverter.GetBytes(temp), 0);
                CompPowerTrader trader = __instance.PowerTrader;
                bool hasTrader = trader != null;
                bool off = hasTrader ? trader.Off : false;
                bool high = __instance.operatingAtHighPower;
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                LoadedLanguage langDefault = LanguageDatabase.defaultLanguage;
                bool devMode = Prefs.DevMode;
                int tempMode = (int)Prefs.TemperatureMode;
                Entry e;
                if (Cache.TryGetValue(__instance, out e) && e != null && e.cached != null
                    && ReferenceEquals(e.inspectRef, inspectRef) && e.tempBits == tempBits
                    && e.tempMode == tempMode && ReferenceEquals(e.lang, lang)
                    && ReferenceEquals(e.langDefault, langDefault) && e.devMode == devMode
                    && e.hasTrader == hasTrader && e.off == off && e.high == high)
                {
                    hitsServed++;
                    if (hitsServed % 600 == 0)
                    {
                        // 影子抽检：本帧改走原版，Postfix 对拍原版返回值与缓存串。
                        Capture cap = new Capture();
                        cap.isShadow = true;
                        cap.expected = e.cached;
                        __state = cap;
                        return true;
                    }
                    __result = e.cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Capture miss = new Capture();
                miss.isShadow = false;
                miss.inspectRef = inspectRef;
                miss.tempBits = tempBits;
                miss.tempMode = tempMode;
                miss.lang = lang;
                miss.langDefault = langDefault;
                miss.devMode = devMode;
                miss.hasTrader = hasTrader;
                miss.off = off;
                miss.high = high;
                __state = miss;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9268", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(CompTempControl __instance, string __result, Capture __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || selfDisabled) return;
            if (__state == null || __instance == null || __result == null) return;
            try
            {
                if (__state.isShadow)
                {
                    shadowChecks++;
                    if (!string.Equals(__result, __state.expected, StringComparison.Ordinal))
                    {
                        shadowFailures++;
                        selfDisabled = true;
                    }
                    return;
                }
                Entry e = Cache.GetOrCreateValue(__instance);
                e.cached = __result;
                e.inspectRef = __state.inspectRef;
                e.tempBits = __state.tempBits;
                e.tempMode = __state.tempMode;
                e.lang = __state.lang;
                e.langDefault = __state.langDefault;
                e.devMode = __state.devMode;
                e.hasTrader = __state.hasTrader;
                e.off = __state.off;
                e.high = __state.high;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9268", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9268 installs=" + installs + " hits=" + hitsServed + " misses=" + misses + " stores=" + stores
                + " shadowChecks=" + shadowChecks + " shadowFails=" + shadowFailures
                + " fallbacks=" + guardedFallbacks + " disabled=" + selfDisabled
                + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
