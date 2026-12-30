using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // G9911 · RimWorld.QuestGen.QuestGenUtility::HardcodedSignalWithQuestID(string)
    //
    // 原方法在信号名归一过程中对同一字符串重复调用三次 IndexOf('.')：
    //   ① StartsWith("Quest") 为真的分支内判断是否含点；
    //   ② 其后的含点分支再判断一次；
    //   ③ 真正拆分前缀/后缀时又取一次点号位置。
    // string 为不可变类型，IndexOf 是纯函数，两次求值之间信号引用不会被改写，
    //   故把点号索引在空/空串早退之后、StartsWith 短路判断之前无条件求值一次、
    //   存入局部，三处读取同一局部，分支判定、子串拆分与返回值逐位不变。
    //   序言严禁落在 ① 的真分支内：StartsWith 为假时控制流绕开 ① 直达 ②，
    //   局部从未赋值即被读取会触发 InvalidProgramException（TB-496）。
    //
    // 安全阀：锚点（方法存在、静态、签名、codeSize、关键调用计数）任一不符，
    //   Transpiler 原样回退指令快照，不安装改写；任何异常同样回退原生。
    [LeanModule("G9911", "QuestGenUtility.HardcodedSignalWithQuestID 点号索引单次求值复用", 0, HostGen.V17), HarmonyPatch]
    public static class G9911
    {
        public static ModuleState State;
        private const int Slot = 899;
        public const string ContractId = "G9911.QG.signal-dotindex-hoist.v1";
        public const string ContractDescription =
            "改什么：QuestGenUtility.HardcodedSignalWithQuestID 在信号名归一流程里对同一字符串重复三次 IndexOf('.')，分别用于前缀分支判定、含点分支判定与前缀/后缀拆分。\n" +
            "做法：Transpiler 在空/空串早退之后、StartsWith 短路判断之前把 IndexOf('.') 无条件求值一次存入新局部；序言若落在 StartsWith 为真分支内，假路径将读未赋值局部（TB-496），故必须前移。三处原调用点改为读取同一局部，分支判定、子串拆分与返回值不变。\n" +
            "等价性：string 不可变，IndexOf 为纯函数，两次求值之间信号引用不会被改写；空信号已由早退分支返回，不会进入点号索引求值。\n" +
            "安全阀：锚点（方法存在、静态、签名、codeSize、关键调用计数）任一不符，Transpiler 原样回退指令快照；任何异常同样回退原生。";

        private static MethodInfo targetMethod;
        private static long faults, rewrites;

        private const int TargetCodeSize = 211;
        private const int TargetInsns = 79;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.QuestGen.QuestGenUtility");
                if (t != null)
                    targetMethod = AccessTools.Method(t, "HardcodedSignalWithQuestID", new Type[] { typeof(string) });
            }
            return targetMethod;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = ResolveTarget();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9911要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9911宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9911目标方法缺失：QuestGenUtility::HardcodedSignalWithQuestID(string)";
            if (!t.IsStatic) return "G9911锚点失败：目标变成了实例方法";
            if (t.ReturnType != typeof(string)) return "G9911锚点失败：返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(string))
                return "G9911锚点失败：形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize) return "G9911锚点失败：codeSize=" + cs + "，要求" + TargetCodeSize;
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != TargetInsns) return "G9911锚点失败：指令数=" + nIns + "，要求" + TargetInsns;
            int nDot = S062IlScan.CountCall(t, "IndexOf", "String");
            int nStart = S062IlScan.CountCall(t, "StartsWith", "String");
            int nNorm = S062IlScan.CountCall(t, "NormalizeVarPath", "QuestGenUtility");
            int nGen = S062IlScan.CountCall(t, "GenerateNewSignal", "QuestGen");
            if (nDot < 0 || nStart < 0 || nNorm < 0 || nGen < 0)
                return "G9911锚点失败：方法体不可读（IL解码失败）";
            if (nDot != 3) return "G9911锚点失败：IndexOf('.') 命中数=" + nDot + "，要求3";
            if (nStart != 1) return "G9911锚点失败：StartsWith 命中数=" + nStart + "，要求1";
            if (nNorm != 2) return "G9911锚点失败：NormalizeVarPath 命中数=" + nNorm + "，要求2";
            if (nGen != 2) return "G9911锚点失败：GenerateNewSignal 命中数=" + nGen + "，要求2";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9911", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                MethodInfo t = ResolveTarget();
                if (t == null || generator == null) { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                // 定位三处 IndexOf('.')，每处前置 ldarg.0 + ldc.i4.s 46
                var sites = new List<int>();
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "IndexOf" || mi.DeclaringType != typeof(string)) continue;
                    if (i < 2) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    if (src[i - 2].opcode != OpCodes.Ldarg_0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    CodeInstruction c = src[i - 1];
                    if (c.opcode != OpCodes.Ldc_I4_S) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    sbyte dotConst = c.operand as sbyte? ?? (sbyte)0;
                    if (dotConst != 46) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    sites.Add(i);
                }
                if (sites.Count != 3) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                MethodInfo indexOf = (MethodInfo)src[sites[0]].operand;
                LocalBuilder dotLocal = generator.DeclareLocal(typeof(int));

                // TB-496：序言必须插入 StartsWith 求值之前，而非第一处 IndexOf 的真分支内。
                // 宿主为 StartsWith("Quest") && IndexOf('.') >= 0，编译后 StartsWith 为假
                // 直接跳过第一处 IndexOf 命中其后第二处；序言落在第一处头上时假路径
                // 读未赋值局部（InvalidProgramException）。StartsWith 的参数装载头
                // (ldarg.0 / ldstr "Quest") 位于空/空串早退之后、短路分支之前，真假两路
                // 必经，是唯一能支配三处读点的无条件落点。
                int swSite = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo swm = src[i].operand as MethodInfo;
                    if (swm == null || swm.Name != "StartsWith" || swm.DeclaringType != typeof(string)) continue;
                    if (swSite >= 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    swSite = i;
                }
                if (swSite < 2) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                int startHead = swSite - 2;
                if (src[startHead].opcode != OpCodes.Ldarg_0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[startHead + 1].opcode != OpCodes.Ldstr) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                object swLit = src[startHead + 1].operand;
                if (!(swLit is string) || (string)swLit != "Quest") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (startHead >= sites[0] - 2) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                var skip = new HashSet<int>();
                foreach (int s in sites) { skip.Add(s - 2); skip.Add(s - 1); skip.Add(s); }
                if (skip.Contains(startHead)) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                var result = new List<CodeInstruction>(src.Count + 4);
                for (int i = 0; i < src.Count; i++)
                {
                    if (skip.Contains(i))
                    {
                        bool isSiteHead = i == sites[0] - 2 || i == sites[1] - 2 || i == sites[2] - 2;
                        if (isSiteHead)
                        {
                            CodeInstruction ld = new CodeInstruction(OpCodes.Ldloc, dotLocal);
                            if (src[i].labels != null) ld.labels.AddRange(src[i].labels);
                            if (src[i].blocks != null) ld.blocks.AddRange(src[i].blocks);
                            result.Add(ld);
                        }
                        continue;
                    }
                    if (i == startHead)
                    {
                        // 无条件序言：求值一次存入局部；头指令的标签与异常块随序言首条
                        // 迁移并从头指令清空，避免分支目标悬空或被重复挂标。
                        CodeInstruction h0 = new CodeInstruction(OpCodes.Ldarg_0);
                        if (src[i].labels != null) h0.labels.AddRange(src[i].labels);
                        if (src[i].blocks != null) h0.blocks.AddRange(src[i].blocks);
                        result.Add(h0);
                        result.Add(new CodeInstruction(OpCodes.Ldc_I4_S, (sbyte)46));
                        result.Add(new CodeInstruction(OpCodes.Callvirt, indexOf));
                        result.Add(new CodeInstruction(OpCodes.Stloc, dotLocal));
                        if (src[i].labels != null) src[i].labels.Clear();
                        if (src[i].blocks != null) src[i].blocks.Clear();
                    }
                    result.Add(src[i]);
                }
                rewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return result;
            }
            catch (Exception e)
            {
                faults++;
                Probe.ReportException(Slot, "G9911", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static void Clear()
        {
            faults = rewrites = 0;
            targetMethod = null;
        }

        public static string Report()
        {
            return "G9911 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9911 点号索引复用转译次数=" + rewrites + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "faults=" + faults + " rewrites=" + rewrites;
        }
    }
}
