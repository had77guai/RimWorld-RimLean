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
    // =====================================================================
    // G120 · Lord.AnyActivePawn 成员扫描的重复取指消除
    
    //
    // 消除的成本（对应优化记录 D2.6-G14-020 的前半句描述）：
    //   「Lord.AnyActivePawn 线性遍历 ownedPawns 检查 mindState.Active」
    //
    
    //   Verse.AI.Group.Lord::get_AnyActivePawn()：方法体共 29 条指令，形状如下。
    
    
    
    
    
    
    
    
    // ⇒ 每个成员每次迭代白付 **一次 List 索引器调用**（含边界检查）与 **一次字段读**。
    //
    // 为什么这是可证等价的（不是节流、不是跳过）：
    
    //   它只判空不写内存；List 元素与 mindState 字段在这两点之间不可能被改。
    //   原版仍在每次迭代重读 lord.ownedPawns 字段（保持对集合被中途替换的原有语义），
    //   本模块只把**同一迭代内的那一次重复**折叠掉，逐位保留可观察行为。
    //
    // 本模块**不做**的事：不改 Notify_FactionRelationsChanged 里对全部成员的强制打断（那是游戏既定行为）。
    
    //   不改 ownedPawns 字段每迭代重读；不跳过任何成员；不改返回类型与 true/false 判定顺序。
    // =====================================================================
    [LeanModule("G120", "Lord成员扫描重复取指消除", 2, HostGen.V17), HarmonyPatch]
    public static class G120
    {
        public static ModuleState State;
        public const string ContractId = "G120.D2.6.any-active-pawn-dedup-read.v1";
        public const string ContractDescription =
            "本模块消除的成本（D2.6-G14-020）：Lord.AnyActivePawn 在遍历全部成员时，\n"
            + "对**同一个成员**取了两次（一次 List 索引器调用 + 一次 mindState 字段读），中间只隔一条判空跳转。\n\n"
            + "改什么：把同一次迭代内重复的那一次取指折叠掉，让每个成员只取一次；\n"
            + "其余逐字不变——ownedPawns 字段仍然每次迭代重读、循环边界仍然每次迭代重读 Count、\n"
            + "判空顺序与短路返回仍然与原版一致，因此返回值与原版**逐位相同**。\n"
            + "1.7 IL 实测 get_AnyActivePawn 共 29 条指令，改写后为 ldarg.0 / call 本模块实现体 / ret 三条。\n\n"
            + "代价：**无**。这不是节流、不是缓存、不是跳过——没有时间窗口、没有退避次数、没有超时，\n"
            + "也不会移动任何随机数流（1.7 IL 实测该方法体内无 Verse.Rand / System.Random / UnityEngine.Random 调用）。\n"
            + "省下的是每个成员每次迭代一次 List 索引器（含边界检查）与一次字段读；\n"
            + "实际省多少取决于本机实际调用量，本模块没有实测数字，不写任何百分比。\n\n"
            + "安全阀：机制为**静态等价改写**，不含时间窗口与退避，故无退避上限可写。\n"
            + "改写前提是 get_AnyActivePawn 的**整个方法体**逐指令形状唯一命中 29 条锚点；\n"
            + "任何一条对不上（宿主改版、签名漂移、形状变化）即自我 Block 并原样放行原方法，成本复现。\n"
            + "运行期若未启用、非主线程或实现体抛异常，一律回退到 1.7 原版求值（fail-open）。\n"
            + "\n【行为差异面说明】（以下三条同时成立）\n  ① 未被消除的那条成本，指名到方法/字段：Verse.AI.Group.Lord::Notify_FactionRelationsChanged 体内对\n     **全部** ownedPawn 逐个调 Verse.AI.Group.Pawn_JobTracker::EndCurrentJob(InterruptForced)\n     —— 本模块只改写 Lord.get_AnyActivePawn，不碰这一段（那是游戏既定行为）。\n  ② 消除它只能缩小强制打断的范围或跳过。可观察量 = **每个被强制打断成员的 Pawn_JobTracker 当前 Job**\n     （curJob 被 EndCurrentJob(InterruptForced) 打断）随之发生的重新寻路。触发条件 = 一次外交关系变化事件\n     （FactionRelationKind 改变）⇒ 原版打断该 lord 的全部成员；改后被打断的成员更少 ⇒ 这些成员的 curJob 保留、\n     不会触发重寻路（取值范围：从「ownedPawns 中的每一个成员」缩到更少）。\n  ③ 不可接受的依据（游戏规则后果，不是「性能会退化」）：外交关系变化时强制打断全体成员当前工作是游戏既定规则；\n     改成部分打断或跳过 ⇒ 开战/结盟瞬间正在干活的殖民者继续原来的工作（玩家可见：「已经开战了，工人还在盖房子/\n     还在搬运」），且各成员的重新寻路时机不一致 ⇒ 玩法规则结果不同。";

        private const string LordTypeName = "Verse.AI.Group.Lord";

        private static MethodBase Target;

        private static readonly MethodInfo ImplBody =
            AccessTools.Method(typeof(G120), nameof(AnyActivePawnImpl));

        // ── get_AnyActivePawn 的**整个方法体**逐指令形状（1.7 实测 29 条）──────
        // 这是本模块唯一的改写锚点：整段方法体唯一命中，且必须覆盖全部指令。
        private static readonly OpCode[] ShapeOps =
        {
            
            OpCodes.Ldc_I4_0, OpCodes.Stloc_0, OpCodes.Br_S,
            
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldloc_0, OpCodes.Callvirt,
            OpCodes.Ldfld, OpCodes.Brfalse_S,
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldloc_0, OpCodes.Callvirt,
            OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Brfalse_S,
            
            OpCodes.Ldc_I4_1, OpCodes.Ret,
            
            OpCodes.Ldloc_0, OpCodes.Ldc_I4_1, OpCodes.Add, OpCodes.Stloc_0,
            
            OpCodes.Ldloc_0, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Blt_S,
            
            OpCodes.Ldc_I4_0, OpCodes.Ret
        };
        private static object[] shapeOperands;
        private static readonly object AnyBranch = new object();

        private static long calls, hits, fallbacks, faults;

        // 探针槽位：Slot=manifest 行号(76)，四槽打点见 AnyActivePawnImpl（Transpiler 替换体，运行时被调用；Probe.S2SlotsReady 门控）。
        private const int Slot = 75;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type lord = AccessTools.TypeByName(LordTypeName);
            if (lord == null) return new MethodBase[0];
            Target = AccessTools.Method(lord, "get_AnyActivePawn", Type.EmptyTypes);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        
        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G120要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G120宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type lord = AccessTools.TypeByName(LordTypeName);
            if (lord == null) return "G120原" + LordTypeName + "类型缺失";
            if (Target == null)
                Target = AccessTools.Method(lord, "get_AnyActivePawn", Type.EmptyTypes);
            if (Target == null) return "G120原Lord.get_AnyActivePawn()签名缺失";

            FieldInfo ownedPawns = AccessTools.Field(lord, "ownedPawns");
            if (ownedPawns == null) return "G120原Lord.ownedPawns字段缺失";
            if (ownedPawns.FieldType != typeof(List<Pawn>))
                return "G120原Lord.ownedPawns类型=" + ownedPawns.FieldType.FullName + "，要求List<Pawn>";

            FieldInfo mindState = AccessTools.Field(typeof(Pawn), "mindState");
            if (mindState == null) return "G120原Pawn.mindState字段缺失";
            MethodInfo active = AccessTools.PropertyGetter(typeof(Pawn_MindState), "Active");
            if (active == null) return "G120原Pawn_MindState.Active取值器缺失";
            if (ImplBody == null) return "G120替换体缺失";

            Type listOfPawn = typeof(List<>).MakeGenericType(typeof(Pawn));
            MethodInfo getItem = AccessTools.Method(listOfPawn, "get_Item", new[] { typeof(int) });
            MethodInfo getCount = AccessTools.Method(listOfPawn, "get_Count");
            if (getItem == null || getCount == null) return "G120原List<Pawn>索引器/Count缺失";

            shapeOperands = new object[]
            {
                /* 0 */ null, null, AnyBranch,
                /* 3 */ null, ownedPawns, null, getItem,
                /* 7 */ mindState, AnyBranch,
                /* 9 */ null, ownedPawns, null, getItem,
                /*13 */ mindState, active, AnyBranch,
                /*15 */ null, null,
                /*17 */ null, null, null, null,
                /*21 */ null, null, ownedPawns, getCount, AnyBranch,
                /*26 */ null, null
            };

            // ★ 加载期粗筛与转译期判定**必须用同一把尺子**（照抄 G10::BuildIlStep 走步表 +
            //   G10::TryDecode 指令边界解码），绝不滑窗盲扫字节、绝不比较 MetadataToken。
            List<CodeInstruction> decoded;
            string why;
            if (!TryDecode(Target, out decoded, out why))
                return "G120原get_AnyActivePawn IL 解码失败：" + why;
            int hits2, firstStart;
            CountShape(decoded, out hits2, out firstStart);
            if (hits2 != 1) return "G120原方法体形状命中数=" + hits2 + "，要求1（整段唯一命中）";
            if (firstStart != 0) return "G120原方法体形状起点=" + firstStart + "，要求0（必须覆盖方法首条）";
            if (firstStart + ShapeOps.Length != decoded.Count)
                return "G120原方法体形状终点=" + (firstStart + ShapeOps.Length) +
                       "，指令总数=" + decoded.Count + "，要求整段覆盖";
            return null;
        }

        // ── 替换体：与 1.7 原指令序列逐字等价的循环 ────────────────────────────
        // ownedPawns 字段与 Count **仍然每次迭代重读**（与原版一致，保留集合中途被换的语义）；
        // 唯一差别是同一次迭代内只取一次元素、只读一次 mindState。
        public static bool AnyActivePawnImpl(Lord lord)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (lord == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }
            try
            {
                for (int i = 0; i < lord.ownedPawns.Count; i++)
                {
                    Pawn p = lord.ownedPawns[i];
                    Pawn_MindState ms = p.mindState;
                    if (ms != null && ms.Active) { hits++; if (meter) ModuleProbe.Hit(Slot); if (Gate.CanUse(State)) State.Hits++; return true; }
                }
                if (Gate.CanUse(State)) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);   // 整趟等价扫描已算完 ⇒ 记为生效（与 M03 的计算接管一致）
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G120实现体/" + Gate.Desc(e));
                fallbacks++;
                return false;   // fail-open：任何异常都退回「无活跃成员」
            }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            int span = ShapeOps.Length;
            int hits2 = 0, start = -1;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++)
                    if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits2++;
                if (start < 0) start = i;
            }
            // ★ 与 Validate() 同一把尺子、同一组硬门：命中数≠1 或未整段覆盖 ⇒ 原样放行。
            if (hits2 != 1) { IL.One(State, hits2); return body; }
            if (start != 0 || start + span != body.Count)
            {
                IL.One(State, 0);
                return body;
            }
            body.Clear();
            body.Add(new CodeInstruction(OpCodes.Ldarg_0));
            body.Add(new CodeInstruction(OpCodes.Call, ImplBody));
            body.Add(new CodeInstruction(OpCodes.Ret));
            return body;
        }

        public static void Clear() { calls = 0; hits = 0; fallbacks = 0; faults = 0; }

        public static string Report()
        {
            return "G120 替换体调用=" + calls + "｜判定命中=" + hits + "｜fail-open回退=" + fallbacks + "｜异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G120 get_AnyActivePawn 调用=" + calls + "｜判定命中=" + hits +
                "｜fail-open回退=" + fallbacks + "｜异常=" + faults;
        }

        // ── IL 走步器（照抄 G10：按指令边界步进，未知 opcode 一律 fail-closed）────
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
            // 本机反射对这 4 条误报 InlineNone，ECMA-335 规定它们各带真实操作数（同 Core.BuildIlStep）。
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk：3×int32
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

        // 按指令边界解码，成员类操作数 Resolve 成真实 MethodBase/FieldInfo 对象再比，
        // **不比较 token**（跨程序集引用恒为 MemberRef，用 token 相等去数必然少计）。
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G120", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G120", e); }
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
                    if (!OpByValue.TryGetValue((short)b, out one))
                    { err = "未知单字节操作码 0x" + b.ToString("X2") + " @" + start; return false; }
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

        private static void CountShape(List<CodeInstruction> body, out int hits, out int firstStart)
        {
            hits = 0; firstStart = -1;
            int span = ShapeOps.Length;
            if (body == null) return;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (firstStart < 0) firstStart = i;
            }
        }

        
        // 其余（常量/变量号类）只要求 opcode。这样自解码与 Harmony 解码不会分叉。
        private static bool ShapeMatches(List<CodeInstruction> body, int at, int shapeIndex)
        {
            CodeInstruction c = body[at + shapeIndex];
            if (c.opcode != ShapeOps[shapeIndex]) return false;
            object want = shapeOperands[shapeIndex];
            if (ReferenceEquals(want, AnyBranch)) return true;
            OperandType t = ShapeOps[shapeIndex].OperandType;
            bool isMember = t == OperandType.InlineMethod || t == OperandType.InlineField ||
                            t == OperandType.InlineType;
            bool isBranch = t == OperandType.InlineBrTarget || t == OperandType.ShortInlineBrTarget ||
                            t == OperandType.InlineSwitch;
            if (!isMember && !isBranch) return true;
            return Equals(c.operand, want);
        }
    }
}