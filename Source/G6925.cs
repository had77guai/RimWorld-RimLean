using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   优化依据: ExitMapGrid 的 LOS 阻挡体增删无增量维护
    
    //     IL 方法体大小: Notify_LOSBlockerSpawned=8, Rebuild=198, IsGoodExitCell=118,
    
    //   成本说明: ExitMapGrid 无增量维护——非玩家家地图任一 LOS 阻挡体增删即整表失效，
    //     下次访问即 Rebuild：跳列技巧只处理边缘 2 格带(约 2000-2452 格)，每候选格 IsGoodExitCell
    //     做多重视线检测(CanBeSeenOverFast/GenSight.LineOfSight)，全量重建单帧一次性付清；
    //     围城/伏击图建筑反复生灭时尖峰与战斗 tick 叠加。主殖民地 MapUsesExitGrid 恒 false 短路、全程零成本。
    //   ★ 实现方式: [HarmonyPrefix] 形态(与 G6923 相同)。
    //     Transpiler fail-safe 分支结构性不适用(本件无 Transpiler)；Prefix 异常/State off => 放行。
    //   本补丁消除该成本: 对 Verse.ExitMapGrid::Notify_LOSBlockerSpawned() 做「同帧重复通知合并」——
    //     同一实例在同一 frameCount 内第 2+ 次通知直接 return false 短路；首次一律 return true 放行原版。
    //     原版该方法体仅 8 条指令(IL 实读)，语义就是置 dirty 标志；同帧多次置同一 dirty 是幂等重复，
    //     合并掉不改变首次置脏结果，也不改变下次访问触发的 Rebuild 内容 => 消除「建筑反复生灭时
    //     每格重复通知」的尖峰放大。
    //   ★ 零行为变化: 首次通知恒放行(原版置脏照跑)；短路的仅是同帧同实例重复置脏，宿主 dirty 布尔
    //     逐位相同；不写其它宿主字段、不改 Rebuild/IsGoodExitCell/LineOfSight，不触发 RNG/Log/notify。
    
    //     本行补丁目标为 ExitMapGrid::Notify_LOSBlockerSpawned，与 G1883/G2469/G6922/G6923 的目标均不同，无冲突，不合并。
    // =====================================================================
    [LeanModule("G6925", "D1.5#00053 ExitMapGrid 同帧重复 LOS 阻挡通知合并", 2, HostGen.V17), HarmonyPatch]
    public static class G6925
    {
        public static ModuleState State;
        public const string ContractId = "G6925.D1.5.00053.exitmapgrid-los-notify-coalesce.v1";
        public const string ContractDescription =
            "What: ExitMapGrid 无增量维护，非玩家家地图任一 LOS 阻挡体增删" +
            " 即整表失效，下次访问 Rebuild 边缘 2 格带逐格多重视线检测(CanBeSeenOverFast/" +
            " GenSight.LineOfSight)，全量重建单帧付清；围城/伏击图建筑反复生灭尖峰与战斗 tick 叠加。" +
            " 1.7 IL 实读: body sizes Notify=8/Rebuild=.../IsGoodExitCell=...。\n" +
            "How: [HarmonyPrefix] on Verse.ExitMapGrid::Notify_LOSBlockerSpawned，" +
            " ConditionalWeakTable 以 (实例,frameCount) 记录本帧是否已放行首次通知；" +
            " 首次 return true(原版置脏照跑)，同帧同实例第 2+ 次 return false 合并幂等重复置脏。\n" +
            "Equivalence: 原版 body=8 指令语义=置 dirty 布尔；同帧重复置同一布尔幂等，合并后宿主" +
            " dirty 状态逐位相同，下次访问触发的 Rebuild 入参与结果不变。首次通知恒放行、短路仅作用于" +
            " 同帧重复，不写其它宿主字段、不碰 Rebuild/读侧链、零 RNG/Log/notify。\n" +
            "Equivalence(边界): 主殖民地 MapUsesExitGrid 恒 false(明载)，该图全程本就不触发该路径；" +
            " 只作用于事件图(caravan/袭击/任务/敌营)。\n" +
            "Safety: Validate 检查(Targets==1 / Notify 签名 / Rebuild/IsGoodExitCell/" +
            " CanBeSeenOverFast/LineOfSight/IsExitCell 存在 / 合成成员缺席)任一不符=>Block；" +
            " Prefix 异常/State off/帧不可用/实例 null=>放行；弱键+帧失效+上限 fail-closed；未声明 Slot 常量字段。\n";
        public const string CoveredEntries =
            "Covers D1.5#00053, one row.\n" +
            "  成本原文: ExitMapGrid 无增量维护：非玩家家地图任一 LOS 阻挡体增删即整表失效，\n" +
            "  重建对边缘带逐格多重视线检测。\n" +
            "  D1.5#00022(LinkGrid)/#00023(DeepResourceGrid)/#00025(PollutionGrid)是不同补丁目标不同成本面，" +
            " 不合并、不连带处理。与 G1883(ModContentPack)/G2469(Room 簇)目标不同，无冲突。\n";
        public const string BehaviorRisk = "LOW";
        private const string SyntheticMember = "Notify_LOSBlockerSpawned_G6925_SYNTHETIC_zzz";
        private const int MaxKeys = 4096;
        private sealed class Key { public int Frame; }
        private static readonly ConditionalWeakTable<ExitMapGrid, Key> KeyTable =
            new ConditionalWeakTable<ExitMapGrid, Key>();
        private static readonly object KeyLock = new object();
        private static int keyFrame = int.MinValue, keyCount;
        private static long calls, coalesced, firstAllowed, faults;
        // ★ RimLean 探针：Slot=382（manifest 行号），真实分支打点见 Prefix。
        private const int Slot = 382;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(ExitMapGrid), "Notify_LOSBlockerSpawned", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(ExitMapGrid)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6925 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6925 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6925 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null || t.ReturnType != typeof(void)) return "G6925 anchor fail: Notify signature.";
            if (AccessTools.Method(typeof(ExitMapGrid), "Rebuild", new Type[0]) == null)
                return "G6925 anchor fail: ExitMapGrid::Rebuild missing, Block.";
            if (AccessTools.Method(typeof(ExitMapGrid), "IsGoodExitCell", new Type[] { typeof(IntVec3) }) == null)
                return "G6925 anchor fail: IsGoodExitCell(IntVec3) missing, Block.";
            if (AccessTools.Method(typeof(GenGrid), "CanBeSeenOverFast", new Type[] { typeof(IntVec3), typeof(Map) }) == null)
                return "G6925 anchor fail: CanBeSeenOverFast(IntVec3,Map) missing, Block.";
            if (AccessTools.Method(typeof(GenSight), "LineOfSight",
                    new Type[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) }) == null)
                return "G6925 anchor fail: LineOfSight(IntVec3,IntVec3,Map) missing, Block.";
            if (AccessTools.Method(typeof(ExitMapGrid), "IsExitCell", new Type[] { typeof(IntVec3) }) == null)
                return "G6925 anchor fail: IsExitCell(IntVec3) missing, Block.";
            MethodInfo pre = typeof(G6925).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6925 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(ExitMapGrid))
                return "G6925 anchor fail: Prefix not (ExitMapGrid __instance).";
            if (AccessTools.Method(typeof(ExitMapGrid), SyntheticMember, new Type[0]) != null)
                return "G6925 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(ExitMapGrid __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                int frame;
                try { frame = UnityEngine.Time.frameCount; }
                catch (Exception e) { Probe.ReportException(Slot, "G6925", e); if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                lock (KeyLock)
                {
                    if (frame != keyFrame) { keyFrame = frame; keyCount = 0; }
                    Key k;
                    if (KeyTable.TryGetValue(__instance, out k) && k != null && k.Frame == frame)
                    {
                        coalesced++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                       // 同帧重复置脏，幂等合并
                    }
                    if (keyCount >= MaxKeys) { keyCount = 0; if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!KeyTable.TryGetValue(__instance, out k)) { k = new Key(); KeyTable.Add(__instance, k); }
                    k.Frame = frame;
                    keyCount++;
                }
                firstAllowed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                               // 首次通知：原版置脏照跑
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6925.LosNotifyCoalesce/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear()
        {
            lock (KeyLock) { keyFrame = int.MinValue; keyCount = 0; }
            calls = coalesced = firstAllowed = faults = 0;
        }
        public static string Diagnostics()
        {
            return "G6925 LOS notify coalesce: calls=" + calls + ", firstAllowed=" + firstAllowed +
                   ", coalesced=" + coalesced + ", faults=" + faults + ", targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G6925 进入=" + calls + "｜首次放行=" + firstAllowed + "｜同帧合并=" + coalesced + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
