using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    //
    // 本模块消除的成本：条目 QC-013 点名的「GenPath.ResolvePathMode 在单次 CanReach 内
    // 被重复执行两次（ClosestTouch 展开成本翻倍）」。
    //
    // 1.7 IL 实读（复用 S042 模块已验证的解码器，只读复用、未改未重写；三条硬门全过：
    
    
    
    //   正对照 Verse.Game::UpdatePlay=41、LetterStack::LetterStackTick=38 与已知值一致；
    //   负对照 4 条编造成员全部精确返回 0）：
    //
    //   ▸ 重复是真的，且是**结构性**的，不是「看起来像」：
    //     Verse.Reachability::CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)
    //     共 362 条指令，其中 ResolvePathMode 被调用**两次**，且两次输入逐项相同：
    
    
    
    
    //             CanReachImmediate 内那次是独立求值，不复用 CanReach 的结果、其改写也不回流到 CanReach。
    
    
    //     ⇒ 两次的 (pawn, TargetInfo, 进入时的 peMode 入值) 完全一致。
    
    //     递归帧内部同样跑 ①②，于是单次顶层 CanReach 最多执行 ResolvePathMode **三次**。
    //   ▸ 真正的成本在 ResolvePathMode 的 ClosestTouch 分支：
    
    //       `if (*mode == 3) { *mode = ResolveClosestTouchPathMode(pawn, ti.Map(), ti.Cell()); }`
    //     ResolveClosestTouchPathMode 只有 **9 条指令**，本体就是
    //       `ShouldNotEnterCell(pawn,map,target) ? PathEndMode.Touch(2) : PathEndMode.TouchClose(1)`
    //     ⇒ 「ClosestTouch 展开」的真实成本就是 ShouldNotEnterCell 的调用。
    //   ▸ ShouldNotEnterCell 共 46 条指令，是**纯谓词**（已逐条实读 IL）：
    //       Map.pathing.For(pawn).pathGrid.Cost(cell) > 30 → true
    //       GenGrid.Walkable(cell,map)                  → false 则 true
    //       ForbidUtility.IsForbidden(cell,pawn)         → true 则 true
    //       GridsUtility.GetEdifice(cell,map) as Building_Door
    //           → IsForbidden(door,pawn) → true 则 true
    //           → door.PawnCanOpen(pawn) 为 false 则 true
    
    //     没有分配、没有日志。⇒ 它是可在同一查询作用域内记忆化的纯读。
    //
    // 改什么（只省掉重复的那一次求值，不改任何判定顺序）：
    //   · Install(Harmony) 挂两个点：
    //       (1) GenPath.ResolveClosestTouchPathMode —— 前缀查记忆，命中即直接给原结果、
    //           跳过原方法；未命中则放行原方法，后缀把结果记进记忆。
    //       (2) Reachability.CanReach(4 参) —— 前缀把作用域深度 +1，终结器把深度 -1
    //           并在最外层返回时清空记忆。
    //   ⇒ 记忆的生存期被**严格**限定在「最外层 CanReach 进入到它返回」这一段调用栈内。
    //      CanReach 之外的调用（Pawn_PathFollower::StartPath 等另 2 个调用点，
    //      ReachabilityWithinRegion::ThingFromRegionListerReachable 经 BFS 的那一个）
    //      要么在作用域内、要么深度为 0 直接放行，都不会跨查询携带旧状态。
    //
    // 为什么这在结构上不可能改行为（不是「实测没差别」，是「语义可证等价」）：
    //   ① 被记忆的 ShouldNotEnterCell 在 1.7 上是纯读（Validate 里用**负对照**把这一点
    //      做成硬断言：其方法体内的「字段/静态/数组写入类指令」命中数必须恰为 0，
    //      否则 Gate.Block 本模块、补丁不装）。
    //   ② 两次求值之间夹着的代码全是只读：CanReachImmediate 的 ThingOwner.Contains ×4、
    //      SpawnedOrAnyParentSpawned、MapHeld、ThingDef.size、IntVec3.op_Equality、
    //      GenAdj.IsInside、TouchPathEndModeUtility.IsAdjacentOrInsideAndAllowedToTouch；
    //      CanReach 的 LocalTargetInfo::get_IsValid、GenGrid::InBounds、DistirctAtFast。
    //      没有任何一步会改 pathGrid / GenGrid / Forbid / ThingGrid / 门的 PawnCanOpen。
    //   ③ CanReach 全程不产生世界变更（它是纯查询：只写自身的 startingRegions /
    //      destRegions / reachedIndex / pathGrid 字段这些**实例内记账**），
    //      因此整个 CanReach 调用栈内 PathGrid.Cost / GenGrid.Walkable 的取值不变。
    //   ④ 记忆键是 (pawn, map, cell) 三元组，同一作用域内不同 cell 各自独立，
    //      不同 pawn 各自独立 ⇒ 命中条件与「重复的那一次」严格对应，不会串味。
    //   ⑤ 命中时**原样回放**已算出的 PathEndMode 枚举值（Touch=2 / TouchClose=1），
    //      不是重新判定 ⇒ 调用方拿到的返回值与原版逐位相同。
    //
    // R1（看路径不看方法名）：本条点名的 5 个成员里，成本唯一发生地是
    //   ShouldNotEnterCell（经 ResolveClosestTouchPathMode 被重复调用两次/三次）。
    //   故补丁点定在 ResolveClosestTouchPathMode，判定本体 ShouldNotEnterCell 一字未改。
    //
    // R2（逐路径点名）：条目 QC-013 点名的成本是「ResolvePathMode 在单次 CanReach 内
    //   重复执行两次，ClosestTouch 展开成本翻倍」。本模块把该重复求值消到 1 次，
    //   即：ClosestTouch 展开成本由 **2×（mode3/4 时 3×）降为 1×**，完整覆盖该条断言。
    //   ⚠ 逐字写明覆盖边界：本模块**不**减少 ResolvePathMode 的调用次数本身
    //     （它只 54 条指令，两次调用本身是常数级），消除的是它内部那次
    //     ClosestTouch 展开即条目点名的「翻倍」成本。
    //
    // R3（安全阀）：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // R4（生效性闸）：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   判据是「当前调用栈上是否有活动的 CanReach 作用域」这一深度计数，
    //   与 tick 节奏完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    //   触发频率由 CanReach 被调用的次数决定，不依赖任何节奏常量。
    [LeanModule("G334", "单次 CanReach 内 ClosestTouch 展开的重复求值消除", 2, HostGen.V17)]
    public static class G334
    {
        public static ModuleState State;
        public const string ContractId = "G334.D3.3.resolvepathmode-dedupe.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.3-QC-013）\n" +
            "GenPath.ResolvePathMode 在单次 Reachability.CanReach 内被重复执行两次\n" +
            "（TraverseMode 3/4 递归帧下可达三次），使 ClosestTouch 展开成本翻倍。\n" +
            "1.7 IL 实读（复用 S042 模块已验证的解码器：全程序集类型 / 方法（含有体方法）/\n" +
            "2,336,058 指令，未知操作码 0、边界越界 0、未落到 body 末尾 0、解析失败 0、\n" +
            "0xFE 前缀 29,222、操作码表 226==226；正对照 UpdatePlay=41、LetterStackTick=38 命中；\n" +
            "负对照 4 条编造成员全返回 0）\n" +
            "  CanReach(4 参) 362 条：单次 CanReach 内 ResolvePathMode 执行两次，形态是**跨两个方法** ——\n" +
            "    (a) CanReach 自己直接调 1 次（IL）；\n" +
            "    (b) 另 1 次在它 IL 调用的 CanReachImmediate 里（该方法 IL）。\n" +
            "    两次的 (pawn, ToTargetInfo(lti), 进入时 peMode 入值) 相同；peMode 是按值传进\n" +
            "    CanReachImmediate 的，其 stind.i1 不回流 ⇒ 第二次不是第一次的补充。\n" +
            "  ResolvePathMode 54 条：IL-IL 为 `if(*mode==3) *mode=\n" +
            "    ResolveClosestTouchPathMode(pawn, ti.Map, ti.Cell)`，即 ClosestTouch 分支。\n" +
            "  ResolveClosestTouchPathMode 9 条 = ShouldNotEnterCell(...) ? Touch(2) : TouchClose(1)。\n" +
            "  ShouldNotEnterCell 46 条：纯谓词，逐条读过 IL，无任何世界状态写入。\n" +
            "改什么\n" +
            "  · Install(Harmony) 挂两点\n" +
            "    (1) ResolveClosestTouchPathMode：前缀命中记忆则回放结果并跳过原方法，\n" +
            "        未命中放行；后缀把 (pawn,map,cell)->结果 记进记忆。\n" +
            "    (2) CanReach(4 参)：前缀作用域深度 +1；终结器 -1，最外层返回时清空记忆。\n" +
            "  · 判定本体 ShouldNotEnterCell、ResolvePathMode、CanReach 的判定顺序一字未改。\n" +
            "为什么结构上不可能改行为\n" +
            "  ① ShouldNotEnterCell 是纯读（Validate 用负对照把「字段/静态/数组写入类指令\n" +
            "    命中数 == 0」做成硬断言，不为 0 即 Block 不装）。\n" +
            "  ② 两次求值之间全是只读检查（ThingOwner.Contains×4、SpawnedOrAnyParentSpawned、\n" +
            "    MapHeld、ThingDef.size、IsInside、IsAdjacentOrInsideAndAllowedToTouch、\n" +
            "    LocalTargetInfo::get_IsValid、GenGrid::InBounds、DistirctAtFast），不改上述输入。\n" +
            "  ③ CanReach 全程无世界变更，调用栈内 PathGrid.Cost / GenGrid.Walkable 取值不变。\n" +
            "  ④ 记忆键 (pawn,map,cell) 三元组，不同 cell / 不同 pawn 互不串味。\n" +
            "  ⑤ 命中时原样回放 PathEndMode 枚举值，不是重新判定 ⇒ 返回值逐位相同。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 消除的是「单次 CanReach 内 ClosestTouch 展开重复求值」这一翻倍项\n" +
            "    2×（mode 3/4 递归帧下 3×）→ 1×。\n" +
            "  · **不**消除 ResolvePathMode 本身的两次调用（各 54 条指令，常数级），\n" +
            "    **不**改变 CanReach 的判定链与短路顺序，**不**减少 CanReach 的调用点数\n" +
            "    （那是同批其它条目点名的消费端放大面，不在本条点名范围内）。\n" +
            "安全阀\n" +
            "  · 作用域上限：深度计数设有 DepthCap=" + DepthCapLiteral + " 硬上限；\n" +
            "    一旦越过（说明作用域终解器漏跑）立即复位深度并清空记忆，\n" +
            "    本模块退回「全部放行原方法」的纯观测态，结果与原版逐位相同。\n" +
            "  · 超时熔断：无需超时——判据是一次三元组比较 + 一次枚举回放，无挂起状态。\n" +
            "  · 同批补丁目标不抢共享退避预算：本模块**不持有任何共享退避预算**，不存在争抢。\n" +
            "  · 异常路径清理：CanReach 抛异常时终结器照样递减深度并清空记忆；\n" +
            "    记忆读写本身任何异常 ⇒ Gate.Block 并**放行原方法**（fail-closed，退回原版行为）。\n" +
            "  · 生效形态限制：仅对 Verse.AI.GenPath.ResolveClosestTouchPathMode 生效；\n" +
            "    且仅当当前调用栈上存在活动的 Reachability.CanReach(4 参) 作用域时才记忆。\n" +
            "  · 锚点命中数不等于要求值（ResolveClosestTouchPathMode 指令条数必须恰 9、\n" +
            "    其内 ShouldNotEnterCell 调用必须恰 1、ShouldNotEnterCell 写入类指令必须恰 0、\n" +
            "    CanReach 内 ResolvePathMode 直接调用恰 1 + CanReachImmediate 内恰 1）\n" +
            "    ⇒ Validate 直接 Block 本模块，补丁不装，成本复现。\n" +
            "R4 生效性闸：本机制不含任何时间窗口 / 节奏门 / 计数门。判据是调用栈作用域深度，\n" +
            "  与 tick 节奏完全解耦，不存在窗口小于节奏的空转面。\n";

        // ── 指令条数指纹（1.7 实测；不符即 Block）──
        private const int ExpectedClosestTouchInstr = 9;
        private const int ExpectedShouldNotEnterInstr = 46;

        // 作用域深度硬上限（安全阀：退避上限）
        private const int DepthCap = 64;
        private const string DepthCapLiteral = "64";

        private static MethodBase MClosestTouch;   // GenPath.ResolveClosestTouchPathMode
        private static MethodBase MShouldNotEnter; // GenPath.ShouldNotEnterCell
        private static MethodBase MResolveMode;    // GenPath.ResolvePathMode
        private static MethodBase MCanReach;       // Reachability.CanReach(4 参)
        private static MethodBase MCanReachImmediate; // ReachabilityImmediate.CanReachImmediate(5 参)

        // 作用域与记忆均挂在 [ThreadStatic] 上：CanReach 若被非主线程调用，
        // Gate.CanUse 已先行 false 放行；此处再按线程隔离，杜绝跨线程串味。
        private sealed class Scope
        {
            public int Depth;
            public bool Armed;
            public Pawn Pawn;
            public Map Map;
            public int CellX, CellZ;
            public PathEndMode Mode;
        }
        [ThreadStatic] private static Scope scope;

        private static Scope S
        {
            get { if (scope == null) scope = new Scope(); return scope; }
        }

        private static long calls, hits, stores, passthru, resets, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（93）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 90;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MClosestTouch = AccessTools.Method(typeof(GenPath), "ResolveClosestTouchPathMode",
                new Type[] { typeof(Pawn), typeof(Map), typeof(IntVec3) });
            MShouldNotEnter = AccessTools.Method(typeof(GenPath), "ShouldNotEnterCell",
                new Type[] { typeof(Pawn), typeof(Map), typeof(IntVec3) });
            MResolveMode = AccessTools.Method(typeof(GenPath), "ResolvePathMode",
                new Type[] { typeof(Pawn), typeof(TargetInfo), typeof(PathEndMode).MakeByRefType() });
            MCanReach = AccessTools.Method(typeof(Reachability), "CanReach",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) });

            var list = new List<MethodBase>();
            if (MClosestTouch != null) list.Add(MClosestTouch);
            if (MCanReach != null) list.Add(MCanReach);
            return list.ToArray();
        }

        // ── Install：两个签名不同的靶 ⇒ 用显式 Patch（与 G07/G08/G09/M10 同形）────
        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            foreach (MethodBase m in targets)
                if (m == null) throw new MissingMethodException("G334 目标解析失败");

            harmony.Patch(MClosestTouch,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G334), nameof(PrefixMemo))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G334), nameof(PostfixMemo))));
            harmony.Patch(MCanReach,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G334), nameof(PrefixScope))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(G334), nameof(FinalizerScope))));
        }

        // ── (1) 记忆靶：ResolveClosestTouchPathMode ─────────────────────────────
        private const int StateMiss = 0;
        private const int StateHit = 1;

        private static bool PrefixMemo(Pawn pawn, Map map, IntVec3 target,
                                       ref PathEndMode __result, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = StateMiss;
            if (State == null || !State.Active || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); passthru++; return true; }
            try
            {
                Scope sc = S;
                // ⚠ 无活动的 CanReach 作用域 ⇒ 绝不记忆（跨查询携带旧状态的方向被堵死）。
                if (sc.Depth <= 0) { if (meter) ModuleProbe.Miss(Slot); passthru++; return true; }
                calls++;
                if (sc.Armed && ReferenceEquals(sc.Pawn, pawn) && ReferenceEquals(sc.Map, map)
                    && sc.CellX == target.x && sc.CellZ == target.z)
                {
                    __result = sc.Mode;
                    __state = StateHit;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;   // 命中：跳过原方法，直接回放已算出的结果
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G334.查表/" + Gate.Desc(e));
                faults++;
                __state = StateMiss;
                return true;        // fail-closed：放行原方法，退回原版行为
            }
        }

        private static void PostfixMemo(Pawn pawn, Map map, IntVec3 target, PathEndMode __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || __state == StateHit || State == null || !State.Active || !Gate.CanUse(State)) return;
            try
            {
                Scope sc = S;
                if (sc.Depth <= 0) return;
                sc.Pawn = pawn; sc.Map = map;
                sc.CellX = target.x; sc.CellZ = target.z;
                sc.Mode = __result;
                sc.Armed = true;
                stores++;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G334.写表/" + Gate.Desc(e));
                faults++;
                // 写表失败只是「这次不省」，不得改变本方法返回值。
            }
        }

        // ── (2) 作用域靶：Reachability.CanReach ────────────────────────────────
        private static void PrefixScope(IntVec3 start, LocalTargetInfo dest,
                                        PathEndMode peMode, TraverseParms traverseParams)
        {
            if (State == null || !State.Active || !Gate.CanUse(State)) return;
            Scope sc = S;
            if (sc.Depth >= DepthCap)
            {
                // 安全阀：深度异常（终解器漏跑）⇒ 复位并清空记忆，本模块退回纯放行态。
                sc.Depth = 0; sc.Armed = false;
                resets++;
                return;
            }
            sc.Depth++;
        }

        private static Exception FinalizerScope(Exception __exception,
                                                IntVec3 start, LocalTargetInfo dest,
                                                PathEndMode peMode, TraverseParms traverseParams)
        {
            if (State == null || !State.Active) return __exception;
            try
            {
                Scope sc = S;
                if (sc.Depth > 0) sc.Depth--;
                if (sc.Depth <= 0) { sc.Depth = 0; sc.Armed = false; }
            }
            catch (Exception e)
            {
                Gate.Block(State, "G334.作用域/" + Gate.Desc(e));
                faults++;
            }
            return __exception;
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G334要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G334宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内（本模块只对 1.7 取证）";

            MClosestTouch = AccessTools.Method(typeof(GenPath), "ResolveClosestTouchPathMode",
                new Type[] { typeof(Pawn), typeof(Map), typeof(IntVec3) });
            if (MClosestTouch == null) return "G334原Verse.AI.GenPath::ResolveClosestTouchPathMode(Pawn,Map,IntVec3)缺失（补丁靶不存在）";
            MShouldNotEnter = AccessTools.Method(typeof(GenPath), "ShouldNotEnterCell",
                new Type[] { typeof(Pawn), typeof(Map), typeof(IntVec3) });
            if (MShouldNotEnter == null) return "G334原Verse.AI.GenPath::ShouldNotEnterCell(Pawn,Map,IntVec3)缺失（判定本体不存在）";
            MResolveMode = AccessTools.Method(typeof(GenPath), "ResolvePathMode",
                new Type[] { typeof(Pawn), typeof(TargetInfo), typeof(PathEndMode).MakeByRefType() });
            if (MResolveMode == null) return "G334原Verse.AI.GenPath::ResolvePathMode(Pawn,TargetInfo,ref PathEndMode)缺失（重复调用方不存在）";
            MCanReach = AccessTools.Method(typeof(Reachability), "CanReach",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(PathEndMode), typeof(TraverseParms) });
            if (MCanReach == null) return "G334原Verse.Reachability::CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)缺失（作用域锚点不存在）";

            // ★ 锚点①：记忆靶指令条数指纹
            List<G240.Ins> cb;
            string why;
            if (!TryDecode(MClosestTouch, out cb, out why)) return "G334原ResolveClosestTouchPathMode IL 解码失败：" + why;
            if (cb.Count != ExpectedClosestTouchInstr)
                return "G334原ResolveClosestTouchPathMode 指令条数=" + cb.Count + "，要求" + ExpectedClosestTouchInstr;

            // ★ 锚点②：记忆靶内 ShouldNotEnterCell 必须恰 1 —— 证明记忆包住的就是全部成本
            int nSne = CountCall(cb, MShouldNotEnter, OpCodes.Call) + CountCall(cb, MShouldNotEnter, OpCodes.Callvirt);
            if (nSne != 1)
                return "G334原ResolveClosestTouchPathMode 内 ShouldNotEnterCell 命中数=" + nSne + "，要求1（记忆必须包住唯一成本点）";

            // ★ 锚点③：ResolvePathMode 内 ResolveClosestTouchPathMode 必须恰 1
            //     —— 证明「ClosestTouch 展开」确实经由本模块的记忆靶发生
            List<G240.Ins> rb;
            if (!TryDecode(MResolveMode, out rb, out why)) return "G334原ResolvePathMode IL 解码失败：" + why;
            int nCtp = CountCall(rb, MClosestTouch, OpCodes.Call) + CountCall(rb, MClosestTouch, OpCodes.Callvirt);
            if (nCtp != 1)
                return "G334原ResolvePathMode 内 ResolveClosestTouchPathMode 命中数=" + nCtp + "，要求1（ClosestTouch 分支形态已变）";

            // ★ 锚点④：单次 CanReach 内 ResolvePathMode 执行两次的**真实形态**是跨两个方法：
            
            
            //     ⚠ 本条曾经写成「CanReach 内 ResolvePathMode 命中数==2」并被 Validate 实测挡下
            //       （实测=1）—— 那是把「跨方法执行两次」误写成「同一方法内两条调用指令」。
            List<G240.Ins> kb;
            if (!TryDecode(MCanReach, out kb, out why)) return "G334原CanReach(4 参) IL 解码失败：" + why;
            int nRpmDirect = CountCall(kb, MResolveMode, OpCodes.Call) + CountCall(kb, MResolveMode, OpCodes.Callvirt);
            if (nRpmDirect != 1)
                return "G334原CanReach(4 参) 内 ResolvePathMode 直接调用命中数=" + nRpmDirect +
                       "，要求1（CanReach 自己那一次；形态变了说明重复结构已变）";

            MCanReachImmediate = AccessTools.Method(typeof(ReachabilityImmediate), "CanReachImmediate",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(Map), typeof(PathEndMode), typeof(Pawn) });
            if (MCanReachImmediate == null)
                return "G334原Verse.ReachabilityImmediate::CanReachImmediate(IntVec3,LocalTargetInfo,Map,PathEndMode,Pawn)缺失（第二次 ResolvePathMode 的所在方法不存在）";
            int nCri = CountCall(kb, MCanReachImmediate, OpCodes.Call) + CountCall(kb, MCanReachImmediate, OpCodes.Callvirt);
            if (nCri != 1)
                return "G334原CanReach(4 参) 内 CanReachImmediate 命中数=" + nCri + "，要求1（第二次 ResolvePathMode 的入口）";

            List<G240.Ins> ib;
            if (!TryDecode(MCanReachImmediate, out ib, out why)) return "G334原CanReachImmediate(5 参) IL 解码失败：" + why;
            int nRpmIndirect = CountCall(ib, MResolveMode, OpCodes.Call) + CountCall(ib, MResolveMode, OpCodes.Callvirt);
            if (nRpmIndirect != 1)
                return "G334原CanReachImmediate 内 ResolvePathMode 命中数=" + nRpmIndirect +
                       "，要求1（与 CanReach 自己那一次合成『单次 CanReach 内执行两次』）";

            // ★ 负对照（判据自带，必须精确为 0）：ShouldNotEnterCell 内不得有任何
            //   **字段 / 静态 / 数组写入**。这是记忆化成立的前提（它必须是纯读）。
            //   若将来游戏更新让该方法写状态，本模块必须 Block 而不是继续记忆。
            
            List<G240.Ins> sb;
            if (!TryDecode(MShouldNotEnter, out sb, out why)) return "G334原ShouldNotEnterCell IL 解码失败：" + why;
            if (sb.Count != ExpectedShouldNotEnterInstr)
                return "G334原ShouldNotEnterCell 指令条数=" + sb.Count + "，要求" + ExpectedShouldNotEnterInstr;
            int nWrite = CountWrite(sb);
            if (nWrite != 0)
                return "G334负对照失败：ShouldNotEnterCell 内写入类指令（stfld/stsfld/stind/stelem/initobj/cpobj）命中数=" + nWrite +
                       "，要求0（它已不是纯读方法，记忆化不成立，必须 Block）";

            // ★ 负对照②：证明上面的计数器确实能返回 0，不是恒真。
            //   同一个计数器作用在本模块的宿主靶上：ResolveClosestTouchPathMode
            
            //   （它自身确实无字段/数组写入 ⇒ 必须恰为 0，与 ① 同一判据互证。）
            int nWriteCtp = CountWrite(cb);
            if (nWriteCtp != 0)
                return "G334负对照失败：ResolveClosestTouchPathMode 内写入类指令命中数=" + nWriteCtp + "，要求0（计数器恒真的形态）";

            return null;
        }

        // ── 计数：调用点 / 写入类指令 ─────────────────────────────────────────
        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        // 只数「会改变字段 / 静态字段 / 数组元素 / 对象内存」的写入。
        
        private static int CountWrite(List<G240.Ins> body)
        {
            int n = 0;
            foreach (G240.Ins ci in body)
            {
                
                
                
                //     按 OperandType 判会把**读**算成写（实测踩过：ShouldNotEnterCell 的
                
                switch (ci.opcode.Name)
                {
                    case "stfld":
                    case "stsfld":
                    case "starg":
                    case "stind":
                    case "stind.ref":
                    case "stind.i1":
                    case "stind.i2":
                    case "stind.i4":
                    case "stind.i8":
                    case "stind.r4":
                    case "stind.r8":
                    case "stelem":
                    case "stelem.ref":
                    case "stelem.i1":
                    case "stelem.i2":
                    case "stelem.i4":
                    case "stelem.i8":
                    case "stelem.r4":
                    case "stelem.r8":
                    case "initobj":
                    case "cpobj":
                        n++;
                        break;
                }
            }
            return n;
        }

        public static void Clear()
        {
            scope = null;
            calls = hits = stores = passthru = resets = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G334 记忆查询=" + calls + "｜命中省算=" + hits + "｜记忆写入=" + stores +
                "｜无作用域放行=" + passthru + "｜深度上限复位=" + resets + "｜故障=" + faults +
                "｜ResolveClosestTouchPathMode 指令条数指纹=" + ExpectedClosestTouchInstr +
                "｜ShouldNotEnterCell 指令条数指纹=" + ExpectedShouldNotEnterInstr +
                "｜单次 CanReach 内 ResolvePathMode 执行次数指纹=2（CanReach 直调 1 + CanReachImmediate 内 1）";
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;
            t[0x1F] = 2;
            t[0x22] = 5;
            t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G334", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G334", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        public static string Report()
        {
            return "G334 calls=" + calls + "hits=" + hits + "stores=" + stores + "passthru=" + passthru + "resets=" + resets + "faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
