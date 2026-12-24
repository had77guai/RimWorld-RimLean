using System;
using System.Reflection;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    // S1_P027 / G9051：Verse.ProfilerUI.ProfilerHistogramWidget::PauseGapMsBefore(Waylith.Profiling.FrameProfiler+FrameSnapshot)
    
    
    //
    // 取证（直接读取当前安装的 Assembly-CSharp.dll / Waylith.dll，非转述）：
    
    //   形参实测 1 个 (1,'snapshot')，类型 Waylith.Profiling.FrameProfiler+FrameSnapshot（按名绑定，防静默零挂载）。
    //   逐指令原文（本地解码）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //     两者 1.7 实测均为静态公共方法。
    //   字段实测：lastPushedEndNs = System.Int64（实例字段，本方法内读 2 次）。
    //
    // -- 本模块做什么 --
    //   Prefix 接管 PauseGapMsBefore，按原 IL 的次序与比较方向逐条重放，只把两个循环不变量提到循环外各读一次：
    
    
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：早退支（lastPushedEndNs < 0 ⇒ 0f）、首命中即返回 (end-begin)/1e6f、无命中返回 0f；
    
    //   2. 循环不变量：循环体只读 captureGaps 与 lastPushedEndNs，逐指令核对无任何写点；本方法只在
    
    //   3. 浮点：仍写作 (float)(end - begin) / 1000000f，先 int64 减法再 conv.r4 再 div，结合序与精度未重排。
    //   4. 随机/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：无跨帧缓存、无静态引用逃逸、不持有任何宿主对象引用。
    //   6. 异常面：任何异常（反射失败、索引越界）⇒ catch 内 fallbacks++ 并 return true 交还原生执行，由原体原样抛出。
    //
    
    
    //      命中支再各读 1 次算差值；本模块照原样重放，不额外改写读取面，也不宣称该收益。
    
    //      否则用反射逐轮读实例字段会比原体更慢、抵消收益。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、任何异常 ⇒ fail-open 交还原生执行；本模块不跨帧缓存、不随存档保留。
    [LeanModule("G9051", "直方图暂停间隙毫秒：采集间隙计数提到循环外", 1, HostGen.V17)]
    public static class G9051
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（825）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 824;

        public const string ContractId = "G9051.VC-RH-HISTOGRAM_RING_SCAN_REFRESH.pause-gap-count-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerHistogramWidget::PauseGapMsBefore(Waylith.Profiling.FrameProfiler+FrameSnapshot)@0x06003DA1" +
            "（1.7 实测 codeSize=94 / 41 指令 / GetCaptureGap 1 次 / get_CaptureGapCount 1 次 / lastPushedEndNs 读 2 次）。" +
            "消除的成本：循环条件每轮重读 FrameProfiler.CaptureGapCount（静态属性，实际是 ldsfld + List 取 Count）与每轮重读 lastPushedEndNs。" +
            "做法：Prefix 接管，按原次序与比较方向重放，把两个循环不变量各读一次。行为严格等价依据：循环体内无写点、主线程单次调用内两值恒定、浮点结合序未重排。" +
            "安全阀：Gate 关闭、反射绑定缺失、任何异常 => fallbacks++ 并 return true 交还原生执行。" +
            "触发条件：Profiler 窗口打开、PushBar 逐条推柱时每帧调用。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 94;
        private const int TargetInsns = 41;
        private const int TargetGetGapCalls = 1;
        private const int TargetGapCountCalls = 1;
        private const int TargetLastEndReads = 2;
        private const int TargetGapBeginReads = 2;
        private const int TargetGapEndReads = 2;
        private const int TargetSnapBeginReads = 1;

        private static Type WidgetType;
        private static MethodInfo MTarget;
        private static MethodInfo MGapCount;
        private static MethodInfo MGetGap;
        private static FieldInfo FLastPushedEndNs;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, long> RefLastPushedEndNs;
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
                MTarget = AccessTools.Method(WidgetType, "PauseGapMsBefore", new Type[] { typeof(FrameProfiler.FrameSnapshot) });
                MGapCount = AccessTools.Method(typeof(FrameProfiler), "get_CaptureGapCount", Type.EmptyTypes);
                MGetGap = AccessTools.Method(typeof(FrameProfiler), "GetCaptureGap", new Type[] { typeof(int) });
                FLastPushedEndNs = AccessTools.Field(WidgetType, "lastPushedEndNs");
                if (FLastPushedEndNs != null && !FLastPushedEndNs.IsStatic && FLastPushedEndNs.FieldType == typeof(long))
                    RefLastPushedEndNs = AccessTools.FieldRefAccess<ProfilerHistogramWidget, long>("lastPushedEndNs");
            }
            catch (Exception ex)
            {
                MTarget = null;
                MGapCount = null;
                MGetGap = null;
                FLastPushedEndNs = null;
                RefLastPushedEndNs = null;
                if (State != null) State.Reason = "G9051 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MTarget;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9051), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，按原次序与比较方向重放，循环不变量只读一次
        // =================================================================
        private static bool Prefix(ProfilerHistogramWidget __instance, FrameProfiler.FrameSnapshot snapshot, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                AccessTools.FieldRef<ProfilerHistogramWidget, long> lastEndRef = RefLastPushedEndNs;
                if (lastEndRef == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                long lastPushedEndNs = lastEndRef(__instance);
                if (lastPushedEndNs < 0L)
                {
                    __result = 0f;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                int gapCount = FrameProfiler.CaptureGapCount;
                for (int i = 0; i < gapCount; i++)
                {
                    var gap = FrameProfiler.GetCaptureGap(i);
                    if (gap.beginTimeNanoseconds >= snapshot.beginTimeNanoseconds) continue;
                    if (gap.endTimeNanoseconds <= lastPushedEndNs) continue;
                    __result = (float)(gap.endTimeNanoseconds - gap.beginTimeNanoseconds) / 1000000f;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __result = 0f;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9051", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9051 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (WidgetType == null)
                return "G9051 目标类型缺失：Verse.ProfilerUI.ProfilerHistogramWidget";
            MethodInfo t = MTarget;
            if (t == null)
                return "G9051 目标方法缺失：PauseGapMsBefore(FrameProfiler+FrameSnapshot)";
            if (t.DeclaringType != WidgetType)
                return "G9051 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9051 目标极性错误：PauseGapMsBefore 1.7 实测为实例方法，不得按静态靶绑定";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(FrameProfiler.FrameSnapshot) || ps[0].Name != "snapshot")
                return "G9051 目标签名异常：要求 (Waylith.Profiling.FrameProfiler+FrameSnapshot snapshot)，1.7 实测形参名 snapshot";
            if (t.ReturnType != typeof(float))
                return "G9051 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Single";

            FieldInfo fe = FLastPushedEndNs;
            if (fe == null) return "G9051 反射成员缺失：lastPushedEndNs";
            if (fe.IsStatic) return "G9051 lastPushedEndNs 极性错误：1.7 实测为实例字段";
            if (fe.FieldType != typeof(long))
                return "G9051 lastPushedEndNs 类型异常：" + fe.FieldType.FullName + "，1.7 实测 System.Int64";
            if (RefLastPushedEndNs == null) return "G9051 强类型字段访问器构建失败：lastPushedEndNs";
            MethodInfo mgc = MGapCount;
            if (mgc == null) return "G9051 反射成员缺失：FrameProfiler::get_CaptureGapCount";
            if (!mgc.IsStatic) return "G9051 CaptureGapCount 极性错误：1.7 实测为静态属性";
            MethodInfo mgg = MGetGap;
            if (mgg == null) return "G9051 反射成员缺失：FrameProfiler::GetCaptureGap(int)";
            if (!mgg.IsStatic) return "G9051 GetCaptureGap 极性错误：1.7 实测为静态方法";

            MethodInfo pre = typeof(G9051).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9051 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != WidgetType ||
                pp[1].ParameterType != typeof(FrameProfiler.FrameSnapshot) ||
                pp[2].ParameterType != typeof(float).MakeByRefType())
                return "G9051 Prefix 签名异常：要求 bool Prefix(__instance, FrameSnapshot snapshot, ref float __result)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9051 锚点：PauseGapMsBefore codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9051 锚点：PauseGapMsBefore 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cGap = S062IlScan.CountCall(t, "GetCaptureGap", "FrameProfiler");
            if (cGap != TargetGetGapCalls)
                return "G9051 锚点：内部 GetCaptureGap=" + cGap + "，1.7 实测 " + TargetGetGapCalls;
            int cCnt = S062IlScan.CountCall(t, "get_CaptureGapCount", "FrameProfiler");
            if (cCnt != TargetGapCountCalls)
                return "G9051 锚点：内部 get_CaptureGapCount=" + cCnt + "，1.7 实测 " + TargetGapCountCalls;
            int cLast = S062IlScan.CountField(t, "lastPushedEndNs", "ProfilerHistogramWidget");
            if (cLast != TargetLastEndReads)
                return "G9051 锚点：内部 lastPushedEndNs 访问=" + cLast + "，1.7 实测 " + TargetLastEndReads;
            int cGb = S062IlScan.CountField(t, "beginTimeNanoseconds", "CaptureGap");
            if (cGb != TargetGapBeginReads)
                return "G9051 锚点：内部 CaptureGap::beginTimeNanoseconds=" + cGb + "，1.7 实测 " + TargetGapBeginReads;
            int cGe = S062IlScan.CountField(t, "endTimeNanoseconds", "CaptureGap");
            if (cGe != TargetGapEndReads)
                return "G9051 锚点：内部 CaptureGap::endTimeNanoseconds=" + cGe + "，1.7 实测 " + TargetGapEndReads;
            int cSb = S062IlScan.CountField(t, "beginTimeNanoseconds", "FrameSnapshot");
            if (cSb != TargetSnapBeginReads)
                return "G9051 锚点：内部 FrameSnapshot::beginTimeNanoseconds=" + cSb + "，1.7 实测 " + TargetSnapBeginReads;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(WidgetType, "PauseGapMsBeforeX", new Type[] { typeof(FrameProfiler.FrameSnapshot) }) != null)
                return "G9051 负对照失守：编造方法 PauseGapMsBeforeX 竟然存在（判据空转）";
            if (AccessTools.Field(WidgetType, "lastPushedEndNsX") != null)
                return "G9051 负对照失守：编造字段 lastPushedEndNsX 竟然存在（判据空转）";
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
            return "G9051 接管=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
