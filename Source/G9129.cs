// ============================================================================
// G9129 · Alert_CubeWithdrawal::GetExplanation()
//   立方体戒断告警的解释串：逐项名字+严重度行拼接，再套两段译文做插值
//   S2_P011（Tier_S2_Medium）· 原批 Batch_08 [133/185] · 频率 HOT_FRAME


//

//   类型 RimWorld.Alert_CubeWithdrawal : RimWorld.Alert（tdPublic=True）




//   实例字段 inWithdrawal : System.Collections.Generic.List`1<Verse.Pawn>（fdPrivate=True / fdInitOnly=True / fdStatic=False）
//   同类成员（当前运行时）：get_DoMessage / get_Withdrawal / .ctor / InWithdrawal(Verse.ThingWithComps)（静态）
//     / GetLabel / GetExplanation / GetSeverity(Verse.Pawn)（静态）/ GetReport


//     inWithdrawal 是私有只读实例字段，本模块只读它、不写它。
//






























































//






















//     ⇒ 输出只由 (LabelPrefix, Name.ToStringShort, ColoredText.NameColor) 或 (LabelPrefix, KindLabel) 决定。














//
// ---- 机制 -------------------------------------------------------------------
//   Prefix 记忆化 + Postfix 只读回填：
//     · 指纹 = 语言 folderName | Prefs.DevMode | ColoredText.NameColor
//              | inWithdrawal.Count 与逐序各项 (Pawn 引用, NameShortColored 的全部输入, GetSeverity 结果)
//       NameShortColored 的输入按上面被调方 IL 逐条取：LabelPrefix + Name.ToStringShort
//       （Name 为空时改 KindLabel），不调用 NameShortColored 本身（否则命中仍付成本）。
//     · 指纹一致 ⇒ 回填上次终串并跳过原方法（return false）；不一致 ⇒ 放行，Postfix 存终串。
//     · 载体 ConditionalWeakTable<Alert_CubeWithdrawal, CachedState>：1:1 实例绑定、随实例 GC 回收，
//       只存终值（TaggedString）与定长复用快照数组，不存可变中间物。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 返回串逐字等：指纹覆盖方法输出的全部可变量（列表内容与顺序、逐项名字投影输入、逐项严重度、
//     语言、DevMode、名字颜色），指纹相同 ⇒ 逐项投影相同 ⇒ 行拼接与插值相同。
//   2 被调者无随机/无存档：CALLEES 无 Rand、无 ExposeData（实测）；本方法不写任何宿主状态。
//   3 身份与序列化不变：不改类型、不改字段、不写 inWithdrawal。
//   4 指纹不由待消除成本本体算出：不调 NameShortColored / Resolve / ToStringPercent / Translate / 插值处理器。
//   5 失败即回落：解析失败、字段缺失、任何异常 ⇒ return true 交还原生执行。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   省掉的是逐项 Resolve、ToStringPercent 格式化、四段 String::Concat、AppendLine 与 StringBuilder 增长、
//   两次 Translator::Translate、插值处理器与终串、TrimEndNewlines、op_Implicit。
//   指纹本身仍要逐项取 LabelPrefix / ToStringShort / GetSeverity（原方法也要付的输入读取），
//   故收益上限是「上述拼接与译文」，不是「逐项全免」。实际收益以 Report() 的 hits/misses 与探针读数为准。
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
    [LeanModule("G9129", "立方体戒断告警解释串：按输入指纹记忆化，命中即跳过逐行拼接与译文插值", 2, HostGen.V17)]
    public static class G9129
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（736）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 733;

        public const string ContractId = "G9129.VC-RH-ALERT_LABEL_EXPLANATION_BUILD.cube-withdrawal-explain-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.Alert_CubeWithdrawal::GetExplanation@0x0600B5DF"
            + "（实测：实例方法 / 零形参 / 返回 Verse.TaggedString / codeSize 203 / 60 条指令 / MethodDef token 逐字吻合）。"
            + "消除的成本：每次调用 1 个 StringBuilder 与逐项 AppendLine、逐项 TaggedString::Resolve、"
            + "GenText::ToStringPercent 格式化、四段 String::Concat、两次 Translator::Translate、"
            + "插值字符串处理器与终串、GenText::TrimEndNewlines、TaggedString::op_Implicit。"
            + "做法：Prefix 以「语言 + DevMode + 名字颜色 + inWithdrawal 逐序各项（Pawn 引用、名字投影输入、严重度）」算指纹，"
            + "一致即回填终串并跳过原方法；Postfix 以同一份快照存入 ConditionalWeakTable（实例 1:1、随 GC 回收）。"
            + "严格等价依据：指纹覆盖全部可变量且不由待消除成本算出；被调者无 Rand、无存档读写；失败或异常一律 return true 回落。"
            + "触发条件：告警面板悬停构建解释串（HOT_FRAME）。";

        private static MethodInfo targetMethod;
        private static FieldInfo inWithdrawalField;
        private static FieldInfo nameColorField;
        private static FieldInfo languageField;
        private static FieldInfo languageFolderField;
        private static Func<Pawn, string> labelPrefixFunc;
        private static Func<Pawn, string> kindLabelFunc;
        private static Func<Pawn, float> severityFunc;
        private static bool resolved;

        private sealed class CachedState
        {
            public Pawn[] Pawns = new Pawn[0];
            public string[] Names = new string[0];
            public float[] Severities = new float[0];
            public int Count = -1;
            public string LanguageFolder;
            public bool DevMode;
            public UnityEngine.Color NameColor;
            public TaggedString Result;
            public bool HasResult;
        }

        private static readonly object cacheLock = new object();
        private static readonly ConditionalWeakTable<Alert_CubeWithdrawal, CachedState> cache =
            new ConditionalWeakTable<Alert_CubeWithdrawal, CachedState>();

        private static long hits;
        private static long misses;
        private static long stores;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open
            try
            {
                targetMethod = AccessTools.Method(typeof(Alert_CubeWithdrawal), "GetExplanation", Type.EmptyTypes, null);
                inWithdrawalField = AccessTools.Field(typeof(Alert_CubeWithdrawal), "inWithdrawal");
                nameColorField = AccessTools.Field(typeof(ColoredText), "NameColor");
                languageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                if (languageField != null)
                    languageFolderField = AccessTools.Field(languageField.FieldType, "folderName");
                // 实测：Pawn::get_LabelPrefix / get_KindLabel 均非公开可引用路径，统一走属性反射 + 委托，
                // 不写编译期成员引用（避免 CS0122）。
                MethodInfo labelPrefixGetter = AccessTools.PropertyGetter(typeof(Pawn), "LabelPrefix");
                if (labelPrefixGetter != null)
                    labelPrefixFunc = (Func<Pawn, string>)Delegate.CreateDelegate(typeof(Func<Pawn, string>), labelPrefixGetter);
                MethodInfo kindLabelGetter = AccessTools.PropertyGetter(typeof(Pawn), "KindLabel");
                if (kindLabelGetter != null)
                    kindLabelFunc = (Func<Pawn, string>)Delegate.CreateDelegate(typeof(Func<Pawn, string>), kindLabelGetter);
                MethodInfo severityGetter = AccessTools.Method(typeof(Alert_CubeWithdrawal), "GetSeverity", new Type[] { typeof(Pawn) }, null);
                if (severityGetter != null)
                    severityFunc = (Func<Pawn, float>)Delegate.CreateDelegate(typeof(Func<Pawn, float>), severityGetter);
            }
            catch (Exception)
            {
                targetMethod = null;
                inWithdrawalField = null;
                nameColorField = null;
                languageField = null;
                languageFolderField = null;
                labelPrefixFunc = null;
                kindLabelFunc = null;
                severityFunc = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9129), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9129), "Postfix", null, null);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static CachedState GetEntry(Alert_CubeWithdrawal instance)
        {
            CachedState entry;
            if (cache.TryGetValue(instance, out entry)) return entry;
            lock (cacheLock)
            {
                if (!cache.TryGetValue(instance, out entry))
                {
                    entry = new CachedState();
                    cache.Add(instance, entry);
                }
            }
            return entry;
        }

        // 把当前宿主状态写进快照并判「与上次是否一致」。返回 false = 取不到指纹（回落原生）。
        // 只在锁内调用；命中路径零新分配（数组定长复用，只在条目数增长时扩容一次）。
        private static bool TryFingerprint(Alert_CubeWithdrawal instance, CachedState entry, out bool unchanged)
        {
            unchanged = false;
            List<Pawn> list = inWithdrawalField.GetValue(instance) as List<Pawn>;
            if (list == null) return false;
            object language = languageField.GetValue(null);
            string folder = language == null
                ? "<nolang>"
                : ((languageFolderField.GetValue(language) as string) ?? "<nofolder>");
            UnityEngine.Color color = (UnityEngine.Color)nameColorField.GetValue(null);
            bool devMode = Prefs.DevMode;
            int n = list.Count;
            bool changed = !entry.HasResult
                || entry.Count != n
                || entry.DevMode != devMode
                || entry.NameColor != color
                || !string.Equals(entry.LanguageFolder, folder, StringComparison.Ordinal);
            if (entry.Pawns.Length < n)
            {
                int cap = n < 4 ? 4 : n;
                entry.Pawns = new Pawn[cap];
                entry.Names = new string[cap];
                entry.Severities = new float[cap];
            }
            for (int i = 0; i < n; i++)
            {
                Pawn pawn = list[i];
                string name = "<null>";
                float severity = 0f;
                if (pawn != null)
                {
                    string label = labelPrefixFunc == null ? "<nolabel>" : (labelPrefixFunc(pawn) ?? "<nulllabel>");
                    Verse.Name pawnName = pawn.Name;
                    name = pawnName != null
                        ? label + "\u0001" + pawnName.ToStringShort
                        : label + "\u0001\u0002" + (kindLabelFunc == null ? "<nokind>" : (kindLabelFunc(pawn) ?? "<nullkind>"));
                    severity = severityFunc == null ? 0f : severityFunc(pawn);
                }
                if (!changed)
                {
                    if (!ReferenceEquals(entry.Pawns[i], pawn)
                        || !string.Equals(entry.Names[i], name, StringComparison.Ordinal)
                        || !entry.Severities[i].Equals(severity))
                        changed = true;
                }
                entry.Pawns[i] = pawn;
                entry.Names[i] = name;
                entry.Severities[i] = severity;
            }
            entry.Count = n;
            entry.DevMode = devMode;
            entry.NameColor = color;
            entry.LanguageFolder = folder;
            // 快照已换新但终值还是旧的：先作废，由 Postfix 用新终值重新点亮；
            // 若原方法随后抛异常、Postfix 不执行，下次调用必 miss 重算，绝不回填陈旧终串。
            if (changed) entry.HasResult = false;
            unchanged = !changed;
            return true;
        }

        [HarmonyPrefix]
        private static bool Prefix(Alert_CubeWithdrawal __instance, ref TaggedString __result, out bool __state)
        {
            
            // 异常四种情况都为 true；只有「放行且指纹已完整成立」才置 false。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = true;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedState entry = GetEntry(__instance);
                lock (cacheLock)
                {
                    bool unchanged;
                    if (!TryFingerprint(__instance, entry, out unchanged))
                    {
                        guardedFallbacks++;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    if (unchanged)
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = entry.Result;
                        __state = true;
                        return false;
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                __state = false;
                return true;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Alert_CubeWithdrawal __instance, bool __state, ref TaggedString __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state || __instance == null) return;
            try
            {
                CachedState entry = GetEntry(__instance);
                lock (cacheLock)
                {
                    entry.Result = __result;
                    entry.HasResult = true;
                    stores++;
                }
            }
            catch (Exception)
            {
                guardedFallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9129 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9129 目标方法缺失：Alert_CubeWithdrawal::GetExplanation()";
            if (t.DeclaringType != typeof(Alert_CubeWithdrawal))
                return "G9129 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9129 目标极性错误：实测 GetExplanation 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(TaggedString))
                return "G9129 目标返回类型异常：" + t.ReturnType.FullName + "，实测返回 Verse.TaggedString";
            if (!typeof(TaggedString).IsValueType)
                return "G9129 返回类型形态异常：Verse.TaggedString 应为值类型（__result 按 ref 绑定）";
            if (t.GetParameters().Length != 0)
                return "G9129 目标形参异常：实测零形参";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9129 目标不在 Assembly-CSharp.dll";
            if (inWithdrawalField == null)
                return "G9129 字段缺失：Alert_CubeWithdrawal.inWithdrawal";
            if (inWithdrawalField.IsStatic)
                return "G9129 字段极性错误：inWithdrawal 实测为实例字段";
            if (inWithdrawalField.FieldType != typeof(List<Pawn>))
                return "G9129 inWithdrawal 字段类型异常：" + inWithdrawalField.FieldType.FullName + "，实测 List<Pawn>";
            if (nameColorField == null)
                return "G9129 字段缺失：ColoredText.NameColor";
            if (!nameColorField.IsStatic)
                return "G9129 字段极性错误：ColoredText.NameColor 实测为静态字段";
            if (languageField == null)
                return "G9129 字段缺失：LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9129 字段极性错误：LanguageDatabase.activeLanguage 实测为静态字段";
            if (languageFolderField == null)
                return "G9129 字段缺失：" + languageField.FieldType.FullName + ".folderName";
            if (labelPrefixFunc == null)
                return "G9129 成员缺失：Verse.Pawn::get_LabelPrefix";
            if (kindLabelFunc == null)
                return "G9129 成员缺失：Verse.Pawn::get_KindLabel";
            if (severityFunc == null)
                return "G9129 成员缺失：Alert_CubeWithdrawal::GetSeverity(Verse.Pawn)";
            // 反射成员极性：委托底层 MethodInfo 的 STATIC 属性必须与实测一致。
            if (labelPrefixFunc.Method.IsStatic)
                return "G9129 成员极性错误：Verse.Pawn::get_LabelPrefix 实测为实例方法";
            if (kindLabelFunc.Method.IsStatic)
                return "G9129 成员极性错误：Verse.Pawn::get_KindLabel 实测为实例方法";
            if (!severityFunc.Method.IsStatic)
                return "G9129 成员极性错误：Alert_CubeWithdrawal::GetSeverity 实测为静态方法";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9129 锚点失败：GetExplanation 方法体不可解码 " + err;
            int listReads = 0, nameShortCalls = 0, resolveCalls = 0, severityCalls = 0, percentCalls = 0;
            int translateCalls = 0, appendLineCalls = 0, sbCtors = 0, handlerCtors = 0, handlerFormats = 0;
            int handlerLiterals = 0, handlerCloses = 0, opImplicitCalls = 0, getEnumerator = 0, moveNext = 0, getCurrent = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op == OpCodes.Ldfld)
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null && f.Name == inWithdrawalField.Name && f.DeclaringType == inWithdrawalField.DeclaringType) listReads++;
                    continue;
                }
                MethodBase mi = ins[i].Operand as MethodBase;
                if (mi == null || mi.DeclaringType == null) continue;
                string dn = mi.DeclaringType.Name;
                if (mi.DeclaringType == typeof(Pawn) && mi.Name == "get_NameShortColored") nameShortCalls++;
                else if (mi.DeclaringType == typeof(TaggedString) && mi.Name == "Resolve") resolveCalls++;
                else if (mi.DeclaringType == typeof(Alert_CubeWithdrawal) && mi.Name == "GetSeverity") severityCalls++;
                else if (mi.DeclaringType == typeof(GenText) && mi.Name == "ToStringPercent") percentCalls++;
                else if (mi.DeclaringType == typeof(Translator) && mi.Name == "Translate") translateCalls++;
                else if (mi.DeclaringType == typeof(StringBuilder) && mi.Name == "AppendLine") appendLineCalls++;
                else if (mi.DeclaringType == typeof(StringBuilder) && mi.Name == ".ctor") sbCtors++;
                else if (dn == "DefaultInterpolatedStringHandler" && mi.Name == ".ctor") handlerCtors++;
                else if (dn == "DefaultInterpolatedStringHandler" && mi.Name == "AppendFormatted") handlerFormats++;
                else if (dn == "DefaultInterpolatedStringHandler" && mi.Name == "AppendLiteral") handlerLiterals++;
                else if (dn == "DefaultInterpolatedStringHandler" && mi.Name == "ToStringAndClear") handlerCloses++;
                else if (mi.DeclaringType == typeof(TaggedString) && mi.Name == "op_Implicit") opImplicitCalls++;
                else if (dn == "List`1" && mi.Name == "GetEnumerator") getEnumerator++;
                else if (dn == "Enumerator" && mi.Name == "MoveNext") moveNext++;
                else if (dn == "Enumerator" && mi.Name == "get_Current") getCurrent++;
            }
            if (listReads == 0)
                return "G9129 锚点失败：方法体内已不读 inWithdrawal 字段（记忆化对象消失）";
            if (nameShortCalls == 0)
                return "G9129 锚点失败：方法体内已无 Pawn::get_NameShortColored 调用（成本主体消失）";
            // 自校准：一次循环体 = 一次取项 + 一次名字投影 + 一次严重度 + 一次百分比格式化，四者必一一对应。
            if (nameShortCalls != severityCalls || severityCalls != percentCalls || percentCalls != getCurrent
                || getCurrent != moveNext || moveNext != getEnumerator || getEnumerator != listReads)
                return "G9129 锚点失败：inWithdrawal 读取 " + listReads + " / 枚举器 " + getEnumerator + " / MoveNext " + moveNext
                    + " / get_Current " + getCurrent + " / NameShortColored " + nameShortCalls + " / GetSeverity " + severityCalls
                    + " / ToStringPercent " + percentCalls + " 不成一一对应（逐项投影链形态已漂移）";
            if (resolveCalls != nameShortCalls)
                return "G9129 锚点失败：NameShortColored " + nameShortCalls + " / TaggedString::Resolve " + resolveCalls + " 不配对";
            if (translateCalls < 2)
                return "G9129 锚点失败：Translator::Translate 调用点 " + translateCalls + " < 2（两段固定消息键的语言维不成立）";
            if (sbCtors != 1 || appendLineCalls != 1)
                return "G9129 锚点失败：StringBuilder 构造 " + sbCtors + " / AppendLine " + appendLineCalls + "（行拼接形态已漂移）";
            if (handlerCtors == 0)
                return "G9129 锚点失败：未识别到插值字符串处理器构造（终串拼装形态已漂移）";
            if (handlerCloses != handlerCtors)
                return "G9129 锚点失败：插值处理器构造 " + handlerCtors + " / ToStringAndClear " + handlerCloses + " 不配对";
            
            if (handlerFormats != translateCalls + 1)
                return "G9129 锚点失败：AppendFormatted " + handlerFormats + " != Translate " + translateCalls + " + 1（插值消费链已漂移）";
            if (handlerLiterals != 2)
                return "G9129 锚点失败：AppendLiteral " + handlerLiterals + " != 2（两段字面量结构已漂移）";
            if (opImplicitCalls != 1)
                return "G9129 锚点失败：TaggedString::op_Implicit " + opImplicitCalls + " != 1（返回形态已漂移）";

            // ── Prefix / Postfix 签名（Harmony 按形参名绑定，名字错即静默不挂）──
            MethodInfo pre = AccessTools.Method(typeof(G9129), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9129 Prefix 方法缺失或签名异常";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3
                || pps[0].ParameterType != typeof(Alert_CubeWithdrawal) || pps[0].Name != "__instance"
                || pps[1].ParameterType != typeof(TaggedString).MakeByRefType() || pps[1].Name != "__result"
                || pps[2].ParameterType != typeof(bool).MakeByRefType() || pps[2].Name != "__state" || !pps[2].IsOut)
                return "G9129 Prefix 形参异常：须 (Alert_CubeWithdrawal __instance, ref TaggedString __result, out bool __state)";
            MethodInfo post = AccessTools.Method(typeof(G9129), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9129 Postfix 方法缺失或签名异常";
            ParameterInfo[] qps = post.GetParameters();
            if (qps.Length != 4
                || qps[0].ParameterType != typeof(Alert_CubeWithdrawal) || qps[0].Name != "__instance"
                || qps[1].ParameterType != typeof(bool) || qps[1].Name != "__state"
                || qps[2].ParameterType != typeof(TaggedString).MakeByRefType() || qps[2].Name != "__result"
                || qps[3].ParameterType != typeof(bool) || qps[3].Name != "__runOriginal")
                return "G9129 Postfix 形参异常：须 (Alert_CubeWithdrawal __instance, bool __state, ref TaggedString __result, bool __runOriginal)";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(Alert_CubeWithdrawal), "GetExplanation_G9129_FABRICATED", Type.EmptyTypes, null) != null)
                return "G9129 负对照失败：伪造方法名被解析到";
            return null;
        }

        public static string Report()
        {
            return "G9129 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length;
        }
    }
}
