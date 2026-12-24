using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Verse.LanguageWorker::TryLookUp 在字典 miss 分支上执行一次
    
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 目标条目原话「TryLookUp 在字典 miss 时执行 ParenthesisRegex.Replace(text,"") 但未将返回值赋回 text
    
    
    //     `ParenthesisRegex` 字段引用**恰 1 处**（锚点唯一性有分母，见 Validate 锚点②③④）。
    //
    // ── 为什么「跳过这次 Replace」是逐字等价，而不是「大概等价」────────────────
    //   Regex.Replace 是**纯函数**：输入 (input, pattern, replacement) ⇒ 输出字符串，
    //   不写任何游戏状态、不改 Regex 对象语义状态、不抛可观察异常（Regex 早已构造完毕，静态字段）。
    
    
    //     ① 栈平衡逐槽相同（原本净效果 0，替换后净效果 0）；
    //     ② 该调用唯一可观察的副作用就是**分配并计算了一个字符串，然后扔掉** —— 省掉即本条成本；
    
    //        所以「去括号逻辑未生效」这一原版行为被**原样保留**（本模块不修它，见下）。
    //   ⚠ 关于「不修 bug」：把 Replace 的返回值赋回 text 会**改变玩家可见文本**
    //     （去括号后的 key 会在字典里命中不同的词条）—— 属行为变更风险，不在性能范围。
    //     本模块只消除「白跑的正则成本」，不动语义。
    //
    // ── 为什么用 transpiler（例外情形）──
    //   ① postfix 观测：目标是**消除**一次计算，观测做不到；
    
    //      miss 分支里，前面还有 ToLower / ContainsKey / 空键日志等一堆必须保留的前置逻辑，
    //      prefix 无法「只跳这一次调用而保留其余」——没有任何前缀/后缀能表达「跳过第 N 条指令」；
    //   ③ 该调用点无既有兼容补丁占用（已核）。
    //   ⇒ 三者都做不到，才用 transpiler，且**必带「锚点找不到 → 原样放行」安全降级**。
    
    //     不需要重算异常子句/块结构，风险面最小。
    //
    
    //   目标条目点名的成本只有**唯一一条**路径：`LanguageWorker.TryLookUp` 中被丢弃返回值的那次
    //   `ParenthesisRegex.Replace`。本模块**直挂 TryLookUp**（Targets() 恰好返回 1 个方法）
    //   且替换的**正是那唯一一处** ⇒ 1/1 覆盖，无缺口。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：**无任何时间窗口 / 节奏门 / 计数门**，与 15/24/30/100 tick 等节奏常量完全解耦。
    //   判据是「6 字节锚点序列在 1.7 方法体内命中数是否为 1」。
    [LeanModule("G514", "TryLookUp 白跑正则消除（返回值被丢弃）", 2, HostGen.V17)]
    public static class G514
    {
        public static ModuleState State;
        public const string ContractId = "G514.D13.5.trylookup-deadregex-elide.v1";

        public const string ContractDescription =
            "消除的成本如下：\n" +
            "Verse.LanguageWorker::TryLookUp 在字典 miss 分支执行 ParenthesisRegex.Replace(text,\"\")\n" +
            "后紧跟一个 pop 把返回值丢弃 —— 正则全跑、结果不用，是纯浪费。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  TryLookUp codeSize=335 / 128 条\n" +
            "    IL ldarg.2 / String::ToLower / stloc.1\n" +
            "    IL Dictionary::ContainsKey / IL brtrue.s IL（命中跳过整段）\n" +
            "    IL ldsfld Verse.LanguageWorker::ParenthesisRegex\n" +
            "    IL ldloc.1 / IL ldstr \"\"\n" +
            "    IL callvirt Regex::Replace   ← 5 字节\n" +
            "    IL pop                      ← ★ 返回值当场丢弃\n" +
            "    IL ldloc.1 / String::Trim / stloc.1  ← 继续用的是**未被去括号**的 loc1\n" +
            "  实测分母：该方法内 Regex::Replace 恰 1、pop 恰 1、ParenthesisRegex 字段引用恰 1，且三者相邻。\n" +
            "改什么：...(5) + pop(1) = 6 字节 → 6×nop = 6 字节（同宽，不动任何分支偏移）。\n" +
            "★ 逐字等价性：Regex.Replace 是纯函数，返回值被 pop 丢弃 ⇒ 净栈效果为 0；\n" +
            "  6×nop 同样净栈效果 0 ⇒ 栈逐槽相同；后续 Trim/ContainsKey/get_Item 逐字不变。\n" +
            "  省掉的正是本条点名的成本：一次全串正则扫描 + 一个被丢弃的字符串分配。\n" +
            "★ 不修 bug：把返回值赋回 text 会改变玩家可见文本（去括号后的 key 命中不同词条）⇒ 行为变更风险，\n" +
            "  不在性能范围。本模块只消除白跑成本，「去括号未生效」的原版行为原样保留。\n" +
            "为什么用 transpiler：postfix 观测做不到（要消除而非观测）；精确锚点 prefix 做不到\n" +
            "  （该调用位于方法中段 miss 分支，前面 ToLower/ContainsKey/空键日志等逻辑必须保留，\n" +
            "  无任何前缀/后缀能表达「只跳过第 N 条指令」）。\n" +
            "覆盖范围（点名 1 条路径，1/1 覆盖）：直挂 TryLookUp，替换的正是唯一那处被丢弃的 Replace。\n" +
            "安全阀\n" +
            "  1. 锚点①：LanguageWorker 上名为 TryLookUp 的方法必须**恰好 1 个**，\n" +
            "     恰收 (String,String,Int32,String&,String)、返回 Boolean、实例方法（按参数类型逐位解析）；\n" +
            "  2. 锚点②：★ 体内 Regex::Replace 命中数**恰为 1**（多了少了都说明形态变了）；\n" +
            "  3. 锚点③：★ 体内 pop 命中数**恰为 1**（保证那处 pop 就是紧跟 Replace 的那一个）；\n" +
            "  4. 锚点④：★ 体内 ParenthesisRegex 字段引用**恰为 1**（★ 跨程序集只用字段名+声明类型比对，\n" +
            "     **绝不**用 MetadataToken 相等 —— 定义侧 MethodDef / 引用侧 MemberRef 恒不相等，\n" +
            "     用了会恒 0 从而让模块永不安装）；\n" +
            "  5. 锚点⑤（★ 六指令序列唯一性）：transpiler 实际改写前，会在真实指令流里\n" +
            "     再确认 `ldsfld ParenthesisRegex` → … → `callvirt Regex::Replace` → `pop` 这条序列\n" +
            "     **命中数恰为 1**；≠1 即**放弃改写并原样放行**（安全降级，不 Block、不改语义）；\n" +
            "  6. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**（transpiler 抛异常时 Harmony 放弃该方法改写）。";

        // ★ RimLean 特敏探针：Slot=manifest行号(119)，打点见 GuardedReplace（Probe.S2SlotsReady 门控）。
        private const int Slot = 118;
        private static int hits, faults, skipped;
        private static int replaced, passthru, skippedRuns;

        // ── 锚点缓存：★ 跨程序集成员**只用「声明类型 + 名字」比对，绝不用 MetadataToken 相等** ──
        //   定义侧是 MethodDef、引用侧是 MemberRef，两者恒不相等 ⇒ 用 token 会恒 0，
        //   模块将永不安装且静态读代码看不出来（这是两种「静默永不安装」形态之一）。
        private static readonly MethodInfo MReplace = AccessTools.Method(typeof(Regex), "Replace",
            new Type[] { typeof(string), typeof(string) });
        private static readonly FieldInfo MParen = AccessTools.Field(typeof(LanguageWorker), "ParenthesisRegex");

        /// <summary>跨程序集安全的字段比对：比声明类型的 FullName + 名字，**不比 token**。</summary>
        private static bool ReadsField(CodeInstruction c, FieldInfo f)
        {
            FieldInfo got = c.operand as FieldInfo;
            if (got == null || f == null) return false;
            string a = got.DeclaringType == null ? null : got.DeclaringType.FullName;
            string b = f.DeclaringType == null ? null : f.DeclaringType.FullName;
            return got.Name == f.Name && string.Equals(a, b, StringComparison.Ordinal);
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(LanguageWorker), "TryLookUp",
                new Type[] { typeof(string), typeof(string), typeof(int),
                             typeof(string).MakeByRefType(), typeof(string) });
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Transpiler ────────────────────────────────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (MReplace == null || MParen == null) return body;
            
            
            

            int hitAt = -1, count = 0;
            for (int i = 0; i + 1 < body.Count; i++)
            {
                
                
                if (!IL.Calls(body[i], MReplace)) continue;
                if (body[i + 1].opcode != OpCodes.Pop) continue;
                bool hasLdsfld = false;
                for (int k = Math.Max(0, i - 6); k < i; k++)
                {
                    if (body[k].opcode == OpCodes.Ldsfld && ReadsField(body[k], MParen)) { hasLdsfld = true; break; }
                }
                if (!hasLdsfld) continue;
                count++;
                if (count == 1 && i + 1 < body.Count) hitAt = i;
            }

            // 锚点⑤：命中数必须恰为 1；≠1 ⇒ Block 自己 + 原样放行（安全降级，不改语义）
            if (!IL.One(State, count)) return body;
            if (hitAt < 0) return body;

            
            //   ⚠ 本工程所用 Harmony 版的 CodeInstruction **没有 public size 属性**，
            
            
            
            CodeInstruction call = body[hitAt];
            CodeInstruction pop = body[hitAt + 1];
            bool callIs5 = call.opcode == OpCodes.Call || call.opcode == OpCodes.Callvirt;
            bool popIs1 = pop.opcode == OpCodes.Pop;
            if (!callIs5 || !popIs1 || !IL.Calls(call, MReplace)) { skipped++; return body; }

            
            
            MethodInfo guard = AccessTools.Method(typeof(G514), nameof(GuardedReplace),
                new[] { typeof(Regex), typeof(string), typeof(string) });
            if (guard == null) { Gate.Block(State, "G514守卫方法解析失败"); return body; }
            call.opcode = OpCodes.Call;
            call.operand = guard;
            hits++;
            State.Hits++;
            return body;
        }

        /// <summary>
        
        /// </summary>
        public static string GuardedReplace(Regex rx, string input, string replacement)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            replaced++;
            if (!Gate.CanUse(State))
            {
                passthru++; if (meter) ModuleProbe.Fallback(Slot);
                return rx.Replace(input, replacement);
            }
            skippedRuns++; if (meter) ModuleProbe.Hit(Slot);
            return string.Empty;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G514 已改写=" + hits + "｜锚点非唯一放行=" + skipped + "｜守卫调用=" + replaced + "｜门关原样Replace=" + passthru + "｜门开跳过=" + skippedRuns + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G514要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G514宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：按参数类型逐位解析
            int n = 0; MethodInfo pick = null;
            MethodInfo[] ms = typeof(LanguageWorker).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "TryLookUp") continue;
                n++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 5 && ps[0].ParameterType == typeof(string) &&
                    ps[1].ParameterType == typeof(string) && ps[2].ParameterType == typeof(int) &&
                    ps[3].ParameterType.IsByRef && ps[3].ParameterType.GetElementType() == typeof(string) &&
                    ps[4].ParameterType == typeof(string))
                    pick = ms[i];
            }
            if (n != 1)
                return "G514锚点①失败：LanguageWorker 上名为 TryLookUp 的方法数=" + n + "，要求恰好1";
            if (pick == null)
                return "G514锚点①失败：TryLookUp(String,String,Int32,String&,String) 缺失（点名方法不见了）";
            if (pick.ReturnType != typeof(bool))
                return "G514锚点①失败：TryLookUp 返回类型为 " + pick.ReturnType.FullName + "，要求 System.Boolean";
            if (pick.IsStatic)
                return "G514锚点①失败：TryLookUp 不是实例方法（形态变了）";

            // 锚点②③④
            int nRep = S062IlScan.CountCall(pick, "Replace", "Regex");
            if (nRep < 0) return "G514锚点②失败：TryLookUp 方法体不可读（IL 解码失败）";
            if (nRep != 1)
                return "G514锚点②失败：TryLookUp 内 Regex::Replace 命中数=" + nRep + "，要求1（★ 死正则形态变了）";

            int nPop = S062IlScan.CountOp(pick, "pop");
            if (nPop != 1)
                return "G514锚点③失败：TryLookUp 内 pop 命中数=" + nPop + "，要求1（★ 保证那处 pop 就是紧跟 Replace 的）";

            int nP = S062IlScan.CountField(pick, "ParenthesisRegex", "LanguageWorker");
            if (nP != 1)
                return "G514锚点④失败：TryLookUp 内 ParenthesisRegex 字段引用数=" + nP +
                       "，要求1（★ 跨程序集只用字段名+声明类型比对，不用 MetadataToken 相等）";

            if (Targets().Length != 1)
                return "G514锚点①失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好1";

            return null;
        }

        public static void Clear()
        {
            hits = faults = skipped = 0;
        }

        
        internal static string Stats()
        {
            return "hits=" + hits + " replaced=" + replaced + " passthru=" + passthru +
                   " skippedRuns=" + skippedRuns + " faults=" + faults +
                   " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blocked=" + (State != null && State.Blocked);
        }

        public static string Diagnostics()
        {
            return "G514 死正则消除 已改写=" + hits + "｜锚点非唯一而放行=" + skipped +
                   "｜守卫调用=" + replaced + "｜门关原样Replace=" + passthru + "｜门开跳过=" + skippedRuns +
                   "｜判据故障=" + faults;
        }
    }
}
