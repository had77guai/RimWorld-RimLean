using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;


//
// ⚠⚠ 为什么**必须**另建本类，而不是直接用 S062IlScan：




//   解码失败时方法体不可读，依赖计数校验的模块将不会被安装。

//
// ── 与三类已知易错情形的对应处理 ──────────────────────────────────────────────────

//   #2    指令边界 ⇒ 步长按 OperandType+Size 计算；**InlineSwitch 单独按 4+4N 处理**；

//   分母陷阱      ⇒ 任何计数失败一律返回 -1（方法体不可读），**绝不静默返回 0**。
//

//   正对照  GenText::ToCommaList(3 参) 内 StringBuilder::Append = 1（非零，说明解码生效）
//   负对照  两条刻意编造的成员，命中数精确为 0


namespace RimLean
{
    internal static class S065IlScan
    {
        internal sealed class Ins
        {
            public int Offset;
            public OpCode Op;
            public object Operand;
            public override string ToString()
            {
                return "IL_" + Offset.ToString("x4") + " " + Op.Name +
                       (Operand == null ? "" : " " + Operand);
            }
        }

        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();
        private static readonly Dictionary<int, int> StepByValue = BuildStep();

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
                // ★ InlineSwitch **不是**定长 4：它是 4 + 4*N（N=分支数），必须由调用处按 N 单独推进。
                //   这里返回 -1 表示「变长，调用处自行处理」，绝不能按 4 走。
                case OperandType.InlineSwitch: return -1;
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
                int v = ((ushort)oc.Value) & 0xFFFF;          // ★ 防 Int16 符号扩展
                if (!d.ContainsKey(v)) d.Add(v, oc);
            }
            return d;
        }

        private static Dictionary<int, int> BuildStep()
        {
            Dictionary<int, int> t = new Dictionary<int, int>();
            foreach (KeyValuePair<int, OpCode> kv in OpByValue)
            {
                int st = StepOf(kv.Value);
                if (st < 0) continue;                       // 变长项不在表里
                if (!t.ContainsKey(kv.Key)) t.Add(kv.Key, st);
            }
            // 已知易错项显式复核：四条步长逐项钉死
            t[0x1F] = 2;   
            t[0x20] = 5;   
            t[0x22] = 5;   
            t[0x23] = 9;   
            return t;
        }

        internal static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            int end;
            result = Decode(mb, out err, out end);
            return result != null;
        }

        internal static List<Ins> Decode(MethodBase mb, out string err, out int endOffset)
        {
            err = null; endOffset = 0;
            if (mb == null) { err = "mb=null"; return null; }
            MethodBody body;
            try { body = mb.GetMethodBody(); }
            catch { err = "GetMethodBody-threw"; return null; }
            byte[] il;
            try { il = body == null ? null : body.GetILAsByteArray(); }
            catch { err = "GetILAsByteArray-threw"; return null; }
            if (il == null || il.Length == 0) { err = "empty-il"; return null; }

            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            Module mod = mb.Module;

            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int code = il[i];
                if (code == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "fe-prefix-truncated"; return null; }
                    code = 0xFE00 | il[i + 1]; i += 2;
                }
                else i += 1;
                OpCode oc;
                if (!OpByValue.TryGetValue(code, out oc)) { err = "unknown-op:0x" + code.ToString("x"); return null; }

                object operand = null;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineNone: break;
                        case OperandType.ShortInlineI: operand = (int)(sbyte)il[i]; i += 1; break;
                        case OperandType.InlineI: operand = BitConverter.ToInt32(il, i); i += 4; break;
                        case OperandType.InlineI8: operand = BitConverter.ToInt64(il, i); i += 8; break;
                        case OperandType.ShortInlineR: operand = BitConverter.ToSingle(il, i); i += 4; break;
                        case OperandType.InlineR: operand = BitConverter.ToDouble(il, i); i += 8; break;
                        case OperandType.ShortInlineVar: operand = (int)il[i]; i += 1; break;
                        case OperandType.InlineVar: operand = (int)BitConverter.ToUInt16(il, i); i += 2; break;
                        case OperandType.ShortInlineBrTarget: { int d = (sbyte)il[i]; i += 1; operand = "IL_" + (i + d).ToString("x4"); break; }
                        case OperandType.InlineBrTarget: { int d = BitConverter.ToInt32(il, i); i += 4; operand = "IL_" + (i + d).ToString("x4"); break; }
                        // ★ 变长操作数：4 字节 N + N×4 字节跳转目标
                        case OperandType.InlineSwitch:
                            {
                                int n = BitConverter.ToInt32(il, i); i += 4;
                                if (n < 0 || 4L * n > (long)(il.Length - i)) { err = "switch-overflow"; return null; }
                                int baseAddr = i + (int)(4L * n);
                                var tg = new int[n];
                                for (int k = 0; k < n; k++) { tg[k] = baseAddr + BitConverter.ToInt32(il, i); i += 4; }
                                operand = "switch[" + n + "]";
                                break;
                            }
                        case OperandType.InlineString:
                            {
                                int tok = BitConverter.ToInt32(il, i); i += 4;
                                try { operand = "\"" + mod.ResolveString(tok) + "\""; } catch { operand = "<str>"; }
                                break;
                            }
                        case OperandType.InlineType:
                            {
                                int tok = BitConverter.ToInt32(il, i); i += 4;
                                try { operand = mod.ResolveType(tok, ta, ma).FullName; } catch { operand = "<type>"; }
                                break;
                            }
                        case OperandType.InlineMethod:
                            {
                                int tok = BitConverter.ToInt32(il, i); i += 4;
                                try
                                {
                                    MethodBase m2 = mod.ResolveMethod(tok, ta, ma);
                                    operand = (m2.DeclaringType == null ? "?" : m2.DeclaringType.FullName) + "::" + m2.Name;
                                }
                                catch { operand = "<method>"; }
                                break;
                            }
                        case OperandType.InlineField:
                            {
                                int tok = BitConverter.ToInt32(il, i); i += 4;
                                try
                                {
                                    FieldInfo fi = mod.ResolveField(tok, ta, ma);
                                    operand = (fi.DeclaringType == null ? "?" : fi.DeclaringType.FullName) + "::" + fi.Name;
                                }
                                catch { operand = "<field>"; }
                                break;
                            }
                        case OperandType.InlineTok:
                            {
                                int tok = BitConverter.ToInt32(il, i); i += 4;
                                try { MemberInfo mem = mod.ResolveMember(tok, ta, ma); operand = mem.DeclaringType.Name + "::" + mem.Name; }
                                catch { operand = "<tok>"; }
                                break;
                            }
                        case OperandType.InlineSig: i += 4; break;
                    }
                }
                catch { err = "operand-read-failed"; return null; }

                list.Add(new Ins { Offset = start, Op = oc, Operand = operand });
                if (list.Count > 400000) { err = "runaway"; return null; }
            }
            endOffset = i;
            return list;
        }

        
        internal static int CountCall(MethodBase mb, string calleeName, string declTypeName)
        {
            string err; int end;
            List<Ins> ins = Decode(mb, out err, out end);
            if (ins == null) return -1;
            int n = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                string nm = ins[k].Op.Name;
                if (nm != "call" && nm != "callvirt" && nm != "newobj" && nm != "ldftn") continue;
                string s = ins[k].Operand as string; if (s == null) continue;
                if (!s.EndsWith("::" + calleeName)) continue;
                if (declTypeName != "*" && !s.StartsWith(declTypeName + "::")) continue;
                n++;
            }
            return n;
        }

        internal static int CountOp(MethodBase mb, string opName)
        {
            string err; int end;
            List<Ins> ins = Decode(mb, out err, out end);
            if (ins == null) return -1;
            int n = 0;
            for (int k = 0; k < ins.Count; k++) if (ins[k].Op.Name == opName) n++;
            return n;
        }

        /// <summary>跨程序集安全的字段计数：比「声明类型 FullName + 字段名」，**绝不**用 MetadataToken 相等。</summary>
        internal static int CountField(MethodBase mb, string fieldName, string declTypeName)
        {
            string err; int end;
            List<Ins> ins = Decode(mb, out err, out end);
            if (ins == null) return -1;
            int n = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                string nm = ins[k].Op.Name;
                if (nm != "ldsfld" && nm != "ldfld" && nm != "stsfld" && nm != "stfld") continue;
                string s = ins[k].Operand as string; if (s == null) continue;
                if (!s.EndsWith("::" + fieldName)) continue;
                if (declTypeName != "*" && !s.StartsWith(declTypeName + "::")) continue;
                n++;
            }
            return n;
        }

        internal static int CountInstructions(MethodBase mb)
        {
            string err; int end;
            List<Ins> ins = Decode(mb, out err, out end);
            return ins == null ? -1 : ins.Count;
        }
    }
}
