using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.LetterStack.OpenAutomaticLetters 被**两条驱动路径**调用——帧级
    // （Game.UpdatePlay 开头）与 tick 级（TickManager.DoSingleTick -> LetterStack.LetterStackTick 首行）。
    // 该方法体是「遍历全部 letters、逐个求 ShouldAutomaticallyOpenLetter 虚属性、命中即开一封并 break」，
    // 即无命中时每调用一次就是一次全表遍历。本模块只节流**帧级**那一路。
    //
    // 1.7 IL 实读（两台仪器互证，指令数逐条相等：Game.UpdatePlay = 41 / 41、LetterStackTick = 38 / 38、
    
    //   全程序集调用点实测：OpenAutomaticLetters = 2
    
    
    
    
    
    
    
    
    
    //
    // ⚠ 暂停时的行为必须原样保留：TickManagerUpdate 在 Paused 为真时**根本不进 tick 循环**，
    //   此时帧级那一路是唯一驱动（仅 WindowsForcePause 短路，暂停时帧级那次仍执行）。
    //   ⇒ 本模块的门在 TickManager.Paused 为真时**一律放行**，即暂停期间行为与原版逐字相同。
    //
    // 路径核对（看路径不看方法名）：本模块涉及的 7 个成员分落三条子路径：
    //   子路径①帧级重复（Game.UpdatePlay -> OpenAutomaticLetters）—— 本模块在此挂载，消除重复的那一次；
    //   子路径②tick 级（DoSingleTick -> LetterStackTick -> OpenAutomaticLetters）—— **必需**，保留；
    //   子路径③（Game.UpdatePlay -> LetterStackUpdate -> RemoveLetter；LetterStackTick 的 letterQueue RemoveAt）
    //     —— 本模块**未覆盖**。⇒ 本模块属**部分覆盖**：只消除帧级那一次重复遍历，其余成员原样保留。
    //
    // 安全阀：见 ContractDescription「安全阀」段，逐字写明。
    // 生效性核对：本面的调用节奏由本模块实测给出，不照抄既有结论：
    
    
    //   帧级 OpenAutomaticLetters 的节奏 = 每渲染帧 1 次 ⇒ 窗口 30 帧 > 节奏 1 帧（30:1）。
    //   且窗口与 tick 级路径**解耦**：tick 级路径本模块完全不节流，只要游戏在跑，它每 tick 仍执行一次。
    [LeanModule("G241", "信件自动开启的帧级重复驱动去除", 2, HostGen.V17), HarmonyPatch]
    public static class G241
    {
        public static ModuleState State;
        public const string ContractId = "G241.D1.1.letterstack-openautomaticletters-frame-duplicate.v1";

        public const string ContractDescription =
            "本模块消除的成本：Verse.LetterStack.OpenAutomaticLetters\n" +
            "被**帧级与 tick 级两条路径重复驱动**——帧级由 Game.UpdatePlay 开头调用，tick 级由\n" +
            "TickManager.DoSingleTick -> LetterStack.LetterStackTick 的首行再调一次。该方法体是\n" +
            "「遍历全部 letters、逐个求 ShouldAutomaticallyOpenLetter 虚属性、命中即开一封并 break」，\n" +
            "无命中时每调用一次 = 一次全表遍历；一帧内执行 N 个 tick 的帧，合计就是 1+N 次同表遍历。\n" +
            "1.7 IL 实读：全程序集 OpenAutomaticLetters 调用点恰 2 个——Game.UpdatePlay @IL（callvirt，帧级）\n" +
            "与 LetterStack.LetterStackTick @IL（call，tick 级）。本模块**只改帧级那一条指令**。\n" +
            "改什么：把 Game.UpdatePlay 里那一条 callvirt LetterStack::OpenAutomaticLetters\n" +
            "换成一条**同宽（5 字节）**的 call 到本模块的守卫方法。守卫方法内\n" +
            "  · 若模块未启用 / 非主线程 ⇒ 原样调用 OpenAutomaticLetters（成本复现）；\n" +
            "  · 若 Verse.TickManager.Paused 为真 ⇒ 原样调用（暂停期间帧级是唯一驱动，行为与原版逐字相同）；\n" +
            "  · 否则仅当 RealTime.frameCount % 30 == 0 时才调用；其余 29 帧跳过这一次帧级遍历。\n" +
            "tick 级路径（DoSingleTick -> LetterStackTick）**一行 IL 都没动**：只要游戏在跑，信件的\n" +
            "自动开启判定每个游戏 tick 仍执行一次 ⇒ 常态下自动开信的时刻与原版同阶（tick 粒度而非帧粒度）。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不**覆盖 Game.UpdatePlay -> LetterStack.LetterStackUpdate -> LetterStack.RemoveLetter\n" +
            "    这一路每帧全量逆序巡检（无效信件的移除），也**不**覆盖 LetterStackTick 里 letterQueue 的\n" +
            "    逆序到期移除（List<Letter>.RemoveAt）。这三处本模块一处都没动。\n" +
            "  · 因此本模块属部分覆盖：7 个相关成员里，本模块消除的是「帧级那一次重复遍历」，其余原样。\n" +
            "  · 行为面代价：极端情况下（某帧 RealTime.frameCount%30!=0 且该帧一个游戏 tick 都没跑，\n" +
            "    即帧率高于 tick 率时的零 tick 帧），自动开信最迟推迟到下一个 30 帧窗口内的某次 tick。\n" +
            "    上界 30 帧（@60FPS 约 0.5 秒）。暂停期间不节流，故不影响玩家主动暂停时的表现。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态的门\n" +
            "    （暂停 或 未启用 ⇒ 原样执行；否则 30 帧窗口 ⇒ 执行）。\n" +
            "  · 超时熔断：无需超时。判据是 TickManager.Paused 与 RealTime.frameCount 两个即时读数，\n" +
            "    无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.Game.UpdatePlay 中那一条 callvirt 生效。\n" +
            "    LetterStack.LetterStackTick 的那一条 call **不在本模块 Targets 覆盖范围内**，一律不动。\n" +
            "  · 锚点命中数不等于 1（形状变了 / 多出第二处帧级调用）⇒ Transpiler 原样返回并自我 Block，\n" +
            "    成本复现（fail-closed）。\n" +
            "  · 守卫方法内出现任何异常 ⇒ 自我 Block 并**原样调用** OpenAutomaticLetters，成本复现。\n" +
            "生效性核对：本机制含时间窗口（30 帧），故给出实测的节奏依据——\n" +
            "  Verse.RealTime.Update IL 实读：IL call UnityEngine.Time::get_frameCount /\n" +
            "  IL stsfld Verse.RealTime::frameCount ⇒ 本面节奏 = 每渲染帧 1 次；\n" +
            "  窗口 30 帧 > 节奏 1 帧（30:1），且窗口与节奏共用同一时钟字段，不存在错配。\n" +
            "  与节奏的耦合：窗口只作用于**帧级**那一路；**tick 级**那一路完全不被节流（那才是常态下的\n" +
            "  主驱动），故本机制的生效不依赖「窗口能否盖住节奏」，只依赖「30 帧内至少跑过一次 tick」。\n" +
            "\n" +
            "  · 另补登（同一方法被多条成本项点名）：Verse.LetterStack::OpenAutomaticLetters\n" +
            "    这一个方法在全库范围内另有 14 处成本项引用（/#00065/#00073/#00105/#00109、/#00065、\n" +
            "    /#00017/#00051/#00052、/#00052/#00056）。本模块对它们的覆盖情况**完全同构**\n" +
            "    只消「帧级那一次重复遍历」，tick 级那一次一行没动 ⇒ **全部 14 条都是部分覆盖，无一条可记已修复**。\n" +
            "    其中「窗口扫描门」那一半由 G2381 全部消除、「双调度」那一半由本模块部分消除 ⇒ 仍是部分覆盖。\n" +
            "    本模块**未**因这份补登而对任何一条产生新的消除效果；补登只是把归属写实，使模块合同与实际覆盖一致。";

        private const int FrameWindow = 30;
        // 两台仪器逐条相等测出的 1.7 指令条数。
        private const int ExpectedUpdatePlayInstr = 41;

        private static MethodBase Target;
        private static MethodBase MOpenAutomaticLetters;
        private static MethodBase MLetterStackTick;
        private static MethodBase MTickManagerUpdate;
        private static FieldInfo FFrameCount;
        private static MethodInfo MFindTickManager;
        private static MethodInfo MTickPaused;

        private static long calls, skipped, ranFull, pausedPass, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（83）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 82;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(Game), "UpdatePlay", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G241要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G241宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(Game), "UpdatePlay", new Type[0]);
            if (self == null) return "G241原Verse.Game.UpdatePlay()缺失";
            Target = self;

            MOpenAutomaticLetters = AccessTools.Method(typeof(LetterStack), "OpenAutomaticLetters", new Type[0]);
            if (MOpenAutomaticLetters == null) return "G241原Verse.LetterStack.OpenAutomaticLetters()缺失";
            MLetterStackTick = AccessTools.Method(typeof(LetterStack), "LetterStackTick", new Type[0]);
            if (MLetterStackTick == null) return "G241原Verse.LetterStack.LetterStackTick()缺失（tick 级驱动）";
            MTickManagerUpdate = AccessTools.Method(typeof(TickManager), "TickManagerUpdate", new Type[0]);
            if (MTickManagerUpdate == null) return "G241原Verse.TickManager.TickManagerUpdate()缺失";

            FFrameCount = AccessTools.Field(typeof(RealTime), "frameCount");
            if (FFrameCount == null || !FFrameCount.IsStatic || FFrameCount.FieldType != typeof(int))
                return "G241原Verse.RealTime.frameCount静态int字段缺失（帧时钟失效）";
            MFindTickManager = AccessTools.Method(typeof(Find), "get_TickManager", new Type[0]);
            if (MFindTickManager == null) return "G241原Verse.Find.get_TickManager()缺失（暂停判据失效）";
            MTickPaused = AccessTools.Method(typeof(TickManager), "get_Paused", new Type[0]);
            if (MTickPaused == null) return "G241原Verse.TickManager.get_Paused()缺失（暂停判据失效）";

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G241原Game.UpdatePlay IL 解码失败：" + why;

            if (body.Count != ExpectedUpdatePlayInstr)
                return "G241原Game.UpdatePlay 指令条数=" + body.Count + "，要求" + ExpectedUpdatePlayInstr +
                       "（1.7 两台仪器实测 41；不符说明方法体已变，须重新取证）";

            // 锚点①：帧级 OpenAutomaticLetters 的调用点在 UpdatePlay 内恰为 1。
            int nOAL = CountCall(body, MOpenAutomaticLetters, OpCodes.Callvirt)
                     + CountCall(body, MOpenAutomaticLetters, OpCodes.Call);
            if (nOAL != 1)
                return "G241原Game.UpdatePlay 内 OpenAutomaticLetters 命中数=" + nOAL + "，要求1（帧级锚点）";

            // ★ 负对照①：tick 级的 LetterStackTick 在 UpdatePlay 内必须为 0。
            //   它证明本判据**能失败**，并同时证明我们选中的确实是帧级那一条、不是 tick 级那一条。
            int nTickInUp = CountCall(body, MLetterStackTick, OpCodes.Call)
                          + CountCall(body, MLetterStackTick, OpCodes.Callvirt);
            if (nTickInUp != 0)
                return "G241负对照失败：Game.UpdatePlay 内 LetterStack.LetterStackTick 命中数=" + nTickInUp + "，要求0";

            // ★ 负对照②：同一成员在 tick 级宿主 LetterStackTick 内必须恰为 1。
            //   与负对照①配对 ⇒「同成员、同计数器，在两个真实方法上分别得 0 与 1」。
            List<G240.Ins> tickBody;
            if (!TryDecode(MLetterStackTick, out tickBody, out why))
                return "G241对照方法 LetterStack.LetterStackTick IL 解码失败：" + why;
            int nOALTick = CountCall(tickBody, MOpenAutomaticLetters, OpCodes.Call)
                         + CountCall(tickBody, MOpenAutomaticLetters, OpCodes.Callvirt);
            if (nOALTick != 1)
                return "G241对照失败：LetterStack.LetterStackTick 内 OpenAutomaticLetters 命中数=" + nOALTick + "，要求1";

            // 锚点②：UpdatePlay 内确实在调 TickManagerUpdate（证明这就是那条帧入口链）。
            int nTMU = CountCall(body, MTickManagerUpdate, OpCodes.Callvirt)
                     + CountCall(body, MTickManagerUpdate, OpCodes.Call);
            if (nTMU != 1)
                return "G241原Game.UpdatePlay 内 TickManagerUpdate 命中数=" + nTMU + "，要求1（帧入口链锚点）";

            // ★ 帧时钟节奏锚点：同链原生正面样本 ResolutionUtility.Update 的节流形状必须是
            
            //   再加一条负对照：把常量换成 FrameWindow+1 必须**命中 0 次**。
            
            //   也把本模块的窗口钉在与原版正面样本相同的周期上。
            MethodBase resUpd = AccessTools.Method(typeof(RimWorld.ResolutionUtility), "Update", new Type[0]);
            if (resUpd == null) return "G241原RimWorld.ResolutionUtility.Update()缺失（帧时钟锚点宿主）";
            List<G240.Ins> res; string why3;
            if (!TryDecode(resUpd, out res, out why3)) return "G241锚点 ResolutionUtility.Update IL 解码失败：" + why3;
            int hit30 = CountModuloShape(res, FFrameCount, FrameWindow);
            int hit31 = CountModuloShape(res, FFrameCount, FrameWindow + 1);
            if (hit30 != 1)
                return "G241帧时钟锚点失败：ResolutionUtility.Update 内 frameCount%" + FrameWindow +
                       " 形状命中数=" + hit30 + "，要求1（解码器/常量自证）";
            if (hit31 != 0)
                return "G241帧时钟负对照失败：ResolutionUtility.Update 内 frameCount%" + (FrameWindow + 1) +
                       " 形状命中数=" + hit31 + "，要求0（证明该判据能失败）";

            return null;
        }

        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (MOpenAutomaticLetters == null) return body;
            
            
            //   与原版逐字相同 ⇒ 先做同宽 call 重定向、运行期再判。
            
            int hits = 0, at = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IL.Calls(body[i], MOpenAutomaticLetters)) continue;
                hits++;
                if (at < 0) at = i;
            }
            if (!IL.One(State, hits)) return body;      // 命中数≠1 ⇒ Block 自己 + 原样放行
            if (at < 0) return body;

            
            
            //   实际收 1 个参数（LetterStack）⇒ AccessTools.Method 返回 **null** ⇒ 生成 `call NULL`，
            //   Harmony 抛 "Wrong null argument: call NULL" ⇒ 模块被 Block（探针实测）。
            MethodInfo guard = AccessTools.Method(typeof(G241), nameof(GuardedOpenAutomaticLetters),
                                                   new[] { typeof(LetterStack) });
            if (guard == null) { Gate.Block(State, "G241守卫方法解析失败"); return body; }
            var repl = new CodeInstruction(OpCodes.Call, guard);
            IL.MoveMeta(body[at], repl);
            body[at] = repl;
            State.Hits++;
            return body;
        }

        
        private static void GuardedOpenAutomaticLetters(LetterStack stack)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || MFindTickManager == null || MTickPaused == null) { if (meter) ModuleProbe.Fallback(Slot); Ran(stack); return; }
            try
            {
                object tm = MFindTickManager.Invoke(null, null);
                // 取不到 TickManager（极早期/退出期）时原样执行，不擅自改变行为。
                if (tm == null || (bool)MTickPaused.Invoke(tm, null)) { pausedPass++; if (meter) ModuleProbe.Miss(Slot); Ran(stack); return; }
                int fc = (int)FFrameCount.GetValue(null);
                if (fc % FrameWindow == 0) { if (meter) ModuleProbe.Miss(Slot); Ran(stack); return; }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G241.节流门/" + Gate.Desc(e));
                Ran(stack);                            // fail-closed：原样调用
            }
        }

        private static void Ran(LetterStack stack) { ranFull++; stack.OpenAutomaticLetters(); }

        public static void Clear()
        {
            calls = skipped = ranFull = pausedPass = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G241 帧级门调用=" + calls + "｜跳过重复遍历=" + skipped +
                "｜仍原样执行=" + ranFull + "（其中暂停放行=" + pausedPass + "）｜故障=" + faults +
                "｜窗口=" + FrameWindow + "帧｜UpdatePlay 指令条数指纹=" + ExpectedUpdatePlayInstr;
        }

        public static string Report()
        {
            return "G241 帧级门调用=" + calls + "｜跳过重复遍历=" + skipped + "｜仍原样执行=" + ranFull + "｜暂停放行=" + pausedPass + "｜故障=" + faults + "｜窗口帧数=" + FrameWindow + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        /// 走步器把 ShortInlineI 的操作数存成 int（见 TryDecode），此处按 int 取值比对。</summary>
        internal static int CountModuloShape(List<G240.Ins> body, FieldInfo frameField, int modulus)
        {
            if (body == null || frameField == null) return -1;
            int n = 0;
            for (int i = 0; i + 2 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldsfld && body[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != frameField.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != frameField.DeclaringType.FullName) continue;
                if (!body[i + 1].standaloneLdc || body[i + 1].raw != 0x1F) continue;
                if (!(body[i + 1].operand is int)) continue;
                if ((int)body[i + 1].operand != modulus) continue;
                if (body[i + 2].opcode != OpCodes.Rem) continue;
                n++;
            }
            return n;
        }

        // ── IL 走步器（与 G240 同一份实现：按指令边界解码，OpCodes 反射建表 + ECMA 补四条）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G241", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G241", e); }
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
