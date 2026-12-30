// ============================================================================
// G9264 · 燃料检视串：数值与译文按版本戳缓存（命中即返回，未命中交还原版）
//


//            调用统计（逐条解码实算）：get_Props×10、get_HasFuel×2、get_FuelLabel×1、
//              get_TargetFuelLevel×1、GetFuelCountToFullyRefuel×1、基类 CompInspectStringExtra×1、
//              get_Storyteller×1、get_IsTurret×1、get_AnyAllowedDef×1、ToStringDecimalIfSmall×3、
//              ToStringTicksToPeriod×1、NullOrEmpty×1、Translate×2、op_Addition×4、Resolve×1、
//              String.Concat×4、AppendFormatted×2(+1 个泛型格式化)、AppendLiteral×4、ToStringAndClear×1
//            字段读取：fuel×2、fuelCapacity×1、fuelConsumptionRate×1、consumeFuelOnlyWhenUsed×1、
//              fuelIsMortarBarrel×1、targetFuelLevelConfigurable×1、outOfFuelMessage×3、fuelFilter×1、
//              difficulty×1、classicMortars×1、parent×2、def×2、building×2、Def.label×1


// 调用方   : ThingComp 虚重写，无静态调用方记录（检视串即时消费，ON_DEMAND）。
// 簇       : VC-RH-COMP_ACTIVITY_INSPECT_STRING

//
// ── 原版方法体（解码还原骨架）───────────────────────────────────────






//       text += "\n" + GenDate.ToStringTicksToPeriod((int)(fuel / Props.fuelConsumptionRate * 60000f), ...)


//       // 巡逻炮塔（parent.def.building.IsTurret）走原文案分支，否则走译文键分支并 Resolve；
//       // 后接 GetFuelCountToFullyRefuel() 数值、fuelFilter.AnyAllowedDef.label



//
// ── 被调方源码摘录 ①：基类 Verse.ThingComp_VacuumAware::CompInspectStringExtra ──



//   ⇒ 基类串只由 InVacuum 本实例布尔值、FunctionsInVacuum 虚布尔值与当前语言决定。
//
// ── 被调方源码摘录 ②：CompRefuelable::get_HasFuel ──────────────────────

//   FunctionsInVacuum ⇒ true；否则取 !InVacuum。
//   ⇒ HasFuel 取值本身进键即可覆盖阈值与真空两条判定边。
//
// ── 被调方源码摘录 ③：get_TargetFuelLevel / GetFuelCountToFullyRefuel ──
//   TargetFuelLevel 取 configuredTargetFuelLevel，<0 时按可配标志退回
//   initialConfigurableTargetFuelLevel 或 fuelCapacity；
//   GetFuelCount 按可配标志取 fuelCapacity 或 (TargetFuelLevel − fuel)，
//   再除以 FuelMultiplierCurrentDifficulty（难度因子读取）并 CeilToInt。
//   ⇒ 两者按返回值进键，比逐字段位模式更稳地覆盖难度派生量。
//
// ── 为什么可以改（严格等价性）────────────────────────────────────────────
//   命中条件 = 同一实例 + 全量输入快照逐项相等（燃料与容量等浮点按位模式、
//   HasFuel/TargetFuelLevel/GetFuelCount 按返回值位模式、真空两布尔、炮塔链布尔、
//   经典砂浆标志、两语言引用、DevMode、燃料标签与断油文案按字符串值、
//   允许物定义按引用）。缓存值不是自己拼的：未命中时让原版跑一遍，Postfix 把它的
//   真实返回值原样存下，所以译文标签、数字本地化格式、时间段显示逐字等价。
//   任一输入变化即未命中重建；快照采集失败一律放行原版。

//
// ── 静态成员与惰性初始化自检 ────────────────────────────────────────────────────────

//     取前已用 BindingFlags.Static 取字段集合并逐字段 f.IsStatic 再筛；其余反射取值
//     全部发生在实例对象上（燃料字段、属性字段、难度字段均为实例非静态，Validate
//     显式判 !IsStatic 且类型核对）；未对 Find 类做任何反射（Find.Storyteller 直读）。
//   Lazy 防线：本类无静态构造函数；静态字段初始化器只有 entries（new
//     ConditionalWeakTable）、CreateEntryCallback（方法组）、shadowRemaining /
//     callsUntilVerify（字面量常量），均不读 Find.* / DefDatabase / Current.Game；
//     [ThreadStatic] 字段全部无初始化器；世界态读取全部推迟到 Prefix 调用时。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   · 锚点不合格（代际/极性/类型/IL 结构）⇒ Validate 非 null ⇒ 整模块不挂载（fail-closed）。
//   · 补丁体任何异常 ⇒ 一律 return true 交还原版（fail-open）。
//   · 影子抽检：前 512 次命中与之后每 8192 次命中，让原版照跑并逐字比对，不一致立即停用快速路径。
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
    [LeanModule("G9264", "燃料检视串：数值与译文按版本戳缓存", 2, HostGen.V17)]
    public static class G9264
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号(721)，四处计数见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 718;
        public const string ContractId = "G9264.VC-RH-COMP_ACTIVITY_INSPECT_STRING.refuel-inspect-memo.v1";
        public const string ContractDescription =
            "改什么：可燃料组件的检视串每次调用都在重新查译文、格式化数字并拼接整串。\n"
            + "怎么走：原版每次都走译文查找、两次小数值格式化、时间段换算与多路字符串拼接。\n"
            + "为什么白跑：只要燃料、目标燃料、容量、消耗率、真空状态、炮塔与否、难度标志、语言都没变，拼出来的就是同一个字符串。\n"
            + "好处：本模块把「每次重拼」改成「全量版本戳不变直接返回上次的串」，任一项变化才让原版重算一次；时间段按燃料与消耗率的浮点位模式判失效，比显示桶更保守。\n"
            + "不改变什么：返回值永远是原版自己算出的那个串（本模块从不自己拼字符串）；\n"
            + "补丁体异常一律交还原版，原版该抛的异常照抛，快照采集拿不到就直接放行。\n"
            + "安全网：挂载前核对代际、成员极性、目标方法 IL 结构（权威操作码表逐条解码并自校准）；\n"
            + "前 512 次命中与之后每 8192 次命中做影子比对，不一致立即停用快速路径。";

        // ── 实读取得的数字：只作记录与 Report 展示，不作放行硬门（结构计数断言才是门）──
        private const int EvidenceCodeSize = 534;     // 记录用：534 B / 174 条指令
        private const int EvidenceInsnCount = 174;    // 记录用
        private const int EvidencePropsCalls = 10;    // 记录用：get_Props 调用次数
        private const int ShadowCalls = 512;          // 挂载后前 N 次命中逐次影子比对
        private const int VerifyEvery = 8192;         // 之后每 N 次命中再抽一次

        private static Type hostType;
        private static MethodInfo targetMethod;

        // 实例状态（全部走已解析的反射成员读取；这些成员在宿主声明里不是公开可直达形态）
        private static FieldInfo fuelField;
        private static MethodInfo propsGetter;
        private static MethodInfo hasFuelGetter;
        private static MethodInfo targetLevelGetter;
        private static MethodInfo getFuelCountMethod;
        private static MethodInfo functionsInVacuumGetter;
        private static MethodInfo inVacuumMethod;

        // 属性定义侧（Props 字段均为实例非静态）
        private static FieldInfo fuelCapacityField;
        private static FieldInfo fuelConsumptionRateField;
        private static FieldInfo consumeOnlyUsedField;
        private static FieldInfo mortarBarrelField;
        private static FieldInfo targetConfigurableField;
        private static FieldInfo minimumThresholdField;
        private static FieldInfo outOfFuelMessageField;
        private static FieldInfo fuelFilterField;
        private static MethodInfo fuelLabelGetter;
        private static MethodInfo anyAllowedDefGetter;

        // 炮塔链与难度链
        private static FieldInfo parentField;
        private static FieldInfo defField;
        private static FieldInfo buildingField;
        private static MethodInfo isTurretGetter;
        private static FieldInfo difficultyField;
        private static FieldInfo classicMortarsField;

        private static bool resolved;

        // 锚点实测读数（只读展示，不参与放行判定）
        private static int anchorCodeSize = -1;
        private static int anchorInsnCount = -1;
        private static int anchorPropsCalls = -1;
        private static int anchorHasFuelCalls = -1;
        private static int anchorFuelLabelCalls = -1;
        private static int anchorTargetLevelCalls = -1;
        private static int anchorGetFuelCountCalls = -1;
        private static int anchorBaseCalls = -1;
        private static int anchorStorytellerCalls = -1;
        private static int anchorIsTurretCalls = -1;
        private static int anchorAnyAllowedCalls = -1;
        private static int anchorTicksPeriodCalls = -1;
        private static int anchorDecimalCalls = -1;
        private static int anchorTranslateCalls = -1;
        private static int anchorResolveCalls = -1;
        private static int anchorConcatCalls = -1;
        private static int anchorAppendFormatted = -1;
        private static int anchorFuelLoads = -1;
        private static int anchorFuelCapacityLoads = -1;
        private static int anchorConsumptionRateLoads = -1;
        private static int anchorConsumeOnlyLoads = -1;
        private static int anchorMortarLoads = -1;
        private static int anchorOutMsgLoads = -1;
        private static int anchorClassicLoads = -1;
        private static int anchorParentLoads = -1;
        private static int anchorDefLoads = -1;
        private static int anchorBuildingLoads = -1;
        private static int anchorDefLabelLoads = -1;

        private static long calls, hits, misses, fallbacks, faults, stores, shadowChecks, shadowMismatches;
        private static int shadowRemaining = ShadowCalls;
        private static int callsUntilVerify = VerifyEvery;
        private static bool fastDisabled;

        // 全量输入快照 = 一份缓存条目；未命中时把同一次采集的快照原样存回
        private sealed class Snapshot
        {
            public string Text;
            public object PropsRef;
            public int FuelBits;
            public int FuelCapacityBits;
            public int FuelConsumptionRateBits;
            public int MinimumThresholdBits;
            public int TargetLevelBits;
            public int GetFuelCountBits;
            public bool HasFuel;
            public bool ConsumeOnlyWhenUsed;
            public bool FuelIsMortarBarrel;
            public bool TargetConfigurable;
            public bool ClassicMortars;
            public bool FunctionsInVacuum;
            public bool InVacuum;
            public bool IsTurret;
            public bool DevMode;
            public string OutOfFuelMessage;
            public string FuelLabel;
            public object AnyAllowedDefRef;
            public object ActiveLanguage;
            public object DefaultLanguage;
        }

        private static ConditionalWeakTable<CompRefuelable, Snapshot> entries = new ConditionalWeakTable<CompRefuelable, Snapshot>();
        private static readonly ConditionalWeakTable<CompRefuelable, Snapshot>.CreateValueCallback CreateEntryCallback = CreateEntry;

        // 跨 Prefix/Postfix 的配对状态：按线程隔离，避免并发写入互相干扰
        [ThreadStatic] private static Snapshot pendingKey;
        [ThreadStatic] private static bool pendingArmed;
        [ThreadStatic] private static string pendingShadow;

        private static Snapshot CreateEntry(CompRefuelable key) { return new Snapshot(); }

        private static FieldInfo FindInstanceField(Type start, string name)
        {
            for (Type c = start; c != null; c = c.BaseType)
            {
                FieldInfo f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        private static MethodInfo FindInstanceMethod(Type start, string name)
        {
            for (Type c = start; c != null; c = c.BaseType)
            {
                MethodInfo[] ms = c.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i].Name == name) return ms[i];
            }
            return null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            hostType = typeof(CompRefuelable);
            targetMethod = AccessTools.Method(hostType, "CompInspectStringExtra", Type.EmptyTypes);
            fuelField = FindInstanceField(hostType, "fuel");
            propsGetter = FindInstanceMethod(hostType, "get_Props");
            hasFuelGetter = FindInstanceMethod(hostType, "get_HasFuel");
            targetLevelGetter = FindInstanceMethod(hostType, "get_TargetFuelLevel");
            getFuelCountMethod = FindInstanceMethod(hostType, "GetFuelCountToFullyRefuel");
            functionsInVacuumGetter = FindInstanceMethod(hostType, "get_FunctionsInVacuum");

            Type propsType = typeof(CompProperties_Refuelable);
            fuelCapacityField = FindInstanceField(propsType, "fuelCapacity");
            fuelConsumptionRateField = FindInstanceField(propsType, "fuelConsumptionRate");
            consumeOnlyUsedField = FindInstanceField(propsType, "consumeFuelOnlyWhenUsed");
            mortarBarrelField = FindInstanceField(propsType, "fuelIsMortarBarrel");
            targetConfigurableField = FindInstanceField(propsType, "targetFuelLevelConfigurable");
            minimumThresholdField = FindInstanceField(propsType, "minimumFueledThreshold");
            outOfFuelMessageField = FindInstanceField(propsType, "outOfFuelMessage");
            fuelFilterField = FindInstanceField(propsType, "fuelFilter");
            fuelLabelGetter = FindInstanceMethod(propsType, "get_FuelLabel");
            anyAllowedDefGetter = FindInstanceMethod(typeof(ThingFilter), "get_AnyAllowedDef");

            parentField = FindInstanceField(typeof(ThingComp), "parent");
            defField = FindInstanceField(typeof(Thing), "def");
            buildingField = FindInstanceField(typeof(ThingDef), "building");
            isTurretGetter = FindInstanceMethod(typeof(BuildingProperties), "get_IsTurret");
            difficultyField = FindInstanceField(typeof(Storyteller), "difficulty");
            classicMortarsField = FindInstanceField(typeof(Difficulty), "classicMortars");

            // 真空判定是基类 ThingComp_VacuumAware 的 protected 实例属性 get_InVacuum（实读：
            // Verse.ThingCompUtility 只有 TryGetComp/HasComp，无任何真空方法），沿基类链在宿主上解析
            inVacuumMethod = FindInstanceMethod(hostType, "get_InVacuum");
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
            MethodInfo pre = typeof(G9264).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9264).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9264 仅支持 RimWorld 1.7";
            if (hostType == null) return "G9264 找不到 CompRefuelable";
            if (targetMethod == null) return "G9264 目标方法 CompRefuelable::CompInspectStringExtra 缺失";
            if (targetMethod.IsStatic) return "G9264 目标方法应为实例方法（虚重写，this 不占 __0）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9264 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(string)) return "G9264 目标返回类型=" + mi.ReturnType.FullName + "，要求 System.String";
            if (mi.GetParameters().Length != 0) return "G9264 目标参数个数=" + mi.GetParameters().Length + "，要求 0";
            if (mi.DeclaringType != hostType) return "G9264 目标声明类型不是 CompRefuelable 本身";

            // 反射成员：非空 + 极性 + 类型（实例字段绝不可按静态成员处理）
            if (fuelField == null) return "G9264 读不到 CompRefuelable.fuel";
            if (fuelField.IsStatic) return "G9264 fuel 不应是静态字段";
            if (fuelField.FieldType != typeof(float)) return "G9264 fuel 类型=" + fuelField.FieldType + "，要求 System.Single";

            if (propsGetter == null) return "G9264 找不到 get_Props";
            if (propsGetter.ReturnType != typeof(CompProperties_Refuelable))
                return "G9264 get_Props 返回=" + propsGetter.ReturnType.FullName + "，要求 CompProperties_Refuelable";
            if (hasFuelGetter == null || hasFuelGetter.ReturnType != typeof(bool)) return "G9264 get_HasFuel 缺失或返回类型不符";
            if (targetLevelGetter == null || targetLevelGetter.ReturnType != typeof(float)) return "G9264 get_TargetFuelLevel 缺失或返回类型不符";
            if (getFuelCountMethod == null || getFuelCountMethod.ReturnType != typeof(int) || getFuelCountMethod.GetParameters().Length != 0)
                return "G9264 GetFuelCountToFullyRefuel 缺失或签名不符";
            if (functionsInVacuumGetter == null || functionsInVacuumGetter.ReturnType != typeof(bool)) return "G9264 get_FunctionsInVacuum 缺失或返回类型不符";

            if (fuelCapacityField == null || fuelCapacityField.IsStatic || fuelCapacityField.FieldType != typeof(float)) return "G9264 属性字段 fuelCapacity 缺失或类型不符";
            if (fuelConsumptionRateField == null || fuelConsumptionRateField.IsStatic || fuelConsumptionRateField.FieldType != typeof(float)) return "G9264 属性字段 fuelConsumptionRate 缺失或类型不符";
            if (consumeOnlyUsedField == null || consumeOnlyUsedField.IsStatic || consumeOnlyUsedField.FieldType != typeof(bool)) return "G9264 属性字段 consumeFuelOnlyWhenUsed 缺失或类型不符";
            if (mortarBarrelField == null || mortarBarrelField.IsStatic || mortarBarrelField.FieldType != typeof(bool)) return "G9264 属性字段 fuelIsMortarBarrel 缺失或类型不符";
            if (targetConfigurableField == null || targetConfigurableField.IsStatic || targetConfigurableField.FieldType != typeof(bool)) return "G9264 属性字段 targetFuelLevelConfigurable 缺失或类型不符";
            if (minimumThresholdField == null || minimumThresholdField.IsStatic || minimumThresholdField.FieldType != typeof(float)) return "G9264 属性字段 minimumFueledThreshold 缺失或类型不符";
            if (outOfFuelMessageField == null || outOfFuelMessageField.IsStatic || outOfFuelMessageField.FieldType != typeof(string)) return "G9264 属性字段 outOfFuelMessage 缺失或类型不符";
            if (fuelFilterField == null || fuelFilterField.IsStatic || fuelFilterField.FieldType != typeof(ThingFilter)) return "G9264 属性字段 fuelFilter 缺失或类型不符";
            if (fuelLabelGetter == null || fuelLabelGetter.ReturnType != typeof(string)) return "G9264 get_FuelLabel 缺失或返回类型不符";
            if (anyAllowedDefGetter == null) return "G9264 找不到 ThingFilter.get_AnyAllowedDef";

            if (parentField == null || parentField.IsStatic) return "G9264 ThingComp.parent 字段缺失";
            if (defField == null || defField.IsStatic) return "G9264 Thing.def 字段缺失";
            if (buildingField == null || buildingField.IsStatic || buildingField.FieldType != typeof(BuildingProperties)) return "G9264 ThingDef.building 字段缺失或类型不符";
            if (isTurretGetter == null || isTurretGetter.ReturnType != typeof(bool)) return "G9264 BuildingProperties.get_IsTurret 缺失或返回类型不符";
            if (difficultyField == null || difficultyField.IsStatic || difficultyField.FieldType != typeof(Difficulty)) return "G9264 Storyteller.difficulty 字段缺失或类型不符";
            if (classicMortarsField == null || classicMortarsField.IsStatic || classicMortarsField.FieldType != typeof(bool)) return "G9264 Difficulty.classicMortars 字段缺失或类型不符";

            if (inVacuumMethod == null) return "G9264 找不到真空判定 get_InVacuum（ThingComp_VacuumAware 实例属性）";
            if (inVacuumMethod.IsStatic) return "G9264 get_InVacuum 应为实例属性";
            if (inVacuumMethod.ReturnType != typeof(bool)) return "G9264 get_InVacuum 返回=" + inVacuumMethod.ReturnType.FullName + "，要求 System.Boolean";
            if (inVacuumMethod.GetParameters().Length != 0) return "G9264 get_InVacuum 参数个数=" + inVacuumMethod.GetParameters().Length + "，要求 0";
            if (inVacuumMethod.DeclaringType == null || !inVacuumMethod.DeclaringType.IsAssignableFrom(hostType)) return "G9264 get_InVacuum 声明类型不接受 CompRefuelable";

            
            string ilError = ScanIl(targetMethod);
            if (ilError != null) return "G9264 " + ilError;
            if (anchorPropsCalls != 10) return "G9264 目标体内 get_Props 调用=" + anchorPropsCalls + "，要求 10";
            if (anchorHasFuelCalls != 2) return "G9264 目标体内 get_HasFuel 调用=" + anchorHasFuelCalls + "，要求 2";
            if (anchorFuelLabelCalls != 1) return "G9264 目标体内 get_FuelLabel 调用=" + anchorFuelLabelCalls + "，要求 1";
            if (anchorTargetLevelCalls != 1) return "G9264 目标体内 get_TargetFuelLevel 调用=" + anchorTargetLevelCalls + "，要求 1";
            if (anchorGetFuelCountCalls != 1) return "G9264 目标体内 GetFuelCountToFullyRefuel 调用=" + anchorGetFuelCountCalls + "，要求 1";
            if (anchorBaseCalls != 1) return "G9264 目标体内基类 CompInspectStringExtra 调用=" + anchorBaseCalls + "，要求 1";
            if (anchorStorytellerCalls != 1) return "G9264 目标体内 get_Storyteller 调用=" + anchorStorytellerCalls + "，要求 1";
            if (anchorIsTurretCalls != 1) return "G9264 目标体内 get_IsTurret 调用=" + anchorIsTurretCalls + "，要求 1";
            if (anchorAnyAllowedCalls != 1) return "G9264 目标体内 get_AnyAllowedDef 调用=" + anchorAnyAllowedCalls + "，要求 1";
            if (anchorTicksPeriodCalls != 1) return "G9264 目标体内 ToStringTicksToPeriod 调用=" + anchorTicksPeriodCalls + "，要求 1";
            if (anchorDecimalCalls != 3) return "G9264 目标体内 ToStringDecimalIfSmall 调用=" + anchorDecimalCalls + "，要求 3";
            if (anchorTranslateCalls != 2) return "G9264 目标体内 Translate 调用=" + anchorTranslateCalls + "，要求 2";
            if (anchorResolveCalls != 1) return "G9264 目标体内 TaggedString.Resolve 调用=" + anchorResolveCalls + "，要求 1";
            if (anchorConcatCalls != 4) return "G9264 目标体内 String.Concat 调用=" + anchorConcatCalls + "，要求 4";
            if (anchorAppendFormatted < 2) return "G9264 目标体内 AppendFormatted 调用=" + anchorAppendFormatted + "，要求>=2";
            if (anchorFuelLoads != 2) return "G9264 目标体内 fuel 读取=" + anchorFuelLoads + "，要求 2";
            if (anchorFuelCapacityLoads != 1) return "G9264 目标体内 fuelCapacity 读取=" + anchorFuelCapacityLoads + "，要求 1";
            if (anchorConsumptionRateLoads != 1) return "G9264 目标体内 fuelConsumptionRate 读取=" + anchorConsumptionRateLoads + "，要求 1";
            if (anchorConsumeOnlyLoads != 1) return "G9264 目标体内 consumeFuelOnlyWhenUsed 读取=" + anchorConsumeOnlyLoads + "，要求 1";
            if (anchorMortarLoads != 1) return "G9264 目标体内 fuelIsMortarBarrel 读取=" + anchorMortarLoads + "，要求 1";
            if (anchorOutMsgLoads != 3) return "G9264 目标体内 outOfFuelMessage 读取=" + anchorOutMsgLoads + "，要求 3";
            if (anchorClassicLoads != 1) return "G9264 目标体内 classicMortars 读取=" + anchorClassicLoads + "，要求 1";
            if (anchorParentLoads != 2 || anchorDefLoads != 2 || anchorBuildingLoads != 2)
                return "G9264 目标体内炮塔链读取 parent/def/building=" + anchorParentLoads + "/" + anchorDefLoads + "/" + anchorBuildingLoads + "，要求 2/2/2";
            if (anchorDefLabelLoads != 1) return "G9264 目标体内 Def.label 读取=" + anchorDefLabelLoads + "，要求 1";

            MethodInfo mPre = typeof(G9264).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9264 Prefix 方法缺失";
            MethodInfo mPost = typeof(G9264).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9264 Postfix 方法缺失";
            return null;
        }

        private static int FloatBits(float v)
        {
            return BitConverter.ToInt32(BitConverter.GetBytes(v), 0);
        }

        private static bool SameSnapshot(Snapshot a, Snapshot b)
        {
            if (a == null || b == null) return false;
            if (a.FuelBits != b.FuelBits) return false;
            if (a.FuelCapacityBits != b.FuelCapacityBits) return false;
            if (a.FuelConsumptionRateBits != b.FuelConsumptionRateBits) return false;
            if (a.MinimumThresholdBits != b.MinimumThresholdBits) return false;
            if (a.TargetLevelBits != b.TargetLevelBits) return false;
            if (a.GetFuelCountBits != b.GetFuelCountBits) return false;
            if (a.HasFuel != b.HasFuel) return false;
            if (a.ConsumeOnlyWhenUsed != b.ConsumeOnlyWhenUsed) return false;
            if (a.FuelIsMortarBarrel != b.FuelIsMortarBarrel) return false;
            if (a.TargetConfigurable != b.TargetConfigurable) return false;
            if (a.ClassicMortars != b.ClassicMortars) return false;
            if (a.FunctionsInVacuum != b.FunctionsInVacuum) return false;
            if (a.InVacuum != b.InVacuum) return false;
            if (a.IsTurret != b.IsTurret) return false;
            if (a.DevMode != b.DevMode) return false;
            if (!string.Equals(a.OutOfFuelMessage, b.OutOfFuelMessage, StringComparison.Ordinal)) return false;
            if (!string.Equals(a.FuelLabel, b.FuelLabel, StringComparison.Ordinal)) return false;
            if (!ReferenceEquals(a.PropsRef, b.PropsRef)) return false;
            if (!ReferenceEquals(a.AnyAllowedDefRef, b.AnyAllowedDefRef)) return false;
            if (!ReferenceEquals(a.ActiveLanguage, b.ActiveLanguage)) return false;
            if (!ReferenceEquals(a.DefaultLanguage, b.DefaultLanguage)) return false;
            return true;
        }

        // 在 Prefix 内采集全量输入快照；任何一步拿不到就返回 false 走原版（与原版的短路/空链语义对齐）
        private static bool CaptureKey(CompRefuelable inst, out Snapshot snap)
        {
            snap = null;
            try
            {
                object propsObj = propsGetter.Invoke(inst, null);
                if (propsObj == null) return false;

                Snapshot k = new Snapshot();
                k.PropsRef = propsObj;
                k.FuelBits = FloatBits((float)fuelField.GetValue(inst));
                k.FuelCapacityBits = FloatBits((float)fuelCapacityField.GetValue(propsObj));
                k.FuelConsumptionRateBits = FloatBits((float)fuelConsumptionRateField.GetValue(propsObj));
                k.MinimumThresholdBits = FloatBits((float)minimumThresholdField.GetValue(propsObj));
                k.TargetLevelBits = FloatBits((float)targetLevelGetter.Invoke(inst, null));
                k.GetFuelCountBits = (int)getFuelCountMethod.Invoke(inst, null);
                k.HasFuel = (bool)hasFuelGetter.Invoke(inst, null);
                k.ConsumeOnlyWhenUsed = (bool)consumeOnlyUsedField.GetValue(propsObj);
                k.FuelIsMortarBarrel = (bool)mortarBarrelField.GetValue(propsObj);
                k.TargetConfigurable = (bool)targetConfigurableField.GetValue(propsObj);
                k.OutOfFuelMessage = (string)outOfFuelMessageField.GetValue(propsObj);
                k.FuelLabel = (string)fuelLabelGetter.Invoke(propsObj, null);
                k.FunctionsInVacuum = (bool)functionsInVacuumGetter.Invoke(inst, null);
                k.InVacuum = (bool)inVacuumMethod.Invoke(inst, null);

                object filterObj = fuelFilterField.GetValue(propsObj);
                k.AnyAllowedDefRef = filterObj == null ? null : anyAllowedDefGetter.Invoke(filterObj, null);

                // 炮塔链：parent/def 为空时原版在该分支会直接抛错，此处判采集失败放行原版；
                // building 为空时原版按非炮塔分支走，IsTurret 记 false 与原版对齐
                object parentObj = parentField.GetValue(inst);
                if (parentObj == null) return false;
                object defObj = defField.GetValue(parentObj);
                if (defObj == null) return false;
                object buildingObj = buildingField.GetValue(defObj);
                k.IsTurret = buildingObj != null && (bool)isTurretGetter.Invoke(buildingObj, null);

                // 经典砂浆标志：与原版同样的短路——非砂浆桶时根本不碰故事讲述者
                if (k.FuelIsMortarBarrel)
                {
                    object storyteller = Find.Storyteller;
                    if (storyteller == null) return false;
                    object difficultyObj = difficultyField.GetValue(storyteller);
                    if (difficultyObj == null) return false;
                    k.ClassicMortars = (bool)classicMortarsField.GetValue(difficultyObj);
                }
                else
                {
                    k.ClassicMortars = false;
                }

                k.ActiveLanguage = LanguageDatabase.activeLanguage;
                k.DefaultLanguage = LanguageDatabase.defaultLanguage;
                k.DevMode = Prefs.DevMode;
                snap = k;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9264", e);
                return false;
            }
        }

        // ── 补丁体：实例方法必须用 __instance；命中即给结果并跳过原版，其余一律放行 ──────
        private static bool Prefix(CompRefuelable __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingArmed = false;
            pendingShadow = null;
            pendingKey = null;
            if (__instance == null) return true;
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            Resolve();
            calls++;
            try
            {
                if (fastDisabled) { fallbacks++; return true; }

                Snapshot key;
                if (!CaptureKey(__instance, out key))
                {
                    fallbacks++;
                    return true;                       // 快照采不到：原版自己跑，与原版短路/抛错语义一致
                }

                Snapshot e;
                if (entries.TryGetValue(__instance, out e) && e != null && e.Text != null && SameSnapshot(e, key))
                {
                    if (shadowRemaining > 0 || callsUntilVerify <= 0)
                    {
                        if (shadowRemaining > 0) shadowRemaining--; else callsUntilVerify = VerifyEvery;
                        pendingArmed = true;
                        pendingShadow = e.Text;
                        pendingKey = key;
                        return true;                       // 影子模式：原版照跑，Postfix 比对
                    }
                    callsUntilVerify--;
                    __result = e.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingArmed = true;
                pendingKey = key;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                fastDisabled = true;
                try { if (State != null) Gate.Block(State, "G9264.检查串缓存/" + Gate.Desc(ex)); } catch { }
                return true;                           // Fail-safe：任何异常必回落原生
            }
        }

        private static void Postfix(CompRefuelable __instance, string __result, bool __runOriginal)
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
                    try { if (State != null) Gate.Block(State, "G9264.影子校验不一致：缓存与重算不等"); } catch { }
                }
            }
            if (!pendingArmed) return;
            pendingArmed = false;
            Snapshot src = pendingKey;
            pendingKey = null;
            if (__instance == null || __result == null || src == null) return;
            try
            {
                Snapshot e = entries.GetValue(__instance, CreateEntryCallback);
                if (e == null) return;
                e.Text = __result;
                e.PropsRef = src.PropsRef;
                e.FuelBits = src.FuelBits;
                e.FuelCapacityBits = src.FuelCapacityBits;
                e.FuelConsumptionRateBits = src.FuelConsumptionRateBits;
                e.MinimumThresholdBits = src.MinimumThresholdBits;
                e.TargetLevelBits = src.TargetLevelBits;
                e.GetFuelCountBits = src.GetFuelCountBits;
                e.HasFuel = src.HasFuel;
                e.ConsumeOnlyWhenUsed = src.ConsumeOnlyWhenUsed;
                e.FuelIsMortarBarrel = src.FuelIsMortarBarrel;
                e.TargetConfigurable = src.TargetConfigurable;
                e.ClassicMortars = src.ClassicMortars;
                e.FunctionsInVacuum = src.FunctionsInVacuum;
                e.InVacuum = src.InVacuum;
                e.IsTurret = src.IsTurret;
                e.DevMode = src.DevMode;
                e.OutOfFuelMessage = src.OutOfFuelMessage;
                e.FuelLabel = src.FuelLabel;
                e.AnyAllowedDefRef = src.AnyAllowedDefRef;
                e.ActiveLanguage = src.ActiveLanguage;
                e.DefaultLanguage = src.DefaultLanguage;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9264", e); }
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
            int propsCalls = 0, hasFuelCalls = 0, fuelLabelCalls = 0, targetLevelCalls = 0, getFuelCountCalls = 0;
            int baseCalls = 0, storytellerCalls = 0, isTurretCalls = 0, anyAllowedCalls = 0;
            int ticksPeriodCalls = 0, decimalCalls = 0, translateCalls = 0, resolveCalls = 0, concatCalls = 0, appendFormatted = 0;
            int fuelLoads = 0, fuelCapacityLoads = 0, consumptionRateLoads = 0, consumeOnlyLoads = 0, mortarLoads = 0;
            int outMsgLoads = 0, classicLoads = 0, parentLoads = 0, defLoads = 0, buildingLoads = 0, defLabelLoads = 0;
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
                            try { callee = module.ResolveMethod(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9264", e); callee = null; }
                            if (callee != null)
                            {
                                Type decl = callee.DeclaringType;
                                string declName = decl == null ? "" : decl.Name;
                                if (callee.Name == "get_Props") propsCalls++;
                                else if (callee.Name == "get_HasFuel") hasFuelCalls++;
                                else if (callee.Name == "get_FuelLabel") fuelLabelCalls++;
                                else if (callee.Name == "get_TargetFuelLevel") targetLevelCalls++;
                                else if (callee.Name == "GetFuelCountToFullyRefuel") getFuelCountCalls++;
                                else if (callee.Name == "CompInspectStringExtra" && declName == "ThingComp_VacuumAware") baseCalls++;
                                else if (callee.Name == "get_Storyteller") storytellerCalls++;
                                else if (callee.Name == "get_IsTurret") isTurretCalls++;
                                else if (callee.Name == "get_AnyAllowedDef") anyAllowedCalls++;
                                else if (callee.Name == "ToStringTicksToPeriod") ticksPeriodCalls++;
                                else if (callee.Name == "ToStringDecimalIfSmall") decimalCalls++;
                                else if (callee.Name == "Translate" && (declName == "Translator" || declName == "TranslatorFormattedStringExtensions")) translateCalls++;
                                else if (callee.Name == "Resolve" && declName == "TaggedString") resolveCalls++;
                                else if (callee.Name == "Concat" && declName == "String") concatCalls++;
                                else if (callee.Name == "AppendFormatted") appendFormatted++;
                            }
                        }
                        else if (op.OperandType == OperandType.InlineField)
                        {
                            FieldInfo f = null;
                            try { f = module.ResolveField(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9264", e); f = null; }
                            if (f != null)
                            {
                                if (f.Name == "fuel" && f.DeclaringType == typeof(CompRefuelable)) fuelLoads++;
                                else if (f.Name == "fuelCapacity") fuelCapacityLoads++;
                                else if (f.Name == "fuelConsumptionRate") consumptionRateLoads++;
                                else if (f.Name == "consumeFuelOnlyWhenUsed") consumeOnlyLoads++;
                                else if (f.Name == "fuelIsMortarBarrel") mortarLoads++;
                                else if (f.Name == "outOfFuelMessage") outMsgLoads++;
                                else if (f.Name == "classicMortars") classicLoads++;
                                else if (f.Name == "parent") parentLoads++;
                                else if (f.Name == "def") defLoads++;
                                else if (f.Name == "building") buildingLoads++;
                                else if (f.Name == "label" && f.DeclaringType != null && f.DeclaringType.Name == "Def") defLabelLoads++;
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
            anchorPropsCalls = propsCalls;
            anchorHasFuelCalls = hasFuelCalls;
            anchorFuelLabelCalls = fuelLabelCalls;
            anchorTargetLevelCalls = targetLevelCalls;
            anchorGetFuelCountCalls = getFuelCountCalls;
            anchorBaseCalls = baseCalls;
            anchorStorytellerCalls = storytellerCalls;
            anchorIsTurretCalls = isTurretCalls;
            anchorAnyAllowedCalls = anyAllowedCalls;
            anchorTicksPeriodCalls = ticksPeriodCalls;
            anchorDecimalCalls = decimalCalls;
            anchorTranslateCalls = translateCalls;
            anchorResolveCalls = resolveCalls;
            anchorConcatCalls = concatCalls;
            anchorAppendFormatted = appendFormatted;
            anchorFuelLoads = fuelLoads;
            anchorFuelCapacityLoads = fuelCapacityLoads;
            anchorConsumptionRateLoads = consumptionRateLoads;
            anchorConsumeOnlyLoads = consumeOnlyLoads;
            anchorMortarLoads = mortarLoads;
            anchorOutMsgLoads = outMsgLoads;
            anchorClassicLoads = classicLoads;
            anchorParentLoads = parentLoads;
            anchorDefLoads = defLoads;
            anchorBuildingLoads = buildingLoads;
            anchorDefLabelLoads = defLabelLoads;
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
            return "G9264 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜放行原版=" + fallbacks
                + "｜故障=" + faults + "｜写入=" + stores
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜影子余额=" + shadowRemaining + "｜快速路径=" + (fastDisabled ? "已停用" : "启用")
                + "｜锚点 codeSize=" + anchorCodeSize + " insns=" + anchorInsnCount
                + " get_Props=" + anchorPropsCalls + " get_HasFuel=" + anchorHasFuelCalls
                + " ldfld:fuel=" + anchorFuelLoads + " fuelCapacity=" + anchorFuelCapacityLoads
                + " outOfFuelMessage=" + anchorOutMsgLoads + " classicMortars=" + anchorClassicLoads
                + " AppendFormatted=" + anchorAppendFormatted
                + "（证词 " + EvidenceCodeSize + "B/" + EvidenceInsnCount + " 指令/get_Props " + EvidencePropsCalls + "）" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            calls = hits = misses = fallbacks = faults = stores = shadowChecks = shadowMismatches = 0;
            shadowRemaining = ShadowCalls;
            callsUntilVerify = VerifyEvery;
            fastDisabled = false;
            pendingArmed = false;
            pendingShadow = null;
            pendingKey = null;
            entries = new ConditionalWeakTable<CompRefuelable, Snapshot>();
        }
    }
}
