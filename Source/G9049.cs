using System;
using System.Reflection;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    // G9049：Verse.ProfilerUI.ProfilerHistogramWidget::FindGcMark(int)
    
    
    //
    // 1.7 取证（直接读取 1.7 版 Assembly-CSharp.dll，非转述）：
    
    
    //   逐指令核对（原文解码）：
    
    
    
    
    
    //     private int FindGcMark(int offset)
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 FindGcMark，按原 IL 的短路次序逐句重放，把循环内每轮都要重读的
    //   gcMarks.Count 提到循环外读一次（原体每轮 2 次 get_Count ⇒ 现在 0 次），
    //   HoverSearchRadius() 仍只调用一次（原体本就在循环外，本模块不重复求值）。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：命中 offset 的返回值、offset-i 先于 offset+i 的扫描序、i 由 1 递增到 num、
    
    //   2. 环计数：ProfilerBarRing.Count 只是 count 字段（get_Count 直读）；FindGcMark 体内无任何写点
    
    //      HoverSearchRadius 只读 width 并经 Pitch 读 SlotCapacity/zoom、不写 gcMarks ⇒ 单次调用内 Count 恒定。
    //   3. 索引器：仍逐次调用 ProfilerBarRing 的索引器（本模块不碰 values 数组与 newestIndex），
    //      故回绕语义与原体逐字相同。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：Profiler UI 只在 Unity 主线程绘制；本模块无跨帧可变缓存、无静态引用逃逸。
    //   6. 异常面：原体在 offset 为负等越界情形抛出的异常，本模块 catch 后 return true 交还原生执行，
    //      由原体原样抛出（不吞异常、不改异常类型）。
    //
    
    
    //      已无重复求值可消；本模块照实保留一次调用，不宣称该收益。
    
    //      本模块照原样调用索引器，不复制宿主的 values/newestIndex 回绕逻辑（复制即易碎重复实现）。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、任何异常 ⇒ catch 内 fallbacks++ 并 return true，交还原生执行。
    //   本模块不跨帧缓存、不持有引用、不随存档保留。
    [LeanModule("G9049", "直方图 GC 标记定位：环缓冲计数提到循环外", 1, HostGen.V17)]
    public static class G9049
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（823）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 822;

        public const string ContractId = "G9049.VC-RH-HISTOGRAM_RING_SCAN_REFRESH.gcmark-count-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerHistogramWidget::FindGcMark(int)@0x06003DB0" +
            "（1.7 实测 codeSize=144 / 71 指令 / get_Count 3 次 / get_Item 3 次 / HoverSearchRadius 1 次）。\n" +
            "消除的成本：循环内每一轮重复读取 gcMarks.Count（原体每轮 2 次 get_Count），改为进循环前读一次。\n" +
            "做法：Prefix 接管 FindGcMark，按原 IL 的短路次序重放；索引器仍逐次调用，只把环计数提升为局部量。\n" +
            "行为严格等价依据：单次调用内 gcMarks 无写点（逐指令核对无 stfld/stsfld/stind/stelem），Count 恒定。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、环引用为空、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：Profiler 窗口打开、FindHover 做命中定位时每帧调用。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 144;
        private const int TargetInsns = 71;
        private const int TargetCountCalls = 3;
        private const int TargetItemCalls = 3;
        private const int TargetRadiusCalls = 1;
        private const int TargetGcMarksReads = 6;

        private static Type WidgetType;
        private static MethodInfo MFindGcMark;
        private static MethodInfo MHoverSearchRadius;
        private static Func<ProfilerHistogramWidget, int> HoverRadiusFn;
        private static FieldInfo FGcMarks;
        private static bool resolved;

        private static long hits;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                WidgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerHistogramWidget");
                if (WidgetType == null) return;
                MFindGcMark = AccessTools.Method(WidgetType, "FindGcMark", new Type[] { typeof(int) });
                MHoverSearchRadius = AccessTools.Method(WidgetType, "HoverSearchRadius", Type.EmptyTypes);
                FGcMarks = AccessTools.Field(WidgetType, "gcMarks");
                if (MHoverSearchRadius != null)
                    HoverRadiusFn = AccessTools.MethodDelegate<Func<ProfilerHistogramWidget, int>>(MHoverSearchRadius);
            }
            catch (Exception ex)
            {
                MFindGcMark = null;
                HoverRadiusFn = null;
                FGcMarks = null;
                if (State != null) State.Reason = "G9049 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MFindGcMark;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9049), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，按原短路次序重放，环计数只读一次
        // =================================================================
        private static bool Prefix(ProfilerHistogramWidget __instance, int offset, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                FieldInfo gcField = FGcMarks;
                Func<ProfilerHistogramWidget, int> radiusFn = HoverRadiusFn;
                if (gcField == null || radiusFn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ProfilerBarRing gcMarks = gcField.GetValue(__instance) as ProfilerBarRing;
                if (gcMarks == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int count = gcMarks.Count;
                if (offset < count && gcMarks[offset] > 0f)
                {
                    __result = offset;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                int num = radiusFn(__instance);
                for (int i = 1; i <= num; i++)
                {
                    int lo = offset - i;
                    if (lo >= 0 && lo < count && gcMarks[lo] > 0f)
                    {
                        __result = lo;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                    int hi = offset + i;
                    if (hi < count && gcMarks[hi] > 0f)
                    {
                        __result = hi;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                __result = -1;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9049", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9049 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (WidgetType == null)
                return "G9049 目标类型缺失：Verse.ProfilerUI.ProfilerHistogramWidget";
            MethodInfo t = MFindGcMark;
            if (t == null)
                return "G9049 目标方法缺失：FindGcMark(int)";
            if (t.DeclaringType != WidgetType)
                return "G9049 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9049 目标极性错误：FindGcMark 1.7 实测为实例方法，不得按静态目标绑定";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(int) || ps[0].Name != "offset")
                return "G9049 目标签名异常：要求 (System.Int32 offset)，1.7 实测形参名 offset";
            if (t.ReturnType != typeof(int))
                return "G9049 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Int32";

            FieldInfo gf = FGcMarks;
            if (gf == null) return "G9049 反射成员缺失：gcMarks";
            if (gf.IsStatic) return "G9049 gcMarks 极性错误：1.7 实测为实例字段";
            if (gf.FieldType == null || gf.FieldType.Name != "ProfilerBarRing")
                return "G9049 gcMarks 类型异常：" + (gf.FieldType == null ? "(null)" : gf.FieldType.FullName) + "，1.7 实测 Verse.ProfilerUI.ProfilerBarRing";
            if (MHoverSearchRadius == null) return "G9049 反射成员缺失：HoverSearchRadius()";
            if (HoverRadiusFn == null) return "G9049 强类型委托构建失败：HoverSearchRadius";

            MethodInfo pre = typeof(G9049).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9049 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != WidgetType || pp[1].ParameterType != typeof(int) ||
                pp[2].ParameterType != typeof(int).MakeByRefType())
                return "G9049 Prefix 签名异常：要求 bool Prefix(__instance, int offset, ref int __result)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9049 锚点：FindGcMark codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9049 锚点：FindGcMark 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cCount = S062IlScan.CountCall(t, "get_Count", "ProfilerBarRing");
            if (cCount != TargetCountCalls)
                return "G9049 锚点：FindGcMark 内 get_Count=" + cCount + "，1.7 实测 " + TargetCountCalls;
            int cItem = S062IlScan.CountCall(t, "get_Item", "ProfilerBarRing");
            if (cItem != TargetItemCalls)
                return "G9049 锚点：FindGcMark 内 get_Item=" + cItem + "，1.7 实测 " + TargetItemCalls;
            int cRad = S062IlScan.CountCall(t, "HoverSearchRadius", "ProfilerHistogramWidget");
            if (cRad != TargetRadiusCalls)
                return "G9049 锚点：FindGcMark 内 HoverSearchRadius=" + cRad + "，1.7 实测 " + TargetRadiusCalls;
            int cField = S062IlScan.CountField(t, "gcMarks", "ProfilerHistogramWidget");
            if (cField != TargetGcMarksReads)
                return "G9049 锚点：FindGcMark 内 gcMarks 访问=" + cField + "，1.7 实测 " + TargetGcMarksReads;

            // 负对照：判据必须能 fail，否则是恒真判据
            if (AccessTools.Method(WidgetType, "FindGcMarkX", new Type[] { typeof(int) }) != null)
                return "G9049 负对照失守：编造方法 FindGcMarkX 竟然存在（判据空转）";
            if (AccessTools.Field(WidgetType, "gcMarksX") != null)
                return "G9049 负对照失守：编造字段 gcMarksX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9049 接管=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
