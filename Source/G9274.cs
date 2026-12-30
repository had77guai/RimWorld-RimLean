// ============================================================================
// G9274 · RimWorld.CompApparelVerbOwner_Charged::CompTipStringExtra()

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-GIZMO_TOOLTIP_STRING_BUILD

// ============================================================================





//     → call TaggedString::CapitalizeFirst → DefaultInterpolatedStringHandler.ctor

//   每次检视读取都重跑一次 Translate 查表、一次 CapitalizeFirst、一次插值 handler 分配与格式化，
//   输出终串却只由（组件实例，ChargeNounArgument 值，RemainingCharges，MaxCharges，
//   LanguageDatabase.activeLanguage，Prefs.DevMode）决定。
//

//   · CompTipStringExtra 为实例 virtual 方法：Prefix/Postfix 首参必须带 __instance；
//   · get_Props 在本类型（Charged）上，返回 RimWorld.CompProperties_ApparelVerbOwnerCharged；
//   · get_ChargeNounArgument 在该 Props 类型上，实例 public，返回 Verse.NamedArgument 结构体
//     （签名 20 00 11 8820：VALUETYPE，TypeDefOrRef 解码 rid=520=Verse.NamedArgument，

//   · get_RemainingCharges / get_MaxCharges 在本类型上，实例 virtual public，返回 int；


//

//   ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState>；命中直接置 __result 为缓存终串
//   并 return false 跳过原体（零 Translate、零 CapitalizeFirst、零插值分配）；未命中 return true
//   放行原版，Postfix 把原版本帧真实产出的 __result 终串存入缓存（不自行重拼格式串，逐字等价
//   由构造保证）。每 600 次命中抽 1 次影子校验：该次改走原版（return true 并经 __state 传递
//   期望串），Postfix 对拍原版终串与缓存串，不一致（Ordinal）即自禁用并摘除该键缓存，后续恒
//   回落原生。任一异常一律 return true / 静默回落原生执行。
//



//      缓存终串则对同一指纹逐字相等由构造保证，消除的仍是全部三项成本（Translate、


//      每调用新建包装，引用判等恒不等⇒恒未命中。改用其字符串形态的 Ordinal 相等：单参数
//      格式化结果只取决于该字符串形态，形态相等⇒输出相等；不等只多重建、不会错命中。
//      影子校验为第二道网（见上）。
//
// 【严格等价性（6 维）】
//   返回值：命中返回的终串即原版在指纹相同帧真实写出的串，逐字符相等；像素渲染：提示文本与
//   换行不变；RNG：全方法零 Rand；线程：检视栏主线程即时读取，与原版同线程同调用点；

//   不强持已卸载存档组件；序列化：纯内存派生串，不入 ExposeData。残余每调用成本：
//   三次公开 getter 与一句属性读（零格式化零分配）。
//
// 【安装形态】本类自带 Install(Harmony) 手工挂载，类上不写 [HarmonyPatch]
//   目标特性、方法上不写 [HarmonyPrefix]/[HarmonyPostfix]，避免属性驱动路径在无目标时抛
//   HarmonyException「Patching exception in method null」。安装序与 Core 一致：有 Install 先调用它。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9274", "充能装甲提示字符串缓存", 2, HostGen.V17)]
    public static class G9274
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（723）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=缓存命中交串 / Miss=放行原版含影子抽检；异常 catch 路不计）。
        private const int Slot = 720;

        public const string ContractId = "G9274.CompApparelVerbOwnerCharged.CompTipStringExtraMemo.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompApparelVerbOwner_Charged::CompTipStringExtra@0x06009A18；" +
            "按 (组件实例, ChargeNounArgument 字符串形态, RemainingCharges, MaxCharges, LanguageDatabase.activeLanguage, Prefs.DevMode) 为键，" +
            "经 ConditionalWeakTable 缓存原版产出的最终提示串；命中时 Prefix 置 __result 为缓存串并跳过原体，消除每帧一次 Translate、" +
            "一次 CapitalizeFirst 与插值 handler 分配，返回值与原版逐字相等；未命中放行原版并由 Postfix 存入本帧终串；" +
            "每 600 次命中影子校验一次，不一致自禁用并摘除缓存；任意异常一律回落原生执行。触发面 ON_DEMAND：仅检视栏即时读取该提示时调用。" +
            "Validate 以运行时实际反射成员与 IL 令牌在场性自校准，五关键调用令牌缺失即拒绝安装。";

        private sealed class CachedState
        {
            public string cachedText;
            public string nounText;
            public int remaining;
            public int maxCharges;
            public object lang;
            public bool devMode;
        }

        private sealed class Capture
        {
            public bool isShadow;
            public CompApparelVerbOwner_Charged comp;
            public string expected;
            public string nounText;
            public int remaining;
            public int maxCharges;
            public object lang;
            public bool devMode;
        }

        private static readonly ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState> Cache =
            new ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState>();

        private static MethodInfo targetMethod;
        private static MethodInfo propsGetter;
        private static MethodInfo nounGetter;
        private static MethodInfo remainingGetter;
        private static MethodInfo maxGetter;
        private static MethodInfo capitalizeFirstMethod;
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
                // 不按方法名假定单一重载：逐个核对_declaring 类型、形参、返回值与静态极性后绑定（当前形态见文件头）。
                Type chargedType = typeof(CompApparelVerbOwner_Charged);
                MethodInfo[] chargedMethods = chargedType.GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < chargedMethods.Length; i++)
                {
                    MethodInfo m = chargedMethods[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 0 || m.IsStatic) continue;
                    if (m.DeclaringType != chargedType) continue;
                    if (targetMethod == null && m.Name == "CompTipStringExtra" && m.ReturnType == typeof(string))
                        targetMethod = m;
                    else if (propsGetter == null && m.Name == "get_Props")
                        propsGetter = m;
                    else if (remainingGetter == null && m.Name == "get_RemainingCharges" && m.ReturnType == typeof(int))
                        remainingGetter = m;
                    else if (maxGetter == null && m.Name == "get_MaxCharges" && m.ReturnType == typeof(int))
                        maxGetter = m;
                }
                if (propsGetter != null)
                {
                    Type propsType = propsGetter.ReturnType;
                    MethodInfo[] propsMethods = propsType.GetMethods(
                        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < propsMethods.Length; i++)
                    {
                        MethodInfo m = propsMethods[i];
                        if (m.Name != "get_ChargeNounArgument" || m.IsStatic) continue;
                        if (m.GetParameters().Length != 0) continue;
                        nounGetter = m;
                        break;
                    }
                }
                MethodInfo[] taggedMethods = typeof(TaggedString).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < taggedMethods.Length; i++)
                {
                    MethodInfo m = taggedMethods[i];
                    if (m.Name == "CapitalizeFirst" && !m.IsStatic && m.GetParameters().Length == 0)
                    {
                        capitalizeFirstMethod = m;
                        break;
                    }
                }
                activeLangField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo devProp = typeof(Prefs).GetProperty("DevMode",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                devGetter = devProp != null ? devProp.GetGetMethod(true) : null;
                prefixMethod = typeof(G9274).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9274).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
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
            if (resolveError != null) return "G9274 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9274 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9274 目标方法缺失 CompTipStringExtra() 实例 string 形态";
            if (targetMethod.IsStatic) return "G9274 目标方法必须是实例方法（当前为实例 virtual string()，静态绑定会整体错位）";
            if (targetMethod.ReturnType != typeof(string)) return "G9274 目标方法必须返回 string";
            if (targetMethod.GetParameters().Length != 0) return "G9274 目标形参个数异常：应当是 0 形参";
            if (targetMethod.DeclaringType != typeof(CompApparelVerbOwner_Charged))
                return "G9274 目标方法 DeclaringType 漂移：应当是 CompApparelVerbOwner_Charged 本类型";
            if (propsGetter == null) return "G9274 依赖方法缺失 CompApparelVerbOwner_Charged.get_Props 实例形态";
            if (propsGetter.IsStatic || propsGetter.GetParameters().Length != 0)
                return "G9274 get_Props 形态漂移：应当是实例无参";
            if (nounGetter == null) return "G9274 依赖方法缺失 Props 类型 get_ChargeNounArgument 实例形态";
            if (nounGetter.IsStatic || nounGetter.GetParameters().Length != 0)
                return "G9274 get_ChargeNounArgument 形态漂移：应当是实例无参";
            if (nounGetter.ReturnType != typeof(string) && nounGetter.ReturnType != typeof(TaggedString)
                && nounGetter.ReturnType != typeof(NamedArgument))
                return "G9274 get_ChargeNounArgument 返回类型漂移：当前为 NamedArgument 结构体，实际 " + nounGetter.ReturnType.FullName;
            if (remainingGetter == null) return "G9274 依赖属性缺失 CompApparelVerbOwner_Charged.RemainingCharges";
            if (remainingGetter.IsStatic || remainingGetter.ReturnType != typeof(int))
                return "G9274 RemainingCharges getter 形态漂移：应当是实例 int";
            if (maxGetter == null) return "G9274 依赖属性缺失 CompApparelVerbOwner_Charged.MaxCharges";
            if (maxGetter.IsStatic || maxGetter.ReturnType != typeof(int))
                return "G9274 MaxCharges getter 形态漂移：应当是实例 int";
            if (capitalizeFirstMethod == null) return "G9274 依赖方法缺失 TaggedString.CapitalizeFirst 实例无参形态";
            if (activeLangField == null) return "G9274 依赖字段缺失 LanguageDatabase.activeLanguage";
            if (!activeLangField.IsStatic) return "G9274 activeLanguage 必须是静态字段（当前 IsStatic=True）";
            if (devGetter == null) return "G9274 依赖属性缺失 Prefs.DevMode";
            if (!devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9274 DevMode getter 形态漂移：应当是静态 bool";
            if (prefixMethod == null) return "G9274 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9274 Prefix 必须返回 bool（false 跳过原体）";
            if (postfixMethod == null) return "G9274 Postfix 方法签名异常";
            if (postfixMethod.ReturnType != typeof(void)) return "G9274 Postfix 必须返回 void";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9274 目标 IL 读取失败：" + err;
            if (codeSize <= 0) return "G9274 目标 IL 长度异常：" + codeSize;
            // 自校准：期望值直接由方法体本身推导（五关键调用的元数据令牌必须实际出现在目标 IL 中），不硬编码历史计数。
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9274 目标方法体缺失，无法自校准";
            if (!ContainsToken(il, propsGetter.MetadataToken))
                return "G9274 自校准失败：目标 IL 未调用 get_Props，结构已漂移";
            if (!ContainsToken(il, nounGetter.MetadataToken))
                return "G9274 自校准失败：目标 IL 未调用 get_ChargeNounArgument，结构已漂移";
            if (!ContainsToken(il, capitalizeFirstMethod.MetadataToken))
                return "G9274 自校准失败：目标 IL 未调用 CapitalizeFirst，结构已漂移";
            if (!ContainsToken(il, remainingGetter.MetadataToken))
                return "G9274 自校准失败：目标 IL 未读取 RemainingCharges，结构已漂移";
            if (!ContainsToken(il, maxGetter.MetadataToken))
                return "G9274 自校准失败：目标 IL 未读取 MaxCharges，结构已漂移";
            return null;
        }

        // 实例方法补丁：首参 __instance；目标无形参故无具名形参项；__state 用 ref 向 Postfix 传递捕获现场。
        private static bool Prefix(CompApparelVerbOwner_Charged __instance, ref string __result, ref Capture __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || selfDisabled) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                object nounArg = __instance.Props.ChargeNounArgument;
                string nounText = nounArg == null ? null : nounArg.ToString();
                int remaining = __instance.RemainingCharges;
                int maxCharges = __instance.MaxCharges;
                object lang = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;
                CachedState cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null && cached.cachedText != null
                    && cached.remaining == remaining && cached.maxCharges == maxCharges
                    && cached.devMode == devMode && ReferenceEquals(cached.lang, lang)
                    && string.Equals(cached.nounText, nounText, StringComparison.Ordinal))
                {
                    hitsServed++;
                    if (hitsServed % 600 == 0)
                    {
                        // 影子抽检：本帧改走原版，Postfix 对拍原版终串与缓存串。
                        Capture cap = new Capture();
                        cap.isShadow = true;
                        cap.comp = __instance;
                        cap.expected = cached.cachedText;
                        cap.nounText = nounText;
                        cap.remaining = remaining;
                        cap.maxCharges = maxCharges;
                        cap.lang = lang;
                        cap.devMode = devMode;
                        __state = cap;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = cached.cachedText;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Capture miss = new Capture();
                miss.isShadow = false;
                miss.comp = __instance;
                miss.nounText = nounText;
                miss.remaining = remaining;
                miss.maxCharges = maxCharges;
                miss.lang = lang;
                miss.devMode = devMode;
                __state = miss;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9274", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(CompApparelVerbOwner_Charged __instance, string __result, Capture __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || selfDisabled) return;
            if (__state == null || __state.comp == null) return;
            try
            {
                if (__state.isShadow)
                {
                    shadowChecks++;
                    if (!string.Equals(__result, __state.expected, StringComparison.Ordinal))
                    {
                        shadowFailures++;
                        selfDisabled = true;
                        Cache.Remove(__state.comp);
                    }
                    return;
                }
                if (__result == null) return;
                CachedState cached = Cache.GetOrCreateValue(__state.comp);
                cached.cachedText = __result;
                cached.nounText = __state.nounText;
                cached.remaining = __state.remaining;
                cached.maxCharges = __state.maxCharges;
                cached.lang = __state.lang;
                cached.devMode = __state.devMode;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9274", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9274 installs=" + installs + " hits=" + hitsServed + " stores=" + stores
                + " shadowChecks=" + shadowChecks + " shadowFails=" + shadowFailures
                + " fallbacks=" + guardedFallbacks + " disabled=" + selfDisabled
                + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
