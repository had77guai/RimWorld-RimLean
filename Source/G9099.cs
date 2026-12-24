// ============================================================================
// G9099 · 持续音维护分派：三次属性读取合并为一次

//   分类 VC-RH-SOUND_SUSTAINER_OVERHEAD · 频率：每 tick 热路径

//




//   IL（操作数 token 已逐个解引用成真名）：


//              call DefaultInterpolatedStringHandler::.ctor(int,int)










//   被调者计数：SoundInfo::get_Maintenance=3 / Sustainer::get_Ended=1 / Log::Error=1 /
//     UnityEngine.Time::get_frameCount=1 / Verse.Find::get_TickManager=1 / TickManager::get_TicksGame=1 /
//     DefaultInterpolatedStringHandler 的 .ctor、AppendLiteral、AppendFormatted、ToStringAndClear 各 1

//


//   纯字段读、无副作用、不推进任何状态 ⇒ 同一调用内重复读取必得同值，合并为一次严格等价。

//   同为纯读 ⇒ 前缀多调用一次不改变任何状态。
//   分支语义（按 IL 逐条展开，m = Maintenance 的取值）：
//     m==1 ⇒ lastMaintainTick = Find.TickManager.TicksGame

//     m==2 ⇒ lastMaintainFrame = Time.frameCount

//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 只取一次 Maintenance，按上表直接分派，取代原版 1~3 次属性读取与两段重复比较链：
//   m==2 时少读 2 次、m==3 时少读 1 次、m 为其它值时少读 2 次、m==1 时持平。
//   Ended 分支（罕见：持续音已结束、要打错误日志）一律交还原版，报文与返回值全部由原版产生。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Gate 关闭 / 未就绪 / 任何异常 ⇒ return true 交还原生执行；
//   Validate 锚点漂移 ⇒ 返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9099", "持续音维护分派合并单次读取", 1, HostGen.V17)]
    public static class G9099
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号(804)，进入/命中/未命中/回退四类计数在 Prefix 打点（Probe.S2SlotsReady 门控）。
        private const int Slot = 803;

        public const string ContractId = "G9099.VC-RH-SOUND_SUSTAINER_OVERHEAD.maintain-single-read.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.Sound.Sustainer::Maintain@0x0600408D"
            + "（1.7 实测 codeSize=127 / 42 条指令 / 实例方法 / 无参 / 返回 System.Void / ret=3）。\n"
            + "消除的成本：维护类型分派里对 SoundInfo::get_Maintenance 的 1~3 次重复属性读取，以及紧随其后的两段重复比较链。\n"
            + "做法：Prefix 只读一次 Maintenance，再按原版分支语义分派——取值 1 或 3 写 lastMaintainTick（Find.TickManager.TicksGame），"
            + "取值 2 写 lastMaintainFrame（Time.frameCount），其它取值不写任何字段。\n"
            + "行为严格等价依据：get_Maintenance 实读为 7 字节纯字段读（无副作用），同一调用内多次读取必得同值；"
            + "分支落点逐条对 IL 核对，写的是同一批字段与同一个取值来源。\n"
            + "安全阀：Ended 为真（罕见错误分支）一律交还原版；Gate 关闭、未就绪或任何异常 => return true 交还原生执行。\n"
            + "触发条件：持续音每 tick 的维护调用（热路径），由大量每帧 Tick 调用驱动。";

        // ── 实测锚点（按 1.7 只读实算；改坏任一 => Validate 由通过转为失败）──
        private const int TargetCodeSize = 127;
        private const int TargetInstructions = 42;
        private const int TargetCalls = 12;
        private const int TargetNewObjs = 0;
        private const int TargetRets = 3;
        private const int TargetGetMaintenanceRefs = 3;
        private const int TargetGetEndedRefs = 1;
        private const int TargetFrameCountRefs = 1;
        private const int MaintenanceGetterCodeSize = 7;
        private const int EndedGetterCodeSize = 17;

        private static MethodInfo targetMethod;
        private static MethodInfo maintenanceGetter;
        private static MethodInfo endedGetter;
        private static FieldInfo infoField;
        private static FieldInfo lastTickField;
        private static FieldInfo lastFrameField;
        private static bool resolved;

        private static long calls, hits, endedPasses, gateOff, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type host = typeof(Verse.Sound.Sustainer);
                targetMethod = AccessTools.Method(host, "Maintain", new Type[0]);
                infoField = AccessTools.Field(host, "info");
                lastTickField = AccessTools.Field(host, "lastMaintainTick");
                lastFrameField = AccessTools.Field(host, "lastMaintainFrame");
                endedGetter = AccessTools.Method(host, "get_Ended", new Type[0]);
                if (infoField != null)
                    maintenanceGetter = AccessTools.Method(infoField.FieldType, "get_Maintenance", new Type[0]);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9099", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 本模块不写 [HarmonyPatch] 目标特性，改为在 Install 里手动挂载补丁目标。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            try
            {
                MethodInfo prefix = typeof(G9099).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null) return;
                harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9099", e);
                fallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9099 仅支持 RimWorld 1.7（HostGen.V17），当前=" + Gate.HostGenerationName;
            if (targetMethod == null)
                return "G9099 目标方法缺失：Verse.Sound.Sustainer::Maintain()";
            if (targetMethod.DeclaringType != typeof(Verse.Sound.Sustainer))
                return "G9099 目标声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9099 目标必须是实例方法（实测 mdStatic=False），前缀须用 __instance，不得按静态方法绑定 __0/__1";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9099 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(void))
                return "G9099 目标返回类型必须为 System.Void，现=" + mi.ReturnType;
            if (mi.GetParameters().Length != 0)
                return "G9099 目标应为无参方法，现形参数=" + mi.GetParameters().Length;

            // 私有字段存在性 / 极性 / 类型（Harmony 的 ___ 字段注入依赖这三项）。
            if (infoField == null) return "G9099 字段缺失：Sustainer::info";
            if (infoField.IsStatic) return "G9099 Sustainer::info 应为实例字段";
            if (lastTickField == null) return "G9099 字段缺失：Sustainer::lastMaintainTick";
            if (lastTickField.IsStatic || lastTickField.FieldType != typeof(int))
                return "G9099 Sustainer::lastMaintainTick 极性/类型异常（需实例 int）";
            if (lastFrameField == null) return "G9099 字段缺失：Sustainer::lastMaintainFrame";
            if (lastFrameField.IsStatic || lastFrameField.FieldType != typeof(int))
                return "G9099 Sustainer::lastMaintainFrame 极性/类型异常（需实例 int）";
            if (maintenanceGetter == null) return "G9099 依赖方法缺失：SoundInfo::get_Maintenance";
            if (endedGetter == null) return "G9099 依赖方法缺失：Sustainer::get_Ended";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9099 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9099 目标方法 IL 字节为空";
            if (il.Length != TargetCodeSize)
                return "G9099 锚点：codeSize=" + il.Length + "，期望 " + TargetCodeSize;
            if (body.ExceptionHandlingClauses.Count != 0)
                return "G9099 锚点：异常处理块=" + body.ExceptionHandlingClauses.Count + "，期望 0";
            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != 1)
                return "G9099 锚点：局部变量数=" + (locals == null ? -1 : locals.Count) + "，期望 1";
            if (locals[0].LocalType != typeof(DefaultInterpolatedStringHandler))
                return "G9099 锚点：局部变量0 应为 DefaultInterpolatedStringHandler，现=" + locals[0].LocalType;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, targetMethod.Module, scan);
            if (scanErr != null) return "G9099 IL 解码失败：" + scanErr;
            if (scan.Instructions != TargetInstructions)
                return "G9099 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9099 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9099 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.Rets != TargetRets)
                return "G9099 锚点：ret=" + scan.Rets + "，期望 " + TargetRets;
            if (scan.NamedCount("Verse.Sound.SoundInfo::get_Maintenance") != TargetGetMaintenanceRefs)
                return "G9099 锚点：get_Maintenance=" + scan.NamedCount("Verse.Sound.SoundInfo::get_Maintenance") + "，期望 " + TargetGetMaintenanceRefs;
            if (scan.NamedCount("Verse.Sound.Sustainer::get_Ended") != TargetGetEndedRefs)
                return "G9099 锚点：get_Ended=" + scan.NamedCount("Verse.Sound.Sustainer::get_Ended") + "，期望 " + TargetGetEndedRefs;
            if (scan.NamedCount("UnityEngine.Time::get_frameCount") != TargetFrameCountRefs)
                return "G9099 锚点：Time::get_frameCount=" + scan.NamedCount("UnityEngine.Time::get_frameCount") + "，期望 " + TargetFrameCountRefs;

            
            byte[] mIl = IlBytes(maintenanceGetter);
            if (mIl == null || mIl.Length != MaintenanceGetterCodeSize)
                return "G9099 等价性前提失效：get_Maintenance codeSize=" + (mIl == null ? -1 : mIl.Length) + "，期望 " + MaintenanceGetterCodeSize;
            if (mIl[0] != 0x02 || mIl[1] != 0x7B || mIl[6] != 0x2A)
                return "G9099 等价性前提失效：get_Maintenance 形态不是 ldarg.0/ldfld/ret";
            byte[] eIl = IlBytes(endedGetter);
            if (eIl == null || eIl.Length != EndedGetterCodeSize)
                return "G9099 锚点：get_Ended codeSize=" + (eIl == null ? -1 : eIl.Length) + "，期望 " + EndedGetterCodeSize;

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(typeof(Verse.Sound.Sustainer), "MaintainX", new Type[0]) != null)
                return "G9099 负对照失守：编造方法 MaintainX 竟然存在（判据空转）";
            if (scan.NamedCount("Verse.Sound.Sustainer::Maintain") != 0)
                return "G9099 负对照失守：未出现的自递归被计成非零";
            if (scan.NamedCount("Verse.Log::Message") != 0)
                return "G9099 负对照失守：未出现的 Log::Message 被计成非零";

            // Prefix 形参机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo pre = typeof(G9099).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9099 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool)) return "G9099 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3) return "G9099 Prefix 形参数量=" + pp.Length + "，期望 3";
            if (pp[0].ParameterType != typeof(Verse.Sound.Sustainer) || pp[0].Name != "__instance")
                return "G9099 Prefix 形参0 必须为 Sustainer __instance";
            if (pp[1].ParameterType != typeof(int).MakeByRefType() || pp[1].Name != "___lastMaintainTick")
                return "G9099 Prefix 形参1 必须为 ref int ___lastMaintainTick（Harmony 字段注入名）";
            if (pp[2].ParameterType != typeof(int).MakeByRefType() || pp[2].Name != "___lastMaintainFrame")
                return "G9099 Prefix 形参2 必须为 ref int ___lastMaintainFrame（Harmony 字段注入名）";
            return null;
        }

        // 实测 mdStatic=False => 实例方法，使用 __instance；两个私有字段走 Harmony 的 ___ 字段注入
        // （按引用传入，不装箱、不走反射）。
        [HarmonyPrefix]
        private static bool Prefix(Verse.Sound.Sustainer __instance,
                                   ref int ___lastMaintainTick,
                                   ref int ___lastMaintainFrame)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { gateOff++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 罕见错误分支：原版要打带 def 名字的错误日志。报文必须由原版逐字产生，故整体交还。
                if (__instance.Ended) { endedPasses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                int m = (int)__instance.info.Maintenance;
                if (m == 1 || m == 3)
                {
                    ___lastMaintainTick = Find.TickManager.TicksGame;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (m == 2)
                {
                    ___lastMaintainFrame = UnityEngine.Time.frameCount;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9099", e);
                fallbacks++;
                return true;
            }
        }

        public static void Clear() { calls = hits = endedPasses = gateOff = fallbacks = 0; }

        public static string Report()
        {
            return "G9099 进入=" + calls + "｜接管=" + hits + "｜Ended 交还原版=" + endedPasses
                 + "｜Gate 关闭=" + gateOff + "｜异常回落=" + fallbacks;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9099", e); return null; }
        }

        
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;
        private static string opTableErr;

        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort value = (ushort)op.Value;
                if (op.Size == 1) one[value & 0xFF] = op;
                else two[value & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
            // 自校准：不拿「条目数」当通过条件（权威表规模随 .NET 版本变），改用已知 opcode 自证。
            if (one[0x00].Name != "nop" || one[0x00].OperandType != OperandType.InlineNone)
                opTableErr = "0x00 应为 nop/InlineNone，现=" + Describe(one[0x00]);
            else if (one[0x02].Name != "ldarg.0" || one[0x02].OperandType != OperandType.InlineNone)
                opTableErr = "0x02 应为 ldarg.0/InlineNone，现=" + Describe(one[0x02]);
            else if (one[0x28].Name != "call" || one[0x28].OperandType != OperandType.InlineMethod)
                opTableErr = "0x28 应为 call/InlineMethod，现=" + Describe(one[0x28]);
            else if (one[0x2A].Name != "ret" || one[0x2A].OperandType != OperandType.InlineNone)
                opTableErr = "0x2A 应为 ret/InlineNone，现=" + Describe(one[0x2A]);
            else opTableErr = null;
        }

        private static string Describe(OpCode op)
        {
            return (op.Name ?? "null") + "/" + op.OperandType + "/0x" + ((ushort)op.Value).ToString("X4");
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }

        private sealed class IlScan
        {
            public int Instructions;
            public int Calls;
            public int NewObjs;
            public int Rets;
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int NamedCount(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        private static string ScanIl(byte[] il, Module module, IlScan scan)
        {
            if (il == null) return "IL 字节为空";
            if (module == null) return "模块为空";
            EnsureOpcodeTable();
            if (opTableErr != null) return "操作码表自校准未通过：" + opTableErr;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @" + start;
                    op = twoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = oneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0)
                    return "未知操作码 @IL_" + start.ToString("X4") + " 字节 0x" + first.ToString("X2");
                scan.Instructions++;
                int operandPos = pos;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok: size = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @" + start;
                        int n = ReadInt32(il, pos);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @" + start;
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @" + start;
                }
                if (pos + size > count) return "操作数越界 @IL_" + start.ToString("X4");
                pos += size;

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                {
                    if (op.Value == OpCodes.Newobj.Value) scan.NewObjs++;
                    else scan.Calls++;
                    int token = ReadInt32(il, operandPos);
                    string name;
                    try
                    {
                        MethodBase callee = module.ResolveMethod(token);
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        name = callee.DeclaringType.FullName + "::" + callee.Name;
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;
                }
                else if (op.Value == OpCodes.Ret.Value)
                {
                    scan.Rets++;
                }
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }
    }
}