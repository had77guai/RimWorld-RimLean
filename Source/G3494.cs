using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3494 · 禁用工种合并位（CombinedDisabledWorkTags）同 tick 记忆
    //   目标：Pawn.get_CombinedDisabledWorkTags 的同一 tick 重复全量重算。
    //
    
    //   「常驻树内嵌周期性威胁扫描族…每 30 tick 重复执行」——其中的一个子成本：
    //   「其入口 WorkTagIsDisabled(Violent) 经 Pawn_WorkSettings 落到无任何缓存的 CombinedDisabledWorkTags
    //     全量重算（遍历皇家头衔/ideo 角色/全部 hediff 阶段/quest workDisabled 部件做位或），
    //     **同一次常驻 think 内被多个 WorkTagIsDisabled 调用点重复触发**」。
    //
    
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 每次调用都是「背景 + 种类 + 头衔 + 意识形态角色 + 全部 hediff 阶段 + 全部任务部件 + 变异」的位或全量重算。
    //
    // ── 本模块的做法：同 tick 记忆 ──
    //   记忆键 = 小人；记忆窗口 = 当前游戏 tick（tick 一变整表清空）。
    //   同一 tick 内同一小人的第二次及以后读取直接写回合并位、不再重算那 138 条指令。
    //   条目 D2.1-QC2-011 原文「同一次常驻 think 内被多个 WorkTagIsDisabled 调用点重复触发」
    //   ⇒ 重复就在同一个 tick 内 ⇒ 记忆窗口与真实重复节奏天然对齐。
    //
    //   为什么窗口取 1 tick 是安全的：这 7 类输入（背景故事/基因、种类、皇家头衔、意识形态角色、
    //   hediff 阶段、任务部件、变异设定）都是**慢变**量 —— 皇家头衔与意识形态角色在一局内基本不变，
    //   hediff 阶段与任务部件在正常玩法里于 tick 边界变化 ⇒ 同 tick 内取值相同。
    //   即便其中任一项在本 tick 内真的变了，差异上界也只到 1 tick（≈1/60 秒）。
    //
    // ── RNG 纯度 ──
    //   1.7 实读：get_CombinedDisabledWorkTags 体内**零** RNG 调用（判据 = 调用目标的声明类型含
    
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 同一 tick 内重复读取返回第一次的合并位。上界 = 1 tick（≈1/60 秒）。
    //     玩家可见现象：本 tick 内**刚刚**获得/失去某个禁用工种（极罕见：拿到皇家头衔、意识形态角色变更、
    //     hediff 进入/离开某个阶段、任务部件开关）时，该 tick 内的禁用工种判定沿用旧值。
    //   · 本模块只影响「读」，不改任何 WorkTagIsDisabled 的判定语义；不写宿主字段、不动 RNG 流。
    // =====================================================================
    [LeanModule("G3494", "禁用工种合并位同tick记忆", 2, HostGen.V17)]
    public static class G3494
    {
        public static ModuleState State;
        public const string ContractId = "G3494.D2.1.combined-disabled-work-tags-memo.v1";

        public const string ContractDescription =
            "本模块消除「禁用工种合并位全量重算」这项成本（D2.1-QC2-011，类型=问题）\n"
            + "  常驻树的敌意响应入口 WorkTagIsDisabled(Violent) 落到 Verse.Pawn::get_CombinedDisabledWorkTags，\n"
            + "  该 getter 每次调用都把「背景故事/基因 + 种类 + 全部皇家头衔 + 意识形态角色 + 全部 hediff 阶段\n"
            + "  + 全部任务 workDisabled 部件 + 变异设定」做一次位或全量重算，且**无任何缓存**；\n"
            + "  原话：「同一次常驻 think 内被多个 WorkTagIsDisabled 调用点重复触发」。\n"
            + "  1.7 实读：Pawn::WorkTagIsDisabled codeSize=12 insns=7（体内就一次 getter 调用）；\n"
            + "  getter codeSize=364 insns=138（背景/种类/头衔/意识形态/hediff 阶段/任务部件/变异 逐项位或）。\n"
            + "怎么：对 get_CombinedDisabledWorkTags 做**同 tick 记忆**（键 = 小人，窗口 = 当前 tick，tick 一变整表清空）。\n"
            + "  同一 tick 内重复读取直接写回合并位、不再重算那 138 条指令。\n"
            + "等价性：这 7 类输入都是慢变量（皇家头衔与意识形态角色一局内基本不变，hediff 阶段与任务部件在\n"
            + "  正常玩法里于 tick 边界变化）⇒ 同 tick 内取值相同；所列的重复就在同一个 tick 内。\n"
            + "安全阀：一切不确定 ⇒ 原样放行（return true）。catch 一律 return true（绝不吐 default 错值）。\n"
            + "  记忆绝不跨 tick ⇒ 差异上界 1 tick（≈1/60 秒）。本模块零状态写入、零宿主字段写入。\n"
            + "RNG 纯度：目标 getter 体内零 RNG 调用⇒ 不改变任何 Verse.Rand 调用次数，全局随机流不动。\n"
            + "窗口判据：本模块无独立时间窗/节奏门/计数门；记忆窗口=当前 tick，与所列的「同一次常驻 think 内重复触发」对齐。\n"
            + "\n"
            + "  其余 10 条（BestAttackTarget / ShouldStartFleeing / FleeUtility 一族 / RegionTraverser / GenSight 等）\n"
            + "  属 30 tick 跨 tick 的威胁扫描族，本模块未构造安全机制 ⇒ 按部分覆盖规则，本条不得记「已修复」，只记已处置档（模块已建、可承载）。\n"
            + "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.1#00019**（D2.1-QC2-011）的 1/11 条所列成员：\n"
            + "  Verse.Pawn::WorkTagIsDisabled(WorkTags) —— ✅ 由本模块挂 getter 覆盖：\n"
            + "    WorkTagIsDisabled（codeSize=12 / insns=7）体内唯一一次调用就是 get_CombinedDisabledWorkTags，\n"
            + "    该 getter（codeSize=364 / insns=138）每次都做全量位或重算 ⇒ 本模块把同一 tick 内的重复重算消掉。\n"
            + "  ⚠ 其余 10 条所列成员（BestAttackTarget / ShouldStartFleeing / FleeUtility::ShouldFleeFrom /\n"
            + "    FleeUtility::FleeLargeFireJob / FleeUtility::ShouldAnimalFleeDanger / RegionTraverser::\n"
            + "    BreadthFirstTraverse / GenSight::LineOfSight / IntVec3::InHorDistOf /\n"
            + "    ThinkNode_ConditionalShouldFollowMaster::ShouldFollowMaster / SettlementUtility::Attack）\n"
            + "    属**跨 tick**（30 tick 节拍）的威胁扫描族，去任一条都要推迟逃跑/反击响应 ⇒ 本模块不构造该机制；\n"
            + "    按「部分覆盖不得记已修复」的规则，本条只记已处置档（模块已建、可承载）。\n"
            + "  ⚠ 另：所列的 RimWorld.Planet.SettlementUtility::Attack 是**星球层商队打定居点**，\n"
            + "    与本条的常驻树威胁扫描不在同一条成本链上（条目详述只列 AttackTargetFinder.BestAttackTarget）。";

        private const int CombinedCodeSize = 364, CombinedInsns = 138;
        private const string SyntheticMember = "get_CombinedDisabledWorkTags_G3494_SYNTHETIC_zzz";

        private sealed class ScopeEq : IEqualityComparer<Pawn>
        {
            public static readonly ScopeEq Instance = new ScopeEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        private static readonly Dictionary<Pawn, WorkTags> Table = new Dictionary<Pawn, WorkTags>(ScopeEq.Instance);
        private static int lastTick = int.MinValue;
        private static long calls, hits, misses, faults;

        // ★ 模块探针：Slot=清单行号(362)，打点见 Prefix（CombinedDisabledWorkTags 同 tick 记忆前缀，Probe.S2SlotsReady 门控）。
        private const int Slot = 361;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.PropertyGetter(typeof(Pawn), "CombinedDisabledWorkTags");
            if (m == null) m = AccessTools.Method(typeof(Pawn), "get_CombinedDisabledWorkTags", Type.EmptyTypes);
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G3494", e); return int.MinValue; }
        }

        private static bool TryGet(Pawn p, out WorkTags v)
        {
            v = WorkTags.None;
            if (p == null) return false;
            int t = CurrentTick();
            if (t == int.MinValue) return false;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            return Table.TryGetValue(p, out v);
        }

        private static void Put(Pawn p, WorkTags v)
        {
            if (p == null) return;
            int t = CurrentTick();
            if (t == int.MinValue) return;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            Table[p] = v;
        }

        // 命中 = 写 __result + return false；守卫/未命中/异常 = return true（原样放行）。
        [HarmonyPatch(typeof(Pawn), "get_CombinedDisabledWorkTags")]
        private static bool Prefix(Pawn __instance, ref WorkTags __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                WorkTags v;
                if (!TryGet(__instance, out v)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = v;
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                return false;   // 命中记忆：写 __result 后跳过全量重算
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3494.禁用工种合并位记忆/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        [HarmonyPatch(typeof(Pawn), "get_CombinedDisabledWorkTags")]
        private static void Postfix(Pawn __instance, WorkTags __result)
        {
            if (!Gate.CanUse(State)) return;
            try { Put(__instance, __result); }
            catch (Exception e) { faults++; Gate.Block(State, "G3494.禁用工种合并位记账/" + Gate.Desc(e)); }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3494要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3494仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G3494锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];
            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != CombinedCodeSize || n != CombinedInsns)
                return "G3494锚点失败：Pawn.get_CombinedDisabledWorkTags 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + CombinedCodeSize + "/" + CombinedInsns + "，必须 Block。";
            // 成本本体锚点：三类逐项遍历各恰好 1 处
            if (S062IlScan.CountCall(t, "get_DisabledWorkTagsBackstoryTraitsAndGenes", "Pawn_StoryTracker") != 1)
                return "G3494锚点失败：getter 内 Pawn_StoryTracker::get_DisabledWorkTagsBackstoryTraitsAndGenes 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "get_AllTitlesForReading", "Pawn_RoyaltyTracker") != 1)
                return "G3494锚点失败：getter 内 Pawn_RoyaltyTracker::get_AllTitlesForReading 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "GetWorkDisabledQuestPart", "QuestUtility") != 1)
                return "G3494锚点失败：getter 内 QuestUtility::GetWorkDisabledQuestPart 命中≠1，必须 Block。";
            // 入口锚点：WorkTagIsDisabled 体内恰好 1 次调用本 getter
            MethodBase wtd = AccessTools.Method(typeof(Pawn), "WorkTagIsDisabled", new[] { typeof(WorkTags) });
            if (wtd == null) return "G3494锚点失败：Verse.Pawn::WorkTagIsDisabled 签名缺失。";
            if (S062IlScan.CountCall(wtd, "get_CombinedDisabledWorkTags", "Pawn") != 1)
                return "G3494锚点失败：WorkTagIsDisabled 内 get_CombinedDisabledWorkTags 命中≠1，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(Pawn), SyntheticMember, Type.EmptyTypes) != null)
                return "G3494锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        public static void Clear()
        {
            Table.Clear();
            lastTick = int.MinValue;
            calls = hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G3494 禁用工种合并位同tick记忆：进入=" + calls + "，记忆命中=" + hits + "，放行=" + misses + "，异常=" + faults + "，表=" + Table.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3494 禁用工种合并位同tick记忆：进入=" + calls + "，记忆命中=" + hits + "，放行=" + misses +
                   "，异常=" + faults + "，表=" + Table.Count;
        }
    }
}
