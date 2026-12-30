// ============================================================================
// G9237 · Alert_Digesting::GetExplanation()
//   消化中告警的解释串：逐 Pawn 拼名与剩余秒数 + 头尾插值翻译
//   触发频率：ON_DEMAND


//

//   类型 RimWorld.Alert_Digesting（tdPublic / tdAbstract）Extends RimWorld.Alert_Critical。



//   GetExplanation 方法体直读字段 digesting 并枚举，不调用 get_Digesting 属性（不刷新列表）。
//   逐项链（当前 IL）：pawn.SpawnedParentOrMe as Pawn → jobs.curDriver.ticksLeftThisToil（均为 public 字段）
//     → NameShortColored.Resolve() → GenText::CapitalizeFirst → GenTicks::ToStringSecondsFromTicks
//     → StringBuilder::AppendLine；终串为插值：Translate(AlertDigestionDesc) + TrimEndNewlines(sb) +
//     Translate(AlertDigestionDescAppended)。
//   ⇒ 每次调用付：StringBuilder 与逐项 Concat、CapitalizeFirst、含翻译的秒数格式化、终串插值处理与 Trim 重拼。
//
// ---- 机制 -------------------------------------------------------------------
//   Prefix 记忆化 + Postfix 存终串（ConditionalWeakTable<Alert_Digesting, CachedState>，实例 1:1、随 GC 回收）：
//     · 指纹 = 语言 folderName + DevMode + ColoredText.NameColor + digesting 计数（位置敏感）+ 逐项：
//       ticksLeftThisToil 原值、本项与 SpawnedParentOrMe 的对象身份哈希、NameShortColored 的可变输入
//       （Name.ToStringShort / LabelPrefix；Name 为空时 KindLabel）。
//       Pawn::get_LabelPrefix 当前为 private ⇒ 经 MethodInfo 反射读取，不写编译期成员引用；
//       digesting 字段为 private ⇒ 经 FieldInfo 反射读取，绝不调用 get_Digesting（那会全图重扫刷新列表）。
//     · 指纹一致 ⇒ 回填上次终串（TaggedString）并跳过原方法；不一致 ⇒ 放行，Postfix 以同一指纹存终串。
//     · ticksLeftThisToil 每 tick 递减 ⇒ 指纹至多每 tick 变一次，重建由原方法本身完成，正确性不依赖它。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 返回串逐字等：指纹覆盖输出的全部可变量（逐项名输入、秒数输入、语言、DevMode、颜色），
//     指纹相同 ⇒ 每项 NameShortColored 结果与秒数串相同 ⇒ 拼接、Trim 与插值终串相同。
//   2 被调者无随机/无存档：CALLEES（SpawnedParentOrMe / NameShortColored / Resolve / CapitalizeFirst /
//     ToStringSecondsFromTicks / Translate / TrimEndNewlines）无 Rand、无 ExposeData（实读）；
//     本方法不写任何宿主状态；指纹读取亦只读（LabelPrefix 反射调用与原 getter 的读取方式一致）。
//   3 身份与序列化不变：不改类型、不改字段、不写 digesting 列表本身（只 GetValue 读引用）。
//   4 指纹不由待消除的成本本身算出：不调 NameShortColored / Resolve / CapitalizeFirst / 秒数格式化，
//     只读构成它们的输入值与 ticksLeftThisToil。
//   5 失败即回落：成员缺失、字段为空、链路任一节为 null、任何异常 ⇒ return true 交还原生执行
//     （原方法在这些情形本来就会抛；此处只是不缓存、不改变其行为）。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   省掉的是 StringBuilder、逐项 NameShortColored（含 Colorize 与 Concat）、Resolve、CapitalizeFirst、
//   秒数串格式化（含一次 Translate）、终串插值处理器与 TrimEndNewlines 的分配；
//   指纹仍要逐项取 ToStringShort / LabelPrefix / ticks（原方法也要付的输入读取），
//   且 ticks 每 tick 变 ⇒ 同 tick 内重复构建才命中。实际收益以 Report() 的 hits/misses 读数为准。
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
using Verse.AI;

namespace RimLean
{
    [LeanModule("G9237", "消化中告警解释串：按逐项输入与剩余秒数指纹记忆化，命中即跳过逐项拼名与重拼", 2, HostGen.V17)]
    public static class G9237
    {
        public static ModuleState State;
        // 探针槽位：Slot=764（manifest 行号），仅在 Prefix 打点（Postfix 仅存档不打点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 762;

        public const string ContractId = "G9237.VC-RH-ALERT_LABEL_EXPLANATION_BUILD.digesting-explain-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.Alert_Digesting::GetExplanation@0x0600B5E5"
            + "（实测：实例虚方法 / 零形参 / 返回 Verse.TaggedString / codeSize 226 / 66 条指令 / MethodDef token 逐字吻合）。"
            + "消除的成本：每次调用 1 个 StringBuilder、逐项 NameShortColored（含 Colorize 与拼接）与 Resolve、"
            + "GenText::CapitalizeFirst、含翻译的秒数格式化、终串插值处理器与 TrimEndNewlines 重拼。"
            + "做法：Prefix 以「语言 + DevMode + NameColor + digesting 逐序的 ticksLeftThisToil 与名输入」算指纹，"
            + "一致即回填终串并跳过原方法；Postfix 以同一指纹存入 ConditionalWeakTable（实例 1:1、随 GC 回收）。"
            + "只直读字段枚举、从不调用 get_Digesting（避免全图重扫刷新列表）。"
            + "严格等价依据：指纹覆盖全部可变量且不由待消除成本算出；被调者无 Rand、无存档读写；失败或异常一律 return true 回落。"
            + "触发条件：告警面板构建解释串（ON_DEMAND）。";

        private static MethodInfo targetMethod;
        private static FieldInfo digestingField;
        private static FieldInfo nameColorField;
        private static FieldInfo languageField;
        private static FieldInfo languageFolderField;
        private static MethodInfo labelPrefixGetter;
        private static MethodInfo nameShortGetter;
        private static FieldInfo jobsField;
        private static FieldInfo curDriverField;
        private static FieldInfo ticksField;
        private static bool resolved;

        private sealed class CachedState
        {
            public string Fingerprint;
            public TaggedString Result;
            public bool HasResult;
        }

        private static readonly object cacheLock = new object();
        private static readonly ConditionalWeakTable<Alert_Digesting, CachedState> cache =
            new ConditionalWeakTable<Alert_Digesting, CachedState>();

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
                targetMethod = AccessTools.Method(typeof(Alert_Digesting), "GetExplanation", Type.EmptyTypes, null);
                digestingField = AccessTools.Field(typeof(Alert_Digesting), "digesting");
                nameColorField = AccessTools.Field(typeof(ColoredText), "NameColor");
                languageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                if (languageField != null)
                    languageFolderField = AccessTools.Field(languageField.FieldType, "folderName");
                // 实读：Pawn::get_LabelPrefix 为 private（mdPrivate=True），编译期引用不到，只能反射。
                labelPrefixGetter = AccessTools.PropertyGetter(typeof(Pawn), "LabelPrefix");
                nameShortGetter = AccessTools.PropertyGetter(typeof(Pawn), "NameShortColored");
                jobsField = AccessTools.Field(typeof(Pawn), "jobs");
                curDriverField = AccessTools.Field(typeof(Pawn_JobTracker), "curDriver");
                ticksField = AccessTools.Field(typeof(JobDriver), "ticksLeftThisToil");
            }
            catch (Exception)
            {
                targetMethod = null;
                digestingField = null;
                nameColorField = null;
                languageField = null;
                languageFolderField = null;
                labelPrefixGetter = null;
                nameShortGetter = null;
                jobsField = null;
                curDriverField = null;
                ticksField = null;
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
            MethodInfo pre = AccessTools.Method(typeof(G9237), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9237), "Postfix", null, null);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static CachedState GetEntry(Alert_Digesting instance)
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

        // 指纹只读 NameShortColored 与秒数串的输入，不调用 NameShortColored 本身（否则命中仍付成本）。
        // 返回 null 表示输入链断裂（任一节为 null）：调用方放行原方法、且不缓存其结果。
        private static string Fingerprint(Alert_Digesting instance)
        {
            if (digestingField == null || labelPrefixGetter == null || nameColorField == null || languageField == null || languageFolderField == null)
                return null;
            List<Pawn> list = digestingField.GetValue(instance) as List<Pawn>;
            if (list == null) return null;
            object color = nameColorField.GetValue(null);
            object language = languageField.GetValue(null);
            string folder = language == null
                ? "<nolang>"
                : ((languageFolderField.GetValue(language) as string) ?? "<nofolder>");
            StringBuilder b = new StringBuilder(64 + list.Count * 48);
            b.Append(folder).Append('|');
            b.Append(Prefs.DevMode ? '1' : '0').Append('|');
            b.Append(color == null ? "<nocolor>" : color.ToString()).Append('|');
            b.Append(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                Pawn p = list[i];
                if (p == null) return null;
                Pawn parentPawn = p.SpawnedParentOrMe as Pawn;
                if (parentPawn == null) return null;
                Pawn_JobTracker jobs = parentPawn.jobs;
                if (jobs == null) return null;
                JobDriver driver = jobs.curDriver;
                if (driver == null) return null;
                b.Append('|');
                b.Append(driver.ticksLeftThisToil);
                b.Append((char)1);
                b.Append(RuntimeHelpers.GetHashCode(p));
                b.Append((char)1);
                b.Append(RuntimeHelpers.GetHashCode(parentPawn));
                b.Append((char)1);
                Verse.Name n = p.Name;
                if (n != null)
                {
                    b.Append(n.ToStringShort);
                    b.Append((char)1).Append((string)labelPrefixGetter.Invoke(p, null));
                }
                else
                {
                    b.Append("<noname>");
                    b.Append((char)1).Append((string)labelPrefixGetter.Invoke(p, null));
                    b.Append((char)1).Append(p.KindLabel);
                }
            }
            return b.ToString();
        }

        [HarmonyPrefix]
        private static bool Prefix(Alert_Digesting __instance, ref TaggedString __result, out string __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string fingerprint = Fingerprint(__instance);
                if (fingerprint == null) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedState entry = GetEntry(__instance);
                TaggedString cached = default(TaggedString);
                bool hasCached = false;
                lock (cacheLock)
                {
                    if (entry.HasResult && entry.Fingerprint == fingerprint)
                    {
                        cached = entry.Result;
                        hasCached = true;
                    }
                }
                if (hasCached)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __state = fingerprint;
                    __result = cached;
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                __state = fingerprint;
                return true;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Alert_Digesting __instance, string __state, ref TaggedString __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == null || __instance == null) return;
            try
            {
                CachedState entry = GetEntry(__instance);
                lock (cacheLock)
                {
                    entry.Fingerprint = __state;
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
                return "G9237 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9237 目标方法缺失：Alert_Digesting::GetExplanation()";
            if (t.DeclaringType != typeof(Alert_Digesting))
                return "G9237 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9237 目标极性错误：实读 GetExplanation 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(TaggedString))
                return "G9237 目标返回类型异常：" + t.ReturnType.FullName + "，实读 Verse.TaggedString";
            if (!typeof(TaggedString).IsValueType)
                return "G9237 返回类型形态异常：Verse.TaggedString 应为值类型（__result 按 ref 绑定）";
            if (t.GetParameters().Length != 0)
                return "G9237 目标形参异常：实读零形参";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9237 目标不在 Assembly-CSharp.dll";
            if (digestingField == null)
                return "G9237 字段缺失：Alert_Digesting.digesting";
            if (digestingField.IsStatic)
                return "G9237 字段极性错误：digesting 为实例字段";
            if (digestingField.FieldType != typeof(List<Pawn>))
                return "G9237 digesting 字段类型异常：" + digestingField.FieldType.FullName + "，实读 List<Pawn>";
            if (nameColorField == null)
                return "G9237 字段缺失：ColoredText.NameColor";
            if (!nameColorField.IsStatic)
                return "G9237 字段极性错误：ColoredText.NameColor 为静态字段";
            if (languageField == null)
                return "G9237 字段缺失：LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9237 字段极性错误：LanguageDatabase.activeLanguage 为静态字段";
            if (languageFolderField == null)
                return "G9237 字段缺失：" + languageField.FieldType.FullName + ".folderName";
            if (labelPrefixGetter == null)
                return "G9237 成员缺失：Verse.Pawn::get_LabelPrefix";
            if (labelPrefixGetter.IsStatic)
                return "G9237 成员极性错误：Verse.Pawn::get_LabelPrefix 为实例方法";
            if (labelPrefixGetter.ReturnType != typeof(string) || labelPrefixGetter.GetParameters().Length != 0)
                return "G9237 成员签名异常：Verse.Pawn::get_LabelPrefix 须为 string 零参";
            if (nameShortGetter == null)
                return "G9237 成员缺失：Verse.Pawn::get_NameShortColored";
            if (nameShortGetter.IsStatic)
                return "G9237 成员极性错误：Verse.Pawn::get_NameShortColored 为实例方法";
            if (jobsField == null)
                return "G9237 字段缺失：Verse.Pawn.jobs";
            if (jobsField.IsStatic)
                return "G9237 字段极性错误：Pawn.jobs 为实例字段";
            if (jobsField.FieldType != typeof(Pawn_JobTracker))
                return "G9237 jobs 字段类型异常：" + jobsField.FieldType.FullName + "，实读 Verse.AI.Pawn_JobTracker";
            if (curDriverField == null)
                return "G9237 字段缺失：Verse.AI.Pawn_JobTracker.curDriver";
            if (curDriverField.IsStatic)
                return "G9237 字段极性错误：Pawn_JobTracker.curDriver 为实例字段";
            if (curDriverField.FieldType != typeof(JobDriver))
                return "G9237 curDriver 字段类型异常：" + curDriverField.FieldType.FullName + "，实读 Verse.AI.JobDriver";
            if (ticksField == null)
                return "G9237 字段缺失：Verse.AI.JobDriver.ticksLeftThisToil";
            if (ticksField.IsStatic)
                return "G9237 字段极性错误：JobDriver.ticksLeftThisToil 为实例字段";
            if (ticksField.FieldType != typeof(int))
                return "G9237 ticksLeftThisToil 字段类型异常：" + ticksField.FieldType.FullName + "，实读 int";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9237 锚点失败：GetExplanation 方法体不可解码 " + err;
            int digestingReads = 0, listGetEnum = 0, spawnedCalls = 0, jobsReads = 0, curDriverReads = 0;
            int ticksReads = 0, nameShortCalls = 0, resolveCalls = 0, capitalizeCalls = 0, appendLineCalls = 0;
            int translateCalls = 0, trimCalls = 0, handlerCtors = 0, handlerCloses = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op == OpCodes.Ldfld)
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null && f.DeclaringType != null)
                    {
                        if (f.Name == digestingField.Name && f.DeclaringType == digestingField.DeclaringType) digestingReads++;
                        else if (f.Name == jobsField.Name && f.DeclaringType == jobsField.DeclaringType) jobsReads++;
                        else if (f.Name == curDriverField.Name && f.DeclaringType == curDriverField.DeclaringType) curDriverReads++;
                        else if (f.Name == ticksField.Name && f.DeclaringType == ticksField.DeclaringType) ticksReads++;
                    }
                    continue;
                }
                
                // 操作数解析成 ConstructorInfo（MethodBase 子类）：必须按 MethodBase 取，否则恒匹配不到。
                MethodBase mi = ins[i].Operand as MethodBase;
                if (mi == null || mi.DeclaringType == null) continue;
                if (mi.Name == "GetEnumerator") listGetEnum++;
                else if (mi.DeclaringType == typeof(Thing) && mi.Name == "get_SpawnedParentOrMe") spawnedCalls++;
                else if (mi.DeclaringType == typeof(Pawn) && mi.Name == "get_NameShortColored") nameShortCalls++;
                else if (mi.DeclaringType == typeof(TaggedString) && mi.Name == "Resolve") resolveCalls++;
                else if (mi.DeclaringType == typeof(GenText) && mi.Name == "CapitalizeFirst") capitalizeCalls++;
                else if (mi.DeclaringType == typeof(StringBuilder) && mi.Name == "AppendLine") appendLineCalls++;
                else if (mi.DeclaringType == typeof(Translator) && mi.Name == "Translate") translateCalls++;
                else if (mi.DeclaringType == typeof(GenText) && mi.Name == "TrimEndNewlines") trimCalls++;
                else if (mi.Name == ".ctor" && mi.DeclaringType.Name == "DefaultInterpolatedStringHandler") handlerCtors++;
                else if (mi.Name == "ToStringAndClear" && mi.DeclaringType.Name == "DefaultInterpolatedStringHandler") handlerCloses++;
            }
            if (digestingReads == 0)
                return "G9237 锚点失败：方法体内已不读 digesting 字段（记忆化对象消失）";
            // 自校准：每次枚举都必先读一次 digesting 字段，不按历史计数硬编码。
            if (digestingReads != listGetEnum)
                return "G9237 锚点失败：digesting 读取 " + digestingReads + " / List.GetEnumerator " + listGetEnum + " 不成一一对应（枚举形态已漂移）";
            // 自校准：逐项链上每一节每项恰执行一次：父级解析 → jobs → curDriver → ticks → 名 → Resolve → 首字母 → 追加行。
            if (jobsReads == 0 || jobsReads != curDriverReads || curDriverReads != ticksReads
                || ticksReads != spawnedCalls || spawnedCalls != nameShortCalls || nameShortCalls != resolveCalls
                || resolveCalls != capitalizeCalls || capitalizeCalls != appendLineCalls)
                return "G9237 锚点失败：逐项链计数 jobs " + jobsReads + " / curDriver " + curDriverReads + " / ticks " + ticksReads
                    + " / SpawnedParentOrMe " + spawnedCalls + " / NameShortColored " + nameShortCalls + " / Resolve " + resolveCalls
                    + " / CapitalizeFirst " + capitalizeCalls + " / AppendLine " + appendLineCalls + " 不成一一对应（逐项拼装形态已漂移）";
            if (translateCalls == 0)
                return "G9237 锚点失败：无 Translator::Translate 调用点（语言维不成立）";
            if (handlerCtors == 0)
                return "G9237 锚点失败：未识别到插值字符串处理器构造（终串拼装形态已漂移）";
            // 自校准：每个构造的处理器必被 ToStringAndClear 收口一次、且终串必经一次 TrimEndNewlines。
            if (handlerCloses != handlerCtors || trimCalls != handlerCtors)
                return "G9237 锚点失败：处理器构造 " + handlerCtors + " / ToStringAndClear " + handlerCloses + " / TrimEndNewlines " + trimCalls + " 不配对（终串拼装形态已漂移）";

            // ── Prefix / Postfix 签名（Harmony 按形参名绑定，名字错即静默不挂）──
            MethodInfo pre = AccessTools.Method(typeof(G9237), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9237 Prefix 方法缺失或签名异常";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3
                || pps[0].ParameterType != typeof(Alert_Digesting) || pps[0].Name != "__instance"
                || pps[1].ParameterType != typeof(TaggedString).MakeByRefType() || pps[1].Name != "__result"
                || pps[2].ParameterType != typeof(string).MakeByRefType() || pps[2].Name != "__state" || !pps[2].IsOut)
                return "G9237 Prefix 形参异常：须 (Alert_Digesting __instance, ref TaggedString __result, out string __state)";
            MethodInfo post = AccessTools.Method(typeof(G9237), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9237 Postfix 方法缺失或签名异常";
            ParameterInfo[] qps = post.GetParameters();
            if (qps.Length != 4
                || qps[0].ParameterType != typeof(Alert_Digesting) || qps[0].Name != "__instance"
                || qps[1].ParameterType != typeof(string) || qps[1].Name != "__state"
                || qps[2].ParameterType != typeof(TaggedString).MakeByRefType() || qps[2].Name != "__result"
                || qps[3].ParameterType != typeof(bool) || qps[3].Name != "__runOriginal")
                return "G9237 Postfix 形参异常：须 (Alert_Digesting __instance, string __state, ref TaggedString __result, bool __runOriginal)";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(Alert_Digesting), "GetExplanation_G9237_FABRICATED", Type.EmptyTypes, null) != null)
                return "G9237 负对照失败：伪造方法名被解析到";
            return null;
        }

        public static string Report()
        {
            return "G9237 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length;
        }
    }
}
