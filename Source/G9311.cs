using System;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9311 · 采样器计数前置门控（Tier_S1_Fast · S1_P130）
    //
    
    
    
    //   原体语义（逐指令实读）：
    
    //     foreach (Match item in MaterialTextureRegex().Matches(source))
    
    //             && TryGetLayoutSet(item.Groups["layout"].Value, out set) && set == 1)
    
    
    
    //   正则原体（MaterialTextureRegex，静态单例）：
    //     layout\s*\((?<layout>[^)]*)\)\s*uniform\s+(?<type>sampler[A-Za-z0-9_]*|texture[A-Za-z0-9_]+)\s+...
    //
    // 消除的成本：每个 Match 的 MatchCollection/Match/Group/Capture.Value 分配，以及整串正则状态机。
    // 机制：Prefix 先数 source 里互不重叠的 "sampler" 出现次数；<= 16 时 num 必然 <= 16，
    //   原方法必然走 return false（num > 16 的错误分支不可达），于是显式 __result = false 并跳过原体。
    // 严格等价：
    //   ① type 组的值一定是 source 的子串，且只有 StartsWith("sampler", Ordinal) 成立那一支才让 num 自增；
    //   ② Matches() 产出的是互不重叠的匹配，每个自增匹配都含一段独立的 "sampler"，
    //      故 num <= source 中互不重叠 "sampler" 出现次数的最大值 <= 贪心计数；
    //   ③ 计数 <= 16 => num <= 16 => 不进入 num > 16 的错误分支 => 原方法返回 false，与 __result=false 逐值相同。
    // 安全阀：Gate 关闭 / source 为空引用（原体会抛 ArgumentNullException，交还原体以保持异常语义）/
    //   正则带有限超时（保留 RegexMatchTimeoutException 语义）/ 门控前提不成立 / 任何异常 => return true。
    // ======================================================================
    [LeanModule("G9311", "采样器计数前置门控", 1, HostGen.V17)]
    public static class G9311
    {
        public static ModuleState State;
        private const int Slot = 888;

        public const string ContractId = "G9311.Waylith.sampler-count-gate.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::CheckSamplerCount(string,string)@0x06000F16"
            + "（当前构建 code_size=258）逐 Match 跑 MaterialTextureRegex 并取 type/layout 两个组。\n"
            + "\n"
            + "怎么保证行为不变：type 组必为 source 的子串，且只有以字面 sampler 开头的 type 才让 num 自增；"
            + "source 中互不重叠的 sampler 出现次数 <= 16 时 num 必 <= 16，原方法必走 return false。"
            + "Prefix 只在此时显式置 __result=false 并跳过原体，其余输入一律交还原体。\n"
            + "好处：采样器声明 <= 16 的着色器完全不再跑正则状态机，也不再分配 MatchCollection/Match/Group/Value。\n"
            + "安全网：Gate 关闭、source 为空引用、正则带有限超时、门控前提不成立、任何异常一律回落原生执行。";

        private const int MaxSamplerOccurrences = 16;
        private const string SamplerLiteral = "sampler";

        private static MethodBase targetMethod;
        private static MethodInfo regexGetter;
        private static Regex textureRegex;
        private static bool gatePremise;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type parser = typeof(ShaderMetadataParser);
            targetMethod = AccessTools.Method(parser, "CheckSamplerCount", new[] { typeof(string), typeof(string) });
            regexGetter = AccessTools.Method(parser, "MaterialTextureRegex", Type.EmptyTypes);
            if (regexGetter != null && regexGetter.IsStatic && regexGetter.GetParameters().Length == 0)
            {
                try { textureRegex = regexGetter.Invoke(null, null) as Regex; }
                catch (Exception e) { Probe.ReportException(Slot, "G9311", e); textureRegex = null; }
            }
            string pattern = textureRegex == null ? null : textureRegex.ToString();
            gatePremise = !string.IsNullOrEmpty(pattern) && pattern.Contains("(?<type>sampler");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标在运行期解析，故显式安装补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9311).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // 贪心数互不重叠的 sampler 出现次数：这是「互不重叠出现次数」的最大值；超过上界即提前收手。
        private static int CountSamplerOccurrences(string source)
        {
            int count = 0;
            int pos = 0;
            while (pos < source.Length)
            {
                int idx = source.IndexOf(SamplerLiteral, pos, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                if (count > MaxSamplerOccurrences) return count;
                pos = idx + SamplerLiteral.Length;
            }
            return count;
        }

        private static bool Prefix(string shaderName, string source, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (source == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!gatePremise || textureRegex == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (textureRegex.MatchTimeout != Regex.InfiniteMatchTimeout) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (CountSamplerOccurrences(source) > MaxSamplerOccurrences) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = false;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9311", e);
                fallbacks++;
                return true;
            }
        }

        
        private static int CountPattern(byte[] il, byte[] pattern)
        {
            int n = 0;
            for (int i = 0; i + pattern.Length <= il.Length; i++)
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

        private static int CountToken(byte[] il, int token)
        {
            return CountPattern(il, new byte[]
            {
                (byte)(token & 0xFF),
                (byte)((token >> 8) & 0xFF),
                (byte)((token >> 16) & 0xFF),
                (byte)((token >> 24) & 0xFF)
            });
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9311 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9311 目标方法缺失：ShaderMetadataParser::CheckSamplerCount(string,string)";
            if (!targetMethod.IsStatic)
                return "G9311 目标极性错误：CheckSamplerCount 应为静态方法";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9311 目标不是普通方法";
            if (mi.ReturnType != typeof(bool))
                return "G9311 目标返回类型异常：" + mi.ReturnType.Name + "（要求 bool）";
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2 || hp[0].ParameterType != typeof(string) || hp[1].ParameterType != typeof(string))
                return "G9311 目标签名异常：要求 (string,string)";
            if (hp[0].Name != "shaderName" || hp[1].Name != "source")
                return "G9311 目标形参名异常：" + hp[0].Name + "," + hp[1].Name + "（须 shaderName,source；Harmony 按名绑定）";
            if (regexGetter == null || !regexGetter.IsStatic)
                return "G9311 依赖成员异常：MaterialTextureRegex() 须为静态方法";
            if (textureRegex == null)
                return "G9311 依赖正则未解析：MaterialTextureRegex()";
            if (!gatePremise)
                return "G9311 门控前提不成立：MaterialTextureRegex 的 type 组不再以字面 sampler 开头";

            int codeSize;
            string normSha16;
            string ilErr;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out ilErr))
                return "G9311 目标 IL 不可读：" + ilErr;
            if (codeSize <= 32)
                return "G9311 目标方法体仅 " + codeSize + " 字节，可能被内联，不适合打补丁";
            if (string.IsNullOrEmpty(normSha16))
                return "G9311 归一化 IL 指纹为空";

            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9311 目标方法体缺失";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9311 目标 IL 为空";
            int refs = CountToken(il, regexGetter.MetadataToken);
            if (refs != 1)
                return "G9311 锚点漂移：方法体内调用 MaterialTextureRegex() " + refs + " 次，要求 1";
            int thresholdRefs = CountPattern(il, new byte[] { 0x1F, 0x10 });
            if (thresholdRefs != 2)
                return "G9311 阈值漂移：ldc.i4.s 16 出现 " + thresholdRefs + " 次，要求 2（比较点 + 错误串），门控上界 16 不再可信";

            MethodInfo mPre = typeof(G9311).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9311 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 3
                || pp[0].ParameterType != typeof(string) || pp[1].ParameterType != typeof(string)
                || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9311 Prefix 签名异常：要求 bool Prefix(string shaderName, string source, ref bool __result)";
            if (pp[0].Name != "shaderName" || pp[1].Name != "source" || pp[2].Name != "__result")
                return "G9311 Prefix 形参名异常：须 shaderName/source/__result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9311 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
