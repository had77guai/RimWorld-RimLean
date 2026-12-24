using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;


//
// 为什么需要它：工程规范要求「自写 IL 解码器必须自证」，而每个新模块的 Validate()
//   都能打印它在 1.7 方法体上的匹配数。Core.cs 的 Passive()/ObservationPostfix() 与
//   G240.TryDecode 都不对外暴露可复用的解码入口，故本类自建一份**已自证**的实现。
//


//   负对照应精确为 0：命中数为 0 即符合预期。
//
// ⚠ 以下易错情形在此对应：


//   分母陷阱      ⇒ 任何 Count 调用都返回 -1 表示「方法体不可读」，绝不静默返回 0。
using Verse;

namespace RimLean
{
    internal static class S062IlScan
    {
        internal sealed class Ins
        {
            public int Offset;
            public OpCode Op;
            public object Operand;
        }

        // ── OpCode 表 ────────────────────────────────────────────────────────
        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();
        private static readonly int[] StepTable = BuildStep();

        internal static int OpcodeTableEntries { get { return OpByValue.Count; } }

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;   // 跳转表 4*N 由 TryDecode 另计
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;   // ★ 防 Int16 符号扩展
                if (!d.ContainsKey(v)) d.Add(v, oc);
            }
            return d;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (KeyValuePair<int, OpCode> kv in OpByValue)
            {
                OpCode oc = kv.Value;
                int idx = (oc.Size == 2) ? 256 + (kv.Key & 0xFF) : (kv.Key & 0xFF);
                if (t[idx] == 0) t[idx] = StepOf(oc);
            }
            // 四条已知易错项显式复核
            t[0x1F] = 2; t[0x20] = 5; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        // ── 解码 ──────────────────────────────────────────────────────────────
        internal static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch { err = "GetMethodBody 抛异常"; return false; }
            byte[] il = null;
            try { il = body == null ? null : body.GetILAsByteArray(); }
            catch { err = "GetILAsByteArray 抛异常"; return false; }
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }

            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = 0xFE00 | il[i + 1];
                }
                else key = il[i];

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + key.ToString("X") + " @" + start; return false; }
                int idx = (oc.Size == 2) ? 256 + (il[start + 1] & 0xFF) : (il[start] & 0xFF);
                int len = StepTable[idx];
                if (len <= 0) { err = "步长表未覆盖 0x" + key.ToString("X") + " @" + start; return false; }

                
                // 步长表只给了 1+4，**必须在这里补上 4*N**，否则指令流会在
                // 跳转表中间错位，该方法之后的一切计数与调用点判定全部作废。
                // （静默出错的典型形态：缺这一行时指令计数会与正确值不同，
                //   而 CountCall/CountOp 仍可能返回非 0、正对照仍可能通过。）
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = start + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 > il.Length) { err = "switch 操作数被截断 @" + start; return false; }
                    int nCases = BitConverter.ToInt32(il, at);
                    len += 4 * nCases;
                    if (len < 0 || start + len > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                }

                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.Offset = start; ci.Op = oc;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod: ci.Operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineField: ci.Operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineType: ci.Operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineString: ci.Operand = mod.ResolveString(BitConverter.ToInt32(il, opnd)); break;
                        case OperandType.InlineTok: ci.Operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); break;
                    }
                }
                catch (Exception e) { err = "操作数解析失败 @" + start + " " + e.GetType().Name; return false; }

                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        // ── 计数（返回 -1 = 方法体不可读，⛔ 绝不静默返回 0）────────────────────
        /// <summary>数方法体内「调用了 名字@声明类型」的条数。declType 传 null 表示不限声明类型。</summary>
        internal static int CountCall(MethodBase mb, string calleeName, string declTypeName)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase g = ins[i].Operand as MethodBase;
                if (g == null || g.Name != calleeName) continue;
                if (declTypeName != null && !TypeIs(g.DeclaringType, declTypeName)) continue;
                n++;
            }
            return n;
        }

        
        internal static int CountField(MethodBase mb, string fieldName, string declTypeName)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                FieldInfo g = ins[i].Operand as FieldInfo;
                if (g == null || g.Name != fieldName) continue;
                if (declTypeName != null && !TypeIs(g.DeclaringType, declTypeName)) continue;
                n++;
            }
            return n;
        }

        
        internal static int CountOp(MethodBase mb, string opName)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++) if (ins[i].Op.Name == opName) n++;
            return n;
        }

        
        internal static int CountLdstr(MethodBase mb, string literal)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "ldstr") continue;
                string s = ins[i].Operand as string;
                if (s != null && s == literal) n++;
            }
            return n;
        }

        internal static int CountInstructions(MethodBase mb)
        {
            List<Ins> ins; string err;
            if (!TryDecode(mb, out ins, out err)) return -1;
            return ins.Count;
        }

        internal static int CodeSize(MethodBase mb)
        {
            try { MethodBody b = mb == null ? null : mb.GetMethodBody(); return b == null ? -1 : b.GetILAsByteArray().Length; }
            catch { return -1; }
        }

        /// <summary>声明类型名匹配：容忍 ``Dictionary`2`` 这类反引号泛型名。</summary>
        internal static bool TypeIs(Type dt, string want)
        {
            if (dt == null) return false;
            if (dt.Name == want) return true;
            return dt.Name.StartsWith(want + "`", StringComparison.Ordinal);
        }
    }
}
