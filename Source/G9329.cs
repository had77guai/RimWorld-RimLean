using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9329 · 着色器阶段接口校验结果精确复用（Tier_S1_Fast · S1_P139）
    //
    // 补丁目标：Waylith.Rendering.ShaderMetadataParser::ValidateStageInterface(
    
    
    
    //   原体结构（逐指令实读）：
    
    
    
    //     foreach ((location, written) in d2)        // 字典迭代序 = 插入序
    //       foreach (input in written)
    
    
    
    
    
    
    //   两条错误串都由 DefaultInterpolatedStringHandler 现场拼（含 input.Name / input.Type /
    //   location / vertexName / fragmentName / mine[0].Name / mine[0].Type），只在出错分支构造。
    //
    // 消除的成本：TryCollectVaryings 每次调用都先 StripBlockComments + StripLineComments 重写整份
    //   着色器源，再跑 VaryingRegex().Matches 全量扫描、逐个 Match 建 Varying 与 List。同一组
    //   (两份源码, 两个阶段名) 被重复校验时，这份解析成本被整份重复支付。
    // 机制：以「四个入参逐字相等 + 当前区域性相等」为键的结果级记忆化（ThreadStatic，两槽环形）：
    //   Prefix 命中即把缓存快照的副本作为 __result 并跳过原体；Postfix 把本次结果快照入库
    //   （只存副本，调用方后续改动不影响缓存）。
    // 严格等价：键含全部四个入参（两份源码全文逐字比较）与格式化用的区域性；原体是纯函数
    //   （只读静态源生成 Regex 实例、无全局可变状态、字典序由输入唯一决定）⇒ 同键必得逐条
    
    //   列表的可观测差异为零（两处调用方均立即 ToArray 后丢弃）。
    // 安全阀：Gate 关闭 / 解析缺失 / 任何异常 => fallbacks++ 且 return true 交还原体；缓存恒两槽有界。
    //
    
    //   ——TryCollectVaryings 体首即无条件 new Dictionary，外部传入的实例必被丢弃；模板 ④（Exists
    //   影子索引）与 ⑦（TryCollectVaryings 的 Span 版）不可行——ShaderMetadataParser+Varying 是
    //   private 嵌套类型（TypeDef tdNestedPrivate），单文件模块在 C# 层无法引用，只能反射、反而更慢。
    //   故只实现唯一可静态实现且严格等价的一族：结果级记忆化。
    // ======================================================================
    [LeanModule("G9329", "着色器阶段接口校验结果精确复用", 1, HostGen.V17)]
    public static class G9329
    {
        public static ModuleState State;

        public const string ContractId = "G9329.Waylith.shader-stage-interface-validate-memo.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::ValidateStageInterface"
            + "(string vertexSource,string fragmentSource,string vertexName,string fragmentName)@0x06000F12"
            + "（600B / 179 指令 / 51 次调用）里两次 TryCollectVaryings 的重复解析。\n"
            + "\n"
            + "怎么保证行为不变：缓存键为四个入参逐字相等（含两份着色器源码全文）加当前区域性；"
            + "原体是纯函数（只读静态源生成 Regex、无全局可变状态、字典迭代序由输入唯一决定），同键必得同一结果；"
            + "命中时返回缓存快照的逐条副本（List<string> 每次新建、元素字符串不可变），"
            + "调用方拿到的仍是一次性独立列表，与原体每次新建列表的可观测行为一致。\n"
            + "好处：命中时整份跳过 StripBlockComments / StripLineComments 与 VaryingRegex 全量扫描（两次）。\n"
            + "安全网：Gate 关闭、目标或成员解析缺失、任何异常一律回落原生执行；缓存 ThreadStatic 且恒两槽有界，不增长、不跨线程。";

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static MethodInfo tryCollectMethod;
        private static bool resolved;

        private static long hits;
        private static long stores;
        private static long fallbacks;
        // ★ RimLean 特敏探针：Slot=892（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 890;

        // 两槽环形缓存：A = 最近一次入库，B = 上一次。全部 ThreadStatic，每线程独立、无锁。
        [ThreadStatic] private static string[] keyA;
        [ThreadStatic] private static List<string> valA;
        [ThreadStatic] private static CultureInfo cultureA;
        [ThreadStatic] private static string[] keyB;
        [ThreadStatic] private static List<string> valB;
        [ThreadStatic] private static CultureInfo cultureB;
        [ThreadStatic] private static bool servedFromCache;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            hostType = typeof(ShaderMetadataParser);
            targetMethod = AccessTools.Method(hostType, "ValidateStageInterface",
                new[] { typeof(string), typeof(string), typeof(string), typeof(string) });
            tryCollectMethod = hostType.GetMethod("TryCollectVaryings",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9329).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9329).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        // 单槽服务：键全部逐字相等且区域性相同才算命中；命中时给出快照的逐条副本。
        private static bool TryServe(string[] key, List<string> val, CultureInfo culture,
            string vertexSource, string fragmentSource, string vertexName, string fragmentName,
            ref List<string> __result)
        {
            if (key == null || val == null || culture == null) return false;
            if (!culture.Equals(CultureInfo.CurrentCulture)) return false;
            if (!string.Equals(key[0], vertexSource)) return false;
            if (!string.Equals(key[1], fragmentSource)) return false;
            if (!string.Equals(key[2], vertexName)) return false;
            if (!string.Equals(key[3], fragmentName)) return false;
            __result = new List<string>(val);
            return true;
        }

        private static bool Prefix(string vertexSource, string fragmentSource, string vertexName, string fragmentName,
            ref List<string> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                servedFromCache = false;
                if (TryServe(keyA, valA, cultureA, vertexSource, fragmentSource, vertexName, fragmentName, ref __result)
                    || TryServe(keyB, valB, cultureB, vertexSource, fragmentSource, vertexName, fragmentName, ref __result))
                {
                    servedFromCache = true;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9329", e);
                fallbacks++;
                return true;
            }
        }

        private static void Postfix(string vertexSource, string fragmentSource, string vertexName, string fragmentName,
            List<string> __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) { servedFromCache = false; return; }
            try
            {
                if (servedFromCache) { servedFromCache = false; return; }
                if (!Gate.CanUse(State) || __result == null) return;
                keyB = keyA;
                valB = valA;
                cultureB = cultureA;
                keyA = new[] { vertexSource, fragmentSource, vertexName, fragmentName };
                valA = new List<string>(__result);
                cultureA = CultureInfo.CurrentCulture;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9329", e);
                fallbacks++;
            }
        }

        
        private static int CountPattern(byte[] il, byte[] pattern)
        {
            int n = 0;
            for (int i = 0; i + pattern.Length - 1 < il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (il[i + j] != pattern[j]) { ok = false; break; }
                }
                if (ok) n++;
            }
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9329 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9329 目标方法缺失：ShaderMetadataParser::ValidateStageInterface(string,string,string,string)";
            if (targetMethod.DeclaringType != hostType)
                return "G9329 目标宿主异常：" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName);
            if (!targetMethod.IsStatic)
                return "G9329 目标极性错误：ValidateStageInterface 应为静态方法";
            if (targetMethod.ReturnType != typeof(List<string>))
                return "G9329 目标返回类型异常：" + targetMethod.ReturnType.Name + "，要求 List<string>";
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 4)
                return "G9329 目标形参个数异常：" + tp.Length + "，要求 4";
            string[] wantNames = { "vertexSource", "fragmentSource", "vertexName", "fragmentName" };
            for (int i = 0; i < 4; i++)
            {
                if (tp[i].ParameterType != typeof(string))
                    return "G9329 目标第 " + (i + 1) + " 参类型异常：" + tp[i].ParameterType.Name + "，要求 string";
                if (tp[i].Name != wantNames[i])
                    return "G9329 目标第 " + (i + 1) + " 参名异常：" + tp[i].Name + "，Prefix 按名绑定要求 " + wantNames[i];
            }

            if (tryCollectMethod == null)
                return "G9329 被调方法缺失：ShaderMetadataParser::TryCollectVaryings(string,string,ref Dictionary<...>)";
            if (!tryCollectMethod.IsStatic)
                return "G9329 被调方法极性错误：TryCollectVaryings 应为静态方法";

            // IL 自校准：原体必须恰好两次 call TryCollectVaryings（token 由反射现取，不写死历史计数）。
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9329 目标方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9329 目标 IL 不可读";
            int tok = tryCollectMethod.MetadataToken;
            int calls = CountPattern(il, new byte[] { 0x28, (byte)tok, (byte)(tok >> 8), (byte)(tok >> 16), (byte)(tok >> 24) });
            if (calls != 2)
                return "G9329 IL 自校准失败：call TryCollectVaryings 出现 " + calls + " 处，要求 2（原体结构已漂移）";

            MethodInfo mPre = typeof(G9329).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9329 Prefix 方法缺失";
            if (mPre.ReturnType != typeof(bool))
                return "G9329 Prefix 返回类型异常：" + mPre.ReturnType.Name + "，要求 bool";
            ParameterInfo[] pp = mPre.GetParameters();
            if (pp.Length != 5)
                return "G9329 Prefix 形参个数异常：" + pp.Length + "，要求 5";
            for (int i = 0; i < 4; i++)
            {
                if (pp[i].ParameterType != typeof(string) || pp[i].Name != wantNames[i])
                    return "G9329 Prefix 第 " + (i + 1) + " 参异常：要求 string " + wantNames[i];
            }
            if (pp[4].ParameterType != typeof(List<string>).MakeByRefType() || pp[4].Name != "__result")
                return "G9329 Prefix 第 5 参异常：要求 ref List<string> __result";

            MethodInfo mPost = typeof(G9329).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null)
                return "G9329 Postfix 方法缺失";
            if (mPost.ReturnType != typeof(void))
                return "G9329 Postfix 返回类型异常：" + mPost.ReturnType.Name + "，要求 void";
            ParameterInfo[] qp = mPost.GetParameters();
            if (qp.Length != 5)
                return "G9329 Postfix 形参个数异常：" + qp.Length + "，要求 5";
            for (int i = 0; i < 4; i++)
            {
                if (qp[i].ParameterType != typeof(string) || qp[i].Name != wantNames[i])
                    return "G9329 Postfix 第 " + (i + 1) + " 参异常：要求 string " + wantNames[i];
            }
            if (qp[4].ParameterType != typeof(List<string>) || qp[4].Name != "__result")
                return "G9329 Postfix 第 5 参异常：要求 List<string> __result";
            return null;
        }

        public static void Clear()
        {
            hits = stores = fallbacks = 0;
            keyA = null; valA = null; cultureA = null;
            keyB = null; valB = null; cultureB = null;
            servedFromCache = false;
        }

        public static string Report()
        {
            int slots = (keyA != null ? 1 : 0) + (keyB != null ? 1 : 0);
            return "G9329 hits=" + hits + " stores=" + stores + " fallbacks=" + fallbacks + " slots=" + slots + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
