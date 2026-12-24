using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P028 / G9053：PerformanceBenchmarkUtility::CheckBenchmark()
    
    
    //
    
    
    
    //     （= 12 字节 fat 方法头 + 546 字节 IL），不是 IL 字节数；方法头 codeSize 字段与运行时 GetILAsByteArray().Length 均为 546。
    //   逐指令核对（本地解码原文）：
    
    
    
    
    //     插值处理器 .ctor 5 次（局部 4/5/6/7/8）、ToStringAndClear 5 次、String::Concat 1 次
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 整体接管 CheckBenchmark：30 秒门控、两处 realtimeSinceStartup 读取、frameCount/TicksGame 读取、
    
    //   换成一个线程内复用的 StringBuilder，末尾取一次终串。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：门控两条件与比较方向（> 0f、+30f < realtimeSinceStartup）逐字照抄；num / num2 / num3 的表达式原样；
    //      终串逐段与原文一致（浮点与整型均走默认格式化 = CurrentCulture，与 AppendFormatted<T> 同源）。
    //   2. 读取面：不新增也不减少宿主字段/getter 读取次数（两处 realtimeSinceStartup 语义点不同，未合并）。
    //   3. 浮点：每段只做一次运算后立即格式化，不重排结合序。
    //   4. 随机数/存档：不调随机数、不写 Scribe 字段、不改枚举顺序（唯一写点仍是 startBenchmarkTime = -1f，且在原位置）。
    //   5. 线程：只在宿主原调用线程（Unity 主线程）执行；StringBuilder 为 [ThreadStatic]，不跨线程共享、不跨帧持有宿主引用。
    //   6. 异常面：任何异常 catch 后 return true，交还原生执行（含原体的异常语义）。
    //
    
    
    
    //      但其中两次在门控、一次在 elapsed，且门控可能短路返回；为保持「读写点逐字不变」本模块不提升它们，不宣称该收益。
    //   c) 本模块的真实收益只在 30 秒门控命中那一帧（重活本就只在此时发生）：省 5 次处理器 + 5 个中间串 + 1 个数组 + 1 次拼接。
    //      门控未命中的帧，原体与本模块的差别只有一次静态 bool 判定。
    //
    // -- 已知残差（如实声明）--
    //   宿主改版、目标缺失、任何异常 => fallbacks++ 并 return true，交还原生执行。
    //   本模块不跨帧缓存游戏数据、不持有宿主引用、不随存档保留。
    [LeanModule("G9053", "基准结果弹窗：复用缓冲器，免去插值串与数组分配", 1, HostGen.V17)]
    public static class G9053
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（786）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 785;

        public const string ContractId = "G9053.VC-RH-HUD_OVERLAY_STRING_FORMAT.benchmark-message-sb-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::PerformanceBenchmarkUtility::CheckBenchmark@0x060000DA" +
            "（1.7 实测 codeSize=546 / 182 指令 / 插值处理器 5 组 / String::Concat 1 次 / realtimeSinceStartup 2 次）。\n" +
            "消除的成本：门控命中那一帧的 5 个 DefaultInterpolatedStringHandler、5 个中间串、string[6] 数组与一次 String::Concat 分配，" +
            "改为一条线程内复用 StringBuilder 后只取一次终串。\n" +
            "做法：Prefix 整体接管 CheckBenchmark，保留原门控、读取次序与四个数值表达式，只替换终串的拼装方式；" +
            "弹窗仍由原 Dialog_MessageBox.CreateConfirmation 与 WindowStack.Add 创建并压栈。\n" +
            "行为严格等价依据：门控条件、比较方向、数值表达式、默认格式化约定与全部字面量逐字一致；唯一写点 startBenchmarkTime = -1f 仍在原位置。\n" +
            "安全阀：Gate 关闭、目标缺失、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：基准测试进行中、Root_Play 更新期每帧调用；重活只在 30 秒门控命中时发生一次。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        
        private const int TargetCodeSize = 546;
        private const int TargetInsns = 182;
        private const int TargetRealtimeCalls = 2;
        private const int TargetFrameCountCalls = 1;
        private const int TargetTicksGameCalls = 1;
        private const int TargetHandlerCtors = 5;
        private const int TargetHandlerToStrings = 5;
        private const int TargetConcatCalls = 1;
        private const int TargetConfirmCalls = 1;
        private const int TargetWindowAddCalls = 1;
        private const int TargetStartTimeFields = 4;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long benchmarks;
        private static long bypassed;
        private static long fallbacks;

        // 线程内复用；[ThreadStatic] 不能带初始化器，按需创建（Lazy 铁律）
        [ThreadStatic] private static StringBuilder threadSb;

        private static readonly Action NoopAction = Noop;

        private static void Noop() { }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                targetMethod = AccessTools.Method(typeof(PerformanceBenchmarkUtility), "CheckBenchmark", Type.EmptyTypes);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9053 解析失败/" + Gate.Desc(ex);
            }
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
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9053), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        private static StringBuilder Acquire()
        {
            StringBuilder sb = threadSb;
            if (sb == null) { sb = new StringBuilder(1024); threadSb = sb; }
            return sb;
        }

        // =================================================================
        // Prefix：整体接管，按原次序重放，终串改用复用缓冲器
        // =================================================================
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (PerformanceBenchmarkUtility.startBenchmarkTime > 0f &&
                    PerformanceBenchmarkUtility.startBenchmarkTime + 30f < Time.realtimeSinceStartup)
                {
                    float num = Time.realtimeSinceStartup - PerformanceBenchmarkUtility.startBenchmarkTime;
                    int num2 = Time.frameCount - PerformanceBenchmarkUtility.startBenchmarkFrames;
                    int num3 = Find.TickManager.TicksGame - PerformanceBenchmarkUtility.startBenchmarkTicks;

                    StringBuilder sb = Acquire();
                    sb.Clear();
                    sb.Append("Frames per second: ").Append((float)num2 / num);
                    sb.Append('\n').Append("Ticks per second: ").Append((float)num3 / num);
                    sb.Append('\n').Append("Ticks + Frames per second: ").Append((float)(num3 + num2) / num);
                    sb.Append('\n').Append("Ticks / Frame: ").Append((float)num3 / (float)num2);
                    sb.Append('\n').Append('\n');
                    sb.Append("----RAW----").Append('\n');
                    sb.Append("Time elapsed: ").Append(num).Append('s').Append('\n');
                    sb.Append("Frames: ").Append(num2).Append('\n');
                    sb.Append("Game Ticks: ").Append(num3).Append('\n').Append('\n');
                    sb.Append("Note: Each frame the game tries to do <tickrate> ticks or as many ticks as it can before ");
                    sb.Append(Mathf.RoundToInt(45.454544f));
                    sb.Append("ms elapses. This means that sometimes tickrate, not framerate will increase as performance improves if the game is consistently not completing <tickrate> ticks per frame. Framerate can increase if performance improves while the game is consistently completing <tickrate> ticks per frame.");

                    TaggedString text = sb.ToString();
                    Dialog_MessageBox window = Dialog_MessageBox.CreateConfirmation(text, NoopAction, false, null, WindowLayer.Dialog);
                    PerformanceBenchmarkUtility.startBenchmarkTime = -1f;
                    Find.WindowStack.Add(window);
                    benchmarks++;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9053", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9053 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9053 目标方法缺失：PerformanceBenchmarkUtility::CheckBenchmark()";
            if (t.DeclaringType != typeof(PerformanceBenchmarkUtility))
                return "G9053 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9053 目标极性错误：CheckBenchmark 1.7 实测为静态方法，不得按实例靶绑定 __instance";
            if (t.GetParameters().Length != 0)
                return "G9053 目标签名异常：1.7 实测为无参方法";
            if (t.ReturnType != typeof(void))
                return "G9053 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            MethodInfo pre = typeof(G9053).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9053 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool) || pre.GetParameters().Length != 0)
                return "G9053 Prefix 签名异常：要求 bool Prefix()（静态无参靶）";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9053 锚点：CheckBenchmark codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9053 锚点：CheckBenchmark 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cRt = S062IlScan.CountCall(t, "get_realtimeSinceStartup", "Time");
            if (cRt != TargetRealtimeCalls)
                return "G9053 锚点：内部 realtimeSinceStartup=" + cRt + "，1.7 实测 " + TargetRealtimeCalls;
            int cFr = S062IlScan.CountCall(t, "get_frameCount", "Time");
            if (cFr != TargetFrameCountCalls)
                return "G9053 锚点：内部 frameCount=" + cFr + "，1.7 实测 " + TargetFrameCountCalls;
            int cTk = S062IlScan.CountCall(t, "get_TicksGame", "TickManager");
            if (cTk != TargetTicksGameCalls)
                return "G9053 锚点：内部 TicksGame=" + cTk + "，1.7 实测 " + TargetTicksGameCalls;
            int cHc = S062IlScan.CountCall(t, ".ctor", "DefaultInterpolatedStringHandler");
            if (cHc != TargetHandlerCtors)
                return "G9053 锚点：插值处理器构造=" + cHc + "，1.7 实测 " + TargetHandlerCtors;
            int cHt = S062IlScan.CountCall(t, "ToStringAndClear", "DefaultInterpolatedStringHandler");
            if (cHt != TargetHandlerToStrings)
                return "G9053 锚点：插值处理器取串=" + cHt + "，1.7 实测 " + TargetHandlerToStrings;
            int cCc = S062IlScan.CountCall(t, "Concat", "String");
            if (cCc != TargetConcatCalls)
                return "G9053 锚点：内部 String::Concat=" + cCc + "，1.7 实测 " + TargetConcatCalls;
            int cCf = S062IlScan.CountCall(t, "CreateConfirmation", "Dialog_MessageBox");
            if (cCf != TargetConfirmCalls)
                return "G9053 锚点：内部 CreateConfirmation=" + cCf + "，1.7 实测 " + TargetConfirmCalls;
            int cWa = S062IlScan.CountCall(t, "Add", "WindowStack");
            if (cWa != TargetWindowAddCalls)
                return "G9053 锚点：内部 WindowStack::Add=" + cWa + "，1.7 实测 " + TargetWindowAddCalls;
            int cSt = S062IlScan.CountField(t, "startBenchmarkTime", "PerformanceBenchmarkUtility");
            if (cSt != TargetStartTimeFields)
                return "G9053 锚点：startBenchmarkTime 访问=" + cSt + "，1.7 实测 " + TargetStartTimeFields + "（3 读 + 1 写）";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(PerformanceBenchmarkUtility), "CheckBenchmarkX", Type.EmptyTypes) != null)
                return "G9053 负对照失守：编造方法 CheckBenchmarkX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(PerformanceBenchmarkUtility), "startBenchmarkTimeX") != null)
                return "G9053 负对照失守：编造字段 startBenchmarkTimeX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            benchmarks = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9053 接管=" + hits + "｜弹窗重建=" + benchmarks + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
