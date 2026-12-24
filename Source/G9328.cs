// ============================================================================
// G9328 · 着色器默认值注解解析改零分配（免正则 Match 链与 value/Trim 子串）








//         hasErrors |= LogError($"Shader '{shaderName}' {what} has '@default' without '=' " +






//     hasErrors |= LogError($"Shader '{shaderName}' {what} has a malformed @default '{value}' " +


//   正则原文（取自宿主运行时单例，不是猜的；Validate 逐字比对，漂移即 Block）：
//     DefaultAnnotationRegex  @default\b(?<assign>\s*=)?(?<value>[^\r\n]*)
//   成本：每次调用都要 Match/Group/GroupCollection 包装对象、Groups["value"].Value 子串、
//         再一个 Trim 子串；合法路径的 TryParseDefaultLiteral 成本归 [20]（本模块用委托直调宿主原方法）。
//   本模块：注解匹配改 Span 版（仍是宿主自己的 [GeneratedRegex] 单例），value 直接在 Span 上 Trim。
//   等价性：见 Prefix 内推导；不能逐字证明等价的输入（null、无 assign 的错误路径、字面量解析失败的
//          错误路径）一律 return true 交还原版，连错误串的逐字内容与异常行为都保持原样。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9328", "着色器默认值注解解析改零分配", 1, HostGen.V17)]
    public static class G9328
    {
        public static ModuleState State;

        public const string ContractId = "G9328.Waylith.shader-default-annotation-parse.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::TryReadDefault(string,string,string,string,ref bool,ref float[],string)@0x06000F1E。\n"
            + "消除的成本路径：DefaultAnnotationRegex.Match(comment) 的对象链（Match / Group / GroupCollection）、"
            + "Groups[\"value\"].Value 子串与随后的 Trim 子串。\n"
            + "行为严格等价依据：注解正则用宿主自己的生成式单例（Validate 里逐字比对 pattern 原文、RegexOptions 与分组数），只把「取匹配对象」换成 Span 版枚举；"
            + "assign 组的可选语义（贪心空白后必有等号）与 value 组（到行尾）按 pattern 逐步复刻；字面量解析直接委托宿主原方法，不另写一份解析。\n"
            + "安全阀：① comment 为 null 一律交还原版（原版在正则 Match 上抛空引用异常，异常行为原样保留）；"
            + "② 无 assign 的错误路径、字面量解析失败的错误路径一律交还原版（错误串含插值与 DefaultExample，逐字内容由原版生成）；"
            + "③ 任何异常即计数并交还原生执行；④ 模块未启用时一行不写。\n"
            + "触发生效条件：随 uniform 块 / 顶点输入的默认值解析按需触发，无需独立遥测门。";

        // 宿主正则原文：Validate 与运行时单例逐字比对，宿主一改就 Block（本模块的等价前提）。
        private const string ExpectedAnnotationPattern = @"@default\b(?<assign>\s*=)?(?<value>[^\r\n]*)";

        private delegate bool TryParseLiteral(string glslType, string value, ref float[] components);

        private static Type hostType;
        private static MethodInfo target;
        private static Regex annotationRegex;
        private static TryParseLiteral tryParseLiteral;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;
        // ★ RimLean 特敏探针：Slot=636（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 636;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                hostType = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
                if (hostType == null) return;
                target = AccessTools.Method(hostType, "TryReadDefault",
                    new Type[] { typeof(string), typeof(string), typeof(string), typeof(string),
                                 typeof(bool).MakeByRefType(), typeof(float[]).MakeByRefType(), typeof(string) });
                annotationRegex = HostRegex("DefaultAnnotationRegex");
                MethodInfo lit = AccessTools.Method(hostType, "TryParseDefaultLiteral",
                    new Type[] { typeof(string), typeof(string), typeof(float[]).MakeByRefType() });
                if (lit != null)
                    tryParseLiteral = (TryParseLiteral)Delegate.CreateDelegate(typeof(TryParseLiteral), lit);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9328", e);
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
            MethodInfo pre = typeof(G9328).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (harmony == null || target == null || pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致：补丁框架按名绑定，改名即静默挂 0 个。
        private static bool Prefix(string shaderName, string what, string glslType, string comment,
                                   ref bool hasErrors, ref float[] components, string alternateType,
                                   ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                components = Array.Empty<float>();
                // null 会让原版在 Regex::Match 上抛 ArgumentNullException：不接管，保持异常原样。
                if (comment == null) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }
                if (annotationRegex == null || tryParseLiteral == null) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }

                ReadOnlySpan<char> c = comment.AsSpan();
                int at = FindAnnotation(c);
                if (at < 0) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                int p = at + 8;                                  // "@default".Length
                int ws = p;
                while (ws < c.Length && IsRegexWhitespace(c[ws])) ws++;
                
                if (ws >= c.Length || c[ws] != '=') { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return true; }   // 错误串由原版逐字生成

                int vs = ws + 1;
                int ve = vs;
                while (ve < c.Length && c[ve] != '\r' && c[ve] != '\n') ve++;
                // 等价 Groups["value"].Value.Trim()：String::Trim 与 MemoryExtensions::Trim 同按 char.IsWhiteSpace。
                string text = new string(c.Slice(vs, ve - vs).Trim());

                float[] comps = components;
                if (tryParseLiteral(glslType, text, ref comps))
                {
                    components = comps; __result = true; if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                if (alternateType != null && tryParseLiteral(alternateType, text, ref comps))
                {
                    components = comps; __result = true; if (meter) ModuleProbe.Hit(Slot); hits++;
                    return false;
                }
                // 走到 malformed 错误路径：错误串与 hasErrors 由原版处置（本模块不另写一份）。
                if (meter) ModuleProbe.Fallback(Slot);
                fallbacks++;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9328", e);
                fallbacks++;
                return true; // Fail-safe：任何异常都回落原生执行
            }
        }

        // 复刻 @default\b 的左起第一个匹配位置：字面量 + 词边界（边界只看后继字符，因前驱恒为 't'）。
        private static int FindAnnotation(ReadOnlySpan<char> s)
        {
            for (int i = 0; i + 8 <= s.Length; i++)
            {
                if (s[i] != '@') continue;
                if (!s.Slice(i, 8).SequenceEqual("@default".AsSpan())) continue;
                int end = i + 8;
                if (end >= s.Length || !IsRegexWordChar(s[end])) return i;
            }
            return -1;
        }

        // 正则 \w 的集合：[\p{Ll}\p{Lu}\p{Lt}\p{Lo}\p{Lm}\p{Mn}\p{Nd}\p{Pc}]。
        private static bool IsRegexWordChar(char c)
        {
            switch (char.GetUnicodeCategory(c))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.DecimalDigitNumber:
                case UnicodeCategory.ConnectorPunctuation:
                    return true;
                default:
                    return false;
            }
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
                return "G9328 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            if (hostType == null)
                return "G9328 宿主类型缺失：Waylith.Rendering.ShaderMetadataParser";
            if (target == null)
                return "G9328 目标方法缺失：ShaderMetadataParser::TryReadDefault(string, string, string, string, ref bool, ref float[], string)";
            if (!target.IsStatic)
                return "G9328 目标不再是静态方法（绑定形态变了：静态方法首参才占 __0）";
            if (target.ReturnType != typeof(bool))
                return "G9328 目标返回类型=" + target.ReturnType.Name + "，要求 bool";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 7
                || ps[0].Name != "shaderName" || ps[0].ParameterType != typeof(string)
                || ps[1].Name != "what" || ps[1].ParameterType != typeof(string)
                || ps[2].Name != "glslType" || ps[2].ParameterType != typeof(string)
                || ps[3].Name != "comment" || ps[3].ParameterType != typeof(string)
                || ps[4].Name != "hasErrors" || ps[4].ParameterType != typeof(bool).MakeByRefType()
                || ps[5].Name != "components" || ps[5].ParameterType != typeof(float[]).MakeByRefType()
                || ps[6].Name != "alternateType" || ps[6].ParameterType != typeof(string))
                return "G9328 目标签名异常：要求 (string shaderName, string what, string glslType, string comment, ref bool hasErrors, ref float[] components, string alternateType)";

            MethodInfo pre = typeof(G9328).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9328 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 8
                || pp[0].Name != "shaderName" || pp[0].ParameterType != typeof(string)
                || pp[1].Name != "what" || pp[1].ParameterType != typeof(string)
                || pp[2].Name != "glslType" || pp[2].ParameterType != typeof(string)
                || pp[3].Name != "comment" || pp[3].ParameterType != typeof(string)
                || pp[4].Name != "hasErrors" || pp[4].ParameterType != typeof(bool).MakeByRefType()
                || pp[5].Name != "components" || pp[5].ParameterType != typeof(float[]).MakeByRefType()
                || pp[6].Name != "alternateType" || pp[6].ParameterType != typeof(string)
                || pp[7].Name != "__result" || pp[7].ParameterType != typeof(bool).MakeByRefType())
                return "G9328 Prefix 签名必须逐字形参名与宿主一致并以 (ref bool __result) 收尾：补丁按名绑定";

            if (tryParseLiteral == null)
                return "G9328 宿主 TryParseDefaultLiteral(string, string, ref float[]) 不可绑定（Delegate.CreateDelegate 失败）";

            
            int nAnn = S062IlScan.CountCall(target, "DefaultAnnotationRegex", null);
            int nMatch = S062IlScan.CountCall(target, "Match", "Regex");
            int nEmpty = S062IlScan.CountCall(target, "Empty", null);
            int nLit = S062IlScan.CountCall(target, "TryParseDefaultLiteral", null);
            int nLog = S062IlScan.CountCall(target, "LogError", null);
            int nEx = S062IlScan.CountCall(target, "DefaultExample", null);
            int nItem = S062IlScan.CountCall(target, "get_Item", "GroupCollection");
            int nTrim = S062IlScan.CountCall(target, "Trim", "String");
            int nAssignLit = S062IlScan.CountLdstr(target, "assign");
            int nValueLit = S062IlScan.CountLdstr(target, "value");
            if (nAnn < 0 || nMatch < 0 || nEmpty < 0 || nLit < 0 || nLog < 0 || nEx < 0
                || nItem < 0 || nTrim < 0 || nAssignLit < 0 || nValueLit < 0)
                return "G9328 方法体不可读（IL 解码失败）";
            if (nAnn != 1 || nMatch != 1 || nEmpty != 1 || nLit != 2 || nLog != 2 || nEx != 2 || nTrim != 1)
                return "G9328 锚点失败：DefaultAnnotationRegex=" + nAnn + " Match=" + nMatch + " Empty=" + nEmpty
                       + " TryParseDefaultLiteral=" + nLit + " LogError=" + nLog + " DefaultExample=" + nEx
                       + " Trim=" + nTrim
                       + "，要求 1/1/1/2/2/2/1（原体已被改写则本模块的等价前提不成立）";
            if (nAssignLit != 1 || nValueLit != 1)
                return "G9328 锚点失败：ldstr assign=" + nAssignLit + " value=" + nValueLit + "，要求各 1";
            // Groups.get_Item 自校准（2026-12-15 实测=2，早期写死 3）：方法体只按名取 assign/value 两组，
            
            if (nItem != nAssignLit + nValueLit)
                return "G9328 锚点失败：Groups.get_Item=" + nItem + "，要求 = assign+value 组名数 " + (nAssignLit + nValueLit) + "（自校准）";

            if (annotationRegex == null)
                return "G9328 宿主 DefaultAnnotationRegex() 访问器缺失";
            if (annotationRegex.ToString() != ExpectedAnnotationPattern)
                return "G9328 宿主注解正则已漂移：现=" + annotationRegex.ToString();
            RegexOptions bad = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline
                                | RegexOptions.RightToLeft | RegexOptions.ECMAScript | RegexOptions.ExplicitCapture;
            if ((annotationRegex.Options & bad) != 0)
                return "G9328 宿主注解正则选项改变匹配语义（" + annotationRegex.Options + "）：大小写/单行/从右往左/组编号任一不同即不接管";
            if (annotationRegex.GetGroupNumbers().Length != 3)
                return "G9328 宿主注解正则分组数=" + annotationRegex.GetGroupNumbers().Length + "，要求 3（0 全匹配 + assign + value）";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != hostType)
                return "G9328 锚点失败：Targets() 必须恰为 1 个且声明类型为宿主解析出的类型";
            return null;
        }

        public static void Clear()
        {
            hits = 0; fallbacks = 0;
        }

        public static string Report()
        {
            return "G9328 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
