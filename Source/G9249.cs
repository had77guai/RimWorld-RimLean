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
    // 目标：RimWorld.Building_ResearchBench::GetInspectString()
    
    // 做法：廉价状态指纹先短路（研究项目引用、进度/造价/百分比、项目标签、界面语言、开发模式）；
    //   指纹全等才取 base 原文二次确认，两者全等即回填缓存并跳过整个方法体。
    [LeanModule("G9249", "研究台检视文字按状态记忆化", 1, HostGen.V17), HarmonyPatch]
    public static class G9249
    {
        public static ModuleState State;
        private const int Slot = 767;
        public const string ContractId = "G9249.ResearchBenchInspectString.Memo.v1";
        public const string ContractDescription =
            "改什么：研究台每帧重算检视面板文字时，先比一组廉价状态指纹（当前研究项目引用、进度/造价/百分比、项目标签、界面语言、开发模式）；" +
            "指纹全等才取 base 原文做二次确认，两者全等即回填上次结果、跳过整个方法体。\n" +
            "好处：命中时省掉 base 之后的全部工作（两处插值处理器、四次翻译查表、多次字符串拼接、进度百分比格式化与成本属性求和）；" +
            "缓存按实例弱引用绑定、随对象回收，不跨存档保留。\n" +
            "代价：每个被检视过的研究台保留一条对象级缓存条目；研究进行中进度每 tick 变化，指纹必然失配 ⇒ 立即返回、不调 base，只有一次指纹计算的固定开销。\n" +
            "安全网：指纹只读状态、不写任何游戏状态；异常、成员解析失败或模块未启用一律回落原生执行；" +
            "项目切换、进度跨越、语言与开发模式变化都会失配重算，不会返回过期文字。";

        
        private const int ExpectedCodeSize = 320;
        private const int ExpectedInsnCount = 94;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static MethodInfo getProjectMi;
        private static MethodInfo getProgressApparentMi;
        private static MethodInfo getCostApparentMi;
        private static MethodInfo getProgressPercentMi;
        private static MethodInfo getLabelCapMi;
        private static Func<ResearchProjectDef, float> getProgressApparent;
        private static Func<ResearchProjectDef, float> getCostApparent;
        private static Func<ResearchProjectDef, float> getProgressPercent;
        
        private static Func<ResearchProjectDef, TaggedString> getLabelCap;
        private static Func<ThingWithComps, string> baseGetter;
        private static Dictionary<int, OpCode> opcodeMap;
        private static object[] projectArgs;
        private static bool resolved;
        private static string resolveFault;

        private static long hits;
        private static long certainMisses;
        private static long confirmMisses;
        private static long stores;
        private static long entries;
        private static long fallbacks;


        private static readonly ConditionalWeakTable<Building_ResearchBench, Entry> cache =
            new ConditionalWeakTable<Building_ResearchBench, Entry>();

        // 前缀 → 后缀的逐调用交接：Armed=false 表示本次命中短路或未交接，后缀必须立刻返回，
        // 不再读状态（Harmony 在前缀短路时仍会调用后缀，不设这道标志会把短路收益抵消掉）。
        private struct Pending
        {
            public Key K;
            public bool Armed;
        }

        private struct Key
        {
            public object project;
            public float progress;
            public float cost;
            public float percent;
            public string labelCap;
            public object lang;
            public bool dev;

            public bool SameAs(Key o)
            {
                return ReferenceEquals(project, o.project)
                       && progress == o.progress
                       && cost == o.cost
                       && percent == o.percent
                       && string.Equals(labelCap, o.labelCap)
                       && ReferenceEquals(lang, o.lang)
                       && dev == o.dev;
            }
        }

        private sealed class Entry
        {
            public Key key;
            public string baseText;
            public bool seenBase;
            public string text;
            public bool valid;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            opcodeMap = BuildOpcodeMap();
            projectArgs = new object[1];
            targetMethod = AccessTools.Method(typeof(Building_ResearchBench), "GetInspectString", Type.EmptyTypes);
            if (targetMethod == null)
            {
                resolveFault = "找不到 Building_ResearchBench::GetInspectString()";
                return;
            }
            getProgressApparentMi = AccessTools.PropertyGetter(typeof(ResearchProjectDef), "ProgressApparent");
            getCostApparentMi = AccessTools.PropertyGetter(typeof(ResearchProjectDef), "CostApparent");
            getProgressPercentMi = AccessTools.PropertyGetter(typeof(ResearchProjectDef), "ProgressPercent");
            getLabelCapMi = AccessTools.PropertyGetter(typeof(ResearchProjectDef), "LabelCap");

            
            int insnCount;
            List<MethodBase> calls;
            string err = Decode(targetMethod, out insnCount, out calls);
            if (err == null)
            {
                for (int i = 0; i < calls.Count; i++)
                {
                    MethodBase c = calls[i];
                    if (c == null) continue;
                    if (baseMethod == null && c.Name == "GetInspectString" && c.DeclaringType == typeof(ThingWithComps))
                        baseMethod = c as MethodInfo;
                    else if (getProjectMi == null && c.Name == "GetProject" && c.DeclaringType == typeof(ResearchManager))
                        getProjectMi = c as MethodInfo;
                }
            }
            if (baseMethod == null) resolveFault = "目标方法体内找不到 ThingWithComps::GetInspectString 的无虚调用";
            else if (getProjectMi == null) resolveFault = "目标方法体内找不到 ResearchManager::GetProject 调用";

            try
            {
                if (getProgressApparentMi != null)
                    getProgressApparent = (Func<ResearchProjectDef, float>)Delegate.CreateDelegate(typeof(Func<ResearchProjectDef, float>), getProgressApparentMi);
                if (getCostApparentMi != null)
                    getCostApparent = (Func<ResearchProjectDef, float>)Delegate.CreateDelegate(typeof(Func<ResearchProjectDef, float>), getCostApparentMi);
                if (getProgressPercentMi != null)
                    getProgressPercent = (Func<ResearchProjectDef, float>)Delegate.CreateDelegate(typeof(Func<ResearchProjectDef, float>), getProgressPercentMi);
                if (getLabelCapMi != null)
                    getLabelCap = (Func<ResearchProjectDef, TaggedString>)Delegate.CreateDelegate(typeof(Func<ResearchProjectDef, TaggedString>), getLabelCapMi);
                // base 串走非虚 Call：委托会虚分派回本补丁目标自身造成无限递归（同 G9246/G9247 范式）。
                if (baseMethod != null && baseMethod.IsVirtual)
                {
                    DynamicMethod dm = new DynamicMethod("G9249_BaseInspect", typeof(string),
                        new Type[] { typeof(ThingWithComps) }, typeof(G9249).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseMethod);
                    il.Emit(OpCodes.Ret);
                    baseGetter = (Func<ThingWithComps, string>)dm.CreateDelegate(typeof(Func<ThingWithComps, string>));
                }
            }
            catch (Exception ex)
            {
                resolveFault = "委托绑定失败：" + ex.GetType().Name;
            }
        }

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

        // 操作数宽度一律取自运行时权威 OpCodes 表的 OperandType，不手搓宽度表。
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

        private static string Decode(MethodBase m, out int insnCount, out List<MethodBase> calls)
        {
            insnCount = 0;
            calls = new List<MethodBase>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return "目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "取不到 IL 字节";
            Module module = m.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int b = il[pos];
                int key = b == 0xFE ? 0xFE00 | il[pos + 1] : b;
                OpCode op;
                if (!opcodeMap.TryGetValue(key, out op))
                    return "IL 偏移 " + pos + " 处遇到未知操作码 0x" + key.ToString("X");
                int size = op.Size;
                int operand = OperandSize(op.OperandType, il, pos + size);
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, pos + size);
                    try { calls.Add(module.ResolveMethod(token)); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9249", e); calls.Add(null); }
                }
                pos += size + operand;
                insnCount++;
            }
            return null;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9249 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9249 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(Building_ResearchBench)) return "G9249 目标方法不是本类型的重写";
            if (targetMethod.IsStatic) return "G9249 目标方法应为实例方法（实例方法须用 __instance 绑定）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(string)) return "G9249 目标方法返回类型异常";
            if (mi.GetParameters().Length != 0) return "G9249 目标方法应为无参";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9249 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9249 取不到 IL 字节";
            if (il.Length != ExpectedCodeSize)
                return "G9249 宿主方法体大小已漂移：" + il.Length + "（当前基线 " + ExpectedCodeSize + "），请对当前程序集重算锚点";

            int insnCount;
            List<MethodBase> calls;
            string err = Decode(targetMethod, out insnCount, out calls);
            if (err != null) return "G9249 " + err;
            if (insnCount != ExpectedInsnCount)
                return "G9249 宿主指令数已漂移：" + insnCount + "（当前基线 " + ExpectedInsnCount + "）";

            int baseCalls = 0;
            int projectCalls = 0;
            int translateCalls = 0;
            int concatCalls = 0;
            int progressReads = 0;
            int costReads = 0;
            int percentReads = 0;
            int labelReads = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodBase c = calls[i];
                if (c == null) continue;
                string n = c.Name;
                if (n == "GetInspectString") baseCalls++;
                else if (n == "GetProject") projectCalls++;
                else if (n == "Translate") translateCalls++;
                else if (n == "Concat") concatCalls++;
                else if (n == "get_ProgressApparent") progressReads++;
                else if (n == "get_CostApparent") costReads++;
                else if (n == "get_ProgressPercent") percentReads++;
                else if (n == "get_LabelCap") labelReads++;
            }
            if (baseCalls != 1) return "G9249 期望恰好 1 处 base.GetInspectString 调用，实得 " + baseCalls;
            if (projectCalls != 1) return "G9249 期望恰好 1 处取当前研究项目调用，实得 " + projectCalls;
            if (translateCalls < 2) return "G9249 未检出足够多的 Translate 调用，宿主语义已变";
            if (concatCalls < 2) return "G9249 未检出足够多的 Concat 调用，宿主语义已变";
            if (progressReads != 1 || costReads != 1 || percentReads != 1 || labelReads != 1)
                return "G9249 项目属性读取点数量已变（进度 " + progressReads + " / 造价 " + costReads + " / 百分比 " + percentReads + " / 标签 " + labelReads + "）";

            if (getProjectMi == null) return "G9249 当前研究项目取值器缺失";
            if (getProjectMi.ReturnType != typeof(ResearchProjectDef)) return "G9249 当前研究项目取值器返回类型已变：" + getProjectMi.ReturnType.Name;
            if (getProgressApparentMi == null || getProgressApparentMi.IsStatic) return "G9249 进度取值器缺失或不是实例成员";
            if (getCostApparentMi == null || getCostApparentMi.IsStatic) return "G9249 造价取值器缺失或不是实例成员";
            if (getProgressPercentMi == null || getProgressPercentMi.IsStatic) return "G9249 百分比取值器缺失或不是实例成员";
            if (getLabelCapMi == null || getLabelCapMi.IsStatic) return "G9249 标签取值器缺失或不是实例成员";
            if (getProgressApparentMi.ReturnType != typeof(float) || getCostApparentMi.ReturnType != typeof(float)
                || getProgressPercentMi.ReturnType != typeof(float))
                return "G9249 项目数值取值器返回类型已变（要求 float）";
            if (getLabelCapMi.ReturnType != typeof(TaggedString))
                return "G9249 标签取值器返回类型已变：" + getLabelCapMi.ReturnType.Name + "（基线 TaggedString）";
            if (getProgressApparent == null || getCostApparent == null || getProgressPercent == null || getLabelCap == null)
                return "G9249 属性取值委托未绑定";
            if (baseGetter == null) return "G9249 base 取值委托未绑定";
            if (resolveFault != null) return "G9249 " + resolveFault;

            MethodInfo mPre = typeof(G9249).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9249 Prefix 方法签名异常";
            MethodInfo mPost = typeof(G9249).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9249 Postfix 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9249 hits=" + hits + " certainMiss=" + certainMisses + " confirmMiss=" + confirmMisses
                   + " stores=" + stores + " entries=" + entries + " fallbacks=" + fallbacks;
        }

        [HarmonyPrefix]
        private static bool Prefix(Building_ResearchBench __instance, ref string __result, out Pending __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Pending);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (resolveFault != null || baseGetter == null || getProjectMi == null
                    || getProgressApparent == null || getCostApparent == null || getProgressPercent == null || getLabelCap == null)
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                ResearchManager rm = Find.ResearchManager;
                if (rm == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                ResearchProjectDef project = getProjectMi.Invoke(rm, projectArgs) as ResearchProjectDef;
                Key k = default(Key);
                k.project = project;
                if (project != null)
                {
                    k.progress = getProgressApparent(project);
                    k.cost = getCostApparent(project);
                    k.percent = getProgressPercent(project);
                    k.labelCap = (string)getLabelCap(project); // TaggedString → 原文，仅用于键相等比较
                }
                k.lang = LanguageDatabase.activeLanguage;
                k.dev = Prefs.DevMode;

                Entry e;
                if (!cache.TryGetValue(__instance, out e) || !e.valid) { certainMisses++; __state.K = k; __state.Armed = true; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!e.key.SameAs(k)) { certainMisses++; __state.K = k; __state.Armed = true; if (meter) ModuleProbe.Miss(Slot); return true; }
                string baseText = baseGetter(__instance);
                if (e.seenBase && string.Equals(e.baseText, baseText))
                {
                    __result = e.text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                e.baseText = baseText;
                e.seenBase = true;
                __state.K = k;
                __state.Armed = true;
                confirmMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9249", e);
                fallbacks++;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Building_ResearchBench __instance, string __result, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            
            // 命中短路（Armed=false）时 Harmony 仍会调本后缀 ⇒ 先看交接标志，未交接绝不写缓存。
            try
            {
                if (!__state.Armed) return;
                if (State == null || !State.Active) return;
                Entry e;
                if (!cache.TryGetValue(__instance, out e))
                {
                    e = new Entry();
                    cache.Add(__instance, e);
                    entries++;
                }
                if (!e.key.SameAs(__state.K))
                {
                    e.seenBase = false;
                    e.baseText = null;
                }
                e.key = __state.K;
                e.text = __result;
                e.valid = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9249", e);
                fallbacks++;
            }
        }
    }
}