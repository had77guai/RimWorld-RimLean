using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    //   当前程序集实测（预检）：253B / 68 条指令 / 实例构造 / 异常区 0；方法内 6 处
    
    
    //   ProcessInput 里也出现，故锚点不能只认 key：必须认「三连序列 + 已知 key 全集恰覆盖」，
    //   这就是下面 KnownKeys 与自校准计数加窄的原因。
    [LeanModule("G9273", "神经超充自动模式命令译文缓存", 3, HostGen.V17)]
    public static class G9273
    {
        public static ModuleState State;
        // ★ 模块探针：Slot=721，四槽打点见 GetCachedString（transpiler 改写调用的运行时助手）（受 Probe.S2SlotsReady 门控）。
        private const int Slot = 721;
        public const string ContractId = "G9273.StageC.AutoUseTranslateCache.v1";
        public const string ContractDescription =
            "靶 RimWorld.Command_SetNeuralSuperchargerAutoUse::.ctor(CompNeuralSupercharger)@0x06006362：Transpiler 将方法内 6 处 ldstr(已知 key)+call Translator.Translate(string)+call TaggedString.op_Implicit(TaggedString) 改为 ldstr+call GetCachedString(string)，栈效果不变（净产出 1 个 string 写入 defaultLabel/defaultDesc），消除每次构造的 6 次 Translate 查表与 6 次隐式转换分配；缓存仅存已知 6 key 的 string 结果，按 LanguageDatabase.activeLanguage 引用身份+Prefs.DevMode 失效整表重建。\n" +
            "覆盖边界（部分覆盖，逐字写明）：default 分支的 DefaultInterpolatedStringHandler 插值错误日志、icon 取用、comp/autoUseMode 读取与全部字段赋值保持原生，不在本包消除范围；同一 LoadedLanguage 实例原地重载（不经 activeLanguage 引用变更）时缓存不自动失效。\n" +
            "安全阀：Transpiler 锚点自校准不符（三连须恰覆盖已知 key 全集、同一 key 不重复、流内 Translate 调用总数与三连数相等）或任一异常，即整表返回原指令 fail-open 回落原生；安装形态为 Install(Harmony) 手动 Patch 本 .ctor（不用类处理器扫描），挂载实效须以主控探针实测 .ctor Transpiler 为准，本契约不声称探针已过。";

        private static MethodBase targetCtor;
        private static MethodInfo translateMethod;
        private static MethodInfo implicitMethod;
        private static MethodInfo getterMethod;
        private static FieldInfo fActiveLanguage;
        private static bool resolved;

        private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(6);
        private static object cacheLangStamp;
        private static bool cacheDevStamp;
        private static bool cacheStampValid;
        private static long cacheHits;
        private static long cacheMisses;
        private static long transpiles;
        private static long rewrites;
        private static long bails;

        // 设计 key 全集（3 mode x label/desc）：既是缓存白名单，也是 Transpiler 自校准的期望来源。
        // 单个 key 过宽（ProcessInput 亦含 label key），故须三连序列 + 本全集恰覆盖才改写。
        private static readonly HashSet<string> KnownKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "CommandNeuralSuperchargerNoAutoUse",
            "CommandNeuralSuperchargerNoAutoUseDescription",
            "CommandNeuralSuperchargerAutoUseWithDesire",
            "CommandNeuralSuperchargerAutoUseWithDesireDescription",
            "CommandNeuralSuperchargerAutoForEveryone",
            "CommandNeuralSuperchargerAutoForEveryoneDescription"
        };

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetCtor = AccessTools.Constructor(typeof(Command_SetNeuralSuperchargerAutoUse), new[] { typeof(CompNeuralSupercharger) });
            translateMethod = AccessTools.Method(typeof(Translator), "Translate", new[] { typeof(string) });
            implicitMethod = AccessTools.Method(typeof(TaggedString), "op_Implicit", new[] { typeof(TaggedString) });
            getterMethod = typeof(G9273).GetMethod("GetCachedString", BindingFlags.Static | BindingFlags.NonPublic);
            fActiveLanguage = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetCtor != null ? new MethodBase[] { targetCtor } : new MethodBase[0];
        }

        // 安装形态选自带 Install(Harmony) 手动 Patch：靶为 .ctor 且由 AccessTools 运行期解析，
        // 手工 harmony.Patch(..., transpiler:...) 不依赖类处理器对 .ctor 的扫描（与 G9009 的 Install+Patch 同形）；
        // 故不带 [HarmonyPatch]/[HarmonyTranspiler] 目标特性，避免无目标扫描的 method-null 异常。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetCtor == null) return;
            MethodInfo tr = typeof(G9273).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (tr == null) return;
            harmony.Patch(targetCtor, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9273 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetCtor == null)
                return "G9273 目标 .ctor(CompNeuralSupercharger) 缺失";
            if (targetCtor.IsStatic)
                return "G9273 目标应为实例构造（当前程序集 mdStatic=False）";
            ConstructorInfo ci = targetCtor as ConstructorInfo;
            if (ci == null)
                return "G9273 目标不是 ConstructorInfo";
            ParameterInfo[] ps = ci.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(CompNeuralSupercharger))
                return "G9273 目标 .ctor 形参应恰为单个 CompNeuralSupercharger";
            if (translateMethod == null || implicitMethod == null || getterMethod == null)
                return "G9273 Translate/op_Implicit/缓存getter 解析缺失";
            if (!translateMethod.IsStatic || !implicitMethod.IsStatic)
                return "G9273 Translate/op_Implicit 应为静态方法（当前程序集实测 True）";
            if (translateMethod.ReturnType != typeof(TaggedString))
                return "G9273 Translate 返回类型应为 TaggedString，实为 " + translateMethod.ReturnType;
            ParameterInfo[] ips = implicitMethod.GetParameters();
            if (ips.Length != 1 || ips[0].ParameterType != typeof(TaggedString) || implicitMethod.ReturnType != typeof(string))
                return "G9273 op_Implicit 签名应为 string(TaggedString)";
            if (!getterMethod.IsStatic || getterMethod.ReturnType != typeof(string))
                return "G9273 GetCachedString 应为静态 string 方法";
            ParameterInfo[] gps = getterMethod.GetParameters();
            if (gps.Length != 1 || gps[0].ParameterType != typeof(string))
                return "G9273 GetCachedString 形参应恰为单个 string";
            if (fActiveLanguage == null || !fActiveLanguage.IsStatic)
                return "G9273 LanguageDatabase.activeLanguage 缺失或非静态";
            MethodInfo mt = typeof(G9273).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (mt == null || mt.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9273 Transpiler 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9273 transpiles=" + transpiles + " rewrites=" + rewrites + " bails=" + bails
                 + " cacheHits=" + cacheHits + " cacheMisses=" + cacheMisses + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        
        
        // 仅在 activeLanguage 引用或 DevMode 变化时整表重建；字段缺失或未知 key 时禁用缓存直通，保证等价。
        private static string GetCachedString(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (fActiveLanguage == null || key == null || !KnownKeys.Contains(key))
                    { if (meter) ModuleProbe.Miss(Slot); return (string)key.Translate(); }
                // 缓存表与语言戳整体加锁（无锁 Dictionary 并发损坏修复）：戳检查、清表、读写须原子；
                // Translate 在锁内计算（Monitor 可重入），其异常出锁后由外层 catch 回落直通翻译。KnownKeys 初始化后只读，不入锁。
                lock (Cache)
                {
                    object lang = fActiveLanguage.GetValue(null);
                    bool dev = Prefs.DevMode;
                    if (!cacheStampValid || !object.ReferenceEquals(lang, cacheLangStamp) || dev != cacheDevStamp)
                    {
                        Cache.Clear();
                        cacheLangStamp = lang;
                        cacheDevStamp = dev;
                        cacheStampValid = true;
                    }
                    string hit;
                    if (Cache.TryGetValue(key, out hit)) { cacheHits++; if (meter) ModuleProbe.Hit(Slot); return hit; }
                    cacheMisses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    string val = (string)key.Translate();
                    Cache[key] = val;
                    return val;
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9273", e);
                return (string)key.Translate();
            }
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            transpiles++;
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (targetCtor == null || translateMethod == null || implicitMethod == null || getterMethod == null || fActiveLanguage == null)
                { bails++; return original; }

                // 自校准（先独立预数流内 Translate 总数，勿在主循环里数：三连推进会跳过其 Translate 条）：
                // 期望不写宿主历史常量，而由 KnownKeys 全集大小与流内实测总数现场推导。
                int translateCalls = 0;
                for (int j = 0; j < original.Count; j++)
                {
                    if (original[j].opcode == OpCodes.Call && translateMethod.Equals(original[j].operand)) translateCalls++;
                }

                List<CodeInstruction> list = new List<CodeInstruction>(original.Count);
                HashSet<string> seenKeys = new HashSet<string>(StringComparer.Ordinal);
                int triples = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ins = original[i];
                    string key = (ins.opcode == OpCodes.Ldstr) ? (ins.operand as string) : null;
                    bool isTriple = key != null && KnownKeys.Contains(key)
                        && i + 2 < original.Count
                        && original[i + 1].opcode == OpCodes.Call && translateMethod.Equals(original[i + 1].operand)
                        && original[i + 2].opcode == OpCodes.Call && implicitMethod.Equals(original[i + 2].operand);
                    if (!isTriple) { list.Add(ins); continue; }

                    triples++;
                    seenKeys.Add(key);
                    CodeInstruction call = new CodeInstruction(OpCodes.Call, getterMethod);
                    // 标签/异常块搬移：被删两条若带 labels/blocks，挂到替代 call 上（禁止 new Label）
                    call.labels.AddRange(original[i + 1].labels);
                    call.labels.AddRange(original[i + 2].labels);
                    call.blocks.AddRange(original[i + 1].blocks);
                    call.blocks.AddRange(original[i + 2].blocks);
                    list.Add(ins);
                    list.Add(call);
                    i += 2;
                }
                // 自校准判据：三连数 == 流内 Translate 总数 == 已知 key 全集大小，
                // 且见过的 key 集与 KnownKeys 全等（同一 key 重复则 triples>seen 数，必不等而回退）。
                if (triples != translateCalls || triples != KnownKeys.Count || seenKeys.Count != triples || !seenKeys.SetEquals(KnownKeys))
                {
                    bails++;
                    if (State != null) Gate.Block(State, "G9273.锚点自校准 triples=" + triples + " translateCalls=" + translateCalls + " seen=" + seenKeys.Count + "，要求三者相等且覆盖已知 key 全集");
                    return original;
                }
                rewrites++;
                return list;
            }
            catch (Exception e)
            {
                bails++;
                if (State != null) Gate.Block(State, "G9273.转译失败/" + Gate.Desc(e));
                return original;
            }
        }
    }
}
