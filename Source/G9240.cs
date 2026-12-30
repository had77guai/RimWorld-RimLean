// ============================================================================
// G9240 · RimWorld.Alert_NeedAnomalyProject::GetExplanation()

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : ON_DEMAND / VC-RH-ALERT_LABEL_EXPLANATION_BUILD

// ============================================================================







//            → ToStringAndClear() → StringBuilder::AppendLine

//            → "NeedAnomalyProjectDesc".Translate() / sb.ToString().TrimEndNewlines()
//              / "NeedAnomalyProjectDescAppended".Translate()

//   ⇒ 返回值只是「missingProjectCategories 的列表内容 + 语言」的函数；类目集不变时逐次重算完全可省。
//
// 【改造 · 缓存】Prefix 查表 + 只读 Postfix 回填：
//   键 = (Alert 实例, 类目序列逐元素引用, 语言实例)。命中直接交出上次原版算出的 TaggedString
//   并 return false 跳过原体；未命中一律放行原体，由 Postfix 回填「原版刚算出的那个值」。
//   ⚠ 整体重写循环体不采用：原体手感极重（插值句柄 + 三次 Translate + StringBuilder），
//     逐字复制语义的风险远大于收益，而列表内容在悬停期间几乎不变，记忆化已吃掉全部成本。
//
// 【严格等价性（6 维零差异）】
//   取值：命中值就是同一 (类目序列, 语言) 下原版上一次算出的返回值，逐字相同。
//   Rand：无（被调者全是不带随机的方法）。线程：Gate.CanUse 保证主线程。
//   身份：键含 Alert 实例与类目 Def 引用，绝不跨实例/跨类目复用。
//   序列化：不触碰 Scribe。异常：Prefix/Postfix 内任何异常都放行原体并计数，绝不吞掉。
//   ⚠ 已登记边界：语言若在同一 LoadedLanguage 实例上原地重载，缓存不会自动失效
//     （与既有语言缓存模块一致）；sb 是原体的私有中间缓冲，命中时不清空它，
//     但该字段只被本方法读写，不构成外部可观察差异。
//

//   DebugSettings / Prefs 任何成员，纳入只会多一个编译面与无谓 miss，故键里不含 DevMode。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9240", "异常知识项目告警说明按类目列表记忆化", 1, HostGen.V17)]
    public static class G9240
    {
        public static ModuleState State;
        private const int Slot = 553;

        public const string ContractId = "G9240.RimWorld.Alert_NeedAnomalyProject.GetExplanation.memo.v1";

        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.Alert_NeedAnomalyProject::GetExplanation@0x0600B7A4。"
            + "改什么：当前版本 IL 实读该方法每次调用都先 sb.Length=0，再逐类目新建插值句柄并 Translate/AppendLine，"
            + "末段再拼三处 Translate；返回值只是类目列表内容与语言的函数，故按 (Alert 实例, 类目序列逐元素引用, 语言实例) 记忆化。"
            + "命中即交出上次原版算出的 TaggedString 并跳过原体；未命中放行原体，由只读 Postfix 回填。"
            + "安全阀：Validate 核对宿主代际、方法形态（实例/零参/返回 TaggedString）、两个私有字段的类型与静态极性、"
            + "Prefix/Postfix 形参绑定与 IL 长度 ...；运行期任何异常一律放行原体并计数。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static FieldInfo missingCategoriesField;
        private static FieldInfo sbField;
        private static string resolveError;
        private static bool resolved;

        private sealed class Entry
        {
            public KnowledgeCategoryDef[] Cats;
            public object Lang;
            public TaggedString Result;
            public bool Has;
        }

        // 键为 Alert 实例弱引用：告警卸载或重建后条目随键一并回收，不会把旧实例吊住。
        private static readonly ConditionalWeakTable<Alert_NeedAnomalyProject, Entry> Cache =
            new ConditionalWeakTable<Alert_NeedAnomalyProject, Entry>();

        
        // 改由 Harmony __state 按调用传递 (cats 快照, lang)，每层调用各持一份，不再有共享槽位。
        private sealed class PendingState
        {
            public KnowledgeCategoryDef[] Cats;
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
                targetMethod = AccessTools.Method(typeof(Alert_NeedAnomalyProject), "GetExplanation", Type.EmptyTypes);
                prefixMethod = typeof(G9240).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9240).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
                missingCategoriesField = AccessTools.Field(typeof(Alert_NeedAnomalyProject), "missingProjectCategories");
                sbField = AccessTools.Field(typeof(Alert_NeedAnomalyProject), "sb");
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
            if (resolveError != null) return "G9240 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9240 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9240 目标方法缺失 Alert_NeedAnomalyProject::GetExplanation()";
            if (targetMethod.IsStatic) return "G9240 目标方法必须是实例方法（当前版本 STATIC=False，绑定形态会整体错位）";
            if (targetMethod.GetParameters().Length != 0) return "G9240 目标方法应为零参：" + targetMethod.GetParameters().Length;
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9240 目标方法不是 MethodInfo";
            if (mi.ReturnType != typeof(TaggedString)) return "G9240 目标返回类型不符：" + mi.ReturnType;
            if (missingCategoriesField == null) return "G9240 字段缺失：missingProjectCategories";
            if (missingCategoriesField.IsStatic) return "G9240 missingProjectCategories 必须是实例字段";
            if (missingCategoriesField.FieldType != typeof(List<KnowledgeCategoryDef>))
                return "G9240 missingProjectCategories 类型不符：" + missingCategoriesField.FieldType;
            if (sbField == null) return "G9240 字段缺失：sb";
            if (sbField.IsStatic) return "G9240 sb 必须是实例字段";
            if (sbField.FieldType != typeof(StringBuilder)) return "G9240 sb 类型不符：" + sbField.FieldType;
            if (prefixMethod == null) return "G9240 Prefix 方法缺失";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9240 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            if (pp.Length != 3) return "G9240 Prefix 形参个数异常：期望 3（含 __state），实得 " + pp.Length;
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(Alert_NeedAnomalyProject))
                return "G9240 Prefix 首参必须是 Alert_NeedAnomalyProject __instance";
            if (pp[1].Name != "__result" || pp[1].ParameterType != typeof(TaggedString).MakeByRefType())
                return "G9240 Prefix 次参必须是 ref TaggedString __result";
            if (pp[2].Name != "__state" || pp[2].ParameterType != typeof(PendingState).MakeByRefType())
                return "G9240 Prefix 第三参必须是 out PendingState __state（逐调用传递快照，禁静态 pending 单槽）";
            if (postfixMethod == null) return "G9240 Postfix 方法缺失";
            ParameterInfo[] qp = postfixMethod.GetParameters();
            if (qp.Length != 4) return "G9240 Postfix 形参个数异常：期望 4（含 __state 与 __runOriginal），实得 " + qp.Length;
            if (qp[0].Name != "__instance" || qp[0].ParameterType != typeof(Alert_NeedAnomalyProject))
                return "G9240 Postfix 首参必须是 Alert_NeedAnomalyProject __instance";
            if (qp[1].Name != "__result" || qp[1].ParameterType != typeof(TaggedString))
                return "G9240 Postfix 次参必须是 TaggedString __result";
            if (qp[2].Name != "__state" || qp[2].ParameterType != typeof(PendingState))
                return "G9240 Postfix 第三参必须是 PendingState __state（与 Prefix 的 out 形参同型）";
            if (qp[3].Name != "__runOriginal" || qp[3].ParameterType != typeof(bool))
                return "G9240 Postfix 第四参必须是 bool __runOriginal（命中短路）";
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9240 目标 IL 读取失败：" + err;
            if (codeSize != 234) return "G9240 目标 IL 长度漂移：期望 ...，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 逐元素引用比较：顺序敏感，元素增删改序都会判不等。
        private static bool SameCats(KnowledgeCategoryDef[] a, List<KnowledgeCategoryDef> b)
        {
            if (a == null) return b == null;
            if (b == null || a.Length != b.Count) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (!ReferenceEquals(a[i], b[i])) return false;
            }
            return true;
        }

        [HarmonyPrefix]
        private static bool Prefix(Alert_NeedAnomalyProject __instance, ref TaggedString __result, out PendingState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || missingCategoriesField == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<KnowledgeCategoryDef> cats = (List<KnowledgeCategoryDef>)missingCategoriesField.GetValue(__instance);
                object lang = LanguageDatabase.activeLanguage;
                Entry e;
                if (cats != null && Cache.TryGetValue(__instance, out e)
                    && e.Has && e.Lang == lang && SameCats(e.Cats, cats))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = e.Result;
                    return false;
                }
                __state = new PendingState { Cats = cats == null ? null : cats.ToArray(), Lang = lang };
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9240", e);
                faults++;
                __state = null;
                return true;
            }
        }

        // 只读 Postfix：只把原版刚算出的结果连同当时的键回填，从不改业务态、不写 __result。
        [HarmonyPostfix]
        private static void Postfix(Alert_NeedAnomalyProject __instance, TaggedString __result, PendingState __state, bool __runOriginal)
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
                e.Cats = __state.Cats;
                e.Lang = __state.Lang;
                e.Result = __result;
                e.Has = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9240", e);
                faults++;
            }
        }

        public static string Report()
        {
            return "G9240 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " active=" + (State != null && State.Active);
        }
    }
}
