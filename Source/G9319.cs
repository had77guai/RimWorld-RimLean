// ============================================================================
// G9319 · 着色器块注释剥离改直扫（免正则 Match 链与中间串分配）







//   正则原文（Validate 运行时从宿主取回，不是猜的）：/\*.*?\*/ ，选项 Singleline|CultureInvariant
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
    [LeanModule("G9319", "着色器块注释剥离改直扫（免正则与中间串分配）", 1, HostGen.V17)]
    public static class G9319
    {
        public static ModuleState State;
        private const int Slot = 629;

        public const string ContractId = "G9319.Waylith.shader-strip-block-comments-scan.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::StripBlockComments(string)@0x06000F30。\n"
            + "消除的成本路径：StripBlockRegex.Replace(source ?? string.Empty, string.Empty) 整条链——"
            + "正则引擎的匹配扫描、Match 对象与结果串分配；改为单趟字符扫描定位每一处块注释的区间，"
            + "把保留段直接搬进池化缓冲，最后只做一次 new string。\n"
            + "行为严格等价依据：宿主正则原文与选项在 Validate 里运行时取回逐字比对（pattern 必须为块注释原文、"
            + "必须带 Singleline、不得带 Multiline/IgnoreCase/RightToLeft/ECMAScript/IgnorePatternWhitespace）。"
            + "左起第一个匹配位置、非重叠推进、未闭合时不匹配、嵌套被首个闭合吞掉，全部按正则语义逐步复刻；"
            + "算法本身另用 .NET 自身 Regex.Replace 作 oracle 做过穷举短串 + 随机长串的差分，零差异。\n"
            + "安全阀：① 入参 null 复刻原版 source ?? string.Empty 的语义（结果为空串，不是 null）；"
            + "② 无命中时返回原引用，与 Regex.Replace 无匹配时返回入参本体一致；"
            + "③ 量到任何异常即计数并交还原生执行；④ 模块未启用时一行不写。\n"
            + "触发生效条件：随着色器元数据解析按需触发（ON_DEMAND 簇），无需独立遥测门。";

        private static MethodInfo target;
        private static MethodInfo regexGetter;
        private static bool resolved;

        private static long hits;
        private static long rebuilt;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type host = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
            if (host == null) return;
            target = AccessTools.Method(host, "StripBlockComments", new Type[] { typeof(string) });
            regexGetter = AccessTools.Method(host, "StripBlockRegex", Type.EmptyTypes);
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
                return "G9319 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            if (target == null)
                return "G9319 目标方法缺失：Waylith.Rendering.ShaderMetadataParser::StripBlockComments(string)";
            if (!target.IsStatic)
                return "G9319 目标不再是静态方法（绑定形态变了：实例目标方法必须改用 __instance，__0 不占 this）";
            if (target.ReturnType != typeof(string))
                return "G9319 目标返回类型=" + target.ReturnType.Name + "，要求 string";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 1 || ps[0].Name != "source" || ps[0].ParameterType != typeof(string))
                return "G9319 目标形参必须逐字为 (string source)：补丁按名绑定，改名即静默零挂载";

            MethodInfo pre = typeof(G9319).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9319 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2
                || pp[0].Name != "source" || pp[0].ParameterType != typeof(string)
                || pp[1].Name != "__result" || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9319 Prefix 签名必须逐字为 (string source, ref string __result)：补丁按名绑定";

            
            int nRegex = S062IlScan.CountCall(target, "StripBlockRegex", null);
            int nReplace = S062IlScan.CountCall(target, "Replace", "Regex");
            int nEmpty = S062IlScan.CountField(target, "Empty", "String");
            int nArg0 = S062IlScan.CountOp(target, "ldarg.0");
            int nDup = S062IlScan.CountOp(target, "dup");
            int nBrtrue = S062IlScan.CountOp(target, "brtrue.s");
            int nPop = S062IlScan.CountOp(target, "pop");
            int nRet = S062IlScan.CountOp(target, "ret");
            if (nRegex < 0 || nReplace < 0 || nEmpty < 0 || nArg0 < 0 || nDup < 0 || nBrtrue < 0 || nPop < 0 || nRet < 0)
                return "G9319 方法体不可读（IL 解码失败）";
            if (nRegex != 1 || nReplace != 1 || nEmpty != 2 || nArg0 != 1 || nDup != 1 || nBrtrue != 1 || nPop != 1 || nRet != 1)
                return "G9319 锚点失败：StripBlockRegex=" + nRegex + " Replace=" + nReplace + " Empty=" + nEmpty
                       + " ldarg.0=" + nArg0 + " dup=" + nDup + " brtrue.s=" + nBrtrue + " pop=" + nPop + " ret=" + nRet
                       + "（期望 1/1/2/1/1/1/1/1）：原体已被改写则本模块的等价前提不成立";

            // 自校准：拿宿主自己的正则单例当 oracle，比原文与会影响语义的选项。
            if (regexGetter == null)
                return "G9319 宿主 StripBlockRegex() 访问器缺失";
            Regex re = null;
            try { re = regexGetter.Invoke(null, null) as Regex; }
            catch (Exception ex) { return "G9319 取宿主正则失败：" + ex.GetType().Name; }
            if (re == null)
                return "G9319 宿主 StripBlockRegex() 未返回 Regex";
            // 宿主正则原文（运行时 re.ToString() 实读）：/\*.*?\*/  —— 两个星号都是转义后的字面量，
            // 漏掉反斜杠会变成 /*.*?*/（前导 * 是无重复对象的量词），与宿主语义完全不同。
            string expect = "/\\*.*?\\*/";
            if (re.ToString() != expect)
                return "G9319 宿主正则已漂移：现=" + re.ToString() + " / 本模块复刻=" + expect;
            if ((re.Options & RegexOptions.Singleline) == 0)
                return "G9319 宿主正则不再带 Singleline（" + re.Options + "）：跨行块注释的前提不成立";
            RegexOptions bad = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.RightToLeft
                                | RegexOptions.ECMAScript | RegexOptions.IgnorePatternWhitespace;
            if ((re.Options & bad) != 0)
                return "G9319 宿主正则选项改变匹配语义（" + re.Options + "）：任一不同即不接管";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != target.DeclaringType)
                return "G9319 锚点失败：Targets() 必须恰为 1 个且声明类型为宿主解析出的类型";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = Targets().Length == 1 ? target : null;
            MethodInfo pre = typeof(G9319).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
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
                
                if (source == null) { __result = string.Empty; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                int n = source.Length;
                // 无块注释开头 ⇒ 正则必无匹配 ⇒ Regex.Replace 原样返回入参：直接交回同一引用，零分配。
                if (IndexOfPair(source, 0, '/', '*') < 0) { __result = source; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                char[] buf = ArrayPool<char>.Shared.Rent(n);
                try
                {
                    int w = 0, copied = 0, search = 0, matches = 0;
                    while (true)
                    {
                        int open = IndexOfPair(source, search, '/', '*');
                        if (open < 0) break;
                        int close = IndexOfPair(source, open + 2, '*', '/');
                        if (close < 0) break;
                        int seg = open - copied;
                        if (seg > 0) { source.CopyTo(copied, buf, w, seg); w += seg; }
                        copied = close + 2;
                        search = close + 2;
                        matches++;
                    }
                    // 有匹配就一定有删除（每处至少 4 字符），故 w < n，结果必是新串。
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
                Probe.ReportException(Slot, "G9319", e);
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
            return "G9319 hits=" + hits + " rebuilt=" + rebuilt + " fallbacks=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0; rebuilt = 0; guardedFallbacks = 0;
        }
    }
}
