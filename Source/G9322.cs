// ============================================================================
// G9322 · 着色器 layout 绑定号解析改无分配切片（免 Match / Group / Capture 子串链）




//   正则原文（Validate 运行时从宿主取回，不是猜的）：


//   本模块：按同一正则语义在只读切片上定位 binding 的数字段，直接 int.TryParse(切片)，
//           零 Match、零 Group、零子串分配；无匹配 / 溢出两条失败路径与 out 值逐值等价。
//   等价性：Validate 运行时用宿主自己的 LayoutBindingRegex() 当 oracle 对样例集双跑断言
//           （bool 与 out int 逐值相等），并从宿主取回 pattern 与 options 逐字比对，漂移即 Block。
//   安全阀：layout 为 null 时不接管（原版会抛 ArgumentNullException，异常行为原样保留）；
//           任何异常一律计数并交还原生执行。
// ============================================================================
using System;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9322", "着色器布局绑定号解析免子串分配", 1, HostGen.V17)]
    public static class G9322
    {
        public static ModuleState State;
        private const int Slot = 632;

        public const string ContractId = "G9322.Waylith.layout-binding-span.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::TryGetLayoutBinding(string,ref int)@0x06000F2B。\n"
            + "消除的成本路径：LayoutBindingRegex.Match(layout).Groups[1].Value 整条链——正则匹配对象、"
            + "GroupCollection 取项、Capture.Value 的堆子串分配；改为按同一正则语义在只读字符切片上手工定位 "
            + "binding 数字段，再直接对切片做 int.TryParse。\n"
            + "行为严格等价依据：pattern 与 RegexOptions 在 Validate 里从宿主运行时取回并逐字比对"
            + "（必须为 binding 原文、选项必须恰为 CultureInvariant）；匹配语义逐项复刻——只在串首或逗号后起匹配、"
            + "\\s 用 Unicode 空白（char.IsWhiteSpace）、\\d 用 Unicode 十进制数字（char.IsDigit）、"
            + "数字段取最长连续段、取第一个成功匹配；无匹配时与 Groups[1].Value 为空串一致地返回 false 且 out=0，"
            + "数字溢出时 int.TryParse 同样返回 false 且 out=0。Validate 另用宿主正则对样例集双跑断言 bool 与 out int 逐值相等。\n"
            + "安全阀：layout 为 null 时不接管（原版抛 ArgumentNullException，异常行为原样保留）；"
            + "量到任何异常即计数并交还原生执行；模块未启用时一行不写。\n"
            + "触发生效条件：随着色器元数据解析按需触发（ON_DEMAND 簇），无需独立遥测门。";

        
        private const string ExpectedPattern = "(?:^|,)\\s*binding\\s*=\\s*(\\d+)";
        private const RegexOptions ExpectedOptions = RegexOptions.CultureInvariant;

        private const string BindingKeyword = "binding";

        private static MethodInfo target;
        private static MethodInfo regexGetter;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            Type host = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
            if (host == null) return;
            MethodInfo m = AccessTools.Method(host, "TryGetLayoutBinding", new Type[] { typeof(string), typeof(int).MakeByRefType() });
            MethodInfo g = AccessTools.Method(host, "LayoutBindingRegex", Type.EmptyTypes);
            if (m == null || g == null) return;
            target = m;
            regexGetter = g;
            resolved = true;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return target != null ? new MethodBase[] { target } : new MethodBase[0];
        }

        // 安装形态：Core 见到 Install(Harmony) 就调用它（安装约定），手动挂载唯一目标方法。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9322).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9322 仅支持 RimWorld 1.7";
            if (target == null)
                return "G9322 目标方法缺失";
            if (!target.IsStatic)
                return "G9322 目标方法不是静态（绑定形态不符）";
            MethodInfo mi = target as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9322 目标方法返回类型不是 bool";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(int).MakeByRefType())
                return "G9322 目标方法形参形态漂移（期望 string, ref int）";
            // 宿主当前形参名为 layout/value，须逐字核（原仅核类型）。
            if (ps[0].Name != "layout" || ps[1].Name != "value")
                return "G9322 目标方法形参名漂移（期望 layout/value，实得 " + ps[0].Name + "/" + ps[1].Name + "）";
            if (regexGetter == null || !regexGetter.IsStatic)
                return "G9322 LayoutBindingRegex 访问器缺失或非静态";

            Regex re;
            try { re = (Regex)regexGetter.Invoke(null, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9322", e); re = null; }
            if (re == null)
                return "G9322 LayoutBindingRegex 返回 null";
            if (re.ToString() != ExpectedPattern)
                return "G9322 LayoutBindingRegex 模式已漂移：" + re.ToString();
            if (re.Options != ExpectedOptions)
                return "G9322 LayoutBindingRegex 选项已漂移：" + re.Options;

            MethodInfo pre = typeof(G9322).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9322 Prefix 方法缺失或返回类型异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3 || pp[0].ParameterType != typeof(string)
                || pp[1].ParameterType != typeof(int).MakeByRefType()
                || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9322 Prefix 形参必须为 (string, ref int, ref bool)";
            // Prefix 形参名须与宿主一致、__result 为 Harmony 约定名，逐字核。
            if (pp[0].Name != "layout" || pp[1].Name != "value" || pp[2].Name != "__result")
                return "G9322 Prefix 形参名漂移（期望 layout/value/__result，实得 "
                     + pp[0].Name + "/" + pp[1].Name + "/" + pp[2].Name + "）";

            // oracle 双跑：宿主正则 vs 本模块切片解析，逐样例断言 bool 与 out int 全等。
            string[] samples = new string[]
            {
                "binding = 3", "set = 0, binding = 1", "x", "", ",binding=5",
                " binding=2", "binding=999999999999", "a,binding =  42, binding=7",
                "binding = -1", "binding=", "set=0,binding=0", "binding = 12x",
                "layout(location = 0, binding = 2)", "binding = 1\nbinding = 2"
            };
            for (int i = 0; i < samples.Length; i++)
            {
                string s = samples[i];
                bool expect = int.TryParse(re.Match(s).Groups[1].Value, out int expectValue);
                bool got = TryParseBinding(s.AsSpan(), out int gotValue);
                if (got != expect || gotValue != expectValue)
                    return "G9322 自检不一致：样例[" + i + "] 期望 " + expect + "/" + expectValue + " 实得 " + got + "/" + gotValue;
            }
            return null;
        }

        private static bool Prefix(string layout, ref int value, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                if (!resolved) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (layout == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                value = 0;
                __result = TryParseBinding(layout.AsSpan(), out value);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9322", e);
                guardedFallbacks++;
                return true;
            }
        }

        // 与 (?:^|,)\s*binding\s*=\s*(\d+)（CultureInvariant）逐语义等价：
        // 起点只能是串首或逗号后；\s 取 Unicode 空白、\d 取 Unicode 十进制数字；数字段贪心取最长；取第一个成功匹配。
        private static bool TryParseBinding(ReadOnlySpan<char> s, out int value)
        {
            value = 0;
            // 复刻正则引擎的尝试顺序：起点 j 从 0 递增；在 j 处 (?:^|,) 先试 ^ 分支（仅 j==0），
            // 再试逗号分支（j 处是逗号则余下从 j+1 起）。同一 j 的两个分支都要试，
            // 否则 ",binding=5" 这种「串首就是逗号」的输入会被漏掉。
            for (int j = 0; j < s.Length; j++)
            {
                if (j == 0 && TryMatchBindingAt(s, 0, out value)) return true;
                if (s[j] == ',' && TryMatchBindingAt(s, j + 1, out value)) return true;
            }
            return false;
        }

        // 从 p 起匹配 \s*binding\s*=\s*(\d+)：成功则给出数字段的值，失败给出 0。
        private static bool TryMatchBindingAt(ReadOnlySpan<char> s, int p, out int value)
        {
            value = 0;
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p + BindingKeyword.Length > s.Length) return false;
            if (!s.Slice(p, BindingKeyword.Length).SequenceEqual(BindingKeyword.AsSpan())) return false;
            p += BindingKeyword.Length;
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p >= s.Length || s[p] != '=') return false;
            p++;
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            int st = p;
            while (p < s.Length && char.IsDigit(s[p])) p++;
            if (p == st) return false;
            return int.TryParse(s.Slice(st, p - st), out value);
        }

        public static string Report()
        {
            return "G9322 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
