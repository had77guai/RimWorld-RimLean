// ============================================================================
// G9128 · 爬行加入者超时告警说明（GetExplanation）按版本戳缓存

// 频率：每帧（Alert::DrawInfoPane 悬停该警报条时每帧重绘取完整说明）
// 手法：严格有界缓存与版本戳（Prefix 命中回填短路 + Postfix 刷新）
//

//   宿主：RimWorld 1.7 的 Assembly-CSharp。
//   目标类型 RimWorld.Alert_CreepJoinerTimeout : RimWorld.Alert，实例字段恰 3 个：

//     creepjoiners（private initonly，List<Pawn>）、
//     sb（private，StringBuilder；全程序集消费者仅 .ctor 与 GetExplanation 本身）。


//   方法体实读（输入面即下方失效源的依据）：

//     · sb.Length=0 后逐 pawn 拼一行：
//         Max(0, pawn.creepjoiner.timeoutAt - GenTicks.TicksAbs)
//         → GenDate.ToStringTicksToPeriodVerbose(numTicks, 1, 1)
//         pawn.LabelShortCap.Colorize(NameColor)、
//         pawn.creepjoiner.form.label.Colorize(Color.gray)；

//   时间显示链实读当前宿主（本模块时间键的唯一依据）：
//     GenDate.TicksToPeriod(long, out, out, out, out float) 按
//     3600000 / 900000 / 60000 / 2500.0f 逐级分解（年/四分期级/日/小时浮点）；
//     ToStringTicksToPeriodVerbose(ticks, arg1, arg2) 在 arg1=arg2=true 时：
//     年>0 只显示年(+四分期)即返回，四分期>0 显示四分期(+日)即返回，
//     日>0 显示日(+截断小时)，否则纯小时：h>1 取 RoundToInt，h<=1 取

//     与宿主当前 Verbose 行为不符（<1h 的显示台阶是 0.1 小时=250 ticks，且含舍入），

//     整数分解 + 同两个 Math.Round 运算复算显示键（见 TimeKey），
//     并对 RoundToInt 的正中点（h=k+0.5）取单例键以免与舍入约定的差异。
//
// 【完备失效源】（任一变化即旁路回原生重建，Count>32 或任一 pawn/tracker/form 为空亦旁路）
//   ① creepjoiners 列表引用 + 逐元素 Pawn 引用（顺序敏感逐项比对）；
//   ② 每 pawn 的 timeoutAt（与 TicksAbs 合成显示时间键，覆盖全部档位台阶）；
//   ③ 每 pawn 的 LabelShortCap 字符串值（改名即失效）；
//   ④ 每 pawn 的 creepjoiner.form 引用 + form.label 字符串值；
//   ⑤ LanguageDatabase.activeLanguage 引用、Prefs.DevMode；
//   ⑥ ColoredText.NameColor 与 Color.gray（原文 Colorize 的两个颜色实参）。
//   creepjoiners 字段只由 get_Creepjoiners 重建（Clear 后按图扫描），
//   本模块直接读字段（与 GetExplanation 本身同路），不调用该 getter。
//
// 【严格等价性】
//   返回值：命中回填的是上一次原生调用产出的同一 TaggedString（只读结构，

//   像素渲染：文本逐字相同，DrawInfoPane 换行/顺序/高度计算输入不变。
//   RNG：原方法零 Rand，本模块也不用随机数。
//   线程时序：告警 UI 在 Unity 主线程调用，无并发；缓存无锁。
//   对象身份与跨帧持有：ConditionalWeakTable 以告警实例为键，CachedState
//     不持有键的强引用（列表引用与 pawn 引用随键存活、随键回收）；
//     sb 私有且全程序集仅本方法与构造器使用，命中跳过 sb 重写不可观察。
//   存档语义：不写宿主任何字段、不新增可序列化类型。
//


//     原方法、由 Postfix 把原生结果存入缓存。理由：手工复刻需逐字复制
//     两处 Translate 键、插值处理器与 Colorize 形态，任何漂移即行为不等价，
//     而「原生重建 + 存档」在正确性上无懈可击；未命中频率被显示台阶限制
//     （最细 250 ticks），命中面覆盖该每帧路径的绝大多数重绘。

//   · 影子断言未做：从 Prefix 内重调原方法会经 Harmony 递归进入本补丁，
//     无法构成独立对照；以全量失效源比对 + fail-open 护栏替代。
//
// 【安全阀与安装形态】
//   Prefix/Postfix 全程 try/catch，任何异常一律 return true / 不写缓存。
//   方法级 [HarmonyPatch(typeof(Alert_CreepJoinerTimeout), "GetExplanation")]
//   + [HarmonyPrefix]/[HarmonyPostfix]（Core 未发现 Install(Harmony) 时走
//   CreateClassProcessor(PatchClass).Patch()，目标特性齐备）。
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
    [LeanModule("G9128", "爬行加入者超时告警说明按版本戳缓存", 2, HostGen.V17)]
    public static class G9128
    {
        public static ModuleState State;
        // ★ RimLean 运行读数探针：Slot=manifest 行号（706）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 705;

        public const string ContractId = "G9128.AlertCreepJoinerTimeout.GetExplanationMemo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.Alert_CreepJoinerTimeout::GetExplanation@0x0600B6B0（实例虚方法、无参、" +
            "返回 TaggedString、codeSize 345、105 条指令）。原版每次悬停重绘都逐 pawn 重算剩余 ticks、调用 " +
            "ToStringTicksToPeriodVerbose 格式化、LabelShortCap 与 form.label 两次 Colorize、插值拼行并写 sb，" +
            "末尾再做两处 Translate 拼固定前后缀。本模块以（creepjoiners 列表引用、逐 pawn 的 Pawn 引用、" +
            "timeoutAt 与 TicksAbs 合成的显示时间键、LabelShortCap 值、form 引用与 form.label 值、" +
            "activeLanguage、DevMode、NameColor、Color.gray）为版本戳，按告警实例弱引用缓存上一次原生产出的 " +
            "TaggedString：全等即回填并跳过原体，任一不等或 Count 超过 32 即回退原生重建并由 Postfix 刷新。" +
            "严格等价依据：上述即为原方法读到的全部输入面，时间显示台阶按当前宿主 TicksToPeriod 分解与 " +
            "Verbose 的两个 Math.Round 运算逐字复算（不猜档宽），命中文本即原生文本本身。" +
            "安全阀：Prefix/Postfix 全程 try/catch，异常一律回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo creepjoinersField;
        private static FieldInfo sbField;
        private static FieldInfo warningTicksField;
        private static FieldInfo creepjoinerField;
        private static FieldInfo timeoutAtField;
        private static FieldInfo formField;
        private static FieldInfo labelField;
        private static FieldInfo nameColorField;
        private static FieldInfo languageField;
        private static MethodInfo ticksAbsGetter;
        private static MethodInfo verboseMethod;
        private static MethodInfo ticksToPeriodMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo labelShortCapGetter;
        private static MethodInfo grayGetter;
        private static bool resolved;

        // 1:1 随告警实例存活：键弱引用、值随实例回收，条目数有界。
        private static ConditionalWeakTable<Alert_CreepJoinerTimeout, CachedState> cache;

        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public TaggedString Text;
            public bool Valid;
            public List<Pawn> ListRef;
            public object Language;
            public bool DevMode;
            public object NameColor;
            public object Gray;
            public int Count;
            // 定长 32 复用槽（Count>32 旁路不缓存），未命中重建时整段覆盖。
            public Pawn[] Pawns;
            public string[] Labels;
            public string[] FormLabels;
            public object[] Forms;
            public int[] Timeouts;
            public long[] TimeKeys;
        }

        private static MethodInfo Getter(Type type, string name)
        {
            PropertyInfo p = AccessTools.Property(type, name);
            return p != null ? p.GetGetMethod(true) : null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Alert_CreepJoinerTimeout), "GetExplanation", Type.EmptyTypes, null);
                creepjoinersField = AccessTools.Field(typeof(Alert_CreepJoinerTimeout), "creepjoiners");
                sbField = AccessTools.Field(typeof(Alert_CreepJoinerTimeout), "sb");
                warningTicksField = AccessTools.Field(typeof(Alert_CreepJoinerTimeout), "WarningTicks");
                creepjoinerField = AccessTools.Field(typeof(Pawn), "creepjoiner");
                timeoutAtField = AccessTools.Field(typeof(Pawn_CreepJoinerTracker), "timeoutAt");
                formField = AccessTools.Field(typeof(Pawn_CreepJoinerTracker), "form");
                labelField = AccessTools.Field(typeof(Def), "label");
                nameColorField = AccessTools.Field(typeof(ColoredText), "NameColor");
                ticksAbsGetter = Getter(typeof(GenTicks), "TicksAbs");
                verboseMethod = AccessTools.Method(typeof(GenDate), "ToStringTicksToPeriodVerbose",
                    new[] { typeof(int), typeof(bool), typeof(bool) }, null);
                ticksToPeriodMethod = AccessTools.Method(typeof(GenDate), "TicksToPeriod",
                    new[]
                    {
                        typeof(long), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(),
                        typeof(int).MakeByRefType(), typeof(float).MakeByRefType()
                    }, null);
                translateMethod = AccessTools.Method(typeof(Translator), "Translate",
                    new[] { typeof(string) }, null);
                labelShortCapGetter = Getter(typeof(Entity), "LabelShortCap");
                if (nameColorField != null)
                {
                    PropertyInfo grayProp = AccessTools.Property(nameColorField.FieldType, "gray");
                    grayGetter = grayProp != null ? grayProp.GetGetMethod(true) : null;
                }
                
                // 同名属性不存在；按字段解析、GetValue(null) 读取（与 G9154 同法）。
                Type languageDatabase = AccessTools.TypeByName("Verse.LanguageDatabase")
                    ?? AccessTools.TypeByName("RimWorld.LanguageDatabase");
                languageField = languageDatabase != null
                    ? AccessTools.Field(languageDatabase, "activeLanguage") : null;
                cache = new ConditionalWeakTable<Alert_CreepJoinerTimeout, CachedState>();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9128", e);
                targetMethod = null;
                creepjoinersField = null;
                sbField = null;
                warningTicksField = null;
                creepjoinerField = null;
                timeoutAtField = null;
                formField = null;
                labelField = null;
                nameColorField = null;
                languageField = null;
                ticksAbsGetter = null;
                verboseMethod = null;
                ticksToPeriodMethod = null;
                translateMethod = null;
                labelShortCapGetter = null;
                grayGetter = null;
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
                return "G9128 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9128 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9128 目标方法应为实例方法（补丁须用 __instance）";
            if (!targetMethod.IsVirtual)
                return "G9128 目标方法应为虚方法";
            if (targetMethod.ReturnType != typeof(TaggedString))
                return "G9128 目标方法返回类型不是 TaggedString";
            if (targetMethod.GetParameters().Length != 0)
                return "G9128 目标方法应无参数";
            if (creepjoinersField == null || creepjoinersField.IsStatic
                || creepjoinersField.FieldType != typeof(List<Pawn>))
                return "G9128 creepjoiners 字段缺失、为静态或类型不是 List<Pawn>";
            if (sbField == null || sbField.IsStatic || sbField.FieldType != typeof(StringBuilder))
                return "G9128 sb 字段缺失、为静态或类型不是 StringBuilder";
            if (warningTicksField == null || !warningTicksField.IsStatic || !warningTicksField.IsLiteral)
                return "G9128 WarningTicks 字段缺失或不是静态字面量字段";
            if (creepjoinerField == null || creepjoinerField.IsStatic
                || creepjoinerField.FieldType != typeof(Pawn_CreepJoinerTracker))
                return "G9128 Pawn.creepjoiner 字段缺失、为静态或类型不符";
            if (timeoutAtField == null || timeoutAtField.IsStatic
                || timeoutAtField.FieldType != typeof(int))
                return "G9128 timeoutAt 字段缺失、为静态或类型不是 int";
            if (formField == null || formField.IsStatic || formField.FieldType == null
                || formField.FieldType.GetField("label") == null)
                return "G9128 form 字段缺失、为静态或其类型上无 label 字段";
            if (labelField == null || labelField.IsStatic || labelField.FieldType != typeof(string))
                return "G9128 Def.label 字段缺失、为静态或类型不是 string";
            if (nameColorField == null || !nameColorField.IsStatic)
                return "G9128 ColoredText.NameColor 静态字段缺失或不是静态字段";
            if (grayGetter == null || !grayGetter.IsStatic)
                return "G9128 NameColor 类型的 gray 静态取值器缺失或不是静态方法";
            if (ticksAbsGetter == null || !ticksAbsGetter.IsStatic
                || ticksAbsGetter.ReturnType != typeof(int))
                return "G9128 GenTicks.TicksAbs 取值器缺失、为静态或返回类型不是 int";
            if (verboseMethod == null || !verboseMethod.IsStatic
                || verboseMethod.ReturnType != typeof(string))
                return "G9128 ToStringTicksToPeriodVerbose 缺失、不是静态或返回类型不是 string";
            ParameterInfo[] vps = verboseMethod.GetParameters();
            if (vps.Length != 3 || vps[0].ParameterType != typeof(int)
                || vps[1].ParameterType != typeof(bool) || vps[2].ParameterType != typeof(bool))
                return "G9128 ToStringTicksToPeriodVerbose 形参不是 (int,bool,bool)";
            if (ticksToPeriodMethod == null || !ticksToPeriodMethod.IsStatic
                || ticksToPeriodMethod.GetParameters().Length != 5)
                return "G9128 TicksToPeriod(long,out,out,out,out) 缺失、不是静态或形参数异常";
            if (translateMethod == null || !translateMethod.IsStatic
                || translateMethod.GetParameters().Length != 1
                || translateMethod.GetParameters()[0].ParameterType != typeof(string))
                return "G9128 Translator.Translate(string) 缺失、不是静态或形参异常";
            if (labelShortCapGetter == null || labelShortCapGetter.IsStatic
                || labelShortCapGetter.ReturnType != typeof(string))
                return "G9128 LabelShortCap 取值器缺失、为静态或返回类型不是 string";
            if (languageField == null || !languageField.IsStatic)
                return "G9128 LanguageDatabase.activeLanguage 静态字段缺失或不是静态字段";
            if (languageField.FieldType.IsValueType)
                return "G9128 LanguageDatabase.activeLanguage 字段类型不是引用类型（版本戳按引用比较）";
            MethodInfo prefix = typeof(G9128).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9128 Prefix 方法签名异常";
            MethodInfo postfix = typeof(G9128).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return "G9128 Postfix 方法签名异常";
            string shape = CheckTargetShape();
            if (shape != null) return shape;
            return CheckTicksDecomposition();
        }

        
        //   creepjoiners/sb 各至少读 2 次、timeoutAt 与 form.label 各恰 1 次、creepjoiner 字段至少 1 次；
        //   TicksAbs 恰 1 次；ToStringTicksToPeriodVerbose 恰 1 次且紧前两个常量为 1,1；
        
        //   且目标类型上不出现未登记的实例字段（新字段即新失效源，必须 Block）。
        private static string CheckTargetShape()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9128 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9128 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9128 目标方法 IL 为空";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9128 运行时操作码表不可用";

            int creepReads = 0, sbReads = 0, trackerReads = 0, timeoutReads = 0;
            int formReads = 0, labelReads = 0, ticksAbsCalls = 0, verboseCalls = 0;
            int translateCalls = 0, labelCapCalls = 0, colorizeCalls = 0, rets = 0;
            bool badConst = false;
            int lastC1 = 0, lastC2 = 0;
            bool haveConst = false;

            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9128 目标方法 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9128 目标方法 IL 操作数越界 @" + start;

                int constant;
                if (TryGetInt32(op, il, operandPos, out constant))
                {
                    lastC2 = lastC1;
                    lastC1 = constant;
                    haveConst = true;
                }

                if (op.OperandType == OperandType.InlineField)
                {
                    FieldInfo field = null;
                    try { field = targetMethod.Module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9128", e); field = null; }
                    if (field == null) return "G9128 目标方法字段无法解析 @" + start;
                    if (field == creepjoinersField) creepReads++;
                    else if (field == sbField) sbReads++;
                    else if (field == creepjoinerField) trackerReads++;
                    else if (field == timeoutAtField) timeoutReads++;
                    else if (field == formField) formReads++;
                    else if (field == labelField) labelReads++;
                    else if (field.DeclaringType == typeof(Alert_CreepJoinerTimeout))
                        return "G9128 目标方法出现未登记实例字段：" + field.Name;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9128", e); callee = null; }
                    // 泛型方法令牌（MethodSpec，如 GenList.NullOrEmpty、AppendFormatted）解析不出
                    // 方法定义是正常形态：不计入也不判错，下面只核非泛型被调者。
                    if (callee != null)
                    {
                        if (Same(callee, ticksAbsGetter)) ticksAbsCalls++;
                        else if (Same(callee, verboseMethod))
                        {
                            verboseCalls++;
                            if (!haveConst || lastC1 != 1 || lastC2 != 1) badConst = true;
                        }
                        else if (Same(callee, translateMethod)) translateCalls++;
                        else if (Same(callee, labelShortCapGetter)) labelCapCalls++;
                        else if (IsCall(callee, "Verse.ColoredText", "Colorize")) colorizeCalls++;
                    }
                    haveConst = false;
                    lastC1 = 0;
                    lastC2 = 0;
                }
                else if (op == OpCodes.Ret)
                {
                    rets++;
                }

                pos = operandPos + size;
            }

            if (creepReads < 2 || sbReads < 2)
                return "G9128 目标方法 creepjoiners/sb 读取数异常（creepjoiners=" + creepReads
                    + " sb=" + sbReads + "，期望各至少 2）";
            if (trackerReads < 1 || timeoutReads != 1 || formReads != 1 || labelReads != 1)
                return "G9128 目标方法 tracker/timeoutAt/form/label 读取数异常（tracker=" + trackerReads
                    + " timeoutAt=" + timeoutReads + " form=" + formReads + " label=" + labelReads
                    + "，期望 tracker 至少 1、其余各恰 1）";
            if (ticksAbsCalls != 1)
                return "G9128 TicksAbs 读取数异常（" + ticksAbsCalls + "，期望 1）";
            if (verboseCalls != 1 || badConst)
                return "G9128 ToStringTicksToPeriodVerbose 调用形态异常（calls=" + verboseCalls
                    + " badConst=" + badConst + "，期望恰 1 次且紧前常量为 1,1）";
            if (translateCalls != 2)
                return "G9128 Translator.Translate(string) 调用数异常（" + translateCalls + "，期望 2）";
            if (labelCapCalls != 1)
                return "G9128 LabelShortCap 调用数异常（" + labelCapCalls + "，期望 1）";
            if (colorizeCalls != 2)
                return "G9128 ColoredText.Colorize 调用数异常（" + colorizeCalls + "，期望 2）";
            if (rets != 2)
                return "G9128 目标方法出口数异常（" + rets + "，期望 2）";
            return null;
        }

        // 时间分解自校准：TicksToPeriod(long,...) 的整数常量必须依序含 3600000、900000、60000，
        // 且浮点常量必须含 2500（小时 ticks）。TimeKey 的档位划分全部由此派生。
        private static string CheckTicksDecomposition()
        {
            MethodBody body;
            try { body = ticksToPeriodMethod.GetMethodBody(); }
            catch (Exception e) { return "G9128 读取 TicksToPeriod 方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9128 TicksToPeriod 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9128 TicksToPeriod IL 为空";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9128 运行时操作码表不可用";

            List<int> ints = new List<int>();
            float hourTicks = 0f;
            bool haveHourTicks = false;

            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9128 TicksToPeriod IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9128 TicksToPeriod IL 操作数越界 @" + start;

                int constant;
                if (TryGetInt32(op, il, operandPos, out constant))
                {
                    ints.Add(constant);
                }
                else if (op == OpCodes.Ldc_R4 && operandPos + 4 <= il.Length)
                {
                    float f = BitConverter.ToSingle(il, operandPos);
                    if (f == 2500f)
                    {
                        hourTicks = f;
                        haveHourTicks = true;
                    }
                }
                pos = operandPos + size;
            }

            int stage = 0;
            for (int i = 0; i < ints.Count && stage < 3; i++)
            {
                int want = stage == 0 ? 3600000 : stage == 1 ? 900000 : 60000;
                if (ints[i] == want) stage++;
            }
            if (stage < 3)
                return "G9128 TicksToPeriod 分解常量异常（期望依序含 3600000,900000,60000）";
            if (!haveHourTicks || hourTicks != 2500f)
                return "G9128 TicksToPeriod 小时常量异常（期望含 2500）";
            return null;
        }

        private static bool IsCall(MethodBase callee, string declaringTypeFullName, string name)
        {
            return callee != null && callee.Name == name && callee.DeclaringType != null
                && callee.DeclaringType.FullName == declaringTypeFullName;
        }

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
                Probe.ReportException(Slot, "G9128", e);
                opcodeMap = null;
            }
            return opcodeMap;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode op, Dictionary<short, OpCode> map)
        {
            op = default(OpCode);
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                if (!map.TryGetValue((short)(0xFE00 | il[pos + 1]), out op)) return false;
                pos += 2;
                return true;
            }
            if (!map.TryGetValue((short)b, out op)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) return -1;
                    return 4 + 4 * n;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        private static bool TryGetInt32(OpCode op, byte[] il, int pos, out int value)
        {
            value = 0;
            if (op == OpCodes.Ldc_I4_M1) { value = -1; return true; }
            if (op == OpCodes.Ldc_I4_0) { value = 0; return true; }
            if (op == OpCodes.Ldc_I4_1) { value = 1; return true; }
            if (op == OpCodes.Ldc_I4_2) { value = 2; return true; }
            if (op == OpCodes.Ldc_I4_3) { value = 3; return true; }
            if (op == OpCodes.Ldc_I4_4) { value = 4; return true; }
            if (op == OpCodes.Ldc_I4_5) { value = 5; return true; }
            if (op == OpCodes.Ldc_I4_6) { value = 6; return true; }
            if (op == OpCodes.Ldc_I4_7) { value = 7; return true; }
            if (op == OpCodes.Ldc_I4_8) { value = 8; return true; }
            if (op == OpCodes.Ldc_I4_S) { value = (sbyte)il[pos]; return true; }
            if (op == OpCodes.Ldc_I4) { value = BitConverter.ToInt32(il, pos); return true; }
            return false;
        }

        // 显示时间键：与宿主 Verbose(arg1=1, arg2=1) 逐字同源——
        // 分解年/四分期/日/小时与原版同常量；小时段按原版所在分支取同一运算：
        //   年/四分期/日任一非零：原版在日档用截断小时(conv.i4)，在年/四分期档
        //     根本不显示小时，本键取截断小时只会多一次未命中，永不会错命中；
        //   纯小时档：h>1 取最近整数（与 RoundToInt 对非正中点等价），
        //     恰正中点（余数 %2500==1250）给单例键以避开中点舍入约定差异；
        
        // 键是 (年,四分期,日,小时码) 的单射打包：键同 ⇒ 显示串必同。
        private static long TimeKey(int timeoutAt, int ticksAbs)
        {
            unchecked
            {
                int n = timeoutAt - ticksAbs;
                if (n < 0) n = 0;
                long years = n / 3600000;
                int r = n % 3600000;
                long quadrums = r / 900000;
                r %= 900000;
                long days = r / 60000;
                r %= 60000;
                float hours = r / 2500f;
                int intHours = (int)hours;
                int code;
                if (years > 0 || quadrums > 0 || days > 0)
                {
                    code = intHours > 0 ? 100 + intHours : 0;
                }
                else if (hours > 1f)
                {
                    code = r % 2500 == 1250 ? 500000 + r : 200 + (int)Math.Round((double)hours);
                }
                else
                {
                    code = 300 + (int)Math.Round(Math.Round((double)hours, 1) * 10.0);
                }
                return ((years * 4 + quadrums) * 16 + days) * 1000000L + code;
            }
        }

        // 读单个 pawn 对原方法的全部输出相关输入；任一为空返回 false（调用方旁路缓存，
        // 让原版照常抛同样的空引用或走同样的分支）。
        private static bool TryReadPawn(Pawn pawn, int ticksAbs, out int timeoutAt,
            out object form, out string formLabel, out string label, out long timeKey)
        {
            timeoutAt = 0;
            form = null;
            formLabel = null;
            label = null;
            timeKey = 0;
            if (pawn == null) return false;
            Pawn_CreepJoinerTracker tracker = pawn.creepjoiner;
            if (tracker == null) return false;
            object f = tracker.form;
            if (f == null) return false;
            timeoutAt = tracker.timeoutAt;
            form = f;
            formLabel = tracker.form.label;
            label = pawn.LabelShortCap;
            timeKey = TimeKey(timeoutAt, ticksAbs);
            return true;
        }

        // 实例靶：必须用 __instance。__state 只在「本 Prefix 放行、原体将要执行」时非空，
        // Postfix 因此不会把别的 Prefix 短路出来的结果当成自己的缓存写入。
        [HarmonyPatch(typeof(Alert_CreepJoinerTimeout), "GetExplanation")]
        [HarmonyPrefix]
        private static bool Prefix(Alert_CreepJoinerTimeout __instance, ref TaggedString __result, ref CachedState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved || __instance == null || cache == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 直接读字段（与 GetExplanation 本身同路）；绝不调用 get_Creepjoiners，
                // 那会 Clear 并全图重扫，与本模块的只读戳比对背道而驰。
                List<Pawn> list = (List<Pawn>)creepjoinersField.GetValue(__instance);
                if (list == null || list.Count == 0 || list.Count > 32) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int ticksAbs = GenTicks.TicksAbs;
                object language = languageField.GetValue(null);
                bool devMode = Prefs.DevMode;
                object nameColor = nameColorField.GetValue(null);
                object gray = grayGetter.Invoke(null, null);

                CachedState state;
                cache.TryGetValue(__instance, out state);
                bool canHit = state != null && state.Valid && state.Pawns != null
                    && object.ReferenceEquals(state.ListRef, list)
                    && object.ReferenceEquals(state.Language, language)
                    && state.DevMode == devMode
                    && object.Equals(state.NameColor, nameColor)
                    && object.Equals(state.Gray, gray)
                    && state.Count == list.Count;
                if (canHit)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        int timeoutAt;
                        object form;
                        string formLabel;
                        string label;
                        long timeKey;
                        if (!TryReadPawn(list[i], ticksAbs, out timeoutAt, out form, out formLabel, out label, out timeKey)
                            || !object.ReferenceEquals(list[i], state.Pawns[i])
                            || timeoutAt != state.Timeouts[i]
                            || timeKey != state.TimeKeys[i]
                            || !object.ReferenceEquals(form, state.Forms[i])
                            || !string.Equals(formLabel, state.FormLabels[i], StringComparison.Ordinal)
                            || !string.Equals(label, state.Labels[i], StringComparison.Ordinal))
                        {
                            canHit = false;
                            break;
                        }
                    }
                }
                if (canHit)
                {
                    __result = state.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 未命中：先在 Prefix 内拍好与原体将读的输入面一致的快照（同一主线程
                // 顺序调用内原体不改这些字段），原体随后运行，Postfix 把结果挂到该键下。
                if (state == null)
                {
                    state = new CachedState();
                    cache.Add(__instance, state);
                }
                if (state.Pawns == null)
                {
                    state.Pawns = new Pawn[32];
                    state.Labels = new string[32];
                    state.FormLabels = new string[32];
                    state.Forms = new object[32];
                    state.Timeouts = new int[32];
                    state.TimeKeys = new long[32];
                }
                state.Valid = false;
                state.Text = default(TaggedString);
                state.ListRef = list;
                state.Language = language;
                state.DevMode = devMode;
                state.NameColor = nameColor;
                state.Gray = gray;
                state.Count = list.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    int timeoutAt;
                    object form;
                    string formLabel;
                    string label;
                    long timeKey;
                    if (!TryReadPawn(list[i], ticksAbs, out timeoutAt, out form, out formLabel, out label, out timeKey))
                    { if (meter) ModuleProbe.Miss(Slot); return true; }
                    state.Pawns[i] = list[i];
                    state.Labels[i] = label;
                    state.FormLabels[i] = formLabel;
                    state.Forms[i] = form;
                    state.Timeouts[i] = timeoutAt;
                    state.TimeKeys[i] = timeKey;
                }
                for (int i = list.Count; i < state.Pawns.Length; i++)
                {
                    state.Pawns[i] = null;
                    state.Labels[i] = null;
                    state.FormLabels[i] = null;
                    state.Forms[i] = null;
                }
                __state = state;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9128", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        [HarmonyPatch(typeof(Alert_CreepJoinerTimeout), "GetExplanation")]
        [HarmonyPostfix]
        private static void Postfix(CachedState __state, TaggedString __result)
        {
            if (__state == null) return;
            if (State == null || !State.Active) return;
            try
            {
                __state.Text = __result;
                __state.Valid = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9128", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9128 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
