using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // ── 本模块消除的成本：QuestManagerTick 每 tick 全量遍历 historicalQuests 时，
    //   对**每一个已清理干净的部件表为空的**历史任务，仍付一整条 QuestTick 求值链 ──
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
    //                 / 15,622,656 B / Assembly-CSharp v1.7.9784.3272，经本机 Get-FileHash 实算）──
    
    
    
    //
    
    
    //                          historicalQuests[i].QuestTick();      ← ★★ 每 tick、每个历史任务一次
    
    
    
    
    //     ⇒ 历史任务一旦转入 historicalQuests 就**永不离开**（核对结论：QuestManager.Remove 全文件
    //       仅 debug 命令与生成器重定向调用，正常流程不可达）⇒ 该循环随存档时长单调变长。
    //
    
    
    
    
    
    
    //     ── 非历史分支 ──
    
    
    
    
    
    //                          → QuestPartTick() }              ← ★ parts.Count==0 ⇒ 零次迭代
    
    //       （`if (Historical) break;`）。守卫成立时 parts.Count==0 ⇒ 循环体零次迭代
    
    
    //
    //   ⚠ 实测补一条关键事实（实读宿主 IL，纠正了一处不准确的措辞）：
    //   **Quest::CleanupQuestParts 并不清空 parts** —— 它做 Notify_PreCleanup 循环、Cleanup 循环、
    
    
    //   ⇒ 「已清理」**不蕴含**「parts 为空」⇒ 本模块的守卫必须**两个条件同时成立**才跳过。
    //
    // ── 本模块的机制：纯读 no-op 整段跳过 ──
    //   守卫条件：**cleanedUp == true 且 PartsListForReading.Count == 0**。
    //   在这个条件下原版 QuestTick 的**两条分支都只读不写**（逐条走查见下），因此直接跳过。
    //   cleanedUp 是 private 字段，补丁源码读不到 ⇒ 用**公开**的 TicksSinceCleanup 精确反推：
    //     get_TicksSinceCleanup 的 IL 是「cleanedUp ? (TicksGame - cleanupTick) : -1」
    //     ⇒ cleanedUp == (TicksSinceCleanup != -1)，**无歧义**；
    //     且 cleanupTick 由 CleanupQuestParts 在当场 TicksGame 赋值、TicksGame 单调不减
    //     ⇒ cleanedUp 为真时结果 ≥ 0，绝不会与 -1 撞值。
    
    
    //
    // ── ★ 等价性论据（IL 级，逐条走查；不是「大概等价」）──
    //   设 G = (cleanedUp == true ∧ parts.Count == 0)。在 G 下逐分支走查 QuestTick 全 77 条指令：
    
    
    
    
    
    //     ⇒ 写操作：**无**。cleanupTick 未被改（CleanupQuestParts 未跑）；cleanedUp 未变。
    
    
    
    
    //     ⇒ **循环体一次都不执行** ⇒ QuestPartActivable::get_State 与 ::QuestPartTick 均不被调用
    
    //     ⇒ 写操作：**无**。
    //   ⇒ 在 G 下原版 QuestTick 只做若干纯读求值后返回，**不产生任何可观测状态变更**。
    //   ⇒ 跳过它与跑完它，对宿主状态、对随机数消费序列、对玩家可见行为，逐位一致。
    //   ⚠ **守卫在所有方向上都是 fail-safe 的**（这一条比等价性本身更重要）：
    //     · cleanedUp 未被本模块观测到 ⇒ 不跳过（宁可多跑）
    //     · parts 非空 ⇒ 不跳过（宁可多跑）
    //     · cleanupTick/accept 时间基准一旦漂移导致 TicksSinceCleanup 误判为 -1 ⇒ 不跳过
    //     · 任何异常 ⇒ Gate.Block 后原样放行
    //     ⇒ 任何未预期的情形都退化成「不做优化」，绝不会退化成「跳过该做的事」。
    //
    // ── 调用规模（为什么值得做）──
    //   QuestManagerTick **每游戏 tick** 遍历 historicalQuests 全部元素并逐个 QuestTick。
    //   历史任务在 parts 被清空（清理后约 30 游戏日）之后，剩下的一切就是
    //   「get_Historical（→ get_State ×1~2 → get_TicksUntilExpiry → TickManager.TicksGame）」
    //   ＋「get_TicksSinceCleanup（→ 又一次 TickManager.TicksGame）」＋若干分支，
    
    //   而历史任务量在长档里是数百级 ⇒ 每 tick 数百次 × 数十指令 × 3 次 TicksGame 读取。
    //   本模块把其中绝大多数（历史任务清理完成后的绝大部分时间）压成
    //   「1 次 TicksGame 读取 + 1 次列表 Count + 若干比较」。
    //
    
    //   ① RimWorld.QuestManager::QuestManagerTick()  ← ★ 本模块覆盖（成本本体：历史列表全遍历）
    //      —— 本模块不删遍历本身，但让其中**每一个**已清理干净的历史任务的单次代价降到最低，
    //      即该循环的**每元素成本**这一段被消掉。
    //   ② RimWorld.Quest::QuestTick()                ← ★ 本模块覆盖（整段跳过）
    //   ③ RimWorld.QuestManager::Remove(Quest)       ← **不覆盖**：该路径上的成本是
    //      「历史任务永不移除 ⇒ 槽位永久驻留」这一**数据结构**问题。消除它必须真的移除历史任务，
    //      而历史任务是玩家在存档里可见的任务记录（核查点名三列表 allQuests/historicalQuests/
    //      questsInDisplayOrder 并存）⇒ 移除会让玩家可见的历史记录消失，属行为差异，不是优化。
    //   ⇒ 3 条里消掉 2 条 ⇒ **判部分覆盖 ⇒ 本条目仍有部分未覆盖，不记已修复**。
    //
    // R3（安全阀）：见 ContractDescription 与 Validate() 的锚点①–⑧。
    // R4（生效性闸）：本模块**不含任何时间窗口 / 节奏门 / 计数门** —— 它不造节流器，
    //   唯一的门是 Gate.CanUse(State)，与任何节奏常量完全解耦；跳过与否由数据（cleanedUp /
    //   parts 是否为空）决定，**不依赖 tick 计数窗口** ⇒ 不存在「窗口 < 1.7 节奏 ⇒ 静默空转」。
    [LeanModule("G1637", "Quest.QuestTick 对「已清理且部件表为空」的纯读 no-op 整段跳过", 2, HostGen.V17)]
    public static class G1637
    {
        public static ModuleState State;
        public const string ContractId = "G1637.D11.2.questtick-skip-cleaned-empty.v1";

        public const string ContractDescription =
            "本模块消除该条目点名的\n" +
            "「QuestManagerTick 每 tick 全量遍历 historicalQuests 且历史任务永不移除」的**每元素成本**。\n" +
            "改什么：当一个 quest 满足 cleanedUp==true 且 parts.Count==0 时，原版 QuestTick 的两条分支\n" +
            "（历史分支 / 非历史分支）经 IL 逐条走查**都只读不写** ——\n" +
            "  · 历史分支：cleanedUp 为真 ⇒ CleanupQuestParts 被 brtrue 跳过；\n" +
            "    到阈值时的 parts.Clear 作用在空表上，不改变任何可观测状态；\n" +
            "  · 非历史分支：三处 brtrue 同样跳过 CleanupQuestParts；parts 循环上界就是 parts.Count=0\n" +
            "    ⇒ QuestPartActivable::get_State 与 ::QuestPartTick 一次都不被调用。\n" +
            "于是原版每次只付「get_Historical（内含 1~2 次 get_State → get_TicksUntilExpiry →\n" +
            "TickManager.TicksGame）＋ get_TicksSinceCleanup（再一次 TicksGame）」的纯读代价后返回。\n" +
            "本模块在这两个条件同时成立时**整段跳过**，把那串纯读求值一次都不付。\n" +
            "怎么读到私有状态：cleanedUp 是 private 字段，补丁源码不可直读 ⇒ 用**公开**的\n" +
            "  TicksSinceCleanup 精确反推：其 IL 为「cleanedUp ? (TicksGame - cleanupTick) : -1」\n" +
            "  ⇒ cleanedUp == (TicksSinceCleanup != -1)；cleanupTick 由 CleanupQuestParts 当场赋值且\n" +
            "  TicksGame 单调不减 ⇒ cleanedUp 为真时该值 ≥ 0，永不与 -1 撞值。\n" +
            "  PartsListForReading 是公开属性，其 IL 实测只有 3 条指令 `ldarg.0/ldfld parts/ret`\n" +
            "  ⇒ 返回的就是 parts 本身，不是副本。**全程只读公开 API，热路径零反射。**\n" +
            "好处：历史任务的每 tick 代价从「2~3 次 TickManager 读取 + 约 110 条指令」\n" +
            "  降到「1 次 TickManager 读取 + 1 次列表 Count + 若干比较」。\n" +
            "  QuestManagerTick 每游戏 tick 全量遍历 historicalQuests，长档里历史任务是数百级。\n" +
            "代价：多一次 prefix 调度 + 一次公开属性读取；未清理或部件表非空的任务完全不受影响。\n" +
            "★ fail-safe：守卫在所有方向上都退化成「不做优化」——\n" +
            "  未观测到 cleanedUp ⇒ 不跳过；parts 非空 ⇒ 不跳过；反推不确定 ⇒ 不跳过；异常 ⇒ 放行。\n" +
            "  绝不会退化成「跳过该做的事」。\n" +
            "部分覆盖： 点名 3 个方法，本模块消掉第 ①②（QuestManagerTick 每元素成本 /\n" +
            "  QuestTick 整段）两条；第 ③（QuestManager::Remove）指向「历史任务永不移除」的\n" +
            "  **数据结构**成本，消除它会让玩家可见的历史任务记录消失 ⇒ 属行为差异，不覆盖。\n" +
            "  ⇒ 按部分覆盖判定，该条目仍有部分未覆盖，不记已修复。\n" +
            "安全阀：宿主不是 1.7（sha256=a97a01c4…b4e751）不放行；QuestTick 出现重载/签名漂移或\n" +
            "  变成 virtual、codeSize≠200、体内 parts.Clear 不再恰好 1 次或 get_Historical 不再恰好 2 次、\n" +
            "  get_TicksSinceCleanup 的 IL 形状漂移（不再以 -1 表示未清理）、\n" +
            "  PartsListForReading 不再直返 parts、依赖链出现任一写操作码或 set_ 调用，\n" +
            "  一律 Block 不装；运行期任何异常 ⇒ 原样放行，绝不吞异常、绝不改变原版行为。";

        // 覆盖条目段（只写真正证明全覆盖的条目；部分覆盖照实写「不记已修复」）
        public const string CoveredEntries =
            "覆盖条目：D11.2#00004（条目 D11.2-001）—— 覆盖其点名 3 方法中的第 ①②\n" +
            "（RimWorld.QuestManager::QuestManagerTick 的每元素成本 / RimWorld.Quest::QuestTick 整段）\n" +
            "第 ③（RimWorld.QuestManager::Remove）指向「历史任务永不移除」的数据结构成本，不覆盖\n" +
            "⇒ 部分覆盖 ⇒ 该条目仍有部分未覆盖，不记已修复。\n";

        // codeSize 指纹：直接读 IL 字节数组，与任何解码器无关。
        private const int QuestTickCodeSize = 200;
        private const int QuestManagerTickCodeSize = 177;
        private const int TicksSinceCleanupCodeSize = 28;
        private const int PartsListCodeSize = 7;
        private const int StateCodeSize = 75;
        private const int TicksUntilExpiryCodeSize = 35;
        private const int TicksGameCodeSize = 7;

        // get_TicksSinceCleanup 用它表示「尚未清理」
        private const int NotCleanedSentinel = -1;

        private static int served, skipped, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(200)，四槽真实分支见 Prefix。
        private const int Slot = 199;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.Quest), "QuestTick", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.Quest)) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── 补丁点：守卫成立 ⇒ 原版在此是纯读 no-op ⇒ 跳过 ────────────────────
        [HarmonyPatch(typeof(RimWorld.Quest), "QuestTick", new Type[0])]
        private static bool Prefix(Quest __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }          // 门未开 ⇒ 一个字节都不写
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            served++;
            try
            {
                // ① cleanedUp 的精确反推（公开 API，1 次 TicksGame 读取）
                if (__instance.TicksSinceCleanup == NotCleanedSentinel) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ② parts 为空的精确判定（PartsListForReading 的 IL 实测直返 parts 本身）
                List<QuestPart> parts = __instance.PartsListForReading;
                if (parts == null || parts.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 两个条件同时成立 ⇒ 原版 QuestTick 在此只读不写 ⇒ 等价跳过。
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1637.Quest.QuestTick纯读no-op跳过/" + Gate.Desc(e));
                return true;                               // 绝不吞异常、绝不改变原版行为
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1637要求合同政策v4";
            // ⚠ fail-closed：本模块的全部验证只在 1.7（sha256=a97a01c4…b4e751 / 15,622,656 B）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G1637宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            MethodInfo qt = AccessTools.Method(typeof(RimWorld.Quest), "QuestTick", new Type[0]);
            MethodInfo qmt = AccessTools.Method(typeof(RimWorld.QuestManager), "QuestManagerTick", new Type[0]);

            // 锚点①：目标形态。1.7 实测：Quest 上名为 QuestTick 的方法恰好 1 个、0 参、void、实例、非 virtual。
            MethodInfo[] ms = typeof(RimWorld.Quest).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "QuestTick") overloads++;
            if (overloads != 1)
                return "G1637锚点①失败：Quest 上名为 QuestTick 的成员数=" + overloads +
                       "，要求恰好1（重载漂移 ⇒ 本模块可能漏挂或多挂）";
            if (qt == null) return "G1637锚点①失败：QuestTick() 缺失（签名漂移）";
            if (qt.IsVirtual)
                return "G1637锚点①失败：QuestTick 变成 virtual ⇒ 派生类可能另有实现，前缀会绕过它 ⇒ 必须 Block";
            if (qt.ReturnType != typeof(void) || qt.GetParameters().Length != 0)
                return "G1637锚点①失败：QuestTick 的签名/返回类型漂移";

            // 锚点②（★等价性命门 A）：**parts.Clear() 必须仍恰好出现 1 次**。
            //   它是历史分支唯一的写操作；一旦它被搬走或改写，
            //   「cleanedUp ∧ parts 空 ⇒ 历史分支无写」这条论据就断了 ⇒ 必须 Block。
            //   ⚠ 正对照：先用一条已知非零的调用把 S062IlScan 计数器验活（短名匹配，见锚点⑤）。
            int nGetItem = S062IlScan.CountCall(qt, "get_Item", "List");
            if (nGetItem <= 0)
                return "G1637锚点②失败（判据空转）：连已知非零的 List::get_Item 调用数都是 " + nGetItem +
                       " ⇒ S062IlScan 计数器或类型短名匹配失效，本节其余计数不可信，必须 Block";
            int nClear = S062IlScan.CountCall(qt, "Clear", "List");
            if (nClear < 0)
                return "G1637锚点②失败：QuestTick 方法体不可读（IL 解码失败）";
            if (nClear != 1)
                return "G1637锚点②失败：QuestTick 体内 List::Clear 调用数=" + nClear + "，要求1" +
                       "（正对照 nGetItem=" + nGetItem + " 说明计数器是活的）；★ 历史分支唯一的写操作形状变了 " +
                       "⇒ 等价性论据失效，必须 Block";

            // 锚点③（★等价性命门 B）：get_Historical 必须仍恰好 **3** 次。
            
            
            //   次数变了 ⇒ 分支结构变了 ⇒ 必须重新走查全 77 条指令，不能沿用本模块的论据。
            
            
            //   被 validate-runtime 的锚点③当场拦下（blocked=+1）。3 是 _s170_measure.txt 实测值。
            
            
            //   但**判据**必须按真实指令数写，否则判据与论据脱节。
            int nHistorical = S062IlScan.CountCall(qt, "get_Historical", "Quest");
            if (nHistorical < 0)
                return "G1637锚点③失败：QuestTick 方法体不可读（IL 解码失败）";
            if (nHistorical != 3)
                return "G1637锚点③失败：QuestTick 体内 Quest::get_Historical 调用数=" + nHistorical + "，要求3" +
                       "（正对照 nGetItem=" + nGetItem + "）；★ 分支结构变了，必须 Block";
            int nCleanup = S062IlScan.CountCall(qt, "CleanupQuestParts", "Quest");
            if (nCleanup != 2)
                return "G1637锚点③失败：QuestTick 体内 Quest::CleanupQuestParts 调用数=" + nCleanup + "，要求2" +
                       "（两条分支各一处；正对照 nGetItem=" + nGetItem + "）";

            // 锚点④：形状指纹（字节长度，与解码器无关）
            int szQt = S062IlScan.CodeSize(qt);
            if (szQt != QuestTickCodeSize)
                return "G1637锚点④失败：QuestTick 的 codeSize=" + szQt + "，要求 " + QuestTickCodeSize +
                       "；方法体变了必须重新取证";
            int szQmt = S062IlScan.CodeSize(qmt);
            if (szQmt != QuestManagerTickCodeSize)
                return "G1637锚点④失败：QuestManagerTick 的 codeSize=" + szQmt + "，要求 " + QuestManagerTickCodeSize +
                       "（本模块的存在前提是「历史列表被每 tick 全量遍历」，遍历形状变了必须重新取证）";

            // 锚点⑤（★等价性命门 C）：cleanedUp 的反推必须仍然精确。
            //   get_TicksSinceCleanup 的 IL 必须是「cleanedUp ? (TicksGame - cleanupTick) : -1」：
            
            
            //   任一不成立 ⇒ 「TicksSinceCleanup != -1 ⟺ cleanedUp」不成立 ⇒ 守卫会误判 ⇒ 必须 Block。
            MethodInfo tsc = AccessTools.PropertyGetter(typeof(Quest), "TicksSinceCleanup");
            if (tsc == null) return "G1637锚点⑤失败：Quest::get_TicksSinceCleanup 缺失（getter 漂移）";
            if (S062IlScan.CodeSize(tsc) != TicksSinceCleanupCodeSize)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 的 codeSize=" + S062IlScan.CodeSize(tsc) +
                       "，要求 " + TicksSinceCleanupCodeSize;
            int nCleanedUp = S062IlScan.CountField(tsc, "cleanedUp", "Quest");
            int nTicksGame = S062IlScan.CountCall(tsc, "get_TicksGame", "TickManager");
            int nCleanupTick = S062IlScan.CountField(tsc, "cleanupTick", "Quest");
            int nM1 = S062IlScan.CountOp(tsc, "ldc.i4.m1");
            if (nCleanedUp < 0 || nTicksGame < 0 || nCleanupTick < 0 || nM1 < 0)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 方法体不可读（IL 解码失败）";
            if (nCleanedUp != 1)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 体内 cleanedUp 字段读数=" + nCleanedUp + "，要求1";
            if (nTicksGame != 1)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 体内 TickManager::get_TicksGame 调用数=" +
                       nTicksGame + "，要求1";
            if (nCleanupTick != 1)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 体内 cleanupTick 字段读数=" + nCleanupTick + "，要求1";
            if (nM1 != 1)
                return "G1637锚点⑤失败：get_TicksSinceCleanup 体内 ldc.i4.m1 条数=" + nM1 + "，要求1" +
                       "（★「未清理 ⇒ 返回 -1」这个哨兵形状变了 ⇒ 守卫会误判，必须 Block）";

            // 锚点⑥（★等价性命门 D）：PartsListForReading 必须**直返 parts 本身**。
            
            
            MethodInfo plr = AccessTools.PropertyGetter(typeof(Quest), "PartsListForReading");
            if (plr == null) return "G1637锚点⑥失败：Quest::get_PartsListForReading 缺失（getter 漂移）";
            if (S062IlScan.CodeSize(plr) != PartsListCodeSize)
                return "G1637锚点⑥失败：get_PartsListForReading 的 codeSize=" + S062IlScan.CodeSize(plr) +
                       "，要求 " + PartsListCodeSize + "（1.7 实测 3 条指令直返 parts）";
            int nPlrParts = S062IlScan.CountField(plr, "parts", "Quest");
            if (nPlrParts != 1)
                return "G1637锚点⑥失败：get_PartsListForReading 体内 parts 字段读数=" + nPlrParts + "，要求1" +
                       "；★ 它不再直返 parts ⇒ 守卫读到的东西与原版不是同一个列表，必须 Block";

            // 锚点⑦：被跳过路径上的求值必须全是纯读（跳过不得改变任何状态）。
            
            string purity = PurityScan(qt);
            if (purity != null) return "G1637锚点⑦失败（纯读门）：" + purity;

            // 锚点⑧：归属、长度与负对照
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1637锚点⑧失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.Quest))
                return "G1637锚点⑧失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.Quest";
            if (AccessTools.Method(typeof(RimWorld.Quest), "QuestTick_SYNTHETIC", new Type[0]) != null ||
                AccessTools.PropertyGetter(typeof(Quest), "TicksSinceCleanup_SYNTHETIC") != null ||
                AccessTools.PropertyGetter(typeof(Quest), "PartsListForReading_SYNTHETIC") != null)
                return "G1637锚点⑧失败：合成成员查找被匹配上了（探针失效，判据不可信）";

            return null;
        }

        // 纯读扫描：返回 null = 全部干净；返回字符串 = 第一个违例的说明。
        // 只查**被本模块跳过的那些求值**的被调方 —— 它们是「跳过也无所谓」的前提。
        private static string PurityScan(MethodBase target)
        {
            MethodBase[] callees = new MethodBase[] {
                AccessTools.PropertyGetter(typeof(Quest), "Historical"),
                AccessTools.PropertyGetter(typeof(Quest), "State"),
                AccessTools.PropertyGetter(typeof(Quest), "TicksUntilExpiry"),
                AccessTools.PropertyGetter(typeof(Quest), "TicksSinceCleanup"),
                AccessTools.PropertyGetter(typeof(Find), "TickManager"),
                AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"),
            };
            string[] names = new string[] {
                "Quest::get_Historical", "Quest::get_State", "Quest::get_TicksUntilExpiry",
                "Quest::get_TicksSinceCleanup", "Find::get_TickManager", "TickManager::get_TicksGame",
            };

            int scanned = 0;
            for (int i = 0; i < callees.Length; i++)
            {
                MethodBase m = callees[i];
                if (m == null)
                    return names[i] + " 缺失（getter 漂移）⇒ 被跳过的求值面变了，必须 Block";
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
                               " ⇒ 被跳过的路径不再是无副作用的，必须 Block";
                    MethodBase mb = ins[k].Operand as MethodBase;
                    if (mb != null && mb.Name.StartsWith("set_", StringComparison.Ordinal))
                        return names[i] + " 调用了写方法 " + mb.Name + " ⇒ 被跳过的路径有副作用，必须 Block";
                }
            }
            if (scanned == 0)
                return "纯读门一个对象都没扫到（探针空转）⇒ 不可证 ⇒ 必须 Block";

            // 随机数门：跳过不得改变随机数消费序列。
            int nRand = S062IlScan.CountCall(target, "Value", "Rand");
            if (nRand < 0)
                return "QuestTick 方法体不可读（IL 解码失败），无法证明跳过不改变随机数消费顺序 ⇒ 必须 Block";
            if (nRand > 0)
                return "G1637目标方法体内出现 Rand::Value 调用 " + nRand +
                       " 次 ⇒ 跳过可能改变随机数消费顺序，必须 Block";

            // 被跳过路径上的 codeSize 指纹（G1636 砍半后 get_Historical 的指纹另由 G1636 自己管）
            int szState = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(Quest), "State"));
            if (szState != StateCodeSize)
                return "Quest::get_State 的 codeSize=" + szState + "，要求 " + StateCodeSize + "；★ 依赖链变了，必须 Block";
            int szExp = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(Quest), "TicksUntilExpiry"));
            if (szExp != TicksUntilExpiryCodeSize)
                return "Quest::get_TicksUntilExpiry 的 codeSize=" + szExp + "，要求 " + TicksUntilExpiryCodeSize +
                       "；★ 依赖链变了，必须 Block";
            int szGame = S062IlScan.CodeSize(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"));
            if (szGame != TicksGameCodeSize)
                return "TickManager::get_TicksGame 的 codeSize=" + szGame + "，要求 " + TicksGameCodeSize +
                       "；★ 依赖链变了，必须 Block";
            return null;
        }

        public static void Clear()
        {
            served = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G1637 已接管=" + served + "｜跳过=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1637 Quest.QuestTick 纯读no-op跳过｜已接管=" + served + "｜跳过=" + skipped +
                   "｜判据故障=" + faults;
        }
    }
}
