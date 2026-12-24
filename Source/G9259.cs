// G9259 · RimWorld.CompHibernatable::CompInspectStringExtra 检视文字记忆化（Tier 2 · 预配模块）

// 簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING（ON_DEMAND：被选中时检查面板反复询问同一段文字）
//
// 一、成本本体（对 1.7 版 Assembly-CSharp.dll 逐条只读实读，不沿用历史读数）

//   三分支逐字结构：
//     ① State 为 Hibernating 时返回「HibernatableHibernating」译文（转字符串）；
//     ② State 为 Starting 时拼插值串：「HibernatableStartingUp」译文 + \": \" + 剩余时间显示串；
//        剩余时间 = endStartupTick - Find.TickManager.TicksGame，经
//        GenDate.ToStringTicksToPeriod(int,bool,bool,bool,bool,bool) 且五布尔实参为 (true,false,true,true,false)；
//     ③ 其余状态返回 null。
//   每次调用重复付：状态读取两次、译文查表两次、插值处理器构造与两次格式化、剩余时间整段格式化算术。

//
// 二、机制（前缀记忆化 + 只读后缀，按实例弱引用）
//   前缀先读当前状态与语言/开发模式，再按分支取键：
//     · Hibernating：键 = (状态 Def 引用, 语言对象引用, 开发模式)，命中直回上次结果；
//     · Starting：键再加「剩余 tick 的显示分段桶」。分段桶由 GenDate 当前实现逐层实读推导：
//         <600 tick 为秒层（RoundToInt 除 60）；600..2500 为 0.1 小时层（250 tick 一格）；
//         2500..60000 为整小时层（2500 tick 一格）；60000..600000 为 0.1 天层（6000 tick 一格）；
//         600000..3600000 为整天层；3600000..36000000 为 0.1 年层；其上为整年层。
//         （0.1 天/年层来自 GenText.ToStringDecimalIfSmall 对绝对值小于 10 时保留一位小数的实读。）
//       桶与显示格对齐只是必要条件：当前剩余 tick 与缓存时剩余 tick 任一落在格边 16 tick 内
//       一律失配重算（浮点除法与 RoundToInt 的半步舍入在格边 ±1 tick 附近不做猜测，边界强制重算）。
//     · 其余状态：不缓存、不短路，交还原体返回 null。
//   未命中时放行原体，后缀只登记本次结果（非空才登记）；命中写 __result 并 return false 跳体。
//   缓存用 ConditionalWeakTable<CompHibernatable, Entry>，随实例回收，不入存档、不写任何宿主状态。
//
// 三、行为等价性
//   原体输出只由（状态、语言、开发模式、Starting 时剩余 tick 所在显示格）决定；
//   Validate 对目标方法体做「被调者/字段允许清单闭包 + 无字段写」断言，
//   宿主一旦引入未登记的依赖或写副作用即自我禁用而不是给出陈旧文字。
//   任何异常、成员解析失败或模块未启用一律回落原生执行（return true）。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9259", "休眠启动检视文字记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G9259
    {
        public static ModuleState State;
        private const int Slot = 612;
        public const string ContractId = "G9259.Hibernatable.inspectstring-memo.v1";
        public const string ContractDescription =
            "承载：休眠舱类组件被选中时的检视文字 RimWorld.CompHibernatable.CompInspectStringExtra。" +
            "消除成本路径：每次询问都重复读两遍状态、查两遍译文、构造插值处理器并整段重算剩余启动时间的显示串。" +
            "做法：休眠分支按（状态、界面语言、开发模式）直缓存；启动分支再按剩余 tick 的显示分段桶缓存，" +
            "且剩余 tick 距分段格边不足 16 tick 时强制重算；其余状态不缓存。未命中放行原体，命中的结果经只读后缀登记，" +
            "缓存随组件实例回收，不入存档。行为严格等价依据：原体输出只由上述分量决定，Validate 对目标方法体做被调者与字段的允许清单闭包断言，" +
            "并断言原体不写字段，宿主结构漂移即自我禁用而不是给陈旧文字；切语言、开发模式变化、状态变化、剩余时间跨格都会失配重算。" +
            "安全阀：任何异常、解析失败或守卫不过一律回落原生执行；补丁只在模块启用时生效。";

        // 格边安全距：浮点划分与半步舍入边界附近不猜，距格边不足此值（tick）强制重算。
        private const int EdgeMarginTicks = 16;

        private static MethodInfo targetMethod;
        private static MethodInfo stateGetter;
        private static FieldInfo endStartupTickField;
        private static FieldInfo hibernatingField;
        private static FieldInfo startingField;
        private static Dictionary<int, OpCode> opcodeMap;
        private static bool resolved;
        private static string resolveFault;

        private static long hits;
        private static long misses;
        private static long stores;
        private static long faults;

        private sealed class Entry
        {
            public HibernatableStateDef StateDef;
            public object Lang;
            public bool DevMode;
            public int Tier;
            public long Bucket;
            public int Remaining;
            public string Result;
        }

        private static readonly ConditionalWeakTable<CompHibernatable, Entry> Cache =
            new ConditionalWeakTable<CompHibernatable, Entry>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompHibernatable), "CompInspectStringExtra", Type.EmptyTypes);
                stateGetter = AccessTools.PropertyGetter(typeof(CompHibernatable), "State");
                endStartupTickField = AccessTools.Field(typeof(CompHibernatable), "endStartupTick");
                hibernatingField = AccessTools.Field(typeof(HibernatableStateDefOf), "Hibernating");
                startingField = AccessTools.Field(typeof(HibernatableStateDefOf), "Starting");
                opcodeMap = BuildOpcodeMap();
            }
            catch (Exception ex)
            {
                resolveFault = "G9259 成员解析异常：" + ex.GetType().Name;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 显示分段参数：由 GenDate.ToStringTicksToPeriod(实参 true,false,true,true,false)
        
        private static void TierOf(int remaining, out int tier, out long bucket, out long width, out long origin)
        {
            if (remaining < 600) { tier = 0; width = 60; origin = 30; }
            else if (remaining < 2500) { tier = 1; width = 250; origin = 125; }
            else if (remaining < 60000) { tier = 2; width = 2500; origin = 1250; }
            else if (remaining < 600000) { tier = 3; width = 6000; origin = 3000; }
            else if (remaining < 3600000) { tier = 4; width = 60000; origin = 30000; }
            else if (remaining < 36000000) { tier = 5; width = 360000; origin = 180000; }
            else { tier = 6; width = 3600000; origin = 1800000; }
            long a = (long)remaining - origin;
            long q = a / width;
            if (a % width != 0 && a < 0) q--;
            bucket = q;
        }

        private static long BucketOf(int remaining, out int tier)
        {
            long width, origin;
            if (remaining < 600) { tier = 0; width = 60; origin = 30; }
            else if (remaining < 2500) { tier = 1; width = 250; origin = 125; }
            else if (remaining < 60000) { tier = 2; width = 2500; origin = 1250; }
            else if (remaining < 600000) { tier = 3; width = 6000; origin = 3000; }
            else if (remaining < 3600000) { tier = 4; width = 60000; origin = 30000; }
            else if (remaining < 36000000) { tier = 5; width = 360000; origin = 180000; }
            else { tier = 6; width = 3600000; origin = 1800000; }
            long a = (long)remaining - origin;
            long q = a / width;
            if (a % width != 0 && a < 0) q--;
            return q;
        }

        private static long EdgeDistanceOf(int remaining)
        {
            int tier;
            long bucket, width, origin;
            TierOf(remaining, out tier, out bucket, out width, out origin);
            long low = origin + bucket * width;
            long highExclusive = low + width;
            long d1 = (long)remaining - low;
            long d2 = (highExclusive - 1) - (long)remaining;
            return d1 < d2 ? d1 : d2;
        }

        [HarmonyPatch(typeof(CompHibernatable), "CompInspectStringExtra")]
        [HarmonyPrefix]
        private static bool Prefix(CompHibernatable __instance, ref string __result, ref Entry __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Resolve();
                if (targetMethod == null || stateGetter == null || endStartupTickField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                HibernatableStateDef currentState = __instance.State;
                if (currentState == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool isHibernating = ReferenceEquals(currentState, HibernatableStateDefOf.Hibernating);
                bool isStarting = !isHibernating && ReferenceEquals(currentState, HibernatableStateDefOf.Starting);
                if (!isHibernating && !isStarting) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object lang = LanguageDatabase.activeLanguage;
                if (lang == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool devMode = Prefs.DevMode;

                int remaining = 0;
                int tier = -1;
                long bucket = 0;
                if (isStarting)
                {
                    TickManager tickManager = Find.TickManager;
                    if (tickManager == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    object rawEnd = endStartupTickField.GetValue(__instance);
                    if (rawEnd == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    int endTick = (int)rawEnd;
                    remaining = endTick - tickManager.TicksGame;
                    bucket = BucketOf(remaining, out tier);
                }

                Entry cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null && cached.Result != null
                    && ReferenceEquals(cached.StateDef, currentState)
                    && ReferenceEquals(cached.Lang, lang)
                    && cached.DevMode == devMode)
                {
                    if (isHibernating)
                    {
                        __result = cached.Result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot); return false;
                    }
                    if (cached.Tier == tier && cached.Bucket == bucket
                        && EdgeDistanceOf(remaining) >= EdgeMarginTicks
                        && EdgeDistanceOf(cached.Remaining) >= EdgeMarginTicks)
                    {
                        __result = cached.Result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot); return false;
                    }
                }

                Entry pending = new Entry();
                pending.StateDef = currentState;
                pending.Lang = lang;
                pending.DevMode = devMode;
                pending.Tier = tier;
                pending.Bucket = bucket;
                pending.Remaining = remaining;
                __state = pending;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9259", e);
                faults++;
                return true;
            }
        }

        [HarmonyPatch(typeof(CompHibernatable), "CompInspectStringExtra")]
        [HarmonyPostfix]
        private static void Postfix(CompHibernatable __instance, string __result, Entry __state)
        {
            if (__state == null || __instance == null || __result == null) return;
            try
            {
                __state.Result = __result;
                Cache.Remove(__instance);
                Cache.Add(__instance, __state);
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9259", e);
                faults++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (resolveFault != null) return resolveFault;
            if (Gate.HostGeneration != HostGen.V17)
                return "G9259 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9259 目标方法 RimWorld.CompHibernatable.CompInspectStringExtra 解析不到";
            if (targetMethod.IsStatic || targetMethod.ReturnType != typeof(string)
                || targetMethod.DeclaringType != typeof(CompHibernatable)
                || targetMethod.GetParameters().Length != 0)
                return "G9259 目标方法形态异常：须为 CompHibernatable 上的无参实例方法且返回 string";
            if (stateGetter == null || stateGetter.IsStatic || stateGetter.ReturnType != typeof(HibernatableStateDef))
                return "G9259 State 取值器缺失、静态化或返回类型已变";
            if (endStartupTickField == null || endStartupTickField.IsStatic || endStartupTickField.FieldType != typeof(int))
                return "G9259 endStartupTick 字段缺失、静态化或类型已变";
            if (hibernatingField == null || !hibernatingField.IsStatic || hibernatingField.FieldType != typeof(HibernatableStateDef))
                return "G9259 Hibernating 状态定义字段缺失或极性异常";
            if (startingField == null || !startingField.IsStatic || startingField.FieldType != typeof(HibernatableStateDef))
                return "G9259 Starting 状态定义字段缺失或极性异常";

            MethodInfo pre = typeof(G9259).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9259 Prefix 方法签名异常";
            ParameterInfo[] preParams = pre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(CompHibernatable)
                || preParams[1].ParameterType != typeof(string).MakeByRefType()
                || preParams[2].ParameterType != typeof(Entry).MakeByRefType())
                return "G9259 Prefix 形参异常：须为 (CompHibernatable, ref string, ref Entry)";
            MethodInfo post = typeof(G9259).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9259 Postfix 方法签名异常";
            ParameterInfo[] postParams = post.GetParameters();
            if (postParams.Length != 3
                || postParams[0].ParameterType != typeof(CompHibernatable)
                || postParams[1].ParameterType != typeof(string)
                || postParams[2].ParameterType != typeof(Entry))
                return "G9259 Postfix 形参异常：须为 (CompHibernatable, string, Entry)";
            if (pre.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || pre.GetCustomAttributes(typeof(HarmonyPrefix), true).Length == 0)
                return "G9259 安装形态异常：Prefix 缺 HarmonyPatch 目标或 HarmonyPrefix";
            if (post.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || post.GetCustomAttributes(typeof(HarmonyPostfix), true).Length == 0)
                return "G9259 安装形态异常：Postfix 缺 HarmonyPatch 目标或 HarmonyPostfix";

            return ValidateIl();
        }

        private sealed class IlStats
        {
            public int TotalCalls;
            public int StateGetter;
            public int Translate;
            public int TaggedConv;
            public int HandlerCtor;
            public int AppendFormattedGeneric;
            public int AppendFormattedPlain;
            public int AppendLiteral;
            public int HandlerToString;
            public int TickManagerGet;
            public int TicksGameGet;
            public int PeriodCall;
            public int GenericSpecUnresolved;
            public int HibernatingField;
            public int StartingField;
            public int EndTickField;
        }

        private static string ValidateIl()
        {
            if (opcodeMap == null) return "G9259 IL 操作码表不可用";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9259 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9259 目标方法 IL 为空";

            Module module = targetMethod.Module;
            IlStats st = new IlStats();
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode oc;
                if (!ReadOpcode(il, ref pos, out oc))
                    return "G9259 IL 解码失败：未知操作码 @" + start;
                int operandPos = pos;
                int size = OperandSize(oc.OperandType, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9259 IL 解码失败：操作数越界 @" + start;

                if (oc == OpCodes.Stfld || oc == OpCodes.Stsfld)
                    return "G9259 锚点失败：原体出现字段写 @" + start + "，跳过会丢副作用";
                if (oc == OpCodes.Call || oc == OpCodes.Callvirt || oc == OpCodes.Newobj)
                {
                    int token = BitConverter.ToInt32(il, operandPos);
                    MethodBase callee = ResolveCallee(module, token);
                    if (callee == null)
                    {
                        if (((token >> 24) & 0xFF) == 0x2B) { st.GenericSpecUnresolved++; st.TotalCalls++; pos = operandPos + size; continue; }
                        return "G9259 IL 方法标记无法解析 @" + start;
                    }
                    string why = ClassifyCallee(callee, st);
                    if (why != null) return why;
                    st.TotalCalls++;
                }
                else if (oc == OpCodes.Ldfld || oc == OpCodes.Ldflda || oc == OpCodes.Ldsfld || oc == OpCodes.Ldsflda)
                {
                    FieldInfo field;
                    try { field = module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception ex) { return "G9259 IL 字段标记解析失败 @" + start + "：" + ex.GetType().Name; }
                    string why = ClassifyField(field, st);
                    if (why != null) return why;
                }
                pos = operandPos + size;
            }
            if (pos != il.Length) return "G9259 IL 走步未对齐（解码器自校准失败）";

            if (st.StateGetter != 2) return "G9259 正对照失败：状态读取数=" + st.StateGetter + "（要求恰好 2）";
            if (st.Translate != 2) return "G9259 正对照失败：译文查表数=" + st.Translate + "（要求恰好 2）";
            if (st.TaggedConv != 1) return "G9259 正对照失败：标记串转字符串数=" + st.TaggedConv + "（要求恰好 1）";
            if (st.HandlerCtor != 1) return "G9259 正对照失败：插值处理器构造数=" + st.HandlerCtor + "（要求恰好 1）";
            if (st.AppendFormattedGeneric + st.GenericSpecUnresolved != 1)
                return "G9259 正对照失败：泛型格式化调用数=" + (st.AppendFormattedGeneric + st.GenericSpecUnresolved) + "（要求恰好 1）";
            if (st.AppendFormattedPlain != 1) return "G9259 正对照失败：普通格式化调用数=" + st.AppendFormattedPlain + "（要求恰好 1）";
            if (st.AppendLiteral != 1) return "G9259 正对照失败：字面拼接数=" + st.AppendLiteral + "（要求恰好 1）";
            if (st.HandlerToString != 1) return "G9259 正对照失败：处理器落串数=" + st.HandlerToString + "（要求恰好 1）";
            if (st.TickManagerGet != 1) return "G9259 正对照失败：当前管理器读取数=" + st.TickManagerGet + "（要求恰好 1）";
            if (st.TicksGameGet != 1) return "G9259 正对照失败：当前 tick 读取数=" + st.TicksGameGet + "（要求恰好 1）";
            if (st.PeriodCall != 1) return "G9259 正对照失败：时长显示调用数=" + st.PeriodCall + "（要求恰好 1）";
            if (st.HibernatingField != 1) return "G9259 正对照失败：休眠状态常量读取数=" + st.HibernatingField + "（要求恰好 1）";
            if (st.StartingField != 1) return "G9259 正对照失败：启动状态常量读取数=" + st.StartingField + "（要求恰好 1）";
            if (st.EndTickField != 1) return "G9259 正对照失败：启动终点 tick 读取数=" + st.EndTickField + "（要求恰好 1）";
            return null;
        }

        private static MethodBase ResolveCallee(Module module, int token)
        {
            try
            {
                MemberInfo m = module.ResolveMember(token, null, null);
                MethodBase mb = m as MethodBase;
                if (mb != null) return mb;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9259", e); }
            try { return module.ResolveMethod(token, null, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9259", e); return null; }
        }

        private static string ClassifyCallee(MethodBase m, IlStats st)
        {
            Type dt = m.DeclaringType;
            if (dt == null) return "G9259 目标方法里出现无声明类型的被调者：" + m.Name;
            string name = m.Name;
            if (dt == typeof(CompHibernatable) && name == "get_State") { st.StateGetter++; return null; }
            if (dt == typeof(Translator) && name == "Translate")
            {
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) { st.Translate++; return null; }
                return "G9259 锚点失败：Translate 重载已变（须为单 string 形参）";
            }
            if (dt == typeof(TaggedString) && name == "op_Implicit") { st.TaggedConv++; return null; }
            if (dt.FullName == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler")
            {
                if (name == ".ctor") { st.HandlerCtor++; return null; }
                if (name == "AppendFormatted")
                {
                    if (m.IsGenericMethod) st.AppendFormattedGeneric++; else st.AppendFormattedPlain++;
                    return null;
                }
                if (name == "AppendLiteral") { st.AppendLiteral++; return null; }
                if (name == "ToStringAndClear") { st.HandlerToString++; return null; }
                return "G9259 锚点失败：插值处理器出现未登记成员 " + name;
            }
            if (dt.FullName == "Verse.Find" && name == "get_TickManager") { st.TickManagerGet++; return null; }
            if (dt == typeof(TickManager) && name == "get_TicksGame") { st.TicksGameGet++; return null; }
            if (dt == typeof(GenDate) && name == "ToStringTicksToPeriod")
            {
                ParameterInfo[] ps = m.GetParameters();
                bool ok = ps.Length == 6 && ps[0].ParameterType == typeof(int);
                for (int i = 1; ok && i < ps.Length; i++) ok = ps[i].ParameterType == typeof(bool);
                if (ok) { st.PeriodCall++; return null; }
                return "G9259 锚点失败：ToStringTicksToPeriod 形参已变（须为 int 加五 bool）";
            }
            return "G9259 锚点失败：目标方法出现未登记被调者 " + dt.FullName + "::" + name;
        }

        private static string ClassifyField(FieldInfo f, IlStats st)
        {
            if (f == null) return "G9259 目标方法里出现无法解析的字段";
            if (f.DeclaringType == typeof(HibernatableStateDefOf) && f.Name == "Hibernating") { st.HibernatingField++; return null; }
            if (f.DeclaringType == typeof(HibernatableStateDefOf) && f.Name == "Starting") { st.StartingField++; return null; }
            if (f.DeclaringType == typeof(CompHibernatable) && f.Name == "endStartupTick") { st.EndTickField++; return null; }
            return "G9259 锚点失败：目标方法出现未登记字段 "
                + (f.DeclaringType == null ? "?" : f.DeclaringType.FullName) + "::" + f.Name;
        }

        private static Dictionary<int, OpCode> BuildOpcodeMap()
        {
            Dictionary<int, OpCode> map = new Dictionary<int, OpCode>(256);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                map[(ushort)op.Value] = op;
            }
            return map;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode oc)
        {
            oc = default(OpCode);
            if (pos >= il.Length) return false;
            int key = il[pos] == 0xFE ? 0xFE00 | il[pos + 1] : il[pos];
            OpCode found;
            if (!opcodeMap.TryGetValue(key, out found)) return false;
            oc = found;
            pos += oc.Size;
            return true;
        }

        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        public static string Report()
        {
            return "G9259 hits=" + hits + " misses=" + misses + " stores=" + stores + " fallbacks=" + faults;
        }
    }
}
