using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =============================================================================
    
    //
    
    //   ① RimWorld.StoreUtility::TryFindBestBetterStoreCellForWorker
    //      (Verse.Thing, Verse.Pawn, Verse.Map, RimWorld.Faction, RimWorld.ISlotGroup, bool,
    //       out Verse.IntVec3, out float32, out RimWorld.StoragePriority)  —— Private, Static；ilLen=192
    //      IL 实读（逐格循环）：
    
    
    
    
    
    
    //   ② RimWorld.StoreUtility::IsGoodStoreCell
    //      (Verse.IntVec3, Verse.Map, Verse.Thing, Verse.Pawn, RimWorld.Faction) —— Public, Static；ilLen=236
    //      IL 实读（carrier != null 分支的可达性判定）：
    
    
    
    
    
    
    
    //      ⇒ 储位搜索的「每个候选格 × 每个待搬运物」各付一次完整 Reachability::CanReach 管线。
    //   ③ Verse.AI.HaulAIUtility::PawnCanAutomaticallyHaulFast_NewTemp
    //      (Verse.Pawn, Verse.Thing, bool, bool) —— Public, Static；ilLen=303
    //      IL 实读：
    
    
    
    
    
    //          （7 参重载 = CanReach(Pawn, LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode)）
    //
    // ── 消除手段 ──
    
    
    //      ⇒ 「格数 × 物品」降为「格数」（×物品 因子整面消除）。
    //   ② 按 SlotGroup 一次性预筛：同一搬运工在同一槽组上的判定结果集中在该槽组的一张表里
    //      （SlotCells），同帧内该槽组的其余格与其它物品直接复用，不再逐格付管线。
    //   ③ ⚠ 同 District 快速短路（已确认的正面降压）**保留**：未命中时调用的是宿主原方法逐字执行，
    //      宿主 Reachability 内部的同区域/同分区短路路径原封不动地跑，本模块不复刻宿主语义。
    //
    // ── 缓存有效期（等价性前提）──
    //   记忆表挂在搬运工上，失效判据 = ① 地图变了 ② 搬运工位置变了 ③ 游戏 tick 变了。
    //   满足这三条时「同一搬运工到同一候选格的可达性判定」在宿主侧是同一个函数值 ⇒ 复用即等价。
    //   超出上限（CapCells / CapCarriers / CapSlots）⇒ 停止缓存并放行原方法，绝不用半成品作答。
    //
    // ── 共存（须在 Core.cs 共存表登记，本模块不碰 Core.cs）──
    //   IsGoodStoreCell 已由 G2527.cs 挂（事实快照 Prefix）与 G2506.cs 命中 ⇒ **同挂载点共存/合并**：
    //     G2527 写自有 Facts/Reserved 表、只在 ListerHaulables 轮询作用域内生效、carrier != null 时放行原实现；
    //     G2506 同族。
    
    //     换成同栈效应的 call），不改 IsGoodStoreCell 的任何判定顺序，不读不改宿主字段 ⇒ 与 G2527/G2506 写集不相交。
    //     ⇒ 无需放弃修复、不缩小功能；本模块**只加记忆、不减功能**，且在 carrier==null、G2527 作用域外等情形一律走宿主原路径。
    //   TryFindBestBetterStoreCellForWorker 无现行直接挂载点（共存表已核）。
    //   PawnCanAutomaticallyHaulFast_NewTemp 无现行直接挂载点。
    //
    // ── manifest 登记提示（照此形状登记；本模块不改 ModuleProbe.cs）──
    //   new ManifestRow("G6993", typeof(G6993), nameof(G6993.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6993.Bind"),
    // =============================================================================
    [LeanModule("G6993", "储位搜索逐候选格×物品 CanReach 记忆（TryFindBestBetterStoreCellForWorker / IsGoodStoreCell / PawnCanAutomaticallyHaulFast_NewTemp）", 2, HostGen.V17), HarmonyPatch]
    public static class G6993
    {
        public static ModuleState State;
        public const string ContractId = "G6993.D3.3.00026.store-search-canreach-memo.v1";

        public const string ContractDescription =
            "本模块消除『储位搜索对每个候选格×物品各付一次完整 Reachability::CanReach』成本面。\n" +
            "  锚点：RimWorld.StoreUtility::TryFindBestBetterStoreCellForWorker(Thing, Pawn, Map, Faction, ISlotGroup, bool,\n" +
            "        out IntVec3, out float, out StoragePriority)（Private, Static）—— 一次储位搜索的帧边界；\n" +
            "        RimWorld.StoreUtility::IsGoodStoreCell(IntVec3, Map, Thing, Pawn, Faction)（Public, Static）\n" +
            "        —— 逐格判定，其体内 callvirt Reachability::CanReach 是管线本体；\n" +
            "        Verse.AI.HaulAIUtility::PawnCanAutomaticallyHaulFast_NewTemp(Pawn, Thing, bool, bool)\n" +
            "        —— 其体内 call ReachabilityUtility::CanReach（7 参重载）位于宿主 ProfilerBlock(\"CanReach\") 内。\n" +
            "  消除手段：① 一次储位搜索内按 (start, dest, pathEndMode, traverseParms 全字段) 组合键缓存 CanReach 结果，\n" +
            "        TB-130 已补全键面：同 start 异 dest / 异 traverseParms 互不误命中；\n" +
            "        缓存挂在搬运工上跨物品复用 ⇒「格数 × 物品」降为「格数」（×物品 因子整面消除）；\n" +
            "        ② 按 SlotGroup 一次性预筛：同一搬运工在同一槽组上的判定集中在该槽组的一张表里，\n" +
            "        同帧内该槽组的其余格与其它物品直接复用，不再逐格付管线。\n" +
            "  不得破坏：同 District 快速短路（已确认的正面降压）**保留** —— 未命中时调用的是宿主原方法逐字执行，\n" +
            "        宿主 Reachability 内部的同区域/同分区短路路径原封不动，本模块不复刻宿主可达性语义。\n" +
            "  缓存有效期：地图变 / 搬运工位置变 / 游戏 tick 变 ⇒ 整表作废；超出容量上限 ⇒ 停止缓存并放行原方法。\n" +
            "  行为等价：命中 ⇒ 复用的是同搬运工同候选格的宿主自身判定；未命中 ⇒ 原方法逐字执行。\n" +
            "  behavior_risk = MEDIUM：等价性依赖「地图/搬运工位置/tick 未变」这一前提（已逐条登记失效判据）；\n" +
            "        残留差异面：帧内若有 mod 改动地图连通性，后续判定会读到改动前的结果。\n" +
            "  共存：IsGoodStoreCell 已由 G2527（事实快照 Prefix）与 G2506 命中 ⇒ 同挂载点共存/合并，\n" +
            "        须在 Core.cs 共存表登记；本模块只加记忆、不减功能，写集为自有表，与 G2527/G2506 写集不相交，\n" +
            "        无需放弃修复、不缩小功能。";

        public const string CoveredEntries =
            "这一行对应一项成本：储位搜索逐候选格×物品各付一次完整\n" +
            "  Reachability::CanReach。消除面：×物品 因子（跨物品复用同一候选格的宿主判定）+ 槽组内一次性预筛表。\n" +
            "  未消除面：单物品单槽组内首次评估仍逐格付一次管线（宿主自身逐格判定，本模块不预判）。";

        public const string BehaviorRisk = "MEDIUM";

        private const int CapCells = 8192;      // 单搬运工的格判定表上限
        private const int CapSlots = 64;        // 单搬运工的槽组表上限
        private const int CapCarriers = 128;    // 搬运工表上限
        private const int MaxCtxDepth = 64;     // 护栏：搜索上下文栈深度上限（见 SearchOpen 入口截断）

        // ── 反射解析结果 ────────────────────────────────────────────────────────
        private static MethodInfo mSearch;        // StoreUtility.TryFindBestBetterStoreCellForWorker
        private static MethodInfo mGoodCell;      // StoreUtility.IsGoodStoreCell
        private static MethodInfo mHaulFast;      // HaulAIUtility.PawnCanAutomaticallyHaulFast_NewTemp
        private static MethodInfo mReachInstance;  // Reachability.CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)
        private static MethodInfo mReachStatic;    // ReachabilityUtility.CanReach(Pawn, LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode)
        private static MethodInfo mMemoCell;       // G6993.MemoReachCell
        private static MethodInfo mMemoHaul;       // G6993.MemoReachHaul
        private static int resolved;
        private static string resolveDiagnostic = "";

        // ── 运行期状态 ──────────────────────────────────────────────────────────
        private sealed class Ctx
        {
            public Pawn Carrier;
            public RimWorld.ISlotGroup Slot;
        }
        private static readonly List<Ctx> CtxStack = new List<Ctx>();

        private sealed class CarrierMemo
        {
            public Map Map;
            public IntVec3 Pos;
            public int Tick;
            public readonly Dictionary<CellKey, bool> Cells = new Dictionary<CellKey, bool>();
            public readonly Dictionary<RimWorld.ISlotGroup, Dictionary<CellKey, bool>> SlotCells =
                new Dictionary<RimWorld.ISlotGroup, Dictionary<CellKey, bool>>();
            public readonly Dictionary<HaulKey, bool> Haul = new Dictionary<HaulKey, bool>();
        }
        private static readonly Dictionary<Pawn, CarrierMemo> Memos = new Dictionary<Pawn, CarrierMemo>();

        // 跨图储位补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool CrossMapPresent = DetectCrossMap();

        private static bool DetectCrossMap()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G6993", e); asmName = null; }
                    if (asmName == "VehicleMapFramework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G6993", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "CrossMapReachabilityUtility" || ty.Name == "StoreAcrossMapsUtility") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        // ★ RimLean 特敏探针：Slot=manifest行号(402)，四槽真实分支见各补丁方法。
        private const int Slot = 399;
        private static long calls, hits, misses, faults, overflows, searches, clears, patchedCell, patchedHaul;

        public static void Bind(ModuleState state) { State = state; }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                mSearch = AccessTools.Method(typeof(RimWorld.StoreUtility), "TryFindBestBetterStoreCellForWorker",
                    new Type[]
                    {
                        typeof(Thing), typeof(Pawn), typeof(Map), typeof(RimWorld.Faction), typeof(RimWorld.ISlotGroup),
                        typeof(bool), typeof(IntVec3).MakeByRefType(), typeof(float).MakeByRefType(),
                        typeof(RimWorld.StoragePriority).MakeByRefType()
                    });
                mGoodCell = AccessTools.Method(typeof(RimWorld.StoreUtility), "IsGoodStoreCell",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing), typeof(Pawn), typeof(RimWorld.Faction) });
                mHaulFast = AccessTools.Method(typeof(Verse.AI.HaulAIUtility), "PawnCanAutomaticallyHaulFast_NewTemp",
                    new Type[] { typeof(Pawn), typeof(Thing), typeof(bool), typeof(bool) });
                mReachInstance = AccessTools.Method(typeof(Reachability), "CanReach",
                    new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode), typeof(TraverseParms) });
                mReachStatic = AccessTools.Method(typeof(ReachabilityUtility), "CanReach",
                    new Type[]
                    {
                        typeof(Pawn), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                        typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode)
                    });
                mMemoCell = AccessTools.Method(typeof(G6993), "MemoReachCell",
                    new Type[]
                    {
                        typeof(Reachability), typeof(IntVec3), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                        typeof(TraverseParms), typeof(Pawn)
                    });
                mMemoHaul = AccessTools.Method(typeof(G6993), "MemoReachHaul",
                    new Type[]
                    {
                        typeof(Pawn), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                        typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode)
                    });
                if (mSearch == null) { resolveDiagnostic = "StoreUtility.TryFindBestBetterStoreCellForWorker(9 参) 解析不到"; resolved = 2; return false; }
                if (mGoodCell == null) { resolveDiagnostic = "StoreUtility.IsGoodStoreCell(5 参) 解析不到"; resolved = 2; return false; }
                if (mHaulFast == null) { resolveDiagnostic = "HaulAIUtility.PawnCanAutomaticallyHaulFast_NewTemp(4 参) 解析不到"; resolved = 2; return false; }
                if (mReachInstance == null) { resolveDiagnostic = "Reachability.CanReach(4 参) 解析不到"; resolved = 2; return false; }
                if (mReachStatic == null) { resolveDiagnostic = "ReachabilityUtility.CanReach(7 参) 解析不到"; resolved = 2; return false; }
                if (mMemoCell == null) { resolveDiagnostic = "G6993.MemoReachCell 解析不到"; resolved = 2; return false; }
                if (mMemoHaul == null) { resolveDiagnostic = "G6993.MemoReachHaul 解析不到"; resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        public static MethodBase[] Targets()
        {
            EnsureResolved();
            if (mSearch == null || mGoodCell == null || mHaulFast == null) return new MethodBase[0];
            return new MethodBase[] { mSearch, mGoodCell, mHaulFast };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 一次储位搜索的帧边界（作用域锚：TryFindBestBetterStoreCellForWorker）──
        
        //   Postfix 不运行，搜索上下文滞留栈内并逐次累积。改为 Finalizer 关作用域（成功/失败路径
        //   各恰执行一次，照 G1/G2320 同款 __state 约定），并按引用移除本帧 Ctx，绝不盲弹栈顶。
        [HarmonyPrefix]
        private static void SearchOpen(MethodBase __originalMethod, object[] __args, out Ctx __state)
        {
            __state = null;
            try
            {
                if (!ReferenceEquals(__originalMethod, mSearch)) return;
                if (__args == null || __args.Length < 5) return;
                // 入口截断护栏：Finalizer 已保证异常路径闭合，此处只防极端滞留使栈无界增长；
                //   整栈截断为 fail-open（外层搜索失去记忆，MemoReachCell 栈顶核对必然 miss 后原样判定）。
                if (CtxStack.Count >= MaxCtxDepth) { CtxStack.Clear(); faults++; }
                Ctx c = new Ctx();
                c.Carrier = __args[1] as Pawn;
                c.Slot = __args[4] as RimWorld.ISlotGroup;
                CtxStack.Add(c);
                __state = c;
                searches++;
            }
            catch (Exception) { faults++; }
        }

        
        //   ⇒ 原体抛异常时 Postfix 不运行、Finalizer 照样恰一次；与 Postfix 不可同时关（会双删外层上下文）。
        [HarmonyFinalizer]
        private static Exception SearchCloseFinalizer(Exception __exception, Ctx __state)
        {
            try
            {
                if (__state != null) CtxStack.Remove(__state);
            }
            catch (Exception) { faults++; }
            return __exception;   // ★ 原样回传，绝不吞异常
        }

        // ── 转译：两处调用点换成同栈效应的记忆包装 ───────────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (!EnsureResolved()) return body;
            if (CrossMapPresent) return body;
            int nCell = 0, nHaul = 0;
            try
            {
                for (int i = 0; i < body.Count; i++)
                {
                    if (IL.Calls(body[i], mReachInstance)) nCell++;
                    else if (IL.Calls(body[i], mReachStatic)) nHaul++;
                }
                if (nCell == 1 && nHaul == 0)
                {
                    for (int i = 0; i < body.Count; i++)
                    {
                        if (!IL.Calls(body[i], mReachInstance)) continue;
                        
                        
                        body.Insert(i, new CodeInstruction(OpCodes.Ldarg_3));
                        body[i + 1].opcode = OpCodes.Call;
                        body[i + 1].operand = mMemoCell;
                        break;
                    }
                    patchedCell++;
                    return body;
                }
                if (nHaul == 1 && nCell == 0)
                {
                    for (int i = 0; i < body.Count; i++)
                    {
                        if (!IL.Calls(body[i], mReachStatic)) continue;
                        body[i].opcode = OpCodes.Call;
                        body[i].operand = mMemoHaul;
                        break;
                    }
                    patchedHaul++;
                    return body;
                }
                if (nCell > 1 || nHaul > 1)
                {
                    if (State != null) Gate.Block(State, "G6993.锚点形状漂移：cell=" + nCell + " haul=" + nHaul);
                }
            }
            catch (Exception ex)
            {
                if (State != null) Gate.Block(State, "G6993.改写/" + Gate.Desc(ex));
                faults++;
                return IL.Copy(instructions);
            }
            // nCell==0 && nHaul==0 ⇒ 这是作用域锚的方法体（无 CanReach 调用点）⇒ 原样放行
            return body;
        }

        // ── 替换实现 ①：IsGoodStoreCell 内的逐格可达性判定 ─────────────────────
        public static bool MemoReachCell(Reachability reach, IntVec3 cell, LocalTargetInfo target,
            Verse.AI.PathEndMode pathEndMode, TraverseParms traverseParms, Pawn carrier)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool lookupFault = false;
            bool found = false, cached = false;
            Ctx ctx = null;
            try
            {
                if (State != null && Gate.CanUse(State) && !CrossMapPresent && CtxStack.Count > 0)
                {
                    ctx = CtxStack[CtxStack.Count - 1];
                    if (ctx.Carrier != null && ReferenceEquals(ctx.Carrier, carrier))
                        found = LookupCell(carrier, ctx.Slot, MakeCellKey(cell, target, pathEndMode, traverseParms), out cached);
                }
            }
            catch (Exception) { faults++; ctx = null; lookupFault = true; }

            if (meter && !lookupFault) { if (found) ModuleProbe.Hit(Slot); else if (ctx != null) ModuleProbe.Miss(Slot); else ModuleProbe.Fallback(Slot); }
            if (found) { hits++; return cached; }

            // 宿主原方法逐字执行（宿主内部同 District 快速短路原封不动）
            bool result = reach.CanReach(cell, target, pathEndMode, traverseParms);

            try
            {
                if (ctx != null && !CrossMapPresent)
                {
                    StoreCell(carrier, ctx.Slot, MakeCellKey(cell, target, pathEndMode, traverseParms), result);
                    misses++;
                    calls++;
                }
            }
            catch (Exception) { faults++; }
            return result;
        }

        // ── 替换实现 ②：PawnCanAutomaticallyHaulFast_NewTemp 内的搬运可达性判定 ──
        public static bool MemoReachHaul(Pawn pawn, LocalTargetInfo target, Verse.AI.PathEndMode pathEndMode,
            Danger danger, bool canReachWhileMoving, bool startingOnTouchEdge, TraverseMode traverseMode)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool guardOk = State != null && Gate.CanUse(State);
            bool lookupFault = false;
            bool found = false, cached = false;
            try
            {
                if (State != null && Gate.CanUse(State) && !CrossMapPresent)
                    found = LookupHaul(pawn, MakeHaulKey(target, pathEndMode, danger, canReachWhileMoving, startingOnTouchEdge, traverseMode), out cached);
            }
            catch (Exception) { faults++; lookupFault = true; }

            if (meter && !lookupFault) { if (found) ModuleProbe.Hit(Slot); else if (guardOk) ModuleProbe.Miss(Slot); else ModuleProbe.Fallback(Slot); }
            if (found) { hits++; return cached; }

            bool result = ReachabilityUtility.CanReach(pawn, target, pathEndMode, danger,
                canReachWhileMoving, startingOnTouchEdge, traverseMode);

            try
            {
                if (State != null && Gate.CanUse(State) && !CrossMapPresent)
                {
                    StoreHaul(pawn, MakeHaulKey(target, pathEndMode, danger, canReachWhileMoving, startingOnTouchEdge, traverseMode), result);
                    misses++;
                    calls++;
                }
            }
            catch (Exception) { faults++; }
            return result;
        }

        // ── TB-130 组合缓存键（CRITICAL 修复）────────────────────────────────────
        // 旧键只用了 (carrier 桶, cell/target)：同 start 异 dest、异 pathEndMode、
        // 异 traverseParms 会误命中。现键纳入宿主 CanReach 的全部入参（ilspy 实测：
        // Verse.Reachability.CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)；
        // Verse.ReachabilityUtility.CanReach(Pawn, LocalTargetInfo, PathEndMode, Danger, bool,
        // bool, TraverseMode)）。Verse.TraverseParms 的 11 个公开字段全量入键——含宿主
        // == 运算符未比较的 avoidDarknessDanger / avoidFog / targetBuildable，保守收严：
        // 只可能多 miss、永不误命中。carrier/start 另由 CarrierMemo 桶（pawn 引用 +
        // Map/Position/Tick 失效）覆盖，CellKey 内再冗余一份 Start。dest 以
        // (Thing 引用, Cell) 双分量入键：Thing 移动后 Cell 变即 miss，安全。
        // 本段纯结构比较：不调用宿主判定、不消耗 Rand、不读不改宿主字段。
        private struct CellKey : IEquatable<CellKey>
        {
            public IntVec3 Start;
            public Thing DestThing;
            public IntVec3 DestCell;
            public Verse.AI.PathEndMode PathEndMode;
            public Pawn TpPawn;
            public TraverseMode TpMode;
            public Danger TpMaxDanger;
            public bool TpCanBashDoors;
            public bool TpCanBashFences;
            public bool TpAlwaysUseAvoidGrid;
            public bool TpFenceBlocked;
            public bool TpAvoidPersistentDanger;
            public bool TpAvoidDarknessDanger;
            public bool TpAvoidFog;
            public CellRect TpTargetBuildable;

            public bool Equals(CellKey o)
            {
                return Start.Equals(o.Start)
                    && ReferenceEquals(DestThing, o.DestThing)
                    && DestCell.Equals(o.DestCell)
                    && PathEndMode == o.PathEndMode
                    && ReferenceEquals(TpPawn, o.TpPawn)
                    && TpMode == o.TpMode
                    && TpMaxDanger == o.TpMaxDanger
                    && TpCanBashDoors == o.TpCanBashDoors
                    && TpCanBashFences == o.TpCanBashFences
                    && TpAlwaysUseAvoidGrid == o.TpAlwaysUseAvoidGrid
                    && TpFenceBlocked == o.TpFenceBlocked
                    && TpAvoidPersistentDanger == o.TpAvoidPersistentDanger
                    && TpAvoidDarknessDanger == o.TpAvoidDarknessDanger
                    && TpAvoidFog == o.TpAvoidFog
                    && TpTargetBuildable.Equals(o.TpTargetBuildable);
            }

            public override bool Equals(object obj)
            {
                return obj is CellKey && Equals((CellKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Start.GetHashCode();
                    h = h * 31 + (DestThing == null ? 0 : RuntimeHelpers.GetHashCode(DestThing));
                    h = h * 31 + DestCell.GetHashCode();
                    h = h * 31 + (int)PathEndMode;
                    h = h * 31 + (TpPawn == null ? 0 : RuntimeHelpers.GetHashCode(TpPawn));
                    h = h * 31 + (int)TpMode;
                    h = h * 31 + (int)TpMaxDanger;
                    h = h * 31 + (TpCanBashDoors ? 1 : 0);
                    h = h * 31 + (TpCanBashFences ? 1 : 0);
                    h = h * 31 + (TpAlwaysUseAvoidGrid ? 1 : 0);
                    h = h * 31 + (TpFenceBlocked ? 1 : 0);
                    h = h * 31 + (TpAvoidPersistentDanger ? 1 : 0);
                    h = h * 31 + (TpAvoidDarknessDanger ? 1 : 0);
                    h = h * 31 + (TpAvoidFog ? 1 : 0);
                    h = h * 31 + TpTargetBuildable.GetHashCode();
                    return h;
                }
            }
        }

        private struct HaulKey : IEquatable<HaulKey>
        {
            public Thing DestThing;
            public IntVec3 DestCell;
            public Verse.AI.PathEndMode PathEndMode;
            public Danger MaxDanger;
            public bool CanReachWhileMoving;
            public bool StartingOnTouchEdge;
            public TraverseMode Mode;

            public bool Equals(HaulKey o)
            {
                return ReferenceEquals(DestThing, o.DestThing)
                    && DestCell.Equals(o.DestCell)
                    && PathEndMode == o.PathEndMode
                    && MaxDanger == o.MaxDanger
                    && CanReachWhileMoving == o.CanReachWhileMoving
                    && StartingOnTouchEdge == o.StartingOnTouchEdge
                    && Mode == o.Mode;
            }

            public override bool Equals(object obj)
            {
                return obj is HaulKey && Equals((HaulKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = DestThing == null ? 0 : RuntimeHelpers.GetHashCode(DestThing);
                    h = h * 31 + DestCell.GetHashCode();
                    h = h * 31 + (int)PathEndMode;
                    h = h * 31 + (int)MaxDanger;
                    h = h * 31 + (CanReachWhileMoving ? 1 : 0);
                    h = h * 31 + (StartingOnTouchEdge ? 1 : 0);
                    h = h * 31 + (int)Mode;
                    return h;
                }
            }
        }

        private static CellKey MakeCellKey(IntVec3 start, LocalTargetInfo target, Verse.AI.PathEndMode pathEndMode, TraverseParms tp)
        {
            CellKey k;
            k.Start = start;
            k.DestThing = target.Thing;
            k.DestCell = target.Cell;
            k.PathEndMode = pathEndMode;
            k.TpPawn = tp.pawn;
            k.TpMode = tp.mode;
            k.TpMaxDanger = tp.maxDanger;
            k.TpCanBashDoors = tp.canBashDoors;
            k.TpCanBashFences = tp.canBashFences;
            k.TpAlwaysUseAvoidGrid = tp.alwaysUseAvoidGrid;
            k.TpFenceBlocked = tp.fenceBlocked;
            k.TpAvoidPersistentDanger = tp.avoidPersistentDanger;
            k.TpAvoidDarknessDanger = tp.avoidDarknessDanger;
            k.TpAvoidFog = tp.avoidFog;
            k.TpTargetBuildable = tp.targetBuildable;
            return k;
        }

        private static HaulKey MakeHaulKey(LocalTargetInfo target, Verse.AI.PathEndMode pathEndMode, Danger danger, bool canReachWhileMoving, bool startingOnTouchEdge, TraverseMode traverseMode)
        {
            HaulKey k;
            k.DestThing = target.Thing;
            k.DestCell = target.Cell;
            k.PathEndMode = pathEndMode;
            k.MaxDanger = danger;
            k.CanReachWhileMoving = canReachWhileMoving;
            k.StartingOnTouchEdge = startingOnTouchEdge;
            k.Mode = traverseMode;
            return k;
        }

        // ── 记忆表 ──────────────────────────────────────────────────────────────
        private static int CurrentTick()
        {
            try
            {
                Verse.TickManager tm = Verse.Find.TickManager;
                if (tm == null) return -1;
                return tm.TicksGame;
            }
            catch (Exception) { return -1; }
        }

        private static CarrierMemo GetMemo(Pawn carrier)
        {
            CarrierMemo cm;
            if (!Memos.TryGetValue(carrier, out cm))
            {
                if (Memos.Count >= CapCarriers) { overflows++; return null; }
                cm = new CarrierMemo();
                Memos[carrier] = cm;
            }
            // 失效判据：地图变 / 搬运工位置变 / tick 变
            Map map = null; IntVec3 pos = IntVec3.Invalid; int tick = CurrentTick();
            try { map = carrier.Map; pos = carrier.Position; } catch (Exception) { }
            if (cm.Map != map || !cm.Pos.Equals(pos) || cm.Tick != tick)
            {
                cm.Map = map; cm.Pos = pos; cm.Tick = tick;
                cm.Cells.Clear(); cm.SlotCells.Clear(); cm.Haul.Clear();
                clears++;
            }
            return cm;
        }

        private static bool LookupCell(Pawn carrier, RimWorld.ISlotGroup slot, CellKey key, out bool v)
        {
            v = false;
            CarrierMemo cm = GetMemo(carrier);
            if (cm == null) return false;
            if (slot != null)
            {
                Dictionary<CellKey, bool> sm;
                if (cm.SlotCells.TryGetValue(slot, out sm) && sm.TryGetValue(key, out v)) return true;
            }
            if (cm.Cells.TryGetValue(key, out v)) return true;
            return false;
        }

        private static void StoreCell(Pawn carrier, RimWorld.ISlotGroup slot, CellKey key, bool v)
        {
            CarrierMemo cm = GetMemo(carrier);
            if (cm == null) return;
            if (slot != null)
            {
                Dictionary<CellKey, bool> sm;
                if (!cm.SlotCells.TryGetValue(slot, out sm))
                {
                    if (cm.SlotCells.Count >= CapSlots) { overflows++; }
                    else { sm = new Dictionary<CellKey, bool>(); cm.SlotCells[slot] = sm; }
                }
                if (sm != null && sm.Count < CapCells) sm[key] = v;
            }
            if (cm.Cells.Count < CapCells) cm.Cells[key] = v;
            else overflows++;
        }

        private static bool LookupHaul(Pawn pawn, HaulKey key, out bool v)
        {
            v = false;
            if (pawn == null) return false;
            CarrierMemo cm = GetMemo(pawn);
            if (cm == null) return false;
            return cm.Haul.TryGetValue(key, out v);
        }

        private static void StoreHaul(Pawn pawn, HaulKey key, bool v)
        {
            CarrierMemo cm = GetMemo(pawn);
            if (cm == null) return;
            if (cm.Haul.Count < CapCells) cm.Haul[key] = v;
            else overflows++;
        }

        // ── 锚点计数（Validate 用）──────────────────────────────────────────────
        private static int CountCalls(MethodBase m, MethodBase target)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null || callee.DeclaringType == null || target.DeclaringType == null) continue;
                if (callee.Name != target.Name) continue;
                if (!string.Equals(callee.DeclaringType.FullName, target.DeclaringType.FullName, StringComparison.Ordinal)) continue;
                ParameterInfo[] a = callee.GetParameters();
                ParameterInfo[] b = target.GetParameters();
                if (a.Length != b.Length) continue;
                bool same = true;
                for (int k = 0; k < a.Length; k++)
                    if (a[k].ParameterType != b[k].ParameterType) { same = false; break; }
                if (!same) continue;
                n++;
            }
            return n;
        }

        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g6993_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6993要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G6993宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (!EnsureResolved()) return "G6993 anchor fail: " + resolveDiagnostic;

            // 锚点①：三个方法锚各 1（解析不到即已在 EnsureResolved 里失败）
            if (mSearch == null) return "G6993 anchor fail: TryFindBestBetterStoreCellForWorker 解析不到";
            if (mGoodCell == null) return "G6993 anchor fail: IsGoodStoreCell 解析不到";
            if (mHaulFast == null) return "G6993 anchor fail: PawnCanAutomaticallyHaulFast_NewTemp 解析不到";

            // 锚点②：IsGoodStoreCell 体内 Reachability::CanReach(4 参) 恰好 1 处
            int n1 = CountCalls(mGoodCell, mReachInstance);
            if (n1 != 1) return "G6993 anchor fail: IsGoodStoreCell 体内 Reachability::CanReach(4 参) 调用数=" + n1 + "，要求 1";

            // 锚点③：HaulAIUtility 体内 ReachabilityUtility::CanReach(7 参) 恰好 1 处
            int n2 = CountCalls(mHaulFast, mReachStatic);
            if (n2 != 1) return "G6993 anchor fail: PawnCanAutomaticallyHaulFast_NewTemp 体内 CanReach(7 参) 调用数=" + n2 + "，要求 1";

            // 锚点④：作用域锚体内 IsGoodStoreCell 恰好 1 处（确认它是那条逐格调用链的上游）
            int n3 = CountCalls(mSearch, mGoodCell);
            if (n3 != 1) return "G6993 anchor fail: TryFindBestBetterStoreCellForWorker 体内 IsGoodStoreCell 调用数=" + n3 + "，要求 1";

            // 锚点⑤：两个调用点不得在同一方法体内同时出现（否则转译无法区分归属）
            if (CountCalls(mGoodCell, mReachStatic) != 0)
                return "G6993 anchor fail: IsGoodStoreCell 体内出现 ReachabilityUtility::CanReach(7 参)，归属判据会歧义";
            if (CountCalls(mHaulFast, mReachInstance) != 0)
                return "G6993 anchor fail: PawnCanAutomaticallyHaulFast_NewTemp 体内出现 Reachability::CanReach(4 参)，归属判据会歧义";

            
            //   否则异常路径滞留/双删静默复发而 Validate 仍 PASS（假绿）。
            MethodInfo fin = typeof(G6993).GetMethod("SearchCloseFinalizer",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(Exception), typeof(Ctx) }, null);
            if (fin == null || fin.ReturnType != typeof(Exception))
                return "G6993 anchor fail: SearchCloseFinalizer(Exception,Ctx)->Exception 缺失，异常路径作用域闭合失效，必须 Block。";
            if (fin.GetCustomAttributes(typeof(HarmonyFinalizer), false).Length != 1)
                return "G6993 anchor fail: SearchCloseFinalizer 未恰挂一个 [HarmonyFinalizer]（未挂则 Harmony 不注册、异常路径照样滞留），必须 Block。";
            if (typeof(G6993).GetMethod("SearchClose",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(MethodBase) }, null) != null)
                return "G6993 anchor fail: 旧 Postfix SearchClose 残留，与 Finalizer 双关必误删外层上下文，必须 Block。";

            // TB-130：宿主 TraverseParms / LocalTargetInfo 字段漂移必须 Block（组合键会漏字段）
            string[] tpFields = { "pawn", "mode", "maxDanger", "canBashDoors", "canBashFences", "alwaysUseAvoidGrid", "fenceBlocked", "avoidPersistentDanger", "avoidDarknessDanger", "avoidFog", "targetBuildable" };
            for (int i = 0; i < tpFields.Length; i++)
            {
                if (AccessTools.Field(typeof(TraverseParms), tpFields[i]) == null)
                    return "G6993 anchor fail: TraverseParms 字段缺失 " + tpFields[i] + "，TB-130 组合键无法覆盖，必须 Block。";
            }
            if (AccessTools.Property(typeof(LocalTargetInfo), "Thing") == null || AccessTools.Property(typeof(LocalTargetInfo), "Cell") == null)
                return "G6993 anchor fail: LocalTargetInfo.Thing/Cell 缺失，TB-130 组合键无法覆盖，必须 Block。";

            // 负对照：编造成员必须解析为 0
            if (AccessTools.TypeByName("RimWorld.StoreUtilityZZZ6993") != null)
                return "G6993负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(typeof(RimWorld.StoreUtility), "TryFindBestBetterStoreCellForWorkerZZZ6993",
                    new Type[]
                    {
                        typeof(Thing), typeof(Pawn), typeof(Map), typeof(RimWorld.Faction), typeof(RimWorld.ISlotGroup),
                        typeof(bool), typeof(IntVec3).MakeByRefType(), typeof(float).MakeByRefType(),
                        typeof(RimWorld.StoragePriority).MakeByRefType()
                    }, null) != null)
                return "G6993负对照失败：编造方法名竟然解析到了（判据空转）";
            return null;
        }

        public static string Report()
        {
            return "G6993 储位CanReach记忆: 搜索=" + searches + "｜宿主调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜超限=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Memos.Clear();
            CtxStack.Clear();
            calls = hits = misses = faults = overflows = searches = clears = patchedCell = patchedHaul = 0;
        }

        public static string Diagnostics()
        {
            return "G6993 储位CanReach记忆: 搜索=" + searches + ", 宿主原方法调用=" + calls
                 + ", 命中=" + hits + ", 未命中=" + misses + ", 超限=" + overflows
                 + ", 故障=" + faults + ", 整表作废=" + clears
                 + ", 搬运工表=" + Memos.Count + ", 上下文栈=" + CtxStack.Count
                 + ", 已改写(格/搬运)=" + patchedCell + "/" + patchedHaul
                 + ", resolved=" + resolved + ", diag=" + resolveDiagnostic;
        }

        public static string Stats()
        {
            return "searches=" + searches + " calls=" + calls + " hits=" + hits + " misses=" + misses
                 + " overflows=" + overflows + " faults=" + faults + " carriers=" + Memos.Count
                 + " patchedCell=" + patchedCell + " patchedHaul=" + patchedHaul;
        }
    }
}
