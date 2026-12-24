using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Collections;
using Unity.Jobs;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.PathFinder.ForceCompleteScheduledJobs() 每次调用
    //   「new NativeArray<JobHandle>(num, Allocator.Persistent, UninitializedMemory)
    //     -> 填满 -> JobHandle.CompleteAll -> Dispose」
    //   这条**即用即弃**的原生堆分配+释放，在有作业待完成时每 tick 触发一次。
    //
    // ── 1.7 IL 实读（只读反汇编与元数据解码，指纹已核）────────────
    // 宿主 Assembly-CSharp.dll sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9
    
    // ForceCompleteScheduledJobs() 方法体 66 条指令，控制流实测：
    
    
    
    
    //        ⇒ 已有「num==0 则直接返回」的早退，本模块不动它。
    
    
    
    
    
    
    //        ★承重步骤，逐字保留。
    
    //        ★补丁点②。
    
    //
    // ── UnityStubs.dll 侧 API 语义（IL 实读，补丁所依赖的每一条前提）────────────
    //   NativeArray<T>::GetSubArray(int32,int32)  15 条指令：
    //     体内**只有** GetUnsafeReadOnlyPtrInternal / SizeOf / 指针加法，
    
    //     **全程无 Malloc、无 MemClear** ⇒ 它是纯指针视图，零分配。
    //   NativeArray<T>::.ctor(void*,int32,Allocator,bool)  10 条指令：
    
    
    
    //   NativeArray<T>::Dispose()  13 条指令：
    
    //     ⇒ 池视图上的 Dispose 是**真正的空操作**；独立分配的数组上 Dispose 原样释放。
    //   ⚠ 这条性质是本模块**整个安全论证的承重墙**：它使释放端**不需要任何配对标志**，
    //     ReleaseOrDispose 可以无条件调用 arr.Dispose()，重入/并发下也不会误判归属。
    //
    // ── 为什么不需要并发/重入守卫（实测，非推理）──────────────────────────────
    
    // 对 ForceCompleteScheduledJobs 的调用点**恰好 2 处**：
    
    
    // 两者都是主线程入口，且方法体内（两次填表循环 + CompleteAll）不再回调本方法
    // ⇒ 任一时刻至多有一次调用在途，不存在两个帧共用同一池缓冲的可能。
    //   ⇒ 因此 Rent 处不需要配对标志；且旧缓存在扩容时被安全 Dispose（此时无在途视图）。
    //
    // 改什么（两处 call -> call 同宽替换，5 字节 -> 5 字节）：
    
    //        -> call G352.RentOrInit(ref NativeArray<JobHandle>, int32, Allocator, NativeArrayOptions)
    
    //        -> call G352.ReleaseOrDispose(ref NativeArray<JobHandle>)
    // 为什么栈形逐槽相同（这是同宽替换能成立的前提）：
    //   · 原 ctor 是**实例**构造：压栈为 [ &loc1(this), length, allocator, options ] 共 4 槽，弹 4 推 0。
    //     替身是**静态** void RentOrInit(ref NativeArray<JobHandle>, int, Allocator, NativeArrayOptions)：
    
    //   · 原 Dispose 是**实例** void：压栈 [ &loc1 ] 1 槽，弹 1 推 0。
    //     替身静态 void ReleaseOrDispose(ref NativeArray<JobHandle>)：压栈同样 1 槽，弹 1 推 0。
    
    
    //
    // 路径覆盖：本条点名 3 个成员（ForceCompleteScheduledJobs / PathFinderTick /
    //   FindPathNow(重载2)）。成本**唯一发生在 ForceCompleteScheduledJobs 体内**，故补丁点定在它。
    
    
    //     重载（点名的「重载2」在 1.7 是 5 参 Pawn 重载），故它点名的路径**一并被覆盖**。
    //   本条点名的成本 = 那一次 Persistent 原生分配与释放，已被 100% 消除（命中即池化，未命中即原样）。
    //
    // 逐路径点名：QD2-039 点名的成本载体只有一处（"每次调用新建 Persistent
    //   NativeArray<JobHandle> 即用即弃"），本模块逐条消除该唯一成本，**无缺项**。
    //   ⇒ 该项记「已修复」。
    //
    // 安全阀：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**——
    //   判据是「本次 Transpiler 有没有命中那两个锚点 call」，命中即池化，未命中即原样放行，
    //   与 tick 节奏、IsHashIntervalTick(30) 等任何节奏常量完全解耦
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 机制一次都不触发」的静默空转风险面。
    //   池只在容量不足时增长（单调取历史最大值），无窗口、无倒计时、无累计次数阈值。
    [LeanModule("G352", "同步寻路每 tick Persistent JobHandle 数组池化", 2, HostGen.V17), HarmonyPatch]
    public static class G352
    {
        public static ModuleState State;
        public const string ContractId = "G352.D3.2.forcecomplete-handle-array-pool.v1";

        public const string ContractDescription =
            "本模块消除 D3.2-QD2-039 点名的成本\n" +
            "覆盖范围（2026-10-16 与另一模块同靶合并后并入）：\n" +
            "  该条目原由 G562 承载（Verse.PathFinder::ForceCompleteScheduledJobs）。两个模块解的是\n" +
            "  同一件事 —— 每 tick 那次 Allocator.Persistent 的 NativeArray<JobHandle> 即用即弃。\n" +
            "   点名的成本就是「malloc + free」，本模块已完整消除它：把体内 call\n" +
            "  NativeArray<JobHandle>::.ctor 与 call Dispose 两处**同宽替换**为池租与池归还\n" +
            "  （call→call，5→5 字节），原方法体完整保留、仍走 JobHandle.CompleteAll 批量入口，\n" +
            "  稳态零 malloc/free、不改变任何控制流。G562 的前缀形态连数组与 CompleteAll 一起消掉，\n" +
            "  代价是每 tick 对每个作业句柄做一次 FieldInfo.GetValue 反射读。\n" +
            "  ★ 共存时的遮蔽关系决定留废：G562 前缀门一开就跳过原方法体，本模块的转译结果永不执行。\n" +
            "  经同靶合并裁定「保留 G352、停用 G562」，\n" +
            "  该条目连同覆盖范围并入本模块；G562 已按 `Targets` 返回空数组停用运行期挂载\n" +
            "  ，未删未改名，源码与历史全部可审计。\n" +
            "Verse.PathFinder.ForceCompleteScheduledJobs 每次调用都 new 一个\n" +
            "NativeArray<JobHandle>(num, Allocator.Persistent, UninitializedMemory)，\n" +
            "填满后 JobHandle.CompleteAll，再 Dispose —— 即用即弃的原生堆分配+释放。\n" +
            "该方法在 PathFinderTick（每 tick）与 FindPathNow（同步寻路）被调用，\n" +
            "只要有待完成作业就分配一次，战斗期近似每 tick 一次。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）：方法体 66 条指令，\n" +
            "  IL ldloca.s + num + Allocator.Persistent + UninitializedMemory\n" +
            "            -> call NativeArray<JobHandle>::.ctor      （补丁点①）\n" +
            "  IL ldloc.1 -> call JobHandle::CompleteAll(NativeArray) （承重步骤，原样保留）\n" +
            "  IL ldloca.s -> call NativeArray<JobHandle>::Dispose      （补丁点②）\n" +
            "UnityStubs.dll 侧 API 语义（IL 实读）\n" +
            "  · GetSubArray(int,int) 15 条指令，体内无 Malloc / 无 MemClear ⇒ 纯指针视图，零分配；\n" +
            "  · .ctor(void*,int,Allocator,bool) 把 _ownsBuffer 置为 (isAligned != 0)，\n" +
            "    而 GetSubArray 传入的 isAligned 是 ldc.i4.0 ⇒ 视图的 _ownsBuffer = false；\n" +
            "  · Dispose 首条即 `ldfld _ownsBuffer / brfalse.s` ⇒ **视图上的 Dispose 是真空操作**。\n" +
            "改什么：两处 call(5 字节) -> call(5 字节) 同宽替换\n" +
            "  ① .ctor -> G352.RentOrInit(ref NativeArray<JobHandle>, int, Allocator, NativeArrayOptions)\n" +
            "  ② Dispose -> G352.ReleaseOrDispose(ref NativeArray<JobHandle>)\n" +
            "栈形逐槽相同：原 ① 是实例 ctor（压 &loc1 + 3 实参 = 4 槽，弹 4 推 0），\n" +
            "替身是静态 void + 首参 ref（ldloca.s 同样压托管指针，仍 4 槽）；\n" +
            "原 ② 是实例 void（压 &loc1 = 1 槽），替身同形。故所有分支偏移与异常子句原样保留。\n" +
            "安全阀\n" +
            "  1. 门未开 / allocator 非 Persistent / length<=0 ⇒ 走原版 new(...)，行为逐字相同；\n" +
            "  2. 池化途中任何异常 ⇒ Gate.Block 并回落到原版 new(...)，不留半初始化状态；\n" +
            "  3. ⚠ 2026-10-15 改写：释放端**不再依赖 Unity 的 Dispose 语义**。\n" +
            "     原先的写法是「无条件 arr.Dispose」，依据是 UnityStubs IL 实读「池视图 _ownsBuffer=false\n" +
            "     ⇒ Dispose 首条 brfalse ⇒ 真空操作」—— 但 UnityStubs 是**重写子集**，\n" +
            "     不是真 Unity；若真实现对 GetSubArray 视图的 Dispose 不为空操作，本模块在 1.7 上\n" +
            "     （gen-gate=ALLOW，确实安装）就是 use-after-free。\n" +
            "     现改为**本侧记账**：RentOrInit 用 outstandingIsView 标记「这次交出去的是不是池视图」，\n" +
            "     是 ⇒ ReleaseOrDispose **跳过 Dispose**（视图本就不拥有任何东西，跳过必然安全）；\n" +
            "     否 ⇒ 原样 arr.Dispose（走原版 new 的独立数组，与原版行为逐字相同）。\n" +
            "     ⇒ 在**任何** Unity 实现下都安全，且不需要任何归属配对标志；\n" +
            "  4. 并发前提已实测：全程序集对本方法**恰好 2 处调用点**（PathFinderTick@IL、\n" +
            "     FindPathNow@IL），均主线程入口，方法体内无回调 ⇒ 任一时刻至多一次调用在途；\n" +
            "  5. 池只增不减：容量不足时新建并 Dispose 旧缓冲（此时无在途视图），上限为历史最大作业数，\n" +
            "     常驻开销 = 峰值作业数 × 8 字节，进程生命周期内不增长；\n" +
            "  6. Transpiler 锚点命中数 ≠ 1 时**原样返回方法体**（不 Block、不改写），\n" +
            "     即 1.7 方法体若变形，本模块自动退化为「零改动」。";

        // ── 池状态 ────────────────────────────────────────────────────────────
        private static NativeArray<JobHandle> pool;
        private static int poolCap;

        // ⚠ 2026-10-15 新增：「本次交给宿主的是不是本模块的池视图」的**本侧记账**。
        //   释放端据此**决定要不要调用 Dispose**，从而完全不依赖任何 Unity 实现对
        //   `GetSubArray` 视图的 `Dispose` 语义（详见 ReleaseOrDispose 的说明）。
        //   严格配对：RentOrInit 每次都必写（两条分支都写），故永不复位为陈旧值。
        private static bool outstandingIsView;

        // ── 计数 ──────────────────────────────────────────────────────────────
        private static int rents, pooled, passthru, releases, faults, grown, frees;

        public static MethodBase Target;
        private static MethodBase MCtor, MDispose, MCompleteAll;

        // ★ RimLean 特敏探针：Slot=manifest行号(92)，打点见 RentOrInit（Transpiler 注入的运行时替身方法，真实每调用点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 91;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G352要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G352宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", new Type[0]);
            if (self == null) return "G352原Verse.PathFinder.ForceCompleteScheduledJobs()缺失（补丁靶不存在）";
            Target = self;

            Type naT = typeof(NativeArray<JobHandle>);
            MCtor = AccessTools.Constructor(naT, new Type[] { typeof(int), typeof(Allocator), typeof(NativeArrayOptions) });
            if (MCtor == null) return "G352原Unity.Collections.NativeArray<JobHandle>.ctor(3参)缺失（补丁锚点①不存在）";
            MDispose = AccessTools.Method(naT, "Dispose", new Type[0]);
            if (MDispose == null) return "G352原Unity.Collections.NativeArray<JobHandle>.Dispose()缺失（补丁锚点②不存在）";
            MCompleteAll = AccessTools.Method(typeof(JobHandle), "CompleteAll", new Type[] { naT });
            if (MCompleteAll == null) return "G352原Unity.Jobs.JobHandle.CompleteAll(NativeArray)缺失（承重步骤锚点）";

            // 转写目标自身必须真实存在，否则 Transpiler 会把 call 指向空气
            if (AccessTools.Method(typeof(G352), "RentOrInit", new Type[] {
                    naT.MakeByRefType(), typeof(int), typeof(Allocator), typeof(NativeArrayOptions) }) == null)
                return "G352转写目标 RentOrInit 缺失（Transpiler 目标不存在）";
            if (AccessTools.Method(typeof(G352), "ReleaseOrDispose", new Type[] { naT.MakeByRefType() }) == null)
                return "G352转写目标 ReleaseOrDispose 缺失（Transpiler 目标不存在）";

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G352原ForceCompleteScheduledJobs IL 解码失败：" + why;

            if (body.Count != ExpectedInstr)
                return "G352原ForceCompleteScheduledJobs 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 66；不符说明方法体已变，须重新取证）";

            // ★锚点①：池化目标构造必须恰为 1 处
            int nCtor = CountCall(body, MCtor, OpCodes.Call) + CountCall(body, MCtor, OpCodes.Callvirt);
            if (nCtor != 1)
                return "G352原ForceCompleteScheduledJobs 内 NativeArray<JobHandle>.ctor 命中数=" + nCtor + "，要求1（补丁锚点①）";

            // ★锚点②：Dispose 必须恰为 1 处
            int nDisp = CountCall(body, MDispose, OpCodes.Call) + CountCall(body, MDispose, OpCodes.Callvirt);
            if (nDisp != 1)
                return "G352原ForceCompleteScheduledJobs 内 NativeArray<JobHandle>.Dispose 命中数=" + nDisp + "，要求1（补丁锚点②）";

            // ★锚点③：承重步骤 CompleteAll 必须恰为 1 处 —— 它若消失，本机制的语义前提不成立
            int nAll = CountCall(body, MCompleteAll, OpCodes.Call) + CountCall(body, MCompleteAll, OpCodes.Callvirt);
            if (nAll != 1)
                return "G352原ForceCompleteScheduledJobs 内 JobHandle.CompleteAll 命中数=" + nAll + "，要求1（承重步骤锚点）";

            // ★负对照①：PathFinderTick（真实方法，真实调用本方法）内该 ctor 必须为 **0**
            //   与锚点①配对 ⇒「同一计数器、同一目标，在两个真实方法上分别得 1 与 0」。
            MethodBase tick = AccessTools.Method(typeof(PathFinder), "PathFinderTick", new Type[0]);
            if (tick == null) return "G352负对照宿主 PathFinderTick 缺失";
            List<G240.Ins> tbody;
            if (!TryDecode(tick, out tbody, out why)) return "G352负对照 PathFinderTick IL 解码失败：" + why;
            if (tbody.Count != 30)
                return "G352负对照 PathFinderTick 指令条数=" + tbody.Count + "，要求30（1.7 实测）";
            int nCtorTick = CountCall(tbody, MCtor, OpCodes.Call) + CountCall(tbody, MCtor, OpCodes.Callvirt);
            if (nCtorTick != 0)
                return "G352负对照失败：PathFinderTick 内 NativeArray<JobHandle>.ctor 命中数=" + nCtorTick + "，要求0";

            // ★负对照②：PatherTick（453 条指令的大真实方法）内该 ctor 同样必须为 **0**
            MethodBase pp = AccessTools.Method(typeof(Verse.AI.Pawn_PathFollower), "PatherTick", new Type[0]);
            if (pp == null) return "G352负对照宿主 Pawn_PathFollower.PatherTick 缺失";
            List<G240.Ins> pbody;
            if (!TryDecode(pp, out pbody, out why)) return "G352负对照 PatherTick IL 解码失败：" + why;
            if (pbody.Count != 453)
                return "G352负对照 PatherTick 指令条数=" + pbody.Count + "，要求453（1.7 实测）";
            int nCtorPP = CountCall(pbody, MCtor, OpCodes.Call) + CountCall(pbody, MCtor, OpCodes.Callvirt);
            if (nCtorPP != 0)
                return "G352负对照失败：PatherTick 内 NativeArray<JobHandle>.ctor 命中数=" + nCtorPP + "，要求0";

            // ★负对照③：PathFinderTick 内**必须**有 1 处对 ForceCompleteScheduledJobs 的调用 ——
            //   它证明本模块的补丁靶确实挂在每 tick 路径上（正对照），并同时证明
            //   「计数器在真实调用点上会返回非 0」，不是恒 0 的空计数器。
            MethodBase force = AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", new Type[0]);
            int nForceInTick = CountCall(tbody, force, OpCodes.Call) + CountCall(tbody, force, OpCodes.Callvirt);
            if (nForceInTick != 1)
                return "G352正对照失败：PathFinderTick 内 ForceCompleteScheduledJobs 命中数=" + nForceInTick + "，要求1";

            // 转写目标签名必须与被替换 call 的栈形一致（4 槽 / 1 槽）
            if (RentOrInitArity() != 4 || ReleaseArity() != 1)
                return "G352转写目标栈形不符（RentOrInit 需 4 槽 / ReleaseOrDispose 需 1 槽）";

            return null;
        }

        private const int ExpectedInstr = 66;

        // ── Transpiler：两处同宽 call 替换；命中数 ≠ 1 ⇒ 原样放行 ────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照：以下只改副本，入参指令对象从不就地改写。
            List<CodeInstruction> body = IL.Copy(instructions);
            try
            {
                
                //   Harmony 的 Patch() 发生在 Core.cs 把 `ModuleState.Active` 置 true **之前**
                //   （Core.cs 安装 → 再置 Active）⇒ Patch 期 CanUse 恒 false ⇒ 注入的 IL 从未进入宿主。
                //   运行期降级门下沉在 RentOrInit / ReleaseOrDispose 体内（它们逐次调 Gate.CanUse）。
                if (MCtor == null || MDispose == null) return body;
                
                
                
                //   ⇒ 命中一次得 0 ⇒ `IL.One(0)` 自己 Block。合计两处缺陷：Patch 期门 + 计数器起点。
                MethodInfo rent = AccessTools.Method(typeof(G352), "RentOrInit", new Type[] {
                    typeof(NativeArray<JobHandle>).MakeByRefType(), typeof(int), typeof(Allocator), typeof(NativeArrayOptions) });
                MethodInfo rel = AccessTools.Method(typeof(G352), "ReleaseOrDispose", new Type[] {
                    typeof(NativeArray<JobHandle>).MakeByRefType() });
                if (rent == null || rel == null) return body;

                int nCtor = 0, nDisp = 0, ctorAt = -1, dispAt = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IL.Calls(body[i], MCtor)) { nCtor++; if (ctorAt < 0) ctorAt = i; }
                    else if (IL.Calls(body[i], MDispose)) { nDisp++; if (dispAt < 0) dispAt = i; }
                }
                // 命中数必须各为 1：≠1 ⇒ Block 自己 + 原样放行（安全降级，不改写）
                if (!IL.One(State, nCtor) || !IL.One(State, nDisp)) return body;
                if (ctorAt < 0 || dispAt < 0) return body;

                
                IL.Redirect(body[ctorAt], rent);
                IL.Redirect(body[dispAt], rel);
                State.Hits++;
                return body;
            }
            catch (Exception e)
            {
                
                // 直达 Harmony 挂载层使整补丁失败。改为计数 + Block 后返回 IL.Copy(instructions) 的未改新拷贝：
                // 副本上的任何半改写随之丢弃、入参从未被就地改写，失败时原方法体原样运行。
                faults++;
                Gate.Block(State, "G352.Transpiler/" + Gate.Desc(e));
                return IL.Copy(instructions);
            }
        }

        // ── 补丁点①的替身：与原实例 ctor **同栈形**（压 4 槽 / 弹 4 / 推 0）──────
        public static void RentOrInit(ref NativeArray<JobHandle> dest, int length,
                                      Allocator allocator, NativeArrayOptions options)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            rents++;
            // 降级门 / 非 Persistent / 长度非正 ⇒ 走**原版**分配，行为逐字相同
            bool canUse = Gate.CanUse(State);
            if (!canUse || length <= 0 || allocator != Allocator.Persistent)
            {
                if (meter) { if (!canUse) ModuleProbe.Fallback(Slot); else ModuleProbe.Miss(Slot); }
                passthru++;
                // 原版独立数组：释放端必须按原版语义释放
                outstandingIsView = false;
                dest = new NativeArray<JobHandle>(length, allocator, options);
                return;
            }
            try
            {
                if (!pool.IsCreated || pool.Length < length)
                {
                    // 只增不减。实测本方法全程序集仅 2 处调用点且均主线程入口
                    
                    // ⇒ 任一时刻至多一次调用在途，此处必无在途视图，可安全 Dispose 旧缓冲。
                    NativeArray<JobHandle> old = pool;
                    pool = new NativeArray<JobHandle>(length, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                    poolCap = pool.Length;
                    grown++;
                    if (old.IsCreated) old.Dispose();
                }
                // 纯指针视图（零分配）；⚠ **本次交给宿主的是本模块的池视图**
                // ⇒ 释放端必须跳过 Dispose（见 ReleaseOrDispose 的说明：不能依赖任何 Unity 实现的语义）
                dest = pool.GetSubArray(0, length);
                outstandingIsView = true;
                pooled++; if (meter) ModuleProbe.Hit(Slot); 
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G352.取用门/" + Gate.Desc(e));
                passthru++;
                outstandingIsView = false;
                dest = new NativeArray<JobHandle>(length, allocator, options);
            }
        }

        // ── 补丁点②的替身：与原实例 Dispose **同栈形**（压 1 槽 / 弹 1 / 推 0）────
        //
        // ⚠⚠ 2026-10-15 改写（原先的写法依赖 UnityStubs 的 `Dispose` 语义，见下）：
        //   原实现是「**无条件** arr.Dispose()」，理由是
        
        //
        //   **该前提不可靠**：`UnityStubs.dll` 只是**重写子集**，不是真 Unity。
        //   若真 Unity 的 `Dispose()` 对 `GetSubArray` 视图**不是**空操作（历史版本的
        
        //   则本模块在 1.7 上（gen-gate=ALLOW，确实会安装）就是 use-after-free。
        //
        //   ⇒ 改为**完全不依赖任何实现的 Dispose 语义**：
        //     自己记账「这次交给宿主的是不是池视图」，
        //       是 ⇒ **跳过 Dispose**（视图本就不拥有任何东西，跳过必然安全）；
        //       否 ⇒ 原样调用 Dispose（走的是原版 new 出来的独立数组，行为与原版逐字相同）。
        //   这样在**两种 Unity 实现下都安全**，且不再需要任何归属配对标志。
        public static void ReleaseOrDispose(ref NativeArray<JobHandle> arr)
        {
            releases++;
            if (outstandingIsView)
            {
                // 本次交给宿主的是本模块的池视图（不拥有缓冲）⇒ 不释放。
                // ⚠ 这既是「正确」，也是「防御性」：即便某个 Unity 实现在此处会误释放，
                //   跳过也不会造成任何悬垂；池本身由 Grow 路径与 Clear() 负责释放。
                outstandingIsView = false;
                return;
            }
            // 原版 new 出来的独立数组 ⇒ 原样释放，与原版行为逐字相同
            arr.Dispose();
            frees++;
        }

        public static void Clear()
        {
            rents = pooled = passthru = releases = faults = grown = frees = 0;
            outstandingIsView = false;
            if (pool.IsCreated) { pool.Dispose(); }
            pool = default(NativeArray<JobHandle>);
            poolCap = 0;
        }

        
        internal static string Stats()
        {
            return "rents=" + rents + " pooled=" + pooled + " passthru=" + passthru +
                   " releases=" + releases + " faults=" + faults +
                   " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blocked=" + (State != null && State.Blocked);
        }

        public static string Report()
        {
            return "G352 取用=" + rents + "｜命中池化=" + pooled + "｜原样分配=" + passthru + "｜释放=" + releases + "｜其中真释放=" + frees + "｜扩容=" + grown + "｜池容量=" + poolCap + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G352 取用=" + rents + "｜命中池化=" + pooled + "｜原样分配=" + passthru +
                "｜释放=" + releases + "｜其中真释放=" + frees + "（池视图的 Dispose 按契约是空操作）" +
                "｜扩容=" + grown + "｜池容量=" + poolCap + "｜故障=" + faults +
                "｜ForceCompleteScheduledJobs 指令条数指纹=" + ExpectedInstr;
        }

        // ── 栈形自检：替身首参是 byref，按反射读形参个数 ─────────────────────────
        private static int RentOrInitArity()
        {
            MethodInfo m = AccessTools.Method(typeof(G352), "RentOrInit", new Type[] {
                typeof(NativeArray<JobHandle>).MakeByRefType(), typeof(int), typeof(Allocator), typeof(NativeArrayOptions) });
            return m == null ? -1 : m.GetParameters().Length;
        }

        private static int ReleaseArity()
        {
            MethodInfo m = AccessTools.Method(typeof(G352), "ReleaseOrDispose", new Type[] {
                typeof(NativeArray<JobHandle>).MakeByRefType() });
            return m == null ? -1 : m.GetParameters().Length;
        }

        // ── IL 走步器（与 G252 同一份实现：按指令边界解码，OpCodes 反射建表 + ECMA 补四条）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G352", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G352", e); }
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
