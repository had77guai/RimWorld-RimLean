using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    
    
    
    
    // 未启用/非主线程/异常 => 仍走 Contains（语义与 Any 谓词等价），不改累积范围。
    [LeanModule("G9906", "FloatMenuOptionProvider_WorkGivers.GetWorkGiverOption 标签去重改 HashSet.Contains", 2, HostGen.V17), HarmonyPatch]
    public static class G9906
    {
        public static ModuleState State;
        private const int Slot = 896;
        public const string ContractId = "G9906.D9.5.workgiver-tmpusedlabels-contains.v1";
        public const string ContractDescription =
            "改什么：GetWorkGiverOption 尾部用 tmpUsedLabels.Any(used => used == menuOption.Label) 判重，Any 枚举 HashSet 并分配闭包委托。\n" +
            "做法：TRANSPILER 将 ldsfld tmpUsedLabels + ldloc.0 + ldftn <GetWorkGiverOption>b__0 + newobj Func<string,bool> + call Enumerable.Any 五条指令原位替换为 ldsfld + ldloc.0 + ldfld menuOption + callvirt get_Label + 静态 helper UsedLabelContains。\n" +
            "等价性：tmpUsedLabels 默认比较器 EqualityComparer<string>.Default 与 string== 同为 ordinal 判等；累积范围不变（同帧先 Add 后查）；无 Rand/日志/枚举顺序依赖。\n" +
            "安全阀：只匹配唯一五指令序列，匹配数不为 1 或异常则整段原样返回；Validate 锚定 codeSize=2025、600 指令、tmpUsedLabels 1、Any 1、b__0 1。";

        private static MethodInfo targetMethod;
        private static long hits, fallbacks, faults, rewrites;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(FloatMenuOptionProvider_WorkGivers), "GetWorkGiverOption");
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
            if (Gate.ContractPolicyVersion < 4) return "G9906要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9906宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9906目标方法缺失：FloatMenuOptionProvider_WorkGivers::GetWorkGiverOption";
            if (t.IsStatic) return "G9906目标变成了静态方法";
            if (t.ReturnType == null || t.ReturnType.FullName != "Verse.FloatMenuOption")
                return "G9906目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType.Name != "Pawn"
                || ps[1].ParameterType.Name != "WorkGiverDef"
                || ps[2].ParameterType.Name != "LocalTargetInfo"
                || ps[3].ParameterType.Name != "FloatMenuContext")
                return "G9906目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 2025) return "G9906锚点失败：codeSize=" + cs + "，要求2025";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 600) return "G9906锚点失败：指令数=" + nIns + "，要求600";
            int nField = S062IlScan.CountField(t, "tmpUsedLabels", "FloatMenuOptionProvider_WorkGivers");
            if (nField != 1) return "G9906锚点失败：tmpUsedLabels 字段引用=" + nField + "，要求1";
            int nAny = S062IlScan.CountCall(t, "Any", "Enumerable");
            int nLambda = S062IlScan.CountCall(t, "<GetWorkGiverOption>b__0", null);
            if (nAny < 0 || nLambda < 0)
                return "G9906锚点失败：方法体不可读（IL解码失败）";
            if (nAny != 1) return "G9906锚点失败：Enumerable.Any 调用=" + nAny + "，要求1";
            if (nLambda != 1) return "G9906锚点失败：闭包谓词 b__0 命中=" + nLambda + "，要求1";
            int nDecorate = S062IlScan.CountCall(t, "DecoratePrioritizedTask", "FloatMenuUtility");
            if (nDecorate != 1) return "G9906锚点失败：DecoratePrioritizedTask 调用=" + nDecorate + "，要求1";
            int nLdftn = S062IlScan.CountOp(t, "ldftn");
            if (nLdftn != 2) return "G9906锚点失败：ldftn=" + nLdftn + "，要求2";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9906", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                FieldInfo tmpField = AccessTools.Field(typeof(FloatMenuOptionProvider_WorkGivers), "tmpUsedLabels");
                MethodInfo getLabel = AccessTools.PropertyGetter(typeof(FloatMenuOption), "Label");
                MethodInfo helper = typeof(G9906).GetMethod("UsedLabelContains", BindingFlags.Public | BindingFlags.Static,
                    null, new Type[] { typeof(HashSet<string>), typeof(string) }, null);
                if (tmpField == null || getLabel == null || helper == null) { faults++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                int match = -1;
                FieldInfo menuField = null;
                for (int i = 0; i + 4 < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Ldsfld || !Equals(src[i].operand, tmpField)) continue;
                    if (src[i + 1].opcode != OpCodes.Ldloc_0) continue;
                    if (src[i + 2].opcode != OpCodes.Ldftn) continue;
                    MethodInfo lm = src[i + 2].operand as MethodInfo;
                    if (lm == null || lm.Name != "<GetWorkGiverOption>b__0" || lm.DeclaringType == null) continue;
                    if (src[i + 3].opcode != OpCodes.Newobj) continue;
                    ConstructorInfo ci = src[i + 3].operand as ConstructorInfo;
                    if (ci == null || ci.DeclaringType != typeof(Func<string, bool>)) continue;
                    if (src[i + 4].opcode != OpCodes.Call) continue;
                    MethodInfo any = src[i + 4].operand as MethodInfo;
                    if (any == null || any.Name != "Any" || any.DeclaringType == null ||
                        any.DeclaringType.Name != "Enumerable") continue;
                    if (match >= 0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    match = i;
                    menuField = lm.DeclaringType.GetField("menuOption", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (match < 0 || menuField == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                List<CodeInstruction> result = new List<CodeInstruction>(src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i != match) { result.Add(src[i]); continue; }
                    result.Add(src[i]);
                    result.Add(src[i + 1]);
                    CodeInstruction n2 = new CodeInstruction(OpCodes.Ldfld, menuField);
                    n2.labels.AddRange(src[i + 2].labels);
                    n2.blocks.AddRange(src[i + 2].blocks);
                    result.Add(n2);
                    CodeInstruction n3 = new CodeInstruction(OpCodes.Callvirt, getLabel);
                    n3.labels.AddRange(src[i + 3].labels);
                    n3.blocks.AddRange(src[i + 3].blocks);
                    result.Add(n3);
                    CodeInstruction n4 = new CodeInstruction(OpCodes.Call, helper);
                    n4.labels.AddRange(src[i + 4].labels);
                    n4.blocks.AddRange(src[i + 4].blocks);
                    result.Add(n4);
                    i += 4;
                }
                rewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return result;
            }
            catch (Exception e)
            {
                faults++;
                Probe.ReportException(Slot, "G9906", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static bool UsedLabelContains(HashSet<string> used, string label)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                return used.Contains(label);
            }
            hits++;
            return used.Contains(label);
        }

        public static void Clear()
        {
            hits = fallbacks = faults = rewrites = 0;
        }

        public static string Report()
        {
            return "G9906 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "G9906 HashSet.Contains 命中=" + hits + "｜回退等价Contains=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites;
        }
    }
}
