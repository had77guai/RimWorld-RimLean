// ============================================================================
// G9309 · 预编译着色器阶段记录相等：sealed 合同恒等短路 + 字段引用直比
//   目标：Waylith.Rendering.PrecompiledShaderStages::Equals(PrecompiledShaderStages)



//   成本：编译器合成的 record Equals 每次调用都要走
//         get_EqualityContract ×2 → Type::op_Equality
//         → EqualityComparer<byte[]>.Default ×2 → Equals ×2
//         → EqualityComparer<bool>.Default → Equals，
//         全是虚派发 + 单例属性取值。
//   本模块：Prefix 直接判「other 为 null ⇒ false；否则三字段逐项相等」。
//         sealed ⇒ EqualityContract 恒为同一类型对象，那次比较恒真、可安全消除；
//         byte[] 的 EqualityComparer<byte[]>.Default 即引用相等（数组不覆写 Equals），
//         故用 ReferenceEquals（不逐元素扫描，与原版一致）；bool 用 ==。
//   安全阀：类型不再 sealed / 目标签名漂移 / IL 锚点不符 ⇒ Validate 报原因、模块不装；
//         补丁体任何异常 ⇒ return true 交还原版执行。
// ============================================================================
using System;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9309", "预编译着色器阶段记录相等判定直比", 1, HostGen.V17)]
    public static class G9309
    {
        public static ModuleState State;
        private const int Slot = 626;
        public const string ContractId = "G9309.VC-W4-RECORD_SYNTHESIZED_EQUALITY_HASH.precompiled-shader-stages-equals.v1";
        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.PrecompiledShaderStages::Equals(Waylith.Rendering.PrecompiledShaderStages)@0x06000DD0。\n" +
            "消除的成本路径：record 合成 Equals 里的 get_EqualityContract×2 + Type::op_Equality + EqualityComparer<byte[]>.Default×2 + Equals×2 + EqualityComparer<bool>.Default + Equals，全部是虚派发与单例取值。\n" +
            "做法：Harmony Prefix 直接判「other 为 null ⇒ false；否则 Vertex/Fragment 引用相等且 bool 相等」，命中即短路原方法。\n" +
            "行为严格等价依据：类型 sealed ⇒ 两侧 EqualityContract 恒为同一类型对象、该比较恒真；byte[] 的 EqualityComparer<byte[]>.Default 即引用相等（数组不覆写 Equals），ReferenceEquals 逐位等价且不引入逐元素扫描；bool 的 EqualityComparer<bool>.Default 即 ==。\n" +
            "安全阀：非 sealed、目标签名漂移、IL 锚点不符 ⇒ Validate 报原因、模块不装；补丁体异常 ⇒ 交还原版。\n" +
            "触发生效条件：该记录参与相等判定时（Equals(object) 与 op_Equality 都会转调本方法）。";

        // 当前实读记录值：只进 Report，不作硬放行判据（Validate 只断言结构关系）。
        private const int EvidenceCodeSize = 101;
        private const int EvidenceInsns = 36;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static int anchorCodeSize = -1;
        private static int anchorInsns = -1;

        private static long hits, skipped, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(PrecompiledShaderStages), "Equals",
                new Type[] { typeof(PrecompiledShaderStages) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9309 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9309 目标方法缺失：Waylith.Rendering.PrecompiledShaderStages::Equals(PrecompiledShaderStages)";
            if (t.IsStatic)
                return "G9309 目标不再是实例方法（绑定形态变了，须改用 __0）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1)
                return "G9309 目标形参数=" + ps.Length + "，要求 1";
            if (ps[0].Name != "other" || ps[0].ParameterType != typeof(PrecompiledShaderStages))
                return "G9309 目标形参=(" + ps[0].Name + ":" + ps[0].ParameterType.Name
                    + ")，要求 (other:PrecompiledShaderStages)：补丁按名绑定，改名即静默挂 0 个";
            if (!typeof(PrecompiledShaderStages).IsSealed)
                return "G9309 类型不再是 sealed：EqualityContract 不再恒等，不得消除那次比较";
            
            // 类型一变就是静默偏差（原版会按值相等、本模块按引用相等）。
            FieldInfo fv = AccessTools.Field(typeof(PrecompiledShaderStages), "<Vertex>k__BackingField");
            FieldInfo ff = AccessTools.Field(typeof(PrecompiledShaderStages), "<Fragment>k__BackingField");
            FieldInfo fst = AccessTools.Field(typeof(PrecompiledShaderStages), "<ScaleOffsetTextureST>k__BackingField");
            if (fv == null || fv.IsStatic || fv.FieldType != typeof(byte[])
                || ff == null || ff.IsStatic || ff.FieldType != typeof(byte[])
                || fst == null || fst.IsStatic || fst.FieldType != typeof(bool))
                return "G9309 字段形态变了（要求实例字段 byte[] Vertex, byte[] Fragment, bool ScaleOffsetTextureST）";

            MethodInfo pre = typeof(G9309).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9309 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3
                || pp[0].Name != "__instance" || pp[0].ParameterType != typeof(PrecompiledShaderStages)
                || pp[1].Name != "other" || pp[1].ParameterType != typeof(PrecompiledShaderStages)
                || pp[2].Name != "__result" || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9309 Prefix 签名必须逐字为 (PrecompiledShaderStages __instance, PrecompiledShaderStages other, ref bool __result)";

            
            int cs = S062IlScan.CodeSize(t);
            int ins = S062IlScan.CountInstructions(t);
            if (cs < 0 || ins < 0) return "G9309 方法体不可读（IL 解码失败）";
            int equ = S062IlScan.CountCall(t, "get_EqualityContract", "PrecompiledShaderStages");
            int teq = S062IlScan.CountCall(t, "op_Equality", "Type");
            int defCmp = S062IlScan.CountCall(t, "get_Default", "EqualityComparer`1");
            int eqCmp = S062IlScan.CountCall(t, "Equals", "EqualityComparer`1");
            int fldV = S062IlScan.CountField(t, "<Vertex>k__BackingField", "PrecompiledShaderStages");
            int fldF = S062IlScan.CountField(t, "<Fragment>k__BackingField", "PrecompiledShaderStages");
            int fldS = S062IlScan.CountField(t, "<ScaleOffsetTextureST>k__BackingField", "PrecompiledShaderStages");
            int brFalse = S062IlScan.CountOp(t, "brfalse.s");
            int beq = S062IlScan.CountOp(t, "beq.s");
            int rets = S062IlScan.CountOp(t, "ret");
            if (equ < 0 || teq < 0 || defCmp < 0 || eqCmp < 0 || fldV < 0 || fldF < 0 || fldS < 0
                || brFalse < 0 || beq < 0 || rets < 0)
                return "G9309 锚点计数不可读（IL 解码失败）";
            if (equ != 2) return "G9309 锚点失败：get_EqualityContract=" + equ + "，要求 2";
            if (teq != 1) return "G9309 锚点失败：Type::op_Equality=" + teq + "，要求 1";
            if (defCmp != 3) return "G9309 锚点失败：EqualityComparer 单例取值=" + defCmp + "，要求 3";
            if (eqCmp != 3) return "G9309 锚点失败：EqualityComparer::Equals=" + eqCmp + "，要求 3";
            if (fldV != 2 || fldF != 2 || fldS != 2)
                return "G9309 锚点失败：三字段读取=(" + fldV + "," + fldF + "," + fldS + ")，要求各 2";
            if (brFalse != 4) return "G9309 锚点失败：brfalse.s=" + brFalse + "，要求 4";
            if (beq != 1) return "G9309 锚点失败：beq.s=" + beq + "，要求 1";
            if (rets != 3) return "G9309 锚点失败：ret=" + rets + "，要求 3";

            anchorCodeSize = cs;
            anchorInsns = ins;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo t = targetMethod;
            MethodInfo pre = typeof(G9309).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（other）：补丁框架对普通形参按名绑定。
        // is null 而非 == null：该记录自带 op_Equality，用 == 会绕回被补丁的方法。
        private static bool Prefix(PrecompiledShaderStages __instance, PrecompiledShaderStages other, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { skipped++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance is null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (other is null) { __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                __result = ReferenceEquals(__instance.Vertex, other.Vertex)
                        && ReferenceEquals(__instance.Fragment, other.Fragment)
                        && __instance.ScaleOffsetTextureST == other.ScaleOffsetTextureST;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9309", e);
                fallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9309 命中=" + hits + "｜未启用放行=" + skipped + "｜故障回落=" + fallbacks
                + "｜锚点 codeSize=" + anchorCodeSize + " ins=" + anchorInsns
                + "（证词 " + EvidenceCodeSize + "B/" + EvidenceInsns + "）";
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            hits = skipped = fallbacks = 0;
            anchorCodeSize = -1;
            anchorInsns = -1;
        }
    }
}
