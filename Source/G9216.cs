// ============================================================================
// G9216 · ComplexThreatWorker::Resolve 信号标签拼接


//




//   形参：__1 ComplexResolveParams（值类型，TypeDef 4628，sealed+sequential）/ __2 ref float / __3 List<Thing> / __4 StringBuilder。
//


//      private（mdPublic=False, mdPrivate=True），ResolveInt 是 protected virtual（mdFamily=True, mdVirtual=True）。
//      全量接管必须用反射调用这两个成员（每次 Resolve 至少两次 Invoke + 参数数组与装箱），净成本为正，
//      与「消除分配」的目标相反。故改为 Transpiler 定点改写：宿主逻辑一字不动，只换掉字符串构造腿。

//      而 debug 面改写要动 5 处 DefaultInterpolatedStringHandler 序列、且 float 格式化等价性只能靠推理，
//      零可计收益换高风险，故不做；本模块只做非 debug 的 signal tag 拼接腿。
//
// 本模块做什么：


//   原版每次付两次分配（int.ToString 的位数串 + String.Concat 的结果串），改写后只付一次（结果串本身，

//
// 严格等价依据：
//   - 前缀串来自同一个 def.defName 读取，id 来自同一次 GetNextSignalTagID 调用，二者都没有被重算或提前。
//   - 非负 id（signal tag id 的取值域）：结果由 ASCII 十进制数字拼成，.NET 对 int 的十进制格式恒为 '0'..'9'，
//     与 int.ToString() 逐位相同，无分组分隔符、无本地化数字。


//   - 任何异常：Transpiler 回退原指令流；SignalTag 内部无异常路径（越界已被长度检查排除）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9216", "威胁解析的信号标签拼接改单次分配", 1, HostGen.V17)]
    public static class G9216
    {
        public static ModuleState State;
        private const int Slot = 713;

        public const string ContractId = "G9216.VC-RH-BASEGEN_LAYOUT_RESOLVE.signal-tag-single-alloc.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.ComplexThreatWorker::Resolve(ComplexResolveParams,ref float,List<Thing>,StringBuilder)@0x060072F7" +
            "（1.7 实测 codeSize=830 / 277 指令 / STATIC=False 实例靶 / 4 形参 / maxstack=5 / 16 局部 / 2 异常处理器）。" +
            "消除的成本：被动威胁分支里 def.defName + GetNextSignalTagID.ToString 的 String::Concat 双分配" +
            "（Int32::ToString 的中间位数串 + 拼接结果串）。" +
            "做法：Transpiler 只把该处的 [ldloca.s, call Int32::ToString, call String::Concat] 换成 [ldloc.s, call G9216::SignalTag]，" +
            "宿主其余 270 余条指令、全部分支、两处 Rand.Chance、InRandomOrder、CanResolve、ResolveInt 调用顺序与 ref float 写回点一字不动。" +
            "行为严格等价依据：前缀串与 id 来源不变；非负 id 走 ASCII 十进制逐位拼装，与 int.ToString 逐位相同；" +
            "负 id 或超长前缀直接回落原版同两个调用；结果串经 new string(char[],0,len) 复制产出，缓冲为 ThreadStatic 不跨线程共享。" +
            "安全阀：模式非唯一命中即不改写；任何异常 Transpiler 交还原指令流；State 关闭则不安装。" +
            "触发条件：结构威胁生成时 LayoutWorkerComplex::SpawnThreats 与 ComplexThreatWorker_SecurityCrate::ResolveInt 调用 Resolve。";

        // -- 1.7 实读锚点（改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 830;
        private const int TargetInsns = 277;
        private const int TargetRandChanceCalls = 2;
        private const int TargetSignalTagIdCalls = 1;
        private const int TargetResolveIntCalls = 1;
        private const int TargetAppendLineCalls = 8;
        private const int TargetInterpHandlers = 5;
        private const int TargetLogWarningCalls = 1;
        private const int TargetLogErrorCalls = 1;

        private static MethodInfo targetMethod;
        private static MethodInfo helperMethod;
        private static bool resolved;

        // ThreadStatic 暂存缓冲：只在本线程内拼串用，长度有上界（前缀过长即回落原版）。
        private const int MaxPrefixChars = 4096;
        [ThreadStatic] private static char[] scratch;

        private static long rewritten;
        private static long transpileMisses;
        private static long helperCalls;
        private static long fallbacks;

        private static readonly OpCode[] oneByteOps = new OpCode[256];
        private static readonly OpCode[] twoByteOps = new OpCode[256];
        private static readonly bool[] oneByteValid = new bool[256];
        private static readonly bool[] twoByteValid = new bool[256];
        private static bool opTableBuilt;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ComplexThreatWorker), "Resolve", new Type[]
                {
                    typeof(ComplexResolveParams), typeof(float).MakeByRefType(), typeof(List<Thing>), typeof(StringBuilder)
                });
                helperMethod = AccessTools.Method(typeof(G9216), "SignalTag", new Type[] { typeof(string), typeof(int) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                helperMethod = null;
                if (State != null) State.Reason = "G9216 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo tr = typeof(G9216).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return;
            harmony.Patch(targets[0], transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // 运行期被改写点调用的拼接辅助：与原版 String.Concat(prefix, value.ToString())
        // 逐字等价，但只付一次分配（结果串本身）。
        // =================================================================
        internal static string SignalTag(string prefix, int value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            helperCalls++;
            if (value < 0 || (prefix != null && prefix.Length > MaxPrefixChars))
            {
                // 逐字等价兜底：与原版相同的两个调用。
                if (meter) ModuleProbe.Miss(Slot);
                return string.Concat(prefix, value.ToString());
            }
            int plen = prefix == null ? 0 : prefix.Length;
            int need = plen + 11;
            char[] buf = scratch;
            if (buf == null || buf.Length < need)
            {
                buf = new char[need < 64 ? 64 : need];
                scratch = buf;
            }
            if (plen != 0) prefix.CopyTo(0, buf, 0, plen);
            uint u = (uint)value;
            int n = 1;
            for (uint t = u; t >= 10u; t /= 10u) n++;
            int p = plen + n;
            do
            {
                buf[--p] = (char)('0' + (int)(u % 10u));
                u /= 10u;
            }
            while (u != 0u);
            if (meter) ModuleProbe.Hit(Slot);
            return new string(buf, 0, plen + n);
        }

        // =================================================================
        // Transpiler：只改一处，模式非唯一命中即整份交还原指令流。
        // =================================================================
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 禁别名直改入参列表；IL.Copy 留未改快照，改写只动副本，失败返回快照。
            List<CodeInstruction> snapshot = null;
            List<CodeInstruction> list = null;
            try
            {
                snapshot = IL.Copy(instructions);
                list = IL.Copy(snapshot);
                Resolve();
                MethodInfo helper = helperMethod;
                if (helper == null) { transpileMisses++; return snapshot; }

                int idx = -1;
                for (int i = 1; i + 2 < list.Count; i++)
                {
                    CodeInstruction prev = list[i - 1];
                    CodeInstruction a = list[i];
                    CodeInstruction b = list[i + 1];
                    CodeInstruction c = list[i + 2];

                    if (prev.opcode != OpCodes.Ldloca_S && prev.opcode != OpCodes.Ldloca) continue;
                    if (a.opcode != OpCodes.Call) continue;
                    MethodInfo mi = a.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType != typeof(int) || mi.Name != "ToString" || mi.GetParameters().Length != 0) continue;
                    if (b.opcode != OpCodes.Call) continue;
                    MethodInfo mc = b.operand as MethodInfo;
                    if (mc == null || mc.DeclaringType != typeof(string) || mc.Name != "Concat") continue;
                    if (mc.GetParameters().Length != 2) continue;
                    if (c.opcode != OpCodes.Stfld) continue;
                    FieldInfo fi = c.operand as FieldInfo;
                    if (fi == null || fi.Name != "triggerSignal") continue;
                    if ((b.labels != null && b.labels.Count != 0) || (b.blocks != null && b.blocks.Count != 0)) continue;

                    if (idx >= 0) { transpileMisses++; return snapshot; }
                    idx = i;
                }
                if (idx < 0) { transpileMisses++; return snapshot; }

                CodeInstruction load = list[idx - 1];
                load.opcode = load.opcode == OpCodes.Ldloca_S ? OpCodes.Ldloc_S : OpCodes.Ldloc;
                CodeInstruction call = list[idx];
                call.opcode = OpCodes.Call;
                call.operand = helper;
                list.RemoveAt(idx + 1);
                rewritten++;
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9216", e);
                fallbacks++;
                return snapshot != null ? (IEnumerable<CodeInstruction>)snapshot : instructions;
            }
        }

        // =================================================================
        // 只读 IL 扫描（Validate 用）：opcode 表取运行时权威表，禁手搓。
        // =================================================================
        private static void EnsureOpcodeTable()
        {
            if (opTableBuilt) return;
            opTableBuilt = true;
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = (int)op.Value & 0xFFFF;
                if ((v & 0xFF00) == 0xFE00)
                {
                    twoByteOps[v & 0xFF] = op;
                    twoByteValid[v & 0xFF] = true;
                }
                else if (v < 256)
                {
                    oneByteOps[v] = op;
                    oneByteValid[v] = true;
                }
            }
        }

        private static byte[] IlOf(MethodBase m)
        {
            if (m == null) return null;
            MethodBody body = m.GetMethodBody();
            return body == null ? null : body.GetILAsByteArray();
        }

        private static int CodeSize(MethodBase m)
        {
            byte[] il = IlOf(m);
            return il == null ? -1 : il.Length;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, pos);
                default:
                    return 4;
            }
        }

        private static int CountInstructions(MethodBase m)
        {
            byte[] il = IlOf(m);
            if (il == null) return -1;
            EnsureOpcodeTable();
            int count = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return count;
                    byte b2 = il[pos++];
                    if (!twoByteValid[b2]) return count;
                    op = twoByteOps[b2];
                }
                else
                {
                    if (!oneByteValid[b]) return count;
                    op = oneByteOps[b];
                }
                int size = OperandSize(op, il, pos);
                if (size < 0) return count;
                pos += size;
                count++;
            }
            return count;
        }

        private static int CountCall(MethodBase m, string typeName, string methodName)
        {
            byte[] il = IlOf(m);
            if (il == null) return -1;
            EnsureOpcodeTable();
            Module mod = m.Module;
            int count = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return count;
                    byte b2 = il[pos++];
                    if (!twoByteValid[b2]) return count;
                    op = twoByteOps[b2];
                }
                else
                {
                    if (!oneByteValid[b]) return count;
                    op = oneByteOps[b];
                }
                int size = OperandSize(op, il, pos);
                if (size < 0) return count;
                if (size == 4 && (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value))
                {
                    int tok = BitConverter.ToInt32(il, pos);
                    try
                    {
                        MethodBase callee = mod.ResolveMethod(tok, null, null);
                        if (callee != null && callee.Name == methodName && callee.DeclaringType != null && callee.DeclaringType.Name == typeName)
                            count++;
                    }
                    catch (Exception e)
                    {
                        Probe.ReportException(Slot, "G9216", e);
                        // 解析不了的 token 不计入：宁可少数，不虚报。
                    }
                }
                pos += size;
            }
            return count;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9216 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9216 目标方法缺失：ComplexThreatWorker::Resolve(ComplexResolveParams, ref float, List<Thing>, StringBuilder)";
            if (t.DeclaringType != typeof(ComplexThreatWorker))
                return "G9216 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9216 目标极性错误：1.7 实读 Resolve 为实例方法（mdStatic=False），不得按静态靶绑定 __0/__1";
            if (t.ReturnType != typeof(void))
                return "G9216 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实读 System.Void";

            ParameterInfo[] hp = t.GetParameters();
            if (hp.Length != 4)
                return "G9216 目标签名异常：形参数=" + hp.Length + "，1.7 实读 4";
            if (hp[0].ParameterType != typeof(ComplexResolveParams))
                return "G9216 目标签名异常：__1 应为 RimWorld.ComplexResolveParams，实测 " + hp[0].ParameterType.FullName;
            if (!hp[1].ParameterType.IsByRef || hp[1].ParameterType.GetElementType() != typeof(float))
                return "G9216 目标签名异常：__2 应为 ref float，实测 " + hp[1].ParameterType.FullName;
            if (hp[2].ParameterType != typeof(List<Thing>))
                return "G9216 目标签名异常：__3 应为 List<Verse.Thing>，实测 " + hp[2].ParameterType.FullName;
            if (hp[3].ParameterType != typeof(StringBuilder))
                return "G9216 目标签名异常：__4 应为 System.Text.StringBuilder，实测 " + hp[3].ParameterType.FullName;

            MethodInfo tr = typeof(G9216).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null)
                return "G9216 Transpiler 方法缺失";
            if (tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9216 Transpiler 返回类型异常：" + tr.ReturnType.FullName;
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9216 Transpiler 签名异常：须接收 IEnumerable<CodeInstruction>";
            if (helperMethod == null)
                return "G9216 拼接辅助 SignalTag(string,int) 缺失";

            int toStr = CountCall(t, "Int32", "ToString");
            int helper = CountCall(t, "G9216", "SignalTag");
            if (toStr < 0 || helper < 0)
                return "G9216 锚点：目标方法 IL 不可读";
            if (toStr + helper != 1)
                return "G9216 锚点：标签拼接点=" + (toStr + helper) + "（原版 ToString=" + toStr + "，改写后 SignalTag=" + helper + "），1.7 实读 1";
            int warn = CountCall(t, "Log", "Warning");
            if (warn != TargetLogWarningCalls)
                return "G9216 锚点：Log::Warning=" + warn + "，1.7 实读 " + TargetLogWarningCalls;
            int err = CountCall(t, "Log", "Error");
            if (err != TargetLogErrorCalls)
                return "G9216 锚点：Log::Error=" + err + "，1.7 实读 " + TargetLogErrorCalls;
            // 自校准：本方法里每个 String::Concat 都只服务一处日志消息或一处标签拼接，
            // 故 Concat 总数由方法体自身推出（两处日志 + 标签拼接点），不硬编码常数。
            int concat = CountCall(t, "String", "Concat");
            int expectConcat = warn + err + (toStr + helper);
            if (concat != expectConcat)
                return "G9216 锚点：String::Concat=" + concat + "，按自校准应为 Log::Warning(" + warn + ")+Log::Error(" + err + ")+标签拼接点(" + (toStr + helper) + ")=" + expectConcat;

            if (helper == 0)
            {
                int cs = CodeSize(t);
                if (cs != TargetCodeSize)
                    return "G9216 锚点：Resolve codeSize=" + cs + "，1.7 实读 " + TargetCodeSize;
                int ins = CountInstructions(t);
                if (ins != TargetInsns)
                    return "G9216 锚点：Resolve 指令数=" + ins + "，1.7 实读 " + TargetInsns;
            }
            else if (rewritten == 0)
            {
                return "G9216 状态异常：宿主已被改写（SignalTag 在体）但本模块改写计数为 0（他模块占用同一拼接点？）";
            }

            int chance = CountCall(t, "Rand", "Chance");
            if (chance != TargetRandChanceCalls)
                return "G9216 锚点：Rand::Chance=" + chance + "，1.7 实读 " + TargetRandChanceCalls;
            int tagId = CountCall(t, "UniqueIDsManager", "GetNextSignalTagID");
            if (tagId != TargetSignalTagIdCalls)
                return "G9216 锚点：GetNextSignalTagID=" + tagId + "，1.7 实读 " + TargetSignalTagIdCalls;
            int resolveInt = CountCall(t, "ComplexThreatWorker", "ResolveInt");
            if (resolveInt != TargetResolveIntCalls)
                return "G9216 锚点：ResolveInt=" + resolveInt + "，1.7 实读 " + TargetResolveIntCalls;
            int appendLine = CountCall(t, "StringBuilder", "AppendLine");
            if (appendLine != TargetAppendLineCalls)
                return "G9216 锚点：StringBuilder::AppendLine=" + appendLine + "，1.7 实读 " + TargetAppendLineCalls;
            int handlers = CountCall(t, "DefaultInterpolatedStringHandler", ".ctor");
            if (handlers != TargetInterpHandlers)
                return "G9216 锚点：DefaultInterpolatedStringHandler 构造=" + handlers + "，1.7 实读 " + TargetInterpHandlers;
            if (appendLine != handlers + 3)
                return "G9216 自校准：AppendLine(" + appendLine + ") 应等于插值 handler 数(" + handlers + ")+3（另有 3 处直接 ldstr 追加）";

            // 负对照：判据必须能 fail，否则是恒真闸。
            if (AccessTools.Method(typeof(ComplexThreatWorker), "ResolveX") != null)
                return "G9216 负对照失守：编造方法 ResolveX 竟然存在（判据空转）";
            if (AccessTools.Method(typeof(G9216), "SignalTagX") != null)
                return "G9216 负对照失守：编造方法 SignalTagX 竟然存在（判据空转）";
            return null;
        }

        public static string Report()
        {
            return "G9216 改写=" + rewritten + "｜未命中=" + transpileMisses
                + "｜拼接调用=" + helperCalls + "｜故障回落=" + fallbacks;
        }
    }
}
