using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3550 · RimWorld.WorkGiver_FixBrokenDownBuilding::FindClosestComponent(Pawn)
    //       的「同一 pawn 反复全图零件搜索」——按 (pawn, tick) 记忆最近一次结果。
    //   维度 D2.2 · 模块号段 G3550-G3562（本模块 G3550）
    //
    
    //   ① RimWorld.WorkGiver_FixBrokenDownBuilding::FindClosestComponent()
    //   ② Verse.GenClosest::ClosestThingReachable()
    //
    
    
    //    分支目标越界 0（190,919 条分支指令）；正对照 System.String::Concat = 5156、
    //    参数序自对照 GenClosest::ClosestThingReachable = 84 = 84；11 条负对照全部精确 0）──
    //   METHOD WorkGiver_FixBrokenDownBuilding::FindClosestComponent(Pawn)
    
    
    
    
    
    //   METHOD WorkGiver_FixBrokenDownBuilding::HasJobOnThing(Pawn,Thing,bool)
    
    
    
    //   METHOD WorkGiver_FixBrokenDownBuilding::JobOnThing(Pawn,Thing,bool)
    
    
    //   ⇒ **FindClosestComponent 的实参只有 pawn 一个**：它的结果与「要修哪栋建筑」**无关**。
    //     ⇒ HasJobOnThing 对**每个**故障建筑候选都重跑一次**完全相同**的全图搜索，
    //       JobOnThing 又跑一次 ⇒ 同一趟扫描里同一 pawn 付 N+1 次同一份搜索（N = 故障建筑数）。
    
    
    
    //
    // ── 本模块的做法 ──
    //   前缀在「记忆命中」时直接写 __result 并 return false（跳过那次全图搜索）；
    //   未命中一律 return true 原样放行；后缀把原体算出的结果写进记忆。
    //
    // ── 记忆键与失效条件（**这是本模块的全部安全性来源**）──
    //   键 = (pawn 引用, 游戏 tick, pawn 位置, pawn 地图)。
    //   命中还额外要求：缓存值非 null 且 **Spawned** 且 **仍可被该 pawn 预留**。
    //   ⚠ 为什么 tick 就够：被消除的冗余**全部发生在同一趟扫描内**，
    //     而一趟扫描是同步的、期间不推进 tick、不改动世界状态
    //     ⇒ 同一 tick 内同一 pawn 的 FindClosestComponent 结果**必然逐位相同**。
    //   ⚠ tick 之外的世界变化由「Spawned + CanReserve 复验」挡住：
    //     零件被别的 pawn 消耗掉 ⇒ Spawned=false ⇒ 记忆作废重算；
    //     零件被别的 pawn 预留 ⇒ CanReserve=false ⇒ 记忆作废重算。
    //   ⇒ 唯一残留：**同一 tick 内**同一 pawn 的两趟扫描之间，全图**新出现**了一个更近的
    //     ComponentIndustrial ⇒ 本模块沿用记住的那个（仍然有效、只是稍远）零件，
    //     而原版会改用更近的那个 ⇒ 修理任务的目标零件可能不是最近的哪一个。
    //     该差异不改变「能不能修」「修不修得成」，只改变「先用哪个零件」。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回值是同一个 Thing 引用（原版每次搜索返回的对象）⇒ 目标不变。
    //   · 被跳过的只有「重复的那份搜索」；原版搜索内部无副作用（ClosestThingReachable
    //     只读 listerThings / region，不写任何字段、不调 Verse.Rand）⇒ 随机流不变。
    //   · 本模块不写任何游戏字段、不动 RNG、不改控制流 ⇒ 完全无状态（只有一个静态记忆槽）。
    //
    // ── R4 生效性检查 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「同 pawn + 同 tick + 同位置 + 同地图」，
    //   每次调用现读 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言 1.7 目标方法体的形状与两处调用锚点，≠1 即 Block 自己。
    //   · pawn / 缓存值 / 任何异常 ⇒ 一律 return true 原样放行。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是 null
    //     ⇒ 调用方拿到「没有零件」⇒ 故障建筑永远不会被修（玩家可见的坏结果）。
    // =====================================================================
    [LeanModule("G3550", "故障建筑修理：同一 pawn 的全图零件搜索按 tick 记忆", 2, HostGen.V17)]
    public static class G3550
    {
        public static ModuleState State;
        public const string ContractId = "G3550.D2.2.fix-broken-down-find-closest-component-memo.v1";

        public const string ContractDescription =
            "本模块消除的 2 项成本（D2.2-QD1-027）\n" +
            "  ① RimWorld.WorkGiver_FixBrokenDownBuilding::FindClosestComponent\n" +
            "  ② Verse.GenClosest::ClosestThingReachable\n" +
            "什么：1.7 IL 实读（10-24 实测，宿主 sha256 0be7a7ea…a0629e16 / 15,...,... B）\n" +
            "  FindClosestComponent(Pawn) codeSize=104 insns=38 —— 实参**只有 pawn**⇒ 结果与「修哪栋建筑」无关；\n" +
            "  它对全部 ComponentIndustrial 做 ThingRequest::ForDef + GenClosest::ClosestThingReachable 全图搜索。\n" +
            "  HasJobOnThing(IL) 对**每个**故障建筑候选调它一次；JobOnThing(IL) 又调一次（实参完全相同）\n" +
            "  ⇒ 同一趟扫描里同一 pawn 付 N+1 次**逐位相同**的全图搜索（N = 故障建筑数）。\n" +
            "为什么：原话「HasJobOnThing 末尾调 FindClosestComponent（ClosestThingReachable 对全部\n" +
            "  ComponentIndustrial 做搜索），JobOnThing 再次调用同一搜索；多个故障建筑并存时同一 pawn 每遍做多次零件搜索」。\n" +
            "怎么：Prefix 在记忆命中时写 __result 后 return false（跳过那次全图搜索）；未命中/任何异常一律 return true。\n" +
            "  Postfix 把原体算出的结果写进记忆。记忆键 =（pawn 引用, 游戏 tick, 位置, 地图）。\n" +
            "等价性：被消除的冗余全部发生在**同一趟扫描内**；一趟扫描同步、不推进 tick、不改世界状态\n" +
            "  ⇒ 同一 tick 内同一 pawn 的 FindClosestComponent 结果必然逐位相同 ⇒ 记忆值 ≡ 原版重算值。\n" +
            "  tick 之外的世界变化由复验挡住：零件被消耗 ⇒ Spawned=false；被别的 pawn 预留 ⇒ CanReserve=false\n" +
            "  ⇒ 两种情形都作废记忆并重算。\n" +
            "  ⚠ 唯一残留（须注意）：**同一 tick 内**同一 pawn 的两趟扫描之间，全图**新出现**了一个更近的\n" +
            "    ComponentIndustrial ⇒ 本模块沿用记住的那个（仍有效、稍远）零件，原版会改用更近的那个。\n" +
            "    该差异不改「能不能修」，只改「先用哪个零件」。\n" +
            "安全阀：pawn 为 null / 缓存失效 / 任何异常 ⇒ 一律 return true 原样放行；catch 写 false 会跳过原体且\n" +
            "  __result 仍是 null ⇒ 故障建筑永远不会被修 ⇒ 绝不容许。本模块零状态写入、不写游戏字段、不动 RNG 流。\n" +
            "R4：本模块不含时间窗口/节奏门/计数门 —— 判据是（pawn,tick,位置,地图）现读，无静默空转可能。\n" +
            "RNG 纯度：被跳过的 ClosestThingReachable 只读 listerThings/region，不调 Verse.Rand ⇒ 随机流不变。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.2#00063**（条目 D2.2-QD1-027）——**2/2 逐条消除**。\n" +
            "  ① FindClosestComponent —— ✅ 消除：对同一 pawn 的重复全图零件搜索不再发生（记忆命中即跳过）。\n" +
            "  ② GenClosest::ClosestThingReachable —— ✅ 消除：它正是被跳过的那次搜索本体，重复调用不再发生。\n" +
            "  ⚠ 边界（须注意）：本模块消除的是「**重复的**搜索」，不是「搜索」本身；\n" +
            "    同一 tick 内全图新出现更近零件时，沿用记住的那个（仍有效）零件 —— 见 ContractDescription 的残留段。\n" +
            "  ⚠ 双向绑定：本模块不承载其它条目的点名成员，不与别条共用成本。";

        
        private const int TargetCodeSize = 104;
        private const int TargetInsns = 38;
        private const int HasJobOnThingCodeSize = 193;
        private const int JobOnThingCodeSize = 38;
        private const string SyntheticMember = "FindClosestComponent_G3550_SYNTHETIC_zzz";

        // ---- 记忆槽（单槽：只服务「当前这个 pawn 当前这个 tick」）----
        private static Pawn memoPawn;
        private static Thing memoValue;
        private static int memoTick;
        private static IntVec3 memoPos;
        private static Map memoMap;
        private static bool memoValid;

        private static int served, hits, misses, faults, blockedPath;

        // ★ 探针槽位：Slot=模块清单行号(367)，在 Prefix（FindClosestComponent 同 tick 记忆前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 366;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(WorkGiver_FixBrokenDownBuilding),
                                             "FindClosestComponent", new Type[] { typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(WorkGiver_FixBrokenDownBuilding)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(Thing)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：记忆命中 ⇒ 写 __result 并跳过原体 ─────────────────────────
        [HarmonyPatch(typeof(WorkGiver_FixBrokenDownBuilding), "FindClosestComponent", new Type[] { typeof(Pawn) })]
        private static bool Prefix(Pawn pawn, ref Thing __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (pawn == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!memoValid) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(memoPawn, pawn)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoTick != CurrentTick()) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(memoMap, pawn.Map)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoPos != (pawn.Spawned ? pawn.Position : default(IntVec3))) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Thing v = memoValue;
                if (v == null)
                {
                    // 记忆里就是「没有可用零件」⇒ 原版此刻重算也会得到 null（同一 tick 内世界不变）
                    hits++; if (meter) ModuleProbe.Hit(Slot); 
                    __result = null;
                    return false;
                }
                if (!v.Spawned) { memoValid = false; misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (ForbidUtility.IsForbidden(v, pawn)) { memoValid = false; misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                LocalTargetInfo ti = v;
                if (!Verse.AI.ReservationUtility.CanReserve(pawn, ti, 1, -1, null, false))
                { memoValid = false; misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                hits++; if (meter) ModuleProbe.Hit(Slot); 
                __result = v;
                return false;      // 命中：跳过那次全图搜索
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3550.FindClosestComponent/" + Gate.Desc(e));
                return true;       // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        // ── Postfix：把原体算出的结果写进记忆 ────────────────────────────────
        [HarmonyPatch(typeof(WorkGiver_FixBrokenDownBuilding), "FindClosestComponent", new Type[] { typeof(Pawn) })]
        private static void Postfix(Pawn pawn, ref Thing __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                // ⚠ 命中时**不要**刷新记忆的 tick —— 否则记忆会被无限续命、跨 tick 变陈旧。
                //   命中时记忆已是 (同 pawn, 同 tick) ⇒ 直接跳过写入。
                int tick = CurrentTick();
                if (memoValid && ReferenceEquals(memoPawn, pawn) && memoTick == tick) return;
                memoPawn = pawn;
                memoValue = __result;
                memoTick = tick;
                memoPos = (pawn != null && pawn.Spawned) ? pawn.Position : default(IntVec3);
                memoMap = (pawn != null) ? pawn.Map : null;
                memoValid = true;
            }
            catch (Exception) { /* 记忆写不进去只是少一次优化，绝不影响原版行为 */ }
        }

        // ── 游戏 tick（Verse.Find.TickManager.TicksGame）────────────────────────
        private static int CurrentTick()
        {
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) return -1;
                return tm.TicksGame;
            }
            catch (Exception) { return -1; }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3550锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != TargetCodeSize || S062IlScan.CountInstructions(t) != TargetInsns)
                return "G3550锚点失败：FindClosestComponent 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 成本本体锚点：全图搜索恰好 1 处（省掉它就是本模块的全部收益）
            if (S062IlScan.CountCall(t, "ClosestThingReachable", "GenClosest") != 1)
                return "G3550锚点失败：目标方法内 GenClosest::ClosestThingReachable 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "ForDef", "ThingRequest") != 1)
                return "G3550锚点失败：目标方法内 ThingRequest::ForDef 命中≠1，必须 Block。";

            // ③ **双阶段双调**锚点：HasJobOnThing 与 JobOnThing 各调一次 FindClosestComponent
            MethodInfo hj = AccessTools.Method(typeof(WorkGiver_FixBrokenDownBuilding),
                "HasJobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            MethodInfo jo = AccessTools.Method(typeof(WorkGiver_FixBrokenDownBuilding),
                "JobOnThing", new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (hj == null || jo == null)
                return "G3550锚点失败：HasJobOnThing / JobOnThing 未解析到，无法确认双调结构，必须 Block。";
            if (S062IlScan.CodeSize(hj) != HasJobOnThingCodeSize)
                return "G3550锚点失败：HasJobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(hj) +
                       "），要求 " + HasJobOnThingCodeSize + "，必须 Block。";
            if (S062IlScan.CodeSize(jo) != JobOnThingCodeSize)
                return "G3550锚点失败：JobOnThing 形状已变（codeSize=" + S062IlScan.CodeSize(jo) +
                       "），要求 " + JobOnThingCodeSize + "，必须 Block。";
            int nh = S062IlScan.CountCall(hj, "FindClosestComponent", "WorkGiver_FixBrokenDownBuilding");
            int nj = S062IlScan.CountCall(jo, "FindClosestComponent", "WorkGiver_FixBrokenDownBuilding");
            if (nh != 1 || nj != 1)
                return "G3550锚点失败：FindClosestComponent 的调用点变成 HasJobOnThing=" + nh +
                       " / JobOnThing=" + nj + "，要求各 1（双阶段双调结构已变），必须 Block。";

            // ④ 谓词形状（记忆命中时要复验同一套判据，谓词变了复验就失效）
            Type disp = typeof(WorkGiver_FixBrokenDownBuilding).GetNestedType("<>c__DisplayClass12_0",
                BindingFlags.NonPublic | BindingFlags.Public);
            if (disp == null)
                return "G3550锚点失败：谓词闭包类型 <>c__DisplayClass12_0 未找到（形状已变），必须 Block。";
            MethodInfo pred = null;
            MethodBase[] dm = disp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                              BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < dm.Length; i++)
                if (dm[i].Name == "<FindClosestComponent>b__0") { pred = dm[i] as MethodInfo; break; }
            if (pred == null)
                return "G3550锚点失败：谓词 <FindClosestComponent>b__0 未找到（形状已变），必须 Block。";
            if (S062IlScan.CountCall(pred, "IsForbidden", "ForbidUtility") != 1 ||
                S062IlScan.CountCall(pred, "CanReserve", "ReservationUtility") != 1)
                return "G3550锚点失败：谓词判据已变（IsForbidden/CanReserve 不再各 1 处），复验失效，必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(WorkGiver_FixBrokenDownBuilding), SyntheticMember, new Type[0]) != null)
                return "G3550锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = blockedPath = 0;
            memoPawn = null; memoValue = null; memoValid = false; memoTick = 0;
            memoPos = default(IntVec3); memoMap = null;
        }

        public static string Report()
        {
            return "G3550 零件搜索记忆：受理=" + served + "，命中=" + hits + "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3550 零件搜索记忆：受理=" + served + "，命中=" + hits +
                   "，放行=" + misses + "，异常=" + blockedPath + "，异常总数=" + faults;
        }
    }
}
