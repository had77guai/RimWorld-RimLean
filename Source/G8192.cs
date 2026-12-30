// G8192 · HediffDef.StageAtSeverity 无缓存倒序线性扫描（健康面最密集求值原语）收敛为每帧按(def,severity)记忆一次


//
// ── 选定理由（1-2句）──


// 零分配、零随机、无副作用。该优化项指出的成本主体就是它本身（"健康面最密集求值原语……severity 无变化时结果恒同
// 却重复求值"，被 CurStageIndex/CurStage/CalculatePain/CalculateBleedRate/CacheNeeds/CacheThoughtsNullified/
// HealthTickInterval/giver/capacity 等每刻数万次读取）。同一 (frame, def 实例, severity 值) 三键下结果恒定，
// 故帧级多键表命中时直接返回上次索引（return false 跳体），行为等价（Validate 安全停用后不挂补丁，订正见第三节）。
// 与已修复的 G8162（Need_RoomSize.SpacePerceptibleNow 帧级记忆）、G8188（GetPawnList 帧级记忆）同型：
// 单方法 + 纯读聚合值 + 短时不变 + 帧号失效钩；非调用方、非跨方法链、非多方法并列、不消费 Rand、无其他模块覆盖。
//


//    minSeverity 阈值）+数组索引，实例侧无任何 stageIndex 缓存……该属性是健康面被调用最密集的求值原语：
//    TickInterval 内单 hediff 单次 interval 最多 8 次访问（每次含 StageAtSeverity 线性扫描）、
//    CalculatePain/CalculateBleedRate 重建每 hediff 多次访问、CacheNeeds/CacheThoughtsNullified 每个 hediff

//    极小，但乘以 pawn 数×hediff 数×每刻读取次数后为全维度最大的隐形常数开销之一。"
//

//   section-walk RVA→offset，非 get_offset_from_rva；独立复算 hashlib 实算）──


//   签名 20 01 08 0c = DEFAULT/1 参(float32)/返回 int32，即 int StageAtSeverity(float severity)。
//   方法特性 mdVirtual=False、全程序集唯一定义、无 override（Harmony patch 最稳形态）。
//   逐指令（offset: op operand）：










//
// ── 三、机制（帧+多键表，行为等价、无陈旧）──
//   ① 同帧同 def 同 severity 重复求值：prefix 命中 (frame, def 引用, severity 值) → 写 __result 跳体（return false
//      跳体）。float 值用位模式比较（SingleToInt32Bits），NaN 也按位稳定，等价 -0.0/+0.0 视作不同键
//      仅多算一次，绝不给错值。
//   ② 未命中/帧变/换 def/换 severity：放行原方法逐字执行，postfix 记回 __result + 帧号 + def 引用 + severity 位。
//   ⚠️订正（T21 阶段1）：单槽改 512 槽开放寻址有界多键表（线性探查上限 16、帧惰性过期、零逐调用堆分配），
//      签名改强类型（object 实例 + float 首参 + ref 结果）、字节数组分配式位转换全删、独立 Guard 拦截删除
//      （Blocked 并入 Active）；并因宿主原版倒序短表线性扫极廉价、拦截无净正，Validate 改安全停用（见 Validate 末行）。

//      G7500/G2406/G7400 帧级缓存同形。异常/锚不符/State 未激活一律放行原版（fail-safe）。
//
// ── 四、五件确认 ──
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
    [LeanModule("G8192", "HediffDef.StageAtSeverity 无缓存倒序扫描收敛为每帧按(def,severity)记忆一次（帧级记忆+def引用+severity位键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8192
    {
        public static ModuleState State;
        public const string ContractId = "G8192.D7.3.stageatseverity-frame-memo.v1";

        // 安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用记忆；
        
        
        
        //   任一漂移/解析失败/异常 ⇒ prefix 放行原方法逐字执行（fail-safe，宁可多扫一次绝不给错值），绝不 return null。
        //   跨帧绝不缓存，帧号变即重算；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。
        //   合同不含任何预计提升百分比数字。
        public static string ContractDescription =
            "安全阀：仅在当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用帧级记忆——" +
            "Verse.HediffDef::StageAtSeverity(float) 实例 int/1 个 float 参/codeSize=58/Assembly-CSharp.dll，" +
            "体内 ldfld stages 恰3、callvirt get_Count 恰1、callvirt get_Item 恰1、ldfld minSeverity 恰1，" +
            "Verse.RealTime.frameCount 仍为 static int。" +
            "任一不符/解析失败/异常 ⇒ prefix 放行原方法逐字执行（fail-safe），绝不 return null。" +
            "单方法完整覆盖 所指成本主体；" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate，漂移返回非 null ⇒ Gate Block；" +
            "T21 阶段1 起 Validate 另返回安全停用说明（原版短表线性扫极廉价、缓存拦截无净正证据），保留槽位不挂补丁。";

        private const int TargetCodeSize = 58;

        // 定长有界多键槽表（T21 阶段1 订正：单槽改 512 槽开放寻址、线性探查上限 16、零逐调用堆分配，数组仅静态初始化一次）。
        // 键 = def 引用同一性 + severity 位模式；帧号惰性过期（帧变条目仅在写入时作可复用槽，不逐帧清表）。
        private const int SlotCap = 512;
        private const int SlotMask = SlotCap - 1;
        private const int SlotProbeMax = 16;
        private static readonly HediffDef[] SlotDefs = new HediffDef[SlotCap];
        private static readonly int[] SlotBits = new int[SlotCap];
        private static readonly int[] SlotFrames = new int[SlotCap];
        private static readonly int[] SlotValues = new int[SlotCap];
        private static int slotFilled;
        private static long hits, misses, faults;

        private static int SlotStart(object def, int bits)
        {
            uint h = (uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(def) ^ ((uint)bits * 2654435761u);
            h ^= h >> 16;
            return (int)(h & (uint)SlotMask);
        }

        private static Type tHediffDef;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static Func<int> frameCountGet;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：Slot=manifest行号(247)，打点见帧级记忆 Prefix：Entered=入口 / Fallback=State 未 Active 放行原版 / Miss=参数无效·记忆无效·帧号不符·def 不符·severity 位不符五路 / Hit=同帧同键命中写结果跳体；catch 放行不计。Postfix 仅回填与 Guard 仅计数均不打点。
        private const int Slot = 244;

        // Blocked 并入此处（T21 阶段1）：原独立 Guard 只计数不改控制流、每调用多付一次拦截；合并后 Blocked 时一律放行原版，更保守且不给错值。
        private static bool Active() { return State != null && State.Active && !State.Blocked; }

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
                tHediffDef = AccessTools.TypeByName("Verse.HediffDef");
                if (tHediffDef == null) return;
                mTarget = AccessTools.Method(tHediffDef, "StageAtSeverity", new Type[] { typeof(float) }, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
                // ⚠ V7 排雷（P1-34-01）：FrameCount() 原每次 FieldInfo.GetValue(null) 反射+装箱。
                
                frameCountGet = null;
                if (fFrameCount != null && fFrameCount.IsStatic && fFrameCount.FieldType == typeof(int))
                {
                    DynamicMethod dm = new DynamicMethod("G8192_FrameCountGet", typeof(int),
                        Type.EmptyTypes, typeof(G8192), true);
                    ILGenerator ig = dm.GetILGenerator();
                    ig.Emit(OpCodes.Ldsfld, fFrameCount);
                    ig.Emit(OpCodes.Ret);
                    frameCountGet = (Func<int>)dm.CreateDelegate(typeof(Func<int>));
                }
            }
            catch (Exception)
            {
                mTarget = null; fFrameCount = null; frameCountGet = null;
            }
        }

        private static int FrameCount()
        {
            Func<int> g = frameCountGet;
            if (g == null) return -1;
            try { return g(); }
            catch (Exception) { return -1; }
        }

        // 帧命中：开放寻址多键表同帧同键命中写结果跳体，return false；__state=1 让 postfix 直接返回不再取帧。
        // 强类型签名（object 实例 + float 首参 __0 + ref 结果）：与靶方法 int StageAtSeverity(float) 一致，无参数数组装箱。
        [HarmonyPrefix]
        private static bool Prefix(object __instance, float __0, ref int __result, out int __state)
        {
            __state = 0;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Active()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int bits = BitConverter.SingleToInt32Bits(__0);
                int start = SlotStart(__instance, bits);
                for (int probe = 0; probe < SlotProbeMax; probe++)
                {
                    int i = (start + probe) & SlotMask;
                    object d = SlotDefs[i];
                    if (d == null) break;
                    if (!ReferenceEquals(d, __instance) || SlotBits[i] != bits) continue;
                    if (SlotFrames[i] != frame) break;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    __state = 1;
                    __result = SlotValues[i];
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // 未命中：记回本次结果到多键表（同键已在表则更新，否则写入探查链中首个空槽或过期帧槽），供同帧后续读者命中。
        // 异常参数注入本就不被 postfix 支持，原判空为死代码，随强类型改签一并删除，行为不变（postfix 只在原方法正常返回时执行）。
        [HarmonyPostfix]
        private static void Postfix(object __instance, float __0, ref int __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            try
            {
                if (!Active()) return;
                if (__instance == null) return;
                int frame = FrameCount();
                if (frame < 0) return;
                int bits = BitConverter.SingleToInt32Bits(__0);
                int start = SlotStart(__instance, bits);
                int reusable = -1;
                for (int probe = 0; probe < SlotProbeMax; probe++)
                {
                    int i = (start + probe) & SlotMask;
                    object d = SlotDefs[i];
                    if (d != null && ReferenceEquals(d, __instance) && SlotBits[i] == bits) { reusable = i; break; }
                    if (reusable < 0 && (d == null || SlotFrames[i] != frame)) reusable = i;
                    if (d == null) break;
                }
                if (reusable < 0) return;
                if (SlotDefs[reusable] == null) slotFilled++;
                SlotDefs[reusable] = (HediffDef)__instance;
                SlotBits[reusable] = bits;
                SlotFrames[reusable] = frame;
                SlotValues[reusable] = __result;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        // 逐调用 Guard 计数税已整删（T21 阶段1）：原 Guard 是独立 Harmony 前缀、只计数不改控制流，每调用多付一次拦截分发；
        // Blocked 守卫已并入主 Prefix/Postfix 共用的 Active()，Blocked 时主前缀直接放行原版。catch 仍绝不 return false。

        public static void Clear()
        {
            Array.Clear(SlotDefs, 0, SlotCap);
            Array.Clear(SlotBits, 0, SlotCap);
            Array.Clear(SlotFrames, 0, SlotCap);
            Array.Clear(SlotValues, 0, SlotCap);
            slotFilled = 0;
            hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G8192 命中=" + hits + " 重算=" + misses + " 故障=" + faults + " 槽表已填=" + slotFilled + "/" + SlotCap + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8192 命中=" + hits + " 重算=" + misses + " 故障=" + faults +
                   " 槽表已填=" + slotFilled + "/" + SlotCap;
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (tHediffDef == null) return "G8192原 Verse.HediffDef 类型缺失";
            if (mTarget == null) return "G8192原 StageAtSeverity 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G8192锚点失败：Verse.RealTime.frameCount 不再是 static int";
            MethodInfo tgt = mTarget;
            if (tgt.DeclaringType != tHediffDef) return "G8192锚点①失败：DeclaringType=" + tgt.DeclaringType.FullName;
            if (tgt.IsStatic) return "G8192锚点①失败：目标方法变成 static";
            if (tgt.ReturnType != typeof(int)) return "G8192锚点①失败：返回值变成 " + tgt.ReturnType.FullName;
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(float))
                return "G8192锚点①失败：参数不再是单个 float";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8192锚点①失败：目标方法不在 Assembly-CSharp.dll";
            int cs;
            try
            {
                byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
                cs = ilb == null ? -1 : ilb.Length;
            }
            catch (Exception) { return "G8192锚点②失败：读方法体异常"; }
            if (cs != TargetCodeSize) return "G8192锚点②失败：codeSize=" + cs + "，要求 " + TargetCodeSize + "（指纹漂移）";
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G8192原方法 IL 解码失败：" + why;

            // 锚点③：纯读聚合结构不漂移。
            if (CountFieldRefByName(body, "stages") != 3)
                return "G8192锚点③失败：stages 字段引用数=" + CountFieldRefByName(body, "stages") + "，要求3";
            if (CountMethodCallByName(body, "get_Count", OpCodes.Callvirt) != 1)
                return "G8192锚点③失败：get_Count callvirt 数=" + CountMethodCallByName(body, "get_Count", OpCodes.Callvirt) + "，要求1";
            if (CountMethodCallByName(body, "get_Item", OpCodes.Callvirt) != 1)
                return "G8192锚点③失败：get_Item callvirt 数=" + CountMethodCallByName(body, "get_Item", OpCodes.Callvirt) + "，要求1";
            if (CountFieldRefByName(body, "minSeverity") != 1)
                return "G8192锚点③失败：minSeverity 字段引用数=" + CountFieldRefByName(body, "minSeverity") + "，要求1";

            // 锚点④：负对照（合成方法名解析不到）。
            if (AccessTools.Method(tHediffDef, "StageAtSeverity_G8192_Fabricated", new Type[] { typeof(float) }, null) != null)
                return "G8192负对照失败：合成方法名竟解析到";
            // T21 阶段1 安全停用（非 null ⇒ Gate Block，Manifest 槽位保留、不删文件）：ilspycmd 只读核宿主原版为倒序短表线性扫
            // （stages 为 null 返 0、从末项起逐项比 minSeverity、命中即返，典型仅 1-2 次列表索引，方法体 58 字节）。
            // 多键缓存命中路径仍须付 Prefix+Postfix 双拦截分发、取帧委托与哈希探查，5,032,994 次重算 / 决策率 9.25% 大样本下
            // 无拦截开销小于本体直算的净正证据 ⇒ 显式安全停用，不冒充优化；上方锚点全过后仍返回本说明（块形态与漂移同为 Block）。
            return "G8192安全停用：宿主 StageAtSeverity 倒序短表线性扫本体极廉价，缓存拦截无净正证据（见文件头订正与回执），保留槽位不挂补丁";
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

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表（沿用 G8124 / G8144 / G8162 约定）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8192", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8192", e); }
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

// Id: G8192（新模块，写前实测 Source 目录无 G8192.cs，无其他模块覆盖目标方法）

// Bind: RimLean.G8192.Bind(ModuleState)
// Targets: RimLean.G8192.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8192.Prefix(object, float, ref int, out int) —— 强类型多键命中写 __result 跳体（fail-safe return true 放行）
// Postfix: RimLean.G8192.Postfix(object, float, ref int, int) —— 未命中记回开放寻址槽表 (frame, def, severityBits, value)
// Guard: 已删（T21 阶段1，Blocked 并入 Active，见上）
// Validate: RimLean.G8192.Validate() —— 纯静态同路径 GetILAsByteArray 形态锚（实例 int/float 1 参/Assembly-CSharp.dll/

//   负对照；无 State 无 Gate；漂移返回非 null => Gate Block）

// Clear: RimLean.G8192.Clear()


//   跳体即消全部重扫。下游 get_CurStage/CalculatePain/CalculateBleedRate/CacheNeeds/CacheThoughtsNullified 受益。
