// ============================================================================
// G9304 · 模板状态哈希直折叠
//
// 补丁目标：Waylith.Rendering.StencilState::GetHashCode()

//     实例方法（this 占 arg0）· 0 形参 · 返回 int32 · CODE_SIZE=178B · 54 条指令 · 0 条件分支
//   逐指令结构（h 为栈上累加值，乘法常数与原版逐位一致）：

//     其后 7 个字段各一段同形：




//
// 目标成本：8 个字段各取一次比较器再各走一次接口分派 = 8 次 get_Default + 8 次虚调用，
//   而字段本体只是 bool / byte 底层枚举 / byte。
//
// 机制：Harmony Prefix 按同一算法、同一常数、同一字段序直接折叠出 32-bit 哈希并写 __result，随后跳过原体。
//   严格等价（逐位相同，不是近似）：
//   ① bool 叶子取 b ? 1 : 0（Boolean.GetHashCode 的定义）；
//   ② StencilCompare / StencilOp 当前底层为 byte（反射实读），Enum.GetHashCode 即底层值的 int 形；
//   ③ byte 叶子取原值；
//   ④ 字段序、乘法常数、累加次序与原版逐条一致 ⇒ 输出 32-bit 逐位相同。
//   ⇒ 既有字典桶分布不变，a.Equals(b) ⇒ a.GetHashCode() == b.GetHashCode() 契约不变，
//     运行前已建好的字典（存着原版算出的键哈希）也不会失配，Lazy 中途开启安全。
//
// 安全阀：Gate.CanUse 为假走原体；任何异常则 guardedFallbacks++、Gate.Block、原体照跑。
// 覆盖：只覆盖 GetHashCode() 本体。不碰 Equals、不改宿主字段、零分配、无状态、无缓存。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9304", "模板状态哈希直折叠", 1, HostGen.V17)]
    public static class G9304
    {
        public static ModuleState State;
        private const int Slot = 885;

        public const string ContractId = "G9304.Waylith.stencil-state-hash-fold.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.StencilState::GetHashCode（当前 178B / 54 条指令）。"
            + "原方法对 8 个字段各取一次 EqualityComparer<T>.Default 再各走一次接口分派。"
            + "怎么改：Harmony Prefix 按同一算法直接折叠并写 __result，随后跳过原体。"
            + "为什么等价：bool 取 b?1:0、两个枚举当前底层为 byte（哈希即底层值的 int 形）、byte 取原值，"
            + "字段序与乘法常数与原版逐位一致，输出 32-bit 逐位相同，字典桶分布不变。"
            + "安全网：Gate 关闭一律走原体；任何异常则记故障、Gate.Block，当前调用仍回落原生执行。";

        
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
                targetMethod = typeof(StencilState).GetMethod(
                    "GetHashCode",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                    null,
                    Type.EmptyTypes,
                    null);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9304", e);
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
            MethodInfo pre = typeof(G9304).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            try
            {
                harmony.Patch(m, prefix: new HarmonyMethod(pre));
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                if (State != null) Gate.Block(State, "G9304.安装/" + Gate.Desc(e));
            }
        }

        // 值类型实例方法：this 不占 __0，用 __instance（只读，按值传入）。
        [HarmonyPrefix]
        private static bool Prefix(StencilState __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int h = __instance.Enabled ? 1 : 0;
                h = Fold(h, (int)__instance.Compare);
                h = Fold(h, (int)__instance.PassOp);
                h = Fold(h, (int)__instance.FailOp);
                h = Fold(h, (int)__instance.DepthFailOp);
                h = Fold(h, __instance.Reference);
                h = Fold(h, __instance.CompareMask);
                h = Fold(h, __instance.WriteMask);
                __result = h;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9304.哈希折叠/" + Gate.Desc(e));
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static int Fold(int h, int leaf)
        {
            return unchecked(h * HashMul + leaf);
        }

        // ---------- IL 锚点工具（只在 Validate 用，不在热路径） ----------

        private struct Ins
        {
            public int Offset;
            public OpCode Op;
            public int Token;
            public int I4;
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
                    int i4 = 0;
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
                        if (oc.OperandType == OperandType.InlineI)
                            i4 = BitConverter.ToInt32(il, pos);
                        pos += size;
                    }
                    Ins ins;
                    ins.Offset = start;
                    ins.Op = oc;
                    ins.Token = token;
                    ins.I4 = i4;
                    insns.Add(ins);
                }
                return pos == il.Length; // 自校准：走完必须恰好等于 codeSize
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9304", e);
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
                try { mb = m.Module.ResolveMethod(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9304", e); continue; }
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
                try { f = m.Module.ResolveField(insns[i].Token); } catch (Exception e) { Probe.ReportException(Slot, "G9304", e); continue; }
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
                return "G9304 仅支持 RimWorld 1.7（宿主代际=" + Gate.HostGenerationName + "）";

            MethodInfo m = Resolve();
            if (m == null)
                return "G9304 目标方法缺失 Waylith.Rendering.StencilState.GetHashCode()";
            if (m.DeclaringType != typeof(StencilState))
                return "G9304 目标声明类型异常：" + m.DeclaringType;
            if (m.IsStatic)
                return "G9304 目标应为实例方法（this 不占 __0、Prefix 用 __instance），实测 IsStatic=true";
            if (m.ReturnType != typeof(int))
                return "G9304 目标返回类型不是 int32，实测 " + m.ReturnType.Name;
            ParameterInfo[] mp = m.GetParameters();
            if (mp.Length != 0)
                return "G9304 目标应为无参 GetHashCode()，实测形参 " + DescribeParams(mp);

            Type st = typeof(StencilState);
            if (!st.IsValueType)
                return "G9304 宿主 StencilState 必须是值类型（struct）";
            FieldInfo[] instFields = st.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (instFields.Length < 2)
                return "G9304 宿主实例字段数异常：" + instFields.Length;
            for (int i = 0; i < instFields.Length; i++)
            {
                if (!instFields[i].IsInitOnly)
                    return "G9304 宿主字段 " + instFields[i].Name + " 不再是 initonly（写入面已变）";
            }

            // 哈希等价的前提：枚举的 Enum.GetHashCode 等于其数值的 int 形（底层为 byte/sbyte/short/ushort/int/char 时成立）。
            // 若上游把底层改成 uint/long/ulong，该前提失效而结构锚点抓不到，故在此显式 fail-closed。
            Type uc = Enum.GetUnderlyingType(typeof(StencilCompare));
            if (uc != typeof(byte) && uc != typeof(sbyte) && uc != typeof(short) && uc != typeof(ushort) && uc != typeof(int))
                return "G9304 StencilCompare 底层类型=" + uc.Name + "，其哈希不再等于数值的 int 形，折叠公式不再等价";
            uc = Enum.GetUnderlyingType(typeof(StencilOp));
            if (uc != typeof(byte) && uc != typeof(sbyte) && uc != typeof(short) && uc != typeof(ushort) && uc != typeof(int))
                return "G9304 StencilOp 底层类型=" + uc.Name + "，其哈希不再等于数值的 int 形，折叠公式不再等价";

            List<Ins> insns;
            if (!TryWalk(m, out insns))
                return "G9304 GetHashCode IL 无法完整走完（解码失败或长度不闭合）";

            string fieldErr = CheckFieldReads(m, insns, instFields, 1);
            if (fieldErr != null) return "G9304 " + fieldErr;

            int cmpDefault = CountComparer(m, insns, "get_Default");
            if (cmpDefault != instFields.Length)
                return "G9304 比较器取用=" + cmpDefault + "，期望实例字段数=" + instFields.Length;

            int cmpHash = CountComparer(m, insns, "GetHashCode");
            if (cmpHash != instFields.Length)
                return "G9304 比较器 GetHashCode=" + cmpHash + "，期望实例字段数=" + instFields.Length;

            int mul = 0;
            int add = 0;
            int mulConst = 0;
            int rets = 0;
            int branches = 0;
            for (int i = 0; i < insns.Count; i++)
            {
                OpCode oc = insns[i].Op;
                if (oc == OpCodes.Mul) mul++;
                if (oc == OpCodes.Add) add++;
                if (oc == OpCodes.Ldc_I4 && insns[i].I4 == HashMul) mulConst++;
                if (oc == OpCodes.Ret) rets++;
                if (oc.FlowControl == FlowControl.Cond_Branch || oc.FlowControl == FlowControl.Branch) branches++;
            }
            if (mul != instFields.Length - 1)
                return "G9304 mul=" + mul + "，期望实例字段数-1=" + (instFields.Length - 1) + "（乘法链结构已变）";
            if (add != instFields.Length - 1)
                return "G9304 add=" + add + "，期望实例字段数-1=" + (instFields.Length - 1) + "（累加链结构已变）";
            if (mulConst != instFields.Length - 1)
                return "G9304 ldc.i4(" + HashMul + ")=" + mulConst + "，期望实例字段数-1=" + (instFields.Length - 1)
                     + "（哈希常数或字段数已变，本模块的折叠公式会与宿主不一致）";
            if (rets != 1)
                return "G9304 ret 指令=" + rets + "，期望 1";
            if (branches != 0)
                return "G9304 分支指令=" + branches + "，期望 0（原版无早退，出现分支说明结构已变）";

            MethodInfo prefix = typeof(G9304).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || prefix.ReturnType != typeof(bool))
                return "G9304 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 2
                || pp[0].ParameterType != typeof(StencilState)
                || pp[1].ParameterType != typeof(int).MakeByRefType())
                return "G9304 Prefix 形参异常（要求 StencilState __instance, ref int __result），实测 " + DescribeParams(pp);

            if (st.GetProperty("G9304Fabricated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G9304 负对照失守：编造属性 G9304Fabricated 竟然存在（判据空转）";
            return null;
        }

        public static string Report()
        {
            return "G9304 命中=" + hits + "｜回落=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0;
            guardedFallbacks = 0;
        }
    }
}
