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
    [LeanModule("G9261", "低功率检视文本三态缓存", 2, HostGen.V17)]
    public static class G9261
    {
        public static ModuleState State;
        private const int Slot = 796;
        public const string ContractId = "G9261.CompLowPowerInSpace.InspectString.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompLowPowerInSpace::CompInspectStringExtra@0x06007AB6；命中后直接返回按 Off/lowPowerMode 三态预计算的终串，消除每次检视的 3 次翻译、3 次隐式转换、CapitalizeFirst 与拼串构建；键含电源状态、低功率标志、当前语言对象与 DevMode，任一翻转即重算；PowerTrader 为 null 时回落原版；异常一律回落原版执行；仅检视时按需触发，不入存档。";

        private static MethodInfo targetMethod;
        private static MethodInfo powerTraderGetter;
        private static FieldInfo lowPowerField;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private sealed class State3
        {
            public string Text;
            public byte Mode;
            public object Lang;
            public bool Dev;
        }

        private static readonly ConditionalWeakTable<CompLowPowerInSpace, State3> Table =
            new ConditionalWeakTable<CompLowPowerInSpace, State3>();

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Type host = typeof(CompLowPowerInSpace);
                targetMethod = host.GetMethod("CompInspectStringExtra", flags, null, Type.EmptyTypes, null);
                powerTraderGetter = host.GetMethod("get_PowerTrader", flags, null, Type.EmptyTypes, null);
                lowPowerField = host.GetField("lowPowerMode", flags);
                resolved = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9261", e);
                // 解析失败保持未 resolved，Validate 将逐项报告具体缺失成员。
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
            if (harmony == null || targetMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(typeof(G9261), "Prefix"));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9261 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9261 目标方法CompInspectStringExtra缺失";
            if (targetMethod.IsStatic)
                return "G9261 目标方法应为实例方法但实测为静态";
            if (targetMethod.ReturnType != typeof(string))
                return "G9261 目标方法返回值应为string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9261 目标方法应无形参";
            if (powerTraderGetter == null)
                return "G9261 私有属性getter get_PowerTrader缺失";
            if (powerTraderGetter.IsStatic)
                return "G9261 get_PowerTrader应为实例成员但实测为静态";
            if (powerTraderGetter.ReturnType != typeof(CompPowerTrader))
                return "G9261 get_PowerTrader返回值应为CompPowerTrader";
            if (lowPowerField == null)
                return "G9261 私有字段lowPowerMode缺失";
            if (lowPowerField.IsStatic)
                return "G9261 lowPowerMode应为实例字段但实测为静态";
            if (lowPowerField.FieldType != typeof(bool))
                return "G9261 lowPowerMode应为bool字段";
            MethodInfo mPre = typeof(G9261).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null || mPre.ReturnType != typeof(bool))
                return "G9261 Prefix签名异常";
            ParameterInfo[] ps = mPre.GetParameters();
            if (ps.Length != 2)
                return "G9261 Prefix形参个数应为2";
            if (ps[0].Name != "__instance" || ps[0].ParameterType != typeof(CompLowPowerInSpace))
                return "G9261 Prefix首参应为__instance且类型为CompLowPowerInSpace";
            if (ps[1].Name != "__result" || !ps[1].ParameterType.IsByRef || ps[1].ParameterType.GetElementType() != typeof(string))
                return "G9261 Prefix次参应为ref string __result";
            // 文件内独立 IL 解码锚（不经 S062IlScan）：现场从方法体解码计数 Translate
            // 调用，与帮助类计数互比对；任一失配返回失败串，整模块不挂载（fail-closed）。
            string ilBad = CheckKeyCallIlAnchor();
            if (ilBad != null) return ilBad;
            return null;
        }

        // 独立 IL 解码锚：用运行时 OpCodes 表逐指令走步（双字节前缀重查表、InlineSwitch
        // 按跳转数动态步长、ceq 双字节自证），统计对 Translate 的调用数；消费字节须恰等于
        // IL 总长，且与 S062IlScan 同名计数互比对、与实测期望 4 一致；任一失配返回失败串
        // （fail-closed）。调用身份按 ResolveMethod 解析后的名字比对，不拿裸 MetadataToken 当主键
        // （跨表编号空间不同，token 不可当主键）。
        private static string CheckKeyCallIlAnchor()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9261", e); return "G9261 目标方法 IL 不可读（GetMethodBody 异常）"; }
            if (body == null) return "G9261 目标方法 IL 不可读（无方法体）";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9261", e); return "G9261 目标方法 IL 不可读（GetILAsByteArray 异常）"; }
            if (il == null || il.Length == 0) return "G9261 目标方法 IL 为空";

            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                map[oc.Value] = oc;
            }
            OpCode probe;
            if (!map.TryGetValue(OpCodes.Nop.Value, out probe) || probe.OperandType != OperandType.InlineNone)
                return "G9261 运行时操作码表不可用（Nop 自证失败）";
            if (!map.TryGetValue(OpCodes.Call.Value, out probe) || probe.OperandType != OperandType.InlineMethod
                || !map.TryGetValue(OpCodes.Ceq.Value, out probe) || probe.Size != 2)
                return "G9261 运行时操作码表不可用（Call/Ceq 自证失败）";

            int keyCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length) return "G9261 目标方法 IL 尾部截断（双字节前缀无第二字节）";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9261 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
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
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (operandStart + 4 > il.Length) return "G9261 目标方法 IL 跳转表越界";
                        int caseCount = BitConverter.ToInt32(il, operandStart);
                        if (caseCount < 0) return "G9261 目标方法 IL 跳转表计数为负";
                        size = 4 + 4 * caseCount;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length) return "G9261 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9261", e); callee = null; }
                    if (callee != null && callee.Name == "Translate")
                        keyCalls++;
                }
                pos = operandStart + size;
            }
            if (pos != il.Length)
                return "G9261 目标方法 IL 解码未守恒（消费 " + pos + " / 总长 " + il.Length + "）";
            if (keyCalls != 4)
                return "G9261 目标方法 Translate 调用数=" + keyCalls + "，要求 4（IL 实测）";
            int helperCalls = S062IlScan.CountCall(targetMethod, "Translate", null);
            if (helperCalls != keyCalls)
                return "G9261 目标方法 IL 双解码计数不一致（文件内=" + keyCalls + "，IlScan=" + helperCalls + "）";
            return null;
        }

        private static bool Prefix(CompLowPowerInSpace __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Resolve();
                if (powerTraderGetter == null || lowPowerField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object traderObj = powerTraderGetter.Invoke(__instance, null);
                if (traderObj == null)
                {
                    // 与原版一致回落：原版在此后对 null 调用 get_Off 即抛空引用，不得在此先解引用。
                    guardedFallbacks++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }
                CompPowerTrader trader = traderObj as CompPowerTrader;
                if (trader == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                byte mode;
                if (trader.Off)
                {
                    mode = 0;
                }
                else
                {
                    object lv = lowPowerField.GetValue(__instance);
                    bool low = lv is bool && (bool)lv;
                    mode = low ? (byte)1 : (byte)2;
                }
                object lang = LanguageDatabase.activeLanguage;
                bool dev = Prefs.DevMode;
                State3 st;
                if (Table.TryGetValue(__instance, out st) && st.Mode == mode && st.Dev == dev
                    && object.ReferenceEquals(st.Lang, lang) && st.Text != null)
                {
                    __result = st.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }
                string modeKey = mode == 0 ? "PowerConsumptionOff" : (mode == 1 ? "PowerConsumptionLow" : "PowerConsumptionHigh");
                string modeText = Translator.Translate(modeKey);
                string labelText = Translator.Translate("PowerConsumptionMode");
                string built = labelText + ": " + GenText.CapitalizeFirst(modeText);
                st = Table.GetOrCreateValue(__instance);
                st.Text = built;
                st.Mode = mode;
                st.Lang = lang;
                st.Dev = dev;
                __result = built;
                misses++;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9261", e);
                guardedFallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9261 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks;
        }
    }
}
