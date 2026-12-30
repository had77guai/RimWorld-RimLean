// ============================================================================
// G9138 · 种植区检视文本的同帧整串记忆


//   调用频率/类别: HOT_FRAME / VC-RH-BUILDING_ZONE_INSPECT_STRING

//




//   成员引用计数（当前 IL 实读，按解析后的名字计数）：
//     Verse.Zone::GetInspectString（base）×1 · NullOrEmpty ×1 · ContentsStatistics ×1
//     GenDate::ToStringTicksToPeriodVerbose ×2 · DefaultInterpolatedStringHandler::.ctor ×4
//     Translate ×8（含 TranslatorFormattedStringExtensions 的两次重载调用）
//     TaggedString::CapitalizeFirst ×3 · LanguageWorker::Pluralize ×1
//     GenText::ToStringPercent ×2 · NamedArgument::op_Implicit ×2
//     StringBuilder::.ctor ×1 · StringBuilder::AppendLine ×5 · StringBuilder::Append ×2
//     Object::ToString ×1（取串边声明型为 Object 而非 StringBuilder，见 Validate 锚点⑥订正）· Find::get_ActiveLanguageWorker ×1
//     Enumerable::First ×1（MethodSpec）· GridsUtility::UsesOutdoorTemperature ×1
//     Zone_Growing::GrowingQuadrumsDescription ×1 · PlantUtility::GrowthSeasonNow ×1

//
// ── 成本来源（按当前 IL 记账）──────────────────────────────────────────────────────
//   ① ContentsStatistics：对 Cells 逐格取物列、逐物比种植定义、对命中植物逐株取 Age/Growth，
//      两重枚举器 + 虚调用，随格数×物数增长；
//   ② 整段文本拼装：8 次翻译查表、3 次首字母大写、1 次复数化、2 次时间串格式化、
//      2 次百分比串、4 个插值处理器、5 次缓冲追加，外加最终取串；


//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────────
//   Prefix 比对 + Postfix 只读记账（两段都只读宿主、不写任何业务态）：
//     ① 前缀读取一组廉价版本戳：实例引用、UnityEngine.Time.frameCount、GenTicks.TicksGame、
//        Cells 格数、plantDefToGrow 字段、当前语言对象、开发者模式、Zone 标签；
//     ② 与上次记忆逐项精确比对（字符串按序数比较、引用按同一性、数值/布尔逐项相等）；
//     ③ 全同 ⇒ 交出上次的整串并 return false，整个方法体（含 ContentsStatistics 与全部拼装）不执行；
//     ④ 不同 ⇒ return true 让原版跑，Postfix 把本轮版本戳与结果记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<Zone_Growing, CachedState>：按实例绑定、随 GC 回收，不泄漏。
//


//   若缓存键本身要靠 ContentsStatistics 与 base.GetInspectString() 才能算出，
//   每次命中都要先把成本重算一遍，命中率再高也省不到那笔全扫。
//   故本模块改用「一帧窗口 + 廉价版本戳」作键：
//   帧内两次 IMGUI 投递之间游戏刻不会运行，方法读到的世界状态不变；
//   窗口只有一帧，超出窗口一律重算。这是唯一能让命中路径真正跳过整个方法体的键。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────────
//   · 记忆窗 = 1 个渲染帧（Time.frameCount）。Unity IMGUI 对同一窗口一帧内至少投递
//     Layout 与 Repaint 两次，两次之间不跑游戏刻；帧内可变的廉价状态已全部进键。

//   · 命中路径不执行原版，而原版是纯读（见上），没有需要复刻的副作用。
//   · 影子校验：每 64 次命中真跑一次原版并逐字比对；不一致即当场作废该条记忆并计数
//     （那次返回的是原版结果，只暴露、不改行为）。
//   · 任何异常一律 return true 交还原版；键读取期间出错同样不记忆。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────────

//   反射字段非空且非静态且类型 ThingDef / Prefix·Postfix 签名 / Time.frameCount 可用 /

//   自校准对（ToStringPercent 与 PercentGrowth 字面量相等）/ 正负对照。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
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
    [LeanModule("G9138", "种植区检视文本的同帧整串记忆", 2, HostGen.V17)]
    public static class G9138
    {
        public static ModuleState State;
        // ★ RimLean 性能探针：Slot=模块清单行号（787）；计数点在 Prefix（进入=守卫前入口 / 回落=守卫放行原版 / 命中=跳过原方法 / 未命中=尝试未生效走原版；异常 catch 路径不计）。
        private const int Slot = 784;

        public const string ContractId = "G9138.ZoneGrowing.inspect-string-frame-memo.v1";

        public const string ContractDescription =
            "承载 RimWorld.Zone_Growing::GetInspectString@0x06007D93（当前 codeSize=612 / 188 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：选中种植区时每帧重算整串检视文本——一遍 ContentsStatistics（逐格取物列、逐物比种植定义、逐株取年龄与生长度）、"
            + "两次时间串格式化、八次翻译查表、三次首字母大写、一次复数化、两次百分比串、四个插值处理器与一个字符串缓冲，外加一次 LINQ 取首格。\n"
            + "怎么走：前缀按「实例 + 帧号 + 游戏刻 + 格数 + 种植定义 + 语言 + 开发者模式 + 标签」这组廉价版本戳比对上次的记忆；"
            + "全同就交出上次的整串并跳过整个方法体，不同则让原版跑、由后置补丁只读记账；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：记忆窗只有一个渲染帧，帧内两次 GUI 投递之间游戏刻不会运行，版本戳覆盖了帧内可变的廉价状态；"
            + "每 64 次命中做一次影子校验，真跑原版逐字比对，不一致即当场作废该条记忆并计数。\n"
            + "安全阀：方法体形态、成员引用计数、自校准对、正负对照、字段极性、前缀与后置签名任一条不符即不挂载；任何异常一律交还原版执行。";

        private const int ShadowEvery = 64;

        private static MethodInfo targetMethod;
        private static FieldInfo fPlantDefToGrow;
        private static bool resolved;
        private static string resolveFault;

        private static readonly ConditionalWeakTable<Zone_Growing, CachedState> Memo =
            new ConditionalWeakTable<Zone_Growing, CachedState>();
        private static int memoEpoch;

        private sealed class CachedState
        {
            public CachedState() { }
            public bool Ready;
            public int Epoch;
            public int Frame;
            public int Tick;
            public int CellCount;
            public ThingDef PlantDef;
            public object Language;
            public bool DevMode;
            public string Label;
            public string Result;
        }

        private static long calls, hits, misses, stores, fallbacks, shadowChecks, shadowMismatches, invalidations;
        private static int hitsSinceShadow;
        private static bool pendingShadow;
        private static bool hitThisCall;
        private static Zone_Growing pendingInstance;
        private static string pendingPrevResult;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                MethodInfo hit = null;
                int sameName = 0;
                foreach (MethodInfo mi in typeof(Zone_Growing).GetMethods(
                             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                             | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (mi.Name != "GetInspectString") continue;
                    sameName++;
                    if (mi.GetParameters().Length == 0 && mi.ReturnType == typeof(string)) hit = mi;
                }
                if (sameName != 1)
                {
                    resolveFault = "Zone_Growing 上名为 GetInspectString 的方法数=" + sameName + "，要求恰好 1";
                    return;
                }
                targetMethod = hit;
                if (targetMethod == null)
                {
                    resolveFault = "Zone_Growing::GetInspectString()->string 签名缺失";
                    return;
                }
                fPlantDefToGrow = AccessTools.Field(typeof(Zone_Growing), "plantDefToGrow");
            }
            catch (Exception e)
            {
                targetMethod = null;
                fPlantDefToGrow = null;
                resolveFault = "Resolve 异常: " + e.GetType().Name + ": " + e.Message;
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
            MethodInfo pre = typeof(G9138).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9138).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9138 仅支持 RimWorld 1.7（HostGen.V17），当前=" + Gate.HostGenerationName;

            Resolve();
            if (targetMethod == null)
                return "G9138 目标方法缺失：" + (resolveFault == null ? "Zone_Growing::GetInspectString 解析失败" : resolveFault);
            if (targetMethod.DeclaringType != typeof(Zone_Growing))
                return "G9138 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9138 锚点应为实例方法（当前 mdStatic=False），须用 __instance 绑定，不得按静态方法目标绑 __0";
            if (targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9138 锚点签名异常（要求 0 形参、返回 string）";

            if (fPlantDefToGrow == null)
                return "G9138 反射成员缺失：Zone_Growing::plantDefToGrow";
            if (fPlantDefToGrow.IsStatic || fPlantDefToGrow.FieldType != typeof(ThingDef))
                return "G9138 反射成员极性/类型异常：plantDefToGrow 应为实例字段且类型 ThingDef";

            MethodInfo pre = typeof(G9138).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9138 Prefix 方法签名异常：缺失";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Zone_Growing) || ps[1].ParameterType != typeof(string).MakeByRefType())
                return "G9138 Prefix 方法签名异常：应为 (Zone_Growing __instance, ref string __result)";
            MethodInfo post = typeof(G9138).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9138 Postfix 方法签名异常：缺失";
            ParameterInfo[] qs = post.GetParameters();
            if (qs.Length != 2 || qs[0].ParameterType != typeof(Zone_Growing) || qs[1].ParameterType != typeof(string))
                return "G9138 Postfix 方法签名异常：应为 (Zone_Growing __instance, string __result)";

            PropertyInfo frameProp = typeof(UnityEngine.Time).GetProperty(
                "frameCount", BindingFlags.Public | BindingFlags.Static);
            if (frameProp == null || frameProp.PropertyType != typeof(int))
                return "G9138 锚点失败：UnityEngine.Time::frameCount 不可用（记忆窗无来源）";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { return "G9138 取方法体异常：" + e.GetType().Name; }
            if (body == null) return "G9138 锚点无 IL 方法体";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { return "G9138 取 IL 异常：" + e.GetType().Name; }
            if (il == null || il.Length == 0) return "G9138 锚点 IL 为空";

            List<Insn> ins;
            string why;
            if (!TryDecode(targetMethod, out ins, out why))
                return "G9138 IL 解码失败：" + why;

            int baseCalls = CountCall(ins, "Verse.Zone", "GetInspectString");
            if (baseCalls != 1)
                return "G9138 锚点①失败：base Zone::GetInspectString 调用数=" + baseCalls + "，要求 1";
            int stats = CountCall(ins, "RimWorld.Zone_Growing", "ContentsStatistics");
            if (stats != 1)
                return "G9138 锚点②失败：ContentsStatistics 调用数=" + stats + "，要求 1（被消除的成本构成已变）";
            int cap = CountCallName(ins, "CapitalizeFirst");
            if (cap != 3)
                return "G9138 锚点③失败：CapitalizeFirst 调用数=" + cap + "，要求 3";
            int tr = CountCallName(ins, "Translate");
            if (tr != 8)
                return "G9138 锚点③失败：Translate 调用数=" + tr + "，要求 8";
            int pl = CountCallName(ins, "Pluralize");
            if (pl != 1)
                return "G9138 锚点③失败：Pluralize 调用数=" + pl + "，要求 1";
            int vb = CountCallName(ins, "ToStringTicksToPeriodVerbose");
            if (vb != 2)
                return "G9138 锚点③失败：ToStringTicksToPeriodVerbose 调用数=" + vb + "，要求 2";

            int pc = CountCallName(ins, "ToStringPercent");
            int pg = CountString(ins, "PercentGrowth");
            if (pc < 1 || pc != pg)
                return "G9138 锚点④（自校准）失败：ToStringPercent=" + pc + " 与 PercentGrowth 字面量=" + pg + " 不相等";

            int first = CountCall(ins, "System.Linq.Enumerable", "First");
            if (first != 1)
                return "G9138 锚点⑤失败：Enumerable::First 调用数=" + first + "，要求 1（首格 LINQ 已变）";
            int gqd = CountCall(ins, "RimWorld.Zone_Growing", "GrowingQuadrumsDescription");
            if (gqd != 1)
                return "G9138 锚点⑤失败：GrowingQuadrumsDescription 调用数=" + gqd + "，要求 1";
            int gsn = CountCall(ins, "RimWorld.PlantUtility", "GrowthSeasonNow");
            if (gsn != 1)
                return "G9138 锚点⑤失败：GrowthSeasonNow 调用数=" + gsn + "，要求 1";

            int sbCtor = CountCall(ins, "System.Text.StringBuilder", ".ctor");
            if (sbCtor != 1)
                return "G9138 锚点⑥失败：StringBuilder::.ctor 调用数=" + sbCtor + "，要求 1";
            // 锚点⑥订正（探针实测 + 当前 IL 复核，2026-12-16 修复）：
            
            //   System.Object、方法名 ToString；运行时 ResolveMethod 得 Object::ToString，
            //   声明类型 System.Object —— 以 StringBuilder 声明型计数恒为 0（探针原文：
            //   「StringBuilder::ToString 调用数=0，要求 1」）。同波 G9073/G9075/G9076 同形态。
            //   故改按 System.Object 计数，期望值由本方法体现场推导（== sbCtor：建几个
            //   缓冲就取几次串），并保留 StringBuilder 声明型==0 负断言：形态再漂移即
            //   fail-closed，不会静默变成零效果挂载。
            int objToString = CountCall(ins, "System.Object", "ToString");
            if (objToString != sbCtor)
                return "G9138 锚点⑥失败：Object::ToString 调用数=" + objToString + "，要求 == StringBuilder::.ctor 数=" + sbCtor + "（当前唯一取串边为 Object 声明型）";
            int sbDeclaredToString = CountCall(ins, "System.Text.StringBuilder", "ToString");
            if (sbDeclaredToString != 0)
                return "G9138 锚点⑥订正失效：StringBuilder::ToString 调用数=" + sbDeclaredToString + "，当前实测应为 0（取串边声明型已漂移）";
            int noe = CountCallName(ins, "NullOrEmpty");
            if (noe != 1)
                return "G9138 锚点⑥失败：NullOrEmpty 调用数=" + noe + "，要求 1（空集合早退守卫已变）";
            int pdf = CountFieldName(ins, "plantDefToGrow");
            if (pdf != 3)
                return "G9138 锚点⑥失败：plantDefToGrow 字段读=" + pdf + "，要求 3";

            if (CountCall(ins, "RimWorld.Zone_Growing", "FabricatedMethodG9138") != 0)
                return "G9138 锚点⑦（负对照）异常：编造方法名命中≠0，匹配判据不可信";
            if (CountFieldName(ins, "FabricatedFieldG9138") != 0)
                return "G9138 锚点⑦（负对照）异常：编造字段名命中≠0，匹配判据不可信";

            return null;
        }

        // 当前 IL 中 mdStatic=False ⇒ 实例方法目标，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(Zone_Growing __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            hitThisCall = false;
            pendingShadow = false;
            pendingInstance = null;
            pendingPrevResult = null;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                CachedState st = Memo.GetOrCreateValue(__instance);

                int frame = UnityEngine.Time.frameCount;
                int tick = GenTicks.TicksGame;
                List<IntVec3> cells = __instance.Cells;
                int cellCount = cells == null ? -1 : cells.Count;
                ThingDef plantDef = fPlantDefToGrow == null ? null : (fPlantDefToGrow.GetValue(__instance) as ThingDef);
                object language = LanguageDatabase.activeLanguage;
                bool devMode = Prefs.DevMode;
                string label = __instance.label;

                bool same = st.Ready
                            && st.Epoch == memoEpoch
                            && st.Frame == frame
                            && st.Tick == tick
                            && st.CellCount == cellCount
                            && ReferenceEquals(st.PlantDef, plantDef)
                            && ReferenceEquals(st.Language, language)
                            && st.DevMode == devMode
                            && string.Equals(st.Label, label, StringComparison.Ordinal);

                if (!same)
                {
                    st.Ready = false;   // 先失效：本轮任何一步抛异常都不会留下「旧键配新结果」
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                if (++hitsSinceShadow >= ShadowEvery)
                {
                    hitsSinceShadow = 0;
                    pendingShadow = true;
                    pendingInstance = __instance;
                    pendingPrevResult = st.Result;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;        // 影子校验：本轮真跑原版，由 Postfix 逐字比对
                }

                __result = st.Result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                hitThisCall = true;
                return false;           // 跳原体：同帧同版本的重复提问，逐位等于本帧第一次的结果
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9138", e);
                fallbacks++;
                return true;            // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写宿主状态；命中轮（Prefix 已跳体）直接返回。
        private static void Postfix(Zone_Growing __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            bool wasHit = hitThisCall;
            hitThisCall = false;
            if (wasHit) return;
            try
            {
                if (__instance == null) return;
                CachedState st;
                if (!Memo.TryGetValue(__instance, out st)) return;

                if (pendingShadow && ReferenceEquals(pendingInstance, __instance))
                {
                    pendingShadow = false;
                    pendingInstance = null;
                    string prev = pendingPrevResult;
                    pendingPrevResult = null;
                    shadowChecks++;
                    if (prev != null && !string.Equals(prev, __result, StringComparison.Ordinal))
                    {
                        // 键相同却串不同 ⇒ 键不完备：当场作废该条记忆（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                        invalidations++;
                        return;
                    }
                }
                pendingShadow = false;
                pendingInstance = null;
                pendingPrevResult = null;

                if (__result == null) return;

                List<IntVec3> cells = __instance.Cells;
                st.Epoch = memoEpoch;
                st.Frame = UnityEngine.Time.frameCount;
                st.Tick = GenTicks.TicksGame;
                st.CellCount = cells == null ? -1 : cells.Count;
                st.PlantDef = fPlantDefToGrow == null ? null : (fPlantDefToGrow.GetValue(__instance) as ThingDef);
                st.Language = LanguageDatabase.activeLanguage;
                st.DevMode = Prefs.DevMode;
                st.Label = __instance.label;
                st.Result = __result;
                st.Ready = true;
                stores++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9138", e);
                fallbacks++;
            }
        }

        public static void Clear()
        {
            calls = hits = misses = stores = fallbacks = 0;
            shadowChecks = shadowMismatches = invalidations = 0;
            hitsSinceShadow = 0;
            pendingShadow = false;
            pendingInstance = null;
            pendingPrevResult = null;
            hitThisCall = false;
            memoEpoch++;   // 旧记忆整体作废（命中条件含 epoch）
            if (State != null) { State.Hits = 0; State.Misses = 0; }
        }

        public static string Report()
        {
            if (State != null) { State.Hits = hits; State.Misses = misses; }
            return "G9138 进入=" + calls + "｜同帧命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches + "｜作废=" + invalidations
                 + "｜异常回落=" + fallbacks
                 + "｜记忆窗=同帧(Time.frameCount) 键=(实例,帧,刻,格数,种植定义,语言,开发者模式,标签)"
                 + "｜Targets=" + (resolveFault == null ? "OK" : "失败：" + resolveFault);
        }

        // ── 只读 IL 解码器 ──────────────────────────────────────────────────────────
        
        
        private sealed class Insn
        {
            public OpCode Op;
            public object Operand;
        }

        private static readonly Dictionary<short, OpCode> OpTable = BuildOpTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(ushort)oc.Value] = oc;
            }
            return d;
        }

        private static int OperandBytes(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return -1;   // InlineSwitch：长度随 count 变
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Insn> result, out string err)
        {
            result = null;
            err = null;
            MethodBody body;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "无方法体"; return false; }
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "IL 为空"; return false; }

            System.Reflection.Module mod = mb.Module;
            Type[] typeArgs = null;
            Type[] methodArgs = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) typeArgs = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9138", e); }
            try { if (mb.IsGenericMethod) methodArgs = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G9138", e); }

            List<Insn> list = new List<Insn>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码截断 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                    i += 2;
                }
                else
                {
                    key = (short)il[i];
                    i += 1;
                }

                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { err = "未知操作码 0x" + ((ushort)key).ToString("X4") + " @" + start; return false; }

                int nb = OperandBytes(oc.OperandType);
                if (nb < 0)
                {
                    if (i + 4 > il.Length) { err = "switch 计数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(il, i);
                    long need = 4L + 4L * n;
                    if (i + need > il.Length) { err = "switch 目标越界 @" + start; return false; }
                    i += (int)need;
                    list.Add(new Insn { Op = oc, Operand = null });
                    continue;
                }
                if (i + nb > il.Length) { err = "操作数越界 @" + start; return false; }

                object operand = null;
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: operand = (int)(sbyte)il[i]; break;
                    case OperandType.InlineI: operand = BitConverter.ToInt32(il, i); break;
                    case OperandType.InlineI8: operand = BitConverter.ToInt64(il, i); break;
                    case OperandType.ShortInlineR: operand = BitConverter.ToSingle(il, i); break;
                    case OperandType.InlineR: operand = BitConverter.ToDouble(il, i); break;
                    case OperandType.ShortInlineVar: operand = (int)il[i]; break;
                    case OperandType.InlineVar: operand = (int)BitConverter.ToUInt16(il, i); break;
                    case OperandType.ShortInlineBrTarget: operand = i + 1 + (sbyte)il[i]; break;
                    case OperandType.InlineBrTarget: operand = i + 4 + BitConverter.ToInt32(il, i); break;
                    case OperandType.InlineString:
                        try { operand = mod.ResolveString(BitConverter.ToInt32(il, i)); }
                        catch (Exception e) { err = "字符串解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { operand = mod.ResolveMethod(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                        catch (Exception e) { err = "方法解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { operand = mod.ResolveField(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                        catch (Exception e) { err = "字段解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { operand = mod.ResolveMember(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                        catch (Exception e) { err = "成员解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { operand = mod.ResolveType(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                        catch (Exception e) { err = "类型解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                i += nb;
                list.Add(new Insn { Op = oc, Operand = operand });
            }
            if (i != il.Length) { err = "末偏移未落在方法体末尾: " + i + " != " + il.Length; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Insn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].Op;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].Operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                Type dt = got.DeclaringType;
                if (dt == null || dt.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountCallName(List<Insn> body, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].Op;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].Operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                n++;
            }
            return n;
        }

        private static int CountString(List<Insn> body, string literal)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != OpCodes.Ldstr) continue;
                string s = body[i].Operand as string;
                if (s != null && string.Equals(s, literal, StringComparison.Ordinal)) n++;
            }
            return n;
        }

        private static int CountFieldName(List<Insn> body, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].Op;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldflda && o != OpCodes.Ldsfld && o != OpCodes.Ldsflda
                    && o != OpCodes.Stfld && o != OpCodes.Stsfld) continue;
                FieldInfo f = body[i].Operand as FieldInfo;
                if (f == null || f.Name != fieldName) continue;
                n++;
            }
            return n;
        }
    }
}
