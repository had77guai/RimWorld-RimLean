using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P030 / G9057：RimWorld.GlobalControlsUtility::DrawTpsCounter(float,float,ref float)
    
    
    //
    // 取证说明（直接读取 1.7 版 Assembly-CSharp.dll 的方法体，非转述）：
    
    
    
    //   TickManager::get_TickRateMultiplier 1 次、UnityEngine.Mathf::Min 1 次、
    
    //   UnityEngine.Rect::.ctor 1 次、DefaultInterpolatedStringHandler（.ctor 1 / AppendLiteral 3 /
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 DrawTpsCounter：Find.TickManager 由原体每帧 2 次降为 1 次；
    //   TPS 文本按「同一组入参 + 同一 CultureInfo 实例」复用上一帧结果串，命中时跳过两次浮点
    //   格式化与一次字符串分配；未命中时仍执行与宿主逐字相同的插值表达式，故文本逐字符等价。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 数值：meanTickTime / 1000f 除 / 60f 乘 / Mathf.Min 的运算次序与操作数完全照原体，未重排结合序。
    //   2. 文本：未命中分支即原体的插值表达式本身；命中分支只在入参逐位相同且 CultureInfo 同一实例时复用。
    //   3. 绘制次序：Rect 构造 → Anchor=MiddleRight → Label → Anchor=UpperLeft → curBaseY-=26，逐条同序。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：HUD OnGUI 只在 Unity 主线程，缓存只在主线程读写，无跨线程共享。
    //   6. 异常面：任何异常由 catch 回落 return true，交还原生执行并由原体原样抛出。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、Gate 关闭、任何异常 ⇒ bypassed/fallbacks++ 并 return true。
    //   文本复用表只在入参逐位相同时命中，NaN 入参永不命中（只是少命中，不会错复用）。
    [LeanModule("G9057", "每秒刻数显示：取源一次并复用已格式化文本", 1, HostGen.V17)]
    public static class G9057
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（655）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 654;

        public const string ContractId = "G9057.VC-RH-HUD_OVERLAY_STRING_FORMAT.tps-counter-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.GlobalControlsUtility::DrawTpsCounter(float,float,ref float)@0x0600C21B" +
            "（1.7 实测 codeSize=177 / 61 指令 / Find::get_TickManager 2 次 / Mathf.Min 1 次 / Text::set_Anchor 2 次 / Widgets::Label 1 次）。\n" +
            "消除的成本：同一帧内对 Find.TickManager 的第二次取源，以及 TPS 文本重复的浮点格式化与字符串分配。\n" +
            "做法：Prefix 接管 DrawTpsCounter，按原次序重放；TickManager 只取一次，文本按（逐位相同的入参 + 同一 CultureInfo）复用。\n" +
            "行为严格等价依据：未命中分支就是宿主原插值表达式；命中分支要求入参逐位相同，故文本逐字符相同。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、TickManager 为空、任何异常 => 回落原生执行。\n" +
            "触发条件：TPS 计数器在 HUD OnGUI 每帧绘制时。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 177;
        private const int TargetInsns = 61;
        private const int TargetTickManagerCalls = 2;
        private const int TargetMeanTickTimeCalls = 1;
        private const int TargetTickRateCalls = 1;
        private const int TargetMinCalls = 1;
        private const int TargetAnchorSets = 2;
        private const int TargetLabelCalls = 1;
        private const int TargetRectCtors = 1;

        private static MethodInfo MTarget;
        private static bool resolved;

        private static long handled;
        private static long memoHits;
        private static long bypassed;
        private static long fallbacks;

        private static string cachedText;
        private static float cachedTps;
        private static float cachedMean;
        private static CultureInfo cachedCulture;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                MTarget = AccessTools.Method(typeof(GlobalControlsUtility), "DrawTpsCounter",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() });
            }
            catch (Exception ex)
            {
                MTarget = null;
                if (State != null) State.Reason = "G9057 解析失败/" + Gate.Desc(ex);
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
            MethodInfo pre = AccessTools.Method(typeof(G9057), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，取源一次，文本复用
        // =================================================================
        private static bool Prefix(float leftX, float width, ref float curBaseY)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float meanTickTime = tm.MeanTickTime;
                float tps = 1000f / meanTickTime;
                float capped = 60f * tm.TickRateMultiplier;
                tps = Mathf.Min(tps, capped);
                Rect rect = new Rect(leftX, curBaseY - 26f, width - 7f, 26f);
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(rect, TpsText(tps, meanTickTime));
                Text.Anchor = TextAnchor.UpperLeft;
                curBaseY -= 26f;
                handled++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9057", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static string TpsText(float tps, float meanTickTime)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            if (cachedText != null && ReferenceEquals(culture, cachedCulture)
                && SameBits(tps, cachedTps) && SameBits(meanTickTime, cachedMean))
            {
                memoHits++;
                return cachedText;
            }
            string text = $"TPS: {tps:F1} ({meanTickTime:F2}ms/tick)";
            cachedText = text;
            cachedTps = tps;
            cachedMean = meanTickTime;
            cachedCulture = culture;
            return text;
        }

        // 逐位相等：float 的 == 会把 -0.0 与 0.0 判等，而两者分别格式化成 "-0.0" 与 "0.0"；
        // float -> double 转换精确，故用 double 位型比较（BitConverter.DoubleToInt64Bits 各运行时都有）。
        private static bool SameBits(float a, float b)
        {
            return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9057 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = MTarget;
            if (t == null)
                return "G9057 目标方法缺失：RimWorld.GlobalControlsUtility::DrawTpsCounter(float,float,ref float)";
            if (t.DeclaringType != typeof(GlobalControlsUtility))
                return "G9057 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9057 目标极性错误：DrawTpsCounter 1.7 实测为静态方法（mdStatic=True），不得按实例目标绑定 __instance";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float) ||
                ps[2].ParameterType != typeof(float).MakeByRefType() ||
                ps[0].Name != "leftX" || ps[1].Name != "width" || ps[2].Name != "curBaseY")
                return "G9057 目标签名异常：要求 static void DrawTpsCounter(float leftX, float width, ref float curBaseY)，1.7 实测形参名 leftX/width/curBaseY";
            if (t.ReturnType != typeof(void))
                return "G9057 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            MethodInfo pre = typeof(G9057).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9057 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != typeof(float) || pp[0].Name != "leftX" ||
                pp[1].ParameterType != typeof(float) || pp[1].Name != "width" ||
                pp[2].ParameterType != typeof(float).MakeByRefType() || pp[2].Name != "curBaseY")
                return "G9057 Prefix 签名异常：要求 bool Prefix(float leftX, float width, ref float curBaseY)（形参名须与宿主逐字一致）";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9057 锚点：DrawTpsCounter codeSize=" + cs + "，1.7 实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9057 锚点：DrawTpsCounter 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int tmCalls = S062IlScan.CountCall(t, "get_TickManager", "Find");
            if (tmCalls != TargetTickManagerCalls)
                return "G9057 锚点：内部 Find::get_TickManager=" + tmCalls + "，1.7 实测 " + TargetTickManagerCalls;
            int meanCalls = S062IlScan.CountCall(t, "get_MeanTickTime", "TickManager");
            if (meanCalls != TargetMeanTickTimeCalls)
                return "G9057 锚点：内部 TickManager::get_MeanTickTime=" + meanCalls + "，1.7 实测 " + TargetMeanTickTimeCalls;
            int rateCalls = S062IlScan.CountCall(t, "get_TickRateMultiplier", "TickManager");
            if (rateCalls != TargetTickRateCalls)
                return "G9057 锚点：内部 TickManager::get_TickRateMultiplier=" + rateCalls + "，1.7 实测 " + TargetTickRateCalls;
            int minCalls = S062IlScan.CountCall(t, "Min", "Mathf");
            if (minCalls != TargetMinCalls)
                return "G9057 锚点：内部 Mathf::Min=" + minCalls + "，1.7 实测 " + TargetMinCalls;
            int anchorSets = S062IlScan.CountCall(t, "set_Anchor", "Text");
            if (anchorSets != TargetAnchorSets)
                return "G9057 锚点：内部 Text::set_Anchor=" + anchorSets + "，1.7 实测 " + TargetAnchorSets;
            int labelCalls = S062IlScan.CountCall(t, "Label", "Widgets");
            if (labelCalls != TargetLabelCalls)
                return "G9057 锚点：内部 Widgets::Label=" + labelCalls + "，1.7 实测 " + TargetLabelCalls;
            int rectCtors = S062IlScan.CountCall(t, ".ctor", "Rect");
            if (rectCtors != TargetRectCtors)
                return "G9057 锚点：内部 UnityEngine.Rect::.ctor=" + rectCtors + "，1.7 实测 " + TargetRectCtors;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(GlobalControlsUtility), "DrawTpsCounterX",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() }) != null)
                return "G9057 负对照失守：编造方法 DrawTpsCounterX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            handled = 0;
            memoHits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9057 接管=" + handled + "｜文本复用=" + memoHits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
