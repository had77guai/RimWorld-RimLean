// ============================================================================
// G9134 · 建造框架检视文本的跨帧缓存

// 频率：每帧热点（选中建造框架时，检视面板每帧经 InspectPaneFiller::DrawInspectStringFor 取值）
// 实现手法：严格有界缓存与版本戳 Memo（Prefix 版本戳短路 + 联动只读 Postfix 刷新）
//






//   关键调用点：ThingWithComps::GetInspectString x1、CostListCalculator::CostListAdjusted x1、
//     Frame::ThingCountNeeded x1、Frame::get_WorkLeft x1、GenText::ToStringWorkAmount x1、
//     Translator::Translate x3、GenString::AppendLineIfNotEmpty x1、GenText::AppendInNewLine x1、
//     List<ThingDefCountClass>::get_Item x1 / get_Count x1、
//     DefaultInterpolatedStringHandler::.ctor x1 / AppendFormatted x3 / AppendLiteral x2 / ToStringAndClear x1。
//   => 每次调用都要重建整串：一次 StringBuilder、三次 Translate、逐条资源行（插值处理器 + LabelCap + 整数格式化）、
//      一次 ToStringWorkAmount 与多次 TaggedString 拼接，全部是真实的托管分配与字典查找。
//

//
//   RimWorld.Frame::GetInspectString()




















//
//   Verse.ThingWithComps::GetInspectString()















//
//   Verse.GenString::AppendLineIfNotEmpty()








//
//   RimWorld.CostListCalculator::CostListAdjusted()














//
//   Verse.GenText::ToStringWorkAmount()




//
//   Verse.Translator::Translate()













//
// 【完备失效源（原方法读到的全部状态，逐条对应）】
//   1. base.GetInspectString()（ThingWithComps：随 comps、任务部件与 Thing 状态变）=> 每次现算并整串比对；
//   2. def.entityDefToBuild（决定资源行集合与 CostListAdjusted 的入参）；
//   3. Stuff（Thing.Stuff => stuffInt）；
//   4. 资源行逐项：thingDef 引用、count、以及 ThingCountNeeded 实际读的
//      resourceContainer.TotalStackCountOfDef(thingDef)；
//   5. WorkLeft（= WorkToBuild - workDone，建造进度变即失效）；
//   6. StyleDef.Category 引用；
//   7. StyleSourcePrecept 引用；
//   8. LanguageDatabase.activeLanguage 引用（Translate / LabelCap 的唯一语言决定源）；
//   9. Prefs.DevMode（Translate 的伪翻译分支）。
//   任一分量变化 => 旁路重建（不返回旧串）。CostListAdjusted 的 difficulty 只影响其内部缓存，
//   不影响返回值内容（现版 IL 实读：difficulty 仅用于 Reset 判定），故不列入键。
//
// 【严格等价性（6 维）】

//   像素渲染：检视面板取到的仍是同一串，行数、顺序、换行形态完全不变。
//   RNG：原方法及其被调方不触碰 Rand，本模块也不使用任何随机数。
//   线程时序：只在主线程 UI 取值，无锁、无异步、无线程切换。

//     ConditionalWeakTable 1:1 随 Frame 实例存活、随实例回收，不延长宿主寿命。
//   存档序列化：不写宿主任何字段、不新增可序列化类型，不参与存档。
//
// 【安全阀】Prefix 全程 try/catch，任何异常 return true 交还原生执行；Postfix 失败只记计数不改结果。
// 【安装形态】显式 Install(Harmony) 手动 Patch（带 [HarmonyPrefix]/[HarmonyPostfix] 而无 [HarmonyPatch] 目标时，
//   框架会抛 Patching exception in method null，故走 Install 分支）。
// ============================================================================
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
    [LeanModule("G9134", "建造框架检视文本的跨帧缓存", 2, HostGen.V17)]
    public static class G9134
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（664）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 661;

        public const string ContractId = "G9134.Frame.InspectStringMemo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.Frame::GetInspectString@0x0600A96A（实例、public virtual override、0 形参、返回 string、codeSize 354）。" +
            "原版每帧为选中框架重建整串检视文本：新建 StringBuilder、三次 Translate、逐条资源行（插值处理器 + LabelCap + 整数格式化）、" +
            "一次 ToStringWorkAmount 与多次 TaggedString 拼接。本模块以（base.GetInspectString 结果串, def.entityDefToBuild, Stuff, " +
            "资源行 thingDef/count/库存数, WorkLeft, StyleDef.Category, StyleSourcePrecept, activeLanguage 引用, DevMode）做版本戳比对：" +
            "命中直接回填上一次的原生结果串（零格式化、零拼接），任一分量变化即回退原生重建、由 Postfix 刷新缓存。" +
            "严格等价依据：命中串即原生串本身且 string 不可变；失效源覆盖该方法读到的全部状态。安全阀：Prefix try/catch 后 return true。";

        private static MethodInfo targetMethod;
        private static MethodInfo baseInspectMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static MethodInfo costListAdjustedMethod;
        private static MethodInfo thingCountNeededMethod;
        private static MethodInfo workLeftGetter;
        private static MethodInfo toStringWorkAmountMethod;
        private static MethodInfo translateMethod;

        // 基类实现的非虚调用句柄：由 DynamicMethod 发非虚 Call 直调基类实现（见 BuildBaseInvoker）；
        // MethodInfo.Invoke 与开放实例委托都会走虚分派、递归回被补丁的 Frame 实现，故都不用。
        private static Func<ThingWithComps, string> baseInspect;

        // 1:1 随 Frame 实例存活，键弱引用、值随实例回收（有界：每实例至多一份）。
        private static ConditionalWeakTable<Frame, CachedState> cache;
        private static ConditionalWeakTable<Frame, CachedState>.CreateValueCallback stateFactory;

        private static bool resolved;
        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public string Text;
            public bool TextValid;
            public bool Pending;
            public string BaseText;
            public BuildableDef EntityDef;
            public ThingDef Stuff;
            public float WorkLeft;
            public object StyleCategory;
            public object StylePrecept;
            public object Language;
            public bool DevMode;
            public int EntryCount = -1;
            public ThingDef[] EntryDefs;
            public int[] EntryCounts;
            public int[] EntryStacks;
        }

        private static CachedState CreateState(Frame frame)
        {
            return new CachedState();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cache = new ConditionalWeakTable<Frame, CachedState>();
                stateFactory = CreateState;
                targetMethod = AccessTools.Method(typeof(Frame), "GetInspectString", Type.EmptyTypes);
                baseInspectMethod = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes);
                if (baseInspectMethod != null && baseInspectMethod.ReturnType == typeof(string)
                    && baseInspectMethod.GetParameters().Length == 0 && !baseInspectMethod.IsStatic)
                {
                    baseInspect = BuildBaseInvoker(baseInspectMethod);
                }
                costListAdjustedMethod = AccessTools.Method(typeof(CostListCalculator), "CostListAdjusted",
                    new[] { typeof(BuildableDef), typeof(ThingDef), typeof(bool) });
                thingCountNeededMethod = AccessTools.Method(typeof(Frame), "ThingCountNeeded", new[] { typeof(ThingDef) });
                workLeftGetter = AccessTools.PropertyGetter(typeof(Frame), "WorkLeft");
                toStringWorkAmountMethod = AccessTools.Method(typeof(GenText), "ToStringWorkAmount", new[] { typeof(float) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
                prefixMethod = typeof(G9134).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9134).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                // 解析失败保持为空，由 Validate() 逐条报出原因（fail-closed）。
            }
        }

        /// <summary>用动态方法发一条非虚 call，直调 ThingWithComps.GetInspectString 的实现，
        /// 语义等于宿主 Frame.GetInspectString 里的 base.GetInspectString()。
        /// 开放实例委托绑基类虚方法会在派生实例上走虚分派、递归进被补丁的 Frame 实现（无限递归），
        /// MethodInfo.Invoke 同样走虚分派，故两者都不用。</summary>
        private static Func<ThingWithComps, string> BuildBaseInvoker(MethodInfo baseMethod)
        {
            try
            {
                DynamicMethod dm = new DynamicMethod(
                    "RimLean_G9134_BaseInspectString",
                    typeof(string),
                    new Type[] { typeof(ThingWithComps) },
                    typeof(ThingWithComps).Module,
                    true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, baseMethod);   // 非虚 call：直达 ThingWithComps 的实现
                il.Emit(OpCodes.Ret);
                return (Func<ThingWithComps, string>)dm.CreateDelegate(typeof(Func<ThingWithComps, string>));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                return null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null || postfixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: new HarmonyMethod(postfixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9134 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9134 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(Frame))
                return "G9134 目标方法宿主类型不符";
            if (targetMethod.IsStatic)
                return "G9134 目标方法为静态，与实例靶设计不符";
            if (targetMethod.ReturnType != typeof(string))
                return "G9134 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9134 目标方法形参数不为 0";
            if (baseInspectMethod == null || baseInspectMethod.DeclaringType != typeof(ThingWithComps) || baseInspect == null)
                return "G9134 基类检视串方法锚点异常";
            if (costListAdjustedMethod == null || thingCountNeededMethod == null || workLeftGetter == null
                || toStringWorkAmountMethod == null || translateMethod == null)
                return "G9134 被调方锚点缺失（CostListAdjusted/ThingCountNeeded/WorkLeft/ToStringWorkAmount/Translate）";
            if (workLeftGetter.ReturnType != typeof(float))
                return "G9134 WorkLeft 返回类型不是 float（现版为 R4，类型一变即 Block）";
            FieldInfo containerField = typeof(Frame).GetField("resourceContainer", BindingFlags.Public | BindingFlags.Instance);
            if (containerField == null || containerField.IsStatic || containerField.FieldType != typeof(ThingOwner))
                return "G9134 resourceContainer 字段锚点异常";
            if (prefixMethod == null || postfixMethod == null)
                return "G9134 补丁方法签名异常";

            bool hasInstanceParam = false;
            bool hasResultParam = false;
            foreach (ParameterInfo p in prefixMethod.GetParameters())
            {
                if (p.Name == "__instance" && p.ParameterType == typeof(Frame)) hasInstanceParam = true;
                if (p.Name == "__result" && p.ParameterType == typeof(string).MakeByRefType()) hasResultParam = true;
            }
            if (!hasInstanceParam || !hasResultParam)
                return "G9134 Prefix 形参绑定异常（须 __instance:Frame 与 ref __result:string）";

            byte[] il = null;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body != null) il = body.GetILAsByteArray();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                il = null;
            }
            if (il == null)
                return "G9134 目标方法 IL 不可读";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null)
                return "G9134 运行时操作码表不可用";

            int baseCalls = 0;
            int costCalls = 0;
            int neededCalls = 0;
            int workLeftCalls = 0;
            int workAmountCalls = 0;
            int translateCalls = 0;
            int selfCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length)
                    return "G9134 目标方法 IL 尾部截断";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op))
                    return "G9134 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
                int operandStart = pos + (twoByte ? 2 : 1);
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineSwitch:
                        if (operandStart + 4 > il.Length) return "G9134 目标方法 IL 操作数越界";
                        size = 4 + 4 * BitConverter.ToInt32(il, operandStart);
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length)
                    return "G9134 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9134", e); callee = null; }
                    if (callee != null)
                    {
                        if (Same(callee, baseInspectMethod)) baseCalls++;
                        else if (Same(callee, costListAdjustedMethod)) costCalls++;
                        else if (Same(callee, thingCountNeededMethod)) neededCalls++;
                        else if (Same(callee, workLeftGetter)) workLeftCalls++;
                        else if (Same(callee, toStringWorkAmountMethod)) workAmountCalls++;
                        else if (Same(callee, translateMethod)) translateCalls++;
                        else if (callee.DeclaringType == typeof(Frame) && callee.Name == "GetInspectString") selfCalls++;
                    }
                }
                pos = operandStart + size;
            }
            if (baseCalls != 1)
                return "G9134 目标方法基类检视串调用数异常（" + baseCalls + "，期望 1）";
            if (costCalls != 1)
                return "G9134 目标方法 CostListAdjusted 调用数异常（" + costCalls + "，期望 1）";
            if (neededCalls != 1)
                return "G9134 目标方法 ThingCountNeeded 调用数异常（" + neededCalls + "，期望 1）";
            if (workLeftCalls != 1)
                return "G9134 目标方法 WorkLeft 取值点数异常（" + workLeftCalls + "，期望 1）";
            if (workAmountCalls != 1)
                return "G9134 目标方法 ToStringWorkAmount 调用数异常（" + workAmountCalls + "，期望 1）";
            if (translateCalls != 3)
                return "G9134 目标方法 Translate 调用数异常（" + translateCalls + "，期望 3）";
            if (selfCalls != 0)
                return "G9134 目标方法出现自调用（递归风险）";
            return null;
        }

        // 按名字 + 声明类型 + 形参数比对：不拿裸 MetadataToken 当主键（跨程序集/泛型成员 token 不同编号空间）。
        private static bool Same(MethodBase a, MethodBase b)
        {
            return a != null && b != null && a.Name == b.Name && a.DeclaringType == b.DeclaringType
                && a.GetParameters().Length == b.GetParameters().Length;
        }

        private static Dictionary<short, OpCode> opcodeMap;

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            try
            {
                Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    map[op.Value] = op;
                }
                opcodeMap = map;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                opcodeMap = null;
            }
            return opcodeMap;
        }

        // 实例靶：必须用 __instance。__state=true 表示本次是命中短路，Postfix 一个字都不写。
        // Priority.Last：若别的 Prefix 已短路，本 Prefix 根本不会运行，Postfix 因此不会把别人的结果当自己的缓存写入。
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Frame __instance, ref string __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (cache == null || __instance == null || baseInspect == null || stateFactory == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThingOwner container = __instance.resourceContainer;
                if (container == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 原版此处会 NRE，memo 不介入
                BuildableDef entityDef = __instance.def != null ? __instance.def.entityDefToBuild : null;
                ThingDef stuff = __instance.Stuff;
                List<ThingDefCountClass> cost = CostListCalculator.CostListAdjusted(entityDef, stuff, true);
                if (cost == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 原版随后会 NRE，memo 不介入
                string baseText = baseInspect(__instance);
                float workLeft = __instance.WorkLeft; // Frame.WorkLeft 现版签名为 R4（float）= WorkToBuild - workDone，逐位保留不舍入
                ThingStyleDef styleDef = __instance.StyleDef;
                object category = styleDef != null ? styleDef.Category : null;
                object precept = __instance.StyleSourcePrecept;
                object language = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;

                CachedState st = cache.GetValue(__instance, stateFactory);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = cost.Count;
                if (st.TextValid && st.EntryCount == count
                    && string.Equals(st.BaseText, baseText, StringComparison.Ordinal)
                    && ReferenceEquals(st.EntityDef, entityDef)
                    && ReferenceEquals(st.Stuff, stuff)
                    && st.WorkLeft == workLeft
                    && ReferenceEquals(st.StyleCategory, category)
                    && ReferenceEquals(st.StylePrecept, precept)
                    && ReferenceEquals(st.Language, language)
                    && st.DevMode == devMode)
                {
                    bool same = true;
                    for (int i = 0; i < count; i++)
                    {
                        ThingDefCountClass entry = cost[i];
                        if (!ReferenceEquals(entry.thingDef, st.EntryDefs[i])
                            || entry.count != st.EntryCounts[i]
                            || container.TotalStackCountOfDef(entry.thingDef) != st.EntryStacks[i])
                        {
                            same = false;
                            break;
                        }
                    }
                    if (same)
                    {
                        __result = st.Text;
                        __state = true;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                Capture(st, baseText, entityDef, stuff, workLeft, category, precept, language, devMode, cost, container);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static void Capture(CachedState st, string baseText, BuildableDef entityDef, ThingDef stuff, float workLeft,
            object category, object precept, object language, bool devMode, List<ThingDefCountClass> cost, ThingOwner container)
        {
            int count = cost.Count;
            if (st.EntryDefs == null || st.EntryDefs.Length < count)
            {
                int capacity = count < 4 ? 4 : count;
                st.EntryDefs = new ThingDef[capacity];
                st.EntryCounts = new int[capacity];
                st.EntryStacks = new int[capacity];
            }
            for (int i = 0; i < count; i++)
            {
                ThingDefCountClass entry = cost[i];
                st.EntryDefs[i] = entry.thingDef;
                st.EntryCounts[i] = entry.count;
                st.EntryStacks[i] = container.TotalStackCountOfDef(entry.thingDef);
            }
            st.EntryCount = count;
            st.BaseText = baseText;
            st.EntityDef = entityDef;
            st.Stuff = stuff;
            st.WorkLeft = workLeft;
            st.StyleCategory = category;
            st.StylePrecept = precept;
            st.Language = language;
            st.DevMode = devMode;
            st.TextValid = false;
            st.Pending = true;
        }

        private static void Postfix(Frame __instance, string __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state) return; // 命中路径：一个字都不写
            if (State == null || !State.Active) return;
            try
            {
                if (cache == null || __instance == null || __result == null) return;
                CachedState st;
                if (!cache.TryGetValue(__instance, out st) || st == null || !st.Pending) return;
                st.Pending = false;
                st.Text = __result;
                st.TextValid = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9134", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9134 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
