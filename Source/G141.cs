using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // 挂载点：Verse.Pawn::NotifyLordOfClamor(Thing, ClamorDef)（public 实例 void，1.7 上整方法只有 10 条指令）
    // 锚点：**整段方法体 10 条指令的逐指令形状**，必须逐字命中且全方法只有这 10 条。
    // 成员操作数一律 Resolve 成真实对象后按「声明类型全名 + 方法名 + 参数签名」比，绝不比 MetadataToken。
    [LeanModule("G141", "Clamor 告警的 lord 转移扫描同 tick 去重", 2, HostGen.V17), HarmonyPatch]
    public static class G141
    {
        public static ModuleState State;
        private const int Slot = 77;
        public const string ContractId = "G141.D2.6.clamor-lord-notify-dedupe.v1";
        public const string ContractDescription =
            "本模块消除的这部分成本中的两段：Pawn.NotifyLordOfClamor 与 " +
            "Lord.CheckTransitionOnSignal 的**扇出**。⚠ 诚实边界：本条共 5 条点名（Pawn.HearClamor、GenClamor.DoClamor、" +
            "RegionTraverser.BreadthFirstTraverse、Pawn.NotifyLordOfClamor、Lord.CheckTransitionOnSignal），" +
            "本模块只覆盖其中 2 条（后两条），**HearClamor 的逐听者 Hearing 容量计算与 DoClamor 的 15 区 BFS 未被触及**，" +
            "故在模块记录上记「已关闭」（关闭理由 D），不得记已修复。\n【关闭理由 D · 行为差异面】（以下三条同时成立）\n  ① 未被消除的那部分成本，指名到方法/字段：Verse.GenClamor::DoClamor 内的\n     Verse.RegionTraverser::BreadthFirstTraverse（源点半径 7-18 格、区域上限 15 区、遍历回调恒 return false）\n     这段 BFS，以及 Verse.Pawn::HearClamor 对每听者调的 health.capacities.GetLevel(Hearing)（容量计算非平凡）\n     —— 本模块只挂 Pawn.NotifyLordOfClamor 一个挂载点，这两段未被触及（模块记录【策略】列：只做同 tick lord 告警去重，\n     覆盖 2/5 条点名）。\n  ② 消除它只能缩小听者集合或跳过容量计算。可观察量 = **Verse.Pawn 的 lastDisturbanceTick 字段写入**\n     与「被唤醒 / 睡眠 job 被打断」的次数。触发条件 = 一次 Movement clamor（人型每移动 12 格发一次）\n     ⇒ 听者集合缩小后，原本够格听到该 Clamor 的 pawn 不再被通知 ⇒ 这些 pawn 的 lastDisturbanceTick\n     不再被写、睡眠 job 不再被打断（取值范围：从「该次 Clamor 的全部合格听者」缩到更少）。\n  ③ 不可接受的依据（玩家可见后果，不是「性能会退化」）：听不到 Clamor 的殖民者不会被噪音唤醒、\n     不会因此中断当前工作、也不会记录 lastDisturbanceTick ⇒ 玩家看到的是「夜里太安静，殖民者睡过头/照常开工」；\n     打扰链不触发是玩法结果改变。\n" +
            "改什么：1.7 IL 实读（逐指令反汇编）：Pawn.NotifyLordOfClamor 全长 13 字节 10 条指令 —— " +
            "「GetLord → 空则返回 → 否则 Lord.Notify_Clamor(source, type)」；Notify_Clamor 41 字节，" +
            "在栈上就地构造一个 TriggerSignal{type=Clamor, thing=source} 交给 Lord.CheckTransitionOnSignal；" +
            "后者 73 字节，逐条遍历 graph.transitions，每条先 sources.Contains(curLordToil) 再 Transition.CheckSignal(signal)，" +
            "命中即返回 true。⇒ 同一发弹着被同队 N 个 pawn 听到时，同一个 lord 会被迫做 N 遍全 transitions 扫描。\n" +
            "本模块把同一游戏 tick 内、**同一个 lord + 同一个 curLordToil + 同一个 source + 同一个 ClamorDef** 的重复通知折叠成一次。\n" +
            "为什么这样折叠不改变结果：被折叠掉的那几次调用携带的 TriggerSignal **逐字段完全相同**（type/thing 都取自同一个参数，" +
            "不含听者），而 CheckTransitionOnSignal 读到的 lord 状态（graph/transitions/curLordToil）在两次调用之间若发生了变化，" +
            "curLordToil 的引用就会变 —— 本模块把 curLordToil 的引用写进去重键，变了就立刻放行。\n" +
            "代价：一 tick 内同一个 lord 若因**其它**路径再次收到同 source 同类型的噪声（例如两次独立同源弹着恰好同 tick 落地），" +
            "第二次的通知会被折叠，lord 的转移判定推迟到下一次该信号到达。影响上限 = 1 tick。\n" +
            "R4 核对：本模块的键含**当前游戏 tick**，是「同一 tick 内去重」而不是「绝对 tick 窗口」，" +
            "与 1.7 实测的 15 tick pawn 重试节奏完全解耦（不存在窗口被节奏穿透的问题：节拍再慢也不会让同一 tick 内的 N 次调用变成 N-1 次以外的形态）。\n" +
            "安全阀：每个 lord 每 tick 最多记 MaxPerLordSignal=16 条不同信号；超过上限后本模块**只放行不再去重**（成本复现）。" +
            "表容量上限 CapLords=8192，达到即整表清空。GetLord 读不到、curLordToil 字段解析不到、TickManager 取不到或任何异常，" +
            "一律立即放行原版并自我 Block。\n" +
            "锚点门上限：方法体形状必须逐字命中 1 次且全方法只有 10 条指令；任一不成立即自我 Block 并原样放行（fail-closed），成本复现。\n";

        private const int MaxPerLordSignal = 16;
        private const int CapLords = 8192;

        private struct Rec
        {
            public int Tick;
            public LordToil Toil;
            public Thing Source;
            public ClamorDef Type;
        }

        private static readonly Dictionary<Lord, List<Rec>> Table = new Dictionary<Lord, List<Rec>>();

        private static MethodBase Target;
        private static FieldInfo FCurLordToil;
        private static MethodBase MGetLord, MNotifyClamor;

        private static long calls, skips, passes, clears, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(Pawn), "NotifyLordOfClamor",
                new[] { typeof(Thing), typeof(ClamorDef) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(Lord), "Notify_Clamor", new[] { typeof(Thing), typeof(ClamorDef) }),
                AccessTools.Method(typeof(Lord), "CheckTransitionOnSignal", new[] { typeof(TriggerSignal) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G141要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G141宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // ★ Validate 必须自己能解析挂载点：真程序集自证脚本直接调 Validate()，此时 Targets() 尚未跑过。
            if (Target == null)
                Target = AccessTools.Method(typeof(Pawn), "NotifyLordOfClamor",
                    new[] { typeof(Thing), typeof(ClamorDef) });
            if (Target == null) return "G141原Verse.Pawn.NotifyLordOfClamor(Thing,ClamorDef)签名缺失";

            FCurLordToil = AccessTools.Field(typeof(Lord), "curLordToil");
            if (FCurLordToil == null) return "G141原Verse.AI.Group.Lord.curLordToil字段缺失（去重键的一半）";
            MGetLord = AccessTools.Method(typeof(LordUtility), "GetLord", new[] { typeof(Pawn) });
            if (MGetLord == null) return "G141原LordUtility.GetLord(Pawn)签名缺失";
            MNotifyClamor = AccessTools.Method(typeof(Lord), "Notify_Clamor", new[] { typeof(Thing), typeof(ClamorDef) });
            if (MNotifyClamor == null) return "G141原Lord.Notify_Clamor(Thing,ClamorDef)签名缺失";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(Target, out body, out why)) return "G141原NotifyLordOfClamor IL 解码失败：" + why;
            // 本挂载点的去重键依赖「NotifyLordOfClamor 只做 GetLord + Notify_Clamor 这一件事」——
            // 方法体多一条指令就意味着它还带了别的副作用，去重就不再等价。
            if (body.Count != 10) return "G141原NotifyLordOfClamor指令数=" + body.Count + "，要求10（方法体形状已变，拒绝去重）";

            int hits, firstAt;
            CountShape(body, out hits, out firstAt);
            if (hits != 1) return "G141原NotifyLordOfClamor方法体形状命中数=" + hits + "，要求1";
            int nGetLord = CountMemberCall(body, MGetLord);
            if (nGetLord != 1) return "G141原NotifyLordOfClamor的LordUtility.GetLord调用数=" + nGetLord + "，要求1";
            int nNotify = CountMemberCall(body, MNotifyClamor);
            if (nNotify != 1) return "G141原NotifyLordOfClamor的Lord.Notify_Clamor调用数=" + nNotify + "，要求1";
            return null;
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Pawn __instance, Thing source, ClamorDef type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Lord lord = LordUtility.GetLord(__instance);
                if (lord == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }                      // 无 lord ⇒ 原版也是直接返回
                int tick = Find.TickManager.TicksGame;
                LordToil toil = (LordToil)FCurLordToil.GetValue(lord);

                List<Rec> recs;
                if (!Table.TryGetValue(lord, out recs) || recs == null || recs.Count == 0
                    || recs[0].Tick != tick)
                {
                    if (Table.Count >= CapLords) { Table.Clear(); clears++; }
                    recs = new List<Rec>(4);
                    Table[lord] = recs;
                }
                if (recs.Count >= MaxPerLordSignal) { if (meter) ModuleProbe.Miss(Slot); return true; }     // 达上限 ⇒ 只放行，不再去重
                for (int i = 0; i < recs.Count; i++)
                {
                    Rec r = recs[i];
                    if (r.Toil != toil || r.Source != source || r.Type != type) continue;
                    skips++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                   // 同一 tick / 同一 lord / 同一 curLordToil / 同一信号 ⇒ 折叠
                }
                recs.Add(new Rec { Tick = tick, Toil = toil, Source = source, Type = type });
                passes++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G141.去重门/" + Gate.Desc(e));
                return true;   // fail-open
            }
        }

        public static void Clear() { Table.Clear(); calls = skips = passes = clears = faults = 0; }

        public static string Report()
        {
            return "G141 调用=" + calls + "｜折叠=" + skips + "｜放行=" + passes + "｜清表=" + clears + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G141 调用=" + calls + "｜折叠=" + skips + "｜放行=" + passes +
                "｜清表=" + clears + "｜故障=" + faults + "｜每lord上限=" + MaxPerLordSignal;
        }

        // ── IL 走步器（沿用 G10/G110 约定：按指令边界解码，禁止滑窗盲扫字节）──────────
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

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G141", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G141", e); }
            List<CodeInstruction> list = new List<CodeInstruction>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int b = il[i];
                OpCode oc;
                if (b == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)b, out one)) { err = "未知单字节操作码 0x" + b.ToString("X2") + " @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : b];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                CodeInstruction ci = new CodeInstruction(oc);
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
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

        
        private static readonly OpCode[] ShapeOps =
        {
            OpCodes.Ldarg_0, OpCodes.Call, OpCodes.Dup, OpCodes.Brtrue_S, OpCodes.Pop, OpCodes.Ret,
            OpCodes.Ldarg_1, OpCodes.Ldarg_2, OpCodes.Call, OpCodes.Ret
        };
        private static readonly int[] ShapeOperand = { -1, 0, -1, -1, -1, -1, -1, -1, 1, -1 };

        private static void CountShape(List<CodeInstruction> body, out int hits, out int firstAt)
        {
            hits = 0; firstAt = -1;
            int span = ShapeOps.Length;
            if (body == null) return;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (firstAt < 0) firstAt = i;
            }
        }

        private static bool ShapeMatches(List<CodeInstruction> body, int at, int shapeIndex)
        {
            CodeInstruction c = body[at + shapeIndex];
            if (c.opcode != ShapeOps[shapeIndex]) return false;
            int slot = ShapeOperand[shapeIndex];
            if (slot < 0) return true;
            return slot == 0
                ? SameMethod(c.operand, "Verse.AI.Group.LordUtility", "GetLord", "Verse.Pawn")
                : SameMethod(c.operand, "Verse.AI.Group.Lord", "Notify_Clamor", "Verse.Thing", "Verse.ClamorDef");
        }

        private static bool SameMethod(object got, string declaringFullName, string methodName, params string[] paramFullNames)
        {
            MethodBase mb = got as MethodBase;
            if (mb == null) return false;
            if (mb.Name != methodName) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != declaringFullName) return false;
            ParameterInfo[] ps = mb.GetParameters();
            if (ps.Length != paramFullNames.Length) return false;
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].ParameterType.FullName != paramFullNames[i]) return false;
            return true;
        }

        private static int CountMemberCall(List<CodeInstruction> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            string[] pnames = new string[want.GetParameters().Length];
            ParameterInfo[] wp = want.GetParameters();
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }
    }
}
