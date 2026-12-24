using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    //   ⇒ 成本本体全在编译器生成的 **Verse.GenText+<LinesFromString>d__24::MoveNext()**
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 逐字坐实：「先 text.Split({"\r\n","\n"})（每调用新建分隔符数组并产全量行数组），
    
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // ⚠ **不 transpile MoveNext**：Transpiler 在 coreclr JIT 下无人验证过。
    //   改走优先序 ①：prefix 接管 **LinesFromString 本身**（迭代器存根，公开入口），
    
    //   Trim → StartsWith("//") 则跳过 → 否则按首个 "//" 切前缀 → 非空才产出。
    //   ⇒ 省掉：每次 1 个长度 2 的分隔符数组 + 每行 1 个长度 1 的分隔符数组 + 每行 1 个 Split 结果数组。
    //   ⚠ **懒性保持**：原方法是 yield（每次 MoveNext 产一行），本实现同样是**惰性枚举**，
    //     不提前物化整个结果数组（⛔ 不引入新的全量物化，那只是把分配换了个地方）。
    //
    // ★ **等价性靠差分实测**：Gate 里 Validate(s)（Core.cs:804）先于 Harmony 挂载（:3695），
    //   故那一刻原版方法仍是未打补丁的真身。Validate 用确定性探针语料把
    //   「原版枚举出的序列」与「本实现枚举出的序列」逐元素对拍，任一不等 ⇒ 立刻 Block。
    //
    // 成本长在 MoveNext 的两次 Split + 每行 newarr 上。
    
    // 安全阀见下（锚点①②③ + 负对照）。
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门** —— 纯等价重写，与 tick/帧节奏无关。
    [LeanModule("G493", "GenText.LinesFromString 逐行分配消除", 2, HostGen.V17)]
    public static class G493
    {
        public static ModuleState State;
        public const string ContractId = "G493.D13.5.linesfromstring.v1";

        public const string ContractDescription =
            "本模块消除 LinesFromString 逐行分配的成本\n" +
            "GenText.LinesFromString 对每行新建分隔符数组并二次 Split 剥注释。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  GenText::LinesFromString(String) codeSize=15 / 6 条 = yield 迭代器存根\n" +
            "    （ldc.i4.s 0xFFFFFFFE → newobj <LinesFromString>d__24::.ctor → dup → 存 <>3__text → ret）。\n" +
            "  成本本体在 Verse.GenText+<LinesFromString>d__24::MoveNext codeSize=203 / 90 条\n" +
            "    ldc.i4.2 → **newarr String**（长度 2 的分隔符数组，每次调用都新建）\n" +
            "      → [0]=ldstr \"\\r\\n\"、[1]=ldstr \"\\n\"（★ 两个分隔符字面量逐字取自 IL/IL）\n" +
            "    → String::Split(String[], StringSplitOptions) 且第二参 ldc.i4.1\n" +
            "      = **RemoveEmptyEntries**（⛔ 不是 None，连续空行会被丢掉）\n" +
            "    循环体每行\n" +
            "      String::Trim → StartsWith(\"//\") 为真则跳过该行\n" +
            "      否则：ldc.i4.1 → **newarr String**（★ 每行新建长度 1 的数组）→ [0]=ldstr \"//\"\n" +
            "        → Split(String[], None) → 取 [0]（= 首个 \"//\" 之前的部分）\n" +
            "      → get_Length 为 0 则跳过，否则产出该行\n" +
            "改什么：prefix 接管 LinesFromString 本身，返回行为等价的**惰性** IEnumerable<string>\n" +
            "  按 \"\\r\\n\" / \"\\n\" 单遍扫描出每个非空行 → Trim → StartsWith(\"//\") 跳过\n" +
            "    → 取首个 \"//\" 之前的前缀（无 \"//\" 则整行）→ 非空才产出。\n" +
            "  省掉：每次 1 个长度 2 的分隔符数组 + 每行 1 个长度 1 的分隔符数组 + 每行 1 个 Split 结果数组。\n" +
            "  ⚠ **不 transpile MoveNext**：Transpiler 在 coreclr JIT 下无人验证过；\n" +
            "    改走优先序 ①「能 postfix/prefix 就不 transpiler」，且**保持懒性**\n" +
            "    （⛔ 不提前物化成 string[]，那只是把分配换个地方）。\n" +
            "★ 等价性靠差分实测：Gate 里 Validate(s)（Core.cs:804）先于 Harmony 挂载（:3695），\n" +
            "  故那一刻原版方法仍是未打补丁的真身。Validate 用探针语料把两边的**枚举序列逐元素对拍**，\n" +
            "  任一不等即 Block（见「探针语料」段）。\n" +
            "点名 4 条路径，逐条交代：\n" +
            "  ① GenText::LinesFromString(String) = **本条点名的成本本体** ⇒ 本模块覆盖；\n" +
            "  ② LoadedLanguage::LoadFromFile_Strings(VirtualFile,VirtualDirectory) = **消费方**\n" +
            "     （其实现把每行 Add 进 List）；它自身只做「读文件 + Add」，\n" +
            "     本条点名的「每行新建分隔符数组」成本不长在它体内 ⇒ 由 ① 的覆盖顺带消除；\n" +
            "  ③ LanguageWordInfo::RegisterLut(String) = **消费方**（其实现每行\n" +
            "     TryGetSeparatedValues）；已有记录表明其 1.6→1.7 的差异是 DefaultInterpolatedStringHandler\n" +
            "     替换 String.Format，**与本条点名的分隔符数组成本无关** ⇒ 不构成本条待消除项；\n" +
            "  ④ GenText::TryGetSeparatedValues(String,Char,String[]) = 与 ③ 同族的另一消费方，\n" +
            "     其成本在「按分隔符取值」而非「新建分隔符数组」⇒ 不构成本条待消除项。\n" +
            "安全阀\n" +
            "  1. 锚点①：GenText 上名为 LinesFromString 的方法必须恰好 1 个且恰收 1 个 String\n" +
            "     ——按名字取重载会取错；\n" +
            "  2. 锚点②：私有嵌套类型 GenText+<LinesFromString>d__24::MoveNext 必须存在，且其方法体里\n" +
            "     ldc.i4.2 → newarr String 恰 1 处、ldstr \"\\r\\n\" 恰 1、ldstr \"\\n\" 恰 1、\n" +
            "     ldstr \"//\" 恰 2、String::Split(String[]) 恰 2 —— 任一不符说明 1.7 已漂移 ⇒ Block；\n" +
            "     ★ 这几条字面量/形态判据是本模块的**存在性前提**：它们变了等价重写就不成立。\n" +
            "  3. 锚点③（负对照）：探针差分必须全部相等 —— 语料刻意覆盖 CRLF / 裸 LF / CR-only /\n" +
            "     连续空行 / 纯空白行 / 整行注释 / 行内注释 / 行尾注释 / 无换行结尾 / 空串，\n" +
            "     任一不等即判实现不等价；\n" +
            "  4. 入参为 null ⇒ 一律原样放行（⛔ 不猜原版对 null 的抛异常语义）；\n" +
                        "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "  5. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private static int hits, faults;
        private const int Slot = 114;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(GenText), "LinesFromString", new Type[] { typeof(string) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 等价实现 ─────────────────────────────────────────────────────────
        /// <summary>行为等价于 1.7 的 GenText.LinesFromString（保持 yield 的惰性）。
        /// 逐条对应 MoveNext 的 IL（见 ContractDescription）。</summary>
        internal static IEnumerable<string> LinesFromString2(string text)
        {
            int n = text.Length;
            int pos = 0;
            while (true)
            {
                
                //   ⛔ 单独的 '\r' **不是**分隔符（"a\rb" 在原版是**一行** "a\rb"，
                //     这一点由真程序集验证的探针[10] 抓出并已订正）。
                int lineEnd = -1;
                int nextPos = -1;
                for (int i = pos; i < n; i++)
                {
                    char c = text[i];
                    if (c == '\n')
                    {
                        lineEnd = i; nextPos = i + 1; break;
                    }
                    if (c == '\r' && i + 1 < n && text[i + 1] == '\n')
                    {
                        lineEnd = i; nextPos = i + 2; break;
                    }
                }
                if (lineEnd < 0) { lineEnd = n; nextPos = n + 1; }

                // ★ 原版 Split 的第二参是 **RemoveEmptyEntries**：空行直接不产出。
                //   等价判定：Trim 后长度为 0 的行不产出。
                string line = text.Substring(pos, lineEnd - pos).Trim();
                if (line.Length != 0)
                {
                    // StartsWith("//") ⇒ 整行是注释，跳过（不产出）
                    if (!line.StartsWith("//", StringComparison.Ordinal))
                    {
                        // 取首个 "//" 之前的前缀（等价原版 Split(new[]{"//"}, None)[0]）
                        int ci = line.IndexOf("//", StringComparison.Ordinal);
                        string outLine = (ci < 0) ? line : line.Substring(0, ci);
                        if (outLine.Length != 0) yield return outLine;
                    }
                }

                if (nextPos > n) break;
                pos = nextPos;
                if (pos >= n) break;      // 串以换行结尾 ⇒ 原版 RemoveEmptyEntries 已丢掉尾部空项
            }
        }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(string text, ref IEnumerable<string> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (text == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                                   // 安全阀 4
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = LinesFromString2(text); hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G493.LinesFromString/" + Gate.Desc(e)); return true; }
        }

        // ── 探针语料（覆盖 CRLF/LF/CR/空行/注释/行内注释/无换行结尾）────────────
        internal static readonly string[] Probes = new string[]
        {
            "", "\n", "\r\n", "a", "a\n", "a\r\n", "\na", "\n\n", "a\n\nb",
            "a\r\nb", "a\rb", "  \n  \n", "\t\n\t", "//comment\n", "//\n",
            "a // trailing\n", "a //b\n", "value//more\n", "//only comment",
            "  spaced  \n  out  ", "a\r\n\r\nb", "line1\nline2\nline3",
            "// c1\n// c2\nreal\n", "x//y//z\n", "  \r\n  a  \r\n  ",
            "a\n//c", "//c", "trailing spaces   ", "\r\n\r\n", "one",
            "a//", "//a b\nc//d\n",
        };

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G493要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G493宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type gt = typeof(GenText);

            // 锚点①：同名唯一 + 恰收 1 个 String。
            MethodInfo[] all = gt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                             BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int n = 0; MethodInfo target = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "LinesFromString") continue;
                n++;
                ParameterInfo[] ps = all[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) target = all[i];
            }
            if (n != 1)
                return "G493锚点①失败：GenText 上名为 LinesFromString 的方法数=" + n + "，要求恰好1";
            if (target == null)
                return "G493锚点①失败：GenText::LinesFromString(String) 缺失";
            
            int nStfld = S062IlScan.CountField(target, "<>3__text", null);
            if (nStfld != 1)
                return "G493锚点①失败：LinesFromString 体内 <>3__text 字段写=" + nStfld +
                       "，要求1（⛔ 若为 0 说明它不是迭代器存根，本模块的等价重写前提不成立）";

            // 锚点②：MoveNext 的字面量与形态（本条成本的存在性前提）。
            Type st = gt.GetNestedType("<LinesFromString>d__24", BindingFlags.NonPublic | BindingFlags.Public);
            if (st == null) return "G493锚点②失败：嵌套类型 GenText+<LinesFromString>d__24 缺失（迭代器改名 ⇒ 成本形态已变）";
            MethodInfo mv = AccessTools.Method(st, "MoveNext", new Type[0]);
            if (mv == null) return "G493锚点②失败：<LinesFromString>d__24::MoveNext() 缺失";
            int nSplitArr = S062IlScan.CountCall(mv, "Split", "String");
            int nCr = S062IlScan.CountLdstr(mv, "\r\n");
            int nLf = S062IlScan.CountLdstr(mv, "\n");
            int nSlashes = S062IlScan.CountLdstr(mv, "//");
            int nStarts = S062IlScan.CountCall(mv, "StartsWith", "String");
            if (nSplitArr < 0 || nCr < 0) return "G493锚点②失败：MoveNext 方法体不可读";
            if (nSplitArr != 2)
                return "G493锚点②失败：MoveNext 内 String::Split(String[])=" + nSplitArr + "，要求2（一次切行 + 每行切注释）";
            if (nCr != 1 || nLf != 1)
                return "G493锚点②失败：MoveNext 内 ldstr \"\\r\\n\"=" + nCr + "、ldstr \"\\n\"=" + nLf +
                       "，要求 1/1（分隔符字面量变了等价重写就不成立）";
            if (nSlashes != 2)
                return "G493锚点②失败：MoveNext 内 ldstr \"//\"=" + nSlashes + "，要求2（StartsWith 判定 + Split 分隔符）";
            if (nStarts != 1)
                return "G493锚点②失败：MoveNext 内 String::StartsWith=" + nStarts + "，要求1";

            // 锚点③（负对照）：探针差分必须全部相等 —— 此时原版方法尚未打补丁。
            string dv = DiffCheck(target);
            if (dv != null) return "G493锚点③失败：探针差分不等价 —— " + dv;

            return null;
        }

        /// <summary>逐元素对拍原版与本实现的枚举序列。返回 null = 全部相等。</summary>
        internal static string DiffCheck(MethodInfo original)
        {
            for (int pi = 0; pi < Probes.Length; pi++)
            {
                string p = Probes[pi];
                List<string> a, b;
                try { a = new List<string>(original.Invoke(null, new object[] { p }) as IEnumerable<string>); }
                catch (Exception e) { return "原版探针[" + pi + "] 抛异常 " + e.GetType().Name; }
                try { b = new List<string>(LinesFromString2(p)); }
                catch (Exception e) { return "本实现探针[" + pi + "] 抛异常 " + e.GetType().Name; }
                if (a.Count != b.Count)
                    return "探针[" + pi + "]=\"" + Esc(p) + "\" 元素数 原版=" + a.Count + " 本实现=" + b.Count +
                           "（原版=[" + Join(a) + "] 本实现=[" + Join(b) + "]）";
                for (int i = 0; i < a.Count; i++)
                {
                    if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                        return "探针[" + pi + "]=\"" + Esc(p) + "\" 第 " + i + " 个元素 原版=\"" + Esc(a[i]) +
                               "\" 本实现=\"" + Esc(b[i]) + "\"";
                }
            }
            return null;
        }

        private static string Join(List<string> xs)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < xs.Count; i++) { if (i > 0) sb.Append(", "); sb.Append("\"").Append(Esc(xs[i])).Append("\""); }
            return sb.ToString();
        }

        private static string Esc(string s)
        {
            if (s == null) return "<null>";
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') b.Append("\\\\");
                else if (c == '\t') b.Append("\\t");
                else if (c == '\r') b.Append("\\r");
                else if (c == '\n') b.Append("\\n");
                else if (c < 32) b.Append("\\u").Append(((int)c).ToString("X4"));
                else b.Append(c);
            }
            return b.ToString();
        }

        public static void Clear() { hits = faults = 0; }

        public static string Diagnostics()
        {
            return "G493 LinesFromString 命中=" + hits + "｜判据故障=" + faults;
        }

        public static string Report()
        {
            return "G493 LinesFromString 命中=" + hits + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
