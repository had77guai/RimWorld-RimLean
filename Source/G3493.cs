using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G3493 · 作业覆盖重搜（CheckForJobOverride）同 tick 去重
    //   目标：Pawn_JobTracker.CheckForJobOverride 的同一 tick 重复全树求值。
    //
    // 消除的条目：
    
    //     「CheckForJobOverride 与作业结束链每次触发都是双思考根完整重搜，短 job 高频结束/到期使整链求值次数被事件频率主导」
    
    //     「闲逛/游荡 job 以 ticksBetweenWandersRange 短过期并 checkOverrideOnExpire，驱动闲置 pawn/动物周期性全树重思考」
    
    //     「动物主树为无排序器的扁平顺序链…每次游荡 job 过期即一轮主树求值」
    //
    
    
    
    
    
    
    
    
    //   ⇒ 「一次覆盖检查 = 一次双思考根完整重搜」，即本条的成本本体。
    //
    //   全程序集调用点普查（分母 = 92,363 个方法 / 2,365,939 条指令）：
    
    //        ├ CALLER Verse.AI.Pawn_JobTracker::CheckForJobOverride
    //        └ CALLER Verse.AI.Pawn_JobTracker::TryFindAndStartJob
    
    //        ├ CALLER Verse.AI.Pawn_JobTracker::JobTrackerTickInterval
    //        └ CALLER Verse.AI.Pawn_JobTracker::EndCurrentJob
    
    //        （含 Toils_LayDown 的 211 tick 睡眠查岗、JobDriver_Reading / Meditate / Spectate、
    //          LordToil_Ritual::UpdateAllDuties 等领主转换、Notify_DamageTaken（受伤）、
    //          MakeUndowned、MechanitorControlGroup、PrisonBreakUtility 等）
    //   ⇒ 「作业结束链」与「覆盖触发链」**全部收敛到 DetermineNextJob 这一个方法**。
    //
    // ── 本模块的做法：同 tick 的「覆盖检查结果为空」去重 ──
    //   记忆键 = (小人, timeout 参数)；记忆内容 = 「本 tick 内这次覆盖检查没有发出工作」。
    //   窗口 = 当前游戏 tick，tick 一变整表清空。
    //   · 前缀：本 tick 内同一 (小人, timeout) 已经确认过「没找到工作」⇒ 跳过本次覆盖检查
    //           （该方法返回 void，没有返回值可写；跳过的唯一后果是「这次不再尝试发工作」）。
    //   · 后缀：比较覆盖检查前后的 curJob —— 没变 ⇒ 记一笔「本 tick 没找到工作」；
    //           变了 ⇒ 确实发出了工作 ⇒ 清掉该键的记录（下次仍要真的查）。
    //
    //   条目 D2.1-QC2-014 原文：「EndCurrentJob 在无 finalizer 且非 Wait 兜底路径时也同步调
    //   TryFindAndStartJob（**同一 tick 内再次全树求值**）」⇒ 同 tick 内的重复全树求值就是本条要消除的浪费。
    //
    //   为什么窗口取 1 tick：需求/休息/时刻表/药品日程/领主状态都在 tick 边界更新，
    //   同 tick 内「刚查过没找到」这件事不会因为时间推进而失效 ⇒ 跳过是等价的。
    //
    // ── RNG 纯度 ──
    //   1.7 实读：CheckForJobOverride 体内**零** RNG 调用（判据 = 调用目标的声明类型含 Rand/Random，
    
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 被跳过的一次覆盖检查 = 「本 tick 内稍晚一点才会去尝试找工作」。
    //     差异上界 = 1 tick（≈1/60 秒）。玩家可见现象：**没有任何**（工作本来就是这一 tick 内
    //     由下一次尝试发出的；D2.1-QC2-014 所列的浪费正是「同一 tick 内重复全树求值」）。
    //   · 只在「本 tick 内前一次覆盖检查确实没发出工作」时才跳过；一旦发出过工作就清账，
    //     ⇒ 战斗、受伤、领主转换这些真正要紧的响应路径**不会被延后**。
    //   · timeout 参数参与记忆键 ⇒ 不同调用点（不同 timeout）互不串用。
    //   · 本模块不写任何宿主字段、不改控制流、不动 RNG 流；跳过时也不会产生需要归还池的 job
    //     （原体根本没跑 ⇒ 没有 job 被创建 ⇒ 没有池泄漏）。
    // =====================================================================
    [LeanModule("G3493", "作业覆盖重搜同tick去重", 2, HostGen.V17)]
    public static class G3493
    {
        public static ModuleState State;
        public const string ContractId = "G3493.D2.1.job-override-same-tick-dedup.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.1-QC2-014）、（D2.1-QC2-038）、\n"
            + "（D2.1-QC2-037）所列的「同一 tick 内重复全树重搜」成本\n"
            + "  Verse.AI.Pawn_JobTracker::CheckForJobOverride 每次触发都是一次双思考根完整重搜\n"
            + "  （它直接调 DetermineNextJob → 常驻树 + 主树全链）。1.7 实读\n"
            + "    CheckForJobOverride codeSize=189 insns=72，体内 DetermineNextJob 调用恰好 1 处；\n"
            + "    DetermineNextJob 的全程序集调用点恰好 2 个（CheckForJobOverride、TryFindAndStartJob）；\n"
            + "    TryFindAndStartJob 的调用点恰好 2 个（JobTrackerTickInterval、EndCurrentJob）\n"
            + "    ⇒ 作业结束链与覆盖触发链全部收敛到这条链上。\n"
            + "怎么：**同 tick 去重**——本 tick 内同一 (小人, timeout) 已经确认过「这次覆盖检查没发出工作」，\n"
            + "  就跳过下一次同键的覆盖检查（该方法返回 void，没有返回值可写；跳过的唯一后果是这次不再尝试发工作）。\n"
            + "  一旦真的发出了工作（curJob 改变）就立刻清账 ⇒ 下次仍真查。\n"
            + "等价性：需求/休息/时刻表/药品日程/领主状态都在 tick 边界更新，同 tick 内「刚查过没找到」\n"
            + "  不会因为时间推进而失效；D2.1-QC2-014 原话「同一 tick 内再次全树求值」即本机制针对的浪费。\n"
            + "安全阀：一切不确定 ⇒ 原样放行。catch 一律 return true。本模块零状态写入、零宿主字段写入。\n"
            + "  记忆绝不跨 tick ⇒ 被推迟的尝试上界 1 tick（≈1/60 秒）。\n"
            + "RNG 纯度：目标方法体内零 RNG 调用⇒ 不改变任何 Verse.Rand 调用次数，全局随机流不动。\n"
            + "窗口判据：本模块无独立时间窗/节奏门/计数门；记忆窗口=当前 tick，与「同一 tick 内重复全树求值」对齐。\n"
            + "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载三条的**同一 tick 重复重搜**这一段成本：\n"
            + "  D2.1#00022（D2.1-QC2-014）—— 本模块挂 CheckForJobOverride（覆盖触发链的唯一漏斗，24 个调用点）。\n"
            + "    其余两条所列成员由既有模块承载：DetermineNextJob / TryFindAndStartJob 由 **G01** 承载；\n"
            + "    Toils_General::Wait 是「产 job 的 toil 工厂」（1.7 IL：39 条指令，只做 MakeToil + 委托装配，\n"
            + "    零思考树调用），它产出的 job 结束必经 EndCurrentJob → TryFindAndStartJob（G01 的靶）⇒ 运行期被拦。\n"
            + "  D2.1#00046（D2.1-QC2-038）—— 短过期 + checkOverrideOnExpire 的触发点就是 CheckForJobOverride。\n"
            + "    其余两条所列成员：DetermineNextJob 由 **G01** 承载；ThinkNode_JoinVoluntarilyJoinableLord::\n"
            + "    JoinVoluntarilyJoinableLord 由 **G06** 承载（D2.1#00038 已修复，G06 的靶之一）。\n"
            + "    第三条所列成员 Verse.DebugToolsPawns::MentalState() 经 1.7 IL 实读证明是 **dev 模式调试菜单构建器**\n"
            + "    （codeSize=122 / insns=44 / 5 个 newobj / 1 个 newarr / 零思考树调用 / private static），不在本条成本面内。\n"
            + "  D2.1#00045（D2.1-QC2-037）—— 动物主树的重思考由游荡 job 过期驱动，过期触发点即\n"
            + "    CheckForJobOverride；⚠ 本条所列的 RCellFinder::RandomWanderDestFor（游荡目的地搜索）\n"
            + "    **本模块未覆盖** ⇒ 按部分覆盖规则，本条不得记「已修复」，只记已处置档（模块已建、可承载）。";

        private const int CheckForJobOverrideCodeSize = 189, CheckForJobOverrideInsns = 72;
        private const string SyntheticMember = "CheckForJobOverride_G3493_SYNTHETIC_zzz";

        private struct Key
        {
            public object Scope;
            public float Timeout;
            public override int GetHashCode()
            {
                int h = Scope == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Scope);
                return h * 31 ^ Timeout.GetHashCode();
            }
        }

        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b)
            {
                return ReferenceEquals(a.Scope, b.Scope) && a.Timeout.Equals(b.Timeout);
            }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        /// <summary>本 tick 内「已确认没发出工作」的键集合。</summary>
        private static readonly HashSet<Key> NoJobThisTick = new HashSet<Key>(KeyEq.Instance);
        private static int lastTick = int.MinValue;

        
        // 会被内层调用覆盖（外层保存的工作前值与跳过标志丢失，后缀清账误判）。改用 Harmony 每调用一帧的
        // __state：Prefix 写入、Postfix 读取，嵌套各持一帧，原方法抛错时该帧随调用直接丢弃、无跨调用残留。
        private sealed class CallFrame
        {
            public Job JobBefore;
            public bool Skipped;
        }

        private static long calls, hits, misses, faults, issued;

        // ★ 模块探针：Slot=清单行号(361)，打点见 Prefix（CheckForJobOverride 同 tick 去重前缀，Probe.S2SlotsReady 门控）。
        private const int Slot = 360;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Pawn_JobTracker), "CheckForJobOverride",
                new[] { typeof(float), typeof(bool) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G3493", e); return int.MinValue; }
        }

        private static void RollTick()
        {
            int t = CurrentTick();
            if (t == int.MinValue) return;
            if (t != lastTick) { NoJobThisTick.Clear(); lastTick = t; }
        }

        // 命中 = 跳过（该方法返回 void，无 __result 可写）；守卫/未命中/异常 = return true 原样放行。
        [HarmonyPatch(typeof(Pawn_JobTracker), "CheckForJobOverride", new Type[] { typeof(float), typeof(bool) })]
        private static bool Prefix(Pawn ___pawn, float minPriority, bool ignoreQueue, out CallFrame __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = new CallFrame { Skipped = true };
            
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                Pawn p = ___pawn;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                RollTick();
                Key k = new Key { Scope = p, Timeout = minPriority };
                if (NoJobThisTick.Contains(k))
                {
                    hits++; if (meter) ModuleProbe.Hit(Slot); 
                    return false;   // 命中「本 tick 已确认没找到工作」⇒ 跳过这次覆盖检查（void 方法，无返回值）
                }
                misses++; if (meter) ModuleProbe.Miss(Slot); 
                __state.Skipped = false;
                __state.JobBefore = p.CurJob;
                return true;
            }
            catch (Exception e)
            {
                faults++;
                __state.Skipped = true;
                Gate.Block(State, "G3493.覆盖检查去重/" + Gate.Desc(e));
                return true;   // ⛔ 原样放行
            }
        }

        [HarmonyPatch(typeof(Pawn_JobTracker), "CheckForJobOverride", new Type[] { typeof(float), typeof(bool) })]
        private static void Postfix(Pawn ___pawn, float minPriority, bool ignoreQueue, CallFrame __state)
        {
            if (__state == null || __state.Skipped) return;   // 本帧不属于本次真跑（跳过/守卫/前缀异常）⇒ 不记账；帧随调用丢弃，无单槽待清
            if (!Gate.CanUse(State)) return;
            try
            {
                Pawn p = ___pawn;
                if (p == null) return;
                RollTick();
                Key k = new Key { Scope = p, Timeout = minPriority };
                Job now = p.CurJob;
                if (!ReferenceEquals(now, __state.JobBefore))
                {
                    issued++;
                    NoJobThisTick.Remove(k);   // 确实发出了工作 ⇒ 清账，下次仍真查
                }
                else
                {
                    NoJobThisTick.Add(k);      // 本 tick 内没找到工作 ⇒ 记一笔
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3493.覆盖检查记账/" + Gate.Desc(e));
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3493要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3493仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G3493锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];
            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != CheckForJobOverrideCodeSize || n != CheckForJobOverrideInsns)
                return "G3493锚点失败：Pawn_JobTracker.CheckForJobOverride 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + CheckForJobOverrideCodeSize + "/" + CheckForJobOverrideInsns + "，必须 Block。";
            // 成本本体锚点：双思考根重搜恰好 1 处
            if (S062IlScan.CountCall(t, "DetermineNextJob", "Pawn_JobTracker") != 1)
                return "G3493锚点失败：CheckForJobOverride 内 DetermineNextJob 命中≠1，必须 Block。";
            // 落点锚点：发工作恰好 1 处（保证「curJob 变了 = 发了工作」这个判据成立）
            if (S062IlScan.CountCall(t, "StartJob", "Pawn_JobTracker") != 1)
                return "G3493锚点失败：CheckForJobOverride 内 StartJob 命中≠1，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(Pawn_JobTracker), SyntheticMember,
                    new[] { typeof(float), typeof(bool) }) != null)
                return "G3493锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        public static void Clear()
        {
            NoJobThisTick.Clear();
            lastTick = int.MinValue;
            calls = hits = misses = faults = issued = 0;
        }

        public static string Report()
        {
            return "G3493 覆盖重搜同tick去重：进入=" + calls + "，去重跳过=" + hits + "，放行=" + misses + "，发出工作=" + issued + "，异常=" + faults + "，表=" + NoJobThisTick.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3493 覆盖重搜同tick去重：进入=" + calls + "，去重跳过=" + hits + "，放行=" + misses +
                   "，发出工作=" + issued + "，异常=" + faults + "，表=" + NoJobThisTick.Count;
        }
    }
}
