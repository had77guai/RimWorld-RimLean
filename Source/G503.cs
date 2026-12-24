using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //   校准说明：本模块按 T = max(Y, J) = 3 的合成规则取 T3。
    //
    // 本模块消除的成本：**Verse.TaggedString.CapitalizeFirst() 对首字母为小写的文本每次都执行
    //   标签边界扫描 + 3×Substring + 2×Concat + 3 次 TaggedString::.ctor 重新装箱**。
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    //     GenText::NullOrEmpty x1
    //     TaggedString::FirstLetterBetweenTags x1   ← ★ 扫颜色标签边界找首个可见字母
    //     String::Substring x3 / String::Concat x2 / Char::ToUpper x3 / String::ToUpper x1
    //     TaggedString::.ctor x3                    ← ★ 三次重新装箱
    //     String::get_Chars x4 / get_Length x1 / op_Implicit x3 / ReadOnlySpan`1::.ctor x2
    //   ⚠ 注意：**它不走 GenText.CapitalizeFirst(String)**（体内无该调用）⇒ 与 G502 是两条独立成本，
    //     G502 的命中**不能**覆盖本条，本模块必须单独建。
    //   原文说明：「TaggedString.CapitalizeFirst 同构且额外维护标签边界扫描」—— 与 IL 实读一致。
    //
    
    //   覆盖：Verse.TaggedString::CapitalizeFirst() = **成本本体且唯一** ⇒ 本模块直接覆盖，无缺口。
    
    
    //
    // ── 机制 ─────────────────────────────────────────────────────────────────
    //   TaggedString 是**只读值类型**（RawText 单字段），CapitalizeFirst 不写任何宿主状态、不取随机数，
    //   返回值只由 RawText 决定 ⇒ 以 RawText 为键记忆化是纯记忆化，不丢语义。
    
    
    //   ⚠ 与语言无关：体内不碰 Translator/LanguageDatabase ⇒ 不存在切语言失效。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：无任何时间窗口 / 节奏门 / 计数门，**未套用其他模块的数值**。
    [LeanModule("G503", "TaggedString.CapitalizeFirst 标签边界扫描记忆化", 2, HostGen.V17)]
    public static class G503
    {
        public static ModuleState State;
        public const string ContractId = "G503.D13.5.taggedstring-capitalizefirst-memo.v1";

        public const string ContractDescription =
            "本模块消除 TaggedString.CapitalizeFirst 的重复成本（校准 T3）\n" +
            "TaggedString.CapitalizeFirst 全库 1234 处调用，小写首字母文本每次重新做标签边界扫描并分配新串。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  Verse.TaggedString::CapitalizeFirst codeSize=227 / 77 条\n" +
            "    GenText::NullOrEmpty x1 → TaggedString::FirstLetterBetweenTags x1（★ 扫颜色标签边界）\n" +
            "      → String::Substring x3 + String::Concat x2 + Char::ToUpper x3 + String::ToUpper x1\n" +
            "      → TaggedString::.ctor x3（★ 三次重新装箱）\n" +
            "  ⚠ 它**不走** GenText::CapitalizeFirst(String)（体内无该调用）⇒ 与 G502 是两条独立成本，\n" +
            "     G502 的命中不能覆盖本条，故单独建本模块。\n" +
            "改什么：以 RawText 为键记忆化 CapitalizeFirst 的返回，命中即跳体。\n" +
            "  TaggedString 是只读值类型，函数不写宿主状态、不取随机数 ⇒ 返回值只由 RawText 决定 ⇒ 纯记忆化。\n" +
            "  体内不碰 Translator/LanguageDatabase ⇒ 不存在切语言失效。\n" +
            "覆盖情况（1 条，1/1 覆盖）：Verse.TaggedString::CapitalizeFirst = 成本本体且唯一 ⇒ 直接覆盖。\n" +
            "  同句提到的 string.CapitalizeFirst 属另一模块 G502，本条不重复声明。\n" +
            "安全阀\n" +
            "  1. 锚点①：TaggedString 上名为 CapitalizeFirst 的方法必须恰好 1 个且恰好 0 参、实例方法\n" +
            "     （按参数类型逐位解析，绝不按名字取重载）；\n" +
            "  2. 锚点②：返回类型必须恰为 Verse.TaggedString（缓存的是 TaggedString，不是 string）；\n" +
            "  3. 锚点③：方法体内 Verse.TaggedString::FirstLetterBetweenTags 恰 1、System.String::Substring >= 1、\n" +
            "     System.String::Concat >= 1、TaggedString::.ctor >= 1（任一不见了说明成本本体已不在）；\n" +
            "  4. 锚点④（负对照）：Verse.GenText::CapitalizeFirst(String) 必须仍存在，且本模块 Targets **不含**它\n" +
            "     （它由 G502 承载；若本模块也挂上去，两者会互相争同一个入口）；Targets 只应返回 1 个方法；\n" +
            "  5. 入参 RawText 为 null 或空 ⇒ 原样放行；原版抛什么异常就让它抛什么，本模块不吞；\n" +
            "  6. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ★ RimLean 探针：Slot=模块清单行号(111)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 110;
        private const int MaxEntries = 1024;

        private static readonly Dictionary<string, TaggedString> memo = new Dictionary<string, TaggedString>();
        private static readonly object memoLock = new object();
        private static int hits, misses, faults, clears, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(TaggedString), "CapitalizeFirst", new Type[0]);
            if (t == null || t.IsStatic) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(TaggedString __instance, ref TaggedString __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string raw;
            try { raw = __instance.RawText; }
            catch (Exception e) { Probe.ReportException(Slot, "G503", e); return true; }
            if (string.IsNullOrEmpty(raw)) { if (meter) ModuleProbe.Miss(Slot); return true; }                // 安全阀 5
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                TaggedString cached;
                lock (memoLock)
                {
                    if (memo.TryGetValue(raw, out cached))
                    {
                        __result = cached;
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G503.TaggedString.CapitalizeFirst记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(TaggedString __instance, TaggedString __result)
        {
            string raw;
            try { raw = __instance.RawText; }
            catch (Exception e) { Probe.ReportException(Slot, "G503", e); return; }
            if (string.IsNullOrEmpty(raw)) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result.RawText == null) { skipped++; return; }   // 安全阀：只缓存非空
                lock (memoLock)
                {
                    if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                    memo[raw] = __result;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G503.TaggedString.CapitalizeFirst记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G503 命中=" + hits + "｜未命中=" + misses + "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G503要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G503宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：恰好 1 个、0 参、实例方法
            MethodInfo cap = null;
            int n = 0;
            MethodInfo[] ms = typeof(TaggedString).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "CapitalizeFirst") continue;
                n++;
                if (ms[i].GetParameters().Length == 0) cap = ms[i];
            }
            if (n != 1)
                return "G503锚点①失败：TaggedString 上名为 CapitalizeFirst 的方法数=" + n + "，要求恰好1";
            if (cap == null)
                return "G503锚点①失败：TaggedString::CapitalizeFirst() 缺失（目标方法不见了）";
            if (cap.IsStatic)
                return "G503锚点①失败：TaggedString::CapitalizeFirst() 变成了静态方法（形态变了）";

            // 锚点②：返回类型必须是 TaggedString
            if (cap.ReturnType != typeof(TaggedString))
                return "G503锚点②失败：CapitalizeFirst 返回类型为 " + cap.ReturnType.FullName + "，要求 Verse.TaggedString";

            // 锚点③：成本本体必须仍在方法体内
            int nFirst = S062IlScan.CountCall(cap, "FirstLetterBetweenTags", "TaggedString");
            int nSub = S062IlScan.CountCall(cap, "Substring", "String");
            int nConcat = S062IlScan.CountCall(cap, "Concat", "String");
            int nCtor = S062IlScan.CountCall(cap, ".ctor", "TaggedString");
            if (nFirst < 0 || nSub < 0 || nConcat < 0 || nCtor < 0)
                return "G503锚点③失败：CapitalizeFirst 方法体不可读（IL 解码失败）";
            if (nFirst != 1)
                return "G503锚点③失败：TaggedString::FirstLetterBetweenTags 命中数=" + nFirst + "，要求1";
            if (nSub < 1)
                return "G503锚点③失败：System.String::Substring 命中数=" + nSub + "，要求>=1（★ 分配来源不见了）";
            if (nConcat < 1)
                return "G503锚点③失败：System.String::Concat 命中数=" + nConcat + "，要求>=1（★ 分配来源不见了）";
            if (nCtor < 1)
                return "G503锚点③失败：TaggedString::.ctor 命中数=" + nCtor + "，要求>=1（★ 重新装箱不见了）";

            // 锚点④（负对照）：GenText::CapitalizeFirst(String) 仍存在，且不得被本模块挂上
            MethodInfo gx = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
            if (gx == null)
                return "G503锚点④失败：Verse.GenText::CapitalizeFirst(String) 缺失（它由 G502 承载，前提不见了）";
            if (S062IlScan.CountCall(cap, "CapitalizeFirst", "GenText") != 0)
                return "G503锚点④失败：TaggedString::CapitalizeFirst 体内出现了 GenText::CapitalizeFirst 调用" +
                       "（与 G502 重复覆盖，本模块的 R2 论证需重做）";
            if (Targets().Length != 1)
                return "G503锚点④失败：本模块 Targets() 返回 " + Targets().Length + " 个方法，要求恰好1（不得把 GenText 版也挂上）";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = clears = skipped = 0;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G503 TaggedString.CapitalizeFirst 命中=" + hits + "｜未命中=" + misses +
                   "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜硬上界=" + MaxEntries;
        }
    }
}
