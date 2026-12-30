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
    // G09 · 评分回调内嵌全图最近物搜索的负结果记忆（R1 批 B01 · 子维度 D2.1）
    //
    // 消除的成本：
    
    //                 ClosestSupercharger→GenClosest.ClosestThingReachable（搜索半径 9999f，
    //                 带 TraverseParms 与局部函数校验器），且同一思考内可能被排序器重复调用多次，
    //                 把一次地图扫描放大成多次；GetPriority 本应是轻量纯查询，此模式是把重扫描
    //                 放进纯评分回调的反模式代表，**同族先例还有 JobGiver_GetAgeReversal 的
    //                 GetBiosculpterPod 查找** ⇒ 本模块两个同族面一起覆盖，避免只做一半。
    //
    // 挂载点（两个，挂载方式不同 —— 返回类型一个是 Verse.Thing、一个是 RimWorld.CompBiosculpterPod，
    //   同一个 HarmonyMethod 无法同时写两个 __result，故用显式 Install 各挂各的）：
    //   ① RimWorld.JobGiver_GetNeuralSupercharge::ClosestSupercharger(Pawn) → Thing
    //   ② RimWorld.JobGiver_GetAgeReversal::GetBiosculpterPod(Pawn)      → CompBiosculpterPod
    
    //   call Verse.GenClosest::ClosestThingReachable x1（= 被点名的全图最近物搜索本体），
    //   **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用**
    //   ⇒ 跳过它不移动随机数流。
    //
    // 机制：per-pawn 负结果记忆。两个 getter 都只在"找不到"时记；一旦找到，永远走原版实时搜索、
    //   且立刻清账 ⇒ 真正该去充电/去改造舱时不被本模块延迟。记下之后**按尝试次数**退避——跳过
    //   SkipAttempts 次完整搜索链，再放行一次。计数单位刻意不是绝对 game tick：1.7 实测
    //   Pawn::get_UpdateRateTicks→GenTicks::GetCameraUpdateRate 对动物/镜头外人类/无地图绘制一律返回 15，
    //   绝大多数 pawn 的重试节奏就是 15 tick ⇒ 旧的 WaitTicks=5 窗口只可能覆盖【同一 tick 内】排序器
    //   的重复调用（差值 0），跨 tick 的下一次调用必然 15 ≥ 5 而放行。
    //
    // 行为等价论证：跳过后 __result = null，与原方法把半径 9999 的全图最近物搜索走完、没找到
    //   任何目标时返回的值逐字相同。原方法只 new 局部闭包与委托并交给 ClosestThingReachable，
    //   无静态写、无宿主字段写、无 Rand 调用 ⇒ 跳过不留下任何跨调用残留状态。
    //   唯一可观察差异是"没找到时下一次搜索被延后"，上界由 MaxConsecutive 次退避封死。
    // =====================================================================
    [LeanModule("G09", "评分回调内全图搜索负结果记忆", 2, HostGen.V17)]
    public static class G09
    {
        public static ModuleState State;
        public const string ContractId = "G09.A2.priority-callback-search-negative-cache.v1";
        public const string ContractDescription =
            "改什么：两个工作项把\"全地图找最近的一个目标\"直接写进了优先级评分函数里——神经超充塔\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 3 次真正重试仍失败后不再介入，永久放行原链。达上限后本条点名的成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "与生物改造舱。评分本来应该是轻量纯查询，这里却每次评分都做一次半径覆盖全图的最近物\n"
            + "搜索，而同一个思考里排序器会把同一个评分函数反复调多次，把一次地图扫描放大成多次。\n"
            + "本模块给\"刚刚搜完整张地图、且没找到目标\"的小人记一笔，**跳过一次完整搜索链**、再放行\n"
            + "一次让它真正重试——退避按\"尝试次数\"计，与重试节拍无关：1.7 实测该节拍对动物与镜头外\n"
            + "人类恒为 15 tick，旧的 5 tick 窗口只覆盖得到同一 tick 内排序器的重复调用，跨 tick 的\n"
            + "下一次调用必然被节奏穿透（这正是旧实现几乎从未生效的原因）。\n"
            + "覆盖条目： —— \"取超充塔工作项的 GetPriority 直接调用全图最近物搜索（半径\n"
            + "9999），且同一思考内可能被排序器重复调用多次，把一次地图扫描放大成多次\"，以及同条点名的\n"
            + "同族面\"取改造舱工作项的改造舱查找\"。\n"
            + "好处：被跳过的每一次省下一整轮覆盖全图的最近物搜索与沿途校验（充能状态、可用性等）。\n"
            + "地图上根本没有对应建筑时收益最大——那种情况下每次都是空扫。\n"
            + "省下多少取决于需求排序器的重评分次数，本机没有实测数字。\n"
            + "代价：对应建筑真正建成时，小人最多晚**一次尝试**才开始过去（按 1.7 实测的该节拍长度折算\n"
            + "动物与镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类为 2~4 tick ≈ 1/30~1/15 秒）。\n"
            + "安全网：一旦某次搜到目标，立刻清账并从此走原版实时搜索，需求响应路径不被本模块延迟；\n"
            + "连续失败到上限强制放行一次完整原版全图搜索并永久退出。";

        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 3;
        private const int CapEntries = 8000;
        private const int PruneEvery = 128;

        private struct Rec { public int SkipLeft, Consecutive; }

        private static readonly Dictionary<Pawn, Rec> Table = new Dictionary<Pawn, Rec>(RefEq.Instance);
        [ThreadStatic] private static bool skippedProbe;
        [ThreadStatic] private static bool skippedPod;
        private static long calls, skips, passes, clears, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（68）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 65;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        private static MethodBase ProbeTarget()
        {
            return AccessTools.Method(typeof(JobGiver_GetNeuralSupercharge), "ClosestSupercharger", new[] { typeof(Pawn) });
        }
        private static MethodBase PodTarget()
        {
            return AccessTools.Method(typeof(JobGiver_GetAgeReversal), "GetBiosculpterPod", new[] { typeof(Pawn) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = ProbeTarget(), b = PodTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(GenClosest), "ClosestThingReachable",
                    new[] { typeof(IntVec3), typeof(Map), typeof(ThingRequest), typeof(PathEndMode), typeof(TraverseParms),
                            typeof(float), typeof(Predicate<Thing>), typeof(IEnumerable<Thing>), typeof(int), typeof(int),
                            typeof(bool), typeof(RegionType), typeof(bool), typeof(bool) }),
            };
        }

        public static void Install(Harmony harmony)
        {
            harmony.Patch(ProbeTarget(),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G09), nameof(PrefixSupercharger))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G09), nameof(PostfixSupercharger))));
            harmony.Patch(PodTarget(),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G09), nameof(PrefixPod))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G09), nameof(PostfixPod))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G09要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G09仅在宿主代际 1.7 上验证过";
            MethodBase a = ProbeTarget(), b = PodTarget();
            if (a == null) return "G09原JobGiver_GetNeuralSupercharge.ClosestSupercharger签名缺失";
            if (b == null) return "G09原JobGiver_GetAgeReversal.GetBiosculpterPod签名缺失";
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G09原GenClosest.ClosestThingReachable签名缺失";
            int n = MethodAnchor(a, w[0]);
            if (n != 1) return "G09原ClosestSupercharger的ClosestThingReachable锚点数=" + n + "，要求1";
            return null;
        }

        internal static int MethodAnchor(MethodBase host, MethodBase callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        private static bool Skip(Pawn p, ref bool flag)
        {
            flag = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return false; }
            try
            {
                calls++;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                Rec rec;
                if (!Table.TryGetValue(p, out rec)) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return false; }             // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不写 FailTick、不累加 Consecutive
                Table[p] = rec;
                skips++;
                flag = true;
                if (meter) ModuleProbe.Hit(Slot); return true;
            }
            catch (Exception e) { faults++; flag = true; Gate.Block(State, "G09.全图搜索门/" + Gate.Desc(e)); return true; }
        }

        private static void Record(Pawn p, bool wasSkipped, bool found)
        {
            if (wasSkipped) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (p == null) return;
                if (found) { if (Table.Remove(p)) clears++; return; }
                passes++;
                Rec rec;
                Table.TryGetValue(p, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[p] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G09.记账/" + Gate.Desc(e)); }
        }

        private static bool PrefixSupercharger(Pawn pawn, ref Thing __result)
        {
            bool s = Skip(pawn, ref skippedProbe);
            if (s) __result = null;
            return !s;
        }
        private static void PostfixSupercharger(Pawn pawn, Thing __result, bool __runOriginal)
        {
            bool was = skippedProbe; skippedProbe = false;
            if (!__runOriginal || was || !Gate.CanUse(State)) return;
            Record(pawn, was, __result != null);
        }

        private static bool PrefixPod(Pawn pawn, ref CompBiosculpterPod __result)
        {
            bool s = Skip(pawn, ref skippedPod);
            if (s) __result = null;
            return !s;
        }
        private static void PostfixPod(Pawn pawn, CompBiosculpterPod __result, bool __runOriginal)
        {
            bool was = skippedPod; skippedPod = false;
            if (!__runOriginal || was || !Gate.CanUse(State)) return;
            Record(pawn, was, __result != null);
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (Pawn p in Table.Keys)
            {
                bool gone = p == null || p.Destroyed;
                if (gone) { if (dead == null) dead = new List<Pawn>(); dead.Add(p); }
            }
            if (dead != null) for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G09 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes + "｜找到目标清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G09 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes +
                "｜找到目标清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}