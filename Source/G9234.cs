// ============================================================================
// G9234 · 管线状态判等的直接逐字段比较（Tier_S3_HighRisk · Batch_09 [003/180]）
//

//   当前程序集实读：实例虚方法、1 形参（PipelineState）、返回 bool、145B / 44 指令 /

//
// 这部分成本：每判等一次，外层走 6 次取默认比较器 + 6 次虚分派，六个子记录
//   内部再各自逐叶子重复同一比较器链（BlendState/StencilState 等各十余次调用）。
//
// 机制：Harmony Prefix 按原合成 Equals 的同一字段序逐叶子直接比较，随后跳过原体。
//   顺序 Blend -> Depth -> Cull -> Stencil -> ColorWrite -> DepthBias，首项不等即短路，

//
// 严格等价性（逐输入布尔一致，不是近似）：
//   枚举/bool/byte 直接等值比较与 EqualityComparer<T>.Default 一致（构件含未命名底层值）；
//   两个 float（DepthBiasState.ConstantFactor/SlopeFactor）走 Single.Equals（实例
//   Equals(float)），即 NaN 与 NaN 判等、-0f 与 +0f 判等，与原链的
//   EqualityComparer<float>.Default.Equals 语义相同；严禁用裸等值比较（NaN 会假不等）。
//   填充字节原合成 Equals 本就忽略，逐叶子比较同样忽略。
//   本模块不改任何哈希与字段：a.Equals(b) 为真时哈希相等的契约不依赖本模块，
//   与姊妹模块 G9235（GetHashCode 折叠）同开同关或单独开启均成立，Lazy 中途开启安全。
//
// 安全阀：Gate.CanUse 为假 -> 原体；任何异常 -> guardedFallbacks++、Gate.Block、原体照跑。
//
// 安装形态：自带 Install(Harmony) 手动挂接（Core 安装序优先调用它），类上同时带
//   [LeanModule] 与 [HarmonyPatch]、方法上带 [HarmonyTargetMethods]（与 G9235 同形态）。
//   注意：Waylith.dll 不在 JitPatchableAssemblies，挂接须在框架早期阶段完成，
//   运行时生效性须探针验 Report().hits>0（此类生效性无法由本模块自证）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9234", "管线状态判等的直接逐字段比较", 3, HostGen.V17), HarmonyPatch]
    public static class G9234
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号(717)，打点见 Prefix；无 Miss 分支（Probe.S2SlotsReady 门控）。
        private const int Slot = 716;
        public const string ContractId = "G9234.Waylith.pipeline-state-equals-direct.v1";
        public const string ContractDescription =
            "改什么：Waylith.Rendering.PipelineState.Equals(PipelineState)（实测 145B / 44 指令 / 12 调用）"
            + "每判等一次走 6 次 EqualityComparer<T>.Default 取用与 6 次虚分派，子记录内部再各自逐叶子走比较器链。\n"
            + "\n"
            + "怎么保证行为不变：原体与六个子记录的合成 Equals 均为逐字段比较器判等，本模块按同一字段序逐叶子直接比较；"
            + "枚举/bool/byte 直接等值比较与 EqualityComparer<T>.Default 等价，两个 float 走 Single.Equals（NaN 与 NaN 判等、-0f 与 +0f 判等），不使用裸等值比较。\n"
            + "代价：无（纯只读栈值计算，零堆分配、无缓存、不改哈希与任何状态；可与姊妹模块 G9235 的 GetHashCode 折叠配对开启，单独开启亦不破坏契约）。\n"
            + "安全网：Gate 关闭、锚点不符一律走原体；任何异常 => 记故障、Gate.Block，当前调用仍回落原生执行。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static MethodInfo Resolve()
        {
            if (resolved) return targetMethod;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(PipelineState), "Equals", new[] { typeof(PipelineState) });
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodInfo m = Resolve();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：靶在运行期按精确签名解析，自带 Install 走 Core 安装序优先路径（须框架早期挂接，见头部说明）。
        public static void Install(Harmony harmony)
        {
            MethodInfo target = Resolve();
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9234).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        // 子记录逐叶子直比：顺序与原合成 Equals 的早退序一致（首项不等即短路返回）。

        private static bool EqBlend(BlendState a, BlendState b)
        {
            return a.Enabled == b.Enabled
                && a.SrcColor == b.SrcColor
                && a.DstColor == b.DstColor
                && a.ColorOp == b.ColorOp
                && a.SrcAlpha == b.SrcAlpha
                && a.DstAlpha == b.DstAlpha
                && a.AlphaOp == b.AlphaOp;
        }

        private static bool EqDepth(DepthState a, DepthState b)
        {
            return a.Test == b.Test && a.Write == b.Write;
        }

        private static bool EqStencil(StencilState a, StencilState b)
        {
            return a.Enabled == b.Enabled
                && a.Compare == b.Compare
                && a.PassOp == b.PassOp
                && a.FailOp == b.FailOp
                && a.DepthFailOp == b.DepthFailOp
                && a.Reference == b.Reference
                && a.CompareMask == b.CompareMask
                && a.WriteMask == b.WriteMask;
        }

        private static bool EqDepthBias(DepthBiasState a, DepthBiasState b)
        {
            // 必须走 Single.Equals：NaN 与 NaN 判等、-0f 与 +0f 判等，与 EqualityComparer<float> 一致；裸等值在 NaN 上假不等
            return a.ConstantFactor.Equals(b.ConstantFactor)
                && a.SlopeFactor.Equals(b.SlopeFactor);
        }

        private static bool FastEquals(in PipelineState a, in PipelineState b)
        {
            if (!EqBlend(a.Blend, b.Blend)) return false;
            if (!EqDepth(a.Depth, b.Depth)) return false;
            if (a.Cull != b.Cull) return false;
            if (!EqStencil(a.Stencil, b.Stencil)) return false;
            if (a.ColorWrite != b.ColorWrite) return false;
            return EqDepthBias(a.DepthBias, b.DepthBias);
        }

        // 值类型实例方法：this 不占形参位，必须用 __instance（只读按值使用，不加 ref 防修改语义）。
        [HarmonyPrefix]
        private static bool Prefix(PipelineState __instance, PipelineState other, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = FastEquals(in __instance, in other);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9234.管线状态判等/" + Gate.Desc(e));
                return true; // Fail-safe：任何异常必回落原生执行
            }
        }

        // ---------- IL 锚点工具（只在 Validate 里用，不在热路径） ----------

        private static int IndexOf(byte[] hay, byte[] needle, int from)
        {
            if (hay == null || needle == null || needle.Length == 0) return -1;
            for (int i = from; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        private static int CountOccurrences(byte[] hay, byte[] needle)
        {
            int n = 0;
            int at = IndexOf(hay, needle, 0);
            while (at >= 0)
            {
                n++;
                at = IndexOf(hay, needle, at + 1);
            }
            return n;
        }

        private static byte[] LdFieldToken(int token)
        {
            return new byte[] { 0x7B, (byte)token, (byte)(token >> 8), (byte)(token >> 16), (byte)(token >> 24) };
        }

        private static string DescribeParams(ParameterInfo[] ps)
        {
            if (ps == null || ps.Length == 0) return "()";
            string s = "(";
            for (int i = 0; i < ps.Length; i++)
            {
                if (i > 0) s += ",";
                s += ps[i].ParameterType == null ? "?" : ps[i].ParameterType.Name;
            }
            return s + ")";
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9234 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGeneration + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9234 目标方法缺失 Waylith.Rendering.PipelineState.Equals(PipelineState)";
            if (m.IsStatic)
                return "G9234 目标方法应为实例方法（this 不占形参位、须用 __instance），实测 IsStatic=true";
            if (!m.IsVirtual)
                return "G9234 目标方法应为虚方法（记录合成 Equals），实测 IsVirtual=false";
            if (m.DeclaringType != typeof(PipelineState))
                return "G9234 目标方法声明类型不是 PipelineState，实测 " + (m.DeclaringType == null ? "?" : m.DeclaringType.FullName);
            
            
            // 改归一化指纹校验（Gate.TryComputeNormalizedIlSha16，token 重排免疫），常量为 5041 实测真值（cs=145）。
            if (!Gate.TryComputeNormalizedIlSha16(m, out int normCs, out string normSha, out string normErr))
                return "G9234 目标方法归一化指纹计算失败：" + normErr;
            if (normCs != 145)
                return "G9234 目标方法 codeSize=" + normCs + "，要求 ...（宿主 IL 已漂移）";
            if (normSha != "3c6854b54e086534")
                return "G9234 目标方法归一化指纹=" + normSha + "，要求 3c6854b54e086534（宿主 IL 已漂移）";
            ParameterInfo[] mp = m.GetParameters();
            if (mp.Length != 1 || mp[0].ParameterType != typeof(PipelineState))
                return "G9234 目标方法应为 Equals(PipelineState) 单参，实测形参 " + DescribeParams(mp);
            if (m.ReturnType != typeof(bool))
                return "G9234 目标返回类型不是 bool，实测 " + m.ReturnType.Name;
            if (!typeof(PipelineState).IsValueType)
                return "G9234 宿主 PipelineState 必须是值类型（struct）";

            MethodBody body = m.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9234 目标方法无方法体，无法做 IL 锚点校验";
            if (il[0] != 0x28)
                return "G9234 首指令不是 call（0x28），当前首指令应为 EqualityComparer<BlendState>.get_Default，实测首字节 0x" + il[0].ToString("X2");

            
            // 且成对严格递增。为什么这样加窄：单看 codeSize/call 数/首调用在全程序集都有多命中
            // （宽判据实测 13/87/2 条），只有六组字段的成对出现顺序在全程序集唯一命中本方法，
            
            int instanceFields = 0;
            FieldInfo[] allFields = typeof(PipelineState).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < allFields.Length; i++)
                if (!allFields[i].IsStatic) instanceFields++;

            string[] foldOrder = { "Blend", "Depth", "Cull", "Stencil", "ColorWrite", "DepthBias" };
            if (foldOrder.Length != instanceFields)
                return "G9234 实例字段数与折叠组数不符：反射实数=" + instanceFields + "，折叠组=" + foldOrder.Length;
            int prevSecond = -1;
            for (int i = 0; i < foldOrder.Length; i++)
            {
                string prop = foldOrder[i];
                PropertyInfo p = typeof(PipelineState).GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                if (p == null)
                    return "G9234 宿主属性缺失 " + prop;
                if (p.GetGetMethod() == null)
                    return "G9234 宿主属性无公开 getter " + prop;
                FieldInfo bf = typeof(PipelineState).GetField(
                    "<" + prop + ">k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
                if (bf == null)
                    return "G9234 无法定位 " + prop + " 的后备字段（编译器命名惯例已变）";
                if (bf.IsStatic)
                    return "G9234 后备字段极性不符：要求实例字段，实测 IsStatic=true（" + prop + "）";
                byte[] needle = LdFieldToken(bf.MetadataToken);
                int cnt = CountOccurrences(il, needle);
                if (cnt != 2)
                    return "G9234 后备字段 " + prop + " 在目标 IL 内 ... 出现 " + cnt + " 次，期望恰 2 次（结构已变）";
                int first = IndexOf(il, needle, 0);
                int second = IndexOf(il, needle, first + 1);
                if (first <= prevSecond)
                    return "G9234 字段组顺序与当前 IL 不一致：" + prop + " 的成对 ldfld 未严格递增";
                prevSecond = second;
            }

            if (typeof(PipelineState).GetProperty("G9234Fabricated",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9234 负对照失败：编造属性 G9234Fabricated 竟然存在";

            MethodInfo prefix = typeof(G9234).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9234 Prefix 方法签名异常";
            ParameterInfo[] ps = prefix.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(PipelineState)
                || ps[1].ParameterType != typeof(PipelineState)
                || ps[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9234 Prefix 形参异常（要求 PipelineState __instance, PipelineState other, ref bool __result），实测 " + DescribeParams(ps);
            return null;
        }

        public static string Report()
        {
            return "G9234 命中=" + hits + "｜回落=" + guardedFallbacks;
        }
    }
}
