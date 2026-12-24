// G9219 | LargeBuildingCellFinder.GetCellScore double-read merge (Prefix full reimplementation, lazy single-call cache)


// the GetThingList loop semantics are rewritten 1:1 in the Prefix but the enumeration itself is unchanged.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9219", "大建筑选址单格评分查表合并", 3, HostGen.V17)]
    public static class G9219
    {
        public static ModuleState State;
        private const int Slot = 714;
        public const string ContractId = "G9219.LargeBuildingCellFinder.GetCellScore.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::RimWorld.LargeBuildingCellFinder::GetCellScore@0x0600C93A（5041；令牌动态取被解析成员自身 MetadataToken，不写死）；" +
            "原方法 max/min 两门对同一 cell 重复读取 DistToColonyBuilding ByteGrid，优化版单次调用内局部懒缓存至多读一次；" +
            "部分覆盖：仅合并双门重复查表，GetThingList 逐 thing 检查仅做等价重写、不改变枚举；" +
            "门控顺序、逐 thing 检查与评分乘数与原 IL 逐条等价；Prefix 异常回落原版执行，State 未激活时直通原版。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(LargeBuildingCellFinder), "GetCellScore",
                new[] { typeof(IntVec3), typeof(Map), typeof(LargeBuildingSpawnParms) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (targetMethod == null) return;
            MethodInfo prefix = typeof(G9219).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9219 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9219 目标方法缺失";
            if (!targetMethod.IsStatic)
                return "G9219 目标须为静态方法";
            if (targetMethod.ReturnType != typeof(float))
                return "G9219 目标返回类型须为 float";
            if (targetMethod.DeclaringType != typeof(LargeBuildingCellFinder))
                return "G9219 目标声明类型不符";
            // A类动态令牌：目标已由类型+精确形参经 AccessTools 解析，期望令牌取其自身 MetadataToken
            
            string baselineErr = Gate.VerifyTargetBaseline("G9219", targetMethod, 621, "c20af28a7e4bbd53");
            if (baselineErr != null) return baselineErr;
            MethodInfo prefix = typeof(G9219).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (prefix == null)
                return "G9219 Prefix 方法签名异常";
            // Narrow anchor rationale: the wide predicate (getter>=1 and get_Item>=1) hits 3 methods assembly-wide
            
            
            // self-calibrating invariant below (both gate read tokens appear equally often, at least once)
            // instead of hard-coding the historical count 2; equal-token byte scans that coincidentally
            // mismatch fail closed (module not mounted), never mis-mount.
            MethodInfo getter = typeof(CellFinderUtility).GetMethod("get_DistToColonyBuilding", Type.EmptyTypes);
            MethodInfo getItem = typeof(ByteGrid).GetMethod("get_Item", new[] { typeof(IntVec3) });
            if (getter == null || getItem == null)
                return "G9219 锚点成员解析失败";
            if (targetMethod.GetMethodBody() == null)
                return "G9219 目标缺少方法体";
            byte[] il = targetMethod.GetMethodBody().GetILAsByteArray();
            int nGetter = CountTokenOccurrences(il, getter.MetadataToken);
            int nGetItem = CountTokenOccurrences(il, getItem.MetadataToken);
            if (nGetter < 1 || nGetter != nGetItem)
                return "G9219 双读结构漂移 getter=" + nGetter + " getItem=" + nGetItem;
            return null;
        }

        private static int CountTokenOccurrences(byte[] il, int token)
        {
            byte[] pat = BitConverter.GetBytes(token);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == pat[0] && il[i + 1] == pat[1] && il[i + 2] == pat[2] && il[i + 3] == pat[3])
                    n++;
            }
            return n;
        }

        private static bool Prefix(IntVec3 cell, Map map, LargeBuildingSpawnParms parms, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                __result = ComputeScore(cell, map, parms);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9219", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static float ComputeScore(IntVec3 cell, Map map, LargeBuildingSpawnParms parms)
        {
            float score = 1f;
            if (!parms.ignoreTerrainAffordance
                && !GenGrid.SupportsStructureType(cell, map, parms.thingDef.terrainAffordanceNeeded))
                return 0f;
            if (!parms.ignoreFoundations && map.terrainGrid.FoundationAt(cell) != null)
                return 0f;
            float distToColony = 0f;
            bool hasDist = false;
            if (parms.maxDistanceToColonyBuilding > 0f)
            {
                distToColony = (float)CellFinderUtility.DistToColonyBuilding[cell];
                hasDist = true;
                if (distToColony > parms.maxDistanceToColonyBuilding) return 0f;
            }
            if (!(parms.minDistanceToColonyBuilding <= 0f))
            {
                if (!hasDist)
                {
                    distToColony = (float)CellFinderUtility.DistToColonyBuilding[cell];
                    hasDist = true;
                }
                if (distToColony < parms.minDistanceToColonyBuilding) return 0f;
            }
            if (parms.minDistToEdge > 0
                && IntVec3Utility.DistanceToEdge(cell, map) < parms.minDistToEdge)
                return 0f;
            if (parms.maxDistanceFromPlayerStartPosition > 0f
                && !cell.InHorDistOf(MapGenerator.PlayerStartSpot, parms.maxDistanceFromPlayerStartPosition))
                return 0f;
            Thing edifice = GridsUtility.GetEdifice(cell, map);
            if (edifice != null && edifice.def != null && edifice.def.building != null
                && edifice.def.building.isNaturalRock)
                return 0f;
            if (!parms.allowFogged && GridsUtility.Fogged(cell, map))
                return 0f;
            if (GridsUtility.GetTerrain(cell, map).IsWater)
                return 0f;
            if (!parms.canSpawnOnImpassable && !GenGrid.Walkable(cell, map))
                return 0f;
            foreach (Thing thing in GridsUtility.GetThingList(cell, map))
            {
                if (thing.def.preventSkyfallersLandingOn) return 0f;
                Building building = thing as Building;
                if (building != null)
                {
                    if (!building.def.Minifiable && building.MarketValue > 50f) return 0f;
                    if (!building.def.destroyable || !building.def.building.IsDeconstructible) return 0f;
                    if (parms.attemptNotUnderBuildings) score *= 0.5f;
                }
            }
            int spawnType = (int)parms.attemptSpawnLocationType;
            if (spawnType == 1)
            {
                if (GridsUtility.GetRoom(cell, map).PsychologicallyOutdoors) score *= 0.01f;
            }
            else if (spawnType == 2)
            {
                if (!GridsUtility.GetRoom(cell, map).PsychologicallyOutdoors) score *= 0.01f;
            }
            return score;
        }

        public static string Report()
        {
            return "G9219 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
