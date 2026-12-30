// ============================================================================
// G9239 · Alert_MeatHunger::GetExplanation()
//   饥饿吃肉告警的解释串：复用 StringBuilder 逐行追加彩色短名 + 末尾整串重拼
//   S1_P110（Tier_S1_Fast）· 原批 Batch_10 [036/170] · 频率 ON_DEMAND


//

//   类型 RimWorld.Alert_MeatHunger : RimWorld.Alert_Critical（tdPublic=True）




//   实例字段 targets : System.Collections.Generic.List`1<Verse.Pawn>、sb : System.Text.StringBuilder
//   CALLEES（当前版本）：StringBuilder::set_Length、List`1::GetEnumerator/get_Current/MoveNext/Dispose、
//     Pawn::get_NameShortColored、TaggedString::Resolve、String::Concat、StringBuilder::AppendLine、
//     StringBuilder::ToString、GenText::TrimEndNewlines、Translator::Translate ×2、
//     DefaultInterpolatedStringHandler::.ctor/AppendLiteral/AppendFormatted/ToStringAndClear、TaggedString::op_Implicit。
//   ⇒ 每次调用都要付：逐项一次 NameShortColored（内含 ColoredText::Colorize 与拼接）+ Concat + AppendLine
//     + sb.ToString() 整串拷贝 + TrimEndNewlines + 插值处理器与终串。
//   sb 的其它消费者（当前版本全类型普查）：只有 .ctor（初始化）与 GetExplanation（3 处读写）；GetReport 零访问。
//     ⇒ 跳过本方法只会让 sb 停在上次内容，而本方法入口第一件事就是 set_Length(0)，不会串味。
//
// ---- 机制 -------------------------------------------------------------------
//   Prefix 记忆化 + 只读 Postfix：
//     · 指纹 = 语言 folderName + DevMode + ColoredText.NameColor + targets.Count 与逐序各项的
//       NameShortColored 可变输入（Name.ToStringShort / LabelPrefix / Name 为空时的 KindLabel）；
//       Pawn::get_LabelPrefix 当前版本为 private（mdPrivate=True）⇒ 经 MethodInfo 反射读取，不写编译期成员引用。
//     · 指纹一致 ⇒ 回填上次终串并跳过原方法（return false）；不一致 ⇒ 放行，Postfix 以同一指纹存终串。
//     · 载体 ConditionalWeakTable<告警实例, CachedState>：1:1 实例绑定、随实例 GC 回收；只存终值（TaggedString），不存可变 sb。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 返回串逐字等：指纹覆盖输出的全部可变量（targets 顺序与逐项投影输入、语言、颜色、DevMode），
//     指纹相同 ⇒ 每项 NameShortColored 结果相同 ⇒ 逐行内容相同 ⇒ sb 内容与末尾重拼相同。
//   2 被调者无随机/无存档：CALLEES 无 Rand、无 ExposeData（当前版本实读）。
//   3 身份与序列化不变：不改类型、不改字段；sb 被跳过的副作用经上条普查确认无其它消费者。
//   4 指纹不由待消除成本本体算出：不调 NameShortColored / TrimEndNewlines / ToString。
//   5 失败即回落：解析失败、字段缺失、任何异常 ⇒ return true 交还原生执行。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   省掉的是 Colorize、Concat、AppendLine、整串 ToString 拷贝、TrimEndNewlines、插值处理器与终串的分配；
//   指纹本身仍要逐项取 ToStringShort / LabelPrefix（原方法也要付的输入读取），故收益上限是「上述分配与拷贝」，
//   不是「逐项全免」。实际收益以 Report() 的 hits/misses 与探针读数为准。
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
    [LeanModule("G9239", "饥饿吃肉告警解释串：按输入指纹记忆化，命中即跳过逐行彩色名与整串重拼", 1, HostGen.V17)]
    public static class G9239
    {
        public static ModuleState State;
        private const int Slot = 764;

        public const string ContractId = "G9239.VC-RH-ALERT_LABEL_EXPLANATION_BUILD.meathunger-explain-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.Alert_MeatHunger::GetExplanation@0x0600B5E9"
            + "（当前版本实测：实例方法 / 零形参 / 返回 Verse.TaggedString / codeSize 198 / 59 条指令 / MethodDef token 逐字吻合）。"
            + "消除的成本：逐项一次 NameShortColored（含 ColoredText::Colorize）、String::Concat、AppendLine、"
            + "StringBuilder::ToString 整串拷贝、GenText::TrimEndNewlines、插值处理器与终串分配。"
            + "做法：Prefix 以「语言 + DevMode + NameColor + targets 逐序投影输入」算指纹，一致即回填终串并跳过原方法；"
            + "Postfix 以同一指纹存入 ConditionalWeakTable（实例 1:1、随 GC 回收），只存终串不存可变 sb。"
            + "严格等价依据：指纹覆盖全部可变量且不由待消除成本算出；被调者无 Rand、无存档读写；"
            + "sb 的其它消费者经当前版本全类型普查为零（入口即清零）⇒ 跳过不串味；失败或异常一律 return true 回落。"
            + "触发条件：告警面板构建解释串（ON_DEMAND）。";

        private static MethodInfo targetMethod;
        private static FieldInfo targetsField;
        private static FieldInfo sbField;
        private static FieldInfo nameColorField;
        private static FieldInfo languageField;
        private static FieldInfo languageFolderField;
        private static MethodInfo labelPrefixGetter;
        private static bool resolved;

        private sealed class CachedState
        {
            public string Fingerprint;
            public TaggedString Result;
            public bool HasResult;
        }

        private static readonly object cacheLock = new object();
        private static readonly ConditionalWeakTable<object, CachedState> cache =
            new ConditionalWeakTable<object, CachedState>();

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
                targetMethod = AccessTools.Method(typeof(Alert_MeatHunger), "GetExplanation", Type.EmptyTypes, null);
                targetsField = AccessTools.Field(typeof(Alert_MeatHunger), "targets");
                sbField = AccessTools.Field(typeof(Alert_MeatHunger), "sb");
                nameColorField = AccessTools.Field(typeof(ColoredText), "NameColor");
                languageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                if (languageField != null)
                    languageFolderField = AccessTools.Field(languageField.FieldType, "folderName");
                // 当前版本实读：Pawn::get_LabelPrefix 为 private（mdPrivate=True），编译期引用不到，只能反射。
                labelPrefixGetter = AccessTools.PropertyGetter(typeof(Pawn), "LabelPrefix");
            }
            catch (Exception)
            {
                targetMethod = null;
                targetsField = null;
                sbField = null;
                nameColorField = null;
                languageField = null;
                languageFolderField = null;
                labelPrefixGetter = null;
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
            MethodInfo pre = AccessTools.Method(typeof(G9239), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9239), "Postfix", null, null);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static CachedState GetEntry(object instance)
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

        // 指纹只读 NameShortColored 的输入，不调用 NameShortColored 本身（否则命中仍付成本）。
        private static string Fingerprint(object instance)
        {
            List<Pawn> targets = targetsField.GetValue(instance) as List<Pawn>;
            if (targets == null || labelPrefixGetter == null) return null;
            object color = nameColorField.GetValue(null);
            object language = languageField.GetValue(null);
            string folder = language == null
                ? "<nolang>"
                : ((languageFolderField.GetValue(language) as string) ?? "<nofolder>");
            StringBuilder b = new StringBuilder(64 + targets.Count * 32);
            b.Append(folder).Append('|');
            b.Append(Prefs.DevMode ? '1' : '0').Append('|');
            b.Append(color == null ? "<nocolor>" : color.ToString()).Append('|');
            b.Append(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                Pawn p = targets[i];
                b.Append('|');
                if (p == null) { b.Append("<null>"); continue; }
                Verse.Name n = p.Name;
                if (n != null)
                {
                    b.Append(n.ToStringShort);
                    b.Append('\u0001').Append((string)labelPrefixGetter.Invoke(p, null));
                }
                else
                {
                    b.Append("<noname>");
                    b.Append('\u0001').Append((string)labelPrefixGetter.Invoke(p, null));
                    b.Append('\u0001').Append(p.KindLabel);
                }
            }
            return b.ToString();
        }

        [HarmonyPrefix]
        private static bool Prefix(Alert_MeatHunger __instance, ref TaggedString __result, out string __state)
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
        private static void Postfix(Alert_MeatHunger __instance, string __state, ref TaggedString __result, bool __runOriginal)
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
                return "G9239 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9239 目标方法缺失：Alert_MeatHunger::GetExplanation()";
            if (t.DeclaringType != typeof(Alert_MeatHunger))
                return "G9239 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9239 目标极性错误：当前版本实读 GetExplanation 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(TaggedString))
                return "G9239 目标返回类型异常：" + t.ReturnType.FullName + "，当前版本实读 Verse.TaggedString";
            if (!typeof(TaggedString).IsValueType)
                return "G9239 返回类型形态异常：Verse.TaggedString 当前版本应为值类型（__result 按 ref 绑定）";
            if (t.GetParameters().Length != 0)
                return "G9239 目标形参异常：当前版本实读零形参";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9239 目标不在 Assembly-CSharp.dll";
            if (targetsField == null)
                return "G9239 字段缺失：Alert_MeatHunger.targets";
            if (targetsField.IsStatic)
                return "G9239 字段极性错误：targets 当前版本为实例字段";
            if (targetsField.FieldType != typeof(List<Pawn>))
                return "G9239 targets 字段类型异常：" + targetsField.FieldType.FullName + "，当前版本实读 List<Pawn>";
            if (sbField == null)
                return "G9239 字段缺失：Alert_MeatHunger.sb";
            if (sbField.IsStatic)
                return "G9239 字段极性错误：sb 当前版本为实例字段";
            if (sbField.FieldType != typeof(StringBuilder))
                return "G9239 sb 字段类型异常：" + sbField.FieldType.FullName + "，当前版本实读 StringBuilder";
            if (nameColorField == null)
                return "G9239 字段缺失：ColoredText.NameColor";
            if (!nameColorField.IsStatic)
                return "G9239 字段极性错误：ColoredText.NameColor 当前版本为静态字段";
            if (languageField == null)
                return "G9239 字段缺失：LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9239 字段极性错误：LanguageDatabase.activeLanguage 当前版本为静态字段";
            if (languageFolderField == null)
                return "G9239 字段缺失：" + languageField.FieldType.FullName + ".folderName";
            if (labelPrefixGetter == null)
                return "G9239 成员缺失：Verse.Pawn::get_LabelPrefix";
            if (labelPrefixGetter.IsStatic)
                return "G9239 成员极性错误：Verse.Pawn::get_LabelPrefix 当前版本为实例方法";
            if (labelPrefixGetter.ReturnType != typeof(string) || labelPrefixGetter.GetParameters().Length != 0)
                return "G9239 成员签名异常：Verse.Pawn::get_LabelPrefix 须为 string 零参";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9239 锚点失败：GetExplanation 方法体不可解码 " + err;
            int sbReads = 0, lengthClears = 0, moveNextCalls = 0, nameShortCalls = 0, trimCalls = 0, concatCalls = 0, translateCalls = 0, handlerCtors = 0, handlerCloses = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op == OpCodes.Ldfld)
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null && f.Name == sbField.Name && f.DeclaringType == sbField.DeclaringType) sbReads++;
                    continue;
                }
                
                // 该操作数解析成 ConstructorInfo（MethodBase 的子类，不是 MethodInfo）⇒ 必须按 MethodBase 取，
                // 否则 .ctor 永远匹配不到、handlerCtors 恒 0。
                MethodBase mi = ins[i].Operand as MethodBase;
                if (mi == null || mi.DeclaringType == null) continue;
                if (mi.DeclaringType == typeof(StringBuilder))
                {
                    if (mi.Name == "set_Length") lengthClears++;
                }
                else if (mi.DeclaringType == typeof(Pawn) && mi.Name == "get_NameShortColored") nameShortCalls++;
                else if (mi.Name == "MoveNext") moveNextCalls++;
                else if (mi.DeclaringType == typeof(GenText) && mi.Name == "TrimEndNewlines") trimCalls++;
                else if (mi.DeclaringType == typeof(string) && mi.Name == "Concat") concatCalls++;
                else if (mi.DeclaringType == typeof(Translator) && mi.Name == "Translate") translateCalls++;
                else if (mi.Name == ".ctor" && mi.DeclaringType.Name == "DefaultInterpolatedStringHandler") handlerCtors++;
                else if (mi.Name == "ToStringAndClear" && mi.DeclaringType.Name == "DefaultInterpolatedStringHandler") handlerCloses++;
            }
            if (moveNextCalls == 0)
                return "G9239 锚点失败：方法体内已无 targets 枚举循环（记忆化对象消失）";
            if (nameShortCalls != moveNextCalls)
                return "G9239 锚点失败：逐项短名投影 " + nameShortCalls + " 处与枚举循环 " + moveNextCalls
                    + " 不成一一对应（循环形态已漂移）";
            if (lengthClears != 1)
                return "G9239 锚点失败：sb 清零点 " + lengthClears + " 处（sb 复用前提不成立）";
            if (sbReads < moveNextCalls + 1)
                return "G9239 锚点失败：sb 读取 " + sbReads + " 处 < 循环 " + moveNextCalls + " + 1（追加链形态已漂移）";
            if (trimCalls != 1)
                return "G9239 锚点失败：GenText::TrimEndNewlines 调用点 " + trimCalls + " 处（当前版本结构应为 1 处）";
            if (concatCalls != 1)
                return "G9239 锚点失败：String::Concat 调用点 " + concatCalls + " 处（当前版本结构应为 1 处）";
            if (translateCalls == 0)
                return "G9239 锚点失败：无 Translator::Translate 调用点（语言维不成立）";
            if (handlerCtors == 0)
                return "G9239 锚点失败：未识别到插值字符串处理器构造（终串拼装形态已漂移）";
            // 自校准：每个构造的处理器必被 ToStringAndClear 收口一次，不按历史计数硬编码。
            if (handlerCloses != handlerCtors)
                return "G9239 锚点失败：插值处理器构造 " + handlerCtors + " / ToStringAndClear " + handlerCloses + " 不配对（终串拼装形态已漂移）";

            // ── Prefix / Postfix 签名（Harmony 按形参名绑定，名字错即静默不挂）──
            MethodInfo pre = AccessTools.Method(typeof(G9239), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9239 Prefix 方法缺失或签名异常";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3
                || pps[0].ParameterType != typeof(Alert_MeatHunger) || pps[0].Name != "__instance"
                || pps[1].ParameterType != typeof(TaggedString).MakeByRefType() || pps[1].Name != "__result"
                || pps[2].ParameterType != typeof(string).MakeByRefType() || pps[2].Name != "__state" || !pps[2].IsOut)
                return "G9239 Prefix 形参异常：须 (Alert_MeatHunger __instance, ref TaggedString __result, out string __state)";
            MethodInfo post = AccessTools.Method(typeof(G9239), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9239 Postfix 方法缺失或签名异常";
            ParameterInfo[] qps = post.GetParameters();
            if (qps.Length != 4
                || qps[0].ParameterType != typeof(Alert_MeatHunger) || qps[0].Name != "__instance"
                || qps[1].ParameterType != typeof(string) || qps[1].Name != "__state"
                || qps[2].ParameterType != typeof(TaggedString).MakeByRefType() || qps[2].Name != "__result"
                || qps[3].ParameterType != typeof(bool) || qps[3].Name != "__runOriginal")
                return "G9239 Postfix 形参异常：须 (Alert_MeatHunger __instance, string __state, ref TaggedString __result, bool __runOriginal)";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(Alert_MeatHunger), "GetExplanation_G9239_FABRICATED", Type.EmptyTypes, null) != null)
                return "G9239 负对照失败：伪造方法名被解析到";
            return null;
        }

        public static string Report()
        {
            return "G9239 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " fallbacks=" + guardedFallbacks + " targets=" + Targets().Length;
        }
    }
}
