// G9217 · 道路出口格寻水缓存：两段角度放宽轮次保留同序同参，候选格水域判定结果单次调用内缓存

// 调用频率 COLD_BOOT（开图道路生成期单次） · 模块簇 VC-RH-MAPGEN_STEP_CELL_SCAN
//


//     map / angle / crossroads / pathingDef(ref)，返回 Verse.IntVec3。
//     原体结构：float span=10；while(span<90){ 用 DisplayClass11_1 谓词 b__2 调

//     随后仅当 pathingDef==RoadPathingDefOf.Avoid 时改写为 Bulldoze，再以 DisplayClass11_2
//     谓词 b__4 同样两段轮次（10..<90，步进 10）；全败则 Log.Error 后返回 IntVec3.Invalid。
//     两谓词逐字同构，仅 TraverseParms.For 的 Danger 不同：第一段 Some(2)、第二段 Deadly(3)，
//     其余实参全同：For(TraverseMode.PassDoors, Danger, false,false,false,true,false)，
//     再以 PathEndMode.None(0) 调 map.reachability.CanReach(crossroads, cell, mode, tp)。
//     谓词短路序为 AngleValidator -> TileValidator -> CanReach：
//       AngleValidator: AngleDifferenceBetween((cell-map.Center).AngleFlat, angle) < span；
//       TileValidator: 遍历 GenRadial.RadialCellsAround(cell, 8f, true)，任一界内
//                      格 GridsUtility.GetTerrain(...).IsWater 为真即拒，界外格跳过。
//
// 二、改法（Harmony Prefix 精确取代，返回 false）：
//     · 用单个零闭包静态谓词 ValidateCandidate 取代两段 DisplayClass+Predicate 构造；
//       调用期上下文经 [ThreadStatic] 可重入栈槽传递 (map, angle, crossroads, validAngleSpan, tp)，
//       栈帧以 prev 链串接，任何重入不会串话，finally 必弹栈。

//       提前到段首构造不可观测，与原体在谓词尾部逐次构造逐位等价且不改变 Rand 流。
//     · 候选格水域结果缓存 tileCache：按 map.cellIndices.CellToIndex(cell) 索引，
//       0=未检 / 1=水拒 / 2=可通，只缓存 TileValidator 对单个候选格的最终结果；
//       地图格数 <=1,048,576 时向 ArrayPool<byte>.Shared 租借并清零前 NumGridCells 字节，
//       finally 以 Return(cache, false) 归还（下次租借方自行清零）；超上限时 tileCache=null 降级直跑原判定。
//       同一候选格在 16 轮外层轮次（两段各 8 轮）与两段之间重复出现时直接查表，
//       跳过 RadialCellsAround 全圈寻水；界外候选格不进缓存（索引无定义），走原判定。
//
// 三、行为严格等价依据（逐维）：

//       CellFinder.TryFindRandomEdgeCellWith(同一静态谓词, 同一 map, 0f, out result)，
//       Rand.Chance 与 RandomEdgeCell 的次数/顺序完全由该调用决定，不增不减。
//     · 谓词内 && 短路序 Angle->Tile->CanReach 逐字保留；Angle 公式与原 g__AngleValidator 逐字一致；
//       Tile 未缓存路径与原 g__TileValidator 逐语句一致（含界外跳过、水即拒、圈序枚举）。
//     · CanReach 实参逐字保留：from=crossroads、dest=候选格（隐式转 LocalTargetInfo）、
//       PathEndMode.None、tp 为对应段的原常量组；reachability 在单次搜寻返回前不被自身写入。

//       命中返回、Invalid 返回与 Log.Error 文案均照原样。
//     · 缓存只活在单次调用：搜寻期内地形只读（寻路本身不改格地形），同一候选格两读之间无写入面，
//       故缓存结果与逐次重算逐位相同；返回前弹栈归还，无跨调用残留（栈槽帧销毁、数组回池）。
//
// 四、安全阀：State 未激活/已 Block、目标解析不到，或任一异常 => return true 交还原体执行；
//     异常时若 pathingDef 尚未被改写直接回落；改写后回落亦等价（两段 tp 均为常量组、与 pathingDef 值无关，
//     原体重跑第一段结果不变、第二段条件不复触发）。
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9217", "道路出口格水域判定缓存", 2, HostGen.V17)]
    public static class G9217
    {
        public static ModuleState State;
        private const int Slot = 856;
        public const string ContractId = "G9217.VC-RH-MAPGEN_STEP_CELL_SCAN.road-exit-water-cache.v1";
        public const string ContractDescription =
            "" +
            "Assembly-CSharp::RimWorld.GenStep_Roads::FindRoadExitCell(Verse.Map,float,Verse.IntVec3,ref RimWorld.RoadPathingDef)@0x060077C4。\n" +
            "改什么：原体每轮都新建 DisplayClass+Predicate、每候选格重跑 RadialCellsAround(8f) 全圈寻水；" +
            "本模块以零闭包静态谓词+ThreadStatic 可重入上下文栈槽取代，外加单次调用内的候选格水域结果位图缓存。\n" +
            "行为严格等价的依据：两段 span=10..<90 步进 10、每轮仍原样调 TryFindRandomEdgeCellWith(pred,map,0f,out) " +
            "使 Rand 次数/顺序逐字不变；谓词 && 序 Angle->Tile->CanReach 与每段 tp 常量组（PassDoors + Some/Deadly）" +
            "及 PathEndMode.None 逐字照原 IL；pathingDef 仅在第一段全败且 ==Avoid 时改 Bulldoze；" +
            "全败 Log.Error 文案与 IntVec3.Invalid 返回照原样；Tile 缓存仅在单次搜寻地形只读期内按候选格结果复用。\n" +
            "安全阀：未激活/被 Block/任一异常 ⇒ return true 交还原体；" +
            "地图格数超 1,048,576 时跳过租借、Tile 直跑原判定；数组 finally 归还池（不带清零，租借方清零）。\n" +
            "触发面：COLD_BOOT 开图道路生成期单次调用，无跨帧状态。";

        
        // （本轮独立复算一致）；漂移即停装、须重新取证，不猜形态。
        private const int ExpectedCodeSize = 315;
        private const int MaxCachedCells = 1048576;

        // 调用期上下文（可重入栈槽）：单 ThreadStatic 槽 + prev 链。
        // 字段全在静态谓词路径上被读，无闲置字段。
        private sealed class Ctx
        {
            public Map Map;
            public float Angle;
            public IntVec3 Crossroads;
            public float ValidAngleSpan;
            public TraverseParms Tp;
            public byte[] TileCache;
            public int NumCells;
            public Ctx Prev;
        }

        [ThreadStatic]
        private static Ctx currentCtx;

        // 单一静态谓词委托，整模块 lifetime 只构造一次；两段共用，段差异只在 ctx.Tp。
        private static readonly Predicate<IntVec3> CandidateValidator = ValidateCandidate;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long validatorCalls;
        private static long cacheHits;
        private static long cacheStores;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                MethodInfo[] methods = typeof(GenStep_Roads).GetMethods(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m == null || m.IsStatic || m.Name != "FindRoadExitCell") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 4) continue;
                    if (ps[0].ParameterType != typeof(Map)) continue;
                    if (ps[1].ParameterType != typeof(float)) continue;
                    if (ps[2].ParameterType != typeof(IntVec3)) continue;
                    if (!ps[3].ParameterType.IsByRef || ps[3].ParameterType.GetElementType() != typeof(RoadPathingDef)) continue;
                    if (targetMethod != null) { targetMethod = null; return; }
                    targetMethod = m;
                }
            }
            catch (Exception)
            {
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：靶为运行期解析的私有实例方法，故由 Install 显式挂 Prefix，
        // 不依赖类处理器（类处理器路径要求 [HarmonyPatch] 目标特性，安装序不一致会抛 Patching exception）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9217).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9217 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9217 目标方法 Verse.GenStep_Roads::FindRoadExitCell(Map,float,IntVec3,ref RoadPathingDef) 缺失或重载不唯一";
            if (targetMethod.IsStatic)
                return "G9217 目标方法应为实例方法（实测 mdStatic=False），静态极性不符";
            if (targetMethod.DeclaringType != typeof(GenStep_Roads))
                return "G9217 目标方法声明类型不是 Verse.GenStep_Roads";
            if (targetMethod.ReturnType != typeof(IntVec3))
                return "G9217 目标方法返回类型不是 Verse.IntVec3（实测 " + targetMethod.ReturnType.Name + "）";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType != typeof(Map)
                || ps[1].ParameterType != typeof(float)
                || ps[2].ParameterType != typeof(IntVec3)
                || !ps[3].ParameterType.IsByRef
                || ps[3].ParameterType.GetElementType() != typeof(RoadPathingDef))
                return "G9217 目标方法形参签名不符（要求 Map,float,IntVec3,ref RoadPathingDef）";
            if (ps[0].Name != "map" || ps[1].Name != "angle" || ps[2].Name != "crossroads" || ps[3].Name != "pathingDef")
                return "G9217 目标方法形参名漂移（Prefix 按名绑定 map/angle/crossroads/pathingDef）";
            MethodInfo prefix = typeof(G9217).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic || prefix.ReturnType != typeof(bool))
                return "G9217 Prefix 方法缺失、非静态或返回类型不是 bool";
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null || il.Length == 0)
                    return "G9217 目标方法没有 IL 方法体";
                if (il.Length != ExpectedCodeSize)
                    return "G9217 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize +
                           "（dnfile+dncil 实测 315 字节 / 103 条；不符说明方法体已漂移，须重新取证）";
            }
            catch (Exception e)
            {
                return "G9217 读目标方法体异常 " + e.GetType().Name;
            }
            return null;
        }

        // 返回 false = 原体不再执行（__result 与 pathingDef 已按原语义写好）；任何异常 return true 交还原体。
        // 形参按宿主形参名逐字绑定（map/angle/crossroads/pathingDef，ParamDef 实读），实例靶另带 __instance。
        [HarmonyPrefix]
        private static bool Prefix(GenStep_Roads __instance, Map map, float angle, IntVec3 crossroads,
            ref RoadPathingDef pathingDef, ref IntVec3 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ModuleState state = State;
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            Ctx ctx = null;
            byte[] rented = null;
            try
            {
                ctx = new Ctx();
                ctx.Prev = currentCtx;
                ctx.Map = map;
                ctx.Angle = angle;
                ctx.Crossroads = crossroads;
                currentCtx = ctx;

                int numCells = map.cellIndices.NumGridCells;
                ctx.NumCells = numCells;
                if (numCells > 0 && numCells <= MaxCachedCells)
                {
                    rented = ArrayPool<byte>.Shared.Rent(numCells);
                    Array.Clear(rented, 0, numCells);
                    ctx.TileCache = rented;
                }

                IntVec3 result;
                // 第一段：原 b__2 谓词的 tp 常量组（PassDoors / Some）。
                ctx.Tp = TraverseParms.For(TraverseMode.PassDoors, Danger.Some, false, false, false, true, false);
                for (float span = 10f; span < 90f; span += 10f)
                {
                    ctx.ValidAngleSpan = span;
                    if (CellFinder.TryFindRandomEdgeCellWith(CandidateValidator, map, 0f, out result))
                    {
                        __result = result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }

                
                if (pathingDef == RoadPathingDefOf.Avoid)
                    pathingDef = RoadPathingDefOf.Bulldoze;

                // 第二段：原 b__4 谓词的 tp 常量组（PassDoors / Deadly），其余与第一段逐字相同。
                ctx.Tp = TraverseParms.For(TraverseMode.PassDoors, Danger.Deadly, false, false, false, true, false);
                for (float span = 10f; span < 90f; span += 10f)
                {
                    ctx.ValidAngleSpan = span;
                    if (CellFinder.TryFindRandomEdgeCellWith(CandidateValidator, map, 0f, out result))
                    {
                        __result = result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }

                Log.Error("Can't find exit from map from " + crossroads + " to angle " + angle);
                __result = IntVec3.Invalid;
                hits++;
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return true;
            }
            finally
            {
                if (ctx != null && currentCtx == ctx)
                    currentCtx = ctx.Prev;
                if (rented != null)
                {
                    if (ctx != null) ctx.TileCache = null;
                    ArrayPool<byte>.Shared.Return(rented, false);
                }
            }
        }

        // 零闭包静态谓词：上下文只从 ThreadStatic 栈槽顶帧读，短路序与原 b__2/b__4 逐字一致。
        private static bool ValidateCandidate(IntVec3 cell)
        {
            Ctx ctx = currentCtx;
            if (ctx == null) return false;
            validatorCalls++;

            // AngleValidator（原 g__AngleValidator|1 / |3 逐字一致）。
            IntVec3 offset = cell - ctx.Map.Center;
            if (GenGeo.AngleDifferenceBetween(offset.AngleFlat, ctx.Angle) >= ctx.ValidAngleSpan)
                return false;

            // TileValidator（结果级缓存：同一候选格在本次搜寻内地形只读，结果恒定）。
            if (!TilePasses(cell, ctx))
                return false;

            // CanReach（原谓词尾段：destMode=PathEndMode.None、tp=本段常量组）。
            return ctx.Map.reachability.CanReach(ctx.Crossroads, cell, Verse.AI.PathEndMode.None, ctx.Tp);
        }

        private static bool TilePasses(IntVec3 cell, Ctx ctx)
        {
            byte[] cache = ctx.TileCache;
            int idx = -1;
            if (cache != null && GenGrid.InBounds(cell, ctx.Map))
            {
                int at = ctx.Map.cellIndices.CellToIndex(cell);
                if (at >= 0 && at < ctx.NumCells)
                {
                    byte v = cache[at];
                    if (v == 2) { cacheHits++; return true; }
                    if (v == 1) { cacheHits++; return false; }
                    idx = at;
                }
            }
            bool ok = TilePassesUncached(cell, ctx.Map);
            if (idx >= 0)
            {
                cache[idx] = ok ? (byte)2 : (byte)1;
                cacheStores++;
            }
            return ok;
        }

        // 原 g__TileValidator|0 逐语句复刻：全圈枚举、界外跳过、任一界内水格即拒。
        private static bool TilePassesUncached(IntVec3 cell, Map map)
        {
            foreach (IntVec3 c in GenRadial.RadialCellsAround(cell, 8f, true))
            {
                if (!GenGrid.InBounds(c, map)) continue;
                if (GridsUtility.GetTerrain(c, map).IsWater) return false;
            }
            return true;
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
            validatorCalls = 0;
            cacheHits = 0;
            cacheStores = 0;
        }

        public static string Report()
        {
            return "G9217 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " validatorCalls=" + validatorCalls + " cacheHits=" + cacheHits + " cacheStores=" + cacheStores;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G9217
// ContractId: G9217.VC-RH-MAPGEN_STEP_CELL_SCAN.road-exit-water-cache.v1
// Bind: RimLean.G9217.Bind(ModuleState)
// Targets: RimLean.G9217.Targets()
//   → RimWorld.GenStep_Roads::FindRoadExitCell(Map,float,IntVec3,ref RoadPathingDef)

// Prefix: RimLean.G9217.Prefix(__instance,map,angle,crossroads,ref pathingDef,ref __result) → 返回 false 精确取代
// Validate: RimLean.G9217.Validate()（宿主代际 + 目标签名/形参名/静态极性 + Prefix 签名 + codeSize 锚）
// HostGen: V17
// Clear: RimLean.G9217.Clear()
// 覆盖度: 1/1（全覆盖 FindRoadExitCell 两段轮次与三段谓词短路序）
