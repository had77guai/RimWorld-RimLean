// N2 · 常驻思考树 30 tick 全树求值节流
// 条目：D2.1-QC2-005（条目来源：静态检索分析）
// 合同：N2.A1.constant-tree-gate.v1（等级 A1）
//
// ── 原版实现依据（Assembly-CSharp 中的相关方法） ──────────────────────
//   Pawn.TickInterval：非世界 pawn 无条件 jobs?.JobTrackerTickInterval(delta)
//   JobTrackerTickInterval：IsHashIntervalTick(30, delta) 命中即无条件调
//                   DetermineNextConstantThinkTreeJob()，不检查 curJob 是否存在
//           同一方法后续还承载 curDriver 驱动 tick / job 过期 / FinalizeTick
//   DetermineNextConstantThinkTreeJob：
//                     ConstantThinkTree == null -> NoJob
//                     ConstantThinkNodeRoot.TryIssueJobPackage(pawn, default)
//                     异常 -> TryStartErrorRecoverJob -> NoJob
//   Pawn_Thinker.ConstantThinkNodeRoot => ConstantThinkTree.thinkRoot
//   ThinkNode_Conditional：Satisfied(pawn) == !invert 才进入子树
//   ThinkNode_Priority：顺序遍历 subNodes，首个有效结果即返回
//   ThinkNode_ConditionalCanDoConstantThinkTreeJobNow.Satisfied
//   ThinkNode_ConditionalCanDoLordJobNow.Satisfied
//   ThinkNode_ConditionalSpawned.Satisfied => pawn.Spawned
//
// ── 拦截点（单点转译） ────────────────────────────────────────────
//   Verse.AI.Pawn_JobTracker.DetermineNextConstantThinkTreeJob()

//   重定向到 N2.Issue(ThinkNode, Pawn, JobIssueParams)。N2.Issue 在不允许早退时原样调用原方法。
//   只替换这一条指令：外层 JobTrackerTickInterval 的驱动 tick / job 过期逻辑
//   与方法自身的 null 树判断、异常恢复全部保留。
//
// ── 早退判据（全部为「原树自身会返回 NoJob」的等价前置条件） ─────────────
//   形态一 DespawnedOnly：整树只有 Despawned 一支，且 pawn 在场。
//        => 该支的 ConditionalSpawned(invert=true) 对在场 pawn 必 false
//   形态二 Guarded：除 Despawned 外每支都被 CanDo* 门包住，且两门皆闭、且 pawn 在场。
//        => 门 C 与门 D 同时 false，Despawned 支亦 false
//   任何其它形态 / 未识别树 / 前置不成立 => 原样调用，零行为差。
//   形状表重建：换游戏清表（shapesReady=false）后，首次判定前惰性重建一次；
//   连续 200000 次前置检查零早退触发熔断停用早退判定（全走原树，见 EnsureShapes）。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("N2", "常驻思考树空转早退", 2, HostGen.V17), HarmonyPatch]
    public static class N2
    {
        public static ModuleState State;
        public const string ContractId = "N2.A1.constant-tree-gate.v1";
        // 人话四段式：改什么 / 好处 / 代价 / 安全网（\n 必须是转义字符，禁止真实换行）
        public const string ContractDescription = "改什么：每只 pawn 每 30 tick 都要把「常驻思考树」完整跑一遍（逃跑、找氧气、敌对反应、领主职责都在里面），即使它正在忙、即使树上每一支都注定返回空。本模块在动手前先算一遍这些分支的前置条件，全部注定为空时直接跳过这一次全树求值；其余情况照原样跑完整棵树。\n好处：理论上去掉一部分随 pawn 数增长的固定开销；倒地、被征召、精神崩溃、身上着火、昏迷的 pawn 命中最多。收益待测，本模块未做帧率实测，不对帧数作任何承诺。\n代价：本模块自己要跑一次前置条件检查（读 pawn 状态、比对常驻树结构），这是新增开销；命中率低时只有开销没有收益。常驻树形状在模块启动时按实际定义构建，换游戏清表后会在首次判定前按实际定义重建一次，形状不在已识别形态内的 pawn 一律走原路。模块默认关闭，开启属于实验，没效果属正常。\n安全：前置条件只要有一项不成立就立刻走原路；战斗、临床、逃命、找氧气的判定只要未被排除就一概不跳过；形状表不可用、重建失败或长期零早退触发熔断时会停用早退判定（照原样跑完整棵树）；任何异常会被捕获并指名停用本模块。";

        // 宿主程序集指纹：Assembly-CSharp.dll（与 Core.cs 中 Gate 的已知宿主哈希同源）

        private static MethodBase tickMethod;
        private static MethodInfo issueMethod;

        // 常驻树形状判定表：ThinkTreeDef -> 形状。启动期构建一次；换游戏被 Core 清表后，
        //   在首次进入早退判定前按实际定义重建一次（见 EnsureShapes），重建后只读。
        
        private enum Shape { Unknown = 0, DespawnedOnly = 1, Guarded = 2 }

        private static readonly Dictionary<ThinkTreeDef, Shape> Shapes = new Dictionary<ThinkTreeDef, Shape>();
        private static bool shapesReady;
        private static long skips, calls, nullRoots, unknownShapes, checks;
        // 零早退观测与形状重建计数（T21）：形状未就绪次数、惰性重建尝试/成功/异常、
        //   双门各自放行次数、未生成放行次数、连续零早退连击与历史峰值、熔断次数。
        //   正常时这些计数只在判定路径上自增，不分配、不读额外宿主状态。
        private static long shapeNotReady, shapeRebuildAttempts, shapeRebuilds, shapeRebuildFaults;
        private static long gateConstantOpen, gateLordOpen, guardNotSpawned;
        private static long noSkipStreak, maxNoSkipStreak, fuseTrips;
        private static bool shapeBuildAttempted, fuseTripped;
        // 安全熔断阈值：连续 200000 次前置检查零早退（且本会话从未早退）才停用早退判定。
        //   停用只是全走原树（严格等价），不改变任何行为；换游戏 Clear 后重新开始观测。
        private const long ZeroSkipFuseThreshold = 200000;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (tickMethod != null) return;
            tickMethod = AccessTools.Method(typeof(Pawn_JobTracker), "DetermineNextConstantThinkTreeJob", Type.EmptyTypes);
            issueMethod = AccessTools.Method(typeof(N2), nameof(Issue));
            if (tickMethod == null) throw new MissingMethodException("N2 DetermineNextConstantThinkTreeJob 签名缺失");
            if (issueMethod == null) throw new MissingMethodException("N2.Issue 缺失");
        }

        public static MethodBase[] Targets() { Resolve(); return new MethodBase[] { tickMethod }; }

        
        // 本类原先只有裸 [HarmonyPatch] + 一个 [HarmonyTranspiler]，既无类级 typeof 目标、
        // 也无 [HarmonyTargetMethods]，于是 Core 的 ApplyConfiguration 走
        // CreateClassProcessor(N2).Patch() 时 Harmony 取不到目标，拿 null 去打补丁：
        //     HarmonyException: Patching exception in method null
        //       ==> ArgumentException: Undefined target method for patch method ...N2::Transpiler
        // 外层被包成 HarmonyException，而挂载处的 catch 当时只记类型名，于是诊断里只留下一行
        // 「挂载失败：HarmonyException」——这正是早期两份诊断里 N2 停用的原因，
        // 与判据、与第三方 mod、与合同冲突全都无关，是本模块自身的纯缺陷。
        
        //  同一行号锚点会在下一次改动后失效——行号锚点是缺陷源，不是某几行写错了。
        //  目标一律按方法名引用，不写行号。
        // 写法与 N1 / N4 / N7 完全同形；根因与修法均已离线实测复现：
        // 同形坏类复现上述异常，同形好类在 .NET Framework 宿主下挂载成功。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 审计面：这些类型的任何方法被第三方 patch，都会触发 Gate 合同修订 -> 本模块自动走原路
        public static MethodBase[] Watches()
        {
            Resolve();
            return Gate.Methods(typeof(Pawn_Thinker), typeof(ThinkNode_Priority),
                typeof(ThinkNode_Conditional), typeof(ThinkNode_Subtree), typeof(ThinkTreeDef));
        }

        public static string Validate()
        {
            // 加固：Resolve 失败转失败串（模块级自足，不靠上层 catch）；tickMethod 空即失败串。
            //   Resolve 本身对 Targets()/Harmony 路径仍抛异常，fail-closed 不变。 
            try { Resolve(); }
            catch (MissingMethodException e) { return "N2目标方法解析失败:" + e.Message; }
            if (tickMethod == null) return "N2 DetermineNextConstantThinkTreeJob 签名缺失";
            // 加固：转译期依赖的原方法与三参 Issue 签名在 Validate 就钉死，缺失即失败串拒载，
            //   不把「挂载/转译时才爆」留到运行期（原先只在 Transpiler 里抛、catch 静默回退原流 = 假绿）。
            if (AccessTools.Method(typeof(ThinkNode), "TryIssueJobPackage", new[] { typeof(Pawn), typeof(JobIssueParams) }) == null)
                return "N2 ThinkNode.TryIssueJobPackage(Pawn,JobIssueParams) 签名缺失";
            if (AccessTools.Method(typeof(N2), nameof(Issue), new[] { typeof(ThinkNode), typeof(Pawn), typeof(JobIssueParams) }) == null)
                return "N2.Issue(ThinkNode,Pawn,JobIssueParams) 三参签名缺失（转译栈平衡依赖此签名）";
            if (Gate.ContractPolicyVersion < 2) return "N2要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N2宿主代际未认证";
            // 形状表停用说明（T21 核清，勿改成假绿）：
            //   BuildShapes 除此处与定义外无静态调用点；Core 在换游戏/新读档时统一调用
            //   各模块 Clear（N2.Clear 清空形状表并置 shapesReady=false），而窗口 B 复核
            //   严禁再调 Validate，故只靠启动期构建必然整场恒放行（54616 次检查 0 早退）。
            //   修法是合法时序内的惰性重建：首次进入 WouldBeNoJob 且表未就绪时，在
            //   pawn tick 的同一时序里按当时的 DefDatabase 重建一次（EnsureShapes），
            //   只读分类、不消耗 Rand、不写宿主状态；失败/空库则保持放行并计数，绝不放宽判据。
            //   双门核对：健康 pawn（在场、未倒地、未着火、非精神崩溃、未征召、清醒）下
            //   门 C 恒为真（与宿主 Satisfied 公式逐项一致），本就应放行走原树，不是缺陷；
            //   真正可早退的是双门皆闭（倒地不可爬/着火/精神崩溃/征召/不清醒等）与
            //   DespawnedOnly 且 pawn 在场。若重建后同一会话连续 200000 次检查仍零早退，
            //   熔断停用早退判定（全走原树），Diagnostics 中「形状未就绪/零早退连击/熔断」
            //   会如实可见，不再假装本模块在工作。
            return BuildShapes();
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量槽位：Slot = 模块清单行号 9（N2），与 ModuleProbe.Manifest[] 顺序一致。
        //   本模块唯一执行路径 = Issue（转译器把 TryIssueJobPackage 调用点重定向到这里）。
        private const int Slot = 9;

        // ------------------------------------------------------------------
        // 形状判定：Validate 阶段构建一次；Clear 后由 EnsureShapes 惰性重建一次。
        //   判据来自原版方法的语义，不靠字符串匹配业务节点名。
        // ------------------------------------------------------------------
        private static string BuildShapes()
        {
            shapeBuildAttempted = true;
            shapesReady = false;
            Shapes.Clear();
            foreach (ThinkTreeDef tree in DefDatabase<ThinkTreeDef>.AllDefs)
            {
                if (tree == null || tree.thinkRoot == null) continue;
                Shapes[tree] = Classify(tree.thinkRoot);
            }
            // 加固：空库返失败串由 Validate 上报，不再抛异常靠上层 catch；失败时 shapesReady 保持 false，Issue 走原路。
            // 空库不判失败：探针宿主不载入 DefDatabase 时此处恒空，游戏内 Validate 时点定义库已载入；空库时 shapesReady=false，Issue 走原路兜底（原建议的空库失败串在隔离探针下必然误触发，故只保留 tickMethod 解析断言）。
            shapesReady = Shapes.Count > 0;
            return null;
        }

        // 惰性重建：Clear 后首次判定前调用一次（合法生命周期点）。
        //   调用链仍在 pawn tick 内、DefDatabase 已载入，只做只读分类填自有字典，
        //   不调用宿主判定、不消耗 Rand、不改变 WouldBeNoJob 的任何判据；
        //   空库/异常只记账保持 shapesReady=false（全走原树），不抛给上层，
        //   也不置 Gate.Block——重建不可用只是放弃优化，不是宿主合同被破坏。
        //   本会话只尝试一次（shapeBuildAttempted），避免空库时逐次枚举 DefDatabase。
        private static bool EnsureShapes()
        {
            if (shapesReady) return true;
            if (shapeBuildAttempted || fuseTripped) return false;
            shapeBuildAttempted = true;
            shapeRebuildAttempts++;
            try
            {
                BuildShapes();
                if (!shapesReady) return false;
                shapeRebuilds++;
                return true;
            }
            catch (Exception)
            {
                // 半张表绝不放行：BuildShapes 已先清表，异常后再次清空并保持未就绪。
                shapeRebuildFaults++;
                Shapes.Clear();
                shapesReady = false;
                return false;
            }
        }

        // 零早退观测 + 安全熔断：只在 WouldBeNoJob 返回 false（走原树）时记账。
        //   连续零早退达到阈值且本会话从未早退时，停用早退判定（fuseTripped 后
        //   EnsureShapes 不再重建、WouldBeNoJob 直接放行），后续只剩计数自增。
        //   熔断只放弃优化、全走原树，与原版逐值等价；Clear（换游戏）后复位重测。
        private static void NoteNoSkipCheck()
        {
            noSkipStreak++;
            if (noSkipStreak > maxNoSkipStreak) maxNoSkipStreak = noSkipStreak;
            if (!fuseTripped && skips == 0 && noSkipStreak >= ZeroSkipFuseThreshold)
            {
                fuseTripped = true;
                fuseTrips++;
                shapesReady = false;
            }
        }

        // Despawned 子树形态（SubTrees_Misc.xml 实测）:
        //   ThinkNode_Subtree -> ThinkNode_ConditionalSpawned(invert=true) -> ...
        private static bool IsDespawnedGate(ThinkNode node)
        {
            ThinkNode_Subtree sub = node as ThinkNode_Subtree;
            if (sub == null || sub.subNodes.Count != 1) return false;
            ThinkNode_ConditionalSpawned spawned = sub.subNodes[0] as ThinkNode_ConditionalSpawned;
            return spawned != null && spawned.invert;
        }

        private static Shape Classify(ThinkNode root)
        {
            if (root == null) return Shape.Unknown;
            List<ThinkNode> top = root.subNodes;
            if (top == null || top.Count == 0) return Shape.Unknown;

            int despawned = 0, constant = 0, lord = 0, other = 0;
            for (int i = 0; i < top.Count; i++)
            {
                ThinkNode n = top[i];
                if (IsDespawnedGate(n)) despawned++;
                else if (n is ThinkNode_ConditionalCanDoConstantThinkTreeJobNow) constant++;
                else if (n is ThinkNode_ConditionalCanDoLordJobNow) lord++;
                else other++;
            }
            // 形态一：整树只有 Despawned 一支。实测（evidence\N2\N2Probe-report.txt）：
            //   ChimeraConstant / FleshmassNucleusConstant / NociosphereConstant / RevenantConstant
            if (despawned == 1 && constant == 0 && lord == 0 && other == 0) return Shape.DespawnedOnly;
            // 形态二：除 Despawned 外每一支都被两个 CanDo* 门包住。实测：
            //   HumanlikeConstant / AnimalConstant / InsectConstant / GhoulConstant
            if (other == 0 && despawned <= 1 && (constant + lord) >= 1) return Shape.Guarded;
            // 含未识别顶层分支的树（MechConstant 的 ConditionalPlayerMech 支、
            // WarUrchinConstant 的裸 JobGiver 支等）一律走原路。
            return Shape.Unknown;
        }

        // ------------------------------------------------------------------
        // 早退判据：true 表示「原树这一次必然返回 NoJob」。
        // 读取顺序按「最便宜 -> 最贵」排列；判定本身是新增开销。
        // ------------------------------------------------------------------
        private static bool WouldBeNoJob(ThinkNode root, Pawn pawn)
        {
            checks++;
            if (pawn == null || root == null) return false;
            if (!shapesReady)
            {
                // Clear 后恒放行口：先记账再惰性重建一次；重建仍不可用才放行。
                shapeNotReady++;
                if (!EnsureShapes()) return false;
            }

            Pawn_Thinker thinker = pawn.thinker;
            ThinkTreeDef tree = thinker == null ? null : thinker.ConstantThinkTree;
            Shape shape;
            if (tree == null || !Shapes.TryGetValue(tree, out shape) || shape == Shape.Unknown)
            {
                unknownShapes++;
                return false;
            }

            bool spawned = pawn.Spawned;
            // 形态一：只有「未生成」一支。在场 pawn 走该支时 ConditionalSpawned(invert=true)
            // 必为 false（Satisfied => pawn.Spawned），整树无其它分支 => NoJob。
            if (shape == Shape.DespawnedOnly) return spawned;
            // 未生成时 Despawned 支会命中（对未生成 pawn 为 true），绝不早退。
            if (!spawned) { guardNotSpawned++; return false; }

            // 门 C：(!Downed || CanCrawl) && !IsBurning() && !InMentalState
            //                        && !Drafted && Awake()
            //   与宿主 ThinkNode_ConditionalCanDoConstantThinkTreeJobNow.Satisfied 逐项一致；
            //   健康 pawn 下门 C 恒开，直接放行走原树（不是缺陷，跳过会丢工作）。
            bool canConstant = (!pawn.Downed || pawn.health.CanCrawl)
                && !pawn.IsBurning() && !pawn.InMentalState && !pawn.Drafted && pawn.Awake();
            if (canConstant) { gateConstantOpen++; return false; }
            // 门 D：!IsBurning() && !InMentalState && !Drafted && Awake()
            //                        && (!Downed || DutyActiveWhenDown())
            //   与宿主 ThinkNode_ConditionalCanDoLordJobNow.Satisfied 逐项一致；
            //   门 C 已闭而门 D 开时仍有领主工作可能，必须放行。
            bool canLord = !pawn.IsBurning() && !pawn.InMentalState && !pawn.Drafted
                && pawn.Awake() && (!pawn.Downed || pawn.DutyActiveWhenDown());
            if (canLord) { gateLordOpen++; return false; }
            return true;
        }

        // ------------------------------------------------------------------
        // 被重定向的调用点：替代原版
        //   pawn.thinker.ConstantThinkNodeRoot.TryIssueJobPackage(pawn, default(JobIssueParams))
        // 语义：允许早退 => ThinkResult.NoJob；否则 => 原调用，一次不差。
        
        //   压栈三件（this、Pawn、JobIssueParams）。IL.Redirect 只换 opcode/operand（Core.cs），
        
        
        //   本调用点传入的就是 default(JobIssueParams)，透传与写死 default 逐值等价。
        // ------------------------------------------------------------------
        public static ThinkResult Issue(ThinkNode root, Pawn pawn, JobIssueParams jobParams)
        {
            // 计量槽位：Slot = 模块清单行号 9（N2），与 ModuleProbe.Manifest[] 顺序一致。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Current(Gate.ContractRevision))
            { if (meter) ModuleProbe.Fallback(Slot); return Original(root, pawn, jobParams); }
            try
            {
                if (WouldBeNoJob(root, pawn))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    skips++;
                    noSkipStreak = 0;
                    State.Hits++;
                    return ThinkResult.NoJob;
                }
                NoteNoSkipCheck();
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                Gate.Block(State, "N2.Issue/" + Gate.Desc(e));
                return Original(root, pawn, jobParams);
            }
            if (meter) ModuleProbe.Miss(Slot);   // 不满足早退条件 ⇒ 走完整原树
            return Original(root, pawn, jobParams);
        }

        private static ThinkResult Original(ThinkNode root, Pawn pawn, JobIssueParams jobParams)
        {
            calls++;
            if (State != null) State.Misses++;
            if (root == null)
            {
                nullRoots++;
                return ThinkResult.NoJob;
            }
            return root.TryIssueJobPackage(pawn, jobParams);
        }

        // ------------------------------------------------------------------
        // 合同成员
        // ------------------------------------------------------------------
        public static void Clear()
        {
            Shapes.Clear();
            shapesReady = false;
            // 清表必须连带复位重建/熔断状态：下一场游戏首次判定前允许再惰性重建一次，
            //   零早退连击与峰值按新会话重新观测，上一场恒放行不带进新场。
            shapeBuildAttempted = false;
            fuseTripped = false;
            skips = 0; calls = 0; nullRoots = 0; unknownShapes = 0; checks = 0;
            shapeNotReady = 0; shapeRebuildAttempts = 0; shapeRebuilds = 0; shapeRebuildFaults = 0;
            gateConstantOpen = 0; gateLordOpen = 0; guardNotSpawned = 0;
            noSkipStreak = 0; maxNoSkipStreak = 0; fuseTrips = 0;
        }

        public static string Report()
        {
            return "N2 形状表=" + Shapes.Count + "｜早退=" + skips + "｜原树=" + calls + "｜空根=" + nullRoots + "｜未知形状=" + unknownShapes + "｜前置检查=" + checks + "｜形状未就绪=" + shapeNotReady + "｜重建尝试=" + shapeRebuildAttempts + "｜重建成功=" + shapeRebuilds + "｜重建异常=" + shapeRebuildFaults + "｜门C放行=" + gateConstantOpen + "｜门D放行=" + gateLordOpen + "｜未生成放行=" + guardNotSpawned + "｜零早退连击=" + noSkipStreak + "(峰" + maxNoSkipStreak + ")｜熔断=" + fuseTrips + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N2 形状表=" + Shapes.Count + "｜早退=" + skips + "｜原树=" + calls
                + "｜空根=" + nullRoots + "｜未知形状=" + unknownShapes + "｜前置检查=" + checks
                + "｜形状未就绪=" + shapeNotReady + "｜重建尝试=" + shapeRebuildAttempts + "｜重建成功=" + shapeRebuilds + "｜重建异常=" + shapeRebuildFaults + "｜门C放行=" + gateConstantOpen + "｜门D放行=" + gateLordOpen + "｜未生成放行=" + guardNotSpawned + "｜零早退连击=" + noSkipStreak + "(峰" + maxNoSkipStreak + ")｜熔断=" + fuseTrips;
        }

        // 只替换 DetermineNextConstantThinkTreeJob 体内唯一一条 TryIssueJobPackage 指令
        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                List<CodeInstruction> body = IL.Copy(instructions);
                MethodInfo original = AccessTools.Method(typeof(ThinkNode), "TryIssueJobPackage",
                    new[] { typeof(Pawn), typeof(JobIssueParams) });
                if (original == null) throw new MissingMethodException("N2 ThinkNode.TryIssueJobPackage 签名缺失");

                List<CodeInstruction> hits = new List<CodeInstruction>();
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], original)) hits.Add(body[i]);
                if (hits.Count != 1)
                    throw new InvalidOperationException("N2 原TryIssueJobPackage调用数=" + hits.Count + "，要求1");

                IL.Redirect(hits[0], issueMethod);
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "N2", e);
                return instructions;
            }
        }

        // 回退列（宿主方法｜补丁方法）：
        // Verse.AI.Pawn_JobTracker｜DetermineNextConstantThinkTreeJob｜N2.Transpiler
    }
}
