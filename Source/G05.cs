using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G05 · 安全温度区域广搜的负结果记忆（R1 批 B01 · 子维度 D2.1）
    //
    // 消除的成本：
    
    //                 但一旦触发（热浪/寒潮/火灾中的伤员），每次主树求值都执行
    //                 ClosestRegionWithinTemperatureRange 的 RegionTraverser 广搜，沿途每区域
    //                 TryGetAllowedCellInRegion 加温度判定；找不到合适房间时下轮思考原样重跑
    //                 整个 BFS
    //
    // 补丁目标：RimWorld.JobGiver_SeekSafeTemperature::ClosestRegionWithinTemperatureRange(
    //        IntVec3, Map, Pawn, FloatRange, TraverseParms, RegionType, float)（1.7 返回 Region）。
    
    //   call Verse.RegionTraverser::BreadthFirstTraverse x1（= 被点名的区域广搜本体），
    //   **方法体内不出现任何 Verse.Rand / System.Random / UnityEngine.Random 调用**。
    //
    // 机制：per-(小人, 地图) 负结果记忆。只在"没找到合适区域"时记；一旦找到区域，永远走原版
    //   实时广搜、且立刻清账 ⇒ 真正要避难时不被本模块延迟。记下之后**按尝试次数**退避——跳过
    //   SkipAttempts 次完整广搜，再放行一次。计数单位刻意不是绝对 game tick：1.7 实测
    //   Pawn::get_UpdateRateTicks→GenTicks::GetCameraUpdateRate 对动物/镜头外人类/无地图绘制一律返回 15，
    //   绝大多数 pawn 的重试节奏就是 15 tick ⇒ 旧的 WaitTicks=10 窗口恒被穿透（节拍 15 ≥ 10），
    //   旧实现在这些 pawn 上一次都没跳过，却曾被当作已消除该成本。
    //
    // 行为等价论证：跳过后 __result=null，与原方法把区域图广搜走完、foundReg 仍为 null 时
    
    //   写入，原方法返回后即成垃圾 ⇒ 跳过它不留下任何跨调用残留状态。
    //   唯一可观察差异是"没找到时下一次广搜被延后"，上界由 MaxConsecutive 次退避封死。
    // =====================================================================
    [LeanModule("G05", "安全温度区域广搜负结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G05
    {
        public static ModuleState State;
        public const string ContractId = "G05.A2.safe-temperature-region-negative-cache.v1";
        public const string ContractDescription =
            "改什么：小人身上有严重体温伤（热浪、寒潮、火灾里受的伤）时，游戏每次思考都沿区域图\n\n安全阀：本模块为三振退避形态——同一 pawn 连续 3 次真正重试仍失败后不再介入，永久放行原链。达上限后本条点名的成本**会复现**，这是为避免 RimLean 永久阻断找不到活的 pawn 的有意取舍，不是缺陷。"
            + "做一次广度优先搜索去找温度合适的房间，沿途每个区域还要逐格判定能不能站、是不是监狱格。\n"
            + "找不到合适房间时结果被丢掉，下一轮思考原样再搜一遍整张区域图。本模块给\"刚刚搜完、\n"
            + "且没找到合适房间\"的小人记一笔，**跳过一次完整广搜**、再放行一次让它真正重试——退避按\n"
            + "\"尝试次数\"计，与重试节拍无关：1.7 实测该节拍对动物与镜头外人类恒为 15 tick，旧的\n"
            + "10 tick 窗口会被节奏直接穿透、一次都跳不过（这正是旧实现从未生效的原因）。\n"
            + "对应问题：\"每次主树求值都执行 ClosestRegionWithinTemperatureRange 的\n"
            + "RegionTraverser 广搜…找不到合适房间时下轮思考原样重跑整个 BFS\"。\n"
            + "好处：被跳过的每一次省下一整轮区域图广度优先遍历与沿途的逐格温度/站位/监狱格判定。\n"
            + "省下多少取决于地图区域数与伤员数量，本机没有实测数字。\n"
            + "代价：合适房间真的出现时，小人最多晚**一次尝试**才开始转移（按 1.7 实测的该节拍长度折算\n"
            + "动物与镜头外人类为 15 tick ≈ 1/4 秒，镜头内放大的人类为 2~4 tick ≈ 1/30~1/15 秒）。\n"
            + "安全网：一旦某次搜到区域，立刻清账并从此走原版实时广搜，避难路径不被本模块延迟；\n"
            + "记忆键含地图，跨地图不串用；连续失败到上限强制放行一次完整原版广搜并永久退出。";

        public const int SkipAttempts = 1;
        public const int MaxConsecutive = 3;
        private const int CapEntries = 8000;
        private const int PruneEvery = 128;

        private struct Rec { public int SkipLeft; public int Consecutive; }
        private struct Key
        {
            public Pawn P; public Map M;
            public override int GetHashCode()
            { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(P) ^ (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(M) << 1); }
        }
        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b) { return ReferenceEquals(a.P, b.P) && ReferenceEquals(a.M, b.M); }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, Rec> Table = new Dictionary<Key, Rec>(KeyEq.Instance);
        [ThreadStatic] private static bool skippedThisCall;
        private static long calls, skips, passes, clears, faults;
        // 探针槽位：Slot = 模块清单行号（64）；记录位置见本模块的补丁决策方法（Entered=门控前入口 / Fallback=门控未启用而放行原方法 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 61;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(JobGiver_SeekSafeTemperature), "ClosestRegionWithinTemperatureRange",
                new[] { typeof(IntVec3), typeof(Map), typeof(Pawn), typeof(FloatRange), typeof(TraverseParms), typeof(RegionType), typeof(float) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                // ⚠ 1.7 重载实测：本方法调的是**Region 首位**的那个
                //   BreadthFirstTraverse(Region, RegionEntryPredicate, RegionProcessor, int, RegionType)，
                //   不是 IntVec3 首位的那一个；用错重载会让锚点数恒为 0、Validate 判为不通过。
                AccessTools.Method(typeof(RegionTraverser), "BreadthFirstTraverse",
                    new[] { typeof(Region), typeof(RegionEntryPredicate), typeof(RegionProcessor), typeof(int), typeof(RegionType) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G05要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G05仅在宿主代际 1.7 上验证过";
            if (Targets().Length != 1) return "G05原ClosestRegionWithinTemperatureRange签名缺失";
            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G05原RegionTraverser.BreadthFirstTraverse签名缺失";
            int n = MethodAnchor(Targets()[0], w[0]);
            if (n != 1) return "G05原ClosestRegionWithinTemperatureRange的BreadthFirstTraverse锚点数=" + n + "，要求1";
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
        private static bool Prefix(IntVec3 root, Map map, Pawn pawn, FloatRange tempRange,
            TraverseParms traverseParms, RegionType traversableRegionTypes, float maxRadius,
            ref Region __result)
        {
            skippedThisCall = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (pawn == null || map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Key k = new Key { P = pawn, M = map };
                Rec rec;
                if (!Table.TryGetValue(k, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 缓冲已用完 ⇒ 放行一次，让它真正重试
                rec.SkipLeft = rec.SkipLeft - 1;                 // 只扣计数：不写 FailTick、不累加 Consecutive
                Table[k] = rec;
                skips++;
                skippedThisCall = true;
                __result = null;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++;
                skippedThisCall = false;   // 异常路径不放行原方法之外的任何伪结果，交还原版判定
                Gate.Block(State, "G05.避难区域门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, Map map, Region __result, bool __runOriginal)
        {
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (pawn == null || map == null) return;
                Key k = new Key { P = pawn, M = map };
                if (__result != null) { if (Table.Remove(k)) clears++; return; }
                passes++;
                Rec rec;
                Table.TryGetValue(k, out rec);
                rec.SkipLeft = SkipAttempts;                    // 按尝试次数重新武装退避
                rec.Consecutive = rec.Consecutive + 1;
                if (Table.Count >= CapEntries) Table.Clear();
                Table[k] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G05.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Key> dead = null;
            foreach (KeyValuePair<Key, Rec> kv in Table)
            {
                bool gone = kv.Key.P == null || kv.Key.M == null;
                if (!gone) { try { gone = kv.Key.P.Destroyed; } catch (Exception e) { Probe.ReportException(Slot, "G05", e); gone = true; } }
                if (gone) { if (dead == null) dead = new List<Key>(); dead.Add(kv.Key); }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); }

        public static string Report()
        {
            return "G05 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes + "｜找到区域清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G05 进入=" + calls + "｜跳过=" + skips + "｜原链放行并记账=" + passes +
                "｜找到区域清账=" + clears + "｜表=" + Table.Count + "｜故障=" + faults;
        }
    }
}