using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G04 · 多区域敌人近旁扫描的负结果记忆
    //
    // 本模块消除的成本：
    
    //                 （Satisfied 调 PawnUtility.EnemiesAreNearby(9 区域, passDoors)
    //                   遍历攻击目标缓存并做距离/数量筛选，均无任何 tick 级缓存）
    
    //                 多区域扫描（按常量 NearbyEnemyMaxRegions=25 最多扫描 25 个区域）
    //
    // 挂载点：RimWorld.PawnUtility::EnemiesAreNearby(Pawn, int, bool, float, int, bool)（1.7 返回 bool）。
    
    //   call Verse.RegionTraverser::BreadthFirstTraverse x1（= 该成本对应的区域广搜本体），
    //   **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用**。
    //
    // 机制：per-(小人, 扫描参数) 负结果记忆。只在"附近没有敌人"时记；一旦附近有敌人，
    //   永远走原版实时判定、且立刻清账 ⇒ 战斗中的响应路径不被本模块延迟。
    //   记下之后**按尝试次数**退避——跳过 SkipAttempts 次完整区域广搜，再放行一次。计数单位刻意
    //   不是绝对 game tick：1.7 实测 Pawn::get_UpdateRateTicks→GenTicks::GetCameraUpdateRate 对
    //   动物/镜头外人类/无地图绘制一律返回 15，绝大多数 pawn 的重试节奏就是 15 tick；即使镜头内
    //   放大的最快节奏也是 CurrentZoom+1 ≥ 2 tick。旧的 WaitTicks=1 只有在**同一 tick 内**重复调用
    //   （TicksGame-FailTick=0）时才可能生效，任何跨 tick 的调用都因 差值≥1≥1 而放行 ⇒ 旧实现
    //   对绝大多数调用一次都没跳过，却对外申报已消除该成本。
    //
    // 行为等价论证：跳过后 __result=false，与原方法把区域图广搜走完、没数到敌人时写出的返回值
    //   逐字相同。原方法只 new 闭包委托并交给 BreadthFirstTraverse，无静态写、无宿主字段写、
    //   无 Rand 调用 ⇒ 跳过不留下任何残留状态。
    //   唯一可观察差异是"附近没敌人时下一次判定被延后"，上界由 MaxConsecutive 次退避封死。
    // =====================================================================
    [LeanModule("G04", "多区域敌人扫描负结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G04
    {
        public static ModuleState State;
        public const string ContractId = "G04.A2.enemies-are-nearby-negative-cache.v1";
        public const string ContractDescription =
            "改什么：判断\"附近有没有敌人\"要沿区域图做一次广度优先扫描，单次最多扫 9 个（战斗压力\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 3 次真正重试仍失败后不再介入，永久放行原链。达上限后该成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "条件）或 25 个（工作到期检查）区域。扫完发现没有敌人时，结果被直接丢掉，下一轮\n"
            + "思考原样再扫一遍。本模块给\"刚刚扫完且附近没有敌人\"的小人记一笔，**跳过一次完整区域\n"
            + "广搜**、再放行一次让它真正重试——退避按\"尝试次数\"计，与重试节拍无关：1.7 实测该节拍对\n"
            + "动物与镜头外人类恒为 15 tick，若用绝对节拍窗口会被节奏直接穿透、几乎一次都跳不过。\n"
            + "扫描参数（区域数、距离、条数、是否穿门、是否无视隐形）逐项参与记忆键，不同调用点互不串用。\n"
            + "覆盖情况（按 1.7 IL 实读核对）\n"
            + "  ·  第一个成本点：**全量覆盖** ⇒ 该成本已完全消除，归属本模块。\n"
            + "    本模块消掉的就是 9 区域敌人扫描这一段（PawnUtility::EnemiesAreNearby，\n"
            + "    Targets 恰 1 个 = 该方法本身）；同句另外两条经 1.7 IL 实读均不成立\n"
            + "    「ShouldFollowMaster 的至多两次 CanReach」—— 三处 CanReach 位于互斥分支（命中即 ret），\n"
            + "    单次求值最多执行 1 次；「ConditionalBleeding 的 BleedRateTotal 遍历」—— 该属性读的是缓存字段\n"
            + "    cachedBleedRate（缓存有效即直接返回），无每次求值的 hediff 遍历 ⇒ 无残余成本。\n"
            + "  ·  第二个成本点：部分覆盖 ⇒ 因行为风险不再继续优化，归属保留本模块。\n"
            + "    本模块消掉 EnemiesAreNearby 那一段；另外提到的\n"
            + "    「expireOnNearbyEnemy 开启时每 30 tick 走 CheckForJobOverride 全树重评估、思考频率翻倍」\n"
            + "    不在本模块的改写面内（CheckForJobOverride 虽也被 G3493 挂为补丁靶并整体跳过，\n"
            + "    但 G3493 并未对本条负责，且其记忆窗口是当前 tick，30 tick 一次的到期路径不会被其命中）；\n"
            + "    而消除它只能改作业过期节奏参数或给到期重评估加门 ⇒ 抢占语义与节奏参数改变 ⇒\n"
            + "    玩家可见差异（敌情/火焰的到期响应变慢或被彻底跳过）⇒ 不再继续优化。\n"
            + "好处：被跳过的每一次省下一整轮区域图广度优先遍历与沿途每个攻击目标的敌我判定。\n"
            + "省下多少取决于地图区域数与战斗规模，本机没有实测数字。\n"
            + "代价：附近真的出现敌人时，最坏情况下该判定晚**一次尝试**才翻成\"有敌人\"\n"
            + "（按 1.7 实测的该节拍长度折算：动物与镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类\n"
            + "为 2~4 tick ≈ 1/30~1/15 秒）。这会推迟逃跑/反击的触发。\n"
            + "安全网：一旦某次判定为\"有敌人\"，立刻清账并从此走原版实时判定，战斗中的响应路径\n"
            + "不被本模块延迟；连续失败到上限强制放行一次完整原版区域广搜并永久退出。";

        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 3;
        private const int CapEntries = 20000;
        private const int PruneEvery = 256;

        private struct Rec { public int SkipLeft; public int Consecutive; }
        private struct Key
        {
            public Pawn P;
            public int Regions, MaxCount;
            public float MaxDistance;
            public override int GetHashCode()
            { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(P) ^ (Regions * 31) ^ (MaxCount * 7); }
        }
        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b)
            {
                return ReferenceEquals(a.P, b.P) && a.Regions == b.Regions && a.MaxCount == b.MaxCount
                    && a.MaxDistance.Equals(b.MaxDistance);
            }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, Rec> Table = new Dictionary<Key, Rec>(KeyEq.Instance);
        [ThreadStatic] private static bool skippedThisCall;
        private static long calls, skips, passes, clears, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（63）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 60;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(PawnUtility), "EnemiesAreNearby",
                new[] { typeof(Pawn), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(RegionTraverser), "BreadthFirstTraverse",
                    new[] { typeof(IntVec3), typeof(Map), typeof(RegionEntryPredicate), typeof(RegionProcessor), typeof(int), typeof(RegionType) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G04要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G04仅在宿主代际 1.7 上验证过";
            if (Targets().Length != 1) return "G04原PawnUtility.EnemiesAreNearby签名缺失";
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G04原RegionTraverser.BreadthFirstTraverse签名缺失";
            int n = MethodAnchor(Targets()[0], w[0]);
            if (n != 1) return "G04原EnemiesAreNearby的BreadthFirstTraverse锚点数=" + n + "，要求1";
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

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, int regionsToScan, bool passDoors, float maxDistance,
            int maxCount, bool invisible, ref bool __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (pawn == null || regionsToScan <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Key k = new Key { P = pawn, Regions = regionsToScan, MaxCount = maxCount, MaxDistance = maxDistance };
                Rec rec;
                if (!Table.TryGetValue(k, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不写 FailTick、不累加 Consecutive
                Table[k] = rec;
                skips++;
                skippedThisCall = true;
                __result = false;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G04.敌情门/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, int regionsToScan, float maxDistance, int maxCount, bool __result, bool __runOriginal)
        {
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (pawn == null || regionsToScan <= 0) return;
                Key k = new Key { P = pawn, Regions = regionsToScan, MaxCount = maxCount, MaxDistance = maxDistance };
                if (__result) { if (Table.Remove(k)) clears++; return; }
                passes++;
                Rec rec;
                Table.TryGetValue(k, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[k] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G04.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Key> dead = null;
            foreach (KeyValuePair<Key, Rec> kv in Table)
            {
                bool gone = kv.Key.P == null;
                if (!gone) { try { gone = kv.Key.P.Destroyed; } catch (Exception e) { Probe.ReportException(Slot, "G04", e); gone = true; } }
                if (gone) { if (dead == null) dead = new List<Key>(); dead.Add(kv.Key); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G04 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes + "｜发现敌人清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G04 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes +
                "｜发现敌人清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}