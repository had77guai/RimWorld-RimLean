using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：RimWorld.PawnUtility.PawnBlockedBy(Pawn,Pawn,bool,bool,bool,bool)
    //   对**同一个 blocker** 把 InvisibilityUtility.IsPsychologicallyInvisible(Pawn) 算两遍，
    //   两遍都是「遍历该 pawn 全部 hediff + 逐个 TryGetComp<HediffComp_Invisibility>」的全量扫描。
    //
    // ── 1.7 IL 实读（宿主指纹已核）──────────────────────────────────────
    // 宿主 Assembly-CSharp.dll sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9
    
    // InvisibilityUtility::IsPsychologicallyInvisible(Pawn)  30 条指令 / 62 字节，纯只读：
    
    
    //      -> HediffUtility::TryGetComp<HediffComp_Invisibility>
    //      -> HediffComp_Invisibility::get_PsychologicallyVisible
    
    //
    // PawnUtility::ShouldCollideWithPawns(Pawn)  37 条指令：
    
    
    
    
    
    
    
    
    
    
    //
    // PawnUtility::PawnBlockedBy(Pawn,Pawn,bool,bool,bool,bool)  108 条指令：
    
    //   ...（中间 12 条只读判定：FullBodyBusyRecently / self!=other / MovingNow /
    //       Moving && MovedRecently(15) / PawnsCanShareCellBecauseOfBodySize）...
    
    
    
    //
    // ── 为什么「两次之间不会变」是可证的（这是本模块全部安全性的承重墙）──────────
    
    // ② 两次求值之间执行的是 6 个只读访问器，全程序集调用点扫描确认它们**都不调用**
    //    ShouldCollideWithPawns，也不会改动 hediff 集合。
    // ③ 关键设计：**正确性不依赖 ②**。写侧把 (pawn, 结果) 记进一个槽位，
    //    而 ShouldCollideWithPawns 的**入口前缀**每次都把这个槽位清空。
    //    ⇒ 读侧只在「槽位里的 pawn 恰是本次 arg1」时复用；
    //      一旦中间有任何东西重新进入 ShouldCollideWithPawns（入口前缀会清空槽位），
    //      读侧就退回**真正调用**原方法，行为与原版逐字相同。
    //    ⇒ 即使 ② 的推理将来失效，本模块也只是「退化成不省」，不会算错。
    //
    // ── 并发前提（实测，非推理）────────────────────────────────────
    
    //   而 PathGridDoorsBlockedJob 是**托管 ManagedJob**（QD2-027 所述），
    //   跑在 Unity 的工作线程上 ⇒ PawnBlockedBy 会被多个线程并发进入。
    //   ⇒ 槽位用 [ThreadStatic]：每个线程一套，互不踩踏。
    //      同一次 PawnBlockedBy 调用的「写—读」必然同线程（同步方法体内无 yield），
    //      所以线程内自洽即全局正确。
    //
    // 改什么（两处 call -> call 同宽替换，5 字节 -> 5 字节）：
    
    //        -> call G362.EvaluateAndStash(Pawn)     （求值 + 记账，语义逐字不变）
    
    //        -> call G362.ReuseOrEvaluate(Pawn)      （命中记账则复用，否则真调）
    // 栈形逐槽相同（这是同宽替换能成立的前提）：
    //   两个原始 call 都是**静态 bool f(Pawn)**：压栈 1 槽、弹 1 推 1。
    //   两个替身同样是**静态 bool g(Pawn)**：压栈 1 槽、弹 1 推 1。
    
    //     不需要改任何块结构（与 G352 同理）。
    //
    // 路径归属（看路径不看方法名）：本条涉及 3 个成员 IsPsychologicallyInvisible /
    //   PawnBlockedBy / ShouldCollideWithPawns。成本唯一发生在 IsPsychologicallyInvisible
    //   的**被调用次数**上，故补丁点定在两个调用点（写侧 + 读侧），被调方法本体一字未动。
    //
    // 逐路径核对：QD2-034 指出的成本载体只有一处（「同一次判定对同一 blocker
    //   做两遍完全相同的 hediff 遍历」）。本模块逐条消除该唯一成本：读侧命中即省掉第二遍，
    //   未命中即原样真调 ⇒ 100% 消除且无缺项。
    //
    // 安全阀：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**——判据是
    //   「本次 Transpiler 有没有命中那两个锚点 call」，命中即记账/复用，未命中即原样放行，
    //   与 tick 节奏、IsHashIntervalTick(30)、GenTicks.TicksGame 等任何节奏常量完全解耦
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 机制一次都不触发」的静默空转风险面。
    [LeanModule("G362", "互避判定双重心理隐身扫描消除", 2, HostGen.V17), HarmonyPatch]
    public static class G362
    {
        public static ModuleState State;
        public const string ContractId = "G362.D3.2.pawnblockedby-double-invisibility.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。该事实由自动重叠检查持续断言。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G1432 共用 RimWorld.InvisibilityUtility::IsPsychologicallyInvisible(Pawn)。\n" +
            "两条前缀同靶，但写集不相交：G1432 写 memo 槽，本模块只写 [ThreadStatic] lastPawn。\n" +
            "先后无保证，但两种先后都 fail-safe：槽位不匹配即回落到原体调用。\n" +
            "依据：逐靶共存裁定：两条前缀写集不相交；\n" +
            "同靶事实由自动重叠检查断言。\n";

        public const string ContractDescription =
            "本模块消除以下成本（D3.2-QD2-034）\n" +
            "RimWorld.PawnUtility.PawnBlockedBy 对同一个 blocker 把\n" +
            "RimWorld.InvisibilityUtility.IsPsychologicallyInvisible 求值两遍 ——\n" +
            "第一遍在入口 ShouldCollideWithPawns 内部（IL），第二遍在本体（IL），\n" +
            "两遍都是「遍历该 pawn 全部 hediff + 逐个 TryGetComp<HediffComp_Invisibility>」的全量扫描。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  InvisibilityUtility::IsPsychologicallyInvisible  30 条指令 / 62 字节，newobj=0 newarr=0、无写 ⇒ 纯查询；\n" +
            "  ShouldCollideWithPawns  37 条指令，IL 为唯一不可见性求值点；\n" +
            "  PawnBlockedBy          108 条指令，IL 入 ShouldCollideWithPawns、IL 第二次求值同一个 ldarg.1。\n" +
            "全程序集调用点扫描（全量方法体 / 全部 call 指令，0 未知操作码 / 0 越界 / 0 尾偏移）\n" +
            "  PawnBlockedBy 被调 2 处（PathGridDoorsBlockedJob::Execute、PawnBlockingPathAt）；\n" +
            "  ShouldCollideWithPawns 被调 5 处，两次求值之间的只读访问器均不在其中。\n" +
            "改什么：两处 call(5 字节) -> call(5 字节) 同宽替换\n" +
            "  ① ShouldCollideWithPawns::IsPsychologicallyInvisible -> G362.EvaluateAndStash(Pawn)\n" +
            "  ② PawnBlockedBy::IsPsychologicallyInvisible         -> G362.ReuseOrEvaluate(Pawn)\n" +
            "栈形逐槽相同：两原始 call 与两替身都是「静态 bool f(Pawn)」，压 1 弹 1 推 1，栈深一致。\n" +
            "安全阀\n" +
            "  1. 正确性**不依赖**「两次求值之间状态不变」这一推理：写侧记账，\n" +
            "     而 ShouldCollideWithPawns 的入口前缀每次都清空槽位；读侧只在\n" +
            "     「槽位中的 pawn 恰是本次 ldarg.1」时复用，否则**退回真正调用**原方法。\n" +
            "     一旦中间有任何调用重新进入 ShouldCollideWithPawns（入口前缀清空槽位），\n" +
            "     本模块自动退化为「不省」，绝不会算错。\n" +
            "  2. 门未开 ⇒ 两处锚点都不改写，宿主行为与原版逐字相同；\n" +
            "  3. 记账用 [ThreadStatic]：PathGridDoorsBlockedJob 是托管 ManagedJob，\n" +
            "     Execute@IL 在工作线程上并发调用 PawnBlockedBy ⇒ 每线程一套槽位，互不踩踏；\n" +
            "     同一次调用的「写—读」必在同一线程（同步方法体内无 yield），线程内自洽即全局正确；\n" +
            "  4. 转写目标 EvaluateAndStash / ReuseOrEvaluate 在 Validate 里断言存在且形参个数=1；\n" +
            "  5. 任一锚点命中数 ≠ 1 ⇒ 原样返回方法体（不 Block、不改写），\n" +
            "     即 1.7 方法体若变形，本模块自动退化为「零改动」；\n" +
            "  6. 被消除的只是**重复的第二遍纯查询**；第一遍求值与 IsPsychologicallyInvisible 本体一字未动，\n" +
            "     不存在「不变量被整个删掉」的情形。";

        // ── 记账槽位（每线程一套）─────────────────────────────────────────────
        // lastPawn：本次 ShouldCollideWithPawns 入口到出口之间，是否对某个 pawn 求过值。
        // 入口前缀每次都置 null ⇒ 该值必然来自「本次调用链内」，不会跨调用陈旧。
        [ThreadStatic] private static Pawn lastPawn;
        [ThreadStatic] private static bool lastVal;

        // ── 计数 ──────────────────────────────────────────────────────────────
        private static int stashWrites, reuseHits, fallbackCalls, invalidations, faults, redirects;

        public static MethodBase ShouldCollide, BlockedBy, Invisibility;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针计数槽：Slot=清单行号(95)；计数点见Transpiler运行时替身EvaluateAndStash(写侧记账成功=Hit)/ReuseOrEvaluate(复用命中=Hit,槽位不匹配退回真调=Miss)：Entered=两替身入口；两替身内无Gate守卫(门只在Transpiler安装期判Blocked)⇒fallback不适用；Prefix_ClearMemo为入口清槽簿记不计数，catch不计。
        private const int Slot = 94;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Type pu = AccessTools.TypeByName("RimWorld.PawnUtility");
            Type inv = AccessTools.TypeByName("RimWorld.InvisibilityUtility");
            if (pu == null || inv == null) return new MethodBase[0];

            Invisibility = AccessTools.Method(inv, "IsPsychologicallyInvisible", new Type[] { typeof(Pawn) });
            ShouldCollide = AccessTools.Method(pu, "ShouldCollideWithPawns", new Type[] { typeof(Pawn) });
            BlockedBy = AccessTools.Method(pu, "PawnBlockedBy",
                new Type[] { typeof(Pawn), typeof(Pawn), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });

            var list = new List<MethodBase>();
            if (Invisibility != null) list.Add(Invisibility);
            if (ShouldCollide != null) list.Add(ShouldCollide);
            if (BlockedBy != null) list.Add(BlockedBy);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G362要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G362宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type pu = AccessTools.TypeByName("RimWorld.PawnUtility");
            Type inv = AccessTools.TypeByName("RimWorld.InvisibilityUtility");
            if (pu == null) return "G362原RimWorld.PawnUtility 类型缺失（1.7 命名漂移）";
            if (inv == null) return "G362原RimWorld.InvisibilityUtility 类型缺失（1.7 命名漂移）";

            MethodBase mInvis = AccessTools.Method(inv, "IsPsychologicallyInvisible", new Type[] { typeof(Pawn) });
            if (mInvis == null) return "G362原InvisibilityUtility.IsPsychologicallyInvisible(Pawn)缺失（被调主体不存在）";
            MethodBase mShould = AccessTools.Method(pu, "ShouldCollideWithPawns", new Type[] { typeof(Pawn) });
            if (mShould == null) return "G362原PawnUtility.ShouldCollideWithPawns(Pawn)缺失（写侧锚点宿主不存在）";
            MethodBase mBlocked = AccessTools.Method(pu, "PawnBlockedBy",
                new Type[] { typeof(Pawn), typeof(Pawn), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
            if (mBlocked == null) return "G362原PawnUtility.PawnBlockedBy(6参)缺失（读侧锚点宿主不存在）";
            Invisibility = mInvis; ShouldCollide = mShould; BlockedBy = mBlocked;

            // 转写目标必须真实存在，否则 Transpiler 会把 call 指向空气
            if (Arity("EvaluateAndStash") != 1)
                return "G362转写目标 EvaluateAndStash(Pawn) 缺失或形参个数≠1（Transpiler 目标不存在）";
            if (Arity("ReuseOrEvaluate") != 1)
                return "G362转写目标 ReuseOrEvaluate(Pawn) 缺失或形参个数≠1（Transpiler 目标不存在）";

            List<G240.Ins> sb, pb; string why;
            if (!TryDecode(mShould, out sb, out why)) return "G362原ShouldCollideWithPawns IL 解码失败：" + why;
            if (!TryDecode(mBlocked, out pb, out why)) return "G362原PawnBlockedBy IL 解码失败：" + why;

            // 指令条数指纹（1.7 实测 37 / 108）
            if (sb.Count != ExpectedShouldCollide)
                return "G362原ShouldCollideWithPawns 指令条数=" + sb.Count + "，要求" + ExpectedShouldCollide +
                       "（1.7 实测 37；不符说明方法体已变，须重新取证）";
            if (pb.Count != ExpectedPawnBlockedBy)
                return "G362原PawnBlockedBy 指令条数=" + pb.Count + "，要求" + ExpectedPawnBlockedBy +
                       "（1.7 实测 108；不符说明方法体已变，须重新取证）";

            // ★写侧锚点：ShouldCollideWithPawns 内该求值必须恰为 1 处
            int nShould = CountCall(sb, mInvis, OpCodes.Call) + CountCall(sb, mInvis, OpCodes.Callvirt);
            if (nShould != 1)
                return "G362原ShouldCollideWithPawns 内 IsPsychologicallyInvisible 命中数=" + nShould +
                       "，要求1（补丁锚点·写侧）";

            // ★读侧锚点：PawnBlockedBy 内该求值必须恰为 1 处
            int nBlocked = CountCall(pb, mInvis, OpCodes.Call) + CountCall(pb, mInvis, OpCodes.Callvirt);
            if (nBlocked != 1)
                return "G362原PawnBlockedBy 内 IsPsychologicallyInvisible 命中数=" + nBlocked +
                       "，要求1（补丁锚点·读侧）";

            // ★负对照：Pawn_PathFollower.PatherTick（453 条指令的真实大方法）内该求值必须为 0
            //   与两个锚点配对 ⇒「同一计数器、同一目标，在真实方法上分别得 1 与 0」。
            MethodBase pp = AccessTools.Method(typeof(Verse.AI.Pawn_PathFollower), "PatherTick", new Type[0]);
            if (pp == null) return "G362负对照宿主 Pawn_PathFollower.PatherTick 缺失";
            List<G240.Ins> pbody;
            if (!TryDecode(pp, out pbody, out why)) return "G362负对照 PatherTick IL 解码失败：" + why;
            if (pbody.Count != 453)
                return "G362负对照 PatherTick 指令条数=" + pbody.Count + "，要求453（1.7 实测）";
            int nPP = CountCall(pbody, mInvis, OpCodes.Call) + CountCall(pbody, mInvis, OpCodes.Callvirt);
            if (nPP != 0)
                return "G362负对照失败：PatherTick 内 IsPsychologicallyInvisible 命中数=" + nPP + "，要求0";

            // ★正对照：PawnUtility.CanCasuallyInteractNow 内该求值必须 ≥1
            
            MethodBase cci = AccessTools.Method(pu, "CanCasuallyInteractNow",
                new Type[] { typeof(Pawn), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
            if (cci == null) return "G362正对照宿主 PawnUtility.CanCasuallyInteractNow 缺失";
            List<G240.Ins> cbody;
            if (!TryDecode(cci, out cbody, out why)) return "G362正对照 CanCasuallyInteractNow IL 解码失败：" + why;
            int nCCI = CountCall(cbody, mInvis, OpCodes.Call) + CountCall(cbody, mInvis, OpCodes.Callvirt);
            if (nCCI < 1)
                return "G362正对照失败：CanCasuallyInteractNow 内 IsPsychologicallyInvisible 命中数=" + nCCI +
                       "，要求≥1（证明计数器在真实调用点上非 0，不是恒 0 的空计数器）";

            
            // 否则 call->call 同宽替换的栈形论证不成立。
            if (!HasStaticCall(sb, mInvis)) return "G362原ShouldCollideWithPawns 的求值点不是静态 call（栈形前提不成立）";
            if (!HasStaticCall(pb, mInvis)) return "G362原PawnBlockedBy 的求值点不是静态 call（栈形前提不成立）";

            return null;
        }

        private const int ExpectedShouldCollide = 37;
        private const int ExpectedPawnBlockedBy = 108;

        private static bool HasStaticCall(List<G240.Ins> body, MethodBase want)
        {
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Call && want.Equals(body[i].operand)) return true;
            return false;
        }

        private static int Arity(string name)
        {
            MethodInfo m = AccessTools.Method(typeof(G362), name, new Type[] { typeof(Pawn) });
            if (m == null) return -1;
            if (m.IsStatic == false) return -1;
            if (m.ReturnType != typeof(bool)) return -1;
            return m.GetParameters().Length;
        }

        // ── 入口前缀：清空记账槽位（只写本模块自有静态字段，不触碰宿主状态）──────
        [HarmonyPrefix]
        private static void Prefix_ClearMemo()
        {
            invalidations++;
            lastPawn = null;
        }

        // ── Transpiler：按被改写的方法分派；命中数 ≠ 1 ⇒ 原样放行 ──────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                             MethodBase __originalMethod)
        {
            try
            {
            List<CodeInstruction> body = IL.Copy(instructions);   // 先快照副本再改副本，禁止就地改写入参
            if (Invisibility == null || (State != null && State.Blocked)) return body;

            bool isShould = ShouldCollide != null && __originalMethod != null &&
                            __originalMethod.Equals(ShouldCollide);
            bool isBlocked = BlockedBy != null && __originalMethod != null &&
                             __originalMethod.Equals(BlockedBy);
            if (!isShould && !isBlocked) return body;      // 不是本模块认领的两个锚点宿主

            MethodInfo repl = AccessTools.Method(typeof(G362),
                isShould ? "EvaluateAndStash" : "ReuseOrEvaluate", new Type[] { typeof(Pawn) });
            if (repl == null) return body;

            int n = 0, at = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (IL.Calls(body[i], Invisibility)) { n++; if (at < 0) at = i; }
            }
            if (!IL.One(State, n)) return body;           // ≠1 ⇒ Block 自己 + 原样放行
            if (at < 0) return body;
            if (body[at].opcode != OpCodes.Call) return body;   // 只接受静态 call（栈形前提）

            IL.Redirect(body[at], repl);
            redirects++;
            State.Hits++;
            return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G362.Transpiler/" + Gate.Desc(e));
                return IL.Copy(instructions);   // 失败返回未改副本，绝不交半改写流
            }
        }

        // ── 补丁点①（写侧）的替身：语义与原调用逐字相同，只是多记一笔账 ────────
        public static bool EvaluateAndStash(Pawn pawn)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                bool r = RimWorld.InvisibilityUtility.IsPsychologicallyInvisible(pawn);
                lastPawn = pawn;
                lastVal = r;
                stashWrites++; if (meter) ModuleProbe.Hit(Slot);
                return r;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G362.记账门/" + Gate.Desc(e));
                lastPawn = null;
                return RimWorld.InvisibilityUtility.IsPsychologicallyInvisible(pawn);   // 退回原版求值
            }
        }

        // ── 补丁点②（读侧）的替身：命中记账就复用，否则**真正调用**原方法 ───────
        // ⚠ 这里刻意不做「缓存一定有效」的假设：槽位不匹配就老实地再算一遍，
        //   代价是一次重复计算（原版行为），收益是绝不会算错。
        public static bool ReuseOrEvaluate(Pawn pawn)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (lastPawn != null && lastPawn == pawn)
            {
                lastPawn = null;                 // 一次性消费：避免跨调用误命中
                reuseHits++; if (meter) ModuleProbe.Hit(Slot);
                return lastVal;
            }
            fallbackCalls++; if (meter) ModuleProbe.Miss(Slot);
            return RimWorld.InvisibilityUtility.IsPsychologicallyInvisible(pawn);
        }

        public static void Clear()
        {
            stashWrites = reuseHits = fallbackCalls = invalidations = faults = redirects = 0;
            lastPawn = null;
            lastVal = false;
        }

        public static string Report()
        {
            return "G362 记账写入=" + stashWrites + "｜复用命中=" + reuseHits + "｜退回真调=" + fallbackCalls + "｜入口清空=" + invalidations + "｜改写锚点=" + redirects + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G362 记账=" + stashWrites + "｜复用命中=" + reuseHits +
                "｜退回真调=" + fallbackCalls + "｜入口清空=" + invalidations +
                "｜改写锚点=" + redirects + "｜故障=" + faults +
                "｜指令条数指纹=" + ExpectedShouldCollide + "/" + ExpectedPawnBlockedBy;
        }

        // ── IL 走步器（与 G240/G252/G352 同一份实现：按指令边界解码，OpCodes 反射建表）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G362", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G362", e); }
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

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }
    }
}
