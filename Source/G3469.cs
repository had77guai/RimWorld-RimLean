using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G3469 · 求值热路径上的 LINQ 委托/闭包分配 —— 把三处「每次调用都 new 一个委托」
    //       的写法换成零分配的 for 循环（委托本身用**一次性缓存的开放实例委托**调用，
    //       谓词逻辑一个字都不重写）。
    //
    //   独占号段 G3468..G3479（本模块占 G3469）
    //
    
    // **5 条**（详见「覆盖条目」段；另 2 条在 1.7 上已无该成本、3 条本模块未覆盖 ⇒ 按部分覆盖规则，
    // 该**条目不记「已修复」**、只记「已处置」（理由为行为差异面），模块本身照建并交付）。
    //
    
    //    已通过四项校验 ──
    //
    //   ① RimWorld.JobGiver_SatisfyChemicalNeed::GetPriority(Pawn)
    
    
    
    
    
    //      ⇒ 谓词体（实测 4 条指令）：`this.ShouldSatisfy(need)`
    //      ⇒ **每次调用 new 一个 Predicate<Need>（捕获 this）= 1 次堆分配**
    //
    //   ② RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)
    
    
    
    
    
    
    
    
    //      ⇒ 谓词体（实测 10 条指令）：`h is Hediff_ChemicalDependency && ((Hediff_ChemicalDependency)h).ShouldSatify`
    //      ⇒ **每次调用 new 一个 Predicate<Hediff> = 1 次堆分配**
    //
    //   ③ Verse.AI.JobGiver_WanderNearConnectedTree::TryGiveJob(Pawn)
    
    
    
    
    
    
    //           └─ GenCollection.FirstOrDefault 体内（实测 28 条指令）：
    
    
    
    //      ⇒ **每次调用 2 次堆分配（闭包 + 委托）+ 1 次枚举器装箱**
    //      ⇒ 谓词体（实测 22 条指令）：
    //         `t.Spawned && t.Map == pawn.Map && ReachabilityUtility.CanReach(pawn, t, PathEndMode.Touch(2), Danger.Deadly(3), false, false, TraverseMode.ByPawn(0))`
    //
    // ── 本模块的做法：谓词逻辑一字不重写，for 循环里逐项直调 ────────────────
    //   ① ② 用**一次性缓存的开放实例委托**（`MethodInfo.CreateDelegate` 绑到 private 非虚方法
    //      ShouldSatisfy / ShouldSatify）⇒ 零分配、零逻辑改写、零行为风险。
    //      ⚠ 开放实例委托的判定与调用由**被调方本尊**执行，非虚方法 ⇒ 绑定确定。
    //   ③ 谓词体是纯读（t.Spawned / t.Map / CanReach 查询）⇒ 可**逐字复刻**；
    //      但复刻后若自己调 JobGiver_Wander::TryGiveJob 会**递归回本补丁**
    
    //      有候选时**原样放行**原版（由原版建 job）。这与原版的返回值逐位相同。
    //
    // ── 数值/行为等价性 ──
    //   ① 原版：Any = FindIndex(pred) != -1 ⇒ 命中即 9.25f，否则 0f。
    //      本版：for 循环逐项调**同一个** ShouldSatisfy ⇒ 第一个命中即 9.25f，否则 0f。
    //      ⚠ FindIndex 与 for 循环的短路点一致（第一个命中即停）⇒ 谓词调用次数与顺序逐项相同。
    //   ② 同上（Biotech 未激活 ⇒ 0f，先判后查，顺序一致）。
    //   ③ 原版：FirstOrDefault 返回第一个命中项；命中则建 job，未命中则 null。
    //      本版：for 循环逐项复刻谓词 ⇒ 未命中即 __result=null 并跳过原体（与原版一致）；
    //            命中则放行原版（原版会再跑一遍谓词并建 job）⇒ 返回值逐位相同。
    //   · 全部路径 randCalls=0（实测），不触碰 Verse.Rand ⇒ RNG 流不变。
    //   · 全部路径不写任何字段、不改任何控制流 ⇒ 无隐藏副作用。
    //
    // ── 本模块**不**覆盖的（诚实声明）──
    //   · Verse.GenCollection::RandomElementByWeight() —— 泛型方法 + RNG，改写必须逐字复刻 Rand 调用序列，
    //     否则会移动全局随机流（硬性规则 7）⇒ 本模块**不碰**。
    //   · RimWorld.JobGiver_AIFightEnemy::FindAttackTarget(Pawn) —— 其委托捕获 (this, pawn) 并传给
    //     AttackTargetFinder::BestAttackTarget，要消分配必须改写 BestAttackTarget 的搜索 ⇒ 面太大，
    //     本模块**不碰**（ExtraTargetValidator 是 protected，无法从补丁类直调）。
    //   · RimWorld.RCellFinder::RandomWanderDestFor(...) —— 实测 363 条指令的区域权重 lambda，机制性不可行。
    //   · Verse.AI.ThinkNode_Tagger::GetPriority(Pawn) 与
    //     Verse.AI.ThinkNode_ConditionalNoConnectedThings::Satisfied(Pawn) ——
    //     **1.7 上已无该成本**：二者调的都是 GenCollection::Any(List<T>) 的单参重载，
    //     实测其方法体只有 5 条指令 = `list.Count > 0`（**无枚举器、无装箱、无分配**）。
    //     此前分析「priority<0 被排序器扫描时装箱 List 枚举器再委托 subNodes[0].GetPriority」在 1.7 上
    //     **不成立**（那是 LINQ 的 Enumerable.Any，不是 GenCollection.Any）。按点名判定规则，
    //     「点名的某个成员与断言无关」是**点名清单的缺陷**，不等于本条缺陷不存在 ——
    //     故本模块不据此关闭条目，本条记「已处置」（理由为行为差异面）。
    //
    // ── 安全阀 ──
    
    //     以及 GenCollection::Any / FirstOrDefault 的调用次数各 = 1；≠ 即 Block 自己。
    //   · 委托绑定失败（ShouldSatisfy / ShouldSatify 找不到或签名不符）⇒ 一律 return true 原样放行。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 未写 ⇒ 调用方拿到 0f / null。
    // =====================================================================
    [LeanModule("G3469", "热路径 LINQ 委托/闭包分配改零分配 for 循环（化学需求 / 化学依赖 / 连树游荡）", 2, HostGen.V17)]
    public static class G3469
    {
        public static ModuleState State;
        public const string ContractId = "G3469.D2.1.hot-path-linq-delegate-alloc.v1";

        public const string ContractDescription =
            "本模块消除 D2.1-QC2-026（类型=问题）所列 10 项成本中的\n" +
            "**5 条**的「每次调用 new 一个委托 / 闭包 / 装箱枚举器」的堆分配\n" +
            "  ① RimWorld.JobGiver_SatisfyChemicalNeed::GetPriority(Pawn)（newobj Predicate<Need> ×1）\n" +
            "  ② RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)（newobj Predicate<Hediff> ×1）\n" +
            "  ③ Verse.AI.JobGiver_WanderNearConnectedTree::TryGiveJob(Pawn)（newobj 闭包 ×1 + newobj Predicate<Thing> ×1\n" +
            "     + GenCollection::FirstOrDefault 内的 List<T> 枚举器装箱 ×1）\n" +
            "  （② 同时承载条目点名的 JobGiver_SatifyChemicalDependency::ShouldSatify —— 其成本即该委托的分配）\n" +
            "  （③ 同时承载条目点名的 Verse.GenCollection::FirstOrDefault 在本热路径上的那次调用）\n" +
            "什么：1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=0be7a7ea…a0629e16）\n" +
            "  ① GetPriority codeSize=42/insns=12：ldftn <GetPriority>b__0_0 + newobj Predicate<Need> +\n" +
            "     GenCollection::Any ⇒ 命中返 9.25f，否则 0f。谓词体 = this.ShouldSatisfy(need)。\n" +
            "  ② GetPriority codeSize=60/insns=17：Biotech 未激活返 0f；否则 ldftn ShouldSatify +\n" +
            "     newobj Predicate<Hediff> + GenCollection::Any ⇒ 命中返 9.25f，否则 0f。\n" +
            "  ③ TryGiveJob codeSize=63/insns=21：newobj 闭包 + newobj Predicate<Thing> +\n" +
            "     GenCollection::FirstOrDefault（其体内 callvirt GetEnumerator ⇒ 枚举器装箱）\n" +
            "     ⇒ 未命中返 null，命中则调 JobGiver_Wander::TryGiveJob(pawn)。\n" +
            "为什么：设计依据「求值热路径上的 LINQ/委托/闭包分配……均可用计数或 for 循环等价替换」——\n" +
            "  这些分配处在排序器 O(n²) 重扫放大器的下游，每次思考产生多个临时对象，\n" +
            "  大殖民地每 tick 数百次思考时形成稳定 gen0 分配流。\n" +
            "怎么：① ② 用**一次性缓存的开放实例委托**（MethodInfo.CreateDelegate 绑 private 非虚方法\n" +
            "  ShouldSatisfy / ShouldSatify）⇒ 零分配且**谓词逻辑一个字都不重写**；\n" +
            "  for 循环逐项直调，短路点与 FindIndex 一致。\n" +
            "  ③ 谓词体是纯读，逐字复刻后 for 循环直调；**只在确定无候选时**接管返回 null，\n" +
            "  有候选时原样放行原版（自调 JobGiver_Wander::TryGiveJob 会递归回本补丁，故不自调）。\n" +
            "等价性：① ② 的短路点、谓词调用次序、返回值常量（9.25f / 0f）与原版逐项一致；\n" +
            "  ③ 未命中 ⇒ 原版返回 null、本模块返回 null；命中 ⇒ 交回原版建 job ⇒ 返回值逐位相同。\n" +
            "安全阀：委托绑定失败 ⇒ 一律 return true 原样放行。catch 一律 return true\n" +
            "  （写 false 会跳过原体且 __result 未写 ⇒ 调用方拿到 0f / null）。\n" +
            "  本模块零状态、不写字段、不动 RNG 流（三条路径 randCalls 实测均为 0）。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据现读，不存在静默空转可能。\n" +
            "失败生效门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。\n" +
            "同目标共存（本模块与 G3491 同挂 RimWorld.JobGiver_SatifyChemicalDependency::GetPriority(Pawn)）\n" +
            "  G3491（需求优先级重扫同 tick 记忆）在这个靶上是【一个前缀 + 一个后缀】：前缀在本 tick 记忆命中时\n" +
            "  写 __result 并 return false 跳原体；后缀把当次 __result 记进它自己的记忆表。\n" +
            "  本模块在这个靶上只有【一个前缀】（PrefixChemDep）：命中时写 __result 并 return false 跳原体。\n" +
            "  写集不相交：两者都不写任何宿主字段（本模块只读 ModsConfig.BiotechActive 与\n" +
            "  pawn.health.hediffSet.hediffs；G3491 只读它自己的记忆表与 Verse.GenTicks.TicksGame），\n" +
            "  自有静态字段也互不相交（本模块 served/hits/misses/faults/blockedPath 与两个委托缓存；\n" +
            "  G3491 是 Table/lastTick/calls/hits/misses/faults）；唯一共享面是 Harmony 的返回值槽 __result。\n" +
            "  顺序无碍（本模块隔离进程实测：Harmony 3.0.0.0 + 真 1.7 程序集）\n" +
            "  ① 链上第一个 return false 的前缀决定结果并截断其后的前缀；两个前缀在跳体前都先写了 __result\n" +
            "     ⇒ 调用方拿到的永远是 9.25f 或 0f，不会退化成 default 值；\n" +
            "  ② 前缀跳原体后同靶后缀照常执行，且后缀读到的就是该前缀写进 __result 的那个值\n" +
            "     （实测后缀读到前缀写的 77.25，不是 default(0f)）⇒ G3491 的后缀记进记忆表的永远是本 tick\n" +
            "     内的正确值，不会把 0f 写进记忆表造成后续误答；\n" +
            "  ③ 两种先后都成立：G3491 先跑且记忆未命中 ⇒ 本模块照常算出真值并跳原体；本模块先跑 ⇒\n" +
            "     G3491 的前缀被截断，其后缀仍照常执行并把本模块算出的真值记进记忆表。\n" +
            "  ⇒ 判「A 可共存」。请在 Core.cs CoexistExemptions 登记 「G3469,G3491」（1 个目标）。\n" +
            "  ⚠ 收益说明（如实披露）：本模块的覆盖条目与 G3491 的覆盖条目都点名了\n" +
            "  JobGiver_SatifyChemicalDependency::ShouldSatify 这一处成本（一方消的是委托分配，一方消的是\n" +
            "  重复重算）；两模块绑的是不同的条目（本模块与 G3491 各自对应不同条目）\n" +
            "  ⇒ 记录不重复记账，但物理机制确有重叠，如实登记。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.1#00034**（条目 D2.1-QC2-026）——**5/10 逐条消除**。\n" +
            "  ① JobGiver_SatisfyChemicalNeed::GetPriority —— ✅ 消除：Predicate<Need> 分配不再发生。\n" +
            "  ② JobGiver_SatifyChemicalDependency::GetPriority —— ✅ 消除：Predicate<Hediff> 分配不再发生。\n" +
            "  ③ JobGiver_SatifyChemicalDependency::ShouldSatify —— ✅ 消除：其成本就是 ② 那个委托的分配。\n" +
            "  ④ JobGiver_WanderNearConnectedTree::TryGiveJob —— ✅ 消除：闭包 + 委托 + 枚举器装箱三样都不再发生。\n" +
            "  ⑤ GenCollection::FirstOrDefault —— ✅ 消除（限本热路径那次调用）：不再进入它 ⇒ 枚举器不再装箱。\n" +
            "  ⚠ **未覆盖 5 条**（按部分覆盖规则，本条目不得记「已修复」，只记「已处置」（理由为行为差异面），模块照建照交）：\n" +
            "    · GenCollection::RandomElementByWeight() —— 泛型 + RNG，改写须逐字复刻 Rand 调用序列\n" +
            "      （硬性规则 7：改动 Verse.Rand 调用数会移动全局随机流）⇒ 不碰。\n" +
            "    · JobGiver_AIFightEnemy::FindAttackTarget —— 委托捕获 (this,pawn) 传给\n" +
            "      AttackTargetFinder::BestAttackTarget，消分配须改写搜索本体 ⇒ 面太大，不碰。\n" +
            "    · RCellFinder::RandomWanderDestFor —— 实测 363 条指令的区域权重 lambda ⇒ 机制性不可行。\n" +
            "    · ThinkNode_Tagger::GetPriority 与 ThinkNode_ConditionalNoConnectedThings::Satisfied ——\n" +
            "      **1.7 上已无该成本**：它们调的是 GenCollection::Any(List<T>) 的单参重载，\n" +
            "      实测方法体只有 5 条指令 = `list.Count > 0`（无枚举器、无装箱、无分配）。\n" +
            "      此前分析「装箱 List 枚举器」的断言在 1.7 上不成立（那是 LINQ 的 Enumerable.Any）。\n" +
            "      按点名判定规则，这属于**点名清单的缺陷**，不构成关闭条目的理由 ⇒ 本条不记「已修复」，只记「已处置」（理由为行为差异面）。";

        // ── 1.7 实测指纹 ──
        private const int ChemNeedCodeSize = 42;
        private const int ChemNeedInsns = 12;
        private const int ChemNeedNewObj = 1;
        private const int ChemDepCodeSize = 60;
        private const int ChemDepInsns = 17;
        private const int ChemDepNewObj = 1;
        private const int WanderCodeSize = 63;
        private const int WanderInsns = 21;
        private const int WanderNewObj = 2;
        private const int AnyCalls = 1;
        private const int FirstOrDefaultCalls = 1;

        
        private const float PriorityHit = 9.25f;
        private const float PriorityMiss = 0f;

        private const string SyntheticMember = "ShouldSatisfy_G3469_SYNTHETIC_zzz";

        private static long served, hits, misses, faults, blockedPath;

        // ── 一次性缓存的开放实例委托（谓词逻辑不重写 ⇒ 零语义风险）──
        private static Func<JobGiver_SatisfyChemicalNeed, Need, bool> needPredicate;
        private static Func<JobGiver_SatifyChemicalDependency, Hediff, bool> hediffPredicate;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（356）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 355;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            List<MethodBase> r = new List<MethodBase>();
            MethodInfo a = AccessTools.Method(typeof(JobGiver_SatisfyChemicalNeed), "GetPriority",
                                             new Type[] { typeof(Pawn) });
            if (a != null && a.DeclaringType == typeof(JobGiver_SatisfyChemicalNeed) &&
                !a.IsGenericMethodDefinition && a.ReturnType == typeof(float))
                r.Add(a);
            MethodInfo b = AccessTools.Method(typeof(JobGiver_SatifyChemicalDependency), "GetPriority",
                                             new Type[] { typeof(Pawn) });
            if (b != null && b.DeclaringType == typeof(JobGiver_SatifyChemicalDependency) &&
                !b.IsGenericMethodDefinition && b.ReturnType == typeof(float))
                r.Add(b);
            MethodInfo c = AccessTools.Method(typeof(JobGiver_WanderNearConnectedTree), "TryGiveJob",
                                             new Type[] { typeof(Pawn) });
            if (c != null && c.DeclaringType == typeof(JobGiver_WanderNearConnectedTree) &&
                !c.IsGenericMethodDefinition && c.ReturnType == typeof(Job))
                r.Add(c);
            return r.ToArray();
        }

        // ── ① JobGiver_SatisfyChemicalNeed::GetPriority ──────────────────────
        [HarmonyPatch(typeof(JobGiver_SatisfyChemicalNeed), "GetPriority", new Type[] { typeof(Pawn) })]
        private static bool PrefixChemNeed(JobGiver_SatisfyChemicalNeed __instance, Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (__instance == null || pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                Func<JobGiver_SatisfyChemicalNeed, Need, bool> pred = needPredicate;
                if (pred == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                List<Need> all = pawn.needs.AllNeeds;      // needs 为 null 时抛 NRE ⇒ catch ⇒ 放行 ⇒ 与原版同
                if (all == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                for (int i = 0; i < all.Count; i++)
                {
                    if (pred(__instance, all[i])) { __result = PriorityHit; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }
                }
                __result = PriorityMiss;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3469.SatisfyChemicalNeed.GetPriority/" + Gate.Desc(e));
                return true;                                // ⛔ 原样放行
            }
        }

        // ── ② JobGiver_SatifyChemicalDependency::GetPriority ──────────────────
        [HarmonyPatch(typeof(JobGiver_SatifyChemicalDependency), "GetPriority", new Type[] { typeof(Pawn) })]
        private static bool PrefixChemDep(JobGiver_SatifyChemicalDependency __instance, Pawn pawn, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (__instance == null || pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                if (!ModsConfig.BiotechActive) { __result = PriorityMiss; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }
                Func<JobGiver_SatifyChemicalDependency, Hediff, bool> pred = hediffPredicate;
                if (pred == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                List<Hediff> hediffs = pawn.health.hediffSet.hediffs;
                if (hediffs == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                for (int i = 0; i < hediffs.Count; i++)
                {
                    if (pred(__instance, hediffs[i])) { __result = PriorityHit; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }
                }
                __result = PriorityMiss;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3469.SatifyChemicalDependency.GetPriority/" + Gate.Desc(e));
                return true;                                // ⛔ 原样放行
            }
        }

        // ── ③ JobGiver_WanderNearConnectedTree::TryGiveJob ────────────────────
        //    谓词体逐字复刻（实测 22 条指令）：
        //      t.Spawned && t.Map == pawn.Map &&
        //      ReachabilityUtility.CanReach(pawn, t, PathEndMode.Touch(2), Danger.Deadly(3), false, false, TraverseMode.ByPawn(0))
        [HarmonyPatch(typeof(JobGiver_WanderNearConnectedTree), "TryGiveJob", new Type[] { typeof(Pawn) })]
        private static bool PrefixWander(JobGiver_WanderNearConnectedTree __instance, Pawn pawn, ref Job __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (__instance == null || pawn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                Pawn_ConnectionsTracker conn = pawn.connections;
                if (conn == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                List<Thing> things = conn.ConnectedThings;
                if (things == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null) continue;
                    if (!t.Spawned) continue;
                    if (t.Map != pawn.Map) continue;
                    if (!ReachabilityUtility.CanReach(pawn, t, PathEndMode.Touch, Danger.Deadly,
                                                     false, false, TraverseMode.ByPawn)) continue;
                    { if (meter) ModuleProbe.Miss(Slot); return true; }      // 有候选 ⇒ 交回原版建 job（原版会再跑一遍谓词，结果逐位相同）
                }
                __result = null;    // 无候选 ⇒ 原版 FirstOrDefault 返回 null ⇒ 原版返回 null
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3469.WanderNearConnectedTree.TryGiveJob/" + Gate.Desc(e));
                return true;                                // ⛔ 原样放行
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G3469锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 3。";

            // ① JobGiver_SatisfyChemicalNeed::GetPriority
            MethodInfo a = (MethodInfo)tg[0];
            if (S062IlScan.CodeSize(a) != ChemNeedCodeSize || S062IlScan.CountInstructions(a) != ChemNeedInsns)
                return "G3469锚点失败：JobGiver_SatisfyChemicalNeed::GetPriority 形状已变（codeSize=" +
                       S062IlScan.CodeSize(a) + " insns=" + S062IlScan.CountInstructions(a) + "），要求 " +
                       ChemNeedCodeSize + "/" + ChemNeedInsns + "，必须 Block。";
            if (S062IlScan.CountOp(a, "newobj") != ChemNeedNewObj)
                return "G3469锚点失败：JobGiver_SatisfyChemicalNeed::GetPriority 的 newobj 次数=" +
                       S062IlScan.CountOp(a, "newobj") + "，要求 " + ChemNeedNewObj +
                       "（少一个说明分配形态变了，本模块的零分配前提失效），必须 Block。";
            if (S062IlScan.CountCall(a, "Any", "GenCollection") != AnyCalls)
                return "G3469锚点失败：JobGiver_SatisfyChemicalNeed::GetPriority 的 GenCollection::Any 命中≠1，必须 Block。";

            // ② JobGiver_SatifyChemicalDependency::GetPriority
            MethodInfo b = (MethodInfo)tg[1];
            if (S062IlScan.CodeSize(b) != ChemDepCodeSize || S062IlScan.CountInstructions(b) != ChemDepInsns)
                return "G3469锚点失败：JobGiver_SatifyChemicalDependency::GetPriority 形状已变（codeSize=" +
                       S062IlScan.CodeSize(b) + " insns=" + S062IlScan.CountInstructions(b) + "），要求 " +
                       ChemDepCodeSize + "/" + ChemDepInsns + "，必须 Block。";
            if (S062IlScan.CountOp(b, "newobj") != ChemDepNewObj)
                return "G3469锚点失败：JobGiver_SatifyChemicalDependency::GetPriority 的 newobj 次数=" +
                       S062IlScan.CountOp(b, "newobj") + "，要求 " + ChemDepNewObj + "，必须 Block。";
            if (S062IlScan.CountCall(b, "Any", "GenCollection") != AnyCalls)
                return "G3469锚点失败：JobGiver_SatifyChemicalDependency::GetPriority 的 GenCollection::Any 命中≠1，必须 Block。";

            // ③ JobGiver_WanderNearConnectedTree::TryGiveJob
            MethodInfo c = (MethodInfo)tg[2];
            if (S062IlScan.CodeSize(c) != WanderCodeSize || S062IlScan.CountInstructions(c) != WanderInsns)
                return "G3469锚点失败：JobGiver_WanderNearConnectedTree::TryGiveJob 形状已变（codeSize=" +
                       S062IlScan.CodeSize(c) + " insns=" + S062IlScan.CountInstructions(c) + "），要求 " +
                       WanderCodeSize + "/" + WanderInsns + "，必须 Block。";
            if (S062IlScan.CountOp(c, "newobj") != WanderNewObj)
                return "G3469锚点失败：JobGiver_WanderNearConnectedTree::TryGiveJob 的 newobj 次数=" +
                       S062IlScan.CountOp(c, "newobj") + "，要求 " + WanderNewObj +
                       "（闭包 + 委托两个；少一个说明分配形态变了），必须 Block。";
            if (S062IlScan.CountCall(c, "FirstOrDefault", "GenCollection") != FirstOrDefaultCalls)
                return "G3469锚点失败：JobGiver_WanderNearConnectedTree::TryGiveJob 的 GenCollection::FirstOrDefault 命中≠1，必须 Block。";

            // ④ 谓词委托必须绑得上（绑不上 ⇒ 本模块会一直放行 ⇒ 等于没修）
            if (BindNeedPredicate() == null)
                return "G3469锚点失败：JobGiver_SatisfyChemicalNeed::ShouldSatisfy(Need) 绑定失败，必须 Block。";
            if (BindHediffPredicate() == null)
                return "G3469锚点失败：JobGiver_SatifyChemicalDependency::ShouldSatify(Hediff) 绑定失败，必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(JobGiver_SatisfyChemicalNeed), SyntheticMember, new Type[0]) != null)
                return "G3469锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        // ── 谓词委托绑定（一次性，缓存）─────────────────────────────────────
        private static Func<JobGiver_SatisfyChemicalNeed, Need, bool> BindNeedPredicate()
        {
            if (needPredicate != null) return needPredicate;
            MethodInfo mi = typeof(JobGiver_SatisfyChemicalNeed).GetMethod(
                "ShouldSatisfy",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new Type[] { typeof(Need) }, null);
            if (mi == null) return null;
            if (mi.IsGenericMethod || mi.IsGenericMethodDefinition) return null;
            if (mi.ReturnType != typeof(bool)) return null;
            if (mi.IsVirtual && mi.IsAbstract) return null;
            try
            {
                needPredicate = (Func<JobGiver_SatisfyChemicalNeed, Need, bool>)
                    mi.CreateDelegate(typeof(Func<JobGiver_SatisfyChemicalNeed, Need, bool>), null);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3469", e); needPredicate = null; }
            return needPredicate;
        }

        private static Func<JobGiver_SatifyChemicalDependency, Hediff, bool> BindHediffPredicate()
        {
            if (hediffPredicate != null) return hediffPredicate;
            MethodInfo mi = typeof(JobGiver_SatifyChemicalDependency).GetMethod(
                "ShouldSatify",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, new Type[] { typeof(Hediff) }, null);
            if (mi == null) return null;
            if (mi.IsGenericMethod || mi.IsGenericMethodDefinition) return null;
            if (mi.ReturnType != typeof(bool)) return null;
            if (mi.IsVirtual && mi.IsAbstract) return null;
            try
            {
                hediffPredicate = (Func<JobGiver_SatifyChemicalDependency, Hediff, bool>)
                    mi.CreateDelegate(typeof(Func<JobGiver_SatifyChemicalDependency, Hediff, bool>), null);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3469", e); hediffPredicate = null; }
            return hediffPredicate;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
        }

        public static string Diagnostics()
        {
            return "G3469 热路径 LINQ 零分配：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G3469);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(JobGiver_SatisfyChemicalNeed), "GetPriority", new Type[] { typeof(Pawn) });
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("PrefixChemNeed", BF)));
            MethodBase t1 = AccessTools.Method(typeof(JobGiver_SatifyChemicalDependency), "GetPriority", new Type[] { typeof(Pawn) });
            if (t1 != null) harmony.Patch(t1, prefix: new HarmonyMethod(self.GetMethod("PrefixChemDep", BF)));
            MethodBase t2 = AccessTools.Method(typeof(JobGiver_WanderNearConnectedTree), "TryGiveJob", new Type[] { typeof(Pawn) });
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("PrefixWander", BF)));
        }

        public static string Report()
        {
            return "G3469 served=" + served + "hits=" + hits + "misses=" + misses + "faults=" + faults + "blockedPath=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
