// ============================================================================
// G9159 · 骑乘商队图标提示文本的跨帧缓存
//
// 频率：高（商队界面每帧经 DoExtraIcons 取图标提示文本）
// 手法：严格有界缓存与版本戳记忆化（ConditionalWeakTable 按 pawn 键、版本戳短路 + Postfix 联动刷新）
//
// 原方法：无分支直译——每次调用都新建 StringBuilder、一次 Translate（字典查找）、
//   两次空 AppendLine、一次插值 AppendLine（LabelCap 取值 + ToStringPercent 格式化
//   + 插值处理器分配），再 ToString() 拼整串。全部是热点帧的真实分配。
//
// 失效源（原方法读到的全部状态，逐条对应版本戳分量）：
//   1. pawn.GetStatValue(CaravanRidingSpeedFactor) 的 float 结果（决定 ToStringPercent 输出）；
//   2. StatDefOf.CaravanRidingSpeedFactor 字段当前引用的 StatDef 本体（决定 LabelCap 来源 def）；
//   3. LanguageDatabase.activeLanguage 引用（Translate 与 LabelCap 解析的唯一语言决定源）；
//   4. Prefs.DevMode（Translate 的伪翻译分支）。
//   任一分量变化 => 旁路重建（不返回旧串）。
//
// 版本戳取 float 原值全等（不取显示阶跃）：任一 bit 变化都触发重建。
//
// 缓存形态：ConditionalWeakTable<Pawn, CachedState> 每 pawn 至多一份；
//   命中时直接回填上一次的原生结果串，零翻译、零格式化、零拼接；
//   未命中时 Prefix 记下待重建标记并放行原体，Postfix 用原体返回值刷新缓存。
//   键比较全部用原值与引用相等，不做字符串比较。
//
// 【严格等价性要点】
//   像素渲染：图标提示取到的仍是同一串，换行形态（两处空行）完全不变。
//   RNG：原方法及其被调方不触碰 Rand，本模块也不使用任何随机数。
//   线程时序：只在 UI 主线程取值，无锁、无异步、无线程切换。
//   对象生命周期：ConditionalWeakTable 键为弱引用、值随 pawn 回收，
//     1:1 随 Pawn 实例存活，不延长宿主寿命。
//   存档序列化：不写宿主任何字段、不新增可序列化类型，不参与存档。
//   内存有界：每 pawn 一份缓存，条目数随存活 pawn 数，不随帧数增长。
//
// 【安全阀】Prefix 全程 try/catch，任何异常 return true 交还原生执行；
//   Postfix 失败只记计数不改结果；pawn 为 null 时 memo 不介入（原版此处 NRE，行为不变）。
//   补丁优先级为 Last：若别的 Prefix 已短路，本 Prefix 不会运行，
//   Postfix 因此不会把别人的结果写进自己的缓存。
//
// 【安装形态】显式 Install(Harmony) 手动 Patch（带 [HarmonyPriority] 而无 [HarmonyPatch] 目标时，
//   框架会抛 Patching exception in method null，故走 Install 分支）。
//
// 静态目标方法：必须用 __0 绑首参（不按形参名假定）；
//   __state=true 表示本次是命中短路，Postfix 一个字都不写。
//
// Validate 的锚点（与代码内断言一致）：目标为静态、单形参 Pawn、返回 string；
//   statDef 字段为静态 StatDef；Prefix 绑定 __0:Pawn、ref __result:string、out __state:bool；
//   目标方法体 0 分支、GetStatValue=1、Translate=1、LabelCap=1、ToStringPercent=1、
//   AppendLine=3、无自调用；操作码表取运行时权威 OpCodes 反射生成。
//
// ContractId 与 ContractDescription 见下方常量；Slot 为本模块在探针表中的槽位号。
// 版本戳只比较原值与引用，不依赖任何字符串内容，语言切换与 DevMode 切换均会即时失效。
//
// 本文件所有锚点均为当前安装版本的实测值；版本升级后由 Validate 报出漂移。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9159", "骑乘商队图标提示文本的跨帧缓存", 2, HostGen.V17)]
    public static class G9159
    {
        public static ModuleState State;
        private const int Slot = 591;

        public const string ContractId = "G9159.CaravanRideableUtility.IconTipMemo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.Planet.CaravanRideableUtility::GetIconTooltipText(Verse.Pawn)@0x0600E27A" +
            "（public static、1 形参 Pawn、返回 string、codeSize 126、41 指令、无分支）。原版每帧为每个 pawn 重建整串图标提示：新建 StringBuilder、" +
            "一次 RideableAnimalTip 翻译、两处空行、一次插值行（LabelCap + ToStringPercent）。本模块以 ConditionalWeakTable 按 pawn 存一份" +
            "（原生结果串快照 + statValue 原值 + StatDef 引用 + activeLanguage 引用 + DevMode）做版本戳比对：命中直接回填上一次的原生结果串" +
            "（零翻译、零格式化、零拼接），任一分量变化即回退原生重建、由 Postfix 刷新缓存。严格等价依据：命中串即原生串本身且 string 不可变；" +
            "失效源覆盖该方法读到的全部状态。安全阀：Prefix try/catch 后 return true。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;

        // 1:1 随 Pawn 实例存活，键弱引用、值随 pawn 回收（有界：每 pawn 至多一份）。
        private static ConditionalWeakTable<Pawn, CachedState> cache;
        private static ConditionalWeakTable<Pawn, CachedState>.CreateValueCallback stateFactory;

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
            public float StatValue;
            public StatDef StatDefRef;
            public object Language;
            public bool DevMode;
        }

        private static CachedState CreateState(Pawn pawn)
        {
            return new CachedState();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cache = new ConditionalWeakTable<Pawn, CachedState>();
                stateFactory = CreateState;
                targetMethod = AccessTools.Method(typeof(RimWorld.Planet.CaravanRideableUtility), "GetIconTooltipText",
                    new[] { typeof(Pawn) });
                prefixMethod = typeof(G9159).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9159).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9159", e);
                // 解析失败保持为空，由 Validate() 逐条报出原因（fail-closed）。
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
                return "G9159 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9159 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(RimWorld.Planet.CaravanRideableUtility))
                return "G9159 目标方法宿主类型不符";
            if (!targetMethod.IsStatic)
                return "G9159 目标方法为实例，与静态目标方法设计不符";
            if (targetMethod.ReturnType != typeof(string))
                return "G9159 目标方法返回类型不是 string";
            ParameterInfo[] targetParams = targetMethod.GetParameters();
            if (targetParams.Length != 1 || targetParams[0].ParameterType != typeof(Pawn))
                return "G9159 目标方法形参不是单个 Pawn";
            FieldInfo statDefField = typeof(StatDefOf).GetField("CaravanRidingSpeedFactor",
                BindingFlags.Public | BindingFlags.Static);
            if (statDefField == null || !statDefField.IsStatic || statDefField.FieldType != typeof(StatDef))
                return "G9159 StatDefOf.CaravanRidingSpeedFactor 字段锚点异常";
            if (prefixMethod == null || postfixMethod == null)
                return "G9159 补丁方法签名异常";

            bool hasPawnParam = false;
            bool hasResultParam = false;
            bool hasStateParam = false;
            foreach (ParameterInfo p in prefixMethod.GetParameters())
            {
                if (p.Name == "__0" && p.ParameterType == typeof(Pawn)) hasPawnParam = true;
                if (p.Name == "__result" && p.ParameterType == typeof(string).MakeByRefType()) hasResultParam = true;
                if (p.Name == "__state" && p.ParameterType == typeof(bool).MakeByRefType()) hasStateParam = true;
            }
            if (!hasPawnParam || !hasResultParam || !hasStateParam)
                return "G9159 Prefix 形参绑定异常（须 __0:Pawn 与 ref __result:string 与 out __state:bool）";

            byte[] il = null;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body != null) il = body.GetILAsByteArray();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9159", e);
                il = null;
            }
            if (il == null)
                return "G9159 目标方法 IL 不可读";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null)
                return "G9159 运行时操作码表不可用";

            int statCalls = 0;
            int translateCalls = 0;
            int labelCalls = 0;
            int percentCalls = 0;
            int appendLineCalls = 0;
            int selfCalls = 0;
            int branchCount = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length)
                    return "G9159 目标方法 IL 尾部截断";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op))
                    return "G9159 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
                if (op.OperandType == OperandType.ShortInlineBrTarget
                    || op.OperandType == OperandType.InlineBrTarget
                    || op.OperandType == OperandType.InlineSwitch)
                {
                    branchCount++;
                }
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
                        if (operandStart + 4 > il.Length) return "G9159 目标方法 IL 操作数越界";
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
                    return "G9159 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9159", e); callee = null; }
                    if (callee != null && callee.DeclaringType != null)
                    {
                        if (callee.Name == "GetStatValue") statCalls++;
                        else if (callee.Name == "Translate" && callee.DeclaringType.Name == "Translator") translateCalls++;
                        else if (callee.Name == "get_LabelCap") labelCalls++;
                        else if (callee.Name == "ToStringPercent") percentCalls++;
                        else if (callee.Name == "AppendLine" && callee.DeclaringType == typeof(StringBuilder)) appendLineCalls++;
                        else if (callee.Name == "GetIconTooltipText"
                            && callee.DeclaringType == typeof(RimWorld.Planet.CaravanRideableUtility)) selfCalls++;
                    }
                }
                pos = operandStart + size;
            }
            if (branchCount != 0)
                return "G9159 目标方法出现分支（" + branchCount + "，期望 0，方法体结构已漂移）";
            if (statCalls != 1)
                return "G9159 目标方法 GetStatValue 调用数异常（" + statCalls + "，期望 1）";
            if (translateCalls != 1)
                return "G9159 目标方法 Translate 调用数异常（" + translateCalls + "，期望 1）";
            if (labelCalls != 1)
                return "G9159 目标方法 LabelCap 取值点数异常（" + labelCalls + "，期望 1）";
            if (percentCalls != 1)
                return "G9159 目标方法 ToStringPercent 调用数异常（" + percentCalls + "，期望 1）";
            if (appendLineCalls != 3)
                return "G9159 目标方法 AppendLine 调用数异常（" + appendLineCalls + "，期望 3）";
            if (selfCalls != 0)
                return "G9159 目标方法出现自调用（递归风险）";
            return null;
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
                Probe.ReportException(Slot, "G9159", e);
                opcodeMap = null;
            }
            return opcodeMap;
        }

        // 静态目标方法：必须用 __0 绑首参（不按形参名假定）。__state=true 表示本次是命中短路，Postfix 一个字都不写。
        // Priority.Last：若别的 Prefix 已短路，本 Prefix 根本不会运行，Postfix 因此不会把别人的结果当自己的缓存写入。
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Pawn __0, ref string __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (cache == null || __0 == null || stateFactory == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // pawn 为 null 时原版 NRE，memo 不介入
                float statValue = __0.GetStatValue(StatDefOf.CaravanRidingSpeedFactor);
                StatDef statDef = StatDefOf.CaravanRidingSpeedFactor;
                object language = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;

                CachedState st = cache.GetValue(__0, stateFactory);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (st.TextValid
                    && st.StatValue == statValue
                    && ReferenceEquals(st.StatDefRef, statDef)
                    && ReferenceEquals(st.Language, language)
                    && st.DevMode == devMode)
                {
                    __result = st.Text;
                    __state = true;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                st.StatValue = statValue;
                st.StatDefRef = statDef;
                st.Language = language;
                st.DevMode = devMode;
                st.TextValid = false;
                st.Pending = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9159", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static void Postfix(Pawn __0, string __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state) return; // 命中路径：一个字都不写
            if (State == null || !State.Active) return;
            try
            {
                if (cache == null || __0 == null || __result == null) return;
                CachedState st;
                if (!cache.TryGetValue(__0, out st) || st == null || !st.Pending) return;
                st.Pending = false;
                st.Text = __result;
                st.TextValid = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9159", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9159 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
