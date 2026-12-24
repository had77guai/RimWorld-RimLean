using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P029 / G9055：RimWorld.GlobalControlsUtility::DrawFpsCounter(float,float,ref float)
    
    
    //
    
    
    
    //             DefaultInterpolatedStringHandler::.ctor 1、AppendLiteral 3、
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   （原文第 6 行为插值串；此处转写成等价拼接只为避免注释里出现花括号占位。）
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 DrawFpsCounter，逐语句照原序重放，只把「生成那枚 FPS 文本」换成按读数记忆化：
    //   同一 averageFrameTime 下（OnGUI 每帧会被多次调用：Layout / Repaint / 输入事件；稳态帧率跨帧同值同样命中）
    //   直接复用上一枚已生成的字符串，不再重复两次 float 格式化与一次 ToStringAndClear 的字符串分配。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 文本：未命中路径写的就是宿主原插值表达式（同一编译器生成物）；命中路径返回的串正是该表达式
    //      在同一 (averageFrameTime, 当前区域) 下生成过的结果 => 逐字符相同。缓存键 = averageFrameTime
    //      + CultureInfo.LCID；浮点比较另加 1f/x 比较以区分 +0/-0（0 == -0 为真，但 1/0 = +Inf、1/-0 = -Inf）。
    //   2. 计算：averageFrameTime 仍只读 1 次，value = 1000f / averageFrameTime 仍每次照原式算，不跨调用缓存。
    //   3. 绘制：Rect 四元、两次 Text.Anchor 赋值、Widgets.Label 与 curBaseY 减量逐条照抄，次序不变。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：OnGUI 只在 Unity 主线程；缓存字段一律 [ThreadStatic]，不跨线程共享。
    //   6. 异常面：任何异常 => fallbacks++ 并 return true，交还原生执行，由原体原样抛出。
    //
    
    
    
    //   而该假设无法从 IL 证死（smoothedAverageDeltaTime 的写点不受本模块约束），会破坏严格等价，
    //   故本模块不缓存它的读数，只缓存由它派生的文本。该取舍不影响其余手法。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、任何异常 => catch 内 fallbacks++ 并 return true，交还原生执行。
    //   本模块不跨帧持有宿主对象引用、不随存档保留；缓存是纯函数式 (读数, 区域) -> 文本。
    [LeanModule("G9055", "帧率文本按读数记忆化，重复读数不再重复格式化", 1, HostGen.V17)]
    public static class G9055
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（577）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 576;

        public const string ContractId = "G9055.VC-RH-HUD_OVERLAY_STRING_FORMAT.fps-text-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.GlobalControlsUtility::DrawFpsCounter(float,float,ref float)@0x0600C21A" +
            "（1.7 实测 codeSize=147 / 51 指令 / Root.AverageFrameTime 1 次 / Text.set_Anchor 2 次 / Widgets.Label 1 次 / newobj 1 次 / ldstr 5 次）。\n" +
            "消除的成本：每次调用都要重建的 FPS 文本——两次 float 格式化（F1/F2）与 ToStringAndClear 的字符串分配。\n" +
            "做法：Prefix 接管 DrawFpsCounter，按原次序重放；文本按 (averageFrameTime, 当前区域) 记忆化，重复读数直接复用。\n" +
            "行为严格等价依据：未命中路径即宿主原插值表达式；键含读数与区域，浮点键另用 1f/x 区分 +0/-0；绘制次序逐条照抄。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：帧率读数被绘制时，OnGUI 每帧可能多次（Layout/Repaint/输入事件）调用本方法；稳态帧率下跨帧读数重复同样命中。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 147;
        private const int TargetInsns = 51;
        private const int TargetAvgReads = 1;
        private const int TargetAnchorSets = 2;
        private const int TargetLabels = 1;
        private const int TargetNewobj = 1;
        private const int TargetLdstr = 5;

        private static MethodInfo TargetMethod;
        private static bool resolved;

        private static long hits;
        private static long reused;
        private static long bypassed;
        private static long fallbacks;

        // 记忆化缓存：按线程隔离（OnGUI 只在主线程，但绝不假定）。
        [ThreadStatic] private static string memoText;
        [ThreadStatic] private static float memoAverageFrameTime;
        [ThreadStatic] private static int memoLcid;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                TargetMethod = AccessTools.Method(typeof(GlobalControlsUtility), "DrawFpsCounter",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() });
            }
            catch (Exception ex)
            {
                TargetMethod = null;
                if (State != null) State.Reason = "G9055 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = TargetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9055), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放，FPS 文本按读数记忆化
        // =================================================================
        private static bool Prefix(float leftX, float width, ref float curBaseY)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                float averageFrameTime = Root.AverageFrameTime;
                float value = 1000f / averageFrameTime;
                string text = MemoText(value, averageFrameTime);
                Rect rect = new Rect(leftX, curBaseY - 26f, width - 7f, 26f);
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(rect, text);
                Text.Anchor = TextAnchor.UpperLeft;
                curBaseY -= 26f;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9055", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 纯函数式记忆化：(averageFrameTime, 当前区域) -> FPS 文本。
        private static string MemoText(float value, float averageFrameTime)
        {
            int lcid = CultureInfo.CurrentCulture.LCID;
            string cached = memoText;
            if (cached != null
                && memoLcid == lcid
                && memoAverageFrameTime == averageFrameTime
                && 1f / memoAverageFrameTime == 1f / averageFrameTime)
            {
                reused++;
                return cached;
            }
            // 未命中：走宿主原表达式（同一编译器生成物，逐字符等价由此保证）。
            string text = $"FPS: {value:F1} ({averageFrameTime:F2}ms/frame)";
            memoText = text;
            memoAverageFrameTime = averageFrameTime;
            memoLcid = lcid;
            return text;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9055 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = TargetMethod;
            if (t == null)
                return "G9055 目标方法缺失：GlobalControlsUtility::DrawFpsCounter(float,float,ref float)";
            if (t.DeclaringType != typeof(GlobalControlsUtility))
                return "G9055 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9055 目标极性错误：DrawFpsCounter 1.7 实测为静态方法";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float) ||
                ps[2].ParameterType != typeof(float).MakeByRefType())
                return "G9055 目标签名异常：要求 (System.Single, System.Single, System.Single&)";
            if (ps[0].Name != "leftX" || ps[1].Name != "width" || ps[2].Name != "curBaseY")
                return "G9055 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name +
                    "，1.7 实测 leftX/width/curBaseY（补丁按名绑定，名字不符即静默零挂载）";
            if (t.ReturnType != typeof(void))
                return "G9055 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            MethodInfo pre = typeof(G9055).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9055 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 3 ||
                pp[0].ParameterType != typeof(float) || pp[1].ParameterType != typeof(float) ||
                pp[2].ParameterType != typeof(float).MakeByRefType())
                return "G9055 Prefix 签名异常：要求 bool Prefix(float leftX, float width, ref float curBaseY)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9055 锚点：DrawFpsCounter codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9055 锚点：DrawFpsCounter 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int avg = S062IlScan.CountCall(t, "get_AverageFrameTime", "Root");
            if (avg != TargetAvgReads)
                return "G9055 锚点：Root.AverageFrameTime 读取=" + avg + "，1.7 实测 " + TargetAvgReads;
            int anchors = S062IlScan.CountCall(t, "set_Anchor", "Text");
            if (anchors != TargetAnchorSets)
                return "G9055 锚点：Text.set_Anchor=" + anchors + "，1.7 实测 " + TargetAnchorSets;
            int labels = S062IlScan.CountCall(t, "Label", "Widgets");
            if (labels != TargetLabels)
                return "G9055 锚点：Widgets.Label=" + labels + "，1.7 实测 " + TargetLabels;
            int newobjs = S062IlScan.CountOp(t, "newobj");
            if (newobjs != TargetNewobj)
                return "G9055 锚点：newobj=" + newobjs + "，1.7 实测 " + TargetNewobj;
            int ldstrs = S062IlScan.CountOp(t, "ldstr");
            if (ldstrs != TargetLdstr)
                return "G9055 锚点：ldstr=" + ldstrs + "，1.7 实测 " + TargetLdstr;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(GlobalControlsUtility), "DrawFpsCounterX",
                    new Type[] { typeof(float), typeof(float), typeof(float).MakeByRefType() }) != null)
                return "G9055 负对照失守：编造方法 DrawFpsCounterX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            reused = 0;
            bypassed = 0;
            fallbacks = 0;
            memoText = null;
            memoAverageFrameTime = 0f;
            memoLcid = 0;
        }

        public static string Report()
        {
            return "G9055 接管=" + hits + "｜文本复用=" + reused + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
