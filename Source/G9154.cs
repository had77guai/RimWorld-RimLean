// ============================================================================
// G9154 · 游戏状态提示文本（TooltipString）版本戳缓存

// 频率：HOT_FRAME（GameConditionManager::DoConditionsUI 每帧读取条件警报 gizmo 的提示串）
// 手法族：② 严格有界缓存与版本戳 Memo（Prefix 命中回填并短路 + Postfix 刷新）
//




//   读到的 GameCondition 实例字段恰 7 个：def / forceDisplayAsDuration / startTick /
//     conditionCauser / hideSource / quest / psychicRitualDef。
//   时间相关只有两处，且各自只依赖一个量：
//     · DateFullStringAt(TickGameToAbs(startTick), longLat) —— 只依赖 startTick 与地图坐标；
//     · ToStringTicksToPeriod(TicksPassed, true, false, true, true, false) —— 只依赖 TicksPassed。
//   实读 ToStringTicksToPeriod 本体：输出按 2500 / 60000 / 3600000 tick 分段并做 RoundToInt 或
//     「0.#」一位小数舍入 ⇒ 显示台阶在 250 tick 到 3600000 tick 之间不等距，不存在单一「档宽」。
//     故本模块不猜档宽：命中判定里只重算这一个廉价分量（一次调用）并与之逐字比对，
//     其余 69 个调用全部跳过。
//
// 【完备失效源】（任一项变化即旁路重建）
//   ① def 引用（LabelCap / showPermanentInTooltip / natural / jumpToSourceKey 都在不可变 def 上）；
//   ② Permanent、forceDisplayAsDuration、hideSource（值）；
//   ③ startTick（DateFullStringAt 的绝对时间来源）；
//   ④ ToStringTicksToPeriod(TicksPassed,1,0,1,1,0) 的返回值（覆盖 TicksPassed 的全部显示台阶）；
//   ⑤ SingleMap、Find.CurrentMap、Find.AnyPlayerHomeMap（地图引用，决定 longLat 与排除判定）；
//   ⑥ Description 的返回值（虚方法，子类可动态覆盖 ⇒ 取字符串值而不是只比类型）；
//   ⑦ psychicRitualDef 引用（其 label 不可变）；
//   ⑧ LanguageDatabase.activeLanguage、Prefs.DevMode（Translate 的两个外部输入）。
//   显式旁路不缓存的两类：conditionCauser != null 且 !hideSource（CameraJumper::CanJump 依赖
//     相机/世界视角，非实例状态可覆盖）；quest != null（quest.hidden 可随时变化）。
//
// 【严格等价性】

//   像素渲染：调用方拿到完全相同的前后字符串，排版高度与绘制不变。
//   RNG：原方法不触碰随机数，本模块也不用随机数。
//   线程时序：OnGUI 主线程读写，无锁、无异步、无线程切换。
//   对象身份与跨帧持有：ConditionalWeakTable 以 condition 实例为键，条目随实例被 GC 回收，
//     值里不持有键的强引用，条目数有界（每个存活条件至多一份）。
//   存档语义：不写宿主任何字段、不新增可序列化类型，不参与 Scribe/ExposeData。
//
// 【安全阀】Prefix/Postfix 全程 try/catch：任何异常都不写缓存并 return true 交还原生执行。
// 【安装形态】方法级 [HarmonyPatch] 目标特性 + [HarmonyPrefix]/[HarmonyPostfix]
//   （Core 未发现 Install(Harmony) 时走 CreateClassProcessor(PatchClass).Patch()）。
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
    [LeanModule("G9154", "游戏状态提示文本按版本戳缓存", 2, HostGen.V17)]
    public static class G9154
    {
        public static ModuleState State;
        private const int Slot = 665;

        public const string ContractId = "G9154.GameCondition.TooltipStringMemo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.GameCondition::get_TooltipString@0x06006E61（实例 virtual、" +
            "0 形参、返回 string、codeSize 802、269 指令、70 调用、22 分支）。原版每次读取都重建整段提示：" +
            "多次 Find 查询、5 次 Translator::Translate 字典查表、DateFullStringAt/ToStringTicksToPeriod 时间格式化、" +
            "TaggedString 拼接与数组+String.Concat 分配。本模块以（def、Permanent、forceDisplayAsDuration、hideSource、" +
            "startTick、TicksPassed 的时间串、SingleMap/CurrentMap/HomeMap、Description、psychicRitualDef、" +
            "activeLanguage、DevMode）为版本戳，按 condition 实例弱引用缓存上一次原生产出的 string：" +
            "版本戳全等即回填同一引用并跳过原体，任一不等即回退原生重建、由 Postfix 刷新缓存。" +
            "严格等价依据：上述即为原方法读到的全部外部状态，时间分量的台阶不靠猜测而是命中时重算比对，" +
            "string 不可变、命中串即原生串本身。安全阀：Prefix/Postfix 全程 try/catch，异常一律回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo defField;
        private static FieldInfo forceDisplayAsDurationField;
        private static FieldInfo startTickField;
        private static FieldInfo conditionCauserField;
        private static FieldInfo hideSourceField;
        private static FieldInfo questField;
        private static FieldInfo psychicRitualDefField;
        private static MethodInfo permanentGetter;
        private static MethodInfo singleMapGetter;
        private static MethodInfo ticksPassedGetter;
        private static MethodInfo descriptionGetter;
        private static MethodInfo lastedFormatter;
        private static FieldInfo languageField;
        private static object[] lastedArgs;
        private static bool resolved;

        // 1:1 随 condition 实例存活：键弱引用、值随实例回收，条目数有界。
        private static ConditionalWeakTable<GameCondition, CachedTip> cache;

        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedTip
        {
            public string Text;
            public string Lasted;
            public string Description;
            public object Def;
            public object Language;
            public object Ritual;
            public Map SingleMap;
            public Map CurrentMap;
            public Map HomeMap;
            public int StartTick;
            public bool Permanent;
            public bool ForceDuration;
            public bool HideSource;
            public bool DevMode;
            public bool Valid;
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
                targetMethod = AccessTools.Method(typeof(GameCondition), "get_TooltipString", Type.EmptyTypes, null);
                defField = AccessTools.Field(typeof(GameCondition), "def");
                forceDisplayAsDurationField = AccessTools.Field(typeof(GameCondition), "forceDisplayAsDuration");
                startTickField = AccessTools.Field(typeof(GameCondition), "startTick");
                conditionCauserField = AccessTools.Field(typeof(GameCondition), "conditionCauser");
                hideSourceField = AccessTools.Field(typeof(GameCondition), "hideSource");
                questField = AccessTools.Field(typeof(GameCondition), "quest");
                psychicRitualDefField = AccessTools.Field(typeof(GameCondition), "psychicRitualDef");
                permanentGetter = Getter(typeof(GameCondition), "Permanent");
                singleMapGetter = Getter(typeof(GameCondition), "SingleMap");
                ticksPassedGetter = Getter(typeof(GameCondition), "TicksPassed");
                descriptionGetter = Getter(typeof(GameCondition), "Description");
                lastedFormatter = AccessTools.Method(typeof(RimWorld.GenDate), "ToStringTicksToPeriod",
                    new[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) }, null);
                // 语言库类型名不写死：两种可能的命名空间都试，失败即 Validate 拦截（fail-closed）。
                
                
                // 按属性取值器解析恒落空（探针 BLOCKED 原文即此），故按字段解析、GetValue 读取。
                Type languageDatabase = AccessTools.TypeByName("Verse.LanguageDatabase")
                    ?? AccessTools.TypeByName("RimWorld.LanguageDatabase");
                languageField = languageDatabase != null
                    ? AccessTools.Field(languageDatabase, "activeLanguage") : null;
                lastedArgs = new object[] { 0, true, false, true, true, false };
                cache = new ConditionalWeakTable<GameCondition, CachedTip>();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9154", e);
                targetMethod = null;
                defField = null;
                forceDisplayAsDurationField = null;
                startTickField = null;
                conditionCauserField = null;
                hideSourceField = null;
                questField = null;
                psychicRitualDefField = null;
                permanentGetter = null;
                singleMapGetter = null;
                ticksPassedGetter = null;
                descriptionGetter = null;
                lastedFormatter = null;
                languageField = null;
                lastedArgs = null;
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
                return "G9154 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9154 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9154 目标方法应为实例方法（补丁须用 __instance）";
            if (!targetMethod.IsVirtual)
                return "G9154 目标方法应为虚方法";
            if (targetMethod.ReturnType != typeof(string))
                return "G9154 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9154 目标方法应无参数";
            if (defField == null || defField.IsStatic)
                return "G9154 def 字段缺失或为静态";
            if (forceDisplayAsDurationField == null || forceDisplayAsDurationField.IsStatic
                || forceDisplayAsDurationField.FieldType != typeof(bool))
                return "G9154 forceDisplayAsDuration 字段缺失、为静态或类型不是 bool";
            if (startTickField == null || startTickField.IsStatic || startTickField.FieldType != typeof(int))
                return "G9154 startTick 字段缺失、为静态或类型不是 int";
            if (conditionCauserField == null || conditionCauserField.IsStatic)
                return "G9154 conditionCauser 字段缺失或为静态";
            if (hideSourceField == null || hideSourceField.IsStatic || hideSourceField.FieldType != typeof(bool))
                return "G9154 hideSource 字段缺失、为静态或类型不是 bool";
            if (questField == null || questField.IsStatic)
                return "G9154 quest 字段缺失或为静态";
            if (psychicRitualDefField == null || psychicRitualDefField.IsStatic)
                return "G9154 psychicRitualDef 字段缺失或为静态";
            if (permanentGetter == null || permanentGetter.IsStatic || permanentGetter.ReturnType != typeof(bool))
                return "G9154 Permanent 取值器缺失、为静态或返回类型不是 bool";
            if (singleMapGetter == null || singleMapGetter.IsStatic || singleMapGetter.ReturnType != typeof(Map))
                return "G9154 SingleMap 取值器缺失、为静态或返回类型不是 Map";
            if (ticksPassedGetter == null || ticksPassedGetter.IsStatic || ticksPassedGetter.ReturnType != typeof(int))
                return "G9154 TicksPassed 取值器缺失、为静态或返回类型不是 int";
            if (descriptionGetter == null || descriptionGetter.IsStatic || descriptionGetter.ReturnType != typeof(string))
                return "G9154 Description 取值器缺失、为静态或返回类型不是 string";
            if (lastedFormatter == null || !lastedFormatter.IsStatic)
                return "G9154 ToStringTicksToPeriod(int,bool,bool,bool,bool,bool) 缺失或不是静态方法";
            if (languageField == null || !languageField.IsStatic)
                return "G9154 LanguageDatabase.activeLanguage 静态字段缺失或不是静态字段";
            if (languageField.FieldType.IsValueType)
                return "G9154 LanguageDatabase.activeLanguage 字段类型不是引用类型（版本戳按引用比较，值类型装箱将恒不等）";
            if (lastedArgs == null || lastedArgs.Length != 6)
                return "G9154 时间串实参槽未就绪";
            MethodInfo prefix = typeof(G9154).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9154 Prefix 方法签名异常";
            MethodInfo postfix = typeof(G9154).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return "G9154 Postfix 方法签名异常";
            return CheckTargetShape();
        }

        
        //   · 目标方法没有异常处理子句、只有一个出口；
        //   · 读到的 GameCondition 实例字段恰为已登记的 7 个（出现新字段 ⇒ 新失效源 ⇒ Block）；
        //   · TicksPassed 只读一次，且紧随其后的实参常量是 1,0,1,1,0 再调 ToStringTicksToPeriod
        //     （本模块在命中判定里复算的正是这一处，实参一变就必须 Block）；
        //   · 时间/地图/描述类依赖各仍在其位。
        private static string CheckTargetShape()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9154 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9154 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9154 目标方法 IL 为空";
            if (body.ExceptionHandlingClauses.Count != 0)
                return "G9154 目标方法出现异常处理子句（" + body.ExceptionHandlingClauses.Count + "，期望 0）";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9154 运行时操作码表不可用";

            int defReads = 0, forceReads = 0, startReads = 0, causerReads = 0, hideReads = 0;
            int questReads = 0, ritualReads = 0, ticksReads = 0, lastedCalls = 0, descriptionReads = 0;
            int singleMapReads = 0, currentMapReads = 0, homeMapReads = 0;
            int dateFullCalls = 0, tickAbsCalls = 0, newobjs = 0, rets = 0;
            bool collectConstants = false;
            List<int> constants = new List<int>();

            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9154 目标方法 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9154 目标方法 IL 操作数越界 @" + start;

                if (collectConstants)
                {
                    int constant;
                    if (TryGetInt32(op, il, operandPos, out constant)) constants.Add(constant);
                    else collectConstants = false;
                }

                if (op.OperandType == OperandType.InlineField)
                {
                    FieldInfo field = null;
                    try { field = targetMethod.Module.ResolveField(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9154", e); field = null; }
                    if (field == null) return "G9154 目标方法字段无法解析 @" + start;
                    if (field == defField) defReads++;
                    else if (field == forceDisplayAsDurationField) forceReads++;
                    else if (field == startTickField) startReads++;
                    else if (field == conditionCauserField) causerReads++;
                    else if (field == hideSourceField) hideReads++;
                    else if (field == questField) questReads++;
                    else if (field == psychicRitualDefField) ritualReads++;
                    else if (field.DeclaringType == typeof(GameCondition))
                        return "G9154 目标方法出现未登记实例字段：" + field.Name;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, operandPos)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9154", e); callee = null; }
                    if (callee == null) return "G9154 目标方法被调者无法解析 @" + start;
                    if (op == OpCodes.Newobj) newobjs++;
                    
                    
                    
                    // ToStringTicksToPeriod 调用处核对后才关闭；其余任何调用都清零关闭（fail-closed）。
                    bool isTicksPassedCall = Same(callee, ticksPassedGetter);
                    if (isTicksPassedCall)
                    {
                        ticksReads++;
                        constants.Clear();
                        collectConstants = true;
                    }
                    else if (Same(callee, lastedFormatter))
                    {
                        lastedCalls++;
                        if (constants.Count != 5 || constants[0] != 1 || constants[1] != 0
                            || constants[2] != 1 || constants[3] != 1 || constants[4] != 0)
                            return "G9154 ToStringTicksToPeriod 实参形态异常（期望 1,0,1,1,0）";
                    }
                    else if (Same(callee, descriptionGetter)) descriptionReads++;
                    else if (Same(callee, singleMapGetter)) singleMapReads++;
                    else if (Same(callee, permanentGetter)) { }
                    else if (IsCall(callee, "Verse.Find", "get_CurrentMap")) currentMapReads++;
                    else if (IsCall(callee, "Verse.Find", "get_AnyPlayerHomeMap")) homeMapReads++;
                    else if (IsCall(callee, "RimWorld.GenDate", "DateFullStringAt")) dateFullCalls++;
                    else if (IsCall(callee, "RimWorld.GenDate", "TickGameToAbs")) tickAbsCalls++;
                    if (!isTicksPassedCall)
                    {
                        constants.Clear();
                        collectConstants = false;
                    }
                }
                else if (op == OpCodes.Ret)
                {
                    rets++;
                }

                pos = operandPos + size;
            }

            if (defReads < 1 || forceReads < 1 || startReads < 1 || causerReads < 1
                || hideReads < 1 || questReads < 1 || ritualReads < 1)
                return "G9154 目标方法未读取全部已登记的实例状态";
            if (ticksReads != 1)
                return "G9154 TicksPassed 读取数异常（" + ticksReads + "，期望 1：命中判定只复算这一处时间分量）";
            if (lastedCalls != 1)
                return "G9154 ToStringTicksToPeriod 调用数异常（" + lastedCalls + "，期望 1）";
            if (descriptionReads != 1)
                return "G9154 Description 调用数异常（" + descriptionReads + "，期望 1）";
            if (singleMapReads < 1 || currentMapReads < 1 || homeMapReads < 1)
                return "G9154 地图来源读取缺失（SingleMap=" + singleMapReads + " CurrentMap=" + currentMapReads
                    + " HomeMap=" + homeMapReads + "）";
            if (dateFullCalls != 1 || tickAbsCalls != 1)
                return "G9154 日期格式化调用数异常（DateFullStringAt=" + dateFullCalls
                    + " TickGameToAbs=" + tickAbsCalls + "，期望各 1）";
            if (newobjs != 0)
                return "G9154 目标方法出现 newobj（" + newobjs + "，期望 0）";
            if (rets != 1)
                return "G9154 目标方法出口数异常（" + rets + "，期望 1）";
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
                Probe.ReportException(Slot, "G9154", e);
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

        // 实例靶：必须用 __instance。__state 只在「本 Prefix 放行、原体将要执行」时非空，
        // Postfix 因此不会把别的 Prefix 短路出来的结果当成自己的缓存写入。
        [HarmonyPatch(typeof(GameCondition), "get_TooltipString")]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPrefix]
        private static bool Prefix(GameCondition __instance, ref string __result, ref CachedTip __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved || __instance == null || cache == null || lastedArgs == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object causer = conditionCauserField.GetValue(__instance);
                bool hideSource = (bool)hideSourceField.GetValue(__instance);
                // CameraJumper::CanJump 依赖相机/世界视角而非实例状态 ⇒ 该后缀可能出现的分支一律不缓存。
                if (causer != null && !hideSource) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // quest.hidden 可在运行期翻转，且不在本模块的廉价戳内 ⇒ 有 quest 的条件不缓存。
                if (questField.GetValue(__instance) != null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int ticksPassed = (int)ticksPassedGetter.Invoke(__instance, null);
                lastedArgs[0] = ticksPassed;
                string lasted = (string)lastedFormatter.Invoke(null, lastedArgs);
                string description = (string)descriptionGetter.Invoke(__instance, null);
                object def = defField.GetValue(__instance);
                object ritual = psychicRitualDefField.GetValue(__instance);
                object language = languageField.GetValue(null);
                bool permanent = (bool)permanentGetter.Invoke(__instance, null);
                bool forceDuration = (bool)forceDisplayAsDurationField.GetValue(__instance);
                bool devMode = Prefs.DevMode;
                int startTick = (int)startTickField.GetValue(__instance);
                Map singleMap = (Map)singleMapGetter.Invoke(__instance, null);
                Map currentMap = Find.CurrentMap;
                Map homeMap = Find.AnyPlayerHomeMap;

                CachedTip tip;
                cache.TryGetValue(__instance, out tip);
                bool matched = tip != null && tip.Valid && tip.Text != null
                    && object.ReferenceEquals(tip.Def, def)
                    && object.ReferenceEquals(tip.Language, language)
                    && object.ReferenceEquals(tip.Ritual, ritual)
                    && object.ReferenceEquals(tip.SingleMap, singleMap)
                    && object.ReferenceEquals(tip.CurrentMap, currentMap)
                    && object.ReferenceEquals(tip.HomeMap, homeMap)
                    && tip.StartTick == startTick
                    && tip.Permanent == permanent
                    && tip.ForceDuration == forceDuration
                    && tip.HideSource == hideSource
                    && tip.DevMode == devMode
                    && string.Equals(tip.Lasted, lasted, StringComparison.Ordinal)
                    && string.Equals(tip.Description, description, StringComparison.Ordinal);
                if (matched)
                {
                    __result = tip.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                if (tip == null)
                {
                    tip = new CachedTip();
                    cache.Add(__instance, tip);
                }
                tip.Valid = false;
                tip.Text = null;
                tip.Def = def;
                tip.Language = language;
                tip.Ritual = ritual;
                tip.SingleMap = singleMap;
                tip.CurrentMap = currentMap;
                tip.HomeMap = homeMap;
                tip.StartTick = startTick;
                tip.Permanent = permanent;
                tip.ForceDuration = forceDuration;
                tip.HideSource = hideSource;
                tip.DevMode = devMode;
                tip.Lasted = lasted;
                tip.Description = description;
                __state = tip;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9154", e);
                guardedFallbacks++;
                return true;
            }
        }

        [HarmonyPatch(typeof(GameCondition), "get_TooltipString")]
        [HarmonyPostfix]
        private static void Postfix(CachedTip __state, string __result)
        {
            if (__state == null || __result == null) return;
            if (State == null || !State.Active) return;
            try
            {
                // 主线程顺序执行：原体运行期间不会推进 tick，也不会改动本戳的其它分量 ⇒ 可安全挂到该键下。
                __state.Text = __result;
                __state.Valid = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9154", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9154 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
