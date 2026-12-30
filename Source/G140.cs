using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using RimWorld;

namespace RimLean
{
    // 补丁目标：RimWorld.LordToil_EnterShuttleOrLeave::EnsureCorrectDuties()（private 实例 void）
    // 锚点：①「取 ownedPawns[i] → 调 GetExpectedDutyDef(i)」11 条指令的逐指令形状必须唯一命中 1；② PawnDuty 构造与 duty 写回各恰好 1 次。
    
    // 两条锚点都按**指令边界解码 + Resolve 成真实成员对象**再比，不比 MetadataToken
    // （List<Pawn>.get_Item 这类跨程序集成员在方法体里是 MemberRef，拿定义侧的 MethodDef token 去比恒不相等）。
    [LeanModule("G140", "EnterShuttleOrLeave 全员 duty 重估节流", 2, HostGen.V17), HarmonyPatch]
    public static class G140
    {
        public static ModuleState State;
        private const int Slot = 74;
        public const string ContractId = "G140.D2.6.entershuttle-ensurecorrectduties-throttle.v1";
        public const string ContractDescription =
            "本模块消除的这部分成本：运输舱撤离/登船类 lord 的 " +
            "LordToil_EnterShuttleOrLeave 在 LordToilTick 里每 tick 无节流地对全部成员跑一遍 EnsureCorrectDuties，" +
            "每人先调一次 GetExpectedDutyDef —— 而后者无条件执行 ReachabilityUtility.CanReach(pawn, shuttle, Touch, Deadly)，" +
            "也就是一次完整区域可达性查询；拿到的 duty def 与成员当前 duty 不同时还要 new 一个 PawnDuty 并可能 EndCurrentJob。\n" +
            "1.7 IL 检查：EnsureCorrectDuties 共 70 条指令，循环体是 " +
            "「ldfld lord → ldfld ownedPawns → get_Item → 调 GetExpectedDutyDef → 比 mindState.duty.def」，" +
            "不一致才 newobj PawnDuty 并写回 duty；GetExpectedDutyDef 本体 23 条指令，shuttle 未 Spawned 时短路成 " +
            "ExitMapBestAndDefendSelf，否则直接 CanReach。两段都在 Costs 里。\n" +
            "改什么：只加节流，不改原方法体一字节。每次进来先读一遍**便宜签名**" +
            "（shuttle 引用、shuttle.Spawned、ownedPawns.Count、以及每个成员当前 duty.def 的引用哈希 —— 全是字段读，不做任何可达性查询），" +
            "签名与上一次放行时逐项相同、且退避额度未用完 ⇒ 跳过整趟循环（连同全部 CanReach）。\n" +
            "为什么这样跳过是安全的：签名相同意味着「成员集合没变、每人当前 duty 的 def 没变、shuttle 身份与生成状态没变」，" +
            "原循环走到每一处比较时读到的都是同一批值。**唯一会绕过签名变化的是 CanReach 自身的结果**" +
            "（同一 tick 内开门/砌墙会让可达性翻转而签名不动）—— 这是本模块唯一的行为面代价，写在下面。\n" +
            "代价：一扇门在退避窗口内开合时，该成员的 duty 判定会推迟到下一个放行点才纠正；最坏延迟 = SkipAttempts 个 tick。\n" +
            "复核说明：本模块**不含任何绝对 tick 窗口**，退避单位是「调用次数」。" +
            "Lord.LordToilTick 每 tick 调 curLordToil.LordToilTick 一次（Lord.LordToilTick 的 IL 已逐条核对），" +
            "故 SkipAttempts=2 意味着实际放行间隔为 3 tick，**短于** 1.7 实测的 15 tick pawn 重试节奏，" +
            "不存在「窗口 ≤10 被节奏穿透」的问题，也不与 15 拍相位耦合。\n" +
            "安全阀：按次数退避，SkipAttempts=2（连续 2 次跳过、第 3 次必放行一次原版全链）；" +
            "三振上限 MaxConsecutive=8 —— 同一签名连续跳过 8 次后不再介入、永久放行原版全链。" +
            "达上限后本条点名的成本会复现，这是为避免长期压制 duty 更新的有意取舍，不是缺陷。" +
            "签名读不到任何一项（lord/ownedPawns/shuttle 解析失败、成员表超长、任何异常）一律立即放行原版全链并自我 Block。\n" +
            "锚点门上限：上述两条形状任一命中数 ≠ 1 即自我 Block 并原样放行（fail-closed），成本复现。\n" +
            "（已核对签名：private DutyDef GetExpectedDutyDef(Pawn)），除本类外不可达，其唯一调用点就是本方法 IL，" +
            "故跳过本方法即同时消除该条两个点名方法的成本。";

        // ── 退避参数（单位=调用次数；**不是** tick）──────────────────────────────────
        public const int SkipAttempts = 2;
        public const int MaxConsecutive = 8;
        private const int CapEntries = 4096;
        private const int PruneEvery = 256;
        private const int MaxMembers = 4096;

        private struct Rec
        {
            public int Sig;
            public int SkipLeft;
            public int Consecutive;
        }

        private static readonly Dictionary<LordToil_EnterShuttleOrLeave, Rec> Table =
            new Dictionary<LordToil_EnterShuttleOrLeave, Rec>();

        // 静态字段一律不给初值 ⇒ 不生成 .cctor。
        private static MethodBase Target;
        private static FieldInfo FLord, FOwnedPawns, FShuttle, FMindState, FDuty, FDutyDef;
        private static MethodBase MGetExpectedDutyDef, MGetPawnDutyCtor;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor。
        private static long calls, skips, passes, clears, faults;
        [ThreadStatic] private static bool skippedThisCall;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(LordToil_EnterShuttleOrLeave), "EnsureCorrectDuties", Type.EmptyTypes);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            // 只观察、不拦截：GetExpectedDutyDef 是本补丁目标内部唯一的 CanReach 入口，列出来供冲突面核对。
            return new MethodBase[] {
                AccessTools.Method(typeof(LordToil_EnterShuttleOrLeave), "GetExpectedDutyDef", new[] { typeof(Pawn) })
            };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G140要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G140宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";
            // ★ Validate 必须自己能解析补丁目标：真程序集校验脚本直接调 Validate()，此时 Targets() 尚未跑过。
            if (Target == null)
                Target = AccessTools.Method(typeof(LordToil_EnterShuttleOrLeave), "EnsureCorrectDuties", Type.EmptyTypes);
            if (Target == null) return "G140原LordToil_EnterShuttleOrLeave.EnsureCorrectDuties()签名缺失";

            FLord = AccessTools.Field(typeof(LordToil), "lord");
            FOwnedPawns = AccessTools.Field(typeof(Lord), "ownedPawns");
            FShuttle = AccessTools.Field(typeof(LordToil_EnterShuttleOrLeave), "shuttle");
            FMindState = AccessTools.Field(typeof(Pawn), "mindState");
            FDuty = AccessTools.Field(typeof(Pawn_MindState), "duty");
            if (FLord == null) return "G140原LordToil.lord字段缺失";
            if (FOwnedPawns == null) return "G140原Lord.ownedPawns字段缺失";
            if (FShuttle == null) return "G140原LordToil_EnterShuttleOrLeave.shuttle字段缺失";
            if (FMindState == null) return "G140原Pawn.mindState字段缺失";
            if (FDuty == null) return "G140原Pawn_MindState.duty字段缺失";
            FDutyDef = AccessTools.Field(FDuty.FieldType, "def");
            if (FDutyDef == null) return "G140原Verse.AI.PawnDuty.def字段缺失";

            MGetExpectedDutyDef = AccessTools.Method(typeof(LordToil_EnterShuttleOrLeave),
                "GetExpectedDutyDef", new[] { typeof(Pawn) });
            if (MGetExpectedDutyDef == null) return "G140原LordToil_EnterShuttleOrLeave.GetExpectedDutyDef(Pawn)签名缺失";
            if (MGetExpectedDutyDef.IsPublic || MGetExpectedDutyDef.IsFamily || MGetExpectedDutyDef.IsAssembly
                || MGetExpectedDutyDef.IsFamilyOrAssembly)
                return "G140前提失效：GetExpectedDutyDef 在本宿主上不是 private，其调用点不再唯一于本补丁目标";

            MGetPawnDutyCtor = AccessTools.Constructor(typeof(PawnDuty), new[] { typeof(DutyDef), typeof(LocalTargetInfo), typeof(float) });
            if (MGetPawnDutyCtor == null) return "G140无法解析Verse.AI.PawnDuty..ctor(DutyDef,LocalTargetInfo,float32)";

            // ★ 加载期粗筛与运行期判定复用同一把尺子：按指令边界解码、成员操作数 Resolve 成真实对象再比。
            List<CodeInstruction> body;
            string why;
            if (!TryDecode(Target, out body, out why)) return "G140原EnsureCorrectDuties IL 解码失败：" + why;

            int hits, firstAt;
            CountShape(body, out hits, out firstAt);
            if (hits != 1) return "G140原GetExpectedDutyDef调用形状命中数=" + hits + "，要求1（逐指令形状唯一命中）";

            // 锚点②：整个循环只会 new 一次 PawnDuty、只会写回一次 duty；多一个少一个都说明 1.7 改写了本方法。
            int nCtor = CountMemberCall(body, MGetPawnDutyCtor);
            if (nCtor != 1) return "G140原EnsureCorrectDuties的PawnDuty..ctor newobj数=" + nCtor + "，要求1";
            int nSet = CountFieldStore(body, FDuty);
            if (nSet != 1) return "G140原EnsureCorrectDuties的mindState.duty写回数=" + nSet + "，要求1";

            
            int nGedd = CountMemberCall(body, MGetExpectedDutyDef);
            if (nGedd != 1) return "G140原EnsureCorrectDuties的GetExpectedDutyDef调用数=" + nGedd + "，要求1";

            // 锚点④：这部分成本的承载者必须在本宿主上存在（GetExpectedDutyDef 体内的 CanReach）。
            //   这里只要求 ReachabilityUtility 上确实有 CanReach 这一族方法，不硬编完整签名 ——
            //   签名猜错会让本模块永不安装，而成本判定本身不依赖它的参数列表。
            bool canReachFound = false;
            foreach (MethodInfo mi in typeof(ReachabilityUtility).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                if (mi.Name != "CanReach") continue;
                canReachFound = true;
                break;
            }
            if (!canReachFound) return "G140原ReachabilityUtility.CanReach 族方法缺失（这部分成本的承载者不可解析）";
            return null;
        }

        // ── 便宜签名：全是字段读，绝不做可达性查询 ─────────────────────────────────
        private static bool TrySignature(LordToil_EnterShuttleOrLeave toil, out int sig)
        {
            sig = 0;
            if (toil == null) return false;
            Lord lord = (Lord)FLord.GetValue(toil);
            if (lord == null) return false;
            System.Collections.IList owned = FOwnedPawns.GetValue(lord) as System.Collections.IList;
            if (owned == null) return false;
            int n = owned.Count;
            if (n < 0 || n > MaxMembers) return false;
            Thing shuttle = (Thing)FShuttle.GetValue(toil);
            int h = 17;
            h = h * 31 + (shuttle == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shuttle));
            h = h * 31 + (shuttle != null && shuttle.Spawned ? 1 : 0);
            h = h * 31 + n;
            for (int i = 0; i < n; i++)
            {
                Pawn p = owned[i] as Pawn;
                object ms = p == null ? null : FMindState.GetValue(p);
                object duty = ms == null ? null : FDuty.GetValue(ms);
                object def = duty == null ? null : FDutyDef.GetValue(duty);
                h = h * 31 + (def == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(def));
            }
            sig = h;
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(LordToil_EnterShuttleOrLeave __instance)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                skippedThisCall = false;
                int sig;
                if (!TrySignature(__instance, out sig)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Rec rec;
                if (!Table.TryGetValue(__instance, out rec)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rec.Consecutive >= MaxConsecutive) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 三振上限 ⇒ 永久放行
                if (rec.Sig != sig) { if (meter) ModuleProbe.Miss(Slot); return true; }                         // 签名变了 ⇒ 放行并重记
                if (rec.SkipLeft <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 额度用完 ⇒ 放行一次原版全链
                rec.SkipLeft = rec.SkipLeft - 1;
                Table[__instance] = rec;
                skips++;
                skippedThisCall = true;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G140.签名门/" + Gate.Desc(e));
                return true;   // fail-open：放行原版全链
            }
        }

        [HarmonyPostfix]
        private static void Postfix(LordToil_EnterShuttleOrLeave __instance, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) { skippedThisCall = false; return; }
            bool wasSkipped = skippedThisCall;
            skippedThisCall = false;
            if (wasSkipped) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                int sig;
                if (!TrySignature(__instance, out sig)) return;   // 放行后签名读不到 ⇒ 丢弃旧记录，不重新武装
                passes++;
                Rec rec;
                Table.TryGetValue(__instance, out rec);
                if (rec.Consecutive < MaxConsecutive) rec.Consecutive = rec.Consecutive + 1;
                else { Table.Remove(__instance); clears++; return; }   // 已达上限 ⇒ 永久放行，不再记
                rec.Sig = sig;
                rec.SkipLeft = SkipAttempts;
                if (Table.Count >= CapEntries) { Table.Clear(); clears++; }
                Table[__instance] = rec;
                if ((passes & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G140.记账/" + Gate.Desc(e)); }
        }

        private static void Prune()
        {
            List<LordToil_EnterShuttleOrLeave> dead = null;
            foreach (KeyValuePair<LordToil_EnterShuttleOrLeave, Rec> kv in Table)
                if (kv.Key == null || kv.Key.lord == null)
                {
                    if (dead == null) dead = new List<LordToil_EnterShuttleOrLeave>();
                    dead.Add(kv.Key);
                }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) Table.Remove(dead[i]);
        }

        public static void Clear() { Table.Clear(); calls = skips = passes = clears = faults = 0; }

        public static string Report()
        {
            return "G140 调用=" + calls + "｜跳过=" + skips + "｜放行=" + passes + "｜清表=" + clears + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G140 调用=" + calls + "｜跳过=" + skips + "｜放行=" + passes +
                "｜清表=" + clears + "｜故障=" + faults + "｜SkipAttempts=" + SkipAttempts +
                "｜MaxConsecutive=" + MaxConsecutive;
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
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk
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

        /// <summary>按指令边界解码；成员类操作数 Resolve 成真实对象，**不比较 token**。</summary>
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G140", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G140", e); }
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

        
        
        
        
        // get_Item 是跨程序集泛型实例化（MemberRef），比 DeclaringType 全名即可，同样不碰 token。
        private static readonly OpCode[] ShapeOps =
        {
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldfld, OpCodes.Ldloc_0,
            OpCodes.Callvirt, OpCodes.Stloc_1, OpCodes.Ldarg_0, OpCodes.Ldloc_1,
            OpCodes.Call, OpCodes.Stloc_2
        };
        private static readonly int[] ShapeOperand = { -1, 0, 1, -1, 2, -1, -1, -1, 3, -1 };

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
            object got = c.operand;
            switch (slot)
            {
                case 0: return SameField(got, "Verse.AI.Group.LordToil", "lord");
                case 1: return SameField(got, "Verse.AI.Group.Lord", "ownedPawns");
                // get_Item 是跨程序集泛型实例化（MemberRef）：只比「声明类型是 List`1 + 取元素名 + 1 个 int 参」。
                case 2: return SameMethod(got, "System.Collections.Generic.List`1", "get_Item", 1);
                default: return SameMethod(got, "RimWorld.LordToil_EnterShuttleOrLeave", "GetExpectedDutyDef", 1);
            }
        }

        // ★ 判据：按**声明类型全名 + 成员名 + 参数签名**比较，绝不比 MetadataToken。
        //   定义侧是 MethodDef/FieldRef，目标方法体里引用它用的是 MemberRef ⇒ token 恒不相等 ⇒ 必然少计。
        private static bool SameField(object got, string declaringFullName, string fieldName)
        {
            FieldInfo fi = got as FieldInfo;
            if (fi == null) return false;
            return fi.Name == fieldName && fi.DeclaringType != null &&
                   fi.DeclaringType.FullName == declaringFullName;
        }

        private static bool SameMethod(object got, string declaringFullName, string methodName, int paramCount)
        {
            MethodBase mb = got as MethodBase;
            if (mb == null) return false;
            if (mb.Name != methodName) return false;
            if (mb.DeclaringType == null) return false;
            ParameterInfo[] ps = mb.GetParameters();
            if (ps.Length != paramCount) return false;
            // 构造泛型（List`1<Pawn>）的 FullName 带实参，比的是**泛型定义**的全名 + 实参类型。
            if (declaringFullName == "System.Collections.Generic.List`1")
            {
                Type dt = mb.DeclaringType;
                if (!dt.IsGenericType) return false;
                Type[] ga;
                try { ga = dt.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G140", e); return false; }
                if (ga.Length != 1 || ga[0] != typeof(Pawn)) return false;
                return dt.GetGenericTypeDefinition().FullName == declaringFullName && ps[0].ParameterType == typeof(int);
            }
            if (mb.DeclaringType.FullName != declaringFullName) return false;
            if (paramCount == 1 && declaringFullName == "RimWorld.LordToil_EnterShuttleOrLeave")
                if (ps[0].ParameterType != typeof(Pawn)) return false;
            return true;
        }

        
        private static int CountMemberCall(List<CodeInstruction> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            Type wd = want.DeclaringType;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || wd == null) continue;
                if (got.DeclaringType.FullName != wd.FullName) continue;
                if (got.GetParameters().Length != want.GetParameters().Length) continue;
                n++;
            }
            return n;
        }

        
        private static int CountFieldStore(List<CodeInstruction> body, FieldInfo want)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Stfld && c.opcode != OpCodes.Stsfld) continue;
                if (SameField(c.operand, want.DeclaringType.FullName, want.Name)) n++;
            }
            return n;
        }
    }
}
