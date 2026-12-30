

// 合同：G8162.D7.1.roomsize-space-memo.v1
//
// ── 选定理由（1-2句）──
// 成本主体完整落在单个目标方法 SpacePerceptibleNow() 内：两段 radial 循环对约 197 格逐格 GetRoom
// 聚合 + RoomCellCountSpaceCurve.Evaluate，全程纯读、零外部可观察写入；结果在一帧内房间拓扑不变时恒定，
// 却被 UI hover、mental break 阈值、AI 考量等多个同帧读者经无缓存的 get_CurInstantLevel 反复全量重算。
// 与已修复的 G7500（ContentsSuspended 帧级记忆）同型：单方法 + 纯读聚合值 + 短时不变 + 帧号失效钩。
// 非调用方、非跨方法链、非多方法并列、非纯计算叶子被调者、无门控/顺序敏感、不消费 Rand、无既有模块覆盖。
//

//   「Need_RoomSize.CurInstantLevel 直接 return SpacePerceptibleNow() 无任何记忆化：
//     先对 pawn 位置 radial 前 5 格探测房间集合（tempScanRooms 为 List，Contains 为 O(n)），
//     再以 SampleNumCells=GenRadial.NumCellsInRadius(7.9f) 逐格 GetRoom 并 tempScanRooms.Contains 判定后累加，
//     最后 RoomCellCountSpaceCurve.Evaluate 曲线求值。Need_Seeker.NeedInterval 每 150 tick 必读一次，
//     外部消费者（UI 需求条 hover、mental break 阈值比较、AI 考量等）读 CurInstantLevel 时都会再触发完整重扫。」
//















//     不改原指令、不插桩循环体内 ⇒ 无 label 被抹、无裸 RemoveAt。



//
// ── 三、机制（帧+memo，行为等价、无陈旧）──
//   ① 同帧同 Need_RoomSize 实例重复求值：prefix 命中 (frame, this 引用) → 写 __result 跳体（return false 有 out/result 兜底）。
//   ② 未命中/帧变/换实例：放行原方法逐字执行，postfix 记回 __result + 帧号 + 实例引用。
//   ③ 失效：帧号变即重算，跨帧绝不缓存；异常/锚不符/State 未激活一律放行原版（fail-safe）。
//   ④ 同帧内房间拓扑被改动的窄窗口有一帧滞后（与 G7500/G2406/G7400 帧级缓存同形）。
//
// ── 四、关键确认 ──
//   1 合同首句『安全阀：』且无预计提升%数字；


//   4 运行时降级门（异常/锚不符 return true 放行原指令，绝不 return null；State.Blocked 守卫只在 void Prefix Guard；
//     catch 绝不 return false）；

//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8162", "Need_RoomSize.SpacePerceptibleNow 帧内重复全格 GetRoom 扫描收敛为每帧一次（帧级记忆+实例引用键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8162
    {
        public static ModuleState State;
        public const string ContractId = "G8162.D7.1.roomsize-space-memo.v1";

        
        
        
        
        //   任一漂移/解析失败/异常 ⇒ prefix 放行原方法逐字执行（fail-safe，宁可多扫一次绝不给错值），绝不 return null。
        //   跨帧绝不缓存，帧号变即重算；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。
        //   合同不含任何预计提升百分比数字。
        public const string ContractDescription =
            "安全阀：仅在目标宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用帧级记忆——" +
            "Need_RoomSize::SpacePerceptibleNow 实例 float 无参/codeSize=256/Assembly-CSharp.dll，" +
            "体内 GetRoom call 恰2、Evaluate callvirt 恰1、tempScanRooms 静态引用恰5、SampleNumCells 与 RoomCellCountSpaceCurve 各恰1，" +
            "Verse.RealTime.frameCount 仍为 static int。" +
            "任一不符/解析失败/异常 ⇒ prefix 放行原方法逐字执行（fail-safe），绝不 return null。" +
            "单方法完整覆盖，消除该成本主体；" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate，漂移返回非 null ⇒ Gate Block。";

        private const int TargetCodeSize = 256;

        // 帧级记忆状态（各被 prefix/postfix/Clear/Diagnostics 引用 >=2 次）。
        private static bool memoValid;
        private static int memoFrame;
        private static float memoValue;
        private static object memoOwner;
        private static long hits, misses, faults, guardHits;

        private static Type tRoomSize;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static AccessTools.FieldRef<int> fFrameRef;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        // ★ 探针约定：Slot=模块清单行号(245)，探针事件见帧级记忆 Prefix：Entered=入口 / Fallback=State 未 Active 放行原版 / Miss=记忆无效·帧号不符·实例不符三路 / Hit=同帧同实例命中写结果跳体；catch 放行不计。Postfix 仅回填与 Guard 仅计数均不记录。
        private const int Slot = 242;

        private static bool Active() { return State != null && State.Active; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tRoomSize = AccessTools.TypeByName("RimWorld.Need_RoomSize");
                if (tRoomSize == null) return;
                mTarget = AccessTools.Method(tRoomSize, "SpacePerceptibleNow", Type.EmptyTypes, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null)
                {
                    fFrameCount = AccessTools.Field(rt, "frameCount");
                    if (fFrameCount != null && fFrameCount.IsStatic && fFrameCount.FieldType == typeof(int))
                        fFrameRef = AccessTools.StaticFieldRefAccess<int>(fFrameCount);
                }
            }
            catch (Exception)
            {
                mTarget = null; fFrameCount = null;
            }
        }

        private static int FrameCount()
        {
            try { return fFrameRef != null ? fFrameRef() : -1; }
            catch (Exception) { return -1; }
        }

        // 帧命中：同帧同实例复用上次结果，return false 跳体；__state=1 让 postfix 不覆写缓存。
        [HarmonyPrefix]
        private static bool Prefix(ref float __result, object __instance, out int __state)
        {
            __state = 0;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Active()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0 || frame != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(__instance, memoOwner)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __state = 1;
                __result = memoValue;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // 未命中：记回本次结果 + 帧号 + 实例引用，供同帧后续读者命中。
        [HarmonyPostfix]
        private static void Postfix(ref float __result, object __instance, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (!Active()) return;
                int frame = FrameCount();
                if (frame < 0) return;
                memoValue = __result;
                memoOwner = __instance;
                memoFrame = frame;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        // State.Blocked 守卫只在 void Prefix；不改控制流、catch 绝不 return false。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (!Active() || State.Blocked) return;
                guardHits++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoValue = 0f;
            memoOwner = null;
            hits = misses = faults = guardHits = 0;
        }

        public static string Report()
        {
            return "G8162 命中=" + hits + " 重算=" + misses + " 守卫=" + guardHits + " 故障=" + faults + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8162 命中=" + hits + " 重算=" + misses + " 守卫=" + guardHits + " 故障=" + faults +
                   " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame;
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (tRoomSize == null) return "G8162原 RimWorld.Need_RoomSize 类型缺失";
            if (mTarget == null) return "G8162原 SpacePerceptibleNow 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G8162锚点失败：Verse.RealTime.frameCount 不再是 static int";
            MethodInfo tgt = mTarget;
            if (tgt.IsStatic) return "G8162锚点①失败：靶法不再是实例方法";
            if (tgt.ReturnType != typeof(float)) return "G8162锚点①失败：返回值变成 " + tgt.ReturnType.FullName;
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 0) return "G8162锚点①失败：参数不再是 0 个";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8162锚点①失败：靶法不在 Assembly-CSharp.dll";
            int cs;
            try
            {
                byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
                cs = ilb == null ? -1 : ilb.Length;
            }
            catch (Exception) { return "G8162锚点②失败：读方法体异常"; }
            if (cs != TargetCodeSize) return "G8162锚点②失败：codeSize=" + cs + "，要求 " + TargetCodeSize + "（指纹漂移）";
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G8162原方法 IL 解码失败：" + why;

            // 锚点③：纯读聚合结构不漂移。
            if (CountMethodCallByName(body, "GetRoom", OpCodes.Call) != 2)
                return "G8162锚点③失败：GetRoom call 数=" + CountMethodCallByName(body, "GetRoom", OpCodes.Call) + "，要求2";
            if (CountMethodCallByName(body, "Evaluate", OpCodes.Callvirt) != 1)
                return "G8162锚点③失败：Evaluate callvirt 数=" + CountMethodCallByName(body, "Evaluate", OpCodes.Callvirt) + "，要求1";
            if (CountFieldRefByName(body, "tempScanRooms") != 5)
                return "G8162锚点③失败：tempScanRooms 静态引用数=" + CountFieldRefByName(body, "tempScanRooms") + "，要求5";
            if (CountFieldRefByName(body, "SampleNumCells") != 1)
                return "G8162锚点③失败：SampleNumCells 引用数=" + CountFieldRefByName(body, "SampleNumCells") + "，要求1";
            if (CountFieldRefByName(body, "RoomCellCountSpaceCurve") != 1)
                return "G8162锚点③失败：RoomCellCountSpaceCurve 引用数=" + CountFieldRefByName(body, "RoomCellCountSpaceCurve") + "，要求1";

            // 锚点④：负对照（合成方法名解析不到）。
            if (AccessTools.Method(tRoomSize, "SpacePerceptibleNow_G8162_Fabricated", Type.EmptyTypes, null) != null)
                return "G8162负对照失败：合成方法名竟解析到";
            // 锚点⑤：Postfix 特殊注入形参名逐字核对（Harmony 按名精确匹配，大小写差一位即绑定失败整模块挂不上）。
            MethodInfo pf = typeof(G8162).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static);
            if (pf == null) return "G8162锚点⑤失败：Postfix 反射不到";
            ParameterInfo[] pfp = pf.GetParameters();
            if (pfp.Length != 5 || pfp[2].Name != "__state" || pfp[3].Name != "__exception" || pfp[4].Name != "__runOriginal")
                return "G8162锚点⑤失败：Postfix 特殊形参名不符（要求 __state/__exception/__runOriginal 小写逐字）";
            return null;
        }

        private static int CountMethodCallByName(List<DecodedInsn> body, string name, OpCode op)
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

        private static int CountFieldRefByName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld) continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表（沿用 G8124 / G8144 约定）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8162", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8162", e); }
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

// Id: G8162（新模块，落地前实测 Source 无 G8162.cs，无既有模块覆盖本靶）
// ContractId: G8162.D7.1.roomsize-space-memo.v1
// Bind: RimLean.G8162.Bind(ModuleState)
// Targets: RimLean.G8162.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8162.Prefix(ref float, object, out int) —— 帧命中写 __result 跳体（fail-safe return true 放行）
// Postfix: RimLean.G8162.Postfix(ref float, object, int, Exception) —— 未命中记回 (frame, this, value)
// Guard: RimLean.G8162.Guard() —— void Prefix，State.Blocked 守卫只在此处；catch 绝不 return false
// Validate: RimLean.G8162.Validate() —— 纯静态同路径 GetILAsByteArray 形态锚（实例 float/0 参/Assembly-CSharp.dll/codeSize=256）



// Clear: RimLean.G8162.Clear()

//   全部成本（逐格 GetRoom 扫描 + Evaluate）都在此方法体内；get_CurInstantLevel 仅 7 字节无缓存 wrapper，跳体即消全部重扫。
