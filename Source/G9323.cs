// ============================================================================
// G9323 · 着色器 layout location 解析改 Span 直扫（免正则 Match 链与子串分配）









//   正则原文（从程序集里取出，不是猜的）：(?:^|,)\s*location\s*=\s*(\d+)
//   成本：每次调用都要 Match 对象 + Groups/Group 包装 + Groups[1].Value 的子串分配。

//   等价性：见 Prefix 内的语义推导；凡是本模块不能逐字证明等价的输入（null、无命中、
//         非 ASCII、非纯数字、超长数字串）一律 return true 交还原版，连异常行为都保持原样。
// ============================================================================
using System;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9323", "着色器 layout location 解析改 Span 直扫（免正则与子串分配）", 1, HostGen.V17)]
    public static class G9323
    {
        public static ModuleState State;
        private const int Slot = 633;

        public const string ContractId = "G9323.Waylith.shader-layout-location-span-scan.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::TryGetLayoutLocation(string,ref int)@0x06000F2C。\n"
            + "消除的成本路径：LayoutLocationRegex.Match(layout).Groups[1].Value 整条链——正则 Match 对象、"
            + "Groups/Group 包装对象，以及 Groups[1].Value 返回的子串分配；改为在入参字符串上直接定位第 1 组的"
            + "字符区间，并用整数累加复刻 int.TryParse(string, out int) 的取值语义。\n"
            + "行为严格等价依据：复刻的正则是 (?:^|,)\\s*location\\s*=\\s*(\\d+)（Validate 里运行时从宿主"
            + "LayoutLocationRegex 取回原文逐字比对，并对影响语义的 RegexOptions 做门禁）。左起第一个匹配位置"
            + "的扫描顺序、\\s* 的贪心与回溯结果、\\d+ 的贪心都按正则语义逐步复刻；数字解析只在第 1 组为纯 ASCII "
            + "数字且长度 ≤ 10 时接手，溢出判 false 且 out 置 0，与 int.TryParse 一致。\n"
            + "安全阀：① 入参 null、无命中、含非 ASCII、非纯数字、长度 > 10 一律交还原版（原版该抛的异常照抛）；"
            + "② 量到任何异常即计数并交还原生执行；③ 模块未启用时一行不写。\n"
            + "触发生效条件：随 TryCollectVaryings 的 varying 收集按需触发，无需独立遥测门。";

        private static MethodInfo target;
        private static MethodInfo regexGetter;
        private static bool resolved;

        private static long hits;
        private static long passthrough;
        private static long guardedFallbacks;

        // 从宿主程序集实读出来的正则原文（Validate 会拿运行时值逐字比对，漂移即 Block）。
        private const string ExpectedPattern = @"(?:^|,)\s*location\s*=\s*(\d+)";

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type host = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
            if (host == null) return;
            target = AccessTools.Method(host, "TryGetLayoutLocation",
                                        new Type[] { typeof(string), typeof(int).MakeByRefType() });
            regexGetter = AccessTools.Method(host, "LayoutLocationRegex", Type.EmptyTypes);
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
                return "G9323 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            if (target == null)
                return "G9323 目标方法缺失：Waylith.Rendering.ShaderMetadataParser::TryGetLayoutLocation(string, ref int)";
            if (!target.IsStatic)
                return "G9323 目标不再是静态方法（绑定形态变了：实例方法必须改用 __instance，__0 不占 this）";
            if (target.ReturnType != typeof(bool))
                return "G9323 目标返回类型=" + target.ReturnType.Name + "，要求 bool";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 2)
                return "G9323 目标形参数=" + ps.Length + "，要求 2";
            if (ps[0].Name != "layout" || ps[0].ParameterType != typeof(string))
                return "G9323 目标第 1 形参=" + ps[0].Name + ":" + ps[0].ParameterType.Name + "，要求 layout:string";
            if (ps[1].Name != "value" || ps[1].ParameterType != typeof(int).MakeByRefType())
                return "G9323 目标第 2 形参=" + ps[1].Name + ":" + ps[1].ParameterType.Name + "，要求 value:ref int";

            MethodInfo pre = typeof(G9323).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9323 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3
                || pp[0].Name != "layout" || pp[0].ParameterType != typeof(string)
                || pp[1].Name != "value" || pp[1].ParameterType != typeof(int).MakeByRefType()
                || pp[2].Name != "__result" || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9323 Prefix 签名必须逐字为 (string layout, ref int value, ref bool __result)：补丁按名绑定";

            
            int nRegex = S062IlScan.CountCall(target, "LayoutLocationRegex", null);
            int nMatch = S062IlScan.CountCall(target, "Match", "Regex");
            int nGroups = S062IlScan.CountCall(target, "get_Groups", "Match");
            int nItem = S062IlScan.CountCall(target, "get_Item", "GroupCollection");
            int nValue = S062IlScan.CountCall(target, "get_Value", null);   // Group 继承 Capture：不限声明类型，免运行时解析差异误 Block
            int nParse = S062IlScan.CountCall(target, "TryParse", "Int32");
            int nOne = S062IlScan.CountOp(target, "ldc.i4.1");
            int nArg0 = S062IlScan.CountOp(target, "ldarg.0");
            int nArg1 = S062IlScan.CountOp(target, "ldarg.1");
            int nRet = S062IlScan.CountOp(target, "ret");
            if (nRegex < 0 || nMatch < 0 || nGroups < 0 || nItem < 0 || nValue < 0 || nParse < 0
                || nOne < 0 || nArg0 < 0 || nArg1 < 0 || nRet < 0)
                return "G9323 方法体不可读（IL 解码失败）";
            if (nRegex != 1 || nMatch != 1 || nGroups != 1 || nItem != 1 || nValue != 1 || nParse != 1)
                return "G9323 锚点失败：调用链计数 LayoutLocationRegex=" + nRegex + " Match=" + nMatch
                       + " get_Groups=" + nGroups + " get_Item=" + nItem + " get_Value=" + nValue
                       + " TryParse=" + nParse + "，要求各 1（原体已被改写则本模块的等价前提不成立）";
            if (nOne != 1 || nArg0 != 1 || nArg1 != 1 || nRet != 1)
                return "G9323 锚点失败：ldc.i4.1=" + nOne + " ldarg.0=" + nArg0 + " ldarg.1=" + nArg1
                       + " ret=" + nRet + "，要求各 1（Groups[1] 下标或形参序位变了）";

            // 自校准：拿宿主自己的正则单例当 oracle，比原文与会影响语义的选项。
            if (regexGetter == null)
                return "G9323 宿主 LayoutLocationRegex() 访问器缺失";
            Regex re = null;
            try { re = regexGetter.Invoke(null, null) as Regex; }
            catch (Exception ex) { return "G9323 取宿主正则失败：" + ex.GetType().Name; }
            if (re == null)
                return "G9323 宿主 LayoutLocationRegex() 未返回 Regex";
            if (re.ToString() != ExpectedPattern)
                return "G9323 宿主正则已漂移：现=" + re.ToString() + " / 本模块复刻=" + ExpectedPattern;
            RegexOptions bad = RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.RightToLeft
                                | RegexOptions.ECMAScript | RegexOptions.ExplicitCapture;
            if ((re.Options & bad) != 0)
                return "G9323 宿主正则选项改变匹配语义（" + re.Options + "）：^ 单行锚定/大小写/从右往左/组编号任一不同即不接管";
            if (re.GetGroupNumbers().Length != 2)
                return "G9323 宿主正则分组数=" + re.GetGroupNumbers().Length + "，要求 2（0 全匹配 + 1 数字组）";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != target.DeclaringType)
                return "G9323 锚点失败：Targets() 必须恰为 1 个且声明类型为宿主解析出的类型";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = Targets().Length == 1 ? target : null;
            MethodInfo pre = typeof(G9323).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（layout / value）：补丁框架按名绑定，改名即静默挂 0 个。
        private static bool Prefix(string layout, ref int value, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // 原版对 null 会抛 ArgumentNullException：不接管，保持异常原样。
                if (layout == null) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 只在「可打印 ASCII + tab」上接管：这一域内 \s 恰为 {空格, tab}、\d 恰为 0-9，
                // 复刻语义可证；其余（换行/全角空白/非 ASCII 数字等）一律交还原版。
                if (!AsciiOnly(layout)) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 复刻正则左起第一个匹配：位置 p 上 (?:^|,) 成立的充要条件是 p==0（^）或 s[p]==','。
                int gs, gl;
                if (!TryLocateGroup1(layout, "location", out gs, out gl))
                {
                    // 无命中时原版在 Groups[1] 上抛 ArgumentOutOfRangeException：交还原版。
                    passthrough++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                if (gl > 10)
                {
                    // 超长数字串（含大量前导零）的 int.TryParse 细节不在此证明范围：交还原版。
                    passthrough++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                // 复刻 int.TryParse(纯 ASCII 数字, out int)：最长 10 位，long 累加不会溢出。
                long v = 0;
                for (int i = 0; i < gl; i++) v = v * 10 + (layout[gs + i] - '0');
                if (v > int.MaxValue) { value = 0; __result = false; }   // 溢出：false 且 out 置 0
                else { value = (int)v; __result = true; }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9323", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常都回落原生执行
            }
        }

        // 只放行「可打印 ASCII + tab」：该域内正则的 \s 与 \d 集合是确定的，语义可逐字复刻。
        private static bool AsciiOnly(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= (char)0x20 && c <= (char)0x7E) continue;
                if (c == '\t') continue;
                return false;
            }
            return true;
        }

        
        private static bool TryLocateGroup1(string s, string kw, out int gs, out int gl)
        {
            gs = 0; gl = 0;
            int n = s.Length;
            for (int p = 0; p < n; p++)
            {
                if (p == 0)
                {
                    // 交替分支按引擎顺序：先 ^（零宽），再 ','（吃一个字符）。
                    if (TryAt(s, 0, kw, out gs, out gl)) return true;
                    if (s[0] == ',' && TryAt(s, 1, kw, out gs, out gl)) return true;
                }
                else if (s[p] == ',')
                {
                    if (TryAt(s, p + 1, kw, out gs, out gl)) return true;
                }
            }
            return false;
        }

        // 等价于从 q 起匹配 \s*kw\s*=\s*(\d+)：\s* 的贪心与回溯在本结构下结果唯一（后继是字面量）。
        private static bool TryAt(string s, int q, string kw, out int gs, out int gl)
        {
            gs = 0; gl = 0;
            int n = s.Length;
            while (q < n && IsWs(s[q])) q++;
            if (q + kw.Length > n) return false;
            for (int k = 0; k < kw.Length; k++)
                if (s[q + k] != kw[k]) return false;
            q += kw.Length;
            while (q < n && IsWs(s[q])) q++;
            if (q >= n || s[q] != '=') return false;
            q++;
            while (q < n && IsWs(s[q])) q++;
            int st = q;
            while (q < n && s[q] >= '0' && s[q] <= '9') q++;
            if (q == st) return false;
            gs = st; gl = q - st;
            return true;
        }

        private static bool IsWs(char c) { return c == ' ' || c == '\t'; }

        public static string Report()
        {
            return "G9323 hits=" + hits + " passthrough=" + passthrough + " fallbacks=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0; passthrough = 0; guardedFallbacks = 0;
        }
    }
}
