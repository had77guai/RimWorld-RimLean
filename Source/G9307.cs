// ============================================================================

//
// 补丁目标：Waylith.Rendering.MaterialUniformBlockSlot::Equals(MaterialUniformBlockSlot)



//   逐指令结构：








//   字段序（元数据声明序，IL 读取序与之一致）：
//     PropertyId(int) · Size(int) · Members(MaterialUniformSlot[]) · Arrays(MaterialBlockArraySlot[])
//
// 这部分成本：4 次接口 get_Default + 4 次接口 Equals 派发，
//   外加 sealed 类型上恒真的 get_EqualityContract 两次取用与 System.Type::op_Equality 一次。
// 机制：Harmony Prefix 强类型早退直比并写 __result，随后跳过原体。
//   ① sealed record ⇒ EqualityContract 恒为 typeof(MaterialUniformBlockSlot)，op_Equality 恒真，可安全短路；
//   ② 其余逐字段短路 && 链与原版同字段序、同短路方向（首个不等即返回）。
// 严格等价：
//   ① int 用 ==：EqualityComparer<int>.Default.Equals 即值相等；
//   ② 两个数组字段：EqualityComparer<T[]>.Default 对数组是 ObjectEqualityComparer，
//      其 Equals 落到 object.ReferenceEquals（原版本就不逐元素比较）⇒ ReferenceEquals 逐位等价、零分配；
//   ③ 无 float/double 字段，NaN 与 -0f 陷阱不适用；
//   ④ other 为 null：合成体返回 false，Prefix 先判 null 再解引用，行为一致（不会 NRE）；
//   ⑤ this 为 null 的退化形态（只可能经反射或直调出现）交还原生，保留其原生的同一性 true 与 NRE。
// 安全阀：Gate 关闭走原体；任何异常 guardedFallbacks++、Gate.Block、原体照跑。
// 覆盖：只覆盖 Equals(MaterialUniformBlockSlot) 本体；不碰 Equals(object)、不碰 GetHashCode（另有 G9308）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9307", "材质块槽相等性直比", 1, HostGen.V17)]
    public static class G9307
    {
        public static ModuleState State;
        private const int Slot = 680;

        public const string ContractId = "G9307.Waylith.material-uniform-block-slot-equals-direct.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.MaterialUniformBlockSlot::Equals(MaterialUniformBlockSlot)@0x06000994"
            + "（实测 125B / 43 条指令 / 11 次调用）。原方法对 4 个字段各取一次 EqualityComparer<T>.Default 再各走一次接口 Equals，"
            + "并在 sealed 类型上每次取两次 EqualityContract、调一次 System.Type::op_Equality（恒真）。"
            + "怎么改：Harmony Prefix 强类型直比并写 __result，随后跳过原体；sealed ⇒ EqualityContract 恒等，安全短路该段。"
            + "为什么等价：int 的 Equals 即值相等；两个数组字段的 EqualityComparer<T[]>.Default 是 ObjectEqualityComparer，"
            + "其 Equals 即引用相等（原版本就不逐元素扫），ReferenceEquals 逐位等价且零分配；无 float/double，无 NaN 陷阱；"
            + "other 为 null 时原版返回 false，Prefix 先判 null 故不 NRE。"
            + "安全网：Gate 关闭一律走原体；任何异常则记故障、Gate.Block，当前调用仍回落原生执行。"
            + "覆盖：只覆盖 Equals(MaterialUniformBlockSlot)，不碰 Equals(object) 与 GetHashCode。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static MethodInfo Resolve()
        {
            if (resolved) return targetMethod;
            resolved = true;
            try
            {
                targetMethod = typeof(MaterialUniformBlockSlot).GetMethod(
                    "Equals",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                    null,
                    new Type[] { typeof(MaterialUniformBlockSlot) },
                    null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9307", e);
                targetMethod = null;
            }
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodInfo m = Resolve();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：Core 见到 Install(Harmony) 就调用它，手动挂载唯一目标方法。
        public static void Install(Harmony harmony)
        {
            MethodInfo m = Resolve();
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9307).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            try
            {
                harmony.Patch(m, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9307.安装/" + Gate.Desc(e));
            }
        }

        // 引用类型实例方法：this 用 __instance；形参名 other 必须与宿主逐字一致（Harmony 按名绑定）。
        [HarmonyPrefix]
        private static bool Prefix(MaterialUniformBlockSlot __instance, MaterialUniformBlockSlot other, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // 退化形态（this 为 null，只可能经反射或直调出现）：交还原生，保留其同一性 true 与 NRE。
                if (__instance is null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 合成体对 other 为 null 返回 false；此处先判 null 再解引用，绝不 NRE。
                if (other is null)
                {
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __result = __instance.PropertyId == other.PropertyId
                        && __instance.Size == other.Size
                        && ReferenceEquals(__instance.Members, other.Members)
                        && ReferenceEquals(__instance.Arrays, other.Arrays);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9307.相等直比/" + Gate.Desc(e));
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // ---------- IL 锚点工具（只在 Validate 用，不在热路径） ----------

        private struct Ins
        {
            public OpCode Op;
            public int Operand;
        }

        private static Dictionary<short, OpCode> opcodeTable;

        private static Dictionary<short, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[oc.Value] = oc;
            }
            opcodeTable = d;
            return opcodeTable;
        }

        private static bool TryWalk(MethodInfo m, out List<Ins> insns)
        {
            insns = new List<Ins>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return false;
            Dictionary<short, OpCode> table = OpcodeTable();
            int i = 0;
            while (i < il.Length)
            {
                short code = il[i++];
                if (code == 0xFE)
                {
                    if (i >= il.Length) return false;
                    code = (short)(0xFE00 | il[i++]);
                }
                OpCode oc;
                if (!table.TryGetValue(code, out oc)) return false;
                Ins ins = new Ins();
                ins.Op = oc;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        if (i + 1 > il.Length) return false;
                        i += 1;
                        break;
                    case OperandType.InlineVar:
                        if (i + 2 > il.Length) return false;
                        i += 2;
                        break;
                    case OperandType.InlineSwitch:
                        {
                            if (i + 4 > il.Length) return false;
                            int n = BitConverter.ToInt32(il, i);
                            i += 4;
                            if (n < 0 || i + 4 * n > il.Length) return false;
                            i += 4 * n;
                            break;
                        }
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        if (i + 8 > il.Length) return false;
                        i += 8;
                        break;
                    default:
                        if (i + 4 > il.Length) return false;
                        ins.Operand = BitConverter.ToInt32(il, i);
                        i += 4;
                        break;
                }
                insns.Add(ins);
            }
            return insns.Count > 0;
        }

        // token 一律先解析成 MemberInfo 再比对（裸 token 跨程序集/跨表不同编号空间，数值比对必假红）。
        private static MethodInfo ResolveMethod(MethodInfo host, int token)
        {
            if (token == 0) return null;
            try { return host.Module.ResolveMethod(token) as MethodInfo; }
            catch (Exception e) { Probe.ReportException(Slot, "G9307", e); return null; }
        }

        private static FieldInfo ResolveField(MethodInfo host, int token)
        {
            if (token == 0) return null;
            try { return host.Module.ResolveField(token); }
            catch (Exception e) { Probe.ReportException(Slot, "G9307", e); return null; }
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

        private static string CheckProperty(string name, Type expected)
        {
            PropertyInfo p = typeof(MaterialUniformBlockSlot).GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null) return "G9307 属性缺失：" + name;
            if (p.PropertyType != expected)
                return "G9307 属性类型异常：" + name + " 实测 " + p.PropertyType.Name + "，要求 " + expected.Name;
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9307 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        private static string CheckArrayProperty(string name, string elementName)
        {
            PropertyInfo p = typeof(MaterialUniformBlockSlot).GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null) return "G9307 属性缺失：" + name;
            Type t = p.PropertyType;
            Type el = t.IsArray ? t.GetElementType() : null;
            if (el == null || el.Name != elementName)
                return "G9307 属性类型异常：" + name + " 实测 " + t.Name + "，要求 " + elementName + "[]";
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9307 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9307 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGenerationName + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9307 目标方法缺失 Waylith.Rendering.MaterialUniformBlockSlot.Equals(MaterialUniformBlockSlot)";
            if (m.DeclaringType != typeof(MaterialUniformBlockSlot))
                return "G9307 目标声明类型异常：" + m.DeclaringType;
            if (m.DeclaringType.Assembly.GetName().Name != "Waylith")
                return "G9307 目标不在 Waylith 程序集：" + m.DeclaringType.Assembly.GetName().Name;
            if (m.IsStatic)
                return "G9307 目标应为实例方法（this 不占 __0、Prefix 用 __instance），实测 IsStatic=true";
            if (m.ReturnType != typeof(bool))
                return "G9307 目标返回类型不是 bool，实测 " + m.ReturnType.Name;

            ParameterInfo[] mp = m.GetParameters();
            if (mp.Length != 1 || mp[0].ParameterType != typeof(MaterialUniformBlockSlot))
                return "G9307 目标形参异常（要求 Equals(MaterialUniformBlockSlot)），实测 " + DescribeParams(mp);
            if (mp[0].Name != "other")
                return "G9307 目标形参名=" + mp[0].Name + "，期望 other（Prefix 按名绑定，名不符即静默不挂）";

            Type st = typeof(MaterialUniformBlockSlot);
            if (!st.IsClass || !st.IsSealed)
                return "G9307 宿主形态已变：必须是 sealed class（sealed 是 EqualityContract 恒等短路的前提）";

            FieldInfo[] fs = st.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fs.Length != 4)
                return "G9307 实例字段数=" + fs.Length + "，期望 4（Prefix 与 IL 锚点按当前字段数自校准）";

            string propErr = CheckProperty("PropertyId", typeof(int))
                          ?? CheckProperty("Size", typeof(int))
                          ?? CheckArrayProperty("Members", "MaterialUniformSlot")
                          ?? CheckArrayProperty("Arrays", "MaterialBlockArraySlot");
            if (propErr != null) return propErr;

            List<Ins> insns;
            if (!TryWalk(m, out insns))
                return "G9307 Equals IL 无法完整走完（解码失败或长度不闭合）";

            // ── 自校准锚点：期望值全部由当前方法体与字段数推导，不写死历史计数 ──
            Dictionary<int, int> reads = new Dictionary<int, int>();
            int prevFirstTok = 0;
            string orderErr = null;
            int getDefault = 0;
            int cmpEquals = 0;
            int typeEq = 0;
            int contract = 0;
            int branches = 0;
            int rets = 0;
            int trueConst = 0;
            int falseConst = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                OpCode oc = insns[i].Op;
                if (oc == OpCodes.Ldfld)
                {
                    FieldInfo f = ResolveField(m, insns[i].Operand);
                    if (f == null || f.DeclaringType != st || f.IsStatic) continue;
                    int c;
                    reads.TryGetValue(f.MetadataToken, out c);
                    if (c == 0)
                    {
                        if (f.MetadataToken <= prevFirstTok)
                            orderErr = "字段读取顺序与元数据声明序不一致（" + f.Name + "）";
                        prevFirstTok = f.MetadataToken;
                    }
                    reads[f.MetadataToken] = c + 1;
                }
                else if (oc == OpCodes.Call || oc == OpCodes.Callvirt)
                {
                    MethodInfo mi = ResolveMethod(m, insns[i].Operand);
                    if (mi == null) continue;
                    string tn = mi.DeclaringType == null ? "?" : mi.DeclaringType.Name;
                    if (mi.Name == "get_Default") getDefault++;
                    else if (mi.Name == "Equals" && tn.StartsWith("EqualityComparer", StringComparison.Ordinal)) cmpEquals++;
                    else if (mi.Name == "op_Equality" && mi.DeclaringType == typeof(Type)) typeEq++;
                    else if (mi.Name == "get_EqualityContract") contract++;
                }
                if (oc.FlowControl == FlowControl.Cond_Branch || oc.FlowControl == FlowControl.Branch) branches++;
                if (oc == OpCodes.Ret) rets++;
                if (oc == OpCodes.Ldc_I4_0) falseConst++;
                if (oc == OpCodes.Ldc_I4_1) trueConst++;
            }
            if (orderErr != null) return "G9307 " + orderErr;
            for (int i = 0; i < fs.Length; i++)
            {
                int c;
                reads.TryGetValue(fs[i].MetadataToken, out c);
                if (c != 2)
                    return "G9307 字段 " + fs[i].Name + " 在 IL 内被读 " + c + " 次，期望 2（this + other）";
            }
            if (getDefault != fs.Length)
                return "G9307 比较器 get_Default=" + getDefault + "，期望 字段数=" + fs.Length;
            if (cmpEquals != fs.Length)
                return "G9307 比较器 Equals=" + cmpEquals + "，期望 字段数=" + fs.Length;
            if (typeEq != 1)
                return "G9307 System.Type::op_Equality=" + typeEq + "，期望 1（EqualityContract 短路的前提）";
            if (contract != 2)
                return "G9307 get_EqualityContract=" + contract + "，期望 2（this 与 other 各一次）";
            if (branches != fs.Length + 2)
                return "G9307 分支数=" + branches + "，期望 字段数+2=" + (fs.Length + 2) + "（短路链结构已变）";
            if (rets != 3)
                return "G9307 ret=" + rets + "，期望 3（末字段直返 + true + false）";
            if (trueConst != 1 || falseConst != 1)
                return "G9307 ldc.i4.1=" + trueConst + " / ldc.i4.0=" + falseConst + "，期望各 1";

            MethodInfo prefix = typeof(G9307).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9307 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 3
                || pp[0].ParameterType != typeof(MaterialUniformBlockSlot)
                || pp[1].ParameterType != typeof(MaterialUniformBlockSlot)
                || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9307 Prefix 形参异常（要求 MaterialUniformBlockSlot __instance, MaterialUniformBlockSlot other, ref bool __result），实测 " + DescribeParams(pp);
            if (pp[0].Name != "__instance" || pp[1].Name != "other" || pp[2].Name != "__result")
                return "G9307 Prefix 形参名异常：须为 __instance / other / __result";

            if (st.GetProperty("G9307Fabricated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9307 负对照失守：编造属性 G9307Fabricated 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9307 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
