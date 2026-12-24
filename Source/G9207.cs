using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9207 · 汇流河道图构建：把方法内的 9 笔 LINQ 换成定长循环，临时表线程内复用
    //
    
    
    
    //
    // 消掉的正是这 9 笔 LINQ 携带的分配与多遍枚举：
    //   · casted.Rivers.ToList()                         —— 每调用一次新表
    //   · OrderBy(riverDist).First()                      —— 只为取最小值却做全表缓存+排序
    //   · Where(!WaterCovered).MaxBy(widthOnMap)          —— 迭代器 + 枚举器
    //   · Where(!WaterCovered).ToList() / Where(WaterCovered).ToList()  —— 两个迭代器 + 两张新表
    //   改成：一次物化 + 定长循环求稳定最小/首个最大 + 单遍分区，临时表线程内复用。
    //
    // 等价性（逐条对着原方法 IL 走）：
    //   · OrderBy 是稳定排序、First 取首元素 ⇒ 等价于「严格小于才替换」的单遍最小扫描（并列取原序首个）；
    //   · MaxBy 用 Comparer<TKey>.Default 比较、严格大于才替换 ⇒ 并列取原序首个；空序列对值类型抛
    //     InvalidOperationException，本实现逐字复刻同一异常；
    //   · 分区两表只被后续 foreach 各枚举一次、其间 list 不被改写 ⇒ 单遍分区与两遍 Where 逐元素同序同集；
    //   · RiverNode 的构造顺序（构造函数里的 seed = Rand.Int 与对象初始化器里的 RandomInRange）
    //     与原方法逐字同序：节点仍在同一位置创建、同一处入图，Rand 消耗点一个不少。
    //   · 辅助方法一律走原方法本身的基类实现（GetMapEdgeNodes / IsFlowingAToB / GetTValue /
    //     GetDisplacedPoint 经缓存委托直调，riverCenter 直读字段），不复制其算法 ⇒ 不可能漂移。
    //
    // 安全网：提交点（首次 riverGraph.Add 成功）之前的异常 → 记一次回落并交还原版执行；
    // 提交点之后已产生入图副作用，异常原样上抛，不回落重跑（否则原版重复 Add 同批节点并二次消耗 Rand）；
    // 临时表 finally 内 Clear，不跨调用持有实体引用。
    // =====================================================================
    [LeanModule("G9207", "汇流河道图构建改定长循环并复用临时表", 1, HostGen.V17)]
    public static class G9207
    {
        public static ModuleState State;
        public const string ContractId = "G9207.W13R.river-confluence-graph.v1";
        public const string ContractDescription =
            "消除成本：RimWorld.TileMutatorWorker_RiverConfluence::GenerateRiverGraph(Verse.Map)@0x06007A43 内的 9 笔 LINQ"
            + "（OrderBy.First 的全表缓存+排序、4 个 Where 迭代器、MaxBy 枚举器、2 处 ToList 新表）。"
            + "改为单次物化 + 定长循环（稳定最小 / 首个最大按 Comparer<TKey>.Default 逐字等价）+ 单遍分区，"
            + "临时表用 [ThreadStatic] 复用并配嵌套深度保护，finally 内 Clear。"
            + "行为严格等价：Rand 消耗点与 RiverNode 构造顺序逐字保持，节点入图顺序不变，辅助方法全部直调宿主原实现。"
            + "安全阀：提交点前异常即回落原方法执行，首次入图后异常原样上抛防重复入图。触发面：冷启动世界生成河流汇合图。";

        
        
        private const int ExpectedCodeSize = 1023;

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static FieldInfo riverCenterField;
        private static Func<TileMutatorWorker_River, Map, float, ValueTuple<Vector3, Vector3>> getMapEdgeNodes;
        private static Func<TileMutatorWorker_River, Vector3, Vector3, float, bool> isFlowingAToB;
        private static Func<TileMutatorWorker_River, RiverNode, Vector2, float> getTValue;
        private static Func<TileMutatorWorker_River, RiverNode, float, Vector2> getDisplacedPoint;
        private static bool resolved;
        private static string resolveError;

        private static long hits;
        private static long fallbacks;
        // ★ RimLean 特敏探针：Slot=manifest行号(710)，三槽真实分支见 Prefix（miss 结构性不存在）。
        private const int Slot = 709;

        // 线程内复用；嵌套重入时直接 new 兜底，不污染外层正在用的表。
        [ThreadStatic] private static List<SurfaceTile.RiverLink> scratchAll;
        [ThreadStatic] private static List<SurfaceTile.RiverLink> scratchWet;
        [ThreadStatic] private static List<SurfaceTile.RiverLink> scratchDry;
        [ThreadStatic] private static int scratchDepth;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(TileMutatorWorker_RiverConfluence), "GenerateRiverGraph", new[] { typeof(Map) });
                if (targetMethod == null) { resolveError = "G9207 目标方法缺失"; return; }

                MethodInfo mEdge = AccessTools.Method(typeof(TileMutatorWorker_River), "GetMapEdgeNodes", new[] { typeof(Map), typeof(float) });
                MethodInfo mFlow = AccessTools.Method(typeof(TileMutatorWorker_River), "IsFlowingAToB", new[] { typeof(Vector3), typeof(Vector3), typeof(float) });
                MethodInfo mT = AccessTools.Method(typeof(TileMutatorWorker_River), "GetTValue", new[] { typeof(RiverNode), typeof(Vector2) });
                MethodInfo mDisp = AccessTools.Method(typeof(TileMutatorWorker_River), "GetDisplacedPoint", new[] { typeof(RiverNode), typeof(float) });
                riverCenterField = AccessTools.Field(typeof(TileMutatorWorker_River), "riverCenter");
                if (mEdge == null || mFlow == null || mT == null || mDisp == null || riverCenterField == null)
                {
                    resolveError = "G9207 基类辅助成员缺失";
                    return;
                }
                getMapEdgeNodes = (Func<TileMutatorWorker_River, Map, float, ValueTuple<Vector3, Vector3>>)
                    Delegate.CreateDelegate(typeof(Func<TileMutatorWorker_River, Map, float, ValueTuple<Vector3, Vector3>>), mEdge);
                isFlowingAToB = (Func<TileMutatorWorker_River, Vector3, Vector3, float, bool>)
                    Delegate.CreateDelegate(typeof(Func<TileMutatorWorker_River, Vector3, Vector3, float, bool>), mFlow);
                getTValue = (Func<TileMutatorWorker_River, RiverNode, Vector2, float>)
                    Delegate.CreateDelegate(typeof(Func<TileMutatorWorker_River, RiverNode, Vector2, float>), mT);
                getDisplacedPoint = (Func<TileMutatorWorker_River, RiverNode, float, Vector2>)
                    Delegate.CreateDelegate(typeof(Func<TileMutatorWorker_River, RiverNode, float, Vector2>), mDisp);
                prefixMethod = typeof(G9207).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                resolveError = "G9207 解析异常：" + ex.GetType().Name;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9207 仅在宿主代际 1.7 上验证过";
            if (resolveError != null) return resolveError;
            if (targetMethod == null) return "G9207 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(TileMutatorWorker_RiverConfluence)) return "G9207 目标方法宿主类型不符";
            if (targetMethod.IsStatic) return "G9207 目标方法应为实例方法";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9207 目标方法返回类型异常";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Map)) return "G9207 目标方法签名异常";
            if (getMapEdgeNodes == null || isFlowingAToB == null || getTValue == null || getDisplacedPoint == null)
                return "G9207 基类辅助委托绑定失败";
            if (riverCenterField == null || riverCenterField.IsStatic) return "G9207 riverCenter 反射成员极性异常";
            if (prefixMethod == null) return "G9207 Prefix 方法签名异常";

            int codeSize;
            string normSha16, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                return "G9207 目标方法体读取失败：" + err;
            if (codeSize != ExpectedCodeSize)
                return "G9207 目标方法体长度漂移（现 " + codeSize + "，预期 " + ExpectedCodeSize + "）";

            // 自校准锚点：不硬编码历史计数，直接拿「方法体里对这些基类辅助方法的实际调用次数」对账。
            MethodInfo mEdge2 = AccessTools.Method(typeof(TileMutatorWorker_River), "GetMapEdgeNodes", new[] { typeof(Map), typeof(float) });
            MethodInfo mFlow2 = AccessTools.Method(typeof(TileMutatorWorker_River), "IsFlowingAToB", new[] { typeof(Vector3), typeof(Vector3), typeof(float) });
            int edgeCalls = CountToken(targetMethod, mEdge2);
            int flowCalls = CountToken(targetMethod, mFlow2);
            if (edgeCalls != 3) return "G9207 GetMapEdgeNodes 锚点数=" + edgeCalls + "，要求 3";
            if (flowCalls != 3) return "G9207 IsFlowingAToB 锚点数=" + flowCalls + "，要求 3";
            return null;
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte b0 = (byte)(t & 0xFF), b1 = (byte)((t >> 8) & 0xFF), b2 = (byte)((t >> 16) & 0xFF), b3 = (byte)((t >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        private static List<SurfaceTile.RiverLink> Take(ref List<SurfaceTile.RiverLink> slot, bool pooled)
        {
            List<SurfaceTile.RiverLink> list = pooled ? slot : null;
            if (list == null)
            {
                list = new List<SurfaceTile.RiverLink>(64);
                if (pooled) slot = list;
            }
            else
            {
                list.Clear();
            }
            return list;
        }

        private static bool Prefix(TileMutatorWorker_RiverConfluence __instance, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int depth = scratchDepth++;
            bool pooled = depth == 0;
            List<SurfaceTile.RiverLink> list = Take(ref scratchAll, pooled);
            List<SurfaceTile.RiverLink> wet = Take(ref scratchWet, pooled);
            List<SurfaceTile.RiverLink> dry = Take(ref scratchDry, pooled);
            bool committed = false;
            try
            {
                if (!ModsConfig.OdysseyActive) { if (meter) ModuleProbe.Hit(Slot); return false; }
                SurfaceTile casted;
                if (map.TileInfo.Isnt<SurfaceTile>(out casted)) { if (meter) ModuleProbe.Hit(Slot); return false; }

                List<SurfaceTile.RiverLink> rivers = casted.Rivers;
                int n = rivers.Count;
                for (int i = 0; i < n; i++) list.Add(rivers[i]);

                
                if (list.Count == 0) throw new InvalidOperationException("Sequence contains no elements");
                SurfaceTile.RiverLink item = list[0];
                int bestKey = ((SurfaceTile)item.neighbor.Tile).riverDist;
                for (int i = 1; i < list.Count; i++)
                {
                    SurfaceTile.RiverLink rl = list[i];
                    int key = ((SurfaceTile)rl.neighbor.Tile).riverDist;
                    if (key < bestKey) { bestKey = key; item = rl; }
                }
                list.Remove(item);

                
                SurfaceTile.RiverLink item2 = default(SurfaceTile.RiverLink);
                bool hasMax = false;
                float bestWidth = 0f;
                for (int i = 0; i < list.Count; i++)
                {
                    SurfaceTile.RiverLink rl = list[i];
                    if (rl.neighbor.Tile.WaterCovered) continue;
                    float w = rl.river.widthOnMap;
                    if (!hasMax || Comparer<float>.Default.Compare(w, bestWidth) > 0) { hasMax = true; bestWidth = w; item2 = rl; }
                }
                if (!hasMax) throw new InvalidOperationException("Sequence contains no elements");
                list.Remove(item2);

                
                for (int i = 0; i < list.Count; i++)
                {
                    SurfaceTile.RiverLink rl = list[i];
                    if (rl.neighbor.Tile.WaterCovered) dry.Add(rl); else wet.Add(rl);
                }

                float angle = Find.WorldGrid.GetHeadingFromTo(item2.neighbor.Tile.tile, item.neighbor.Tile.tile);
                Rot4 rot = Find.World.CoastDirectionAt(map.Tile);
                if (rot != Rot4.Invalid) angle = rot.AsAngle;

                ValueTuple<Vector3, Vector3> mapEdgeNodes = getMapEdgeNodes(__instance, map, angle);
                Vector3 item3 = mapEdgeNodes.Item1;
                Vector3 item4 = mapEdgeNodes.Item2;
                RiverNode riverNode = !isFlowingAToB(__instance, item3, item4, angle)
                    ? new RiverNode { start = item4, end = item3, width = item2.river.widthOnMap }
                    : new RiverNode { start = item3, end = item4, width = item2.river.widthOnMap };
                map.waterInfo.riverGraph.Add(riverNode);
                committed = true; // 自此入图副作用已发生：异常不得回落重跑原版（会重复 Add 并二次消耗 Rand）

                IntVec3 center = (IntVec3)riverCenterField.GetValue(__instance);
                float tValue = getTValue(__instance, riverNode, new Vector2(center.x, center.z));
                Vector3 vector = Vector2Utility.ToVector3(getDisplacedPoint(__instance, riverNode, tValue));

                for (int i = 0; i < wet.Count; i++)
                {
                    SurfaceTile.RiverLink rl = wet[i];
                    float heading = Find.WorldGrid.GetHeadingFromTo(rl.neighbor.Tile.tile, casted.tile);
                    ValueTuple<Vector3, Vector3> e = getMapEdgeNodes(__instance, map, heading);
                    Vector3 a = e.Item1;
                    Vector3 b = e.Item2;
                    if (isFlowingAToB(__instance, a, b, heading))
                        map.waterInfo.riverGraph.Add(new RiverNode { start = a, end = vector, width = rl.river.widthOnMap });
                    else
                        map.waterInfo.riverGraph.Add(new RiverNode { start = b, end = vector, width = rl.river.widthOnMap });
                }
                for (int i = 0; i < dry.Count; i++)
                {
                    SurfaceTile.RiverLink rl = dry[i];
                    float heading = Find.WorldGrid.GetHeadingFromTo(casted.tile, rl.neighbor.Tile.tile);
                    ValueTuple<Vector3, Vector3> e = getMapEdgeNodes(__instance, map, heading);
                    Vector3 a = e.Item1;
                    Vector3 b = e.Item2;
                    if (isFlowingAToB(__instance, a, b, heading))
                        map.waterInfo.riverGraph.Add(new RiverNode { start = vector, end = b, width = rl.river.widthOnMap });
                    else
                        map.waterInfo.riverGraph.Add(new RiverNode { start = vector, end = a, width = rl.river.widthOnMap });
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                if (committed) throw;
                fallbacks++;
                return true;
            }
            finally
            {
                if (pooled) { list.Clear(); wet.Clear(); dry.Clear(); }
                scratchDepth--;
            }
        }

        public static string Report()
        {
            return "G9207 命中=" + hits + "｜异常回落=" + fallbacks;
        }
    }
}
