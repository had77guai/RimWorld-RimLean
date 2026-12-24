using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    // S1_P027 / G9052：Verse.ProfilerUI.ProfilerHistogramWidget::RefreshSpikeBars()
    
    
    //
    // 取证（直接读取当前安装的 Assembly-CSharp.dll / Waylith.dll，非转述）：
    
    //   逐指令原文（本地解码，节选保留判据相关部分）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   类型形态实测：FrameProfiler+FrameSnapshot 的 EXTENDS=System.Object（引用类型，故第二个循环未命中时
    //     PushBar 收到的是 null，本模块逐字照抄该三元式）；FrameProfiler+CaptureGap 的 EXTENDS=System.ValueType。
    
    
    //     FrameProfiler::get_SpikeCount 与 TryGetSpikeSnapshot(int, out FrameSnapshot)（IL 层为 byref，C# 声明为 out）1.7 实测均为静态公共成员。
    //
    // -- 本模块做什么 --
    //   Prefix 接管 RefreshBars 的全部步骤并按原次序重放，只把标签构造从
    //   「Int32::ToString 造一个临时串 + String::Concat 再造一个结果串」改成
    //   「每线程复用的 StringBuilder 就地拼 # 与 frameIndex，只调一次 ToString 取结果」。
    //   结果字符串逐字符相同（Append(int) 与 Int32::ToString 同一套数字格式化、同一文化），
    //   每帧每尖峰少一次中间串分配，且缓冲区跨帧复用不再增长。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 顺序：三个环 Clear → 标签 Clear → lastPushedEndNs=-1 → lastPushedCaptureCount=-1 →
    //      升序建标签 → 降序推柱，与原 IL 次序一致；两个循环的边界与变量复用（同一 snapshot 局部跨迭代复用）照抄。
    //   2. 内容：标签仍为 TryGet 成功时的 "#"+frameIndex 与失败时的空串；降序循环仍在 TryGet 失败时把 null 交给 PushBar
    
    //   3. 计数：spikeCount 原体本就只取一次并存入局部，两个循环共用同一值；本模块同样只取一次。
    //   4. 随机/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：Profiler UI 只在 Unity 主线程绘制；复用缓冲为 ThreadStatic，线程间不共享，不逃逸、不持宿主对象。
    //   6. 异常面：任何异常（反射失败、null 引用）⇒ catch 内 fallbacks++ 并 return true 交还原生执行；
    //      本模块在改动任何宿主状态之前就已解析完全部成员，fail-open 时原体从干净初态重跑全部步骤，不会双重累加。
    //
    
    
    //      两个循环都读该局部，已无重复求值；本模块照实保留一次，不宣称该收益。
    
    //      只复用 StringBuilder 缓冲区，不复用标签字符串（FrameSnapshot 内容逐帧变化，跨帧缓存会读过期数据）。
    
    //
    // -- 已知残差（如实声明）--
    //   每帧仍有 6 次反射读字段 + 2 次强类型字段写入 + 至多 2 次委托调用；当 SpikeCount 很小（0~1）时
    //   这部分开销与省下的字符串分配同量级，收益趋近于零。反射绑定缺失、宿主改版、任何异常 ⇒ fail-open 交还原生。
    [LeanModule("G9052", "尖峰柱刷新：复用标签缓冲，消除逐条拼接分配", 1, HostGen.V17)]
    public static class G9052
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（826）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 825;

        public const string ContractId = "G9052.VC-RH-HISTOGRAM_RING_SCAN_REFRESH.spike-label-buffer.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerHistogramWidget::RefreshSpikeBars@0x06003D9E" +
            "（1.7 实测 codeSize=162 / 67 指令 / ProfilerBarRing::Clear 3 次 / List<string>::Clear 1 次 / get_SpikeCount 1 次 / TryGetSpikeSnapshot 2 次 / Int32::ToString 1 次 / String::Concat 1 次 / List<string>::Add 1 次 / PushBar 1 次）。" +
            "消除的成本：每个尖峰标签一次 Int32::ToString 中间串 + 一次 String::Concat 结果串，改为每线程复用的 StringBuilder 就地拼接、只取一次结果串。" +
            "做法：Prefix 接管，按原次序重放全部步骤，标签文本逐字符不变，未命中时仍把 null 交给 PushBar。" +
            "行为严格等价依据：Clear 次序不变、两个循环的边界与 snapshot 局部复用不变、标签内容同一套数字格式化、主线程单实例。" +
            "安全阀：Gate 关闭、反射绑定缺失、任何异常 => fallbacks++ 并 return true 交还原生执行（解析全部在改状态之前）。" +
            "触发条件：Profiler 窗口打开、Refresh 每帧调用。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 162;
        private const int TargetInsns = 67;
        private const int TargetRingClears = 3;
        private const int TargetListClears = 1;
        private const int TargetSpikeCountCalls = 1;
        private const int TargetTryGetCalls = 2;
        private const int TargetIntToStringCalls = 1;
        private const int TargetConcatCalls = 1;
        private const int TargetLabelAdds = 1;
        private const int TargetPushBarCalls = 1;
        private const int TargetSpikeLabelReads = 2;
        private const int TargetFrameIndexReads = 1;

        private static Type WidgetType;
        private static MethodInfo MRefresh;
        private static MethodInfo MPushBar;
        private static FieldInfo FBars;
        private static FieldInfo FGcMarks;
        private static FieldInfo FPauseMarks;
        private static FieldInfo FSpikeLabels;
        private static FieldInfo FLastPushedEndNs;
        private static FieldInfo FLastPushedCaptureCount;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, long> RefLastPushedEndNs;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, int> RefLastPushedCaptureCount;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> RefBars;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> RefGcMarks;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> RefPauseMarks;
        private static AccessTools.FieldRef<ProfilerHistogramWidget, List<string>> RefSpikeLabels;
        private static Action<ProfilerHistogramWidget, FrameProfiler.FrameSnapshot> PushBarFn;
        private static bool resolved;

        [ThreadStatic] private static StringBuilder labelBuilder;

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
                MRefresh = AccessTools.Method(WidgetType, "RefreshSpikeBars", Type.EmptyTypes);
                MPushBar = AccessTools.Method(WidgetType, "PushBar", new Type[] { typeof(FrameProfiler.FrameSnapshot) });
                FBars = AccessTools.Field(WidgetType, "bars");
                FGcMarks = AccessTools.Field(WidgetType, "gcMarks");
                FPauseMarks = AccessTools.Field(WidgetType, "pauseMarks");
                FSpikeLabels = AccessTools.Field(WidgetType, "spikeLabels");
                FLastPushedEndNs = AccessTools.Field(WidgetType, "lastPushedEndNs");
                FLastPushedCaptureCount = AccessTools.Field(WidgetType, "lastPushedCaptureCount");
                if (FLastPushedEndNs != null && !FLastPushedEndNs.IsStatic && FLastPushedEndNs.FieldType == typeof(long))
                    RefLastPushedEndNs = AccessTools.FieldRefAccess<ProfilerHistogramWidget, long>("lastPushedEndNs");
                if (FLastPushedCaptureCount != null && !FLastPushedCaptureCount.IsStatic && FLastPushedCaptureCount.FieldType == typeof(int))
                    RefLastPushedCaptureCount = AccessTools.FieldRefAccess<ProfilerHistogramWidget, int>("lastPushedCaptureCount");
                if (FBars != null && !FBars.IsStatic && FBars.FieldType == typeof(ProfilerBarRing))
                    RefBars = AccessTools.FieldRefAccess<ProfilerHistogramWidget, ProfilerBarRing>("bars");
                if (FGcMarks != null && !FGcMarks.IsStatic && FGcMarks.FieldType == typeof(ProfilerBarRing))
                    RefGcMarks = AccessTools.FieldRefAccess<ProfilerHistogramWidget, ProfilerBarRing>("gcMarks");
                if (FPauseMarks != null && !FPauseMarks.IsStatic && FPauseMarks.FieldType == typeof(ProfilerBarRing))
                    RefPauseMarks = AccessTools.FieldRefAccess<ProfilerHistogramWidget, ProfilerBarRing>("pauseMarks");
                if (FSpikeLabels != null && !FSpikeLabels.IsStatic && FSpikeLabels.FieldType == typeof(List<string>))
                    RefSpikeLabels = AccessTools.FieldRefAccess<ProfilerHistogramWidget, List<string>>("spikeLabels");
                if (MPushBar != null)
                    PushBarFn = AccessTools.MethodDelegate<Action<ProfilerHistogramWidget, FrameProfiler.FrameSnapshot>>(MPushBar);
            }
            catch (Exception ex)
            {
                MRefresh = null;
                MPushBar = null;
                FBars = null;
                FGcMarks = null;
                FPauseMarks = null;
                FSpikeLabels = null;
                FLastPushedEndNs = null;
                FLastPushedCaptureCount = null;
                RefLastPushedEndNs = null;
                RefLastPushedCaptureCount = null;
                RefBars = null;
                RefGcMarks = null;
                RefPauseMarks = null;
                RefSpikeLabels = null;
                PushBarFn = null;
                if (State != null) State.Reason = "G9052 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MRefresh;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9052), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        private static StringBuilder LabelBuilder()
        {
            StringBuilder sb = labelBuilder;
            if (sb == null)
            {
                sb = new StringBuilder(32);
                labelBuilder = sb;
            }
            sb.Length = 0;
            return sb;
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放；标签改为缓冲区拼接
        // =================================================================
        private static bool Prefix(ProfilerHistogramWidget __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> refBars = RefBars;
                AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> refGc = RefGcMarks;
                AccessTools.FieldRef<ProfilerHistogramWidget, ProfilerBarRing> refPause = RefPauseMarks;
                AccessTools.FieldRef<ProfilerHistogramWidget, List<string>> refLabels = RefSpikeLabels;
                AccessTools.FieldRef<ProfilerHistogramWidget, long> refEnd = RefLastPushedEndNs;
                AccessTools.FieldRef<ProfilerHistogramWidget, int> refCap = RefLastPushedCaptureCount;
                Action<ProfilerHistogramWidget, FrameProfiler.FrameSnapshot> pushBar = PushBarFn;
                if (refBars == null || refGc == null || refPause == null || refLabels == null ||
                    refEnd == null || refCap == null || pushBar == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }

                ProfilerBarRing bars = refBars(__instance);
                ProfilerBarRing gcMarks = refGc(__instance);
                ProfilerBarRing pauseMarks = refPause(__instance);
                List<string> spikeLabels = refLabels(__instance);
                if (bars == null || gcMarks == null || pauseMarks == null || spikeLabels == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }

                bars.Clear();
                gcMarks.Clear();
                pauseMarks.Clear();
                spikeLabels.Clear();
                refEnd(__instance) = -1L;
                refCap(__instance) = -1;

                int spikeCount = FrameProfiler.SpikeCount;
                FrameProfiler.FrameSnapshot snapshotForLabels = default(FrameProfiler.FrameSnapshot);
                for (int i = 0; i < spikeCount; i++)
                {
                    if (!FrameProfiler.TryGetSpikeSnapshot(i, out snapshotForLabels))
                    {
                        spikeLabels.Add("");
                        continue;
                    }
                    StringBuilder sb = LabelBuilder();
                    sb.Append('#').Append(snapshotForLabels.frameIndex);
                    spikeLabels.Add(sb.ToString());
                }

                FrameProfiler.FrameSnapshot snapshotForBars = default(FrameProfiler.FrameSnapshot);
                for (int j = spikeCount - 1; j >= 0; j--)
                {
                    pushBar(__instance, FrameProfiler.TryGetSpikeSnapshot(j, out snapshotForBars) ? snapshotForBars : null);
                }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9052", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9052 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (WidgetType == null)
                return "G9052 目标类型缺失：Verse.ProfilerUI.ProfilerHistogramWidget";
            MethodInfo t = MRefresh;
            if (t == null)
                return "G9052 目标方法缺失：RefreshSpikeBars()";
            if (t.DeclaringType != WidgetType)
                return "G9052 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9052 目标极性错误：RefreshSpikeBars 1.7 实测为实例方法，不得按静态靶绑定";
            if (t.GetParameters().Length != 0)
                return "G9052 目标签名异常：RefreshSpikeBars 1.7 实测无参";
            if (t.ReturnType != typeof(void))
                return "G9052 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            FieldInfo fb = FBars;
            if (fb == null) return "G9052 反射成员缺失：bars";
            if (fb.IsStatic) return "G9052 bars 极性错误：1.7 实测为实例字段";
            if (fb.FieldType == null || fb.FieldType.Name != "ProfilerBarRing")
                return "G9052 bars 类型异常：" + (fb.FieldType == null ? "(null)" : fb.FieldType.FullName) + "，1.7 实测 Verse.ProfilerUI.ProfilerBarRing";
            FieldInfo fg = FGcMarks;
            if (fg == null) return "G9052 反射成员缺失：gcMarks";
            if (fg.IsStatic) return "G9052 gcMarks 极性错误：1.7 实测为实例字段";
            if (fg.FieldType == null || fg.FieldType.Name != "ProfilerBarRing")
                return "G9052 gcMarks 类型异常：" + (fg.FieldType == null ? "(null)" : fg.FieldType.FullName) + "，1.7 实测 Verse.ProfilerUI.ProfilerBarRing";
            FieldInfo fp = FPauseMarks;
            if (fp == null) return "G9052 反射成员缺失：pauseMarks";
            if (fp.IsStatic) return "G9052 pauseMarks 极性错误：1.7 实测为实例字段";
            if (fp.FieldType == null || fp.FieldType.Name != "ProfilerBarRing")
                return "G9052 pauseMarks 类型异常：" + (fp.FieldType == null ? "(null)" : fp.FieldType.FullName) + "，1.7 实测 Verse.ProfilerUI.ProfilerBarRing";
            FieldInfo fl = FSpikeLabels;
            if (fl == null) return "G9052 反射成员缺失：spikeLabels";
            if (fl.IsStatic) return "G9052 spikeLabels 极性错误：1.7 实测为实例字段";
            if (fl.FieldType != typeof(List<string>))
                return "G9052 spikeLabels 类型异常：" + fl.FieldType.FullName + "，1.7 实测 System.Collections.Generic.List<string>";
            FieldInfo fe = FLastPushedEndNs;
            if (fe == null) return "G9052 反射成员缺失：lastPushedEndNs";
            if (fe.IsStatic) return "G9052 lastPushedEndNs 极性错误：1.7 实测为实例字段";
            if (fe.FieldType != typeof(long))
                return "G9052 lastPushedEndNs 类型异常：" + fe.FieldType.FullName + "，1.7 实测 System.Int64";
            FieldInfo fc = FLastPushedCaptureCount;
            if (fc == null) return "G9052 反射成员缺失：lastPushedCaptureCount";
            if (fc.IsStatic) return "G9052 lastPushedCaptureCount 极性错误：1.7 实测为实例字段";
            if (fc.FieldType != typeof(int))
                return "G9052 lastPushedCaptureCount 类型异常：" + fc.FieldType.FullName + "，1.7 实测 System.Int32";
            if (RefLastPushedEndNs == null) return "G9052 强类型字段访问器构建失败：lastPushedEndNs";
            if (RefLastPushedCaptureCount == null) return "G9052 强类型字段访问器构建失败：lastPushedCaptureCount";
            MethodInfo mp = MPushBar;
            if (mp == null) return "G9052 反射成员缺失：PushBar(FrameProfiler+FrameSnapshot)";
            if (mp.IsStatic) return "G9052 PushBar 极性错误：1.7 实测为实例方法";
            ParameterInfo[] mpp = mp.GetParameters();
            if (mpp.Length != 1 || mpp[0].ParameterType != typeof(FrameProfiler.FrameSnapshot))
                return "G9052 PushBar 签名异常：要求 (Waylith.Profiling.FrameProfiler+FrameSnapshot)";
            if (PushBarFn == null) return "G9052 强类型委托构建失败：PushBar";

            MethodInfo pre = typeof(G9052).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9052 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 1 || pp[0].ParameterType != WidgetType)
                return "G9052 Prefix 签名异常：要求 bool Prefix(__instance)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9052 锚点：RefreshSpikeBars codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9052 锚点：RefreshSpikeBars 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cRing = S062IlScan.CountCall(t, "Clear", "ProfilerBarRing");
            if (cRing != TargetRingClears)
                return "G9052 锚点：内部 ProfilerBarRing::Clear=" + cRing + "，1.7 实测 " + TargetRingClears;
            int cList = S062IlScan.CountCall(t, "Clear", "List");
            if (cList != TargetListClears)
                return "G9052 锚点：内部 List::Clear=" + cList + "，1.7 实测 " + TargetListClears;
            int cSc = S062IlScan.CountCall(t, "get_SpikeCount", "FrameProfiler");
            if (cSc != TargetSpikeCountCalls)
                return "G9052 锚点：内部 get_SpikeCount=" + cSc + "，1.7 实测 " + TargetSpikeCountCalls;
            int cTg = S062IlScan.CountCall(t, "TryGetSpikeSnapshot", "FrameProfiler");
            if (cTg != TargetTryGetCalls)
                return "G9052 锚点：内部 TryGetSpikeSnapshot=" + cTg + "，1.7 实测 " + TargetTryGetCalls;
            int cTs = S062IlScan.CountCall(t, "ToString", "Int32");
            if (cTs != TargetIntToStringCalls)
                return "G9052 锚点：内部 Int32::ToString=" + cTs + "，1.7 实测 " + TargetIntToStringCalls;
            int cCc = S062IlScan.CountCall(t, "Concat", "String");
            if (cCc != TargetConcatCalls)
                return "G9052 锚点：内部 String::Concat=" + cCc + "，1.7 实测 " + TargetConcatCalls;
            int cAdd = S062IlScan.CountCall(t, "Add", "List");
            if (cAdd != TargetLabelAdds)
                return "G9052 锚点：内部 List::Add=" + cAdd + "，1.7 实测 " + TargetLabelAdds;
            int cPb = S062IlScan.CountCall(t, "PushBar", "ProfilerHistogramWidget");
            if (cPb != TargetPushBarCalls)
                return "G9052 锚点：内部 PushBar=" + cPb + "，1.7 实测 " + TargetPushBarCalls;
            int cSl = S062IlScan.CountField(t, "spikeLabels", "ProfilerHistogramWidget");
            if (cSl != TargetSpikeLabelReads)
                return "G9052 锚点：内部 spikeLabels 访问=" + cSl + "，1.7 实测 " + TargetSpikeLabelReads;
            int cFi = S062IlScan.CountField(t, "frameIndex", "FrameSnapshot");
            if (cFi != TargetFrameIndexReads)
                return "G9052 锚点：内部 FrameSnapshot::frameIndex 访问=" + cFi + "，1.7 实测 " + TargetFrameIndexReads;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(WidgetType, "RefreshSpikeBarsX", Type.EmptyTypes) != null)
                return "G9052 负对照失守：编造方法 RefreshSpikeBarsX 竟然存在（判据空转）";
            if (AccessTools.Field(WidgetType, "spikeLabelsX") != null)
                return "G9052 负对照失守：编造字段 spikeLabelsX 竟然存在（判据空转）";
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
            return "G9052 接管=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
