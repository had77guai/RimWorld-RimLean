using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Verse.GenText.CapitalizeFirst(String) 对首字母为小写的文本每次都执行
    //   FirstLetterBetweenTags 扫描 + 3×Substring + 2×String.Concat + Char::ToUpper/ToUpper 串接分配新串**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    //     Char::IsUpper x1                      ← 快路径判据（首字母已大写 ⇒ 原样返回）
    //     GenText::FirstLetterBetweenTags x1    ← ★ 跳过颜色标签，扫描首个可见字母
    //     GenText::NullOrEmpty x1
    //     String::Substring x3 / String::Concat x2 / Char::ToUpper x2 / String::ToUpper x1
    //     String::get_Chars x3 / get_Length x1 / op_Implicit x3 / ReadOnlySpan`1::.ctor x2
    //   ⇒ **成本本体就是 miss 分支里的 Substring + Concat 串接分配**。
    //
    
    //   ① Verse.GenText::CapitalizeFirst(String) = **成本本体** ⇒ 本模块直接覆盖；
    
    //      get_Label + GenText::CapitalizeFirst 各 1 次；它的**全部**成本就是那次 CapitalizeFirst ⇒ 已覆盖；
    
    
    
    //      CapitalizeFirst 只在缓存未命中时各调 1 次 ⇒ 它不是热成本，且本条**不要求**给它加缓存 ⇒
    //      不在本条待消除项内（锚点⑤把它钉住，保证对照面还在、且 Targets 不含它）。
    //   ⇒ 5/5 逐条覆盖，无缺口。
    //
    // ── 机制 ─────────────────────────────────────────────────────────────────
    //   CapitalizeFirst 是**纯函数**：IL 实读体内无任何宿主字段写入、无副作用、无随机性，
    //   返回值只由入参字符串决定 ⇒ 以「入参源串」为键记忆化是纯记忆化，不丢语义。
    //   与 G484 同形的两个安全选择：
    //     · **只缓存非空结果**：null 入参与原版抛/空返回一律原样放行，不猜原版异常语义；
    //     · **有界字典 + 到顶整表清空**（1024 条，与原版 GenLabel::ThingLabel 的 2000 idiom 同形）。
    //   ⚠ **与语言无关**：IL 实读 CapitalizeFirst 全程不碰 Translator/LanguageDatabase
    //     （只有 IsUpper / FirstLetterBetweenTags / Substring / Concat / ToUpper）⇒ 不存在切语言失效问题
    //     （对照 G505 代词族要处理这个问题）。
    //
    // 安全阀：见 ContractDescription「安全阀」段。
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据只有「字典里有这个源串」，
    //   与任何 tick/帧节奏常量无关，**未套用其他模块的数字**。
    [LeanModule("G502", "GenText.CapitalizeFirst 首字母大写记忆化", 2, HostGen.V17)]
    public static class G502
    {
        public static ModuleState State;
        public const string ContractId = "G502.D13.5.capitalizefirst-memo.v1";

        public const string ContractDescription =
            "本模块消除 CapitalizeFirst 无缓存重复分配的成本\n" +
            "Command/Gene/TreeNode_ThingCategory 的 LabelCap 与 GenText.CapitalizeFirst(String) 对\n" +
            "首字母为小写的文本每次都重新 FirstLetterBetweenTags 扫描 + Substring + Concat 串接分配新串，无缓存。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  GenText::CapitalizeFirst(String) codeSize=145 / 59 条\n" +
            "    Char::IsUpper x1（快路径）→ miss 时 GenText::FirstLetterBetweenTags x1（跳过颜色标签）\n" +
            "      → String::Substring x3 + String::Concat x2 + Char::ToUpper x2 + String::ToUpper x1\n" +
            "  三个派生 LabelCap 各只有 codeSize=12 / 4 条指令：get_Label + CapitalizeFirst 各 1 次\n" +
            "    ⇒ Command::get_LabelCap / Gene::get_LabelCap / TreeNode_ThingCategory::get_LabelCap\n" +
            "       的全部成本就是那一次 CapitalizeFirst。\n" +
            "  Def::get_LabelCap codeSize=62 / 20 条，已有 cachedLabelCap 一次性缓存，CapitalizeFirst 仅在未命中时调用。\n" +
            "改什么：以「入参源串」为键记忆化 CapitalizeFirst(String) 的返回，命中即跳体。\n" +
            "  CapitalizeFirst 是纯函数（IL 内无字段写入、无副作用、无随机性，返回值只由入参决定）。\n" +
            "  ★ 只缓存非空结果：null 入参与原版抛/空返回一律原样放行，不猜原版异常语义。\n" +
            "  有界字典 1024 条，到顶整表清空（与原版 GenLabel::ThingLabel 的 2000 idiom 同形）。\n" +
            "  该函数全程不碰 Translator/LanguageDatabase ⇒ 不存在切语言失效（对照 G505）。\n" +
            "覆盖面对照（点名 5 条，5/5 覆盖）：① CapitalizeFirst = 成本本体，直接覆盖；\n" +
            "  ② Command::get_LabelCap ③ Gene::get_LabelCap ④ TreeNode_ThingCategory::get_LabelCap\n" +
            "     各为 4 指令薄包装，全部成本就是那一次 CapitalizeFirst ⇒ 随之覆盖；\n" +
            "  ⑤ Def::get_LabelCap 已自带 cachedLabelCap，本条不是要给它加缓存 ⇒ 不动（锚点⑤钉住对照面）。\n" +
            "安全阀\n" +
            "  1. 锚点①：GenText 上恰有 2 个名为 CapitalizeFirst 的重载，且恰有 1 个只收 1 个 String\n" +
            "     ——按名字取重载会取错，必须按参数类型逐位解析；\n" +
            "  2. 锚点②：另一个 CapitalizeFirst(String,Def) 必须仍存在（负对照：少了一个说明形态变了），\n" +
            "     且本模块 Targets **不含**它（Targets 只应返回 1 个方法，多于 1 即说明挂载点被扩了）；\n" +
            "  3. 锚点③：目标方法体内 GenText::FirstLetterBetweenTags 恰 1、System.Char::IsUpper 恰 1、\n" +
            "     System.String::Substring >= 1、System.String::Concat >= 1（少一条说明成本本体已不在）；\n" +
            "  4. 锚点④：返回类型必须恰为 System.String（缓存的是字符串，不是别的形态）；\n" +
            "  5. 锚点⑤（负对照）：Command/Gene/TreeNode_ThingCategory 三个 get_LabelCap 必须仍存在，\n" +
            "     且各自指令数必须仍为 4（它们是「薄包装」这一覆盖论证的事实基础，形态变了要重新论证）；\n" +
            "  6. 入参为 null 或空 ⇒ 原样放行；原版抛什么异常就让它抛什么，本模块不吞；\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxEntries = 1024;

        private static readonly Dictionary<string, string> memo = new Dictionary<string, string>();
        private static int hits, misses, faults, clears, skipped;
        private const int Slot = 109;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // ⚠ 按参数类型逐位解析，绝不按「名字 + 参数个数」取重载
            MethodInfo t = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(string str, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (string.IsNullOrEmpty(str)) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // 安全阀 6
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                string cached;
                if (memo.TryGetValue(str, out cached) && cached != null)
                {
                    __result = cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                     // 命中 ⇒ 省掉 Substring+Concat 分配
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G502.CapitalizeFirst记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(string str, string __result)
        {
            if (string.IsNullOrEmpty(str)) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result == null) { skipped++; return; }          // 安全阀：只缓存非空
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[str] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G502.CapitalizeFirst记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G502要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G502宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：按参数类型逐位解析重载
            MethodInfo one = null, two = null, other = null;
            int n = 0;
            MethodInfo[] ms = typeof(GenText).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                         BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "CapitalizeFirst") continue;
                n++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) one = ms[i];
                else if (ps.Length == 2 && ps[0].ParameterType == typeof(string)) two = ms[i];
                else other = ms[i];
            }
            if (n != 2)
                return "G502锚点①失败：GenText 上名为 CapitalizeFirst 的方法数=" + n + "，要求恰好2（1 参 + 2 参各一）";
            if (one == null)
                return "G502锚点①失败：GenText::CapitalizeFirst(String) 缺失（点名重载不见了）";

            // 锚点②：负对照 —— 另一个重载必须仍在，且 Targets 不含它
            if (two == null || other != null)
                return "G502锚点②失败：GenText::CapitalizeFirst(String,Def) 形态变了（负对照失效）";
            if (Targets().Length != 1)
                return "G502锚点②失败：本模块 Targets() 返回 " + Targets().Length + " 个方法，要求恰好1（不得把 String,Def 重载也挂上）";

            // 锚点④：返回类型必须恰为 String
            if (one.ReturnType != typeof(string))
                return "G502锚点④失败：CapitalizeFirst 返回类型为 " + one.ReturnType.FullName + "，要求 System.String";

            // 锚点③：成本本体必须仍在方法体内
            int nFirst = S062IlScan.CountCall(one, "FirstLetterBetweenTags", "GenText");
            int nIsUpper = S062IlScan.CountCall(one, "IsUpper", "Char");
            int nSub = S062IlScan.CountCall(one, "Substring", "String");
            int nConcat = S062IlScan.CountCall(one, "Concat", "String");
            if (nFirst < 0 || nIsUpper < 0 || nSub < 0 || nConcat < 0)
                return "G502锚点③失败：CapitalizeFirst 方法体不可读（IL 解码失败）";
            if (nFirst != 1)
                return "G502锚点③失败：CapitalizeFirst 内 GenText::FirstLetterBetweenTags 命中数=" + nFirst + "，要求1";
            if (nIsUpper != 1)
                return "G502锚点③失败：CapitalizeFirst 内 System.Char::IsUpper 命中数=" + nIsUpper + "，要求1";
            if (nSub < 1)
                return "G502锚点③失败：CapitalizeFirst 内 System.String::Substring 命中数=" + nSub + "，要求>=1（★ 分配来源不见了）";
            if (nConcat < 1)
                return "G502锚点③失败：CapitalizeFirst 内 System.String::Concat 命中数=" + nConcat + "，要求>=1（★ 分配来源不见了）";

            // 锚点⑤（负对照）：三个薄包装 LabelCap 仍存在且仍是 4 指令
            string[] thin = { "Command", "Gene", "TreeNode_ThingCategory" };
            for (int i = 0; i < thin.Length; i++)
            {
                MethodInfo g = AccessTools.Method(AccessTools.TypeByName("Verse." + thin[i]), "get_LabelCap");
                if (g == null)
                    return "G502锚点⑤失败：Verse." + thin[i] + "::get_LabelCap 缺失（薄包装论证的前提不见了）";
                int ins = S062IlScan.CountInstructions(g);
                if (ins != 4)
                    return "G502锚点⑤失败：Verse." + thin[i] + "::get_LabelCap 指令数=" + ins +
                           "，要求4（不再是薄包装 ⇒ 逐路径覆盖论证必须重做）";
            }
            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = clears = skipped = 0;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G502 CapitalizeFirst 命中=" + hits + "｜未命中=" + misses +
                   "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜硬上界=" + MaxEntries;
        }

        public static string Report()
        {
            return "G502 CapitalizeFirst 命中=" + hits + "｜未命中=" + misses + "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
