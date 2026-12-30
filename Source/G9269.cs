// ============================================================================
// G9269 · 树连接检视串：全输入指纹记忆化（命中即返回原版算过的串，未命中交还原版）
//




//            关键调用锚点（当前程序集逐条解码计数）：ThingComp::CompInspectStringExtra(base)×1、
//            AffectingBuildingsDescription×1、get_MinConnectionStrengthForSingleDryad×1、
//            get_ConnectionStrengthGainPerHourOfPruning×1、ToStringTicksToPeriod×2、
//            ToStringPercent×2、GenText::ToCommaList×1、CapitalizeFirst×2（TaggedString 与 GenText 各 1）、

//            本模块 Validate 仍以自校准复核，不硬编码 codeSize）。

//            解码：按 token 解析被调者，并以 codeSize 自校准复核。
// 调用方   : ThingComp 虚重写，无静态调用方记录（选树检视即时消费，ON_DEMAND）。
// 簇       : VC-RH-COMP_ACTIVITY_INSPECT_STRING

//



//           (spawnTick-TicksGame).ToStringTicksToPeriod()).Resolve()
//   主段 = ConnectionTorn ? "ConnectionTorn".Translate(UntornInDurationTicks.ToStringTicksToPeriod())
//                        : "ConnectedPawn": + (Connected ? connectedPawn.NameFullColored
//                                                         : "Nobody".CapitalizeFirst())
//   Connected 时追加：lastPrunedTick 60 tick 窗口内的 PruningConnectionStrength/PerHour
//     （ConnectionStrengthGainPerHourOfPruning.ToStringPercent()）、Mode.LabelCap、
//     HasProductionMode 且 Mode≠desiredMode 时的 WaitingForConnectorToChangeCaste、text2、
//     MaxDryads>0 时 DryadPlural + (count/max) + dryads.Select(NameShortColored.Resolve())
//       .ToCommaList().CapitalizeFirst()，MaxDryads==0 时 NotEnoughConnectionStrength
//       ForSingleDryad(MinConnectionStrengthForSingleDryad.ToStringPercent())、
//     无生产模式的 AlertGauranlenTreeWithoutDryadTypeLabel、
//     Mode==Gaumaker 且 MaxDryads<3 的 ConnectionStrengthTooWeakForGaumakerPod、
//     AffectingBuildingsDescription("ConnectionStrengthAffectedBy")（可为 null）。
//   不 Connected 时仅在 text2 非空时追加 text2。
//
// ── 指纹（Prefix 现场读，不调用原方法本体）──────────────────────────────────
//   base 文本（DynamicMethod 非虚 call 复刻，见 G9247 先例：MethodInfo.Invoke 会虚分派
//   回本靶造成递归）+ MaxDryads + dryads.Count + 孵化中分支的时段显示串与 Props.pawnKind
//   引用/LabelCap + 撕裂分支的时段显示串（或连接者引用 + NameFullColored.Resolve()）+
//   Connected 时：剪枝窗口位 + 窗口内的增益百分比显示串 + Mode 引用/LabelCap +
//   HasProductionMode + desiredMode 引用 + 等待切换位（+连接者全名）+
//   MaxDryads>0 时逐干龙引用 + NameShortColored.Resolve()（>32 只干龙旁路不缓存）、
//   MaxDryads==0 时最小强度百分比显示串 + Gaumaker 弱连接位 +
//   AffectingBuildingsDescription("ConnectionStrengthAffectedBy") 返回串本身 +
//   activeLanguage/defaultLanguage 引用 + Prefs.DevMode。
//   时间一律用「实际显示串」入键而非 tick 分桶：分桶会在桶内跨显示边界漏刷。
//   AffectingBuildingsDescription 依赖地图内建筑集合，无法廉价指纹，故把该方法返回串
//   本身入键（与 G9247「全部输入入键」同一判据；命中期仍付该段与逐干龙 Resolve 的
//   输入读取，省下的是 LINQ Select 迭代器/ToCommaList/CapitalizeFirst、其余全部
//   Translate/Concat 段与终串拼装）。
//
// ── 为什么可以改（严格等价性）────────────────────────────────────────────
//   缓存值不是自己拼的：未命中时让原版跑一遍，Postfix 把它的真实返回值原样存下，
//   且存前重算指纹确认调用期间状态未变；命中条件 = 上述全部输入逐项相等。

//   base 段收益说明：命中路径仍须付 base 非虚调用算指纹，base 段
//   成本未消除，本模块收益只计非 base 段；G502 的 CapitalizeFirst 记忆化收益不重复计。
//
// ── 线程与静态初始化自检 ──────────────────────────────────────────────
//   线程：全文唯一的 GetValue(null) 在 BuildOpTable（读 OpCodes 字段表），取前已以
//     BindingFlags.Static 取字段并逐字段 f.IsStatic 筛；dryads/spawnTick/lastPrunedTick/
//     MinConnectionStrengthForSingleDryad 均显式判非静态极性；未对 Find 类做反射。
//   初始化：无静态构造函数；静态字段初始化器只有 entries（new ConditionalWeakTable）、
//     CreateEntryCallback（方法组）与字面量计数器，均不读 Find.*/DefDatabase/Current.Game；
//     [ThreadStatic] 字段全部无初始化器。Find.TickManager 只在 Prefix 指纹内读（主线程
//     检视调用时），异常即回落原版。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   · 锚点不合格（代际/极性/类型/参数/IL 结构计数）⇒ Validate 非 null ⇒ 整模块不挂载。
//   · 指纹为 null（列表缺失/>32/元素为 null/成员缺失）⇒ 放行原版且不缓存。
//   · 补丁体任何异常 ⇒ 一律 return true 交还原版（fail-open）。
//   · 影子抽检：前 512 次命中与之后每 8192 次命中让原版照跑并逐字比对，不一致
//     立即停用快速路径并清缓存。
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
    [LeanModule("G9269", "树连接检视串记忆化", 2, HostGen.V17)]
    public static class G9269
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest 行号（615），四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 612;
        public const string ContractId = "G9269.VC-RH-COMP_ACTIVITY_INSPECT_STRING.tree-connection-inspect-memo.v1";
        public const string ContractDescription =
            "承载 ExactKey: Assembly-CSharp::RimWorld.CompTreeConnection::CompInspectStringExtra@0x0600A608"
            + "（当前程序集实读：实例虚方法 / 零形参 / 返回 string / 949B / 304 指令 / 95 调用）。"
            + "消除的成本：每次调用重算的 LINQ Select 迭代器与闭包、ToCommaList 与 CapitalizeFirst、"
            + "多段 Translate/Resolve/Concat 与孵化中/撕裂时段串、剪枝增益与最小强度百分比串。"
            + "做法：Prefix 以全输入指纹（base 文本、干龙数与上限、时段显示串、连接者全名、"
            + "剪枝窗口与增益显示串、模式、逐干龙 Resolve 名、影响建筑描述串、语言与 DevMode）"
            + "查 ConditionalWeakTable（实例 1:1、随 GC 回收），命中即返回上次原版算出的串；"
            + "未命中放行原版，Postfix 重算指纹一致才回写。干龙超过 32 只旁路不缓存。"
            + "安全：挂载前核代际、成员极性与 IL 结构锚点；影子抽检不一致立即停用快速路径；"
            + "任何异常一律 return true 回落原生执行。触发条件：选中树检视（ON_DEMAND）。";

        // ── 当前实测数字：只作记录与 Report 展示，不作放行判据 ──
        private const int EvidenceCodeSize = 949;
        private const int EvidenceInsnCount = 304;
        private const int EvidenceCallCount = 95;
        private const int MaxDryadsCached = 32;
        private const int ShadowCalls = 512;
        private const int VerifyEvery = 8192;

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static FieldInfo dryadsField;
        private static FieldInfo spawnTickField;
        private static FieldInfo lastPrunedField;
        private static MethodInfo minStrengthGetter;
        private static MethodInfo affectingMethod;
        private static MethodInfo baseInspect;
        private static Func<ThingComp, string> baseInspectCall;
        private static bool resolved;

        // 锚点实测读数（只读展示，不参与放行判定；结构计数门在 Validate）
        private static int anchorCodeSize = -1;
        private static int anchorInsnCount = -1;
        private static int anchorCalls = -1;
        private static int anchorNewobj = -1;
        private static int anchorBranches = -1;
        private static int anchorBaseCalls = -1;
        private static int anchorAffectingCalls = -1;
        private static int anchorMinGetter = -1;
        private static int anchorGainGetter = -1;
        private static int anchorPeriodCalls = -1;
        private static int anchorPercentCalls = -1;
        private static int anchorCommaCalls = -1;
        private static int anchorCapitalizeCalls = -1;
        private static int anchorMaxGetter = -1;
        private static int anchorSelectCalls = -1;
        private static int anchorLdstr = -1;

        private static long calls, hits, misses, fallbacks, bypasses, faults, stores, discards, shadowChecks, shadowMismatches;
        private static int shadowRemaining = ShadowCalls;
        private static int callsUntilVerify = VerifyEvery;
        private static bool fastDisabled;

        private sealed class Entry
        {
            public string Text;
            public string Fingerprint;
            public bool HasText;
        }

        private static ConditionalWeakTable<CompTreeConnection, Entry> entries = new ConditionalWeakTable<CompTreeConnection, Entry>();
        private static readonly ConditionalWeakTable<CompTreeConnection, Entry>.CreateValueCallback CreateEntryCallback = CreateEntry;

        // 跨 Prefix/Postfix 的配对状态：按线程隔离，避免并发写入互相串味
        [ThreadStatic] private static bool pendingArmed;
        [ThreadStatic] private static string pendingShadow;
        [ThreadStatic] private static string pendingFingerprint;

        private static Entry CreateEntry(CompTreeConnection key) { return new Entry(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-closed（Validate 拦截）
            try
            {
                hostType = typeof(CompTreeConnection);
                targetMethod = AccessTools.Method(hostType, "CompInspectStringExtra", Type.EmptyTypes);
                dryadsField = AccessTools.Field(hostType, "dryads");
                spawnTickField = AccessTools.Field(hostType, "spawnTick");
                lastPrunedField = AccessTools.Field(hostType, "lastPrunedTick");
                minStrengthGetter = AccessTools.PropertyGetter(hostType, "MinConnectionStrengthForSingleDryad");
                affectingMethod = AccessTools.Method(hostType, "AffectingBuildingsDescription", new Type[] { typeof(string) });
                baseInspect = AccessTools.Method(typeof(ThingComp), "CompInspectStringExtra", Type.EmptyTypes);
                if (baseInspect != null && baseInspect.IsVirtual)
                {
                    // 非虚 base 调用复刻：原版体内是 call（非虚）到 ThingComp 本体；
                    // MethodInfo.Invoke / 委托都会虚分派回 CompTreeConnection 本靶 ⇒ 递归。
                    DynamicMethod dm = new DynamicMethod("G9269_BaseInspect", typeof(string),
                        new Type[] { typeof(ThingComp) }, typeof(G9269).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseInspect);
                    il.Emit(OpCodes.Ret);
                    baseInspectCall = (Func<ThingComp, string>)dm.CreateDelegate(typeof(Func<ThingComp, string>));
                }
            }
            catch (Exception)
            {
                targetMethod = null;
                dryadsField = null;
                spawnTickField = null;
                lastPrunedField = null;
                minStrengthGetter = null;
                affectingMethod = null;
                baseInspect = null;
                baseInspectCall = null;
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
            Resolve();
            MethodBase t = targetMethod;
            if (t == null || harmony == null) return;
            MethodInfo pre = typeof(G9269).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9269).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9269 仅支持 RimWorld 1.7";
            if (hostType == null) return "G9269 找不到 CompTreeConnection";
            if (targetMethod == null) return "G9269 目标方法 CompTreeConnection::CompInspectStringExtra 缺失";
            if (targetMethod.IsStatic) return "G9269 目标方法应为实例方法（虚重写，this 不占 __0）";
            if (!targetMethod.IsVirtual) return "G9269 目标方法应为虚方法（ThingComp 重写）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9269 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(string)) return "G9269 目标返回类型=" + mi.ReturnType.FullName + "，要求 System.String";
            if (mi.GetParameters().Length != 0) return "G9269 目标参数个数=" + mi.GetParameters().Length + "，要求 0";
            if (mi.DeclaringType != hostType) return "G9269 目标声明类型不是 CompTreeConnection 本身";

            // 反射成员：非空 + 极性 + 类型（实例成员绝不可当静态靶）
            if (dryadsField == null) return "G9269 读不到 CompTreeConnection.dryads";
            if (dryadsField.IsStatic) return "G9269 dryads 不应是静态字段";
            if (dryadsField.FieldType != typeof(List<Pawn>))
                return "G9269 dryads 类型=" + dryadsField.FieldType + "，要求 List<Pawn>";
            if (spawnTickField == null) return "G9269 读不到 CompTreeConnection.spawnTick";
            if (spawnTickField.IsStatic) return "G9269 spawnTick 不应是静态字段";
            if (spawnTickField.FieldType != typeof(int))
                return "G9269 spawnTick 类型=" + spawnTickField.FieldType + "，要求 System.Int32";
            if (lastPrunedField == null) return "G9269 读不到 CompTreeConnection.lastPrunedTick";
            if (lastPrunedField.IsStatic) return "G9269 lastPrunedTick 不应是静态字段";
            if (lastPrunedField.FieldType != typeof(int))
                return "G9269 lastPrunedTick 类型=" + lastPrunedField.FieldType + "，要求 System.Int32";
            if (minStrengthGetter == null) return "G9269 读不到 get_MinConnectionStrengthForSingleDryad";
            if (minStrengthGetter.IsStatic) return "G9269 MinConnectionStrengthForSingleDryad 不应是静态成员";
            if (minStrengthGetter.ReturnType != typeof(float))
                return "G9269 MinConnectionStrengthForSingleDryad 返回=" + minStrengthGetter.ReturnType + "，要求 System.Single";
            if (affectingMethod == null) return "G9269 读不到 AffectingBuildingsDescription(string)";
            if (affectingMethod.IsStatic) return "G9269 AffectingBuildingsDescription 不应是静态方法";
            if (affectingMethod.ReturnType != typeof(string))
                return "G9269 AffectingBuildingsDescription 返回=" + affectingMethod.ReturnType + "，要求 System.String";
            ParameterInfo[] ap = affectingMethod.GetParameters();
            if (ap.Length != 1 || ap[0].ParameterType != typeof(string))
                return "G9269 AffectingBuildingsDescription 参数形态不符（要求单个 string）";
            if (baseInspect == null) return "G9269 基类方法缺失：ThingComp::CompInspectStringExtra()";
            if (!baseInspect.IsVirtual) return "G9269 ThingComp::CompInspectStringExtra 不再是虚方法，非虚复刻的前提已变";
            if (baseInspect.ReturnType != typeof(string)) return "G9269 基类方法返回类型不符，要求 System.String";
            if (baseInspect.GetParameters().Length != 0) return "G9269 基类方法参数个数不符，要求 0";
            if (baseInspectCall == null) return "G9269 非虚基类调用委托创建失败";

            
            string ilError = ScanIl(targetMethod);
            if (ilError != null) return "G9269 " + ilError;
            if (anchorBaseCalls != 1)
                return "G9269 目标体内 ThingComp::CompInspectStringExtra 调用=" + anchorBaseCalls + "，要求 1";
            if (anchorAffectingCalls != 1)
                return "G9269 目标体内 AffectingBuildingsDescription 调用=" + anchorAffectingCalls + "，要求 1";
            if (anchorMinGetter != 1)
                return "G9269 目标体内 get_MinConnectionStrengthForSingleDryad 调用=" + anchorMinGetter + "，要求 1";
            if (anchorGainGetter != 1)
                return "G9269 目标体内 get_ConnectionStrengthGainPerHourOfPruning 调用=" + anchorGainGetter + "，要求 1";
            if (anchorPeriodCalls != 2)
                return "G9269 目标体内 ToStringTicksToPeriod 调用=" + anchorPeriodCalls + "，要求 2（孵化剩余与撕裂剩余）";
            if (anchorPercentCalls != 2)
                return "G9269 目标体内 ToStringPercent 调用=" + anchorPercentCalls + "，要求 2（剪枝增益与最小强度）";
            if (anchorCommaCalls < 1)
                return "G9269 目标体内 ToCommaList 调用=" + anchorCommaCalls + "，要求>=1（干龙逗号串段已被改写）";
            if (anchorCapitalizeCalls < 1)
                return "G9269 目标体内 CapitalizeFirst 调用=" + anchorCapitalizeCalls + "，要求>=1";
            if (anchorMaxGetter < 1)
                return "G9269 目标体内 get_MaxDryads 调用=" + anchorMaxGetter + "，要求>=1";

            MethodInfo mPre = typeof(G9269).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9269 Prefix 方法缺失";
            if (mPre.ReturnType != typeof(bool)) return "G9269 Prefix 返回类型须为 bool";
            MethodInfo mPost = typeof(G9269).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9269 Postfix 方法缺失";
            return null;
        }

        // ── 指纹构建：只读输入面，不调用原方法本体；null = 旁路（不缓存）──
        private static string BuildFingerprint(CompTreeConnection inst)
        {
            if (dryadsField == null || spawnTickField == null || lastPrunedField == null
                || minStrengthGetter == null || baseInspectCall == null) return null;
            List<Pawn> dryads = dryadsField.GetValue(inst) as List<Pawn>;
            if (dryads == null || dryads.Count > MaxDryadsCached) return null;
            for (int i = 0; i < dryads.Count; i++) if (dryads[i] == null) return null;

            TickManager tm = Find.TickManager;
            if (tm == null) return null;                 // 菜单/加载期 TickManager 未起 ⇒ 旁路不缓存
            int ticksGame = tm.TicksGame;
            int maxDryads = inst.MaxDryads;
            bool connected = inst.Connected;
            bool torn = inst.ConnectionTorn;

            StringBuilder sb = new StringBuilder(384);
            App(sb, baseInspectCall(inst));
            AppInt(sb, maxDryads);
            AppInt(sb, dryads.Count);

            if (dryads.Count < maxDryads)
            {
                int spawnTick = (int)spawnTickField.GetValue(inst);
                App(sb, GenDate.ToStringTicksToPeriod(spawnTick - ticksGame));
                CompProperties_TreeConnection props = inst.Props;
                PawnKindDef kind = props == null ? null : props.pawnKind;
                AppRef(sb, kind);
                if (kind != null) App(sb, kind.LabelCap);
            }
            else App(sb, "<dryads-full>");

            if (!torn)
            {
                App(sb, "<not-torn>");
                if (connected)
                {
                    Pawn cp = inst.ConnectedPawn;
                    if (cp == null) return null;
                    AppRef(sb, cp);
                    App(sb, cp.NameFullColored.Resolve());
                }
                else App(sb, "<nobody>");
            }
            else
            {
                App(sb, "<torn>");
                App(sb, GenDate.ToStringTicksToPeriod(inst.UntornInDurationTicks));
            }

            if (connected)
            {
                int lastPruned = (int)lastPrunedField.GetValue(inst);
                bool pruningWindow = lastPruned >= 0 && (ticksGame - lastPruned) <= 60;
                AppBool(sb, pruningWindow);
                if (pruningWindow)
                    App(sb, inst.ConnectionStrengthGainPerHourOfPruning.ToStringPercent());

                GauranlenTreeModeDef mode = inst.Mode;
                AppRef(sb, mode);
                if (mode != null) App(sb, mode.LabelCap);

                bool hasProd = inst.HasProductionMode;
                AppBool(sb, hasProd);
                GauranlenTreeModeDef desired = inst.desiredMode;
                AppRef(sb, desired);
                bool waiting = hasProd && mode != desired;
                AppBool(sb, waiting);
                if (waiting)
                {
                    Pawn cp2 = inst.ConnectedPawn;
                    if (cp2 == null) return null;
                    App(sb, cp2.NameFullColored.Resolve());
                }

                if (maxDryads > 0)
                {
                    for (int i = 0; i < dryads.Count; i++)
                    {
                        AppRef(sb, dryads[i]);
                        App(sb, dryads[i].NameShortColored.Resolve());
                    }
                }
                else
                {
                    float minStrength = (float)minStrengthGetter.Invoke(inst, null);
                    App(sb, minStrength.ToStringPercent());
                }

                AppBool(sb, mode == GauranlenTreeModeDefOf.Gaumaker && maxDryads < 3);
                App(sb, inst.AffectingBuildingsDescription("ConnectionStrengthAffectedBy"));
            }

            AppRef(sb, LanguageDatabase.activeLanguage);
            AppRef(sb, LanguageDatabase.defaultLanguage);
            AppBool(sb, Prefs.DevMode);
            return sb.ToString();
        }

        private static void App(StringBuilder sb, string s)
        {
            if (s == null) { sb.Append("#-1|"); return; }
            sb.Append('#'); sb.Append(s.Length); sb.Append(':'); sb.Append(s); sb.Append('|');
        }

        private static void AppInt(StringBuilder sb, int v)
        {
            sb.Append('#'); sb.Append(v); sb.Append('|');
        }

        private static void AppBool(StringBuilder sb, bool v)
        {
            sb.Append(v ? "#T|" : "#F|");
        }

        private static void AppRef(StringBuilder sb, object o)
        {
            sb.Append('#');
            sb.Append(o == null ? 0 : RuntimeHelpers.GetHashCode(o));
            sb.Append('|');
        }

        // ── 补丁体：实例靶必须用 __instance；命中即给结果并跳过原版，其余一律放行 ──────
        private static bool Prefix(CompTreeConnection __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingArmed = false;
            pendingShadow = null;
            pendingFingerprint = null;
            if (__instance == null) return true;
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (fastDisabled) { fallbacks++; return true; }

                string fingerprint = BuildFingerprint(__instance);
                if (fingerprint == null) { bypasses++; fallbacks++; return true; }

                Entry e;
                bool has = entries.TryGetValue(__instance, out e) && e != null && e.HasText
                    && e.Fingerprint != null
                    && string.Equals(e.Fingerprint, fingerprint, StringComparison.Ordinal);
                if (has)
                {
                    if (shadowRemaining > 0 || callsUntilVerify <= 0)
                    {
                        if (shadowRemaining > 0) shadowRemaining--; else callsUntilVerify = VerifyEvery;
                        pendingArmed = true;
                        pendingShadow = e.Text;
                        pendingFingerprint = fingerprint;
                        return true;                       // 影子模式：原版照跑，Postfix 比对
                    }
                    callsUntilVerify--;
                    __result = e.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingArmed = true;
                pendingFingerprint = fingerprint;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                fastDisabled = true;
                try { if (State != null) Gate.Block(State, "G9269.树连接检视串缓存/" + Gate.Desc(ex)); } catch { }
                return true;                           // Fail-safe：任何异常必回落原生
            }
        }

        private static void Postfix(CompTreeConnection __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                bool bad = false;
                if (pendingShadow != null)
                {
                    string expected = pendingShadow;
                    pendingShadow = null;
                    shadowChecks++;
                    if (!string.Equals(expected, __result, StringComparison.Ordinal))
                    {
                        shadowMismatches++;
                        fastDisabled = true;
                        bad = true;
                        try { if (State != null) Gate.Block(State, "G9269.影子校验不一致：缓存与重算不等"); } catch { }
                        try
                        {
                            Entry old;
                            if (__instance != null && entries.TryGetValue(__instance, out old) && old != null)
                            { old.HasText = false; old.Text = null; old.Fingerprint = null; }
                        }
                        catch (Exception ex) { Probe.ReportException(Slot, "G9269", ex); }
                    }
                }
                if (!pendingArmed || bad) return;
                pendingArmed = false;
                if (__instance == null || __result == null || pendingFingerprint == null) return;
                string fingerprint2 = null;
                try { fingerprint2 = BuildFingerprint(__instance); } catch (Exception ex) { Probe.ReportException(Slot, "G9269", ex); fingerprint2 = null; }
                if (fingerprint2 == null || !string.Equals(fingerprint2, pendingFingerprint, StringComparison.Ordinal))
                { discards++; return; }
                Entry e = entries.GetValue(__instance, CreateEntryCallback);
                if (e == null) return;
                e.Text = __result;
                e.Fingerprint = pendingFingerprint;
                e.HasText = true;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9269", e); }
            finally
            {
                pendingArmed = false;
                pendingShadow = null;
                pendingFingerprint = null;
            }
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
            int callCount = 0, newobjCount = 0, branchCount = 0, ldstrCount = 0;
            int baseCalls = 0, affectingCalls = 0, minGetter = 0, gainGetter = 0;
            int periodCalls = 0, percentCalls = 0, commaCalls = 0, capitalizeCalls = 0;
            int maxGetter = 0, selectCalls = 0;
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
                if (op == OpCodes.Call || op == OpCodes.Callvirt) callCount++;
                else if (op == OpCodes.Newobj) newobjCount++;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        pos += 1;
                        break;
                    case OperandType.ShortInlineBrTarget:
                        branchCount++; pos += 1;
                        break;
                    case OperandType.InlineVar:
                        pos += 2;
                        break;
                    case OperandType.ShortInlineR:
                    case OperandType.InlineI:
                        pos += 4;
                        break;
                    case OperandType.InlineBrTarget:
                        branchCount++; pos += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        pos += 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > il.Length) return "InlineSwitch 越界@IL_" + at.ToString("X4");
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4L * n > il.Length) return "InlineSwitch 计数异常@IL_" + at.ToString("X4");
                        branchCount++;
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
                            try { callee = module.ResolveMethod(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9269", e); callee = null; }
                            if (callee != null)
                            {
                                Type decl = callee.DeclaringType;
                                string declName = decl == null ? "" : decl.Name;
                                if (callee.Name == "CompInspectStringExtra" && declName == "ThingComp") baseCalls++;
                                else if (callee.Name == "AffectingBuildingsDescription" && declName == "CompTreeConnection") affectingCalls++;
                                else if (callee.Name == "get_MinConnectionStrengthForSingleDryad") minGetter++;
                                else if (callee.Name == "get_ConnectionStrengthGainPerHourOfPruning") gainGetter++;
                                else if (callee.Name == "ToStringTicksToPeriod") periodCalls++;
                                else if (callee.Name == "ToStringPercent") percentCalls++;
                                else if (callee.Name == "ToCommaList") commaCalls++;
                                else if (callee.Name == "CapitalizeFirst") capitalizeCalls++;
                                else if (callee.Name == "get_MaxDryads") maxGetter++;
                                else if (callee.Name == "Select") selectCalls++;
                            }
                        }
                        else if (op.OperandType == OperandType.InlineString)
                        {
                            ldstrCount++;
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
            anchorCalls = callCount;
            anchorNewobj = newobjCount;
            anchorBranches = branchCount;
            anchorBaseCalls = baseCalls;
            anchorAffectingCalls = affectingCalls;
            anchorMinGetter = minGetter;
            anchorGainGetter = gainGetter;
            anchorPeriodCalls = periodCalls;
            anchorPercentCalls = percentCalls;
            anchorCommaCalls = commaCalls;
            anchorCapitalizeCalls = capitalizeCalls;
            anchorMaxGetter = maxGetter;
            anchorSelectCalls = selectCalls;
            anchorLdstr = ldstrCount;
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
            return "G9269 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜放行原版=" + fallbacks
                + "｜旁路=" + bypasses + "｜故障=" + faults + "｜写入=" + stores + "｜丢弃=" + discards
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜影子余额=" + shadowRemaining + "｜快速路径=" + (fastDisabled ? "已停用" : "启用")
                + "｜锚点 codeSize=" + anchorCodeSize + " insns=" + anchorInsnCount + " calls=" + anchorCalls
                + " newobj=" + anchorNewobj + " branches=" + anchorBranches + " ldstr=" + anchorLdstr
                + " base=" + anchorBaseCalls + " affecting=" + anchorAffectingCalls
                + " minGetter=" + anchorMinGetter + " gainGetter=" + anchorGainGetter
                + " period=" + anchorPeriodCalls + " percent=" + anchorPercentCalls
                + " ToCommaList=" + anchorCommaCalls + " CapitalizeFirst=" + anchorCapitalizeCalls
                + " get_MaxDryads=" + anchorMaxGetter + " Select=" + anchorSelectCalls
                + "（实测 " + EvidenceCodeSize + "B/" + EvidenceInsnCount + " 指令/" + EvidenceCallCount + " 调用）" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            calls = hits = misses = fallbacks = bypasses = faults = stores = discards = shadowChecks = shadowMismatches = 0;
            shadowRemaining = ShadowCalls;
            callsUntilVerify = VerifyEvery;
            fastDisabled = false;
            pendingArmed = false;
            pendingShadow = null;
            pendingFingerprint = null;
            entries = new ConditionalWeakTable<CompTreeConnection, Entry>();
        }
    }
}
