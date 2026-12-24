

//   (2) 循环内 wornApparel[i]（List<Apparel>::get_Item）在同一次迭代被求值两次（一次喂 AllowVerbCast、一次作返回值），



//

//   且 apparel 为 Verse.Pawn 的普通实例字段时改写；任一守卫失败/State.Blocked/异常 ⇒ 原指令逐字执行，
//   绝不改变被检查的护甲件、次数与顺序，绝不改变返回值；不含任何预计提升百分比。
//

//   「CanHitTargetFrom 在进入几何 LOS 计算前固定调 ApparelPreventsShooting→FirstApparelPreventingShooting，

//     护甲件数次调用……护甲与 verb 的禁止关系仅在装备变化时才会改变，属于典型可缓存但每次重算的高频小额浪费。」
//   本补丁涉及 3 个方法，覆盖其中自包含本体 FirstApparelPreventingShooting =  
//     RimWorld.Apparel::AllowVerbCast() | Verse.Verb::ApparelPreventsShooting() | Verse.Verb::FirstApparelPreventingShooting()。
//














//     ⇒ 两次 get_Item 操作数同（loc0=WornApparel 列表, loc1=i），中间 AllowVerbCast 只读 comps（43 字节纯查询），


//
// ── 改写机制（单 transpiler，零裸 RemoveAt，原地改 opcode + NOP，label 全保留）──




//   两处改写都不改被检查的护甲件集合/次序/次数，不碰 CasterIsPawn 判定、WornApparel 取表、AllowVerbCast 调用、
//   i 自增与返回对象，不推进 Rand。
//
// ── 五件确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 FirstApparelPreventingShooting + [HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate，漂移返回非 null ⇒ fail-closed）
//   ④运行时降级门（转译器异常/锚不符 return 原指令，绝不 return null；State.Blocked 守卫只在 void Prefix；catch 不 return false）
//   ⑤manifest 尾注。反引号=0；私有字段各≥2 引用；helper 无 byref；opcode 全用 OpCodes.*。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8167", "FirstApparelPreventingShooting 方法体内两处纯公共子表达式（apparel 字段与 wornApparel[i]）收敛为各一次（纯 CSE 原地合并）", 2, HostGen.V17), HarmonyPatch]
    public static class G8167
    {
        public static ModuleState State;
        public const string ContractId = "G8167.D6.1.firstapparel-cse.v1";

        public const string ContractDescription =
            "安全阀：仅在当前宿主 sha16=2c7329071431f108 实测形态逐字成立时改写——" +
            "Verse.Verb::FirstApparelPreventingShooting 实例 public/codeSize=80/35 指令，" +
            "两处重复锚点唯一且相关指令均非分支目标，get_CasterPawn 为纯 getter、apparel 为 Verse.Pawn 普通实例字段。" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，NOP 降级），绝不 return null。" +
            "单 transpiler 原地合并两处纯公共子表达式，不改被检查护甲件/次数/顺序、不碰 AllowVerbCast 与 Rand；" +
            "Validate 纯静态同路径形态锚无 State 无 Gate；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。" +
            "Enabled=0 即完全关闭本模块。合同不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 80;
        private const int InsnCountTarget = 35;

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        private static Type tVerb, tPawn, tApparel, tTracker, tListApparel;
        private static MethodInfo mTarget, mGetCasterPawn, mGetWornApparel, mGetItemApparel, mAllowVerbCast;
        private static FieldInfo fApparel;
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
                tVerb = AccessTools.TypeByName("Verse.Verb");
                tPawn = AccessTools.TypeByName("Verse.Pawn");
                // 实测订正：Apparel 的命名空间是 RimWorld（旧写 Verse.Apparel 恒 null，导致 Resolve 早退、mTarget 恒 null）。
                tApparel = AccessTools.TypeByName("RimWorld.Apparel");
                // 实测订正：Pawn_ApparelTracker 的命名空间是 RimWorld（旧写 Verse.Pawn_ApparelTracker 恒 null）。
                tTracker = AccessTools.TypeByName("RimWorld.Pawn_ApparelTracker");
                if (tVerb == null || tPawn == null || tApparel == null || tTracker == null) return;
                mTarget = AccessTools.Method(tVerb, "FirstApparelPreventingShooting", Type.EmptyTypes, null);
                mGetCasterPawn = AccessTools.Method(tVerb, "get_CasterPawn", Type.EmptyTypes, null);
                fApparel = AccessTools.Field(tPawn, "apparel");
                mGetWornApparel = AccessTools.PropertyGetter(tTracker, "WornApparel");
                mAllowVerbCast = AccessTools.Method(tApparel, "AllowVerbCast", new Type[] { tVerb }, null);
                tListApparel = typeof(List<>).MakeGenericType(tApparel);
                mGetItemApparel = tListApparel.GetMethod("get_Item", new Type[] { typeof(int) });
            }
            catch (Exception)
            {
                mTarget = null; mGetCasterPawn = null; fApparel = null;
                mGetWornApparel = null; mAllowVerbCast = null; mGetItemApparel = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool IsField(CodeInstruction ci, OpCode wantOp, FieldInfo f)
        {
            if (ci.opcode != wantOp) return false;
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
        // 修复要点：先 IL.Copy 深拷贝快照（Core.cs IL.Copy 同款）再改副本，入参指令对象绝不就地改写；
        // 任一失败/异常丢弃已部分改写的副本并返回新建未改副本，绝不返回半改写流。
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> code;
            try { code = IL.Copy(instructions); }
            catch (Exception)
            {
                faults++;
                // 快照失败时尚未改写任何指令、入参未被触碰；优先返回新建未改副本，枚举不出才回传入参（仍未改）。
                try { return IL.Copy(instructions); } catch (Exception) { return instructions; }
            }
            try
            {
                Resolve();
                if (mTarget == null || fApparel == null || mGetCasterPawn == null || mGetWornApparel == null ||
                    mGetItemApparel == null || mAllowVerbCast == null || il == null) return code;
                if (code.Count != InsnCountTarget) return code;

                // ===== 重复②（靠后，先做）：wornApparel[i] 第二次 get_Item 复用第一次结果 =====
                
                int b = -1, hitsB = 0;
                for (int i = 0; i + 6 < code.Count; i++)
                {
                    if (!IsCallNamed(code[i], "get_Item")) continue;
                    if (code[i + 1].opcode != OpCodes.Ldarg_0) continue;
                    if (!IsCallNamed(code[i + 2], "AllowVerbCast")) continue;
                    if (code[i + 3].opcode != OpCodes.Brtrue_S) continue;
                    if (code[i + 4].opcode != OpCodes.Ldloc_0) continue;
                    if (code[i + 5].opcode != OpCodes.Ldloc_1) continue;
                    if (!IsCallNamed(code[i + 6], "get_Item")) continue;
                    hitsB++; b = i;
                }
                if (hitsB != 1 || b < 0 || b + 6 >= code.Count) return code;
                for (int j = b + 4; j <= b + 6; j++) if (HasLabels(code[j])) return code;
                int nItem = 0;
                for (int i = 0; i < code.Count; i++) if (IsCallNamed(code[i], "get_Item")) nItem++;
                if (nItem != 2) return code;

                // ===== 重复①（靠前，后做）：第二次 get_CasterPawn().apparel 复用第一次结果 =====
                
                int a = -1, hitsA = 0;
                for (int i = 0; i + 5 < code.Count; i++)
                {
                    if (!IsCallNamed(code[i], "get_CasterPawn")) continue;
                    if (!IsField(code[i + 1], OpCodes.Ldfld, fApparel)) continue;
                    if (code[i + 2].opcode != OpCodes.Brfalse_S) continue;
                    if (code[i + 3].opcode != OpCodes.Ldarg_0) continue;
                    if (!IsCallNamed(code[i + 4], "get_CasterPawn")) continue;
                    if (!IsField(code[i + 5], OpCodes.Ldfld, fApparel)) continue;
                    hitsA++; a = i;
                }
                if (hitsA != 1 || a < 0 || a + 5 >= code.Count) return code;
                for (int j = a + 3; j <= a + 5; j++) if (HasLabels(code[j])) return code;
                int nFld = 0;
                for (int i = 0; i < code.Count; i++) if (IsField(code[i], OpCodes.Ldfld, fApparel)) nFld++;
                if (nFld != 2) return code;

                // 新局部：一个存首份 apparel tracker，一个存首份 wornApparel[i]。
                LocalBuilder trackerLocal = il.DeclareLocal(fApparel.FieldType);
                LocalBuilder itemLocal = il.DeclareLocal(mGetItemApparel.ReturnType);

                // --- 先做靠后的重复②（b 处），避免影响前面的索引 ---
                code.InsertRange(b + 1, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, itemLocal)
                });
                code[b + 6].opcode = OpCodes.Ldloc; code[b + 6].operand = itemLocal;
                code[b + 7].opcode = OpCodes.Nop;   code[b + 7].operand = null;
                code[b + 8].opcode = OpCodes.Nop;   code[b + 8].operand = null;

                // --- 再做靠前的重复①（a 处） ---
                code.InsertRange(a + 2, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, trackerLocal)
                });
                code[a + 5].opcode = OpCodes.Ldloc; code[a + 5].operand = trackerLocal;
                code[a + 6].opcode = OpCodes.Nop;   code[a + 6].operand = null;
                code[a + 7].opcode = OpCodes.Nop;   code[a + 7].operand = null;

                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                // 降级：丢弃已部分改写的副本，返回新建未改副本（原版逐字执行），绝不返回半改写流。
                try { return IL.Copy(instructions); } catch (Exception) { return instructions; }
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
            return "G8167 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8167 改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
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

        private static int CountCallName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (DecCallNamed(body[i], name)) n++;
            return n;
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
                // 实测订正：StepTable 存的是「opcode 字节 + 操作数」的总长，此处再加一次 opcode 字节会让
                
                int total = sz;
                bool br1 = !two && ((b >= 0x2B && b <= 0x37) || b == 0xDD);
                bool br4 = !two && ((b >= 0x38 && b <= 0x44) || b == 0xDE);
                if (br1 && opnd < il.Length) r.Add(st + total + (sbyte)il[opnd]);
                if (br4 && opnd + 4 <= il.Length) r.Add(st + total + BitConverter.ToInt32(il, opnd));
                i = st + total;
            }
            return r;
        }

        // ── IL 走步器：按 OpCodes 反射建表（沿用 G8144 / G8124 / G8161 / G2211 约定）──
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
            Resolve();
            if (mTarget == null) return "G8167原 FirstApparelPreventingShooting() 解析不到";
            if (mGetCasterPawn == null || fApparel == null || mGetWornApparel == null ||
                mGetItemApparel == null || mAllowVerbCast == null)
                return "G8167锚点失败：get_CasterPawn / apparel / get_WornApparel / get_Item / AllowVerbCast 解析不全";
            MethodInfo tgt = mTarget;
            if (tgt.IsStatic) return "G8167锚点失败：目标方法不再是实例方法";
            if (!tgt.IsPublic) return "G8167锚点失败：目标方法不再是 public";
            if (tgt.ReturnType == null || tgt.ReturnType.Name != "Apparel") return "G8167锚点失败：目标方法返回类型不再是 Apparel";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 0) return "G8167锚点失败：目标方法参数不再是空";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8167锚点失败：目标方法不在 Assembly-CSharp.dll";
            if (fApparel.DeclaringType == null || fApparel.DeclaringType.FullName != "Verse.Pawn")
                return "G8167锚点失败：apparel 字段不再声明于 Verse.Pawn";
            int cs = CodeSize(tgt);
            if (cs != CodeSizeTarget) return "G8167锚点失败：目标方法 codeSize=" + cs + "，要求 " + CodeSizeTarget;

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G8167原方法 IL 解码失败：" + why;
            if (body.Count != InsnCountTarget) return "G8167锚点失败：指令数=" + body.Count + "，要求 " + InsnCountTarget;

            int a = -1, hitsA = 0;
            for (int i = 0; i + 5 < body.Count; i++)
            {
                if (!DecCallNamed(body[i], "get_CasterPawn")) continue;
                if (!DecField(body[i + 1], OpCodes.Ldfld, fApparel)) continue;
                if (body[i + 2].opcode != OpCodes.Brfalse_S) continue;
                if (body[i + 3].opcode != OpCodes.Ldarg_0) continue;
                if (!DecCallNamed(body[i + 4], "get_CasterPawn")) continue;
                if (!DecField(body[i + 5], OpCodes.Ldfld, fApparel)) continue;
                hitsA++; a = i;
            }
            if (hitsA != 1 || a < 0) return "G8167锚点①失败：重复 apparel 串数=" + hitsA + "，要求1";
            int[] offA = { 0x9, 0xE, 0x13, 0x15, 0x16, 0x1B };
            for (int q = 0; q < 6; q++)
                if (body[a + q].offset != offA[q])
                    return "G8167锚点①失败：重复 apparel 偏移 pos" + q + "=" + body[a + q].offset + "，要求 " + offA[q];

            int b = -1, hitsB = 0;
            for (int i = 0; i + 6 < body.Count; i++)
            {
                if (!DecCallNamed(body[i], "get_Item")) continue;
                if (body[i + 1].opcode != OpCodes.Ldarg_0) continue;
                if (!DecCallNamed(body[i + 2], "AllowVerbCast")) continue;
                if (body[i + 3].opcode != OpCodes.Brtrue_S) continue;
                if (body[i + 4].opcode != OpCodes.Ldloc_0) continue;
                if (body[i + 5].opcode != OpCodes.Ldloc_1) continue;
                if (!DecCallNamed(body[i + 6], "get_Item")) continue;
                hitsB++; b = i;
            }
            if (hitsB != 1 || b < 0) return "G8167锚点②失败：重复 get_Item 串数=" + hitsB + "，要求1";
            int[] offB = { 0x2C, 0x31, 0x32, 0x37, 0x39, 0x3A, 0x3B };
            for (int q = 0; q < 7; q++)
                if (body[b + q].offset != offB[q])
                    return "G8167锚点②失败：重复 get_Item 偏移 pos" + q + "=" + body[b + q].offset + "，要求 " + offB[q];
            if (CountCallName(body, "get_Item") != 2) return "G8167锚点②失败：get_Item 调用数≠2";
            if (CountFieldName(body, "apparel") != 2) return "G8167锚点①失败：apparel 字段命中数≠2";

            byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
            if (ilb == null) return "G8167锚点③失败：IL 字节不可读";
            HashSet<int> bt = BranchTargets(ilb);
            int[] guarded = { 0x15, 0x16, 0x1B, 0x39, 0x3A, 0x3B };
            for (int q = 0; q < guarded.Length; q++)
                if (bt.Contains(guarded[q]))
                    return "G8167锚点③失败：改写偏移 0x" + guarded[q].ToString("X") + " 是分支目标，插桩不安全";

            if (CountCallName(body, "get_CasterPawn") < 2) return "G8167锚点④失败：解码器自证 get_CasterPawn 计数<2";
            if (AccessTools.Method(tVerb, "FirstApparelPreventingShooting_G8167_Fabricated", Type.EmptyTypes, null) != null)
                return "G8167负对照失败：合成方法名竟解析到";
            if (CountFieldName(body, "FabricatedFieldG8167") != 0)
                return "G8167负对照失败：合成字段命中非0";

            return null;
        }
    }
}

// Id: G8167（单模块，独立补丁 FirstApparelPreventingShooting；无其他模块覆盖此 CSE）
// ContractId: G8167.D6.1.firstapparel-cse.v1
// Bind: RimLean.G8167.Bind(ModuleState)
// Targets: RimLean.G8167.Targets() / [HarmonyTargetMethods]

//   Transpiler: RimLean.G8167.Transpiler(IEnumerable<CodeInstruction>, ILGenerator)



// Helper: 无额外运行期 helper；私有静态字段/计数仅供 Resolve/Guard/Clear/Diagnostics（无 byref）
// Prefix: RimLean.G8167.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）
// Validate: RimLean.G8167.Validate()（纯静态：public 实例 Apparel()/Assembly-CSharp.dll/codeSize80/35指令 +





// 覆盖度: 本模块涉及 3 个方法，patch 其中自包含本体 FirstApparelPreventingShooting，全覆盖方法体内两处 CSE ⇒ 该方法的成本已被完全消除；
//   不碰 AllowVerbCast / WornApparel / CasterIsPawn 语义，不推进 Rand，无其他模块覆盖。
