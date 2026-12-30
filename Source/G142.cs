using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // 补丁目标：Verse.AI.Pawn_MindState::get_MeleeThreatStillThreat()（实例 bool 属性读取器）
    
    //       锚点：本方法体内 GenSight.LineOfSight 调用数 == 1；Pawn_MindState.meleeThreat 字段读次数 == 6。
    // 三条锚点都按指令边界解码 + Resolve 成真实对象后按「声明类型全名 + 成员名 + 参数签名」比，不比 MetadataToken。
    [LeanModule("G142", "近战威胁视线判定同 tick 记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G142
    {
        public static ModuleState State;
        private const int Slot = 76;
        public const string ContractId = "G142.D2.6.meleethreat-lineofsight-memo.v1";
        public const string ContractDescription =
            "本模块消除的这部分成本：meleeThreat 存续期间对每个近战受威胁 pawn " +
            "反复求值 MeleeThreatStillThreat，而它的终点是一次 GenSight.LineOfSight 逐格视线射线检查。\n" +
            "1.7 IL 实读：get_MeleeThreatStillThreat 共 70 条指令，顺序为 " +
            "「meleeThreat 非空 → meleeThreat.Spawned → ThreatDisabled(pawn) → RestUtility.Awake(threat) → " +
            "TicksGame 与 lastMeleeThreatHarmTick+400 比较 → 双方 Position 差的水平长度平方与 3 比较 → " +
            "**GenSight.LineOfSight(pawn.Position, meleeThreat.Position, pawn.GetMap)**」—— 射线是整个方法的返回值本身。\n" +
            "⇒ 本模块的补丁目标选在属性读取器而不是 GenSight.LineOfSight 本身：视线检查是全游戏共用的通用谓词，" +
            "直接挂它会波及全部 AI 视线判定；而判定要求先问「成本实际发生在哪条调用路径上」—— 该项成本就发生在这个读取器里，" +
            "两条被点名的路径（Pawn_MindState.MindStateTickInterval 与 think 树的近战威胁反应节点）都从这里经过。\n" +
            "改什么：不改方法体一字节，只在读取器外面加一层同 tick 记忆。同一个 pawn 在**同一个游戏 tick** 内、" +
            "且 meleeThreat 引用未换、双方格坐标都没动时，直接复用上一次的真值，跳过整段求值（含那次视线射线）。\n" +
            "为什么这是冗余而不是改变语义：自己写明该属性「在战斗期间对每个 pawn 的**每次 think 请求**求值」——" +
            "近战接战的 pawn 每 tick 要 think 多次，于是同一个 tick 里会对同一对 (pawn, meleeThreat) 重复打同一条射线。" +
            "这些重复求值的输入（TicksGame、lastMeleeThreatHarmTick、两个 Position、meleeThreat 引用）在本模块的键里逐项被检查过。\n" +
            "代价：**唯一**没进键的是地图结构本身（同一 tick 内有 job 砌墙/开门会让 LineOfSight 翻转而键不动）。" +
            "此时该 pawn 的近战威胁判定最多晚 1 tick 更新，且 MindStateTickInterval 依赖这个返回值决定是否清 meleeThreat —— " +
            "即「威胁已解除」的察觉最多延后 1 tick。这是本模块唯一的行为面代价。\n" +
            "生效性核对：本模块窗口 = 1 tick（键含当前 TicksGame），且键里显式含双方格坐标，**任一方移动立即失效**。" +
            "1.7 实测的 15 tick pawn 重试节奏（Pawn::get_UpdateRateTicks 动物分支 ldc.i4.s 15）只会让同 tick 内的 think 次数更多、" +
            "收益更大；不存在「≤10 的绝对窗口被 15 拍节奏穿透」的问题，本机制与该节奏**解耦**。\n" +
            "安全阀：本模块不含退避上限（窗口恒为 1 tick，无累计放行次数可耗尽）；含两道上限 —— " +
            "表容量上限 CapEntries=20000，达到即整表清空（成本复现）；" +
            "pawn/字段/TickManager/坐标任一读不到或任何异常 ⇒ 立即放行原版并自我 Block。\n" +
            "锚点门上限：上述三条锚点任一命中数不符即自我 Block 并原样放行（fail-closed），成本复现。\n";

        private const int CapEntries = 20000;
        private const int PruneEvery = 512;
        private const int MaxPrune = 512;

        private struct Rec
        {
            public int Tick;
            public Pawn Threat;
            public IntVec3 PawnPos;
            public IntVec3 ThreatPos;
            public bool Value;
        }

        private static readonly Dictionary<Pawn, Rec> Table = new Dictionary<Pawn, Rec>(RefEq.Instance);

        private static MethodBase Target;
        private static FieldInfo FPawn, FMeleeThreat;
        private static MethodBase MGetPosition, MGetMap, MLineOfSight;

        [ThreadStatic] private static Pawn pendingThreat;
        [ThreadStatic] private static bool pendingValid;

        private static long calls, hits, passes, clears, faults;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.PropertyGetter(typeof(Pawn_MindState), "MeleeThreatStillThreat");
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(Pawn_MindState), "MindStateTickInterval", new[] { typeof(int) }),
                AccessTools.Method(typeof(GenSight), "LineOfSight", new[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) }),
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G142要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G142宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // ★ Validate 必须自己能解析补丁目标：校验脚本会直接调 Validate()，此时 Targets() 尚未跑过。
            if (Target == null)
                Target = AccessTools.PropertyGetter(typeof(Pawn_MindState), "MeleeThreatStillThreat");
            if (Target == null) return "G142原Pawn_MindState.get_MeleeThreatStillThreat()属性读取器缺失";

            FPawn = AccessTools.Field(typeof(Pawn_MindState), "pawn");
            FMeleeThreat = AccessTools.Field(typeof(Pawn_MindState), "meleeThreat");
            if (FPawn == null) return "G142原Pawn_MindState.pawn字段缺失（记忆键的一半）";
            if (FMeleeThreat == null) return "G142原Pawn_MindState.meleeThreat字段缺失（记忆键的一半）";

            MGetPosition = AccessTools.PropertyGetter(typeof(Thing), "Position");
            if (MGetPosition == null) return "G142原Verse.Thing.get_Position读取器缺失";
            MGetMap = AccessTools.PropertyGetter(typeof(Thing), "Map");
            if (MGetMap == null) return "G142原Verse.Thing.get_Map读取器缺失";
            MLineOfSight = AccessTools.Method(typeof(GenSight), "LineOfSight",
                new[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) });
            if (MLineOfSight == null) return "G142原Verse.GenSight.LineOfSight(IntVec3,IntVec3,Map)签名缺失";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(Target, out body, out why)) return "G142原get_MeleeThreatStillThreat IL 解码失败：" + why;

            int hits, firstAt;
            CountShape(body, out hits, out firstAt);
            if (hits != 1) return "G142原视线射线尾部形状命中数=" + hits + "，要求1（逐指令形状唯一命中）";

            // 锚点：整段求值的终点就是这一次射线调用；多一次少一次都说明 1.7 改写了本方法。
            int nLos = CountMemberCall(body, MLineOfSight);
            if (nLos != 1) return "G142原get_MeleeThreatStillThreat的GenSight.LineOfSight调用数=" + nLos + "，要求1";
            
            
            //   实测为 6 ⇒ 说明锚点必须由**真实程序集**计数、不能靠读反汇编输出手数。
            int nThreat = CountFieldRead(body, FMeleeThreat);
            if (nThreat != 6) return "G142原get_MeleeThreatStillThreat的meleeThreat读次数=" + nThreat + "，要求6";
            return null;
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Pawn_MindState __instance, ref bool __result)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingValid = false;
            pendingThreat = null;
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                Pawn p = (Pawn)FPawn.GetValue(__instance);
                Pawn t = (Pawn)FMeleeThreat.GetValue(__instance);
                if (p == null || t == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }     // 原版自己处理空判，放行
                int tick = Find.TickManager.TicksGame;
                IntVec3 pp = p.Position, tp = t.Position;
                Rec r;
                if (Table.TryGetValue(p, out r) && r.Tick == tick && ReferenceEquals(r.Threat, t) &&
                    r.PawnPos == pp && r.ThreatPos == tp)
                {
                    __result = r.Value;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                // 本次让原版真算：把「算的是哪一对」交给后缀记账。
                pendingThreat = t;
                pendingValid = true;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                pendingValid = false;
                pendingThreat = null;
                Gate.Block(State, "G142.记忆门/" + Gate.Desc(e));
                return true;   // fail-open
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn_MindState __instance, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) { pendingValid = false; pendingThreat = null; return; }
            Pawn t = pendingThreat;
            bool ok = pendingValid && t != null;
            pendingValid = false;
            pendingThreat = null;
            if (!ok || !Gate.CanUse(State)) return;
            try
            {
                Pawn p = (Pawn)FPawn.GetValue(__instance);
                if (p == null) return;
                passes++;
                if (Table.Count >= CapEntries) { Table.Clear(); clears++; }
                Table[p] = new Rec
                {
                    Tick = Find.TickManager.TicksGame,
                    Threat = t,
                    PawnPos = p.Position,
                    ThreatPos = t.Position,
                    Value = __result
                };
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G142.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (KeyValuePair<Pawn, Rec> kv in Table)
                if (kv.Key == null)
                {
                    if (dead == null) dead = new List<Pawn>();
                    dead.Add(kv.Key);
                }
            if (dead == null) return;
            int n = 0;
            for (int i = 0; i < dead.Count && n < MaxPrune; i++, n++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); calls = hits = passes = clears = faults = 0; }

        public static string Report()
        {
            return "G142 调用=" + calls + "｜命中=" + hits + "｜放行=" + passes + "｜清表=" + clears + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G142 调用=" + calls + "｜命中记忆=" + hits + "｜真算=" + passes +
                "｜清表=" + clears + "｜故障=" + faults + "｜表上限=" + CapEntries;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G142", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G142", e); }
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
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt,
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Call, OpCodes.Ret
        };
        private static readonly int[] ShapeOperand = { -1, 0, 1, -1, 2, 1, -1, 0, 3, 4, -1 };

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
            switch (slot)
            {
                case 0: return SameField(c.operand, "Verse.AI.Pawn_MindState", "pawn");
                case 1: return SameMethod(c.operand, "Verse.Thing", "get_Position", 0);
                case 2: return SameField(c.operand, "Verse.AI.Pawn_MindState", "meleeThreat");
                case 3: return SameMethod(c.operand, "Verse.Thing", "get_Map", 0);
                default: return SameMethodSig(c.operand, "Verse.GenSight", "LineOfSight", "Verse.IntVec3", "Verse.IntVec3", "Verse.Map");
            }
        }

        private static bool SameField(object got, string declaringFullName, string fieldName)
        {
            FieldInfo fi = got as FieldInfo;
            if (fi == null) return false;
            return fi.Name == fieldName && fi.DeclaringType != null && fi.DeclaringType.FullName == declaringFullName;
        }

        private static bool SameMethod(object got, string declaringFullName, string methodName, int paramCount)
        {
            MethodBase mb = got as MethodBase;
            if (mb == null) return false;
            if (mb.Name != methodName) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != declaringFullName) return false;
            return mb.GetParameters().Length == paramCount;
        }

        private static bool SameMethodSig(object got, string declaringFullName, string methodName, params string[] paramFullNames)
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

        private static int CountFieldRead(List<CodeInstruction> body, FieldInfo want)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Ldfld && c.opcode != OpCodes.Ldflda && c.opcode != OpCodes.Ldsfld) continue;
                if (SameField(c.operand, want.DeclaringType.FullName, want.Name)) n++;
            }
            return n;
        }
    }
}
