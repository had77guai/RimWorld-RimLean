using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // Stage C S3 G9330: Waylith.Assets.AssetPackWriter.PadToBoundaryIfNeeded(int) 写出段零分配改写。
    
    // 故叠加紧邻三元组(其后紧邻数组转只读跨度、再紧邻 Stream 写出只读跨度)与前一条为
    // 局部加载的栈形状核验,三元组在目标方法体内恰命中 1 次才改写,否则整块回落原指令。
    
    // 无既成路径;本模块改用三指令替换为一次 helper 调用,阈值/清零/长度钉死/归还语义
    // 全部在 helper 普通代码内实现,栈效应与原三指令逐位相同,前置门控(含实测的
    // recordLength 三门)与方法签名不动。
    [LeanModule("G9330", "对齐填充零堆分配改写", 3, HostGen.V17)]
    public static class G9330
    {
        public static ModuleState State;
        public const string ContractId = "G9330.Waylith.AssetPackWriter.PadFillZeroAlloc.v1";
        public const string ContractDescription =
            "承载 Waylith 对齐填充方法的写出段：以方法体内转译把 newarr 字节数组、数组转只读跨度、流写出三指令整段替换为一次等价 helper 调用（栈效应逐位相同，前置门控与方法签名不动）；填充段在 helper 内先清零再长度钉死写出，256 字节以下走栈分配、以上走共享池租借并在 finally 归还；锚点三元组不恰命中 1 次或任何异常均整块回落原指令执行，零行为差异退回原生。";

        private static MethodInfo targetMethod;
        private static MethodInfo writeFillZeroMethod;
        private static bool resolved;

        private static long hits;
        private static long poolHits;
        private static long guardedFallbacks;
        // ★ RimLean 特敏探针：Slot=893（manifest行号），真实分支打点见 WriteFillZero（Probe.S2SlotsReady 门控）。
        private const int Slot = 893;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type writerType = AccessTools.TypeByName("Waylith.Assets.AssetPackWriter");
            if (writerType != null)
                targetMethod = AccessTools.Method(writerType, "PadToBoundaryIfNeeded", new[] { typeof(int) });
            writeFillZeroMethod = typeof(G9330).GetMethod("WriteFillZero", BindingFlags.Static | BindingFlags.NonPublic);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo transpiler = typeof(G9330).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (transpiler == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpiler));
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9330 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9330 目标方法缺失";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.IsStatic)
                return "G9330 目标应为实例方法";
            if (mi.ReturnType != typeof(void))
                return "G9330 目标返回值应为 void";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(int))
                return "G9330 目标参数应为单个 int";
            MethodBody body = mi.GetMethodBody();
            if (body == null)
                return "G9330 目标方法体缺失";
            if (body.LocalVariables.Count != 1 || body.LocalVariables[0].LocalType != typeof(int))
                return "G9330 目标局部应为单个 int 填充槽";
            if (writeFillZeroMethod == null)
                return "G9330 helper 签名异常";
            if (typeof(G9330).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9330 Transpiler 方法签名异常";
            return null;
        }

        private static bool IsByteArrayNewarr(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Newarr) return false;
            Type t = ci.operand as Type;
            if (t != null) return t == typeof(byte);
            return ci.operand != null && ci.operand.ToString() == "System.Byte";
        }

        private static bool IsByteArrayToReadOnlySpanOp(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Call) return false;
            MethodInfo m = ci.operand as MethodInfo;
            if (m == null || m.Name != "op_Implicit") return false;
            Type dt = m.DeclaringType;
            if (dt == null || !dt.IsGenericType || dt.GetGenericTypeDefinition() != typeof(ReadOnlySpan<>)) return false;
            if (dt.GetGenericArguments().Length != 1 || dt.GetGenericArguments()[0] != typeof(byte)) return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(byte[]);
        }

        private static bool IsStreamWriteReadOnlySpan(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Callvirt) return false;
            MethodInfo m = ci.operand as MethodInfo;
            if (m == null || m.Name != "Write") return false;
            if (m.DeclaringType == null || m.DeclaringType.FullName != "System.IO.Stream") return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(ReadOnlySpan<byte>);
        }

        private static bool IsLdlocFamily(OpCode op)
        {
            return op == OpCodes.Ldloc || op == OpCodes.Ldloc_S
                || op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1
                || op == OpCodes.Ldloc_2 || op == OpCodes.Ldloc_3;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(instructions);
                int hit = -1;
                int count = 0;
                for (int i = 0; i + 2 < list.Count; i++)
                {
                    if (!IsByteArrayNewarr(list[i])) continue;
                    if (!IsByteArrayToReadOnlySpanOp(list[i + 1])) continue;
                    if (!IsStreamWriteReadOnlySpan(list[i + 2])) continue;
                    count++;
                    hit = i;
                }
                if (count != 1 || hit < 1) return list;
                if (!IsLdlocFamily(list[hit - 1].opcode)) return list;
                if (list[hit + 1].labels.Count != 0 || list[hit + 2].labels.Count != 0) return list;
                // 被移除三指令不得携带异常块，否则锚点形状已被第三方改写 ⇒ 原样放行。
                for (int k = 0; k <= 2; k++)
                {
                    if (list[hit + k].blocks != null && list[hit + k].blocks.Count > 0) return list;
                }
                CodeInstruction call = new CodeInstruction(OpCodes.Call, writeFillZeroMethod);
                call.labels.AddRange(list[hit].labels);
                list.RemoveRange(hit, 3);
                list.Insert(hit, call);
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9330", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        private static void WriteFillZero(Stream stream, int fill)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (fill <= 0) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            hits++;
            if (fill <= 256)
            {
                Span<byte> buf = stackalloc byte[fill];
                buf.Clear();
                stream.Write(buf);
            }
            else
            {
                poolHits++;
                byte[] rented = ArrayPool<byte>.Shared.Rent(fill);
                try
                {
                    Span<byte> buf = rented.AsSpan(0, fill);
                    buf.Clear();
                    stream.Write(buf);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
        }

        public static string Report()
        {
            return "G9330 hits=" + hits + " poolHits=" + poolHits + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
