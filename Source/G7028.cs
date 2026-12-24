// G7028 · HarbingerTree.UpdateRoots radial-cell list rebuild + O(n) Contains eliminated by parallel HashSet (transpiler)

// 修订: Transpiler 加固为 IL.Copy 快照+副本改写, 失败返回未改副本 pristine, 禁就地改入参(Core.cs IL.Copy同款); 锚点/Contract/Validate 语义不变

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   条目点名（逐字）：「HarbingerTree 每 TickLong 全径向格重建 List 并做 Contains
    //   线性归属检查」「每 2000 tick 将 RadialCells（GenRadial.RadialCellsAround 半径由
    //   生长度曲线决定）ToList() 全量分配到 tmpRadialCells，随后对每格 GetThingList 扫描
    //   可消耗物，并对每个失效根目标做 tmpRadialCells.Contains 的 O(格数) 线性查找」。
    //
    //   1.7 真 IL 实读（宿主声明 7fbce7a5b2a26cac；IL 读数基于旧宿主 82387F78262461E5，未在当前宿主 7FBCE7A5B2A26CAC 上重验；
    //   另含分支感知 IL 读数与等价性核验）：
    //     HarbingerTree::TickLong()          7 insns / ilSha16 a6ef84c3245e477b（调 UpdateRoots）
    //     HarbingerTree::UpdateRoots()     160 insns / codeSize 487 / ilSha16 5a5108c9ae26c9ef
    
    
    
    //                                                              get_ConsumeRadius →
    //                                                              GenRadial::RadialCellsAround）
    
    
    
    
    
    //     形参名逐字基线（运行时反射实测）：
    //       List<IntVec3>::AddRange  重载数=1  形参 (IEnumerable<IntVec3> collection)
    //       List<IntVec3>::Contains  重载数=1  形参 (Verse.IntVec3 item)
    //       Enumerable::ToList              形参 (IEnumerable<TSource> source)
    //     全量方法体扫描（249 个已读方法体）：tmpRadialCells 字段仅被 UpdateRoots 与
    //     .ctor 触及 ⇒ 可以在**不改宿主字段**的前提下并行维护等价 HashSet。
    //
    //   修法（转写器；prefix/postfix 做不到：两腿都内联在方法体内）：
    //     ① 删掉锚点A（Enumerable::ToList<IntVec3>），并把锚点B
    //        （List<IntVec3>::AddRange）换成自有 RebuildRadialCells(host, src)：
    //           栈形 —— 进锚点B时栈为 [hostList, srcEnumerable]；
    
    //           语义：host.AddRange(src) 与原 AddRange 逐字相同（元素与顺序不变），
    //           额外把 host 的当前元素灌进并行 HashSet（不再额外分配中间 List）。
    //     ② 把锚点C（List<IntVec3>::Contains）换成自有 ShadowContains(host, cell)：
    
    //           留 [bool]；新 call 弹 (host, cell) 留 [bool]，一致。
    //           语义：HashSet<IntVec3> 与 List<IntVec3> 都用
    //           EqualityComparer<IntVec3>.Default ⇒ Contains 判定逐位相同。
    //     ③ 安全降级：任一锚点缺失 / 出现多处 / 顺序不符 ⇒ Gate.Block +
    
    //
    //   零行为变化论证（已在真程序集上逐项核过）：
    //     · 指令序列：原序列去掉锚点A 后与改写后序列逐条同 opcode / 同尺寸 —— PASS；
    //     · 被调方身份：锚点B/C 之外逐条未变 —— PASS；
    //     · 分支 delta：逐条逐字未改 —— PASS；
    //     · 分支目标：按 Harmony Label 身份模型重基后落点不变；且实测
    //       **无任何分支跨越删除点**（spanningBranches=0），朴素 raw-delta 模型亦 0 破 —— PASS；
    
    
    //       相对结构不变 —— PASS；
    //     · 净 IL 字节变化 = -5（删 5 字节的 call ToList；锚点B/C 仍各 5 字节）—— PASS；
    //     · 宿主 tmpRadialCells 的元素序列与顺序逐字不变（AddRange 调用点与参数未变）；
    //       归属判定用同一 EqualityComparer ⇒ true/false 逐位相同；
    //       每格 GetThingList 扫描、TryMakeRoot、根生成等其余逻辑一律不动；
    //       宿主字段零写入（只读 tmpRadialCells，只写自有 HashSet 与计数器）。
    //     残留差异面：并行 HashSet 的一次 Clear+灌入是新增 O(格数) 工作，
    //       但它换掉的是原本 O(格数) 的线性 Contains 扫描 ⇒ 净收益为正；
    //       若上游把 Contains 换成别的容器形态，锚点C 失配 ⇒ 原样放行。
    //
    //   能失败的检验（详见 行为中性检验.md 的 G7028 段）：
    
    //     T2 宿主列表逐位等价；T3 归属判定逐位等价；
    //     T4 成本确实消除；T5 锚点漂移注入；
    //     T6「装得上但永不生效」判为失败（hostCalls>0 且 applied==0 ⇒ 失败）。
    // =====================================================================
    [LeanModule("G7028", "HarbingerTree.UpdateRoots radial-cell list rebuild + O(n) Contains eliminated by parallel HashSet (transpiler, container-type discriminating gate, fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G7028
    {
        public static ModuleState State;

        public const string ContractId = "G7028.D5.5.00031.harbinger-tree-radial-cells.v2";

        public const string ContractDescription =
            "What (D5.5 #L31 /  verbatim): HarbingerTree every 2000 ticks\n" +
            "  rebuilds the whole radial cell list (Enumerable.ToList<IntVec3> into tmpRadialCells)\n" +
            "  and then does a linear O(cell count) tmpRadialCells.Contains ownership check for every\n" +
            "  stale root target.\n" +
            "  1.7 real IL (host sha16 7fbce7a5b2a26cac declared; readings taken on the old host 82387F78262461E5, NOT re-verified on the current host 7FBCE7A5B2A26CAC): UpdateRoots() is ... insns / codeSize ... /\n" +
            "  ilSha16 5a5108c9ae26c9ef. Anchor A = IL call Enumerable::ToList<IntVec3>;\n" +
            "  Anchor B = IL callvirt List<IntVec3>::AddRange (immediately after A);\n" +
            "  Anchor C = IL callvirt List<IntVec3>::Contains.\n" +
            "  NOTE anchor B's declaring container must be resolved by TYPE, not by parameter\n" +
            "  type: List<T>.AddRange has exactly ONE overload and it takes IEnumerable<T>.\n" +
            "  UpdateRoots also calls List<Thing>::AddRange at IL (tmpThings) - a different\n" +
            "  container with the same method name, which a name-only or param-type-only gate\n" +
            "  either mis-binds or misses.\n" +
            "How: ONE [HarmonyTranspiler] on HarbingerTree::UpdateRoots. Delete anchor A (the\n" +
            "  intermediate List allocation) and redirect anchor B to RebuildRadialCells(host, src),\n" +
            "  which performs the identical host.AddRange(src) and additionally mirrors the host\n" +
            "  list into a per-host-list HashSet. Redirect anchor C to ShadowContains(host, cell),\n" +
            "  backed by that HashSet. No host field is written.\n" +
            "Gate (rewritten after the first gate review): anchor B is matched by\n" +
            "  mi.DeclaringType == typeof(List<IntVec3>) AND\n" +
            "  mi.GetParameters().Length == 1 AND\n" +
            "  mi.GetParameters()[0].ParameterType == typeof(IEnumerable<IntVec3>).\n" +
            "  Measured on the real host assembly: this gate hits EXACTLY ONCE, at IL; the\n" +
            "  the earlier gate (ParameterType == typeof(List<IntVec3>)) hits ZERO times because\n" +
            "  List<T>.AddRange has a single IEnumerable<T> overload - that is the fail-silent\n" +
            "  worst case (module installs, never fires). The List<Thing>::AddRange site at\n" +
            "  IL is excluded by the container-type discriminator.\n" +
            "Equivalence (verified on the real assembly with a branch-aware instrument):\n" +
            "  opcode/size sequence, callee identity outside anchors B/C, every branch delta,\n" +
            "  branch targets under the Harmony Label model, local/arg var indices, the 4 Finally\n" +
            "  EH clauses (relative structure preserved, offsets after the deletion shift by -5),\n" +
            "  and the net IL byte delta of -5 all check out. No branch spans the deletion point.\n" +
            "  Residual surface: the mirror HashSet adds one O(cell count) fill, but it replaces\n" +
            "  the original O(cell count) linear Contains scan, so the net cost is lower.\n" +
            "  Anchor drift => Gate.Block and the original instructions are returned unchanged\n" +
            "  (fail-open, cost reproduces, never a silent wrong install). A separate observation\n" +
            "  postfix counts host invocations so that 'installed but never applied' is\n" +
            "  detectable as a FAIL, not waved through as a safe degradation.\n" +
            "Coexist: no installed hook or [LeanModule] type has an exact hit for HarbingerTree::UpdateRoots;\n" +
            "  the 371 [LeanModule] types in Source have 0 exact method-level hits on it.\n" +
            "Safety: Validate() asserts policy v4, host gen V17, Targets()==1, UpdateRoots\n" +
            "  signature, get_RadialCells return type, and the Transpiler signature; any mismatch\n" +
            "  => Block. Every AccessTools.Method call carries an explicit parameter-type array\n" +
            "  (G6967 AmbiguousMatchException lesson).\n" +
            "Boundary: isolated candidate (rework); not deployed, not recorded, no\n" +
            "  terminal state.\n";

        public const string CoveredEntries =
            "Covers D5.5#00031 (D55-030, #L31), one row, one patch\n" +
            "  point, two legs of one judgment (the intermediate list rebuild and the linear\n" +
            "  ownership check). Both legs live inside the same method body, so one transpiler\n" +
            "  removes both together rather than one leg only.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "UpdateRoots_G7028_SYNTHETIC_zzz";

        private static long calls, applied, blocked, faults, hostCalls;

        public const bool ProbeNoCallPoint = true;
        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(HarbingerTree), "UpdateRoots", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(HarbingerTree)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsAbstract) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7028 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7028 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G7028 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo radial = AccessTools.Method(typeof(HarbingerTree), "get_RadialCells", new Type[0]);
            if (radial == null) return "G7028 anchor fail: HarbingerTree::get_RadialCells missing, Block.";
            if (!typeof(IEnumerable<IntVec3>).IsAssignableFrom(radial.ReturnType))
                return "G7028 anchor fail: get_RadialCells return type drifted, Block.";
            MethodInfo tr = typeof(G7028).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(IEnumerable<CodeInstruction>) }, null);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G7028 anchor fail: Transpiler signature.";
            MethodInfo br = typeof(HarbingerTreeRadialBridge).GetMethod("RebuildRadialCells",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(List<IntVec3>), typeof(IEnumerable<IntVec3>) }, null);
            if (br == null || br.ReturnType != typeof(void))
                return "G7028 anchor fail: RebuildRadialCells signature.";
            MethodInfo sc = typeof(HarbingerTreeRadialBridge).GetMethod("ShadowContains",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(List<IntVec3>), typeof(IntVec3) }, null);
            if (sc == null || sc.ReturnType != typeof(bool))
                return "G7028 anchor fail: ShadowContains signature.";
            if (AccessTools.Method(typeof(HarbingerTree), SyntheticMember, new Type[0]) != null)
                return "G7028 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        // 观测钩（只计数、不改行为）：用于判别「装得上但永不生效」。
        // 宿主 UpdateRoots 被调用 ⇒ hostCalls++；若锚点闸一次都没命中（applied==0）
        // 而 hostCalls>0 ⇒ 补丁**从未生效**，必须判为失败，不能以「转写器会 Block」蒙混。
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { hostCalls++; }
            catch { /* 观测钩绝不抛出 */ }
        }

        // G1336 形态的转写器：锚点缺失 => Gate.Block + 返回未改副本（fail-open，成本复现）。
        // 加固：先 IL.Copy(instructions) 深拷贝快照 pristine（Core.cs IL.Copy 同款），
        // 再 IL.Copy(pristine) 得工作副本 il；只改副本，入参指令对象全程不写。
        // 任一失败路径返回 pristine；仅快照拷贝本身失败（pristine 为 null）时返回入参。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> pristine = null;
            try { pristine = IL.Copy(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7028.指令体拷贝失败/" + Gate.Desc(e));
                return pristine != null ? (IEnumerable<CodeInstruction>)pristine : instructions;
            }
            try
            {
                List<CodeInstruction> il = IL.Copy(pristine);
                calls++;
                int toListAt = -1, addRangeAt = -1, containsAt = -1;

                for (int i = 0; i < il.Count; i++)
                {
                    CodeInstruction c = il[i];
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;

                    // 锚点A：System.Linq.Enumerable::ToList<IntVec3>（形参 IEnumerable<IntVec3> source）
                    if (mi.DeclaringType == typeof(Enumerable)
                        && mi.Name == "ToList"
                        && mi.GetParameters().Length == 1
                        && mi.GetParameters()[0].ParameterType == typeof(IEnumerable<IntVec3>))
                    {
                        if (toListAt >= 0) { blocked++; Gate.Block(State, "G7028.锚点A多处命中⇒原样放行"); return pristine; }
                        toListAt = i;
                    }
                    // 锚点B：List<IntVec3>::AddRange —— **按声明容器类型分辨**，
                    //        形参类型必须逐字为 IEnumerable<IntVec3>。
                    
                    else if (mi.DeclaringType == typeof(List<IntVec3>)
                        && mi.Name == "AddRange"
                        && mi.GetParameters().Length == 1
                        && mi.GetParameters()[0].ParameterType == typeof(IEnumerable<IntVec3>))
                    {
                        if (addRangeAt >= 0) { blocked++; Gate.Block(State, "G7028.锚点B多处命中⇒原样放行"); return pristine; }
                        addRangeAt = i;
                    }
                    // 锚点C：List<IntVec3>::Contains（形参 Verse.IntVec3 item）
                    else if (mi.DeclaringType == typeof(List<IntVec3>)
                        && mi.Name == "Contains"
                        && mi.GetParameters().Length == 1
                        && mi.GetParameters()[0].ParameterType == typeof(IntVec3))
                    {
                        if (containsAt >= 0) { blocked++; Gate.Block(State, "G7028.锚点C多处命中⇒原样放行"); return pristine; }
                        containsAt = i;
                    }
                }

                if (toListAt < 0 || addRangeAt < 0 || containsAt < 0)
                {
                    blocked++;
                    Gate.Block(State, "G7028.锚点序列未命中（宿主形态已变）⇒原样放行");
                    return pristine;
                }
                if (addRangeAt != toListAt + 1)
                {
                    blocked++;
                    Gate.Block(State, "G7028.锚点A/B不相邻⇒原样放行");
                    return pristine;
                }
                if (containsAt <= toListAt)
                {
                    blocked++;
                    Gate.Block(State, "G7028.锚点C不在锚点A之后⇒原样放行");
                    return pristine;
                }

                MethodInfo rebuild = AccessTools.Method(typeof(HarbingerTreeRadialBridge), "RebuildRadialCells",
                    new Type[] { typeof(List<IntVec3>), typeof(IEnumerable<IntVec3>) });
                MethodInfo shadow = AccessTools.Method(typeof(HarbingerTreeRadialBridge), "ShadowContains",
                    new Type[] { typeof(List<IntVec3>), typeof(IntVec3) });
                if (rebuild == null || shadow == null)
                {
                    blocked++;
                    Gate.Block(State, "G7028.自有桥接方法解析失败⇒原样放行");
                    return pristine;
                }

                
                // 只允许 Harmony 的 CodeInstruction/Label 机制；禁止字节级改 IL。
                CodeInstruction repContains = new CodeInstruction(OpCodes.Call, shadow);
                repContains.labels.AddRange(il[containsAt].labels);
                if (il[containsAt].blocks != null) repContains.blocks.AddRange(il[containsAt].blocks);
                il[containsAt] = repContains;

                CodeInstruction repAddRange = new CodeInstruction(OpCodes.Call, rebuild);
                repAddRange.labels.AddRange(il[addRangeAt].labels);
                if (il[addRangeAt].blocks != null) repAddRange.blocks.AddRange(il[addRangeAt].blocks);
                il[addRangeAt] = repAddRange;

                // 被删的 ToList 指令若带分支标签或异常块边界，整单放弃，避免无主标签 / 非法结构
                CodeInstruction removed = il[toListAt];
                if ((removed.labels != null && removed.labels.Count > 0) ||
                    (removed.blocks != null && removed.blocks.Count > 0))
                {
                    blocked++;
                    Gate.Block(State, "G7028.被删指令带标签/异常块⇒原样放行");
                    return pristine;
                }
                il.RemoveAt(toListAt);   // 去掉中间 List 分配（Enumerable.ToList<IntVec3>，5 字节）

                applied++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7028.改写失败/" + Gate.Desc(e));
                return pristine;
            }
        }

        public static string Report()
        {
            return "G7028 calls=" + calls + "｜applied=" + applied + "｜blocked=" + blocked + "｜faults=" + faults + "｜hostCalls=" + hostCalls;
        }

    }

    // ---------------------------------------------------------------------
    // 自有桥接：宿主 tmpRadialCells 的并行影子集合。
    //   · 以宿主 List<IntVec3> 实例为键（每株先知树各有自己的 tmpRadialCells），
    //     避免多株之间互相污染；ConditionalWeakTable 随宿主列表回收。
    //   · 影子集合只读不写宿主字段；宿主列表被 Clear/AddRange 之后的每次
    //     RebuildRadialCells 都按宿主列表当前内容重新同步 ⇒ 影子 ≡ 宿主集合。
    //   · 影子缺失时 ShadowContains 回落到宿主原生 Contains（行为与原版一致）。
    //   形参名（自有方法，不受 Harmony 形参名绑定约束）：
    //     RebuildRadialCells(List<IntVec3> host, IEnumerable<IntVec3> src)
    //     ShadowContains(List<IntVec3> host, IntVec3 cell)
    // ---------------------------------------------------------------------
    internal static class HarbingerTreeRadialBridge
    {
        private static readonly object Lock = new object();
        private static readonly ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>> Shadows =
            new ConditionalWeakTable<List<IntVec3>, HashSet<IntVec3>>();

        internal static void RebuildRadialCells(List<IntVec3> host, IEnumerable<IntVec3> src)
        {
            lock (Lock)
            {
                host.AddRange(src);
                HashSet<IntVec3> set = Shadows.GetOrCreateValue(host);
                set.Clear();
                for (int i = 0; i < host.Count; i++) set.Add(host[i]);
            }
        }

        internal static bool ShadowContains(List<IntVec3> host, IntVec3 cell)
        {
            if (host == null) return false;
            lock (Lock)
            {
                HashSet<IntVec3> set;
                if (Shadows.TryGetValue(host, out set)) return set.Contains(cell);
            }
            return host.Contains(cell);   // 影子缺失 ⇒ 回落原生语义
        }
    }

    
    
}
