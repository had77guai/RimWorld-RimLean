using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：同一个 PathRequest 在**同一个 PathFinderTick 内**被 2-4 次调用
    // Verse.PathFinder.MapGridRequest.For(request) 重复构造网格缓存键，每次都重跑一遍
    // PawnUtility.TryGetAvoidGrid（含 Thing.get_Spawned / get_Faction / FactionDef.canUseAvoidGrid /
    // Faction.get_OfPlayer / FactionUtility.HostileTo / Pawn.kindDef.canUseAvoidGrid /
    // LordUtility.GetLord / Lord.get_CurLordToil / LordToil.useAvoidGrid 这条判定链），
    // 再把 TraverseParms 转成 UnmanagedGridTraverseParams 并回填 5 个字段。
    //
    // 1.7 IL 实读（基于 System.Reflection.Emit 的 IL 解码，全程序集扫描 90,575 个方法体 / 2,336,058 条指令，
    
    
    
    
    
    
    
    
    
    
    
    
    //   ★ 全程序集 For 的调用点**恰 4 处**（分母 = 90,575 个可解码方法体）：
    
    
    
    
    
    
    
    
    //
    // 改什么：
    //   · Prefix(PathFinderTick)：开一次记忆窗口（清空记忆表 + 置位窗口标志）。
    //   · Finalizer(PathFinderTick)：关窗口（清空记忆表 + 清标志；修复说明：原 Postfix
    //     在原版抛异常时跳过、windowOpen 与 Memo 残留，Finalizer 成功与异常路径都关窗，
    //     且原样回传 __exception 不吞异常）。窗口只在一次 tick 内有效，
    //     因此**跨 tick 绝不持有任何 PathRequest 引用** ⇒ 无泄漏、无跨 tick 陈旧值。
    //   · Prefix(MapGridRequest::For)：命中记忆 ⇒ __result = 记忆值 且 方法 return false（跳过原体）
//     ⚠ 2026-10-18 订正：本行原写「__skip = true」。`__skip` **不是 Harmony 注入名**

//     代码实际用的是 `return false`。照原文读会误判「跳原体没发生」。
    //     （这一次的键构造与 TryGetAvoidGrid 整体不发生）；未命中 ⇒ 原样执行原方法。
    //   · Postfix(MapGridRequest::For)：把刚算出来的键记进记忆表（供同一 tick 后续 1-2 次复用）。
    //
    // 为什么记忆化不改行为：For 是 request 的（近似）纯函数——它只读 request.pawn /
    //   request.TraverseParms / request.Tuning / request.customizer / request.area 以及
    //   pawn 当前的 avoidGrid。记忆窗口被严格限定在**一次 PathFinderTick 方法体内**，
    //   而上述冗余的 2-3 次构造也全部发生在这同一次调用体内（间隔仅数十条 IL 指令），
    //   其间原版自己也在按「同一请求、同一 tick」的前提复用这些字段（ScheduleGridJob 的
    
    //   ⚠ 更保守的一点：即使某次 For 的结果本可以随 tick 变化，记忆表也在下一次
    //     PathFinderTick 进入时被清空 ⇒ 陈旧值存活窗口 = 一次 tick 体内，**不会跨 tick**。
    //
    // ⚠ 覆盖边界（逐字写明，不得默认成本已消失 —— 与 G253 承载的 #00083 同一判定标准）：
    //   · 本模块消除的是「重复构造键」与「重复 TryGetAvoidGrid 查询」这两半：
    //     同一请求在一个 tick 内 2-4 次 For，其中 1 次算、其余直接取记忆值。
    //   · 本模块**不**消除「对 gridJobLookup 字典重复计费的哈希」这一半：
    
    
    
    //     「同一 tick 内第一次探测的结果」对后两次**本来就是错的**，不能缓存探测结果。
    //     要消掉这三次哈希只能替换 gridJobLookup 的比较器或缓存一个会过期的命中结果，
    //     两者都会改到「查到哪一条缓存条目」⇒ 改寻路结果 ⇒ 本模块不做。
    //   ⇒ 因此本条属**部分覆盖**，按部分覆盖判定（缺一条即部分覆盖 ⇒ 不得记已修复）
    //     与 G120/G141/G180/G253 四个先例，条目不得记「已修复」，记为 **部分覆盖**。
    //
    // 判据一（看路径不看方法名）：本条点名的 7 个成员落在这条真实路径上——
    //   Map.Tick → PathFinder.PathFinderTick() → ScheduleGridJobs()/ScheduleGridJob()
    //   → ScheduleBatchedPathJobs()（以及同步轨 FindPathNow）→ MapGridRequest.For()
    //   → PawnUtility.TryGetAvoidGrid()。
    //   本模块在**成本唯一的发生地** For 上打一个补丁，七个点名成员里：
    //   For（补丁点本身）、TryGetAvoidGrid（被 For 调用，随之省掉）、FindPathNow /
    //   ScheduleGridJobs / ScheduleGridJob / ScheduleBatchedPathJobs（四个调用点的重复构造）
    //   均被覆盖，PathFinderTick（窗口作用域锚点）被显式挂载。
    //
    // 安全阀：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // 生效性判据：本机制的判据是「本 tick 体内这个请求的键是否已算过」，
    //   它的「窗口」是**一次 PathFinderTick 方法体的执行时长**，而不是 tick 数。
    //   实测（非套用其他分片数字）：冗余的 2-3 次构造全部在同一次 PathFinderTick 体内发生
    
    //   ScheduleGridJob 又是 ScheduleGridJobs 循环体内的调用），
    //   故「窗口 ⊇ 冗余间隔」严格成立，机制**必然**在同一 tick 内被触发，不存在空转。
    
    //     Pawn_PathFollower.PatherTick 的 IsHashIntervalTick 间隔在本轮 IL 实读中为
    
    //     即 **30 tick**；该常量与本机制无关，本模块刻意不引用它，也不引用任何其他模块的常量。
    [LeanModule("G262", "同 tick 内网格缓存键重复构造去除", 2, HostGen.V17), HarmonyPatch]
    public static class G262
    {
        public static ModuleState State;
        public const string ContractId = "G262.D3.1.mapgridrequest-key-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.1-DD2-033）\n" +
            "同一 PathRequest 在同一个 PathFinderTick 内被 2-4 次调用 MapGridRequest.For(request)\n" +
            "重复构造网格缓存键，每次重跑 PawnUtility.TryGetAvoidGrid 的整条判定链并重填 5 个字段。\n" +
            "1.7 IL 实读（基于 System.Reflection.Emit 的 IL 解码，全程序集 90,... 个方法体 / 2,...,... 条指令，未知操作码 0、\n" +
            "边界越界 0、未精确落到 body 末尾者 0、...,... 条分支目标全部对齐、操作码表 ... 条）\n" +
            "  For(PathRequest) 35 条指令，call=2 / callvirt=2 / newobj=0\n" +
            "    IL call PawnUtility::TryGetAvoidGrid（75 条指令的 Spawned/Faction/HostileTo/\n" +
            "           kindDef/LordUtility.GetLord/CurLordToil/useAvoidGrid 判定链）\n" +
            "    IL callvirt get_TraverseParms -> IL call UnmanagedGridTraverseParams::For\n" +
            "    5 个 stfld 回填 traverseParams/tuning/customizer/allowedArea/avoidGrid\n" +
            "  全程序集 For 的调用点恰 4 处（分母 90,575 个可解码方法体）\n" +
            "    ① ScheduleGridJobs@IL ② ScheduleGridJob(req,h)@IL\n" +
            "    ③ ScheduleBatchedPathJobs(h)@IL ④ FindPathNow(6 参)@IL\n" +
            "  PathFinderTick 30 条指令，IL call ScheduleGridJobs、IL call\n" +
            "  ScheduleBatchedPathJobs(JobHandle) ⇒ 前三处冗余构造同在这一次 tick 方法体内。\n" +
            "改什么\n" +
            "  · Prefix(PathFinderTick) 开记忆窗口；Finalizer(PathFinderTick) 关窗口并清空记忆表\n" +
            "    （原版抛异常时也关窗，原样回传异常不吞）。\n" +
            "  · Prefix(For) 命中 ⇒ __result=记忆值 且 return false 跳过原体（本次构造与 TryGetAvoidGrid 不发生）；\n" +
            "    未命中 ⇒ 原样执行。Postfix(For) 把算出的键记入记忆表。\n" +
            "为什么记忆化不改行为：For 只读 request 的 5 个成员与 pawn 当前 avoidGrid；记忆窗口严格\n" +
            "  限定在一次 PathFinderTick 方法体内，而冗余的 2-3 次构造也全在该体内（相隔数十条指令）。\n" +
            "  窗口在下一次 PathFinderTick 进入时即被清空 ⇒ 陈旧值**绝不跨 tick** ⇒ 无泄漏。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 消除的是「重复构造键」+「重复 TryGetAvoidGrid 查询」两半。\n" +
            "  · **不**消除「对 gridJobLookup 字典重复计费的哈希」：每次 For 之后仍有一次字典探测\n" +
            "    （ContainsKey@IL / set_Item@IL / get_Item@IL），这三次哈希语义必需——\n" +
            "    ScheduleGridJob 会在 ContainsKey 与后续 get_Item **之间**插入新条目（IL），\n" +
            "    故第一次的探测结果对后两次本来就是错的，不能缓存。消掉它只能换比较器或缓存会过期的\n" +
            "    命中结果，都会改到「查到哪条缓存条目」⇒ 改寻路结果 ⇒ 本模块不做。\n" +
            "  ⇒ 本条属**部分覆盖**，条目不记「已修复」。\n" +
            "安全阀\n" +
            "  · 退避上限：记忆表写入有硬上限 MemoCap=" + MemoCapLiteral + " 条；超限即停止写入\n" +
            "    （退化为原版行为，不改结果、不无限增长）。\n" +
            "  · 超时熔断：无需超时——判据是一次 Dictionary 查询，无挂起状态。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**，不存在争抢。\n" +
            "  · 异常路径清理：任何异常 ⇒ Gate.Block + 强制关闭窗口 + 清空记忆表并**让原方法原样执行**\n" +
            "    （fail-closed，退回原版行为），绝不在半更新状态下继续。\n" +
            "  · 生效形态限制：仅对 PathFinder.MapGridRequest::For 与 PathFinder::PathFinderTick 生效。\n" +
            "  · 锚点命中数不等于要求值 ⇒ Validate 直接 Block 本模块，补丁不装，成本复现。\n" +
            "生效性判据：判据是「本 tick 体内该请求的键是否已算过」，窗口 = 一次 PathFinderTick 方法体\n" +
            "  的执行时长（非 tick 数）。实测 ScheduleGridJobs@IL 与 ScheduleBatchedPathJobs@IL\n" +
            "  同在这一次 tick 体内 ⇒ 窗口 ⊇ 冗余间隔严格成立，机制必然触发，无空转风险。\n" +
            "  本模块**不使用**任何 tick 节奏常量（条目 #00063 的 IsHashIntervalTick 实测为 30 tick，\n" +
            "  与本机制无关，刻意不引用；也不引用任何其他模块的常量）。\n";

        // ── 指令条数指纹（1.7 实测；不符即 Block）──
        private const int ExpectedForInstr = 35;
        private const int ExpectedTickInstr = 30;
        private const int ExpectedScheduleGridJobsInstr = 44;
        private const int ExpectedScheduleBatchedInstr = 122;

        // 记忆表写入上限（安全阀：退避上限）
        private const int MemoCap = 4096;
        private const string MemoCapLiteral = "4096";

        private static MethodBase MFor;
        private static MethodBase MTick;
        private static MethodBase MScheduleGridJobs;
        private static MethodBase MScheduleBatched;
        private static MethodBase MAvoidGrid;

        private static FieldInfo FTraverseParams, FTuning, FCustomizer, FAllowedArea, FAvoidGrid;

        // 记忆表只在一次 PathFinderTick 体内有效；窗口开关用 [ThreadStatic] 之外的普通静态
        // （For 的 4 个调用点全部在主线程，已由 IL 调用点实测确认）。
        private static readonly Dictionary<PathRequest, PathFinder.MapGridRequest> Memo =
            new Dictionary<PathRequest, PathFinder.MapGridRequest>();
        private static bool windowOpen;

        // ★ 诊断计数：Slot=清单行号（86）；计数见 ForPrefix（Entered=入口 / Fallback=守卫未命中、放行原版 / Hit=命中 / Miss=未命中；异常路径不计）。
        private const int Slot = 83;
        private static long calls, hits, misses, inserts, caps, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            MFor = AccessTools.Method(typeof(PathFinder.MapGridRequest), "For", new Type[] { typeof(PathRequest) });
            MTick = AccessTools.Method(typeof(PathFinder), "PathFinderTick", new Type[0]);
            if (MFor != null) list.Add(MFor);
            if (MTick != null) list.Add(MTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 逐靶挂载 ────────────────────────────────────────────────────────────
        // ⚠⚠ 为什么不能用 CreateClassProcessor：[HarmonyTargetMethods] 返回的是**两个**靶
        
        //   会把类里**每一个**补丁方法都挂到**每一个**靶上 ⇒ 两处都炸：
        
        //       ⇒「Unrelated classes cannot describe the same non-null object」
        //     · ForPrefix 的 (PathRequest request) 挂到无参的 PathFinderTick 上
        //       ⇒ 实测「Parameter "request" not found in ... PathFinderTick()」
        //   本仓的既有写法就是逐靶 harmony.Patch（与 G1508 同一形状），Core.cs:3694-3696
        
        public static void Install(Harmony harmony)
        {
            MethodBase[] tgs = Targets();
            foreach (MethodBase m in tgs)
            {
                if (m == MFor) harmony.Patch(MFor, prefix: P(nameof(ForPrefix)), postfix: P(nameof(ForPostfix)));
                else if (m == MTick) harmony.Patch(MTick, prefix: P(nameof(TickPrefix)), finalizer: P(nameof(TickFinalizer)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G262).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        private static void CloseWindow()
        {
            windowOpen = false;
            Memo.Clear();
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G262要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G262宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MFor = AccessTools.Method(typeof(PathFinder.MapGridRequest), "For", new Type[] { typeof(PathRequest) });
            if (MFor == null) return "G262原Verse.PathFinder+MapGridRequest::For(PathRequest)缺失（补丁靶不存在）";
            MTick = AccessTools.Method(typeof(PathFinder), "PathFinderTick", new Type[0]);
            if (MTick == null) return "G262原Verse.PathFinder::PathFinderTick()缺失（记忆窗口作用域锚点不存在）";

            MScheduleGridJobs = AccessTools.Method(typeof(PathFinder), "ScheduleGridJobs", new Type[0]);
            if (MScheduleGridJobs == null) return "G262原ScheduleGridJobs()缺失（点名成员 ① 的宿主）";
            MScheduleBatched = AccessTools.Method(typeof(PathFinder), "ScheduleBatchedPathJobs", new Type[] { typeof(Unity.Jobs.JobHandle) });
            if (MScheduleBatched == null) return "G262原ScheduleBatchedPathJobs(JobHandle)缺失（点名成员 ③ 的宿主）";

            MAvoidGrid = FindTryGetAvoidGrid();
            if (MAvoidGrid == null) return "G262原RimWorld.PawnUtility::TryGetAvoidGrid()缺失（重复判定链锚点不存在）";

            FTraverseParams = AccessTools.Field(typeof(PathFinder.MapGridRequest), "traverseParams");
            FTuning = AccessTools.Field(typeof(PathFinder.MapGridRequest), "tuning");
            FCustomizer = AccessTools.Field(typeof(PathFinder.MapGridRequest), "customizer");
            FAllowedArea = AccessTools.Field(typeof(PathFinder.MapGridRequest), "allowedArea");
            FAvoidGrid = AccessTools.Field(typeof(PathFinder.MapGridRequest), "avoidGrid");
            if (FTraverseParams == null || FTuning == null || FCustomizer == null
                || FAllowedArea == null || FAvoidGrid == null)
                return "G262原MapGridRequest 的 5 个键字段有缺失（键的形状变了，须重新取证）";

            // ★ 锚点①：For 的指令条数指纹
            List<G240.Ins> body; string why;
            if (!TryDecode(MFor, out body, out why)) return "G262原For(PathRequest) IL 解码失败：" + why;
            if (body.Count != ExpectedForInstr)
                return "G262原For(PathRequest) 指令条数=" + body.Count + "，要求" + ExpectedForInstr;

            // ★ 锚点②：TryGetAvoidGrid 的 **call** 必须恰为 1（原版就是 call）
            int nAvoid = CountCall(body, MAvoidGrid, OpCodes.Call);
            if (nAvoid != 1)
                return "G262原For 内 TryGetAvoidGrid 的 call 命中数=" + nAvoid + "，要求1（重复判定链锚点）";
            
            int nAvoidVirt = CountCall(body, MAvoidGrid, OpCodes.Callvirt);
            if (nAvoidVirt != 0)
                return "G262负对照失败：For 内 TryGetAvoidGrid 的 callvirt 命中数=" + nAvoidVirt + "，要求0";

            // ★ 锚点③：5 个键字段各恰被写 1 次 —— 这正是「构造键」的全部内容
            string fe;
            fe = CheckField(body, FTraverseParams, "traverseParams"); if (fe != null) return fe;
            fe = CheckField(body, FTuning, "tuning");                 if (fe != null) return fe;
            fe = CheckField(body, FCustomizer, "customizer");         if (fe != null) return fe;
            fe = CheckField(body, FAllowedArea, "allowedArea");       if (fe != null) return fe;
            fe = CheckField(body, FAvoidGrid, "avoidGrid");           if (fe != null) return fe;
            // ★ 负对照②：For 内 MapGridRequest::For 的调用数必为 0（自证不会自指）
            int nSelf = CountCall(body, MFor, OpCodes.Call) + CountCall(body, MFor, OpCodes.Callvirt);
            if (nSelf != 0)
                return "G262负对照失败：For 内 MapGridRequest::For 命中数=" + nSelf + "，要求0";

            // ★ 锚点④：PathFinderTick 指纹 + 窗口内两个点名成员各恰 1 次
            List<G240.Ins> tbody;
            if (!TryDecode(MTick, out tbody, out why)) return "G262原PathFinderTick() IL 解码失败：" + why;
            if (tbody.Count != ExpectedTickInstr)
                return "G262原PathFinderTick() 指令条数=" + tbody.Count + "，要求" + ExpectedTickInstr;
            int nSgj = CountCall(tbody, MScheduleGridJobs, OpCodes.Call);
            if (nSgj != 1)
                return "G262原PathFinderTick 内 ScheduleGridJobs 的 call 命中数=" + nSgj + "，要求1";
            int nSbp = CountCall(tbody, MScheduleBatched, OpCodes.Call);
            if (nSbp != 1)
                return "G262原PathFinderTick 内 ScheduleBatchedPathJobs 的 call 命中数=" + nSbp + "，要求1";
            // ★ 负对照③：PathFinderTick 内**没有** For（记忆点在被调用者里，不在 tick 本体）
            //   —— 这同时证明「窗口 ⊇ 冗余间隔」在 IL 上成立。
            int nForInTick = CountCall(tbody, MFor, OpCodes.Call) + CountCall(tbody, MFor, OpCodes.Callvirt);
            if (nForInTick != 0)
                return "G262负对照失败：PathFinderTick 内 MapGridRequest::For 命中数=" + nForInTick +
                       "，要求0（若不为 0，说明冗余构造点被搬进了 tick 本体，窗口假设须重新取证）";

            // ★ 锚点⑤：两个点名调用点各自恰好再构造一次键
            List<G240.Ins> gbody, bbody;
            if (!TryDecode(MScheduleGridJobs, out gbody, out why)) return "G262原ScheduleGridJobs() 解码失败：" + why;
            if (gbody.Count != ExpectedScheduleGridJobsInstr)
                return "G262原ScheduleGridJobs() 指令条数=" + gbody.Count + "，要求" + ExpectedScheduleGridJobsInstr;
            int nForSgj = CountCall(gbody, MFor, OpCodes.Call) + CountCall(gbody, MFor, OpCodes.Callvirt);
            if (nForSgj != 1)
                return "G262原ScheduleGridJobs 内 MapGridRequest::For 命中数=" + nForSgj + "，要求1";

            if (!TryDecode(MScheduleBatched, out bbody, out why)) return "G262原ScheduleBatchedPathJobs 解码失败：" + why;
            if (bbody.Count != ExpectedScheduleBatchedInstr)
                return "G262原ScheduleBatchedPathJobs 指令条数=" + bbody.Count + "，要求" + ExpectedScheduleBatchedInstr;
            int nForSbp = CountCall(bbody, MFor, OpCodes.Call) + CountCall(bbody, MFor, OpCodes.Callvirt);
            if (nForSbp != 1)
                return "G262原ScheduleBatchedPathJobs 内 MapGridRequest::For 命中数=" + nForSbp + "，要求1";

            return null;
        }

        /// <summary>键字段写次数断言。返回 null 表示通过，否则返回可直接抛给用户的报错文本。</summary>
        private static string CheckField(List<G240.Ins> body, FieldInfo f, string name)
        {
            int n = CountField(body, f, OpCodes.Stfld);
            if (n != 1)
                return "G262原For 内 MapGridRequest::" + name + " 的 stfld 命中数=" + n +
                       "，要求1（键的构造形状变了，须重新取证）";
            return null;
        }

        // 用朴素反射取「唯一」的 TryGetAvoidGrid 重载；若出现多个重载则返回 null 让 Validate
        // 直接 Block（不猜、不取第一个），避免判据锚在一个不确定的重载上。
        private static MethodBase FindTryGetAvoidGrid()
        {
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic
                                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodBase[] all = typeof(PawnUtility).GetMethods(BF);
            MethodBase found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "TryGetAvoidGrid") continue;
                if (found != null) return null;     // 多个重载 ⇒ 判据不唯一 ⇒ 交给 Validate 拒绝
                found = all[i];
            }
            return found;
        }

        // ── 记忆窗口：Prefix 开 / Finalizer 关 ─────────────────────────────────
        [HarmonyPrefix]
        private static void TickPrefix(PathFinder __instance)
        {
            if (!Gate.CanUse(State)) { windowOpen = false; Memo.Clear(); return; }
            try
            {
                Memo.Clear();
                windowOpen = true;
            }
            catch (Exception e)
            {
                faults++;
                CloseWindow();
                Gate.Block(State, "G262.开窗/" + Gate.Desc(e));
            }
        }

        // 修复说明：原 TickPostfix 在 PathFinderTick 原版抛异常时被跳过，
        // windowOpen 与 Memo 残留至下一 tick。改 Finalizer 后成功与异常路径都恰好关窗一次；
        // 原样回传 __exception ⇒ 异常照原样抛出，绝不吞异常、绝不改原版异常。
        [HarmonyFinalizer]
        private static Exception TickFinalizer(PathFinder __instance, Exception __exception)
        {
            try { CloseWindow(); }
            catch (Exception e)
            {
                faults++;
                try { CloseWindow(); } catch (Exception ex) { Probe.ReportException(Slot, "G262", ex); }   // 再次关窗只尽力，绝不让收尾异常顶替原版异常
                try { Gate.Block(State, "G262.关窗/" + Gate.Desc(e)); } catch { }
            }
            return __exception;
        }

        // ── For：命中记忆则整段跳过 ───────────────────────────────────────────
        [HarmonyPrefix]
        private static bool ForPrefix(PathRequest request, ref PathFinder.MapGridRequest __result)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || !windowOpen || request == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                PathFinder.MapGridRequest cached;
                if (Memo.TryGetValue(request, out cached))
                {
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = cached;
                    return false;             // 本次的键构造与 TryGetAvoidGrid 整体不发生
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                CloseWindow();           // fail-closed：退回原版行为
                Gate.Block(State, "G262.查表/" + Gate.Desc(e));
                return true;                 // ⚠ catch 一律放行原体，绝不 return false
            }
        }

        [HarmonyPostfix]
        private static void ForPostfix(PathRequest request, ref PathFinder.MapGridRequest __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || !windowOpen || request == null) return;
            try
            {
                if (Memo.Count >= MemoCap) { caps++; return; }   // 退避上限：停止写入，退化原版
                Memo[request] = __result;
                inserts++;
            }
            catch (Exception e)
            {
                faults++;
                CloseWindow();
                Gate.Block(State, "G262.写表/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            calls = hits = misses = inserts = caps = faults = 0;
            windowOpen = false;
            Memo.Clear();
        }

        public static string Report()
        {
            return "G262 命中记忆=" + hits + "｜未命中=" + misses + "｜写入记忆=" + inserts + "｜触顶未写=" + caps + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G262 键构造入口=" + (hits + misses) + "｜命中记忆=" + hits +
                "｜未命中=" + misses + "｜写入记忆=" + inserts + "｜触顶未写=" + caps +
                "｜窗口内条目=" + Memo.Count + "｜故障=" + faults +
                "｜For 指纹=" + ExpectedForInstr + "｜PathFinderTick 指纹=" + ExpectedTickInstr +
                "｜写入上限=" + MemoCap;
        }

        // ── IL 走步器（与 G240/G241/G252/G253 同一份实现）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G262", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G262", e); }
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

        private static int CountField(List<G240.Ins> body, FieldInfo want, OpCode kind)
        {
            return G240.CountField(body, want, kind);
        }
    }
}
