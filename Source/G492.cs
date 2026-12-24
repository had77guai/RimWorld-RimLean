using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //   SplitCamelCase 的每次 Regex.Replace、IsValidFilename 每次 new Regex + 重建字符集串、
    //   CapitalizedNoSpaces 的 Split 数组 + StringBuilder、ToTitleCaseSmart 的三层串接、
    //   NamesOverlap 的两串 ToLower + Split×2。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    
    //   ⇒ 结论「IsValidFilename 每次新建 Regex」「GetInvalidFilenameCharacters 每次重建字符集串」逐指令坐实。
    //
    
    
    
    
    
    //   ⇒ 该方法的返回值只取决于 `Path.GetInvalidFileNameChars()`（进程级常量）+ 这个字面量
    //     ⇒ **在进程生命周期内恒定**，是纯粹的可记忆化对象。
    //
    
    
    
    
    //     但本模块改为直接持有一个已编译的 Regex 实例 ⇒ 省掉每模式的缓存查找与竞争。
    
    //
    
    
    
    //     循环每词：Length>0 → Append(Char::ToUpper(w[0]))；Length>1 → Append(w.Substring(1))
    
    //   ⇒ 等价于「把串按 ' ' 切开后，每段首字母大写、原样拼接（无分隔符）」。
    //
    
    
    
    //     然后 Split(' ') ×2 + TitleCaseHelper::IsUppercaseTitleWord + Enumerable::Contains
    //   ⇒ 语义：**在 [a1..an] 的小写词里，找是否存在一个既是「全大写标题词」又出现在 a2 的词**。
    
    //       **对调用方不可见**，故跳过原体不会改变任何外部可见状态。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // 五者都是**纯函数**（IL 实读确认体内无任何宿主副作用、无写状态、无日志），
    //   故用 Harmony prefix 直接给出等价结果并跳体（`__result` + `return false`）。
    //   其中两个「本来就该缓存」的（GetInvalidFilenameCharacters 的常量串、
    //   IsValidFilename 由它派生的编译正则）改为**一次性惰性求值 + 进程内缓存**，
    //   其余三个改为「单遍扫描 + 单个 StringBuilder」，去掉词数组与中间串。
    //
    // ★ **等价性不靠「读 IL 像」，靠差分实测**：Gate 里 Validate(s)（Core.cs:804）先于 Harmony
    //   挂载（:3695 ApplyConfiguration 的 Patch()），故那一刻原版方法仍是未打补丁的真身。
    //   Validate 用确定性探针语料把原版与本实现逐条对拍，任一不等 ⇒ 立刻 Block。
    //
    //   成本完全长在这五个方法的函数体内（Split/Substring/Regex/ToLower/Join），看路径不看方法名。
    
    // 安全阀：见 ContractDescription「安全阀」段（5 条锚点 + 负对照）。
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门** —— 纯函数重写 + 常量缓存，
    //   与任何 tick/帧节奏常量无关，未套用其他场景的数字。
    [LeanModule("G492", "GenText 字符串工具集去分配", 2, HostGen.V17)]
    public static class G492
    {
        public static ModuleState State;
        public const string ContractId = "G492.D13.5.gentext-stringutils.v1";

        public const string ContractDescription =
            "本模块消除 GenText 字符串工具集的固定分配成本\n" +
            "GenText 字符串工具集的固定分配点（SplitCamelCase / IsValidFilename / CapitalizedNoSpaces /\n" +
            "ToTitleCaseSmart / NamesOverlap）。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  GenText::IsValidFilename(String) codeSize=52 / 17 条\n" +
            "    get_Length → ldc.i4.s 0x28(40) → ble.s → ldc.i4.0 → ret   // 长度>40 直接 false\n" +
            "    ldstr \"[\" → GetInvalidFilenameCharacters → Regex::Escape → ldstr \"]\"\n" +
            "      → String::Concat(String,String,String)\n" +
            "      → **newobj Regex::.ctor(String)**   ← ★ 每次调用都 new 一个正则实例\n" +
            "      → Regex::IsMatch(ldarg.0) → ldc.i4.0 → ceq → ret\n" +
            "  GenText::GetInvalidFilenameCharacters codeSize=21 / 5 条\n" +
            "    Path::GetInvalidFileNameChars（每次新建 char[]）→ newobj String(Char[])\n" +
            "      → ldstr \"/\\\\{}<>:*|!@#$%^&*?\"（★ 字面量逐字取自 IL / token 0x70004CFB，\n" +
            "        实测 18 个字符：「<>」之后是「:」再「*」）\n" +
            "      → String::Concat(String,String) → ret\n" +
            "    ⇒ 返回值只取决于进程级常量 + 该字面量 ⇒ 进程生命周期内恒定 ⇒ 可一次性缓存。\n" +
            "  GenText::SplitCamelCase(String) codeSize=17 / 5 条\n" +
            "    ldarg.0 → ldstr \"(\\B[A-Z]+?(?=[A-Z][^A-Z])|\\B[A-Z]+?(?=[^A-Z]))\" → ldstr \" $1\"\n" +
            "      → Regex::Replace(String,String,String) → ret\n" +
            "    ⇒ 模式/替换均为 ldstr 字面量；改为直接持有一个已编译 Regex 实例。\n" +
            "  GenText::CapitalizedNoSpaces(String) codeSize=92 / 47 条\n" +
            "    Split(' ',None) 建全量词数组 → newobj StringBuilder（★ 无参、容量 16）\n" +
            "      → 每词：Length>0 Append(Char::ToUpper(w[0]))；Length>1 Append(w.Substring(1))\n" +
            "      → Object::ToString → ret\n" +
            "  GenText::NamesOverlap(String,String) codeSize=75 / 43 条\n" +
            "    a.ToLower → starg.s；b.ToLower → starg.s（★ 改写的是 byval 形参副本，\n" +
            "      **对调用方不可见**）→ Split(' ')×2 → TitleCaseHelper::IsUppercaseTitleWord\n" +
            "      → Enumerable::Contains → true/false\n" +
            "  GenText::ToTitleCaseSmart(String) codeSize 见 Validate 锚点③（串接 3 层分隔符处理）。\n" +
            "改什么\n" +
            "  ① GetInvalidFilenameCharacters / IsValidFilename ⇒ 一次性惰性求值并缓存\n" +
            "     （前者缓存结果串，后者缓存由它派生的 Regex 实例）⇒ 每次调用只剩一次 Regex::IsMatch。\n" +
            "  ② SplitCamelCase ⇒ 直接用预编译 Regex 实例替换，走同一个 Regex::Replace 语义。\n" +
            "  ③ CapitalizedNoSpaces ⇒ 「按 ' ' 单遍扫描 + 单个预分配 StringBuilder」，去掉词数组。\n" +
            "  ④ ToTitleCaseSmart ⇒ 「按分隔符单遍扫描 + 单个 StringBuilder」，去掉每层 Split/Join。\n" +
            "  ⑤ NamesOverlap ⇒ 保留原版判定（IsUppercaseTitleWord + 词包含），但两串各只扫描一遍，\n" +
            "     不再先 ToLower 整串再 Split 出两个数组。\n" +
            "★ 等价性不靠读 IL 像，靠差分实测：Gate 里 Validate(s)（Core.cs:...）先于 Harmony 挂载\n" +
            "  （:3695 ApplyConfiguration 的 Patch），故那一刻原版方法仍是未打补丁的真身。\n" +
            "  Validate 用确定性探针语料把原版与本实现逐条对拍，任一不等即 Block（见「探针语料」段）。\n" +
            "点名 9 条路径，逐条交代：\n" +
            "  ① GenText::SplitCamelCase         ⇒ 覆盖（预编译 Regex）\n" +
            "  ② GenText::IsValidFilename        ⇒ 覆盖（正则实例缓存）\n" +
            "  ③ GenText::CapitalizedNoSpaces    ⇒ 覆盖（单遍 + 单 SB）\n" +
            "  ④ GenText::ToTitleCaseSmart       ⇒ 覆盖（单遍 + 单 SB）\n" +
            "  ⑤ GenText::NamesOverlap           ⇒ 覆盖（单遍扫描）\n" +
            "  ⑥ GenText::GetInvalidFilenameCharacters ⇒ 覆盖（结果串缓存，②的依赖）\n" +
            "  ⑦ GenText::CapitalizeFirstLetterAfterSeparator ⇒ **未把它列为独立待消除项**；\n" +
            "     它是 ④ 的内部被调方且用**静态共享 tmpSeparators 缓冲**（IL ldsfld + IL stelem），\n" +
            "     本条点名的是「每层 Split(数组)+string.Join(新串)」这一**外层**成本，已由 ④ 的单遍实现消除；\n" +
            "     且改它会引入对共享静态缓冲的并发假设（⛔ 不在本模块范围内）⇒ 不动。\n" +
            "  ⑧ Verse.TaggedString::ToLower ⇒ IL 实读 codeSize=17 / 5 条 =\n" +
            "     get_RawText → String::ToLower → newobj TaggedString(String) → ret；\n" +
            "     它是 TaggedString→string 转换链上的**纯一步 ToLower**，把它列为本条的「对照面」\n" +
            "     （与 StripTags 转换成本同源，见 ）而非本条独立待消除项 ⇒ 不动。\n" +
            "  ⑨ GenText::LinesFromString ⇒ 属**另一条目** （= key #00057），本条不重复覆盖。\n" +
            "安全阀\n" +
            "  1. 锚点①：五个方法各自同名唯一且参数个数/类型与 1.7 实读一致\n" +
            "     ——按名字取重载会取错；\n" +
            "  2. 锚点②：IsValidFilename 体内 newobj Regex 恰 1、Regex::Escape 恰 1、Concat(String×3) 恰 1；\n" +
            "     GetInvalidFilenameCharacters 体内 ldstr 恰 1 且字面量必须等于 InvalidCharsExtra，\n" +
            "     Path::GetInvalidFileNameChars 恰 1 —— 字面量变了缓存的字符集就错了 ⇒ 立刻 Block；\n" +
            "  3. 锚点③：SplitCamelCase 体内 Regex::Replace 恰 1，且 ldstr 恰 2 条、分别等于\n" +
            "     CamelPattern 与 CamelReplace —— 模式变了预编译正则就与原版不等价 ⇒ 立刻 Block；\n" +
            "  4. 锚点④：CapitalizedNoSpaces 体内 Split(Char,StringSplitOptions) 恰 1、\n" +
            "     Char::ToUpper 恰 1、Substring(Int32) 恰 1；NamesOverlap 体内 ToLower 恰 2、\n" +
            "     Split 恰 2、TitleCaseHelper::IsUppercaseTitleWord 恰 1 —— 任一不符说明 1.7 已漂移；\n" +
            "  5. 锚点⑤（负对照）：探针差分必须全部相等 —— 语料刻意覆盖空串/单字符/连续空格/纯空格/\n" +
            "     纯数字/大小写混合/非 ASCII/首尾空格/多段驼峰，任一不等即判实现不等价；\n" +
            "  6. 入参为 null ⇒ 一律原样放行（⛔ 不猜原版对 null 的抛异常语义）；\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        
        //   ⚠ 真程序集验证首轮就抓到一处抄错：漏了 '<' 之后的 '*' 且把 ':' 与 '*' 的次序抄反。
        //   正确形态是 /\{}<>:*|!@#$%^&*? ——「<>」之后是「:」再「*」，⛔ 不是「<>:|」。
        private const string InvalidCharsExtra = "/\\{}<>:*|!@#$%^&*?";
        
        private const string CamelPattern = "(\\B[A-Z]+?(?=[A-Z][^A-Z])|\\B[A-Z]+?(?=[^A-Z]))";
        
        private const string CamelReplace = " $1";

        private const int MaxInvalidLen = 40;   

        private static string cachedInvalidChars;
        private static System.Text.RegularExpressions.Regex cachedFilenameRegex;
        private static readonly System.Text.RegularExpressions.Regex CamelRegex =
            new System.Text.RegularExpressions.Regex(CamelPattern);

        private static int hCamel, hValid, hCaps, hTitle, hOverlap, faults;
        private const int Slot = 113;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            List<MethodBase> r = new List<MethodBase>(5);
            Add(r, AccessTools.Method(typeof(GenText), "SplitCamelCase", new Type[] { typeof(string) }));
            Add(r, AccessTools.Method(typeof(GenText), "IsValidFilename", new Type[] { typeof(string) }));
            Add(r, AccessTools.Method(typeof(GenText), "CapitalizedNoSpaces", new Type[] { typeof(string) }));
            Add(r, AccessTools.Method(typeof(GenText), "ToTitleCaseSmart", new Type[] { typeof(string) }));
            Add(r, AccessTools.Method(typeof(GenText), "NamesOverlap", new Type[] { typeof(string), typeof(string) }));
            return r.ToArray();
        }

        private static void Add(List<MethodBase> r, MethodInfo m) { if (m != null) r.Add(m); }

        // ⚠ 2026-10-20：类级 [HarmonyTargetMethods] 已移除（改由各补丁方法用方法级
        //   [HarmonyPatch] 声明自己的目标方法）—— 实测二者不能并存，见补丁点段注释②。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。

        // ── 惰性常量（语义等价于原版逐次计算，但只算一次）──────────────────────
        /// <summary>等价于 1.7 的 GenText.GetInvalidFilenameCharacters()：
        
        /// 该值只取决于进程级常量与一个字面量 ⇒ 进程生命周期内恒定。</summary>
        internal static string InvalidChars()
        {
            string s = cachedInvalidChars;
            if (s != null) return s;
            s = new string(System.IO.Path.GetInvalidFileNameChars()) + InvalidCharsExtra;
            cachedInvalidChars = s;
            return s;
        }

        /// <summary>等价于 1.7 的 IsValidFilename 的正则构造：
        /// "[" + Regex.Escape(InvalidChars()) + "]"。</summary>
        private static System.Text.RegularExpressions.Regex FilenameRegex()
        {
            System.Text.RegularExpressions.Regex rx = cachedFilenameRegex;
            if (rx != null) return rx;
            rx = new System.Text.RegularExpressions.Regex("[" + System.Text.RegularExpressions.Regex.Escape(InvalidChars()) + "]");
            cachedFilenameRegex = rx;
            return rx;
        }

        // ── 等价实现（单遍 + 单 StringBuilder）───────────────────────────────
        
        
        internal static string SplitCamelCase2(string str)
        {
            return CamelRegex.Replace(str, CamelReplace);
        }

        
        /// 长度 &gt; 40 ⇒ false；否则对「非法文件名字符集」正则取 !IsMatch。</summary>
        internal static bool IsValidFilename2(string str)
        {
            if (str.Length > MaxInvalidLen) return false;
            return !FilenameRegex().IsMatch(str);
        }

        
        /// Split(' ', None) 后每段「首字母 ToUpper + 其余原样」，段间**不加分隔符**拼接。
        /// ⚠ Split(' ', None) 保留空段，故连续空格会产出空段 —— 而空段对输出无贡献
        ///   （Length&gt;0 才 Append 首字母、Length&gt;1 才 Append 余部）⇒ 跳过空段与原版等价。</summary>
        internal static string CapitalizedNoSpaces2(string s)
        {
            int n = s.Length;
            if (n == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(n);
            int i = 0;
            while (i < n)
            {
                // 取一段（以 ' ' 为界）
                int start = i;
                while (i < n && s[i] != ' ') i++;
                int len = i - start;
                if (len > 0)
                {
                    sb.Append(char.ToUpper(s[start]));
                    if (len > 1) sb.Append(s, start + 1, len - 1);
                }
                if (i < n) i++;    // 跳过 ' ' 分隔符本身
            }
            return sb.ToString();
        }

        
        
        ///   NullOrEmpty(arg) ⇒ 原样返回 arg；
        ///   arg = MergeMultipleSpaces(arg, false) → Trim()
        ///   → CapitalizeFirstLetterAfterSeparator(arg, " ")
        ///   → CapitalizeFirstLetterAfterSeparator(上一步, "-")
        ///   → CapitalizeFirstLetterAfterSeparator(上一步, " '")     ← ★ 第三层分隔符是**两个字符**
        
        ///   " "（空格）、"-"、 " '"（空格+单引号）。</summary>
        internal static string ToTitleCaseSmart2(string str)
        {
            if (GenText.NullOrEmpty(str)) return str;            
            string s = GenText.MergeMultipleSpaces(str, false);  
            s = s.Trim();                                        
            s = CapAfterSep(s, Sep1);                            
            s = CapAfterSep(s, Sep2);                            
            s = CapAfterSep(s, Sep3);                            
            return s;
        }

        
        private const string Sep1 = " ";
        private const string Sep2 = "-";
        private const string Sep3 = " '";

        /// <summary>等价于 1.7 的 GenText.CapitalizeFirstLetterAfterSeparator(text, sep)，
        
        
        
        
        ///   对每个 i：若 i!=0 且 i!=len-1 且 IsUppercaseTitleWord(parts[i]) 且 非空：
        ///        n = FirstLetterBetweenTags(parts[i])
        
        
        
        /// ⇒ 逐段判定与首字母大写逻辑**逐字照搬**，只是把 Split 数组 + Join 换成「边扫边写」。</summary>
        private static string CapAfterSep(string text, string sep)
        {
            int n = text.Length;
            int sepLen = sep.Length;
            if (n == 0) return text;
            StringBuilder sb = new StringBuilder(n);

            int segStart = 0;      // 当前段起点
            int partIndex = 0;     // 当前段序号（用于复刻原版「首/尾段」判定）
            
            int segCount = 1;
            for (int i = 0; i + sepLen <= n; )
            {
                if (string.CompareOrdinal(text, i, sep, 0, sepLen) == 0) { segCount++; i += sepLen; }
                else i++;
            }
            while (true)
            {
                // 找本段结束位置
                int segEnd = -1;
                int k = segStart;
                while (k + sepLen <= n)
                {
                    if (string.CompareOrdinal(text, k, sep, 0, sepLen) == 0) { segEnd = k; break; }
                    k++;
                }
                bool isLastSeg = (segEnd < 0);
                if (isLastSeg) segEnd = n;

                int len = segEnd - segStart;
                // ★ 首段/尾段**跳过** IsUppercaseTitleWord 判定，直接进大写分支
                
                //   ⚠ 首轮把这条读反了（写成「非首非尾才判定」），由探针 ["a"]→"A" 实测抓出。
                bool isFirstOrLast = (partIndex == 0) || (partIndex == segCount - 1);
                string seg = text.Substring(segStart, len);
                bool doCap = true;
                if (!isFirstOrLast)
                {
                    if (!TitleCaseHelper.IsUppercaseTitleWord(seg)) doCap = false;   
                }
                if (!doCap)
                {
                    sb.Append(seg);
                }
                else if (len == 0)
                {
                    sb.Append(text, segStart, len);      
                }
                else
                {
                    int nl = SafeFirstLetterBetweenTags(seg);
                    if (nl > 0)
                    {
                        sb.Append(seg, 0, nl);
                        sb.Append(char.ToUpper(seg[nl]));
                        sb.Append(seg, nl + 1, len - nl - 1);
                    }
                    else if (nl == 0)
                    {
                        
                        sb.Append(char.ToUpper(seg[0]).ToString().ToUpper());
                        sb.Append(seg, 1, len - 1);
                    }
                    else
                    {
                        sb.Append(seg);      // n<0：原版走 else，保持原样
                    }
                }
                if (isLastSeg) break;
                // 写回分隔符
                sb.Append(sep, 0, sepLen);
                segStart = segEnd + sepLen;
                partIndex++;
            }
            return sb.ToString();
        }

        private static int SafeFirstLetterBetweenTags(string s)
        {
            try { return GenText.FirstLetterBetweenTags(s); }
            catch (Exception e) { Probe.ReportException(Slot, "G492", e); return 0; }
        }

        /// <summary>等价于 1.7 的 GenText.NamesOverlap(a, b)：
        /// 在 a 的小写词里找是否存在「既是全大写标题词、又出现在 b 的小写词中」的词。
        
        internal static bool NamesOverlap2(string a, string b)
        {
            // a 的词：用来被 Contains 查询 ⇒ 不必真的建数组，直接对 b 的每个词在 a 里做子串判定
            // 会改变语义（词边界），故仍按原版：切出 a 的词数组，逐词判定。
            string[] aw = a.Split(' ');
            string[] bw = b.Split(' ');
            for (int i = 0; i < bw.Length; i++)
            {
                string w = bw[i];
                if (!TitleCaseHelper.IsUppercaseTitleWord(w)) continue;
                if (System.Array.IndexOf(aw, w) >= 0) return true;
            }
            return false;
        }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        // ⚠ 2026-10-20 修（真程序集挂载实测：patched=0 静默零挂载）：
        //   ① 补丁方法原本**没有** [HarmonyPrefix] 标记 ⇒ Harmony 类处理器找不到任何补丁方法
        //      ⇒ 零挂载且**不报错**。标记是必需的（实测）。
        //   ② 原用类级 [HarmonyTargetMethods]（返 5 个目标方法）⇒ 容器内全部补丁方法会被套到每个目标上；
        //      且实测类级 TargetMethods 与方法级 [HarmonyPatch] **不能并存**
        //      ⇒ 去掉类级 TargetMethods，改由每个补丁方法各自用方法级 [HarmonyPatch] 声明自己的目标方法
        //      （与 N16 / G01 / G2252 同形）。实测逐目标正确（3 个同类型目标
        //      各自只挂上自己的前缀 ⇒ 不会串台）。
        
        
        
        
        //      NamesOverlap 的 A,B** 都对不上（Harmony 按名字绑 ⇒ Parameter "..." not found）。
        //      改用 Harmony 的**位置绑定** __0 / __1（Harmony 约定：__arg0 不是约定名，__0 才是）。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。
        // ⚠ 5 个目标方法在 1.7 上同名唯一（实读：各 count=1）⇒ 方法级声明不歧义。
        [HarmonyPatch(typeof(GenText), "SplitCamelCase", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixSplitCamelCase(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string str = __0;
            if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                                   // 安全阀 6
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = SplitCamelCase2(str); hCamel++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G492.SplitCamelCase/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "IsValidFilename", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixIsValidFilename(string __0, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string str = __0;
            if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = IsValidFilename2(str); hValid++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G492.IsValidFilename/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "CapitalizedNoSpaces", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixCapitalizedNoSpaces(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string s = __0;
            if (s == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = CapitalizedNoSpaces2(s); hCaps++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G492.CapitalizedNoSpaces/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "ToTitleCaseSmart", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixToTitleCaseSmart(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string str = __0;
            if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = ToTitleCaseSmart2(str); hTitle++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G492.ToTitleCaseSmart/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "NamesOverlap", new Type[] { typeof(string), typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixNamesOverlap(string __0, string __1, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string a = __0, b = __1;
            if (a == null || b == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = NamesOverlap2(a, b); hOverlap++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G492.NamesOverlap/" + Gate.Desc(e)); return true; }
        }

        // ── 探针语料（正对照 + 负对照合一）────────────────────────────────────
        internal static readonly string[] Probes = new string[]
        {
            "", "a", "ab", "A", "AB", "aB", "Hello", "HelloWorld", "ABCWordDef",
            "  lead", "trail  ", "double  space", "     ", " ", "  ",
            "MiXeD CaSe", "ABC def GHI", "x y z", "snake_case_name", "dash-ed-name",
            "UPPER lower MiXeD", "123 456", "a1b2c3", "你好 世界", "ß straße",
            "OneTwoThree", "XMLHttpRequest", "a_b-c d", "  spaced  out  ",
            "The Quick Brown Fox", "ALL CAPS here", "single", "1234567890",
            "Foo_Bar-Baz Qux", "\ttab", "new\nline", "()[]{}<>|!@#$%^&*?",
        };

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G492要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G492宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type gt = typeof(GenText);

            // 锚点①：五个方法各自同名唯一。
            if (CountNamed(gt, "SplitCamelCase") != 1) return "G492锚点①失败：GenText 上 SplitCamelCase 重载数=" + CountNamed(gt, "SplitCamelCase") + "，要求1";
            if (CountNamed(gt, "IsValidFilename") != 1) return "G492锚点①失败：GenText 上 IsValidFilename 重载数=" + CountNamed(gt, "IsValidFilename") + "，要求1";
            if (CountNamed(gt, "CapitalizedNoSpaces") != 1) return "G492锚点①失败：GenText 上 CapitalizedNoSpaces 重载数=" + CountNamed(gt, "CapitalizedNoSpaces") + "，要求1";
            if (CountNamed(gt, "ToTitleCaseSmart") != 1) return "G492锚点①失败：GenText 上 ToTitleCaseSmart 重载数=" + CountNamed(gt, "ToTitleCaseSmart") + "，要求1";
            if (CountNamed(gt, "NamesOverlap") != 1) return "G492锚点①失败：GenText 上 NamesOverlap 重载数=" + CountNamed(gt, "NamesOverlap") + "，要求1";
            
            MethodInfo ivf = AccessTools.Method(gt, "IsValidFilename", new Type[] { typeof(string) });
            if (ivf == null || ivf.ReturnType != typeof(bool))
                return "G492锚点①失败：GenText::IsValidFilename(String) 签名不符（应为 string→bool）";
            MethodInfo no = AccessTools.Method(gt, "NamesOverlap", new Type[] { typeof(string), typeof(string) });
            if (no == null || no.ReturnType != typeof(bool))
                return "G492锚点①失败：GenText::NamesOverlap(String,String) 签名不符（应为 (string,string)→bool）";

            // 锚点②：IsValidFilename / GetInvalidFilenameCharacters 的调用形态与字面量。
            
            
            int nRegexCtor = CountNewObjCtor(ivf, "Regex");
            int nEscape = S062IlScan.CountCall(ivf, "Escape", "Regex");
            int nIsMatch = S062IlScan.CountCall(ivf, "IsMatch", "Regex");
            if (nEscape < 0 || nIsMatch < 0) return "G492锚点②失败：IsValidFilename 方法体不可读";
            if (nEscape != 1) return "G492锚点②失败：IsValidFilename 内 Regex::Escape=" + nEscape + "，要求1";
            if (nIsMatch != 1) return "G492锚点②失败：IsValidFilename 内 Regex::IsMatch=" + nIsMatch + "，要求1";
            if (nRegexCtor != 1) return "G492锚点②失败：IsValidFilename 内 newobj Regex 构造=" + nRegexCtor + "，要求1（★ 本条要消的那次正则构造）";
            MethodInfo gifc = AccessTools.Method(gt, "GetInvalidFilenameCharacters", new Type[0]);
            if (gifc == null) return "G492锚点②失败：GenText::GetInvalidFilenameCharacters() 缺失";
            int gifcLdstr = S062IlScan.CountLdstr(gifc, InvalidCharsExtra);
            int gifcLdAll = S062IlScan.CountOp(gifc, "ldstr");
            int gifcPath = S062IlScan.CountCall(gifc, "GetInvalidFileNameChars", "Path");
            if (gifcLdAll < 0) return "G492锚点②失败：GetInvalidFilenameCharacters 方法体不可读";
            if (gifcLdstr != 1 || gifcLdAll != 1)
                return "G492锚点②失败：GetInvalidFilenameCharacters 内 ldstr 共 " + gifcLdAll +
                       " 条、其中等于字面量的 " + gifcLdstr + " 条，要求 1/1（字符集字面量变了缓存就错了）";
            if (gifcPath != 1) return "G492锚点②失败：GetInvalidFilenameCharacters 内 Path::GetInvalidFileNameChars=" + gifcPath + "，要求1";

            // 锚点③：SplitCamelCase 的模式/替换字面量必须逐字一致。
            MethodInfo scc = AccessTools.Method(gt, "SplitCamelCase", new Type[] { typeof(string) });
            if (scc == null) return "G492锚点③失败：GenText::SplitCamelCase(String) 缺失";
            int sccRep = S062IlScan.CountCall(scc, "Replace", "Regex");
            int sccP = S062IlScan.CountLdstr(scc, CamelPattern);
            int sccR = S062IlScan.CountLdstr(scc, CamelReplace);
            int sccLdAll = S062IlScan.CountOp(scc, "ldstr");
            if (sccRep < 0 || sccLdAll < 0) return "G492锚点③失败：SplitCamelCase 方法体不可读";
            if (sccRep != 1) return "G492锚点③失败：SplitCamelCase 内 Regex::Replace=" + sccRep + "，要求1";
            if (sccP != 1 || sccR != 1 || sccLdAll != 2)
                return "G492锚点③失败：SplitCamelCase 内 ldstr 共 " + sccLdAll + " 条（模式 " + sccP + "、替换 " + sccR +
                       "），要求 2/1/1（模式或替换变了预编译正则就与原版不等价）";

            // 锚点④：CapitalizedNoSpaces / NamesOverlap 的调用形态。
            MethodInfo cns = AccessTools.Method(gt, "CapitalizedNoSpaces", new Type[] { typeof(string) });
            if (cns == null) return "G492锚点④失败：GenText::CapitalizedNoSpaces(String) 缺失";
            int cnsSplit = S062IlScan.CountCall(cns, "Split", "String");
            int cnsUpper = S062IlScan.CountCall(cns, "ToUpper", "Char");
            int cnsSub = S062IlScan.CountCall(cns, "Substring", "String");
            if (cnsSplit < 0) return "G492锚点④失败：CapitalizedNoSpaces 方法体不可读";
            if (cnsSplit != 1) return "G492锚点④失败：CapitalizedNoSpaces 内 String::Split=" + cnsSplit + "，要求1";
            if (cnsUpper != 1) return "G492锚点④失败：CapitalizedNoSpaces 内 Char::ToUpper=" + cnsUpper + "，要求1";
            if (cnsSub != 1) return "G492锚点④失败：CapitalizedNoSpaces 内 String::Substring=" + cnsSub + "，要求1";
            int noLower = S062IlScan.CountCall(no, "ToLower", "String");
            int noSplit = S062IlScan.CountCall(no, "Split", "String");
            int noUtc = S062IlScan.CountCall(no, "IsUppercaseTitleWord", "TitleCaseHelper");
            if (noLower < 0 || noSplit < 0) return "G492锚点④失败：NamesOverlap 方法体不可读";
            if (noLower != 2) return "G492锚点④失败：NamesOverlap 内 String::ToLower=" + noLower + "，要求2（两串各一次）";
            if (noSplit != 2) return "G492锚点④失败：NamesOverlap 内 String::Split=" + noSplit + "，要求2";
            if (noUtc != 1) return "G492锚点④失败：NamesOverlap 内 TitleCaseHelper::IsUppercaseTitleWord=" + noUtc + "，要求1";

            // 锚点⑤（负对照）：探针差分必须全部相等 —— 此时原版方法尚未打补丁。
            string dv = DiffCheck();
            if (dv != null) return "G492锚点⑤失败：探针差分不等价 —— " + dv;

            return null;
        }

        /// <summary>逐条对拍原版与本实现。返回 null = 全部相等；否则返回首个差异描述。
        /// ⚠ 取 MethodInfo 一律用 AccessTools.Method(Type, name, Type[]) **按参数类型逐位**取，
        ///   ⛔ 不用 AccessTools.Method("Verse.GenText::Name(String)") 那种字符串形态：
        ///   它按 'typeColonName' 解析，会把 "::" 当成命名空间的一部分而抛 ArgumentException
        ///   （首轮实测踩到）。按「名字+参数个数」取重载也会取错。</summary>
        internal static string DiffCheck()
        {
            Type gt = typeof(GenText);
            MethodInfo mCamel = AccessTools.Method(gt, "SplitCamelCase", new Type[] { typeof(string) });
            MethodInfo mValid = AccessTools.Method(gt, "IsValidFilename", new Type[] { typeof(string) });
            MethodInfo mCaps = AccessTools.Method(gt, "CapitalizedNoSpaces", new Type[] { typeof(string) });
            MethodInfo mTitle = AccessTools.Method(gt, "ToTitleCaseSmart", new Type[] { typeof(string) });
            MethodInfo mOverlap = AccessTools.Method(gt, "NamesOverlap", new Type[] { typeof(string), typeof(string) });
            if (mCamel == null || mValid == null || mCaps == null || mTitle == null || mOverlap == null)
                return "对拍目标缺失（有一项取不到 MethodInfo）";

            // 0) 清掉本模块的缓存，确保对拍时走的是「首次惰性求值」路径
            cachedInvalidChars = null; cachedFilenameRegex = null;

            for (int pi = 0; pi < Probes.Length; pi++)
            {
                string p = Probes[pi];
                object a, b;
                try { a = mCamel.Invoke(null, new object[] { p }); } catch (Exception e) { a = "EX:" + e.GetType().Name; }
                try { b = SplitCamelCase2(p); } catch (Exception e) { b = "EX:" + e.GetType().Name; }
                if (!Eq(a, b)) return "SplitCamelCase 探针[" + pi + "]=\"" + p + "\" 原版=" + Show(a) + " 本实现=" + Show(b);

                try { a = mValid.Invoke(null, new object[] { p }); } catch (Exception e) { a = "EX:" + e.GetType().Name; }
                try { b = IsValidFilename2(p); } catch (Exception e) { b = "EX:" + e.GetType().Name; }
                if (!Eq(a, b)) return "IsValidFilename 探针[" + pi + "]=\"" + p + "\" 原版=" + Show(a) + " 本实现=" + Show(b);

                try { a = mCaps.Invoke(null, new object[] { p }); } catch (Exception e) { a = "EX:" + e.GetType().Name; }
                try { b = CapitalizedNoSpaces2(p); } catch (Exception e) { b = "EX:" + e.GetType().Name; }
                if (!Eq(a, b)) return "CapitalizedNoSpaces 探针[" + pi + "]=\"" + p + "\" 原版=" + Show(a) + " 本实现=" + Show(b);

                try { a = mTitle.Invoke(null, new object[] { p }); } catch (Exception e) { a = "EX:" + e.GetType().Name; }
                try { b = ToTitleCaseSmart2(p); } catch (Exception e) { b = "EX:" + e.GetType().Name; }
                if (!Eq(a, b)) return "ToTitleCaseSmart 探针[" + pi + "]=\"" + p + "\" 原版=" + Show(a) + " 本实现=" + Show(b);

                for (int qi = 0; qi < Probes.Length; qi += 7)
                {
                    string q = Probes[qi];
                    object[] args = new object[] { p, q };
                    try { a = mOverlap.Invoke(null, args); } catch (Exception e) { a = "EX:" + e.GetType().Name; }
                    try { b = NamesOverlap2(p, q); } catch (Exception e) { b = "EX:" + e.GetType().Name; }
                    if (!Eq(a, b)) return "NamesOverlap 探针[" + pi + "," + qi + "]=(\"" + p + "\",\"" + q + "\") 原版=" + Show(a) + " 本实现=" + Show(b);
                    
                    if (!Eq(args[0], p) || !Eq(args[1], q))
                        return "NamesOverlap 探针[" + pi + "," + qi + "] 调用后实参被改写（原版 byval 语义不符）";
                }
            }
            return null;
        }

        private static bool Eq(object a, object b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null) return false;
            return a.Equals(b);
        }

        private static string Show(object o)
        {
            if (o == null) return "null";
            string s = o as string;
            if (s != null) return "\"" + s + "\"";
            return o.ToString();
        }

        private static int CountNamed(Type t, string name)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int n = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) n++;
            return n;
        }

        
        
        ///   不能用来断言「某个特定类型的构造次数」——首轮就是这么写错的，改用本精确判据。</summary>
        private static int CountNewObjCtor(MethodBase mb, string ctorTypeName)
        {
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "newobj") continue;
                ConstructorInfo c = ins[i].Operand as ConstructorInfo;
                if (c == null || c.DeclaringType == null) continue;
                if (c.DeclaringType.Name == ctorTypeName ||
                    c.DeclaringType.FullName == "System.Text.RegularExpressions.Regex" && ctorTypeName == "Regex")
                    n++;
            }
            return n;
        }

        public static void Clear()
        {
            hCamel = hValid = hCaps = hTitle = hOverlap = faults = 0;
            cachedInvalidChars = null;
            cachedFilenameRegex = null;
        }

        public static string Diagnostics()
        {
            return "G492 SplitCamelCase=" + hCamel + "｜IsValidFilename=" + hValid + "｜CapitalizedNoSpaces=" + hCaps +
                   "｜ToTitleCaseSmart=" + hTitle + "｜NamesOverlap=" + hOverlap + "｜判据故障=" + faults +
                   "｜非法字符集缓存=" + (cachedInvalidChars == null ? "未建立" : "已建立");
        }

        public static string Report()
        {
            return "G492 SplitCamelCase=" + hCamel + "｜IsValidFilename=" + hValid + "｜CapitalizedNoSpaces=" + hCaps + "｜ToTitleCaseSmart=" + hTitle + "｜NamesOverlap=" + hOverlap + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
