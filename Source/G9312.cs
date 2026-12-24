using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9312 · 纹理注释收集前置门控（Tier_S1_Fast · S1_P130）
    //
    
    
    
    //   原体语义（逐指令实读）：
    
    //     foreach (Match m in MaterialTextureCommentRegex().Matches(source))
    
    
    
    //   正则原体（MaterialTextureCommentRegex，静态单例）：
    //     layout\s*\((?<layout>[^)]*)\)\s*uniform\s+(?:sampler[A-Za-z0-9_]*|texture[A-Za-z0-9_]+)\s+
    //     (?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\[[^\]]+\])?\s*;[^\S\r\n]*//(?<comment>[^\r\n]*)
    //
    // 消除的成本：整串正则状态机与每个 Match 的 MatchCollection/Match/Group/Capture.Value 分配。
    // 机制：Prefix 先做两个零分配的 IndexOf 门控——pattern 以字面 layout 开头、且 comment 组前必须
    //   出现 //；source 缺其中任一，则正则在整个串上不可能命中，循环体一次都不会执行，
    //   原方法必然返回「空字典（Ordinal 比较器）」。此时直接构造同形空字典、置 __result 并跳过原体。
    // 严格等价：门控前提直接从当前 pattern 原文自校准（StartsWith layout + //(?<comment> 在位），
    
    // 安全阀：Gate 关闭 / source 为空引用（原体会抛 ArgumentNullException，交还原体保持异常语义）/
    //   正则带有限超时（保留 RegexMatchTimeoutException 语义）/ 门控前提不成立 / 任何异常 => return true。
    // 刻意不做：不把字典改成 ThreadStatic 复用。该字典是方法的返回值、会逃逸到调用方，
    //   复用它的安全性依赖「调用方同步用即弃」这一调用方侧不变量，不是本方法能保证的；
    //   收益只有每次一个 Dictionary 分配，风险不对等。
    // ======================================================================
    [LeanModule("G9312", "纹理注释收集前置门控", 1, HostGen.V17)]
    public static class G9312
    {
        public static ModuleState State;
        private const int Slot = 889;

        public const string ContractId = "G9312.Waylith.texture-comment-gate.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.ShaderMetadataParser::CollectTextureComments(string,int)@0x06000F1A"
            + "（当前构建 code_size=156）逐 Match 跑 MaterialTextureCommentRegex 并填字典。\n"
            + "\n"
            + "怎么保证行为不变：pattern 以字面 layout 开头、comment 组前必须有 //；source 缺其中任一则正则不可能命中，"
            + "循环体零次执行，原方法必返回空字典（Ordinal）。Prefix 只在此时返回同形空字典并跳过原体。\n"
            + "好处：无 layout 或无注释的着色器不再跑正则状态机，也不再分配 MatchCollection/Match/Group/Value。\n"
            + "安全网：Gate 关闭、source 为空引用、正则带有限超时、门控前提不成立、任何异常一律回落原生执行。";

        private const string LayoutLiteral = "layout";
        private const string CommentMarker = "/" + "/";

        private static MethodBase targetMethod;
        private static MethodInfo regexGetter;
        private static Regex commentRegex;
        private static bool gatePremise;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type parser = typeof(ShaderMetadataParser);
            targetMethod = AccessTools.Method(parser, "CollectTextureComments", new[] { typeof(string), typeof(int) });
            regexGetter = AccessTools.Method(parser, "MaterialTextureCommentRegex", Type.EmptyTypes);
            if (regexGetter != null && regexGetter.IsStatic && regexGetter.GetParameters().Length == 0)
            {
                try { commentRegex = regexGetter.Invoke(null, null) as Regex; }
                catch (Exception e) { Probe.ReportException(Slot, "G9312", e); commentRegex = null; }
            }
            string pattern = commentRegex == null ? null : commentRegex.ToString();
            gatePremise = !string.IsNullOrEmpty(pattern)
                && pattern.StartsWith(LayoutLiteral, StringComparison.Ordinal)
                && pattern.IndexOf(CommentMarker + "(?<comment>", StringComparison.Ordinal) >= 0;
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
            MethodInfo pre = typeof(G9312).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool Prefix(string source, int materialSet, ref Dictionary<string, string> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (source == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!gatePremise || commentRegex == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (commentRegex.MatchTimeout != Regex.InfiniteMatchTimeout) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (source.IndexOf(LayoutLiteral, StringComparison.Ordinal) >= 0
                    && source.IndexOf(CommentMarker, StringComparison.Ordinal) >= 0)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = new Dictionary<string, string>(StringComparer.Ordinal);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9312", e);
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
                return "G9312 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9312 目标方法缺失：ShaderMetadataParser::CollectTextureComments(string,int)";
            if (!targetMethod.IsStatic)
                return "G9312 目标极性错误：CollectTextureComments 应为静态方法";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9312 目标不是普通方法";
            if (mi.ReturnType != typeof(Dictionary<string, string>))
                return "G9312 目标返回类型异常：" + mi.ReturnType.Name + "（要求 Dictionary<string,string>）";
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 2 || hp[0].ParameterType != typeof(string) || hp[1].ParameterType != typeof(int))
                return "G9312 目标签名异常：要求 (string,int)";
            if (hp[0].Name != "source" || hp[1].Name != "materialSet")
                return "G9312 目标形参名异常：" + hp[0].Name + "," + hp[1].Name + "（须 source,materialSet；Harmony 按名绑定）";
            if (regexGetter == null || !regexGetter.IsStatic)
                return "G9312 依赖成员异常：MaterialTextureCommentRegex() 须为静态方法";
            if (commentRegex == null)
                return "G9312 依赖正则未解析：MaterialTextureCommentRegex()";
            if (!gatePremise)
                return "G9312 门控前提不成立：pattern 不再以字面 layout 开头，或 comment 组前不再要求 //";

            int codeSize;
            string normSha16;
            string ilErr;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out ilErr))
                return "G9312 目标 IL 不可读：" + ilErr;
            if (codeSize <= 32)
                return "G9312 目标方法体仅 " + codeSize + " 字节，可能被内联，不适合打补丁";
            if (string.IsNullOrEmpty(normSha16))
                return "G9312 归一化 IL 指纹为空";

            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9312 目标方法体缺失";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9312 目标 IL 为空";
            int refs = CountToken(il, regexGetter.MetadataToken);
            if (refs != 1)
                return "G9312 锚点漂移：方法体内调用 MaterialTextureCommentRegex() " + refs + " 次，要求 1";

            MethodInfo mPre = typeof(G9312).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9312 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 3
                || pp[0].ParameterType != typeof(string) || pp[1].ParameterType != typeof(int)
                || pp[2].ParameterType != typeof(Dictionary<string, string>).MakeByRefType())
                return "G9312 Prefix 签名异常：要求 bool Prefix(string source, int materialSet, ref Dictionary<string,string> __result)";
            if (pp[0].Name != "source" || pp[1].Name != "materialSet" || pp[2].Name != "__result")
                return "G9312 Prefix 形参名异常：须 source/materialSet/__result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9312 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
