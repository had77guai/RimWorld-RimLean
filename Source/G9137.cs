// ============================================================================
// G9137 · 捕鱼区检视文本的状态戳记忆

//   类别 VC-RH-BUILDING_ZONE_INSPECT_STRING · 调用频率 HOT_FRAME

//





//     [3] DefaultInterpolatedStringHandler  [4] TaggedString  [5] DefaultInterpolatedStringHandler

//   结构（逐指令实读）：




//              ⇒ 追加「\n + FishPopulationDecline 标签 + ": " + [2].LabelCap」









//

//   · 每次调用 14 次 Translator.Translate、8 次 TaggedString.CapitalizeFirst、
//     30 次 TaggedString op_Addition、6 次 op_Implicit（= RawText + ColoredText.StripTags）、
//     2 套插值处理器（.ctor×2 / AppendLiteral×6 / ToStringAndClear×2）+ 2 次 String.Concat，
//     外加 FishPopulationLabel 内部最多 4 次 Translate，全部逐帧重做。
//   · FishbleCells 每次调用都 Clear + 全区域逐格 IsFishable + Add（O(格数)），
//     ShouldFishNow 为真且未冻结时必付。
//   · 这些输入在一个检视帧内几乎不变：检视面板每帧重取同一条串。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 计算「完整输入戳」，与上一条缓存逐项比对：
//     命中 ⇒ 直接把缓存终串写进 __result 并返回 false（零翻译、零拼接、零分配）；
//     未命中 ⇒ 返回 true 交还原版，Postfix 把原版刚算出的终串连同输入戳存进缓存。
//   · 缓存 1:1 随实例：ConditionalWeakTable<Zone_Fishing, CachedState>，GC 回收即释放。
//   · 输入戳 = (base 串, 鱼群量位型, 衰减因子位型, 天气对象引用, 7 个分支布尔,
//               Map 引用, 当前语言对象引用, CurrentCulture 引用, DevMode)。
//   · 分支布尔取自 Zone_Fishing 自己的 getter（UnderTargetResourceCount / OverTargetPopulation
//     为 private，经已解析 MethodInfo 建好的委托调用，不按名字假定、不用反射 Invoke 逐帧装箱）。
//   · 浮点比较用位型（BitConverter.SingleToInt32Bits），避免 -0.0/NaN 被 == 判成相等而给出错的格式化串。
//
// ── 严格等价性（六维）────────────────────────────────────────────────────────
//   · 返回值：命中返回的是原版对同一输入算出的那一串（逐字同一内容），不做任何再加工；
//     本模块不自己拼串、不改大小写、不改标签处理。
//   · 像素渲染：终串不变 ⇒ 检视文本不变。
//   · RNG：方法体无 Rand 调用（当前 IL 实读 0 处），本模块也不调用。
//   · 线程时序：只在主线程读写（Gate.CanUse 已含主线程判定），无锁、无跨线程状态。

//   · 存档序列化：不写宿主字段、不新增存档字段。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标方法唯一且声明类型 RimWorld.Zone_Fishing / 实例极性 /

//   base 调用链与两个 private getter 委托均已建立 / Map 两个字段非静态且类型正确 /

//   23 项成员引用计数（含 Translate=14、CapitalizeFirst=8、op_Addition=30、op_Implicit=6）。
//   任一条不成立 => 整模块不挂载（fail-closed）；前缀内任何异常 => return true 回落原生。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9137", "捕鱼区检视文本的状态戳记忆", 2, HostGen.V17)]
    public static class G9137
    {
        public static ModuleState State;
        // ★ RimLean 性能探针：Slot=模块清单行号（589）；计数点在 Prefix（进入=守卫前入口 / 回落=守卫放行原版 / 命中=跳过原方法 / 未命中=尝试未生效走原版；异常 catch 路径不计）。
        private const int Slot = 586;
        public const string ContractId = "G9137.ZoneFishing.inspect-string-stamp.v1";
        public const string ContractDescription =
            "承载 RimWorld.Zone_Fishing::GetInspectString@0x06007D7F（当前 codeSize=826 / 222 条指令 / 实例 override）。\n"
            + "改什么：捕鱼区被选中时检视面板每帧重算同一条文本——14 次翻译、8 次首字母大写、30 次 TaggedString 拼接、"
            + "6 次隐式转 string（含剥标签）、两套插值处理器与两次 String.Concat，外加逐格重扫的 FishbleCells。\n"
            + "怎么走：前缀先算出完整输入戳（base 串、鱼群量、衰减因子与天气对象、7 个分支布尔、Map/语言/区域文化/DevMode 引用），"
            + "与上一条缓存逐项比对；命中即交回原版对同一输入算出的终串并跳过原方法，未命中交还原版执行、由后缀把终串连同输入戳写入缓存。\n"
            + "严格等价：本模块从不自己拼串，命中的串就是原版对同一输入算出的那一串；浮点按位型比较避免 -0.0/NaN 误判；"
            + "缓存 1:1 随实例（ConditionalWeakTable），不写宿主、不碰 Rand、主线程内无锁。\n"
            + "安全阀：目标方法形态、override 关系、base 调用链与两个 private getter 委托、Map 字段、方法体长度/maxstack/局部变量类型/异常块、"
            + "首尾字节形态与 23 项成员引用计数任一条不符即不挂载；前缀内任何异常一律放行原版。";

        
        private const int AnchorIlBytes = 826;
        private const int AnchorMaxStack = 4;
        private const int AnchorLocals = 6;
        private const int AnchorEhClauses = 0;

        private const int AnchorBaseInspectCalls = 1;
        private const int AnchorMapCalls = 3;
        private const int AnchorCellsCalls = 1;
        private const int AnchorCellItemCalls = 1;
        private const int AnchorFishPopulationAtCalls = 1;
        private const int AnchorOffsetFactorCalls = 1;
        private const int AnchorLabelCapCalls = 1;
        private const int AnchorShouldFishNowCalls = 1;
        private const int AnchorUnderTargetCalls = 1;
        private const int AnchorPausedCalls = 1;
        private const int AnchorOverTargetCalls = 1;
        private const int AnchorAllowedCalls = 1;
        private const int AnchorFrozenCalls = 1;
        private const int AnchorFishableCellsCalls = 1;
        private const int AnchorTranslateCalls = 14;
        private const int AnchorCapitalizeFirstCalls = 8;
        private const int AnchorTaggedAdditionCalls = 30;
        private const int AnchorTaggedImplicitCalls = 6;
        private const int AnchorFishPopulationLabelCalls = 1;
        private const int AnchorAppendLiteralCalls = 6;
        private const int AnchorToStringAndClearCalls = 2;
        private const int AnchorConcatCalls = 2;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static Func<Zone_Fishing, string> baseInvoker;
        private static MethodInfo underTargetGetter;
        private static MethodInfo overTargetGetter;
        private static Func<Zone_Fishing, bool> underTargetValue;
        private static Func<Zone_Fishing, bool> overTargetValue;
        private static FieldInfo waterBodyTrackerField;
        private static FieldInfo gameConditionManagerField;
        private static bool resolved;
        private static string resolveFault;

        private static long calls;
        private static long hits;
        private static long misses;
        private static long fallbacks;

        // 1:1 随实例、GC 回收即释放；不持有宿主实例的强引用。
        private static readonly ConditionalWeakTable<Zone_Fishing, CachedState> Cache =
            new ConditionalWeakTable<Zone_Fishing, CachedState>();
        private static readonly ConditionalWeakTable<Zone_Fishing, CachedState>.CreateValueCallback CreateState =
            CreateCacheEntry;

        private static CachedState CreateCacheEntry(Zone_Fishing key) { return new CachedState(); }

        private sealed class CachedState
        {
            public bool Ready;
            public string Text;
            public string BaseText;
            public int FishPopBits;
            public int DeclineBits;
            public GameCondition Condition;
            public bool Allowed;
            public bool OverTarget;
            public bool Paused;
            public bool UnderTarget;
            public bool Frozen;
            public bool AnyFishable;
            public object Language;
            public object Culture;
            public bool DevMode;
            public Map Map;
        }

        private struct KeyState
        {
            public bool Captured;
            public string BaseText;
            public int FishPopBits;
            public int DeclineBits;
            public GameCondition Condition;
            public bool Allowed;
            public bool OverTarget;
            public bool Paused;
            public bool UnderTarget;
            public bool Frozen;
            public bool AnyFishable;
            public object Language;
            public object Culture;
            public bool DevMode;
            public Map Map;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Zone_Fishing), "GetInspectString", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(Zone), "GetInspectString", Type.EmptyTypes);
                underTargetGetter = AccessTools.Method(typeof(Zone_Fishing), "get_UnderTargetResourceCount", Type.EmptyTypes);
                overTargetGetter = AccessTools.Method(typeof(Zone_Fishing), "get_OverTargetPopulation", Type.EmptyTypes);
                waterBodyTrackerField = AccessTools.Field(typeof(Map), "waterBodyTracker");
                gameConditionManagerField = AccessTools.Field(typeof(Map), "gameConditionManager");
                baseInvoker = BuildBaseInvoker(baseMethod);
                underTargetValue = BuildGetterInvoker(underTargetGetter);
                overTargetValue = BuildGetterInvoker(overTargetGetter);
            }
            catch (Exception e)
            {
                resolveFault = "解析异常 " + e.GetType().Name;
                targetMethod = null;
                baseMethod = null;
                baseInvoker = null;
                underTargetGetter = null;
                overTargetGetter = null;
                underTargetValue = null;
                overTargetValue = null;
                waterBodyTrackerField = null;
                gameConditionManagerField = null;
            }
        }

        /// <summary>非虚 call 到 Verse.Zone::GetInspectString()：语义等于宿主的 base.GetInspectString()。
        /// 经 MethodInfo.Invoke 调虚方法会回落成本 override（无限递归），故必须发 call 指令。</summary>
        private static Func<Zone_Fishing, string> BuildBaseInvoker(MethodInfo mi)
        {
            if (mi == null) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod(
                    "RimLean_G9137_BaseInspectString",
                    typeof(string),
                    new Type[] { typeof(Zone_Fishing) },
                    typeof(Zone_Fishing).Module,
                    true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, mi);
                il.Emit(OpCodes.Ret);
                return (Func<Zone_Fishing, string>)dm.CreateDelegate(typeof(Func<Zone_Fishing, string>));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9137", e);
                return null;
            }
        }

        /// <summary>private getter 的强类型委托：零装箱、不按名字假定形态。</summary>
        private static Func<Zone_Fishing, bool> BuildGetterInvoker(MethodInfo mi)
        {
            if (mi == null) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod(
                    "RimLean_G9137_Getter",
                    typeof(bool),
                    new Type[] { typeof(Zone_Fishing) },
                    typeof(Zone_Fishing).Module,
                    true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, mi);
                il.Emit(OpCodes.Ret);
                return (Func<Zone_Fishing, bool>)dm.CreateDelegate(typeof(Func<Zone_Fishing, bool>));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9137", e);
                return null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不写 [HarmonyPatch] 目标特性，改在 Install 里显式调用 Patch。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9137).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9137).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        // 当前 IL 中 mdStatic=False => 实例方法目标，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(Zone_Fishing __instance, ref string __result, out KeyState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(KeyState);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = __instance.Map;
                if (map == null || baseInvoker == null || underTargetValue == null || overTargetValue == null)
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                KeyState k = default(KeyState);
                k.Map = map;
                k.Language = LanguageDatabase.activeLanguage;
                k.Culture = CultureInfo.CurrentCulture;
                k.DevMode = Prefs.DevMode;

                // ① base 串：非虚 call 到 Verse.Zone::GetInspectString()，与宿主的 base 调用同语义。
                k.BaseText = baseInvoker(__instance);
                // ② 鱼群量：Cells 只在首次洗牌一次、之后稳定；这里取的是与原版同一格。
                k.FishPopBits = BitConverter.SingleToInt32Bits(map.waterBodyTracker.FishPopulationAt(__instance.Cells[0]));
                // ③ 衰减因子与致因天气对象：ref 入参与宿主一样传零初始值的局部变量。
                GameCondition culprit = null;
                k.DeclineBits = BitConverter.SingleToInt32Bits(
                    map.gameConditionManager.FishPopulationOffsetFactorPerDay(map, out culprit));
                k.Condition = culprit;

                // ④ 分支布尔：顺序与 ShouldFishNow 的短路链一致（Allowed → OverTarget → Paused → UnderTarget），
                //    再按宿主的同一条判据推导 shouldFishNow（当前 IL 实读：它是这四者的合取）。
                k.Allowed = __instance.Allowed;
                k.OverTarget = overTargetValue(__instance);
                k.Paused = __instance.PausedDueToResourceCount;
                k.UnderTarget = underTargetValue(__instance);
                bool shouldFishNow = k.Allowed && k.OverTarget && !k.Paused && k.UnderTarget;
                if (shouldFishNow)
                {
                    k.Frozen = __instance.AllFishableCellsFrozen;
                    // 宿主用 GenCollection.Any(List<IntVec3>)：当前 IL 实读其体为 list.Count > 0。
                    if (!k.Frozen) k.AnyFishable = __instance.FishbleCells.Count > 0;
                }

                CachedState cached;
                if (Cache.TryGetValue(__instance, out cached) && SameKey(cached, ref k))
                {
                    __result = cached.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                k.Captured = true;
                __state = k;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9137", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static void Postfix(Zone_Fishing __instance, string __result, KeyState __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!__state.Captured) return;
            try
            {
                if (__instance == null) return;
                CachedState c = Cache.GetValue(__instance, CreateState);
                c.Text = __result;
                c.BaseText = __state.BaseText;
                c.FishPopBits = __state.FishPopBits;
                c.DeclineBits = __state.DeclineBits;
                c.Condition = __state.Condition;
                c.Allowed = __state.Allowed;
                c.OverTarget = __state.OverTarget;
                c.Paused = __state.Paused;
                c.UnderTarget = __state.UnderTarget;
                c.Frozen = __state.Frozen;
                c.AnyFishable = __state.AnyFishable;
                c.Language = __state.Language;
                c.Culture = __state.Culture;
                c.DevMode = __state.DevMode;
                c.Map = __state.Map;
                c.Ready = true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9137", e);
                // 缓存写失败不影响原版结果，静默放弃。
            }
        }

        private static bool SameKey(CachedState c, ref KeyState k)
        {
            if (!c.Ready) return false;
            if (!string.Equals(c.BaseText, k.BaseText)) return false;
            if (c.FishPopBits != k.FishPopBits) return false;
            if (c.DeclineBits != k.DeclineBits) return false;
            if (!ReferenceEquals(c.Condition, k.Condition)) return false;
            if (c.Allowed != k.Allowed) return false;
            if (c.OverTarget != k.OverTarget) return false;
            if (c.Paused != k.Paused) return false;
            if (c.UnderTarget != k.UnderTarget) return false;
            if (c.Frozen != k.Frozen) return false;
            if (c.AnyFishable != k.AnyFishable) return false;
            if (!ReferenceEquals(c.Language, k.Language)) return false;
            if (!ReferenceEquals(c.Culture, k.Culture)) return false;
            if (c.DevMode != k.DevMode) return false;
            if (!ReferenceEquals(c.Map, k.Map)) return false;
            return true;
        }

        public static string Report()
        {
            return "G9137 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜异常回落=" + fallbacks;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9137 仅支持 RimWorld 1.7（HostGen.V17）";

            Resolve();

            if (targetMethod == null)
                return "G9137 目标方法缺失：" + (resolveFault == null ? "RimWorld.Zone_Fishing::GetInspectString 解析失败" : resolveFault);
            if (targetMethod.DeclaringType != typeof(Zone_Fishing))
                return "G9137 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9137 锚点应为实例方法（当前 mdStatic=False），须用 __instance 绑定，不得按静态方法目标绑 __0";
            if (targetMethod.ReturnType != typeof(string))
                return "G9137 锚点返回类型异常（应为 string）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9137 锚点形参形态异常（应为 0 个形参）";
            if (!targetMethod.IsVirtual)
                return "G9137 锚点应为虚方法（当前 mdVirtual=True）";

            // 自校准：override 关系从基类定义现场推导，不写死基类方法 token。
            MethodInfo baseDef = targetMethod.GetBaseDefinition() as MethodInfo;
            if (baseDef == null || baseDef.DeclaringType != typeof(Zone))
                return "G9137 锚点不是 Verse.Zone::GetInspectString 的 override";

            if (baseMethod == null || baseInvoker == null)
                return "G9137 base 调用链未建立：" + (resolveFault == null ? "Verse.Zone::GetInspectString 非虚调用委托失败" : resolveFault);
            if (baseMethod.IsStatic || baseMethod.ReturnType != typeof(string))
                return "G9137 base 方法形态异常（应为实例方法且返回 string）";

            if (underTargetGetter == null || underTargetValue == null)
                return "G9137 反射成员 RimWorld.Zone_Fishing::get_UnderTargetResourceCount 解析失败";
            if (underTargetGetter.IsStatic || underTargetGetter.ReturnType != typeof(bool))
                return "G9137 get_UnderTargetResourceCount 极性/返回类型异常（应为实例方法且返回 bool）";
            if (overTargetGetter == null || overTargetValue == null)
                return "G9137 反射成员 RimWorld.Zone_Fishing::get_OverTargetPopulation 解析失败";
            if (overTargetGetter.IsStatic || overTargetGetter.ReturnType != typeof(bool))
                return "G9137 get_OverTargetPopulation 极性/返回类型异常（应为实例方法且返回 bool）";

            if (waterBodyTrackerField == null)
                return "G9137 反射成员 Verse.Map::waterBodyTracker 缺失";
            if (waterBodyTrackerField.IsStatic || waterBodyTrackerField.FieldType != typeof(WaterBodyTracker))
                return "G9137 waterBodyTracker 形态异常（应为实例字段且类型 WaterBodyTracker）";
            if (gameConditionManagerField == null)
                return "G9137 反射成员 Verse.Map::gameConditionManager 缺失";
            if (gameConditionManagerField.IsStatic || gameConditionManagerField.FieldType != typeof(GameConditionManager))
                return "G9137 gameConditionManager 形态异常（应为实例字段且类型 GameConditionManager）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9137 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9137 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求 " + AnchorIlBytes;
            if (body.MaxStackSize != AnchorMaxStack)
                return "G9137 锚点 max_stack=" + body.MaxStackSize + "，要求 " + AnchorMaxStack;

            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses)
                return "G9137 锚点异常处理块数=" + eh + "，要求 " + AnchorEhClauses;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != AnchorLocals)
                return "G9137 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求 " + AnchorLocals;
            if (locals[0].LocalType != typeof(string)) return "G9137 局部变量 0 应为 string";
            if (locals[1].LocalType != typeof(float)) return "G9137 局部变量 1 应为 float";
            if (locals[2].LocalType != typeof(GameCondition)) return "G9137 局部变量 2 应为 GameCondition";
            if (locals[3].LocalType != typeof(DefaultInterpolatedStringHandler)) return "G9137 局部变量 3 应为 DefaultInterpolatedStringHandler";
            if (locals[4].LocalType != typeof(TaggedString)) return "G9137 局部变量 4 应为 TaggedString";
            if (locals[5].LocalType != typeof(DefaultInterpolatedStringHandler)) return "G9137 局部变量 5 应为 DefaultInterpolatedStringHandler";

            // 自校准：插值处理器局部有几个，方法体里就该构造几次（不写死构造次数）。
            int handlerLocals = 0;
            for (int i = 0; i < locals.Count; i++)
                if (locals[i].LocalType == typeof(DefaultInterpolatedStringHandler)) handlerLocals++;

            
            if (il[0] != 0x02 || il[1] != 0x28 || il[6] != 0x0A)
                return "G9137 形态漂移：开头不是「ldarg.0; call base; stloc.0」";
            if (il[il.Length - 2] != 0x06 || il[il.Length - 1] != 0x2A)
                return "G9137 形态漂移：结尾不是「ldloc.0; ret」";

            string refErr =
                CheckRef(targetMethod, typeof(Zone), "GetInspectString", AnchorBaseInspectCalls, "Zone.GetInspectString")
                ?? CheckRef(targetMethod, typeof(Zone), "get_Map", AnchorMapCalls, "Zone.get_Map")
                ?? CheckRef(targetMethod, typeof(Zone), "get_Cells", AnchorCellsCalls, "Zone.get_Cells")
                ?? CheckRef(targetMethod, typeof(List<>), "get_Item", AnchorCellItemCalls, "List<IntVec3>.get_Item")
                ?? CheckRef(targetMethod, typeof(WaterBodyTracker), "FishPopulationAt", AnchorFishPopulationAtCalls, "WaterBodyTracker.FishPopulationAt")
                ?? CheckRef(targetMethod, typeof(GameConditionManager), "FishPopulationOffsetFactorPerDay", AnchorOffsetFactorCalls, "GameConditionManager.FishPopulationOffsetFactorPerDay")
                ?? CheckRef(targetMethod, typeof(GameCondition), "get_LabelCap", AnchorLabelCapCalls, "GameCondition.get_LabelCap")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_ShouldFishNow", AnchorShouldFishNowCalls, "Zone_Fishing.get_ShouldFishNow")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_UnderTargetResourceCount", AnchorUnderTargetCalls, "Zone_Fishing.get_UnderTargetResourceCount")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_PausedDueToResourceCount", AnchorPausedCalls, "Zone_Fishing.get_PausedDueToResourceCount")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_OverTargetPopulation", AnchorOverTargetCalls, "Zone_Fishing.get_OverTargetPopulation")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_Allowed", AnchorAllowedCalls, "Zone_Fishing.get_Allowed")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_AllFishableCellsFrozen", AnchorFrozenCalls, "Zone_Fishing.get_AllFishableCellsFrozen")
                ?? CheckRef(targetMethod, typeof(Zone_Fishing), "get_FishbleCells", AnchorFishableCellsCalls, "Zone_Fishing.get_FishbleCells")
                ?? CheckRef(targetMethod, typeof(Translator), "Translate", AnchorTranslateCalls, "Translator.Translate")
                ?? CheckRef(targetMethod, typeof(TaggedString), "CapitalizeFirst", AnchorCapitalizeFirstCalls, "TaggedString.CapitalizeFirst")
                ?? CheckRef(targetMethod, typeof(TaggedString), "op_Addition", AnchorTaggedAdditionCalls, "TaggedString.op_Addition")
                ?? CheckRef(targetMethod, typeof(TaggedString), "op_Implicit", AnchorTaggedImplicitCalls, "TaggedString.op_Implicit")
                ?? CheckRef(targetMethod, typeof(FishingUtility), "FishPopulationLabel", AnchorFishPopulationLabelCalls, "FishingUtility.FishPopulationLabel")
                ?? CheckRef(targetMethod, typeof(DefaultInterpolatedStringHandler), ".ctor", handlerLocals, "Handler..ctor")
                ?? CheckRef(targetMethod, typeof(DefaultInterpolatedStringHandler), "AppendLiteral", AnchorAppendLiteralCalls, "Handler.AppendLiteral")
                ?? CheckRef(targetMethod, typeof(DefaultInterpolatedStringHandler), "ToStringAndClear", AnchorToStringAndClearCalls, "Handler.ToStringAndClear")
                ?? CheckRef(targetMethod, typeof(string), "Concat", AnchorConcatCalls, "String.Concat");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9137).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9137 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3
                || pp[0].ParameterType != typeof(Zone_Fishing)
                || pp[1].ParameterType != typeof(string).MakeByRefType()
                || pp[2].ParameterType != typeof(KeyState).MakeByRefType() || !pp[2].IsOut)
                return "G9137 Prefix 形参形态异常（要求 Zone_Fishing __instance, ref string __result, out KeyState __state）";

            MethodInfo post = typeof(G9137).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9137 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 3
                || qq[0].ParameterType != typeof(Zone_Fishing)
                || qq[1].ParameterType != typeof(string)
                || qq[2].ParameterType != typeof(KeyState))
                return "G9137 Postfix 形参形态异常（要求 Zone_Fishing __instance, string __result, KeyState __state）";
            return null;
        }

        private static string CheckRef(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9137 锚点成员引用数漂移：" + tag + "=" + n + "，要求 " + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9137", e); return null; }
        }
    }
}
