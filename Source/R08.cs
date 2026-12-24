using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    // 设计依据：寻路请求集中在单 tick 涌入会抬高峰值；本模块把非紧急请求摊到相邻 tick。
    //
    
    //   PathFinder.PushRequest(PathRequest)                                ← 唯一入列口
    //   pathFinder.PushRequest(pathRequest)                               ← 全程序集唯一调用点
    //   PathFinder.curPathRequest                                        ← pather 持有字段（public）
    //   Pawn_PathFollower.StartPath(LocalTargetInfo, PathEndMode)         ← 玩家/任务直接命令入口
    //   Pawn_PathFollower.StopDead()                                      ← 丢弃待处理请求
    //   if (curPathRequest != null && curPathRequest.TryGetPath(out var outPath))
    
    //   PathRequest : IDisposable
    //   PathRequest.ClaimCalculatedPath()
    //   PathRequest.UpdateIncrementally(...)                              ← 数据源增量面（Watches 依赖审计）
    //
    // 设计要点：平均 CPU 节省理论上不为正（0 减 H） —— 这是**平峰工具**，不是提速工具。
    // 本模块把它做成两段：
    //   段一（默认）= 只计量，零延迟：统计 PushRequest 的到达分布与紧急占比，为候测出口提供数据。
    //   段二（DeferEnabled）= 在合格域内最多延后 2 个游戏 tick，deadline 到期强制执行，容量满旁路。
    [LeanModule("R08", "非紧急寻路请求预算", 2)]
    public static class R08
    {
        public static ModuleState State;
        public const string ContractId = "R08.A2.deferred-path-budget.v1";
        public const string ContractDescription = "改什么：把一部分非紧急的行走路径请求，从当前 tick 推迟到最多 2 个游戏 tick 之后再送入寻路队列；默认只记录不推迟。\n好处：把同一 tick 内涌入的寻路请求摊到相邻 tick，削掉尖峰，让帧时间更平。\n代价：这是平峰工具不是提速工具——平均 CPU 占用理论上不减少。开启推迟后，被推迟的小人到达目的地会晚至多 2 个游戏 tick，路径是在更晚的时刻算出来的，结果未必与不推迟时相同。\n安全：征召、精神状态、倒地、疼痛休克、战斗与医疗类工作、玩家直接下令的一律原时点处理；取不到请求对应的小人或紧急判定出错时按最保守处理、直接放行；推迟上限 2 tick 到期强制执行，暂存满 64 条则直接放行不堆积；已被取消的请求丢弃不计；关闭时把仍持有的请求立刻送回原调度，回送目标取自该请求入库时记录的所属寻路器实例，不取当前地图；读取取消或失败状态再次出错时保留记录与停用状态，不重复累加同一故障。";

        // 推迟上限（最多 2 个游戏 tick）
        public const int MaxDelayTicks = DeferralTiming.PathRequestDelayTicks;
        // 暂存容量上限（防堆积，满则旁路原路）
        public const int MaxHeld = 64;
        // 段二总开关：默认 false（只计量）。需要实测时由设置页/代码开启。
        public static bool DeferEnabled = false;

        private sealed class HeldRequest
        {
            public readonly PathFinder Owner;
            public readonly int AcceptedAt, Deadline;
            public bool Failed, DispatchStarted;
            public HeldRequest(PathFinder owner, int now)
            { Owner = owner; AcceptedAt = now; Deadline = now + MaxDelayTicks; }
        }
        // 请求归属在拦截时钉住；当前显示的地图不是请求所属地图。
        private static readonly Dictionary<PathRequest, HeldRequest> Held = new Dictionary<PathRequest, HeldRequest>();
        private static readonly List<PathRequest> Due = new List<PathRequest>();
        [ThreadStatic] private static PathRequest returningRequest;
        [ThreadStatic] private static PathFinder returningOwner;
        private static bool draining, clearRequested;
        private static long observed, emergency, deferred, released, bypassFull;
        private static long cancelledDropped, faults, deadlineForced, returnFaults;
        private static string lastReturnFailure = "";

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(PathFinder), "PushRequest", new[] { typeof(PathRequest) }),
                AccessTools.Method(typeof(PathFinder), "PathFinderTick")
            };
        }
        
        // 方法级目标注解——原形态下补丁方法零注解 → Harmony Patch() 静默零挂载（模块显示
        // 「运行中」实为空转）。方法级注解与 TargetMethods 互斥，不可同时使用。
        

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(PathFinder), "PushRequest", new[] { typeof(PathRequest) }),
                AccessTools.Method(typeof(PathFinder), "PathFinderTick"),
                AccessTools.Method(typeof(Pawn_PathFollower), "StartPath", new[] { typeof(LocalTargetInfo), typeof(PathEndMode) }),
                AccessTools.Method(typeof(Pawn_PathFollower), "StopDead")
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R08要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R08游戏二进制版本未认证";
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) return "R08原寻路入列口签名缺失序号" + i;
            MethodBase[] watch = Watches();
            for (int i = 0; i < watch.Length; i++)
                if (watch[i] == null) return "R08原依赖签名缺失序号" + i;
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量槽：Slot = 模块清单第 36 行（R08 在 ModuleProbe.Manifest[] 中的顺序位置）。
        //   两个执行路径 = 两个独立注解挂载体（PushRequest 前缀 / PathFinderTick 后缀）。
        private const int Slot = 36;

        private static bool TryTick(out int now)
        {
            now = 0;
            try
            {
                if (Verse.Current.Game == null || Find.TickManager == null) return false;
                now = Find.TickManager.TicksGame;
                return now >= 0;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R08", e); return false; }
        }

        // 紧急判定：基于 pawn 的实际状态，绝不能基于模块开关状态。
        // 依据：征召 Drafted、精神状态、倒地、玩家强制任务、战斗/医疗类 Job。
        private static bool IsUrgent(Pawn pawn)
        {
            if (pawn == null) return true;
            try
            {
                if (pawn.Drafted) return true;
                if (pawn.MentalState != null) return true;
                if (pawn.Downed) return true;
                if (pawn.health != null && pawn.health.InPainShock) return true;
                JobDef def = pawn.CurJobDef;
                if (def != null)
                {
                    if (def == JobDefOf.AttackMelee || def == JobDefOf.AttackStatic ||
                        def == JobDefOf.Flee || def == JobDefOf.FleeAndCower ||
                        def == JobDefOf.Wait_Combat || def == JobDefOf.BeatFire ||
                        def == JobDefOf.Rescue || def == JobDefOf.TendPatient ||
                        def == JobDefOf.FeedPatient || def == JobDefOf.ExtinguishSelf)
                        return true;
                }
                
                // 设计要求「FindPathNow 即取即用、玩家直接命令**均原时点处理**」。
                // 原实现只读 pawn 状态、不读"是否玩家命令" → 段二开启后，
                // 玩家对**未征召**小人的直接移动/工作命令仍可能被推迟最多 2 个游戏 tick。
                // 修法：官方自己的判据 Verse.AI.Job.playerForced（public bool；
                //       官方自身也用同一字段判定玩家强制）。
                // 玩家强制下令的 Job 一律视为紧急 → 原时点放行，不再进入延后预算。
                if (pawn.jobs != null && pawn.jobs.curJob != null && pawn.jobs.curJob.playerForced)
                    return true;
                
                // 故职责面不作为判据。其余判据（征召/精神/倒地/疼痛休克/战斗医疗 Job）已覆盖主要紧急面；
                // 且本方法任何异常都返回 true（按最保守处理），未覆盖的情形会原时点放行。
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "R08.紧急判定/" + Gate.Desc(e));
                return true; // 判定失败按最保守处理
            }
            return false;
        }

        // 补丁目标：Verse.PathFinder.PushRequest → 前缀 R08.PushRequestPrefix。
        [HarmonyPatch(typeof(PathFinder), "PushRequest", new[] { typeof(PathRequest) })]
        [HarmonyPrefix]
        public static bool PushRequestPrefix(PathFinder __instance, PathRequest request)
        {
            // 计量槽：Slot = 模块清单第 36 行（R08 在 ModuleProbe.Manifest[] 中的顺序位置）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 只让本次回送的同一请求、同一寻路器跳过再次暂存；否则到期回送会重新延期。
            if (request != null && ReferenceEquals(request, returningRequest) &&
                ReferenceEquals(__instance, returningOwner)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            try
            {
                observed++;
                if (request == null || __instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                HeldRequest pending;
                if (Held.TryGetValue(request, out pending))
                {
                    if (!ReferenceEquals(pending.Owner, __instance))
                    {
                        faults++;
                        Gate.Block(State, "R08.同一暂存请求出现不同寻路器");
                    }
                    if (meter) ModuleProbe.Miss(Slot);   // 已在暂存中 ⇒ 跳过重复暂存（原版原样）
                    return false; // 不复制请求、不刷新它的原截止时刻。
                }

                // 只计量或正在排空时不接收新的延后请求。
                if (!DeferEnabled || draining) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                Pawn pawn = null;
                try { pawn = request.pawn; } catch (Exception e) { Probe.ReportException(Slot, "R08", e); pawn = null; }
                if (IsUrgent(pawn)) { if (meter) ModuleProbe.Fallback(Slot); emergency++; return true; }

                if (Held.Count >= MaxHeld) { if (meter) ModuleProbe.Fallback(Slot); bypassFull++; return true; }
                int now;
                if (!TryTick(out now) || now > int.MaxValue - MaxDelayTicks || !Current(revision))
                { if (meter) ModuleProbe.Fallback(Slot); return true; }

                Held.Add(request, new HeldRequest(__instance, now));
                deferred++;
                if (meter) ModuleProbe.Hit(Slot);        // 真正入列延后 = 本模块的命中面
                return false;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R08.入列/" + Gate.Desc(e));
                return true;
            }
        }

        // 补丁目标：Verse.PathFinder.PathFinderTick → 后缀 R08.PathFinderTickPostfix。
        [HarmonyPatch(typeof(PathFinder), "PathFinderTick")]
        [HarmonyPostfix]
        public static void PathFinderTickPostfix(PathFinder __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (draining || __instance == null || !Gate.CanUse(State) || Held.Count == 0)
            { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);   // 持有表非空且本帧可推进 ⇒ 走排空
            int now;
            if (!TryTick(out now))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "R08.持有请求期间游戏时钟不可读");
                return;
            }
            Drain(__instance, now, false);
        }

        private static void ReturnFailed(HeldRequest pending, string reason)
        {
            pending.Failed = true;
            faults++; returnFaults++; lastReturnFailure = reason;
            Gate.Block(State, "R08.回送未闭合/" + reason);
        }

        // ⚠ **已知边界（登记在案；措辞与交叉引用计数已订正）**：
        //   普查数的是 **call site**，**读不到的方法体里的 call site 一个都数不到**
        //   （不是「数错」，是「看不见」）。
        //   本方法的体在本宿主下 `MethodBody.GetMethodBody()` 抛 ⇒ 普查记为 unreadable 并跳过。
        //   ⇒ **今天代价为零**：本方法体内 `ModuleProbe` **call site 恰好 0 个**
        //   （花括号配平定位 `:255-287`，逐行枚举实测）。
        //   ⇒ **但无任何不变量禁止**将来在这里插桩：若某槽**唯一**的插桩点落进本方法体，
        //     普查记 0 ⇒ `SelfCheckSlotCensus` **加载期**抛。
        //   ⇒ 本条**无法在普查里加检测**（体读不到就加不了），只能靠登记。
        //   同型登记见 `R03.cs` 的 `TickPrefix`（那处体内有 **6 个 call site** 因此对普查隐形；
        //   原文写「3 个调用点」数的是 3 **类**探针调用，与普查的计数方式不一致，已订正）。
        private static void ReturnHeld(PathRequest request, HeldRequest pending, bool deadline)
        {
            // 失败记录仍可在明确取消后释放，但外部接收状态未定的请求绝不自动重发。
            try
            {
                if (request.Cancelled)
                {
                    Held.Remove(request); cancelledDropped++;
                    return;
                }
            }
            catch (Exception e)
            {
                if (!pending.Failed) ReturnFailed(pending, "取消状态/" + Gate.Desc(e));
                return;
            }
            if (pending.Failed) return;
            if (pending.Owner == null) { ReturnFailed(pending, "原寻路器缺失"); return; }

            PathRequest previousRequest = returningRequest;
            PathFinder previousOwner = returningOwner;
            try
            {
                returningRequest = request; returningOwner = pending.Owner;
                pending.DispatchStarted = true;
                if (deadline) deadlineForced++;
                pending.Owner.PushRequest(request);
                // 回送正常返回后才删本方记录；不声称外部队列内的执行已完成。
                Held.Remove(request); released++;
            }
            catch (Exception e) { ReturnFailed(pending, "PushRequest/" + Gate.Desc(e)); }
            finally { returningRequest = previousRequest; returningOwner = previousOwner; }
        }

        private static void Drain(PathFinder owner, int now, bool all)
        {
            if (draining) { if (all) clearRequested = true; return; }
            draining = true;
            try
            {
                Due.Clear();
                foreach (KeyValuePair<PathRequest, HeldRequest> kv in Held)
                {
                    HeldRequest pending = kv.Value;
                    if (all || (ReferenceEquals(pending.Owner, owner) &&
                        (!DeferEnabled || now < pending.AcceptedAt || now >= pending.Deadline)))
                        Due.Add(kv.Key);
                }
                for (int i = 0; i < Due.Count; i++)
                {
                    PathRequest request = Due[i];
                    HeldRequest pending;
                    if (Held.TryGetValue(request, out pending))
                        ReturnHeld(request, pending, !all && now >= pending.Deadline);
                }
            }
            catch (Exception e)
            {
                faults++; returnFaults++; lastReturnFailure = "排空/" + Gate.Desc(e);
                Gate.Block(State, "R08.回送未闭合/" + lastReturnFailure);
                // 不清 Held：异常不是请求已取消或已成功回送的证据。
            }
            finally { Due.Clear(); draining = false; }
            if (clearRequested) { clearRequested = false; Clear(); }
        }

        public static void Clear()
        {
            // 无需当前地图：始终送回接受暂存时的原寻路器。失败项继续留痕，最多占 MaxHeld 个槽。
            Drain(null, 0, true);
        }

        public static string Diagnostics()
        {
            int failedHeld = 0, dispatchUnknown = 0;
            foreach (HeldRequest pending in Held.Values)
            {
                if (pending.Failed) failedHeld++;
                if (pending.Failed && pending.DispatchStarted) dispatchUnknown++;
            }
            return "R08 推迟=" + (DeferEnabled ? "开" : "关(只计量)") +
                "｜观察=" + observed + "｜紧急=" + emergency +
                "｜已推迟=" + deferred + "｜已回送返回=" + released +
                "｜取消丢弃=" + cancelledDropped + "｜到期强放=" + deadlineForced +
                "｜容量旁路=" + bypassFull + "｜持有=" + Held.Count +
                "｜故障滞留=" + failedHeld + "｜外部接收状态未定=" + dispatchUnknown +
                "｜回送故障=" + returnFaults + "｜故障=" + faults +
                "｜本段推迟上限=" + MaxDelayTicks + "｜两段附加等待声明上界=" + DeferralTiming.CombinedExtraDelayTicks +
                (lastReturnFailure.Length == 0 ? "" : "｜末次回送故障=" + lastReturnFailure);
        }

        public static string Report()
        {
            return "R08 观察=" + observed + "｜紧急=" + emergency + "｜已推迟=" + deferred + "｜已回送返回=" + released + "｜取消丢弃=" + cancelledDropped + "｜到期强放=" + deadlineForced + "｜容量旁路=" + bypassFull + "｜持有=" + Held.Count + "｜回送故障=" + returnFaults + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
