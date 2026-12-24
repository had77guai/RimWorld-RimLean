using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    //   本模块的补丁点落在 PatherTick 的「卡位自救/传送」分支
    
    
    
    //   本模块消除的成本（独立于该条目）：同一 tick 内重复创建两个内容完全相同的 PathRequest。
    
    //
    // 本模块消除的成本：Pawn_PathFollower.PatherTick() 的「站位自救」分支里，
    //   同一 tick 内**创建两个内容完全相同的 PathRequest**，第一个刚建好就被第二个 Dispose 掉。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    // PatherTick() 方法体 1322 字节 / **453 条指令**（自证：END_OFFSET=1322 == ilbytes，UNKNOWN_STOPS=0）
    
    //
    
    
    
    
    
    
    
    
    
    //
    // ★ 关键取证（IL 转储中分支目标的立即数为空，不可据空立即数下结论，
    //   故在**指令边界**上重新解码出真实跳转目标）：
    //
    //   ResetToCurrentPosition()（31 条指令 / 101 字节）：
    
    
    
    
    
    
    
    //       故 ResetToCurrentPosition 建请求 A **当且仅当** `moving && destination.IsValid`。
    //
    //   PatherTick()：
    
    
    //
    
    
    //   于是「A 已存在」≡「destination.IsValid」。跳过条件是一个**可判定的纯谓词**。
    //
    // ── 为什么跳过是逐字等价的（不是「大概等价」）────────────────────────────
    
    
    
    // 而 SetNewPathRequest 的全部副作用是
    //   DisposeAndClearCurPathRequest() + curPathRequest = GenerateNewPathRequest()，
    // GenerateNewPathRequest 读的是 pawn / destination / peMode / lastPathedTargetPosition，
    
    //   ⇒ 原版「建 B 并作废 A」≡ 「保留 A」。本模块选后者。
    // 另外省掉的还有 A 的 PathRequest.Dispose()（DisposeAndClearCurPathRequest 内）
    // 与 B 的这一次入队/出队往返（workQueue.Contains + RemoveAt）。
    //
    // ── 为什么不能顺手覆盖 NeedNewPath 那条同名空转（已实测，明确放弃）──────
    
    
    // 该处**在本方法内看不见**内层是否建过请求：NeedNewPath 共 307 行 IL、
    // 返回 true 的分支远多于 ResetToCurrentPosition 这一条（目标漂移、
    // NodesLeftCount 耗尽、UsedRegionHeuristics 耗尽等），
    
    
    //
    // 路径归属（看路径不看方法名）：本条涉及 5 个成员（SetNewPathRequest /
    //   DisposeAndClearCurPathRequest / FinalizeRecyclePathJobData /
    //   ResetToCurrentPosition / PathFinderCostTuning.For）。
    //   本模块只消除其中「同 tick 双请求」这一条的**一半调用点**，
    //   且**未**消除「等待路径期间误判 curPath==null 作废在飞请求」那一条 ⇒ 见 R2。
    //
    // 逐路径核对：QD2-016 指出两条路径：
    //   ① 等待路径期间 NeedNewPath 误判 curPath==null 作废在飞请求并重发 —— **未消除**
    //      （且实测 1.7 的 NeedNewPath 第一判据是 `!destination.IsValid || !CanReachImmediate
    //        ⇒ return false`，并不是旧描述所说的「curPath==null 即返回 true」；curPath==null
    
    //        并不直接返回 true。QD2-016 该处表述与 1.7 IL 不符，已如实记录）
    //   ② 碰撞分支同 tick 双请求空转 —— **只消除 PatherTick 内一处调用点**
    //      （NeedNewPath 内部那一处无法判定，见上）
    //   ⇒ 缺 ①、且 ② 不完整 ⇒ **部分覆盖** ⇒ 该条目按部分覆盖处理，尚未全部完成。
    //     （模块可以建出来，条目仍按部分覆盖处理。）
    //
    // 安全阀：见 ContractDescription「安全阀」段，逐字写明。
    //
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**。
    //   判据是「Transpiler 有没有命中那唯一一处 6 指令锚点序列」，
    //   命中即省一次请求创建，未命中即原样放行。
    //   与 IsHashIntervalTick(30)、MindStateTickInterval(100)、15/100 tick 抑制窗口
    //   等任何节奏常量**完全解耦** ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    
    //   本机制不改变它，只在该分支命中时省掉一次重复请求。
    [LeanModule("G372", "站位自救同 tick 双 PathRequest 空转消除", 2, HostGen.V17), HarmonyPatch]
    public static class G372
    {
        public static ModuleState State;
        public const string ContractId = "G372.D3.2.pathertick-duplicate-setnewpathrequest.v1";

        public const string ContractDescription =
            "本模块消除的成本（⚠ 不属既有条目所指的路径）\n" +
            "  ⚠ 经 IL 实读复核：本模块补丁点落在 PatherTick 的「卡位自救/传送」分支，\n" +
            "  不在该条目指出的两条路径上（该条目指 NeedNewPath 误判 curPath==null 的在飞请求作废\n" +
            "  + 重发，与碰撞分支的同 tick 双请求）⇒ 该条目不由本模块承载，仍按部分覆盖处理，尚未全部完成。\n" +
            "Verse.AI.Pawn_PathFollower::PatherTick 的站位自救分支里，\n" +
            "  IL ResetToCurrentPosition  内已按 `moving && destination.IsValid` 建好请求 A，\n" +
            "  仅隔 4 条**不写任何字段**的指令，IL 又 SetNewPathRequest 建请求 B 并 Dispose 掉 A。\n" +
            "A 与 B 内容逐字相同 ⇒ 保留 A 与建 B 后作废 A 等价。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  PatherTick 1322 字节 / 453 条指令（END_OFFSET==ilbytes, UNKNOWN_STOPS=0）\n" +
            "    IL call ResetToCurrentPosition / IL ldfld moving\n" +
            "    IL brfalse.s -> IL        （★非 IL）\n" +
            "    IL call SetNewPathRequest      ← 补丁点\n" +
            "  ResetToCurrentPosition 101 字节 / 31 条指令\n" +
            "    IL brfalse.s -> IL(ret)   （!moving）\n" +
            "    IL brfalse.s -> IL(ret)   （!destination.IsValid）\n" +
            "    ⇒ 建请求 A 当且仅当 moving && destination.IsValid\n" +
            "  ⇒ IL 可达时 moving 必为真 ⇒ 「A 已存在」≡ destination.IsValid（纯谓词）\n" +
            "改什么：一处 call(5 字节) -> call(5 字节) 同宽替换\n" +
            "  IL call SetNewPathRequest\n" +
            "      -> call G372.SetNewPathRequestUnlessAlreadyIssued(Pawn_PathFollower)\n" +
            "栈形逐槽相同：原为实例 void（ldarg.0 压 1 槽 / 弹 1 推 0），替身为静态 void 单参，\n" +
            "压 1 槽 / 弹 1 推 0 ⇒ 所有分支偏移与异常子句原样保留，不需要改块结构。\n" +
            "安全阀\n" +
            "  1. 锚点（call ResetToCurrentPosition + ldarg.0 + ldfld moving + brfalse.s\n" +
            "     + ldarg.0 + call SetNewPathRequest）命中数 ≠ 1 ⇒ Block 自己并**原样返回方法体**；\n" +
            "  2. 门未开（Gate.CanUse 假）⇒ 直接转调原版 SetNewPathRequest，行为逐字相同；\n" +
            "  3. 读 destination 抛异常 ⇒ Gate.Block 并转调原版 SetNewPathRequest，\n" +
            "     **绝不**因为判据失败就少建请求（宁可不做优化，不可改变行为）；\n" +
            "  4. 替身调用私有的原版 SetNewPathRequest（1.7 实读其可见性 = Private）\n" +
            "     走缓存 MethodInfo.Invoke；Invoke 抛 TargetInvocationException 时解包并按原样重抛，\n" +
            "     不吞异常、不改写异常类型；该路径只在 destination 失效时命中（冷路径）。\n" +
            "  5. **明确不覆盖** NeedNewPath→PatherTick IL 那一处：NeedNewPath 有多条\n" +
            "     返回 true 的分支，在 IL 处无法判定请求是否已存在 ⇒ 一律原样放行。\n" +
            "  6. PatherTick 内另一处 call SetNewPathRequest（IL）与本锚点序列不符\n" +
            "     （其前面是 debugLog 日志代码），不会被误改；这一点由 Validate 断言。\n" +
            "  7. 本模块是纯「省掉重复工作」，不新增任何分配、不缓存任何跨 tick 状态。";

        // ── 计数 ──────────────────────────────────────────────────────────────
        private static int anchored, skipped, passthru, faults, reads;

        public static MethodBase Target;
        private static MethodBase MReset, MSet;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针计数槽：Slot=清单行号(96)；计数点见Transpiler运行时替身SetNewPathRequestUnlessAlreadyIssued：Entered=替身入口 / Fallback=Gate假(pf空同行守卫)走原版 / Hit=destination有效省掉重复请求 / Miss=try内未省成走原版转调(catch判据异常路径不计Miss，有自有faults)；Transpiler安装期不计数。
        private const int Slot = 95;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(Pawn_PathFollower), "PatherTick", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G372要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G372宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(Pawn_PathFollower), "PatherTick", new Type[0]);
            if (self == null) return "G372原Verse.AI.Pawn_PathFollower.PatherTick()缺失（补丁靶不存在）";
            Target = self;

            MReset = AccessTools.Method(typeof(Pawn_PathFollower), "ResetToCurrentPosition", new Type[0]);
            if (MReset == null) return "G372原ResetToCurrentPosition()缺失（锚点前半段）";
            MSet = AccessTools.Method(typeof(Pawn_PathFollower), "SetNewPathRequest", new Type[0]);
            if (MSet == null) return "G372原SetNewPathRequest()缺失（锚点后半段）";

            // 替身与它要读的字段必须真实存在，否则 Transpiler 会把 call 指向空气
            if (AccessTools.Method(typeof(G372), "SetNewPathRequestUnlessAlreadyIssued",
                    new Type[] { typeof(Pawn_PathFollower) }) == null)
                return "G372转写目标 SetNewPathRequestUnlessAlreadyIssued 缺失（Transpiler 目标不存在）";
            if (AccessTools.Field(typeof(Pawn_PathFollower), "destination") == null)
                return "G372判据字段 Pawn_PathFollower.destination 缺失（读不到则跳过谓词失效）";

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G372原PatherTick IL 解码失败：" + why;

            // 指纹：1.7 实测 453 条（自证 END_OFFSET=1322 == ilbytes、UNKNOWN_STOPS=0）
            if (body.Count != ExpectedInstr)
                return "G372原PatherTick 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 453；不符说明方法体已变，须重新取证）";

            int nReset = CountCall(body, MReset, OpCodes.Call);
            int nSet = CountCall(body, MSet, OpCodes.Call);

            // ★锚点：ResetToCurrentPosition 恰 1 处、SetNewPathRequest 恰 2 处
            
            if (nReset != 1)
                return "G372原PatherTick 内 ResetToCurrentPosition 命中数=" + nReset + "，要求1（锚点前半段）";
            if (nSet != 2)
                return "G372原PatherTick 内 SetNewPathRequest 命中数=" + nSet +
                       "，要求2（锚点后半段 + 必须存在的那条不动的 IL）";

            // ★锚点序列本身必须恰为 1 处
            int pat = CountPattern(body, MReset, MSet);
            if (pat != 1)
                return "G372原PatherTick 内「ResetToCurrentPosition→(ldarg.0,ldfld moving,brfalse.s,ldarg.0)→SetNewPathRequest」" +
                       "序列命中数=" + pat + "，要求1（补丁锚点）";

            
            //   由 PatherTick 的分支目标间接保证；此处至少锁住它的指令条数，
            //   一旦该方法体变形（例如有人改了 moving/destination 的判定）即 Block。
            MethodBase rst = MReset;
            List<G240.Ins> rbody;
            if (!TryDecode(rst, out rbody, out why)) return "G372原ResetToCurrentPosition IL 解码失败：" + why;
            if (rbody.Count != 31)
                return "G372原ResetToCurrentPosition 指令条数=" + rbody.Count + "，要求31（1.7 实测；不符说明建请求条件已变）";

            // ★承重前提②：替身必须真会读 destination（否则跳过谓词恒 false = 机制空转）
            if (AccessTools.Field(typeof(Pawn_PathFollower), "destination") == null)
                return "G372判据字段 destination 缺失";

            
            //   真的是「外层」调用，不是被内层建过请求后又重复）；若将来 NeedNewPath 改成
            
            MethodBase need = AccessTools.Method(typeof(Pawn_PathFollower), "NeedNewPath", new Type[0]);
            if (need == null) return "G372负对照宿主 NeedNewPath 缺失";
            List<G240.Ins> nbody;
            if (!TryDecode(need, out nbody, out why)) return "G372负对照 NeedNewPath IL 解码失败：" + why;
            int nSetNeed = CountCall(nbody, MSet, OpCodes.Call);
            if (nSetNeed != 0)
                return "G372负对照失败：NeedNewPath 内 SetNewPathRequest 命中数=" + nSetNeed +
                       "，要求0（若非0，IL 的抑制判据需重新评估）";

            // ★栈形自检：替身必须 1 参（与被替换的实例 void 同宽）
            if (GuardArity() != 1)
                return "G372转写目标栈形不符（SetNewPathRequestUnlessAlreadyIssued 需 1 槽）";

            return null;
        }

        private const int ExpectedInstr = 453;

        // ── Transpiler：唯一一处 6 指令锚点序列 → 同宽 call 替换 ────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
            List<CodeInstruction> body = IL.Copy(instructions);   // 先快照副本再改副本，禁止就地改写入参
            if (MReset == null || MSet == null || (State != null && State.Blocked)) return body;   // 运行时降级门

            MethodInfo guard = AccessTools.Method(typeof(G372), "SetNewPathRequestUnlessAlreadyIssued",
                new Type[] { typeof(Pawn_PathFollower) });
            if (guard == null) return body;

            int hitAt = -1, count = 0;
            for (int i = 0; i + 5 < body.Count; i++)
            {
                if (!IL.Calls(body[i], MReset)) continue;
                if (!IsLdarg0(body[i + 1])) continue;
                if (body[i + 2].opcode != OpCodes.Ldfld) continue;
                if (!FieldIs(body[i + 2], typeof(Pawn_PathFollower), "moving")) continue;
                if (body[i + 3].opcode != OpCodes.Brfalse_S) continue;
                if (!IsLdarg0(body[i + 4])) continue;
                if (!IL.Calls(body[i + 5], MSet)) continue;
                count++; hitAt = i + 5;
            }
            // 命中数必须恰为 1：≠1 ⇒ Block 自己 + 原样放行（安全降级，不改写）
            if (!IL.One(State, count)) return body;
            if (hitAt < 0) return body;

            anchored++;
            IL.Redirect(body[hitAt], guard);   // call(5) -> call(5)，同宽
            State.Hits++;
            return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G372.Transpiler/" + Gate.Desc(e));
                return IL.Copy(instructions);   // 失败返回未改副本，绝不交半改写流
            }
        }

        // ── 补丁点替身：与原实例 SetNewPathRequest **同栈形**（压 1 / 弹 1 / 推 0）──
        public static void SetNewPathRequestUnlessAlreadyIssued(Pawn_PathFollower pf)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || pf == null) { passthru++; if (meter) ModuleProbe.Fallback(Slot); InvokeOriginal(pf); return; }
            try
            {
                FieldInfo fd = AccessTools.Field(typeof(Pawn_PathFollower), "destination");
                if (fd != null)
                {
                    reads++;
                    object v = fd.GetValue(pf);
                    
                    
                    if (v is LocalTargetInfo)
                    {
                        LocalTargetInfo dest = (LocalTargetInfo)v;
                        // ResetToCurrentPosition 已按 `moving && destination.IsValid` 建好请求 A。
                        
                        // 故「A 已存在」≡ destination.IsValid。
                        if (dest.IsValid) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e)
            {
                // 判据读不出来 ⇒ 绝不做优化，直接走原版路径（行为优先于收益）
                faults++;
                Gate.Block(State, "G372.读destination/" + Gate.Desc(e));
            }
            passthru++;
            InvokeOriginal(pf);
        }

        // 原版 SetNewPathRequest 在 1.7 是 **Private**（1.7 反射实读），
        // 故走缓存 MethodInfo.Invoke。Invoke 只在 destination 失效的冷路径上命中。
        private static MethodInfo s_set;
        private static void InvokeOriginal(Pawn_PathFollower pf)
        {
            if (pf == null) return;
            if (s_set == null)
            {
                s_set = AccessTools.Method(typeof(Pawn_PathFollower), "SetNewPathRequest", new Type[0]);
                if (s_set == null) { Gate.Block(State, "G372原版SetNewPathRequest解析失败"); return; }
            }
            try { s_set.Invoke(pf, null); }
            catch (System.Reflection.TargetInvocationException tie)
            {
                // 不吞异常、不改写异常类型：解包后按原样重抛
                if (tie.InnerException != null)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                throw;
            }
        }

        public static void Clear()
        {
            anchored = skipped = passthru = faults = reads = 0;
        }

        public static string Report()
        {
            return "G372 锚点改写=" + anchored + "｜省掉重复请求=" + skipped + "｜原样转调=" + passthru + "｜读destination次数=" + reads + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G372 锚点改写=" + anchored + "｜省掉重复请求=" + skipped +
                "｜原样转调=" + passthru + "｜读destination=" + reads + "｜判据故障=" + faults +
                "｜PatherTick 指令条数指纹=" + ExpectedInstr;
        }

        // ── 栈形自检 ──────────────────────────────────────────────────────────
        private static int GuardArity()
        {
            MethodInfo m = AccessTools.Method(typeof(G372), "SetNewPathRequestUnlessAlreadyIssued",
                new Type[] { typeof(Pawn_PathFollower) });
            return m == null ? -1 : m.GetParameters().Length;
        }

        
        
        //   ✅ 按真实类型取值，与 N60.SlotOf / R20.ArgIndexOf 同一套取参规则。
        private static int ArgIndex(CodeInstruction c)
        {
            object o = c.operand;
            if (o == null) return -1;
            System.Reflection.LocalVariableInfo lv = o as System.Reflection.LocalVariableInfo;
            if (lv != null) return lv.LocalIndex;
            System.Reflection.ParameterInfo pi = o as System.Reflection.ParameterInfo;
            if (pi != null) return pi.Position;
            if (o is byte) return (int)(byte)o;
            if (o is sbyte) return (int)(sbyte)o;
            if (o is short) return (int)(short)o;
            if (o is ushort) return (int)(ushort)o;
            if (o is int) return (int)o;
            return -1;
        }

        private static bool IsLdarg0(CodeInstruction c)
        {
            if (c.opcode == OpCodes.Ldarg_0) return true;
            if (c.opcode == OpCodes.Ldarg && ArgIndex(c) == 0) return true;
            if (c.opcode == OpCodes.Ldarg_S && ArgIndex(c) == 0) return true;
            return false;
        }

        private static bool FieldIs(CodeInstruction c, Type owner, string name)
        {
            FieldInfo f = c.operand as FieldInfo;
            return f != null && f.DeclaringType == owner && f.Name == name;
        }

        // IL 层面的锚点计数（供 Validate 使用；与 Transpiler 的匹配规则逐条一致）
        private static int CountPattern(List<G240.Ins> body, MethodBase reset, MethodBase set)
        {
            int n = 0;
            for (int i = 0; i + 5 < body.Count; i++)
            {
                if (!IsCallTo(body[i], reset)) continue;
                if (body[i + 1].opcode != OpCodes.Ldarg_0 &&
                    !(body[i + 1].opcode == OpCodes.Ldarg && body[i + 1].operand is int && (int)body[i + 1].operand == 0)) continue;
                if (body[i + 2].opcode != OpCodes.Ldfld) continue;
                if (!IsField(body[i + 2], typeof(Pawn_PathFollower), "moving")) continue;
                if (body[i + 3].opcode != OpCodes.Brfalse_S) continue;
                if (body[i + 4].opcode != OpCodes.Ldarg_0 &&
                    !(body[i + 4].opcode == OpCodes.Ldarg && body[i + 4].operand is int && (int)body[i + 4].operand == 0)) continue;
                if (!IsCallTo(body[i + 5], set)) continue;
                n++;
            }
            return n;
        }

        private static bool IsCallTo(G240.Ins c, MethodBase want)
        {
            return (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && c.operand is MethodBase mb && mb == want;
        }

        private static bool IsField(G240.Ins c, Type owner, string name)
        {
            FieldInfo f = c.operand as FieldInfo;
            return f != null && f.DeclaringType == owner && f.Name == name;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        // ── IL 走步器（与 G352 同一份实现：按指令边界解码，OpCodes 反射建表 + ECMA 补四条）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G372", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G372", e); }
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
    }
}
