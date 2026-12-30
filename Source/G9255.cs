// ============================================================================
// G9255 · 死亡休息绑定检查串：容量与时间段按版本戳缓存（命中回填原版串）
//



//            调用计数：get_DeathrestGene×6、Translator.Translate×4、TranslatorFormattedStringExtensions.Translate×1、
//                      get_Props×1、Pawn.get_NameShortColored×1、get_CurrentCapacity×1、get_DeathrestCapacity×1、
//                      GenDate.ToStringTicksToPeriod×2、GenText.ToStringPercent×2、TaggedString.Resolve×1、
//                      AppendFormatted 共 7、ToStringAndClear×2、String.Concat×2
//            字段读取：boundPawn×2、presenceTicks×3、displayTimeActive×1、Gene_Deathrest.deathrestTicks×3
//            分支 6（boundPawn 空、DeathrestGene 空、displayTimeActive 假、presenceTicks 非正、deathrestTicks 非正、跳尾）

// 调用方   : ThingComp 虚重写，无静态调用方记录（检视串即时消费，ON_DEMAND）。
// 簇       : VC-RH-COMP_ACTIVITY_INSPECT_STRING

//







//               + boundPawn.NameShortColored).Resolve()
//               + 死亡休息容量段落（CurrentCapacity 与 DeathrestCapacity 及译文 DeathrestCapacity）；



//               text += 时间段落：译文 TimeActiveThisDeathrest + presenceTicks 的周期串
//                   + deathrestTicks 的周期串 + ratio 的百分比串
//                   + 译文 MinimumNeededToApply（参数 0.75 的百分比串）；





//   周期串 = ToStringTicksToPeriod(allowSeconds:true, shortForm:true, canUseDecimals:true,
//             allowYears:true, canUseDecimalsShortForm:false)，当前版本 GenDate 实现为整数单位：
//             小于 600 ticks 显示秒（RoundToInt(t/60)），小于 60000 显示小时（RoundToInt(t/2500)），
//             小于 3600000 显示天（RoundToInt(t/60000)），其余显示年（RoundToInt(t/3600000)）。
//   百分比串 = GenText.ToStringPercent(ratio) = (ratio*100).ToStringDecimalIfSmall() + "%"，
//             小数值按 0.01 或 0.1 步进、大数值取整（当前版本 GenText 实现），不是整百分比。
//   依赖面   = boundPawn 引用与 NameShortColored、DeathrestGene 引用（私有属性，含缓存填充副作用）、
//             CurrentCapacity（当前版本为遍历 boundBuildings 计数）、DeathrestCapacity、Props.displayTimeActive、
//             presenceTicks、Gene_Deathrest.deathrestTicks、语言与 DevMode（全部 Translate 的依赖）。
//   基类段   = 实测 146 条指令内无 base.CompInspectStringExtra 调用（逐条核过调用清单），
//             故命中路径无需调用基类，指纹不含基类文本，全方法成本在命中时消除。
//
// ── 为什么可以改（严格等价性）────────────────────────────────────────────
//   命中条件 = 同一实例上全部分量不变：boundPawn 引用、NameShortColored 的 Resolve 结果、
//     DeathrestGene 引用、CurrentCapacity、DeathrestCapacity、displayTimeActive、时间段是否进入、
//     两个周期段的输出取整单位值（PeriodKey，与原版周期串喂给译文的整数逐字同源）、百分比原串、
//     activeLanguage 与 defaultLanguage 引用、DevMode。
//   缓存值不是自己拼的：未命中时让原版跑一遍，Postfix 把它的真实返回值原样存下，
//     含五个静态译文键（BoundTo、DeathrestCapacity、TimeActiveThisDeathrest、
//     MinimumNeededToApply、WillBindOnFirstUse）在当前语言下的结果，故不另建译文缓存
//     （分层拼装等于重写公式，偏差风险高于收益，整串存原版返回值替代之）。


//     RoundToInt 取整，整除秒桶会在 30 ticks 一类取整边界上串味，故桶键直接取原版实际输出的
//     取整单位值加单位码，桶内周期串必然相同、命中范围反而更宽；其二，deathrestTicks 不存原值，
//     存同一 PeriodKey——其对输出的影响只有周期串（桶覆盖）与百分比分子分母（百分比原串覆盖），
//     而百分比另存原串指纹（ToStringDecimalIfSmall 的步进随数值档变化，整数百分比桶会串味）。
//
// ── 反射取值与惰性初始化自检 ────────────────────────────────────────────────────────

//     BindingFlags.Static 取字段集合并逐字段 f.IsStatic 再筛；boundPawn 是私有实例字段
//     （Validate 显式判非空、非静态、类型 Pawn），经已解析 FieldInfo 对实例取值；
//     DeathrestGene 是私有实例属性，经已解析的 getter MethodInfo Invoke；未对 Find 类做任何反射。
//   惰性初始化防线：本类无静态构造函数；静态字段初始化器只有 entries（new ConditionalWeakTable）、
//     CreateEntryCallback（方法组）、shadowRemaining 与 callsUntilVerify（字面量常量），
//     均不读 Find.* / DefDatabase / Current.Game；[ThreadStatic] 字段全部无初始化器。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   · 锚点不合格（代际/极性/类型/IL 结构）⇒ Validate 非 null ⇒ 整模块不挂载（fail-closed）。
//   · 补丁体任何异常 ⇒ 一律 return true 交还原版（fail-open）。
//   · 影子抽检：前 512 次命中与之后每 8192 次命中，让原版照跑并逐字比对，不一致立即停用快速路径。

//     走手动 Patch 分支）；全文无悬空 HarmonyPatch 目标，故不走类处理器分支。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9255", "死亡休息绑定检查串：容量与时间缓存", 2, HostGen.V17)]
    public static class G9255
    {
        public static ModuleState State;
        private const int Slot = 717;
        public const string ContractId = "G9255.VC-RH-COMP_ACTIVITY_INSPECT_STRING.deathrest-inspect-memo.v1";
        public const string ContractDescription =
            "改什么：死亡休息绑定建筑的检视串每次调用都在重查绑定者名字、查译文并逐段拼时间与百分比。\n"
            + "怎么走：原版每次都求 NameShortColored、容量、两段周期串与百分比串，再用插值处理器拼出整串。\n"
            + "为什么白跑：绑定者、基因、容量、时间取整值、百分比串与语言都没变时，拼出的就是同一个字符串。\n"
            + "好处：本模块把每次重拼改成版本戳不变直接返回上次的串，变了才让原版重算一次；时间按原版周期取整单位分桶，桶内不重算。\n"
            + "不改变什么：返回值永远是原版自己算出的那个串（本模块从不自己拼字符串）；\n"
            + "补丁体异常一律交还原版，原版该抛的异常照抛。\n"
            + "安全网：挂载前核对代际、成员极性、目标方法 IL 结构（权威操作码表逐条解码并自校准）；\n"
            + "前 512 次命中与之后每 8192 次命中做影子比对，不一致立即停用快速路径。";

        // ── 实测记录的数字：只作记录与 Report 展示，不作放行硬门（结构计数才是门）──
        private const int EvidenceCodeSize = 486;     // 记录用：486 B / 146 条指令
        private const int EvidenceInsnCount = 146;    // 记录用
        private const int EvidenceAppendFormatted = 7;
        private const int ShadowCalls = 512;          // 挂载后前 N 次命中逐次影子比对
        private const int VerifyEvery = 8192;         // 之后每 N 次命中再抽一次

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static FieldInfo boundField;
        private static FieldInfo presenceField;
        private static FieldInfo displayField;
        private static MethodInfo deathrestGeneGetter;
        private static FieldInfo deathrestTicksField;
        private static MethodInfo currentCapacityGetter;
        private static MethodInfo deathrestCapacityGetter;
        private static MethodInfo nameShortGetter;
        private static bool resolved;

        // 锚点实测读数（只读展示，不参与放行判定）
        private static int anchorCodeSize = -1;
        private static int anchorInsnCount = -1;
        private static int anchorTranslatePlain = -1;
        private static int anchorTranslateFmt = -1;
        private static int anchorGeneCalls = -1;
        private static int anchorPropsCalls = -1;
        private static int anchorNameCalls = -1;
        private static int anchorCurCapCalls = -1;
        private static int anchorMaxCapCalls = -1;
        private static int anchorPeriodCalls = -1;
        private static int anchorPercentCalls = -1;
        private static int anchorBoundLoads = -1;
        private static int anchorPresenceLoads = -1;
        private static int anchorDisplayLoads = -1;
        private static int anchorDeathrestTickLoads = -1;
        private static int anchorResolveCalls = -1;
        private static int anchorToStringCalls = -1;
        private static int anchorAppendFormatted = -1;

        private static long calls, hits, misses, fallbacks, faults, stores, shadowChecks, shadowMismatches;
        private static int shadowRemaining = ShadowCalls;
        private static int callsUntilVerify = VerifyEvery;
        private static bool fastDisabled;

        private sealed class Entry
        {
            public string Text;
            public Pawn BoundRef;
            public string BoundName;
            public object GeneRef;
            public int CurCap;
            public int MaxCap;
            public bool DisplayTimeActive;
            public bool TimeSection;
            public int PresencePeriodKey;
            public int DeathrestPeriodKey;
            public string PercentText;
            public object ActiveLanguage;
            public object DefaultLanguage;
            public bool DevMode;
        }

        private static ConditionalWeakTable<CompDeathrestBindable, Entry> entries = new ConditionalWeakTable<CompDeathrestBindable, Entry>();
        private static readonly ConditionalWeakTable<CompDeathrestBindable, Entry>.CreateValueCallback CreateEntryCallback = CreateEntry;

        // 跨 Prefix/Postfix 的配对状态：按线程隔离，避免并发写入互相串味
        [ThreadStatic] private static bool pendingArmed;
        [ThreadStatic] private static string pendingShadow;
        [ThreadStatic] private static Pawn pendingBoundRef;
        [ThreadStatic] private static string pendingBoundName;
        [ThreadStatic] private static object pendingGeneRef;
        [ThreadStatic] private static int pendingCurCap;
        [ThreadStatic] private static int pendingMaxCap;
        [ThreadStatic] private static bool pendingDisplay;
        [ThreadStatic] private static bool pendingTime;
        [ThreadStatic] private static int pendingPresenceKey;
        [ThreadStatic] private static int pendingDeathrestKey;
        [ThreadStatic] private static string pendingPercent;
        [ThreadStatic] private static object pendingActiveLanguage;
        [ThreadStatic] private static object pendingDefaultLanguage;
        [ThreadStatic] private static bool pendingDevMode;

        private static Entry CreateEntry(CompDeathrestBindable key) { return new Entry(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            hostType = typeof(CompDeathrestBindable);
            targetMethod = AccessTools.Method(hostType, "CompInspectStringExtra", Type.EmptyTypes);
            boundField = AccessTools.Field(hostType, "boundPawn");
            presenceField = AccessTools.Field(hostType, "presenceTicks");
            displayField = AccessTools.Field(typeof(CompProperties_DeathrestBindable), "displayTimeActive");
            deathrestGeneGetter = AccessTools.PropertyGetter(hostType, "DeathrestGene");
            deathrestTicksField = AccessTools.Field(typeof(Gene_Deathrest), "deathrestTicks");
            currentCapacityGetter = AccessTools.PropertyGetter(typeof(Gene_Deathrest), "CurrentCapacity");
            deathrestCapacityGetter = AccessTools.PropertyGetter(typeof(Gene_Deathrest), "DeathrestCapacity");
            nameShortGetter = AccessTools.PropertyGetter(typeof(Pawn), "NameShortColored");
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
            MethodBase t = targetMethod;
            if (t == null || harmony == null) return;
            MethodInfo pre = typeof(G9255).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9255).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9255 仅支持 RimWorld 1.7";
            if (hostType == null) return "G9255 找不到 CompDeathrestBindable";
            if (targetMethod == null) return "G9255 目标方法 CompDeathrestBindable::CompInspectStringExtra 缺失";
            if (targetMethod.IsStatic) return "G9255 目标方法应为实例方法（虚重写，this 不占 __0）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9255 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(string)) return "G9255 目标返回类型=" + mi.ReturnType.FullName + "，要求 System.String";
            if (mi.GetParameters().Length != 0) return "G9255 目标参数个数=" + mi.GetParameters().Length + "，要求 0";
            if (mi.DeclaringType != hostType) return "G9255 目标声明类型不是 CompDeathrestBindable 本身";

            // 反射成员：非空 + 极性 + 类型（实例成员绝不可当静态靶）
            if (boundField == null) return "G9255 读不到 CompDeathrestBindable.boundPawn";
            if (boundField.IsStatic) return "G9255 boundPawn 不应是静态字段";
            if (boundField.FieldType != typeof(Pawn))
                return "G9255 boundPawn 类型=" + boundField.FieldType + "，要求 Verse.Pawn";
            if (presenceField == null) return "G9255 读不到 CompDeathrestBindable.presenceTicks";
            if (presenceField.IsStatic) return "G9255 presenceTicks 不应是静态字段";
            if (presenceField.FieldType != typeof(int))
                return "G9255 presenceTicks 类型=" + presenceField.FieldType + "，要求 System.Int32";
            if (displayField == null) return "G9255 读不到 CompProperties_DeathrestBindable.displayTimeActive";
            if (displayField.IsStatic) return "G9255 displayTimeActive 不应是静态字段";
            if (displayField.FieldType != typeof(bool))
                return "G9255 displayTimeActive 类型=" + displayField.FieldType + "，要求 System.Boolean";
            if (deathrestGeneGetter == null) return "G9255 读不到 DeathrestGene 属性 getter";
            if (deathrestGeneGetter.IsStatic) return "G9255 DeathrestGene getter 不应是静态的";
            if (deathrestGeneGetter.ReturnType != typeof(Gene_Deathrest))
                return "G9255 DeathrestGene 返回类型=" + deathrestGeneGetter.ReturnType + "，要求 RimWorld.Gene_Deathrest";
            if (deathrestTicksField == null) return "G9255 读不到 Gene_Deathrest.deathrestTicks";
            if (deathrestTicksField.IsStatic) return "G9255 deathrestTicks 不应是静态字段";
            if (deathrestTicksField.FieldType != typeof(int))
                return "G9255 deathrestTicks 类型=" + deathrestTicksField.FieldType + "，要求 System.Int32";
            if (currentCapacityGetter == null) return "G9255 读不到 Gene_Deathrest.CurrentCapacity getter";
            if (currentCapacityGetter.IsStatic) return "G9255 CurrentCapacity getter 不应是静态的";
            if (currentCapacityGetter.ReturnType != typeof(int))
                return "G9255 CurrentCapacity 返回类型=" + currentCapacityGetter.ReturnType + "，要求 System.Int32";
            if (deathrestCapacityGetter == null) return "G9255 读不到 Gene_Deathrest.DeathrestCapacity getter";
            if (deathrestCapacityGetter.IsStatic) return "G9255 DeathrestCapacity getter 不应是静态的";
            if (deathrestCapacityGetter.ReturnType != typeof(int))
                return "G9255 DeathrestCapacity 返回类型=" + deathrestCapacityGetter.ReturnType + "，要求 System.Int32";
            if (nameShortGetter == null) return "G9255 读不到 Pawn.NameShortColored getter";
            if (nameShortGetter.IsStatic) return "G9255 NameShortColored getter 不应是静态的";
            if (nameShortGetter.ReturnType != typeof(TaggedString))
                return "G9255 NameShortColored 返回类型=" + nameShortGetter.ReturnType + "，要求 Verse.TaggedString";

            
            string ilError = ScanIl(targetMethod);
            if (ilError != null) return "G9255 " + ilError;
            if (anchorTranslatePlain != 4)
                return "G9255 目标体内 Translator.Translate 调用=" + anchorTranslatePlain + "，要求 4";
            if (anchorTranslateFmt != 1)
                return "G9255 目标体内格式化 Translate 调用=" + anchorTranslateFmt + "，要求 1";
            if (anchorGeneCalls != 6)
                return "G9255 目标体内 DeathrestGene 读取=" + anchorGeneCalls + "，要求 6";
            if (anchorPropsCalls != 1)
                return "G9255 目标体内 get_Props 调用=" + anchorPropsCalls + "，要求 1";
            if (anchorNameCalls != 1)
                return "G9255 目标体内 NameShortColored 读取=" + anchorNameCalls + "，要求 1";
            if (anchorCurCapCalls != 1)
                return "G9255 目标体内 CurrentCapacity 读取=" + anchorCurCapCalls + "，要求 1";
            if (anchorMaxCapCalls != 1)
                return "G9255 目标体内 DeathrestCapacity 读取=" + anchorMaxCapCalls + "，要求 1";
            if (anchorPeriodCalls != 2)
                return "G9255 目标体内 ToStringTicksToPeriod 调用=" + anchorPeriodCalls + "，要求 2";
            if (anchorPercentCalls != 2)
                return "G9255 目标体内 ToStringPercent 调用=" + anchorPercentCalls + "，要求 2";
            if (anchorBoundLoads != 2)
                return "G9255 目标体内 boundPawn 读取=" + anchorBoundLoads + "，要求 2";
            if (anchorPresenceLoads != 3)
                return "G9255 目标体内 presenceTicks 读取=" + anchorPresenceLoads + "，要求 3";
            if (anchorDisplayLoads != 1)
                return "G9255 目标体内 displayTimeActive 读取=" + anchorDisplayLoads + "，要求 1";
            if (anchorDeathrestTickLoads != 3)
                return "G9255 目标体内 deathrestTicks 读取=" + anchorDeathrestTickLoads + "，要求 3";
            if (anchorResolveCalls != 1)
                return "G9255 目标体内 TaggedString.Resolve 调用=" + anchorResolveCalls + "，要求 1";
            if (anchorToStringCalls != 2)
                return "G9255 目标体内 ToStringAndClear 调用=" + anchorToStringCalls + "，要求 2";
            if (anchorAppendFormatted < 5)
                return "G9255 目标体内 AppendFormatted 调用=" + anchorAppendFormatted + "，要求>=5";

            MethodInfo mPre = typeof(G9255).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9255 Prefix 方法缺失";
            MethodInfo mPost = typeof(G9255).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9255 Postfix 方法缺失";
            return null;
        }

        // ── 补丁体：实例靶必须用 __instance；命中即给结果并跳过原版，其余一律放行 ──────
        private static bool Prefix(CompDeathrestBindable __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingArmed = false;
            pendingShadow = null;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (fastDisabled) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                if (boundField == null || deathrestGeneGetter == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                // 快照按原版求值顺序：先 boundPawn，后 DeathrestGene（getter 含缓存填充副作用，镜像原版调用）
                Pawn bound = boundField.GetValue(__instance) as Pawn;
                Gene_Deathrest gene = null;
                if (bound != null)
                {
                    object g = deathrestGeneGetter.Invoke(__instance, null);
                    gene = g as Gene_Deathrest;
                }

                pendingBoundRef = bound;
                pendingBoundName = null;
                pendingGeneRef = null;
                pendingCurCap = 0;
                pendingMaxCap = 0;
                pendingDisplay = false;
                pendingTime = false;
                pendingPresenceKey = 0;
                pendingDeathrestKey = 0;
                pendingPercent = null;
                pendingActiveLanguage = LanguageDatabase.activeLanguage;
                pendingDefaultLanguage = LanguageDatabase.defaultLanguage;
                pendingDevMode = Prefs.DevMode;

                if (bound != null && gene != null)
                {
                    pendingBoundName = bound.NameShortColored.Resolve();
                    pendingGeneRef = gene;
                    pendingCurCap = gene.CurrentCapacity;
                    pendingMaxCap = gene.DeathrestCapacity;
                    pendingDisplay = __instance.Props.displayTimeActive;
                    int presence = __instance.presenceTicks;
                    int dTicks = gene.deathrestTicks;
                    if (pendingDisplay && presence > 0 && dTicks > 0)
                    {
                        pendingTime = true;
                        pendingPresenceKey = PeriodKey(presence);
                        pendingDeathrestKey = PeriodKey(dTicks);
                        float ratio = Mathf.Clamp01((float)presence / (float)dTicks);
                        pendingPercent = ratio.ToStringPercent();
                    }
                }

                Entry e;
                if (entries.TryGetValue(__instance, out e) && e != null && e.Text != null && Matches(e))
                {
                    if (shadowRemaining > 0 || callsUntilVerify <= 0)
                    {
                        if (shadowRemaining > 0) shadowRemaining--; else callsUntilVerify = VerifyEvery;
                        pendingArmed = true;
                        pendingShadow = e.Text;
                        if (meter) ModuleProbe.Miss(Slot); return true;                       // 影子模式：原版照跑，Postfix 比对
                    }
                    callsUntilVerify--;
                    __result = e.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                pendingArmed = true;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                fastDisabled = true;
                try { if (State != null) Gate.Block(State, "G9255.检查串缓存/" + Gate.Desc(ex)); } catch { }
                return true;                           // Fail-safe：任何异常必回落原生
            }
        }

        private static bool Matches(Entry e)
        {
            return ReferenceEquals(e.BoundRef, pendingBoundRef)
                && string.Equals(e.BoundName, pendingBoundName, StringComparison.Ordinal)
                && ReferenceEquals(e.GeneRef, pendingGeneRef)
                && e.CurCap == pendingCurCap
                && e.MaxCap == pendingMaxCap
                && e.DisplayTimeActive == pendingDisplay
                && e.TimeSection == pendingTime
                && e.PresencePeriodKey == pendingPresenceKey
                && e.DeathrestPeriodKey == pendingDeathrestKey
                && string.Equals(e.PercentText, pendingPercent, StringComparison.Ordinal)
                && ReferenceEquals(e.ActiveLanguage, pendingActiveLanguage)
                && ReferenceEquals(e.DefaultLanguage, pendingDefaultLanguage)
                && e.DevMode == pendingDevMode;
        }

        // 原版周期串（短形式、无小数短形式）的实际输出单位：当前版本 GenDate 实现
        // 小于 600 ticks 取秒的 RoundToInt(v/60)，小于 60000 取小时 RoundToInt(v/2500)，
        // 小于 3600000 取天 RoundToInt(v/60000)，其余取年 RoundToInt(v/3600000)。
        // 键 = 取整值*4 + 单位码（0 秒、1 时、2 天、3 年），调用方保证 ticks 为正（原版门控同）。
        // 桶内两值喂给同一译文键的整数相同，故周期串逐字相同。
        private static int PeriodKey(int ticks)
        {
            if (ticks < 600) return Mathf.RoundToInt((float)ticks / 60f) * 4;
            if (ticks < 60000) return Mathf.RoundToInt((float)ticks / 2500f) * 4 + 1;
            if (ticks < 3600000) return Mathf.RoundToInt((float)ticks / 60000f) * 4 + 2;
            return Mathf.RoundToInt((float)ticks / 3600000f) * 4 + 3;
        }

        private static void Postfix(CompDeathrestBindable __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (pendingShadow != null)
            {
                string expected = pendingShadow;
                pendingShadow = null;
                shadowChecks++;
                if (!string.Equals(expected, __result, StringComparison.Ordinal))
                {
                    shadowMismatches++;
                    fastDisabled = true;
                    try { if (State != null) Gate.Block(State, "G9255.影子校验不一致：缓存与重算不等"); } catch { }
                }
            }
            if (!pendingArmed) return;
            pendingArmed = false;
            if (__instance == null || __result == null) return;
            try
            {
                Entry e = entries.GetValue(__instance, CreateEntryCallback);
                if (e == null) return;
                e.Text = __result;
                e.BoundRef = pendingBoundRef;
                e.BoundName = pendingBoundName;
                e.GeneRef = pendingGeneRef;
                e.CurCap = pendingCurCap;
                e.MaxCap = pendingMaxCap;
                e.DisplayTimeActive = pendingDisplay;
                e.TimeSection = pendingTime;
                e.PresencePeriodKey = pendingPresenceKey;
                e.DeathrestPeriodKey = pendingDeathrestKey;
                e.PercentText = pendingPercent;
                e.ActiveLanguage = pendingActiveLanguage;
                e.DefaultLanguage = pendingDefaultLanguage;
                e.DevMode = pendingDevMode;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9255", e); }
        }

        
        private static string ScanIl(MethodBase host)
        {
            MethodBody body = host.GetMethodBody();
            if (body == null) return "目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "目标方法 IL 为空";
            Dictionary<int, OpCode> table = BuildOpTable();
            if (table.Count < 200) return "操作码表条目数=" + table.Count + "，权威表读取不完整";
            Module module = host.Module;
            int pos = 0;
            int insns = 0;
            int translatePlain = 0, translateFmt = 0, geneCalls = 0, propsCalls = 0, nameCalls = 0;
            int curCapCalls = 0, maxCapCalls = 0, periodCalls = 0, percentCalls = 0;
            int boundLoads = 0, presenceLoads = 0, displayLoads = 0, dTickLoads = 0;
            int resolveCalls = 0, toStringAndClear = 0, appendFormatted = 0;
            while (pos < il.Length)
            {
                int at = pos;
                int b = il[pos++];
                int key = b;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return "双字节前缀不完整@IL_" + at.ToString("X4");
                    key = 0xFE00 | il[pos++];
                }
                OpCode op;
                if (!table.TryGetValue(key, out op)) return "未知操作码 0x" + key.ToString("X4") + "@IL_" + at.ToString("X4");
                insns++;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                    case OperandType.ShortInlineBrTarget:
                        pos += 1;
                        break;
                    case OperandType.InlineVar:
                        pos += 2;
                        break;
                    case OperandType.ShortInlineR:
                    case OperandType.InlineI:
                    case OperandType.InlineBrTarget:
                        pos += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        pos += 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > il.Length) return "InlineSwitch 越界@IL_" + at.ToString("X4");
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4L * n > il.Length) return "InlineSwitch 计数异常@IL_" + at.ToString("X4");
                        pos += 4 + 4 * n;
                        break;
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineTok:
                    {
                        if (pos + 4 > il.Length) return "操作数越界@IL_" + at.ToString("X4");
                        int tok = BitConverter.ToInt32(il, pos);
                        pos += 4;
                        if (op.OperandType == OperandType.InlineMethod)
                        {
                            MethodBase callee = null;
                            try { callee = module.ResolveMethod(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9255", e); callee = null; }
                            if (callee != null)
                            {
                                Type decl = callee.DeclaringType;
                                string declName = decl == null ? "" : decl.Name;
                                if (callee.Name == "Translate" && declName == "Translator") translatePlain++;
                                else if (callee.Name == "Translate" && declName == "TranslatorFormattedStringExtensions") translateFmt++;
                                else if (callee.Name == "get_DeathrestGene" && declName == "CompDeathrestBindable") geneCalls++;
                                else if (callee.Name == "get_Props" && declName == "CompDeathrestBindable") propsCalls++;
                                else if (callee.Name == "get_NameShortColored" && declName == "Pawn") nameCalls++;
                                else if (callee.Name == "get_CurrentCapacity" && declName == "Gene_Deathrest") curCapCalls++;
                                else if (callee.Name == "get_DeathrestCapacity" && declName == "Gene_Deathrest") maxCapCalls++;
                                else if (callee.Name == "ToStringTicksToPeriod" && declName == "GenDate") periodCalls++;
                                else if (callee.Name == "ToStringPercent" && declName == "GenText") percentCalls++;
                                else if (callee.Name == "Resolve" && declName == "TaggedString") resolveCalls++;
                                else if (callee.Name == "AppendFormatted") appendFormatted++;
                                else if (callee.Name == "ToStringAndClear" && declName == "DefaultInterpolatedStringHandler") toStringAndClear++;
                            }
                        }
                        else if (op.OperandType == OperandType.InlineField)
                        {
                            FieldInfo f = null;
                            try { f = module.ResolveField(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9255", e); f = null; }
                            if (f != null)
                            {
                                if (f.DeclaringType == typeof(CompDeathrestBindable) && f.Name == "boundPawn") boundLoads++;
                                else if (f.DeclaringType == typeof(CompDeathrestBindable) && f.Name == "presenceTicks") presenceLoads++;
                                else if (f.DeclaringType == typeof(CompProperties_DeathrestBindable) && f.Name == "displayTimeActive") displayLoads++;
                                else if (f.DeclaringType == typeof(Gene_Deathrest) && f.Name == "deathrestTicks") dTickLoads++;
                            }
                        }
                        break;
                    }
                    default:
                        return "未处理的操作数类型 " + op.OperandType + "@IL_" + at.ToString("X4");
                }
                if (pos > il.Length) return "操作数越过方法体末尾@IL_" + at.ToString("X4");
            }
            if (pos != il.Length) return "IL 自校准失败 consumed=" + pos + " codeSize=" + il.Length;
            anchorCodeSize = il.Length;
            anchorInsnCount = insns;
            anchorTranslatePlain = translatePlain;
            anchorTranslateFmt = translateFmt;
            anchorGeneCalls = geneCalls;
            anchorPropsCalls = propsCalls;
            anchorNameCalls = nameCalls;
            anchorCurCapCalls = curCapCalls;
            anchorMaxCapCalls = maxCapCalls;
            anchorPeriodCalls = periodCalls;
            anchorPercentCalls = percentCalls;
            anchorBoundLoads = boundLoads;
            anchorPresenceLoads = presenceLoads;
            anchorDisplayLoads = displayLoads;
            anchorDeathrestTickLoads = dTickLoads;
            anchorResolveCalls = resolveCalls;
            anchorToStringCalls = toStringAndClear;
            anchorAppendFormatted = appendFormatted;
            return null;
        }

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            Dictionary<int, OpCode> table = new Dictionary<int, OpCode>(512);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f.FieldType != typeof(OpCode)) continue;
                if (!f.IsStatic) continue;
                OpCode op = (OpCode)f.GetValue(null);
                table[op.Value & 0xFFFF] = op;
            }
            return table;
        }

        // ── 诊断 ─────────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G9255 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜放行原版=" + fallbacks
                + "｜故障=" + faults + "｜写入=" + stores
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜影子余额=" + shadowRemaining + "｜快速路径=" + (fastDisabled ? "已停用" : "启用")
                + "｜锚点 codeSize=" + anchorCodeSize + " insns=" + anchorInsnCount
                + " Translate=" + anchorTranslatePlain + "+" + anchorTranslateFmt
                + " DeathrestGene=" + anchorGeneCalls + " get_Props=" + anchorPropsCalls
                + " NameShortColored=" + anchorNameCalls
                + " CurrentCapacity=" + anchorCurCapCalls + " DeathrestCapacity=" + anchorMaxCapCalls
                + " ToStringTicksToPeriod=" + anchorPeriodCalls + " ToStringPercent=" + anchorPercentCalls
                + " ldfld:boundPawn=" + anchorBoundLoads + " ldfld:presenceTicks=" + anchorPresenceLoads
                + " ldfld:displayTimeActive=" + anchorDisplayLoads + " ldfld:deathrestTicks=" + anchorDeathrestTickLoads
                + " Resolve=" + anchorResolveCalls
                + " ToStringAndClear=" + anchorToStringCalls + " AppendFormatted=" + anchorAppendFormatted
                + "（证词 " + EvidenceCodeSize + "B/" + EvidenceInsnCount + " 指令/AppendFormatted " + EvidenceAppendFormatted + "）";
        }

        public static void Clear()
        {
            calls = hits = misses = fallbacks = faults = stores = shadowChecks = shadowMismatches = 0;
            shadowRemaining = ShadowCalls;
            callsUntilVerify = VerifyEvery;
            fastDisabled = false;
            pendingArmed = false;
            pendingShadow = null;
            pendingBoundRef = null;
            pendingBoundName = null;
            pendingGeneRef = null;
            pendingPercent = null;
            pendingActiveLanguage = null;
            pendingDefaultLanguage = null;
            entries = new ConditionalWeakTable<CompDeathrestBindable, Entry>();
        }
    }
}
