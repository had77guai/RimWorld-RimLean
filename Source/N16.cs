using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // N16 · emergency + normal 双 WorkGiver 扫描去重 —— 静默测量器形态
    //
    // 【结论（先说结论）】
    
    //   原版 Pawn_WorkSettings.CacheWorkGiversInOrder 的两个分区谓词互斥：
    //     emerg :  worker.def.emergency && GetPriority(workType) <= num
    //     normal: !worker.def.emergency ||  GetPriority(workType) >  num
    //   两者交集恒为空，两表是 142 个 WorkGiverDef 的互斥划分（3 / 139），不是子集关系。
    //   因此不存在「emergency 子集被扫两次」的重复面，去重收益为零，本模块不实施任何去重。
    //   由于这是稳定的源码事实（不应据此把模块恒定阻断），本模块设计为静默测量器：
    //   不改动任何求职结果，只在两处挂观测点，把「两表构成 / 交集 / 各自被扫条目数」落进 Diagnostics。
    //
    // 四元组回退列（宿主 DLL 均为 Assembly-CSharp.dll；SHA256 常量见 Core.cs 中 Gate 的已知宿主哈希名单）：
    //   RimWorld.Pawn_WorkSettings ｜ CacheWorkGiversInOrder ｜ CacheWorkGiversInOrder_Postfix ｜ 宿主哈希校验
    //   RimWorld.JobGiver_Work     ｜ TryIssueJobPackage     ｜ TryIssueJobPackage_Prefix       ｜ 宿主哈希校验
    [LeanModule("N16", "紧急与常规工作表去重测量", 2), HarmonyPatch]
    public static class N16
    {
        public static ModuleState State;
        public const string ContractId = "N16.A0.emerg-normal-dedup-measure.v1";
        public const string ContractDescription = "改什么：在殖民者工作表重建与求职扫描两处挂只读观测点，统计紧急工作表与常规工作表的条目数、两者交集条目数，以及两类求职扫描各发生多少次、按最近一次重建的表长累计出的条目数。\n好处：用实测数据判定「紧急表是常规表子集、常态下被重复扫描」这一说法是否成立；本模块不改动任何求职结果。\n代价：实测结论为否定——两张表的分区谓词互斥，交集为 0，不存在可去重的重复面，因此本模块不做任何加速，开启后只增加计数开销。\n安全网：两个挂载点只读，不改写返回值、不跳过任何 WorkGiver、不触发工作表重建、不改变求职结果；异常会指名本模块并停止计数。";

        private static FieldInfo emergListField, normalListField, emergencyFlagField;
        private static long rebuilds, scanCalls, emergScans, normalScans;
        private static long emergEntries, normalEntries, intersectionTotal, blocked;
        private static int lastEmergCount, lastNormalCount, lastIntersection;
        private static bool resolved, reasonWritten;

        public static void Bind(ModuleState state)
        {
            State = state;
            Resolve();
        }

        private static void Resolve()
        {
            if (resolved) return;
            Type settings = typeof(Pawn_WorkSettings);
            emergListField = AccessTools.Field(settings, "workGiversInOrderEmerg");
            normalListField = AccessTools.Field(settings, "workGiversInOrderNormal");
            emergencyFlagField = AccessTools.Field(typeof(JobGiver_Work), "emergency");
            resolved = true;
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[]
            {
                AccessTools.Method(typeof(Pawn_WorkSettings), "CacheWorkGiversInOrder"),
                AccessTools.Method(typeof(JobGiver_Work), "TryIssueJobPackage")
            };
        }

        // ⚠ 2026-10-20 修（真程序集挂载失败实测）：目标声明从**类级**改为**方法级**。
        //   根因（与 G01 2026-10-18 同族）：类级 [HarmonyTargetMethods] 返回 2 个目标，而容器里有 2 个补丁方法；
        //   Harmony 会把容器内**全部**补丁方法套到**每一个**目标上 ⇒ TryIssueJobPackage_Prefix
        //   （__instance 声明为 JobGiver_Work）被套到 Pawn_WorkSettings.CacheWorkGiversInOrder 上 ⇒
        //   「Unrelated classes cannot describe the same non-null object」⇒ 整模块挂不上。
        //   修法：去掉类级 TargetMethods，改由每个补丁方法各自用方法级 [HarmonyPatch(typeof(...), "...")]
        //   声明自己的靶（与 G2252 / G1822 / G01 同形，工程内已验证可挂）。
        //   ⚠ Targets() 本身保留 —— Core.cs 用它填 s.Targets（跨模块冲突扫描），Validate() 用它自检。

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N16要求G0合同政策v2";
            MethodBase[] t = Targets();
            if (t[0] == null) return "N16：Pawn_WorkSettings.CacheWorkGiversInOrder 签名缺失";
            if (t[1] == null) return "N16：JobGiver_Work.TryIssueJobPackage 签名缺失";
            if (emergListField == null) return "N16：workGiversInOrderEmerg 字段缺失";
            if (normalListField == null) return "N16：workGiversInOrderNormal 字段缺失";
            if (emergencyFlagField == null) return "N16：JobGiver_Work.emergency 字段缺失";
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // ★ 计量轴。Slot = manifest 行号 23（N16），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   两个执行路径 = 两个独立注解挂载体（观测点 1 / 观测点 2）。
        //   ⚠ 本模块是**纯测量器**：无 hit/miss 二义，两个槽各自只打 Hit（表取到、可测量）
        //   与 Fallback（gate 假或取不到表）——「miss」在本模块结构性不适用（无短路命中路径），
        //   故 miss 槽**不插桩**，并**已登记**进 ModuleProbe.SlotNotApplicable 表（N16 / 行号 23 / 槽名 miss）。
        private const int Slot = 23;

        // 观测点 1：工作表重建之后。两表构成与交集在此落定。
        // 对应原版 Pawn_WorkSettings.CacheWorkGiversInOrder 的实现；本补丁不写入这两个列表。
        [HarmonyPatch(typeof(Pawn_WorkSettings), "CacheWorkGiversInOrder")]
        [HarmonyPostfix]
        public static void CacheWorkGiversInOrder_Postfix(Pawn_WorkSettings __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                IList e = emergListField.GetValue(__instance) as IList;
                IList n = normalListField.GetValue(__instance) as IList;
                if (e == null || n == null) return;
                rebuilds++;

                // 引用相等判交集：两表元素都是 def.Worker 单例，引用比较即身份比较。
                int inter = 0;
                for (int i = 0; i < e.Count; i++)
                {
                    object a = e[i];
                    if (a == null) continue;
                    for (int j = 0; j < n.Count; j++)
                    {
                        if (ReferenceEquals(a, n[j])) { inter++; break; }
                    }
                }
                lastEmergCount = e.Count;
                lastNormalCount = n.Count;
                lastIntersection = inter;
                intersectionTotal += inter;

                // 静默测量器：只把结论写进 State.Reason，不置 Blocked、不发降级信。
                if (!reasonWritten && State != null)
                {
                    reasonWritten = true;
                    State.Reason = "N16测量：紧急表" + e.Count + "条／常规表" + n.Count + "条／交集" + inter
                        + "条，两表互斥，无可去重重复面";
                }
            }
            catch (Exception ex)
            {
                Gate.Block(State, "N16.CacheWorkGiversInOrder后缀/" + Gate.Desc(ex));
                blocked++;
            }
        }

        // 观测点 2：求职扫描入口。按 emergency 标志分别累计两套表被扫过的条目数。
        // 只累加计数，不读取 pawn 的工作表（避免在官方尚未建表时提前触发建表）。
        [HarmonyPatch(typeof(JobGiver_Work), "TryIssueJobPackage")]
        [HarmonyPrefix]
        public static void TryIssueJobPackage_Prefix(JobGiver_Work __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                scanCalls++;
                bool emerg = (bool)emergencyFlagField.GetValue(__instance);
                if (emerg) { emergScans++; emergEntries += lastEmergCount; }
                else { normalScans++; normalEntries += lastNormalCount; }
            }
            catch (Exception ex)
            {
                Gate.Block(State, "N16.TryIssueJobPackage前缀/" + Gate.Desc(ex));
                blocked++;
            }
        }

        public static void Clear()
        {
            rebuilds = 0; scanCalls = 0; emergScans = 0; normalScans = 0;
            emergEntries = 0; normalEntries = 0; intersectionTotal = 0; blocked = 0;
            lastEmergCount = 0; lastNormalCount = 0; lastIntersection = 0;
            reasonWritten = false;
        }

        public static string Report()
        {
            return "N16 rebuilds=" + rebuilds + "｜scanCalls=" + scanCalls + "｜emergScan=" + emergScans + "｜normalScans=" + normalScans + "｜intersection=" + intersectionTotal + "｜blocked=" + blocked + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N16 rebuilds=" + rebuilds
                + "｜scanCalls=" + scanCalls
                + "｜emergScan=" + emergScans + "(" + emergEntries + "条)"
                + "｜normalScan=" + normalScans + "(" + normalEntries + "条)"
                + "｜intersection=" + intersectionTotal
                + "｜lastE=" + lastEmergCount + "｜lastN=" + lastNormalCount + "｜lastInter=" + lastIntersection
                + "｜blocked=" + blocked;
        }
    }
}
