using System;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    // ======================================================================
    // G9326 · 着色器可变形状解析免正则对象（Tier_S1_Fast · S1_P137）
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // 宿主当前正则（Validate 会回读逐字比对，一旦变更即 Block）：
    //   ^(?:(?<scalar>float|int|uint|bool|double)|(?<prefix>[iubd]?)vec(?<size>[234])
    //     |(?<prefix>d?)mat(?<columns>[234])(?:x(?<rows>[234]))?)$
    //
    // 消除的成本：每次调用一个 Match 对象分配 + 38 次 Group/Capture 链访问。
    // 机制：Prefix 用 Span 手写扫描，按原正则的分支顺序（含可选前缀的贪心-回退顺序）逐字复刻，
    //       只读字符、不建 Match、不取 Group。
    // 严格等价：只在能完全确定结果时接管；含换行（.NET 的 $ 允许末尾换行）等手写不复刻的边界一律交还原版；
    //       PropertyName 无关；出参写回顺序与原体一致（slotCount 入口无条件写 1）。
    // 安全阀：Gate 关闭 / type 为 null（原版 Match(null) 抛参数为空）/ 任何异常 => fallbacks++ 且 return true。
    // ======================================================================
    [LeanModule("G9326", "着色器可变形状解析免正则对象", 1, HostGen.V17)]
    public static class G9326
    {
        public static ModuleState State;
        private const int Slot = 686;

        public const string ContractId = "G9326.Waylith.shader-metadata-try-get-varying-shape.v1";

        public const string ContractDescription =
            "改什么：ShaderMetadataParser::TryGetVaryingShape(string, ref char, ref int, ref int)@0x06000F14"
            + "（当前方法体 327B / 119 指令 / 38 次调用 / 0 次 newobj）用 VaryingTypeRegex.Match(type) 取 scalar/prefix/size/columns/rows 五组。\n"
            + "\n"
            + "怎么保证行为不变：改为 Span 手写扫描，逐字复刻宿主当前正则的三个分支与可选前缀的贪心回退顺序，"
            + "出参写回顺序与原体一致；Validate 回读宿主当前正则逐字比对并对全样例与原生双跑（四出参 + 返回值逐个相等）。\n"
            + "好处：消除每次调用一个 Match 对象与 38 次 Group/Capture 链访问。\n"
            + "安全网：正则变更、双跑不一致、含换行等边界、type 为 null、任何异常，一律回落原生执行。";

        // 宿主当前正则原文：手写解析就是它的等价重写，变了必须 Block 而不是继续猜。
        private const string ExpectedPattern =
            "^(?:(?<scalar>float|int|uint|bool|double)|(?<prefix>[iubd]?)vec(?<size>[234])|(?<prefix>d?)mat(?<columns>[234])(?:x(?<rows>[234]))?)$";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;

        private enum Outcome { NotHandled, NoMatch, Match }

        private struct Parsed
        {
            public char BaseType;   // 与原版 baseType 同值
            public int Columns;     // -1 = 该组未参与
            public int Rows;        // -1 = 该组未参与
            public int Size;        // -1 = 该组未参与
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(
                typeof(ShaderMetadataParser),
                "TryGetVaryingShape",
                new[] { typeof(string), typeof(char).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂补丁（Core 的安装序会优先调用本方法）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9326).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static bool IsPrefixChar(char c) { return c == 'i' || c == 'u' || c == 'b' || c == 'd'; }

        private static bool IsDigit234(char c) { return c == '2' || c == '3' || c == '4'; }

        private static bool Lit(ReadOnlySpan<char> s, string lit) { return s.SequenceEqual(lit.AsSpan()); }

        // 分支 2：(?<prefix>[iubd]?)vec(?<size>[234])
        private static bool TryVecSize(ReadOnlySpan<char> s, int start, char baseType, out Parsed p)
        {
            p = default(Parsed);
            p.BaseType = baseType;
            p.Columns = p.Rows = -1;
            p.Size = -1;
            if (s.Length - start != 4) return false;
            if (s[start] != 'v' || s[start + 1] != 'e' || s[start + 2] != 'c') return false;
            if (!IsDigit234(s[start + 3])) return false;
            p.Size = s[start + 3] - '0';
            return true;
        }

        // 分支 3：(?<prefix>d?)mat(?<columns>[234])(?:x(?<rows>[234]))?
        private static bool TryMat(ReadOnlySpan<char> s, int start, char baseType, out Parsed p)
        {
            p = default(Parsed);
            p.BaseType = baseType;
            p.Columns = p.Rows = -1;
            p.Size = -1;
            int n = s.Length - start;
            if (n < 4) return false;
            if (s[start] != 'm' || s[start + 1] != 'a' || s[start + 2] != 't') return false;
            if (!IsDigit234(s[start + 3])) return false;
            p.Columns = s[start + 3] - '0';
            if (n == 4) return true;
            if (n == 6 && s[start + 4] == 'x' && IsDigit234(s[start + 5]))
            {
                p.Rows = s[start + 5] - '0';
                return true;
            }
            return false;
        }

        // 只接管「可完全确定」的输入：字母数字串。含换行/回车一律不接管（.NET 的 $ 允许末尾换行，手写不复刻）。
        private static Outcome Parse(ReadOnlySpan<char> s, out Parsed p)
        {
            p = default(Parsed);
            p.BaseType = 'f';
            p.Columns = p.Rows = -1;
            p.Size = -1;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\n' || c == '\r') return Outcome.NotHandled;
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return Outcome.NoMatch;
            }
            // 分支 1：scalar（按原交替顺序）
            if (Lit(s, "float")) { p.BaseType = 'f'; return Outcome.Match; }
            if (Lit(s, "int")) { p.BaseType = 'i'; return Outcome.Match; }
            if (Lit(s, "uint")) { p.BaseType = 'u'; return Outcome.Match; }
            if (Lit(s, "bool")) { p.BaseType = 'b'; return Outcome.Match; }
            if (Lit(s, "double")) { p.BaseType = 'd'; return Outcome.Match; }
            // 分支 2：前缀先贪心（有则试），失败再回退到空前缀
            if (s.Length > 0 && IsPrefixChar(s[0]) && TryVecSize(s, 1, s[0], out p)) return Outcome.Match;
            if (TryVecSize(s, 0, 'f', out p)) return Outcome.Match;
            // 分支 3：同上
            if (s.Length > 0 && s[0] == 'd' && TryMat(s, 1, 'd', out p)) return Outcome.Match;
            if (TryMat(s, 0, 'f', out p)) return Outcome.Match;
            return Outcome.NoMatch;
        }

        // 返回 true = 已接管（result 即原版应返回的值，四个出参已按原版写回）；
        // 返回 false = 本实现不接管，交还原版执行。
        private static bool Apply(string type, ref char baseType, ref int slotCount, ref int components, out bool result)
        {
            result = false;
            slotCount = 1;              // 原版入口无条件写 1（失败分支也不改它）
            if (type == null) return false; // 原版 Match(null) 抛参数为空：交还原生以保持逐字行为
            Parsed p;
            Outcome oc = Parse(type.AsSpan(), out p);
            if (oc == Outcome.NotHandled) return false;
            if (oc == Outcome.NoMatch)
            {
                baseType = '\0';
                components = 0;
                return true;
            }
            baseType = p.BaseType;
            if (baseType == 'd')
            {
                components = 0;         // 原版：d 前缀一律判失败（先于 columns 处理）
                return true;
            }
            if (p.Columns >= 0)
            {
                slotCount = p.Columns;
                components = p.Rows >= 0 ? p.Rows : slotCount;
                result = true;
                return true;
            }
            components = p.Size >= 0 ? p.Size : 1;
            result = true;
            return true;
        }

        private static bool Prefix(string type, ref char baseType, ref int slotCount, ref int components, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool result;
                if (!Apply(type, ref baseType, ref slotCount, ref components, out result)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9326", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9326 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9326 目标方法缺失：ShaderMetadataParser::TryGetVaryingShape(string, ref char, ref int, ref int)";
            if (!targetMethod.IsStatic)
                return "G9326 目标极性错误：TryGetVaryingShape 应为静态方法（不得按实例方法绑定 __instance）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9326 目标返回类型异常：要求 bool";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType != typeof(string)
                || ps[1].ParameterType != typeof(char).MakeByRefType()
                || ps[2].ParameterType != typeof(int).MakeByRefType()
                || ps[3].ParameterType != typeof(int).MakeByRefType())
                return "G9326 目标签名异常：要求 (string, ref char, ref int, ref int)";
            if (ps[0].Name != "type" || ps[1].Name != "baseType" || ps[2].Name != "slotCount" || ps[3].Name != "components")
                return "G9326 目标形参名异常（补丁按名绑定，不符即静默挂 0 个）："
                    + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name + "/" + ps[3].Name;

            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9326 目标方法体不可读";
            // 结构自校准（实测：只有 Match 一个局部变量）。
            if (body.LocalVariables.Count != 1)
                return "G9326 目标局部变量数=" + body.LocalVariables.Count + "，要求 1（原体只有 Match 一个局部）";

            // 正则自校准：手写解析复刻的是宿主当前这个 pattern，变了就不能继续猜。
            MethodInfo rxGetter = AccessTools.Method(typeof(ShaderMetadataParser), "VaryingTypeRegex", Type.EmptyTypes);
            if (rxGetter == null)
                return "G9326 正则访问器缺失：ShaderMetadataParser::VaryingTypeRegex()";
            Regex rx;
            try
            {
                rx = rxGetter.Invoke(null, null) as Regex;
            }
            catch (Exception e)
            {
                Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                return "G9326 正则取用异常：" + inner.Message;
            }
            if (rx == null)
                return "G9326 正则取用失败：VaryingTypeRegex() 未返回 Regex";
            if (rx.ToString() != ExpectedPattern)
                return "G9326 宿主当前正则已变更，手写解析不再等价：" + rx.ToString();

            // 双跑校准：本实现接管的样例，其四出参与返回值必须与原版逐个相等。
            string[] samples =
            {
                "", "f", "i", "d", "x", "2",
                "float", "int", "uint", "bool", "double",
                "floa", "floatt", "doubl", "double2", "int2", "uint4", "bool2",
                "vec2", "vec3", "vec4", "vec5", "vec", "ivec2", "uvec3", "bvec4", "dvec2", "dvec4",
                "ivec", "uvec", "dvec", "ivec5", "vec22",
                "mat2", "mat3", "mat4", "mat0", "mat", "mat2x2", "mat2x3", "mat3x2", "mat4x4",
                "mat2x", "mat2x5", "mat23", "mat2x33", "dmat2", "dmat3x3", "dmat4x4", "ddmat2",
                "Float", "VEC2", "mat2X3", "vec2 ", " vec2", "float ", " float",
                "vec2\n", "mat2x3\n"
            };
            for (int i = 0; i < samples.Length; i++)
            {
                string s = samples[i];
                object[] args = new object[] { s, '\0', 0, 0 };
                bool expOk;
                try
                {
                    expOk = (bool)mi.Invoke(null, args);
                }
                catch (TargetInvocationException)
                {
                    continue; // 原版自身抛异常时不参与校准
                }
                char expBase = (char)args[1];
                int expSlot = (int)args[2];
                int expComp = (int)args[3];

                char myBase = '\0';
                int mySlot = 0;
                int myComp = 0;
                bool myOk;
                if (!Apply(s, ref myBase, ref mySlot, ref myComp, out myOk)) continue; // 本实现不接管
                if (myOk != expOk || myBase != expBase || mySlot != expSlot || myComp != expComp)
                    return "G9326 双跑校准不通过：样例[" + i + "]=\"" + s + "\" 原版(" + expOk + "," + (int)expBase + ","
                        + expSlot + "," + expComp + ") vs 本实现(" + myOk + "," + (int)myBase + "," + mySlot + "," + myComp + ")";
            }

            MethodInfo mPre = typeof(G9326).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null)
                return "G9326 Prefix 方法缺失";
            ParameterInfo[] pp = mPre.GetParameters();
            if (mPre.ReturnType != typeof(bool) || pp.Length != 5
                || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(char).MakeByRefType()
                || pp[2].ParameterType != typeof(int).MakeByRefType()
                || pp[3].ParameterType != typeof(int).MakeByRefType()
                || pp[4].ParameterType != typeof(bool).MakeByRefType())
                return "G9326 Prefix 签名异常：要求 bool Prefix(string, ref char, ref int, ref int, ref bool)";
            if (pp[0].Name != "type" || pp[1].Name != "baseType" || pp[2].Name != "slotCount"
                || pp[3].Name != "components" || pp[4].Name != "__result")
                return "G9326 Prefix 形参名异常：须与宿主逐字一致并含 __result";
            return null;
        }

        public static void Clear()
        {
            hits = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9326 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
