// ============================================================================
// G9303 · 模板状态相等性直比
//
// 补丁目标：Waylith.Rendering.StencilState::Equals(Waylith.Rendering.StencilState)

//     实例方法（this 占 arg0）· 1 形参（名 other、类型 StencilState）· 返回 bool

//   逐指令结构：
//     call EqualityComparer<bool>::get_Default







//
// 目标成本：8 个字段各取一次比较器再各走一次接口分派 = 16 次虚调用，
//   而字段本体只是 bool / byte 底层枚举 / byte 的逐值比较。
//
// 机制：Harmony Prefix 直接逐字段 == 比较并写 __result，随后跳过原体。
//   严格等价（逐例同真值，不是近似）：
//   ① bool 用 ==：Boolean.Equals 即值相等；
//   ② StencilCompare / StencilOp 当前底层为 byte（反射实读），Enum.Equals 比的是底层值，== 等价；
//   ③ byte 同理；
//   ④ 短路顺序与原版一致（同字段序、首个不等即返回）。
//
// 安全阀：Gate.CanUse 为假走原体；任何异常则 guardedFallbacks++、Gate.Block、原体照跑。
// 覆盖：只覆盖 Equals(StencilState) 本体。不碰 GetHashCode、不碰 Equals(object)，
//   不改宿主字段、零分配、无状态、无缓存。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9303", "模板状态相等性直比", 1, HostGen.V17)]
    public static class G9303
    {
        public static ModuleState State;
        private const int Slot = 884;

        public const string ContractId = "G9303.Waylith.stencil-state-equals-direct.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.StencilState::Equals(StencilState)（当前 199B / 58 条指令）。"
            + "原方法对 8 个字段各取一次 EqualityComparer<T>.Default 再各走一次接口分派，共 16 次虚调用。"
            + "怎么改：Harmony Prefix 逐字段 == 比较并写 __result，随后跳过原体，短路顺序与原版一致。"
            + "为什么等价：bool 的 Equals 即值相等；两个枚举当前底层为 byte，Enum.Equals 比的是底层值；byte 同理。"
            + "安全网：Gate 关闭一律走原体；任何异常则记故障、Gate.Block，当前调用仍回落原生执行。";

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
                targetMethod = typeof(StencilState).GetMethod(
                    "Equals",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                    null,
                    new Type[] { typeof(StencilState) },
                    null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9303", e);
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

        // 安装形态：Core 见到 Install(Harmony) 就调用它，手动挂载唯一目标。
        public static void Install(Harmony harmony)
        {
            MethodInfo m = Resolve();
            if (harmony == null || m == null) return;
            MethodInfo pre = typeof(G9303).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            try
            {
                harmony.Patch(m, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                if (State != null) Gate.Block(State, "G9303.安装/" + Gate.Desc(e));
            }
        }

        // 值类型实例方法：this 不占 __0，用 __instance；形参名 other 必须与宿主逐字一致。
        [HarmonyPrefix]
        private static bool Prefix(StencilState __instance, StencilState other, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                __result = __instance.Enabled == other.Enabled
                        && __instance.Compare == other.Compare
                        && __instance.PassOp == other.PassOp
                        && __instance.FailOp == other.FailOp
                        && __instance.DepthFailOp == other.DepthFailOp
                        && __instance.Reference == other.Reference
                        && __instance.CompareMask == other.CompareMask
                        && __instance.WriteMask == other.WriteMask;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9303.相等直比/" + Gate.Desc(e));
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // ---------- IL 锚点工具（只在 Validate 用，不在热路径） ----------

        private struct Ins
        {
            public int Offset;
            public OpCode Op;
            public int Token;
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
            return d;
        }

        private static int OperandSize(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return 4;
            }
        }

        // 用运行时权威 OpCodes 表走完整段 IL；解析失败或未恰好落到末尾都返回 false（fail-closed）。
        private static bool TryWalk(MethodInfo m, out List<Ins> insns)
        {
            insns = new List<Ins>();
            try
            {
                MethodBody body = m.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return false;
                Dictionary<short, OpCode> table = OpcodeTable();
                int pos = 0;
                while (pos < il.Length)
                {
                    int start = pos;
                    short code = il[pos++];
                    if (code == 0xFE)
                    {
                        if (pos >= il.Length) return false;
                        code = (short)(0xFE00 | il[pos++]);
                    }
                    OpCode oc;
                    if (!table.TryGetValue(code, out oc)) return false;
                    int size = OperandSize(oc.OperandType);
                    int token = 0;
                    if (size < 0)
                    {
                        if (pos + 4 > il.Length) return false;
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4 * n > il.Length) return false;
                        pos += 4 + 4 * n;
                    }
                    else
                    {
                        if (pos + size > il.Length) return false;
                        if (oc.OperandType == OperandType.InlineMethod || oc.OperandType == OperandType.InlineField ||
                            oc.OperandType == OperandType.InlineTok)
                            token = BitConverter.ToInt32(il, pos);
                        pos += size;
                    }
                    Ins ins;
                    ins.Offset = start;
                    ins.Op = oc;
                    ins.Token = token;
                    insns.Add(ins);
                }
                return pos == il.Length; // 自校准：走完必须恰好等于 codeSize
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9303", e);
                return false;
            }
        }

        private static bool OwnerMatches(Type dt, string owner)
        {
            if (dt == null) return false;
            if (dt.Name == owner) return true;
            if (dt.IsGenericType && dt.GetGenericTypeDefinition().Name == owner) return true;
            return dt.FullName == owner;
        }

        // 按「解析后的声明类型 + 方法名」计数，绝不比裸 MetadataToken（跨表编号空间永不相等）。
        private static int CountComparer(MethodInfo m, List<Ins> insns, string member)
        {
            int n = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                Ins ins = insns[i];
                if (ins.Op != OpCodes.Call && ins.Op != OpCodes.Callvirt) continue;
                MethodBase mb;
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9303", e); continue; }
                if (mb == null || !OwnerMatches(mb.DeclaringType, "EqualityComparer`1")) continue;
                if (mb.Name != member) continue;
                n++;
            }
            return n;
        }

        // 逐字段读次数 + 读取顺序自校准：每个实例字段恰读 expectedPerField 次，首现顺序按元数据序递增。
        private static string CheckFieldReads(MethodInfo m, List<Ins> insns, FieldInfo[] fields, int expectedPerField)
        {
            Dictionary<int, int> seen = new Dictionary<int, int>();
            int prevFirstTok = 0;
            int total = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                if (insns[i].Op != OpCodes.Ldfld) continue;
                FieldInfo f;
                try { f = m.Module.ResolveField(insns[i].Token); } catch (Exception e) { Probe.ReportException(Slot, "G9303", e); continue; }
                if (f == null || f.DeclaringType != typeof(StencilState) || f.IsStatic) continue;
                total++;
                int tok = f.MetadataToken;
                int c;
                seen.TryGetValue(tok, out c);
                if (c == 0)
                {
                    if (tok <= prevFirstTok)
                        return "字段读取顺序与元数据声明序不一致（" + f.Name + "）";
                    prevFirstTok = tok;
                }
                seen[tok] = c + 1;
            }
            if (total != fields.Length * expectedPerField)
                return "字段读取总数=" + total + "，期望 实例字段数×" + expectedPerField + "=" + (fields.Length * expectedPerField);
            for (int i = 0; i < fields.Length; i++)
            {
                int c;
                seen.TryGetValue(fields[i].MetadataToken, out c);
                if (c != expectedPerField)
                    return "字段 " + fields[i].Name + " 被读 " + c + " 次，期望 " + expectedPerField;
            }
            return null;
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
                return "G9303 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGenerationName + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9303 目标方法缺失 Waylith.Rendering.StencilState.Equals(StencilState)";
            if (m.DeclaringType != typeof(StencilState))
                return "G9303 目标声明类型异常：" + m.DeclaringType;
            if (m.IsStatic)
                return "G9303 目标应为实例方法（this 不占 __0、Prefix 用 __instance），实测 IsStatic=true";
            if (m.ReturnType != typeof(bool))
                return "G9303 目标返回类型不是 bool，实测 " + m.ReturnType.Name;

            ParameterInfo[] mp = m.GetParameters();
            if (mp.Length != 1 || mp[0].ParameterType != typeof(StencilState))
                return "G9303 目标形参异常（要求 Equals(StencilState)），实测 " + DescribeParams(mp);
            if (mp[0].Name != "other")
                return "G9303 目标形参名=" + mp[0].Name + "，期望 other（Prefix 按名绑定）";

            Type st = typeof(StencilState);
            if (!st.IsValueType)
                return "G9303 宿主 StencilState 必须是值类型（struct）";
            FieldInfo[] instFields = st.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (instFields.Length < 2)
                return "G9303 宿主实例字段数异常：" + instFields.Length;
            for (int i = 0; i < instFields.Length; i++)
            {
                if (!instFields[i].IsInitOnly)
                    return "G9303 宿主字段 " + instFields[i].Name + " 不再是 initonly（写入面已变）";
            }

            List<Ins> insns;
            if (!TryWalk(m, out insns))
                return "G9303 Equals IL 无法完整走完（解码失败或长度不闭合）";

            string fieldErr = CheckFieldReads(m, insns, instFields, 2);
            if (fieldErr != null) return "G9303 " + fieldErr;

            int cmpDefault = CountComparer(m, insns, "get_Default");
            if (cmpDefault != instFields.Length)
                return "G9303 比较器取用=" + cmpDefault + "，期望实例字段数=" + instFields.Length;

            int cmpEquals = CountComparer(m, insns, "Equals");
            if (cmpEquals != instFields.Length)
                return "G9303 比较器 Equals=" + cmpEquals + "，期望实例字段数=" + instFields.Length;

            int cond = 0;
            int rets = 0;
            int zeroConst = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                OpCode oc = insns[i].Op;
                if (oc.FlowControl == FlowControl.Cond_Branch || oc.FlowControl == FlowControl.Branch) cond++;
                if (oc == OpCodes.Ret) rets++;
                if (oc == OpCodes.Ldc_I4_0) zeroConst++;
            }
            if (cond != instFields.Length - 1)
                return "G9303 条件分支=" + cond + "，期望实例字段数-1=" + (instFields.Length - 1) + "（短路链结构已变）";
            if (rets != 2)
                return "G9303 ret 指令=" + rets + "，期望 2（末尾 return false 收尾）";
            if (zeroConst != 1)
                return "G9303 ldc.i4.0=" + zeroConst + "，期望 1（末尾 return false）";

            MethodInfo prefix = typeof(G9303).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9303 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 3
                || pp[0].ParameterType != typeof(StencilState)
                || pp[1].ParameterType != typeof(StencilState)
                || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "G9303 Prefix 形参异常（要求 StencilState __instance, StencilState other, ref bool __result），实测 " + DescribeParams(pp);
            if (pp[1].Name != "other")
                return "G9303 Prefix 形参名=" + pp[1].Name + "，宿主形参名=other（Harmony 按名绑定，名不符即静默不挂）";

            if (st.GetProperty("G9303Fabricated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9303 负对照失守：编造属性 G9303Fabricated 竟然存在（判据空转）";
            return null;
        }

        public static string Report()
        {
            return "G9303 命中=" + hits + "｜回落=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
        }
    }
}
