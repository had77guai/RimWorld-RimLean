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
    // 本模块消除的成本：Toil 归还入池后，池内槽位**继续强引用最后一个使用者的 Pawn**，
    // 使已死/已弃 pawn 的整棵组件图（jobs/needs/health/relations）无法被 GC 回收。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    // Verse.AI.Toil::Clear() = 110 字节 / **46 条指令**（自证见 Validate 的指纹断言）
    
    //   initAction / tickAction / tickIntervalAction / endConditions.Clear() /
    //   preInitActions / preTickActions / preTickIntervalActions / finishActions /
    
    
    // ——**唯独没有 actor**（连 debugName 这种纯调试字段都清了）。
    //
    // ★ 为什么补 actor=null 是「逐字不可观测」，而不是「大概没关系」────────────
    // 对 actor 的**全部** 351 个字段引用点做了写/读普查
    // （全库字段引用普查，分母：90575 个方法 / 355823 个字段引用点）：
    //
    
    
    
    
    //           都必然带着本次 SetupToils 刚写好的 actor。
    //   【读】350 处，全部在 JobDriver 的 toil 闭包里（Toils_*.b__0 等）或
    //         Toil::GetActor() / Toil::Cleanup 的错误日志路径。
    //
    //   入池路径也唯一（全库调用点普查）：
    
    
    
    //
    //   ⇒ 关键闭环：唯一会读到 actor 的两个非闭包入口里，
    //     · GetActor() 的调用方全是 JobDriver 自己的 toil 闭包（toil 仍在役，actor 必已被 SetupToils 写过）
    
    //       JobDriver::Cleanup 以 `curToilIndex >= 0 && curToilIndex < toils.Count` 双守卫
    
    //     ⇒ 归还入池后到下一次 SetupToils 覆写之间，**没有任何代码路径能读到 actor**。
    //   所以把 actor 置 null 只释放一条强引用，不改变任何可观测行为。
    //
    // R1（看路径不看方法名）：本条点名 Verse.AI.Toil::Clear() 这一条路径，
    //   机制直接改的就是该方法返回后的状态，不是「Clear 这个名字」。
    
    //   （两处证据路径已**整条消除**：actor 随之置空。）
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐字写明。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**。
    //   判据是「postfix 有没有真的挂到 Toil.Clear 上」+「actor 非 null 才动手」，
    //   与任何节奏常量完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    //   归还频率取决于 JobDriver.ClearToils 被调用的次数，本机制不改变它。
    [LeanModule("G392", "Toil 归池未清 actor 强引用消除", 2, HostGen.V17), HarmonyPatch]
    public static class G392
    {
        public static ModuleState State;
        public const string ContractId = "G392.D13.1.toil-clear-actor-null.v1";

        public const string ContractDescription =
            "本模块消除点名的成本\n" +
            "Verse.AI.Toil::Clear 逐一置空 16 个成员（含 debugName 这种纯调试字段），\n" +
            "唯独漏掉 actor ⇒ 归还入 SimplePool<Toil> 的槽位继续强引用最后一个使用者的 Pawn，\n" +
            "已死/已弃 pawn 的整棵组件图被池延后回收。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  Toil::Clear 110 字节 / 46 条指令（指纹在 Validate 里断言）\n" +
            "    末两条 IL ldfld debugName / IL stfld debugName / IL ret\n" +
            "    全方法 stfld Toil::actor 命中数 = **0**（即缺陷在 1.7 仍然成立）\n" +
            "  全库字段普查（分母 90575 方法 / 355823 字段引用点）\n" +
            "    Toil::actor 的【写】只有 1 处 —— JobDriver::SetupToils IL，\n" +
            "      无分支守卫、位于 foreach 体内、在 List<Toil>::Add 之前；\n" +
            "    Toil::actor 的【读】350 处，全在 JobDriver 的 toil 闭包或 GetActor/Cleanup 错误路径。\n" +
            "  入池链唯一（调用点全库各 1）\n" +
            "    Toil.Clear ← ToilMaker.ReturnToPool IL ← JobDriver.ClearToils IL，\n" +
            "    且 ClearToils 末尾 IL 把 toils 列表清空。\n" +
            "  Toil::Cleanup（唯一在非闭包处读 actor 的方法，IL）被\n" +
            "    JobDriver::Cleanup 以 curToilIndex>=0 && curToilIndex<toils.Count 双守卫\n" +
            "    （IL blt.s / IL bge.s 均跳 ret）；列表已清空 ⇒ 守卫恒假 ⇒ 读不到池内槽位。\n" +
            "  ⇒ 归池后到下一次 SetupToils 覆写之间没有任何路径能读到 actor，置 null 只释放一条强引用。\n" +
            "改什么：Toil.Clear 的 postfix 里补一条 stfld actor（不改原方法体、不用 prefix、不用 transpiler）。\n" +
            "安全阀\n" +
            "  1. 锚点断言：Toil.Clear 必须存在、指令条数必须 == 46、\n" +
            "     且其体内 stfld Toil::debugName 恰 1 处（1.7 方法体形状指纹）。\n" +
            "     任一不符 ⇒ Validate 返回失败串 ⇒ Gate 自动 Block 本模块，绝不安装。\n" +
            "  2. **负对照**：Toil.Clear 体内 stfld Toil::actor 必须**恰为 0**。\n" +
            "     这一条证明判据读的是「缺陷本身」而不是碰巧相似的形状；\n" +
            "     若将来游戏版本自己把 actor 加进 Clear，本模块会 Block（届时本条已无成本可消）。\n" +
            "  3. 门未开（Gate.CanUse 假）或 __instance 为 null ⇒ 直接返回，一个字节都不写。\n" +
            "  4. actor 本来就是 null（首次入池等）⇒ 不写、不计数。\n" +
            "  5. 本模块**只置空一个字段**，不新增任何分配、不缓存任何跨 tick 状态、不改任何其他字段；\n" +
            "     原版 Toil.Clear 的 16 个成员处置逐字保留。";

        // ── 计数 ──────────────────────────────────────────────────────────────
        private static int released, sawNull, faults;

        public static MethodBase Target;
        private static FieldInfo FActor, FDebugName;
        private const int ExpectedInstr = 46;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针槽位：Slot=manifest 行号(97)；计数点见 Postfix(Toil.Clear)：Entered=入口 / Fallback=Gate 未启用不写 / Hit=actor 置空(released++) / Miss=实例为空或 actor 本已 null(sawNull++)；异常不计。
        private const int Slot = 96;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(Toil), "Clear", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言 + 自带负对照，且**不依赖 Targets() 已跑过** ────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G392要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G392宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内（本模块锚点只对 1.7 取证）";

            MethodBase self = AccessTools.Method(typeof(Toil), "Clear", new Type[0]);
            if (self == null) return "G392原Verse.AI.Toil.Clear()缺失（补丁目标不存在）";
            Target = self;
            // ⚠ MethodBase 上没有 ReturnType（那是 MethodInfo 的成员）⇒ 必须先判型再取
            MethodInfo selfMi = self as MethodInfo;
            if (selfMi == null || selfMi.ReturnType != typeof(void))
                return "G392原Toil.Clear()不是无参 void 实例方法（签名漂移）";

            FActor = AccessTools.Field(typeof(Toil), "actor");
            if (FActor == null) return "G392原Verse.AI.Toil.actor 字段缺失（判据失效）";
            if (FActor.FieldType != typeof(Pawn))
                return "G392原Toil.actor 字段类型=" + FActor.FieldType + "，要求Verse.Pawn";
            FDebugName = AccessTools.Field(typeof(Toil), "debugName");
            if (FDebugName == null) return "G392原Verse.AI.Toil.debugName 字段缺失（1.7 形状指纹失效）";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G392原Toil.Clear IL 解码失败：" + why;

            // 指纹：1.7 实测 46 条（解码器本身另经自校准验证）
            if (body.Count != ExpectedInstr)
                return "G392原Toil.Clear 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 46；不符说明方法体已变，须重新取证）";

            // 锚点：debugName 恰清 1 次 —— 这是 1.7 方法体形状的指纹
            int nDebug = CountStfld(body, FDebugName);
            if (nDebug != 1)
                return "G392原Toil.Clear 内 stfld debugName 命中数=" + nDebug + "，要求1（1.7 方法体形状指纹）";

            // ★负对照：actor 恰清 0 次 —— 证明「缺陷此刻仍在」且判据读的是 actor 本身
            int nActor = CountStfld(body, FActor);
            if (nActor != 0)
                return "G392负对照失败：Toil.Clear 内 stfld actor 命中数=" + nActor +
                       "，要求0（若非0，原版已自行清 actor，本条已无成本可消，本模块应停用）";

            return null;
        }

        // ── Postfix：设计优先序①（postfix 附加写，不 prefix 改写、不 transpiler）──
        [HarmonyPostfix]
        public static void Postfix(Toil __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (__instance.actor != null) { __instance.actor = null; released++; if (meter) ModuleProbe.Hit(Slot); }
                else { sawNull++; if (meter) ModuleProbe.Miss(Slot); }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G392.置空actor/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            released = sawNull = faults = 0;
        }

        public static string Report()
        {
            return "G392 释放actor引用=" + released + "｜本已为null=" + sawNull + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G392 释放actor引用=" + released + "｜本已为null=" + sawNull + "｜判据故障=" + faults;
        }

        
        internal sealed class Ins
        {
            public OpCode opcode;
            public object operand;
        }

        private static int CountStfld(List<Ins> body, FieldInfo want)
        {
            int n = 0;
            foreach (Ins c in body)
            {
                FieldInfo f = c.operand as FieldInfo;
                if (c.opcode == OpCodes.Stfld && f != null && f == want) n++;
            }
            return n;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        private static readonly int[] StepTable = BuildStep();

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
            
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G392", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G392", e); }
            List<Ins> list = new List<Ins>();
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
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins();
                ci.opcode = standaloneLdc ? (key == 0x1F ? OpCodes.Ldc_I4_S : OpCodes.Ldc_I4) : oc;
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
