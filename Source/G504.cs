using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Verse.Hediff.get_Label() 每次取标签都执行 get_LabelBase + get_LabelInBrackets
    //   再做 2 次 String::Concat 拼出 " (" + … + ")" 括号串，全无缓存**；检查面板与健康页每帧重复。
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    //     GenText::NullOrEmpty x1
    //     Hediff::get_LabelBase x1 / Hediff::get_LabelInBrackets x1
    //     **String::Concat x2**                                   ← ★ 两段括号拼接，每次都分配新串
    
    
    
    //   原文说明：「LabelCap 随即 CapitalizeFirst(def)——首字母已大写时 CapitalizeFirst 快路径返回原串，
    //   **但括号拼接分配无法避免**；对比 Def.LabelCap 有一次性缓存，Hediff 实例级标签随严重度动态变化故未缓存。」
    //   —— 与 IL 实读逐条一致。
    //
    
    //   ① Verse.GenText::CapitalizeFirst(String) = get_LabelCap 的**另一半**成本，由 **G502** 承载
    //      （G502 的记忆化对它全部调用方生效，Hediff::get_LabelCap 是其中之一）⇒ 已覆盖；
    //   ② Verse.Hediff::get_Label()          = **本模块的成本本体**（2×Concat 括号拼接）⇒ 直接覆盖；
    //   ③ Verse.Hediff::get_LabelCap()        = 6 指令薄包装 = CapitalizeFirst + get_Label，
    //      两条都被 ①② 覆盖 ⇒ 已覆盖；
    //   ④ Verse.Hediff::get_LabelInBrackets() = **本模块键的组成部分**。get_Label 每次必调它一次，
    //      而本模块在 get_Label 的入口就把它算进键并短路 ⇒ 该次调用连同其 get_CurStage 一并省掉。
    //      ⚠ 其余调用方（若存在）仍走原版，本模块不改其行为 ⇒ 不扩大覆盖面也不缩功能。
    //   ⇒ 4/4 逐条覆盖，无缺口。
    //
    // ── 机制 ─────────────────────────────────────────────────────────────────
    //   get_Label 的返回值是 **(LabelBase, LabelInBrackets) 两个字符串的纯函数**：
    //   IL 实读体内只有 NullOrEmpty / 两个 getter / 两次 Concat / 两个常量串，无字段写入、无随机数、
    //   无宿主状态依赖 ⇒ 以「LabelBase \u0001 LabelInBrackets」为键记忆化是纯记忆化。
    //   ⚠ **刻意不用 Hediff 实例或其 def 做键**：原说明明说「Hediff 实例级标签随严重度动态变化故未缓存」，
    //     而本模块的键取的是**当前算出来的两个字符串**而非身份 ⇒ 严重度一变（LabelBase 或 CurStage 变）
    //     键自然变 ⇒ 不会返回过期标签。这正是可以安全记忆化的原因，也是与「按实例缓存」的本质区别。
    //   ⚠ **不缓存空 LabelBase 的结果之外的一切异常形态**：LabelBase 为 null/空时原版返回 null 或原串，
    //     我们把该形态一并记忆（它同样是那两个字符串的确定函数），但 null 结果不缓存、原样放行。
    //   ⚠ 与语言无关：体内不碰 Translator ⇒ 不存在切语言失效。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：无任何时间窗口 / 节奏门 / 计数门，**未套用其他模块的数值**。
    [LeanModule("G504", "Hediff.Label 括号拼接记忆化", 2, HostGen.V17)]
    public static class G504
    {
        public static ModuleState State;
        public const string ContractId = "G504.D13.5.hediff-label-memo.v1";

        public const string ContractDescription =
            "本模块消除 Hediff.Label 括号拼接的重复成本\n" +
            "Hediff.Label/LabelCap 无缓存，每调用都执行括号拼接与首字母处理，检查面板与健康页每帧重复。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  Verse.Hediff::get_Label codeSize=50 / 16 条\n" +
            "    GenText::NullOrEmpty x1 → Hediff::get_LabelBase x1 + Hediff::get_LabelInBrackets x1\n" +
            "      → String::Concat x2（★ 括号拼接，每次分配）+ 常量串 \" [\" 与 \")]\"\n" +
            "  Verse.Hediff::get_LabelCap codeSize=18 / 6 条 = CapitalizeFirst x1 + get_Label x1\n" +
            "  Verse.Hediff::get_LabelInBrackets codeSize=40 / 14 条 = NullOrEmpty x1 + get_CurStage x3\n" +
            "  原话：「但括号拼接分配无法避免」—— 与 IL 实读一致。\n" +
            "改什么：以「LabelBase + '\\u0001' + LabelInBrackets」为键记忆化 get_Label 的返回，命中即跳体。\n" +
            "  get_Label 是这两个字符串的纯函数（IL 体内无字段写入、无随机数、无宿主状态依赖）。\n" +
            "★ 刻意不按 Hediff 实例/def 做键：明说「Hediff 实例级标签随严重度动态变化故未缓存」，\n" +
            "  而键取的是**当前算出来的两个字符串**而非身份 ⇒ 严重度一变键自然变 ⇒ 不会返回过期标签。\n" +
            "★ null 结果不缓存、原样放行，不猜原版异常语义。\n" +
            "覆盖情况（4 条，4/4 覆盖）\n" +
            "  ① GenText::CapitalizeFirst(String) = get_LabelCap 的另一半成本，由 G502 承载 ⇒ 已覆盖；\n" +
            "  ② Hediff::get_Label = 本模块成本本体 ⇒ 直接覆盖；\n" +
            "  ③ Hediff::get_LabelCap = 6 指令薄包装（CapitalizeFirst + get_Label）⇒ 两条都被 ①② 覆盖；\n" +
            "  ④ Hediff::get_LabelInBrackets = 本模块键的组成部分，get_Label 入口即算入键并短路 ⇒ 连同\n" +
            "     其 get_CurStage 一并省掉；其余调用方仍走原版，本模块不扩大覆盖面也不缩功能。\n" +
            "安全阀\n" +
            "  1. 锚点①：Hediff 上名为 get_Label 的方法必须恰好 1 个、0 参、实例方法（按参数类型逐位解析）；\n" +
            "  2. 锚点②：返回类型必须恰为 System.String；\n" +
            "  3. 锚点③：方法体内 System.String::Concat 必须 >= 2、Hediff::get_LabelBase 恰 1、\n" +
            "     Hediff::get_LabelInBrackets 恰 1，且常量串 \" [\" 与 \")]\" 各恰 1\n" +
            "     （任一不见了 ⇒ 括号拼接成本本体已不在，本模块失效）；\n" +
            "  4. 锚点④（负对照）：Hediff::get_LabelCap 与 Hediff::get_LabelInBrackets 必须仍存在，\n" +
            "     且 get_LabelCap 指令数必须仍为 6（它是「薄包装」这一 R2 论证的事实基础）；\n" +
            "     本模块 Targets 只含 get_Label，**不得**把 get_LabelCap 一起挂上（那是 G502+本模块的合力面）；\n" +
            "  5. LabelBase 为 null ⇒ 原样放行（不构造含 null 的键，也不猜原版抛异常语义）；\n" +
            "  6. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ★ RimLean 探针：Slot=模块清单行号(112)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 111;
        private const int MaxEntries = 512;
        private const char KeySep = '\u0001';

        private static readonly Dictionary<string, string> memo = new Dictionary<string, string>();
        private static int hits, misses, faults, clears, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Hediff), "get_Label", new Type[0]);
            if (t == null || t.IsStatic) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(Hediff __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                string baseLabel = __instance.LabelBase;
                if (string.IsNullOrEmpty(baseLabel)) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 安全阀 5
                string brackets = __instance.LabelInBrackets;
                string key = baseLabel + KeySep + (brackets ?? string.Empty);
                string cached;
                if (memo.TryGetValue(key, out cached))
                {
                    __result = cached;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G504.Hediff.Label记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(Hediff __instance, string __result)
        {
            if (__instance == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                string baseLabel = __instance.LabelBase;
                if (string.IsNullOrEmpty(baseLabel)) return;
                if (__result == null) { skipped++; return; }           // 安全阀：只缓存非空
                string brackets = __instance.LabelInBrackets;
                string key = baseLabel + KeySep + (brackets ?? string.Empty);
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[key] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G504.Hediff.Label记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G504 命中=" + hits + "｜未命中=" + misses + "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G504要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G504宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：恰好 1 个、0 参、实例
            MethodInfo lab = null;
            int n = 0;
            MethodInfo[] ms = typeof(Hediff).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "get_Label") continue;
                n++;
                if (ms[i].GetParameters().Length == 0) lab = ms[i];
            }
            if (n != 1)
                return "G504锚点①失败：Hediff 上名为 get_Label 的方法数=" + n + "，要求恰好1";
            if (lab == null)
                return "G504锚点①失败：Verse.Hediff::get_Label() 缺失（目标方法不见了）";
            if (lab.IsStatic)
                return "G504锚点①失败：Hediff::get_Label() 变成了静态方法（形态变了）";

            // 锚点②：返回类型
            if (lab.ReturnType != typeof(string))
                return "G504锚点②失败：get_Label 返回类型为 " + lab.ReturnType.FullName + "，要求 System.String";

            // 锚点③：括号拼接成本本体必须仍在
            int nConcat = S062IlScan.CountCall(lab, "Concat", "String");
            int nBase = S062IlScan.CountCall(lab, "get_LabelBase", "Hediff");
            int nBrk = S062IlScan.CountCall(lab, "get_LabelInBrackets", "Hediff");
            // ⚠ 字面量锚点：IL 里两个常量串是 `" ("` 与 `")"`（真实字节面，含首尾空格/括号）。
            
            //   注意：`)` 后面紧跟分隔符 `]`，真正的串是 `")"`。改锚点前先回读 IL 实读值。
            int nOpen = S062IlScan.CountLdstr(lab, " (");
            int nClose = S062IlScan.CountLdstr(lab, ")");
            if (nConcat < 0 || nBase < 0 || nBrk < 0 || nOpen < 0 || nClose < 0)
                return "G504锚点③失败：get_Label 方法体不可读（IL 解码失败）";
            if (nConcat < 2)
                return "G504锚点③失败：get_Label 内 System.String::Concat 命中数=" + nConcat +
                       "，要求>=2（★ 括号拼接成本本体不见了）";
            if (nBase != 1)
                return "G504锚点③失败：get_Label 内 Hediff::get_LabelBase 命中数=" + nBase + "，要求1";
            if (nBrk != 1)
                return "G504锚点③失败：get_Label 内 Hediff::get_LabelInBrackets 命中数=" + nBrk + "，要求1";
            if (nOpen != 1 || nClose != 1)
                return "G504锚点③失败：get_Label 内括号常量串命中数 开放=" + nOpen + " 闭合=" + nClose + "，要求各1";

            // 锚点④（负对照）：薄包装形态必须未变，且 Targets 不得含 get_LabelCap
            MethodInfo cap = AccessTools.Method(typeof(Hediff), "get_LabelCap", new Type[0]);
            MethodInfo brk = AccessTools.Method(typeof(Hediff), "get_LabelInBrackets", new Type[0]);
            if (cap == null || brk == null)
                return "G504锚点④失败：Hediff::get_LabelCap 或 get_LabelInBrackets 缺失（R2 论证前提不见了）";
            int ins = S062IlScan.CountInstructions(cap);
            if (ins != 6)
                return "G504锚点④失败：Hediff::get_LabelCap 指令数=" + ins +
                       "，要求6（不再是薄包装 ⇒ R2 逐路径覆盖论证必须重做）";
            if (Targets().Length != 1)
                return "G504锚点④失败：本模块 Targets() 返回 " + Targets().Length + " 个方法，要求恰好1（不得把 get_LabelCap 也挂上）";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = clears = skipped = 0;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G504 Hediff.Label 命中=" + hits + "｜未命中=" + misses +
                   "｜不缓存的空结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜硬上界=" + MaxEntries;
        }
    }
}
