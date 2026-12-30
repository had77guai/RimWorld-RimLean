using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // VBF02 · 可选原版缺陷修复（默认关闭）：
    //   RimWorld.Planet.Gravship::UpdateBoundingBoxes(HashSet<IntVec3> occupiedCells)
    //
    // 原版缺陷：内层逐列校验循环里，第一个占用检查按列号 l 取格子，第二个重复占用守卫
    //   却恒查固定列 i+1，循环变量 l 被旁路。对照写入循环按列逐格加入守卫集，
    //   重复守卫的列号必须与候选列一一对应；该笔误会导致已打包区域漏检、矩形碎片交叠。
    //
    // 修复方式：转译层仅把第二守卫格子构造里的常量 1 替换为循环变量 l（同一局部槽位），
    //   其余 IL（占用检查、双循环写入、CellRect 构造与入表）保持原样。
    //
    // 本模块默认关闭，需在设置页手动勾选；锚点不符或转译异常时原样回退原版 IL。
    // 注意：开启后行为与原版存在可见差异，这正是缺陷修复本身，不属于严格行为等价优化。
    [LeanModule("VBF02", "可选原版缺陷修复：舰船占用矩形重复守卫列号笔误（默认关闭）", 0, HostGen.V17), HarmonyPatch]
    public static class VBF02
    {
        public static ModuleState State;
        private const int Slot = 902;
        public const string ContractId = "VBF02.GS.updateboundingboxes-dup-guard-column.v1";
        public const string ContractDescription =
            "改什么：舰船占用矩形分解的内层逐列校验循环中，重复占用守卫固定检查列 i+1，" +
            "未随循环变量 l 变化，已打包区域可能漏检、矩形碎片交叠。\n" +
            "做法：本模块为可选修复、默认关闭，在转译层仅把第二守卫格子构造里的常量 1 替换为循环变量 l；" +
            "占用检查、双循环写入、CellRect 构造与入表保持原样。\n" +
            "边界：开启后行为与原版存在可见差异，这正是缺陷修复本身；模块关闭时原生方法体不做任何改动。\n" +
            "安全阀：锚点（方法存在、实例、签名、方法体规模、关键调用计数）任一不符，或转译过程出现异常，" +
            "原样回退原版 IL。";

        private static MethodInfo targetMethod;
        private static long faults, rewrites, hits, fallbacks;
        // 故障原因拆分（与 faults 总计一一对应：每次 faults++ 必同点递增其一）：
        private static long diagCopyFault, diagNullInput, diagLocalsShort, diagSlot8Type,
            diagLoopVarMissing, diagDuplicateSite, diagSiteNotFound, diagCatchFault;

        private const int TargetCodeSize = 368;
        private const int TargetInsns = 172;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.Planet.Gravship");
                if (t != null)
                    targetMethod = t.GetMethod("UpdateBoundingBoxes",
                        BindingFlags.NonPublic | BindingFlags.Instance);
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
            if (Gate.ContractPolicyVersion < 4) return "VBF02要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "VBF02宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "VBF02目标方法缺失：Gravship::UpdateBoundingBoxes(HashSet<IntVec3>)";
            if (t.IsStatic) return "VBF02锚点失败：目标变成了静态方法";
            if (t.ReturnType != typeof(void)) return "VBF02锚点失败：返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1) return "VBF02锚点失败：形参个数漂移";
            if (ps[0].ParameterType != typeof(HashSet<IntVec3>)) return "VBF02锚点失败：形参类型漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize) return "VBF02锚点失败：codeSize=" + cs + "，要求" + TargetCodeSize;
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != TargetInsns) return "VBF02锚点失败：指令数=" + nIns + "，要求" + TargetInsns;

            int nContains = S062IlScan.CountCall(t, "Contains", "HashSet`1");
            int nAdd = S062IlScan.CountCall(t, "Add", "HashSet`1");
            int nRectAdd = S062IlScan.CountCall(t, "Add", "List`1");
            int nRectCtor = S062IlScan.CountCall(t, ".ctor", "CellRect");
            int nCellCtor = S062IlScan.CountCall(t, ".ctor", "IntVec3");
            if (nContains < 0 || nAdd < 0 || nRectAdd < 0 || nRectCtor < 0 || nCellCtor < 0)
                return "VBF02锚点失败：方法体不可读（IL解码失败）";
            if (nContains != 5) return "VBF02锚点失败：HashSet.Contains 命中数=" + nContains + "，要求5";
            if (nAdd != 1) return "VBF02锚点失败：HashSet.Add 命中数=" + nAdd + "，要求1";
            if (nRectAdd != 1) return "VBF02锚点失败：List<CellRect>.Add 命中数=" + nRectAdd + "，要求1";
            if (nRectCtor != 1) return "VBF02锚点失败：CellRect 构造数=" + nRectCtor + "，要求1";
            if (nCellCtor != 5) return "VBF02锚点失败：IntVec3 构造数=" + nCellCtor + "，要求5";

            // 循环变量 l 位于局部槽位 8，且必须是 int32
            System.Reflection.MethodBody body;
            try { body = t.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "VBF02", e); return "VBF02锚点失败：方法体不可读"; }
            if (body == null || body.LocalVariables.Count < 9) return "VBF02锚点失败：局部槽位不足";
            if (body.LocalVariables[8].LocalType != typeof(int))
                return "VBF02锚点失败：局部槽位 8 类型漂移";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; diagCopyFault++; fallbacks++; Probe.ReportException(Slot, "VBF02", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                MethodInfo t = ResolveTarget();
                if (t == null || generator == null) { faults++; diagNullInput++; fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                System.Reflection.MethodBody body = t.GetMethodBody();
                if (body == null || body.LocalVariables.Count < 9) { faults++; diagLocalsShort++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (body.LocalVariables[8].LocalType != typeof(int)) { faults++; diagSlot8Type++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                // 从既有指令中复用循环变量 l 的 LocalBuilder（局部槽位 8）
                LocalBuilder lLoc = null;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode == OpCodes.Ldloc_S && src[i].operand is LocalBuilder lb && lb.LocalIndex == 8)
                    { lLoc = lb; break; }
                }
                if (lLoc == null) { faults++; diagLoopVarMissing++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                // 找出缺陷形状站点：第二守卫格子构造的 X 坐标 = ldloc.1 + 常量 1
                int defectConst = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "Contains") continue;
                    if (mi.DeclaringType != typeof(HashSet<IntVec3>)) continue;

                    int ctor = i - 1;
                    if (ctor < 6) continue;
                    MethodInfo ci = src[ctor].operand as MethodInfo;
                    if (ci == null || ci.Name != ".ctor" || ci.DeclaringType != typeof(IntVec3)) continue;

                    // 栈序（自构造指令回读）：z=j+num2 相加、ldloc.2、ldloc.s 5、
                    //   y=0、x 相加、常量、ldloc.1
                    if (src[ctor - 1].opcode != OpCodes.Add) continue;
                    if (src[ctor - 2].opcode != OpCodes.Ldloc_S) continue;
                    if (src[ctor - 3].opcode != OpCodes.Ldloc_2) continue;
                    if (src[ctor - 4].opcode != OpCodes.Ldc_I4_0) continue;
                    if (src[ctor - 5].opcode != OpCodes.Add) continue;
                    if (src[ctor - 7].opcode != OpCodes.Ldloc_1) continue;
                    if (src[ctor - 6].opcode != OpCodes.Ldc_I4_1) continue;

                    if (defectConst >= 0) { faults++; diagDuplicateSite++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    defectConst = ctor - 6;
                }
                if (defectConst < 0) { faults++; diagSiteNotFound++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                CodeInstruction loadL = new CodeInstruction(OpCodes.Ldloc_S, lLoc);
                IL.MoveMeta(src[defectConst], loadL);
                src[defectConst] = loadL;

                rewrites++;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return src;
            }
            catch (Exception e)
            {
                faults++; diagCatchFault++; fallbacks++;
                Probe.ReportException(Slot, "VBF02", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static void Clear()
        {
            faults = rewrites = hits = fallbacks = 0;
            diagCopyFault = diagNullInput = diagLocalsShort = diagSlot8Type = 0;
            diagLoopVarMissing = diagDuplicateSite = diagSiteNotFound = diagCatchFault = 0;
            targetMethod = null;
        }

        public static string Report()
        {
            return "VBF02 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "VBF02 守卫列号修复命中=" + hits + "｜回退原生=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites +
                   "｜故障原因(拷贝失败/空输入/局部不足/槽8类型漂移/循环变量缺失/重复站点/站点未找到/转译异常)=" +
                   diagCopyFault + "/" + diagNullInput + "/" + diagLocalsShort + "/" + diagSlot8Type + "/" +
                   diagLoopVarMissing + "/" + diagDuplicateSite + "/" + diagSiteNotFound + "/" + diagCatchFault;
        }

        public static string Stats()
        {
            return "faults=" + faults + " rewrites=" + rewrites + " hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
