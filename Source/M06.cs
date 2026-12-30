using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("M06", "原序季节均温", 1, HostGen.V17), HarmonyPatch]
    public static class M06
    {
        public static ModuleState State;
        public const string ContractId = "M06.A0.seasonal-mean-order.v1";
        public const string ContractDescription = "原序季节均温缓存：按 (PlanetLayer, Tile 温度, 振幅, Twelfth, VEE 偏移位型) 记忆 AverageTemperatureAtTileForTwelfth 的结果；键不完整、层/瓦片越界或 VEE 字段失配时放行原逻辑。";
        private struct Capture { public M06Core.Cache Cache; public M06Core.Key Key; public bool Stamp; }
        private static ConditionalWeakTable<WorldGrid, M06Core.Cache> worlds = new ConditionalWeakTable<WorldGrid, M06Core.Cache>();
        // 惰性解析：字段缺失/类型不符时只置空 reader，由 Validate 给可读 Block 理由；不在 .cctor 抛 TypeInitializationException。
        private static Func<PlanetTile, int> layerIdReader;
        private static bool layerIdResolved;
        private static Func<PlanetTile, int> LayerId
        {
            get
            {
                if (!layerIdResolved)
                {
                    layerIdResolved = true;
                    try
                    {
                        var field = AccessTools.Field(typeof(PlanetTile), "layerId");
                        if (field == null || field.FieldType != typeof(int)) throw new MissingFieldException("PlanetTile.layerId");
                        var method = new DynamicMethod("RimLeanLayerId", typeof(int), new[] { typeof(PlanetTile) }, typeof(M06).Module, true);
                        var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarga_S, (byte)0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
                        layerIdReader = (Func<PlanetTile, int>)method.CreateDelegate(typeof(Func<PlanetTile, int>));
                    }
                    catch (Exception e)
                    {
                        Probe.ReportException(Slot, "M06", e);
                        layerIdReader = null;
                    }
                }
                return layerIdReader;
            }
        }
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(GenTemperature), "AverageTemperatureAtTileForTwelfth", new[] { typeof(PlanetTile), typeof(Twelfth) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            string[] names = { "GetTemperatureFromSeasonAtTile", "OffsetFromSeasonCycle", "SeasonalShiftAmplitudeAt",
                "LongLatOf", "DistanceFromEquatorNormalized", "DistanceFromEquator", "GetTileCenter", "IntGetTileCenter",
                "get_Item", "get_Layer", "get_Surface", "get_PlanetLayers", "get_Radius", "get_Tiles", "get_TilesCount",
                "get_UnsafeVerts", "get_UnsafeTileIDToVerts_offsets", "get_UnsafeTileIDToNeighbors_offsets" };
            return Gate.Methods(typeof(GenTemperature), typeof(WorldGrid), typeof(PlanetTile), typeof(PlanetLayer))
                .Where(m => names.Contains(m.Name)).Concat(Gate.Methods(typeof(SimpleCurve), typeof(SeasonUtility), typeof(TwelfthUtility)))
                .Concat(new MethodBase[] {
                    AccessTools.Method(typeof(Mathf), "Cos", new[] { typeof(float) }),
                    AccessTools.Method(typeof(Mathf), "RoundToInt", new[] { typeof(float) }) }).ToArray();
        }
        private static bool Finite(float x) { return !float.IsNaN(x) && !float.IsInfinity(x); }

        
        // 反射解析 VEE.VEE_GenTemperature_OffsetFromSeasonCycle_Patch 的两个私有静态
        
        // （沿 BuildLayerId 先例）。决策逻辑全部在 M06Core（与桌面测试同源编译）；
        
        
        private static class Vee
        {
            private const byte Unresolved = 255;
            private static byte state = Unresolved;
            private static Func<int> tickReader;
            private static Func<float> offsetReader;
            public static M06Core.VeeStatus Status
            { get { if (state == Unresolved) Resolve(); return (M06Core.VeeStatus)state; } }
            private static void Resolve()
            {
                try
                {
                    Type patchType = null;
                    foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                        if (!a.IsDynamic)
                        {
                            patchType = a.GetType("VEE.VEE_GenTemperature_OffsetFromSeasonCycle_Patch", false);
                            if (patchType != null) break;
                        }
                    if (patchType == null) { state = (byte)M06Core.VeeStatus.Absent; return; }
                    const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
                    FieldInfo tickField = patchType.GetField("lastOffsetCachedTick", flags);
                    FieldInfo offsetField = patchType.GetField("cachedOffset", flags);
                    if (tickField == null || offsetField == null || tickField.FieldType != typeof(int) ||
                        offsetField.FieldType != typeof(float))
                    { state = (byte)M06Core.VeeStatus.Broken; return; }
                    tickReader = BuildIntReader(tickField);
                    offsetReader = BuildFloatReader(offsetField);
                    state = (byte)M06Core.VeeStatus.Ready;
                }
                catch { state = (byte)M06Core.VeeStatus.Broken; }
            }
            private static Func<int> BuildIntReader(FieldInfo field)
            {
                var method = new DynamicMethod("RimLeanVeeTick", typeof(int), Type.EmptyTypes, typeof(M06).Module, true);
                var il = method.GetILGenerator(); il.Emit(OpCodes.Ldsfld, field); il.Emit(OpCodes.Ret);
                return (Func<int>)method.CreateDelegate(typeof(Func<int>));
            }
            private static Func<float> BuildFloatReader(FieldInfo field)
            {
                var method = new DynamicMethod("RimLeanVeeOffset", typeof(float), Type.EmptyTypes, typeof(M06).Module, true);
                var il = method.GetILGenerator(); il.Emit(OpCodes.Ldsfld, field); il.Emit(OpCodes.Ret);
                return (Func<float>)method.CreateDelegate(typeof(Func<float>));
            }
            
            public static bool TrySnapshot(out int tick, out int bits)
            {
                tick = 0; bits = 0;
                if (Status != M06Core.VeeStatus.Ready) return false;
                try { tick = tickReader(); bits = M06Core.FloatBits.Of(offsetReader()); return true; }
                catch { state = (byte)M06Core.VeeStatus.Broken; return false; }
            }
            // Postfix 盖章位型：Ready 直读（刷新后读数）；否则 0（Broken 时存储已被 Block 拦截）。
            public static int PostfixBits()
            {
                if (Status != M06Core.VeeStatus.Ready) return 0;
                try
                {
                    return M06Core.StampBits(M06Core.VeeStatus.Ready, true,
                        M06Core.FloatBits.Of(offsetReader()));
                }
                catch { state = (byte)M06Core.VeeStatus.Broken; return 0; }
            }
        }

        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 5;
        [HarmonyPrefix]
        private static bool Prefix(PlanetTile tile, Twelfth twelfth, ref float __result, out Capture __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            __state = default(Capture);
            if (!Gate.CanUse(State))
            { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (Current.Game == null || (int)twelfth >= 12 || tile.tileId < 0)
            { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (Find.World == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            WorldGrid grid = Find.WorldGrid;
            if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            PlanetLayer layer;
            var layerIdReader = LayerId;
            if (layerIdReader == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            int id = layerIdReader(tile);
            if (id < 0) layer = grid.Surface;
            else if (!grid.PlanetLayers.TryGetValue(id, out layer)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (layer == null || layer.Tiles == null || tile.tileId >= layer.Tiles.Count ||
                tile.tileId >= layer.TilesCount || !layer.UnsafeVerts.IsCreated ||
                !layer.UnsafeTileIDToVerts_offsets.IsCreated || tile.tileId >= layer.UnsafeTileIDToVerts_offsets.Length)
            { if (meter) ModuleProbe.Miss(Slot); return true; }
            var data = layer.Tiles[tile.tileId];
            var curve = TemperatureTuning.SeasonalTempVariationCurve;
            if (data == null || curve == null || curve.Points.Count == 0 || !Finite(data.temperature) ||
                !Finite(layer.Radius) || layer.Radius <= 0f) { if (meter) ModuleProbe.Miss(Slot); return true; }
            float amplitude = GenTemperature.SeasonalShiftAmplitudeAt(tile);
            if (!Finite(amplitude)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            
            // 判 Surface 与 VEE 同型（tile.LayerDef==PlanetLayerDefOf.Surface；layer 由
            // tile 解析而来，layer.Def 即 tile.LayerDef）。VEE 不在场→Legacy 与旧版同径。
            bool skipLookup = false, stamp = false;
            int veeBits = 0;
            var status = Vee.Status;
            if (status == M06Core.VeeStatus.Broken)
            { Gate.Block(State, "M06：VEE 温度补丁字段失配（fail-closed 放行）"); return true; }
            if (status == M06Core.VeeStatus.Ready && layer.Def == PlanetLayerDefOf.Surface)
            {
                var tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int veeTick, bits;
                if (!Vee.TrySnapshot(out veeTick, out bits))
                { Gate.Block(State, "M06：VEE 温度补丁读数失败（fail-closed 放行）"); return true; }
                var plan = M06Core.PlanFor(status, true, tm.TicksGame, veeTick);
                veeBits = M06Core.KeyBitsFor(plan, bits);
                skipLookup = plan == M06Core.Plan.ForceMiss;
                stamp = true;
            }
            var key = new M06Core.Key { Layer = layer, Tile = tile.tileId, Twelfth = (int)twelfth,
                Base = M06Core.FloatBits.Of(data.temperature), Amplitude = M06Core.FloatBits.Of(amplitude),
                Vee = veeBits };
            var cache = worlds.GetValue(grid, CreateCache);
            float value;
            if (!skipLookup && cache.TryGet(key, out value)) { State.Hits++; if (meter) ModuleProbe.Hit(Slot); __result = value; return false; }
            State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            __state = new Capture { Cache = cache, Key = key, Stamp = stamp };
            return true;
        }
        private static M06Core.Cache CreateCache(WorldGrid grid) { return new M06Core.Cache(); }
        [HarmonyPostfix]
        private static void Postfix(float __result, Capture __state, bool __runOriginal)
        {
            if (!__runOriginal || __state.Cache == null || !Gate.CanUse(State)) return;
            var key = __state.Key;
            if (__state.Stamp) key.Vee = Vee.PostfixBits();
            __state.Cache.Store(key, __result);
        }
        
        
        // 反射面（极性逐条实读）：RimWorld.Planet.PlanetTile.layerId = 实例 int 字段
        
        // TemperatureTuning.SeasonalTempVariationCurve、PlanetLayerDefOf.Surface = 静态字段；
        // RimWorld.Planet.PlanetLayer 的 Def/Tiles/TilesCount/UnsafeVerts/UnsafeTileIDToVerts_offsets/Radius
        // 全为实例属性；RimWorld.Planet.Tile.temperature = 实例 float 字段；
        // GenTemperature.SeasonalShiftAmplitudeAt(PlanetTile) = 静态。
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "M06仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t == null || t.Length != 1 || t[0] == null) return "M06原GenTemperature.AverageTemperatureAtTileForTwelfth(PlanetTile,Twelfth)签名缺失";
            MethodInfo host = t[0] as MethodInfo;
            if (host == null || !host.IsStatic || host.ReturnType != typeof(float)) return "M06原方法签名漂移（要求静态 float）";
            ParameterInfo[] ps = host.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(PlanetTile) || ps[1].ParameterType != typeof(Twelfth))
                return "M06原方法参数漂移（要求 PlanetTile,Twelfth）";
            FieldInfo layerId = AccessTools.Field(typeof(PlanetTile), "layerId");
            if (layerId == null || layerId.IsStatic || layerId.FieldType != typeof(int))
                return "M06 PlanetTile.layerId 字段缺失/极性不符（要求实例 int）";
            if (LayerId == null) return "M06 PlanetTile.layerId 访问器构建失败（要求实例 int）";
            FieldInfo curve = AccessTools.Field(typeof(TemperatureTuning), "SeasonalTempVariationCurve");
            if (curve == null || !curve.IsStatic) return "M06 TemperatureTuning.SeasonalTempVariationCurve 字段缺失或非静态";
            FieldInfo surface = AccessTools.Field(typeof(PlanetLayerDefOf), "Surface");
            if (surface == null || !surface.IsStatic) return "M06 PlanetLayerDefOf.Surface 字段缺失或非静态";
            string[] layerMembers = { "Def", "Tiles", "TilesCount", "UnsafeVerts", "UnsafeTileIDToVerts_offsets", "Radius" };
            for (int i = 0; i < layerMembers.Length; i++)
            {
                MethodInfo g = AccessTools.PropertyGetter(typeof(PlanetLayer), layerMembers[i]);
                if (g == null || g.IsStatic) return "M06 PlanetLayer." + layerMembers[i] + " 访问器缺失或极性不符";
            }
            FieldInfo temp = AccessTools.Field(typeof(RimWorld.Planet.Tile), "temperature");
            if (temp == null || temp.IsStatic || temp.FieldType != typeof(float)) return "M06 Tile.temperature 字段缺失/极性不符";
            MethodInfo amp = AccessTools.Method(typeof(GenTemperature), "SeasonalShiftAmplitudeAt", new[] { typeof(PlanetTile) });
            if (amp == null || !amp.IsStatic) return "M06 GenTemperature.SeasonalShiftAmplitudeAt(PlanetTile) 缺失或非静态";
            MethodInfo prefix = typeof(M06).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "M06 Prefix 缺失";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 4 || pp[0].ParameterType != typeof(PlanetTile) || pp[1].ParameterType != typeof(Twelfth) ||
                pp[2].ParameterType != typeof(float).MakeByRefType() || !pp[3].ParameterType.IsByRef)
                return "M06 Prefix 形参漂移（要求 PlanetTile,Twelfth,ref float,out Capture）";
            MethodInfo postfix = typeof(M06).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null || postfix.GetParameters().Length != 3 || postfix.GetParameters()[0].ParameterType != typeof(float) || postfix.GetParameters()[2].ParameterType != typeof(bool))
                return "M06 Postfix 缺失或形参漂移（要求 float,Capture,bool）";
            return null;
        }
        public static string Report()
        {
            return "M06 原序季节均温｜状态命中计数=" + (State != null ? State.Hits : 0) + "｜状态未命中计数=" + (State != null ? State.Misses : 0) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { worlds = new ConditionalWeakTable<WorldGrid, M06Core.Cache>(); }
    }
}
