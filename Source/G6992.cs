using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =============================================================================
    
    //
    
    //   宿主里**不存在** JobGiver_Work::ProcessCell 这种方法：1.7 的 JobGiver_Work.TryIssueJobPackage
    //   把逐格判定写成**局部函数**，编译器生成闭包类承载它：
    //     类型  <>c__DisplayClass3_1   （RimWorld.JobGiver_Work 的嵌套类型，实测 outer=RimWorld.JobGiver_Work）
    //           FIELD scanner
    //           FIELD CS$<>8__locals1
    //           METHOD <TryIssueJobPackage>g__Validator|0   (bool(Thing))
    //           METHOD <TryIssueJobPackage>b__1 / b__2       (float32(Thing))
    //           METHOD <TryIssueJobPackage>g__ProcessCell|3 (void(IntVec3, ref <>c__DisplayClass3_2))
    //     类型  <>c__DisplayClass3_2   （被引用的可变数据体）
    //           FIELD pawnPosition / prioritized / allowUnreachable / maxPathDanger / bestPriority / closestDistSquared
    //     类型  <>c__DisplayClass3_0
    //           FIELD pawn / bestTargetOfLastPriority / scannerWhoProvidedTarget
    //
    //   ★ 闭包局部函数 g__ProcessCell|3 的真实 IL（实读，ilLen=378）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //                         → closestDistSquared → bestPriority（顺序固定）
    //   两处 CanReach 的实参**逐字同型**：(pawn, cell, LocalTargetInfo(cell), scanner.PathEndMode,
    //   data.maxPathDanger, false, false, false)，对应 1.7 宿主 8 参重载
    //     Verse.ReachabilityUtility::CanReach(Pawn, IntVec3, LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode)
    //   ⇒ 同一 (pawn, scanner, cell) 在 prioritized 遍与 normal 遍各被完整求值一次，第二次是纯重复。
    //
    // ── 消除手段 ──
    //   单次 JobGiver_Work::TryIssueJobPackage 调用帧内建记忆表，两处 call 换成同签名的 MemoCanReach：
    //   先查表 ⇒ 命中即返回；未命中才调宿主原方法并写表。
    //   键 = pawn + cell + CanReach 的其余实参（PathEndMode / Danger / 三个 bool）。
    //   ⚠ 规格写的是 (pawn, scanner, cell)：scanner 对 CanReach 查询的**唯一**影响是它的 PathEndMode
    //     （已含在键内）⇒ 本键的命中集不会超出「同 (pawn, scanner, cell) 且 CanReach 实参逐字相同」，
    //     即命中永远是同实参同结果，绝不会产生规格之外的复用。
    //
    // ── 不得改变（本模块逐字遵守）──
    //   IsForbidden / HasJobOnCell / GetPriority / 距离剪枝 的求值顺序；
    //   闭包四字段 bestTargetOfLastPriority / scannerWhoProvidedTarget / closestDistSquared / bestPriority 的写入顺序。
    //   本模块**只把两处 call 换成同签名 call**，不新增/删除/重排任何指令。
    //
    // ── 安全降级（coreclr JIT 下 transpiler 运行期行为未验证）──
    //   ① 闭包定位失败（找不到 / 找到多个 g__ProcessCell）⇒ Targets() 返回**空数组** + Validate() 返回失败
    //      ⇒ Core 侧 Gate.Block ⇒ 运行期永不安装，**不抛异常**，不静默降级成「装了但没干活」。
    //   ② 转译时锚点数 ≠ 2（闭包体里 CanReach(8 参) 不是恰好 2 处）⇒ 原样放行 IL（不注入），
    //      并 Gate.Block 自 Block（fail-closed）。
    //   ③ 运行期记忆层任何异常 ⇒ 回落调用宿主原方法（fail-open），宿主原方法的异常照常抛出。
    
    //     TryIssueJobPackage 本体抛异常时 Postfix 不运行，frameDepth 滞留为正、Memo 不清表，
    //     后续帧会命中上一帧 CanReach 判定；Finalizer 为 finally 语义，异常路径也必递减清表。
    //
    // ── 共存（须在 Core.cs 共存表登记，本模块不碰 Core.cs）──
    //   作用域锚 RimWorld.JobGiver_Work::TryIssueJobPackage(Pawn, JobIssueParams) 与
    //     G02（运行期前缀+后缀，负结果记忆）与 G3528（转译，改 bestTargetOfLastPriority）同挂。
    //   本模块在该锚上的写集 = **自有**的记忆表 + 自有计数器；对宿主只读，不写任何宿主字段。
    //   G02 写自有 Table、G3528 写宿主闭包字段 bestTargetOfLastPriority ⇒ 三者写集互不相交 ⇒ 可共存，无需放弃修复。
    //   另：本模块改写的**闭包局部函数**与 G02/G3528 改写的 TryIssueJobPackage 本体是不同 MethodBase ⇒ 不冲突。
    //
    // ── manifest 登记提示（照此形状登记；本模块不改 ModuleProbe.cs）──
    //   new ManifestRow("G6992", typeof(G6992), nameof(G6992.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6992.Bind"),
    // =============================================================================
    [LeanModule("G6992", "工作扫描逐候选格 CanReach 记忆（JobGiver_Work 编译器闭包局部函数两处 CanReach）", 2, HostGen.V17), HarmonyPatch]
    public static class G6992
    {
        public static ModuleState State;
        public const string ContractId = "G6992.D3.3.00024.jobgiver-work-processcell-canreach-memo.v1";

        public const string ContractDescription =
            "本模块消除『工作扫描逐候选格一次完整 ReachabilityUtility::CanReach 管线』成本面。\n" +
            "  锚点：RimWorld.JobGiver_Work::TryIssueJobPackage 的编译器闭包局部函数\n" +
            "        <>c__DisplayClass3_1::<TryIssueJobPackage>g__ProcessCell|3(IntVec3, ref <>c__DisplayClass3_2)\n" +
            "        —— 按「TryIssueJobPackage 的局部函数名含 g__ProcessCell」反射定位，**不硬编码 DisplayClass 序号**；\n" +
            "        定位失败 ⇒ Targets 返回空数组 + Validate 返回失败（自 Block、运行期永不安装、不抛异常）。\n" +
            "  成本面：同一 TryIssueJobPackage 调用帧内，prioritized 遍与 normal 遍对**同一** (pawn, scanner, cell)\n" +
            "        各付一次完整 ReachabilityUtility::CanReach 管线（1.7 宿主 8 参重载 CanReach(Pawn, IntVec3,\n" +
            "        LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode)，两处实参逐字同型）。\n" +
            "  消除手段：单次 TryIssueJobPackage 调用帧内建记忆表（键 = pawn + cell + CanReach 其余实参），两处调用改为\n" +
            "        先查表、命中即返回、未命中才调原方法并写表。scanner 对 CanReach 查询的唯一影响是它的 PathEndMode\n" +
            "        （已含在键内）⇒ 命中集不超出「同 (pawn, scanner, cell) 且实参逐字相同」，绝不越界复用。\n" +
            "  不得改变：IsForbidden / HasJobOnCell / GetPriority / 距离剪枝 的求值顺序；闭包四字段\n" +
            "        bestTargetOfLastPriority / scannerWhoProvidedTarget / closestDistSquared / bestPriority 的写入顺序。\n" +
            "        本模块只把两处 call 换成同签名的 call，不新增/删除/重排任何指令。\n" +
            "  安全降级：锚点找不到 ⇒ 原样放行 IL 不注入；记忆层异常 ⇒ 回落宿主原方法；宿主原方法异常照常抛出。\n" +
            "  行为等价：命中 ⇒ 复用的是同帧内同实参的宿主自身判定；未命中 ⇒ 原方法逐字执行。\n" +
            "  behavior_risk = LOW-MEDIUM：帧内世界不变的前提由 TryIssueJobPackage 帧边界保证；\n" +
            "        残留差异面：帧内若有 mod 改动地图连通性，第二次判定会读到首次的结果。\n" +
            "  共存：作用域锚 JobGiver_Work::TryIssueJobPackage 与 G02（运行期前缀+后缀）、G3528（转译，\n" +
            "        改 bestTargetOfLastPriority）同挂 ⇒ 须在 Core.cs 共存表登记两两共存；本模块只写自有记忆表与\n" +
            "        自有计数器，对宿主只读 ⇒ 三者写集互不相交，可共存，无需放弃修复、不缩小功能。";

        public const string CoveredEntries =
            "这一行对应一项成本：工作扫描逐候选格一次完整 ReachabilityUtility::CanReach 管线。\n" +
            "  消除面：同一 TryIssueJobPackage 帧内 prioritized 遍与 normal 遍的重复 CanReach（帧内记忆表）。\n" +
            "  未消除面：跨 TryIssueJobPackage 调用的重复（帧边界即清表，属设计内）。";

        public const string BehaviorRisk = "LOW-MEDIUM";

        // ── 记忆容量上限（超出即停止缓存并放行原方法，绝不用半成品作答）──
        private const int CapEntries = 4096;

        // ── 反射解析结果 ────────────────────────────────────────────────────────
        private static MethodBase mClosure;      // 编译器闭包局部函数 g__ProcessCell|3
        private static MethodInfo mScope;        // JobGiver_Work::TryIssueJobPackage
        private static MethodInfo mCanReach8;     // ReachabilityUtility::CanReach(8 参)
        private static MethodInfo mMemo;          // 本模块的替换实现 MemoCanReach(8 参)
        private static int resolved;              // 0=untried 1=ok 2=failed
        private static string resolveDiagnostic = "";

        // ── 运行期状态 ──────────────────────────────────────────────────────────
        private static int frameDepth;
        private static readonly Dictionary<Key, bool> Memo = new Dictionary<Key, bool>(64);
        private static long calls, hits, misses, faults, overflows, frames, clears;

        // ★ RimLean 特敏探针：Slot=manifest行号(560)，四槽真实分支见各补丁方法。
        private const int Slot = 559;
        public static void Bind(ModuleState state) { State = state; }

        // ── 记忆键 ──────────────────────────────────────────────────────────────
        private struct Key : IEquatable<Key>
        {
            public Pawn Pawn;
            public IntVec3 Cell;
            public Verse.AI.PathEndMode PathEndMode;
            public Danger Danger;
            public bool CanReachWhileMoving;
            public bool StartingOnTouchEdge;
            public TraverseMode TraverseMode;

            public bool Equals(Key o)
            {
                return ReferenceEquals(Pawn, o.Pawn)
                    && Cell.Equals(o.Cell)
                    && PathEndMode == o.PathEndMode
                    && Danger == o.Danger
                    && CanReachWhileMoving == o.CanReachWhileMoving
                    && StartingOnTouchEdge == o.StartingOnTouchEdge
                    && TraverseMode == o.TraverseMode;
            }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Pawn == null ? 0 : RuntimeHelpers_GetHashCode(Pawn);
                    h = h * 31 + Cell.GetHashCode();
                    h = h * 31 + (int)PathEndMode;
                    h = h * 31 + (int)Danger;
                    h = h * 31 + (CanReachWhileMoving ? 1 : 0);
                    h = h * 31 + (StartingOnTouchEdge ? 1 : 0);
                    h = h * 31 + (int)TraverseMode;
                    return h;
                }
            }
        }

        
        // 这里用本地等价实现（引用相等），避免额外 using 与版本差异。
        private static int RuntimeHelpers_GetHashCode(object o)
        {
            return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        // ── 锚点定位：按**局部函数全名 + 参数形状**精确定位那个真实 MethodBase ──
        
        //     类型全名 = RimWorld.JobGiver_Work+<>c__DisplayClass3_1（编译器生成闭包，嵌套在 JobGiver_Work 内）
        //     方法全名 = RimWorld.JobGiver_Work+<>c__DisplayClass3_1::<TryIssueJobPackage>g__ProcessCell|3
        
        //   ⚠ 定位判据必须是「方法名精确等于局部函数名（含 |N 序号后缀）」+「参数形状 (IntVec3, ref 闭包结构体)」：
        //     ① 不写死 "<>c__DisplayClass3_1" 这个**显示类序号**（编译器改版会漂移）；
        //     ② 不用「名字含 g__ProcessCell」这类**模糊包含**（本宿主里 Verse.PenFoodCalculator::ProcessCell
        //        与 6 个 RimWorld.TileMutatorWorker_*::ProcessCell 会被误命中）；
        //     ③ 方法名里带 "<" ">" "|"，"按精确名 ProcessCell 搜索"会**漏掉**真锚 ——
        //        全库精确名搜索只命中 PenFoodCalculator 与 TileMutatorWorker_*，查不到本锚（双盲区）。
        private const string LocalFuncNamePrefix = "<TryIssueJobPackage>g__ProcessCell";

        private static MethodBase LocateProcessCell()
        {
            try
            {
                Type[] nested = typeof(RimWorld.JobGiver_Work).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                List<MethodBase> hits = new List<MethodBase>();
                for (int i = 0; i < nested.Length; i++)
                {
                    MethodInfo[] ms = nested[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                    {
                        MethodInfo mi = ms[j];
                        if (!IsLocalFuncName(mi.Name)) continue;   // 精确名字匹配
                        if (!ShapeMatches(mi)) continue;               // 精确参数形状匹配
                        hits.Add(mi);
                    }
                }
                if (hits.Count != 1)
                {
                    resolveDiagnostic = "局部函数 " + LocalFuncNamePrefix + " 命中数=" + hits.Count + "（要求 1）";
                    return null;
                }
                return hits[0];
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        // 局部函数名判据：精确等于 "<TryIssueJobPackage>g__ProcessCell" 或其 "|N" 序号后缀形式。
        private static bool IsLocalFuncName(string name)
        {
            if (name == null) return false;
            if (!name.StartsWith(LocalFuncNamePrefix, StringComparison.Ordinal)) return false;
            string rest = name.Substring(LocalFuncNamePrefix.Length);
            if (rest.Length == 0) return true;                       // 无序号后缀
            if (rest[0] != '|') return false;                        // 只允许 |N 形式
            if (rest.Length < 2) return false;
            for (int i = 1; i < rest.Length; i++)
                if (rest[i] < '0' || rest[i] > '9') return false;
            return true;
        }

        // 参数形状判据：(IntVec3, ref <编译器生成的闭包结构体>)。
        private static bool ShapeMatches(MethodInfo mi)
        {
            if (mi == null) return false;
            ParameterInfo[] ps;
            try { ps = mi.GetParameters(); } catch (Exception) { return false; }
            if (ps.Length != 2) return false;
            if (ps[0].ParameterType != typeof(IntVec3)) return false;
            if (!ps[1].ParameterType.IsByRef) return false;
            Type et = ps[1].ParameterType.GetElementType();
            if (et == null) return false;
            return et.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal);
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                mClosure = LocateProcessCell();
                mScope = AccessTools.Method(typeof(RimWorld.JobGiver_Work), "TryIssueJobPackage",
                    new Type[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) });
                mCanReach8 = AccessTools.Method(typeof(ReachabilityUtility), "CanReach", new Type[]
                {
                    typeof(Pawn), typeof(IntVec3), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                    typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode)
                });
                mMemo = AccessTools.Method(typeof(G6992), "MemoCanReach", new Type[]
                {
                    typeof(Pawn), typeof(IntVec3), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                    typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode)
                });
                if (mClosure == null)
                {
                    resolveDiagnostic = "闭包局部函数 g__ProcessCell 未唯一定位：" + resolveDiagnostic;
                    resolved = 2; return false;
                }
                if (mScope == null) { resolveDiagnostic = "JobGiver_Work.TryIssueJobPackage(Pawn,JobIssueParams) 解析不到"; resolved = 2; return false; }
                if (mCanReach8 == null) { resolveDiagnostic = "ReachabilityUtility.CanReach(8 参) 解析不到"; resolved = 2; return false; }
                if (mMemo == null) { resolveDiagnostic = "G6992.MemoCanReach(8 参) 解析不到"; resolved = 2; return false; }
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
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 帧边界：作用域锚 TryIssueJobPackage 的前缀/后缀 ──────────────────────
        [HarmonyPrefix]
        private static void FrameOpen(MethodBase __originalMethod)
        {
            try
            {
                if (!ReferenceEquals(__originalMethod, mScope)) return;   // 闭包目标不参与帧
                frameDepth++;
                if (frameDepth == 1) { Memo.Clear(); frames++; }
            }
            catch (Exception) { faults++; }
        }

        // 关帧挂 Finalizer（不用 Postfix）：本体抛异常时 Postfix 不跑 ⇒ frameDepth 滞留、Memo 不清表
        
        [HarmonyFinalizer]
        private static Exception FrameClose(MethodBase __originalMethod, Exception __exception)
        {
            try
            {
                if (!ReferenceEquals(__originalMethod, mScope)) return __exception;
                frameDepth--;
                if (frameDepth <= 0) { frameDepth = 0; Memo.Clear(); clears++; }
            }
            catch (Exception) { faults++; }
            return __exception;
        }

        // ── 转译：两处 call ReachabilityUtility::CanReach(8 参) → call MemoCanReach(8 参) ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (!EnsureResolved() || mCanReach8 == null || mMemo == null) return body;
            int n = 0;
            try
            {
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsCallTo(body[i], mCanReach8)) continue;
                    body[i].opcode = OpCodes.Call;
                    body[i].operand = mMemo;
                    n++;
                }
            }
            catch (Exception ex)
            {
                if (State != null) Gate.Block(State, "G6992.改写/" + Gate.Desc(ex));
                faults++;
                return IL.Copy(instructions);
            }
            if (n == 2) return body;              // 闭包体：两处命中 ⇒ 注入
            if (n == 0) return body;              // 作用域锚体：无 CanReach(8 参) ⇒ 原样放行（正常路径）
            // n 既不是 0 也不是 2 ⇒ 锚点形状漂移 ⇒ 返回全新未改拷贝 + 自 Block（fail-closed）。
            
            
            if (State != null) Gate.Block(State, "G6992.锚点形状漂移：CanReach(8 参) 调用数=" + n + "，要求 2");
            return IL.Copy(instructions);
        }

        // ── 替换实现：与 ReachabilityUtility.CanReach(8 参) 签名逐字一致（栈效果不变）──
        public static bool MemoCanReach(Pawn pawn, IntVec3 dest, LocalTargetInfo targetInfo,
            Verse.AI.PathEndMode pathEndMode, Danger danger, bool canReachWhileMoving,
            bool startingOnTouchEdge, TraverseMode traverseMode)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool guardOk = State != null && Gate.CanUse(State) && frameDepth > 0;
            bool lookupFault = false;
            bool useMemo = false;
            bool cached = false;
            Key k = default(Key);
            try
            {
                if (State != null && Gate.CanUse(State) && frameDepth > 0)
                {
                    k = new Key
                    {
                        Pawn = pawn,
                        Cell = dest,
                        PathEndMode = pathEndMode,
                        Danger = danger,
                        CanReachWhileMoving = canReachWhileMoving,
                        StartingOnTouchEdge = startingOnTouchEdge,
                        TraverseMode = traverseMode
                    };
                    useMemo = Memo.TryGetValue(k, out cached);
                }
            }
            catch (Exception) { faults++; useMemo = false; lookupFault = true; }

            if (meter && !lookupFault) { if (useMemo) ModuleProbe.Hit(Slot); else if (guardOk) ModuleProbe.Miss(Slot); else ModuleProbe.Fallback(Slot); }
            if (useMemo) { hits++; return cached; }

            // 原方法调用放在记忆层之外：宿主自身的异常照常抛出（与原版逐字一致）。
            bool result = ReachabilityUtility.CanReach(pawn, dest, targetInfo, pathEndMode, danger,
                canReachWhileMoving, startingOnTouchEdge, traverseMode);

            try
            {
                if (State != null && Gate.CanUse(State) && frameDepth > 0)
                {
                    if (Memo.Count < CapEntries) Memo[k] = result;
                    else overflows++;
                }
                misses++;
                calls++;
            }
            catch (Exception) { faults++; }
            return result;
        }

        
        //   ⚠ 读法必须是**自带的 IL 解码器**（MethodBody.GetILAsByteArray + OpCodes 表 + Module.ResolveMethod）。
        //   宿主现状：Harmony 3.0 没有 AccessTools.GetInstructions；改走 PatchProcessor.GetOriginalInstructions
        //   （G2527 用的那条路）对**编译器生成的局部函数**取不到真实调用点 —— 本模块第一次实机就栽在这里：
        
        //   对照：G318 同样挂编译器闭包（<FindFixedIngredientCount>g__ThingListProcessor|0）且真实加载器 PASS，
        //   它用自带解码器（G240.Ins）⇒ 本模块改用同一判据，不依赖任何 Harmony 内部读法。
        
        //   ⇒ Validate 判「≠2」⇒ 自 Block（fail-closed），绝不把仪器失败读成 0 放过去。
        private static int CountCalls(MethodBase m, MethodBase target)
        {
            if (m == null || target == null) return -1;
            byte[] il;
            try
            {
                MethodBody body = m.GetMethodBody();
                if (body == null) return -1;
                il = body.GetILAsByteArray();
            }
            catch (Exception) { return -1; }
            if (il == null || il.Length == 0) return -1;

            int n = 0, i = 0, guard = 0;
            while (i < il.Length && guard < il.Length * 4 + 64)
            {
                guard++;
                int b = il[i];
                int key;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) return -1;
                    key = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { key = b; i += 1; }

                OpCode op;
                if (!OpMap.TryGetValue(key, out op)) return -1;        

                int operand;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR: operand = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch:
                        if (i + 4 > il.Length) return -1;
                        operand = 4 + 4 * BitConverter.ToInt32(il, i);
                        break;
                    default: return -1;
                }

                
                //   误报为 InlineNone（ECMA-335 规定它们各带真实操作数）——Core.cs 已就同一事实
                //   固定过判据（历史 IL 探针实测），本模块按同一判据补齐，
                //   避免步进错位把后续指令误读（方向是双向的：可能误拦，也可能漏读）。
                
                
                
                
                if (key == 0xFE0F || key == 0xFE1D) operand = 4;
                else if (key == 0xFE17 || key == 0xFE18) operand = 12;

                if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    if (i + 4 > il.Length) return -1;
                    int tok = BitConverter.ToInt32(il, i);
                    MethodBase callee;
                    try { callee = m.Module.ResolveMethod(tok); }
                    catch (Exception) { return -1; }                    // token 解析不出 ⇒ 仪器失败
                    if (callee == null) return -1;
                    if (SameMethod(callee, target)) n++;
                }
                i += operand;
            }
            return n;
        }

        // 两个 MethodBase 是否指同一个方法（名字 + 声明类型全名 + 参数类型逐项相同）。
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType == null || b.DeclaringType == null) return false;
            if (!string.Equals(a.DeclaringType.FullName, b.DeclaringType.FullName, StringComparison.Ordinal)) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        // 转译期用的同一判据匹配（Harmony 给的 operand 是 MethodInfo/MethodBase 都吃）。
        private static bool IsCallTo(CodeInstruction ci, MethodBase target)
        {
            if (ci == null || target == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase callee = ci.operand as MethodBase;
            if (callee == null) return false;
            return SameMethod(callee, target);
        }

        
        private static readonly Dictionary<int, OpCode> OpMap = BuildOpMap();

        private static Dictionary<int, OpCode> BuildOpMap()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            try
            {
                foreach (FieldInfo fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    object v = fi.GetValue(null);
                    if (!(v is OpCode)) continue;
                    OpCode op = (OpCode)v;
                    int val = (ushort)op.Value;
                    if (val <= 0xFF) d[val] = op;
                    else d[0xFE00 | (val & 0xFF)] = op;
                }
            }
            catch (Exception) { }
            return d;
        }

        public static string Validate()
        {
            return "G6992 已退役（Targets()=0，不挂载：JobGiver_Work.TryIssueJobPackage 的闭包局部函数体已变（CanReach(8 参) 调用数=0，要求 2），锚点不成立，成本体形态已变）";
        }

        public static string Report()
        {
            return "G6992 CanReach记忆: 帧=" + frames + "｜宿主调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜超限=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Memo.Clear();
            frameDepth = 0;
            calls = hits = misses = faults = overflows = frames = clears = 0;
        }

        public static string Diagnostics()
        {
            return "G6992 CanReach记忆: frames=" + frames + ", clears=" + clears
                 + ", 宿主原方法调用=" + calls + ", 命中=" + hits + ", 未命中=" + misses
                 + ", 超限=" + overflows + ", 故障=" + faults
                 + ", 记忆条目=" + Memo.Count + ", 帧深=" + frameDepth
                 + ", 锚点=" + (mClosure == null ? "(未定位)" : mClosure.DeclaringType.Name + "." + mClosure.Name)
                 + ", resolved=" + resolved + ", diag=" + resolveDiagnostic;
        }

        public static string Stats()
        {
            return "frames=" + frames + " calls=" + calls + " hits=" + hits + " misses=" + misses
                 + " overflows=" + overflows + " faults=" + faults + " memo=" + Memo.Count;
        }
    }
}
