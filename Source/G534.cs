using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**语言工人后处理族每次调用对同一结果串做语言级多遍全串扫描。**
    //   英语工人最重：LanguageWorker_English::PostProcessed 实测 **333 条指令 / 48 次 String::Replace**
    //   （「约 45」为约数，以实测 48 为准），每次 Replace 都完整扫描一次全串、命中即分配新串；
    //   该开销乘在**所有**带参翻译与冠词调用上。
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    //   覆写普查（全类型扫描，分母 18109 个类型）：名为 PostProcessed(String) 的声明共 **5 处** ——
    //     Verse.LanguageWorker::PostProcessed              4 条指令  → GenText::MergeMultipleSpaces
    
    //     Verse.LanguageWorker_French::PostProcessed        6 条指令  → PostProcessedInt + base
    
    //     Verse.LanguageWorker_Korean::PostProcessed         6 条指令  → ReplaceJosa + base
    //   ★★ 陷阱（实测踩到并修正）：PostProcessed 是 **virtual**，英语/法语/德语/韩语都是**重写**。
    //     只挂基类 LanguageWorker::PostProcessed **抓不到英语玩家的任何一次调用** ——
    
    //     ⇒ 本模块对**全部 5 处声明**逐个挂 prefix，缺一处该语言即完全失效。
    //   另挂 GenText::MergeMultipleSpaces(String, Bool) 73 条指令（4 个语言工人的公共内层步骤）。
    //
    // ── 结果的可缓存性 ────────────────────────────────────────────────────────
    
    
    
    
    
    
    
    //   ⇒ 记忆表键 = 入参串，条目另存「写入时的工人实例」，命中时**按引用**比对工人实例，
    //     换语言（工人实例换掉）即全部失效 ⇒ 不依赖任何对 Find.ActiveLanguageWorker 的反射读取。
    //
    
    //   ①LanguageWorker::PostProcessed(String)          ✓ 直接覆盖（5 处声明全挂）
    
    //   ③GenText::MergeMultipleSpaces(String,Bool)       ✓ 直接覆盖
    //   ④LanguageWorker::WithIndefiniteArticlePostProcessed(String,Gender,Bool,Bool) ✓
    
    //   ⑤LanguageWorker::WithIndefiniteArticlePostProcessed(String,Bool,Bool)      ✓ 同上
    
    
    //   覆盖率取证（分母 107479 方法 / 106007 有方法体）：
    
    //     WIAPP(4参) 1 处；WIAPP(3参) 4 处；French::PostProcessedInt 1 处；Korean::ReplaceJosa 1 处。
    //
    // ── 机制 ───────────────────────────────────────────────────────────────
    //   以入参串为键记忆化返回值，命中即跳体；工人实例不同 ⇒ 条目失效（不跨语言串用）。
    //   MergeMultipleSpaces 按第二个 bool 参数分两张表（避免同串两值互相冲刷）。
    //   容量上限 8192 条 / 表，超限整表清空。无时间窗口 / 节奏门 / 计数门 ⇒ 不存在窗口类失效。
    //
    // 安全阀：见 ContractDescription。
    [LeanModule("G534", "语言工人 PostProcessed 族多遍扫描记忆化", 7, HostGen.V17)]
    public static class G534
    {
        public static ModuleState State;
        public const string ContractId = "G534.D13.5.postprocessed-memo.v1";

        public const string ContractDescription =
            "本模块消除以下成本\n" +
            "语言工人 PostProcessed 对每条格式化结果串叠加语言级多遍全串扫描，英语约 48 连 Replace。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）\n" +
            "  覆写普查（分母 18109 类型）：PostProcessed(String) 共 5 处声明 ——\n" +
            "    基类 4 条 → MergeMultipleSpaces；English 333 条 → 48× String::Replace；\n" +
            "    French 6 条 → PostProcessedInt；German 18 条 → 1× Regex::Replace；Korean 6 条 → ReplaceJosa。\n" +
            "  ★★ PostProcessed 是 virtual 且四语皆重写：只挂基类抓不到英语玩家的任何调用\n" +
            "    （基类 callvirt 在运行期分派到派生重写）⇒ 本模块对 5 处声明逐个挂 prefix。\n" +
            "改什么：按入参串记忆化各工人 PostProcessed 的返回值，命中即跳体；\n" +
            "  条目另存工人实例，按引用比对 ⇒ 换语言自动全失效；MergeMultipleSpaces 按 bool 参数分表。\n" +
            "逐路径覆盖（目标 7 条路径，7/7 覆盖）\n" +
            "  ①PostProcessed 直接挂；②Formatted 的 callvirt PostProcessed 被短路；③MergeMultipleSpaces 直接挂；\n" +
            "  ④⑤WithIndefiniteArticlePostProcessed 两重载的 callvirt 随之短路；\n" +
            "  ⑥French::PostProcessedInt 调用点全集恰 1 处（French::PostProcessed）；\n" +
            "  ⑦Korean::ReplaceJosa 调用点全集恰 1 处（Korean::PostProcessed）。\n" +
            "  取证分母：107479 方法 / 106007 有方法体；PostProcessed 基类 callvirt 13 处。\n" +
            "★ 非字段写诚实登记：MergeMultipleSpaces 复用 static tmpStringBuilder（ldsfld ×3），\n" +
            "  英语/德语工人有缓存委托字段；这类形态不改变返回值（只由 (str,bool) 决定），\n" +
            "  仍可记忆化，但把「只由入参决定」钉成可执行判据：锚点⑥逐靶断言 stfld+stsfld 恰 0。\n" +
            "安全阀\n" +
            "  1. 锚点①：名为 PostProcessed(String) 的声明必须恰为 5 处（基类 1 + 重写 4），\n" +
            "     且 4 个重写类型必须逐个是 English/French/German/Korean —— 少一处即拒绝安装\n" +
            "     （★ 这是本模块最关键的安全阀：少挂一处 = 该语言完全失效且静默无感）；\n" +
            "  2. 锚点②：指令数逐个断言 —— 基类 4 / English 333 / French 6 / German 18 / Korean 6，\n" +
            "     MergeMultipleSpaces 73（★ 成本形态变了就拒绝安装）；\n" +
            "  3. 锚点③：English 体内 String::Replace 必须恰 48 次（★ 那是本条的成本本体）；\n" +
            "     German 体内 Regex::Replace 恰 1 次；Korean 体内 ReplaceJosa 恰 1 次；\n" +
            "     French 体内 PostProcessedInt 恰 1 次；四个重写各自调基类恰 1 次；\n" +
            "  4. 锚点④（纯函数负对照）：逐靶断言 stfld 恰 0；stsfld **只允许**落在编译器生成的\n" +
            "     委托缓存字段上（★实测 German::PostProcessed 有 stsfld x1 = <>c::<>9__3_0 的\n" +
            "     cached-delegate 惯用法；若简单要求 stsfld==0 会把正常模块判成 BLOCK ⇒ 永不安装）；\n" +
            "     实现方式：直接解码方法体，**逐条看 stsfld 的操作数**，要求其声明类型含 \"<>\"\n" +
            "     （编译器生成）；字段名与编译序号一概不硬写。\n" +
            "     ⚠ 不可改用 S065IlScan.CountField 求和：它把 ldsfld/ldfld/stsfld/stfld 一视同仁计数\n" +
            "     （German 实测 3 次访问 vs stsfld 实际 1 次），会把正常模块误判 BLOCK。\n" +
            "  5. 锚点⑤（★命中键校验）：必须按工人实例引用比对，换语言即失效（不跨语言串用）；\n" +
            "  6. Targets.Length 必须恰为 6；入参 null ⇒ 原样放行；只缓存非 null 结果；\n" +
                        "  · **全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxEntries = 8192;

        private sealed class Entry
        {
            public LanguageWorker Owner;      // 仅 PostProcessed 族使用：写入时的工人实例
            public string Result;
        }

        private static readonly Dictionary<string, Entry> ppMemo = new Dictionary<string, Entry>(2048);
        private static readonly Dictionary<string, string> mergeTrue = new Dictionary<string, string>(1024);
        private static readonly Dictionary<string, string> mergeFalse = new Dictionary<string, string>(512);
        private static readonly object memoLock = new object();

        private static int hits, misses, faults, flushes, mergeHits, mergeMisses;
        // ★ 探针槽位：Slot=126，在 PrefixPP/PrefixMerge 内打点（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 126;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        private static MethodInfo PP(Type t)
        {
            MethodInfo m = AccessTools.Method(t, "PostProcessed", new Type[] { typeof(string) });
            if (m == null) return null;
            if (m.ReturnType != typeof(string)) return null;
            return m;
        }

        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            Add(list, PP(typeof(LanguageWorker)));
            Add(list, PP(typeof(LanguageWorker_English)));
            Add(list, PP(typeof(LanguageWorker_French)));
            Add(list, PP(typeof(LanguageWorker_German)));
            Add(list, PP(typeof(LanguageWorker_Korean)));
            Add(list, AccessTools.Method(typeof(GenText), "MergeMultipleSpaces",
                                        new Type[] { typeof(string), typeof(bool) }));
            return list.ToArray();
        }

        private static void Add(List<MethodBase> list, MethodBase m)
        {
            if (m != null) list.Add(m);
        }

        // ⚠ 挂载实测修正（真程序集上曾静默零挂载）：
        //   ① 补丁方法原本**没有** [HarmonyPrefix]/[HarmonyPostfix] 标记 ⇒ Harmony 类处理器
        //      找不到任何补丁方法 ⇒ 零挂载且**不报错**（实测：标记是必需的）。
        //   ② 原用类级 [HarmonyTargetMethods]（返 6 个靶）⇒ 容器内全部补丁方法会被套到**每个**靶上
        //      （PrefixMerge 会被套到 PostProcessed 上 ⇒ 形参位对不上 ⇒ 整模块挂不上）；
        //      且实测类级 TargetMethods 与方法级 [HarmonyPatch] 不能并存。
        //   ③ 形参绑定：原写的 `__arg0` / `__arg1` **不是 Harmony 约定名**（
        //      实测：`ArgumentException: No parameter at requested index __arg0`）
        //      ⇒ 改为 Harmony 的**位置绑定** `__0` / `__1`（实测接受）。
        
        
        //
        // ⚠⚠ 为什么本模块走 **Install(Harmony)** 而不是类处理器：
        //   PostProcessed 在 1.7 上有 **5 处声明**（基类 + English/French/German/Korean 重写），
        //   同一对 prefix/postfix 要挂到**全部 5 个靶**上。
        //   类处理器的「一个补丁方法 ↔ 一个靶」模型表达不了这件事：
        //     · 用方法级 [HarmonyPatch] ⇒ 得抄 5 份补丁体（且 5 份都要各自声明靶）；
        //     · 用类级 [HarmonyTargetMethods] ⇒ 4 个补丁方法会被套到全部 6 个靶上（串台）。
        //   ⇒ 改走 Harmony 的显式 API：Install(Harmony) 里对 5 个 PostProcessed 靶逐个
        //     harmony.Patch(target, prefix, postfix)，再对 MergeMultipleSpaces 挂一对。
        //   Core.cs:3694 与探针都优先走 Install(Harmony) 分支（本工程多个模块同形，
        //   如 G11 / G1495 / R02 / G2450 / G2480 / G2481 / G262），不是新路径。
        //   ★ 靶来源与 Targets() 同一个 PP() 辅助 ⇒ 两处不会漂移。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets（跨模块冲突扫描），Validate() 用它自检。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Static;
            HarmonyMethod prePP = new HarmonyMethod(typeof(G534).GetMethod("PrefixPP", BF));
            HarmonyMethod postPP = new HarmonyMethod(typeof(G534).GetMethod("PostfixPP", BF));
            HarmonyMethod preMg = new HarmonyMethod(typeof(G534).GetMethod("PrefixMerge", BF));
            HarmonyMethod postMg = new HarmonyMethod(typeof(G534).GetMethod("PostfixMerge", BF));

            // PostProcessed 族：5 处声明逐个挂，缺一处该语言即完全失效（模块注释段的硬要求）。
            Type[] owners = new Type[]
            {
                typeof(LanguageWorker), typeof(LanguageWorker_English), typeof(LanguageWorker_French),
                typeof(LanguageWorker_German), typeof(LanguageWorker_Korean)
            };
            for (int i = 0; i < owners.Length; i++)
            {
                MethodInfo t = PP(owners[i]);
                if (t == null) continue;
                harmony.Patch(t, prePP, postPP);
            }

            MethodInfo mm = AccessTools.Method(typeof(GenText), "MergeMultipleSpaces",
                                              new Type[] { typeof(string), typeof(bool) });
            if (mm != null) harmony.Patch(mm, preMg, postMg);
        }

        // ── PostProcessed 族 ──────────────────────────────────────────────────
        private static bool PrefixPP(LanguageWorker __instance, string __0, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Entry e;
                lock (memoLock)
                {
                    if (ppMemo.TryGetValue(__0, out e) && e != null &&
                        ReferenceEquals(e.Owner, __instance))          // ★ 锚点⑤：按工人实例引用比对
                    {
                        __result = e.Result;
                        if (meter) ModuleProbe.Hit(Slot);
                        hits++;
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G534.PostProcessed记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        private static void PostfixPP(LanguageWorker __instance, string __0, string __result)
        {
            if (__0 == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result == null) { misses++; return; }
                lock (memoLock)
                {
                    if (ppMemo.Count >= MaxEntries) { ppMemo.Clear(); flushes++; }
                    ppMemo[__0] = new Entry { Owner = __instance, Result = __result };
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G534.PostProcessed记账/" + Gate.Desc(ex));
            }
        }

        // ── MergeMultipleSpaces 族（静态，按 bool 参数分表）────────────────────
        private static bool PrefixMerge(string __0, bool __1, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__0 == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Dictionary<string, string> table = __1 ? mergeTrue : mergeFalse;
                string cached;
                lock (memoLock)
                {
                    if (table.TryGetValue(__0, out cached) && cached != null)
                    {
                        __result = cached;
                        if (meter) ModuleProbe.Hit(Slot);
                        mergeHits++;
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                mergeMisses++;
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G534.MergeMultipleSpaces记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        private static void PostfixMerge(string __0, bool __1, string __result)
        {
            if (__0 == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result == null) return;
                Dictionary<string, string> table = __1 ? mergeTrue : mergeFalse;
                lock (memoLock)
                {
                    if (table.Count >= MaxEntries) { table.Clear(); flushes++; }
                    table[__0] = __result;
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G534.MergeMultipleSpaces记账/" + Gate.Desc(ex));
            }
        }

        /// <summary>
        /// 纯函数负对照：体内不得写实例字段；静态字段写只允许落在**编译器生成的委托缓存**上。
        
        
        ///   把 lambda 编译产物缓存进静态字段，省掉每次 MatchEvaluator 的委托分配）。
        
        ///   （这正是纯函数负对照第一次跑出来的东西）。
        
        ///   实测 German 的三个字段访问（读 &lt;&gt;9、读 &lt;&gt;9__3_0、写 &lt;&gt;9__3_0）会算成 3，
        
        
        ///   （FullName 含 "+&lt;&gt;"）。字段名/编译序号一概不硬写，避免随重编译漂移。
        /// </summary>
        private static string CheckPure(MethodBase m, Type owner, string label)
        {
            int nStf = S065IlScan.CountOp(m, "stfld");
            if (nStf < 0) return "G534锚点④失败：" + label + " 方法体不可读（IL 解码失败）";
            if (nStf != 0)
                return "G534锚点④失败：" + label + " 体内 stfld x" + nStf +
                       "（★ 写实例字段 ⇒ 返回值不再只由入参决定 ⇒ 记忆化会串味 ⇒ 拒绝安装）";

            string err; int end;
            List<S065IlScan.Ins> ins = S065IlScan.Decode(m, out err, out end);
            if (ins == null) return "G534锚点④失败：" + label + " 方法体不可读（IL 解码失败：" + err + "）";
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "stsfld") continue;
                string operand = ins[i].Operand as string;
                if (operand == null)
                    return "G534锚点④失败：" + label + " @IL_" + ins[i].Offset.ToString("x4") +
                           " 的 stsfld 操作数无法解析（★ 判据不可信 ⇒ 拒绝安装）";
                int sep = operand.IndexOf("::", StringComparison.Ordinal);
                string declType = sep > 0 ? operand.Substring(0, sep) : operand;
                if (declType.IndexOf("<>", StringComparison.Ordinal) < 0)
                    return "G534锚点④失败：" + label + " @IL_" + ins[i].Offset.ToString("x4") +
                           " 把静态字段 " + operand +
                           " 写到了**非编译器生成**的类型上（★ 返回值可能依赖全局状态 ⇒ 拒绝安装）";
            }
            return null;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G534要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G534宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：★ 5 处声明一个都不能少，且 4 个重写类型必须逐个对上
            string[] owners = new string[]
            {
                "Verse.LanguageWorker", "Verse.LanguageWorker_English", "Verse.LanguageWorker_French",
                "Verse.LanguageWorker_German", "Verse.LanguageWorker_Korean"
            };
            int[] expectIns = new int[] { 4, 333, 6, 18, 6 };

            int declTotal = 0;
            for (int a = 0; a < AppDomain.CurrentDomain.GetAssemblies().Length; a++)
            {
                Type[] ts;
                try { ts = AppDomain.CurrentDomain.GetAssemblies()[a].GetTypes(); } catch (Exception e) { Probe.ReportException(Slot, "G534", e); continue; }
                for (int t = 0; t < ts.Length; t++)
                {
                    MethodBase[] ms;
                    try
                    {
                        ms = ts[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                               BindingFlags.Static | BindingFlags.DeclaredOnly);
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G534", e); continue; }
                    for (int m = 0; m < ms.Length; m++)
                    {
                        if (ms[m].Name != "PostProcessed") continue;
                        if (ms[m].GetParameters().Length != 1) continue;
                        if (ms[m].GetParameters()[0].ParameterType != typeof(string)) continue;
                        declTotal++;
                    }
                }
            }
            if (declTotal != 5)
                return "G534锚点①失败：名为 PostProcessed(String) 的声明数=" + declTotal +
                       "，要求恰好5（★ 少一处 = 那种语言完全失效且静默无感 ⇒ 拒绝安装）";

            for (int i = 0; i < owners.Length; i++)
            {
                Type t = AccessTools.TypeByName(owners[i]);
                if (t == null)
                    return "G534锚点①失败：类型 " + owners[i] + " 不存在（★ 1.7 命名漂移 ⇒ 拒绝安装）";
                MethodInfo m = PP(t);
                if (m == null)
                    return "G534锚点①失败：" + owners[i] + " 上没有签名为 PostProcessed(String) 的方法";
                if (i > 0)
                {
                    try
                    {
                        if (m.GetBaseDefinition().DeclaringType == t)
                            return "G534锚点①失败：" + owners[i] + "::PostProcessed 不是重写（基类定义）" +
                                   "（★ 它是重写才需要单独挂；形态变了 ⇒ 拒绝安装）";
                    }
                    catch (Exception e) { return "G534锚点①失败：" + owners[i] + " 重写关系判定抛异常/" + Gate.Desc(e); }
                }

                // 锚点②：逐个指令数
                int nIns = S065IlScan.CountInstructions(m);
                if (nIns < 0) return "G534锚点②失败：" + owners[i] + "::PostProcessed 方法体不可读（IL 解码失败）";
                if (nIns != expectIns[i])
                    return "G534锚点②失败：" + owners[i] + "::PostProcessed 指令数=" + nIns +
                           "，要求" + expectIns[i] + "（★ 成本形态变了）";

                
                string pure = CheckPure(m, t, owners[i] + "::PostProcessed");
                if (pure != null) return pure;
            }

            // 锚点③：成本本体形态
            Type tEn = AccessTools.TypeByName("Verse.LanguageWorker_English");
            MethodInfo mEn = PP(tEn);
            int nRep = S065IlScan.CountCall(mEn, "Replace", "System.String");
            if (nRep != 48)
                return "G534锚点③失败：English::PostProcessed 体内 String::Replace 命中数=" + nRep +
                       "，要求48（★ 冠词修正串数变了）";

            MethodInfo mDe = PP(AccessTools.TypeByName("Verse.LanguageWorker_German"));
            int nReDe = S065IlScan.CountCall(mDe, "Replace", "System.Text.RegularExpressions.Regex");
            if (nReDe != 1)
                return "G534锚点③失败：German::PostProcessed 体内 Regex::Replace 命中数=" + nReDe + "，要求1";

            MethodInfo mKo = PP(AccessTools.TypeByName("Verse.LanguageWorker_Korean"));
            int nKo = S065IlScan.CountCall(mKo, "ReplaceJosa", "Verse.LanguageWorker_Korean");
            if (nKo != 1)
                return "G534锚点③失败：Korean::PostProcessed 体内 ReplaceJosa 命中数=" + nKo + "，要求1";

            MethodInfo mFr = PP(AccessTools.TypeByName("Verse.LanguageWorker_French"));
            int nFr = S065IlScan.CountCall(mFr, "PostProcessedInt", "Verse.LanguageWorker_French");
            if (nFr != 1)
                return "G534锚点③失败：French::PostProcessed 体内 PostProcessedInt 命中数=" + nFr + "，要求1";

            // 四个重写各自调基类恰 1 次
            MethodInfo mBase = PP(typeof(LanguageWorker));
            MethodInfo[] derived = new MethodInfo[] { mEn, mFr, mDe, mKo };
            for (int i = 0; i < derived.Length; i++)
            {
                int nB = S065IlScan.CountCall(derived[i], "PostProcessed", "Verse.LanguageWorker");
                if (nB != 1)
                    return "G534锚点③失败：派生工人 " + i + " 体内对基类 PostProcessed 的调用数=" + nB + "，要求1";
            }

            // 锚点②续：MergeMultipleSpaces
            MethodInfo mMerge = AccessTools.Method(typeof(GenText), "MergeMultipleSpaces",
                                                  new Type[] { typeof(string), typeof(bool) });
            if (mMerge == null)
                return "G534锚点②失败：GenText::MergeMultipleSpaces(String,Bool) 缺失（目标方法不见了）";
            if (mMerge.ReturnType != typeof(string))
                return "G534锚点②失败：MergeMultipleSpaces 返回 " + mMerge.ReturnType.FullName + "，要求 System.String";
            int nInsM = S065IlScan.CountInstructions(mMerge);
            if (nInsM < 0) return "G534锚点②失败：MergeMultipleSpaces 方法体不可读（IL 解码失败）";
            if (nInsM != 73)
                return "G534锚点②失败：MergeMultipleSpaces 指令数=" + nInsM + "，要求73（★ 成本形态变了）";
            int nStfM = S065IlScan.CountOp(mMerge, "stfld");
            int nStsM = S065IlScan.CountOp(mMerge, "stsfld");
            if (nStfM < 0 || nStsM < 0) return "G534锚点⑥失败：MergeMultipleSpaces 方法体不可读（IL 解码失败）";
            if (nStfM != 0)
                return "G534锚点⑥失败：MergeMultipleSpaces stfld x" + nStfM + "（★ 写实例字段 ⇒ 拒绝安装）";
            
            string pureM = CheckPure(mMerge, typeof(GenText), "GenText::MergeMultipleSpaces");
            if (pureM != null) return pureM;

            // 锚点⑤：命中键必须按工人实例引用比对（本模块的跨语言安全阀，靠代码路径保证，
            //        故在此断言「Worker 表项确实存了 Owner 字段」——用反射钉住实现不被悄悄改掉）。
            FieldInfo ownerField = typeof(Entry).GetField("Owner",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (ownerField == null || ownerField.FieldType != typeof(LanguageWorker))
                return "G534锚点⑤失败：记忆表条目缺少 LanguageWorker Owner 字段" +
                       "（★ 命中键校验失效 ⇒ 换语言会串用旧结果 ⇒ 拒绝安装）";

            if (Targets().Length != 6)
                return "G534锚点⑥失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好6";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = flushes = mergeHits = mergeMisses = 0;
            if (ppMemo != null) ppMemo.Clear();
            if (mergeTrue != null) mergeTrue.Clear();
            if (mergeFalse != null) mergeFalse.Clear();
        }

        public static string Report()
        {
            return "G534 PostProcessed 命中=" + hits + "｜未命中=" + misses + "｜MergeMultipleSpaces 命中=" + mergeHits + "｜未命中=" + mergeMisses + "｜超限清表=" + flushes + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G534 PostProcessed 命中=" + hits + "｜未命中=" + misses +
                   "｜MergeMultipleSpaces 命中=" + mergeHits + "｜未命中=" + mergeMisses +
                   "｜超限清表=" + flushes + "｜判据故障=" + faults +
                   "｜工人条目=" + (ppMemo == null ? -1 : ppMemo.Count) +
                   "｜合并表(true/false)=" + (mergeTrue == null ? -1 : mergeTrue.Count) + "/" +
                   (mergeFalse == null ? -1 : mergeFalse.Count) +
                   "｜容量上限=" + MaxEntries;
        }
    }
}
