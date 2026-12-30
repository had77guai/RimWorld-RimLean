// ============================================================================
// G9279 · 成长阶段提示串按版本戳缓存



// 频率：ON_DEMAND（鼠标悬停成长阶段 Gizmo 时 DrawGrowthTier 内调用）
// 簇：VC-RH-GIZMO_TOOLTIP_STRING_BUILD
//

//   Gizmo_GrowthTier：private Pawn child（实例字段，构造注入）；

//     方法体输出只取决于：tier 入参、child.ageTracker 的 AtMaxGrowthTier / growthPoints
//     （经 Mathf.FloorToInt 取整段）/ canGainGrowthPoints / GrowthPointsPerDay
//     （经 ToStringByStyle(FloatMaxTwo) 显示段，仅在非满阶且可 gains 时出现）/
//     AgeBiologicalYears（<13 时以 IsGrowthBirthday 顺推下一成长时刻，年数与下一时刻一并入键）、
//     AtMax 时 child.Named("PAWN") 的命名解析、GrowthUtility.GrowthTiers[tier] 与 [tier+1]
//     两条静态定义行（passionGainsRange 的 TrueMax 与显示串、passionChoices、traitGains、
//     traitChoices，及下一行 pointsRequirement 的位值）、当前语言与 DevMode。
//     方法体不读 Rand：无随机面。
//

//   Prefix 先按上列失效面算出版本戳 SigData：命中缓存则把缓存终串写入 __result 并 return false
//   （零 Translate、零 Colorize、零 Concat）；未命中则把 SigData 经 __state 交给 Postfix 并

//   ConditionalWeakTable<Gizmo_GrowthTier, CachedState>（按 gizmo 实例弱引用，随实例回收）。
//   重建路径不本地复刻原版字符串构造：存入的串就是原版生成的串，逐字符等价由构造保证。
//   任何一步失败（child/ageTracker 为空、tier 越界、成员缺失、异常）一律 return true / 跳过存入，
//   交还原版执行；无锁、无宿主字段写入、无存档写入，主线程 ON_DEMAND 调用面。
//
// 【严格等价依据】
//   命中回填的串是同一版本戳下原版方法返回的 Resolve() 终串本身；版本戳任一分量变化即失配重建。
//   GrowthPointsPerDay 只以 FloatMaxTwo 显示串入键（与原版实际入串的显示值同源），未跨显示阈值
//   时逐字不变；growthPoints 只以 FloorToInt 取整入键（与原版入串的取整段同源）。
//   Validate 以当前宿主签名与 IL 结构锚点（Translate 多点、Resolve、FloorToInt、Named、
//   IsGrowthBirthday、child 字段读取、MaxTierDesc 字面量）守住方法形状，形状漂移即整模块不挂载。
//


//   捕获原版生成终串，等价性不依赖猜测重建，影子对比无新增信息，且每次命中额外跑全量原版

//
// 【安全阀】Prefix 全程 try/catch，异常计数后 return true 回落原生；Postfix 全程 try/catch 吞异常只计数。

//   同时挂 Prefix 与 Postfix）。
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
    [LeanModule("G9279", "成长阶段提示串按版本戳缓存", 2, HostGen.V17)]
    public static class G9279
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest行号（680）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=版本戳全等命中交串 / Miss=放行原版含直通与未命中；异常 catch 路不计）。
        private const int Slot = 677;
        public const string ContractId = "G9279.GizmoGrowthTier.TooltipMemo.v1";

        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.Gizmo_GrowthTier::GrowthTierTooltip(int)。" +
            "原版每次悬停绘制新建 TaggedString 拼接（十余次 Translate、AsTipTitle/Colorize 切色、" +
            "取整与 FloatMaxTwo 显示串、Named 解析）后 Resolve 落串。本模块以 gizmo 实例为键、" +
            "以 (tier, 语言对象身份, DevMode, child 与 ageTracker 身份, AtMaxGrowthTier, growthPoints 取整," +
            " canGainGrowthPoints, GrowthPointsPerDay 的 FloatMaxTwo 显示值, AgeBiologicalYears 与下一成长时刻," +
            " AtMax 时的 pawn 命名串, GrowthTiers 数组身份及 tier/tier+1 两行定义分量) 为版本戳缓存终串：" +
            "命中回填并跳过原体，未命中放行原版并由 Postfix 捕获原版生成终串存入。" +
            "安全阀：全程 try/catch，异常一律回落原生；Validate 以当前宿主签名与 IL 结构锚点 fail-closed。";

        private static MethodInfo targetMethod;
        private static FieldInfo childField;
        private static FieldInfo ageTrackerField;
        private static FieldInfo growthPointsField;
        private static FieldInfo canGainField;
        private static PropertyInfo atMaxProp;
        private static PropertyInfo ageYearsProp;
        private static PropertyInfo perDayProp;
        private static FieldInfo tiersField;
        private static FieldInfo langField;
        private static bool resolved;

        private static ConditionalWeakTable<Gizmo_GrowthTier, CachedState> cache;

        private static long hits;
        private static long rebuilds;
        private static long passthroughs;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public string Text;
            public bool Valid;
            public int Tier;
            public object LangRef;
            public bool DevModeFlag;
            public object ChildRef;
            public object TrackerRef;
            public object TiersArrayRef;
            public bool AtMax;
            public int GrowthFloor;
            public bool CanGain;
            public string PerDayText;
            public int AgeYears;
            public int NextMoment;
            public string NameSig;
            public byte PassionMaxTier;
            public string PassionTextTier;
            public byte PassionChoicesTier;
            public byte TraitGainsTier;
            public byte TraitChoicesTier;
            public int NextPointsBits;
            public byte PassionMaxNext;
            public string PassionTextNext;
            public byte PassionChoicesNext;
            public byte TraitGainsNext;
            public byte TraitChoicesNext;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Gizmo_GrowthTier), "GrowthTierTooltip", new[] { typeof(int) }, null);
                if (targetMethod == null)
                {
                    targetMethod = typeof(Gizmo_GrowthTier).GetMethod(
                        "GrowthTierTooltip",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                        null, new[] { typeof(int) }, null);
                }
                childField = AccessTools.Field(typeof(Gizmo_GrowthTier), "child");
                ageTrackerField = AccessTools.Field(typeof(Pawn), "ageTracker");
                growthPointsField = AccessTools.Field(typeof(Pawn_AgeTracker), "growthPoints");
                canGainField = AccessTools.Field(typeof(Pawn_AgeTracker), "canGainGrowthPoints");
                atMaxProp = AccessTools.Property(typeof(Pawn_AgeTracker), "AtMaxGrowthTier");
                ageYearsProp = AccessTools.Property(typeof(Pawn_AgeTracker), "AgeBiologicalYears");
                perDayProp = AccessTools.Property(typeof(Pawn_AgeTracker), "GrowthPointsPerDay");
                tiersField = AccessTools.Field(typeof(GrowthUtility), "GrowthTiers");
                langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                cache = new ConditionalWeakTable<Gizmo_GrowthTier, CachedState>();
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9279", e);
                targetMethod = null;
                childField = null;
                ageTrackerField = null;
                growthPointsField = null;
                canGainField = null;
                atMaxProp = null;
                ageYearsProp = null;
                perDayProp = null;
                tiersField = null;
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
                return "G9279 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9279 目标方法缺失：RimWorld.Gizmo_GrowthTier::GrowthTierTooltip(int)";
            if (targetMethod.IsStatic)
                return "G9279 目标方法应为实例方法（补丁须用 __instance）";
            if (targetMethod.ReturnType != typeof(string))
                return "G9279 目标方法返回类型不是 string（实读=" + targetMethod.ReturnType.Name + "）";
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(int) || tp[0].Name != "tier")
                return "G9279 目标方法签名漂移（要求单参 int tier，实读参数数=" + tp.Length + "）";
            if (targetMethod.DeclaringType != typeof(Gizmo_GrowthTier))
                return "G9279 目标方法声明类型漂移（实读=" + targetMethod.DeclaringType + "）";

            if (childField == null || childField.IsStatic)
                return "G9279 child 字段缺失或为静态（pawn 读取点失效）";
            if (childField.FieldType != typeof(Pawn))
                return "G9279 child 字段类型漂移（要求 Verse.Pawn，实读=" + childField.FieldType.Name + "）";
            if (childField.DeclaringType != typeof(Gizmo_GrowthTier))
                return "G9279 child 声明类型漂移（要求 Gizmo_GrowthTier）";

            if (ageTrackerField == null || ageTrackerField.IsStatic)
                return "G9279 Pawn.ageTracker 字段缺失或为静态（年龄跟踪器读取点失效）";
            if (ageTrackerField.FieldType != typeof(Pawn_AgeTracker))
                return "G9279 ageTracker 字段类型漂移（要求 Verse.Pawn_AgeTracker，实读=" + ageTrackerField.FieldType.Name + "）";

            if (growthPointsField == null || growthPointsField.IsStatic || growthPointsField.FieldType != typeof(float))
                return "G9279 Pawn_AgeTracker.growthPoints 字段缺失或类型漂移（要求实例 float）";
            if (canGainField == null || canGainField.IsStatic || canGainField.FieldType != typeof(bool))
                return "G9279 Pawn_AgeTracker.canGainGrowthPoints 字段缺失或类型漂移（要求实例 bool）";
            if (atMaxProp == null || atMaxProp.PropertyType != typeof(bool))
                return "G9279 Pawn_AgeTracker.AtMaxGrowthTier 属性缺失或类型漂移（要求 bool）";
            if (ageYearsProp == null || ageYearsProp.PropertyType != typeof(int))
                return "G9279 Pawn_AgeTracker.AgeBiologicalYears 属性缺失或类型漂移（要求 int）";
            if (perDayProp == null || perDayProp.PropertyType != typeof(float))
                return "G9279 Pawn_AgeTracker.GrowthPointsPerDay 属性缺失或类型漂移（要求 float）";

            if (tiersField == null || !tiersField.IsStatic)
                return "G9279 GrowthUtility.GrowthTiers 字段缺失或非静态（定义表读取点失效）";
            if (tiersField.FieldType != typeof(GrowthUtility.GrowthTier[]))
                return "G9279 GrowthTiers 字段类型漂移（要求 GrowthTier 数组，实读=" + tiersField.FieldType.Name + "）";

            if (langField == null || !langField.IsStatic)
                return "G9279 LanguageDatabase.activeLanguage 字段缺失或非静态（语言键读取点失效）";

            MethodInfo pre = typeof(G9279).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9279 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9279 Prefix 返回类型须为 bool（实读=" + pre.ReturnType.Name + "）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4)
                return "G9279 Prefix 形参数须为 4（实读=" + pp.Length + "）：实例方法须 (__instance, tier, ref __result, out __state)";
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(Gizmo_GrowthTier))
                return "G9279 Prefix 第 1 参须逐字为 Gizmo_GrowthTier __instance（实例方法补丁注入名）";
            if (pp[1].Name != "tier" || pp[1].ParameterType != typeof(int))
                return "G9279 Prefix 第 2 参须逐字为 int tier（与原方法形参同名注入）";
            if (pp[2].Name != "__result" || !pp[2].ParameterType.IsByRef
                || pp[2].ParameterType.GetElementType() != typeof(string))
                return "G9279 Prefix 第 3 参须逐字为 ref string __result";
            if (pp[3].Name != "__state" || !pp[3].ParameterType.IsByRef
                || pp[3].ParameterType.GetElementType() != typeof(CachedState))
                return "G9279 Prefix 第 4 参须逐字为 out CachedState __state";

            MethodInfo post = typeof(G9279).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9279 Postfix 方法缺失";
            if (post.ReturnType != typeof(void))
                return "G9279 Postfix 返回类型须为 void（实读=" + post.ReturnType.Name + "）";
            ParameterInfo[] qp = post.GetParameters();
            if (qp.Length != 4)
                return "G9279 Postfix 形参数须为 4（实读=" + qp.Length + "）：实例方法须 (__instance, tier, __result, __state)";
            if (qp[0].Name != "__instance" || qp[0].ParameterType != typeof(Gizmo_GrowthTier))
                return "G9279 Postfix 第 1 参须逐字为 Gizmo_GrowthTier __instance";
            if (qp[1].Name != "tier" || qp[1].ParameterType != typeof(int))
                return "G9279 Postfix 第 2 参须逐字为 int tier";
            if (qp[2].Name != "__result" || qp[2].ParameterType != typeof(string))
                return "G9279 Postfix 第 3 参须逐字为 string __result";
            if (qp[3].Name != "__state" || qp[3].ParameterType != typeof(CachedState))
                return "G9279 Postfix 第 4 参须逐字为 CachedState __state";

            // 锚点全部由当前宿主方法体实算（G9279IlScan 解码）：只判结构存在，不抄历史计数常量。
            int translate = G9279IlScan.CountCall(targetMethod, "Translate", null);
            if (translate < 0)
                return "G9279 方法体不可读（IL 解码失败）";
            if (translate < 8)
                return "G9279 锚点失败：Translate 调用=" + translate + "，要求 >=8（译文拼接路径变了）";

            int resolveCalls = G9279IlScan.CountCall(targetMethod, "Resolve", "TaggedString");
            if (resolveCalls < 1)
                return "G9279 锚点失败：TaggedString.Resolve 调用=" + resolveCalls + "，要求 >=1（落串路径变了）";

            int asTip = G9279IlScan.CountCall(targetMethod, "AsTipTitle", null);
            if (asTip < 3)
                return "G9279 锚点失败：AsTipTitle 调用=" + asTip + "，要求 >=3（切色标题结构变了）";

            int floorCalls = G9279IlScan.CountCall(targetMethod, "FloorToInt", null);
            if (floorCalls < 1)
                return "G9279 锚点失败：FloorToInt 调用=" + floorCalls + "，要求 >=1（成长点取整段变了）";

            int namedCalls = G9279IlScan.CountCall(targetMethod, "Named", null);
            if (namedCalls < 1)
                return "G9279 锚点失败：Named 调用=" + namedCalls + "，要求 >=1（满阶命名段变了）";

            int birthdayCalls = G9279IlScan.CountCall(targetMethod, "IsGrowthBirthday", "GrowthUtility");
            if (birthdayCalls < 1)
                return "G9279 锚点失败：IsGrowthBirthday 调用=" + birthdayCalls + "，要求 >=1（下一成长时刻段变了）";

            int childReads = G9279IlScan.CountField(targetMethod, "child", "Gizmo_GrowthTier");
            if (childReads < 1)
                return "G9279 锚点失败：child 字段读取=" + childReads + "，要求 >=1（pawn 来源变了）";

            int ldstr = G9279IlScan.CountLdstr(targetMethod, "MaxTierDesc");
            if (ldstr != 1)
                return "G9279 锚点失败：ldstr MaxTierDesc=" + ldstr + "，要求 1（满阶译文键变了）";

            if (cache == null)
                return "G9279 缓存表未建成（ConditionalWeakTable 解析失败）";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != typeof(Gizmo_GrowthTier))
                return "G9279 锚点失败：Targets() 须恰为 1 个且声明类型为 Gizmo_GrowthTier";

            return null;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo pre = typeof(G9279).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9279).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (targetMethod == null || pre == null || post == null || harmony == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        private static int FloatBits(float f)
        {
            byte[] b = BitConverter.GetBytes(f);
            return BitConverter.ToInt32(b, 0);
        }

        private static bool ComputeSig(Gizmo_GrowthTier instance, int tier, out CachedState sig)
        {
            sig = null;
            Pawn child = childField.GetValue(instance) as Pawn;
            if (child == null) return false;
            Pawn_AgeTracker tracker = child.ageTracker;
            if (tracker == null) return false;
            GrowthUtility.GrowthTier[] tiers = GrowthUtility.GrowthTiers;
            if (tiers == null || tiers.Length == 0) return false;

            bool atMax = tracker.AtMaxGrowthTier;
            if (tier < 0 || tier >= tiers.Length) return false;
            if (!atMax && tier + 1 >= tiers.Length) return false;

            CachedState s = new CachedState();
            s.Tier = tier;
            s.LangRef = LanguageDatabase.activeLanguage;
            s.DevModeFlag = Prefs.DevMode;
            s.ChildRef = child;
            s.TrackerRef = tracker;
            s.TiersArrayRef = tiers;
            s.AtMax = atMax;
            s.GrowthFloor = UnityEngine.Mathf.FloorToInt(tracker.growthPoints);
            s.CanGain = tracker.canGainGrowthPoints;
            s.PerDayText = (!atMax && tracker.canGainGrowthPoints)
                ? tracker.GrowthPointsPerDay.ToStringByStyle(ToStringStyle.FloatMaxTwo)
                : null;
            int ageYears = tracker.AgeBiologicalYears;
            s.AgeYears = ageYears;
            if (ageYears < 13)
            {
                int num = 0;
                for (int i = ageYears + 1; i <= 13; i++)
                {
                    if (GrowthUtility.IsGrowthBirthday(i))
                    {
                        num = i;
                        break;
                    }
                }
                s.NextMoment = num;
            }
            else
            {
                s.NextMoment = -1;
            }

            if (atMax)
            {
                string nameFull = child.Name == null ? "" : child.Name.ToStringFull;
                string nameShort = child.Name == null ? "" : child.Name.ToStringShort;
                s.NameSig = (child.LabelCap ?? "")
                    + (char)31 + (child.LabelNoCount ?? "")
                    + (char)31 + child.NameFullColored.ToString()
                    + (char)31 + (nameFull ?? "")
                    + (char)31 + (nameShort ?? "");
            }

            GrowthUtility.GrowthTier gt = tiers[tier];
            s.PassionMaxTier = gt.passionGainsRange.TrueMax;
            s.PassionTextTier = gt.passionGainsRange.TrueMax > 0 ? gt.passionGainsRange.ToString() : null;
            s.PassionChoicesTier = gt.passionChoices;
            s.TraitGainsTier = gt.traitGains;
            s.TraitChoicesTier = gt.traitChoices;

            if (!atMax)
            {
                GrowthUtility.GrowthTier next = tiers[tier + 1];
                s.NextPointsBits = FloatBits(next.pointsRequirement);
                s.PassionMaxNext = next.passionGainsRange.TrueMax;
                s.PassionTextNext = next.passionGainsRange.TrueMax > 0 ? next.passionGainsRange.ToString() : null;
                s.PassionChoicesNext = next.passionChoices;
                s.TraitGainsNext = next.traitGains;
                s.TraitChoicesNext = next.traitChoices;
            }

            sig = s;
            return true;
        }

        private static bool SigEquals(CachedState a, CachedState b)
        {
            if (a.Tier != b.Tier) return false;
            if (!ReferenceEquals(a.LangRef, b.LangRef)) return false;
            if (a.DevModeFlag != b.DevModeFlag) return false;
            if (!ReferenceEquals(a.ChildRef, b.ChildRef)) return false;
            if (!ReferenceEquals(a.TrackerRef, b.TrackerRef)) return false;
            if (!ReferenceEquals(a.TiersArrayRef, b.TiersArrayRef)) return false;
            if (a.AtMax != b.AtMax) return false;
            if (a.GrowthFloor != b.GrowthFloor) return false;
            if (a.CanGain != b.CanGain) return false;
            if (!string.Equals(a.PerDayText, b.PerDayText, StringComparison.Ordinal)) return false;
            if (a.AgeYears != b.AgeYears) return false;
            if (a.NextMoment != b.NextMoment) return false;
            if (!string.Equals(a.NameSig, b.NameSig, StringComparison.Ordinal)) return false;
            if (a.PassionMaxTier != b.PassionMaxTier) return false;
            if (!string.Equals(a.PassionTextTier, b.PassionTextTier, StringComparison.Ordinal)) return false;
            if (a.PassionChoicesTier != b.PassionChoicesTier) return false;
            if (a.TraitGainsTier != b.TraitGainsTier) return false;
            if (a.TraitChoicesTier != b.TraitChoicesTier) return false;
            if (a.NextPointsBits != b.NextPointsBits) return false;
            if (a.PassionMaxNext != b.PassionMaxNext) return false;
            if (!string.Equals(a.PassionTextNext, b.PassionTextNext, StringComparison.Ordinal)) return false;
            if (a.PassionChoicesNext != b.PassionChoicesNext) return false;
            if (a.TraitGainsNext != b.TraitGainsNext) return false;
            if (a.TraitChoicesNext != b.TraitChoicesNext) return false;
            return true;
        }

        private static CachedState GetOrCreateEntry(Gizmo_GrowthTier instance)
        {
            CachedState st;
            if (cache.TryGetValue(instance, out st) && st != null) return st;
            st = new CachedState();
            try
            {
                cache.Add(instance, st);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9279", e);
                if (!cache.TryGetValue(instance, out st)) return null;
            }
            return st;
        }

        
        // __state 仅在未命中时携带入场版本戳供 Postfix 存入；命中或放行时为 null，Postfix 跳过存入。
        private static bool Prefix(Gizmo_GrowthTier __instance, int tier, ref string __result, out CachedState __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (__instance == null || targetMethod == null || childField == null || cache == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                CachedState sig;
                if (!ComputeSig(__instance, tier, out sig) || sig == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                CachedState st;
                if (cache.TryGetValue(__instance, out st) && st != null && st.Valid && st.Text != null && SigEquals(st, sig))
                {
                    __result = st.Text;
                    __state = null;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                __state = sig;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9279", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(Gizmo_GrowthTier __instance, int tier, string __result, CachedState __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (__state == null || __instance == null || __result == null) return;
                if (State == null || !State.Active) return;
                Resolve();
                if (cache == null || targetMethod == null) return;

                CachedState st = GetOrCreateEntry(__instance);
                if (st == null)
                {
                    guardedFallbacks++;
                    return;
                }

                st.Text = __result;
                st.Tier = __state.Tier;
                st.LangRef = __state.LangRef;
                st.DevModeFlag = __state.DevModeFlag;
                st.ChildRef = __state.ChildRef;
                st.TrackerRef = __state.TrackerRef;
                st.TiersArrayRef = __state.TiersArrayRef;
                st.AtMax = __state.AtMax;
                st.GrowthFloor = __state.GrowthFloor;
                st.CanGain = __state.CanGain;
                st.PerDayText = __state.PerDayText;
                st.AgeYears = __state.AgeYears;
                st.NextMoment = __state.NextMoment;
                st.NameSig = __state.NameSig;
                st.PassionMaxTier = __state.PassionMaxTier;
                st.PassionTextTier = __state.PassionTextTier;
                st.PassionChoicesTier = __state.PassionChoicesTier;
                st.TraitGainsTier = __state.TraitGainsTier;
                st.TraitChoicesTier = __state.TraitChoicesTier;
                st.NextPointsBits = __state.NextPointsBits;
                st.PassionMaxNext = __state.PassionMaxNext;
                st.PassionTextNext = __state.PassionTextNext;
                st.PassionChoicesNext = __state.PassionChoicesNext;
                st.TraitGainsNext = __state.TraitGainsNext;
                st.TraitChoicesNext = __state.TraitChoicesNext;
                st.Valid = true;
                rebuilds++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9279", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9279 hits=" + hits + " rebuilds=" + rebuilds + " passthroughs=" + passthroughs + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }

    // 单文件自带 IL 走步器（类名唯一，避免与共享 S062IlScan 撞名；解码规则与共享版同构）。
    internal static class G9279IlScan
    {
        internal sealed class Ins
        {
            public int Offset;
            public OpCode Op;
            public object Operand;
        }

        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();
        private static readonly int[] StepTable = BuildStep();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                if (!d.ContainsKey(v)) d.Add(v, oc);
            }
            return d;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (KeyValuePair<int, OpCode> kv in OpByValue)
            {
                OpCode oc = kv.Value;
                int idx = (oc.Size == 2) ? 256 + (kv.Key & 0xFF) : (kv.Key & 0xFF);
                if (t[idx] == 0) t[idx] = StepOf(oc);
            }
            t[0x1F] = 2; t[0x20] = 5; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        internal static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch { err = "GetMethodBody"; return false; }
            byte[] il = null;
            try { il = body == null ? null : body.GetILAsByteArray(); }
            catch { err = "GetILAsByteArray"; return false; }
            if (il == null || il.Length == 0) { err = "empty"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }

            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "truncated FE"; return false; }
                    key = 0xFE00 | il[i + 1];
                }
                else key = il[i];

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "unknown opcode"; return false; }
                int idx = (oc.Size == 2) ? 256 + (il[start + 1] & 0xFF) : (il[start] & 0xFF);
                int len = StepTable[idx];
                if (len <= 0) { err = "step uncovered"; return false; }

                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = start + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 > il.Length) { err = "switch truncated"; return false; }
                    int nCases = BitConverter.ToInt32(il, at);
                    len += 4 * nCases;
                    if (len < 0 || start + len > il.Length) { err = "switch bounds"; return false; }
                }

                if (start + len > il.Length) { err = "bounds"; return false; }

                Ins ci = new Ins();
                ci.Offset = start; ci.Op = oc;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod: ci.Operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineField: ci.Operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineType: ci.Operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineString: ci.Operand = mod.ResolveString(BitConverter.ToInt32(il, opnd)); break;
                        case OperandType.InlineTok: ci.Operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); break;
                    }
                }
                catch { err = "operand resolve"; return false; }

                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        internal static int CountCall(MethodBase mb, string calleeName, string declTypeName)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase g = ins[i].Operand as MethodBase;
                if (g == null || g.Name != calleeName) continue;
                if (declTypeName != null && !TypeIs(g.DeclaringType, declTypeName)) continue;
                n++;
            }
            return n;
        }

        internal static int CountField(MethodBase mb, string fieldName, string declTypeName)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                FieldInfo g = ins[i].Operand as FieldInfo;
                if (g == null || g.Name != fieldName) continue;
                if (declTypeName != null && !TypeIs(g.DeclaringType, declTypeName)) continue;
                n++;
            }
            return n;
        }

        internal static int CountLdstr(MethodBase mb, string literal)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "ldstr") continue;
                string s = ins[i].Operand as string;
                if (s != null && s == literal) n++;
            }
            return n;
        }

        internal static bool TypeIs(Type dt, string want)
        {
            if (dt == null) return false;
            if (dt.Name == want) return true;
            return dt.Name.StartsWith(want + (char)96, StringComparison.Ordinal);
        }
    }
}
