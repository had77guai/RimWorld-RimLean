using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9231", "房间内衬填充面积总和改手写求和", 3, HostGen.V17)]
    public static class G9231
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号(606)，打点见 SumCellRectBySelector（Transpiler 替换体，运行时被调用）；无 Miss/Fallback 分支（NA miss,fallback）（Probe.S2SlotsReady 门控）。
        private const int Slot = 605;
        public const string ContractId = "G9231.VC-RH-SKETCH_ROOM_LAYOUT_RESOLVE.fillwithpadding-sumasarea.v1";
        public const string ContractDescription =
            "承载 ExactKey FillWithPadding(FloatRange 重载)@0x06007493（实测 public static、void、cs99、39指令、无异常区；尾调内层 int 重载 @0x06007494）。选择器返回 CellRect.Area，loc0=总和/100f，Width 命名以实测为准。"
            + "消除 IL Enumerable.Sum<CellRect> 的 LINQ 分发；Transpiler 原地换单处 operand 为同签名助手，逐字调用传入选择器 checked 求和。空源/空选择器 ArgumentNullException、溢出 OverflowException 与原 Sum 一致；RandomInRange 等原样。"
            + "安全阀：命中与体内 Sum 总数不一致、Sum 后非 conv.r4、解析失败或异常时原样返回指令。触发 COLD_BOOT 房间内衬填充，无前置门。";
        private static MethodInfo targetMethod;
        private static MethodInfo sumHelper;
        private static bool resolved;
        private static long sumSites;
        private static long sumCalls;
        private static long transpilerApplied;
        private static long guardedFallbacks;
        private static string lastMatchFailure;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(RoomGenUtility), "FillWithPadding",
                    new Type[]
                    {
                        typeof(ThingDef), typeof(FloatRange), typeof(LayoutRoom), typeof(Map),
                        typeof(Nullable<Rot4>), typeof(Func<IntVec3, Rot4, CellRect, bool>),
                        typeof(List<Thing>), typeof(int), typeof(ThingDef), typeof(bool), typeof(bool),
                        typeof(Func<IntVec3, Rot4, Map, Thing>), typeof(Faction)
                    }, null);
                sumHelper = AccessTools.Method(typeof(G9231), "SumCellRectBySelector",
                    new Type[] { typeof(IEnumerable<CellRect>), typeof(Func<CellRect, int>) }, null);
            }
            catch (Exception) { targetMethod = null; sumHelper = null; }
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
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo trans = AccessTools.Method(typeof(G9231), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        private static int SumCellRectBySelector(IEnumerable<CellRect> source, Func<CellRect, int> selector)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            sumCalls++;
            if (source == null) throw new ArgumentNullException("source");
            if (selector == null) throw new ArgumentNullException("selector");
            int sum = 0;
            checked { foreach (CellRect rect in source) sum += selector(rect); }
            if (meter) ModuleProbe.Hit(Slot);
            return sum;
        }

        private static bool IsSumCall(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Call) return false;
            MethodInfo mi = ci.operand as MethodInfo;
            if (mi == null || mi.Name != "Sum" || !mi.IsGenericMethod) return false;
            Type[] ga = mi.GetGenericArguments();
            if (ga.Length != 1 || ga[0] != typeof(CellRect)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return mi.ReturnType == typeof(int) && ps.Length == 2
                && ps[0].ParameterType == typeof(IEnumerable<CellRect>)
                && ps[1].ParameterType == typeof(Func<CellRect, int>);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                sumSites = 0;
                lastMatchFailure = null;
                if (sumHelper == null) { lastMatchFailure = "助手解析失败"; return original; }
                int matches = 0, matchIndex = -1;
                for (int i = 0; i < original.Count; i++)
                {
                    if (!IsSumCall(original[i])) continue;
                    if (i + 1 >= original.Count || original[i + 1].opcode != OpCodes.Conv_R4)
                    {
                        lastMatchFailure = "Sum 调用后非 conv.r4（窄序列不符）";
                        return original;
                    }
                    matches++; matchIndex = i;
                }
                if (matches != 1)
                {
                    lastMatchFailure = "Sum 命中 " + matches + " 处（期望恰 1）";
                    return original;
                }
                original[matchIndex].operand = sumHelper;
                sumSites = matches;
                transpilerApplied++;
                return original;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                sumSites = 0;
                return original;
            }
        }

        private static bool DryRun(List<S062IlScan.Ins> ins, out int nReplaced)
        {
            nReplaced = 0;
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(ins.Count);
                for (int i = 0; i < ins.Count; i++) list.Add(new CodeInstruction(ins[i].Op, ins[i].Operand));
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(list));
                nReplaced = (int)sumSites;
                return after.Count > 0;
            }
            catch (Exception) { guardedFallbacks++; return false; }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9231 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null) return "G9231 目标方法缺失：FillWithPadding(FloatRange 重载)";
            if (t.DeclaringType != typeof(RoomGenUtility))
                return "G9231 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic) return "G9231 目标极性错误：实测为静态方法";
            if (t.ReturnType != typeof(void)) return "G9231 目标返回类型异常：" + t.ReturnType.FullName;
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 13 || ps[1].ParameterType != typeof(FloatRange) || ps[4].ParameterType != typeof(Nullable<Rot4>))
                return "G9231 目标形参异常：要求 13 参且第2参 FloatRange、第5参 Nullable<Rot4>";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9231 目标不在 Assembly-CSharp.dll";
            if (sumHelper == null) return "G9231 助手解析失败";
            ParameterInfo[] hp = sumHelper.GetParameters();
            if (sumHelper.ReturnType != typeof(int) || hp.Length != 2
                || hp[0].ParameterType != typeof(IEnumerable<CellRect>)
                || hp[1].ParameterType != typeof(Func<CellRect, int>))
                return "G9231 助手签名异常：须与 Sum<CellRect> 同栈型";
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9231 锚点失败：方法体不可解码 " + err;
            int inBody = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodInfo callee = ins[i].Operand as MethodInfo;
                if (callee == null || callee.DeclaringType == null) continue;
                if (callee.Name == "Sum" && callee.DeclaringType.Name == "Enumerable") inBody++;
            }
            if (inBody == 0) return "G9231 锚点失败：体内已无 Sum 调用点";
            int nReplaced;
            if (!DryRun(ins, out nReplaced)) return "G9231 锚点失败：转译器在当前 IL 上抛异常";
            if (nReplaced != inBody)
                return "G9231 锚点失败：Sum " + inBody + " 处仅替换 " + nReplaced + " 处（" + (lastMatchFailure == null ? "无" : lastMatchFailure) + "）";
            try
            {
                CellRect[] sample = new CellRect[] { new CellRect(0, 0, 2, 3), new CellRect(1, 1, 4, 1), new CellRect(0, 0, 0, 0) };
                Func<CellRect, int> sel = delegate (CellRect r) { return r.Area; };
                int expected = System.Linq.Enumerable.Sum(sample, sel);
                int actual = SumCellRectBySelector(sample, sel);
                if (actual != expected) return "G9231 自校准失败：助手 " + actual + " != Sum " + expected;
                if (SumCellRectBySelector(new CellRect[0], sel) != 0) return "G9231 自校准失败：空源应为 0";
            }
            catch (Exception e) { return "G9231 自校准异常：" + e.GetType().Name; }
            MethodInfo tr = AccessTools.Method(typeof(G9231), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9231 Transpiler 签名异常";
            ParameterInfo[] trp = tr.GetParameters();
            if (trp.Length != 1 || trp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9231 Transpiler 形参异常：必须接收指令流";
            if (AccessTools.Method(typeof(RoomGenUtility), "FillWithPadding_G9231_FABRICATED",
                    new Type[]
                    {
                        typeof(ThingDef), typeof(FloatRange), typeof(LayoutRoom), typeof(Map),
                        typeof(Nullable<Rot4>), typeof(Func<IntVec3, Rot4, CellRect, bool>),
                        typeof(List<Thing>), typeof(int), typeof(ThingDef), typeof(bool), typeof(bool),
                        typeof(Func<IntVec3, Rot4, Map, Thing>), typeof(Faction)
                    }, null) != null)
                return "G9231 负对照失败：伪造方法名被解析到";
            return null;
        }

        public static string Report()
        {
            return "G9231 sumSites=" + sumSites + " sumCalls=" + sumCalls
                + " transpilerApplied=" + transpilerApplied + " fallbacks=" + guardedFallbacks
                + " targets=" + Targets().Length;
        }
    }
}
