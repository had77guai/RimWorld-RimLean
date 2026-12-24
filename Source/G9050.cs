using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse.ProfilerUI;

namespace RimLean
{
    // G9050：Verse.ProfilerUI.ProfilerHistogramWidget::FindUnambiguousBar(int,float)
    
    
    //
    // 1.7 取证（直接读取 1.7 版 Assembly-CSharp.dll，非转述）：
    
    //   元数据形参名实测为 hitOffset / y（按名绑定，防静默零挂载）。
    
    //   ProfilerBarRing::get_Item、UnityEngine.Mathf::Min、UnityEngine.Mathf::Max。
    //   逐指令核对（原文解码）：
    
    
    
    
    
    
    
    
    //     private int FindUnambiguousBar(int hitOffset, float y)
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 FindUnambiguousBar，按原 IL 的次序与比较方向重放，并把循环内每轮重读的
    
    //   HoverSearchRadius() 原体本就只调一次，本模块也只在同一位置调一次，不重复求值。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：唯一 bar 判定（第二个命中即 return -1）、i 由 Mathf.Max(0,hitOffset-num) 递增到 num3、
    //      num3 的 Min 夹取、y 与 rowTop 的比较方向（!(y < ...) 逐字照抄）全部与原体一致。
    
    //      call HoverSearchRadius/Min/Max 与分支），HoverSearchRadius 只读 width 并经 Pitch 读 SlotCapacity/zoom ⇒
    //      gcRowTop 与 bars 引用在单次调用内恒定，提前读取等价。
    //   3. 浮点：表达式仍写作 rowTop - bars[i] * rowTop，运算次序与精度未重排（同一对操作数、同一结合序）。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：Profiler UI 只在 Unity 主线程绘制；本模块无跨帧可变缓存、无静态引用逃逸。
    //   6. 异常面：环越界等异常情形由 catch 后 return true 交还原生执行，由原体原样抛出。
    //
    
    
    
    
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、任何异常 ⇒ catch 内 fallbacks++ 并 return true，交还原生执行。
    //   本模块不跨帧缓存、不持有引用、不随存档保留。
    [LeanModule("G9050", "直方图唯一柱条定位：环引用与行高提到循环外", 1, HostGen.V17)]
    public static class G9050
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（824）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 823;

        public const string ContractId = "G9050.VC-RH-HISTOGRAM_RING_SCAN_REFRESH.unambiguous-bar-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerHistogramWidget::FindUnambiguousBar(int,float)@0x06003DAF" +
            "（1.7 实测 codeSize=90 / 50 指令 / get_Count 1 次 / get_Item 1 次 / HoverSearchRadius 1 次 / Mathf.Min 1 次 / Mathf.Max 1 次）。\n" +
            "消除的成本：循环体内每轮重复的 gcRowTop 字段读取（每轮 2 次）与 bars 环引用读取（每轮 1 次），改为循环外各读一次。\n" +
            "做法：Prefix 接管 FindUnambiguousBar，按原次序重放；索引器仍逐次调用，只把循环内不变量提升为局部量。\n" +
            "行为严格等价依据：单次调用内 gcRowTop 与 bars 引用无写点（逐指令核对），浮点表达式结合序未重排。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、环引用为空、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：Profiler 窗口打开、FindHover 做命中定位时每帧调用。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 90;
        private const int TargetInsns = 50;
        private const int TargetCountCalls = 1;
        private const int TargetItemCalls = 1;
        private const int TargetRadiusCalls = 1;
        private const int TargetMinCalls = 1;
        private const int TargetMaxCalls = 1;
        private const int TargetBarsReads = 2;
        private const int TargetRowTopReads = 2;

        private static Type WidgetType;
        private static MethodInfo MFindBar;
        private static MethodInfo MHoverSearchRadius;
        private static Func<ProfilerHistogramWidget, int> HoverRadiusFn;
        private static FieldInfo FBars;
        private static FieldInfo FGcRowTop;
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
                MFindBar = AccessTools.Method(WidgetType, "FindUnambiguousBar", new Type[] { typeof(int), typeof(float) });
                MHoverSearchRadius = AccessTools.Method(WidgetType, "HoverSearchRadius", Type.EmptyTypes);
                FBars = AccessTools.Field(WidgetType, "bars");
                FGcRowTop = AccessTools.Field(WidgetType, "gcRowTop");
                if (MHoverSearchRadius != null)
                    HoverRadiusFn = AccessTools.MethodDelegate<Func<ProfilerHistogramWidget, int>>(MHoverSearchRadius);
            }
            catch (Exception ex)
            {
                MFindBar = null;
                HoverRadiusFn = null;
                FBars = null;
                FGcRowTop = null;
                if (State != null) State.Reason = "G9050 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MFindBar;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9050), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放，循环内不变量只读一次
        // =================================================================
        private static bool Prefix(ProfilerHistogramWidget __instance, int hitOffset, float y, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                FieldInfo barsField = FBars;
                FieldInfo rowTopField = FGcRowTop;
                Func<ProfilerHistogramWidget, int> radiusFn = HoverRadiusFn;
                if (barsField == null || rowTopField == null || radiusFn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ProfilerBarRing bars = barsField.GetValue(__instance) as ProfilerBarRing;
                if (bars == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int num = radiusFn(__instance);
                int num2 = -1;
                int num3 = Mathf.Min(bars.Count - 1, hitOffset + num);
                float rowTop = (float)rowTopField.GetValue(__instance);
                for (int i = Mathf.Max(0, hitOffset - num); i <= num3; i++)
                {
                    if (!(y < rowTop - bars[i] * rowTop))
                    {
                        if (num2 >= 0)
                        {
                            __result = -1;
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            return false;
                        }
                        num2 = i;
                    }
                }
                __result = num2;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9050", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9050 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (WidgetType == null)
                return "G9050 目标类型缺失：Verse.ProfilerUI.ProfilerHistogramWidget";
            MethodInfo t = MFindBar;
            if (t == null)
                return "G9050 目标方法缺失：FindUnambiguousBar(int,float)";
            if (t.DeclaringType != WidgetType)
                return "G9050 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9050 目标极性错误：FindUnambiguousBar 1.7 实测为实例方法，不得按静态目标绑定";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(int) || ps[1].ParameterType != typeof(float) ||
                ps[0].Name != "hitOffset" || ps[1].Name != "y")
                return "G9050 目标签名异常：要求 (System.Int32 hitOffset, System.Single y)，1.7 实测形参名 hitOffset / y";
            if (t.ReturnType != typeof(int))
                return "G9050 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Int32";

            FieldInfo bf = FBars;
            if (bf == null) return "G9050 反射成员缺失：bars";
            if (bf.IsStatic) return "G9050 bars 极性错误：1.7 实测为实例字段";
            if (bf.FieldType == null || bf.FieldType.Name != "ProfilerBarRing")
                return "G9050 bars 类型异常：" + (bf.FieldType == null ? "(null)" : bf.FieldType.FullName) + "，1.7 实测 Verse.ProfilerUI.ProfilerBarRing";
            FieldInfo rf = FGcRowTop;
            if (rf == null) return "G9050 反射成员缺失：gcRowTop";
            if (rf.IsStatic) return "G9050 gcRowTop 极性错误：1.7 实测为实例字段";
            if (rf.FieldType != typeof(float))
                return "G9050 gcRowTop 类型异常：" + (rf.FieldType == null ? "(null)" : rf.FieldType.FullName) + "，1.7 实测 System.Single";
            if (MHoverSearchRadius == null) return "G9050 反射成员缺失：HoverSearchRadius()";
            if (HoverRadiusFn == null) return "G9050 强类型委托构建失败：HoverSearchRadius";

            MethodInfo pre = typeof(G9050).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9050 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 4 ||
                pp[0].ParameterType != WidgetType || pp[1].ParameterType != typeof(int) ||
                pp[2].ParameterType != typeof(float) || pp[3].ParameterType != typeof(int).MakeByRefType())
                return "G9050 Prefix 签名异常：要求 bool Prefix(__instance, int hitOffset, float y, ref int __result)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9050 锚点：FindUnambiguousBar codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9050 锚点：FindUnambiguousBar 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cCount = S062IlScan.CountCall(t, "get_Count", "ProfilerBarRing");
            if (cCount != TargetCountCalls)
                return "G9050 锚点：内部 get_Count=" + cCount + "，1.7 实测 " + TargetCountCalls;
            int cItem = S062IlScan.CountCall(t, "get_Item", "ProfilerBarRing");
            if (cItem != TargetItemCalls)
                return "G9050 锚点：内部 get_Item=" + cItem + "，1.7 实测 " + TargetItemCalls;
            int cRad = S062IlScan.CountCall(t, "HoverSearchRadius", "ProfilerHistogramWidget");
            if (cRad != TargetRadiusCalls)
                return "G9050 锚点：内部 HoverSearchRadius=" + cRad + "，1.7 实测 " + TargetRadiusCalls;
            int cMin = S062IlScan.CountCall(t, "Min", "Mathf");
            if (cMin != TargetMinCalls)
                return "G9050 锚点：内部 Mathf.Min=" + cMin + "，1.7 实测 " + TargetMinCalls;
            int cMax = S062IlScan.CountCall(t, "Max", "Mathf");
            if (cMax != TargetMaxCalls)
                return "G9050 锚点：内部 Mathf.Max=" + cMax + "，1.7 实测 " + TargetMaxCalls;
            int cBars = S062IlScan.CountField(t, "bars", "ProfilerHistogramWidget");
            if (cBars != TargetBarsReads)
                return "G9050 锚点：内部 bars 访问=" + cBars + "，1.7 实测 " + TargetBarsReads;
            int cRow = S062IlScan.CountField(t, "gcRowTop", "ProfilerHistogramWidget");
            if (cRow != TargetRowTopReads)
                return "G9050 锚点：内部 gcRowTop 访问=" + cRow + "，1.7 实测 " + TargetRowTopReads;

            // 负对照：判据必须能 fail，否则是恒真判据
            if (AccessTools.Method(WidgetType, "FindUnambiguousBarX", new Type[] { typeof(int), typeof(float) }) != null)
                return "G9050 负对照失守：编造方法 FindUnambiguousBarX 竟然存在（判据空转）";
            if (AccessTools.Field(WidgetType, "gcRowTopX") != null)
                return "G9050 负对照失守：编造字段 gcRowTopX 竟然存在（判据空转）";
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
            return "G9050 接管=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
