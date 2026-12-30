// ============================================================================
// G9270 · RimWorld.ObeliskActivityWorker::GetSummary(Verse.ThingWithComps, System.Text.StringBuilder)




//             本模块按签名反射绑定，不按令牌数值定位，故不受影响。
//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-COMP_ACTIVITY_INSPECT_STRING

// ============================================================================

//   ObeliskActivityWorker::GetSummary(thing, sb) 为实例 override void，体序为：


//   num 大于 0 时追加 HealthFactor 译文行（ToStringPercent 格式化）；
//   IsOutside 且 changePerDayOutside 有值时追加 NotInSealedRoom 译文行（ToStringPercent 格式化）。
//   基类 ActivityWorker::GetSummary 内部以虚调用 GetChangeRatePerDay(thing) 再取速率——
//   该调用在方尖碑实例上回派到本类 override（基类速率 + 室外增量 + 健康曲线），
//   故基类段输出由 (速率原值, comp.State, changePerDayBase, activeLanguage, DevMode) 决定。
//   每次检视刷新重跑基类段三处 Translate 与两处百分比格式化、尾段两处 Translate 与
//   两处百分比格式化及插值临时分配，输出串却只由上列原值决定。
//



//   跨模块调用面；若硬猜接口将引入编译与运行期双重风险。故本模块改为自包含的全段缓存：
//   缓存原版一次写出的整段追加串（基类段 + 尾段），键覆盖决定整段输出的全部原值。
//   与 G9252 落地后的基类段缓存共存时语义等价（未命中帧原版经基类补丁取基类段、
//   本模块 Postfix 切取整段；命中帧直接整段写出），仅多一份极小字符串副本。
//
// 【做法】Prefix 先以原值（不格式化）算键并查 ConditionalWeakTable<ThingWithComps, FragState>：
//   命中则 sb.Append(cached) 后 return false 跳过原体（零 Translate、零格式化、零插值分配）；
//   未命中则 return true 放行原版，Postfix 以 __state 记录的 sb 起始长度切出整段存入缓存。
//   每 600 次命中抽 1 次影子校验：该次改走原版（return true），Postfix 比对原版整段与缓存串，
//   不一致（Ordinal）即自禁用（selfDisabled，后续恒回落原生）。任一异常一律 return true / 静默回落。
//   残余成本：每调用仍须取一次速率原值、HitPoints/MaxHitPoints、IsOutside 与 comp 状态各一次

//
// 【严格等价性（6 维）】
//   返回值：sb 末尾追加字符序列与原版整串逐字相等（缓存段即原版在未命中帧真实写出的段）；
//   像素渲染：检视行文本、换行不变；RNG：全方法零随机数；线程：检视面板严格主线程，与原版同线程；

//   序列化：纯内存派生串，不入存档；键值用 float.Equals 与整型/枚举逐字比对（比原版格式化取整更严，
//   只会多重建、不会错命中）。comp 为空时直接回落原生（原版该路径自身抛错，由原生处置）。
//
// 【安装形态】本类自带 Install(Harmony) 手工挂载，类上不写目标特性、方法上不写属性，
//   避免属性驱动路径在无目标时抛 HarmonyException。安装序与 Core 一致：有 Install(Harmony) 先调用它。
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
    [LeanModule("G9270", "方尖碑活动摘要全段缓存", 2, HostGen.V17)]
    public static class G9270
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest 行号（679），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 676;

        public const string ContractId = "G9270.ObeliskActivityWorker.GetSummaryCache.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.ObeliskActivityWorker::GetSummary(Verse.ThingWithComps,System.Text.StringBuilder)@0x060098BA；" +
            "按 (GetChangeRatePerDay 原值, HitPoints, MaxHitPoints, comp.State, changePerDayBase, changePerDayOutside, IsOutside, LanguageDatabase.activeLanguage, Prefs.DevMode) 为键，" +
            "经 ConditionalWeakTable 缓存原版写出的整段追加串；命中时 Prefix 直接 sb.Append(cached) 并跳过原体，消除基类段与尾段的全部 Translate、" +
            "百分比格式化与插值临时分配，追加字符序列与原版逐字相等；未命中放行原版并由 Postfix 切段存入；每 600 次命中影子校验一次，" +
            "不一致自禁用；任意异常一律回落原生执行。触发面 ON_DEMAND：仅活动挂件提示悬停该 Thing 时调用。Validate 以当前程序集反射成员与 IL 令牌在场性自校准，" +
            "基类调用与曲线求值令牌缺失即拒绝安装。";

        private sealed class FragState
        {
            public string cached;
            public float rate;
            public int hitPoints;
            public int maxHitPoints;
            public ActivityState compState;
            public float changeBase;
            public bool hasOutside;
            public float outsideVal;
            public bool outside;
            public LoadedLanguage lang;
            public bool devMode;
        }

        private sealed class Capture
        {
            public bool isShadow;
            public ThingWithComps thing;
            public string expected;
            public int startLength;
            public float rate;
            public int hitPoints;
            public int maxHitPoints;
            public ActivityState compState;
            public float changeBase;
            public bool hasOutside;
            public float outsideVal;
            public bool outside;
            public LoadedLanguage lang;
            public bool devMode;
        }

        private static readonly ConditionalWeakTable<ThingWithComps, FragState> Cache =
            new ConditionalWeakTable<ThingWithComps, FragState>();

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static MethodInfo rateMethod;
        private static MethodInfo evaluateMethod;
        private static MethodInfo hitGetter;
        private static MethodInfo maxGetter;
        private static MethodInfo isOutsideMethod;
        private static MethodInfo stateGetter;
        private static MethodInfo propsGetter;
        private static FieldInfo changeBaseField;
        private static FieldInfo changeOutsideField;
        private static FieldInfo activeLangField;
        private static MethodInfo devGetter;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static string resolveError;
        private static bool resolved;

        // 运行时计数：全部由真实执行路径累加，不由模块自行编造。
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
                // 不按方法名假定单一重载：逐个核对声明类型、形参类型、返回值与静态极性后绑定（当前宿主形态见文件头）。
                MethodInfo[] obeliskMethods = typeof(ObeliskActivityWorker).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < obeliskMethods.Length; i++)
                {
                    MethodInfo m = obeliskMethods[i];
                    if (m.DeclaringType != typeof(ObeliskActivityWorker)) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (targetMethod == null && m.Name == "GetSummary" && !m.IsStatic
                        && m.ReturnType == typeof(void) && ps.Length == 2
                        && ps[0].ParameterType == typeof(ThingWithComps)
                        && ps[1].ParameterType == typeof(StringBuilder))
                    {
                        targetMethod = m;
                    }
                }
                MethodInfo[] workerMethods = typeof(ActivityWorker).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < workerMethods.Length; i++)
                {
                    MethodInfo m = workerMethods[i];
                    if (m.DeclaringType != typeof(ActivityWorker)) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (baseMethod == null && m.Name == "GetSummary" && !m.IsStatic
                        && m.ReturnType == typeof(void) && ps.Length == 2
                        && ps[0].ParameterType == typeof(ThingWithComps)
                        && ps[1].ParameterType == typeof(StringBuilder))
                    {
                        baseMethod = m;
                        continue;
                    }
                    if (rateMethod == null && m.Name == "GetChangeRatePerDay" && !m.IsStatic
                        && m.ReturnType == typeof(float) && ps.Length == 1
                        && ps[0].ParameterType == typeof(ThingWithComps))
                    {
                        rateMethod = m;
                    }
                }
                evaluateMethod = typeof(SimpleCurve).GetMethod("Evaluate",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new Type[] { typeof(float) }, null);
                PropertyInfo hitProp = typeof(Thing).GetProperty("HitPoints",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                hitGetter = hitProp != null ? hitProp.GetGetMethod(true) : null;
                PropertyInfo maxProp = typeof(Thing).GetProperty("MaxHitPoints",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                maxGetter = maxProp != null ? maxProp.GetGetMethod(true) : null;
                isOutsideMethod = typeof(RegionAndRoomQuery).GetMethod("IsOutside",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new Type[] { typeof(Thing) }, null);
                PropertyInfo stateProp = typeof(CompActivity).GetProperty("State",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                stateGetter = stateProp != null ? stateProp.GetGetMethod(true) : null;
                propsGetter = typeof(CompActivity).GetProperty("Props",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null
                    ? typeof(CompActivity).GetProperty("Props",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetGetMethod(true)
                    : null;
                changeBaseField = typeof(CompProperties_Activity).GetField("changePerDayBase",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                changeOutsideField = typeof(CompProperties_Activity).GetField("changePerDayOutside",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                activeLangField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                PropertyInfo devProp = typeof(Prefs).GetProperty("DevMode",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                devGetter = devProp != null ? devProp.GetGetMethod(true) : null;
                prefixMethod = typeof(G9270).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9270).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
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
            if (resolveError != null) return "G9270 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9270 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9270 目标方法缺失 ObeliskActivityWorker.GetSummary(ThingWithComps,StringBuilder) 实例形态";
            if (targetMethod.DeclaringType != typeof(ObeliskActivityWorker)) return "G9270 目标方法声明类型漂移：应当声明于 ObeliskActivityWorker";
            if (targetMethod.IsStatic) return "G9270 目标方法必须是实例方法（实测 mdStatic=False，静态绑定会整体错位）";
            if (targetMethod.ReturnType != typeof(void)) return "G9270 目标方法必须返回 void";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 2) return "G9270 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(ThingWithComps) || hp[1].ParameterType != typeof(StringBuilder))
                return "G9270 目标形参类型漂移：应当是 (ThingWithComps, StringBuilder)";
            if (hp[0].Name != "thing" || hp[1].Name != "sb")
                return "G9270 目标形参名漂移：期望 (thing, sb)，实际 (" + hp[0].Name + ", " + hp[1].Name + ")";
            if (baseMethod == null) return "G9270 基类方法缺失 ActivityWorker.GetSummary(ThingWithComps,StringBuilder) 实例形态";
            if (rateMethod == null) return "G9270 依赖方法缺失 ActivityWorker.GetChangeRatePerDay(ThingWithComps) 实例 float";
            if (rateMethod.IsStatic) return "G9270 GetChangeRatePerDay 必须是实例方法（实测静态极性不符）";
            if (evaluateMethod == null) return "G9270 依赖方法缺失 SimpleCurve.Evaluate(float)";
            if (evaluateMethod.IsStatic) return "G9270 SimpleCurve.Evaluate 必须是实例方法（实测静态极性不符）";
            if (hitGetter == null) return "G9270 依赖属性缺失 Thing.HitPoints";
            if (hitGetter.IsStatic || hitGetter.ReturnType != typeof(int))
                return "G9270 HitPoints getter 形态漂移：应当是实例 int";
            if (maxGetter == null) return "G9270 依赖属性缺失 Thing.MaxHitPoints";
            if (maxGetter.IsStatic || maxGetter.ReturnType != typeof(int))
                return "G9270 MaxHitPoints getter 形态漂移：应当是实例 int";
            if (isOutsideMethod == null) return "G9270 依赖方法缺失 RegionAndRoomQuery.IsOutside(Thing) 静态形态";
            if (!isOutsideMethod.IsStatic || isOutsideMethod.ReturnType != typeof(bool))
                return "G9270 IsOutside 形态漂移：应当是静态 bool";
            if (stateGetter == null) return "G9270 依赖属性缺失 CompActivity.State";
            if (stateGetter.IsStatic || stateGetter.ReturnType != typeof(ActivityState))
                return "G9270 State getter 形态漂移：应当是实例 ActivityState";
            if (propsGetter == null) return "G9270 依赖属性缺失 CompActivity.Props";
            if (propsGetter.IsStatic || propsGetter.ReturnType != typeof(CompProperties_Activity))
                return "G9270 Props getter 形态漂移：应当是实例 CompProperties_Activity";
            if (changeBaseField == null) return "G9270 依赖字段缺失 CompProperties_Activity.changePerDayBase";
            if (changeBaseField.IsStatic || changeBaseField.FieldType != typeof(float))
                return "G9270 changePerDayBase 形态漂移：应当是实例 float 字段";
            if (changeOutsideField == null) return "G9270 依赖字段缺失 CompProperties_Activity.changePerDayOutside";
            if (changeOutsideField.IsStatic || changeOutsideField.FieldType != typeof(float?))
                return "G9270 changePerDayOutside 形态漂移：应当是实例 float 可空字段";
            if (activeLangField == null) return "G9270 依赖字段缺失 LanguageDatabase.activeLanguage";
            if (!activeLangField.IsStatic) return "G9270 activeLanguage 必须是静态字段（实测 IsStatic=True）";
            if (devGetter == null) return "G9270 依赖属性缺失 Prefs.DevMode";
            if (!devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9270 DevMode getter 形态漂移：应当是静态 bool";
            if (prefixMethod == null) return "G9270 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9270 Prefix 必须返回 bool（false 跳过原体）";
            if (postfixMethod == null) return "G9270 Postfix 方法签名异常";
            if (postfixMethod.ReturnType != typeof(void)) return "G9270 Postfix 必须返回 void";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9270 目标 IL 读取失败：" + err;
            if (codeSize <= 0) return "G9270 目标 IL 长度异常：" + codeSize;
            // 自校准：期望值直接由方法体本身推导（关键调用的元数据令牌必须实际出现在目标 IL 中），不硬编码历史计数。
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9270 目标方法体缺失，无法自校准";
            if (!ContainsToken(il, baseMethod.MetadataToken))
                return "G9270 自校准失败：目标 IL 未调用基类 GetSummary，结构已漂移";
            if (!ContainsToken(il, evaluateMethod.MetadataToken))
                return "G9270 自校准失败：目标 IL 未调用 SimpleCurve.Evaluate，结构已漂移";
            if (!ContainsToken(il, hitGetter.MetadataToken))
                return "G9270 自校准失败：目标 IL 未读取 HitPoints，结构已漂移";
            if (!ContainsToken(il, maxGetter.MetadataToken))
                return "G9270 自校准失败：目标 IL 未读取 MaxHitPoints，结构已漂移";
            if (!ContainsToken(il, isOutsideMethod.MetadataToken))
                return "G9270 自校准失败：目标 IL 未调用 IsOutside，结构已漂移";
            return null;
        }

        // 实例方法补丁：首参 __instance；形参名按当前程序集逐字 thing / sb；__state 用 ref 向 Postfix 传递捕获现场。
        private static bool Prefix(ObeliskActivityWorker __instance, ThingWithComps thing, StringBuilder sb, ref Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (State == null || !State.Active || selfDisabled) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || thing == null || sb == null) return true;
            try
            {
                CompActivity comp = thing.GetComp<CompActivity>();
                if (comp == null) return true;
                CompProperties_Activity props = comp.Props;
                if (props == null) return true;
                // 速率原值经虚调用取得：与原版基类段内部的虚调用回派到本类 override 同值，零格式化。
                float rate = __instance.GetChangeRatePerDay(thing);
                int hitPoints = thing.HitPoints;
                int maxHitPoints = thing.MaxHitPoints;
                ActivityState compState = comp.State;
                float changeBase = props.changePerDayBase;
                bool hasOutside = props.changePerDayOutside.HasValue;
                float outsideVal = hasOutside ? props.changePerDayOutside.Value : 0f;
                bool outside = thing.IsOutside();
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;
                FragState frag;
                if (Cache.TryGetValue(thing, out frag) && frag != null && frag.cached != null
                    && frag.rate.Equals(rate) && frag.hitPoints == hitPoints && frag.maxHitPoints == maxHitPoints
                    && frag.compState == compState && frag.changeBase.Equals(changeBase)
                    && frag.hasOutside == hasOutside && frag.outsideVal.Equals(outsideVal)
                    && frag.outside == outside && ReferenceEquals(frag.lang, lang) && frag.devMode == devMode)
                {
                    hitsServed++;
                    if (hitsServed % 600 == 0)
                    {
                        // 影子抽检：本帧改走原版，Postfix 对拍原版整段与缓存串。
                        Capture cap = new Capture();
                        cap.isShadow = true;
                        cap.thing = thing;
                        cap.expected = frag.cached;
                        cap.startLength = sb.Length;
                        __state = cap;
                        return true;
                    }
                    sb.Append(frag.cached);
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Capture miss = new Capture();
                miss.isShadow = false;
                miss.thing = thing;
                miss.startLength = sb.Length;
                miss.rate = rate;
                miss.hitPoints = hitPoints;
                miss.maxHitPoints = maxHitPoints;
                miss.compState = compState;
                miss.changeBase = changeBase;
                miss.hasOutside = hasOutside;
                miss.outsideVal = outsideVal;
                miss.outside = outside;
                miss.lang = lang;
                miss.devMode = devMode;
                __state = miss;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9270", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(ObeliskActivityWorker __instance, ThingWithComps thing, StringBuilder sb, Capture __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || selfDisabled) return;
            if (__state == null || sb == null || __state.thing == null) return;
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
                FragState frag = Cache.GetOrCreateValue(__state.thing);
                frag.cached = segment;
                frag.rate = __state.rate;
                frag.hitPoints = __state.hitPoints;
                frag.maxHitPoints = __state.maxHitPoints;
                frag.compState = __state.compState;
                frag.changeBase = __state.changeBase;
                frag.hasOutside = __state.hasOutside;
                frag.outsideVal = __state.outsideVal;
                frag.outside = __state.outside;
                frag.lang = __state.lang;
                frag.devMode = __state.devMode;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9270", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9270 installs=" + installs + " hits=" + hitsServed + " stores=" + stores
                + " shadowChecks=" + shadowChecks + " shadowFails=" + shadowFailures
                + " fallbacks=" + guardedFallbacks + " disabled=" + selfDisabled
                + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
