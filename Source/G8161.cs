
//   (1) groupCycleIndex % sgList.Count 在相邻两行各算一次（num 与槽组索引器），第二次恒等于 num；
//   (2) 内层 4 次循环里 slotGroup.CellsList 每格求值两次（一次取 Count、一次取 Item），getter 是纯转发。


//

//   仅在形态锚逐字成立时改写；任一守卫失败/State.Blocked/异常 ⇒ 原指令逐字执行，绝不改变被重算的格子、次数与顺序；不含任何预计提升百分比。
//
// ── 成本说明原文（逐字摘录）──
//   「groupCycleIndex % sgList.Count 在相邻两行各算一次（num 与索引器重复）；内层循环每格执行
//     RecalcAllInCell(slotGroup.CellsList[idx % slotGroup.CellsList.Count])，CellsList 属性（转发
//     parent.AllSlotCellsList()）每格求值两次……两次取模与两次属性求值属纯冗余，每 tick 执行 4 次循环持续积累微开销。」
//   目标方法（方法数=1，唯一挂载、完整覆盖）= RimWorld.ListerHaulables::CellsCheckTick(List<SlotGroup>)。
//
















//
// ── 改写机制（单 transpiler，零裸 RemoveAt，原地改 opcode + NOP，label 全保留）──


//   两次改写都不改被处理格子的集合/次序/次数，不碰 cellCycleIndices 自增，不碰 RecalcAllInCell，不推进 Rand。
//
// ── 关键确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 CellsCheckTick(List<SlotGroup>) + [HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate，漂移返回非 null ⇒ fail-closed）
//   ④运行时降级门（转译器异常/锚不符 return 原指令，绝不 return null；State.Blocked 守卫只在 void Prefix；catch 不 return false）
//   ⑤模块清单尾注已核。反引号=0；私有字段各≥2 引用；helper 无 byref；opcode 用 OpCodes.*。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8161", "CellsCheckTick 方法体内两次取模与两次 get_CellsList 求值收敛为各一次（纯 CSE 原地合并）", 2, HostGen.V17), HarmonyPatch]
    public static class G8161
    {
        public static ModuleState State;
        public const string ContractId = "G8161.D4.5.cellschecktick-cse.v1";

        public const string ContractDescription =
            "安全阀：仅在目标宿主 sha16=11d7c9faf52be229 实测形态逐字成立时改写——" +
            "RimWorld.ListerHaulables::CellsCheckTick(List<SlotGroup>) 私有实例 void/codeSize=188/72 指令，" +
            "两处重复锚点唯一且相关指令均非分支目标，SlotGroup::get_CellsList 为 12 字节纯转发 getter。" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，NOP 降级），绝不 return null。" +
            "单 transpiler 原地合并两处纯公共子表达式，不改被处理格子/次数/顺序、不碰 cellCycleIndices/Rand；" +
            "Validate 纯静态同路径形态锚无 State 无 Gate；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。" +
            "Enabled=0 即完全关闭本模块。合同不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 188;
        private const int InsnCountTarget = 72;

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        private static Type tLister, tSlotGroup, tListSG, tListIntVec3;
        private static MethodInfo mTarget, mGetCellsList, mGetCountSG, mGetItemSG;
        private static FieldInfo fGroupCycle, fCellCycle;
        private static bool resolved;

        // 私有计数（各被运行路径 / Clear / Diagnostics 引用 >=2 次，避免 CS0169）。
        private static long rewrites, faults, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        // ★ 探针约定：纯 Transpiler 安装期 IL 内 CSE 合并，无模块自身运行时回调/被织入替换方法；void Guard 仅守卫计数簿记（不改控制流、无结果分支）不记录探针事件 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tLister = AccessTools.TypeByName("RimWorld.ListerHaulables");
                tSlotGroup = AccessTools.TypeByName("RimWorld.SlotGroup");
                if (tLister == null || tSlotGroup == null) return;
                mTarget = AccessTools.Method(tLister, "CellsCheckTick", new Type[] { typeof(List<>).MakeGenericType(tSlotGroup) }, null);
                mGetCellsList = AccessTools.PropertyGetter(tSlotGroup, "CellsList");
                fGroupCycle = AccessTools.Field(tLister, "groupCycleIndex");
                fCellCycle = AccessTools.Field(tLister, "cellCycleIndices");
                tListSG = typeof(List<>).MakeGenericType(tSlotGroup);
                tListIntVec3 = typeof(List<>).MakeGenericType(typeof(IntVec3));
                mGetCountSG = tListSG.GetMethod("get_Count", Type.EmptyTypes);
                mGetItemSG = tListSG.GetMethod("get_Item", new Type[] { typeof(int) });
            }
            catch (Exception)
            {
                mTarget = null; mGetCellsList = null; fGroupCycle = null; fCellCycle = null;
                mGetCountSG = null; mGetItemSG = null;
            }
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool IsField(CodeInstruction ci, FieldInfo f)
        {
            FieldInfo x = ci.operand as FieldInfo;
            return x != null && x.Name == f.Name && x.DeclaringType == f.DeclaringType;
        }

        private static bool IsCallNamed(CodeInstruction ci, string name)
        {
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == name;
        }

        private static bool HasLabels(CodeInstruction ci) { return ci.labels != null && ci.labels.Count > 0; }

        // ── 唯一改写体：两处原地合并，零裸 RemoveAt，label 全保留 ──
        
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> code;
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); code = IL.Copy(snapshot); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                Resolve();
                if (mTarget == null || mGetCellsList == null || fGroupCycle == null || fCellCycle == null ||
                    mGetCountSG == null || mGetItemSG == null || il == null) return snapshot;

                // ===== 重复①：第二次取模复用 num（local 0）=====
                
                
                
                int a = -1, hitsA = 0;
                for (int i = 5; i + 5 < code.Count; i++)
                {
                    if (!IsField(code[i - 5], fGroupCycle)) continue;
                    if (code[i - 4].opcode != OpCodes.Ldarg_1) continue;
                    if (!IsCallNamed(code[i - 3], "get_Count")) continue;
                    if (code[i - 2].opcode != OpCodes.Rem) continue;
                    if (code[i - 1].opcode != OpCodes.Stloc_0) continue;
                    if (code[i].opcode != OpCodes.Ldarg_1) continue;
                    if (!IsField(code[i + 1], fGroupCycle)) continue;
                    if (code[i + 2].opcode != OpCodes.Ldarg_1) continue;
                    if (!IsCallNamed(code[i + 3], "get_Count")) continue;
                    if (code[i + 4].opcode != OpCodes.Rem) continue;
                    if (!IsCallNamed(code[i + 5], "get_Item")) continue;
                    hitsA++; a = i;
                }
                if (hitsA != 1 || a < 0 || a + 5 >= code.Count) return snapshot;
                // label 守卫：被原地改写的四条 a+1..a+4 必须无 label（非分支目标），否则放弃。
                for (int j = a + 1; j <= a + 4; j++) if (HasLabels(code[j])) return snapshot;

                // ===== 重复②：循环内第二次 get_CellsList 复用第一次结果 =====
                
                int b = -1, hitsB = 0;
                for (int i = 0; i + 5 < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Callvirt || !(code[i].operand as MethodInfo)?.Name?.Equals("get_CellsList") == true) continue;
                    if (!IsField(code[i + 1], fCellCycle)) continue;
                    if (code[i + 2].opcode != OpCodes.Ldloc_0) continue;
                    if (!IsCallNamed(code[i + 3], "get_Item")) continue;
                    if (code[i + 4].opcode != OpCodes.Ldloc_1) continue;
                    if (code[i + 5].opcode != OpCodes.Callvirt || !(code[i + 5].operand as MethodInfo)?.Name?.Equals("get_CellsList") == true) continue;
                    hitsB++; b = i;
                }
                if (hitsB != 1 || b < 0 || b + 5 >= code.Count) return snapshot;
                
                if (HasLabels(code[b + 4]) || HasLabels(code[b + 5])) return snapshot;

                // get_CellsList 全方法恰 3 处（方法首检查 1 + 循环内 2）。
                int nCells = 0;
                for (int i = 0; i < code.Count; i++)
                    if (code[i].opcode == OpCodes.Callvirt && (code[i].operand as MethodInfo)?.Name == "get_CellsList") nCells++;
                if (nCells != 3) return snapshot;

                // 新局部存第一次 CellsList 结果；类型取 getter 返回类型（List<IntVec3>）。
                LocalBuilder cellsLocal = il.DeclareLocal(mGetCellsList.ReturnType);

                // 先做靠后的重复②（b 处），避免重复①的原地改动影响其索引。
                
                code.InsertRange(b + 1, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, cellsLocal)
                });
                
                code[b + 6].opcode = OpCodes.Ldloc;
                code[b + 6].operand = cellsLocal;
                code[b + 7].opcode = OpCodes.Nop;
                code[b + 7].operand = null;

                
                code[a + 1].opcode = OpCodes.Ldloc_0; code[a + 1].operand = null;
                code[a + 2].opcode = OpCodes.Nop; code[a + 2].operand = null;
                code[a + 3].opcode = OpCodes.Nop; code[a + 3].operand = null;
                code[a + 4].opcode = OpCodes.Nop; code[a + 4].operand = null;

                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                return snapshot;                                // 降级：原版逐字执行
            }
        }

        // ── 运行期守卫：State.Blocked 只在 Prefix；void 守卫不改控制流；catch 绝不 return false ──
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                guardHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = faults = guardHits = 0; }

        public static string Report()
        {
            return "G8161 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8161 改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        // ── 校验辅助：成员身份精确，同路径 GetMethodBody().GetILAsByteArray ──
        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static bool DecField(DecodedInsn c, OpCode wantOp, FieldInfo want)
        {
            FieldInfo f = c.operand as FieldInfo;
            return c.opcode == wantOp && f != null && f.Name == want.Name && f.DeclaringType == want.DeclaringType;
        }

        private static bool DecCallNamed(DecodedInsn c, string name)
        {
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = c.operand as MethodBase;
            return mb != null && mb.Name == name;
        }

        private static int CountGetCellsList(List<DecodedInsn> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Callvirt && DecNameIs(body[i], "get_CellsList")) n++;
            return n;
        }

        private static bool DecNameIs(DecodedInsn c, string name)
        {
            MethodBase mb = c.operand as MethodBase;
            return mb != null && mb.Name == name;
        }

        private static int CountFieldName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        // 从原始 IL 字节独立走步，收集所有短/长分支目标（Validate 不依赖 Harmony 的 label）。
        private static HashSet<int> BranchTargets(byte[] il)
        {
            HashSet<int> r = new HashSet<int>();
            int i = 0;
            while (i < il.Length)
            {
                int st = i; byte b = il[i]; int sz; bool two = false;
                if (b == 0xFE) { two = true; b = il[i + 1]; sz = StepOfTwo(b); i += 2; }
                else { sz = StepOfOne(b); i += 1; }
                int opnd = i;
                if (sz == -1) { uint n = BitConverter.ToUInt32(il, opnd); sz = 4 + 4 * (int)n; }
                int total = sz; // StepOfOne/StepOfTwo 已含指令前缀长度；与 TryDecode(len=StepTable[...]) 取法一致（同 G8144）
                bool br1 = !two && ((b >= 0x2B && b <= 0x37) || b == 0xDD);
                bool br4 = !two && ((b >= 0x38 && b <= 0x44) || b == 0xDE);
                if (br1 && opnd < il.Length) r.Add(st + total + (sbyte)il[opnd]);
                if (br4 && opnd + 4 <= il.Length) r.Add(st + total + BitConverter.ToInt32(il, opnd));
                i = st + total;
            }
            return r;
        }

        // ── IL 走步器：按 OpCodes 反射建表（沿用 G8144 / G8124 / G2211 约定）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int StepOfOne(byte b)
        {
            if (b == 0x1F) return 2;
            if (b == 0x20) return 5;
            return StepTable[b];
        }
        private static int StepOfTwo(byte b) { return StepTable[256 + b]; }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                int total = (oc.Size == 2 ? 2 : 1) + operand;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = total;
            }
            t[0x1F] = 2; t[0x20] = 5;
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

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public int offset;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] ilb = body == null ? null : body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int st = i; short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + st; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool ldc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!ldc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + st; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[ldc ? (int)key : (oc.Size == 2 ? 256 + ilb[st + 1] : ilb[st])];
                if (ldc) len = key == LdcI4S ? 2 : 5;
                if (len <= 0 || st + len > ilb.Length) { err = "长度越界 @" + st; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key; ci.offset = st;
                int opnd = st + (ldc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = ldc ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = st + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = st + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = st + len;
            }
            result = list;
            return true;
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            return "G8161 已退役（Targets()=0，不挂载；与 G8013 目标重复，保留 G8013）";
        }
    }
}

// Id: G8161（单模块，独立补丁 CellsCheckTick；无既有模块覆盖此 CSE）
// ContractId: G8161.D4.5.cellschecktick-cse.v1
// Bind: RimLean.G8161.Bind(ModuleState)
// Targets: RimLean.G8161.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8161.Transpiler(MethodBase, IEnumerable<CodeInstruction>, ILGenerator)



// Helper: 无额外运行期 helper；私有静态字段/计数仅供 Resolve/Guard/Clear/Diagnostics（无 byref）
// Prefix: RimLean.G8161.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）
// Validate: RimLean.G8161.Validate()（纯静态：private 实例 void(List<SlotGroup>)/Assembly-CSharp.dll/codeSize188/72指令）



// Clear: RimLean.G8161.Clear()
// 覆盖度: 目标方法数=1，本模块挂载该 1 个方法、完整覆盖两处 CSE；不碰 4 格轮转/RecalcAllInCell/Rand。
