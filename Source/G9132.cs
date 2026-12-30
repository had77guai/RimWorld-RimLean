// ============================================================================
// G9132 · 扫描仪剩余时间标签的跨帧缓存


// 做法：严格有界缓存 + 版本戳记忆化（Prefix 版本戳短路 + Postfix 刷新缓存）；
//         ⑥ 帧预算与只读/惰性构造（译文只在重建时取）；⑦ 局部内存精简（重建时直写缓存、命中零分配）
//






//   IL 结构（逐条，与 Code size 81 自洽）：




























//   ⇒ 每次取值都新建插值处理器、Translate 一次标题、调一次 ToStringTicksToPeriod（内部再 Translate + 多次数字格式化），
//     最后 ToStringAndClear 拼出最终串（真实托管分配，且随基类 CachedAlert 被每帧取值）。
//

//   QuestPart_ScannerDurationRemainingAlert::get_AlertLabel()

//
//   Verse.GenTicks::get_TicksGame


//       get








//











































































//
// 【严格等价性（6 维）】

//   像素渲染：标签文本不变（同一串），无颜色/富文本差异。
//   RNG：无随机数。线程时序：只在主线程 UI 取值，无锁、无线程切换、无异步。

//     （有界：每实例至多一份，不随帧数增长）。存档序列化：不参与，一个宿主字段都不写（endTick 只读）。
//
// 【失效源（任一变即回退原生重建，写面完备清单）】
//   ① endTick（任务字段，QuestPart_ScannerDurationRemainingAlert::Notify_QuestSignalReceived 写入）；
//   ② GenTicks.TicksGame 流逝 —— 显示串只在跨显示阶跃时变化：缓存区间取「剩余 Ticks 的同一显示阶跃」，
//      下界由真实 ToStringTicksToPeriod 向下指数探测实测得出（不硬编码秒数、不按固定 Tick 降频跳过显示跳变）；
//   ③ LanguageDatabase.activeLanguage / defaultLanguage 引用、Prefs.DevMode（Translate 的全部决定源，见上方摘录）。
//
// 【安全阀】
//   Prefix 全程 try/catch，任何异常 return true 交还原生执行；Postfix 失败只记计数不改标签。
//   影子校验：每 64 次命中放行一次原生执行，逐字比对缓存串与原版串，不等即自禁用（此后永不再命中）。
//   探测上限 ProbeLimit 防病态长搜；探测函数不可用时保底「同一 TicksGame 帧内复用」（区间退化为单点）。
//
// ---- 静态反射与惰性初始化自检（逐条核对）------------------------------------
//   反射静态极性：本模块无 GetValue(null)/SetValue(null) 形态（不用 PropertyInfo.GetValue）；
//     endTick 走 AccessTools.FieldRefAccess，且 Validate() 显式断言 endTickField.IsStatic == false、FieldType == int；
//     GenDate.ToStringTicksToPeriod 与 GenTicks.get_TicksGame 均断言 IsStatic == true 之后才使用。
//     无 typeof(Find) 反射、无小写字段名陷阱。
//   惰性初始化：无静态构造函数；所有静态字段默认 null，无任何静态字段初始化器读取
//     Find.* / DefDatabase / Current.Game；cache、periodArgs、FieldRef 句柄全部在 Resolve() 中按需创建。
// ============================================================================
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9132", "扫描仪剩余时间标签的跨帧缓存", 2, HostGen.V17)]
    public static class G9132
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（555）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 552;

        public const string ContractId = "G9132.QuestGen.ScannerDurationAlertLabel.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.QuestGen.QuestPart_ScannerDurationRemainingAlert::get_AlertLabel@0x0600DAC0。" +
            "原版每次取值都新建 DefaultInterpolatedStringHandler、Translate 一次标题、调一次 GenDate.ToStringTicksToPeriod" +
            "（内部再 Translate + 多次数字格式化）、最后 ToStringAndClear 拼接，而基类 CachedAlert 每次访问都会取一次标签。" +
            "本模块用 ConditionalWeakTable 按实例缓存上一次原生结果串，键为（endTick、剩余 Ticks 所在显示阶跃区间、" +
            "activeLanguage 引用、defaultLanguage 引用、DevMode）：区间下界由真实 ToStringTicksToPeriod 向下指数探测实测得出，" +
            "区间内该函数取值恒定 ⇒ 标签逐字不变；任一分量变化即回退原生重建并刷新缓存。" +
            "严格等价依据：命中串就是原生串本身且不可变，阶跃边界取自真实函数而非硬编码秒数。" +
            "安全阀：Prefix try/catch 后 return true；每 64 次命中抽样一次与原版串比对，不等即自禁用。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static MethodInfo ticksGameMethod;
        private static MethodInfo toStringTicksToPeriodMethod;
        private static FieldInfo endTickField;
        private static AccessTools.FieldRef<QuestPart_ScannerDurationRemainingAlert, int> endTickRef;
        private static object[] periodArgs;

        // 1:1 随 QuestPart 实例存活：键弱引用、值随实例回收（有界，每实例至多一份）。
        private static ConditionalWeakTable<QuestPart_ScannerDurationRemainingAlert, CachedState> cache;

        private const int ProbeLimit = 1048576;
        private const int SampleMask = 63;
        private const int StateMiss = 0;
        private const int StateHit = 1;
        private const int StateSample = 2;

        private static bool resolved;
        private static bool selfDisabled;
        private static long hits;
        private static long misses;
        private static long writes;
        private static long samples;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public string Label;
            public int EndTick;
            public int PlateauLo;
            public int PlateauHi;
            public object Language;
            public object DefaultLanguage;
            public bool DevMode;
            public bool Primed;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cache = new ConditionalWeakTable<QuestPart_ScannerDurationRemainingAlert, CachedState>();
                targetMethod = AccessTools.Method(typeof(QuestPart_ScannerDurationRemainingAlert), "get_AlertLabel");
                endTickField = AccessTools.Field(typeof(QuestPart_ScannerDurationRemainingAlert), "endTick");
                if (endTickField != null && !endTickField.IsStatic)
                {
                    endTickRef = AccessTools.FieldRefAccess<QuestPart_ScannerDurationRemainingAlert, int>("endTick");
                }
                ticksGameMethod = AccessTools.Method(typeof(GenTicks), "get_TicksGame");
                toStringTicksToPeriodMethod = AccessTools.Method(typeof(RimWorld.GenDate), "ToStringTicksToPeriod",
                    new Type[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
                if (toStringTicksToPeriodMethod != null && toStringTicksToPeriodMethod.IsStatic)
                {
                    
                    periodArgs = new object[] { 0, true, false, true, true, false };
                }
                prefixMethod = typeof(G9132).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9132).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9132", e);
                // 解析失败保持为空，由 Validate() 逐条报出原因（fail-closed）。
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
            if (harmony == null || targetMethod == null || prefixMethod == null || postfixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: new HarmonyMethod(postfixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9132 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9132 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9132 目标方法为静态，与实例方法设计不符";
            if (targetMethod.ReturnType != typeof(string))
                return "G9132 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9132 目标方法形参数不为 0";
            if (targetMethod.DeclaringType != typeof(QuestPart_ScannerDurationRemainingAlert))
                return "G9132 目标方法宿主类型不符";
            if (endTickField == null || endTickField.IsStatic || endTickField.FieldType != typeof(int))
                return "G9132 endTick 字段锚点异常（须为 int 实例字段）";
            if (endTickRef == null)
                return "G9132 endTick 字段快路径句柄未建立";
            if (ticksGameMethod == null || !ticksGameMethod.IsStatic)
                return "G9132 GenTicks.get_TicksGame 解析失败";
            if (toStringTicksToPeriodMethod == null || !toStringTicksToPeriodMethod.IsStatic || periodArgs == null)
                return "G9132 GenDate.ToStringTicksToPeriod 解析失败";
            if (toStringTicksToPeriodMethod.GetParameters().Length != 6)
                return "G9132 ToStringTicksToPeriod 重载形参数不为 6";
            if (prefixMethod == null || postfixMethod == null)
                return "G9132 补丁方法签名异常";

            
            byte[] il = null;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body != null) il = body.GetILAsByteArray();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9132", e);
                il = null;
            }
            if (il == null)
                return "G9132 目标方法 IL 不可读";
            int seenEndTick = CountCallSites(il, 0x7B, endTickField.MetadataToken);
            int seenTicksGame = CountCallSites(il, 0x28, ticksGameMethod.MetadataToken);
            int seenPeriod = CountCallSites(il, 0x28, toStringTicksToPeriodMethod.MetadataToken);
            if (seenEndTick != 1)
                return "G9132 目标方法 endTick 取值点数异常（" + seenEndTick + "，期望 1）";
            if (seenTicksGame != 1)
                return "G9132 目标方法 TicksGame 读取点数异常（" + seenTicksGame + "，期望 1）";
            if (seenPeriod != 1)
                return "G9132 目标方法 ToStringTicksToPeriod 调用点数异常（" + seenPeriod + "，期望 1）";
            return null;
        }

        // 实例方法：必须用 __instance；__state 把「命中 / 未命中 / 抽样」三态传给 Postfix。
        private static bool Prefix(QuestPart_ScannerDurationRemainingAlert __instance, ref string __result, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = StateMiss;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (selfDisabled || cache == null || __instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedState st;
                if (!cache.TryGetValue(__instance, out st) || st == null || !st.Primed) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int endTick = endTickRef(__instance);
                int remaining = endTick - GenTicks.TicksGame;
                if (remaining < 0) remaining = 0;
                if (st.EndTick != endTick
                    || remaining < st.PlateauLo || remaining > st.PlateauHi
                    || !ReferenceEquals(st.Language, LanguageDatabase.activeLanguage)
                    || !ReferenceEquals(st.DefaultLanguage, LanguageDatabase.defaultLanguage)
                    || st.DevMode != Prefs.DevMode)
                {
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                hits++;
                if ((hits & SampleMask) == 0)
                {
                    // 影子校验：每 64 次命中放行一次原生执行，Postfix 逐字比对。
                    __state = StateSample;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                __result = st.Label;
                __state = StateHit;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9132", e);
                guardedFallbacks++;
                __state = StateMiss;
                return true;
            }
        }

        private static void Postfix(QuestPart_ScannerDurationRemainingAlert __instance, ref string __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || __state == StateHit || State == null || !State.Active) return; // 命中或原体未跑：一个字都不写
            try
            {
                if (cache == null || __instance == null) return;
                CachedState st;
                bool has = cache.TryGetValue(__instance, out st) && st != null;
                if (__state == StateSample && has && st.Primed)
                {
                    samples++;
                    if (!string.Equals(st.Label, __result, StringComparison.Ordinal))
                    {
                        // 影子校验不符 ⇒ 缓存判据已失效：自禁用、永不再命中（只记计数，不改标签）。
                        selfDisabled = true;
                        st.Primed = false;
                        return;
                    }
                }
                if (__result == null) return;
                int endTick = endTickRef(__instance);
                int remaining = endTick - GenTicks.TicksGame;
                if (remaining < 0) remaining = 0;
                if (!has)
                {
                    st = new CachedState();
                    cache.Add(__instance, st);
                }
                st.Label = __result;
                st.EndTick = endTick;
                st.PlateauHi = remaining;
                st.PlateauLo = ComputePlateauLo(remaining);
                st.Language = LanguageDatabase.activeLanguage;
                st.DefaultLanguage = LanguageDatabase.defaultLanguage;
                st.DevMode = Prefs.DevMode;
                st.Primed = true;
                writes++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9132", e);
                guardedFallbacks++;
            }
        }

        // 用真实 ToStringTicksToPeriod 向下指数探测显示阶跃的下界：只采信实测相等的点，
        // 不硬编码任何秒/分/小时常数（宿主改了分段也自动跟上）。
        private static int ComputePlateauLo(int remaining)
        {
            if (toStringTicksToPeriodMethod == null || periodArgs == null) return remaining; // 保底：同一 TicksGame 帧内复用
            string at0 = ProbePeriod(remaining);
            if (at0 == null) return remaining;
            int lo = remaining;
            int d = 1;
            while (d <= ProbeLimit && remaining - d >= 0)
            {
                string at = ProbePeriod(remaining - d);
                if (at == null || !string.Equals(at, at0, StringComparison.Ordinal)) break;
                lo = remaining - d;
                d += d;
            }
            return lo;
        }

        private static string ProbePeriod(int ticks)
        {
            object[] args = periodArgs;
            if (toStringTicksToPeriodMethod == null || args == null) return null;
            args[0] = ticks; // 仅在重建时装箱一个小整数，不在命中路径上
            return toStringTicksToPeriodMethod.Invoke(null, args) as string;
        }

        private static int CountCallSites(byte[] il, byte opcode, int token)
        {
            int count = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != opcode) continue;
                if (il[i + 1] == (byte)(token & 0xFF)
                    && il[i + 2] == (byte)((token >> 8) & 0xFF)
                    && il[i + 3] == (byte)((token >> 16) & 0xFF)
                    && il[i + 4] == (byte)((token >> 24) & 0xFF))
                {
                    count++;
                }
            }
            return count;
        }

        public static string Report()
        {
            return "G9132 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " samples=" + samples + " fallbacks=" + guardedFallbacks
                + " selfDisabled=" + selfDisabled + " active=" + (State != null && State.Active);
        }
    }
}
