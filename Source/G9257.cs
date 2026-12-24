// ============================================================================
// G9257 · 设施在用功率检视串按三态缓存（CompFacilityInUse.CompInspectStringExtra）


// 频率：ON_DEMAND（检视面板读检视串时调用）；簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING
//


//   （签名字节 20 00 0E = HASTHIS、0 参、STRING），方法体全指令解码 consumed=149/149。
//   方法体逻辑逐字：

//     否则 operatingAtHighPower 为真 => 文本 = "PowerConsumptionHigh".Translate()
//     否则                        => 文本 = "PowerConsumptionLow".Translate()
//     返回 = 插值串：Translate("PowerConsumptionMode") + ": " + GenText.CapitalizeFirst(文本)
//   其中 operatingAtHighPower 是 private bool 实例字段（FieldList 实读，fdPrivate），只能走
//   已解析的 FieldInfo.GetValue 读取；get_PowerTrader 是 public 实例属性（intPowerTrader
//   私有缓存字段惰性 GetComp<CompPowerTrader>()，无此组件时可返回 null）。
//   ★ 本方法体没有任何基类 CompInspectStringExtra 调用（解码全程零命中，Validate 设负锚点）：

//     无须为命中路径额外调用 base，也不存在可单独缓存的 base 段。
//

//   Prefix 以 ConditionalWeakTable 按实例缓存三态终串（Off/High/Low 各一份完整串数组）：
//   键面 = PowerTrader 是否为 null（null 整面放行原版，键构造先于 Off 解引用判空）、
//   PowerTrader.Off、operatingAtHighPower 反射读数、LanguageDatabase.activeLanguage 对象

//   按原版同一构造顺序重算三态：每态 = "PowerConsumptionMode".Translate().ToString() + ": "

//   构造期每语言版本至多调用 CapitalizeFirst 三次（与既有 G502 的记忆化是被调关系，
//   无共同补丁目标冲突，本条不重复计其收益）。无 Rand、无存档写入、无宿主字段写入；
//   检视串为 ON_DEMAND 主线程调用面，故缓存表不加锁（G9258 同类先例）。
//
// 【安全阀】Prefix 全程 try/catch：任何异常计数后 return true 交还原生执行。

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
    [LeanModule("G9257", "设施在用功率检视串三态缓存", 2, HostGen.V17)]
    public static class G9257
    {
        public static ModuleState State;
        private const int Slot = 795;
        public const string ContractId = "G9257.CompFacilityInUse.InspectStringMemo.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompFacilityInUse::CompInspectStringExtra。"
            + "原版每次检视都新建插值构建器并重算 PowerConsumptionMode 与三态键之一的 Translate 加 CapitalizeFirst。"
            + "本模块以 ConditionalWeakTable 按实例缓存三态终串（Off/High/Low 各一份完整串）："
            + "命中回填并跳过原体；未命中（含语言或 DevMode 切换后首次）按原版同一构造顺序重算三态各一次后回填。"
            + "PowerTrader 为 null 时整面放行原版。安全阀：全程 try/catch 异常一律回落原生；"
            + "Validate 以宿主 IL 结构锚点 fail-closed 守住原版形状（实测方法体无基类调用，三态终串即完整结果）。";

        private static MethodInfo targetMethod;
        private static FieldInfo highPowerField;
        private static FieldInfo langField;
        private static bool resolved;

        private static ConditionalWeakTable<CompFacilityInUse, CachedState> cache;

        private static long hits;
        private static long rebuilds;
        private static long passthroughs;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public string[] Three;
            public object LangRef;
            public bool DevMode;
            public bool Valid;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompFacilityInUse), "CompInspectStringExtra", Type.EmptyTypes, null);
                highPowerField = AccessTools.Field(typeof(CompFacilityInUse), "operatingAtHighPower");
                langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                cache = new ConditionalWeakTable<CompFacilityInUse, CachedState>();
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9257", e);
                targetMethod = null;
                highPowerField = null;
                langField = null;
                cache = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9257 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9257 目标方法缺失：RimWorld.CompFacilityInUse::CompInspectStringExtra()";
            if (targetMethod.IsStatic)
                return "G9257 目标方法应为实例方法（补丁须用 __instance，不得按静态靶绑序位参数）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9257 目标方法返回类型不是 string（实读=" + targetMethod.ReturnType.Name + "）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9257 目标方法应无参数（实读形参数=" + targetMethod.GetParameters().Length + "）";
            if (targetMethod.DeclaringType != typeof(CompFacilityInUse))
                return "G9257 目标方法声明类型漂移（实读=" + targetMethod.DeclaringType + "）";

            if (highPowerField == null || highPowerField.IsStatic)
                return "G9257 operatingAtHighPower 字段缺失或为静态（高功率位读取点失效）";
            if (highPowerField.FieldType != typeof(bool))
                return "G9257 operatingAtHighPower 字段类型漂移（要求 bool，实读=" + highPowerField.FieldType.Name + "）";
            if (highPowerField.DeclaringType != typeof(CompFacilityInUse))
                return "G9257 operatingAtHighPower 声明类型漂移（要求 CompFacilityInUse）";

            if (langField == null || !langField.IsStatic)
                return "G9257 LanguageDatabase.activeLanguage 字段缺失或非静态（语言键读取点失效）";

            PropertyInfo powerTraderProp = typeof(CompFacilityInUse).GetProperty("PowerTrader", BindingFlags.Instance | BindingFlags.Public);
            if (powerTraderProp == null || powerTraderProp.PropertyType != typeof(CompPowerTrader))
                return "G9257 PowerTrader 属性缺失或类型漂移（要求 RimWorld.CompPowerTrader）";
            MethodInfo getTrader = powerTraderProp.GetGetMethod();
            if (getTrader == null || getTrader.IsStatic)
                return "G9257 PowerTrader 应为 public 实例属性（getter 缺失或为静态）";
            PropertyInfo offProp = typeof(CompPowerTrader).GetProperty("Off", BindingFlags.Instance | BindingFlags.Public);
            if (offProp == null || offProp.PropertyType != typeof(bool))
                return "G9257 CompPowerTrader.Off 属性缺失或类型漂移（要求 bool）";
            MethodInfo getOff = offProp.GetGetMethod();
            if (getOff == null || getOff.IsStatic)
                return "G9257 CompPowerTrader.Off 应为 public 实例属性（getter 缺失或为静态）";

            MethodInfo pre = typeof(G9257).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9257 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9257 Prefix 返回类型须为 bool（实读=" + pre.ReturnType.Name + "）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2)
                return "G9257 Prefix 形参数须为 2（实读=" + pp.Length + "）：实例靶须 (__instance, ref __result)";
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(CompFacilityInUse))
                return "G9257 Prefix 第 1 参须逐字为 CompFacilityInUse __instance（实例方法补丁注入名）";
            if (pp[1].Name != "__result" || !pp[1].ParameterType.IsByRef
                || pp[1].ParameterType.GetElementType() != typeof(string))
                return "G9257 Prefix 第 2 参须逐字为 ref string __result";

            // 锚点全部由当前宿主方法体实算，只判结构等价（Count 返回 -1 = 方法体不可读，绝不静默当 0）。
            int highReads = S062IlScan.CountField(targetMethod, "operatingAtHighPower", "CompFacilityInUse");
            if (highReads != 1)
                return "G9257 锚点失败：operatingAtHighPower 读取=" + highReads + "，要求 1（高低态来源变了）";

            int traderCalls = S062IlScan.CountCall(targetMethod, "get_PowerTrader", "CompFacilityInUse");
            if (traderCalls != 1)
                return "G9257 锚点失败：get_PowerTrader 调用=" + traderCalls + "，要求 1（功率来源变了）";

            int offCalls = S062IlScan.CountCall(targetMethod, "get_Off", "CompPowerTrader");
            if (offCalls != 1)
                return "G9257 锚点失败：CompPowerTrader.get_Off 调用=" + offCalls + "，要求 1（关机态来源变了）";

            int translateCalls = S062IlScan.CountCall(targetMethod, "Translate", null);
            if (translateCalls != 4)
                return "G9257 锚点失败：Translate 调用=" + translateCalls + "，要求 4（模式键加三态键，译文路径变了）";

            int implicitCalls = S062IlScan.CountCall(targetMethod, "op_Implicit", "TaggedString");
            if (implicitCalls != 3)
                return "G9257 锚点失败：TaggedString.op_Implicit 调用=" + implicitCalls + "，要求 3（三态文本转 string 路径变了）";

            int capCalls = S062IlScan.CountCall(targetMethod, "CapitalizeFirst", "GenText");
            if (capCalls != 1)
                return "G9257 锚点失败：GenText.CapitalizeFirst 调用=" + capCalls + "，要求 1（终态大小写路径变了）";

            int sbCtors = S062IlScan.CountCall(targetMethod, ".ctor", "StringBuilder");
            if (sbCtors != 1)
                return "G9257 锚点失败：StringBuilder 构造=" + sbCtors + "，要求 1（成本路径变了）";

            string[] keys = new string[] { "PowerConsumptionOff", "PowerConsumptionHigh", "PowerConsumptionLow", "PowerConsumptionMode", ": " };
            for (int i = 0; i < keys.Length; i++)
            {
                int n = S062IlScan.CountLdstr(targetMethod, keys[i]);
                if (n != 1)
                    return "G9257 锚点失败：ldstr [" + keys[i] + "]=" + n + "，要求 1（译文键或拼接字面量变了）";
            }

            // 负锚点：当前宿主方法体零基类调用；一旦宿主加入基类文本段，本模块三态缓存即不再完整，整模块不挂。
            int baseCalls = S062IlScan.CountCall(targetMethod, "CompInspectStringExtra", null);
            if (baseCalls != 0)
                return "G9257 锚点失败：基类 CompInspectStringExtra 调用=" + baseCalls + "，要求 0（方法结构漂移，基类文本段出现了）";

            if (cache == null)
                return "G9257 缓存表未建成（ConditionalWeakTable 解析失败）";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != typeof(CompFacilityInUse))
                return "G9257 锚点失败：Targets() 须恰为 1 个且声明类型为 CompFacilityInUse";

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
        // （跨表编号空间不同，见主记忆 C2 同族形态）。
        private static string CheckKeyCallIlAnchor()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9257", e); return "G9257 目标方法 IL 不可读（GetMethodBody 异常）"; }
            if (body == null) return "G9257 目标方法 IL 不可读（无方法体）";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9257", e); return "G9257 目标方法 IL 不可读（GetILAsByteArray 异常）"; }
            if (il == null || il.Length == 0) return "G9257 目标方法 IL 为空";

            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                map[oc.Value] = oc;
            }
            OpCode probe;
            if (!map.TryGetValue(OpCodes.Nop.Value, out probe) || probe.OperandType != OperandType.InlineNone)
                return "G9257 运行时操作码表不可用（Nop 自证失败）";
            if (!map.TryGetValue(OpCodes.Call.Value, out probe) || probe.OperandType != OperandType.InlineMethod
                || !map.TryGetValue(OpCodes.Ceq.Value, out probe) || probe.Size != 2)
                return "G9257 运行时操作码表不可用（Call/Ceq 自证失败）";

            int keyCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length) return "G9257 目标方法 IL 尾部截断（双字节前缀无第二字节）";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9257 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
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
                        if (operandStart + 4 > il.Length) return "G9257 目标方法 IL 跳转表越界";
                        int caseCount = BitConverter.ToInt32(il, operandStart);
                        if (caseCount < 0) return "G9257 目标方法 IL 跳转表计数为负";
                        size = 4 + 4 * caseCount;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length) return "G9257 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9257", e); callee = null; }
                    if (callee != null && callee.Name == "Translate")
                        keyCalls++;
                }
                pos = operandStart + size;
            }
            if (pos != il.Length)
                return "G9257 目标方法 IL 解码未守恒（消费 " + pos + " / 总长 " + il.Length + "）";
            if (keyCalls != 4)
                return "G9257 目标方法 Translate 调用数=" + keyCalls + "，要求 4（宿主 IL 实测）";
            int helperCalls = S062IlScan.CountCall(targetMethod, "Translate", null);
            if (helperCalls != keyCalls)
                return "G9257 目标方法 IL 双解码计数不一致（文件内=" + keyCalls + "，IlScan=" + helperCalls + "）";
            return null;
        }
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo pre = typeof(G9257).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (targetMethod == null || pre == null || harmony == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        
        // 顺序与原版一致：先取 PowerTrader 并判空（null 不解引用 Off），再判 Off，最后读高功率位。
        private static bool Prefix(CompFacilityInUse __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || targetMethod == null || highPowerField == null || cache == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }

                CompPowerTrader trader = __instance.PowerTrader;
                if (trader == null)
                {
                    // 无功率组件整面交还原版（原版在此形态下的行为本模块不猜测、不改写）。
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }

                int slot = trader.Off ? 0 : ((bool)highPowerField.GetValue(__instance) ? 1 : 2);
                object langRef = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;

                CachedState st = null;
                if (!cache.TryGetValue(__instance, out st) || st == null)
                {
                    st = new CachedState();
                    try { cache.Add(__instance, st); }
                    catch (Exception e)
                    {
                        Probe.ReportException(Slot, "G9257", e);
                        if (!cache.TryGetValue(__instance, out st) || st == null)
                        {
                            guardedFallbacks++;
                            return true;
                        }
                    }
                }

                if (st.Valid && st.Three != null && st.Three[slot] != null
                    && ReferenceEquals(st.LangRef, langRef) && st.DevMode == devMode)
                {
                    __result = st.Three[slot];
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                string[] three = BuildThree();
                st.Three = three;
                st.LangRef = langRef;
                st.DevMode = devMode;
                st.Valid = true;
                rebuilds++;
                __result = three[slot];
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9257", e);
                guardedFallbacks++;
                return true;
            }
        }

        // 按原版构造顺序重算三态终串：模式译文 ToString（与原版 AppendFormatted<TaggedString> 同语义），
        
        private static string[] BuildThree()
        {
            string mode = "PowerConsumptionMode".Translate().ToString();
            string offText = "PowerConsumptionOff".Translate();
            string highText = "PowerConsumptionHigh".Translate();
            string lowText = "PowerConsumptionLow".Translate();
            return new string[]
            {
                mode + ": " + GenText.CapitalizeFirst(offText),
                mode + ": " + GenText.CapitalizeFirst(highText),
                mode + ": " + GenText.CapitalizeFirst(lowText)
            };
        }

        public static string Report()
        {
            return "G9257 hits=" + hits + " rebuilds=" + rebuilds + " passthroughs=" + passthroughs + " fallbacks=" + guardedFallbacks;
        }
    }
}
