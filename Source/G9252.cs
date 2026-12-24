// G9252 · RimWorld.ActivityWorker.GetSummary 基段记忆化（Tier 2 · 预配模块）

// 簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING（ON_DEMAND：活动类物体的 gizmo 提示每帧整段重拼）
//




//   StringBuilder.AppendLine 1、Append 2、get_State 1、get_Props 加 changePerDayBase 字段读 1。
//   原体干的事：取 CompActivity；拼双换行加 ActivityIncrease 译文加变化率百分比加 day 译文
//   经 AppendLine 落入 sb；再按 State==Active 二选一追加 IsActive 或 BaseLevel 段。
//
// 二、机制（前缀命中直写 + 后缀截获并存入）
//   前缀先算闭合指纹：comp 引用（弱表键）、worker 引用、State、虚调用 GetChangeRatePerDay(thing)
//   的返回值位模式、Props 引用与其 changePerDayBase 位模式、当前语言引用、DevMode、当前文化名。
//   全等且已有缓存段：sb.Append(缓存段) 后 return false 跳过原体；否则记 sb 当前长度放行原体，
//   后缀把本次原体追加的精确子串截下存入按 comp 弱引用的表（随实例回收，不跨存档）。
//   子类 PawnActivityWorker / ObeliskActivityWorker 重写了 GetChangeRatePerDay：它们的全部
//   输入（暴露在室外、平台收获、心理抑制、健康曲线等）都汇聚为该虚调用的返回值，故值位模式
//   入指纹即闭合；子类各自的叠加段由各自模块负责，本模块只缓存被调用时的 base 段精确追加串。
//
// 三、行为等价性
//   命中时写入的正是上次原体逐字追加的串（含 AppendLine 的行尾），不重排、不重拼。
//   指纹任一分量变化即失配重算；语言、文化、开发模式切换、State 翻转、速率或基值变化都会失配。
//   comp 为空时不接管（return true 交原体，与原版同样的fault点由原体触发）。
//   Validate 把上述结构计数做成可执行断言：宿主形态漂移即自我禁用，绝不返回陈旧串。
//   任何异常或守卫不满足一律 return true 回落原生执行。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9252", "活动摘要基段按状态记忆化复用", 2, HostGen.V17)]
    public static class G9252
    {
        public static ModuleState State;
        private const int Slot = 609;

        public const string ContractId = "G9252.ActivitySummary.base-segment-memo.v1";

        public const string ContractDescription =
            "承载：活动类物体 gizmo 提示里由 RimWorld.ActivityWorker.GetSummary(ThingWithComps, StringBuilder) 追加的基段摘要（双换行变化率段与 Active/BaseLevel 二选一尾段）。" +
            "消除的成本：原体每次被问都重付 4 次翻译查表、2 次百分比格式化、插值拼装与 Concat、AppendLine 与分支 Append 的整串分配；提示在悬停期间逐帧重问，同一 comp 的基段在状态未变时逐字不变。" +
            "做法：前缀按闭合指纹比对（comp 弱表键、worker 引用、State、虚调用变化率返回值位模式、Props 引用与变化率基值位模式、当前语言引用、开发模式、当前文化名），全等即把上次原体逐字追加的基段写入调用方 StringBuilder 并跳过原体；不等则放行原体，后缀截获本次追加子串落入按 comp 弱引用的缓存，随实例回收、不入存档。子类各自叠加段不归本模块，只缓存 base 调用这一段的精确追加串。" +
            "行为严格等价依据：原体输出只由上述指纹分量决定（子类重写的变化率计算结果已包含在虚调用返回值内），且 Validate 对目标方法体做指令结构与被调计数断言，宿主形态漂移即自我禁用而不是给陈旧串；切语言、切文化、开开发模式、State 翻转、速率或基值变化都会让指纹失配。安全阀：任何异常、解析失败或不满足的守卫一律回落原生执行；补丁只在模块启用且处于运行态时生效。";

        // ── 反射解析 ──────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static MethodInfo rateMethod;
        private static Dictionary<int, OpCode> opcodeMap;
        private static bool resolved;

        // ── 运行读数（Report 用真实计数）─────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long stores;
        private static long faults;

        // ── 指纹加缓存段：键随 comp 实例一起被 GC 回收 ──────────────────────
        private sealed class Entry
        {
            public CompActivity Comp;
            public ActivityWorker Worker;
            public ActivityState State;
            public long RateBits;
            public CompProperties_Activity PropsRef;
            public long BaseBits;
            public LoadedLanguage Lang;
            public bool DevMode;
            public string CultureName;
            public int StartLength;
            public string Text;
        }

        private static readonly ConditionalWeakTable<CompActivity, Entry> Cache =
            new ConditionalWeakTable<CompActivity, Entry>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                opcodeMap = BuildOpcodeMap();
                targetMethod = AccessTools.Method(typeof(ActivityWorker), "GetSummary",
                    new Type[] { typeof(ThingWithComps), typeof(StringBuilder) });
                rateMethod = AccessTools.Method(typeof(ActivityWorker), "GetChangeRatePerDay",
                    new Type[] { typeof(ThingWithComps) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9252", e);
                targetMethod = null;
                rateMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // float 转 double 精确且保号，故用 double 位型比较（各运行时都有该 API）；-0 与 0 位型不同，保守失配是安全方向。
        private static long Bits(float v) { return BitConverter.DoubleToInt64Bits((double)v); }

        // ── 补丁：前缀比对命中直写，后缀截获本次追加段并存入 ───────────────────
        [HarmonyPatch(typeof(ActivityWorker), "GetSummary", new Type[] { typeof(ThingWithComps), typeof(StringBuilder) })]
        [HarmonyPrefix]
        private static bool Prefix(ActivityWorker __instance, ThingWithComps thing, StringBuilder sb, ref Entry __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null || thing == null || sb == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CompActivity comp = thing.GetComp<CompActivity>();
                if (comp == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 不接管：原体在同一点 fault，行为逐位一致
                // 虚调用：子类重写时按实际 worker 派发，与原体内的调用点同源
                float rate = __instance.GetChangeRatePerDay(thing);
                ActivityState state = comp.State;
                CompProperties_Activity props = comp.Props;
                long baseBits = props == null ? 0L : Bits(props.changePerDayBase);
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                bool dev = Prefs.DevMode;
                CultureInfo culture = CultureInfo.CurrentCulture;
                string cultureName = culture == null ? null : culture.Name;

                Entry cached;
                if (Cache.TryGetValue(comp, out cached) && cached != null && cached.Text != null
                    && ReferenceEquals(cached.Comp, comp)
                    && ReferenceEquals(cached.Worker, __instance)
                    && cached.State == state
                    && cached.RateBits == Bits(rate)
                    && ReferenceEquals(cached.PropsRef, props)
                    && cached.BaseBits == baseBits
                    && ReferenceEquals(cached.Lang, lang)
                    && cached.DevMode == dev
                    && string.Equals(cached.CultureName, cultureName, StringComparison.Ordinal))
                {
                    sb.Append(cached.Text);
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                Entry fresh = new Entry();
                fresh.Comp = comp;
                fresh.Worker = __instance;
                fresh.State = state;
                fresh.RateBits = Bits(rate);
                fresh.PropsRef = props;
                fresh.BaseBits = baseBits;
                fresh.Lang = lang;
                fresh.DevMode = dev;
                fresh.CultureName = cultureName;
                fresh.StartLength = sb.Length;
                __state = fresh;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9252", e);
                faults++;
                __state = null;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        [HarmonyPatch(typeof(ActivityWorker), "GetSummary", new Type[] { typeof(ThingWithComps), typeof(StringBuilder) })]
        [HarmonyPostfix]
        private static void Postfix(ActivityWorker __instance, StringBuilder sb, Entry __state)
        {
            if (__state == null || __state.Comp == null || sb == null) return;
            try
            {
                int start = __state.StartLength;
                if (start < 0 || start > sb.Length) return;
                // 只截获本次原体在 sb 尾部追加的精确子串（含 AppendLine 行尾），不重排不重拼
                __state.Text = sb.ToString(start, sb.Length - start);
                Cache.Remove(__state.Comp);
                Cache.Add(__state.Comp, __state);
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9252", e);
                faults++;
            }
        }

        // ── IL 解码：操作数宽度一律取自运行时权威 OpCodes 表 ─────────────────
        private static Dictionary<int, OpCode> BuildOpcodeMap()
        {
            Dictionary<int, OpCode> map = new Dictionary<int, OpCode>(256);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                map[(ushort)op.Value] = op;
            }
            return map;
        }

        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        private static string Decode(MethodBase m, out int insnCount, out List<MethodBase> calls, out int condBranches)
        {
            insnCount = 0;
            calls = new List<MethodBase>();
            condBranches = 0;
            if (opcodeMap == null) return "操作码表未构建";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "取不到 IL 字节";
            Module module = m.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int b = il[pos];
                int key = b == 0xFE ? (0xFE00 | il[pos + 1]) : b;
                OpCode op;
                if (!opcodeMap.TryGetValue(key, out op))
                    return "IL 偏移 " + pos + " 处遇到未知操作码 0x" + key.ToString("X");
                int size = op.Size;
                int operand = OperandSize(op.OperandType, il, pos + size);
                if (op.OperandType == OperandType.ShortInlineBrTarget
                    || op.OperandType == OperandType.InlineBrTarget)
                    condBranches++;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, pos + size);
                    try { calls.Add(module.ResolveMethod(token)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9252", e); calls.Add(null); }
                }
                pos += size + operand;
                insnCount++;
            }
            return null;
        }

        // ── Validate：宿主代际、靶形态与形参名、成员极性、IL 结构闭包、安装形态 ──
        
        // 被调计数按解析后的成员名现场统计，宿主任一处漂移即 fail-closed 不挂载。
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9252 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9252 目标方法 RimWorld.ActivityWorker.GetSummary 解析不到";
            if (targetMethod.IsStatic || targetMethod.DeclaringType != typeof(ActivityWorker))
                return "G9252 目标方法形态异常：须为 ActivityWorker 上的实例方法（实例靶使用 __instance）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9252 目标方法返回类型已变：要求 void";
            ParameterInfo[] tps = targetMethod.GetParameters();
            if (tps.Length != 2 || tps[0].ParameterType != typeof(ThingWithComps) || tps[1].ParameterType != typeof(StringBuilder))
                return "G9252 目标方法形参类型异常：要求 (ThingWithComps, StringBuilder)";
            if (tps[0].Name != "thing" || tps[1].Name != "sb")
                return "G9252 目标方法形参名漂移（实际基线 thing/sb），补丁绑定会静默落空";

            if (rateMethod == null || rateMethod.IsStatic || !rateMethod.IsVirtual || rateMethod.ReturnType != typeof(float))
                return "G9252 变化率虚调用锚点异常：须为 ActivityWorker 上的实例虚方法且返回 float";

            PropertyInfo propsProp = AccessTools.Property(typeof(CompActivity), "Props");
            if (propsProp == null || propsProp.GetMethod == null || propsProp.GetMethod.IsStatic
                || propsProp.PropertyType != typeof(CompProperties_Activity))
                return "G9252 CompActivity.Props 属性缺失、静态化或返回类型已变";
            PropertyInfo stateProp = AccessTools.Property(typeof(CompActivity), "State");
            if (stateProp == null || stateProp.GetMethod == null || stateProp.GetMethod.IsStatic
                || stateProp.PropertyType != typeof(ActivityState))
                return "G9252 CompActivity.State 属性缺失、静态化或返回类型已变";
            FieldInfo fBase = AccessTools.Field(typeof(CompProperties_Activity), "changePerDayBase");
            if (fBase == null || fBase.IsStatic || fBase.FieldType != typeof(float))
                return "G9252 CompProperties_Activity.changePerDayBase 字段缺失、静态化或类型已变";
            FieldInfo fLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fLang == null || !fLang.IsStatic || fLang.FieldType != typeof(LoadedLanguage))
                return "G9252 LanguageDatabase.activeLanguage 字段缺失或极性异常";
            PropertyInfo devProp = AccessTools.Property(typeof(Prefs), "DevMode");
            if (devProp == null || devProp.GetMethod == null || !devProp.GetMethod.IsStatic
                || devProp.PropertyType != typeof(bool))
                return "G9252 Prefs.DevMode 属性缺失或极性异常";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9252 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9252 取不到 IL 字节";
            if (il.Length != 289)
                return "G9252 宿主方法体大小已漂移：" + il.Length + "（实际基线 289），请回实际版本重算锚点";

            int insnCount;
            List<MethodBase> calls;
            int condBranches;
            string err = Decode(targetMethod, out insnCount, out calls, out condBranches);
            if (err != null) return "G9252 " + err;
            if (insnCount != 86)
                return "G9252 宿主指令数已漂移：" + insnCount + "（实际基线 86）";
            if (condBranches != 1)
                return "G9252 状态二分条件分支数已变：" + condBranches + "（实际基线 1）";

            int rateCalls = 0;
            int stateReads = 0;
            int propsReads = 0;
            int percentCalls = 0;
            int translateCalls = 0;
            int appendLineCalls = 0;
            int appendCalls = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodBase c = calls[i];
                if (c == null) continue;
                string n = c.Name;
                if (n == "GetChangeRatePerDay") rateCalls++;
                else if (n == "get_State") stateReads++;
                else if (n == "get_Props") propsReads++;
                else if (n == "ToStringPercent") percentCalls++;
                else if (n == "Translate") translateCalls++;
                else if (n == "AppendLine") appendLineCalls++;
                else if (n == "Append") appendCalls++;
            }
            if (rateCalls != 1 || stateReads != 1 || propsReads != 1)
                return "G9252 输入读取点数量已变（变化率 " + rateCalls + " / State " + stateReads + " / Props " + propsReads + "）";
            if (percentCalls != 2 || translateCalls != 4)
                return "G9252 格式化与翻译调用数已变（百分比 " + percentCalls + " / 翻译 " + translateCalls + "）";
            if (appendLineCalls != 1 || appendCalls != 2)
                return "G9252 追加点数量已变（AppendLine " + appendLineCalls + " / Append " + appendCalls + "）";

            // 安装形态：两个补丁方法都必须自带目标特性，否则框架会抛 Patching exception in method null
            MethodInfo pre = typeof(G9252).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9252 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4
                || pp[0].ParameterType != typeof(ActivityWorker)
                || pp[1].ParameterType != typeof(ThingWithComps)
                || pp[2].ParameterType != typeof(StringBuilder)
                || pp[3].ParameterType != typeof(Entry).MakeByRefType())
                return "G9252 Prefix 形参异常：须为 (ActivityWorker, ThingWithComps, StringBuilder, ref Entry)";
            if (pp[1].Name != "thing" || pp[2].Name != "sb")
                return "G9252 Prefix 形参名须与宿主逐字一致（thing/sb），否则补丁静默挂不上";
            MethodInfo post = typeof(G9252).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9252 Postfix 方法签名异常";
            ParameterInfo[] qp = post.GetParameters();
            if (qp.Length != 3
                || qp[0].ParameterType != typeof(ActivityWorker)
                || qp[1].ParameterType != typeof(StringBuilder)
                || qp[2].ParameterType != typeof(Entry))
                return "G9252 Postfix 形参异常：须为 (ActivityWorker, StringBuilder, Entry)";
            if (pre.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || pre.GetCustomAttributes(typeof(HarmonyPrefix), true).Length == 0)
                return "G9252 安装形态异常：Prefix 缺 [HarmonyPatch] 目标或 [HarmonyPrefix]";
            if (post.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || post.GetCustomAttributes(typeof(HarmonyPostfix), true).Length == 0)
                return "G9252 安装形态异常：Postfix 缺 [HarmonyPatch] 目标或 [HarmonyPostfix]";

            return null;
        }

        public static string Report()
        {
            return "G9252 hits=" + hits + " misses=" + misses + " stores=" + stores + " fallbacks=" + faults;
        }
    }
}
