// ============================================================================
// G9241 · RimWorld.Alert_TimedRaidsArriving::GetLabel()

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-ALERT_LABEL_EXPLANATION_BUILD

// ============================================================================












//     即委托只分配一次，逐次成本是 MinBy 的委托调用 + 格式化 + 翻译，而非委托分配。
//
// 【改造 · 缓存】Prefix 造键查表 + 只读 Postfix 回填：
//   键 = (Alert 实例, MinBy 会选中的那个 TimedDetectionRaids 实例, 其 TicksLeftToSendRaids 原值, 语言实例)。
//   Prefix 用定长取最小循环（普通字段读，无 Func 委托、无迭代器）算出同一个最小值元素（并列取首个，与 MinBy 同序），

//   ⚠ 整体重写方法体、由本模块自拼标签串不采用：标签串要逐字复刻
//     Translate + ToStringTicksToPeriodVerbose 的调用序，写错即玩家可见错字，而记忆化已消除重复成本。
//
// 【严格等价性（6 维零差异）】
//   取值：命中值就是同一 (最小元素, 倒计时原值, 语言) 下原版上一次算出的字符串，逐字相同。
//   Rand：无（MinBy/格式化/翻译都不带随机）。线程：Gate.CanUse 保证主线程。
//   身份：键含 Alert 实例与最小元素引用，绝不跨实例复用。序列化：不触碰 Scribe。
//   异常：空列表时原版 MinBy 会抛 InvalidOperationException，本模块在 Prefix 里直接放行原体，
//         由原版抛出，异常类型与抛出点完全不变；Prefix/Postfix 内任何异常都放行并计数。
//   ⚠ 已登记边界：语言若在同一 LoadedLanguage 实例上原地重载，缓存不自动失效（与既有语言缓存模块一致）。
//

//   （同值必同档），且不必复制格式化语义去推档位，绝不会因推错档位返回过期标签。
//   ② 重建仍由原版完成、不用本模块循环替代 MinBy：循环只用于造键，
//   这样标签串永远是原版产物，等价性零风险；代价是未命中时多一次 O(n) 字段读（远小于 MinBy 的委托调用）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9241", "定时空袭告警标签按倒计时原值记忆化", 1, HostGen.V17)]
    public static class G9241
    {
        public static ModuleState State;
        private const int Slot = 881;

        public const string ContractId = "G9241.RimWorld.Alert_TimedRaidsArriving.GetLabel.memo.v1";

        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.Alert_TimedRaidsArriving::GetLabel@0x0600B740。"
            + "改什么：当前版本 IL 实读该方法每次调用都跑 MinBy(source, t=>t.TicksLeftToSendRaids)、再取该元素的倒计时、"
            + "格式化并 Translate 成标签串；这些在倒计时原值不变时全是重复，故按 "
            + "(Alert 实例, MinBy 会选中的元素引用, TicksLeftToSendRaids 原值, 语言实例) 记忆化。"
            + "命中即交出上次原版算出的字符串并跳过原体；未命中放行原体，由只读 Postfix 回填。"
            + "安全阀：Validate 核对宿主代际、方法形态（实例/零参/返回 string）、列表字段与倒计时属性形态、"
            + "格式化方法存在性、Prefix/Postfix 形参绑定与 IL 长度 75；空列表交还原版以保持其异常语义；"
            + "运行期任何异常一律放行原体并计数。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static FieldInfo listField;
        private static MethodInfo ticksGetter;
        private static string resolveError;
        private static bool resolved;

        private sealed class Entry
        {
            public TimedDetectionRaids Best;
            public int Ticks;
            public object Lang;
            public string Label;
            public bool Has;
        }

        // 键为 Alert 实例弱引用：告警卸载或重建后条目随键一并回收。
        private static readonly ConditionalWeakTable<Alert_TimedRaidsArriving, Entry> Cache =
            new ConditionalWeakTable<Alert_TimedRaidsArriving, Entry>();

        
        // 改由 Harmony __state 按调用传递 (best 对象, ticks, lang)，每层调用各持一份，不再有共享槽位。
        private sealed class PendingState
        {
            public TimedDetectionRaids Best;
            public int Ticks;
            public object Lang;
        }

        private static long calls;
        private static long hits;
        private static long misses;
        private static long faults;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Alert_TimedRaidsArriving), "GetLabel", Type.EmptyTypes);
                prefixMethod = typeof(G9241).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9241).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
                listField = AccessTools.Field(typeof(Alert_TimedRaidsArriving), "timedRaidsArrivingSoon");
                PropertyInfo pi = typeof(TimedDetectionRaids).GetProperty("TicksLeftToSendRaids",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                ticksGetter = pi == null ? null : pi.GetGetMethod(true);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：靶在运行期解析，本类不带 [HarmonyPatch] 目标特性，
        //   属性驱动路径会抛 HarmonyException「Patching exception in method null」⇒ 必须显式提供。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: postfixMethod == null ? null : new HarmonyMethod(postfixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9241 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9241 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9241 目标方法缺失 Alert_TimedRaidsArriving::GetLabel()";
            if (targetMethod.IsStatic) return "G9241 目标方法必须是实例方法（当前版本 STATIC=False，绑定形态会整体错位）";
            if (targetMethod.GetParameters().Length != 0) return "G9241 目标方法应为零参：" + targetMethod.GetParameters().Length;
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9241 目标方法不是 MethodInfo";
            if (mi.ReturnType != typeof(string)) return "G9241 目标返回类型不符：" + mi.ReturnType;
            if (listField == null) return "G9241 字段缺失：timedRaidsArrivingSoon";
            if (listField.IsStatic) return "G9241 timedRaidsArrivingSoon 必须是实例字段";
            if (listField.FieldType != typeof(List<TimedDetectionRaids>))
                return "G9241 timedRaidsArrivingSoon 类型不符：" + listField.FieldType;
            if (ticksGetter == null) return "G9241 属性缺失：TimedDetectionRaids::TicksLeftToSendRaids";
            if (ticksGetter.IsStatic) return "G9241 TicksLeftToSendRaids 必须是实例成员";
            if (ticksGetter.ReturnType != typeof(int)) return "G9241 TicksLeftToSendRaids 返回类型不符：" + ticksGetter.ReturnType;
            if (ticksGetter.GetParameters().Length != 0) return "G9241 TicksLeftToSendRaids 应为零参属性";
            MethodInfo fmt = typeof(GenDate).GetMethod("ToStringTicksToPeriodVerbose",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new[] { typeof(int), typeof(bool), typeof(bool) }, null);
            if (fmt == null) return "G9241 格式化锚点缺失：GenDate::ToStringTicksToPeriodVerbose(int,bool,bool)";
            if (prefixMethod == null) return "G9241 Prefix 方法缺失";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9241 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            if (pp.Length != 3) return "G9241 Prefix 形参个数异常：期望 3（含 __state），实得 " + pp.Length;
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(Alert_TimedRaidsArriving))
                return "G9241 Prefix 首参必须是 Alert_TimedRaidsArriving __instance";
            if (pp[1].Name != "__result" || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9241 Prefix 次参必须是 ref string __result";
            if (pp[2].Name != "__state" || pp[2].ParameterType != typeof(PendingState).MakeByRefType())
                return "G9241 Prefix 第三参必须是 out PendingState __state（逐调用传递快照，禁静态 pending 单槽）";
            if (postfixMethod == null) return "G9241 Postfix 方法缺失";
            ParameterInfo[] qp = postfixMethod.GetParameters();
            if (qp.Length != 4) return "G9241 Postfix 形参个数异常：期望 4（含 __state 与 __runOriginal），实得 " + qp.Length;
            if (qp[0].Name != "__instance" || qp[0].ParameterType != typeof(Alert_TimedRaidsArriving))
                return "G9241 Postfix 首参必须是 Alert_TimedRaidsArriving __instance";
            if (qp[1].Name != "__result" || qp[1].ParameterType != typeof(string))
                return "G9241 Postfix 次参必须是 string __result";
            if (qp[2].Name != "__state" || qp[2].ParameterType != typeof(PendingState))
                return "G9241 Postfix 第三参必须是 PendingState __state（与 Prefix 的 out 形参同型）";
            if (qp[3].Name != "__runOriginal" || qp[3].ParameterType != typeof(bool))
                return "G9241 Postfix 第四参必须是 bool __runOriginal（命中短路）";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9241 目标 IL 读取失败：" + err;
            if (codeSize != 75) return "G9241 目标 IL 长度漂移：期望 75，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Alert_TimedRaidsArriving __instance, ref string __result, out PendingState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || listField == null || ticksGetter == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<TimedDetectionRaids> list = (List<TimedDetectionRaids>)listField.GetValue(__instance);
                // 空列表：原版 MinBy 会抛 InvalidOperationException，交还原体以保持异常类型与抛出点。
                if (list == null || list.Count == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 定长取最小：并列取首个，与 Enumerable.MinBy 的稳定选择同序。
                TimedDetectionRaids best = list[0];
                int bestTicks = best.TicksLeftToSendRaids;
                for (int i = 1; i < list.Count; i++)
                {
                    TimedDetectionRaids cur = list[i];
                    int t = cur.TicksLeftToSendRaids;
                    if (t < bestTicks) { best = cur; bestTicks = t; }
                }
                object lang = LanguageDatabase.activeLanguage;
                Entry e;
                if (Cache.TryGetValue(__instance, out e) && e.Has && e.Lang == lang
                    && ReferenceEquals(e.Best, best) && e.Ticks == bestTicks)
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = e.Label;
                    return false;
                }
                __state = new PendingState { Best = best, Ticks = bestTicks, Lang = lang };
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9241", e);
                faults++;
                __state = null;
                return true;
            }
        }

        // 只读 Postfix：只把原版刚算出的标签连同当时的键回填，从不改业务态、不写 __result。
        [HarmonyPostfix]
        private static void Postfix(Alert_TimedRaidsArriving __instance, string __result, PendingState __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == null) return;
            if (__instance == null) return;
            try
            {
                Entry e;
                if (!Cache.TryGetValue(__instance, out e))
                {
                    e = new Entry();
                    Cache.Add(__instance, e);
                }
                e.Best = __state.Best;
                e.Ticks = __state.Ticks;
                e.Lang = __state.Lang;
                e.Label = __result;
                e.Has = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9241", e);
                faults++;
            }
        }

        public static string Report()
        {
            return "G9241 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " active=" + (State != null && State.Active);
        }
    }
}
