using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    // 方法体顺序为 LabelCap+": "+ToStringPercent(CurLevelPercentage) 经 Colorize,
    // 再拼 def.description, 之后 trait->gene->ideo->hediff 依次分支拼来源行。
    // 本模块以 ConditionalWeakTable 按 Need 实例缓存已构建字符串:
    // 版本戳任一分量变化即重建(回落原生构建并由 Postfix 存入), 命中时直接返回缓存串。
    // 百分比显示桶与宿主 GenText.ToStringPercent 的浮点阶跃逐位一致:
    // 其内部对 (f*100f) 在 |v|<1 时 Math.Round((double)v,2)、|v|<10 时 Round(...,1)、
    // 其余 Mathf.RoundToInt(v); 本模块用完全相同的浮点运算取桶的位模式作比较键。
    [LeanModule("G9157", "需求条提示文本缓存", 2, HostGen.V17)]
    public static class G9157
    {
        public static ModuleState State;
        private const int Slot = 665;
        public const string ContractId = "G9157.Need.GetTipStringMemo.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.Need::GetTipString@0x06008667: 以 ConditionalWeakTable<Need, CachedTip> 按实例缓存已构建提示串并提前返回; 版本戳=(def 引用与描述串, pawn 引用, 与 GenText.ToStringPercent 浮点阶跃逐位一致的百分比显示桶, trait/gene/ideo/hediff 胜出来源引用及 ideo 名/hediff LabelCap 串, activeLanguage 引用, DevMode, 标题色), 任一变化即回落原生构建; string 不可变且调用方均为瞬时 UI 读取, 不入存档; 任意异常回落原生执行。";

        private static MethodInfo targetMethod;
        private static FieldInfo pawnField;
        private static FieldInfo storyField;
        private static FieldInfo traitsField;
        private static FieldInfo genesField;
        private static FieldInfo healthField;
        private static FieldInfo hediffSetField;
        private static MethodInfo ideoGetter;
        private static MethodInfo miTraitTry;
        private static MethodInfo miGeneTry;
        private static MethodInfo miIdeoEnables;
        private static MethodInfo miHediffTry;
        private static MethodInfo miToStringPercent;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        private sealed class TipKey
        {
            public NeedDef Def;
            public string DefDescription;
            public Pawn PawnRef;
            public long PercentBits;
            public LoadedLanguage Language;
            public bool DevMode;
            public UnityEngine.Color TitleColor;
            public int SourceKind;
            public object SourceRef;
            public string SourceExtra;
        }

        private sealed class CachedTip
        {
            public string Text;
            public NeedDef Def;
            public string DefDescription;
            public Pawn PawnRef;
            public long PercentBits;
            public LoadedLanguage Language;
            public bool DevMode;
            public UnityEngine.Color TitleColor;
            public int SourceKind;
            public object SourceRef;
            public string SourceExtra;

            public bool Matches(TipKey k)
            {
                return Text != null
                    && Def == k.Def
                    && string.Equals(DefDescription, k.DefDescription, StringComparison.Ordinal)
                    && PawnRef == k.PawnRef
                    && PercentBits == k.PercentBits
                    && Language == k.Language
                    && DevMode == k.DevMode
                    && TitleColor == k.TitleColor
                    && SourceKind == k.SourceKind
                    && object.ReferenceEquals(SourceRef, k.SourceRef)
                    && string.Equals(SourceExtra, k.SourceExtra, StringComparison.Ordinal);
            }

            public void Store(TipKey k, string text)
            {
                Text = text;
                Def = k.Def;
                DefDescription = k.DefDescription;
                PawnRef = k.PawnRef;
                PercentBits = k.PercentBits;
                Language = k.Language;
                DevMode = k.DevMode;
                TitleColor = k.TitleColor;
                SourceKind = k.SourceKind;
                SourceRef = k.SourceRef;
                SourceExtra = k.SourceExtra;
            }
        }

        private static readonly ConditionalWeakTable<Need, CachedTip> Cache =
            new ConditionalWeakTable<Need, CachedTip>();

        private static readonly ConditionalWeakTable<Need, CachedTip>.CreateValueCallback CreateEntry =
            delegate { return new CachedTip(); };

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Need), "GetTipString");
            pawnField = AccessTools.Field(typeof(Need), "pawn");
            storyField = AccessTools.Field(typeof(Pawn), "story");
            traitsField = AccessTools.Field(typeof(Pawn_StoryTracker), "traits");
            genesField = AccessTools.Field(typeof(Pawn), "genes");
            healthField = AccessTools.Field(typeof(Pawn), "health");
            hediffSetField = AccessTools.Field(typeof(Pawn_HealthTracker), "hediffSet");
            ideoGetter = AccessTools.PropertyGetter(typeof(Pawn), "Ideo");
            miTraitTry = AccessTools.Method(typeof(TraitSet), "TryGetNeedEnablingTrait",
                new[] { typeof(NeedDef), typeof(Trait).MakeByRefType() });
            miGeneTry = AccessTools.Method(typeof(Pawn_GeneTracker), "TryGetNeedEnablingGene",
                new[] { typeof(NeedDef), typeof(Gene).MakeByRefType() });
            miIdeoEnables = AccessTools.Method(typeof(Ideo), "EnablesNeed",
                new[] { typeof(NeedDef) });
            miHediffTry = AccessTools.Method(typeof(HediffSet), "TryGetNeedEnablingHediff",
                new[] { typeof(NeedDef), typeof(Hediff).MakeByRefType() });
            miToStringPercent = AccessTools.Method(typeof(GenText), "ToStringPercent",
                new[] { typeof(float) });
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
                return "G9157 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9157 目标方法缺失";
            if (targetMethod.IsStatic || !targetMethod.IsVirtual
                || targetMethod.ReturnType != typeof(string)
                || targetMethod.GetParameters().Length != 0)
                return "G9157 GetTipString 签名漂移";
            if (pawnField == null || pawnField.IsStatic || pawnField.FieldType != typeof(Pawn))
                return "G9157 pawn 字段异常";
            if (miTraitTry == null || miGeneTry == null || miIdeoEnables == null || miHediffTry == null)
                return "G9157 来源查询方法缺失";
            if (miTraitTry.IsStatic || miGeneTry.IsStatic || miIdeoEnables.IsStatic || miHediffTry.IsStatic)
                return "G9157 来源查询方法静态性异常";
            if (storyField == null || traitsField == null || genesField == null
                || healthField == null || hediffSetField == null)
                return "G9157 宿主字段缺失";
            if (storyField.IsStatic || traitsField.IsStatic || genesField.IsStatic
                || healthField.IsStatic || hediffSetField.IsStatic)
                return "G9157 宿主字段静态性异常";
            if (ideoGetter == null || ideoGetter.IsStatic)
                return "G9157 Ideo 属性缺失";
            if (miToStringPercent == null || !miToStringPercent.IsStatic
                || miToStringPercent.ReturnType != typeof(string))
                return "G9157 百分比格式化方法缺失";
            MethodInfo mPre = typeof(G9157).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null)
                return "G9157 Prefix 方法签名异常";
            MethodInfo mPost = typeof(G9157).GetMethod("Postfix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPost == null)
                return "G9157 Postfix 方法签名异常";
            if (!CheckIlAnchors())
                return "G9157 IL 锚点漂移";
            return null;
        }

        // 自校准 IL 锚点: 现场扫描目标方法体字节, 按调用目标名核验
        // trait/gene/ideo/hediff 四个来源查询的存在与先后次序, 以及百分比/着色/标题调用存在。
        // 期望次序由方法体本身推导, 不硬编码历史指令计数。
        private static bool CheckIlAnchors()
        {
            try
            {
                if (targetMethod == null) return false;
                MethodBody body = targetMethod.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                IlBody decoded;
                if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return false;
                Type[] typeArgs = null;
                if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) typeArgs = targetMethod.DeclaringType.GetGenericArguments();
                Type[] methodArgs = null;
                MethodInfo gmi = targetMethod as MethodInfo;
                if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
                int pTrait = -1, pGene = -1, pIdeo = -1, pHediff = -1;
                bool hasPercent = false, hasColorize = false, hasLabelCap = false;
                for (int i = 0; i < decoded.Instructions.Length; i++)
                {
                    IlInstruction ins = decoded.Instructions[i];
                    if (ins.Class != IlOperandClass.Token) continue;
                    if (ins.OpCode != 0x28 && ins.OpCode != 0x6F) continue;
                    MemberInfo resolved; string resolveError;
                    if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out resolved, out resolveError)) continue;
                    MethodBase mb = resolved as MethodBase;
                    if (mb == null) continue;
                    string n = mb.Name;
                    Type dt = mb.DeclaringType;
                    if (n == "TryGetNeedEnablingTrait" && pTrait < 0) pTrait = ins.Offset;
                    else if (n == "TryGetNeedEnablingGene" && pGene < 0) pGene = ins.Offset;
                    else if (n == "TryGetNeedEnablingHediff" && pHediff < 0) pHediff = ins.Offset;
                    else if (n == "EnablesNeed" && dt != null && dt.Name == "Ideo" && pIdeo < 0) pIdeo = ins.Offset;
                    else if (n == "ToStringPercent") hasPercent = true;
                    else if (n == "Colorize") hasColorize = true;
                    else if (n == "get_LabelCap" && dt == typeof(Need)) hasLabelCap = true;
                }
                return pTrait >= 0 && pGene > pTrait && pIdeo > pGene && pHediff > pIdeo
                    && hasPercent && hasColorize && hasLabelCap;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9157", e);
                return false;
            }
        }

        // 与宿主 GenText.ToStringPercent(float) 逐位一致的显示桶:
        
        // 其余取 Mathf.RoundToInt(v)。比较位模式可同时区分正负零。
        private static long PercentBucketBits(float f)
        {
            float v = f * 100f;
            float av = UnityEngine.Mathf.Abs(v);
            double b;
            if (av < 1f) b = Math.Round((double)v, 2);
            else if (av < 10f) b = Math.Round((double)v, 1);
            else b = UnityEngine.Mathf.RoundToInt(v);
            return BitConverter.DoubleToInt64Bits(b);
        }

        
        // pawn 或 def 为空时原生会抛空引用, 本模块回落原生以保持原行为。
        private static TipKey ComputeKey(Need inst)
        {
            NeedDef def = inst.def;
            if (def == null) return null;
            Pawn pawn = pawnField.GetValue(inst) as Pawn;
            if (pawn == null) return null;

            TipKey key = new TipKey();
            key.Def = def;
            key.DefDescription = def.description;
            key.PawnRef = pawn;
            key.PercentBits = PercentBucketBits(inst.CurLevelPercentage);
            key.Language = LanguageDatabase.activeLanguage;
            key.DevMode = Prefs.DevMode;
            key.TitleColor = ColoredText.TipSectionTitleColor;
            key.SourceKind = 0;
            key.SourceRef = null;
            key.SourceExtra = null;

            TraitSet traits = pawn.story != null ? pawn.story.traits : null;
            if (traits != null)
            {
                Trait tr;
                if (traits.TryGetNeedEnablingTrait(def, out tr) && tr != null)
                {
                    key.SourceKind = 1;
                    key.SourceRef = tr;
                    return key;
                }
            }
            if (pawn.genes != null)
            {
                Gene gn;
                if (pawn.genes.TryGetNeedEnablingGene(def, out gn) && gn != null)
                {
                    key.SourceKind = 2;
                    key.SourceRef = gn;
                    return key;
                }
            }
            Ideo ideo = pawn.Ideo;
            if (ideo != null && ideo.EnablesNeed(def))
            {
                key.SourceKind = 3;
                key.SourceRef = ideo;
                key.SourceExtra = ideo.name;
                return key;
            }
            if (pawn.health != null && pawn.health.hediffSet != null)
            {
                Hediff hd;
                if (pawn.health.hediffSet.TryGetNeedEnablingHediff(def, out hd) && hd != null)
                {
                    key.SourceKind = 4;
                    key.SourceRef = hd;
                    key.SourceExtra = hd.LabelCap;
                    return key;
                }
            }
            return key;
        }

        public static void Install(Harmony harmony)
        {
            try
            {
                Resolve();
                if (harmony == null || targetMethod == null) return;
                MethodInfo pre = typeof(G9157).GetMethod("Prefix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                MethodInfo post = typeof(G9157).GetMethod("Postfix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (pre == null || post == null)
                {
                    guardedFallbacks++;
                    return;
                }
                harmony.Patch(targetMethod,
                    prefix: new HarmonyMethod(pre),
                    postfix: new HarmonyMethod(post));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9157", e);
                guardedFallbacks++;
            }
        }

        private static bool Prefix(Need __instance, ref string __result, ref object __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                TipKey key = ComputeKey(__instance);
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedTip entry = Cache.GetValue(__instance, CreateEntry);
                if (entry.Matches(key))
                {
                    __result = entry.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __state = key;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9157", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(Need __instance, string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == null || __result == null) return;
            try
            {
                TipKey key = __state as TipKey;
                if (key == null) return;
                CachedTip entry = Cache.GetValue(__instance, CreateEntry);
                entry.Store(key, __result);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9157", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9157 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
