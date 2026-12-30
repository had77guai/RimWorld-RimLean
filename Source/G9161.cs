using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9161", "技能说明缓存", 2, HostGen.V17)]
    public static class G9161
    {
        public static ModuleState State;
        private const int Slot = 666;
        public const string ContractId = "G9161.SkillUI.GetSkillDescription.v1";
        public const string ContractDescription =
            "技能说明字符串缓存：以技能记录、等级与经验、热情、Pawn的基因/特质/健康集合指纹、发育阶段、全局学习速度统计值、语言与调试开关为版本戳，命中时返回已构建字符串，未命中放行原生构建并在后缀回收结果；字符串不可变且仅由绘制方瞬时读取，任何异常回落原生执行。";

        private sealed class CachedDesc
        {
            public string Text;
            public object Def;
            public string DefDescription;
            public int Level;
            public int LevelForUi;
            public int LevelRaw;
            public int UnclampedLevel;
            public int Aptitude;
            public bool TotallyDisabled;
            public bool PermanentlyDisabled;
            public int PassionValue;
            public float XpRequired;
            public float XpTotal;
            public bool LearningSaturated;
            public object PawnRef;
            public object DevelopmentalStage;
            public object ProgramState;
            public bool BiotechActive;
            public bool AnomalyActive;
            public bool DevMode;
            public object Language;
            public float GlobalFactor;
            public float AnimalsFactor;
            public bool HasPawn;
            public object[] GeneRefs;
            public int[] GeneAptitudes;
            public bool[] GeneActives;
            public object[] TraitRefs;
            public object[] TraitDataRefs;
            public int[] TraitAptitudes;
            public bool[] TraitSuppressed;
            public object[] HediffRefs;
            public object[] HediffDefRefs;
            public int[] HediffAptitudes;
            public bool[] HediffVisibles;
            public object[] HediffStages;
        }

        private static readonly ConditionalWeakTable<SkillRecord, CachedDesc> Table =
            new ConditionalWeakTable<SkillRecord, CachedDesc>();

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private static PropertyInfo propLevel;
        private static PropertyInfo propAptitude;
        private static PropertyInfo propTotallyDisabled;
        private static PropertyInfo propPermanentlyDisabled;
        private static PropertyInfo propPawn;
        private static PropertyInfo propXpRequiredForLevelUp;
        private static PropertyInfo propXpTotalEarned;
        private static PropertyInfo propLearningSaturatedToday;
        private static FieldInfo fieldDef;
        private static FieldInfo fieldPassion;
        private static MethodInfo methGetLevelForUi;
        private static MethodInfo methGetLevel;
        private static MethodInfo methGetUnclampedLevel;
        private static MethodInfo methGeneDefAptitudeFor;
        private static MethodInfo methHediffDefAptitudeFor;
        private static MethodInfo methTraitDataAptitudeFor;
        private static FieldInfo fieldGeneDef;
        private static PropertyInfo propGeneActive;
        private static PropertyInfo propTraitSuppressed;
        private static PropertyInfo propTraitCurrentData;
        private static FieldInfo fieldHediffDef;
        private static PropertyInfo propHediffVisible;
        private static PropertyInfo propHediffCurStage;
        private static FieldInfo fieldPawnGenes;
        private static FieldInfo fieldPawnStory;
        private static FieldInfo fieldPawnHealth;
        private static PropertyInfo propGenesListForReading;
        private static FieldInfo fieldStoryTraits;
        private static FieldInfo fieldTraitSetAllTraits;
        private static FieldInfo fieldHealthHediffSet;
        private static FieldInfo fieldHediffSetHediffs;
        private static FieldInfo fieldActiveLanguage;
        private static PropertyInfo propDevMode;
        private static PropertyInfo propProgramState;
        private static PropertyInfo propBiotechActive;
        private static PropertyInfo propAnomalyActive;
        private static FieldInfo fieldGlobalLearningFactor;
        private static FieldInfo fieldAnimalsLearningFactor;
        private static MethodInfo methGetStatValue;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            targetMethod = AccessTools.Method(typeof(SkillUI), "GetSkillDescription", new Type[] { typeof(SkillRecord) });

            propLevel = AccessTools.Property(typeof(SkillRecord), "Level");
            propAptitude = AccessTools.Property(typeof(SkillRecord), "Aptitude");
            propTotallyDisabled = AccessTools.Property(typeof(SkillRecord), "TotallyDisabled");
            propPermanentlyDisabled = AccessTools.Property(typeof(SkillRecord), "PermanentlyDisabled");
            propPawn = AccessTools.Property(typeof(SkillRecord), "Pawn");
            propXpRequiredForLevelUp = AccessTools.Property(typeof(SkillRecord), "XpRequiredForLevelUp");
            propXpTotalEarned = AccessTools.Property(typeof(SkillRecord), "XpTotalEarned");
            propLearningSaturatedToday = AccessTools.Property(typeof(SkillRecord), "LearningSaturatedToday");
            fieldDef = AccessTools.Field(typeof(SkillRecord), "def");
            fieldPassion = AccessTools.Field(typeof(SkillRecord), "passion");
            methGetLevelForUi = AccessTools.Method(typeof(SkillRecord), "GetLevelForUI", new Type[] { typeof(bool) });
            methGetLevel = AccessTools.Method(typeof(SkillRecord), "GetLevel", new Type[] { typeof(bool) });
            methGetUnclampedLevel = AccessTools.Method(typeof(SkillRecord), "GetUnclampedLevel", new Type[0]);

            methGeneDefAptitudeFor = AccessTools.Method(typeof(GeneDef), "AptitudeFor", new Type[] { typeof(SkillDef) });
            methHediffDefAptitudeFor = AccessTools.Method(typeof(HediffDef), "AptitudeFor", new Type[] { typeof(SkillDef) });
            methTraitDataAptitudeFor = AccessTools.Method(typeof(TraitDegreeData), "AptitudeFor", new Type[] { typeof(SkillDef) });
            fieldGeneDef = AccessTools.Field(typeof(Gene), "def");
            propGeneActive = AccessTools.Property(typeof(Gene), "Active");
            propTraitSuppressed = AccessTools.Property(typeof(Trait), "Suppressed");
            propTraitCurrentData = AccessTools.Property(typeof(Trait), "CurrentData");
            fieldHediffDef = AccessTools.Field(typeof(Hediff), "def");
            propHediffVisible = AccessTools.Property(typeof(Hediff), "Visible");
            propHediffCurStage = AccessTools.Property(typeof(Hediff), "CurStage");

            fieldPawnGenes = AccessTools.Field(typeof(Pawn), "genes");
            fieldPawnStory = AccessTools.Field(typeof(Pawn), "story");
            fieldPawnHealth = AccessTools.Field(typeof(Pawn), "health");
            if (fieldPawnGenes != null)
                propGenesListForReading = AccessTools.Property(fieldPawnGenes.FieldType, "GenesListForReading");
            if (fieldPawnStory != null)
            {
                fieldStoryTraits = AccessTools.Field(fieldPawnStory.FieldType, "traits");
                if (fieldStoryTraits != null)
                    fieldTraitSetAllTraits = AccessTools.Field(fieldStoryTraits.FieldType, "allTraits");
            }
            if (fieldPawnHealth != null)
            {
                fieldHealthHediffSet = AccessTools.Field(fieldPawnHealth.FieldType, "hediffSet");
                if (fieldHealthHediffSet != null)
                    fieldHediffSetHediffs = AccessTools.Field(fieldHealthHediffSet.FieldType, "hediffs");
            }

            fieldActiveLanguage = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            propDevMode = AccessTools.Property(typeof(Prefs), "DevMode");
            propProgramState = AccessTools.Property(typeof(Current), "ProgramState");
            propBiotechActive = AccessTools.Property(typeof(ModsConfig), "BiotechActive");
            propAnomalyActive = AccessTools.Property(typeof(ModsConfig), "AnomalyActive");
            fieldGlobalLearningFactor = AccessTools.Field(typeof(StatDefOf), "GlobalLearningFactor");
            fieldAnimalsLearningFactor = AccessTools.Field(typeof(StatDefOf), "AnimalsLearningFactor");
            methGetStatValue = AccessTools.Method(typeof(StatExtension), "GetStatValue",
                new Type[] { typeof(Thing), typeof(StatDef), typeof(bool), typeof(int) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (targetMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(typeof(G9161), "Prefix"),
                postfix: new HarmonyMethod(typeof(G9161), "Postfix"));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9161 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9161 目标方法缺失";
            if (!targetMethod.IsStatic)
                return "G9161 目标方法必须为静态";
            // 动态令牌：目标已由类型+签名经 AccessTools 解析（见 Resolve），期望令牌取被解析成员自身
            
            // 方法体身份改由下行归一化 SHA + codeSize 锁定（体漂移 fail-closed）。
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9161 目标不是方法";
            if (mi.ReturnType != typeof(string))
                return "G9161 目标返回值异常";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(SkillRecord) || ps[0].Name != "sk")
                return "G9161 目标参数异常";
            MethodBody body = mi.GetMethodBody();
            if (body == null || body.GetILAsByteArray() == null || body.GetILAsByteArray().Length < 500)
                return "G9161 目标方法体过小";
            string baselineErr = Gate.VerifyTargetBaseline("G9161", targetMethod, 1916, "6aa6fe562c2fb660");
            if (baselineErr != null) return baselineErr;

            if (!InstancePropOk(propLevel) || !InstancePropOk(propAptitude) || !InstancePropOk(propTotallyDisabled)
                || !InstancePropOk(propPermanentlyDisabled) || !InstancePropOk(propPawn)
                || !InstancePropOk(propXpRequiredForLevelUp) || !InstancePropOk(propXpTotalEarned)
                || !InstancePropOk(propLearningSaturatedToday))
                return "G9161 技能记录属性缺失或静态极性错误";
            if (fieldDef == null || fieldDef.IsStatic || fieldPassion == null || fieldPassion.IsStatic)
                return "G9161 技能记录字段缺失或静态极性错误";
            if (!InstanceMethodOk(methGetLevelForUi) || !InstanceMethodOk(methGetLevel) || !InstanceMethodOk(methGetUnclampedLevel))
                return "G9161 等级读取方法缺失或静态极性错误";

            if (!InstanceMethodOk(methGeneDefAptitudeFor) || !InstanceMethodOk(methHediffDefAptitudeFor)
                || !InstanceMethodOk(methTraitDataAptitudeFor))
                return "G9161 倾向读取方法缺失或静态极性错误";
            if (fieldGeneDef == null || fieldGeneDef.IsStatic || !InstancePropOk(propGeneActive))
                return "G9161 基因成员缺失或静态极性错误";
            if (!InstancePropOk(propTraitSuppressed) || !InstancePropOk(propTraitCurrentData))
                return "G9161 特质成员缺失或静态极性错误";
            if (fieldHediffDef == null || fieldHediffDef.IsStatic || !InstancePropOk(propHediffVisible)
                || !InstancePropOk(propHediffCurStage))
                return "G9161 健康成员缺失或静态极性错误";

            if (fieldPawnGenes == null || fieldPawnGenes.IsStatic || fieldPawnStory == null || fieldPawnStory.IsStatic
                || fieldPawnHealth == null || fieldPawnHealth.IsStatic)
                return "G9161 Pawn 字段缺失或静态极性错误";
            if (!InstancePropOk(propGenesListForReading) || fieldStoryTraits == null || fieldStoryTraits.IsStatic
                || fieldTraitSetAllTraits == null || fieldTraitSetAllTraits.IsStatic
                || fieldHealthHediffSet == null || fieldHealthHediffSet.IsStatic
                || fieldHediffSetHediffs == null || fieldHediffSetHediffs.IsStatic)
                return "G9161 Pawn 子集合成员缺失或静态极性错误";

            if (fieldActiveLanguage == null || !fieldActiveLanguage.IsStatic)
                return "G9161 语言字段缺失或静态极性错误";
            if (!StaticPropOk(propDevMode) || !StaticPropOk(propProgramState)
                || !StaticPropOk(propBiotechActive) || !StaticPropOk(propAnomalyActive))
                return "G9161 全局属性缺失或静态极性错误";
            if (fieldGlobalLearningFactor == null || !fieldGlobalLearningFactor.IsStatic
                || fieldAnimalsLearningFactor == null || !fieldAnimalsLearningFactor.IsStatic)
                return "G9161 统计定义字段缺失或静态极性错误";
            if (methGetStatValue == null || !methGetStatValue.IsStatic)
                return "G9161 统计读取方法缺失或静态极性错误";

            MethodInfo pre = typeof(G9161).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(bool))
                return "G9161 Prefix 签名异常";
            ParameterInfo[] prePs = pre.GetParameters();
            if (prePs.Length != 3 || !prePs[2].IsOut)
                return "G9161 Prefix 状态参数异常";
            MethodInfo post = typeof(G9161).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void))
                return "G9161 Postfix 签名异常";
            return null;
        }

        private static bool InstancePropOk(PropertyInfo p)
        {
            return p != null && p.GetMethod != null && !p.GetMethod.IsStatic;
        }

        private static bool StaticPropOk(PropertyInfo p)
        {
            return p != null && p.GetMethod != null && p.GetMethod.IsStatic;
        }

        private static bool InstanceMethodOk(MethodInfo m)
        {
            return m != null && !m.IsStatic;
        }

        private static bool Prefix(SkillRecord sk, ref string __result, out object __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (targetMethod == null || sk == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedDesc snap = Capture(sk);
                if (snap == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedDesc cached;
                if (Table.TryGetValue(sk, out cached) && cached.Text != null && Same(cached, snap))
                {
                    __result = cached.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                __state = snap;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9161", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(SkillRecord sk, ref string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                CachedDesc snap = __state as CachedDesc;
                if (snap != null && sk != null && __result != null)
                {
                    snap.Text = __result;
                    Table.Remove(sk);
                    Table.Add(sk, snap);
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9161", e);
                guardedFallbacks++;
            }
        }

        private static CachedDesc Capture(SkillRecord sk)
        {
            CachedDesc snap = new CachedDesc();
            snap.Def = sk.def;
            snap.DefDescription = sk.def != null ? sk.def.description : null;
            snap.Level = sk.Level;
            snap.LevelForUi = sk.GetLevelForUI(false);
            snap.LevelRaw = sk.GetLevel(false);
            snap.UnclampedLevel = sk.GetUnclampedLevel();
            snap.Aptitude = sk.Aptitude;
            snap.TotallyDisabled = sk.TotallyDisabled;
            snap.PermanentlyDisabled = sk.PermanentlyDisabled;
            snap.PassionValue = (int)sk.passion;
            snap.XpRequired = sk.XpRequiredForLevelUp;
            snap.XpTotal = sk.XpTotalEarned;
            snap.LearningSaturated = sk.LearningSaturatedToday;
            snap.BiotechActive = ModsConfig.BiotechActive;
            snap.AnomalyActive = ModsConfig.AnomalyActive;
            snap.DevMode = Prefs.DevMode;
            snap.ProgramState = Current.ProgramState;
            snap.Language = LanguageDatabase.activeLanguage;

            Pawn pawn = sk.Pawn;
            snap.PawnRef = pawn;
            if (pawn == null)
            {
                snap.HasPawn = false;
                snap.GeneRefs = new object[0];
                snap.GeneAptitudes = new int[0];
                snap.GeneActives = new bool[0];
                snap.TraitRefs = new object[0];
                snap.TraitDataRefs = new object[0];
                snap.TraitAptitudes = new int[0];
                snap.TraitSuppressed = new bool[0];
                snap.HediffRefs = new object[0];
                snap.HediffDefRefs = new object[0];
                snap.HediffAptitudes = new int[0];
                snap.HediffVisibles = new bool[0];
                snap.HediffStages = new object[0];
                return snap;
            }
            snap.HasPawn = true;
            snap.DevelopmentalStage = pawn.DevelopmentalStage;
            snap.GlobalFactor = StatExtension.GetStatValue(pawn, StatDefOf.GlobalLearningFactor, true, -1);
            snap.AnimalsFactor = StatExtension.GetStatValue(pawn, StatDefOf.AnimalsLearningFactor, true, -1);

            int total = 0;
            List<Gene> genes = pawn.genes != null ? pawn.genes.GenesListForReading : null;
            int geneCount = genes != null ? genes.Count : 0;
            snap.GeneRefs = new object[geneCount];
            snap.GeneAptitudes = new int[geneCount];
            snap.GeneActives = new bool[geneCount];
            for (int i = 0; i < geneCount; i++)
            {
                Gene gene = genes[i];
                snap.GeneRefs[i] = gene;
                snap.GeneActives[i] = gene != null && gene.Active;
                snap.GeneAptitudes[i] = gene != null && gene.Active && gene.def != null ? gene.def.AptitudeFor(sk.def) : 0;
            }
            total += geneCount;

            List<Trait> traits = pawn.story != null && pawn.story.traits != null ? pawn.story.traits.allTraits : null;
            int traitCount = traits != null ? traits.Count : 0;
            snap.TraitRefs = new object[traitCount];
            snap.TraitDataRefs = new object[traitCount];
            snap.TraitAptitudes = new int[traitCount];
            snap.TraitSuppressed = new bool[traitCount];
            for (int i = 0; i < traitCount; i++)
            {
                Trait trait = traits[i];
                snap.TraitRefs[i] = trait;
                snap.TraitSuppressed[i] = trait != null && trait.Suppressed;
                TraitDegreeData data = trait != null ? trait.CurrentData : null;
                snap.TraitDataRefs[i] = data;
                snap.TraitAptitudes[i] = trait != null && !trait.Suppressed && data != null ? data.AptitudeFor(sk.def) : 0;
            }
            total += traitCount;

            List<Hediff> hediffs = pawn.health != null && pawn.health.hediffSet != null ? pawn.health.hediffSet.hediffs : null;
            int hediffCount = hediffs != null ? hediffs.Count : 0;
            snap.HediffRefs = new object[hediffCount];
            snap.HediffDefRefs = new object[hediffCount];
            snap.HediffAptitudes = new int[hediffCount];
            snap.HediffVisibles = new bool[hediffCount];
            snap.HediffStages = new object[hediffCount];
            for (int i = 0; i < hediffCount; i++)
            {
                Hediff hediff = hediffs[i];
                snap.HediffRefs[i] = hediff;
                snap.HediffDefRefs[i] = hediff != null ? hediff.def : null;
                snap.HediffAptitudes[i] = hediff != null && hediff.def != null ? hediff.def.AptitudeFor(sk.def) : 0;
                snap.HediffVisibles[i] = hediff != null && hediff.Visible;
                snap.HediffStages[i] = hediff != null ? hediff.CurStage : null;
            }
            total += hediffCount;

            if (total > 64) return null;
            return snap;
        }

        private static bool Same(CachedDesc a, CachedDesc b)
        {
            if (!object.ReferenceEquals(a.Def, b.Def)) return false;
            if (!string.Equals(a.DefDescription, b.DefDescription, StringComparison.Ordinal)) return false;
            if (a.Level != b.Level || a.LevelForUi != b.LevelForUi || a.LevelRaw != b.LevelRaw
                || a.UnclampedLevel != b.UnclampedLevel || a.Aptitude != b.Aptitude
                || a.TotallyDisabled != b.TotallyDisabled || a.PermanentlyDisabled != b.PermanentlyDisabled
                || a.PassionValue != b.PassionValue || a.XpRequired != b.XpRequired || a.XpTotal != b.XpTotal
                || a.LearningSaturated != b.LearningSaturated
                || a.BiotechActive != b.BiotechActive || a.AnomalyActive != b.AnomalyActive || a.DevMode != b.DevMode)
                return false;
            if (!object.ReferenceEquals(a.PawnRef, b.PawnRef)) return false;
            if (!object.Equals(a.DevelopmentalStage, b.DevelopmentalStage)) return false;
            if (!object.Equals(a.ProgramState, b.ProgramState)) return false;
            if (!object.ReferenceEquals(a.Language, b.Language)) return false;
            if (a.HasPawn != b.HasPawn || a.GlobalFactor != b.GlobalFactor || a.AnimalsFactor != b.AnimalsFactor)
                return false;
            return SameRefs(a.GeneRefs, b.GeneRefs) && SameInts(a.GeneAptitudes, b.GeneAptitudes)
                && SameBools(a.GeneActives, b.GeneActives)
                && SameRefs(a.TraitRefs, b.TraitRefs) && SameRefs(a.TraitDataRefs, b.TraitDataRefs)
                && SameInts(a.TraitAptitudes, b.TraitAptitudes) && SameBools(a.TraitSuppressed, b.TraitSuppressed)
                && SameRefs(a.HediffRefs, b.HediffRefs) && SameRefs(a.HediffDefRefs, b.HediffDefRefs)
                && SameInts(a.HediffAptitudes, b.HediffAptitudes) && SameBools(a.HediffVisibles, b.HediffVisibles)
                && SameRefs(a.HediffStages, b.HediffStages);
        }

        private static bool SameRefs(object[] a, object[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!object.ReferenceEquals(a[i], b[i])) return false;
            return true;
        }

        private static bool SameInts(int[] a, int[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static bool SameBools(bool[] a, bool[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        public static string Report()
        {
            return "G9161 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks;
        }
    }
}
