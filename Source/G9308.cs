// ============================================================================

//

//       （实例方法 · 无参 · 返回 int）


//   逐指令结构（乘法系数与原版逐位一致，全部 int32 回绕）：
//     call EqualityComparer<Type>::get_Default










//   即 h = (((H(Type) * C + H(PropertyId)) * C + H(Size)) * C + H(Members)) * C + H(Arrays)
//
// 这部分成本：5 次接口 get_Default + 5 次接口 GetHashCode 派发（Type 一次 + 四字段各一次）。
// 机制：Harmony Prefix 按同一算法、同一字段序、同一系数序列逐位复刻哈希码并写 __result，随后跳过原体。
//   ① sealed record ⇒ EqualityContract 恒为 typeof(MaterialUniformBlockSlot)，
//      故 H(Type) 直接取 typeof(MaterialUniformBlockSlot).GetHashCode()
//      （ObjectEqualityComparer<Type>.GetHashCode 即 obj.GetHashCode()，非 null 时逐位相同）；
//   ② EqualityComparer<int>.Default.GetHashCode(v) 即 v；
//   ③ EqualityComparer<T[]>.Default 对数组是 ObjectEqualityComparer，GetHashCode 即
//      obj == null ? 0 : obj.GetHashCode()（数组对象身份哈希，非内容哈希）⇒ 原样保留。
// 严格等价：返回值逐位相同、契约不变、字典桶分布不变；无 float/double；纯栈只读、并发安全。
// 安全阀：Gate 关闭走原体；任何异常 guardedFallbacks++、Gate.Block、原体照跑。
// 覆盖：只覆盖 GetHashCode() 本体；不碰 Equals（另有 G9307）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9308", "材质块槽哈希展开直算", 1, HostGen.V17)]
    public static class G9308
    {
        public static ModuleState State;
        private const int Slot = 681;

        public const string ContractId = "G9308.Waylith.material-uniform-block-slot-gethashcode.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.MaterialUniformBlockSlot::GetHashCode@0x06000992"
            + "（实测 109B / 33 条指令 / 11 次调用）。原方法对 EqualityContract 与 4 个字段各取一次比较器再各走一次接口 GetHashCode，"
            + "按 h = (((H(Type) * C + H(PropertyId)) * C + H(Size)) * C + H(Members)) * C + H(Arrays) 累积（乘法常数与原版逐位一致）。"
            + "怎么改：Harmony Prefix 按同一字段序与同一系数序列展开直算并写 __result，随后跳过原体。"
            + "为什么等价：sealed ⇒ EqualityContract 恒为 typeof(MaterialUniformBlockSlot)，其类型哈希可直取；"
            + "int 的 H 即自身；数组的 H 即对象身份哈希（null 取 0），与原 ObjectEqualityComparer 逐位一致；"
            + "算术全在 unchecked 下与 int32 回绕一致 ⇒ 哈希码逐位相同、桶分布不变。"
            + "安全网：Gate 关闭一律走原体；任何异常则记故障、Gate.Block，当前调用仍回落原生执行。"
            + "覆盖：只覆盖 GetHashCode，不碰 Equals。";

        private const int HashMul = -1521134295;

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
                    "GetHashCode",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                    null,
                    Type.EmptyTypes,
                    null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9308", e);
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
            MethodInfo pre = typeof(G9308).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            try
            {
                harmony.Patch(m, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9308.安装/" + Gate.Desc(e));
            }
        }

        // 引用类型实例方法：this 用 __instance（this 不占 __0）。
        [HarmonyPrefix]
        private static bool Prefix(MaterialUniformBlockSlot __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance is null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                unchecked
                {
                    int h = typeof(MaterialUniformBlockSlot).GetHashCode();
                    h = h * HashMul;
                    h = h + __instance.PropertyId;
                    h = h * HashMul;
                    h = h + __instance.Size;
                    MaterialUniformSlot[] members = __instance.Members;
                    h = h * HashMul;
                    h = h + (members == null ? 0 : members.GetHashCode());
                    MaterialBlockArraySlot[] arrays = __instance.Arrays;
                    h = h * HashMul;
                    h = h + (arrays == null ? 0 : arrays.GetHashCode());
                    __result = h;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9308.哈希直算/" + Gate.Desc(e));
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
            catch (Exception e) { Probe.ReportException(Slot, "G9308", e); return null; }
        }

        private static FieldInfo ResolveField(MethodInfo host, int token)
        {
            if (token == 0) return null;
            try { return host.Module.ResolveField(token); }
            catch (Exception e) { Probe.ReportException(Slot, "G9308", e); return null; }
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
            if (p == null) return "G9308 属性缺失：" + name;
            if (p.PropertyType != expected)
                return "G9308 属性类型异常：" + name + " 实测 " + p.PropertyType.Name + "，要求 " + expected.Name;
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9308 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        private static string CheckArrayProperty(string name, string elementName)
        {
            PropertyInfo p = typeof(MaterialUniformBlockSlot).GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null) return "G9308 属性缺失：" + name;
            Type t = p.PropertyType;
            Type el = t.IsArray ? t.GetElementType() : null;
            if (el == null || el.Name != elementName)
                return "G9308 属性类型异常：" + name + " 实测 " + t.Name + "，要求 " + elementName + "[]";
            MethodInfo g = p.GetGetMethod(false);
            if (g == null || g.IsStatic)
                return "G9308 属性极性异常：" + name + " 的 getter 应为实例方法";
            return null;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9308 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGenerationName + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9308 目标方法缺失 Waylith.Rendering.MaterialUniformBlockSlot.GetHashCode()";
            if (m.DeclaringType != typeof(MaterialUniformBlockSlot))
                return "G9308 目标声明类型异常：" + m.DeclaringType;
            if (m.DeclaringType.Assembly.GetName().Name != "Waylith")
                return "G9308 目标不在 Waylith 程序集：" + m.DeclaringType.Assembly.GetName().Name;
            if (m.IsStatic)
                return "G9308 目标应为实例方法（this 不占 __0、Prefix 用 __instance），实测 IsStatic=true";
            if (m.ReturnType != typeof(int))
                return "G9308 目标返回类型不是 int，实测 " + m.ReturnType.Name;
            if (m.GetParameters().Length != 0)
                return "G9308 目标签名异常：GetHashCode() 应无参";

            Type st = typeof(MaterialUniformBlockSlot);
            if (!st.IsClass || !st.IsSealed)
                return "G9308 宿主形态已变：必须是 sealed class（sealed 是 EqualityContract 折叠的前提）";

            FieldInfo[] fs = st.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fs.Length != 4)
                return "G9308 实例字段数=" + fs.Length + "，期望 4（哈希面已变，Prefix 会漏算字段）";

            string propErr = CheckProperty("PropertyId", typeof(int))
                          ?? CheckProperty("Size", typeof(int))
                          ?? CheckArrayProperty("Members", "MaterialUniformSlot")
                          ?? CheckArrayProperty("Arrays", "MaterialBlockArraySlot");
            if (propErr != null) return propErr;

            List<Ins> insns;
            if (!TryWalk(m, out insns))
                return "G9308 GetHashCode IL 无法完整走完（解码失败或长度不闭合）";

            // ── 自校准锚点：期望值全部由当前方法体与字段数推导，不写死历史计数 ──
            Dictionary<int, int> reads = new Dictionary<int, int>();
            int prevFirstTok = 0;
            string orderErr = null;
            int getDefault = 0;
            int cmpHash = 0;
            int contract = 0;
            int branches = 0;
            int rets = 0;
            int muls = 0;
            int adds = 0;
            int hashConst = 0;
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
                    else if (mi.Name == "GetHashCode" && tn.StartsWith("EqualityComparer", StringComparison.Ordinal)) cmpHash++;
                    else if (mi.Name == "get_EqualityContract") contract++;
                }
                if (oc.FlowControl == FlowControl.Cond_Branch || oc.FlowControl == FlowControl.Branch) branches++;
                if (oc == OpCodes.Ret) rets++;
                if (oc == OpCodes.Mul) muls++;
                if (oc == OpCodes.Add) adds++;
                if (oc == OpCodes.Ldc_I4 && insns[i].Operand == HashMul) hashConst++;
            }
            if (orderErr != null) return "G9308 " + orderErr;
            for (int i = 0; i < fs.Length; i++)
            {
                int c;
                reads.TryGetValue(fs[i].MetadataToken, out c);
                if (c != 1)
                    return "G9308 字段 " + fs[i].Name + " 在 IL 内被读 " + c + " 次，期望 1";
            }
            if (getDefault != fs.Length + 1)
                return "G9308 比较器 get_Default=" + getDefault + "，期望 字段数+1=" + (fs.Length + 1) + "（Type 一次 + 四字段各一次）";
            if (cmpHash != fs.Length + 1)
                return "G9308 比较器 GetHashCode=" + cmpHash + "，期望 字段数+1=" + (fs.Length + 1);
            if (contract != 1)
                return "G9308 get_EqualityContract=" + contract + "，期望 1（sealed 折叠的前提）";
            if (muls != fs.Length)
                return "G9308 mul=" + muls + "，期望 字段数=" + fs.Length + "（末字段只加不再乘）";
            if (adds != fs.Length)
                return "G9308 add=" + adds + "，期望 字段数=" + fs.Length;
            if (hashConst != fs.Length)
                return "G9308 乘法常数（与原版逐位一致）出现 " + hashConst + " 次，期望 字段数=" + fs.Length;
            if (branches != 0)
                return "G9308 分支数=" + branches + "，期望 0（哈希体应无分支）";
            if (rets != 1)
                return "G9308 ret=" + rets + "，期望 1";

            MethodInfo prefix = typeof(G9308).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9308 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 2
                || pp[0].ParameterType != typeof(MaterialUniformBlockSlot)
                || pp[1].ParameterType != typeof(int).MakeByRefType())
                return "G9308 Prefix 形参异常（要求 MaterialUniformBlockSlot __instance, ref int __result），实测 " + DescribeParams(pp);
            if (pp[0].Name != "__instance" || pp[1].Name != "__result")
                return "G9308 Prefix 形参名异常：须为 __instance / __result";

            if (st.GetProperty("G9308Fabricated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9308 负对照失守：编造属性 G9308Fabricated 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9308 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
