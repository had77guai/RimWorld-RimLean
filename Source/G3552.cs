using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3552 · RimWorld.WorkGiver_Warden_DeliverHemogen::JobOnThing(Pawn,Thing,bool)
    //       的「同一 (pawn, 囚犯) 重复 HemogenPack 全图搜索」——单次消费记忆。
    //   维度 D2.2 · 模块号段 G3550-G3562（本模块 G3552）
    //
    
    //   ① Verse.GenClosest::ClosestThingReachable()
    //
    
    
    //    分支目标越界 0；正对照 String::Concat = 5156、参数序自对照 84 = 84；11 条负对照全 0）──
    //   ⚠ **1.7 的真实形态与条目描述不同，必须按 IL 走**：
    //   `RimWorld.WorkGiver_Warden_DeliverHemogen` 在 1.7 上**只有 3 个方法**
    //   （JobOnThing / HemogenPackAlreadyAvailableFor / .ctor）——**它没有覆写 HasJobOnThing**。
    //   ⇒ 条目里写的「该 workgiver 的 HasJobOnThing … 做一次完整 ClosestThingReachable」在 1.7 上
    //     落在**基类** `Verse.AI.WorkGiver_Scanner::HasJobOnThing` 身上：基类实现只有一条
    
    //   ⇒ 而 `RimWorld.JobGiver_Work` 在候选校验通过后**再调一次** `WorkGiver_Scanner::JobOnThing`
    
    
    
    
    
    
    
    
    //     !IsForbidden(t,pawn) && CanReserve(pawn,(LocalTargetInfo)t,1,-1,null,false)
    //     && RegionAndRoomQuery.GetRoom(t) != RegionAndRoomQuery.GetRoom(prisoner)
    //
    // ── 本模块的做法：单次消费（consume-once）记忆 ──
    //   Prefix：记忆里若正好是同一 (pawn, 囚犯) 且未消费 ⇒ 写 __result（同一个 Job 实例）后 return false，
    //           并把该条记忆标为「已消费」。
    //   Postfix：原体跑完 ⇒ 把产出的 Job 写进记忆并置为「未消费」。
    //   ⇒ 一次写入最多被读一次 ⇒ **读紧跟在写之后**（同一次取任务流内）。
    //
    // ── 等价性论证 ──
    //   原版序列（同一次取任务流、同一个囚犯）：
    //     基类 HasJobOnThing → JobOnThing（第 1 次）⇒ 写（产出一个随后被丢弃的 Job）
    //     JobGiver_Work      → JobOnThing（第 2 次）⇒ 读（紧邻，中间无世界改动）
    //   ⇒ 读到的就是第 1 次产出的那一个 Job 实例，逐位相同（同一个 targetA/targetC、count=1）。
    //   ⚠ 第 1 次产出的 Job 在基类 HasJobOnThing 里只做「非 null」判定即被丢弃 ⇒ 复用它无害。
    //   ⚠ 其它囚犯各有自己的键 ⇒ 互不干扰；「已消费」保证下一趟扫描读不到 ⇒ 不会陈旧。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回同一个 Job 实例；作业目标（HemogenPack）、啃食位置（targetC）、count=1 全同。
    //   · 被跳过的只有重复的那次 ClosestThingReachable + SpotToChewStandingNear；
    //     二者都只读 listerThings / region，不写任何字段、不调 Verse.Rand ⇒ 随机流不变。
    //   · 本模块零状态写入（只有一个静态记忆槽）、不写游戏字段、不改控制流。
    //
    // ── 安全阀 ──
    //   · 任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 __result 为 null
    //     ⇒ 血原体永远送不到 ⇒ 囚犯血原体需求永不满足）。
    //   · Validate() 断言 1.7 目标方法体形状、谓词形状与**双调结构**（基类 HasJobOnThing → JobOnThing、
    //     JobGiver_Work → JobOnThing），任一不符即 Block 自己。
    // =====================================================================
    [LeanModule("G3552", "血原体投喂：同一囚犯的 HemogenPack 全图搜索只跑一次", 2, HostGen.V17)]
    public static class G3552
    {
        public static ModuleState State;
        public const string ContractId = "G3552.D2.2.hemogen-deliver-jobonthing-memo.v1";

        public const string ContractDescription =
            "本模块消除以下 1 项成本（D22-QD1-025）\n" +
            "  ① Verse.GenClosest::ClosestThingReachable\n" +
            "什么：1.7 IL 实读（10-24 实测，宿主 sha256 0be7a7ea…a0629e16 / 15,...,... B）。\n" +
            "  ⚠ **1.7 真实形态 ≠ 措辞**：WorkGiver_Warden_DeliverHemogen 在 1.7 只有 3 个方法，\n" +
            "  **没有覆写 HasJobOnThing** ⇒ 说的「HasJobOnThing 内嵌 ClosestThingReachable」在 1.7 落在\n" +
            "  基类 Verse.AI.WorkGiver_Scanner::HasJobOnThing（codeSize=13 insns=8，实现只有「callvirt JobOnThing\n" +
            "  → 判非 null」）；而 RimWorld.JobGiver_Work 在候选校验通过后**再调一次** JobOnThing\n" +
            "  （TryIssueJobPackage IL callvirt）⇒ 同一次取任务流里 JobOnThing 被调两次。\n" +
            "  JobOnThing(codeSize=... insns=...) 内部 IL 调 GenClosest::ClosestThingReachable（HemogenPack，\n" +
            "  区域 BFS + 全局兜底），IL 调 RCellFinder::SpotToChewStandingNear，产出 job.count=1 的 Job。\n" +
            "为什么：原话「HasJobOnThing 在通过各项前置判定后对 HemogenPack 做一次完整 ClosestThingReachable\n" +
            "  ……胜者 JobOnThing 又做一次同样的搜索取实物……是 scanner 候选校验内再嵌套全图搜索的反面样例」。\n" +
            "  ⇒ 1.7 上这个「嵌套」以**基类委托 + JobGiver_Work 再调一次**的形态成立，成本本体完全一致。\n" +
            "怎么：Prefix 在「同一 (pawn,囚犯) 且记忆未消费」时写 __result 后 return false（跳过那次全图搜索），\n" +
            "  并把该条记忆标为已消费；Postfix 把原体产出的 Job 写进记忆并置为未消费。\n" +
            "等价性：原版「写（基类 HasJobOnThing → JobOnThing 第 1 次）→ 读（JobGiver_Work → JobOnThing 第 2 次）」\n" +
            "  在同一次取任务流内**紧邻**，中间无世界改动 ⇒ 读到的就是第 1 次产出的那一个 Job 实例，逐位相同；\n" +
            "  第 1 次产出的 Job 在基类里只做非 null 判定即被丢弃 ⇒ 复用它无害；\n" +
            "  其它囚犯各有自己的键 ⇒ 互不干扰；「已消费」保证下一趟扫描读不到 ⇒ 不会陈旧。\n" +
            "安全阀：任何异常 ⇒ return true 原样放行（catch 写 false 会跳过原体且 __result 为 null\n" +
            "  ⇒ 血原体永远送不到）。本模块零状态写入、不写游戏字段、不动 RNG 流。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是（pawn,囚犯）键相等，无静默空转可能。\n" +
            "RNG 纯度：被跳过的 ClosestThingReachable / SpotToChewStandingNear 只读 listerThings/region\n" +
            "  ⇒ 不调 Verse.Rand ⇒ 改变调用次数不改变全局随机流。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00059**（条目 D2.2-QD1-025）——**1/1 消除**。\n" +
            "  ① Verse.GenClosest::ClosestThingReachable —— ✅ 消除：它正是被跳过的那次「区域 BFS + 全局兜底」\n" +
            "     全图 HemogenPack 搜索本体；同一次取任务流里的第二次调用不再发生。\n" +
            "  ⚠ 边界（须注意）：本模块消除的是**重复的那次**搜索，不是搜索本身；\n" +
            "    每个候选囚犯仍各要跑一次搜索（囚犯不同 ⇒ 房间约束与目标都不同 ⇒ 不能共享）。\n" +
            "  ⚠ 与条目措辞的差异（已在合同正文写明）：1.7 上该 workgiver **没有**自己的 HasJobOnThing，\n" +
            "    条目描述的「HasJobOnThing 内嵌搜索」在 1.7 由基类 WorkGiver_Scanner::HasJobOnThing 承担 ——\n" +
                        "  · **D2.2#00059（条目 D2.2-QD1-025）—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "    **成本本体（ClosestThingReachable）与重复次数都一致**，故按 IL 证据记为已修复，不因名字不符而改判。";

        // ---- 1.7 实测指纹 ----
        private const int TargetCodeSize = 336;
        private const int TargetInsns = 130;
        private const int BaseHasJobOnThingCodeSize = 13;
        private const int JobGiverWorkTryIssueCodeSize = 2318;
        private const string SyntheticMember = "JobOnThing_G3552_SYNTHETIC_zzz";

        // ---- 记忆槽（单槽，单次消费）----
        private static Pawn memoPawn;
        private static Thing memoPrisoner;
        private static Verse.AI.Job memoJob;
        private static bool memoForced;
        private static bool memoArmed;
        private static bool prefixHit;

        private static int served, hits, misses, faults, blockedPath;

        // ★ 探针槽位：Slot=模块清单行号(369)，在 Prefix（JobOnThing 单次消费记忆前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 368;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(WorkGiver_Warden_DeliverHemogen),
                                             "JobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(WorkGiver_Warden_DeliverHemogen)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(Verse.AI.Job)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(Pawn) ||
                ps[1].ParameterType != typeof(Thing) || ps[2].ParameterType != typeof(bool))
                return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：记忆命中 ⇒ 写 __result 并跳过原体 ─────────────────────────
        [HarmonyPatch(typeof(WorkGiver_Warden_DeliverHemogen), "JobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) })]
        private static bool Prefix(Pawn pawn, Thing t, bool forced, ref Verse.AI.Job __result)
        {
            prefixHit = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null || t == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!memoArmed) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(memoPawn, pawn) || !ReferenceEquals(memoPrisoner, t) || memoForced != forced)
                { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                memoArmed = false;        // 单次消费：读一次即失效
                prefixHit = true;         // 告诉 Postfix「本次是命中，别再写回」
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                __result = memoJob;
                return false;             // 命中：跳过那次全图 HemogenPack 搜索
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3552.JobOnThing/" + Gate.Desc(e));
                return true;              // ⛔ 原样放行
            }
        }

        // ── Postfix：把原体产出的 Job 写进记忆 ────────────────────────────────
        [HarmonyPatch(typeof(WorkGiver_Warden_DeliverHemogen), "JobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) })]
        private static void Postfix(Pawn pawn, Thing t, bool forced, ref Verse.AI.Job __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (prefixHit) { prefixHit = false; return; }   // 命中：保持「已消费」态
                memoPawn = pawn; memoPrisoner = t; memoJob = __result; memoForced = forced; memoArmed = true;
            }
            catch (Exception e)
            {
                
                // 改为与 Prefix 异常路同一处理（faults++、blockedPath++、Gate.Block），并解除武装防半写入记忆被误读。
                faults++;
                blockedPath++;
                memoArmed = false;
                prefixHit = false;
                Gate.Block(State, "G3552.JobOnThing/" + Gate.Desc(e));
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3552锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3552锚点失败：JobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(t) +
                       " insns=" + S062IlScan.CountInstructions(t) + "），要求 " + TargetCodeSize + "/" +
                       TargetInsns + "，必须 Block。";

            // ② 成本本体锚点：全图 HemogenPack 搜索恰好 1 处
            if (S062IlScan.CountCall(t, "ClosestThingReachable", "GenClosest") != 1)
                return "G3552锚点失败：目标方法内 GenClosest::ClosestThingReachable 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "ForDef", "ThingRequest") != 1)
                return "G3552锚点失败：目标方法内 ThingRequest::ForDef 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "SpotToChewStandingNear", "RCellFinder") != 1)
                return "G3552锚点失败：目标方法内 RCellFinder::SpotToChewStandingNear 命中≠1，必须 Block。";

            // ③ **双调结构**锚点 A：基类 HasJobOnThing 委派给 JobOnThing（第 1 次调用）
            MethodInfo baseH = AccessTools.Method(typeof(WorkGiver_Scanner),
                "HasJobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (baseH == null)
                return "G3552锚点失败：基类 WorkGiver_Scanner::HasJobOnThing 未解析到，必须 Block。";
            if (S062IlScan.CodeSize(baseH) != BaseHasJobOnThingCodeSize)
                return "G3552锚点失败：基类 HasJobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(baseH) +
                       "），要求 " + BaseHasJobOnThingCodeSize + "，必须 Block。";
            if (S062IlScan.CountCall(baseH, "JobOnThing", "WorkGiver_Scanner") != 1)
                return "G3552锚点失败：基类 HasJobOnThing 不再委派 JobOnThing（命中≠1），双调结构已变，必须 Block。";

            // ④ **双调结构**锚点 B：JobGiver_Work 在候选校验后再调一次 JobOnThing（第 2 次调用）
            MethodInfo jgw = AccessTools.Method(typeof(JobGiver_Work),
                "TryIssueJobPackage", new Type[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) });
            if (jgw == null)
                return "G3552锚点失败：JobGiver_Work::TryIssueJobPackage 未解析到，必须 Block。";
            if (S062IlScan.CodeSize(jgw) != JobGiverWorkTryIssueCodeSize)
                return "G3552锚点失败：JobGiver_Work::TryIssueJobPackage 形状已变（codeSize=" +
                       S062IlScan.CodeSize(jgw) + "），要求 " + JobGiverWorkTryIssueCodeSize + "，必须 Block。";
            if (S062IlScan.CountCall(jgw, "JobOnThing", "WorkGiver_Scanner") != 1)
                return "G3552锚点失败：JobGiver_Work::TryIssueJobPackage 内 WorkGiver_Scanner::JobOnThing 命中≠1，\n" +
                       "                    （第 2 次调用结构已变）必须 Block。";

            // ⑤ 该 workgiver 必须**没有**自己的 HasJobOnThing（1.7 实测形态）
            MethodInfo[] own = typeof(WorkGiver_Warden_DeliverHemogen).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < own.Length; i++)
                if (own[i].Name == "HasJobOnThing")
                    return "G3552锚点失败：WorkGiver_Warden_DeliverHemogen 现在自己覆写了 HasJobOnThing\n" +
                           "                    （1.7 实测形态已变，双调路径需重新推导），必须 Block。";

            // ⑥ 合成成员负对照
            if (AccessTools.Method(typeof(WorkGiver_Warden_DeliverHemogen), SyntheticMember, new Type[0]) != null)
                return "G3552锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            memoPawn = null; memoPrisoner = null; memoJob = null; memoArmed = false; prefixHit = false;
        }

        public static string Report()
        {
            return "G3552 血原体搜索记忆：受理=" + served + "，命中=" + hits + "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3552 血原体搜索记忆：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
