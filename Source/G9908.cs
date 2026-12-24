using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    
    
    //   State == QuestState.Ongoing || State == QuestState.NotYetAccepted
    // State getter 只读 TicksUntilExpiry / ended / endOutcome / acceptanceTick 与 TickManager.TicksGame，
    // 两次读取之间无任何状态写入。方案：把该分支比较段改为单次调用 helper：
    //   模块 Active+主线程时 helper 只读一次 q.State 后比较；
    //   未启用/非主线程/异常时 helper 执行 q.State == Ongoing || q.State == NotYetAccepted（两次读取，逐字回退原生）。
    // 注意：本模块为纯 Transpiler（无 Prefix/Postfix 运行期阶段），与 G682 的 Prefix 同靶按冲突引擎
    //   「Transpiler×运行期阶段正交」共存；绝不触碰 G682 的前缀过滤段。
    [LeanModule("G9908", "Quest.Notify_SignalReceived 的 OngoingOrNotYetAccepted 分支 State 单次求值复用", 1, HostGen.V17), HarmonyPatch]
    public static class G9908
    {
        public static ModuleState State;
        private const int Slot = 898;
        public const string ContractId = "G9908.D11.2.quest-notify-state-cse.v1";
        public const string ContractDescription =
            "改什么：Quest.Notify_SignalReceived 的 signalListenMode 分支 OngoingOrNotYetAccepted 写成 State == Ongoing || State == NotYetAccepted，连续两次调用 State getter。\n" +
            "做法：Transpiler 把该分支的 ldarg.0/call get_State/ldc.i4.1/beq.s/ldarg.0/call get_State/ldc.i4.0/ceq/br.s/ldc.i4.1 十指令段替换为 ldarg.0 + call G9908.OngoingOrNotYetAccepted(Quest)。\n" +
            "等价性：State getter 只读 acceptanceExpireTick/ended/endOutcome/acceptanceTick 与 TickManager.TicksGame（方法内 tick 不变），两次读之间无回调/无字段写入；单次求值结果与原两次读取相同。\n" +
            "安全阀：未启用/非主线程/异常 -> helper 按原式两次读取 State 或走原生比较；只匹配唯一 OngoingOrNotYetAccepted 分支序列；Validate 锚定 codeSize=286、104 指令、get_State 4、switch 1、get_Historical 1、Notify_QuestSignalReceived 1。";

        private static MethodInfo targetMethod;
        private static MethodInfo helperMethod;
        private static long hits, fallbacks, faults, rewrites;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(Quest), "Notify_SignalReceived", new Type[] { typeof(Signal) });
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
            if (Gate.ContractPolicyVersion < 4) return "G9908要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9908宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9908目标方法缺失：Quest::Notify_SignalReceived(Signal)";
            if (t.IsStatic) return "G9908目标变成了静态方法";
            if (t.ReturnType != typeof(void)) return "G9908目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Signal))
                return "G9908目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 286) return "G9908锚点失败：codeSize=" + cs + "，要求286";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 104) return "G9908锚点失败：指令数=" + nIns + "，要求104";
            int nState = S062IlScan.CountCall(t, "get_State", "Quest");
            int nHist = S062IlScan.CountCall(t, "get_Historical", "Quest");
            int nNotify = S062IlScan.CountCall(t, "Notify_QuestSignalReceived", "QuestPart");
            int nStarts = S062IlScan.CountCall(t, "StartsWith", "String");
            if (nState < 0 || nHist < 0 || nNotify < 0 || nStarts < 0)
                return "G9908锚点失败：方法体不可读（IL解码失败）";
            if (nState != 4 || nHist != 1 || nNotify != 1 || nStarts != 1)
                return "G9908锚点失败：get_State/get_Historical/Notify_QuestSignalReceived/StartsWith=" +
                       nState + "/" + nHist + "/" + nNotify + "/" + nStarts + "，要求4/1/1/1";
            int nSwitch = S062IlScan.CountOp(t, "switch");
            if (nSwitch != 1) return "G9908锚点失败：switch=" + nSwitch + "，要求1";
            int nGlobal = S062IlScan.CountField(t, "global", "Signal");
            int nTag = S062IlScan.CountField(t, "tag", "Signal");
            int nId = S062IlScan.CountField(t, "id", "Quest");
            if (nGlobal != 1 || nTag != 1 || nId != 1)
                return "G9908锚点失败：global/tag/id=" + nGlobal + "/" + nTag + "/" + nId + "，要求1/1/1";
            int nQ = S062IlScan.CountLdstr(t, "Quest");
            int nDot = S062IlScan.CountLdstr(t, ".");
            if (nQ != 1 || nDot != 1)
                return "G9908锚点失败：ldstr Quest/./=" + nQ + "/" + nDot + "，要求1/1";
            return null;
        }

        private static bool IsGetState(CodeInstruction c)
        {
            if (c == null || c.opcode != OpCodes.Call) return false;
            MethodInfo m = c.operand as MethodInfo;
            return m != null && m.Name == "get_State" && m.DeclaringType == typeof(Quest);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9908", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                helperMethod = typeof(G9908).GetMethod("OngoingOrNotYetAccepted", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(Quest) }, null);
                if (helperMethod == null || src.Count != 104) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                int at = -1;
                for (int j = 0; j + 10 < src.Count; j++)
                {
                    if (src[j].opcode != OpCodes.Ldarg_0) continue;
                    if (!IsGetState(src[j + 1])) continue;
                    if (src[j + 2].opcode != OpCodes.Ldc_I4_1) continue;
                    if (src[j + 3].opcode != OpCodes.Beq_S && src[j + 3].opcode != OpCodes.Beq) continue;
                    if (src[j + 4].opcode != OpCodes.Ldarg_0) continue;
                    if (!IsGetState(src[j + 5])) continue;
                    if (src[j + 6].opcode != OpCodes.Ldc_I4_0) continue;
                    if (src[j + 7].opcode != OpCodes.Ceq) continue;
                    if (src[j + 8].opcode != OpCodes.Br_S && src[j + 8].opcode != OpCodes.Br) continue;
                    if (src[j + 9].opcode != OpCodes.Ldc_I4_1) continue;
                    if (src[j + 10].opcode != OpCodes.Stloc_3) continue;
                    if (at >= 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    at = j;
                }
                if (at < 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                List<CodeInstruction> result = new List<CodeInstruction>(src.Count - 8);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == at)
                    {
                        result.Add(src[i]);
                        CodeInstruction call = new CodeInstruction(OpCodes.Call, helperMethod);
                        // ⚠ V7 排雷（LOW）：被替换的 src[i+1..i+9] 共 9 条里任意一条上的分支落点 labels 与异常区块 blocks
                        //   都必须迁到合并后的 call 上（原只继承了 src[i+1].labels，其余 8 条的 labels/blocks 会丢）。
                        for (int k = 1; k <= 9; k++) IL.MoveMeta(src[i + k], call);
                        result.Add(call);
                        i += 9;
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
                Probe.ReportException(Slot, "G9908", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static bool OngoingOrNotYetAccepted(Quest q)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                return q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted;
            }
            try
            {
                hits++;
                QuestState s = q.State;
                return s == QuestState.Ongoing || s == QuestState.NotYetAccepted;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G9908.state/" + Gate.Desc(e)); } catch { }
                return q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted;
            }
        }

        public static void Clear()
        {
            hits = fallbacks = faults = rewrites = 0;
            helperMethod = null;
        }

        public static string Report()
        {
            return "G9908 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9908 State 单次求值命中=" + hits + "｜回退原式两次读取=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites;
        }
    }
}
