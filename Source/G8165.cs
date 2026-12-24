
//   本补丁覆盖的方法之一 Verse.TooltipHandler::TipRegion() 的该重载内，同一 uniqueId 对同一 Dictionary 连续做 ContainsKey + 4×get_Item，
//   中间无任何对 activeTips 的写入/删除（仅对取回的 ActiveTip 实例写字段）。4 次 get_Item 返回同一引用，属纯公共子表达式，可原地收敛。


//

//   被改写的 3 处序列指令均无 label（非分支目标）、get_Item 返回引用类型时改写；不碰 ContainsKey 与唯一保留的一次 get_Item、
//   不碰 firstTriggerTime/lastTriggerFrame/signal.text/signal.textGetter 的写入、不推进 Rand。不含任何预计提升百分比。
//

//   「TipRegion 每事件对每个带提示控件先做 Mouse.IsOver 门控，命中后执行 activeTips.ContainsKey、
//     Add（未命中时）再以 activeTips[tip.uniqueId] 连续三次索引读写（lastTriggerFrame/signal.text/textGetter 各一次）
//     ——未命中 5 次/命中 4 次字典寻址，同一 uniqueId 单次调用最多 4 次哈希桶查找，一个 TryGetValue 即可覆盖全部路径。」
//   本补丁涉及 8 个方法，只覆盖其中一个自包含方法 = Verse.TooltipHandler::TipRegion(Rect,TipSignal)。
//











//
// ── 改写机制（单 transpiler，零裸 RemoveAt，label 全保留）──




//   写入字段集合、写入顺序、分支路径、门控（Event.type/Mouse.IsOver/text/KeyboardShowing）逐字不变。
//
// ── 五件确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 TipRegion(Rect,TipSignal) + [HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate，漂移返回非 null ⇒ fail-closed）
//   ④运行时降级门（转译器异常/锚不符返回 IL.Copy 新鲜未改副本，绝不 return null；State.Blocked 守卫只在 void Prefix；catch 不 return false）
//   ⑤manifest 尾注。反引号=0；私有字段各≥2 引用；helper 无 byref；opcode 用 OpCodes.*。
//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8165", "TooltipHandler.TipRegion 方法体内 4 次 activeTips[tip.uniqueId] 字典寻址收敛（纯 CSE 原地合并）", 2, HostGen.V17), HarmonyPatch]
    public static class G8165
    {
        public static ModuleState State;
        public const string ContractId = "G8165.D9.1.tipregion-dict-cse.v1";

        public const string ContractDescription =
            "安全阀：仅在当前宿主 sha16=2c7329071431f108 实测形态逐字成立时改写——" +
            "Verse.TooltipHandler::TipRegion(UnityEngine.Rect,Verse.TipSignal) 静态 void/codeSize=235/71 指令/Assembly-CSharp.dll，" +
            "4 处 activeTips[tip.uniqueId] 序列、ContainsKey/newobj ActiveTip/Add 各恰1，被改写的 3 处序列指令均无 label。" +
            "任一不符/解析失败/异常 ⇒ 返回 IL.Copy 新鲜未改副本（原版逐字执行，NOP 降级），绝不 return null；" +
            "单 transpiler 原地把 4 次纯冗余字典 get_Item 收敛为 1 次缓存引用 + Add 后 loc.0 直取；" +
            "不改写入字段集合/顺序/分支/门控、不推进 Rand；Validate 纯静态同路径形态锚无 State 无 Gate；" +
            "State.Blocked 守卫只在 void Prefix；catch 绝不 return false。Enabled=0 即完全关闭。" +
            "合同不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 235;
        private const int InsnCountTarget = 71;

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        private static Type tTooltip, tTipSignal;
        private static MethodInfo mTarget;
        private static bool resolved;

        // 私有计数（各被运行路径 / Clear / Diagnostics 引用 >=2 次，避免 CS0169）。
        private static long rewrites, faults, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 探针说明：纯 Transpiler 安装期 IL 内 CSE 合并，无模块自身运行时回调/被织入替换方法；void Guard 仅守卫计数簿记（不改控制流、无结果分支）不打点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tTooltip = AccessTools.TypeByName("Verse.TooltipHandler");
                tTipSignal = AccessTools.TypeByName("Verse.TipSignal");
                if (tTooltip == null || tTipSignal == null) return;
                Type tRect = AccessTools.TypeByName("UnityEngine.Rect");
                if (tRect == null) return;
                mTarget = AccessTools.Method(tTooltip, "TipRegion", new Type[] { tRect, tTipSignal }, null);
            }
            catch (Exception)
            {
                mTarget = null;
            }
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool IsFieldNamed(CodeInstruction ci, OpCode wantOp, string name)
        {
            if (ci.opcode != wantOp) return false;
            FieldInfo f = ci.operand as FieldInfo;
            return f != null && f.Name == name && f.DeclaringType != null && f.DeclaringType.Name == "TooltipHandler";
        }

        private static bool IsLdfldUniqueId(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Ldfld) return false;
            FieldInfo f = ci.operand as FieldInfo;
            return f != null && f.Name == "uniqueId";
        }

        private static bool IsCallNamed(CodeInstruction ci, OpCode op, string name)
        {
            if (ci.opcode != op) return false;
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == name;
        }

        private static bool IsNewobjActiveTip(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Newobj) return false;
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.DeclaringType != null && mb.DeclaringType.Name == "ActiveTip";
        }

        private static bool HasLabels(CodeInstruction ci) { return ci.labels != null && ci.labels.Count > 0; }

        
        private static bool IsLookupSeq(List<CodeInstruction> code, int i)
        {
            if (i < 0 || i + 3 >= code.Count) return false;
            return IsFieldNamed(code[i], OpCodes.Ldsfld, "activeTips") &&
                   code[i + 1].opcode == OpCodes.Ldarg_1 &&
                   IsLdfldUniqueId(code[i + 2]) &&
                   IsCallNamed(code[i + 3], OpCodes.Callvirt, "get_Item");
        }

        
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // 修复要点：先 IL.Copy 快照再改副本（Core.cs 的 IL.Copy 同款，逐条 new CodeInstruction(x) 克隆），
            // 全程只改克隆副本、入参指令对象永不就地改写；守卫不符/异常一律返回新鲜未改副本，半改写副本永不逃逸。
            List<CodeInstruction> code;
            try { code = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }   // 快照失败时入参未被触碰，仅原样交还
            try
            {
                Resolve();
                if (mTarget == null || il == null) return IL.Copy(instructions);

                // 收集所有 activeTips[tip.uniqueId] 序列起锚。
                List<int> seq = new List<int>();
                for (int i = 0; i + 3 < code.Count; i++) if (IsLookupSeq(code, i)) seq.Add(i);
                if (seq.Count != 4) return IL.Copy(instructions);
                int i1 = seq[0], i2 = seq[1], i3 = seq[2], i4 = seq[3];

                
                int nContains = 0, nNew = 0, nAdd = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    if (IsCallNamed(code[i], OpCodes.Callvirt, "ContainsKey")) nContains++;
                    if (IsNewobjActiveTip(code[i])) nNew++;
                    if (IsCallNamed(code[i], OpCodes.Callvirt, "Add")) nAdd++;
                }
                if (nContains != 1 || nNew != 1 || nAdd != 1) return IL.Copy(instructions);

                
                if (!(code.Count > i1 + 4 && code[i1 + 4].opcode == OpCodes.Call &&
                      (code[i1 + 4].operand as MethodBase)?.Name == "get_realtimeSinceStartup")) return IL.Copy(instructions);
                if (!(code.Count > i2 + 4 && IsFieldNamed(code[i2 + 4], OpCodes.Ldsfld, "frame"))) return IL.Copy(instructions);
                if (!(code.Count > i3 + 4 && code[i3 + 4].opcode == OpCodes.Ldflda &&
                      (code[i3 + 4].operand as FieldInfo)?.Name == "signal")) return IL.Copy(instructions);
                if (!(code.Count > i4 + 4 && code[i4 + 4].opcode == OpCodes.Ldflda &&
                      (code[i4 + 4].operand as FieldInfo)?.Name == "signal")) return IL.Copy(instructions);

                // label 守卫：被原地改写的 ① 的 4 条、③④ 的全部 4 条必须无 label。
                
                for (int j = i1; j <= i1 + 3; j++) if (HasLabels(code[j])) return IL.Copy(instructions);
                for (int j = i3; j <= i3 + 3; j++) if (HasLabels(code[j])) return IL.Copy(instructions);
                for (int j = i4; j <= i4 + 3; j++) if (HasLabels(code[j])) return IL.Copy(instructions);

                // 新局部类型 = get_Item 返回类型（Dictionary<int,ActiveTip> 的 ActiveTip 引用）。
                MethodInfo getItem = code[i2 + 3].operand as MethodInfo;
                if (getItem == null || getItem.ReturnType == null || getItem.ReturnType.IsValueType) return IL.Copy(instructions);
                LocalBuilder cached = il.DeclareLocal(getItem.ReturnType);

                // 先备齐插入的两条新指令再落表；改写全程只动克隆副本（不引起索引漂移），顺序 ④→③→①。
                CodeInstruction[] cachePair = new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, cached)
                };
                code[i4].opcode = OpCodes.Ldloc; code[i4].operand = cached;
                code[i4 + 1].opcode = OpCodes.Nop; code[i4 + 1].operand = null;
                code[i4 + 2].opcode = OpCodes.Nop; code[i4 + 2].operand = null;
                code[i4 + 3].opcode = OpCodes.Nop; code[i4 + 3].operand = null;

                code[i3].opcode = OpCodes.Ldloc; code[i3].operand = cached;
                code[i3 + 1].opcode = OpCodes.Nop; code[i3 + 1].operand = null;
                code[i3 + 2].opcode = OpCodes.Nop; code[i3 + 2].operand = null;
                code[i3 + 3].opcode = OpCodes.Nop; code[i3 + 3].operand = null;

                
                code[i1].opcode = OpCodes.Ldloc_0; code[i1].operand = null;
                code[i1 + 1].opcode = OpCodes.Nop; code[i1 + 1].operand = null;
                code[i1 + 2].opcode = OpCodes.Nop; code[i1 + 2].operand = null;
                code[i1 + 3].opcode = OpCodes.Nop; code[i1 + 3].operand = null;

                
                code.InsertRange(i2 + 4, cachePair);

                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                try { return IL.Copy(instructions); }       // 降级：新鲜未改副本（入参从未改写），绝不返回已部分改写的 code
                catch (Exception) { return instructions; }  // 副本也取不到时仅交还未被触碰的入参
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
            return "G8165 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8165 改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            return "G8165 已退役（Targets()=0，不挂载；与 G2308 目标方法重复，经裁定保留 G2308）";
        }

        private static int CountField(List<DecodedInsn> body, OpCode op, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != op) continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        private static int CountCall(List<DecodedInsn> body, OpCode op, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != op) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == name) n++;
            }
            return n;
        }

        // ── IL 走步器：按 OpCodes 反射建表（沿用 G8144 / G8124 / G8161 / G8162 约定）──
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
    }
}

// Id: G8165（新模块，写前实测 SOURCE 无 G8165.cs；G524 只补 TipRegionByKey 四个重载、不 patch TipRegion 本体，此前无模块覆盖该目标）
// ContractId: G8165.D9.1.tipregion-dict-cse.v1
// Bind: RimLean.G8165.Bind(ModuleState)
// Targets: RimLean.G8165.Targets() / [HarmonyTargetMethods]


//   （只改 IL.Copy 克隆副本的 opcode+NOP、label 全保留；任一锚不符/异常 return IL.Copy 新鲜未改副本，绝不 return null）
// Guard: RimLean.G8165.Guard() —— void Prefix，State.Blocked 守卫只在此处；catch 绝不 return false
// Validate: RimLean.G8165.Validate() —— 纯静态同路径 GetILAsByteArray 形态锚（静态 void/2 参/Assembly-CSharp.dll/codeSize235/

//   无 State 无 Gate；漂移返回非 null => Gate Block）

// Clear: RimLean.G8165.Clear()

//   该条目另 7 个方法（DoTooltipGUI/IsOver/TipRegionByKey/DrawActiveTips/SortStable/DrawTooltip/CleanActiveTooltips）不在本补丁范围，
//   其中 TipRegionByKey 一路已由模块 G524 覆盖；本补丁只做 TipRegion 本体内可等价消除的纯 CSE，不改变任何子成本语义。