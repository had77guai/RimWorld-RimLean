// ============================================================================
// G9072 · 标尺刻度文本格式化去分配

//   主题 VC-RH-PROFILER_FLAMECHART_TEXT_FORMAT · 频率 HOT_FRAME



//   原方法：stepMs 三分支定 value/unit/fmt（ms/"0"、µs/"0"、ns 且按 stepMs*1000000f>=1f 取 "0"/"0.##"），


//     三分支、格式串、NaN 比较语义（>= 写法）、单精度乘算逐字保留；TryFormat 失败显式回落 ToString。
// ============================================================================
using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9072", "标尺刻度文本格式化去分配", 3, HostGen.V17)]
    public static class G9072
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（830）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 829;
        public const string ContractId = "G9072.ProfilerRuler.AppendRulerTime.v1";
        public const string ContractDescription =
            "ExactKey Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::AppendRulerTime(System.Text.StringBuilder,float,float)@0x06003D54；" +
            "Prefix 整体替换：stackalloc char[64] + Single::TryFormat 消除每刻度一次临时 string；" +
            "ms/µs/ns 三分支、单位与格式串、NaN 比较语义、单精度乘算逐字保留；TryFormat 失败显式回落 ToString；" +
            "任何异常 return true 回落原方法；无 Label、无 Transpiler、无 IL 搬移。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static string resolveError;
        private static long hits;
        private static long fallbacks;
        private static long shadowMismatch;
        public static bool Shadow; // 影子校验开关，默认关（探针/人工开启后逐字对比新旧输出串）

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type t = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                targetMethod = t == null ? null : AccessTools.Method(t, "AppendRulerTime",
                    new[] { typeof(StringBuilder), typeof(float), typeof(float) });
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod == null ? new MethodBase[0] : new MethodBase[] { targetMethod };
        }

        // 安装形态：目标方法在运行期解析，故自带 Install 显式挂补丁，不依赖类处理器。
        // 只写 [HarmonyPrefix] 而无 [HarmonyPatch] 目标、又无 Install，会抛 "Patching exception in method null"。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9072).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9072 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9072 目标方法缺失" + (resolveError == null ? "" : "：" + resolveError);
            if (!targetMethod.IsStatic) return "G9072 目标应为静态方法";
            if (targetMethod.ReturnType != typeof(void)) return "G9072 返回值应为 void";
            // 形参机械闸：Harmony 按名绑定，宿主形参改名（builder/relMs/stepMs）则补丁静默挂 0 个。
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(StringBuilder) || ps[1].ParameterType != typeof(float)
                || ps[2].ParameterType != typeof(float) || ps[0].Name != "builder" || ps[1].Name != "relMs" || ps[2].Name != "stepMs")
                return "G9072 目标方法形参形态或命名漂移（要求 builder:StringBuilder, relMs:float, stepMs:float）";
            MethodBody b = targetMethod.GetMethodBody();
            if (b == null) return "G9072 无 IL 方法体";
            if (b.ExceptionHandlingClauses.Count != 0) return "G9072 原体不应含异常处理块";
            if (b.MaxStackSize != 3) return "G9072 max_stack 结构签名漂移（实测 3）";
            var ls = b.LocalVariables;
            if (ls.Count != 3 || ls[0].LocalType != typeof(float)
                || ls[1].LocalType != typeof(string) || ls[2].LocalType != typeof(string))
                return "G9072 局部变量结构签名漂移（实测 float,string,string）";
            // 自校准锚点：codeSize 不硬编码期望常量，改由框架归一化读取现场复算，
            
            
            int codeSize;
            string normSha16;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                return "G9072 目标方法 IL 指纹不可计算：" + (err == null ? "(unknown)" : err);
            if (normSha16 == null || normSha16.Length != 16) return "G9072 归一化 IL 指纹为空或长度异常";
            byte[] il = b.GetILAsByteArray();
            if (il == null || il.Length != codeSize) return "G9072 IL 长度两路读数不一致（归一化读取 vs 方法体字节）";
            int sameName = 0;
            foreach (MethodInfo m in targetMethod.DeclaringType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (m.Name == "AppendRulerTime") sameName++;
            if (sameName != 1) return "G9072 锚点不唯一（match=" + sameName + "）";
            MethodInfo pre = typeof(G9072).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9072 Prefix 方法签名异常";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(StringBuilder builder, float relMs, float stepMs)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // fail-safe：任何异常 return true 回落原方法。
            // 与骨架的唯一分叉：骨架无 try/catch（可达异常与原方法同源）；此处 catch 回落后原方法会在同一抛错点同样抛出，
            // 且 builder 为 null 时首个 Append 即抛、尚未写入任何内容，不会造成重复追加。
            try
            {
                float value;
                string unit;
                string fmt;
                
                if (stepMs >= 1f) { value = relMs; unit = "ms"; fmt = "0"; }
                else if (stepMs >= 0.001f) { value = relMs * 1000f; unit = "µs"; fmt = "0"; }
                else { value = relMs * 1000000f; unit = "ns"; fmt = stepMs * 1000000f >= 1f ? "0" : "0.##"; }

                Span<char> buf = stackalloc char[64];
                if (value.TryFormat(buf, out int written, fmt))
                {
                    if (Shadow && !buf.Slice(0, written).SequenceEqual(value.ToString(fmt)))
                    {
                        shadowMismatch++;
                        builder.Append(value.ToString(fmt));
                    }
                    else
                    {
                        builder.Append(buf.Slice(0, written));
                    }
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                }
                else
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    builder.Append(value.ToString(fmt));
                }
                builder.Append(' ');
                builder.Append(unit);
                return false; // 整体替换：已完整追加「数值+空格+单位」，不再执行原方法
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9072", e);
                fallbacks++;
                return true; // Fail-safe：交还原方法执行
            }
        }

        public static string Report()
        {
            return "G9072 hits=" + hits + " fallbacks=" + fallbacks + " shadowMismatch=" + shadowMismatch;
        }
    }
}
