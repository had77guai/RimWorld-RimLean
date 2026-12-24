// ============================================================================
// G9327 · 着色器默认值字面量解析改零分配（免正则 Match 链 / Split / Trim / Parse 子串）


























//   正则原文（取自宿主运行时单例，不是猜的；Validate 逐字比对，漂移即 Block）：
//     LeadingNumberRegex      ^[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?[fFuU]?(?![A-Za-z0-9_.(])
//     ConstructorLiteralRegex ^\s*(?<type>[a-z]+[234])\s*\((?<args>[^)]*)\)
//     FullNumberRegex         ^[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?[fFuU]?$
//     ParseFloat 的 TrimEnd 字符集从 FieldRVA 实读为 { 'f', 'F', 'u', 'U' }，


//         ParseFloat 内部每次调用的 new char[4] + TrimEnd 子串。
//   本模块：正则匹配改 Span 版（仍用宿主自己那三个 [GeneratedRegex] 单例，语义不可能分叉），
//          args 逐段在 Span 上切、Trim 在 Span 上做、数值解析走 Span 版 TryParse。
//   等价性：见 Prefix 内推导；不能逐字证明等价的输入（null、解析失败）一律 return true 交还原版，
//          连异常行为都保持原样。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9327", "着色器默认值字面量解析改零分配", 1, HostGen.V17)]
    public static class G9327
    {
        public static ModuleState State;

        public const string ContractId = "G9327.Waylith.shader-default-literal-parse.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::TryParseDefaultLiteral(string,string,ref float[])@0x06000F1F。\n"
            + "消除的成本路径：LeadingNumberRegex / ConstructorLiteralRegex / FullNumberRegex 三处 Match 的对象链（Match / Group / GroupCollection）、"
            + "Groups[\"args\"].Value.Split(',') 的 string[] 与每段子串、每段 Trim 的子串，以及 ParseFloat 每次调用的 new char[4] + TrimEnd 子串。\n"
            + "行为严格等价依据：三个正则都用宿主自己的生成式单例（Validate 里逐字比对 pattern 原文与会影响语义的 RegexOptions），只把「取匹配对象」换成 Span 版枚举；"
            + "命名组 type/args 由已成功的整段匹配按 pattern 结构唯一反推；数值解析复刻 ParseFloat 的 TrimEnd('f','F','u','U') + 单精度解析（NumberStyles.Float, InvariantCulture）。\n"
            + "安全阀：① value 为 null 一律交还原版（原版在正则 Match 上抛空引用异常，异常行为原样保留）；"
            + "② 数值解析失败一律交还原版（原版此处抛格式异常）；③ 任何异常即计数并交还原生执行；④ 模块未启用时一行不写。\n"
            + "触发生效条件：随着色器元数据解析按需触发，无需独立遥测门。";

        // 宿主正则原文：Validate 与运行时单例逐字比对，宿主一改就 Block（本模块的等价前提）。
        private const string ExpectedLeadingPattern = @"^[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?[fFuU]?(?![A-Za-z0-9_.(])";
        private const string ExpectedCtorPattern = @"^\s*(?<type>[a-z]+[234])\s*\((?<args>[^)]*)\)";
        private const string ExpectedFullPattern = @"^[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?[fFuU]?$";

        private static Type hostType;
        private static MethodInfo target;
        private static Regex leadingRegex;
        private static Regex ctorRegex;
        private static Regex fullRegex;
        private static Func<string, int> componentCount;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;
        // ★ RimLean 特敏探针：Slot=635（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 635;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                hostType = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
                if (hostType == null) return;
                target = AccessTools.Method(hostType, "TryParseDefaultLiteral",
                                            new Type[] { typeof(string), typeof(string), typeof(float[]).MakeByRefType() });
                leadingRegex = HostRegex("LeadingNumberRegex");
                ctorRegex = HostRegex("ConstructorLiteralRegex");
                fullRegex = HostRegex("FullNumberRegex");
                MethodInfo cc = AccessTools.Method(hostType, "GetComponentCount", new Type[] { typeof(string) });
                if (cc != null)
                    componentCount = (Func<string, int>)Delegate.CreateDelegate(typeof(Func<string, int>), cc);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9327", e);
                // 解析失败不在本处清空已解出的成员：Validate 逐项判空并给出精确原因，
                // 清空 target 会把「某个访问器取不到」误报成「目标方法缺失」。
            }
        }

        
        private static Regex HostRegex(string name)
        {
            MethodInfo mi = hostType == null ? null : AccessTools.Method(hostType, name, Type.EmptyTypes);
            if (mi == null) return null;
            return mi.Invoke(null, null) as Regex;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return target != null ? new MethodBase[] { target } : new MethodBase[0];
        }

        // 安装形态：目标方法与正则都在运行期解析，故显式挂补丁（Install 序），不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo pre = typeof(G9327).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (harmony == null || target == null || pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（glslType / value / components）：补丁框架按名绑定，改名即静默挂 0 个。
        private static bool Prefix(string glslType, string value, ref float[] components, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                components = Array.Empty<float>();
                // null 会让原版在 Regex::Match 上抛 ArgumentNullException：不接管，保持异常原样。
                if (value == null) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }

                int count = componentCount(glslType);
                if (count == 0) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                ReadOnlySpan<char> v = value.AsSpan();

                if (count == 1)
                {
                    // 与 LeadingNumberRegex().Match(value) 同一个单例、同一匹配语义，只是不建 Match 对象。
                    int idx, len;
                    if (!TryFirstMatch(leadingRegex, v, out idx, out len)) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }
                    float f;
                    // 单分量分支原版会抛异常的情形（格式串）交还原版。
                    if (!TryParseComponent(v.Slice(idx, len), out f)) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                    components = new float[] { f };
                    __result = true; if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }

                int mi0, ml0;
                if (!TryFirstMatch(ctorRegex, v, out mi0, out ml0)) { __result = false; hits++; return false; }
                ReadOnlySpan<char> whole = v.Slice(mi0, ml0);

                // 命名组 type/args 的唯一反推：pattern 是 ^\s*(?<type>[a-z]+[234])\s*\((?<args>[^)]*)\)，
                // 整段已匹配成功 ⇒ 结构固定（[a-z]+ 只能用字母、其后必是 2/3/4、再可有空白、'(' 起、')' 收）。
                int p = 0;
                while (p < whole.Length && IsRegexWhitespace(whole[p])) p++;
                int typeStart = p;
                while (p < whole.Length && whole[p] >= 'a' && whole[p] <= 'z') p++;
                if (p == typeStart || p >= whole.Length) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                char last = whole[p];
                if (last < '2' || last > '4') { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                int typeEnd = p + 1;
                p = typeEnd;
                while (p < whole.Length && IsRegexWhitespace(whole[p])) p++;
                if (p >= whole.Length || whole[p] != '(') { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                int argsStart = p + 1;
                int argsLen = whole.Length - argsStart - 1;   // 整段必以 ')' 收尾
                if (argsLen < 0) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }

                // 原版：Groups["type"].Value.Equals(glslType, StringComparison.Ordinal)
                if (!whole.Slice(typeStart, typeEnd - typeStart).SequenceEqual(glslType.AsSpan()))
                {
                    __result = false; if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }

                ReadOnlySpan<char> args = whole.Slice(argsStart, argsLen);
                // 原版 String::Split(char) 保留空段：段数 = 逗号数 + 1。
                int segCount = 1;
                for (int i = 0; i < args.Length; i++) if (args[i] == ',') segCount++;
                if (segCount != 1 && segCount != count) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                float[] arr = new float[segCount];
                int segStart = 0;
                for (int k = 0; k < segCount; k++)
                {
                    int comma = args.Slice(segStart).IndexOf(',');
                    int segLen = comma < 0 ? args.Length - segStart : comma;
                    // String::Trim 与 MemoryExtensions::Trim 都按 char.IsWhiteSpace 剥，语义相同。
                    ReadOnlySpan<char> seg = args.Slice(segStart, segLen).Trim();
                    if (!fullRegex.IsMatch(seg)) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }
                    float f;
                    if (!TryParseComponent(seg, out f)) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                    arr[k] = f;
                    segStart += segLen + 1;
                }

                if (arr.Length != 1 || glslType.StartsWith("mat", StringComparison.Ordinal))
                {
                    components = arr;
                }
                else
                {
                    // 单值广播：原版 new float[count] + Array.Fill(components, arr[0])
                    float[] filled = new float[count];
                    Array.Fill(filled, arr[0]);
                    components = filled;
                }
                __result = true; if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9327", e);
                fallbacks++;
                return true; // Fail-safe：任何异常都回落原生执行
            }
        }

        // 取宿主正则的左起第一个匹配（等价 Match，但不创建 Match/Group 对象）。
        private static bool TryFirstMatch(Regex re, ReadOnlySpan<char> input, out int index, out int length)
        {
            index = 0; length = 0;
            if (re == null) return false;
            foreach (var m in re.EnumerateMatches(input))
            {
                index = m.Index; length = m.Length;
                return true;
            }
            return false;
        }

        // 复刻 ParseFloat：TrimEnd('f','F','u','U') 后 Single.Parse(NumberStyles.Float, InvariantCulture)。
        private static bool TryParseComponent(ReadOnlySpan<char> s, out float f)
        {
            int end = s.Length;
            while (end > 0)
            {
                char c = s[end - 1];
                if (c == 'f' || c == 'F' || c == 'u' || c == 'U') end--;
                else break;
            }
            return float.TryParse(s.Slice(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out f);
        }

        // 正则 \s 的集合：[ \t\n\v\f\r\u0085] ∪ \p{Z}（与 char.IsWhiteSpace 不等价的几个分隔符单独处理）。
        private static bool IsRegexWhitespace(char c)
        {
            switch (c)
            {
                case ' ': case '\t': case '\n': case '\v': case '\f': case '\r': case '\u0085':
                    return true;
            }
            if (c < (char)0x80) return false;
            UnicodeCategory uc = char.GetUnicodeCategory(c);
            return uc == UnicodeCategory.SpaceSeparator || uc == UnicodeCategory.LineSeparator
                   || uc == UnicodeCategory.ParagraphSeparator;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9327 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            if (hostType == null)
                return "G9327 宿主类型缺失：Waylith.Rendering.ShaderMetadataParser";
            if (target == null)
                return "G9327 目标方法缺失：ShaderMetadataParser::TryParseDefaultLiteral(string, string, ref float[])";
            if (!target.IsStatic)
                return "G9327 目标不再是静态方法（绑定形态变了：静态方法首参才占 __0）";
            if (target.ReturnType != typeof(bool))
                return "G9327 目标返回类型=" + target.ReturnType.Name + "，要求 bool";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 3
                || ps[0].Name != "glslType" || ps[0].ParameterType != typeof(string)
                || ps[1].Name != "value" || ps[1].ParameterType != typeof(string)
                || ps[2].Name != "components" || ps[2].ParameterType != typeof(float[]).MakeByRefType())
                return "G9327 目标签名异常：要求 (string glslType, string value, ref float[] components)";

            MethodInfo pre = typeof(G9327).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9327 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4
                || pp[0].Name != "glslType" || pp[0].ParameterType != typeof(string)
                || pp[1].Name != "value" || pp[1].ParameterType != typeof(string)
                || pp[2].Name != "components" || pp[2].ParameterType != typeof(float[]).MakeByRefType()
                || pp[3].Name != "__result" || pp[3].ParameterType != typeof(bool).MakeByRefType())
                return "G9327 Prefix 签名必须逐字为 (string glslType, string value, ref float[] components, ref bool __result)：补丁按名绑定";

            if (componentCount == null)
                return "G9327 宿主 GetComponentCount(string) 不可绑定（Delegate.CreateDelegate 失败）";

            
            int nCount = S062IlScan.CountCall(target, "GetComponentCount", null);
            int nLead = S062IlScan.CountCall(target, "LeadingNumberRegex", null);
            int nCtor = S062IlScan.CountCall(target, "ConstructorLiteralRegex", null);
            int nFull = S062IlScan.CountCall(target, "FullNumberRegex", null);
            int nParse = S062IlScan.CountCall(target, "ParseFloat", null);
            int nMatch = S062IlScan.CountCall(target, "Match", "Regex");
            int nSplit = S062IlScan.CountCall(target, "Split", "String");
            int nTrim = S062IlScan.CountCall(target, "Trim", "String");
            int nFill = S062IlScan.CountCall(target, "Fill", null);
            int nEmpty = S062IlScan.CountCall(target, "Empty", null);
            int nTypeLit = S062IlScan.CountLdstr(target, "type");
            int nArgsLit = S062IlScan.CountLdstr(target, "args");
            int nMatLit = S062IlScan.CountLdstr(target, "mat");
            if (nCount < 0 || nLead < 0 || nCtor < 0 || nFull < 0 || nParse < 0 || nMatch < 0
                || nSplit < 0 || nTrim < 0 || nFill < 0 || nEmpty < 0
                || nTypeLit < 0 || nArgsLit < 0 || nMatLit < 0)
                return "G9327 方法体不可读（IL 解码失败）";
            if (nCount != 1 || nLead != 1 || nCtor != 1 || nFull != 1 || nParse != 2
                || nMatch != 2 || nSplit != 1 || nTrim != 1 || nFill != 1 || nEmpty != 1)
                return "G9327 锚点失败：GetComponentCount=" + nCount + " Leading=" + nLead + " Ctor=" + nCtor
                       + " Full=" + nFull + " ParseFloat=" + nParse + " Match=" + nMatch + " Split=" + nSplit
                       + " Trim=" + nTrim + " Fill=" + nFill + " Empty=" + nEmpty
                       + "，要求 1/1/1/1/2/2/1/1/1/1（原体已被改写则本模块的等价前提不成立）";
            if (nTypeLit != 1 || nArgsLit != 1 || nMatLit != 1)
                return "G9327 锚点失败：ldstr type=" + nTypeLit + " args=" + nArgsLit + " mat=" + nMatLit + "，要求各 1";

            if (leadingRegex == null || ctorRegex == null || fullRegex == null)
                return "G9327 宿主正则访问器缺失（LeadingNumberRegex / ConstructorLiteralRegex / FullNumberRegex）";
            if (leadingRegex.ToString() != ExpectedLeadingPattern)
                return "G9327 宿主 LeadingNumberRegex 已漂移：现=" + leadingRegex.ToString();
            if (ctorRegex.ToString() != ExpectedCtorPattern)
                return "G9327 宿主 ConstructorLiteralRegex 已漂移：现=" + ctorRegex.ToString();
            if (fullRegex.ToString() != ExpectedFullPattern)
                return "G9327 宿主 FullNumberRegex 已漂移：现=" + fullRegex.ToString();
            RegexOptions bad = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline
                                | RegexOptions.RightToLeft | RegexOptions.ECMAScript | RegexOptions.ExplicitCapture;
            if ((leadingRegex.Options & bad) != 0 || (ctorRegex.Options & bad) != 0 || (fullRegex.Options & bad) != 0)
                return "G9327 宿主正则选项改变匹配语义（" + leadingRegex.Options + " / " + ctorRegex.Options
                       + " / " + fullRegex.Options + "）：大小写/单行/从右往左/组编号任一不同即不接管";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != hostType)
                return "G9327 锚点失败：Targets() 必须恰为 1 个且声明类型为宿主解析出的类型";
            return null;
        }

        public static void Clear()
        {
            hits = 0; fallbacks = 0;
        }

        public static string Report()
        {
            return "G9327 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
