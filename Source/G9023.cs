// ============================================================================
// G9023 · Verse.ProfilerUI.ProfilerTreeModel::DivideRows(List<Row>, int)
//   ExactKey : Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::DivideRows(

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : WARM_TICK / VC-W13R-PROFILER_UI_TREE_MODEL_SCAN

// ============================================================================




//           对象做四次字段读改写：float32 totalMicroseconds、float32 selfMicroseconds、
//           int32 calls（经 Mathf::RoundToInt）、int64 allocBytes。

//
// 【改造 · 索引直取 + 栈上内存 Span】
//   CollectionsMarshal.AsSpan(rows) 取 List 底层数组的零拷贝 Span<Row>；
//   span[i] 取代 get_Item，span.Length 取代每轮 get_Count。无堆分配、无跨帧持有。
//   ⚠ 缓存手法不采用：Row 四字段还被 EmitLevel / EmitInverted / AccumulateInverted
//     原地写入、rows 列表本身会增删重建，自维护版本号须覆盖全部写点，代价高于收益。
//   ⚠ 后台线程手法不采用：与 ProfilerUI 的 Emit 绘制主线程强耦合。
//
// 【严格等价性（6 维零差异）】

//         同一个 Unity Mathf::RoundToInt），逐行同值同序。
//   Rand：无。线程：Unity 主线程。写入面：Row 是引用类型（public sealed class Row），
//         写的是调用方列表里的同一批对象。悬空：Span 为栈上视图，方法返回即失效。
//   存档：不触碰 Scribe。
//   异常：divisor<=1 ⇒ 原版不读 rows、无副作用，直接跳过；rows==null ⇒ 交还原方法
//         （原版在 get_Count 处抛 NullReferenceException，AsSpan(null) 抛
//         ArgumentNullException，异常类型不同，不能当等价处理）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9023", "性能分析器行表格批量除法改为跨度下标直取", 1, HostGen.V17)]
    public static class G9023
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（817）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 816;
        public const string ContractId = "G9023.ProfilerUI.DivideRowsSpan.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::DivideRows(List`1<Row>,int)@0x06003EE1；" +
            "Prefix 内联替换循环体，用 CollectionsMarshal.AsSpan 的零拷贝跨度下标直取取代逐行 List 索引器 callvirt " +
            "与每轮重取 Count；四字段算术表达式逐字照抄原版，行为严格等价；" +
            "divisor<=1 时跳过、rows 为 null 时交还原方法以保持异常类型一致；" +
            "异常一律重抛不重跑（前 k 行已原地写入，重跑会二次除法）。仅在宿主 IL 长度 95 且代际为 V17 时安装。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static string resolveError;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long calls;
        private static long shadowChecks;
        private static long shadowMismatches;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(ProfilerTreeModel), "DivideRows",
                    new[] { typeof(List<ProfilerTreeModel.Row>), typeof(int) });
                prefixMethod = typeof(G9023).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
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
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        //   否则回落到属性驱动 CreateClassProcessor；本类不带 [HarmonyPatch] 属性，
        //   属性驱动路径会抛 HarmonyException「Patching exception in method null」⇒ 必须显式提供。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9023 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9023 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9023 目标方法缺失 ProfilerTreeModel::DivideRows(List<Row>, int)";
            if (targetMethod.IsStatic) return "G9023 目标方法必须是实例方法（当前为静态，绑定形态会整体错位）";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 2) return "G9023 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(List<ProfilerTreeModel.Row>)) return "G9023 首参类型不符：" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(int)) return "G9023 次参类型不符：" + hp[1].ParameterType;
            if (prefixMethod == null) return "G9023 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9023 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            for (int i = 0; i < hp.Length; i++)
            {
                bool bound = false;
                for (int j = 0; j < pp.Length; j++)
                {
                    if (pp[j].Name == hp[i].Name && pp[j].ParameterType == hp[i].ParameterType) { bound = true; break; }
                }
                if (!bound) return "G9023 Prefix 形参绑定不符：" + hp[i].Name + "(" + hp[i].ParameterType + ") 无同名同型形参";
            }
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9023 目标 IL 读取失败：" + err;
            if (codeSize != 95) return "G9023 目标 IL 长度漂移：期望 95，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 补丁实现：Prefix 内联替换整个循环体（返回 false = 不再执行原方法）。
        private static bool Prefix(List<ProfilerTreeModel.Row> rows, int divisor)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            
            if (divisor <= 1) { hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
            // rows 为 null：交还原方法，保持 NullReferenceException 的类型与抛出点。
            if (rows == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Span<ProfilerTreeModel.Row> span = CollectionsMarshal.AsSpan(rows);
                // 影子校验采样（1/300 次调用）：只核「跨度视图 == 列表视图」这一唯一前提，
                //   不重算四字段算术（两份表达式必然漂移，反而制造新的不等价风险）。
                bool shadow = (++calls % 300) == 0;
                if (shadow)
                {
                    shadowChecks++;
                    if (span.Length != rows.Count) { shadowMismatches++; }
                    else if (span.Length > 0)
                    {
                        int last = span.Length - 1;
                        if (!ReferenceEquals(span[0], rows[0])) shadowMismatches++;
                        if (!ReferenceEquals(span[last], rows[last])) shadowMismatches++;
                    }
                }
                for (int i = 0; i < span.Length; i++)
                {
                    ProfilerTreeModel.Row row = span[i];
                    row.totalMicroseconds /= divisor;
                    row.selfMicroseconds /= divisor;
                    row.calls = UnityEngine.Mathf.RoundToInt((float)row.calls / (float)divisor);
                    row.allocBytes /= divisor;
                }
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9023", e);
                guardedFallbacks++;
                // ⛔ 不 return true 回落：前 k 行已原地写入，重跑会二次除法且
                //    Mathf::RoundToInt 有损不可逆 ⇒ 重抛，保持与原方法相同的异常类型与终态。
                throw;
            }
        }

        public static string Report()
        {
            return "G9023 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " shadowChecks=" + shadowChecks + " shadowMismatches=" + shadowMismatches
                 + " active=" + (State != null && State.Active);
        }
    }
}
