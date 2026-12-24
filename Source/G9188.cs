// ============================================================================
// G9188 · 行星格点平均尺寸：同一次调用内重复的 IntGetTileCenter 结果复用
// ExactKey: Assembly-CSharp::RimWorld.Planet.PlanetLayer::CalculateAverageTileSize(
//   ref NativeArray<int> tileIDToNeighbors_offsets,
//   ref NativeArray<PlanetTile> tileIDToNeighbors_values,
//   ref NativeArray<int> tileIDToVerts_offsets,

//
// 当前实读（Assembly-CSharp.dll，rid=57191，STATIC=True）：

//   结构：外层 for 每个格子 i 先算一次 IntGetTileCenter(i)，
//         内层对邻接表里的每个邻居 j 再算一次 IntGetTileCenter(邻居 j 的 tileId)。
//   IntGetTileCenter 全库仅一个重载（rid=57196，STATIC=True，形参
//   tileIDToVerts_offsets/verts/tileID/center）；逐条实读其方法体：

//   无共享状态写入 ⇒ 对同一组入参是纯函数。
//
// 因此：同一次调用内，同一 tileId 的中心点必然是同一位模式的结果，可安全复用。
// 本模块用转译器把该方法体里两处 call IntGetTileCenter 重定向到带缓存的替身，
// 其余指令一条不动：double 累加顺序、累加次数计数、Length==0 提前返回 1f 全部原样。
// 缓存按调用代次失效（Prefix 每次进入该方法即推进代次），不跨调用、不跨帧持有。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Unity.Collections;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G9188", "行星格点平均尺寸中心点复用", 1, HostGen.V17)]
    public static class G9188
    {
        public static ModuleState State;
        // ★ RimLean 性能探针：Slot=模块清单行号（596）；计数点见本模块补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 595;
        public const string ContractId = "G9188.VC-RH-WORLD_PLANET_GEN_TRAVERSAL.average-tile-size-center-reuse.v1";
        public const string ContractDescription =
            "承载  ExactKey：行星世界生成期 PlanetLayer.CalculateAverageTileSize 对每个格子的邻接邻居逐个重算中心点。\n"
            + "消除的成本：同一次调用内以 tileId 为键复用 IntGetTileCenter 的结果（直映有界缓存，命中即跳过重算）。\n"
            + "严格等价依据：IntGetTileCenter 是纯函数（只读 NativeArray、只写 out 实参），同一 tileId 结果位模式相同；\n"
            + "本模块只替换被调者，不改任何指令次序，double 累加顺序与计数一字不动。\n"
            + "安全阀：State 未激活 / 非主线程 / 委托未绑定时一律走原方法；缓存每次进入方法即整体失效。\n"
            + "触发生效条件：行星图层初始化（InitializeLayer 唯一调用方）。";

        
        private const int ExpectedIlSize = 186;
        private const int ExpectedLocals = 12;
        private const int ExpectedCenterCallSites = 2;

        private const int CacheSlots = 256;
        private const int CacheMask = CacheSlots - 1;

        private const string TargetName = "CalculateAverageTileSize";
        private const string CenterName = "IntGetTileCenter";

        private delegate void IntGetTileCenterFn(
            ref NativeArray<int> tileIDToVerts_offsets,
            ref NativeArray<Vector3> verts,
            int tileID,
            out Vector3 center);

        private static MethodInfo targetMethod;
        private static MethodInfo centerMethod;
        private static MethodInfo replacementMethod;
        private static IntGetTileCenterFn centerFn;
        private static bool resolved;

        [ThreadStatic] private static int[] cacheKeys;
        [ThreadStatic] private static int[] cacheStamps;
        [ThreadStatic] private static Vector3[] cacheValues;
        [ThreadStatic] private static int cacheGeneration;

        private static long hits;
        private static long misses;
        private static long redirected;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                MethodInfo[] all = typeof(PlanetLayer).GetMethods(
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi.Name == TargetName)
                    {
                        if (mi.GetParameters().Length != 4) continue;
                        if (targetMethod != null) { targetMethod = null; break; }
                        targetMethod = mi;
                    }
                }
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi.Name == CenterName)
                    {
                        if (mi.GetParameters().Length != 4) continue;
                        if (centerMethod != null) { centerMethod = null; break; }
                        centerMethod = mi;
                    }
                }
                if (centerMethod != null)
                {
                    try
                    {
                        centerFn = (IntGetTileCenterFn)Delegate.CreateDelegate(typeof(IntGetTileCenterFn), centerMethod);
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9188", e);
                        centerFn = null;
                    }
                }
                replacementMethod = typeof(G9188).GetMethod(
                    "CachedIntGetTileCenter", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9188", e);
                targetMethod = null;
                centerMethod = null;
                centerFn = null;
                replacementMethod = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || centerFn == null || replacementMethod == null) return;
            MethodInfo prefix = typeof(G9188).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9188).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || transpiler == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefix),
                transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9188 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9188 目标 PlanetLayer.CalculateAverageTileSize 缺失或重载不唯一";
            if (!targetMethod.IsStatic) return "G9188 目标不是静态方法";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4) return "G9188 目标形参数=" + ps.Length + "，要求 4";
            for (int i = 0; i < ps.Length; i++)
            {
                if (!ps[i].ParameterType.IsByRef) return "G9188 第 " + i + " 形参不是 byref";
            }
            if (ps[0].ParameterType != typeof(NativeArray<int>).MakeByRefType())
                return "G9188 第 0 形参不是 ref NativeArray<int>";
            if (ps[3].ParameterType != typeof(NativeArray<Vector3>).MakeByRefType())
                return "G9188 第 3 形参不是 ref NativeArray<Vector3>";

            if (centerMethod == null) return "G9188 PlanetLayer.IntGetTileCenter 缺失或重载不唯一";
            if (!centerMethod.IsStatic) return "G9188 IntGetTileCenter 不是静态方法（实例方法须用 __instance）";
            ParameterInfo[] cp = centerMethod.GetParameters();
            if (cp.Length != 4) return "G9188 IntGetTileCenter 形参数=" + cp.Length + "，要求 4";
            if (!cp[3].ParameterType.IsByRef || cp[3].ParameterType.GetElementType() != typeof(Vector3))
                return "G9188 IntGetTileCenter 第 3 形参不是 out/ref Vector3";
            if (centerFn == null) return "G9188 IntGetTileCenter 委托绑定失败";
            if (replacementMethod == null) return "G9188 缓存替身方法缺失";

            MethodInfo prefix = typeof(G9188).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9188 Prefix 方法签名异常";

            int token = centerMethod.MetadataToken;
            if ((token & unchecked((int)0xFF000000)) != 0x06000000)
                return "G9188 锚点 token 不在 MethodDef 段，按数值比对 IL 操作数不成立";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9188 目标无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9188 目标 IL 不可读";
            if (il.Length != ExpectedIlSize) return "G9188 目标 IL 尺寸=" + il.Length + "，要求 " + ExpectedIlSize;
            if (body.LocalVariables.Count != ExpectedLocals)
                return "G9188 目标局部变量数=" + body.LocalVariables.Count + "，要求 " + ExpectedLocals;
            int sites = CountCallSites(il, token);
            if (sites != ExpectedCenterCallSites)
                return "G9188 IntGetTileCenter 调用点数=" + sites + "，要求 " + ExpectedCenterCallSites;
            return null;
        }

        private static int CountCallSites(byte[] il, int token)
        {
            int n = 0;
            byte b0 = (byte)token;
            byte b1 = (byte)(token >> 8);
            byte b2 = (byte)(token >> 16);
            byte b3 = (byte)(token >> 24);
            for (int i = 1; i + 4 <= il.Length; i++)
            {
                if (il[i - 1] == 0x28 && il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        private static bool Prefix()
        {
            if (State == null || !State.Active) return true;
            if (!Gate.MainThread) return true;
            try
            {
                if (cacheGeneration == int.MaxValue)
                {
                    if (cacheStamps != null) Array.Clear(cacheStamps, 0, cacheStamps.Length);
                    cacheGeneration = 0;
                }
                cacheGeneration++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9188", e);
                fallbacks++;
                return true;
            }
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                List<CodeInstruction> original = instructions as List<CodeInstruction>
                    ?? new List<CodeInstruction>(instructions);
                if (centerMethod == null || replacementMethod == null) return original;
                List<CodeInstruction> copy = new List<CodeInstruction>(original.Count);
                int n = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    if (ci.opcode == OpCodes.Call && ci.operand is MethodBase mb && Equals(mb, centerMethod))
                    {
                        CodeInstruction swapped = new CodeInstruction(OpCodes.Call, replacementMethod);
                        swapped.labels.AddRange(ci.labels);
                        copy.Add(swapped);
                        n++;
                    }
                    else
                    {
                        copy.Add(ci);
                    }
                }
                if (n == 0) return original;
                redirected = n;
                return copy;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9188", e);
                fallbacks++;
                return instructions;
            }
        }

        private static void CachedIntGetTileCenter(
            ref NativeArray<int> tileIDToVerts_offsets,
            ref NativeArray<Vector3> verts,
            int tileID,
            out Vector3 center)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || !Gate.MainThread || centerFn == null)
            {
                if (meter) ModuleProbe.Fallback(Slot); CallOriginal(ref tileIDToVerts_offsets, ref verts, tileID, out center);
                return;
            }
            try
            {
                if (cacheKeys == null)
                {
                    cacheKeys = new int[CacheSlots];
                    cacheStamps = new int[CacheSlots];
                    cacheValues = new Vector3[CacheSlots];
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9188", e);
                fallbacks++;
                CallOriginal(ref tileIDToVerts_offsets, ref verts, tileID, out center);
                return;
            }
            int slot = tileID & CacheMask;
            if (cacheStamps[slot] == cacheGeneration && cacheKeys[slot] == tileID)
            {
                center = cacheValues[slot];
                hits++;
                if (meter) ModuleProbe.Hit(Slot); return;
            }
            CallOriginal(ref tileIDToVerts_offsets, ref verts, tileID, out center);
            cacheStamps[slot] = cacheGeneration;
            cacheKeys[slot] = tileID;
            cacheValues[slot] = center;
            misses++;
            if (meter) ModuleProbe.Hit(Slot); }

        private static void CallOriginal(
            ref NativeArray<int> tileIDToVerts_offsets,
            ref NativeArray<Vector3> verts,
            int tileID,
            out Vector3 center)
        {
            IntGetTileCenterFn fn = centerFn;
            if (fn != null)
            {
                fn(ref tileIDToVerts_offsets, ref verts, tileID, out center);
                return;
            }
            MethodInfo mi = centerMethod;
            if (mi == null)
            {
                fallbacks++;
                center = default(Vector3);
                return;
            }
            object[] args = new object[] { tileIDToVerts_offsets, verts, tileID, null };
            mi.Invoke(null, args);
            center = (Vector3)args[3];
        }

        public static string Report()
        {
            return "G9188 重定向调用点=" + redirected + " 缓存命中=" + hits + " 未命中=" + misses + " 回退=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
