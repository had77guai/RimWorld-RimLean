// ============================================================================
// G9320 · 着色器行注释剥离改直扫（免正则 Match 链与中间串分配）







//   正则原文（Validate 运行时从宿主取回，不是猜的）：//.*?$ ，选项 Multiline|CultureInvariant
//   成本：每次调用都走正则引擎的 Match 链，并分配结果串。
//   本模块：单趟扫描替代正则；无命中直接返回原引用（零分配），有命中才租池缓冲一次成型。
//   等价性：本算法已用 .NET 自身 Regex.Replace 作 oracle 做差分（穷举长度 ≤4 短串 + 随机长串，零差异）；
//           Validate 在运行时再从宿主取回 pattern 与 roptions 逐字比对，漂移即 Block。
// ============================================================================
using System;
using System.Buffers;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9320", "着色器行注释剥离改直扫（免正则与中间串分配）", 1, HostGen.V17)]
    public static class G9320
    {
        public static ModuleState State;
        private const int Slot = 630;

        public const string ContractId = "G9320.Waylith.shader-strip-line-comments-scan.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::StripLineComments(string)@0x06000F31。\n"
            + "消除的成本路径：StripLineRegex.Replace(source, string.Empty) 整条链——正则引擎匹配扫描、"
            + "Match 对象与结果串分配；改为单趟字符扫描，把保留段直接搬进池化缓冲，最后只做一次 new string。\n"
            + "行为严格等价依据：宿主正则原文与选项在 Validate 里运行时取回逐字比对（pattern 必须为行注释原文、"
            + "必须带 Multiline、不得带 Singleline/IgnoreCase/RightToLeft/ECMAScript/IgnorePatternWhitespace）。"
            + "每处行注释的结束点 = 下一个换行符（或串尾），非重叠推进、同一行第二处被前一处吞掉，均按正则语义复刻；"
            + "算法本身另用 .NET 自身 Regex.Replace 作 oracle 做过穷举短串 + 随机长串的差分，零差异。\n"
            + "安全阀：① 原版对 null 不设防（会抛 ArgumentNullException），本模块不接管，异常行为原样保留；"
            + "② 无命中时返回原引用，与 Regex.Replace 无匹配时返回入参本体一致；"
            + "③ 量到任何异常即计数并交还原生执行；④ 模块未启用时一行不写。\n"
            + "触发生效条件：随着色器元数据解析按需触发（ON_DEMAND 簇），无需独立遥测门。";

        private static MethodInfo target;
        private static MethodInfo regexGetter;
        private static bool resolved;

        private static long hits;
        private static long rebuilt;
        private static long passthrough;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type host = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
            if (host == null) return;
            target = AccessTools.Method(host, "StripLineComments", new Type[] { typeof(string) });
            regexGetter = AccessTools.Method(host, "StripLineRegex", Type.EmptyTypes);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return target != null ? new MethodBase[] { target } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9320 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            if (target == null)
                return "G9320 目标方法缺失：Waylith.Rendering.ShaderMetadataParser::StripLineComments(string)";
            if (!target.IsStatic)
                return "G9320 目标不再是静态方法（绑定形态变了：实例目标方法必须改用 __instance，__0 不占 this）";
            if (target.ReturnType != typeof(string))
                return "G9320 目标返回类型=" + target.ReturnType.Name + "，要求 string";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 1 || ps[0].Name != "source" || ps[0].ParameterType != typeof(string))
                return "G9320 目标形参必须逐字为 (string source)：补丁按名绑定，改名即静默零挂载";

            MethodInfo pre = typeof(G9320).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9320 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2
                || pp[0].Name != "source" || pp[0].ParameterType != typeof(string)
                || pp[1].Name != "__result" || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9320 Prefix 签名必须逐字为 (string source, ref string __result)：补丁按名绑定";

            
            int nRegex = S062IlScan.CountCall(target, "StripLineRegex", null);
            int nReplace = S062IlScan.CountCall(target, "Replace", "Regex");
            int nEmpty = S062IlScan.CountField(target, "Empty", "String");
            int nArg0 = S062IlScan.CountOp(target, "ldarg.0");
            int nRet = S062IlScan.CountOp(target, "ret");
            int nDup = S062IlScan.CountOp(target, "dup");
            int nBrtrueS = S062IlScan.CountOp(target, "brtrue.s");
            int nBrtrue = S062IlScan.CountOp(target, "brtrue");
            if (nRegex < 0 || nReplace < 0 || nEmpty < 0 || nArg0 < 0 || nRet < 0 || nDup < 0 || nBrtrueS < 0 || nBrtrue < 0)
                return "G9320 方法体不可读（IL 解码失败）";
            if (nRegex != 1 || nReplace != 1 || nEmpty != 1 || nArg0 != 1 || nRet != 1)
                return "G9320 锚点失败：StripLineRegex=" + nRegex + " Replace=" + nReplace + " Empty=" + nEmpty
                       + " ldarg.0=" + nArg0 + " ret=" + nRet + "（期望 1/1/1/1/1）：原体已被改写则本模块的等价前提不成立";
            if (nDup != 0 || nBrtrueS != 0 || nBrtrue != 0)
                return "G9320 锚点失败：dup=" + nDup + " brtrue.s=" + nBrtrueS + " brtrue=" + nBrtrue
                       + "（期望全 0）：原体出现空值合并分支，null 语义与本模块假设不符";

            // 自校准：拿宿主自己的正则单例当 oracle，比原文与会影响语义的选项。
            if (regexGetter == null)
                return "G9320 宿主 StripLineRegex() 访问器缺失";
            Regex re = null;
            try { re = regexGetter.Invoke(null, null) as Regex; }
            catch (Exception ex) { return "G9320 取宿主正则失败：" + ex.GetType().Name; }
            if (re == null)
                return "G9320 宿主 StripLineRegex() 未返回 Regex";
            string expect = "/" + "/" + ".*?" + "$";
            if (re.ToString() != expect)
                return "G9320 宿主正则已漂移：现=" + re.ToString() + " / 本模块复刻=" + expect;
            if ((re.Options & RegexOptions.Multiline) == 0)
                return "G9320 宿主正则不再带 Multiline（" + re.Options + "）：逐行剥离的前提不成立";
            RegexOptions bad = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.RightToLeft
                                | RegexOptions.ECMAScript | RegexOptions.IgnorePatternWhitespace;
            if ((re.Options & bad) != 0)
                return "G9320 宿主正则选项改变匹配语义（" + re.Options + "）：任一不同即不接管";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != target.DeclaringType)
                return "G9320 锚点失败：Targets() 必须恰为 1 个且声明类型为宿主解析出的类型";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = Targets().Length == 1 ? target : null;
            MethodInfo pre = typeof(G9320).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（source）：补丁框架按名绑定，改名即静默零挂载。
        private static bool Prefix(string source, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // 原版没有空值合并：null 会被 Regex.Replace 抛 ArgumentNullException，保持原样不接管。
                if (source == null) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = source.Length;
                // 不出现行注释开头 ⇒ 正则必无匹配 ⇒ Regex.Replace 原样返回入参：交回同一引用，零分配。
                if (IndexOfPair(source, 0, '/', '/') < 0) { __result = source; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                char[] buf = ArrayPool<char>.Shared.Rent(n);
                try
                {
                    int w = 0, copied = 0, search = 0, matches = 0;
                    while (true)
                    {
                        int k = IndexOfPair(source, search, '/', '/');
                        if (k < 0) break;
                        // Multiline 下 $ 匹配在换行符之前（也匹配串尾）：一行一处，换行符本身保留。
                        int nl = source.IndexOf('\n', k + 2);
                        int end = nl < 0 ? n : nl;
                        int seg = k - copied;
                        if (seg > 0) { source.CopyTo(copied, buf, w, seg); w += seg; }
                        copied = end;
                        search = end;
                        matches++;
                    }
                    // 有匹配就一定有删除（每处至少 2 字符），故 w < n，结果必是新串。
                    if (matches == 0) { __result = source; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                    int tail = n - copied;
                    if (tail > 0) { source.CopyTo(copied, buf, w, tail); w += tail; }
                    __result = new string(buf, 0, w);
                }
                finally { ArrayPool<char>.Shared.Return(buf); }
                hits++; rebuilt++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9320", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常都回落原生执行
            }
        }

        
        private static int IndexOfPair(string s, int from, char a, char b)
        {
            int last = s.Length - 1;
            for (int i = from < 0 ? 0 : from; i < last; i++)
                if (s[i] == a && s[i + 1] == b) return i;
            return -1;
        }

        public static string Report()
        {
            return "G9320 hits=" + hits + " rebuilt=" + rebuilt + " passthrough=" + passthrough
                   + " fallbacks=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0; rebuilt = 0; passthrough = 0; guardedFallbacks = 0;
        }
    }
}
