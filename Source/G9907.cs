using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    // 方案：循环前（guard 确认 parts 非空后）经 PrepareRequest 计算一次并存入局部；
    //   循环内原 call For 改接 ResolveRequest(gear, prepared)：模块 Active+主线程时返回局部值；
    //   未启用/非主线程/异常 => ResolveRequest 仍调用 StatRequest.For(gear)，与原生迭代次数一致。
    // gear.def/Stuff/Quality 在循环内不变；StatRequest 为值类型，各 part 不回写调用方请求。
    [LeanModule("G9907", "StatWorker.StatOffsetFromGear 的 parts 循环内 StatRequest.For(gear) 外提复用", 1, HostGen.V17), HarmonyPatch]
    public static class G9907
    {
        public static ModuleState State;
        private const int Slot = 897;
        public const string ContractId = "G9907.D13.3.statoffsetfromgear-request-hoist.v1";
        public const string ContractDescription =
            "改什么：StatWorker.StatOffsetFromGear 的 foreach(StatPart in stat.parts) 内每次迭代新构 StatRequest.For(gear)。\n" +
            "做法：Transpiler 在 GetEnumerator 之前（NullOrEmpty 守卫已通过）声明 StatRequest 局部，调用 PrepareRequest(gear) 计算一次；循环体内原 call StatRequest.For 改为 ResolveRequest(gear, prepared)。\n" +
            "等价性：For(gear) 只读 Thing.def/Stuff/Quality；StatRequest 为值类型，各 StatPart.TransformValue 不回写调用方请求、不持久化引用；异常路径与原生一致。\n" +
            "安全阀：未启用/非主线程/异常 -> ResolveRequest 每迭代调用原生 For；只匹配唯一调用与唯一 parts 枚举点；Validate 锚定 codeSize=161、63 指令、For/TransformValue/GetEnumerator/MoveNext/Dispose 各 1、parts 2。";

        private static MethodInfo targetMethod;
        private static MethodInfo prepareMethod;
        private static MethodInfo resolveMethod;
        private static long hits, fallbacks, faults, rewrites;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(StatWorker), "StatOffsetFromGear",
                    new Type[] { typeof(Thing), typeof(StatDef) });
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
            if (Gate.ContractPolicyVersion < 4) return "G9907要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9907宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9907目标方法缺失：StatWorker::StatOffsetFromGear(Thing,StatDef)";
            if (!t.IsStatic) return "G9907目标不再是静态方法";
            if (t.ReturnType != typeof(float)) return "G9907目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Thing) || ps[1].ParameterType != typeof(StatDef))
                return "G9907目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 161) return "G9907锚点失败：codeSize=" + cs + "，要求161";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 63) return "G9907锚点失败：指令数=" + nIns + "，要求63";
            int nFor = S062IlScan.CountCall(t, "For", "StatRequest");
            int nTransform = S062IlScan.CountCall(t, "TransformValue", "StatPart");
            int nEnum = S062IlScan.CountCall(t, "GetEnumerator", null);
            int nMove = S062IlScan.CountCall(t, "MoveNext", null);
            int nDispose = S062IlScan.CountCall(t, "Dispose", null);
            if (nFor < 0 || nTransform < 0 || nEnum < 0 || nMove < 0 || nDispose < 0)
                return "G9907锚点失败：方法体不可读（IL解码失败）";
            if (nFor != 1 || nTransform != 1 || nEnum != 1 || nMove != 1 || nDispose != 1)
                return "G9907锚点失败：For/TransformValue/GetEnumerator/MoveNext/Dispose=" +
                       nFor + "/" + nTransform + "/" + nEnum + "/" + nMove + "/" + nDispose + "，要求全为1";
            int nParts = S062IlScan.CountField(t, "parts", "StatDef");
            if (nParts != 2) return "G9907锚点失败：StatDef::parts 引用=" + nParts + "，要求2";
            int nGearOffsets = S062IlScan.CountCall(t, "GetStatOffsetFromList", "StatUtility");
            if (nGearOffsets != 2) return "G9907锚点失败：GetStatOffsetFromList=" + nGearOffsets + "，要求2";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9907", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                prepareMethod = typeof(G9907).GetMethod("PrepareRequest", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(Thing) }, null);
                resolveMethod = typeof(G9907).GetMethod("ResolveRequest", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(Thing), typeof(StatRequest) }, null);
                if (prepareMethod == null || resolveMethod == null || generator == null) { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }
                if (src.Count != 63) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                int callFor = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "For" || mi.DeclaringType != typeof(StatRequest)) continue;
                    if (callFor >= 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    callFor = i;
                }
                if (callFor < 1 || callFor + 2 >= src.Count) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[callFor - 1].opcode != OpCodes.Ldarg_0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[callFor + 1].opcode != OpCodes.Ldloca_S && src[callFor + 1].opcode != OpCodes.Ldloca) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                MethodBase mTransform = src[callFor + 2].operand as MethodBase;
                if ((src[callFor + 2].opcode != OpCodes.Callvirt && src[callFor + 2].opcode != OpCodes.Call) ||
                    mTransform == null || mTransform.Name != "TransformValue") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                int ins = -1;
                for (int i = 0; i + 2 < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Ldarg_1) continue;
                    if (src[i + 1].opcode != OpCodes.Ldfld) continue;
                    FieldInfo f = src[i + 1].operand as FieldInfo;
                    if (f == null || f.Name != "parts" || f.DeclaringType != typeof(StatDef)) continue;
                    MethodBase mEnum = src[i + 2].operand as MethodBase;
                    if ((src[i + 2].opcode != OpCodes.Callvirt && src[i + 2].opcode != OpCodes.Call) ||
                        mEnum == null || mEnum.Name != "GetEnumerator") continue;
                    if (ins >= 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    ins = i;
                }
                if (ins < 0 || ins >= callFor - 1) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                LocalBuilder reqLocal = generator.DeclareLocal(typeof(StatRequest));
                List<CodeInstruction> result = new List<CodeInstruction>(src.Count + 4);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == ins)
                    {
                        CodeInstruction init0 = new CodeInstruction(OpCodes.Ldarg_0);
                        init0.labels.AddRange(src[i].labels);
                        src[i].labels.Clear();
                        result.Add(init0);
                        result.Add(new CodeInstruction(OpCodes.Call, prepareMethod));
                        result.Add(new CodeInstruction(OpCodes.Stloc, reqLocal));
                        result.Add(src[i]);
                        continue;
                    }
                    if (i == callFor)
                    {
                        CodeInstruction loadPrepared = new CodeInstruction(OpCodes.Ldloc, reqLocal);
                        loadPrepared.labels.AddRange(src[i].labels);
                        src[i].labels.Clear();
                        result.Add(loadPrepared);
                        result.Add(new CodeInstruction(OpCodes.Call, resolveMethod));
                        continue;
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
                Probe.ReportException(Slot, "G9907", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static StatRequest PrepareRequest(Thing gear)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                return default(StatRequest);
            }
            try
            {
                return StatRequest.For(gear);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G9907.prepare/" + Gate.Desc(e)); } catch { }
                return default(StatRequest);
            }
        }

        public static StatRequest ResolveRequest(Thing gear, StatRequest prepared)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
                return StatRequest.For(gear);
            hits++;
            return prepared;
        }

        public static void Clear()
        {
            hits = fallbacks = faults = rewrites = 0;
            prepareMethod = null;
            resolveMethod = null;
        }

        public static string Report()
        {
            return "G9907 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9907 StatRequest 复用命中=" + hits + "｜回退原生For=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites;
        }
    }
}
