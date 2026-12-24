// ============================================================================
// G9258 · 地板蚀刻检视串按（语言，朝向）缓存



// 频率：ON_DEMAND（检视面板读检视串时调用）；簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING
//

//   CompFloorEtching : CompFloorEtchingRambling，私有字段 Rot4 direction（实例）
//   CompFloorEtchingRambling：public bool deciphered、public TaggedString message
//   目标方法体（宿主实测，逐字）：








//   即：破译分支的输出只依赖三样东西——deciphered==true、direction（经 ToStringHuman）、
//   当前语言的译文（FloorEtchingsInspectorExit 的 Translate 与朝向译名都随语言走）。
//   方法体不读 DevMode / DebugSettings（全文实测确认），故 DevMode 不进本缓存键：
//   把它写进键只会白白多一次重建，不改变任何输出串。
//
// 【本模块做法】
//   Prefix 只接管破译分支：键（activeLanguage 对象身份， Rot4 值相等）命中时回填缓存串并

//   译文冒号朝向名，ToString 落串）本地重建一次、写缓存、回填同一串并 return false。
//   未破译时一律 return true 交还原版（else 分支含基类检视串链，整面不受本模块影响）。
//   缓存以 ConditionalWeakTable 按蚀刻实例弱引用存放（随实例回收）；无锁（检视串在主线程读）、
//   无 Rand、无存档写入、无宿主字段写入；实例方法是主线程 ON_DEMAND 调用面。
//
// 【严格等价依据】
//   命中回填的串就是本模块按原版构造顺序产出的串：空 StringBuilder 上 AppendLineIfNotEmpty
//   是 no-op（Length==0 不加换行），Append 的入参是同一 Translate 结果加冒号与同一
//   ToStringHuman 结果，与原版插值拼接逐字相同；__result 只在重建/命中时赋值。
//   失效面完整：语言对象切换（换语言必新 LoadedLanguage 实例）或朝向变化即键失配重建；
//   破译状态翻转由未破译放行覆盖（deciphered 变 true 后首次调用键为新状态、走重建）；

//   各一次、基类调用一次）守住方法形状，形状漂移即整模块不挂载、零风险放行原版。
//
// 【安全阀】Prefix 全程 try/catch：任何异常计数后 return true 交还原生执行。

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
    [LeanModule("G9258", "地板蚀刻检视串按语言与朝向缓存", 2, HostGen.V17)]
    public static class G9258
    {
        public static ModuleState State;
        private const int Slot = 677;
        public const string ContractId = "G9258.CompFloorEtching.InspectStringMemo.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.CompFloorEtching::CompInspectStringExtra。" +
            "原版破译分支每次新建 StringBuilder、AppendLineIfNotEmpty、Append 译文（FloorEtchingsInspectorExit）" +
            "加冒号加朝向译名（Rot4.ToStringHuman）、ToString 落串。本模块以（LanguageDatabase.activeLanguage 对象身份、" +
            "direction 的 Rot4 值）为键 ConditionalWeakTable 按实例缓存破译分支的完整串：命中回填并跳过原体，" +
            "未命中时按原版构造顺序本地重建一次后回填。未破译分支整面放行原版（含基类链）。" +
            "实测方法体不读 DevMode，DevMode 不进键。安全阀：全程 try/catch，异常一律回落原生；" +
            "Validate 以宿主 IL 结构锚点 fail-closed 守住原版形状。";

        private static MethodInfo targetMethod;
        private static FieldInfo decipheredField;
        private static FieldInfo directionField;
        private static MethodInfo toStringHumanMethod;
        private static FieldInfo langField;
        private static bool resolved;

        private static ConditionalWeakTable<CompFloorEtching, CachedState> cache;

        private static long hits;
        private static long rebuilds;
        private static long passthroughs;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public string Text;
            public object LangRef;
            public object Direction;
            public bool Valid;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompFloorEtching), "CompInspectStringExtra", Type.EmptyTypes, null);
                decipheredField = AccessTools.Field(typeof(CompFloorEtchingRambling), "deciphered");
                directionField = AccessTools.Field(typeof(CompFloorEtching), "direction");
                toStringHumanMethod = AccessTools.Method(typeof(Rot4), "ToStringHuman", Type.EmptyTypes, null);
                langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                cache = new ConditionalWeakTable<CompFloorEtching, CachedState>();
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9258", e);
                targetMethod = null;
                decipheredField = null;
                directionField = null;
                toStringHumanMethod = null;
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
                return "G9258 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9258 目标方法缺失：RimWorld.CompFloorEtching::CompInspectStringExtra()";
            if (targetMethod.IsStatic)
                return "G9258 目标方法应为实例方法（补丁须用 __instance）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9258 目标方法返回类型不是 string（实读=" + targetMethod.ReturnType.Name + "）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9258 目标方法应无参数（实读形参数=" + targetMethod.GetParameters().Length + "）";
            if (targetMethod.DeclaringType != typeof(CompFloorEtching))
                return "G9258 目标方法声明类型漂移（实读=" + targetMethod.DeclaringType + "）";

            if (decipheredField == null || decipheredField.IsStatic)
                return "G9258 deciphered 字段缺失或为静态（破译位读取点失效）";
            if (decipheredField.FieldType != typeof(bool))
                return "G9258 deciphered 字段类型漂移（要求 bool，实读=" + decipheredField.FieldType.Name + "）";
            if (decipheredField.DeclaringType != typeof(CompFloorEtchingRambling))
                return "G9258 deciphered 声明类型漂移（要求 CompFloorEtchingRambling）";

            if (directionField == null || directionField.IsStatic)
                return "G9258 direction 字段缺失或为静态（朝向读取点失效）";
            if (directionField.FieldType != typeof(Rot4))
                return "G9258 direction 字段类型漂移（要求 Verse.Rot4，实读=" + directionField.FieldType.Name + "）";
            if (directionField.DeclaringType != typeof(CompFloorEtching))
                return "G9258 direction 声明类型漂移（要求 CompFloorEtching）";

            if (toStringHumanMethod == null)
                return "G9258 Rot4.ToStringHuman() 方法缺失（朝向名读取点失效）";
            if (toStringHumanMethod.IsStatic)
                return "G9258 Rot4.ToStringHuman() 应为实例方法（值接收者）";
            if (toStringHumanMethod.ReturnType != typeof(string) || toStringHumanMethod.GetParameters().Length != 0)
                return "G9258 Rot4.ToStringHuman() 签名漂移（要求 0 参返回 string）";

            if (langField == null || !langField.IsStatic)
                return "G9258 LanguageDatabase.activeLanguage 字段缺失或非静态（语言键读取点失效）";

            MethodInfo pre = typeof(G9258).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9258 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9258 Prefix 返回类型须为 bool（实读=" + pre.ReturnType.Name + "）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2)
                return "G9258 Prefix 形参数须为 2（实读=" + pp.Length + "）：实例靶须 (__instance, ref __result)";
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(CompFloorEtching))
                return "G9258 Prefix 第 1 参须逐字为 CompFloorEtching __instance（实例方法补丁注入名）";
            if (pp[1].Name != "__result" || !pp[1].ParameterType.IsByRef
                || pp[1].ParameterType.GetElementType() != typeof(string))
                return "G9258 Prefix 第 2 参须逐字为 ref string __result";

            // 锚点全部由当前宿主方法体实算（S062IlScan 解码）：只判结构等价，不抄历史计数常量。
            int decReads = S062IlScan.CountField(targetMethod, "deciphered", "CompFloorEtchingRambling");
            int dirReads = S062IlScan.CountField(targetMethod, "direction", "CompFloorEtching");
            if (decReads < 0 || dirReads < 0)
                return "G9258 方法体不可读（IL 解码失败）";
            if (decReads < 1)
                return "G9258 锚点失败：deciphered 读取=" + decReads + "，要求 >=1（破译分支不存在了）";
            if (dirReads < 1)
                return "G9258 锚点失败：direction 读取=" + dirReads + "，要求 >=1（朝向名来源变了）";

            int ldstr = S062IlScan.CountLdstr(targetMethod, "FloorEtchingsInspectorExit");
            if (ldstr != 1)
                return "G9258 锚点失败：ldstr FloorEtchingsInspectorExit=" + ldstr + "，要求 1（译文键变了）";

            int toHuman = S062IlScan.CountCall(targetMethod, "ToStringHuman", "Rot4");
            if (toHuman != 1)
                return "G9258 锚点失败：Rot4.ToStringHuman 调用=" + toHuman + "，要求 1（朝向名来源变了）";

            int translate = S062IlScan.CountCall(targetMethod, "Translate", null);
            if (translate != 1)
                return "G9258 锚点失败：Translate 调用=" + translate + "，要求 1（译文路径变了）";

            int appendLine = S062IlScan.CountCall(targetMethod, "AppendLineIfNotEmpty", null);
            if (appendLine != 1)
                return "G9258 锚点失败：AppendLineIfNotEmpty 调用=" + appendLine + "，要求 1（构造顺序变了）";

            int baseCall = S062IlScan.CountCall(targetMethod, "CompInspectStringExtra", "CompFloorEtchingRambling");
            if (baseCall != 1)
                return "G9258 锚点失败：基类 CompInspectStringExtra 调用=" + baseCall + "，要求 1（else 分支结构变了）";

            int sbCtor = S062IlScan.CountCall(targetMethod, ".ctor", "StringBuilder");
            if (sbCtor < 1)
                return "G9258 锚点失败：StringBuilder 构造=" + sbCtor + "，要求 >=1（成本路径变了）";

            if (cache == null)
                return "G9258 缓存表未建成（ConditionalWeakTable 解析失败）";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != typeof(CompFloorEtching))
                return "G9258 锚点失败：Targets() 须恰为 1 个且声明类型为 CompFloorEtching";

            // 文件内独立 IL 解码锚（不经 S062IlScan）：现场从方法体解码计数
            // Rot4.ToStringHuman 调用，与帮助类计数互比对；任一失配返回失败串，
            // 整模块不挂载（fail-closed）。
            string ilBad = CheckKeyCallIlAnchor();
            if (ilBad != null) return ilBad;
            return null;
        }

        // 独立 IL 解码锚：用运行时 OpCodes 表逐指令走步（双字节前缀重查表、InlineSwitch
        // 按跳转数动态步长、ceq 双字节自证），统计对 Rot4.ToStringHuman 的调用数；消费字节须恰等于
        // IL 总长，且与 S062IlScan 同名计数互比对、与实测期望 1 一致；任一失配返回失败串
        // （fail-closed）。调用身份按 ResolveMethod 解析后的名字+声明类型比对，不拿裸
        // MetadataToken 当主键（跨表编号空间不同，见主记忆 C2 同族形态）。
        private static string CheckKeyCallIlAnchor()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9258", e); return "G9258 目标方法 IL 不可读（GetMethodBody 异常）"; }
            if (body == null) return "G9258 目标方法 IL 不可读（无方法体）";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9258", e); return "G9258 目标方法 IL 不可读（GetILAsByteArray 异常）"; }
            if (il == null || il.Length == 0) return "G9258 目标方法 IL 为空";

            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                map[oc.Value] = oc;
            }
            OpCode probe;
            if (!map.TryGetValue(OpCodes.Nop.Value, out probe) || probe.OperandType != OperandType.InlineNone)
                return "G9258 运行时操作码表不可用（Nop 自证失败）";
            if (!map.TryGetValue(OpCodes.Call.Value, out probe) || probe.OperandType != OperandType.InlineMethod
                || !map.TryGetValue(OpCodes.Ceq.Value, out probe) || probe.Size != 2)
                return "G9258 运行时操作码表不可用（Call/Ceq 自证失败）";

            int keyCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length) return "G9258 目标方法 IL 尾部截断（双字节前缀无第二字节）";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9258 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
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
                        if (operandStart + 4 > il.Length) return "G9258 目标方法 IL 跳转表越界";
                        int caseCount = BitConverter.ToInt32(il, operandStart);
                        if (caseCount < 0) return "G9258 目标方法 IL 跳转表计数为负";
                        size = 4 + 4 * caseCount;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length) return "G9258 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9258", e); callee = null; }
                    if (callee != null && callee.Name == "ToStringHuman" && callee.DeclaringType == typeof(Rot4))
                        keyCalls++;
                }
                pos = operandStart + size;
            }
            if (pos != il.Length)
                return "G9258 目标方法 IL 解码未守恒（消费 " + pos + " / 总长 " + il.Length + "）";
            if (keyCalls != 1)
                return "G9258 目标方法 Rot4.ToStringHuman 调用数=" + keyCalls + "，要求 1（宿主 IL 实测）";
            int helperCalls = S062IlScan.CountCall(targetMethod, "ToStringHuman", "Rot4");
            if (helperCalls != keyCalls)
                return "G9258 目标方法 IL 双解码计数不一致（文件内=" + keyCalls + "，IlScan=" + helperCalls + "）";
            return null;
        }
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo pre = typeof(G9258).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (targetMethod == null || pre == null || harmony == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        
        private static bool Prefix(CompFloorEtching __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || targetMethod == null || decipheredField == null
                    || directionField == null || toStringHumanMethod == null || cache == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }

                bool isDeciphered = (bool)decipheredField.GetValue(__instance);
                if (!isDeciphered)
                {
                    // 未破译分支整面交还原版（含基类检视串链），输出逐字不变。
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }

                object directionBoxed = directionField.GetValue(__instance);
                object langRef = LanguageDatabase.activeLanguage;

                CachedState st;
                if (!cache.TryGetValue(__instance, out st) || st == null)
                {
                    st = new CachedState();
                    try { cache.Add(__instance, st); }
                    catch (Exception e)
                    {
                        Probe.ReportException(Slot, "G9258", e);
                        if (!cache.TryGetValue(__instance, out st) || st == null)
                        {
                            guardedFallbacks++;
                            return true;
                        }
                    }
                }

                if (st.Valid && st.Text != null
                    && ReferenceEquals(st.LangRef, langRef)
                    && object.Equals(st.Direction, directionBoxed))
                {
                    __result = st.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                object dirTextObj = toStringHumanMethod.Invoke(directionBoxed, null);
                string dirText = dirTextObj as string;
                if (dirText == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }

                // 按原版破译分支的构造顺序本地重建：空构建器上 AppendLineIfNotEmpty 为 no-op，
                // Append 入参为同一译文加冒号加同一朝向名，落串与原版逐字相同。
                StringBuilder sb = new StringBuilder();
                sb.AppendLineIfNotEmpty();
                sb.Append("FloorEtchingsInspectorExit".Translate().ToString() + ": " + dirText);
                string built = sb.ToString();

                st.LangRef = langRef;
                st.Direction = directionBoxed;
                st.Text = built;
                st.Valid = true;
                rebuilds++;
                __result = built;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9258", e);
                guardedFallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9258 hits=" + hits + " rebuilds=" + rebuilds + " passthroughs=" + passthroughs + " fallbacks=" + guardedFallbacks;
        }
    }
}
