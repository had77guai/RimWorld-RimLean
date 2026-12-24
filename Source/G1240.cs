using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll）；
    
    //   ⚠ 旧记录写的类型名 `PollutionCloud` 在 1.7 **不存在**。全程序集类型名普查
    //     实得真名：
    //         Verse.SectionLayer_PollutionCloud   （含嵌套体 <AffectedCells>d__23）
    //     按真名重新取证，断言逐字成立 ⇒ **只更正类型名，不改变成本判定**。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    //   ⇒ 代价形态：非 Odyssey 档 = 一次 ModsConfig 属性读 + 分支；Odyssey 档 = 一次沙网格查表。
    //     **两种情况结果都未被使用**，故整个五指令序列是纯开销。
    //
    //   调用点普查（全程序集统计）：
    
    //       Verse.SectionLayer_PollutionCloud::ColorAt   callCount=1  ← 本模块改写点
    //       Verse.SectionLayer_Terrain::Regenerate      callCount=2
    //       Verse.SectionLayer_Things::Regenerate       callCount=1
    //       RimWorld.WorkGiver_ClearSnowOrSand::HasJobOnCell / IsSand
    //       RimWorld.Plant::get_IngestibleNow
    //       RimWorld.PlantUtility::SandAllowsPlanting
    //     ⇒ **其余 6 个调用方都使用返回值**，本模块只改写点名的这一处调用，
    //       绝不改 GridsUtility::GetSandDepth 本身（那会波及全部 7 个调用方）。
    //
    // ── 机制（postfix/redirect 都做不到，必须定点改写 IL）──
    //   待删序列（净栈效应 0）：
    
    //   处置：**不删除指令，而是把这 13 字节原地换成 13 个 nop**。
    
    
    
    //   · 结果等价于「这次调用没有发生」。
    //
    // ── 行为差异面（逐字写明，不得隐藏）──
    
    
    //   · 唯一差异：原版在「Odyssey 档已激活但 map.sandGrid 为 null」时会抛 NRE 并
    //     让 ColorAt 失败；本模块后该异常不再发生。**这是异常路径上的行为差异**
    //     （方向为「不再抛」，不会产生新的玩家可见错误），如实记录在此。
    //
    // ── 成员覆盖核对：点名 **2 个成员**，逐条对照 ──
    //   · Verse.GridsUtility::GetSandDepth(IntVec3,Map) ✔ **不删其本身**（7 个调用方共用），
    //     只让点名的这一处调用不再发生 ⇒ 该成员上点名的成本（本次调用的开销）
    //     已被完整消除。
    //   · Verse.IntVec3::InHorDistOf(IntVec3,float32)     ✘ 属同一成本项的**另一半**
    //     （AffectedCells 的 O(目标×已放置) 距离探针），**本模块未消除** ⇒
    //     记为部分覆盖：AffectedCells 是状态机 <AffectedCells>d__23 的
    
    //
    // ── 生效性 ── 本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。
    [LeanModule("G1240", " PollutionCloud 生成格去掉结果被丢弃的 GetSandDepth 查询", 2, HostGen.V17), HarmonyPatch]
    public static class G1240
    {
        public static ModuleState State;
        public const string ContractId = "G1240.D8.1.pollutioncloud-colorat-drop-dead-sanddepth.v1";

        public const string ContractDescription =
            "本模块消除点名的成本（其一）\n" +
            "Verse.SectionLayer_PollutionCloud.ColorAt(IntVec3) 对**每个污染云生成格**调一次\n" +
            "GridsUtility.GetSandDepth(c, map) 并**把返回值直接 pop 掉**——纯开销。\n" +
            "1.7 IL 实读（codeSize=68 / 23 条指令）\n" +
            "  IL ldarg.1 ; IL ldarg.0 ; IL call get_Map\n" +
            "  IL call  GridsUtility::GetSandDepth(IntVec3,Map)   ← 唯一改写点\n" +
            "  IL pop                                               ← 结果直接丢弃\n" +
            "  其后只用雪深(IL 阈值 0.4)与地形色(TerrainDef::pollutionCloudColor)。\n" +
            "被调方 GetSandDepth(IntVec3,Map)：非 Odyssey 档 `brtrue→ldc.r4 0→ret`（一次属性读）；\n" +
            "  Odyssey 档才真走 map.sandGrid.GetDepth。**两种情况结果都未被使用。**\n" +
            "调用点普查：分母 73270 方法、7 个调用方，其中 6 个**使用**返回值\n" +
            "  ⇒ 本模块只改写本条点名的这一处，绝不改 GridsUtility::GetSandDepth 本身。\n" +
            "改什么：把这 13 字节（ldarg.1/ldarg.0/call get_Map/call GetSandDepth/pop）\n" +
            "  **原地换成 13 个 nop**。字节长度逐字节相同 ⇒ 全部偏移不变\n" +
            "  ⇒ 方法内唯一分支 IL ...→IL 的目标不受影响，无需任何偏移修正；\n" +
            "  净栈效应同为 0 ⇒ IL 的 ldarg.0 不受影响。\n" +
            "类型名更正：旧记录写的 `PollutionCloud` 在 1.7 不存在；全程序集类型普查\n" +
            "  实得真名 Verse.SectionLayer_PollutionCloud ⇒ 只更正类型名，不改变成本判定。\n" +
            "覆盖边界（逐字写明）：\n" +
            "  · 本模块**只覆盖 ColorAt 一处的死调用**。\n" +
            "  · 同一成本项的另一半（AffectedCells 的 O(目标×已放置) InHorDistOf 距离探针）\n" +
            "    **未被本模块消除** ⇒ 按部分覆盖原则不记「已修复」（该条终态 = 已关闭 / D，2026-10-20 裁定）。\n" +
            "行为差异面（逐字）：\n" +
            "  · 正常路径逐项等价：返回值原本就被 pop，ColorAt 的返回值只取决于雪深与地形色。\n" +
            "  · 唯一差异：原版在「Odyssey 档已激活但 map.sandGrid 为 null」时会抛 NRE；\n" +
            "    本模块后该异常不再发生。属异常路径上的行为差异（方向为「不再抛」），如实记录。\n" +
            "安全阀：\n" +
            "  · 退避上限：无。本模块不持有任何集合或累计计数。\n" +
            "  · 超时熔断：无需超时，判据是一次性 IL 形态匹配。\n" +
            "  · 生效形态限制：仅对 Verse.SectionLayer_PollutionCloud.ColorAt(IntVec3) 生效；\n" +
            "    该类型仅 1.7 存在，故 Hosts=V17。\n" +
            "  · 锚点必须**恰好**是 ldarg.1/ldarg.0/call get_Map/call GetSandDepth/pop 五指令，\n" +
            "    且 GetSandDepth 出现恰 1 次；命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装。\n" +
            "  · Transpiler 运行期若改写数 ≠ 1 ⇒ 原样返回未改指令体，成本复现，并自我 Block。\n" +
            "生效性：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。\n" +
            "覆盖范围：D8.1#00061 —— **该条终态 = 已关闭 / D**（2026-10-20 裁定）。\n  本说明已与该条终态对齐：\n  本模块机制本身成立，但**不计入**该条的覆盖 —— 该条不记「已修复」。补丁目标只有\n" +
            "  Verse.SectionLayer_PollutionCloud::ColorAt(IntVec3) 一个。";

        // 1.7 IL 实读指纹
        private const int ExpectedInstrCount = 23;
        private const int ExpectedCodeSize = 68;
        private const int ExpectedGetSandDepthCalls = 1;
        private const int DeadSeqBytes = 13;   // 1 + 1 + 5 + 5 + 1

        private static MethodBase Target;
        private static MethodInfo MGetSandDepth;
        private static MethodInfo MGetMap;

        private static long rewrites, faults, blocked;

        // ★ 探针说明（纯 Transpiler 型）：只在安装期由 Transpiler 抹除死调用，改写后宿主本体照常运行、无运行时回调 ⇒ ProbeNoCallPoint，不声明 Slot、不造恒为 0 的假点。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type t = AccessTools.TypeByName("Verse.SectionLayer_PollutionCloud");
            Target = t == null ? null : AccessTools.Method(t, "ColorAt", new Type[] { typeof(IntVec3) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1240要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1240宿主代际=" + Gate.HostGenerationName + "，SectionLayer_PollutionCloud 仅 1.7 存在";

            Type t = AccessTools.TypeByName("Verse.SectionLayer_PollutionCloud");
            if (t == null) return "G1240原Verse.SectionLayer_PollutionCloud类型缺失（1.7 命名漂移？）";
            MethodBase self = AccessTools.Method(t, "ColorAt", new Type[] { typeof(IntVec3) });
            if (self == null) return "G1240原Verse.SectionLayer_PollutionCloud.ColorAt(IntVec3)缺失";
            Target = self;

            MGetSandDepth = AccessTools.Method(typeof(GridsUtility), "GetSandDepth",
                new Type[] { typeof(IntVec3), typeof(Map) });
            if (MGetSandDepth == null) return "G1240原Verse.GridsUtility.GetSandDepth(IntVec3,Map)未解析到";
            MGetMap = AccessTools.Method(typeof(MapDrawLayer), "get_Map", new Type[0]);
            if (MGetMap == null) return "G1240原Verse.MapDrawLayer.get_Map未解析到";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1240原方法 IL 解码失败：" + why;

            if (body.Count != ExpectedInstrCount)
                return "G1240 ColorAt 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 23；不符说明方法体已变，须重新取证）";

            // 锚点①：GetSandDepth 恰 1（唯一改写点）。
            int n = CountCallNamed(body, "GetSandDepth", "Verse.GridsUtility");
            if (n != ExpectedGetSandDepthCalls)
                return "G1240 ColorAt 内 GridsUtility::GetSandDepth 命中数=" + n +
                       "，要求" + ExpectedGetSandDepthCalls + "（改写点指纹）";

            // 锚点②：五指令死序列必须**逐条**吻合，否则拒绝安装。
            int at = IndexOfCall(body, "GetSandDepth", "Verse.GridsUtility");
            if (at < 0) return "G1240 ColorAt 内 GetSandDepth 调用点未定位";
            if (at < 3) return "G1240 GetSandDepth 调用点前驱指令不足（宿主形态已变）";
            if (body[at].opcode != OpCodes.Call) return "G1240 GetSandDepth 调用点不是 call（宿主形态已变）";
            if (body[at - 1].opcode != OpCodes.Call || !IsCallTo(body[at - 1], "get_Map", "Verse.MapDrawLayer"))
                return "G1240 GetSandDepth 前一条不是 MapDrawLayer::get_Map（宿主形态已变）";
            if (body[at - 2].opcode != OpCodes.Ldarg_0) return "G1240 get_Map 前一条不是 ldarg.0";
            if (body[at - 3].opcode != OpCodes.Ldarg_1) return "G1240 ldarg.0 前一条不是 ldarg.1";
            if (at + 1 >= body.Count || body[at + 1].opcode != OpCodes.Pop)
                return "G1240 GetSandDepth 后一条不是 pop（该结果**被使用**⇒本机制不成立，拒绝安装）";

            // 锚点③：确认雪深仍被使用（证明我方未误伤真正需要的那次网格查）。
            int nSnow = CountCallNamed(body, "GetDepth", "Verse.SnowGrid");
            if (nSnow != 1)
                return "G1240 ColorAt 内 SnowGrid::GetDepth 命中数=" + nSnow + "，要求1（雪深路径指纹）";

            
            //   它证明本判据能失败 —— 不是「怎么数都是 1」。
            Type things = AccessTools.TypeByName("Verse.SectionLayer_Things");
            MethodBase thRegen = things == null ? null : AccessTools.Method(things, "Regenerate", new Type[0]);
            if (thRegen != null)
            {
                List<Ins> tb; string why2;
                if (!TryDecode(thRegen, out tb, out why2)) return "G1240对照方法 SectionLayer_Things.Regenerate IL 解码失败：" + why2;
                int neg = CountDeadSandDepthPattern(tb);
                if (neg != 0)
                    return "G1240负对照失败：SectionLayer_Things.Regenerate 内 pop 结尾的 GetSandDepth=" + neg +
                           "，要求0（判据空转自检）";
            }

            return null;
        }

        
        private static int CountDeadSandDepthPattern(List<Ins> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (!IsCallTo(body[i], "GetSandDepth", "Verse.GridsUtility")) continue;
                if (body[i + 1].opcode != OpCodes.Pop) continue;
                n++;
            }
            return n;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> il;
            try { il = new List<CodeInstruction>(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1240.指令体拷贝失败/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
            try
            {
                int done = 0;
                for (int i = 0; i + 1 < il.Count; i++)
                {
                    CodeInstruction call = il[i];
                    CodeInstruction pop = il[i + 1];
                    if (call == null || pop == null) continue;
                    if (call.opcode != OpCodes.Call) continue;
                    MethodBase callee = call.operand as MethodBase;
                    if (callee == null || callee.DeclaringType == null) continue;
                    if (callee.DeclaringType.FullName != "Verse.GridsUtility" || callee.Name != "GetSandDepth") continue;
                    if (pop.opcode != OpCodes.Pop) continue;
                    if (i < 3) continue;
                    if (il[i - 1].opcode != OpCodes.Call) continue;
                    if (!IsCallee(il[i - 1], "get_Map", "Verse.MapDrawLayer")) continue;
                    if (il[i - 2].opcode != OpCodes.Ldarg_0 || il[i - 3].opcode != OpCodes.Ldarg_1) continue;

                    
                    il.RemoveRange(i - 3, 5);
                    for (int k = 0; k < DeadSeqBytes; k++) il.Insert(i - 3 + k, new CodeInstruction(OpCodes.Nop));
                    done++;
                    i = i - 3 + DeadSeqBytes - 1;
                }
                if (done != 1)
                {
                    blocked++;
                    Gate.Block(State, "G1240.改写数=" + done + "，要求1；锚点不唯一或宿主已变 ⇒ 原样放行");
                    return instructions;      // 锚点找不到 → 放行
                }
                rewrites++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1240.改写异常/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
        }

        public static void Clear() { rewrites = faults = blocked = 0; }

        public static string Report()
        {
            return "G1240 纯转译(无每调用点)｜死调用消除=" + rewrites + "｜改写数不符放行=" + blocked + "｜转译故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1240 ColorAt 死调用消除=" + rewrites +
                "｜改写数不符(放行)=" + blocked +
                "｜故障=" + faults +
                "｜被抹字节=" + DeadSeqBytes + "(等长 nop 填充，偏移不变)" +
                "｜宿主指纹 codeSize=" + ExpectedCodeSize + " instr=" + ExpectedInstrCount;
        }

        private static bool IsCallee(CodeInstruction ci, string methodName, string declaringTypeFullName)
        {
            if (ci == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase got = ci.operand as MethodBase;
            if (got == null || got.Name != methodName) return false;
            if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) return false;
            return true;
        }

        // ── IL 走步器（与 G1239 同形）──────────────────────────────────────────────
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
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static string BareGenericFullName(Type t)
        {
            string fn = t.FullName;
            int cut = fn.IndexOf('[');
            return cut >= 0 ? fn.Substring(0, cut) : fn;
        }

        private static bool IsCallTo(Ins c, string methodName, string declaringTypeBare)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase got = c.operand as MethodBase;
            if (got == null || got.Name != methodName) return false;
            if (got.DeclaringType == null) return false;
            return BareGenericFullName(got.DeclaringType) == declaringTypeBare;
        }

        private static int IndexOfCall(List<Ins> body, string methodName, string declaringTypeBare)
        {
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeBare)) return i;
            return -1;
        }

        internal static int CountCallNamed(List<Ins> body, string methodName, string declaringTypeBare)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeBare)) n++;
            return n;
        }
    }
}
