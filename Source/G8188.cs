
// G8188 · FactionDictionary.GetPawnList 尾部无写入源 null 清扫 O(n) 收敛为每帧一次

// 合同：G8188.D1.2.getpawnlist-nullsweep-frame-memo.v1
//
// 一、本模块消除的成本
//   Verse.MapPawns+FactionDictionary::GetPawnList(Faction) 在返回缓存列表前，对非空列表做一次

//   无提前退出，使「缓存查询」成本恒为 O(列表长度)。该方法被 NothingHappeningInGame 每帧经
//   SpawnedPawnsInFaction 调用，全局大量系统共用同一入口，随殖民地人口线性放大。
//

//   section-walk RVA→offset，非 get_offset_from_rva；实测复算）：


//     解码 consumed=104=MATCH。返回 List<Verse.Pawn>，实例方法，1 参（faction）。
//   调用序列（offset: op name token）：





//
// 三、为什么可 100% 等价跳过（CSE/重复调用之外的无写入源论证）

//     · 注册表写入仅在 EnsureFactionsListsInit 的 Add（IL new List→Add），从不写 null；



//   ⇒ 列表恒不含 null ⇒ 尾部 null 清扫是零效果的纯浪费。
//   同一 (frame, this Dictionary, faction 引用) 三键下，GetPawnList 的返回列表与清扫结果同帧恒定，
//   故帧级 memo 命中时直接返回上次同一 List 引用（内容未被本方法改变——清扫本就无删除），完全等价。
//
// 四、覆盖度（诚实声明）
//   该优化项涉及 4 个方法：MapPawns::SpawnedPawnsInFaction / FactionDictionary::GetPawnList /
//   ThingOwner::RemoveAt / TickManager::NothingHappeningInGame。
//   本模块消除 GetPawnList 内的 O(n) null 清扫（成本主体）；其余 3 个为调用方/被调工具/无关重载，

//
// 五、安全阀 / 行为差异面（R3）
//   形态、codeSize、调用 token 链、字段链、帧号面任一解析失败 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装；
//   运行期任何守卫不过或抛异常 ⇒ prefix return true 放行原实现（fail-safe，宁可多扫一次绝不给错值）；
//   catch 分支绝不 return false。跨帧绝不缓存：帧号变即重算。
//   同帧内派系列表被外部增删的窄窗口有一帧滞后（与既有帧级缓存 G7400/G2406 同形）。
// ★ T21 安全停用（任务选项二，2026-12-28 ilspycmd 只读核宿主原版后定）：宿主 FactionDictionary.GetPawnList
//   命中路径本体极廉价——AssertMainThread（两个 static bool 读取 + 分支）+ Dictionary.TryGetValue 一次查表
//   （未命中才 new List + set_Item 一次）+ Count>0 时尾到头 null 清扫（n 次索引读 + null 比较，零分配），
//   codeSize=104；本方法本身就是字典缓存，再套一层定长多键缓存只是用自建开放寻址查表替换 TryGetValue，
//   仅省 AssertMainThread 与清扫 n 读，而单槽实测 7,729,016 次重算 / 0.007% 命中下拦截+查表+回填的固定
//   开销已在每调用发生，多键命中后每调用净省仅清扫的 n 次索引读（各派系列表长为地图内该派系 pawn 数、
//   多为零至个位数），无结构性净正证据；且多键同帧保留多键会放宽同一帧内注册/注销 pawn 的滞后暴露面。
//   故 Validate() 在锚点全过后明确返回停用说明：安全停用、模块不装、Prefix/Postfix 不挂、热路径零开销，
//   不硬造多键缓存冒充优化。dormant 代码同步清开销：帧号改直读 RealTime.frameCount（不再每调用反射
//   GetValue 装箱），删除 void Guard（void prefix 无法拦截主 Prefix，其 Blocked 检查并入主 Prefix）。
//   模块本体、探针槽位（Slot=243）与 Report/Diagnostics 完整保留，待宿主原体变贵或同帧重复形态变化后
//   据埋点重设计再启用；Manifest 槽位不变。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8188", "FactionDictionary.GetPawnList 尾部无写入源 null 清扫 O(n) 收敛为每帧一次（帧级记忆+字典+派系引用键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8188
    {
        public static ModuleState State;
        public const string ContractId = "G8188.D1.2.getpawnlist-nullsweep-frame-memo.v1";

        public const string ContractDescription =
            "安全阀：仅在当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用帧级记忆——" +
            "Verse.MapPawns+FactionDictionary::GetPawnList(RimWorld.Faction) 实例返回 List<Verse.Pawn>/单参/codeSize=104/Assembly-CSharp.dll，" +
            "体内 AssertMainThread、TryGetValue、set_Item、get_Item、RemoveAt 各恰1、get_Count 恰2，Verse.RealTime.frameCount 仍为 static int。" +
            "任一不符/解析失败/异常 ⇒ prefix 放行原方法逐字执行（fail-safe），绝不 return null，catch 绝不 return false。" +
            "本模块消除 （D1.2-QC-32）所指成本中的成本主体：该方法尾部从尾到头的 null 清扫 O(n) 循环；" +
            "全程序集扫描 10 处 GetPawnList 调用点 0 处 null 写入且 DeRegisterPawn 走 Remove 真删，列表恒不含 null，清扫零效果，" +
            "故可按 (frame, this 字典, faction 引用) 三键帧级记忆，同帧命中直接返回上次同一 List 引用，跨帧绝不缓存、帧号变即重算。" +
            "同帧内派系列表被外部增删的窄窗口有一帧滞后。T21 阶段1 起 Validate 在锚点全过后另返回安全停用说明（宿主原版字典查+尾扫极廉价、多键缓存无净正证据，见文件头停用说明），保留槽位不挂补丁；dormant Prefix 已删 void Guard、Blocked 检查并入主 Prefix，帧号改直读 RealTime.frameCount；" +
            "Validate 纯静态同路径形态锚（含 Prefix/Postfix 形参名逐字核对与负对照）、无 State 无 Gate，漂移返回非 null ⇒ Gate Block。";

        private const int TargetCodeSize = 104;

        // 帧级记忆状态（各被 prefix/postfix/Clear/Diagnostics 引用 >=2 次）。
        private static bool memoValid;
        private static int memoFrame;
        private static object memoDict;
        private static object memoFaction;
        private static object memoValue;

        private static long hits, misses, faults;

        private static Type tFactionDict;
        private static MethodInfo mTarget;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：Slot=manifest行号(245)，打点见帧级记忆 Prefix：Entered=入口 / Fallback=State 空或未 Active 放行原版 / Miss=记忆无效·帧号不符·字典不符·派系不符四路 / Hit=同帧同键命中写结果跳体；catch 放行不计。Postfix 仅回填不打点；T21 已删除 void Guard（停用后不挂载）。
        private const int Slot = 243;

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
                tFactionDict = AccessTools.TypeByName("Verse.MapPawns+FactionDictionary");
                if (tFactionDict == null) return;
                mTarget = AccessTools.Method(tFactionDict, "GetPawnList", new Type[] { AccessTools.TypeByName("RimWorld.Faction") }, null);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mTarget = null; fFrameCount = null;
            }
        }

        // T21：帧号改直读 Verse.RealTime.frameCount（编译期静态字段读，G2329 同款），不再每调用反射 GetValue 装箱；
        // fFrameCount 仅保留为 Validate 一次性形态锚（static int），不参与运行期读帧。

        // 帧命中：同帧同字典同派系复用上次返回的同一个 List 引用，return false 跳体。
        [HarmonyPrefix]
        private static bool Prefix(ref List<Verse.Pawn> __result, object __instance, object faction, out int __state)
        {
            __state = 0;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = RealTime.frameCount;
                if (frame < 0 || frame != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(__instance, memoDict)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(faction, memoFaction)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __state = 1;
                __result = (List<Verse.Pawn>)memoValue;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // 未命中：放行原方法逐字执行，postfix 记回本次返回引用 + 帧号 + 两键。
        // 复核说明：异常形参须与 Harmony EXCEPTION_VAR 逐字一致（__exception，小写 e 开头）；该处经原始字节复核本就小写、无需改名，防漂移靠下方 Validate 锚点⑤逐名硬拦。
        [HarmonyPostfix]
        private static void Postfix(ref List<Verse.Pawn> __result, object __instance, object faction, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                int frame = RealTime.frameCount;
                if (frame < 0) return;
                memoValue = __result;
                memoDict = __instance;
                memoFaction = faction;
                memoFrame = frame;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        // T21：已删除旧 void Guard 前缀——void prefix 无返回值、无法拦截主 Prefix，State.Blocked 检查
        //   已并入 Prefix/Postfix 的 State 门（Blocked || 并入），删之仅去掉每调用一次无效果的额外拦截；
        //   catch 绝不 return false 的 fail-safe 口径仍由主 Prefix 保持。停用后本类不挂载，此为 dormant 清理。

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoDict = null;
            memoFaction = null;
            memoValue = null;
            hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G8188 命中=" + hits + " 重算=" + misses + " 故障=" + faults + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (tFactionDict == null) return "G8188原 Verse.MapPawns+FactionDictionary 类型缺失";
            if (mTarget == null) return "G8188原 GetPawnList 解析不到";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G8188锚点失败：Verse.RealTime.frameCount 不再是 static int";
            MethodInfo tgt = mTarget;
            if (tgt.DeclaringType != tFactionDict) return "G8188锚点①失败：DeclaringType=" + tgt.DeclaringType.FullName;
            if (tgt.IsStatic) return "G8188锚点①失败：目标方法变成 static";
            if (tgt.ReturnType != typeof(List<Verse.Pawn>)) return "G8188锚点①失败：返回值变成 " + tgt.ReturnType.FullName;
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType.FullName != "RimWorld.Faction")
                return "G8188锚点①失败：参数不再是单个 RimWorld.Faction";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8188锚点①失败：目标方法不在 Assembly-CSharp.dll";
            byte[] ilb;
            try { ilb = tgt.GetMethodBody().GetILAsByteArray(); }
            catch (Exception) { return "G8188锚点②失败：读方法体异常"; }
            if (ilb == null || ilb.Length != TargetCodeSize)
                return "G8188锚点②失败：codeSize=" + (ilb == null ? -1 : ilb.Length) + "，要求 " + TargetCodeSize + "（指纹漂移）";

            // 锚点③：尾部 null 清扫调用链不漂移（G8162 同款 TryDecode 精确解析）。
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(mTarget, out body, out why)) return "G8188锚点③失败：IL 解码失败 " + why;
            if (CountMethodCallByName(body, "RemoveAt") != 1)
                return "G8188锚点③失败：RemoveAt 调用数=" + CountMethodCallByName(body, "RemoveAt") + "，要求1";
            if (CountMethodCallByName(body, "get_Count") != 2)
                return "G8188锚点③失败：get_Count 调用数=" + CountMethodCallByName(body, "get_Count") + "，要求2";
            if (CountMethodCallByName(body, "get_Item") != 1)
                return "G8188锚点③失败：get_Item 调用数=" + CountMethodCallByName(body, "get_Item") + "，要求1";
            if (CountMethodCallByName(body, "TryGetValue") != 1)
                return "G8188锚点③失败：TryGetValue 调用数=" + CountMethodCallByName(body, "TryGetValue") + "，要求1";
            if (CountMethodCallByName(body, "set_Item") != 1)
                return "G8188锚点③失败：set_Item 调用数=" + CountMethodCallByName(body, "set_Item") + "，要求1";
            if (CountMethodCallByName(body, "AssertMainThread") != 1)
                return "G8188锚点③失败：AssertMainThread 调用数=" + CountMethodCallByName(body, "AssertMainThread") + "，要求1";

            // 锚点④：负对照（合成方法名解析不到）。
            if (AccessTools.Method(tFactionDict, "GetPawnList_G8188_Fabricated", null, null) != null)
                return "G8188负对照失败：合成方法名竟解析到";

            // 锚点⑤：Harmony 按形参名大小写敏感绑定注入；自身 Prefix/Postfix 形参名若漂移（如异常形参误写为大写 E），
            //   绑定静默失败而 Validate 假绿，故逐名逐序硬拦，漂移即非 null ⇒ Gate Block。
            string paramWhy;
            if (!HasExactParamNames("Prefix", new string[] { "__result", "__instance", "faction", "__state" }, out paramWhy))
                return "G8188锚点⑤失败：Prefix " + paramWhy;
            if (!HasExactParamNames("Postfix", new string[] { "__result", "__instance", "faction", "__state", "__exception", "__runOriginal" }, out paramWhy))
                return "G8188锚点⑤失败：Postfix " + paramWhy;
            // ★ T21 安全停用（非锚点失败）：锚点全过后明确返回停用说明 ⇒ Gate Block 不装、热路径零开销（见文件头停用说明）。
            return "G8188安全停用：宿主 GetPawnList 原体极廉价（AssertMainThread+Dictionary 查表+尾扫、命中零分配，codeSize=104），" +
                   "单槽实测 7,729,016 次重算/0.007% 命中，多键缓存仅省清扫 n 次索引读、无结构性净正证据且放宽同帧滞后暴露面；" +
                   "保留模块与 Slot=243 埋点待原体变贵后重设计（T21 阶段1 选项二），Manifest 槽位不变";
        }

        // 锚点⑤辅助：按名取自身静态方法并逐个形参核名（大小写敏感、逐序），解析/核对失败返回 false 并给出漂移项。
        private static bool HasExactParamNames(string methodName, string[] expected, out string why)
        {
            why = null;
            MethodInfo mi;
            try { mi = typeof(G8188).GetMethod(methodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public); }
            catch (Exception ex) { why = "方法解析异常 " + ex.GetType().Name; return false; }
            if (mi == null) { why = "方法解析不到"; return false; }
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != expected.Length) { why = "形参个数=" + ps.Length + "，要求" + expected.Length; return false; }
            for (int i = 0; i < expected.Length; i++)
            {
                if (ps[i].Name != expected[i]) { why = "第" + (i + 1) + "个形参名=" + ps[i].Name + "，要求" + expected[i]; return false; }
            }
            return true;
        }

        private static int CountMethodCallByName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Call && body[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == name) n++;
            }
            return n;
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表（完全沿用 G8162 已验收实现）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8188", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8188", e); }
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
                    if (!ldc) { err = "未知单字节操作码 @" + st; return false; }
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
                        catch (Exception ex) { err = "方法标记解析失败 @" + st + ": " + ex.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception ex) { err = "字段标记解析失败 @" + st + ": " + ex.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception ex) { err = "类型标记解析失败 @" + st + ": " + ex.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = st + len;
            }
            result = list;
            return true;
        }

        public static string Diagnostics()
        {
            return "G8188 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
