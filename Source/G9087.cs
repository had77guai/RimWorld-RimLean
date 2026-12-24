using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    // S1_P047 · G9087 · Tier 1
    
    // 1.7 实读（宿主 Assembly-CSharp.dll，用运行时权威 OpCodes 表逐指令反汇编）：
    
    
    
    
    
    //   三段各自 new DefaultInterpolatedStringHandler(literalLength, 2, builder) → AppendFormatted(long)
    
    // 本模块：入口 Prefix 按原版同一分支/同一区域性/同一写入顺序直接写进入参 StringBuilder，返回 false 跳过本体。
    [LeanModule("G9087", "剖析树内存数值格式化直写", 1, HostGen.V17)]
    public static class G9087
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(844)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 843;
        public const string ContractId = "G9087.VC-RH-PROFILER_TREE_VALUE_FORMAT.append-alloc-bytes.v1";
        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::AppendAllocBytes(System.Text.StringBuilder,long,string)。" +
            "消除成本路径：剖析树把内存数值渲染成「数值+分隔符+单位」时，每次调用都要在栈上建三段 DefaultInterpolatedStringHandler 机架，" +
            "经 AppendFormatted/AppendLiteral 后再 ToStringAndClear；本模块在入口用 Harmony Prefix 接管，直接 Append 到入参 StringBuilder。" +
            "行为严格等价依据：1.7 IL 实读（204B / 78 条 / 无异常区）显示本体只有上述三段写入，无返回值、无字段写入、无随机、无存档、无异常路径；" +
            "分支阈值 1024 与 1048576、单位 B/KB/MB、格式 0.0 与 0.00、浮点除法 1024f 与 1048576f、区域性 CultureInfo.CurrentCulture 全部照原版复刻。" +
            "安全阀：模块未启用、builder 为空、bytes<=0（原版本就零写入直接返回）一律 return true 交还原生；任何异常同样 return true。" +
            "触发生效条件：State 启用且运行在主线程。";

        private const int ExpectedCodeSize = 204;
        
        
        //   锚点：原始 IL SHA16 → 归一化 IL 指纹（与 Gate.TryComputeNormalizedIlSha16 同一算法）+ codeSize，fail-closed 不放松。
        private const string ExpectedNormIlSha16 = "5debe513fcacfa5d";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits, bypass, guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Verse.ProfilerUI.ProfilerTreeModel), "AppendAllocBytes",
                new Type[] { typeof(StringBuilder), typeof(long), typeof(string) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法（安装序约定），手动 Patch 唯一靶，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9087).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9087要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9087宿主代际=" + Gate.HostGenerationName + "不在登记内";
            if (targetMethod == null)
                return "G9087锚点失败:ProfilerTreeModel.AppendAllocBytes(StringBuilder,long,string)缺失";
            if (!targetMethod.IsStatic)
                return "G9087锚点失败:目标方法非静态(与Prefix形参绑定不符)";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9087锚点失败:目标不是MethodInfo";
            if (mi.ReturnType != typeof(void)) return "G9087锚点失败:返回类型非void";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 3
                || ps[0].ParameterType != typeof(StringBuilder)
                || ps[1].ParameterType != typeof(long)
                || ps[2].ParameterType != typeof(string))
                return "G9087锚点失败:参数签名不符(要求StringBuilder,long,string)";
            if (ps[0].Name != "builder" || ps[1].Name != "bytes" || ps[2].Name != "separator")
                return "G9087锚点失败:形参名漂移(" + ps[0].Name + "," + ps[1].Name + "," + ps[2].Name + ")";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9087锚点失败:无方法体";
            if (body.ExceptionHandlingClauses != null && body.ExceptionHandlingClauses.Count != 0)
                return "G9087锚点失败:异常处理区数=" + body.ExceptionHandlingClauses.Count + "要求0";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9087锚点失败:IL为空";
            if (il.Length != ExpectedCodeSize)
                return "G9087锚点失败:codeSize=" + il.Length + "要求" + ExpectedCodeSize;
            string baselineErr = Gate.VerifyTargetBaseline("G9087", targetMethod, ExpectedCodeSize, ExpectedNormIlSha16);
            if (baselineErr != null) return baselineErr;
            MethodInfo mPre = typeof(G9087).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9087 Prefix 方法签名异常";
            return null;
        }

        // 等价改写：分支、区域性、格式串、写入顺序全部照原版；先算好再写，避免半截写入。
        private static bool Prefix(StringBuilder builder, long bytes, string separator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (builder == null) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (bytes <= 0L) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string number;
                string unit;
                if (bytes < 1024L)
                {
                    number = bytes.ToString(CultureInfo.CurrentCulture);
                    unit = "B";
                }
                else if (bytes < 1048576L)
                {
                    number = (((float)bytes) / 1024f).ToString("0.0", CultureInfo.CurrentCulture);
                    unit = "KB";
                }
                else
                {
                    number = (((float)bytes) / 1048576f).ToString("0.00", CultureInfo.CurrentCulture);
                    unit = "MB";
                }
                builder.Append(number);
                builder.Append(separator);
                builder.Append(unit);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9087", e);
                guardedFallbacks++;
                return true;
            }
        }

        public static void Clear() { hits = 0; bypass = 0; guardedFallbacks = 0; }

        public static string Report()
        {
            return "G9087 hits=" + hits + " bypass=" + bypass + " fallbacks=" + guardedFallbacks;
        }
    }
}
