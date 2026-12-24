// ============================================================================
// G9206 · 河流延伸：递归内层 LINQ（MaxBy/Where/MaxByWithFallback）改定长循环


// ----------------------------------------------------------------------------

//   RimWorld.Planet.WorldGenStep_Rivers::ExtendRiver(
//       float[] flow, List<PlanetTile>[] riverPaths, PlanetTile planetTile,



//   形参名（按元数据实读）：flow / riverPaths / planetTile / incomingRiver
//   目标方法的指令结构（编译器生成类 DisplayClass15_0 / DisplayClass15_1）：














//                     .Where(b => b.minFlow <= flow[d2.alternateRiver.tileId])






//   被调方现行语义：

//     Enumerable.Where<PlanetTile>(b__1)     = x != bestOutput（PlanetTile::op_Inequality）
//     Enumerable.Where<Branch>(b__2)         = !(minFlow > flow[alternateRiver.tileId])（cgt.un + ceq）
//     GenCollection::MaxByWithFallback<Branch,int>(seq, b => b.minFlow, null)
//                                           = 空序列返回 fallback(null)，否则同上取首个最大值
// ----------------------------------------------------------------------------
// 等价性边界：只把「LINQ 迭代器 + 委托 + 编译器闭包」换成同序定长循环：
//   · 枚举顺序、谓词求值顺序与次数、Rand.Value 调用点与次数、OverlayRiver 调用点与顺序、
//     递归调用点与顺序，全部逐字保持；
//   · 取最大用 Comparer<T>.Default 且严格更大才替换，与 MaxBy / MaxByWithFallback 逐位一致；
//   · 不写存档、不跨调用保留任何 PlanetTile 引用（本移植不缓存任何实体）。
//   异常面：若已产生可观测副作用（Rand/OverlayRiver）则原样抛出，绝不在副作用之后
//   回落原生重放（重放会二次消耗 Rand、改变世界生成结果）；仅有未产生副作用时才 return true。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9206", "河流延伸递归内层 LINQ 改定长循环", 2, HostGen.V17)]
    public static class G9206
    {
        public static ModuleState State;

        public const string ContractId = "G9206.S1P100.river-extend-inner-linq.v1";

        public const string ContractDescription =
            "改什么：RimWorld.Planet.WorldGenStep_Rivers::ExtendRiver(float[], List<PlanetTile>[], PlanetTile, RiverDef) " +
            "每次调用都为内层循环新建编译器闭包、Where 迭代器、MaxBy/MaxByWithFallback 委托与枚举器，且该方法是递归的，成本随河流长度叠加。" +
            "本模块把这几处 LINQ 整体换成同序定长循环。 " +
            "怎么改：Prefix 重放同一算法，取最大按 Comparer<T>.Default 且严格更大才替换（与 MaxBy 首个最大值胜出逐位一致），" +
            "分支过滤按 cgt.un+ceq 的等价写法 minFlow <= flow[tileId]。 " +
            "严格等价：枚举顺序、谓词求值次数、Rand.Value 调用点与次数、OverlayRiver 调用点与顺序、递归点与顺序逐字保持；不写存档、不跨调用保留任何引用。 " +
            "安全阀：形参缺件、下标越界、IL 结构不复位 ⇒ return true 回落原生；任何异常，若尚未产生可观测副作用则回落原生，" +
            "若已产生（Rand/OverlayRiver）则原样抛出，绝不重放。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        // ★ 性能探针：Slot=模块清单行号(602)，四态计数（进入/命中/未命中/回落）见 Prefix。
        private const int Slot = 601;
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
                targetMethod = AccessTools.Method(typeof(WorldGenStep_Rivers), "ExtendRiver",
                    new Type[]
                    {
                        typeof(float[]), typeof(List<PlanetTile>[]), typeof(PlanetTile), typeof(RiverDef)
                    });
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
                MethodInfo pre = typeof(G9206).GetMethod("Prefix",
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
                Gate.Block(State, "G9206安装失败/" + Gate.Desc(e));
            }
        }

        // ── 补丁实现 ─────────────────────────────────────────────────────────
        private static bool Prefix(float[] flow, List<PlanetTile>[] riverPaths,
            PlanetTile planetTile, RiverDef incomingRiver)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (flow == null || riverPaths == null || incomingRiver == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            int ti = planetTile.tileId;
            if (ti < 0 || ti >= riverPaths.Length) { if (meter) ModuleProbe.Miss(Slot); return true; }

            // 原方法在此处唯一的前置动作是分配闭包并写 d.flow，随后立即 return ⇒ 跳过等价。
            if (riverPaths[ti] == null)
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }

            bool touched = false;
            try
            {
                Extend(flow, riverPaths, planetTile, incomingRiver, ref touched);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                if (touched) throw;   // 已产生副作用：绝不重放，原样抛出
                Gate.Block(State, "G9206河流延伸/" + Gate.Desc(e));
                return true;         // 尚无副作用：fail-safe 回落原生
            }
        }

        private static void Extend(float[] flow, List<PlanetTile>[] riverPaths,
            PlanetTile planetTile, RiverDef incomingRiver, ref bool touched)
        {
            List<PlanetTile> src = riverPaths[planetTile.tileId];
            if (src == null) return;
            if (src.Count == 0)
                throw new InvalidOperationException("Sequence contains no elements");   // 与 Enumerable.MaxBy 同型同义

            PlanetTile best = MaxByFlow(src, flow);

            RiverDef river = incomingRiver;
            while (river != null && river.degradeThreshold > flow[best.tileId])
                river = river.degradeChild;

            if (river != null)
            {
                touched = true;
                Find.WorldGrid.OverlayRiver(planetTile, best, river);
                Extend(flow, riverPaths, best, river, ref touched);
            }

            if (incomingRiver.branches == null) return;

            foreach (PlanetTile t in riverPaths[planetTile.tileId])
            {
                if (!(t != best)) continue;

                RiverDef.Branch branch = null;
                bool hasBranch = false;
                int bestKey = 0;
                foreach (RiverDef.Branch b in incomingRiver.branches)
                {
                    if (!((float)b.minFlow <= flow[t.tileId])) continue;
                    if (!hasBranch || Comparer<int>.Default.Compare(b.minFlow, bestKey) > 0)
                    {
                        branch = b;
                        bestKey = b.minFlow;
                        hasBranch = true;
                    }
                }

                if (branch != null && Rand.Value < branch.chance)
                {
                    touched = true;
                    Find.WorldGrid.OverlayRiver(planetTile, t, branch.child);
                    Extend(flow, riverPaths, t, branch.child, ref touched);
                }
            }
        }

        // 与 Enumerable.MaxBy<PlanetTile,float> 同语义：Comparer<float>.Default、严格更大才替换。
        private static PlanetTile MaxByFlow(List<PlanetTile> list, float[] flow)
        {
            PlanetTile best = default(PlanetTile);
            float bestKey = 0f;
            bool has = false;
            foreach (PlanetTile t in list)
            {
                float key = flow[t.tileId];
                if (!has || Comparer<float>.Default.Compare(key, bestKey) > 0)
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
        }

        public static string Report()
        {
            return "G9206 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }

        public static string Diagnostics() { return Report(); }

        
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9206宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodInfo target = ResolveTarget();
            if (target == null)
                return "G9206目标方法缺失：WorldGenStep_Rivers::ExtendRiver(float[],List<PlanetTile>[],PlanetTile,RiverDef) 解析不到";
            if (target.IsStatic)
                return "G9206极性失败：ExtendRiver 为静态方法，与实例靶绑定不符";

            
            ParameterInfo[] ps = target.GetParameters();
            Type[] want = new Type[] { typeof(float[]), typeof(List<PlanetTile>[]), typeof(PlanetTile), typeof(RiverDef) };
            if (ps.Length != want.Length)
                return "G9206锚点①失败：形参数=" + ps.Length + "，要求 " + want.Length;
            for (int i = 0; i < want.Length; i++)
                if (ps[i].ParameterType != want[i])
                    return "G9206锚点①失败：第" + (i + 1) + "个形参类型=" + ps[i].ParameterType.Name + "，要求 " + want[i].Name;
            if (target.ReturnType != typeof(void))
                return "G9206锚点①失败：返回类型=" + target.ReturnType.Name + "，要求 void";

            // 锚点②：精确签名在宿主类型上必须唯一（同名重载逐个核，不按方法名假定）。
            MethodInfo[] all = typeof(WorldGenStep_Rivers).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int exact = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "ExtendRiver") continue;
                ParameterInfo[] q = all[i].GetParameters();
                if (q.Length != want.Length) continue;
                bool same = true;
                for (int j = 0; j < want.Length; j++) if (q[j].ParameterType != want[j]) { same = false; break; }
                if (same) exact++;
            }
            if (exact != 1) return "G9206锚点②失败：精确签名匹配数=" + exact + "，要求 1";

            // 锚点③：宿主被读写的字段实例、非静态、且是集合类型（branches）。
            FieldInfo branches = typeof(RiverDef).GetField("branches",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            if (branches == null) return "G9206锚点③失败：RiverDef.branches 字段缺失";
            if (branches.IsStatic) return "G9206锚点③失败：RiverDef.branches 是静态字段";
            if (!branches.FieldType.IsGenericType)
                return "G9206锚点③失败：RiverDef.branches 不是泛型集合类型";

            // 锚点④：Prefix 签名在位。
            MethodInfo pre = typeof(G9206).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9206锚点④失败：Prefix 缺失或返回类型不是 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != want.Length)
                return "G9206锚点④失败：Prefix 形参数=" + pp.Length + "，要求 " + want.Length;
            for (int i = 0; i < want.Length; i++)
                if (pp[i].ParameterType != want[i])
                    return "G9206锚点④失败：Prefix 第" + (i + 1) + "个形参类型不符";

            // 锚点⑤：方法体结构自校准（自指关系，不写死历史计数）：
            //        递归调用次数必须等于 OverlayRiver 调用次数（每个叠加点之后必有一次递归），
            //        且 MethodSpec 调用恰 4 处（MaxBy / Where / Where / MaxByWithFallback）。
            List<string> ops = Decode(target);
            if (ops == null) return "G9206锚点⑤失败：方法体 IL 解码不可读";
            int recursive = 0, overlay = 0, ms = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                string o = ops[i];
                if (o.StartsWith("call|0x2B|") || o.StartsWith("callvirt|0x2B|")) ms++;
                if (o.EndsWith("::ExtendRiver") && o.StartsWith("call|0x06|")) recursive++;
                if (o.EndsWith("::OverlayRiver")) overlay++;
            }
            if (ms != 4) return "G9206锚点⑤失败：MethodSpec 调用数=" + ms + "，要求 4";
            if (recursive < 1) return "G9206锚点⑤失败：未找到自递归调用";
            if (recursive != overlay)
                return "G9206锚点⑤失败：递归调用数=" + recursive + " 与 OverlayRiver 数=" + overlay + " 不配对";

            // 锚点⑥（负对照）：同一解码器对 Report()（确知不含 MethodSpec 调用）必须得 0。
            MethodInfo rep = typeof(G9206).GetMethod("Report",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            List<string> neg = rep == null ? null : Decode(rep);
            if (neg == null) return "G9206锚点⑥失败：负对照方法不可解码";
            int negMs = 0;
            for (int i = 0; i < neg.Count; i++)
                if (neg[i].StartsWith("call|0x2B|") || neg[i].StartsWith("callvirt|0x2B|")) negMs++;
            if (negMs != 0) return "G9206锚点⑥失败（判据空转）：负对照 MethodSpec 数=" + negMs + "，要求 0";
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
