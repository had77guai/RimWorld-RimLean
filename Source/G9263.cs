// ============================================================================
// G9263 · 心灵仪式锚点检视文本的整串缓存


//   频率/簇   : ON_DEMAND / VC-RH-COMP_ACTIVITY_INSPECT_STRING

//              这一个实例方法；不碰 GetReport 本体、不碰 GetLord 本体、不碰任何 Translate 本体。
//

//   Assembly-CSharp.dll 内 RimWorld.CompPsychicRitualSpot（直接继承 Verse.ThingComp）：















//       base 调用 1、StringBuilder..ctor 1、get_Obstructed 1、Translator.Translate 2、
//       TaggedString.op_Implicit 1、GenText.AppendInNewLine 3、GetLord 1、Lord.get_CurLordToil 1、
//       LordToil_PsychicRitual.get_RitualData 2、插值处理器..ctor 1、TaggedString.CapitalizeFirst 1、
//       AppendFormatted<TaggedString>(方法规格) 2、AppendLiteral 1、Def.get_LabelCap 1、

//       PsychicRitualToil.GetReport 1、StringBuilder.ToString 1。
//     字段读取：PsychicRitualLordToilData.psychicRitual 1、.psychicRitualToil 1、

//     base 段当前版本实读：Verse.ThingComp.CompInspectStringExtra 方法体仅 2 字节



//       原版经 AppendFormatted<TaggedString> 插值渲染；本模块指纹取其 ToString() 文本。
//
//        本模块做什么（Prefix 记忆 / Postfix 只读落账）
//   Prefix 先把原方法会读到的每个输入原位重读一遍：Obstructed、GetLord() 结果引用、
//   CurLordToil 引用、RitualData 引用、psychicRitual 引用、psychicRitualToil 引用、
//   def.LabelCap 文本（ToString 后逐字）、GetReport(ritual, null) 返回文本逐字、
//   LanguageDatabase.activeLanguage 引用、Prefs.DevMode。逐项与本实例缓存比对：

//     未命中 => 返回 true 让原版照常跑，Postfix 把（指纹快照 -> 整串）记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<CompPsychicRitualSpot, CachedState>：按实例绑定、
//   随实例被 GC 回收，不延长宿主寿命、不入存档。
//
//        为什么这样不漏刷（键完备性论证）
//   原版输出只由上述读取点决定：base 恒 null（Validate 硬钉两字节体）、Obstructed 布尔、
//   Lord/Toil 引用链、LabelCap 文本、GetReport 文本、两处 Translate 的语言（activeLanguage 引用）、
//   静态译文的 CapitalizeFirst/EndWithPeriod 纯函数（只依赖入参文本与语言）。
//   GetReport 是虚方法、其产出可随仪式进度逐帧变化：本模块每次 Prefix 都当场重算它并逐字比对，
//   因此其内部状态变化必然表现为指纹变化并强制重建，不依赖对 GetReport 内部的任何假设。

//   影子校验：每 32 次命中真跑一次原版并逐字比对 Postfix 结果，不一致即当场作废该条记忆并计数
//   （影子那次返回的是原版结果，只暴露、不改行为）。
//
//        部分覆盖自审（如实声明，不夸大）
//   命中路径仍须当场重算 GetLord/CurLordToil/RitualData/LabelCap/GetReport 并付 Obstructed 反射读，
//   省下的是：new StringBuilder、多段插值处理器（含两次 AppendFormatted<TaggedString>）、
//   两次 Translate 查表、两次 CapitalizeFirst、一次 EndWithPeriod 与最终 ToString 的分配。
//   base 段不被消除也不必消除：它恒为 null（Validate 钉死），命中路径根本不调用它。
//   已另有 GenText.CapitalizeFirst 的字符串记忆化，其收益不重复计入本模块。
//
//        安全阀

//   直接父类仍为 ThingComp、base 两字节体、全部反射成员存在且极性与返回类型正确、
//   方法体长度/最大栈/局部数/异常块数、68 条指令逐条白名单解码（每个被调者与字段的计数、

//   任一不过 => 整模块不挂载（fail-closed）。Prefix/Postfix 内任何异常一律回落原版。
//   RitualData/psychicRitual/psychicRitualToil/def 任一为 null（原版在此会抛空引用）时
//   本模块不记忆、直接交还原版，保持原版行为原样。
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
using Verse.AI.Group;

namespace RimLean
{
    [LeanModule("G9263", "心灵仪式锚点检视串缓存", 2, HostGen.V17)]
    public static class G9263
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(614），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 611;

        public const string ContractId = "G9263.CompPsychicRitualSpot.inspect-string-memo.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.CompPsychicRitualSpot::CompInspectStringExtra@0x0600A25E（当前版本 codeSize=210 / 68 条指令 / 实例虚方法 / 0 形参 / 返回 string）。\n" +
            "改什么：检视面板每次刷新都重拼整串——新建 StringBuilder、两次翻译查表、插值处理器、两次首字母大写、一次补句点与最终落串；仪式未变时整段可省。\n" +
            "怎么走：Prefix 把原方法读过的每个输入原位重读（Obstructed、Lord 与 Toil 引用链、LabelCap 文本、GetReport 文本、当前语言、DevMode），逐项命中即回填上次原版整串并跳过方法体；未命中让原版跑、Postfix 只读落账。记忆按实例绑弱表、随实例回收。\n" +
            "严格等价：键相同则原版每个分支取值相同、输出必然相同；base 段经当前版本实读恒为 null 且在 Validate 钉死两字节方法体，命中路径不调用 base。GetReport 每次当场重算逐字比对，其内部状态变化必然使指纹变化。\n" +
            "安全阀：方法体形态白名单逐条解码、全部反射成员极性、父类链与 base 体任一不符即不挂载；空引用态不记忆、交还原版；每 32 次命中影子校验一次，不一致即作废该条记忆；任何异常一律回落原生执行。";

        // 与当前版本实算一致的锚常量（在 Assembly-CSharp.dll 上只读实算：210B / 68 指令 / 7 局部 / 3 分支）
        private const int AnchorIlBytes = 210;
        private const int AnchorInstructions = 68;
        private const int AnchorMaxStack = 4;
        private const int AnchorLocals = 7;
        private const int AnchorBranches = 3;
        private const int AnchorMethodOperands = 24;
        // 影子校验频率：每 N 次命中真跑一次原版并比对（0 = 关闭）
        private const int ShadowEvery = 32;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static MethodInfo obstructedGetter;
        private static MethodInfo getLordMethod;
        private static MethodInfo curLordToilGetter;
        private static MethodInfo ritualDataGetter;
        private static MethodInfo labelCapGetter;
        private static MethodInfo getReportMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo appendInNewLineMethod;
        private static MethodInfo taggedImplicitMethod;
        private static MethodInfo capitalizeTaggedMethod;
        private static MethodInfo capitalizeStringMethod;
        private static MethodInfo endWithPeriodMethod;
        private static FieldInfo psychicRitualField;
        private static FieldInfo psychicRitualToilField;
        private static FieldInfo defField;
        private static bool resolved;

        private static long calls;
        private static long hits;
        private static long misses;
        private static long stores;
        private static long guardedFallbacks;
        private static long nullStateFallbacks;
        private static long shadowChecks;
        private static long shadowMismatches;

        // 指纹快照经 Harmony __state 逐调用传递（G9260 同款形态）：嵌套/重入调用各持一份，
        // 不走进程级静态暂存，失败路径无残留强引用（避免嵌套/重入调用经全局 pending 互相串扰）。
        private sealed class PendingState
        {
            public CompPsychicRitualSpot Instance;
            public bool Shadow;
            public bool Obstructed;
            public Lord LordRef;
            public LordToil ToilRef;
            public PsychicRitualLordToilData DataRef;
            public PsychicRitual RitualRef;
            public PsychicRitualToil RitualToilRef;
            public string LabelCap;
            public string Report;
            public LoadedLanguage LangRef;
            public bool Dev;
        }

        private static readonly ConditionalWeakTable<CompPsychicRitualSpot, CachedState> Memo =
            new ConditionalWeakTable<CompPsychicRitualSpot, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public string Cached;
            public string BaseRef;
            public bool Obstructed;
            public Lord LordRef;
            public LordToil ToilRef;
            public PsychicRitualLordToilData DataRef;
            public PsychicRitual RitualRef;
            public PsychicRitualToil RitualToilRef;
            public string LabelCap;
            public string Report;
            public LoadedLanguage LangRef;
            public bool Dev;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompPsychicRitualSpot), "CompInspectStringExtra", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(ThingComp), "CompInspectStringExtra", Type.EmptyTypes);
                obstructedGetter = AccessTools.PropertyGetter(typeof(CompPsychicRitualSpot), "Obstructed");
                if (obstructedGetter == null)
                {
                    PropertyInfo prop = AccessTools.Property(typeof(CompPsychicRitualSpot), "Obstructed");
                    obstructedGetter = prop != null ? prop.GetGetMethod(true) : null;
                }
                if (obstructedGetter == null)
                    obstructedGetter = AccessTools.Method(typeof(CompPsychicRitualSpot), "get_Obstructed", Type.EmptyTypes);
                getLordMethod = AccessTools.Method(typeof(CompPsychicRitualSpot), "GetLord", Type.EmptyTypes);
                curLordToilGetter = AccessTools.PropertyGetter(typeof(Lord), "CurLordToil");
                ritualDataGetter = AccessTools.PropertyGetter(typeof(LordToil_PsychicRitual), "RitualData");
                labelCapGetter = AccessTools.PropertyGetter(typeof(Def), "LabelCap");
                getReportMethod = AccessTools.Method(typeof(PsychicRitualToil), "GetReport", new Type[] { typeof(PsychicRitual), typeof(PsychicRitualGraph) });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                appendInNewLineMethod = AccessTools.Method(typeof(GenText), "AppendInNewLine", new Type[] { typeof(StringBuilder), typeof(string) });
                taggedImplicitMethod = AccessTools.Method(typeof(TaggedString), "op_Implicit", new Type[] { typeof(TaggedString) });
                capitalizeTaggedMethod = AccessTools.Method(typeof(TaggedString), "CapitalizeFirst", Type.EmptyTypes);
                capitalizeStringMethod = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
                endWithPeriodMethod = AccessTools.Method(typeof(GenText), "EndWithPeriod", new Type[] { typeof(string) });
                psychicRitualField = AccessTools.Field(typeof(PsychicRitualLordToilData), "psychicRitual");
                psychicRitualToilField = AccessTools.Field(typeof(PsychicRitualLordToilData), "psychicRitualToil");
                defField = AccessTools.Field(typeof(PsychicRitual), "def");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9263", e);
                targetMethod = null;
                baseMethod = null;
                obstructedGetter = null;
                getLordMethod = null;
                curLordToilGetter = null;
                ritualDataGetter = null;
                labelCapGetter = null;
                getReportMethod = null;
                translateMethod = null;
                appendInNewLineMethod = null;
                taggedImplicitMethod = null;
                capitalizeTaggedMethod = null;
                capitalizeStringMethod = null;
                endWithPeriodMethod = null;
                psychicRitualField = null;
                psychicRitualToilField = null;
                defField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 HarmonyPatch 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9263).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9263).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9263 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9263 目标方法 CompPsychicRitualSpot::CompInspectStringExtra() 未解析到";
            if (targetMethod.DeclaringType != typeof(CompPsychicRitualSpot))
                return "G9263 锚点声明类型异常：" + FNowN(targetMethod.DeclaringType);
            if (targetMethod.IsStatic)
                return "G9263 锚点应为实例方法（当前版本实测为实例虚方法），补丁须用 __instance 绑定";
            if (!targetMethod.IsVirtual)
                return "G9263 锚点应为虚方法（override）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9263 锚点返回类型不是 string（实际=" + FNowN(targetMethod.ReturnType) + "）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9263 锚点应为 0 形参（当前版本实测无参）";
            if (typeof(CompPsychicRitualSpot).BaseType != typeof(ThingComp))
                return "G9263 父类链漂移：CompPsychicRitualSpot 现父类=" + FNowN(typeof(CompPsychicRitualSpot).BaseType) + "，当前版本实测直接继承 ThingComp";

            
            // 这一条是命中路径不调用 base 的全部依据，漂移即 Block。
            if (baseMethod == null)
                return "G9263 反射成员 ThingComp::CompInspectStringExtra 缺失";
            if (baseMethod.DeclaringType != typeof(ThingComp) || baseMethod.IsStatic || !baseMethod.IsVirtual)
                return "G9263 base 方法形态异常（应为 ThingComp 上的实例虚方法）";
            if (baseMethod.ReturnType != typeof(string) || baseMethod.GetParameters().Length != 0)
                return "G9263 base 方法签名漂移（应无参返回 string）";
            byte[] baseIl = IlBytes(baseMethod);
            if (baseIl == null || baseIl.Length != 2 || baseIl[0] != 0x14 || baseIl[1] != 0x2A)
                return "G9263 base 方法体漂移：当前版本实测仅 ldnull; ret 两字节（base 文本恒 null），现长度=" + (baseIl == null ? -1 : baseIl.Length);

            // 反射成员极性与类型（Prefix 逐项重读的输入面，少一项键即不完备）
            string memberErr = CheckMembers();
            if (memberErr != null) return memberErr;

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9263 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9263 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9263 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，当前版本实测 " + AnchorIlBytes;
            if (body.MaxStackSize != AnchorMaxStack)
                return "G9263 锚点最大栈=" + body.MaxStackSize + "，当前版本实测 " + AnchorMaxStack;
            if (body.LocalVariables == null || body.LocalVariables.Count != AnchorLocals)
                return "G9263 锚点局部变量数=" + (body.LocalVariables == null ? -1 : body.LocalVariables.Count) + "，当前版本实测 " + AnchorLocals;
            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != 0)
                return "G9263 锚点异常处理块数=" + eh + "，当前版本实测 0";

            string shapeErr = CheckTargetShape(il);
            if (shapeErr != null) return shapeErr;

            MethodInfo pre = typeof(G9263).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9263 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3 || pp[0].ParameterType != typeof(CompPsychicRitualSpot) || pp[1].ParameterType != typeof(string).MakeByRefType()
                || pp[2].ParameterType != typeof(PendingState).MakeByRefType())
                return "G9263 Prefix 形参形态异常（要求 CompPsychicRitualSpot __instance, ref string __result, ref PendingState __state）";

            MethodInfo post = typeof(G9263).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9263 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 4 || qq[0].ParameterType != typeof(CompPsychicRitualSpot) || qq[1].ParameterType != typeof(string).MakeByRefType()
                || qq[2].ParameterType != typeof(PendingState) || qq[3].ParameterType != typeof(bool) || qq[3].Name != "__runOriginal")
                return "G9263 Postfix 形参形态异常（要求 CompPsychicRitualSpot __instance, ref string __result, PendingState __state, bool __runOriginal）";
            return null;
        }

        private static string FNowN(Type t)
        {
            return t == null ? "(null)" : t.FullName;
        }

        private static string CheckMembers()
        {
            if (obstructedGetter == null)
                return "G9263 反射成员 CompPsychicRitualSpot::get_Obstructed 缺失";
            if (obstructedGetter.IsStatic || obstructedGetter.ReturnType != typeof(bool) || obstructedGetter.GetParameters().Length != 0)
                return "G9263 get_Obstructed 形态漂移（应为实例 bool getter）";
            if (getLordMethod == null || getLordMethod.IsStatic || getLordMethod.ReturnType != typeof(Lord)
                || getLordMethod.GetParameters().Length != 0 || getLordMethod.DeclaringType != typeof(CompPsychicRitualSpot))
                return "G9263 GetLord 形态漂移（应为本类实例方法、返回 Lord、无参）";
            if (curLordToilGetter == null || curLordToilGetter.IsStatic || curLordToilGetter.ReturnType != typeof(LordToil)
                || curLordToilGetter.DeclaringType != typeof(Lord))
                return "G9263 Lord::get_CurLordToil 形态漂移（应为实例 getter、返回 LordToil）";
            if (ritualDataGetter == null || ritualDataGetter.IsStatic || ritualDataGetter.ReturnType != typeof(PsychicRitualLordToilData)
                || ritualDataGetter.DeclaringType != typeof(LordToil_PsychicRitual))
                return "G9263 LordToil_PsychicRitual::get_RitualData 形态漂移（应为实例 getter、返回 PsychicRitualLordToilData）";
            if (labelCapGetter == null || labelCapGetter.IsStatic || labelCapGetter.ReturnType != typeof(TaggedString)
                || labelCapGetter.DeclaringType != typeof(Def))
                return "G9263 Def::get_LabelCap 形态漂移（当前版本实测返回 TaggedString）";
            if (getReportMethod == null || getReportMethod.IsStatic || !getReportMethod.IsVirtual
                || getReportMethod.ReturnType != typeof(string) || getReportMethod.DeclaringType != typeof(PsychicRitualToil))
                return "G9263 PsychicRitualToil::GetReport 形态漂移（应为实例虚方法、返回 string）";
            ParameterInfo[] rp = getReportMethod == null ? null : getReportMethod.GetParameters();
            if (rp == null || rp.Length != 2 || rp[0].ParameterType != typeof(PsychicRitual) || rp[1].ParameterType != typeof(PsychicRitualGraph))
                return "G9263 GetReport 形参漂移（当前版本实测 PsychicRitual, PsychicRitualGraph）";
            if (translateMethod == null || !translateMethod.IsStatic || translateMethod.ReturnType != typeof(TaggedString)
                || translateMethod.DeclaringType != typeof(Translator))
                return "G9263 Translator::Translate 形态漂移（应为静态、返回 TaggedString）";
            if (!IsStringParam(translateMethod))
                return "G9263 Translator::Translate 形参漂移（应为单 string 形参）";
            if (appendInNewLineMethod == null || !appendInNewLineMethod.IsStatic || appendInNewLineMethod.ReturnType != typeof(StringBuilder)
                || appendInNewLineMethod.DeclaringType != typeof(GenText) || !IsStringBuilderStringParams(appendInNewLineMethod))
                return "G9263 GenText::AppendInNewLine 形态漂移（应为静态、StringBuilder+string 入参、返回 StringBuilder）";
            if (taggedImplicitMethod == null || !taggedImplicitMethod.IsStatic || taggedImplicitMethod.ReturnType != typeof(string)
                || taggedImplicitMethod.DeclaringType != typeof(TaggedString))
                return "G9263 TaggedString::op_Implicit 形态漂移（应为静态、返回 string）";
            if (!IsTaggedStringParam(taggedImplicitMethod))
                return "G9263 TaggedString::op_Implicit 形参漂移（应为单 TaggedString 形参）";
            if (capitalizeTaggedMethod == null || capitalizeTaggedMethod.IsStatic || capitalizeTaggedMethod.ReturnType != typeof(TaggedString)
                || capitalizeTaggedMethod.DeclaringType != typeof(TaggedString) || capitalizeTaggedMethod.GetParameters().Length != 0)
                return "G9263 TaggedString::CapitalizeFirst 形态漂移（应为实例方法、返回 TaggedString、无参）";
            if (capitalizeStringMethod == null || !capitalizeStringMethod.IsStatic || capitalizeStringMethod.ReturnType != typeof(string)
                || capitalizeStringMethod.DeclaringType != typeof(GenText) || !IsStringParam(capitalizeStringMethod))
                return "G9263 GenText::CapitalizeFirst(string) 形态漂移";
            if (endWithPeriodMethod == null || !endWithPeriodMethod.IsStatic || endWithPeriodMethod.ReturnType != typeof(string)
                || endWithPeriodMethod.DeclaringType != typeof(GenText) || !IsStringParam(endWithPeriodMethod))
                return "G9263 GenText::EndWithPeriod(string) 形态漂移";
            if (psychicRitualField == null || psychicRitualField.IsStatic || psychicRitualField.FieldType != typeof(PsychicRitual))
                return "G9263 字段 PsychicRitualLordToilData::psychicRitual 缺失或形态漂移";
            if (psychicRitualToilField == null || psychicRitualToilField.IsStatic || psychicRitualToilField.FieldType != typeof(PsychicRitualToil))
                return "G9263 字段 PsychicRitualLordToilData::psychicRitualToil 缺失或形态漂移";
            if (defField == null || defField.IsStatic || defField.FieldType != typeof(PsychicRitualDef))
                return "G9263 字段 PsychicRitual::def 缺失或形态漂移";
            return null;
        }

        private static bool IsStringParam(MethodBase m)
        {
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(string);
        }

        private static bool IsStringBuilderStringParams(MethodBase m)
        {
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 2 && ps[0].ParameterType == typeof(StringBuilder) && ps[1].ParameterType == typeof(string);
        }

        private static bool IsTaggedStringParam(MethodBase m)
        {
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(TaggedString);
        }

        private static bool SameMember(MemberInfo a, MemberInfo b)
        {
            if (a == null || b == null) return false;
            try { return a.MetadataToken == b.MetadataToken && a.Module == b.Module; }
            catch (Exception e) { Probe.ReportException(Slot, "G9263", e); return false; }
        }

        private static MethodBase TryResolveMethod(Module mod, int tok)
        {
            try
            {
                MethodBase m = mod.ResolveMethod(tok, null, null);
                if (m != null) return m;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9263", e); }
            try { return mod.ResolveMember(tok, null, null) as MethodBase; }
            catch (Exception e) { Probe.ReportException(Slot, "G9263", e); return null; }
        }

        // 逐指令顺序解码目标方法体：任一未登记成员出现即 Block。
        
        // 宿主一旦换写法（多调一方法、多读一字段、改字符串常量）这里就拒绝挂载。
        private static string CheckTargetShape(byte[] il)
        {
            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9263 运行时操作码表不可用";

            int total = 0, branches = 0, newobjs = 0, methodOperands = 0;
            int baseCalls = 0, obstructedCalls = 0, translateCalls = 0, implicitCalls = 0;
            int appendCalls = 0, getLordCalls = 0, curToilCalls = 0, ritualDataCalls = 0;
            int ritualFieldLoads = 0, ritualToilFieldLoads = 0, defFieldLoads = 0;
            int labelCapCalls = 0, capTaggedCalls = 0, capStringCalls = 0, periodCalls = 0;
            int getReportCalls = 0, sbToStringCalls = 0;
            int handlerCtor = 0, handlerAppendLiteral = 0, handlerAppendFormatted = 0, handlerToStringClear = 0;
            int isinstRitual = 0, stringConstCount = 0;
            string handlerTypeName = null;
            OpCode prevOp = OpCodes.Nop;
            bool hasPrev = false;

            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9263 锚点 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9263 锚点 IL 操作数越界 @" + start;
                int tok = size >= 4 ? BitConverter.ToInt32(il, operandPos) : 0;

                if (op.OperandType == OperandType.InlineField)
                {
                    FieldInfo field = null;
                    try { field = targetMethod.Module.ResolveField(tok, null, null); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9263", e); field = null; }
                    if (field == null) return "G9263 锚点目标字段无法解析 @" + start;
                    if (SameMember(field, psychicRitualField)) ritualFieldLoads++;
                    else if (SameMember(field, psychicRitualToilField)) ritualToilFieldLoads++;
                    else if (SameMember(field, defField)) defFieldLoads++;
                    else return "G9263 锚点出现未登记字段：" + (field.DeclaringType == null ? "?" : field.DeclaringType.FullName) + "." + field.Name;
                }
                else if (op.OperandType == OperandType.InlineType)
                {
                    Type tt = null;
                    try { tt = targetMethod.Module.ResolveType(tok, null, null); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9263", e); tt = null; }
                    if (tt == typeof(LordToil_PsychicRitual)) isinstRitual++;
                    else return "G9263 锚点出现未登记类型判定：" + FNowN(tt);
                }
                else if (op.OperandType == OperandType.InlineString)
                {
                    string s = null;
                    try { s = targetMethod.Module.ResolveString(tok); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9263", e); s = null; }
                    
                    string want = stringConstCount == 0 ? "PsychicRitualSpotObstructed"
                        : stringConstCount == 1 ? "PsychicRitual"
                        : stringConstCount == 2 ? ": " : null;
                    if (want == null || s != want)
                        return "G9263 锚点字符串常量漂移（序号=" + stringConstCount + "，值=" + (s ?? "(null)") + "）";
                    stringConstCount++;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    methodOperands++;
                    int table = (tok >> 24) & 0xFF;
                    if (table == 0x2B)
                    {
                        // 方法规格 AppendFormatted<TaggedString>，当前版本实测恰 2 处（插值两洞）
                        handlerAppendFormatted++;
                    }
                    else
                    {
                        MethodBase callee = TryResolveMethod(targetMethod.Module, tok);
                        if (callee == null) return "G9263 锚点被调者无法解析 @" + start;
                        if (SameMember(callee, baseMethod)) baseCalls++;
                        else if (SameMember(callee, obstructedGetter)) obstructedCalls++;
                        else if (SameMember(callee, getLordMethod)) getLordCalls++;
                        else if (SameMember(callee, curLordToilGetter)) curToilCalls++;
                        else if (SameMember(callee, ritualDataGetter)) ritualDataCalls++;
                        else if (SameMember(callee, labelCapGetter)) labelCapCalls++;
                        else if (SameMember(callee, getReportMethod)) getReportCalls++;
                        else if (SameMember(callee, translateMethod)) translateCalls++;
                        else if (SameMember(callee, appendInNewLineMethod)) appendCalls++;
                        else if (SameMember(callee, taggedImplicitMethod)) implicitCalls++;
                        else if (SameMember(callee, capitalizeTaggedMethod)) capTaggedCalls++;
                        else if (SameMember(callee, capitalizeStringMethod)) capStringCalls++;
                        else if (SameMember(callee, endWithPeriodMethod)) periodCalls++;
                        else if (op == OpCodes.Newobj && callee.Name == ".ctor"
                            && callee.DeclaringType == typeof(StringBuilder)) newobjs++;
                        else if (hasPrev && prevOp.Value == OpCodes.Ldloc_0.Value && callee.Name == "ToString") sbToStringCalls++;
                        else if (callee.Name == ".ctor")
                        {
                            handlerCtor++;
                            handlerTypeName = callee.DeclaringType == null ? null : callee.DeclaringType.Name;
                        }
                        else if (callee.Name == "AppendLiteral" || callee.Name == "ToStringAndClear")
                        {
                            if (handlerTypeName == null || callee.DeclaringType == null
                                || callee.DeclaringType.Name != handlerTypeName)
                                return "G9263 锚点插值处理器类型不一致 @" + start;
                            if (callee.Name == "AppendLiteral") handlerAppendLiteral++;
                            else handlerToStringClear++;
                        }
                        else
                            return "G9263 锚点出现未登记被调者：" + (callee.DeclaringType == null ? "?" : callee.DeclaringType.FullName) + "." + callee.Name;
                    }
                }

                if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch) branches++;
                prevOp = op;
                hasPrev = true;
                total++;
                pos = operandPos + size;
            }

            if (total != AnchorInstructions)
                return "G9263 锚点指令数=" + total + "，当前版本实测 " + AnchorInstructions;
            if (methodOperands != AnchorMethodOperands)
                return "G9263 锚点方法操作数=" + methodOperands + "，当前版本实测 " + AnchorMethodOperands;
            if (branches != AnchorBranches)
                return "G9263 锚点分支数=" + branches + "，当前版本实测 " + AnchorBranches;
            if (newobjs != 1)
                return "G9263 锚点 StringBuilder 构造数=" + newobjs + "，当前版本实测 1";
            if (baseCalls != 1 || obstructedCalls != 1 || getLordCalls != 1 || curToilCalls != 1)
                return "G9263 锚点引用链调用漂移（base=" + baseCalls + " obstructed=" + obstructedCalls
                     + " getLord=" + getLordCalls + " curToil=" + curToilCalls + "，当前版本实测各 1）";
            if (ritualDataCalls != 2)
                return "G9263 锚点 RitualData 读取数=" + ritualDataCalls + "，当前版本实测 2";
            if (ritualFieldLoads != 1 || ritualToilFieldLoads != 1 || defFieldLoads != 1)
                return "G9263 锚点数据字段读取漂移（ritual=" + ritualFieldLoads + " ritualToil=" + ritualToilFieldLoads
                     + " def=" + defFieldLoads + "，当前版本实测各 1）";
            if (translateCalls != 2 || implicitCalls != 1 || appendCalls != 3)
                return "G9263 锚点译文链调用漂移（translate=" + translateCalls + " implicit=" + implicitCalls
                     + " append=" + appendCalls + "，当前版本实测 2/1/3）";
            if (capTaggedCalls != 1 || capStringCalls != 1 || periodCalls != 1)
                return "G9263 锚点文本后处理漂移（taggedCap=" + capTaggedCalls + " stringCap=" + capStringCalls
                     + " period=" + periodCalls + "，当前版本实测各 1）";
            if (labelCapCalls != 1 || getReportCalls != 1)
                return "G9263 锚点动态段调用漂移（labelCap=" + labelCapCalls + " getReport=" + getReportCalls + "，当前版本实测各 1）";
            if (handlerCtor != 1 || handlerAppendLiteral != 1 || handlerAppendFormatted != 2 || handlerToStringClear != 1)
                return "G9263 锚点插值处理器漂移（ctor=" + handlerCtor + " literal=" + handlerAppendLiteral
                     + " formatted=" + handlerAppendFormatted + " clear=" + handlerToStringClear + "，当前版本实测 1/1/2/1）";
            if (sbToStringCalls != 1)
                return "G9263 锚点 StringBuilder.ToString 调用数=" + sbToStringCalls + "，当前版本实测 1（接收者 ldloc.0）";
            if (isinstRitual != 1)
                return "G9263 锚点 LordToil_PsychicRitual 类型判定数=" + isinstRitual + "，当前版本实测 1";
            if (stringConstCount != 3)
                return "G9263 锚点字符串常量数=" + stringConstCount + "，当前版本实测 3";
            return null;
        }

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            try
            {
                Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode oc = (OpCode)f.GetValue(null);
                    map[oc.Value] = oc;
                }
                return map.Count > 0 ? map : null;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9263", e);
                return null;
            }
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode op, Dictionary<short, OpCode> map)
        {
            op = OpCodes.Nop;
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                short key = unchecked((short)(0xFE00 | il[pos + 1]));
                if (!map.TryGetValue(key, out op)) return false;
                pos += 2;
                return true;
            }
            short single = (short)b;
            if (!map.TryGetValue(single, out op)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.ShortInlineR:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                    return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int count = BitConverter.ToInt32(il, pos);
                    if (count < 0) return -1;
                    return checked(4 + count * 4);
                default:
                    return -1;
            }
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9263", e); return null; }
        }

        // 实例方法目标（当前版本 STATIC=False）用 __instance 绑定，绝不用 __0。
        private static bool Prefix(CompPsychicRitualSpot __instance, ref string __result, ref PendingState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { guardedFallbacks++; return true; }
                Resolve();
                if (obstructedGetter == null) { guardedFallbacks++; return true; }

                object ov = obstructedGetter.Invoke(__instance, null);
                if (!(ov is bool)) { guardedFallbacks++; return true; }
                bool obstructed = (bool)ov;

                Lord lord = __instance.GetLord();
                LordToil toilRef = null;
                PsychicRitualLordToilData data = null;
                PsychicRitual ritual = null;
                PsychicRitualToil ritualToil = null;
                string labelCap = null;
                string report = null;
                LordToil_PsychicRitual psychicToil = null;
                if (lord != null)
                {
                    toilRef = lord.CurLordToil;
                    psychicToil = toilRef as LordToil_PsychicRitual;
                }
                if (psychicToil != null)
                {
                    data = psychicToil.RitualData;
                    if (data == null) { nullStateFallbacks++; return true; }
                    ritual = data.psychicRitual;
                    ritualToil = data.psychicRitualToil;
                    if (ritual == null || ritualToil == null || ritual.def == null)
                    {
                        nullStateFallbacks++;
                        return true;
                    }
                    TaggedString lc = ritual.def.LabelCap;
                    labelCap = lc.ToString();
                    report = ritualToil.GetReport(ritual, null);
                }

                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                bool dev = Prefs.DevMode;

                CachedState st;
                if (Memo.TryGetValue(__instance, out st) && st.Ready
                    && Matches(st, obstructed, lord, toilRef, data, ritual, ritualToil, labelCap, report, lang, dev))
                {
                    hits++;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        __state = MakePending(__instance, obstructed, lord, toilRef, data, ritual, ritualToil, labelCap, report, lang, dev);
                        __state.Shadow = true;
                        return true;
                    }
                    __result = st.Cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                __state = MakePending(__instance, obstructed, lord, toilRef, data, ritual, ritualToil, labelCap, report, lang, dev);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9263", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        // 只读落账：不写 __result、不写宿主状态。
        private static void Postfix(CompPsychicRitualSpot __instance, ref string __result, PendingState __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == null || __instance == null) return;
            if (!ReferenceEquals(__state.Instance, __instance)) return;
            try
            {
                if (__state.Shadow)
                {
                    shadowChecks++;
                    CachedState st;
                    if (Memo.TryGetValue(__instance, out st) && st.Ready
                        && Matches(st, __state.Obstructed, __state.LordRef, __state.ToilRef, __state.DataRef,
                             __state.RitualRef, __state.RitualToilRef, __state.LabelCap, __state.Report, __state.LangRef, __state.Dev)
                        && !string.Equals(st.Cached, __result, StringComparison.Ordinal))
                    {
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                CachedState entry = Memo.GetOrCreateValue(__instance);
                entry.Cached = __result;
                entry.BaseRef = null;
                entry.Obstructed = __state.Obstructed;
                entry.LordRef = __state.LordRef;
                entry.ToilRef = __state.ToilRef;
                entry.DataRef = __state.DataRef;
                entry.RitualRef = __state.RitualRef;
                entry.RitualToilRef = __state.RitualToilRef;
                entry.LabelCap = __state.LabelCap;
                entry.Report = __state.Report;
                entry.LangRef = __state.LangRef;
                entry.Dev = __state.Dev;
                entry.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9263", e);
                guardedFallbacks++;
            }
        }

        private static PendingState MakePending(CompPsychicRitualSpot inst, bool obstructed, Lord lord, LordToil toilRef,
            PsychicRitualLordToilData data, PsychicRitual ritual, PsychicRitualToil ritualToil,
            string labelCap, string report, LoadedLanguage lang, bool dev)
        {
            PendingState p = new PendingState();
            p.Instance = inst;
            p.Obstructed = obstructed;
            p.LordRef = lord;
            p.ToilRef = toilRef;
            p.DataRef = data;
            p.RitualRef = ritual;
            p.RitualToilRef = ritualToil;
            p.LabelCap = labelCap;
            p.Report = report;
            p.LangRef = lang;
            p.Dev = dev;
            return p;
        }

        private static bool Matches(CachedState st, bool obstructed, Lord lord, LordToil toilRef,
            PsychicRitualLordToilData data, PsychicRitual ritual, PsychicRitualToil ritualToil,
            string labelCap, string report, LoadedLanguage lang, bool dev)
        {
            if (st == null) return false;
            if (st.Obstructed != obstructed || st.Dev != dev) return false;
            if (!ReferenceEquals(st.LordRef, lord)) return false;
            if (!ReferenceEquals(st.ToilRef, toilRef)) return false;
            if (!ReferenceEquals(st.DataRef, data)) return false;
            if (!ReferenceEquals(st.RitualRef, ritual)) return false;
            if (!ReferenceEquals(st.RitualToilRef, ritualToil)) return false;
            if (!ReferenceEquals(st.LangRef, lang)) return false;
            if (!string.Equals(st.BaseRef, null, StringComparison.Ordinal)) return false;
            if (!string.Equals(st.LabelCap, labelCap, StringComparison.Ordinal)) return false;
            if (!string.Equals(st.Report, report, StringComparison.Ordinal)) return false;
            return true;
        }

        public static string Report()
        {
            return "G9263 calls=" + calls + " hits=" + hits + " misses=" + misses + " stores=" + stores
                 + " fallbacks=" + guardedFallbacks + " nullStateFallbacks=" + nullStateFallbacks
                 + " shadowChecks=" + shadowChecks + " shadowMismatches=" + shadowMismatches + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
