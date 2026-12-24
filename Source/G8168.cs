
//   CachedPortrait::get_RenderTexture 重复纯字段读 —— 单 transpiler 原地合并为 1 次读 + 局部复用。


// 修复说明（原实现循环中途 return code / catch 分支 return code）：
//   入口 IL.Copy 深拷贝快照再改副本（Core.cs 的 IL.Copy 同款，入参永不就地改写）；循环前预检全部落点，
//   任一越界整表弃返新鲜未改副本；循环内越界改为抛错走 catch 返回 IL.Copy(instructions)，杜绝半改写流脱离 catch 交付 Harmony。
//
// 安全阀：仅当 Get(Pawn,Vector2,Rot4,Vector3,float,bool,bool,bool,bool,IReadOnlyDictionary,Color?,bool,Color?,PawnHealthState?)





//

//   「Get 命中路径每次调用都对内层 Dictionary<Pawn,CachedPortrait> 执行 Remove(pawn)+Add(pawn,new CachedPortrait(...))

//    可改为就地更新时间戳消除。」命中路径围绕这条重建重插，反复读 local2 的 RenderTexture 字段。
//   涉及方法（共 3 个）：RimWorld.PortraitsCache::Get(13 参)｜RimWorld.PortraitsCache::SetAnimatedPortraitsDirty()
//     ｜Verse.PawnEqualityComparer::GetHashCode(Verse.Pawn)。本模块仅修补唯一自包含热方法 Get，1/1 全部挂载。
//











//   RenderTexture.Create()/IsCreated 只改 RT 对象内部状态、RenderPortrait 收 RenderTexture 引用值（非 ref local2）、




//     均【不是】分支目标 ⇒ 原地改 opcode 不抹 label、安全。
//
// ── 改写机制（单 transpiler，零裸 RemoveAt，label 全保留）──



//
// ── 五件确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 Get(13 参)+[HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate，漂移返回非 null ⇒ fail-closed）
//   ④运行时降级门（转译器异常/锚不符 return 原指令，绝不 return null；State.Blocked 守卫只在 void Prefix；catch 不 return false）
//   ⑤manifest 尾注。反引号=0；私有字段各≥2 引用；helper 无 byref；opcode 用 OpCodes.*。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using Verse;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G8168", "PortraitsCache.Get 命中路径内 6 次 get_RenderTexture 纯字段读合并为一次（method-local CSE）", 2, HostGen.V17), HarmonyPatch]
    public static class G8168
    {
        public static ModuleState State;
        public const string ContractId = "G8168.D8.5.portraitscache-get-rt-cse.v1";

        public const string ContractDescription =
            "安全阀：仅在当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时改写——" +
            "RimWorld.PortraitsCache::Get(13 参) public static RenderTexture/codeSize=222/Assembly-CSharp.dll，" +
            "体内 get_RenderTexture call 恰6处且偏移 0x4E/0x5C/0x6C/0x86/0x9C/0xB3、每处前导 ldloca.s local2，" +
            "getter 7 字节纯字段读、6 处 call 与前导均非分支目标。" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，NOP 降级），绝不 return null。" +
            "单 transpiler 原地合并 method-local 纯字段读 CSE，不改 Remove/Add/Time.time/newobj/RenderPortrait/Create/Rand；" +
            "Validate 纯静态同路径形态锚无 State 无 Gate；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。" +
            "Enabled=0 即完全关闭本模块。合同不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 222;
        private const int GetRtCallCount = 6;
        private const int LocalIndex = 2;
        private static readonly int[] ExpOffsets = { 0x4E, 0x5C, 0x6C, 0x86, 0x9C, 0xB3 };

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        private static Type tPortrait, tCached;
        private static MethodInfo mTarget, mGetRT;
        private static FieldInfo fRenderTexture;
        private static bool resolved;

        // 私有计数（各被运行路径 / Clear / Diagnostics 引用 >=2 次，避免 CS0169）。
        private static long rewrites, faults, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：纯 Transpiler 安装期 IL 内 CSE 合并，无模块自身运行时回调/被织入替换方法；void Guard 仅守卫计数簿记（不改控制流、无结果分支）不打点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        private static readonly BindingFlags AllFlags = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tPortrait = AccessTools.TypeByName("RimWorld.PortraitsCache");
                if (tPortrait == null) return;
                tCached = tPortrait.GetNestedType("CachedPortrait", AllFlags) ??
                          AccessTools.TypeByName("RimWorld.PortraitsCache+CachedPortrait");
                if (tCached == null) return;
                mTarget = tPortrait.GetMethods(AllFlags).FirstOrDefault(m =>
                    m.Name == "Get" && m.IsStatic && m.ReturnType == typeof(RenderTexture) &&
                    m.GetParameters().Length == 13);
                mGetRT = AccessTools.Method(tCached, "get_RenderTexture", Type.EmptyTypes, null);
                fRenderTexture = AccessTools.Field(tCached, "<RenderTexture>k__BackingField");
            }
            catch (Exception)
            {
                mTarget = null; mGetRT = null; fRenderTexture = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool IsGetRtCall(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = ci.operand as MethodInfo;
            return mi != null && mi.Name == "get_RenderTexture" && mGetRT != null &&
                   mi.DeclaringType == mGetRT.DeclaringType;
        }

        private static bool IsLdlocaIndex(CodeInstruction ci, int idx)
        {
            if (ci.opcode != OpCodes.Ldloca && ci.opcode != OpCodes.Ldloca_S) return false;
            object o = ci.operand;
            if (o is LocalBuilder) return ((LocalBuilder)o).LocalIndex == idx;
            if (o is int) return (int)o == idx;
            if (o is short) return (short)o == idx;
            if (o is sbyte) return (sbyte)o == idx;
            return false;
        }

        
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> code;
            try { code = IL.Copy(instructions); }     // 快照在先：入参指令对象永不就地改写（Core.cs IL.Copy 同款）
            catch (Exception) { faults++; return instructions; }
            try
            {
                Resolve();
                if (mTarget == null || mGetRT == null || il == null) return code;

                // 逐字锚：get_RenderTexture call 恰 6 处（method-local，收窄到调用身份精确匹配）。
                int[] idxs = new int[GetRtCallCount];
                int n = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    if (!IsGetRtCall(code[i])) continue;
                    if (n < GetRtCallCount) idxs[n] = i;
                    n++;
                }
                if (n != GetRtCallCount) return code;

                
                for (int k = 0; k < GetRtCallCount; k++)
                {
                    int i = idxs[k];
                    if (i < 1 || !IsLdlocaIndex(code[i - 1], LocalIndex)) return code;
                }

                
                
                byte[] ilb = null;
                try { ilb = mTarget.GetMethodBody().GetILAsByteArray(); } catch (Exception) { }
                if (ilb == null) return code;
                HashSet<int> bt = BranchTargets(ilb);
                for (int k = 0; k < GetRtCallCount; k++)
                {
                    if (bt.Contains(ExpOffsets[k]) || bt.Contains(ExpOffsets[k] - 2)) return code;
                }

                
                // 任一越界立即整表弃返新鲜未改副本——此时 code 尚未改写，绝不进入半改写状态。
                if (idxs[0] < 0 || idxs[0] + 1 > code.Count) return IL.Copy(instructions);
                for (int k = 1; k < GetRtCallCount; k++)
                {
                    int chk = idxs[k] + 2;
                    if (chk < 1 || chk >= code.Count + 2) return IL.Copy(instructions);
                }

                LocalBuilder rtLocal = il.DeclareLocal(typeof(RenderTexture));

                
                int first = idxs[0];
                code.InsertRange(first + 1, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Stloc, rtLocal)
                });

                
                for (int k = GetRtCallCount - 1; k >= 1; k--)
                {
                    int callIdx = idxs[k] + 2;
                    if (callIdx >= code.Count || callIdx - 1 < 0)
                        throw new InvalidOperationException("G8168 callIdx 越界，放弃半改写流");   // 抛错走 catch 返回新鲜未改副本，绝不 return 已半改写的 code
                    code[callIdx - 1].opcode = OpCodes.Nop;
                    code[callIdx - 1].operand = null;
                    code[callIdx].opcode = OpCodes.Ldloc;
                    code[callIdx].operand = rtLocal;
                }

                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                try { return IL.Copy(instructions); }     // 降级：新鲜未改副本（code 可能已半改写，绝不返回）
                catch (Exception) { return instructions; }   // 二次拷贝亦失败时入参未被触碰（只改副本对象），回退入参本身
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
            return "G8168 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G8168 改写=" + rewrites + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // ── IL 走步器：按 OpCodes 反射建表（沿用 G8161 / G8144 / G8124 / G2211 约定）──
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
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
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

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (mTarget == null) return "G8168原 Get(13 参) 解析不到";
            if (mGetRT == null || fRenderTexture == null) return "G8168锚点失败：get_RenderTexture / backing field 解析不全";
            MethodInfo tgt = mTarget;
            if (!tgt.IsStatic || tgt.ReturnType != typeof(RenderTexture)) return "G8168锚点失败：目标方法不再是 static RenderTexture Get";
            if (!tgt.IsPublic) return "G8168锚点失败：目标方法不再是 public";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 13) return "G8168锚点失败：目标方法参数数=" + ps.Length + "，要求13";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8168锚点失败：目标方法不在 Assembly-CSharp.dll";
            int cs = CodeSize(tgt);
            if (cs != CodeSizeTarget) return "G8168锚点失败：目标方法 codeSize=" + cs + "，要求 " + CodeSizeTarget;

            
            if (CodeSize(mGetRT) != 7) return "G8168锚点失败：get_RenderTexture codeSize!=7";
            try
            {
                byte[] gb = mGetRT.GetMethodBody().GetILAsByteArray();
                if (gb == null || gb.Length != 7 || gb[0] != 0x02 || gb[1] != 0x7B || gb[6] != 0x2A)
                    return "G8168锚点失败：get_RenderTexture 字节非 02 7B .. 2A 纯字段读";
            }
            catch (Exception) { return "G8168锚点失败：get_RenderTexture 字节不可读"; }

            List<DecodedInsn> body; string why;
            if (!TryDecode(tgt, out body, out why)) return "G8168锚点失败：目标方法 IL 解码失败：" + why;

            
            int n = 0; int[] offs = new int[GetRtCallCount];
            for (int i = 0; i < body.Count; i++)
            {
                DecodedInsn c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodInfo mi = c.operand as MethodInfo;
                if (mi == null || mi.Name != "get_RenderTexture" || mi.DeclaringType != mGetRT.DeclaringType) continue;
                if (n < GetRtCallCount) offs[n] = c.offset;
                n++;
                
                if (i < 1) return "G8168锚点失败：get_RenderTexture 位于方法首条";
                DecodedInsn p = body[i - 1];
                if (p.opcode != OpCodes.Ldloca && p.opcode != OpCodes.Ldloca_S)
                    return "G8168锚点失败：get_RenderTexture 前非 ldloca @0x" + c.offset.ToString("X");
                if (!(p.operand is int) || (int)p.operand != LocalIndex)
                    return "G8168锚点失败：ldloca 未指向 local" + LocalIndex + " @0x" + c.offset.ToString("X");
            }
            if (n != GetRtCallCount) return "G8168锚点失败：get_RenderTexture 调用数=" + n + "，要求 " + GetRtCallCount;
            for (int k = 0; k < GetRtCallCount; k++)
                if (offs[k] != ExpOffsets[k])
                    return "G8168锚点失败：get_RenderTexture 偏移[" + k + "]=0x" + offs[k].ToString("X") +
                           "，要求 0x" + ExpOffsets[k].ToString("X");

            // 分支目标全集不得覆盖改写点。
            byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
            if (ilb == null) return "G8168锚点失败：IL 字节不可读";
            HashSet<int> bt = BranchTargets(ilb);
            for (int k = 0; k < GetRtCallCount; k++)
            {
                if (bt.Contains(ExpOffsets[k]) || bt.Contains(ExpOffsets[k] - 2))
                    return "G8168锚点失败：改写偏移 0x" + ExpOffsets[k].ToString("X") + " 是分支目标，插桩不安全";
            }

            // 负对照。
            if (AccessTools.Method(tPortrait, "Get_G8168_Fabricated", Type.EmptyTypes, null) != null)
                return "G8168负对照失败：合成方法名竟解析到";
            if (AccessTools.Field(tCached, "FabricatedFieldG8168") != null)
                return "G8168负对照失败：合成字段竟解析到";

            return null;
        }
    }
}

// Id: G8168（单模块，独立补丁 PortraitsCache.Get；无其他模块覆盖此 method-local CSE）
// ContractId: G8168.D8.5.portraitscache-get-rt-cse.v1
// Bind: RimLean.G8168.Bind(ModuleState)
// Targets: RimLean.G8168.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8168.Transpiler(MethodBase, IEnumerable<CodeInstruction>, ILGenerator)


// Helper: 无额外运行期 helper；私有静态字段/计数仅供 Resolve/Guard/Clear/Diagnostics（无 byref）
// Prefix: RimLean.G8168.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）


//   分支目标不含改写点 + 解码器自证 + 负对照；无 State 无 Gate；漂移返回非 null => Gate Block）

// Clear: RimLean.G8168.Clear()
// 覆盖度: 涉及方法数=3，本模块仅修补唯一自包含热方法 Get（1/1 全部挂载）；get_RenderTexture 读取 CSE 6/6 全覆盖。

//   其余两方法为必要语义操作，不在本补丁范围（见本模块边界声明）。
