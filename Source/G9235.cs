// ============================================================================
// G9235 · 管线状态哈希的直接折叠
//

//   实读：实例方法、0 形参、返回 int32、CODE_SIZE=132B / 40 INSNS / 12 calls / 0 分支。
//
// 成本：每求一次哈希，都要 6 次 EqualityComparer<T>.Default（get_Default）
//   + 6 次接口分派的 GetHashCode，再对 6 个子记录各调一次它们自己的 GetHashCode
//   （每个子记录内部又是 get_Default + 分派 + 乘法链），整串数十次虚调用。
//
// 机制：Harmony Prefix 直接按原算法折叠出同一个 32-bit 哈希码，随后跳过原体。
//   逐指令实读 IL 证实原算法为：


//   其中乘法常数与原版逐位一致，首字段没有初始常数（初值即首字段哈希）。
//   四个子记录（BlendState / DepthState / StencilState / DepthBiasState）的
//   GetHashCode 经实读同样是「同常数、首字段初值的纯折叠、无自定义逻辑」，
//   故整条链可无损摊平成同一多项式，按深度优先顺序逐叶子折叠。
//
// 严格等价性（逐位相同，不是近似）：
//   ① bool 叶子用 b ? 1 : 0（Boolean.GetHashCode 的定义）；
//   ② 枚举叶子用 (int)v（本程序集枚举底层均为 int32，Enum.GetHashCode 即该值）；
//   ③ byte 叶子直接取整数值（Byte.GetHashCode 即该值）；
//   ④ float 叶子直接调 Single.GetHashCode()，不自行复刻位运算配方：
//      EqualityComparer<float>.Default.GetHashCode 走的正是同一个方法，
//      因此在任何运行时（Mono / CoreCLR，含 NaN、±0、次正规数）都逐位相同，
//      不引入「按某版本配方重写」的风险。
//   ⇒ 输出与编译器合成哈希码逐位相同，既有字典桶分布不变，
//      a.Equals(b) ⇒ a.GetHashCode() == b.GetHashCode() 契约成立，Lazy 中途开启安全。
//
// 安全阀：Gate.CanUse 为假 → 原体；任何异常 → guardedFallbacks++、Gate.Block、原体照跑。
//
// 覆盖：只覆盖 PipelineState::GetHashCode 自身。不碰 Equals、不碰静态字段 Opaque、
//   不改宿主字段、零分配、无状态、无缓存。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9235", "管线状态哈希的直接折叠", 1, HostGen.V17), HarmonyPatch]
    public static class G9235
    {
        public static ModuleState State;
        // 探针槽位：Slot=882（manifest 行号），仅在 Prefix 打点；无 Miss 分支（不适用 miss 计数）（Probe.S2SlotsReady 门控）。
        private const int Slot = 882;
        public const string ContractId = "G9235.Waylith.pipeline-state-hash-fold.v1";
        public const string ContractDescription =
            "改什么：Waylith.Rendering.PipelineState::GetHashCode（132B / 40 INSNS / 12 calls）"
            + "每次求哈希都走 6 次 EqualityComparer<T>.Default + 6 次接口分派，并对 6 个子记录各调一次其 GetHashCode（各自又是同型的比较器取用与分派）。\n"
            + "\n"
            + "怎么保证行为不变：逐指令实读 IL 得原算法为 h = H(首字段)，其后每字段以同一乘法常数（与原版逐位一致）累积该字段的 H 值；"
            + "四个子记录的 GetHashCode 实读亦为同常数、首字段初值的纯折叠 ⇒ 整条链等价于同一多项式，本模块按同一顺序逐叶子折叠。"
            + "叶子哈希：bool 取 b?1:0、枚举取 (int)v、byte 取原值、float 直接调 Single.GetHashCode（与原比较器走同一方法，不自行复刻配方）。\n"
            + "好处：每次求哈希省下 12 次比较器取用与接口分派，以及四个子记录各自的分派链。\n"
            + "代价：无（输出逐位相同，不改哈希公式、不改字段、不引入缓存）。\n"
            + "安全网：Gate 关闭、锚点不符一律走原体；任何异常 => 记故障、Gate.Block，当前调用仍回落原生执行。";

        
        private const int HashMul = -1521134295;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        private static MethodInfo Resolve()
        {
            if (resolved) return targetMethod;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(PipelineState), "GetHashCode", Type.EmptyTypes);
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

        // 安装形态：靶在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            MethodInfo target = Resolve();
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9235).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        

        private static int Fold(int h, int leaf)
        {
            return unchecked(h * HashMul + leaf);
        }

        private static int HashBlend(BlendState v)
        {
            int h = v.Enabled ? 1 : 0;
            h = Fold(h, (int)v.SrcColor);
            h = Fold(h, (int)v.DstColor);
            h = Fold(h, (int)v.ColorOp);
            h = Fold(h, (int)v.SrcAlpha);
            h = Fold(h, (int)v.DstAlpha);
            h = Fold(h, (int)v.AlphaOp);
            return h;
        }

        private static int HashDepth(DepthState v)
        {
            int h = v.Test ? 1 : 0;
            return Fold(h, v.Write ? 1 : 0);
        }

        private static int HashStencil(StencilState v)
        {
            int h = v.Enabled ? 1 : 0;
            h = Fold(h, (int)v.Compare);
            h = Fold(h, (int)v.PassOp);
            h = Fold(h, (int)v.FailOp);
            h = Fold(h, (int)v.DepthFailOp);
            h = Fold(h, v.Reference);
            h = Fold(h, v.CompareMask);
            h = Fold(h, v.WriteMask);
            return h;
        }

        private static int HashDepthBias(DepthBiasState v)
        {
            int h = v.ConstantFactor.GetHashCode();
            return Fold(h, v.SlopeFactor.GetHashCode());
        }

        private static int FastHash(in PipelineState s)
        {
            int h = HashBlend(s.Blend);
            h = Fold(h, HashDepth(s.Depth));
            h = Fold(h, (int)s.Cull);
            h = Fold(h, HashStencil(s.Stencil));
            h = Fold(h, s.ColorWrite ? 1 : 0);
            h = Fold(h, HashDepthBias(s.DepthBias));
            return h;
        }

        // 值类型实例方法：this 不占 __0，必须用 __instance（只读使用，按值传入）。
        [HarmonyPrefix]
        private static bool Prefix(PipelineState __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = FastHash(in __instance);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9235.哈希折叠/" + Gate.Desc(e));
                return true; // Fail-safe：任何异常必回落原生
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

        private static byte[] LdcI4HashMul()
        {
            uint v = unchecked((uint)HashMul);
            return new byte[] { 0x20, (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) };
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
                return "G9235 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGeneration + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9235 目标方法缺失 Waylith.Rendering.PipelineState.GetHashCode()";
            if (m.IsStatic)
                return "G9235 目标方法应为实例方法（this 不占 __0、须用 __instance），实测 IsStatic=true";
            ParameterInfo[] mp = m.GetParameters();
            if (mp.Length != 0)
                return "G9235 目标方法应为无参 GetHashCode()，实测形参 " + DescribeParams(mp);
            if (m.ReturnType != typeof(int))
                return "G9235 目标返回类型不是 int32，实测 " + m.ReturnType.Name;
            if (!typeof(PipelineState).IsValueType)
                return "G9235 宿主 PipelineState 必须是值类型（struct）";

            MethodBody body = m.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0)
                return "G9235 目标方法无方法体，无法做 IL 锚点校验";

            // 实例字段计数是自校准锚：程序集里有几个实例字段，就要求几条折叠锚（不写死 6）。
            int instanceFields = 0;
            int staticFields = 0;
            FieldInfo[] allFields = typeof(PipelineState).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < allFields.Length; i++)
            {
                if (allFields[i].IsStatic) staticFields++; else instanceFields++;
            }
            if (instanceFields == 0 || staticFields == 0)
                return "G9235 宿主字段极性异常：实例=" + instanceFields + " 静态=" + staticFields;

            string[] foldOrder = { "Blend", "Depth", "Cull", "Stencil", "ColorWrite", "DepthBias" };
            int prev = -1;
            for (int i = 0; i < foldOrder.Length; i++)
            {
                string prop = foldOrder[i];
                PropertyInfo p = typeof(PipelineState).GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
                if (p == null)
                    return "G9235 宿主属性缺失 " + prop;
                if (p.GetGetMethod() == null)
                    return "G9235 宿主属性无公开 getter " + prop;
                FieldInfo bf = typeof(PipelineState).GetField(
                    "<" + prop + ">k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
                if (bf == null)
                    return "G9235 无法定位 " + prop + " 的后备字段（编译器命名惯例已变）";
                if (bf.IsStatic)
                    return "G9235 后备字段极性不符：要求实例字段，实测 IsStatic=true（" + prop + "）";
                int at = IndexOf(il, LdFieldToken(bf.MetadataToken), 0);
                if (at < 0)
                    return "G9235 后备字段 " + prop + " 未在目标 IL 内以 ... 出现";
                if (IndexOf(il, LdFieldToken(bf.MetadataToken), at + 1) >= 0)
                    return "G9235 后备字段 " + prop + " 在目标 IL 内出现多次，折叠结构已变";
                if (at <= prev)
                    return "G9235 折叠顺序与当前 IL 不一致：" + prop + " 的 ldfld 位次未递增";
                prev = at;
            }

            int mul = CountOccurrences(il, LdcI4HashMul());
            if (mul != instanceFields - 1)
                return "G9235 哈希常数 ldc.i4 出现 " + mul + " 次，期望 实例字段数-1=" + (instanceFields - 1) + "（乘法链结构已变）";

            if (typeof(PipelineState).GetProperty("G9235Fabricated",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9235 负对照失败：编造属性 G9235Fabricated 竟然存在";

            MethodInfo prefix = typeof(G9235).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9235 Prefix 方法签名异常";
            ParameterInfo[] ps = prefix.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(PipelineState) || ps[1].ParameterType != typeof(int).MakeByRefType())
                return "G9235 Prefix 形参异常（要求 PipelineState __instance, ref int __result），实测 " + DescribeParams(ps);
            return null;
        }

        public static string Report()
        {
            return "G9235 命中=" + hits + "｜回落=" + guardedFallbacks;
        }
    }
}
