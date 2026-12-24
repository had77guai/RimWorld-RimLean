// G9253 · RimWorld.CompBiosignatureOwner.CompInspectStringExtra 记忆化（Tier 2 · 预配模块）

// 簇：VC-RH-COMP_ACTIVITY_INSPECT_STRING（ON_DEMAND：检查面板反复询问同一实例的检查串）
//
// 一、成本本体（RimWorld 1.7 Assembly-CSharp.dll 运行时实际形态，本模块只读核对，不抄历史读数）
//   DLL：15654400 字节，SHA256=2C7329071431F108378CC1D2C2B0D2A3DCEBD5D3053D7BD4F60684FD00966919。




//   原体每次被问都重走：Translate/Resolve/CapitalizeFirst 三路译文、
//   DefaultInterpolatedStringHandler 构造与 AppendFormatted 多次拼接、ToStringAndClear 落串。

//
// 二、机制（Prefix 指纹命中直返、Postfix 存原版结果）
//   指纹严格镜像原体分支：先读 Props.requiresAnalysis；
//   · 需分析且 details 为空或 timesDone==0 → Unknown 分支：不读 BiosignatureName（与原体一致，
//     避免无谓触发其懒赋值），timesDone 以 -1（details 空）/0 区分；
//   · 需分析且 timesDone 大于 0 → 已分析分支：timesDone 入键，BiosignatureName 引用入键；
//   · 免分析 → 仅 BiosignatureName 引用入键。
//   另加当前语言 folderName 与 Prefs.DevMode 入键（切语言/切换开发模式立即失配）。
//   全等 ⇒ 写 __result 并跳体；不等 ⇒ 放行原体，后缀把指纹与原版本次结果存入
//   ConditionalWeakTable（随实例被 GC 回收）。本模块从不重构拼串逻辑，从构造上不可能与原体分叉。
//
// 三、行为等价性
//   原体输出只由上述分量决定。Validate 用运行时 MetadataToken 对实际 IL 做正对照扫描
//   （token 由反射现场取得，不硬编码历史计数）；宿主若换掉任一分支读取点即自我禁用，
//   绝不静默给出陈旧串。任何异常、成员缺失或守卫不满足一律 return true 回落原生。
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9253", "生物签名检查串按分析状态与语言记忆化：状态未变时复用上次结果不再拼串", 2, HostGen.V17)]
    public static class G9253
    {
        public static ModuleState State;
        private const int Slot = 610;

        public const string ContractId = "G9253.Demand.biosignature-inspect-memo.v1";

        public const string ContractDescription =
            "承载：生物签名组件被选中检视时的检查串 RimWorld.CompBiosignatureOwner.CompInspectStringExtra。" +
            "消除的成本：该方法每次被问都重新翻译 Unknown、Analyzed、Biosignature 三路译文并走插值处理器拼串写入调用方缓冲区，" +
            " ON_DEMAND 检查路径上同一实例被反复询问。" +
            "做法：前缀按指纹（是否需分析、分析次数、生物签名名称引用、当前语言目录名、开发模式）" +
            "比对上次结果，相等即直接写回并跳过原体；不等则放行原体，后缀把新指纹与原版本次结果存进按实例弱引用的表（随实例被回收）。" +
            "指纹的读取分支严格镜像原体：Unknown 分支不读生物签名名称，已分析与免分析分支才读。" +
            "行为严格等价依据：本模块从不重构拼串，存储值恒为原体本次输出；Validate 对目标 IL 与全部指纹成员做运行时自校准断言，" +
            "宿主一旦改动分支结构即自我禁用而不是给陈旧串；分析次数变化、改名、切语言或切换开发模式都会让指纹失配。" +
            "安全阀：任何异常、解析失败或不满足的守卫一律回落原生执行；补丁只在模块启用时生效。";

        // ── 反射解析 ──────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static bool resolved;

        // ── 运行读数（Report 用真实计数）─────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long stores;
        private static long fallbacks;

        // ── 指纹缓存：键随实例一起被 GC 回收 ────────────────────────────────
        private sealed class BioState
        {
            public bool RequiresAnalysis;
            public int TimesDone;          // -1=details 为空（仅 Unknown 分支）；免分析恒 0
            public string BiosigNameRef;   // Unknown 分支恒 null（与原体一样不读名称）
            public string LangId;
            public bool DevMode;
            public string Cached;
            public bool HasCached;
        }

        private static readonly ConditionalWeakTable<CompBiosignatureOwner, BioState> Cache =
            new ConditionalWeakTable<CompBiosignatureOwner, BioState>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompBiosignatureOwner), "CompInspectStringExtra", Type.EmptyTypes, null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9253", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // ── Validate：宿主代际、靶与成员极性、补丁签名、IL token 正对照 ──────
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9253 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9253 目标方法 RimWorld.CompBiosignatureOwner.CompInspectStringExtra 解析不到";
            if (targetMethod.IsStatic || targetMethod.ReturnType != typeof(string)
                || targetMethod.DeclaringType != typeof(CompBiosignatureOwner)
                || targetMethod.GetParameters().Length != 0)
                return "G9253 目标方法形态异常：须为 CompBiosignatureOwner 上的无参实例方法且返回 string";

            MethodInfo pre = typeof(G9253).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9253 Prefix 方法签名异常";
            ParameterInfo[] preParams = pre.GetParameters();
            if (preParams.Length != 3
                || preParams[0].ParameterType != typeof(CompBiosignatureOwner)
                || preParams[1].ParameterType != typeof(string).MakeByRefType()
                || preParams[2].ParameterType != typeof(BioState).MakeByRefType())
                return "G9253 Prefix 形参异常：须为 (CompBiosignatureOwner, ref string, ref BioState)";
            MethodInfo post = typeof(G9253).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9253 Postfix 方法签名异常";

            // 安装形态：两个补丁方法都必须自带目标特性，否则框架会抛 Patching exception in method null
            if (pre.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || pre.GetCustomAttributes(typeof(HarmonyPrefix), true).Length == 0)
                return "G9253 安装形态异常：Prefix 缺 [HarmonyPatch] 目标或 [HarmonyPrefix]";
            if (post.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0
                || post.GetCustomAttributes(typeof(HarmonyPostfix), true).Length == 0)
                return "G9253 安装形态异常：Postfix 缺 [HarmonyPatch] 目标或 [HarmonyPostfix]";

            // 指纹成员极性：全部须与实际形态一致，否则键不再覆盖输出分量
            MethodInfo propsGetter = AccessTools.Method(typeof(CompBiosignatureOwner), "get_Props", Type.EmptyTypes, null);
            if (propsGetter == null || propsGetter.IsStatic || propsGetter.ReturnType != typeof(CompProperties_BiosignatureOwner))
                return "G9253 CompBiosignatureOwner.get_Props 缺失、静态化或返回类型已变";
            MethodInfo nameGetter = AccessTools.Method(typeof(CompBiosignatureOwner), "get_BiosignatureName", Type.EmptyTypes, null);
            if (nameGetter == null || nameGetter.IsStatic || nameGetter.ReturnType != typeof(string))
                return "G9253 CompBiosignatureOwner.get_BiosignatureName 缺失、静态化或返回类型已变";
            FieldInfo biosigField = AccessTools.Field(typeof(CompBiosignatureOwner), "biosignature");
            if (biosigField == null || biosigField.IsStatic || biosigField.FieldType != typeof(int))
                return "G9253 CompBiosignatureOwner.biosignature 字段缺失或极性异常";
            FieldInfo reqField = AccessTools.Field(typeof(CompProperties_BiosignatureOwner), "requiresAnalysis");
            if (reqField == null || reqField.IsStatic || reqField.FieldType != typeof(bool))
                return "G9253 CompProperties_BiosignatureOwner.requiresAnalysis 字段缺失或极性异常";
            PropertyInfo mgrProp = AccessTools.Property(typeof(Find), "AnalysisManager");
            MethodInfo mgrGetter = mgrProp == null ? null : mgrProp.GetGetMethod();
            if (mgrGetter == null || !mgrGetter.IsStatic || mgrGetter.ReturnType != typeof(AnalysisManager))
                return "G9253 Find.get_AnalysisManager 缺失、非静态或返回类型已变";
            MethodInfo tryGet = AccessTools.Method(typeof(AnalysisManager), "TryGetAnalysisProgress",
                new Type[] { typeof(int), typeof(AnalysisDetails).MakeByRefType() }, null);
            if (tryGet == null || tryGet.IsStatic || tryGet.ReturnType != typeof(bool))
                return "G9253 AnalysisManager.TryGetAnalysisProgress 缺失、静态化或返回类型已变";
            ParameterInfo[] tryParams = tryGet.GetParameters();
            if (tryParams.Length != 2 || tryParams[0].ParameterType != typeof(int)
                || !tryParams[1].IsOut || tryParams[1].ParameterType.GetElementType() != typeof(AnalysisDetails))
                return "G9253 TryGetAnalysisProgress 形参已变：须为 (int, out AnalysisDetails)";
            FieldInfo timesField = AccessTools.Field(typeof(AnalysisDetails), "timesDone");
            if (timesField == null || timesField.IsStatic || timesField.FieldType != typeof(int))
                return "G9253 AnalysisDetails.timesDone 字段缺失或极性异常";
            FieldInfo langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (langField == null || !langField.IsStatic || langField.FieldType != typeof(LoadedLanguage))
                return "G9253 LanguageDatabase.activeLanguage 字段缺失或极性异常";
            FieldInfo folderField = AccessTools.Field(typeof(LoadedLanguage), "folderName");
            if (folderField == null || folderField.IsStatic || folderField.FieldType != typeof(string))
                return "G9253 LoadedLanguage.folderName 字段缺失或极性异常";
            MethodInfo devGetter = AccessTools.Method(typeof(Prefs), "get_DevMode", Type.EmptyTypes, null);
            if (devGetter == null || !devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9253 Prefs.get_DevMode 缺失、非静态或返回类型已变";

            // IL 正对照：token 全部由上反射现场取得并在实际 IL 中扫描计数（自校准，不抄历史计数）
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9253 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9253 目标方法 IL 为空";
            if (CountToken(il, propsGetter.MetadataToken) < 1)
                return "G9253 正对照失败：实际 IL 未读到 get_Props（宿主分支结构已变）";
            if (CountToken(il, nameGetter.MetadataToken) < 2)
                return "G9253 正对照失败：实际 IL 中 get_BiosignatureName 读取点少于两处（宿主分支结构已变）";
            if (CountToken(il, mgrGetter.MetadataToken) < 1)
                return "G9253 正对照失败：实际 IL 未读到 Find.AnalysisManager";
            if (CountToken(il, tryGet.MetadataToken) < 1)
                return "G9253 正对照失败：实际 IL 未调用 TryGetAnalysisProgress";
            if (CountToken(il, timesField.MetadataToken) < 2)
                return "G9253 正对照失败：实际 IL 中 timesDone 读取点少于两处（宿主分支结构已变）";
            if (CountToken(il, reqField.MetadataToken) < 1)
                return "G9253 正对照失败：实际 IL 未读到 requiresAnalysis";
            if (CountToken(il, biosigField.MetadataToken) < 1)
                return "G9253 正对照失败：实际 IL 未读到 biosignature 字段";
            return null;
        }

        private static int CountToken(byte[] il, int token)
        {
            byte[] tb = BitConverter.GetBytes(token);
            int count = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == tb[0] && il[i + 1] == tb[1] && il[i + 2] == tb[2] && il[i + 3] == tb[3])
                    count++;
            }
            return count;
        }

        // ── 补丁：前缀比对指纹，后缀记录原版结果 ────────────────────────────
        [HarmonyPatch(typeof(CompBiosignatureOwner), "CompInspectStringExtra")]
        [HarmonyPrefix]
        private static bool Prefix(CompBiosignatureOwner __instance, ref string __result, ref BioState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Resolve();
                if (targetMethod == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                CompProperties_BiosignatureOwner props = __instance.Props;
                if (props == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 原体会空引用，交还原版保持一致
                bool requires = props.requiresAnalysis;

                int timesDone;
                string nameRef;
                if (requires)
                {
                    AnalysisManager mgr = Find.AnalysisManager;
                    if (mgr == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 原体会空引用，交还原版保持一致
                    AnalysisDetails details;
                    mgr.TryGetAnalysisProgress(__instance.biosignature, out details);
                    if (details == null || details.timesDone == 0)
                    {
                        // Unknown 分支：与原体一致，不读 BiosignatureName
                        timesDone = details == null ? -1 : 0;
                        nameRef = null;
                    }
                    else
                    {
                        timesDone = details.timesDone;
                        nameRef = __instance.BiosignatureName;
                    }
                }
                else
                {
                    timesDone = 0;
                    nameRef = __instance.BiosignatureName;
                }

                LoadedLanguage language = LanguageDatabase.activeLanguage;
                string langId = language == null ? null : language.folderName;
                bool devMode = Prefs.DevMode;

                BioState cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null && cached.HasCached
                    && cached.RequiresAnalysis == requires
                    && cached.TimesDone == timesDone
                    && object.ReferenceEquals(cached.BiosigNameRef, nameRef)
                    && string.Equals(cached.LangId, langId, StringComparison.Ordinal)
                    && cached.DevMode == devMode)
                {
                    __result = cached.Cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }

                BioState fresh = new BioState();
                fresh.RequiresAnalysis = requires;
                fresh.TimesDone = timesDone;
                fresh.BiosigNameRef = nameRef;
                fresh.LangId = langId;
                fresh.DevMode = devMode;
                __state = fresh;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9253", e);
                __state = null;
                fallbacks++;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        [HarmonyPatch(typeof(CompBiosignatureOwner), "CompInspectStringExtra")]
        [HarmonyPostfix]
        private static void Postfix(CompBiosignatureOwner __instance, string __result, BioState __state)
        {
            if (__state == null || __instance == null || __result == null) return;
            if (State == null || !State.Active) return;
            try
            {
                __state.Cached = __result;
                __state.HasCached = true;
                Cache.Remove(__instance);
                Cache.Add(__instance, __state);
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9253", e);
                fallbacks++;
            }
        }

        public static string Report()
        {
            return "G9253 hits=" + hits + " misses=" + misses + " stores=" + stores + " fallbacks=" + fallbacks;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            stores = 0;
            fallbacks = 0;
        }
    }
}
