// ============================================================================


// ----------------------------------------------------------------------------




//   成功路径（本模块一条不动）：






//   异常路径（本模块唯一改写点）：




//   ⇒ 错误串 = "Exception reading " + name + " as XML: " + ex.ToString()
// ----------------------------------------------------------------------------
// 等价性边界：只把异常分支里插值处理器的 6 次成员调用换成

//   拼接结果逐字相同（null 入参在处理器与原版 Concat 里都按空串处理，且两者都不做
//   区域性格式化）；成功路径的装载序、双 Dispose、xmlDoc=null、Log.Warning 调用一条不动。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9209", "XML 资产构造失败时的错误串改用单次拼接", 2, HostGen.V17)]
    public static class G9209
    {
        public static ModuleState State;

        public const string ContractId = "G9209.S1P102.loadable-xml-asset-ctor-error-string.v1";

        public const string ContractDescription =
            "改什么：Verse.LoadableXmlAsset::.ctor(string,string) 的异常分支用插值字符串处理器" +
            "（DefaultInterpolatedStringHandler::.ctor + 2×AppendLiteral + 2×AppendFormatted + ToStringAndClear）" +
            "构造 \"Exception reading {name} as XML: {ex}\"。\n" +
            "怎么改：Transpiler 只把这 6 条处理器成员调用换成 ldstr/ldarg/ldstr/ldloc + ToString + " +
            "String::Concat(string,string,string,string)，Log.Warning 调用原样保留，其余指令一条不动。\n" +
            "严格等价：拼接结果逐字相同（null 入参两边都按空串处理，均不做区域性格式化）；" +
            "成功路径的 StringReader→XmlReader.Create→XmlDocument.Load→双 Dispose 序、xmlDoc=null 全部不动。\n" +
            "安全阀：目标或替换点解析不到、处理器成员计数不为 1/2/2/1、任何异常 ⇒ 原样交还指令流并 Gate.Block。";

        private static ConstructorInfo targetMethod;
        private static bool resolved;

        private static long rewrites;
        private static long blocked;
        private static long fallbacks;
        // ★ RimLean 特敏探针（示例·纯Transpiler型）：仅安装期 Transpiler 把插值处理器调用换成 String.Concat 指令，无模块自身每调用回调 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;
        private static OpCode[] oneByteOps, twoByteOps;

        public static void Bind(ModuleState s) { State = s; }

        public static void Clear() { rewrites = 0; blocked = 0; fallbacks = 0; }

        public static string Diagnostics() { return Report(); }

        // ── 目标解析 ─────────────────────────────────────────────────────────
        private static ConstructorInfo ResolveTarget()
        {
            if (resolved) return targetMethod;
            try { targetMethod = AccessTools.Constructor(typeof(LoadableXmlAsset), new Type[] { typeof(string), typeof(string) }); }
            catch (Exception) { targetMethod = null; }
            resolved = true;
            return targetMethod;
        }

        public static MethodBase[] Targets()
        {
            ConstructorInfo m = ResolveTarget();
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // ── 安装（显式 Install，由 Core 调用）──────────────────────────────────
        public static void Install(Harmony harmony)
        {
            try
            {
                ConstructorInfo target = ResolveTarget();
                MethodInfo tr = typeof(G9209).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (harmony == null || target == null || tr == null)
                {
                    fallbacks++;
                    return;
                }
                harmony.Patch(target, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9209安装失败/" + Gate.Desc(e));
            }
        }

        // ── 转译：只重写异常分支的错误串构造 ──────────────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 快照纪律：先 IL.Copy 留未改快照，再对副本改写；任一失败路径只返回快照，绝不返回半改写副本。
            List<CodeInstruction> snapshot;
            List<CodeInstruction> body;
            try
            {
                snapshot = IL.Copy(instructions);
                body = IL.Copy(snapshot);
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9209 改写异常/" + Gate.Desc(e));
                return instructions;
            }
            if (snapshot == null || body == null)
            {
                fallbacks++;
                return snapshot ?? instructions;
            }
            if (State != null && State.Blocked) return snapshot;
            try
            {
                MethodInfo concat = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string), typeof(string), typeof(string) });
                MethodInfo toStr = AccessTools.Method(typeof(Exception), "ToString", Type.EmptyTypes);
                if (concat == null || toStr == null)
                {
                    fallbacks++;
                    Gate.Block(State, "G9209 Concat/ToString 解析失败");
                    return snapshot;
                }

                // 先数后改：错误串构造点必须恰好 1 处，绝不改一半。
                int at = -1, n = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IsMember(body[i], OpCodes.Call, "DefaultInterpolatedStringHandler", ".ctor"))
                    {
                        n++;
                        at = i;
                    }
                }
                if (n != 1 || at < 0)
                {
                    blocked++;
                    Gate.Block(State, "G9209 错误串构造点=" + n);
                    return snapshot;
                }

                
                
                
                
                
                
                //   [at+15] call Log::Warning
                if (at < 3 || at + 15 >= body.Count)
                {
                    blocked++;
                    Gate.Block(State, "G9209 错误串块越界");
                    return snapshot;
                }
                object local = body[at - 3].operand;
                bool shapeOk = IsLocalAddr(body[at - 3], local)
                    && IsInt(body[at - 2]) && IsInt(body[at - 1])
                    && IsLocalAddr(body[at + 1], local)
                    && body[at + 2].opcode == OpCodes.Ldstr
                    && IsMember(body[at + 3], OpCodes.Call, "DefaultInterpolatedStringHandler", "AppendLiteral")
                    && IsLocalAddr(body[at + 4], local)
                    && IsArgLoad(body[at + 5])
                    && IsMember(body[at + 6], OpCodes.Call, "DefaultInterpolatedStringHandler", "AppendFormatted")
                    && IsLocalAddr(body[at + 7], local)
                    && body[at + 8].opcode == OpCodes.Ldstr
                    && IsMember(body[at + 9], OpCodes.Call, "DefaultInterpolatedStringHandler", "AppendLiteral")
                    && IsLocalAddr(body[at + 10], local)
                    && IsLocalLoad(body[at + 11])
                    && IsMember(body[at + 12], OpCodes.Call, "DefaultInterpolatedStringHandler", "AppendFormatted")
                    && IsLocalAddr(body[at + 13], local)
                    && IsMember(body[at + 14], OpCodes.Call, "DefaultInterpolatedStringHandler", "ToStringAndClear")
                    && IsMember(body[at + 15], OpCodes.Call, "Log", "Warning");
                if (!shapeOk)
                {
                    blocked++;
                    Gate.Block(State, "G9209 错误串块结构与预期不符");
                    return snapshot;
                }

                
                // ⚠ 注意：只替换 at-3..at+14 共 18 条；at+15（Log::Warning）必须原样保留（早先的 RemoveRange(…, 19) 会把告警一起删掉）。
                
                CodeInstruction litA = new CodeInstruction(OpCodes.Ldstr, body[at + 2].operand);
                for (int k = at - 3; k <= at + 14; k++) IL.MoveMeta(body[k], litA);
                CodeInstruction argName = new CodeInstruction(body[at + 5].opcode, body[at + 5].operand);
                CodeInstruction litB = new CodeInstruction(OpCodes.Ldstr, body[at + 8].operand);
                CodeInstruction exLocal = new CodeInstruction(body[at + 11].opcode, body[at + 11].operand);

                body.RemoveRange(at - 3, 18);
                body.InsertRange(at - 3, new CodeInstruction[] {
                    litA, argName, litB, exLocal,
                    new CodeInstruction(OpCodes.Callvirt, toStr),
                    new CodeInstruction(OpCodes.Call, concat) });
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9209 改写异常/" + Gate.Desc(e));
                return snapshot;
            }
        }

        // 成员判据：opcode 精确 + 声明类型名 + 方法名（不比较 token，跨程序集恒不相等）。
        private static bool IsMember(CodeInstruction c, OpCode op, string typeName, string name)
        {
            if (c == null || c.opcode != op) return false;
            MethodBase mb = c.operand as MethodBase;
            if (mb == null || mb.Name != name || mb.DeclaringType == null) return false;
            return mb.DeclaringType.Name == typeName;
        }

        private static bool IsLocalAddr(CodeInstruction c, object local)
        {
            if (c == null || (c.opcode != OpCodes.Ldloca_S && c.opcode != OpCodes.Ldloca)) return false;
            return Equals(c.operand, local);
        }

        private static bool IsLocalLoad(CodeInstruction c)
        {
            return c != null && (c.opcode == OpCodes.Ldloc_0 || c.opcode == OpCodes.Ldloc_1
                || c.opcode == OpCodes.Ldloc_2 || c.opcode == OpCodes.Ldloc_3
                || c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc);
        }

        private static bool IsArgLoad(CodeInstruction c)
        {
            return c != null && (c.opcode == OpCodes.Ldarg_0 || c.opcode == OpCodes.Ldarg_1
                || c.opcode == OpCodes.Ldarg_2 || c.opcode == OpCodes.Ldarg_3
                || c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarg);
        }

        private static bool IsInt(CodeInstruction c)
        {
            if (c == null) return false;
            return c.opcode == OpCodes.Ldc_I4 || c.opcode == OpCodes.Ldc_I4_S || c.opcode == OpCodes.Ldc_I4_0
                || c.opcode == OpCodes.Ldc_I4_1 || c.opcode == OpCodes.Ldc_I4_2 || c.opcode == OpCodes.Ldc_I4_3
                || c.opcode == OpCodes.Ldc_I4_4 || c.opcode == OpCodes.Ldc_I4_5 || c.opcode == OpCodes.Ldc_I4_6
                || c.opcode == OpCodes.Ldc_I4_7 || c.opcode == OpCodes.Ldc_I4_8;
        }

        public static string Report()
        {
            return "G9209 rewrites=" + rewrites + " blocked=" + blocked + " fallbacks=" + fallbacks;
        }

        // ── Validate：运行时自校准锚点 ─────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9209要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9209只在1.7取证";

            ConstructorInfo target = ResolveTarget();
            if (target == null) return "G9209 目标构造器缺失：Verse.LoadableXmlAsset::.ctor(string,string)";
            if (target.IsStatic) return "G9209 极性失败：构造器竟为静态方法";

            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(string))
                return "G9209 形参面漂移：要求 (string,string)";

            // 同名重载逐个核：精确签名在本类型上必须唯一（不按方法名假定单一重载）。
            ConstructorInfo[] all = typeof(LoadableXmlAsset).GetConstructors(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int nExact = 0;
            for (int i = 0; i < all.Length; i++)
            {
                ParameterInfo[] q = all[i].GetParameters();
                if (q.Length == 2 && q[0].ParameterType == typeof(string) && q[1].ParameterType == typeof(string)) nExact++;
            }
            if (nExact != 1) return "G9209 精确签名匹配数=" + nExact + "，要求1";

            Counts c = new Counts();
            c.HandlerCtorOffset = -1;   
            c.LogWarningOffset = -1;
            if (!Scan(target, ref c)) return "G9209 方法体不可读（IL 解码失败）";

            if (c.StringReaderCtor != 1) return "G9209 成功路径漂移：StringReader::.ctor=" + c.StringReaderCtor;
            if (c.XmlCreate != 1) return "G9209 成功路径漂移：XmlReader::Create=" + c.XmlCreate;
            if (c.XmlDocCtor != 1) return "G9209 成功路径漂移：XmlDocument::.ctor=" + c.XmlDocCtor;
            if (c.XmlLoad != 1) return "G9209 成功路径漂移：XmlDocument::Load=" + c.XmlLoad;
            if (c.LogWarning != 1) return "G9209 日志点漂移：Log::Warning=" + c.LogWarning;
            if (c.HandlerCtor != 1) return "G9209 错误串构造点=" + c.HandlerCtor + "，要求1";
            if (c.ToStringAndClear != 1) return "G9209 ToStringAndClear=" + c.ToStringAndClear + "，要求1";
            if (c.AppendFormatted != 2) return "G9209 AppendFormatted=" + c.AppendFormatted + "，要求2";
            
            if (c.Ldstr < 1) return "G9209 ldstr=0，错误串为空，判据前提被破坏";
            if (c.AppendLiteral != c.Ldstr) return "G9209 AppendLiteral=" + c.AppendLiteral + " 与 ldstr=" + c.Ldstr + " 不等，判据前提被破坏";
            if (c.Synthetic != 0) return "G9209 判据空转：负对照=" + c.Synthetic;
            // 落位自校准：错误串构造点必须早于 Log::Warning，否则改写的栈平衡不成立。
            if (c.HandlerCtorOffset < 0 || c.LogWarningOffset < 0 || c.HandlerCtorOffset >= c.LogWarningOffset)
                return "G9209 构造点/日志点顺序异常 " + c.HandlerCtorOffset + "→" + c.LogWarningOffset;

            MethodInfo tr = typeof(G9209).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>)) return "G9209 Transpiler 签名异常";
            return null;
        }

        private struct Counts
        {
            public int StringReaderCtor, XmlDocCtor, XmlCreate, XmlLoad, LogWarning;
            public int HandlerCtor, AppendLiteral, AppendFormatted, ToStringAndClear;
            public int Ldstr, Synthetic;
            public int HandlerCtorOffset, LogWarningOffset;
        }

        
        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value & 0xFFFF;
                if (v < 0x100) one[v] = op;
                else if ((v >> 8) == 0xFE) two[v & 0xFF] = op;
            }
            twoByteOps = two;
            oneByteOps = one;
        }

        private static bool Scan(MethodBase host, ref Counts c)
        {
            MethodBody body;
            try { body = host.GetMethodBody(); } catch (Exception) { return false; }
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return false;
            EnsureOpcodeTable();
            int i = 0;
            while (i < il.Length)
            {
                int at = i;
                OpCode op;
                byte b = il[i++];
                if (b == 0xFE)
                {
                    if (i >= il.Length) return false;
                    op = twoByteOps[il[i++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return false;
                if (op.OperandType == OperandType.InlineMethod)
                {
                    if (i + 4 > il.Length) return false;
                    int tok = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    MethodBase callee = null;
                    try { callee = host.Module.ResolveMethod(tok, null, null); } catch (Exception) { callee = null; }
                    if (callee != null && callee.DeclaringType != null)
                    {
                        string tn = callee.DeclaringType.Name;
                        string nm = callee.Name;
                        int pc = callee.GetParameters().Length;
                        if (op == OpCodes.Newobj && tn == "StringReader" && nm == ".ctor" && pc == 1) c.StringReaderCtor++;
                        else if (op == OpCodes.Newobj && tn == "XmlDocument" && nm == ".ctor" && pc == 0) c.XmlDocCtor++;
                        else if (op == OpCodes.Call && tn == "XmlReader" && nm == "Create" && pc == 2) c.XmlCreate++;
                        else if (op == OpCodes.Callvirt && tn == "XmlDocument" && nm == "Load" && pc == 1) c.XmlLoad++;
                        else if (op == OpCodes.Call && tn == "Log" && nm == "Warning" && pc == 1)
                        {
                            c.LogWarning++;
                            if (c.LogWarningOffset < 0) c.LogWarningOffset = at;
                        }
                        else if (tn == "DefaultInterpolatedStringHandler" && nm == ".ctor")
                        {
                            c.HandlerCtor++;
                            if (c.HandlerCtorOffset < 0) c.HandlerCtorOffset = at;
                        }
                        else if (tn == "DefaultInterpolatedStringHandler" && nm == "AppendLiteral") c.AppendLiteral++;
                        else if (tn == "DefaultInterpolatedStringHandler" && nm == "AppendFormatted") c.AppendFormatted++;
                        else if (tn == "DefaultInterpolatedStringHandler" && nm == "ToStringAndClear") c.ToStringAndClear++;
                        else if (tn == "G9209_SYNTHETIC_MEMBER") c.Synthetic++;
                    }
                }
                else if (op.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) return false;
                    int cnt = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    i += 4 + 4 * cnt;
                    continue;
                }
                else if (op == OpCodes.Ldstr) c.Ldstr++;
                i += OperandSize(op);
            }
            return true;
        }

        private static int OperandSize(OpCode op)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.ShortInlineR: return 4;
                default: return 4;
            }
        }
    }
}
