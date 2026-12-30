using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // 宿主：RimWorld.CompStudiable::GetInspectStringExtraFor(Verse.Thing)
    
    //   方法体依次读 TryGetComp<CompStudiable>、DisplayStudyInfoOnInspectPane、EverStudiable()、
    //   ModsConfig.AnomalyActive、AnomalyKnowledge、KnowledgeCategory(.LabelCap)、TicksTilNextStudy、
    //   Props.knowledgeFactorOutdoors 与 parent.IsOutside()，末尾 Resolve() 返回不可变字符串或 null。
    // 形态：Prefix 命中即回缓存串（return false），Postfix 在未命中时把原生结果连同指纹存入弱表；
    //   任何异常一律 return true 回落原生执行（fail-open）。
    [LeanModule("G9267", "学识检视串缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G9267
    {
        public static ModuleState State;
        // 模块探针：Slot 为 manifest 行号(774)，四个计数槽的埋点见 Prefix（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 771;
        public const string ContractId = "G9267.comp-studiable-inspect-string.v1";
        public const string ContractDescription =
            "" +
            "Assembly-CSharp::RimWorld.CompStudiable::GetInspectStringExtraFor(Verse.Thing)@0x0600A4BF。\n" +
            "改什么（Prefix/Postfix 严格等价缓存）：" +
            "  每次调用先复算与原生输出逐字相关的全部输入指纹——组件存在性、DisplayStudyInfoOnInspectPane、" +
            "  EverStudiable、AnomalyActive、AnomalyKnowledge>0、KnowledgeCategory 引用与其 LabelCap 文本、" +
            "  TicksTilNextStudy 的显示串（<=0 与 >0 分界，>0 时用 ToStringTicksToPeriod 的结果串做桶）、" +
            "  Props.knowledgeFactorOutdoors、parent.IsOutside、当前活动语言。指纹与上次快照逐项相等时" +
            "  直接返回缓存的不可变字符串，跳过多次 Translate、TaggedString 拼接与 Resolve；任一项变化" +
            "  即回落原生重算并在 Postfix 更新快照。\n" +
            "行为严格等价的依据（逐维）：" +
            "  · 串逐字等价：命中只当指纹全等（字符串 Ordinal 比较、引用型按引用相等、浮点按值相等），" +
            "    指纹覆盖原生分支的每一个决定输出的读点；TicksTilNextStudy 用其显示串分桶，同一显示桶内" +
            "    原生输出必然相同，不同显示桶必然未命中。\n" +
            "  · 门控等价：组件缺失、DisplayStudyInfoOnInspectPane 为假、EverStudiable 为假三种情形原生" +
            "    返回 null，本模块在 Prefix 内以同一谓词直接回 null，与原生逐字一致。\n" +
            "  · 无副作用差异：指纹复算只读状态（EverStudiable 与 IsOutside 均为只读判定，" +
            "    DisplayStudyInfoOnInspectPane 经反射调原生 getter），不写回任何宿主状态；" +
            "    命中路径不触碰原生的静态 StringBuilder 高速缓存字段。\n" +
            "  · 异常路径：指纹复算或快照任一步抛异常 ⇒ catch 后 return true 交还原方法执行，" +
            "    模块未启用时 State 非活跃亦直接放行；缓存随 Thing 弱引用回收，不入存档。\n" +
            "覆盖边界：只缓存本方法返回的单条不可变字符串；不改动研究进度、知识类别定义、" +
            "  冷却计时与任何游戏状态。ON_DEMAND 检视触发，无阻塞门。";

        private static MethodBase targetMethod;
        private static MethodInfo displayGetter;
        private static MethodInfo everMethod;
        private static PropertyInfo knowledgeCategoryProp;
        private static PropertyInfo anomalyKnowledgeProp;
        private static PropertyInfo ticksTilNextStudyProp;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        private sealed class Fingerprint
        {
            public bool anomalyActive;
            public bool anomalyKnowledgePositive;
            public KnowledgeCategoryDef category;
            public string labelCap;
            public string ticksDisplay;
            public float knowledgeFactorOutdoors;
            public bool outside;
            public LoadedLanguage language;

            public bool SameAs(Fingerprint o)
            {
                if (o == null) return false;
                if (anomalyActive != o.anomalyActive) return false;
                if (anomalyKnowledgePositive != o.anomalyKnowledgePositive) return false;
                if (!object.ReferenceEquals(category, o.category)) return false;
                if (!string.Equals(labelCap, o.labelCap, StringComparison.Ordinal)) return false;
                if (!string.Equals(ticksDisplay, o.ticksDisplay, StringComparison.Ordinal)) return false;
                if (knowledgeFactorOutdoors != o.knowledgeFactorOutdoors) return false;
                if (outside != o.outside) return false;
                if (!object.ReferenceEquals(language, o.language)) return false;
                return true;
            }
        }

        private sealed class CacheEntry
        {
            public Fingerprint fp;
            public string result;
        }

        private static readonly ConditionalWeakTable<Thing, CacheEntry> Cache = new ConditionalWeakTable<Thing, CacheEntry>();
        private static readonly object CacheLock = new object();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(CompStudiable), "GetInspectStringExtraFor", new[] { typeof(Thing) });
            PropertyInfo dp = AccessTools.Property(typeof(CompStudiable), "DisplayStudyInfoOnInspectPane");
            if (dp != null) displayGetter = dp.GetGetMethod(true);
            everMethod = AccessTools.Method(typeof(CompStudiable), "EverStudiable", Type.EmptyTypes);
            knowledgeCategoryProp = AccessTools.Property(typeof(CompStudiable), "KnowledgeCategory");
            anomalyKnowledgeProp = AccessTools.Property(typeof(CompStudiable), "AnomalyKnowledge");
            ticksTilNextStudyProp = AccessTools.Property(typeof(CompStudiable), "TicksTilNextStudy");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法由 Resolve 在运行期解析，故显式手动挂载补丁，不依赖类处理器扫描。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9267).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(G9267).GetMethod("Postfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (prefix == null || postfix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9267 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9267 目标方法缺失";
            MethodInfo tm = targetMethod as MethodInfo;
            if (tm == null || !tm.IsStatic)
                return "G9267 目标方法静态极性不符（预期静态）";
            if (tm.ReturnType != typeof(string))
                return "G9267 目标方法返回类型不符（预期 string）";
            ParameterInfo[] ps = tm.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Thing) || ps[0].Name != "thing")
                return "G9267 目标方法形参不符（预期单个 Verse.Thing thing）";
            if (displayGetter == null || displayGetter.IsStatic)
                return "G9267 DisplayStudyInfoOnInspectPane getter 缺失或极性不符";
            if (everMethod == null || everMethod.IsStatic)
                return "G9267 EverStudiable() 缺失或极性不符";
            if (knowledgeCategoryProp == null || anomalyKnowledgeProp == null || ticksTilNextStudyProp == null)
                return "G9267 指纹所依赖的属性缺失";
            MethodInfo mPre = typeof(G9267).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo mPost = typeof(G9267).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null || mPost == null)
                return "G9267 Prefix/Postfix 方法签名异常";
            // 运行时自校准：目标方法体里调用 get_DisplayStudyInfoOnInspectPane 的次数必须恰为 1，
            // 该期望直接从方法体本身数出，不硬编码历史指令计数。Harmony 的 GetCurrentInstructions
            // 返回已解析的 MethodBase operand（非 int token）：按 operand 的 MethodBase 名称与 displayGetter 比对。
            
            
            int displayCalls = 0;
            try
            {
                List<CodeInstruction> insns = PatchProcessor.GetCurrentInstructions(targetMethod);
                foreach (CodeInstruction ci in insns)
                {
                    MethodBase mb = ci.operand as MethodBase;
                    if (mb != null && mb.Name == displayGetter.Name) displayCalls++;
                }
            }
            catch (Exception ex)
            {
                return "G9267 目标方法 IL 读取失败: " + ex.GetType().Name;
            }
            if (displayCalls != 1)
                return "G9267 目标方法 IL 漂移（DisplayStudyInfoOnInspectPane 调用次数=" + displayCalls + "，预期 1）";
            return null;
        }

        private static Fingerprint Capture(CompStudiable comp)
        {
            Fingerprint fp = new Fingerprint();
            fp.anomalyActive = ModsConfig.AnomalyActive;
            fp.anomalyKnowledgePositive = fp.anomalyActive && comp.AnomalyKnowledge > 0f;
            fp.category = comp.KnowledgeCategory;
            fp.labelCap = fp.category == null ? null : fp.category.LabelCap.ToString();
            int ticks = comp.TicksTilNextStudy;
            fp.ticksDisplay = ticks <= 0 ? "" : ticks.ToStringTicksToPeriod();
            fp.knowledgeFactorOutdoors = comp.Props.knowledgeFactorOutdoors;
            fp.outside = comp.parent.IsOutside();
            fp.language = LanguageDatabase.activeLanguage;
            return fp;
        }

        private static bool Prefix(Thing thing, ref string __result, out Fingerprint __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (thing == null) return true;
                CompStudiable comp = ThingCompUtility.TryGetComp<CompStudiable>(thing);
                if (comp == null)
                {
                    __result = null;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                bool display = (bool)displayGetter.Invoke(comp, null);
                if (!display)
                {
                    __result = null;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (!comp.EverStudiable())
                {
                    __result = null;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                Fingerprint fp = Capture(comp);
                if (fp == null) return true;
                CacheEntry entry = null;
                lock (CacheLock)
                {
                    if (!Cache.TryGetValue(thing, out entry)) entry = null;
                }
                if (entry != null && entry.fp != null && entry.fp.SameAs(fp))
                {
                    __result = entry.result;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __state = fp;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9267", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(Thing thing, string __result, Fingerprint __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == null || thing == null) return;
            try
            {
                lock (CacheLock)
                {
                    CacheEntry entry;
                    if (!Cache.TryGetValue(thing, out entry))
                    {
                        entry = new CacheEntry();
                        Cache.Add(thing, entry);
                    }
                    entry.fp = __state;
                    entry.result = __result;
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9267", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9267 hits=" + hits + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
