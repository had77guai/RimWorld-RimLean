// ============================================================================
// G9278 · 血源素提示文本逐实例缓存


//   调用形态 ON_DEMAND · VC-RH-GIZMO_TOOLTIP_STRING_BUILD
//




//   改用长度双路互证 + 指令次序自校准，见 Validate)。
//   方法体指令骨架：tmpDrainGenes.Clear() → 标题行（CapitalizeFirst(ResourceLabel)
//   经静态 TipSectionTitleColor 做 Colorize + ValueForDisplay/MaxForDisplay）→
//   按 pawn.IsColonistPlayerControlled / IsPrisonerOfColony 与 targetValue
//   二选一追加取舍行（PostProcessValue）→ 遍历 gizmo.drainGenes 收集 CanOffset
//   元素进 tmpDrainGenes 并汇总 → DrainRate/RegenerationRate 行 + 逐元素
//   CapitalizeFirst(DisplayLabel) + ToStringWithSign(PostProcessValue(...)) →
//   resourceDescription 非空时以 Named(pawn, "PAWN") 做 Formatted 后追加。
//   关键类型事实（当前版本）：
//     - gizmo 基类 GeneGizmo_Resource 的 gene / drainGenes 是 protected 实例字段
//       （GeneGizmo_ResourceHemogen 自身的 tmpDrainGenes 是 private 实例字段），
//       故只能走已解析 FieldInfo 读取，本模块不直点 protected 成员；
//     - Verse.Gene.pawn / def、Gene_Resource.targetValue、GeneDef.resourceDescription、


//     - Gene_Resource.ValueForDisplay / MaxForDisplay 当前返回 int（经
//       PostProcessValue(float) 取整），Pawn 两谓词是实例属性 getter，
//       IGeneResourceDrain 的 CanOffset / ResourceLossPerDay / DisplayLabel 是
//       接口属性 getter。
//
// ── 本模块做法 ──────────────────────────────────────────────────────────────
//   以 gizmo 实例为 ConditionalWeakTable 弱键，缓存一次完整返回串。Prefix 每次
//   先全量重读键（gene 引用、pawn 引用、ResourceLabel、ValueForDisplay、
//   MaxForDisplay、targetValue 位模式、TipSectionTitleColor 四通道位模式、
//   IsColonistPlayerControlled、IsPrisonerOfColony、drainGenes 列表引用与逐元素
//   (引用 + CanOffset + ResourceLossPerDay 位模式 + DisplayLabel)、
//   resourceDescription、activeLanguage 引用、Prefs.DevMode），与缓存键逐项全等
//   才命中：置 __result 为缓存串并 return false，命中路径不触碰 tmpDrainGenes

//   末尾 foreach，与本方法当前 IL 一致，无二次读取面；未命中时原方法入口照常
//   Clear + 重填）。未命中放行原方法，Postfix 以进入时键复核（调用期间键变
//   即丢弃）后回填 __result。
//


//      PostProcessValue 均已返回 int，显示值本身即分档结果，故键直接用
//      int 值全等 + targetValue / ResourceLossPerDay 原始位模式，严格强于
//      「未跨阈值复用」的猜测分档，不存在越阈值不更新的风险。

//      本身，经反射调用仍会进入补丁造成自循环）。故改为每次 Prefix 全键重读（与缓存全等
//      才命中）+ Validate 的 IL 长度双路互证与指令次序自校准；不做假对比。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   gene/pawn/def 缺失、drainGenes 元素为空引用等「原版会抛错或不可键控」的
//   情形一律 return true 交还原生（保持原版含抛错在内的全部可观测行为）；
//   任何异常记 fallback 并回落原版；校验失败不挂载。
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
    [LeanModule("G9278", "血源素提示文本逐实例缓存", 2, HostGen.V17)]
    public static class G9278
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（776）；记录点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=键全等命中交串 / Miss=放行原版含读键失败；异常 catch 路不计）。
        private const int Slot = 773;
        public const string ContractId = "G9278.VC-RH-GIZMO_TOOLTIP_STRING_BUILD.hemogen-tooltip-cache.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.GeneGizmo_ResourceHemogen::GetTooltip@0x0600D1FE："
            + "原方法每次调用都 Clear 后全量遍历 drainGenes 收集可抵扣元素，并重复做 ResourceLabel 与逐元素 "
            + "DisplayLabel 的 CapitalizeFirst 加 Colorize、多次 Translate 与 Resolve、ValueForDisplay/MaxForDisplay/"
            + "PostProcessValue 求值与逐段字符串拼接。"
            + "本模块以 gizmo 实例为弱键缓存一次完整返回串，键含 gene/pawn 引用、ResourceLabel、两个显示整数、"
            + "targetValue 位模式、标题颜色四通道位模式、殖民者/俘虏谓词、drainGenes 列表与逐元素"
            + "(引用、CanOffset、ResourceLossPerDay 位模式、DisplayLabel)、resourceDescription、activeLanguage 与 DevMode；"
            + "命中即置结果短路且不触碰 tmpDrainGenes，未命中放行原方法并在后缀复核回填。"
            + "严格等价：返回串逐字符不变，纯读无 RNG 无存档，任何异常回落原生执行。";

        private struct DrainSlot
        {
            public IGeneResourceDrain Drain;
            public string Label;
            public int LossBits;
            public bool CanOffset;
        }

        private sealed class Cached
        {
            public Key K;
            public string Text;
            public bool Valid;
        }

        private struct Pending
        {
            public Key K;
            public bool Armed;
        }

        private struct Key
        {
            public Gene_Resource Gene;
            public Pawn Pawn;
            public object Lang;
            public List<IGeneResourceDrain> DrainList;
            public DrainSlot[] Slots;
            public int SlotCount;
            public string ResourceLabel;
            public string ResourceDescription;
            public int ValueForDisplay;
            public int MaxForDisplay;
            public int TargetBits;
            public int TipR;
            public int TipG;
            public int TipB;
            public int TipA;
            public bool Colonist;
            public bool Prisoner;
            public bool Dev;

            public bool SameAs(ref Key o)
            {
                if (!ReferenceEquals(Gene, o.Gene)) return false;
                if (!ReferenceEquals(Pawn, o.Pawn)) return false;
                if (!ReferenceEquals(Lang, o.Lang)) return false;
                if (!ReferenceEquals(DrainList, o.DrainList)) return false;
                if (!StrEq(ResourceLabel, o.ResourceLabel)) return false;
                if (!StrEq(ResourceDescription, o.ResourceDescription)) return false;
                if (ValueForDisplay != o.ValueForDisplay) return false;
                if (MaxForDisplay != o.MaxForDisplay) return false;
                if (TargetBits != o.TargetBits) return false;
                if (TipR != o.TipR || TipG != o.TipG || TipB != o.TipB || TipA != o.TipA) return false;
                if (Colonist != o.Colonist || Prisoner != o.Prisoner || Dev != o.Dev) return false;
                if (SlotCount != o.SlotCount) return false;
                for (int i = 0; i < SlotCount; i++)
                {
                    DrainSlot a = Slots[i];
                    DrainSlot b = o.Slots[i];
                    if (!ReferenceEquals(a.Drain, b.Drain)) return false;
                    if (a.LossBits != b.LossBits || a.CanOffset != b.CanOffset) return false;
                    if (!StrEq(a.Label, b.Label)) return false;
                }
                return true;
            }
        }

        private static bool StrEq(string a, string b)
        {
            if (ReferenceEquals(a, b)) return true;
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        private static readonly ConditionalWeakTable<GeneGizmo_ResourceHemogen, Cached> Cache =
            new ConditionalWeakTable<GeneGizmo_ResourceHemogen, Cached>();

        private static MethodInfo targetMethod;
        private static FieldInfo geneField;
        private static FieldInfo drainField;
        private static FieldInfo tmpField;
        private static FieldInfo targetValueField;
        private static MethodInfo resourceLabelGetter;
        private static MethodInfo valueGetter;
        private static MethodInfo maxGetter;
        private static MethodInfo postProcessMethod;
        private static MethodInfo canOffsetGetter;
        private static MethodInfo lossGetter;
        private static MethodInfo displayLabelGetter;
        private static MethodInfo colonistGetter;
        private static MethodInfo prisonerGetter;
        private static MethodInfo capitalizeMethod;
        private static MethodInfo colorizeMethod;
        private static MethodInfo nullOrEmptyStringMethod;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long stores;
        private static long discards;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(GeneGizmo_ResourceHemogen), "GetTooltip", new Type[0]);
                geneField = AccessTools.Field(typeof(GeneGizmo_Resource), "gene");
                drainField = AccessTools.Field(typeof(GeneGizmo_Resource), "drainGenes");
                tmpField = AccessTools.Field(typeof(GeneGizmo_ResourceHemogen), "tmpDrainGenes");
                targetValueField = AccessTools.Field(typeof(Gene_Resource), "targetValue");
                PropertyInfo rl = AccessTools.Property(typeof(Gene_Resource), "ResourceLabel");
                resourceLabelGetter = rl != null ? rl.GetGetMethod() : null;
                PropertyInfo vd = AccessTools.Property(typeof(Gene_Resource), "ValueForDisplay");
                valueGetter = vd != null ? vd.GetGetMethod() : null;
                PropertyInfo mdInfo = AccessTools.Property(typeof(Gene_Resource), "MaxForDisplay");
                maxGetter = mdInfo != null ? mdInfo.GetGetMethod() : null;
                postProcessMethod = AccessTools.Method(typeof(Gene_Resource), "PostProcessValue", new Type[] { typeof(float) });
                PropertyInfo co = AccessTools.Property(typeof(IGeneResourceDrain), "CanOffset");
                canOffsetGetter = co != null ? co.GetGetMethod() : null;
                PropertyInfo rl2 = AccessTools.Property(typeof(IGeneResourceDrain), "ResourceLossPerDay");
                lossGetter = rl2 != null ? rl2.GetGetMethod() : null;
                PropertyInfo dl = AccessTools.Property(typeof(IGeneResourceDrain), "DisplayLabel");
                displayLabelGetter = dl != null ? dl.GetGetMethod() : null;
                PropertyInfo cp = AccessTools.Property(typeof(Pawn), "IsColonistPlayerControlled");
                colonistGetter = cp != null ? cp.GetGetMethod() : null;
                PropertyInfo pp = AccessTools.Property(typeof(Pawn), "IsPrisonerOfColony");
                prisonerGetter = pp != null ? pp.GetGetMethod() : null;
                capitalizeMethod = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
                colorizeMethod = AccessTools.Method(typeof(ColoredText), "Colorize", new Type[] { typeof(string), typeof(UnityEngine.Color) });
                nullOrEmptyStringMethod = AccessTools.Method(typeof(GenText), "NullOrEmpty", new Type[] { typeof(string) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9278", e);
                targetMethod = null;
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
            if (harmony == null) return;
            Resolve();
            if (targetMethod == null) return;
            MethodInfo pre = typeof(G9278).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9278).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9278 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9278 目标方法缺失：GeneGizmo_ResourceHemogen::GetTooltip";
            if (targetMethod.DeclaringType != typeof(GeneGizmo_ResourceHemogen))
                return "G9278 锚点声明类型异常";
            if (targetMethod.IsStatic)
                return "G9278 目标应为实例方法（须绑 __instance），极性不符";
            if (!targetMethod.IsVirtual)
                return "G9278 目标应为虚方法，极性不符";
            if (targetMethod.ReturnType != typeof(string))
                return "G9278 目标返回类型应为 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9278 目标应为无参方法，参数形态不符";
            if (geneField == null || geneField.IsStatic || geneField.FieldType != typeof(Gene_Resource))
                return "G9278 反射成员异常：GeneGizmo_Resource.gene（须为实例 Gene_Resource 字段）";
            if (drainField == null || drainField.IsStatic || drainField.FieldType != typeof(List<IGeneResourceDrain>))
                return "G9278 反射成员异常：GeneGizmo_Resource.drainGenes（须为实例 List<IGeneResourceDrain> 字段）";
            if (tmpField == null || tmpField.IsStatic || tmpField.FieldType != typeof(List<Pair<IGeneResourceDrain, float>>))
                return "G9278 反射成员异常：GeneGizmo_ResourceHemogen.tmpDrainGenes（须为实例 Pair 列表字段）";
            if (targetValueField == null || targetValueField.IsStatic || targetValueField.FieldType != typeof(float))
                return "G9278 反射成员异常：Gene_Resource.targetValue（须为实例 float 字段）";
            if (resourceLabelGetter == null || resourceLabelGetter.IsStatic || resourceLabelGetter.ReturnType != typeof(string))
                return "G9278 反射成员缺失：Gene_Resource.ResourceLabel getter";
            if (valueGetter == null || valueGetter.IsStatic || valueGetter.ReturnType != typeof(int))
                return "G9278 反射成员缺失：Gene_Resource.ValueForDisplay getter（须返回 int）";
            if (maxGetter == null || maxGetter.IsStatic || maxGetter.ReturnType != typeof(int))
                return "G9278 反射成员缺失：Gene_Resource.MaxForDisplay getter（须返回 int）";
            if (postProcessMethod == null || postProcessMethod.IsStatic || postProcessMethod.ReturnType != typeof(int))
                return "G9278 反射成员缺失：Gene_Resource.PostProcessValue（须返回 int）";
            if (canOffsetGetter == null || canOffsetGetter.IsStatic)
                return "G9278 反射成员缺失：IGeneResourceDrain.CanOffset getter";
            if (lossGetter == null || lossGetter.IsStatic || lossGetter.ReturnType != typeof(float))
                return "G9278 反射成员缺失：IGeneResourceDrain.ResourceLossPerDay getter（须返回 float）";
            if (displayLabelGetter == null || displayLabelGetter.IsStatic || displayLabelGetter.ReturnType != typeof(string))
                return "G9278 反射成员缺失：IGeneResourceDrain.DisplayLabel getter（须返回 string）";
            if (colonistGetter == null || colonistGetter.IsStatic)
                return "G9278 反射成员缺失：Pawn.IsColonistPlayerControlled getter";
            if (prisonerGetter == null || prisonerGetter.IsStatic)
                return "G9278 反射成员缺失：Pawn.IsPrisonerOfColony getter";
            if (capitalizeMethod == null || !capitalizeMethod.IsStatic || capitalizeMethod.ReturnType != typeof(string))
                return "G9278 反射成员缺失：GenText.CapitalizeFirst（须为静态 string 方法）";
            if (colorizeMethod == null || !colorizeMethod.IsStatic)
                return "G9278 反射成员缺失：ColoredText.Colorize（须为静态方法）";
            if (nullOrEmptyStringMethod == null || !nullOrEmptyStringMethod.IsStatic)
                return "G9278 反射成员缺失：GenText.NullOrEmpty(string)（须为静态方法）";
            FieldInfo fiLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fiLang == null || !fiLang.IsStatic)
                return "G9278 反射成员缺失：LanguageDatabase.activeLanguage 静态字段";
            FieldInfo fiTip = AccessTools.Field(typeof(ColoredText), "TipSectionTitleColor");
            if (fiTip == null || !fiTip.IsStatic)
                return "G9278 反射成员缺失：ColoredText.TipSectionTitleColor 静态字段";
            if (AccessTools.Property(typeof(Prefs), "DevMode") == null)
                return "G9278 反射成员缺失：Prefs.DevMode 属性";
            if (AccessTools.Field(typeof(Gene), "pawn") == null || AccessTools.Field(typeof(Gene), "def") == null
                || AccessTools.Field(typeof(GeneDef), "resourceDescription") == null)
                return "G9278 反射成员缺失：Gene.pawn/def 或 GeneDef.resourceDescription 字段";
            MethodInfo pre = typeof(G9278).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9278).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool) || post == null)
                return "G9278 Prefix/Postfix 签名异常";
            // 自校准一：IL 长度两路互证（框架归一化读取 vs 方法体字节数），不硬编码历史计数。
            int codeSize;
            string norm;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9278 目标 IL 读取失败：" + (err == null ? "(unknown)" : err);
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9278 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9278 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            // 自校准二：从方法体指令流现场推导锚点存在性与次序（标题 CapitalizeFirst
            // 在 Colorize 前，殖民者谓词在其后，抵扣收集与元素标签、描述空判依次在其后），
            // 期望全部来自当前方法体本身，不写历史指令数/调用数常量。
            List<CodeInstruction> list;
            try
            {
                DynamicMethod dm = new DynamicMethod("G9278_IL", typeof(void), Type.EmptyTypes);
                list = PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9278", e);
                list = null;
            }
            if (list == null || list.Count == 0)
                return "G9278 取不到宿主原始指令视图";
            int capIdx = -1, colorIdx = -1, colIdx = -1, postIdx = -1, canIdx = -1, labelIdx = -1, nullIdx = -1;
            for (int i = 0; i < list.Count; i++)
            {
                MethodBase mb = list[i].operand as MethodBase;
                if (mb == null) continue;
                if (SameMethod(mb, capitalizeMethod))
                {
                    if (capIdx < 0) capIdx = i;
                }
                else if (SameMethod(mb, colorizeMethod))
                {
                    if (colorIdx < 0) colorIdx = i;
                }
                else if (SameMethod(mb, colonistGetter))
                {
                    if (colIdx < 0) colIdx = i;
                }
                else if (SameMethod(mb, postProcessMethod))
                {
                    if (postIdx < 0) postIdx = i;
                }
                else if (SameMethod(mb, canOffsetGetter))
                {
                    if (canIdx < 0) canIdx = i;
                }
                else if (SameMethod(mb, displayLabelGetter))
                {
                    if (labelIdx < 0) labelIdx = i;
                }
                else if (SameMethod(mb, nullOrEmptyStringMethod))
                {
                    if (nullIdx < 0) nullIdx = i;
                }
            }
            if (capIdx < 0 || colorIdx < 0 || colIdx < 0 || postIdx < 0 || canIdx < 0 || labelIdx < 0 || nullIdx < 0)
                return "G9278 锚点不成立：cap=" + capIdx + " color=" + colorIdx + " colonist=" + colIdx
                    + " post=" + postIdx + " canOffset=" + canIdx + " label=" + labelIdx + " nullOrEmpty=" + nullIdx;
            if (!(capIdx < colorIdx && colorIdx < colIdx && colIdx < postIdx && postIdx < canIdx
                && canIdx < labelIdx && labelIdx < nullIdx))
                return "G9278 指令次序漂移：cap=" + capIdx + " color=" + colorIdx + " colonist=" + colIdx
                    + " post=" + postIdx + " canOffset=" + canIdx + " label=" + labelIdx + " nullOrEmpty=" + nullIdx;
            return null;
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Equals(b)) return true;
            try
            {
                return a.MetadataToken == b.MetadataToken && a.Module == b.Module;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9278", e);
                return false;
            }
        }

        private static bool TryReadKey(GeneGizmo_ResourceHemogen gizmo, out Key key)
        {
            key = default(Key);
            Gene_Resource gene = geneField.GetValue(gizmo) as Gene_Resource;
            if (gene == null) return false;
            Pawn pawn = gene.pawn;
            if (pawn == null) return false;
            GeneDef def = gene.def;
            if (def == null) return false;
            List<IGeneResourceDrain> drains = drainField.GetValue(gizmo) as List<IGeneResourceDrain>;
            DrainSlot[] slots = null;
            int count = 0;
            if (drains != null && drains.Count > 0)
            {
                slots = new DrainSlot[drains.Count];
                for (int i = 0; i < drains.Count; i++)
                {
                    IGeneResourceDrain d = drains[i];
                    if (d == null) return false;
                    DrainSlot s;
                    s.Drain = d;
                    s.Label = d.DisplayLabel;
                    s.LossBits = BitConverter.SingleToInt32Bits(d.ResourceLossPerDay);
                    s.CanOffset = d.CanOffset;
                    slots[i] = s;
                }
                count = drains.Count;
            }
            var tip = ColoredText.TipSectionTitleColor;
            key.Gene = gene;
            key.Pawn = pawn;
            key.Lang = LanguageDatabase.activeLanguage;
            key.DrainList = drains;
            key.Slots = slots;
            key.SlotCount = count;
            key.ResourceLabel = gene.ResourceLabel;
            key.ResourceDescription = def.resourceDescription;
            key.ValueForDisplay = gene.ValueForDisplay;
            key.MaxForDisplay = gene.MaxForDisplay;
            key.TargetBits = BitConverter.SingleToInt32Bits(gene.targetValue);
            key.TipR = BitConverter.SingleToInt32Bits(tip.r);
            key.TipG = BitConverter.SingleToInt32Bits(tip.g);
            key.TipB = BitConverter.SingleToInt32Bits(tip.b);
            key.TipA = BitConverter.SingleToInt32Bits(tip.a);
            key.Colonist = pawn.IsColonistPlayerControlled;
            key.Prisoner = pawn.IsPrisonerOfColony;
            key.Dev = Prefs.DevMode;
            return true;
        }

        private static bool Prefix(GeneGizmo_ResourceHemogen __instance, ref string __result, out Pending __state)
        {
            __state = default(Pending);
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Key now;
                if (!TryReadKey(__instance, out now)) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Cached c;
                if (Cache.TryGetValue(__instance, out c) && c.Valid && now.SameAs(ref c.K))
                {
                    __result = c.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                __state.K = now;
                __state.Armed = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9278", e);
                guardedFallbacks++;
                __state = default(Pending);
                return true;
            }
        }

        private static void Postfix(GeneGizmo_ResourceHemogen __instance, string __result, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__instance == null) return;
            if (!__state.Armed) return;
            try
            {
                if (__result == null) { discards++; return; }
                Key now;
                if (!TryReadKey(__instance, out now)) { discards++; return; }
                if (!now.SameAs(ref __state.K)) { discards++; return; }
                Cached c = Cache.GetOrCreateValue(__instance);
                c.K = now;
                c.Text = __result;
                c.Valid = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9278", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9278 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " discards=" + discards + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
