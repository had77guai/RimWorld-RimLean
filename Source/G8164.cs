
//   双趟 for 循环，每趟同一 hediffs[i] 被 get_Item 取两次——第一次读 .def 与入参比较，第二次取 .CurStage；

//


//
// ── 选定信息 ──

//   目标方法（方法数=3，本条只挂 GetHungerRateFactor 一处、self-contained）= Verse.HediffSet::GetHungerRateFactor。
//   选定理由 = 成本主体完整落在单个目标方法内、纯读无写、双趟各自存在 get_Item 纯公共子表达式，
//   与 G8161（单方法内消两处纯 CSE）同型；非调用方/跨方法链/多方法并列/纯计算叶子/门控顺序敏感/Rand/既有模块覆盖。
//

//   背景：HediffSet 的 GetHungerRateFactor 与 RestFallFactor 未入缓存族，每次调用对 hediffs 做 factor 连乘 + offset 累加。


//   ⚠ 覆盖陈述：本补丁只消「每趟重复的 get_Item」这一等价 CSE，不合并两趟（offset 在全部乘法之后累加，
//     两趟合并会改变 (∏a)+Σo 的运算次序、非等价，故不动），不缓存跨帧值（无现成失效钩子且方法写需求率，
//     帧级缓存有陈旧风险）。故记【部分覆盖（CSE 面）】，不宣称消掉整条两轮遍历成本。
//



//   公共实例 float(HediffDef)（sig 20 01 0c 12 85 cc，HasThis/1 参/HediffDef/r4）。











//
// ── 改写机制（单 transpiler，零裸 RemoveAt，label 全保留）──


//   净栈一致（+1 Hediff 供 get_CurStage），不改 hediffs[i] 集合/次序/次数、不碰 CurStage/Max、不推进 Rand。
//
// ── 关键确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 GetHungerRateFactor(HediffDef) + [HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate，漂移返回非 null ⇒ fail-closed）
//   ④运行时降级门（异常/锚不符 return 原指令，绝不 return null；State.Blocked 守卫只在 void Prefix；catch 不 return false）
//   ⑤模块清单尾注已核。反引号=0；私有字段各≥2 引用；helper 无 byref；核分支目标禁裸 RemoveAt 抹 label；opcode 用 OpCodes.*。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8164", "HediffSet.GetHungerRateFactor 双趟各自重复的 get_Item 收敛为各一次（纯 CSE 原地合并）", 2, HostGen.V17), HarmonyPatch]
    public static class G8164
    {
        public static ModuleState State;
        public const string ContractId = "G8164.D7.3.hungerratefactor-getitem-cse.v1";

        public const string ContractDescription =
            "安全阀：仅在目标宿主 sha16=11d7c9faf52be229 实测形态逐字成立时改写——" +
            "Verse.HediffSet::GetHungerRateFactor(Verse.HediffDef) 公共实例 float/codeSize=165/Assembly-CSharp.dll，" +
            "体内两处『ldarg.0/... hediffs/.../get_Item + 紧跟 get_CurStage』四连唯一，且被改写四连与插入后续均非分支目标。" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，NOP 降级），绝不 return null。" +
            "单 transpiler 原地合并两处纯公共子表达式（每趟第②次 get_Item 复用第①次结果），" +
            "不改 hediffs[i] 集合/次序/次数、不碰 CurStage/Max、不合并两趟、不推进 Rand。" +
            "Validate 纯静态同路径形态锚无 State 无 Gate；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。" +
            "Enabled=0 即完全关闭本模块。合同不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 165;

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        private static Type tHediffSet, tHediffDef;
        private static MethodInfo mTarget;
        private static FieldInfo fHediffs;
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
                tHediffSet = AccessTools.TypeByName("Verse.HediffSet");
                tHediffDef = AccessTools.TypeByName("Verse.HediffDef");
                if (tHediffSet == null || tHediffDef == null) return;
                mTarget = AccessTools.Method(tHediffSet, "GetHungerRateFactor", new Type[] { tHediffDef }, null);
                fHediffs = AccessTools.Field(tHediffSet, "hediffs");
            }
            catch (Exception)
            {
                mTarget = null; fHediffs = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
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
        private static bool IsLdlocAny(CodeInstruction ci)
        {
            return ci.opcode == OpCodes.Ldloc_1 || ci.opcode == OpCodes.Ldloc_3;
        }

        // ── 唯一改写体：两处原地合并，零裸 RemoveAt，label 全保留 ──
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // 先 IL.Copy 快照（pristine），再在克隆副本（code）上构建完整结果；
            // 任一步抛错/锚不符只弃克隆、返回未改快照，绝不把半改写流（s2 已合并、s1 未合并）交付 Harmony，
            // 且全程不就地改写入参 instructions 的指令对象。四步全部成功才整表返回 code。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            List<CodeInstruction> code;
            try { code = IL.Copy(pristine); }
            catch (Exception) { faults++; return pristine; }
            try
            {
                Resolve();
                if (mTarget == null || fHediffs == null || il == null) return pristine;

                
                
                
                List<int> firsts = new List<int>();
                List<int> seconds = new List<int>();
                for (int i = 0; i + 4 < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Ldarg_0) continue;
                    if (!IsField(code[i + 1], fHediffs)) continue;
                    if (!IsLdlocAny(code[i + 2])) continue;
                    if (!IsCallNamed(code[i + 3], "get_Item")) continue;
                    if (code[i + 4].opcode == OpCodes.Ldfld)
                    {
                        FieldInfo fd = code[i + 4].operand as FieldInfo;
                        if (fd != null && fd.Name == "def") firsts.Add(i);
                    }
                    else if (IsCallNamed(code[i + 4], "get_CurStage")) seconds.Add(i);
                }
                // 期望两趟各一：firsts=[趟1首,趟2首]、seconds=[趟1次,趟2次]，共各2处且严格交错。
                if (firsts.Count != 2 || seconds.Count != 2) return pristine;
                firsts.Sort(); seconds.Sort();
                int f1 = firsts[0], f2 = firsts[1], s1 = seconds[0], s2 = seconds[1];
                if (!(f1 < s1 && s1 < f2 && f2 < s2)) return pristine;
                // 被改写的四条 + 插入点后续均不得带 label（防抹分支目标）。
                int[] touched = { f1 + 3, f1 + 4, s1, s1 + 1, s1 + 2, s1 + 3, f2 + 3, f2 + 4, s2, s2 + 1, s2 + 2, s2 + 3 };
                for (int q = 0; q < touched.Length; q++)
                    if (touched[q] >= code.Count || HasLabels(code[touched[q]])) return pristine;

                // 新局部类型 = hediffs 元素类型（List<Hediff> => Hediff）。
                Type elem = null;
                try { if (fHediffs.FieldType.IsGenericType) elem = fHediffs.FieldType.GetGenericArguments()[0]; }
                catch (Exception) { }
                if (elem == null) elem = typeof(Hediff);
                LocalBuilder locA = il.DeclareLocal(elem);
                LocalBuilder locB = il.DeclareLocal(elem);

                // 自高到低处理，避免索引漂移：s2 替换 → f2 插桩 → s1 替换 → f1 插桩。
                ReplaceFour(code, s2, locB);
                InsertDup(code, f2 + 3, locB);          // 趟2 第①次 get_Item 之后
                ReplaceFour(code, s1, locA);
                InsertDup(code, f1 + 3, locA);          // 趟1 第①次 get_Item 之后

                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                return pristine;                             // 降级：弃半改写克隆，快照逐字执行
            }
        }

        
        private static void ReplaceFour(List<CodeInstruction> code, int i, LocalBuilder loc)
        {
            List<Label> labels = code[i].labels;
            code[i].opcode = OpCodes.Ldloc;
            code[i].operand = loc;
            if (labels != null) code[i].labels = labels;
            for (int k = 1; k <= 3; k++)
            {
                code[i + k].opcode = OpCodes.Nop;
                code[i + k].operand = null;
            }
        }
        
        private static void InsertDup(List<CodeInstruction> code, int gi, LocalBuilder loc)
        {
            code.InsertRange(gi + 1, new CodeInstruction[]
            {
                new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Stloc, loc)
            });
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
            return "G8164 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8164 改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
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
                int total = sz;
                bool br1 = !two && ((b >= 0x2B && b <= 0x37) || b == 0xDD);
                bool br4 = !two && ((b >= 0x38 && b <= 0x44) || b == 0xDE);
                if (br1 && opnd < il.Length) r.Add(st + total + (sbyte)il[opnd]);
                if (br4 && opnd + 4 <= il.Length) r.Add(st + total + BitConverter.ToInt32(il, opnd));
                i = st + total;
            }
            return r;
        }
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
                    if (i + 1 >= ilb.Length || !OpByValue.ContainsKey((short)(0xFE00 | ilb[i + 1])))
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
            Resolve();
            if (mTarget == null) return "G8164原 GetHungerRateFactor(HediffDef) 解析不到";
            if (fHediffs == null) return "G8164锚点失败：hediffs 字段解析不到";
            MethodInfo tgt = mTarget;
            if (tgt.IsStatic || tgt.ReturnType != typeof(float)) return "G8164锚点失败：靶法不再是实例 float";
            if (!tgt.IsPublic) return "G8164锚点失败：靶法不再是 public";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != tHediffDef) return "G8164锚点失败：靶法参数不再是 (HediffDef)";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8164锚点失败：靶法不在 Assembly-CSharp.dll";
            int cs = CodeSize(tgt);
            if (cs != CodeSizeTarget) return "G8164锚点失败：靶法 codeSize=" + cs + "，要求 " + CodeSizeTarget;

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G8164原方法 IL 解码失败：" + why;

            
            List<int> firsts = new List<int>(), seconds = new List<int>();
            int[] offsFirst = { 0x0A, 0x52 }, offsSecond = { 0x1E, 0x66 };
            for (int i = 0; i + 4 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldarg_0) continue;
                if (!DecField(body[i + 1], OpCodes.Ldfld, fHediffs)) continue;
                OpCode lc = body[i + 2].opcode;
                if (lc != OpCodes.Ldloc_1 && lc != OpCodes.Ldloc_3) continue;
                if (!DecCallNamed(body[i + 3], "get_Item")) continue;
                if (body[i + 4].opcode == OpCodes.Ldfld)
                {
                    FieldInfo fd = body[i + 4].operand as FieldInfo;
                    if (fd != null && fd.Name == "def") firsts.Add(i);
                }
                else if (DecCallNamed(body[i + 4], "get_CurStage")) seconds.Add(i);
            }
            if (firsts.Count != 2 || seconds.Count != 2)
                return "G8164锚点失败：get_Item 首/次串数=" + firsts.Count + "/" + seconds.Count + "，要求 2/2";
            firsts.Sort(); seconds.Sort();
            for (int q = 0; q < 2; q++)
            {
                if (body[firsts[q]].offset != offsFirst[q])
                    return "G8164锚点失败：首串偏移 pos" + q + "=" + body[firsts[q]].offset + "，要求 " + offsFirst[q];
                if (body[seconds[q]].offset != offsSecond[q])
                    return "G8164锚点失败：次串偏移 pos" + q + "=" + body[seconds[q]].offset + "，要求 " + offsSecond[q];
            }
            if (!(firsts[0] < seconds[0] && seconds[0] < firsts[1] && firsts[1] < seconds[1]))
                return "G8164锚点失败：两趟串未严格交错";

            
            byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
            if (ilb == null) return "G8164锚点失败：IL 字节不可读";
            HashSet<int> bt = BranchTargets(ilb);
            int[] guarded = { 0x1E, 0x1F, 0x24, 0x25, 0x66, 0x67, 0x6C, 0x6D, 0x16, 0x5E };
            for (int q = 0; q < guarded.Length; q++)
                if (bt.Contains(guarded[q]))
                    return "G8164锚点失败：改写偏移 0x" + guarded[q].ToString("X") + " 是分支目标，插桩不安全";

            // 负对照。
            if (AccessTools.Method(tHediffSet, "GetHungerRateFactor_G8164_Fabricated", Type.EmptyTypes, null) != null)
                return "G8164负对照失败：合成方法名竟解析到";
            return null;
        }
    }
}

// Id: G8164（单模块，独立补丁 GetHungerRateFactor；无既有模块覆盖此 CSE）
// ContractId: G8164.D7.3.hungerratefactor-getitem-cse.v1
// Bind: RimLean.G8164.Bind(ModuleState)
// Targets: RimLean.G8164.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8164.Transpiler(MethodBase, IEnumerable<CodeInstruction>, ILGenerator)



// Helper: ReplaceFour/InsertDup 仅整理 CodeInstruction（无 byref）；私有计数仅供 Resolve/Guard/Clear/Diagnostics
// Prefix: RimLean.G8164.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）


// Validate: 纯静态同路径形态锚（解码器自证 + 负对照；无 State 无 Gate；漂移返回非 null => Gate Block）

// Clear: RimLean.G8164.Clear()
// 覆盖度: 部分覆盖（CSE 面）——目标成本含两轮遍历+CurStage 线性扫，本补丁只消每趟重复的 get_Item（等价 CSE），
//   不合并两趟（offset 在全部乘法后累加，合并改变 (∏a)+Σo 运算次序、非等价），不做帧缓存（无失效钩子且写需求率、有陈旧风险）。
//   故只记 CSE 部分覆盖，不宣称消掉整条两轮遍历成本；不碰 CurStage/Max/Rand。
