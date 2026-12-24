// ============================================================================
// G9205 · 古道候选路径生成：去除 Where/ToList/MinBy 的迭代器与委托分配


// ----------------------------------------------------------------------------

//   RimWorld.Planet.WorldGenStep_AncientRoads::GenerateProspectiveRoads(PlanetLayer)


//   目标方法的指令结构：





















//     b__0(t) = t != current && Math.Abs(grid.GetHeadingFromTo(current, t) - ang)
//                              < this.maximumSiteCurve
//     b__1(t) = grid.ApproxDistanceInTiles(current, t)
// ----------------------------------------------------------------------------
// 等价性边界：只把「每轮 Where(...).ToList() 建新表 + MinBy 建枚举器/委托」
//   换成同一候选序列上的原地紧凑过滤 + 一次线性取最小：
//     · 候选枚举顺序、谓词求值次数与顺序、GetHeadingFromTo 调用次数与顺序逐字不变；
//     · 取最小用 Comparer<float>.Default，且严格小于才替换 ⇒ 与 Enumerable.MinBy
//       的「首个最小值胜出」逐位一致（含 NaN 的排序语义）；
//     · 不碰 Rand、不写存档、不跨调用保留任何 PlanetTile 引用（finally 必 Clear）。
//   唯一不对称面：若宿主中途抛异常，本模块先回落原生执行，异常仍由原生原样抛出。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9205", "古道候选路径生成去除 LINQ 迭代器与委托分配", 2, HostGen.V17)]
    public static class G9205
    {
        public static ModuleState State;

        public const string ContractId = "G9205.S1P100.ancient-roads-prospective-paths.v1";

        public const string ContractDescription =
            "改什么：RimWorld.Planet.WorldGenStep_AncientRoads::GenerateProspectiveRoads(PlanetLayer) " +
            "在 O(站点数^2) 的双层循环里，每轮 while 都重建 Where 迭代器、委托与 ToList 新表，再用 MinBy 建枚举器取最近候选。" +
            "本模块把这些 LINQ 机制整体换成同一候选序列上的原地紧凑过滤 + 一次线性取最小。 " +
            "怎么改：Prefix 重放同一算法（候选顺序、谓词求值顺序、heading 调用顺序逐字不变），候选表用 [ThreadStatic] 复用缓冲，" +
            "取最小按 Comparer<float>.Default 且严格小于才替换（与 Enumerable.MinBy 首个最小值胜出逐位一致）。 " +
            "严格等价：返回值与每一条 path 的元素顺序 100% 一致；不碰 Rand、不读不写存档、不跨调用保留 Tile 引用（finally 必 Clear）。 " +
            "安全阀：目标方法/字段解析不到、IL 结构不复位、任何异常 ⇒ 一律 return true 回落原生执行；嵌套重入时改用局部表，不污染外层缓冲。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        // [ThreadStatic] 复用缓冲：只在单次调用内使用，finally 内 Clear 释放全部 Tile 引用，绝不跨调用保留。
        [ThreadStatic] private static List<PlanetTile> scratch;
        [ThreadStatic] private static int scratchDepth;

        private static long hits;
        private static long guardedFallbacks;
        // ★ 性能探针：Slot=模块清单行号(793)，四态计数（进入/命中/未命中/回落）见 Prefix。
        private const int Slot = 792;
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        // ── 目标解析 ─────────────────────────────────────────────────────────
        private static MethodInfo ResolveTarget()
        {
            if (resolved) return targetMethod;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(WorldGenStep_AncientRoads),
                    "GenerateProspectiveRoads", new Type[] { typeof(PlanetLayer) });
            }
            catch (Exception)
            {
                targetMethod = null;
            }
            return targetMethod;
        }

        public static MethodBase[] Targets()
        {
            MethodInfo m = ResolveTarget();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // ── 安装（显式 Install，由 Core 调用）─────────────────────
        public static void Install(Harmony harmony)
        {
            try
            {
                MethodInfo target = ResolveTarget();
                MethodInfo pre = typeof(G9205).GetMethod("Prefix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || target == null || pre == null)
                {
                    guardedFallbacks++;
                    return;
                }
                harmony.Patch(target, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9205安装失败/" + Gate.Desc(e));
            }
        }

        // ── 补丁实现：实例靶，__instance 取宿主私有状态 ──────────────────────
        private static bool Prefix(WorldGenStep_AncientRoads __instance, PlanetLayer layer,
            ref List<List<PlanetTile>> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            List<PlanetTile> sites;
            try
            {
                sites = Find.World.genData.ancientSites[layer];
            }
            catch (Exception)
            {
                return true;   // 原方法在该处会原样抛出，交还原生
            }
            if (sites == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            List<PlanetTile> buf;
            bool ownsScratch;
            if (scratchDepth == 0)
            {
                if (scratch == null) scratch = new List<PlanetTile>();
                buf = scratch;
                ownsScratch = true;
                scratchDepth = 1;
            }
            else
            {
                // 嵌套重入：绝不复用外层缓冲，改用局部表兜底。
                buf = new List<PlanetTile>();
                ownsScratch = false;
            }

            try
            {
                WorldGrid grid = Find.World.grid;
                float maxCurve = __instance.maximumSiteCurve;
                List<List<PlanetTile>> result = new List<List<PlanetTile>>();
                for (int i = 0; i < sites.Count; i++)
                {
                    PlanetTile start = sites[i];
                    for (int j = 0; j < sites.Count; j++)
                    {
                        List<PlanetTile> path = new List<PlanetTile>();
                        path.Add(start);
                        buf.Clear();
                        buf.AddRange(sites);
                        float ang = grid.GetHeadingFromTo(start, sites[j]);
                        PlanetTile current = start;
                        while (true)
                        {
                            int keep = 0;
                            int n = buf.Count;
                            for (int k = 0; k < n; k++)
                            {
                                PlanetTile t = buf[k];
                                if (t != current
                                    && Math.Abs(grid.GetHeadingFromTo(current, t) - ang) < maxCurve)
                                {
                                    buf[keep++] = t;
                                }
                            }
                            if (keep < n) buf.RemoveRange(keep, n - keep);
                            if (buf.Count == 0) break;
                            PlanetTile next = MinByDistance(buf, current, grid);
                            ang = grid.GetHeadingFromTo(current, next);
                            current = next;
                            path.Add(current);
                        }
                        result.Add(path);
                    }
                }
                __result = result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9205古道候选路径/" + Gate.Desc(e));
                return true;   // fail-safe：任何异常都回落原生执行
            }
            finally
            {
                buf.Clear();
                if (ownsScratch) scratchDepth = 0;
            }
        }

        // 与 Enumerable.MinBy<PlanetTile,float> 同语义：Comparer<float>.Default、严格更小才替换。
        private static PlanetTile MinByDistance(List<PlanetTile> list, PlanetTile current, WorldGrid grid)
        {
            bool has = false;
            PlanetTile best = default(PlanetTile);
            float bestKey = 0f;
            for (int k = 0; k < list.Count; k++)
            {
                PlanetTile t = list[k];
                float key = grid.ApproxDistanceInTiles(current, t);
                if (!has || Comparer<float>.Default.Compare(key, bestKey) < 0)
                {
                    best = t;
                    bestKey = key;
                    has = true;
                }
            }
            return best;
        }

        public static void Clear()
        {
            hits = guardedFallbacks = 0;
            if (scratch != null) scratch.Clear();
        }

        public static string Report()
        {
            return "G9205 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " scratchDepth=" + scratchDepth
                 + " scratchCap=" + (scratch == null ? 0 : scratch.Capacity);
        }

        public static string Diagnostics() { return Report(); }

        
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9205宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodInfo target = ResolveTarget();
            if (target == null)
                return "G9205目标方法缺失：WorldGenStep_AncientRoads::GenerateProspectiveRoads(PlanetLayer) 解析不到";
            if (target.IsStatic)
                return "G9205极性失败：GenerateProspectiveRoads 为静态方法，与实例靶绑定不符";

            // 锚点①：形参面与返回类型（运行时反射实读）。
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(PlanetLayer))
                return "G9205锚点①失败：形参不是唯一的 PlanetLayer，实为 " + ps.Length + " 个";
            if (target.ReturnType != typeof(List<List<PlanetTile>>))
                return "G9205锚点①失败：返回类型=" + target.ReturnType.Name + "，要求 List<List<PlanetTile>>";

            // 锚点②：精确签名在宿主类型上必须唯一（同名重载逐个核，不按方法名假定）。
            MethodInfo[] all = typeof(WorldGenStep_AncientRoads).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int exact = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "GenerateProspectiveRoads") continue;
                ParameterInfo[] q = all[i].GetParameters();
                if (q.Length == 1 && q[0].ParameterType == typeof(PlanetLayer)) exact++;
            }
            if (exact != 1) return "G9205锚点②失败：精确签名匹配数=" + exact + "，要求 1";

            // 锚点③：宿主状态字段（Prefix 读取它做角度阈值）存在、实例、且为 float。
            FieldInfo curve = typeof(WorldGenStep_AncientRoads).GetField("maximumSiteCurve",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            if (curve == null) return "G9205锚点③失败：maximumSiteCurve 字段缺失";
            if (curve.IsStatic) return "G9205锚点③失败：maximumSiteCurve 是静态字段，与实例读取不符";
            if (curve.FieldType != typeof(float)) return "G9205锚点③失败：maximumSiteCurve 类型=" + curve.FieldType.Name + "，要求 float";

            // 锚点④：Prefix 签名在位（bool 返回 + 宿主类型/形参/ref __result）。
            MethodInfo pre = typeof(G9205).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9205锚点④失败：Prefix 缺失或返回类型不是 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3 || pp[0].ParameterType != typeof(WorldGenStep_AncientRoads)
                || pp[1].ParameterType != typeof(PlanetLayer)
                || pp[2].ParameterType != typeof(List<List<PlanetTile>>).MakeByRefType())
                return "G9205锚点④失败：Prefix 形参面不符（要求 宿主, PlanetLayer, ref List<List<PlanetTile>>）";

            // 锚点⑤：方法体结构自校准 —— MethodSpec 调用恰好 3 处（Where/ToList/MinBy），
            
            List<string> ops = Decode(target);
            if (ops == null) return "G9205锚点⑤失败：方法体 IL 解码不可读";
            List<int> ms = new List<int>();
            for (int i = 0; i < ops.Count; i++)
                if (ops[i].StartsWith("call|0x2B|") || ops[i].StartsWith("callvirt|0x2B|")) ms.Add(i);
            if (ms.Count != 3) return "G9205锚点⑤失败：MethodSpec 调用数=" + ms.Count + "，要求 3";
            if (ms[1] != ms[0] + 1) return "G9205锚点⑤失败：Where 与 ToList 不相邻";
            if (ms[2] + 1 >= ops.Count || !ops[ms[2] + 1].StartsWith("stloc"))
                return "G9205锚点⑤失败：MinBy 之后不是 stloc";

            // 锚点⑥（负对照）：同一解码器对 Report()（确知不含 MethodSpec 调用）必须得 0，
            //        否则计数器在空转，锚点⑤ 的 3 不成立。
            MethodInfo rep = typeof(G9205).GetMethod("Report",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            List<string> neg = rep == null ? null : Decode(rep);
            if (neg == null) return "G9205锚点⑥失败：负对照方法不可解码";
            int negMs = 0;
            for (int i = 0; i < neg.Count; i++)
                if (neg[i].StartsWith("call|0x2B|") || neg[i].StartsWith("callvirt|0x2B|")) negMs++;
            if (negMs != 0) return "G9205锚点⑥失败（判据空转）：负对照 MethodSpec 数=" + negMs + "，要求 0";
            return null;
        }

        
        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            twoByteOps = two;
            oneByteOps = one;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }

        // 返回逐指令的 "opname" 或 "opname|0x表号|被调者"，失败返回 null。
        private static List<string> Decode(MethodBase host)
        {
            if (host == null) return null;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return null; }
            if (body == null) return null;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return null;
            EnsureOpcodeTable();
            List<string> outp = new List<string>();
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                byte b = il[i++];
                if (b == 0xFE)
                {
                    if (i >= il.Length) return null;
                    op = twoByteOps[il[i++]];
                }
                else
                {
                    op = oneByteOps[b];
                }
                if (op.Size == 0) return null;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return null;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    int table = (tok >> 24) & 0xFF;
                    string callee = "?";
                    try
                    {
                        MethodBase mb = host.Module.ResolveMethod(tok, null, null);
                        if (mb != null) callee = (mb.DeclaringType == null ? "?" : mb.DeclaringType.Name) + "::" + mb.Name;
                    }
                    catch (Exception) { callee = "?"; }
                    outp.Add(op.Name + "|0x" + table.ToString("X2") + "|" + callee);
                }
                else
                {
                    outp.Add(op.Name);
                }
                if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return null;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    continue;
                }
                i += OperandSize(op);
            }
            return outp;
        }
    }
}
