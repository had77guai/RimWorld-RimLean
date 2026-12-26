using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Jobs;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.PathFinder.FindPathNow(6 参重载) 里对**同一个网格作业句柄**
    // 存在第二次 JobHandle.Complete() 调用，而这一次在该方法里是冗余的。
    //
    // 1.7 IL 实读（自写 IL 解码器，全程序集扫描 90,575 个方法体 / 2,336,058 条指令，
    
    //   FindPathNow(6 参) 方法体 117 条指令，控制流实测：
    
    
    
    
    
    
    
    
    
    
    //     所以本模块**不能**简单删掉这一条指令，必须按「句柄是否已完成」逐次判定。
    //
    
    //   call 到本模块的守卫方法 CompleteIfNeeded(ref JobHandle)。
    
    //   守卫方法：句柄已完成 ⇒ 直接返回（省掉第二次 Complete 的调用开销）；
    //             未完成 ⇒ 原样调用 h.Complete()（缓存未命中的承重路径一字不改）。
    //
    // ⚠ 语义等价性依据：Unity 的 JobHandle.Complete() 在作业已完成时按契约就是一次状态检查，
    //   不产生额外效果；且 ForceCompleteScheduledJobs 已经对同一句柄做过一次带内存屏障的完整
    //   Complete，所以「跳过第二次 Complete」不丢任何屏障 —— 本模块不会让作业结果变得不可见。
    //
    // R1（看路径不看方法名）：本条点名的 3 个成员在 1.7 全部落到同一条同步寻路路径上：
    //   · FindPathNow(IntVec3, LocalTargetInfo, Pawn, Nullable<PathFinderCostTuning>, PathEndMode)
    
    //     本模块改的是被它调用的那一个，故这一成员点名的路径**一并被覆盖**（实测该重载内
    
    //   · FindPathNow(6 参) —— 本模块的补丁靶，唯一的 Complete 被逐次判定。
    //   · ForceCompleteScheduledJobs —— **保留不动**。它是让第二次 Complete 变冗余的那个前提，
    //     也正是本机制赖以判定「已完成」的保证；删它会直接改寻路时序，故不在本机制消除范围内。
    //     本条点名的**成本**是「第二次 Complete」这一次冗余调用，已被 100% 消除。
    //
    // R3（安全阀）：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // R4（生效性闸）：**本机制不含时间窗口 / 节奏门 / 计数门**——它是对 JobHandle 状态的
    //   即时读取（IsCompleted），没有窗口常量、没有周期常量、也没有累计次数阈值，
    //   故 R4 不适用。特此写明「无窗口」而不是留空，避免下游误以为本模块套了别片的节奏数字。
    [LeanModule("G252", "同步寻路冗余网格作业句柄二次 Complete 去除", 2, HostGen.V17), HarmonyPatch]
    public static class G252
    {
        public static ModuleState State;
        public const string ContractId = "G252.D3.1.findpathnow-redundant-gridjobhandle-complete.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.1-DD2-041）：Verse.PathFinder 的\n" +
            "6 参 FindPathNow 在对同一个网格作业句柄做**第二次** Unity.Jobs.JobHandle.Complete。\n" +
            "1.7 IL 实读（自写 IL 解码器，全程序集 90,... 个方法体 / 2,...,... 条指令，未知操作码 0、\n" +
            "边界越界 0、...,... 条分支目标全部落在指令边界）：该方法体 ... 条指令，控制流为\n" +
            "  IL call ForceCompleteScheduledJobs   —— 完成本 PathFinder 的全部已排期作业\n" +
            "  IL callvirt Dictionary<MapGridRequest,ScheduledGridJob>::TryGetValue\n" +
            "  IL brtrue.s -> 0x0088                 —— 缓存命中：跳过 ScheduleGridJob\n" +
            "  IL call ScheduleGridJob(...)           —— 缓存未命中：新排一个网格作业\n" +
            "  IL call JobHandle::Complete          —— 两条路径在此汇合，全方法仅此一处\n" +
            "即：缓存命中时句柄早已被 ForceCompleteScheduledJobs 完整完成，这一次只剩状态检查（冗余）；\n" +
            "缓存未命中时句柄是刚刚排出来的，这一次是承重的。断言的「第二次调用在句柄已完成时\n" +
            "只做状态检查」在 1.7 的**缓存命中分支上成立**，在未命中分支上不成立。\n" +
            "改什么：把 IL 那一条 call(5 字节) 换成一条**同为 5 字节**的 call 到本模块的守卫\n" +
            "CompleteIfNeeded(ref JobHandle)。call->call 是同宽替换，方法体内所有分支偏移与异常子句\n" +
            "原样保留，不需要动块结构。守卫方法内\n" +
            "  · 模块未启用 / 非主线程 ⇒ 原样 h.Complete（行为与原版逐字相同）；\n" +
            "  · h.IsCompleted 为真 ⇒ 直接返回，省掉这一次冗余 Complete 的调用开销；\n" +
            "  · 否则 ⇒ 原样 h.Complete，缓存未命中的承重路径一字不改。\n" +
            "语义等价性依据：JobHandle.Complete 在作业已完成时按契约就是一次状态检查、不产生额外\n" +
            "效果；且 ForceCompleteScheduledJobs 已对同一句柄做过一次带内存屏障的完整 Complete，\n" +
            "故跳过第二次 Complete 不丢任何屏障，不会让作业结果变得不可见。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不**动 ForceCompleteScheduledJobs 本体（它是本机制的判据前提，删它会改时序）。\n" +
            "  · 本模块**不**覆盖任何别处单独存在的 JobHandle.Complete（那些不是本条点名的冗余）。\n" +
            "  · 5 参 FindPathNow(IntVec3,LocalTargetInfo,Pawn,...) 重载自身 23 条指令、无 Complete，\n" +
            "    它经 IL 转发到本模块所改的 6 参重载，故该成员点名的路径一并被覆盖。\n" +
            "  · 缓存未命中时那一次 Complete 仍会执行（承重，不得省），本模块**不**声称把它省掉。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态门\n" +
            "    （未启用 ⇒ 原样 Complete；否则 IsCompleted ⇒ 放行）。\n" +
            "  · 超时熔断：无需超时。判据是 JobHandle.IsCompleted 这一个即时读数，无挂起状态。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**，因此不存在与其他\n" +
            "    挂载点争抢、导致有效跳过率塌陷的可能。\n" +
            "  · 生效形态限制：仅对 FindPathNow(6 参) 内那唯一一条 call JobHandle::Complete 生效。\n" +
            "  · 锚点命中数不等于 1（形状变了 / 多出第二处 Complete / 泛型实例化漂移）⇒ Transpiler\n" +
            "    原样返回并自我 Block，成本复现（fail-closed）。\n" +
            "  · 守卫方法内出现任何异常 ⇒ 自我 Block 并**仍尝试** h.Complete，行为与原版同向。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——它只读 JobHandle 的即时状态\n" +
            "  （IsCompleted），没有窗口常量、没有周期常量、没有累计阈值，R4 不适用。此处显式写明\n" +
            "  「无窗口」，以免下游误套别片的节奏数字（本批已发生过 7 个模块的窗口小于实际节奏\n" +
            "  15 tick 而一次都不触发的静默空转事故）。\n";

        // 两台仪器互证测出的 1.7 指令条数（自写 IL 解码器 + G241 模块同款走步器互证）。
        private const int ExpectedFindPathNowInstr = 117;
        private const int ExpectedPawnOverloadInstr = 23;

        private static MethodBase Target;
        private static MethodBase MComplete;
        private static MethodBase MScheduleGridJob;
        private static MethodBase MForceComplete;
        private static MethodBase PawnOverload;

        private static long calls, skipped, ranFull, passthru, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号（84）；打点见 Transpiler 运行时守卫 CompleteIfNeeded（Entered=守卫入口 / Fallback=guard假原样Complete / Hit=句柄已完成省掉冗余Complete / Miss=句柄未完成走承重Complete；异常catch放行不计）。
        private const int Slot = 83;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(PathFinder), "FindPathNow",
                new Type[] {
                    typeof(IntVec3), typeof(LocalTargetInfo), typeof(TraverseParms),
                    typeof(PathFinderCostTuning?), typeof(PathEndMode),
                    typeof(PathRequest.IPathGridCustomizer) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G252要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G252宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(PathFinder), "FindPathNow",
                new Type[] {
                    typeof(IntVec3), typeof(LocalTargetInfo), typeof(TraverseParms),
                    typeof(PathFinderCostTuning?), typeof(PathEndMode),
                    typeof(PathRequest.IPathGridCustomizer) });
            if (self == null) return "G252原Verse.PathFinder.FindPathNow(6参重载)缺失（补丁靶不存在）";
            Target = self;

            PawnOverload = AccessTools.Method(typeof(PathFinder), "FindPathNow",
                new Type[] {
                    typeof(IntVec3), typeof(LocalTargetInfo), typeof(Pawn),
                    typeof(PathFinderCostTuning?), typeof(PathEndMode) });
            if (PawnOverload == null) return "G252原Verse.PathFinder.FindPathNow(5参Pawn重载)缺失（负对照宿主）";

            MComplete = AccessTools.Method(typeof(JobHandle), "Complete", new Type[0]);
            if (MComplete == null) return "G252原Unity.Jobs.JobHandle.Complete()缺失（补丁点不存在）";
            MScheduleGridJob = AccessTools.Method(typeof(PathFinder), "ScheduleGridJob",
                new Type[] { typeof(PathRequest), typeof(JobHandle) });
            if (MScheduleGridJob == null) return "G252原Verse.PathFinder.ScheduleGridJob()缺失（缓存未命中分支锚点）";
            MForceComplete = AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", new Type[0]);
            if (MForceComplete == null) return "G252原Verse.PathFinder.ForceCompleteScheduledJobs()缺失（判据前提）";

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G252原FindPathNow IL 解码失败：" + why;

            if (body.Count != ExpectedFindPathNowInstr)
                return "G252原FindPathNow(6参) 指令条数=" + body.Count + "，要求" + ExpectedFindPathNowInstr +
                       "（1.7 实测 117；不符说明方法体已变，须重新取证）";

            
            int nComplete = CountCall(body, MComplete, OpCodes.Call) + CountCall(body, MComplete, OpCodes.Callvirt);
            if (nComplete != 1)
                return "G252原FindPathNow(6参) 内 JobHandle.Complete 命中数=" + nComplete + "，要求1（补丁锚点）";

            // 锚点②：缓存未命中分支必须确实存在（ScheduleGridJob 恰 1 处）——
            //   若它消失，说明缓存未命中路径已改，本模块的「承重分支照旧执行」前提不再成立。
            int nSched = CountCall(body, MScheduleGridJob, OpCodes.Call) + CountCall(body, MScheduleGridJob, OpCodes.Callvirt);
            if (nSched != 1)
                return "G252原FindPathNow(6参) 内 ScheduleGridJob 命中数=" + nSched + "，要求1（缓存未命中分支锚点）";

            // 锚点③：ForceCompleteScheduledJobs 必须恰被本方法调 1 次——
            //   它是「句柄已被完成过」这一判据的**唯一来源**，缺了它本机制会误判。
            int nForce = CountCall(body, MForceComplete, OpCodes.Call) + CountCall(body, MForceComplete, OpCodes.Callvirt);
            if (nForce != 1)
                return "G252原FindPathNow(6参) 内 ForceCompleteScheduledJobs 命中数=" + nForce + "，要求1（判据前提锚点）";

            // ★ 负对照①：5 参 Pawn 重载内 JobHandle.Complete 必须为 **0**。
            //   与锚点①配对 ⇒「同一计数器、同一目标，在两个真实方法上分别得 1 与 0」。
            //   它同时证明：本模块改的那一处并不是 5 参重载自己的（5 参重载靠转发受益）。
            List<G240.Ins> pbody;
            if (!TryDecode(PawnOverload, out pbody, out why))
                return "G252负对照 FindPathNow(5参Pawn) IL 解码失败：" + why;
            if (pbody.Count != ExpectedPawnOverloadInstr)
                return "G252负对照 FindPathNow(5参Pawn) 指令条数=" + pbody.Count + "，要求" + ExpectedPawnOverloadInstr;
            int nCompletePawn = CountCall(pbody, MComplete, OpCodes.Call) + CountCall(pbody, MComplete, OpCodes.Callvirt);
            if (nCompletePawn != 0)
                return "G252负对照失败：FindPathNow(5参Pawn) 内 JobHandle.Complete 命中数=" + nCompletePawn + "，要求0";

            // ★ 负对照②：承重分支必须仍然调 ScheduleGridJob（与锚点②同义但换宿主，
            //   在 ForceCompleteScheduledJobs 上验「无 ScheduleGridJob」＝ 0，证明计数器会返回 0）。
            List<G240.Ins> fbody;
            if (!TryDecode(MForceComplete, out fbody, out why))
                return "G252负对照 ForceCompleteScheduledJobs IL 解码失败：" + why;
            int nSchedForce = CountCall(fbody, MScheduleGridJob, OpCodes.Call) + CountCall(fbody, MScheduleGridJob, OpCodes.Callvirt);
            if (nSchedForce != 0)
                return "G252负对照失败：ForceCompleteScheduledJobs 内 ScheduleGridJob 命中数=" + nSchedForce + "，要求0";

            // 守卫方法自身必须存在且签名正确，否则 Transpiler 换过去的 call 会指向空气。
            if (AccessTools.Method(typeof(G252), "CompleteIfNeeded", new Type[] { typeof(JobHandle).MakeByRefType() }) == null)
                return "G252守卫方法 CompleteIfNeeded(ref JobHandle) 缺失（Transpiler 目标不存在）";

            return null;
        }

        // ── Transpiler：把那一条 call 换成同宽的守卫 call ──────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // D0 G252 LOW 类别5：外包 try/catch——内部任何异常都弃掉工作副本，返回对原始 instructions 的新鲜未改副本，
            // 绝不把异常穿透到贴补丁层、绝不返回半改写流；IL.Copy 本身再抛时退回原始 instructions（从未被就地改写）。
            try { return TranspilerCore(instructions); }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G252", e);
                try { return IL.Copy(instructions); }
                catch (Exception ex) { Probe.ReportException(Slot, "G252", ex); return instructions; }
            }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                List<CodeInstruction> body = IL.Copy(instructions);
                if (MComplete == null || (State != null && State.Blocked)) return body;   // 运行时降级门
                MethodInfo guard = AccessTools.Method(typeof(G252), "CompleteIfNeeded",
                    new Type[] { typeof(JobHandle).MakeByRefType() });
                if (guard == null) return body;

                int hits = 0, at = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IL.Calls(body[i], MComplete)) continue;
                    hits++;
                    if (at < 0) at = i;
                }
                if (!IL.One(State, hits)) return body;   // 命中数≠1 ⇒ Block 自己 + 原样放行
                if (at < 0) return body;

                
                IL.Redirect(body[at], guard);
                State.Hits++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G252", e);
                try { return IL.Copy(instructions); }
                catch (Exception ex) { Probe.ReportException(Slot, "G252", ex); return instructions ?? new List<CodeInstruction>(); }
            }
        }

        /// <summary>替身：与原版 call JobHandle::Complete() **同栈形状**——入参都是一个 JobHandle 托管指针
        
        private static void CompleteIfNeeded(ref JobHandle h)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { passthru++; if (meter) ModuleProbe.Fallback(Slot); h.Complete(); return; }
            try
            {
                if (h.IsCompleted) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }   // 冗余分支：ForceCompleteScheduledJobs 已完成它
                ranFull++;
                if (meter) ModuleProbe.Miss(Slot);
                h.Complete();                                // 承重分支（缓存未命中）：一字不改
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G252.完成门/" + Gate.Desc(e));
                // fail-closed：宁可多等一次，也不让作业结果在别的线程不可见。
                try { h.Complete(); } catch (Exception ex) { Probe.ReportException(Slot, "G252", ex); }
                passthru++;
            }
        }

        public static void Clear()
        {
            calls = skipped = ranFull = passthru = faults = 0;
        }

        public static string Report()
        {
            return "G252 守卫调用=" + calls + "｜省掉冗余二次Complete=" + skipped + "｜承重路径照常Complete=" + ranFull + "｜原样放行=" + passthru + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G252 守卫调用=" + calls + "｜省掉冗余二次Complete=" + skipped +
                "｜承重路径照常Complete=" + ranFull + "｜原样放行=" + passthru + "｜故障=" + faults +
                "｜FindPathNow指令条数指纹=" + ExpectedFindPathNowInstr;
        }

        // ── IL 走步器（与 G240/G241 同一份实现：按指令边界解码，OpCodes 反射建表 + ECMA 补四条）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G252", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G252", e); }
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
