



// 两条成本只算部分覆盖、不记已修复；本模块不声称全覆盖。
//
// 1.7 真 IL 实读（Assembly-CSharp.dll 全量扫描：272/272 方法可走、
// unknown=0、两轮扫描哈希一致）：
//   RimWorld.StatWorker::GetValueAbstract(BuildableDef,ThingDef) = codeSize 16 / 8 条，非虚 public 实例；

//   RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) = 14 / 6 条；

//   RimWorld.BeautyUtility::AverageBeautyPerceptible(IntVec3,Map) = 179 / 69 条；
//     FillBeautyRelevantCells×1 + CellBeauty×1，后跟 beautyRelevantCells 循环。
//   Verse.BeautyDrawer::DrawBeautyAroundMouse() = 127 / 40 条；
//     FillBeautyRelevantCells×1 + CellBeauty×1，后跟 beautyRelevantCells 循环。
//   RimWorld.BeautyUtility::CellBeauty(IntVec3,Map,HashSet<Thing>) = 377 / 150 条；

//
// 机制：AverageBeautyPerceptible 或 DrawBeautyAroundMouse 的同步调用窗口内，按
// (StatWorker 实例, TerrainDef) 记忆 GetValueAbstract 的 Beauty/BeautyOutdoors 结果。
// 命中即写 __result 并 return false；未命中/窗口外/守卫失败/异常一律 return true。
// 窗口用 Prefix + Finalizer，__state 保证恰好开闭一次；原体异常原样回传。
// 不跨调用、跨帧、跨 tick 缓存；房间统计 Beauty 路径仍由 G2491 负责，本模块不碰它。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G9100", "Beauty 径向/调试采样窗口内重复的地形 Beauty 常量 stat 去重", 2, HostGen.V17)]
    public static class G9100
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（505）；四类计数在补丁决策方法中打点（Entered=守卫前入口 / Fallback=守卫失败放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 502;

        public const string ContractId = "G9100.D4.6.beauty-sampling-terrain-stat-memo.v1";

        public const string ContractDescription =
            "本模块消除（G08-024）与（D4.6-G14-024）所指的" +
            "Beauty 径向/调试逐格采样中，同一地形 def 的 Beauty/BeautyOutdoors 常量 stat 被重复求值这一段成本。\n" +
            "1.7 真 IL：StatWorker::GetValueAbstract(BuildableDef,ThingDef) codeSize=16/8 条（非虚），" +
            "AverageBeautyPerceptible codeSize=179/69 条且 FillBeautyRelevantCells×1+CellBeauty×1，" +
            "DrawBeautyAroundMouse codeSize=127/40 条且 FillBeautyRelevantCells×1+CellBeauty×1，" +
            "CellBeauty codeSize=377/150 条且 TerrainAt×1+GetStatValueAbstract×2。\n" +
            "机制：仅在上述两个同步采样调用窗口内，按 (StatWorker,TerrainDef) 记忆 Beauty/BeautyOutdoors 的" +
            "GetValueAbstract 结果；命中写 __result 并 return false，其余一律 return true；Finalizer 保证异常路径也关窗。\n" +
            "覆盖边界：只消地形 def 常量 stat 的重复；CellBeauty 的逐格 GetRoom、thingGrid 全表、逐物 GetBeauty" +
            "以及邻房/标签绘制仍在，故两条均为部分覆盖、不记已修复。\n" +
            "行为差异面：窗口内若第三方 mod 改写同一地形 def 的 stat 基值，后续格会沿用首值；1.7 原版采样循环" +
            "没有此写路径。窗口外逐位透明，不跨调用/帧/tick 缓存。\n" +
            "安全阀：Gate.CanUse 失败、字段缺失、非 TerrainDef、stuffDef 非 null、非 Beauty/BeautyOutdoors、任何异常" +
            "均放行原版；Validate 的签名/指纹/调用计数/负对照任一失败即 Block。R4：无时间窗或节奏门，结构上每次" +
            "真实采样都开窗，不存在静默空转。";

        /// <summary>ModuleProbe.Manifest 用 nameof(G9100.Bind) 锚定。</summary>
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, opens;
        [ThreadStatic] private static int depth;

        // 每个采样窗口一份；不跨窗口保留。
        private static Dictionary<StatWorker, Dictionary<TerrainDef, float>> memo;
        private static readonly object memoLock = new object();
        private static FieldInfo workerStatField;
        private static bool fieldProbed;

        private static MethodBase mGetValueAbstract;
        private static MethodBase mAverage;
        private static MethodBase mDraw;
        private static MethodBase mExtension;
        private static MethodBase mCellBeauty;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(3);
            if (mGetValueAbstract != null) list.Add(mGetValueAbstract);
            if (mAverage != null) list.Add(mAverage);
            if (mDraw != null) list.Add(mDraw);
            return list.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGetValueAbstract != null)
                harmony.Patch(mGetValueAbstract,
                    prefix: new HarmonyMethod(typeof(G9100).GetMethod(nameof(PrefixGetValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G9100).GetMethod(nameof(PostfixGetValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mAverage != null)
                harmony.Patch(mAverage,
                    prefix: new HarmonyMethod(typeof(G9100).GetMethod(nameof(ScopePrefix),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G9100).GetMethod(nameof(ScopeFinalizer),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mDraw != null)
                harmony.Patch(mDraw,
                    prefix: new HarmonyMethod(typeof(G9100).GetMethod(nameof(ScopePrefix),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G9100).GetMethod(nameof(ScopeFinalizer),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mGetValueAbstract = AccessTools.Method(typeof(StatWorker), "GetValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(ThingDef) }, null);
                mAverage = AccessTools.Method(typeof(BeautyUtility), "AverageBeautyPerceptible",
                    new Type[] { typeof(IntVec3), typeof(Map) }, null);
                mDraw = AccessTools.Method(typeof(BeautyDrawer), "DrawBeautyAroundMouse", Type.EmptyTypes, null);
                mExtension = AccessTools.Method(typeof(StatExtension), "GetStatValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(StatDef), typeof(ThingDef) }, null);
                mCellBeauty = AccessTools.Method(typeof(BeautyUtility), "CellBeauty",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(HashSet<Thing>) }, null);
            }
            catch (Exception)
            {
                mGetValueAbstract = null;
                mAverage = null;
                mDraw = null;
                mExtension = null;
                mCellBeauty = null;
            }
        }

        [HarmonyPrefix]
        private static bool PrefixGetValueAbstract(StatWorker __instance, BuildableDef def, ThingDef stuffDef,
                                                    ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (depth <= 0 || def == null || stuffDef != null || !(def is TerrainDef)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                StatDef stat = WorkerStat(__instance);
                if (!IsBeautyStat(stat)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Dictionary<TerrainDef, float> inner;
                float value = 0f;
                bool hit;
                lock (memoLock)
                {
                    hit = memo != null && memo.TryGetValue(__instance, out inner) &&
                          inner != null && inner.TryGetValue((TerrainDef)def, out value);
                }
                if (hit)
                {
                    __result = value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
            return true;
        }

        [HarmonyPostfix]
        private static void PostfixGetValueAbstract(StatWorker __instance, BuildableDef def, ThingDef stuffDef,
                                                     float __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || __exception != null || !Gate.CanUse(State)) return;
            try
            {
                if (depth <= 0 || def == null || stuffDef != null || !(def is TerrainDef)) return;
                StatDef stat = WorkerStat(__instance);
                if (!IsBeautyStat(stat)) return;
                lock (memoLock)
                {
                    if (memo == null) memo = new Dictionary<StatWorker, Dictionary<TerrainDef, float>>(2);
                    Dictionary<TerrainDef, float> inner;
                    if (!memo.TryGetValue(__instance, out inner) || inner == null)
                    {
                        inner = new Dictionary<TerrainDef, float>(8);
                        memo[__instance] = inner;
                    }
                    inner[(TerrainDef)def] = __result;
                }
            }
            catch (Exception)
            {
                faults++;
            }
        }

        private static bool ScopePrefix(out int __state)
        {
            __state = 0;
            if (!Gate.CanUse(State)) return true;
            try
            {
                if (depth == 0) ClearMemo();
                depth++;
                opens++;
                __state = 1;
            }
            catch (Exception)
            {
                faults++;
            }
            return true;
        }

        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0)
                {
                    depth--;
                    if (depth <= 0)
                    {
                        depth = 0;
                        ClearMemo();
                    }
                }
            }
            catch (Exception)
            {
                faults++;
            }
            return __exception;
        }

        private static StatDef WorkerStat(StatWorker worker)
        {
            if (worker == null) return null;
            if (!fieldProbed)
            {
                fieldProbed = true;
                try
                {
                    workerStatField = typeof(StatWorker).GetField("stat",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                }
                catch (Exception) { workerStatField = null; }
            }
            if (workerStatField == null) return null;
            return workerStatField.GetValue(worker) as StatDef;
        }

        private static bool IsBeautyStat(StatDef stat)
        {
            if (stat == null || stat.defName == null) return false;
            return stat.defName == "Beauty" || stat.defName == "BeautyOutdoors";
        }

        private static void ClearMemo()
        {
            lock (memoLock)
            {
                if (memo == null) return;
                foreach (Dictionary<TerrainDef, float> inner in memo.Values)
                    if (inner != null) inner.Clear();
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9100要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9100宿主代际=" + Gate.HostGenerationName + "，锚点只在 1.7 实测过";
            if (Targets().Length != 3) return "G9100 Targets() 必须恰好 3 个";
            if (mGetValueAbstract == null || mAverage == null || mDraw == null)
                return "G9100 目标方法解析失败";

            if (!Shape(mGetValueAbstract, typeof(StatWorker), false, false, typeof(float),
                       typeof(BuildableDef), typeof(ThingDef)))
                return "G9100 StatWorker::GetValueAbstract 签名漂移";
            if (!Shape(mAverage, typeof(BeautyUtility), true, false, typeof(float), typeof(IntVec3), typeof(Map)))
                return "G9100 BeautyUtility::AverageBeautyPerceptible 签名漂移";
            if (!Shape(mDraw, typeof(BeautyDrawer), true, false, typeof(void)))
                return "G9100 BeautyDrawer::DrawBeautyAroundMouse 签名漂移";
            if (mExtension == null || mCellBeauty == null) return "G9100依赖锚点解析失败";

            if (S062IlScan.CodeSize(mGetValueAbstract) != 16 || S062IlScan.CountInstructions(mGetValueAbstract) != 8)
                return "G9100 GetValueAbstract 指纹漂移（要求 codeSize=16/8 条）";
            if (S062IlScan.CodeSize(mAverage) != 179 || S062IlScan.CountInstructions(mAverage) != 69)
                return "G9100 AverageBeautyPerceptible 指纹漂移（要求 codeSize=179/69 条）";
            if (S062IlScan.CodeSize(mDraw) != 127 || S062IlScan.CountInstructions(mDraw) != 40)
                return "G9100 DrawBeautyAroundMouse 指纹漂移（要求 codeSize=127/40 条）";
            if (S062IlScan.CodeSize(mExtension) != 14 || S062IlScan.CountInstructions(mExtension) != 6)
                return "G9100 StatExtension::GetStatValueAbstract 指纹漂移（要求 codeSize=14/6 条）";
            if (S062IlScan.CodeSize(mCellBeauty) != 377 || S062IlScan.CountInstructions(mCellBeauty) != 150)
                return "G9100 CellBeauty 指纹漂移（要求 codeSize=377/150 条）";

            if (S062IlScan.CountCall(mGetValueAbstract, "For", "StatRequest") != 1)
                return "G9100 GetValueAbstract 内 StatRequest::For 命中数≠1";
            if (S062IlScan.CountCall(mGetValueAbstract, "GetValue", "StatWorker") != 1)
                return "G9100 GetValueAbstract 内 StatWorker::GetValue 命中数≠1";
            if (S062IlScan.CountCall(mExtension, "GetValueAbstract", "StatWorker") != 1)
                return "G9100 StatExtension 转发锚点命中数≠1";
            if (S062IlScan.CountCall(mAverage, "FillBeautyRelevantCells", "BeautyUtility") != 1 ||
                S062IlScan.CountCall(mAverage, "CellBeauty", "BeautyUtility") != 1)
                return "G9100 AverageBeautyPerceptible 采样锚点命中数≠1";
            if (S062IlScan.CountCall(mDraw, "FillBeautyRelevantCells", "BeautyUtility") != 1 ||
                S062IlScan.CountCall(mDraw, "CellBeauty", "BeautyUtility") != 1)
                return "G9100 DrawBeautyAroundMouse 采样锚点命中数≠1";
            if (S062IlScan.CountCall(mCellBeauty, "GetStatValueAbstract", "StatExtension") != 2 ||
                S062IlScan.CountCall(mCellBeauty, "TerrainAt", "TerrainGrid") != 1)
                return "G9100 CellBeauty 地形 stat 成本锚点漂移（要求 2/1）";

            FieldInfo statField = typeof(StatWorker).GetField("stat",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (statField == null || statField.FieldType != typeof(StatDef))
                return "G9100 StatWorker::stat 字段缺失或类型漂移";
            if (AccessTools.Field(typeof(StatDefOf), "Beauty") == null ||
                AccessTools.Field(typeof(StatDefOf), "BeautyOutdoors") == null)
                return "G9100 Beauty/BeautyOutdoors 定义字段缺失";

            MethodBase negative = AccessTools.Method(typeof(Need_Beauty), "CurrentInstantBeauty", Type.EmptyTypes, null);
            if (negative == null) return "G9100负对照 Need_Beauty::CurrentInstantBeauty 解析失败";
            if (S062IlScan.CountCall(negative, "CellBeauty", "BeautyUtility") != 0)
                return "G9100负对照失败：CurrentInstantBeauty 直接出现 CellBeauty 调用";
            if (AccessTools.Method(typeof(StatWorker), "GetValueAbstractZZZ9100",
                    new Type[] { typeof(BuildableDef), typeof(ThingDef) }, null) != null)
                return "G9100负对照失败：编造方法竟然解析到";

            return null;
        }

        private static bool Shape(MethodBase method, Type declaring, bool isStatic, bool isVirtual,
                                   Type returnType, params Type[] parameters)
        {
            MethodInfo mi = method as MethodInfo;
            if (mi == null || mi.DeclaringType != declaring) return false;
            if (mi.IsStatic != isStatic || mi.IsVirtual != isVirtual) return false;
            if (mi.ReturnType != returnType) return false;
            ParameterInfo[] actual = mi.GetParameters();
            if (actual.Length != parameters.Length) return false;
            for (int i = 0; i < actual.Length; i++)
                if (actual[i].ParameterType != parameters[i]) return false;
            return true;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            faults = 0;
            opens = 0;
            depth = 0;
            ClearMemo();
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults +
                   " opens=" + opens + " depth=" + depth + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G9100 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults
                 + "｜开窗=" + opens + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}




