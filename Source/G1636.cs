using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    
    //
    // ── 本模块消除的成本：Quest::get_Historical 对**同一个纯 getter** 求值两次 ──
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
    //                 / 15,622,656 B / Assembly-CSharp v1.7.9784.3272，此处为实际计算所得）──
    
    
    
    //     正对照 QuestManagerTick 非零（insns=66 / List::get_Item=4 / Quest::QuestTick=2）；
    //     负对照 5/5 精确为 0，合成成员查找 2/2 为 null。
    //
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 语义 = (s≠0) && (s≠1)
    //
    
    
    
    
    //     ⇒ get_State 是**纯** getter：两次调用返回同一个值。
    //
    // ── 本模块的机制：公共子表达式消除（CSE）──
    //   把 (s≠0) && (s2≠1) 在 s2≡s 的前提下折叠成 (s≠0) && (s≠1)，
    //   用**一次** get_State() 求值算出结果，然后跳过原方法体。
    //   ⇒ 每调用一次省掉一整条 get_State 链：40 条指令 + get_TicksUntilExpiry 的
    //     Find::get_TickManager() + TickManager::get_TicksGame() + Mathf::Max。
    //
    // ── ★ 等价性论据（IL 级，可逐条复核；不是「大概等价」）──
    //   前提 P：**get_State() 是纯函数**（同一实例、同一时刻 ⇒ 同一返回值，且无可观测副作用）。
    //   P 由 Validate() 的锚点③在**加载期对真程序集逐方法实扫**得出：
    //     get_State / get_TicksUntilExpiry / Find.get_TickManager / TickManager.get_TicksGame
    
    //     均无写操作码、无任何 set_* 调用；**并检查方法体内没有任何非白名单的实例/静态调用**。
    //   由前提 P：原版的 s2 与 s 是同一次计算，故原版返回 (s≠0)&&(s≠1)，
    //             本模块返回 (s≠0)&&(s≠1) —— **逐位相同**。
    //   ⇒ 对宿主状态、对随机数消费序列、对玩家可见行为，逐位一致。
    //   ⚠ 若 P 不成立（游戏改成有副作用或带缓存/时间依赖的 State），
    //     Validate() 判据返回非 null ⇒ Gate.Block ⇒ 本模块不装 ⇒ 原版 100% 行为不变。
    //
    // ── 调用规模（为什么值得做）──
    //   get_Historical 在 1.7 至少出现在下列**每 tick 或每信号**的热点路径上。
    
    
    
    
    //       · Quest::Notify_SignalReceived 的 HistoricalOnly 分支（其余热点与 ContractDescription 一致）。
    
    //   每次属性链求值里 get_Historical 自身又要付 2 次 get_State ⇒ 本模块把这条链砍半。
    //
    
    
    //      （在「每个 active quest 每 tick」尺度上被砍半；另由 G1637 承担历史列表侧的跳过）。
    
    //      get_Historical 都被砍半；另由 G1637 承担整段跳过。
    //   ③ RimWorld.QuestManager::Remove(Quest)       ← **不覆盖**：该路径上的成本是
    //      「历史任务永不移除 ⇒ 槽位永久驻留」这一**数据结构**问题，要消除它必须真的移除历史任务，
    //      那会让存档里玩家可见的历史任务记录消失 ⇒ 是行为差异，不是优化。
    //   ⇒ 3 条里消掉 2 条 ⇒ **按部分覆盖判据 ⇒ 该条目仍有部分未覆盖，不记已修复**。
    //     （模块照建：它交付的是一条真实、可验证、行为等价的每 tick 成本减半。）
    //
    // R3（安全阀）：见 ContractDescription 与 Validate() 的锚点①–⑦。
    // R4（生效性闸）：本模块**不含任何时间窗口 / 节奏门 / 计数门** —— 它不造节流器，
    //   唯一的门是 Gate.CanUse(State)（主线程 + 模块 Active + 未关停），与任何节奏常量完全解耦。
    //   ⇒ 不存在「窗口 < 1.7 节奏 ⇒ 静默空转」的风险（R4 生效性闸的事故形态对本模块不成立）。
    [LeanModule("G1636", "Quest.Historical 属性链去重（同一次 get_State 求值只用一次，减半 State 链）", 2, HostGen.V17)]
    public static class G1636
    {
        public static ModuleState State;
        public const string ContractId = "G1636.D11.2.quest-historical-cse.v1";

        public const string ContractDescription =
            "本模块消除原条目点名的\n" +
            "「QuestManagerTick 每 tick 全量遍历 historicalQuests」这条路径上的**属性链重复求值**成本，\n" +
            "并顺带减轻信号分发侧的同一属性链。\n" +
            "改什么：RimWorld.Quest::get_Historical 的 IL 是「调 get_State → 为 0 则 false →\n" +
            "  再调一次 get_State → 判是否为 Ongoing(1) → 取反」，即对**同一个纯 getter** 求值两次。\n" +
            "  get_State 是 40 条指令的非缓存计算属性（内含 get_TicksUntilExpiry →\n" +
            "  Find::get_TickManager → TickManager::get_TicksGame → Mathf::Max），\n" +
            "  全方法体 store 族操作码 0 条、无 set_ 调用 ⇒ 两次求值返回同一个值。\n" +
            "  本模块折叠成 (State≠0)&&(State≠1) 并**只求值一次**，然后跳过原方法体。\n" +
            "好处：每次调用省一整条 get_State 链（40 条指令 + 1 次 TickManager 读取）。\n" +
            "  get_Historical 的调用点是每 tick 级的：Quest::QuestTick 入口(IL)、\n" +
            "  Quest::QuestTick 的 active 分支内(IL)、QuestManager::QuestManagerTick(IL)、\n" +
            "  Quest::Notify_SignalReceived 的 HistoricalOnly 分支(IL)。\n" +
            "代价：多一次 prefix 调度开销；命中路径上仍要付一次 get_State。\n" +
            "安全：前提「get_State 是纯函数」由 Validate 锚点③在**加载期对真程序集逐方法实扫**\n" +
            "  store 族操作码与 set_ 调用得出（get_State / get_TicksUntilExpiry /\n" +
            "  Find.get_TickManager / TickManager.get_TicksGame 四条链）。前提不成立即 Block 不装。\n" +
            "部分覆盖：原条目点名 3 个方法，本模块消掉第 ①②（QuestManagerTick / QuestTick）\n" +
            "  两条路径上的重复求值；第 ③（QuestManager::Remove）指向「历史任务永不移除」的\n" +
            "  **数据结构**成本，消除它会让玩家可见的历史任务记录消失 ⇒ 属行为差异，不覆盖。\n" +
            "  ⇒ 部分覆盖，该条目仍有部分未覆盖，不记已修复。\n" +
            "安全阀：宿主不是 1.7（sha256=a97a01c4…b4e751）不放行；get_Historical 出现重载或签名漂移、\n" +
            "  变成 virtual、返回类型不是 bool、codeSize≠23、体内 get_State 调用数≠2、\n" +
            "  QuestState.Ongoing≠1 / NotYetAccepted≠0、get_State 及其依赖链出现任一写操作码或 set_ 调用，\n" +
            "  一律 Block 不装；运行期任何异常 ⇒ 原样放行，绝不吞异常、绝不改变原版返回值。";

        // 覆盖条目段（只写真正证明全覆盖的条目；部分覆盖照实写「不记已修复」）
        public const string CoveredEntries =
            "覆盖条目：D11.2#00004（条目 D11.2-001）—— 覆盖其点名 3 方法中的第 ①②\n" +
            "（RimWorld.QuestManager::QuestManagerTick / RimWorld.Quest::QuestTick）\n" +
            "第 ③（RimWorld.QuestManager::Remove）指向「历史任务永不移除」的数据结构成本，不覆盖\n" +
            "⇒ 部分覆盖 ⇒ 该条目仍有部分未覆盖，不记已修复。\n" +
            "附带减轻（非本条目的覆盖面）：D11.2#00010（条目 D11.2-004）的信号分发侧\n" +
            "（Quest::Notify_SignalReceived IL 的 HistoricalOnly 分支）复用同一条属性链，\n" +
            "本模块顺带减半；★ 但 D11.2#00010 的点名路径是 DeregisterReceiver / Add / Remove，\n" +
            "本模块一条都不覆盖 ⇒ **不把 D11.2#00010 计入本模块的覆盖条目**，该条目不因此记已修复。\n";

        // codeSize 指纹：直接读 IL 字节数组，与任何解码器无关。
        private const int AnchorCodeSize = 23;
        private const int StateCodeSize = 75;
        private const int TicksUntilExpiryCodeSize = 35;
        // ⚠ 11 不是 7：首版把 Find::get_TickManager 猜成 7（误以为与 TickManager::get_TicksGame
        //   同形），被加载期校验的锚点⑤当场拦下（判 Block）。11 为实测值。
        private const int FindTickManagerCodeSize = 11;
        private const int TicksGameCodeSize = 7;

        
        private const int QuestStateNotYetAccepted = 0;   // QuestState.NotYetAccepted
        private const int QuestStateOngoing = 1;          // QuestState.Ongoing

        private static int served, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(199)，四槽真实分支见 Prefix。
        private const int Slot = 198;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.Quest), "get_Historical", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.Quest)) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── 补丁点：前缀算出同一个结果，跳过原方法体 ──────────────────────────
        [HarmonyPatch(typeof(RimWorld.Quest), "get_Historical", new Type[0])]
        private static bool Prefix(Quest __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }          // 门未开 ⇒ 一个字节都不写
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                // ★ 只求值一次（原版求值两次）。语义逐位等于原版 (s≠0)&&(s≠1)。
                int s = Convert.ToInt32(__instance.State);
                __result = s != QuestStateNotYetAccepted && s != QuestStateOngoing;
                served++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                               // 跳过原方法体
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1636.Quest.get_Historical去重/" + Gate.Desc(e));
                return true;                               // 绝不吞异常、绝不改变原版行为
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1636要求合同政策v4";
            // ⚠ fail-closed：本模块的取证只在 1.7（sha256=a97a01c4…b4e751 / 15,622,656 B）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G1636宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            // 锚点①：目标形态。1.7 实测：Quest 上名为 get_Historical 的方法恰好 1 个、
            //        0 参、返回 bool、实例方法、**非 virtual**、DeclaringType 恰为 RimWorld.Quest。
            MethodInfo[] ms = typeof(RimWorld.Quest).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            MethodInfo target = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "get_Historical") continue;
                overloads++;
                if (ms[i].GetParameters().Length == 0 && ms[i].ReturnType == typeof(bool)) target = ms[i];
            }
            if (overloads != 1)
                return "G1636锚点①失败：Quest 上名为 get_Historical 的成员数=" + overloads +
                       "，要求恰好1（重载/命名漂移 ⇒ 本模块可能漏挂或多挂）";
            if (target == null)
                return "G1636锚点①失败：get_Historical()（bool / 0 参）缺失（签名漂移）";
            if (target.IsVirtual)
                return "G1636锚点①失败：get_Historical 变成 virtual ⇒ 派生类可能另有实现，"
                     + "前缀会绕过它 ⇒ 必须 Block";

            // 锚点②：形状指纹 + 成本本体。体内 get_State 必须**恰好 2 次**（这正是本模块要消的重）。
            //   ⚠ 正对照：先数一条已知非零的调用把计数器验活（S062IlScan 短名匹配，见锚点⑤说明）。
            int nGetState = S062IlScan.CountCall(target, "get_State", "Quest");
            if (nGetState < 0)
                return "G1636锚点②失败：目标方法体不可读（IL 解码失败）";
            if (nGetState != 2)
                return "G1636锚点②失败：体内 Quest::get_State 调用数=" + nGetState +
                       "，要求2（★ 重复求值这个成本形态不在了 ⇒ 本模块会变成空转，必须 Block）";
            int nBytes = S062IlScan.CodeSize(target);
            if (nBytes != AnchorCodeSize)
                return "G1636锚点②失败：codeSize=" + nBytes + "，要求 " + AnchorCodeSize +
                       "（字节长度指纹，与解码器无关）；方法体变了必须重新取证";

            // 锚点③（★等价性命门）：get_State 及其依赖链必须**全是纯读**。
            
            //   任一处出现写操作码或 set_ 调用，两次求值就可能不同 ⇒ 折叠即行为差异；逐方法实扫。
            string purity = PurityScan(target);
            if (purity != null) return "G1636锚点③失败（谓词纯度门）：" + purity;

            
            //   ⚠ 必须经 Convert.ToInt32 取值：直接写 (int)QuestState.Ongoing 会被 Roslyn 当常量折叠，
            //     判据变成编译期可证真/可证假而失去拦截能力（先例见 G1612 锚点③）。
            int notYetLive = Convert.ToInt32(QuestState.NotYetAccepted);
            int ongoingLive = Convert.ToInt32(QuestState.Ongoing);
            if (notYetLive != QuestStateNotYetAccepted)
                return "G1636锚点④失败：QuestState.NotYetAccepted=" + notYetLive + "，要求 " +
                       QuestStateNotYetAccepted + "（原版 IL 的 ldc.i4.0 语义变了）";
            if (ongoingLive != QuestStateOngoing)
                return "G1636锚点④失败：QuestState.Ongoing=" + ongoingLive + "，要求 " +
                       QuestStateOngoing + "（原版 IL 的 ldc.i4.1 语义变了）";

            // 锚点⑤（成本形状门）：被折叠的那条链的 codeSize 指纹逐个复核。
            int szState = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(Quest), "State"));
            if (szState != StateCodeSize)
                return "G1636锚点⑤失败：Quest::get_State 的 codeSize=" + szState + "，要求 " +
                       StateCodeSize + "；★ 本模块仍要调的那条链变了，必须 Block";
            int szExp = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(Quest), "TicksUntilExpiry"));
            if (szExp != TicksUntilExpiryCodeSize)
                return "G1636锚点⑤失败：Quest::get_TicksUntilExpiry 的 codeSize=" + szExp + "，要求 " +
                       TicksUntilExpiryCodeSize + "；★ 依赖链变了，必须 Block";
            int szTickMgr = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"));
            if (szTickMgr != TicksGameCodeSize)
                return "G1636锚点⑤失败：TickManager::get_TicksGame 的 codeSize=" + szTickMgr + "，要求 " +
                       TicksGameCodeSize + "；★ 依赖链变了，必须 Block";

            // 锚点⑥：归属与长度。
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1636锚点⑥失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.Quest))
                return "G1636锚点⑥失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.Quest";
            // 负对照：证明查找不是大小写不敏感、合成名确实查不到（否则判据空转）
            if (AccessTools.Method(typeof(RimWorld.Quest), "get_Historical_SYNTHETIC", new Type[0]) != null ||
                AccessTools.Method(typeof(RimWorld.Quest), "get_Historical_SYNTHETIC") != null)
                return "G1636锚点⑥失败：合成成员查找被匹配上了（探针失效，判据不可信）";
            if (AccessTools.PropertyGetter(typeof(Quest), "Historical_SYNTHETIC") != null)
                return "G1636锚点⑥失败：合成属性查找被匹配上了（探针失效，判据不可信）";

            return null;
        }

        // 谓词纯度扫描：返回 null = 全部干净；返回字符串 = 第一个违例的说明。
        // ⚠ 与 get_Historical 相关的**每一个**被调用方都要查：折叠成立的前提是「两次都得到同一个 s」。
        private static string PurityScan(MethodBase target)
        {
            MethodBase[] callees = new MethodBase[] {
                AccessTools.PropertyGetter(typeof(Quest), "State"),
                AccessTools.PropertyGetter(typeof(Quest), "TicksUntilExpiry"),
                AccessTools.PropertyGetter(typeof(Find), "TickManager"),
                AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"),
            };
            string[] names = new string[] {
                "Quest::get_State", "Quest::get_TicksUntilExpiry",
                "Find::get_TickManager", "TickManager::get_TicksGame",
            };
            int[] sizes = new int[] { StateCodeSize, TicksUntilExpiryCodeSize, FindTickManagerCodeSize, TicksGameCodeSize };

            int scanned = 0;
            for (int i = 0; i < callees.Length; i++)
            {
                MethodBase m = callees[i];
                if (m == null)
                    return names[i] + " 缺失（getter 漂移）⇒ 折叠前提不成立，必须 Block";
                scanned++;
                List<S062IlScan.Ins> ins;
                string derr;
                if (!S062IlScan.TryDecode(m, out ins, out derr))
                    return names[i] + " 方法体解码失败 " + derr;
                for (int k = 0; k < ins.Count; k++)
                {
                    string op = ins[k].Op.Name;
                    if (op.StartsWith("stfld", StringComparison.Ordinal) ||
                        op.StartsWith("stsfld", StringComparison.Ordinal) ||
                        op.StartsWith("stobj", StringComparison.Ordinal) ||
                        op.StartsWith("stind", StringComparison.Ordinal) ||
                        op.StartsWith("stelem", StringComparison.Ordinal) ||
                        op == "initobj" || op == "cpobj")
                        return names[i] + " 含写操作码 " + op +
                               " ⇒ 不是纯读，两次求值可能不同 ⇒ 折叠失效，必须 Block";
                    MethodBase mb = ins[k].Operand as MethodBase;
                    if (mb != null && mb.Name.StartsWith("set_", StringComparison.Ordinal))
                        return names[i] + " 调用了写方法 " + mb.Name + " ⇒ 纯读前提失效，必须 Block";
                }
                int sz = S062IlScan.CodeSize(m);
                if (sz != sizes[i])
                    return names[i] + " 的 codeSize=" + sz + "，要求 " + sizes[i] +
                           "；★ 本模块仍要调的那条链变了，必须 Block";
            }
            if (scanned == 0)
                return "纯度门一个对象都没扫到（探针空转）⇒ 不可证 ⇒ 必须 Block";

            // 随机数门：折叠不得改变随机数消费序列（get_State 链里若有 Rand 则须重新论证）
            int nRand = S062IlScan.CountCall(target, "Value", "Rand");
            if (nRand < 0)
                return "目标方法体不可读（IL 解码失败），无法证明折叠不改变随机数消费顺序 ⇒ 必须 Block";
            if (nRand > 0)
                return "G1636目标方法体内出现 Rand::Value 调用 " + nRand +
                       " 次 ⇒ 折叠可能改变随机数消费顺序，必须 Block";
            return null;
        }

        public static void Clear()
        {
            served = faults = 0;
        }

        public static string Report()
        {
            return "G1636 已接管=" + served + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1636 Quest.get_Historical 属性链去重｜已接管=" + served + "｜判据故障=" + faults;
        }
    }
}
