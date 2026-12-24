using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**ParseHelper.ParseAction 每次调用都对目标类型执行完整 GetMethods() 枚举 + 线性 First，且无缓存**。
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    //     三段时：Concat(w[0], ".", w[1]) 还原嵌套类型名；否则直接取 w[0]
    
    
    
    
    
    
    
    //   说明对照：「与同文件 ParseType 的字典缓存化形成反差」
    //   ——**同文件里的 ParseType 已经做了字典缓存，只有 ParseAction 没做**，这正是本条要补的缺口。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // 以「"Type.Method" 源串」为键记忆化返回的 Action。`CreateDelegate` 产出的委托**不捕获任何
    
    //   故同一个源串在程序集集合不变时永远解析到同一个方法 ⇒ 缓存是纯记忆化，不丢语义。
    //
    // ⚠ **只缓存成功结果，绝不缓存失败**：`GetTypeInAnyAssembly` 会随程序集加载而改变结果
    //   （mod 后加载 ⇒ 原先失败的串可能变成可解析）。若把 null/失败也缓存住，那些后来才加载的
    //   mod 的 action 引用就永久拿不到 ⇒ 那是真正的功能损坏。故失败一律原样放行，让原版自己抛。
    // 记忆字典设硬上界 1024 条，到顶整表清空（与原版 GenLabel::ThingLabel 的 2000 idiom 同形）。
    //
    // 看路径不看方法名：成本完全长在 ParseAction 方法体内的 GetMethods()+First 两次调用上。
    
    //   ① Verse.ParseHelper::ParseAction(String) = 本条点名的成本本体 ⇒ 本模块覆盖；
    //   ② Verse.ParseHelper::ParseType(String) = **说明里明写的「反差对照面」**（它已字典缓存化，
    //     本条不是要给它加缓存）⇒ 不在本条成本内，不动；
    //   ③ Verse.GenTypes::GetTypeInAnyAssembly(String,String) = 被调方，返回类型句柄；
    //     本身无「每次枚举」成本（它才是那个**已经**做了缓存的一方）⇒ 本条不覆盖；
    //   ④ RimWorld.DuplicateSet::First() = 泛型 LINQ 扩展的**无命名空间类型**上的 First 实例化，
    //     是 ②③ 之外的一条独立调用点；它自身只是一个 First 转发，本条点名的「GetMethods 全枚举」
    //     不长在它身上（DuplicateSet::First 无参，返回集合首元素）⇒ 不构成本条待消除项。
    // 安全阀：见 ContractDescription「安全阀」段。
    // 生效性闸：本机制**不含任何时间窗口 / 节奏门 / 计数门**——判据只有
    //   「字典里有这个源串」，与任何 tick/帧节奏常量无关，未套用别片的数字。
    [LeanModule("G484", "ParseHelper.ParseAction 委托解析记忆化", 2, HostGen.V17)]
    public static class G484
    {
        public static ModuleState State;
        public const string ContractId = "G484.D13.5.parseaction-memo.v1";

        public const string ContractDescription =
            "本模块消除的性能成本：\n" +
            "ParseHelper.ParseAction 每次调用对目标类型执行完整 GetMethods 枚举 + 线性 First，无缓存。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  ParseHelper::ParseAction(String) codeSize=110 / 50 条，同名唯一重载\n" +
            "    Split('.') → 段数==3 时 Concat(w[0],\".\",w[1]) 还原嵌套类型名\n" +
            "      → GenTypes::GetTypeInAnyAssembly(name,null)\n" +
            "      → Type::GetMethods          ← ★ 新数组 + 全方法枚举，每次调用都做\n" +
            "      → ldftn+newobj Func`2 → Enumerable::First(...)   ← ★ 线性扫到 Name 命中\n" +
            "      → ldtoken Action → MethodInfo::CreateDelegate → castclass Action → ret\n" +
            "  原话对照：「与同文件 ParseType 的字典缓存化形成反差」⇒ 同文件里 ParseType 已经\n" +
            "  做了字典缓存，只有 ParseAction 没做；这正是本条要补的缺口。\n" +
            "改什么：以「\"Type.Method\" 源串」为键记忆化返回的 Action，命中即跳体。\n" +
            "  委托不捕获任何闭包状态（IL 实读是 ldtoken Action + CreateDelegate，不是 newobj 捕获类）\n" +
            "  ⇒ 同一源串在程序集集合不变时永远解析到同一方法 ⇒ 纯记忆化，不丢语义。\n" +
            "★ 只缓存成功结果、绝不缓存失败：GetTypeInAnyAssembly 的结果会随程序集加载而改变\n" +
            "  （mod 后加载 ⇒ 原先失败的串可能变成可解析）。缓存失败会让那些 mod 的 action 引用\n" +
            "  永久拿不到 ⇒ 真正的功能损坏。故失败一律原样放行，让原版自己抛。\n" +
            "  记忆字典硬上界 1024 条，到顶整表清空（与原版 GenLabel::ThingLabel 的 2000 idiom 同形）。\n" +
            "覆盖面：① ParseAction = 成本本体，已覆盖；② ParseType 是明写的「反差对照面」\n" +
            "  （它已缓存化，本条不是给它加缓存）⇒ 不动；③ GenTypes::GetTypeInAnyAssembly 是被调方，\n" +
            "  本身无「每次枚举」成本（它才是已缓存的一方）⇒ 本条不覆盖；\n" +
            "  ④ DuplicateSet::First 是**无命名空间**类型上的 First 实例化，本身只是首元素转发，\n" +
            "  「GetMethods 全枚举」不长在它身上 ⇒ 不构成本条待消除项。\n" +
            "安全阀\n" +
            "  1. 锚点①：ParseHelper 上名为 ParseAction 的重载必须恰好 1 个且恰收 1 个 String\n" +
            "     ——按名字取重载会取错；\n" +
            "  2. 锚点②：该方法体内 Type::GetMethods 调用恰 1、Enumerable::First 调用恰 1、\n" +
            "     GenTypes::GetTypeInAnyAssembly 调用恰 1、MethodInfo::CreateDelegate 调用恰 1；\n" +
            "  3. 锚点③：返回值类型必须恰为 System.Action（缓存的是委托，不是别的形态）；\n" +
            "  4. 锚点④（负对照）：同文件 Verse.ParseHelper::ParseType(String) 必须仍存在\n" +
            "     ——的反差对照面不见了说明上下文已变；且本模块的 Targets **不含**它\n" +
            "     （Targets 只应返回 1 个方法，数目多于 1 即说明挂载点被扩了）；\n" +
            "  5. 入参为 null / 空白 ⇒ 原样放行；原版抛什么异常就让它抛什么，本模块不吞；\n" +
            "  6. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxEntries = 1024;

        private static readonly Dictionary<string, Action> memo = new Dictionary<string, Action>();
        private static int hits, misses, faults, clears, skipped;
        private const int Slot = 108;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(ParseHelper), "ParseAction", new Type[] { typeof(string) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(string str, ref Action __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (string.IsNullOrEmpty(str)) { if (meter) ModuleProbe.Miss(Slot); return true; }             // 安全阀 5
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Action cached;
                if (memo.TryGetValue(str, out cached) && cached != null)
                {
                    __result = cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                 // 命中 ⇒ 省掉 GetMethods 全枚举
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                      // 未命中 ⇒ 原体自己解析
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G484.ParseAction记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(string str, Action __result)
        {
            if (string.IsNullOrEmpty(str)) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                // ★ 只缓存成功结果：失败（null）绝不入表，否则后加载的 mod 的 action 引用会永久拿不到。
                if (__result == null) { skipped++; return; }
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[str] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G484.ParseAction记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G484要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G484宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodInfo[] ms = typeof(ParseHelper).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                             BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int n = 0; MethodInfo pa = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "ParseAction") continue;
                n++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) pa = ms[i];
            }
            if (n != 1)
                return "G484锚点①失败：ParseHelper 上名为 ParseAction 的方法数=" + n + "，要求恰好1";
            if (pa == null)
                return "G484锚点①失败：ParseHelper::ParseAction(String) 缺失（点名重载不见了）";

            // 锚点③：返回值必须恰为 System.Action。
            if (pa.ReturnType != typeof(Action))
                return "G484锚点③失败：ParseAction 返回类型为 " + pa.ReturnType.FullName + "，要求 System.Action";

            // 锚点②：体内的调用形态。
            int nGetM = S062IlScan.CountCall(pa, "GetMethods", "Type");
            int nFirst = S062IlScan.CountCall(pa, "First", "Enumerable");
            int nGTA = S062IlScan.CountCall(pa, "GetTypeInAnyAssembly", "GenTypes");
            // ⚠ 实测：CreateDelegate 的**声明类型是 System.Delegate**（不是 MethodInfo）——
            //   按 MethodInfo 过滤会得 0 并误 Block（首轮实测踩到，已订正）。
            int nCD = S062IlScan.CountCall(pa, "CreateDelegate", "Delegate");
            if (nGetM < 0 || nFirst < 0)
                return "G484锚点②失败：ParseAction 方法体不可读（IL 解码失败）";
            int nGet = nGetM;
            if (nGet != 1)
                return "G484锚点②失败：ParseAction 内 Type::GetMethods 命中数=" + nGet + "，要求1（★ 本条要消的那次全枚举）";
            if (nFirst != 1)
                return "G484锚点②失败：ParseAction 内 Enumerable::First 命中数=" + nFirst + "，要求1";
            if (nGTA != 1)
                return "G484锚点②失败：ParseAction 内 GenTypes::GetTypeInAnyAssembly 命中数=" + nGTA + "，要求1";
            if (nCD != 1)
                return "G484锚点②失败：ParseAction 内 Delegate::CreateDelegate 命中数=" + nCD + "，要求1";

            // 锚点④（负对照）：说明里的反差对照面 ParseType 仍存在；且本模块只挂 1 个靶。
            MethodInfo pt = AccessTools.Method(typeof(ParseHelper), "ParseType", new Type[] { typeof(string) });
            if (pt == null)
                return "G484锚点④失败：Verse.ParseHelper::ParseType(String) 缺失（反差对照面不见了）";
            if (Targets().Length != 1)
                return "G484锚点④失败：本模块 Targets() 返回 " + Targets().Length + " 个方法，要求恰好1（不得把对照面 ParseType 也挂上）";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = clears = skipped = 0;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G484 ParseAction 命中=" + hits + "｜未命中=" + misses + "｜不缓存的失败结果=" + skipped +
                   "｜整表清空=" + clears + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜硬上界=" + MaxEntries;
        }

        public static string Report()
        {
            return "G484 ParseAction 命中=" + hits + "｜未命中=" + misses + "｜不缓存的失败结果=" + skipped + "｜整表清空=" + clears + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
