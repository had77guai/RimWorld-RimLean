using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**GenText 的 Shorten / ToNewsCase / WithoutVowels 三个字符串工具的逐词二次分配与全量 Split/Join 数组**。
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    // 三个方法在 1.7 上都是**同名唯一重载**（自证：按 DeclaredOnly 枚举，Shorten=1 / ToNewsCase=1 / WithoutVowels=1）⇒ 无取错歧义。
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ **每词 1 次 Concat + 3 次 Substring + 1 次 WithoutVowels**，而 result 每轮都被整体重写
    //     ⇒ 累计 O(n²) 次字符拷贝。原版「循环中 text+= 累积拼接…长度随词数二次增长」已逐指令核实。
    //
    
    
    
    
    
    
    
    //   ⇒ 每次调用固定 6 次堆分配（闭包 + 委托 + Where 迭代器 + char[] + String 等），属可消除的分配成本。
    
    //
    
    
    //     循环：words[i].Length >= 2 时，i==0 分支走 Char::ToString→String::ToUpper+Substring(1)+Concat，i>0 分支走 String::ToLower
    
    
    
    //   ⇒ 2 个 N 长数组 + N 次 ToUpper/ToLower 中间串。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // 三个方法都是**纯函数**（IL 里除 String/LINQ 之外没有任何宿主调用，IL 实读确认无副作用），
    //   故用 Harmony prefix 直接给出等价结果并跳体（`__result` + `return false`）。
    //   实现全部是「按 ' ' 切分的流式一遍」+ 单个 StringBuilder，去掉 2 个词数组与逐词中间串。
    //
    // ★ **等价性不靠「读 IL 像」，靠差分实测**：Validate() 在 Gate 里先于 Harmony 挂载执行
    //   （Core.cs:804 Validate(s) 早于 :3695 ApplyConfiguration 的 Patch()），故那一刻原版方法
    //   还是未打补丁的真身。Validate() 用一个确定性探针语料**逐条对拍**原版与本模块实现，
    //   任何一个探针不等 ⇒ 立刻 Block。判据自带负对照：探针语料里同时放了会触发的元音、
    //   长度恰 2/3 的词、空串、连续空格、纯空格、大小写混合与非 ASCII 字符。
    //
    // 看路径不看方法名：成本完全长在三个方法的函数体内（Concat/Substring/Split/Join/LINQ），
    //   无别的宿主方法参与。
    
    //   两者均被本模块 prefix 覆盖。模块标题与详述另外点名 Shorten（它是 WithoutVowels 的唯一
    //   in-assembly 调用点，也是二次分配的来源），本模块**一并覆盖**（宁可超覆盖不可欠覆盖）。
    // 安全阀：见 ContractDescription「安全阀」段。
    // 生效性闸：本机制**不含任何时间窗口 / 节奏门 / 计数门**——纯函数重写，
    //   与任何 tick/帧节奏常量无关，未套用别片的数字。
    [LeanModule("G483", "GenText 短串工具去二次分配", 2, HostGen.V17)]
    public static class G483
    {
        public static ModuleState State;
        public const string ContractId = "G483.D13.5.gentext-short-strings.v1";

        public const string ContractDescription =
            "本模块消除的性能成本：\n" +
            "GenText 的 Shorten / ToNewsCase / WithoutVowels 逐词二次分配与全量 Split/Join 数组。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  三者在 1.7 上均为同名唯一重载（Shorten=1 / ToNewsCase=1 / WithoutVowels=1）⇒ 无取错歧义。\n" +
            "  GenText::Shorten(String) codeSize=146 / 78 条\n" +
            "    NullOrEmpty / Length<=4 原样返回 → Trim → Split(' ',None) 建全量词数组 → result=\"\"\n" +
            "    循环每词：Concat(result,\" \") ；Length>2 时再 Concat(result, Sub(0,1),\n" +
            "      WithoutVowels(Sub(1,Len-2)), Sub(Len-1,1))；Length<=2 的词**只加分隔符不追加词**。\n" +
            "    ⇒ 每词 1 Concat + 3 Substring + 1 WithoutVowels，且 result 每轮整体重写 ⇒ O(n²) 拷贝。\n" +
            "  GenText::WithoutVowels(String) codeSize=46 / 13 条\n" +
            "    newobj 闭包 → ldstr \"aeiouy\" → ldftn+newobj Func`2 → Enumerable::Where → ToArray\n" +
            "      → newobj String(Char[])\n" +
            "    ⇒ 每次固定多次堆分配，结果只等于「剔除不属于 \"aeiouy\" 的字符后按原序拼接」。\n" +
            "  GenText::ToNewsCase(String) codeSize=98 / 51 条\n" +
            "    Split(' ',None) 建数组 → 每词 Len>=2 时 i==0 走 Char::ToString→String::ToUpper+Substring(1)\n" +
            "      +Concat，i>0 走 String::ToLower → String::Join(\" \",数组) 再拷一份。\n" +
            "改什么：三个方法都是纯函数（IL 实读确认无宿主副作用），故 prefix 直接给等价结果并跳体。\n" +
            "  实现改为「按 ' ' 流式切分一遍 + 单个 StringBuilder」，去掉两个 N 长词数组与逐词中间串。\n" +
            "  WithoutVowels 的元音集逐字取自 IL 的 ldstr \"aeiouy\"（大小写敏感、序数比较）。\n" +
            "  ToNewsCase 保留原样的文化敏感写法：i==0 用 text[i].ToString.ToUpper（⛔ 不改用\n" +
            "    char.ToUpper —— ß 等字符下二者结果长度不同），i>0 用 string.ToLower(index,length)。\n" +
            "★ 等价性不靠「读 IL 像」，靠差分实测：Gate 里 Validate(s)（位于 Core.cs）先于 Harmony 挂载\n" +
            "  （Core.cs:3695 ApplyConfiguration 的 Patch），故那一刻原版方法仍是未打补丁的真身。\n" +
            "  Validate 用确定性探针语料逐条对拍原版与本实现，任一不等即 Block（见「探针语料」段）。\n" +
            "覆盖面：点名 GenText::ToNewsCase 与 GenText::WithoutVowels，均已覆盖；标题与详述\n" +
            "  另点名 Shorten（WithoutVowels 的唯一 in-assembly 调用点、二次分配来源），一并覆盖。\n" +
            "安全阀\n" +
            "  1. 锚点①：GenText 上 Shorten / ToNewsCase / WithoutVowels 各必须恰好 1 个重载且恰收 1 个\n" +
            "     String 参数——按名字取重载会取错；\n" +
            "  2. 锚点②：WithoutVowels 体内 ldstr 恰 1 条且字面量必须是 \"aeiouy\"——元音集变了则本模块\n" +
            "     的过滤逻辑就错了 ⇒ 立刻 Block（这是本条最关键的字面量锚点）；\n" +
            "  3. 锚点③：Shorten 体内 String::Concat 恰 2 处、Substring 恰 3 处、GenText::WithoutVowels\n" +
            "     调用恰 1 处、Split 调用恰 1 处——任一不符说明 1.7 IL 已漂移、本模块的重写前提不成立；\n" +
            "  4. 锚点④：ToNewsCase 体内 String::Join 恰 1 处、String::ToLower 的 callvirt 恰 1 处、\n" +
            "     Char::ToString 恰 1 处、String::ToUpper 的 callvirt 恰 1 处；\n" +
            "  5. 锚点⑤（负对照）：探针差分必须全部相等——语料里同时含「会触发的元音」\n" +
            "     「长度恰 2 与恰 3 的词」「空串」「连续空格」「纯空格」「大小写混合」「非 ASCII」，\n" +
            "     任一不等即判实现不等价；\n" +
            "  6. 入参为 null ⇒ 一律原样放行（⛔ 不猜原版对 null 的抛异常语义）；\n" +
                        "  · 三个方法全覆盖 ⇒ 该性能成本已全部消除。\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const string Vowels = "aeiouy";     

        private static int hitsShorten, hitsNews, hitsVowels, faults;
        private const int Slot = 107;
        private static bool diffDone;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo a = AccessTools.Method(typeof(GenText), "Shorten", new Type[] { typeof(string) });
            MethodInfo b = AccessTools.Method(typeof(GenText), "ToNewsCase", new Type[] { typeof(string) });
            MethodInfo c = AccessTools.Method(typeof(GenText), "WithoutVowels", new Type[] { typeof(string) });
            List<MethodBase> r = new List<MethodBase>(3);
            if (a != null) r.Add(a);
            if (b != null) r.Add(b);
            if (c != null) r.Add(c);
            return r.ToArray();
        }

        // ⚠ 2026-10-20：类级 [HarmonyTargetMethods] 已移除（改由各补丁方法用方法级
        //   [HarmonyPatch] 声明自己的靶）—— 实测二者不能并存，见补丁点段注释①。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。

        // ── 等价实现（全部为「流式一遍 + 单 StringBuilder」）────────────────────
        
        /// 元音集 "aeiouy" 与原闭包字段逐字一致，比较为序数（大小写敏感）。</summary>
        internal static string WithoutVowels2(string str)
        {
            int n = 0;
            for (int i = 0; i < str.Length; i++)
                if (Vowels.IndexOf(str[i]) < 0) n++;
            if (n == str.Length) return str;            // 无元音 ⇒ 值相同，直接回原引用
            char[] buf = new char[n];
            int j = 0;
            for (int i = 0; i < str.Length; i++)
            {
                char c = str[i];
                if (Vowels.IndexOf(c) < 0) buf[j++] = c;
            }
            return new string(buf, 0, n);
        }

        private static void AppendWithoutVowels(StringBuilder sb, string s, int idx, int count)
        {
            for (int k = 0; k < count; k++)
            {
                char c = s[idx + k];
                if (Vowels.IndexOf(c) < 0) sb.Append(c);
            }
        }

        
        /// 语义（含两条容易被漏掉的原版怪癖）：
        ///   ① Length &lt;= 4 原样返回（先判 NullOrEmpty，再判长度）；
        ///   ② Split(' ', None) 之后，**长度 &lt;= 2 的词被整词丢弃**，但它前面的分隔符照加。
        /// 二者都靠与原版逐条对拍钉住（锚点⑤）。</summary>
        internal static string Shorten2(string text)
        {
            if (GenText.NullOrEmpty(text) || text.Length <= 4) return text;
            text = text.Trim();
            StringBuilder sb = new StringBuilder(text.Length);
            int start = 0, i = 0;
            while (true)
            {
                int sp = text.IndexOf(' ', start);
                int end = sp < 0 ? text.Length : sp;
                int len = end - start;
                if (i > 0) sb.Append(' ');
                if (len > 2)
                {
                    sb.Append(text[start]);                             // Substring(0,1)
                    AppendWithoutVowels(sb, text, start + 1, len - 2);  // WithoutVowels(Substring(1,Len-2))
                    sb.Append(text[end - 1]);                           // Substring(Len-1,1)
                }
                if (sp < 0) break;
                start = sp + 1;
                i++;
            }
            return sb.ToString();
        }

        
        /// i==0 分支必须写成 text[i].ToString().ToUpper()（⛔ 不能换 char.ToUpper）：
        /// 二者在 ß 等字符上长度不同（"ß".ToUpper() == "SS"，char.ToUpper('ß') == 'ß'）。
        /// 长度 &lt; 2 的词原版**原样保留**，不是丢弃——与 Shorten 的怪癖正好相反。</summary>
        internal static string ToNewsCase2(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            int start = 0, i = 0;
            while (true)
            {
                int sp = text.IndexOf(' ', start);
                int end = sp < 0 ? text.Length : sp;
                int len = end - start;
                if (i > 0) sb.Append(' ');
                if (len >= 2)
                {
                    if (i == 0) { sb.Append(text[start].ToString().ToUpper()); sb.Append(text, start + 1, len - 1); }
                    else sb.Append(text.Substring(start, len).ToLower());
                }
                else sb.Append(text, start, len);
                if (sp < 0) break;
                start = sp + 1;
                i++;
            }
            return sb.ToString();
        }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        // ⚠ 2026-10-20 修（真程序集挂载实测：patched=0 静默零挂载）：
        //   ① 补丁方法原本**没有** [HarmonyPrefix] 标记 ⇒ Harmony 类处理器找不到任何补丁方法
        //      ⇒ 零挂载且**不报错**（最隐蔽的一种）。实测：类级裸
        //      [HarmonyPatch] 下名为 "Prefix" 的方法会被**按名字**捞出来，但**没有目标** ⇒
        //      抛 "Undefined target method for patch method" ⇒ 标记是必需的，不是可选的。
        //   ② 原用类级 [HarmonyTargetMethods]（返 3 个靶）⇒ Harmony 会把容器内**全部**补丁方法
        //      套到**每个**靶上。实测：类级 TargetMethods 与方法级
        //      [HarmonyPatch] **不能并存**（"You cannot combine TargetMethod, TargetMethods ...
        //      with individual annotations"）⇒ 去掉类级 TargetMethods，改由每个补丁方法各自
        //      用方法级 [HarmonyPatch] 声明自己的靶（与 N16 / G01 / G2252 同形）。
        
        
        //      **一个都对不上**（Harmony 按名字绑 ⇒ 会抛 Parameter "text" not found）。
        //      改用 Harmony 的**位置绑定** __0（__arg0 不是约定名，__0 才是）。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets（跨模块冲突扫描），Validate() 用它自检。
        // ⚠ 三个靶同名唯一（1.7 实读：Shorten=1 / ToNewsCase=1 / WithoutVowels=1）⇒ 声明不歧义。
        // ⚠ WithoutVowels 在 1.7 上是**非 public**，Harmony 的 AccessTools 取法含 NonPublic ⇒ 仍能解析。
        [HarmonyPatch(typeof(GenText), "Shorten", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixShorten(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string text = __0;
            if (text == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                                  // 安全阀 6
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = Shorten2(text); hitsShorten++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G483.Shorten/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "ToNewsCase", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixToNewsCase(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string text = __0;
            if (text == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = ToNewsCase2(text); hitsNews++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G483.ToNewsCase/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPatch(typeof(GenText), "WithoutVowels", new Type[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool PrefixWithoutVowels(string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string str = __0;
            if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try { __result = WithoutVowels2(str); hitsVowels++; if (meter) ModuleProbe.Hit(Slot); return false; }
            catch (Exception e) { faults++; Gate.Block(State, "G483.WithoutVowels/" + Gate.Desc(e)); return true; }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        /// <summary>确定性探针语料：刻意同时覆盖会触发的元音、长度恰 2/恰 3 的词、空串、
        /// 连续空格、纯空格、大小写混合与非 ASCII（ß / 你好）——既是正对照也是负对照。</summary>
        internal static readonly string[] Probes = new string[]
        {
            "", "a", "ab", "abc", "abcd", "abcde", "hello", "hello world",
            "a b c d e", "aeiouy", "AEIOUY", "aeiouyAEIOUYxyz", "xyz",
            "  leading", "trailing  ", "double  space  here", "     ",
            "ß straße", "你好 abc world", "MiXeD CaSe HeRe",
            "colonist needs rescuing now", "the quick brown fox jumps",
            "a-b-c-d-e-f-g", "tab\tsep", "new\nline", "a  b",
            "Supercalifragilisticexpialidocious", "Mr. X went to town today",
            "1234567890 0987654321", "aaaa bbbb cccc dddd", "aaaaa bbbbb ccccc"
        };

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G483要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G483宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type gt = typeof(GenText);

            // 锚点①：三个方法各自同名唯一且恰收 1 个 String。
            // ⚠ GenText.WithoutVowels 在 1.7 上是**非 public**（编译期直接调用会 CS0117），
            //   故对拍一律走 AccessTools 取到的 MethodInfo 反射调用，不在源码里直接引用它。
            MethodInfo sh = AccessTools.Method(gt, "Shorten", new Type[] { typeof(string) });
            MethodInfo nc = AccessTools.Method(gt, "ToNewsCase", new Type[] { typeof(string) });
            MethodInfo wv = AccessTools.Method(gt, "WithoutVowels", new Type[] { typeof(string) });
            if (sh == null) return "G483锚点①失败：GenText::Shorten(String) 缺失";
            if (nc == null) return "G483锚点①失败：GenText::ToNewsCase(String) 缺失";
            if (wv == null) return "G483锚点①失败：GenText::WithoutVowels(String) 缺失";
            if (CountNamed(gt, "Shorten") != 1) return "G483锚点①失败：GenText 上名为 Shorten 的重载数=" + CountNamed(gt, "Shorten") + "，要求1";
            if (CountNamed(gt, "ToNewsCase") != 1) return "G483锚点①失败：GenText 上名为 ToNewsCase 的重载数=" + CountNamed(gt, "ToNewsCase") + "，要求1";
            if (CountNamed(gt, "WithoutVowels") != 1) return "G483锚点①失败：GenText 上名为 WithoutVowels 的重载数=" + CountNamed(gt, "WithoutVowels") + "，要求1";

            // 锚点②：WithoutVowels 的元音集字面量必须恰 1 条且为 "aeiouy"。
            int nLd = S062IlScan.CountLdstr(wv, Vowels);
            int nLdAll = S062IlScan.CountOp(wv, "ldstr");
            if (nLdAll < 0) return "G483锚点②失败：WithoutVowels 方法体不可读";
            if (nLd != 1 || nLdAll != 1)
                return "G483锚点②失败：WithoutVowels 内 ldstr 共 " + nLdAll + " 条、其中等于 \"" + Vowels +
                       "\" 的 " + nLd + " 条，要求 1/1（元音集变了则本模块的过滤逻辑就错了）";

            // 锚点③：Shorten 体内的调用形态。
            int shConcat = S062IlScan.CountCall(sh, "Concat", "String");
            int shSub = S062IlScan.CountCall(sh, "Substring", "String");
            int shWv = S062IlScan.CountCall(sh, "WithoutVowels", "GenText");
            int shSplit = S062IlScan.CountCall(sh, "Split", "String");
            if (shConcat < 0) return "G483锚点③失败：Shorten 方法体不可读";
            if (shConcat != 2) return "G483锚点③失败：Shorten 内 String::Concat=" + shConcat + "，要求2（IL 实读为 2 参与 4 参各一）";
            if (shSub != 3) return "G483锚点③失败：Shorten 内 Substring=" + shSub + "，要求3";
            if (shWv != 1) return "G483锚点③失败：Shorten 内 GenText::WithoutVowels 调用=" + shWv + "，要求1";
            if (shSplit != 1) return "G483锚点③失败：Shorten 内 String::Split=" + shSplit + "，要求1";

            // 锚点④：ToNewsCase 体内的调用形态。
            int ncJoin = S062IlScan.CountCall(nc, "Join", "String");
            int ncLower = S062IlScan.CountCall(nc, "ToLower", "String");
            int ncCharTS = S062IlScan.CountCall(nc, "ToString", "Char");
            int ncUpper = S062IlScan.CountCall(nc, "ToUpper", "String");
            int ncSplit = S062IlScan.CountCall(nc, "Split", "String");
            if (ncJoin < 0) return "G483锚点④失败：ToNewsCase 方法体不可读";
            if (ncJoin != 1) return "G483锚点④失败：ToNewsCase 内 String::Join=" + ncJoin + "，要求1";
            if (ncLower != 1) return "G483锚点④失败：ToNewsCase 内 String::ToLower=" + ncLower + "，要求1";
            if (ncCharTS != 1) return "G483锚点④失败：ToNewsCase 内 Char::ToString=" + ncCharTS + "，要求1";
            if (ncUpper != 1) return "G483锚点④失败：ToNewsCase 内 String::ToUpper=" + ncUpper + "，要求1";
            if (ncSplit != 1) return "G483锚点④失败：ToNewsCase 内 String::Split=" + ncSplit + "，要求1";

            // 锚点⑤（负对照 = 差分实测）：与真程序集上的原版逐条对拍。
            // Gate 里 Validate 先于 Harmony 挂载 ⇒ 此刻原版未被补丁，返回的就是 1.7 真值。
            // diffDone 保证只在首次（未打补丁时）跑一次，之后的周期性 AuditAll 不再重复对拍。
            if (!diffDone)
            {
                try
                {
                    for (int i = 0; i < Probes.Length; i++)
                    {
                        string p = Probes[i];
                        string a1 = (string)sh.Invoke(null, new object[] { p }), b1 = Shorten2(p);
                        if (!string.Equals(a1, b1, StringComparison.Ordinal))
                            return "G483锚点⑤差分失败：Shorten 探针[" + i + "]=\"" + p + "\" 原版=\"" + a1 + "\" 本模块=\"" + b1 + "\"";
                        string a2 = (string)nc.Invoke(null, new object[] { p }), b2 = ToNewsCase2(p);
                        if (!string.Equals(a2, b2, StringComparison.Ordinal))
                            return "G483锚点⑤差分失败：ToNewsCase 探针[" + i + "]=\"" + p + "\" 原版=\"" + a2 + "\" 本模块=\"" + b2 + "\"";
                        // ⚠ WithoutVowels 非 public ⇒ 反射调用取 1.7 真值（同一 IL 的 Shorten 亦同法）
                        string a3 = (string)wv.Invoke(null, new object[] { p }), b3 = WithoutVowels2(p);
                        if (!string.Equals(a3, b3, StringComparison.Ordinal))
                            return "G483锚点⑤差分失败：WithoutVowels 探针[" + i + "]=\"" + p + "\" 原版=\"" + a3 + "\" 本模块=\"" + b3 + "\"";
                    }
                    diffDone = true;
                }
                catch (Exception e) { return "G483锚点⑤差分抛异常 " + Gate.Desc(e); }
            }
            return null;
        }

        private static int CountNamed(Type t, string name)
        {
            int n = 0;
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) n++;
            return n;
        }

        public static void Clear()
        {
            hitsShorten = hitsNews = hitsVowels = faults = 0;
            diffDone = false;
        }

        public static string Diagnostics()
        {
            return "G483 Shorten=" + hitsShorten + "｜ToNewsCase=" + hitsNews +
                   "｜WithoutVowels=" + hitsVowels + "｜判据故障=" + faults +
                   "｜差分已跑=" + diffDone + "｜元音集=\"" + Vowels + "\"";
        }

        public static string Report()
        {
            return "G483 Shorten=" + hitsShorten + "｜ToNewsCase=" + hitsNews + "｜WithoutVowels=" + hitsVowels + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
