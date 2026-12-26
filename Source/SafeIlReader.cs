using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RimLean
{
    /// <summary>
    /// IL 解码硬上限表（DESIGN §2.2）。长度 / 数量 / 深度全部钳制，解码循环必须有界、游标必前进。
    /// </summary>
    internal static class SafeIlLimits
    {
        /// <summary>单方法 IL 字节硬上限；超限 DecodeError="il_too_large"。</summary>
        public const int MaxIlBytes = 262144;
        /// <summary>单方法指令数上限。</summary>
        public const int MaxInstrPerMethod = 65536;
        /// <summary>switch 目标数上限。</summary>
        public const int MaxSwitchCases = 4096;
        /// <summary>EH 子句上限。</summary>
        public const int MaxEhClauses = 1024;
        /// <summary>局部变量上限。</summary>
        public const int MaxLocals = 4096;
        /// <summary>泛型实参 / 形参数上限。</summary>
        public const int MaxGenericArgs = 256;
        /// <summary>callee 下钻深度上限。</summary>
        public const int MaxCalleeDepth = 4;
        /// <summary>callee 展开方法数上限。</summary>
        public const int MaxCalleeMethods = 64;
        /// <summary>污点折叠不动点迭代上限。</summary>
        public const int MaxTaintIterations = 8;
        /// <summary>单补丁画像软预算（毫秒）。</summary>
        public const int PatchProfileSoftMs = 8;
        /// <summary>单次启动全部分析总时间预算（毫秒）。</summary>
        public const int BootProfileBudgetMs = 1500;
    }

    /// <summary>IL 操作数类别（DESIGN §2.1；另补 Local/Arg 以区分局部槽与形参槽）。</summary>
    internal enum IlOperandClass : byte
    {
        None = 0,
        ShortVar = 1,
        Var = 2,
        Int8 = 3,
        UInt8 = 4,
        Int16 = 5,
        Int32 = 6,
        Int64 = 7,
        Float32 = 8,
        Float64 = 9,
        BranchShort = 10,
        Branch32 = 11,
        Switch = 12,
        Token = 13,
        String = 14,
        Sig = 15,
        Local = 16,
        Arg = 17
    }

    /// <summary>单条已解码 IL 指令（字段名照 DESIGN §2.1，未删改；WritesMemory 为可选附加位）。</summary>
    internal struct IlInstruction
    {
        /// <summary>相对 IL 起点的偏移（与 MethodBody IL 偏移 / 分支目标同基准）。</summary>
        public int Offset;
        /// <summary>指令总长（操作码 + 操作数），恒 &gt; 0。</summary>
        public int Size;
        /// <summary>操作码值：单字节 0x00..0xFF，双字节 0xFE00|second。</summary>
        public ushort OpCode;
        /// <summary>操作数类别。</summary>
        public IlOperandClass Class;
        /// <summary>操作数在 IL 内的偏移；无操作数 = -1。</summary>
        public int OperandOffset;
        /// <summary>操作数字节数。</summary>
        public int OperandSize;
        /// <summary>Token 型操作数：原始 4 字节 token（含表字节）。</summary>
        public int Token;
        /// <summary>绝对分支目标偏移；非分支 = -1。</summary>
        public int BranchTarget;
        /// <summary>已换算为绝对偏移的 switch 目标；非 switch = null。</summary>
        public int[] SwitchTargets;
        /// <summary>整数操作数。</summary>
        public long IntValue;
        /// <summary>浮点操作数。</summary>
        public double FloatValue;
        /// <summary>是否为共享状态写指令（保守判定，供画像器复用）。</summary>
        public bool WritesMemory;
    }

    /// <summary>已解码方法体。</summary>
    internal sealed class IlBody
    {
        /// <summary>来源方法；纯字节模式下可能为 null。</summary>
        public MethodBase Method;
        /// <summary>原始 IL 字节。</summary>
        public byte[] Il;
        /// <summary>IL 字节长度（与归一化指纹 code_size 同口径：il.Length）。</summary>
        public int CodeSize;
        /// <summary>完整解码结果（上限内）。</summary>
        public IlInstruction[] Instructions;
        /// <summary>EH 子句清单。</summary>
        public ExceptionHandlingClauseInfo[] Eh;
        /// <summary>局部变量清单。</summary>
        public StructLocalInfo[] Locals;
        /// <summary>方法声明的最大栈深。</summary>
        public int MaxStack;
        /// <summary>解码错误码；null = 解码完整。</summary>
        public string DecodeError;
    }

    /// <summary>解码 / 画像预算（由调用方传入，内核本身无状态）。</summary>
    internal sealed class IlWorkBudget
    {
        public int MaxInstructions = SafeIlLimits.MaxInstrPerMethod;
        public int MaxCallees = SafeIlLimits.MaxCalleeMethods;
        public int MaxDepth = SafeIlLimits.MaxCalleeDepth;
        /// <summary>Environment.TickCount64 截止时刻；0 = 不限。</summary>
        public long DeadlineTicks = 0;
        /// <summary>已消耗步数（指令 + callee）。</summary>
        public int Steps = 0;
        /// <summary>任一上限触顶。</summary>
        public bool Exhausted = false;
        /// <summary>已展开 callee 数。</summary>
        public int CalleesExpanded = 0;
    }

    /// <summary>局部变量槽信息。</summary>
    internal sealed class StructLocalInfo
    {
        public bool IsPinned;
        public int TypeToken;
        public Type Type;
    }

    /// <summary>EH 子句信息（Kind 存 flags 原值；CatchTypeToken 在反射 EH 不可得时为 0）。</summary>
    internal sealed class ExceptionHandlingClauseInfo
    {
        public int Kind;
        public int TryOffset;
        public int TryLength;
        public int HandlerOffset;
        public int HandlerLength;
        public int CatchTypeToken;
        public Type CatchType;
    }

    /// <summary>
    /// 归一化类型 / 成员格式化（口径逐字复刻现行 Core.cs FormatTypeStable / FormatMemberStable，
    /// 供指纹与锚点归一化共用；token 号不参与输出，宿主重编译 / token 重排不误杀）。
    /// </summary>
    internal static class StableIlFormat
    {
        internal static string FormatType(Type t)
        {
            if (t == null) return "?";
            if (t.IsGenericParameter)
                return (t.DeclaringMethod != null ? "!!" : "!") + t.GenericParameterPosition;
            if (t.IsByRef) return FormatType(t.GetElementType()) + "&";
            if (t.IsPointer) return FormatType(t.GetElementType()) + "*";
            if (t.IsArray)
            {
                int rank = t.GetArrayRank();
                return FormatType(t.GetElementType()) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
            }
            if (t.IsGenericType)
            {
                Type def = t.IsGenericTypeDefinition ? t : t.GetGenericTypeDefinition();
                string defName = def != null ? (def.FullName ?? def.Name) : t.Name;
                if (t.IsGenericTypeDefinition) return defName;
                Type[] args = t.GetGenericArguments();
                var sb = new StringBuilder();
                sb.Append(defName);
                sb.Append('[');
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatType(args[i]));
                }
                sb.Append(']');
                return sb.ToString();
            }
            return t.FullName ?? t.Name ?? "?";
        }

        internal static string FormatMember(MemberInfo m)
        {
            if (m == null) return "NULL_MEMBER";
            if (m is Type t) return "T:" + FormatType(t);
            string owner = m.DeclaringType != null ? FormatType(m.DeclaringType) : "<Module>";
            if (m is FieldInfo fi)
                return "F:" + FormatType(fi.FieldType) + " " + owner + "::" + fi.Name;
            if (m is MethodBase mb)
            {
                var sb = new StringBuilder();
                sb.Append("M:");
                if (mb is MethodInfo mi) sb.Append(FormatType(mi.ReturnType)).Append(' ');
                else sb.Append(".ctor ");
                sb.Append(owner).Append("::").Append(mb.Name);
                if (!(mb is ConstructorInfo) && mb.IsGenericMethod)
                {
                    Type[] gargs = mb.GetGenericArguments();
                    sb.Append('<');
                    for (int i = 0; i < gargs.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(FormatType(gargs[i]));
                    }
                    sb.Append('>');
                }
                sb.Append('(');
                ParameterInfo[] ps = mb.GetParameters();
                for (int i = 0; i < ps.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FormatType(ps[i].ParameterType));
                }
                sb.Append(')');
                return sb.ToString();
            }
            return "X:" + owner + "::" + m.Name;
        }
    }

    /// <summary>
    /// 异常隔离：资源类异常（OOM / 内存不足 / 栈溢出 / 执行栈不足 / 线程中止）一律不得吞咽，
    /// 其余可恢复异常计数入账并记录首条位置（DESIGN §2.4，MEMORY.md C2 纪律）。
    /// </summary>
    internal static class SafeCatch
    {
        private static int _benignSwallowed;
        private static int _fatalBubbled;
        private static string _lastSite;
        private static string _lastType;

        public static int BenignSwallowedCount { get { return _benignSwallowed; } }
        public static int FatalBubbledCount { get { return _fatalBubbled; } }
        public static string LastSite { get { return _lastSite; } }
        public static string LastType { get { return _lastType; } }

        /// <summary>判断是否为可恢复异常：资源类与线程中止返回 false（调用方必须原样上抛）。</summary>
        public static bool IsRecoverable(Exception e)
        {
            if (e == null) return true;
            if (e is OutOfMemoryException) return false;
            if (e is InsufficientMemoryException) return false;
            if (e is StackOverflowException) return false;
            if (e is InsufficientExecutionStackException) return false;
            // ThreadAbortException 在部分目标框架类型不可引用，按类型名判断，避免吞咽线程中止。
            if (e.GetType().Name == "ThreadAbortException") return false;
            return true;
        }

        /// <summary>可恢复异常入账：增量解码失败计数 + 吞咽计数，记录首条站点 / 类型。</summary>
        public static void Note(Exception e, string site)
        {
            Interlocked.Increment(ref Gate.Stats.ProfileDecodeFailures);
            Interlocked.Increment(ref _benignSwallowed);
            string typeName = e != null ? e.GetType().Name : "";
            Interlocked.CompareExchange(ref _lastSite, site, null);
            Interlocked.CompareExchange(ref _lastType, typeName, null);
            if (Gate.Stats.FirstProfileDecodeFailure == null)
                Interlocked.CompareExchange(ref Gate.Stats.FirstProfileDecodeFailure, typeName, null);
        }

        /// <summary>记录一条未被吞咽、原样上抛的致命异常（供诊断对账）。</summary>
        public static void NoteFatal(Exception e)
        {
            Interlocked.Increment(ref _fatalBubbled);
            if (e != null) Interlocked.CompareExchange(ref _lastType, e.GetType().Name, null);
        }

        /// <summary>清零全部计数与首条记录。</summary>
        public static void ResetCounters()
        {
            _benignSwallowed = 0;
            _fatalBubbled = 0;
            _lastSite = null;
            _lastType = null;
            Gate.Stats.ProfileDecodeFailures = 0;
            Gate.Stats.FirstProfileDecodeFailure = null;
        }
    }

    /// <summary>
    /// 共享 IL 解码内核：只读、无状态（预算由调用方传入）、纯函数。
    /// 仅引用 BCL，不依赖 UnityEngine / Verse / Harmony / RimWorld。
    /// </summary>
    internal static class SafeIlReader
    {
        private static readonly OpCode[] OneByteOps = new OpCode[256];
        private static readonly OpCode[] TwoByteOps = new OpCode[256];
        private static volatile bool _tableReady;

        private static void EnsureOpcodeTable()
        {
            if (_tableReady) return;
            lock (OneByteOps)
            {
                if (_tableReady) return;
                FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < fields.Length; i++)
                {
                    if (fields[i].FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)fields[i].GetValue(null);
                    ushort val = unchecked((ushort)op.Value);
                    if (val < 0x100) OneByteOps[val] = op;
                    else if ((val & 0xFF00) == 0xFE00) TwoByteOps[val & 0xFF] = op;
                }
                _tableReady = true;
            }
        }

        private static OpCode FindOp(ushort opVal)
        {
            EnsureOpcodeTable();
            if ((opVal & 0xFF00) == 0xFE00) return TwoByteOps[opVal & 0xFF];
            return OneByteOps[opVal];
        }

        private static int ReadInt32LE(byte[] buf, int offset)
        {
            return buf[offset] | (buf[offset + 1] << 8) | (buf[offset + 2] << 16) | (buf[offset + 3] << 24);
        }

        private static long ReadInt64LE(byte[] buf, int offset)
        {
            return BitConverter.ToInt64(buf, offset);
        }

        private static int OperandSizeOf(OperandType t)
        {
            switch (t)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;   // 长形式 ldloc/stloc/ldarg/starg/ldloca/ldarga 的 16 位槽位索引（DESIGN §2.2）
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1; // 长度依赖 switch 计数
                case OperandType.InlineString:
                case OperandType.InlineSig:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok: return 4;
                default: return -1;
            }
        }

        private static bool IsArgSlot(string opName)
        {
            return opName.StartsWith("ldarg", StringComparison.Ordinal)
                || opName.StartsWith("starg", StringComparison.Ordinal)
                || opName.StartsWith("ldarga", StringComparison.Ordinal);
        }

        private static bool IsLocalSlot(string opName)
        {
            return opName.StartsWith("ldloc", StringComparison.Ordinal)
                || opName.StartsWith("stloc", StringComparison.Ordinal)
                || opName.StartsWith("ldloca", StringComparison.Ordinal);
        }

        private static bool IsMemoryWrite(string opName)
        {
            switch (opName)
            {
                case "stfld":
                case "stsfld":
                case "stind.i1":
                case "stind.i2":
                case "stind.i4":
                case "stind.i8":
                case "stind.r4":
                case "stind.r8":
                case "stind.ref":
                case "stelem.i1":
                case "stelem.i2":
                case "stelem.i4":
                case "stelem.i8":
                case "stelem.r4":
                case "stelem.r8":
                case "stelem.ref":
                case "stobj":
                case "initobj":
                case "cpblk":
                case "initblk":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>从 MethodBase 读取方法体并解码（预算可为 null，用默认上限）。</summary>
        public static bool TryDecode(MethodBase m, IlWorkBudget budget, out IlBody body)
        {
            body = new IlBody();
            string error;
            if (m == null)
            {
                body.DecodeError = "no_method";
                error = body.DecodeError;
                return false;
            }
            MethodBody mb;
            try
            {
                mb = m.GetMethodBody();
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "decode.get_body");
                body.DecodeError = "get_body_exception";
                error = body.DecodeError;
                return false;
            }
            if (mb == null)
            {
                body.DecodeError = "no_body";
                error = body.DecodeError;
                return false;
            }
            byte[] il;
            try
            {
                il = mb.GetILAsByteArray();
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "decode.get_il");
                body.DecodeError = "get_il_exception";
                error = body.DecodeError;
                return false;
            }
            IList<ExceptionHandlingClause> ehClauses;
            IList<LocalVariableInfo> localVars;
            int maxStack;
            try
            {
                ehClauses = mb.ExceptionHandlingClauses;
                localVars = mb.LocalVariables;
                maxStack = mb.MaxStackSize;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "decode.read_meta");
                ehClauses = null;
                localVars = null;
                maxStack = 0;
            }
            bool ok = TryDecode(il, ehClauses, localVars, m, out body, out error);
            body.MaxStack = maxStack;
            return ok;
        }

        /// <summary>从原始 IL 字节 + 反射 EH / 局部变量清单解码（纯字节模式 method 可为 null）。</summary>
        public static bool TryDecode(byte[] il, IList<ExceptionHandlingClause> eh, IList<LocalVariableInfo> locals,
            MethodBase m, out IlBody body, out string error)
        {
            body = new IlBody { Method = m, Il = il };
            error = null;
            if (il == null)
            {
                body.DecodeError = "il_null";
                error = body.DecodeError;
                return false;
            }
            if (il.Length > SafeIlLimits.MaxIlBytes)
            {
                body.CodeSize = il.Length;
                body.DecodeError = "il_too_large";
                error = body.DecodeError;
                return false;
            }
            int ehCount = eh == null ? 0 : eh.Count;
            if (ehCount > SafeIlLimits.MaxEhClauses)
            {
                body.DecodeError = "too_many_eh";
                error = body.DecodeError;
                return false;
            }
            int localCount = locals == null ? 0 : locals.Count;
            if (localCount > SafeIlLimits.MaxLocals)
            {
                body.DecodeError = "too_many_locals";
                error = body.DecodeError;
                return false;
            }

            var localList = new List<StructLocalInfo>(localCount);
            for (int i = 0; i < localCount; i++)
            {
                LocalVariableInfo lv = locals[i];
                var local = new StructLocalInfo { TypeToken = 0 };
                try
                {
                    local.IsPinned = lv.IsPinned;
                    local.Type = lv.LocalType;
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e))
                {
                    SafeCatch.Note(e, "decode.local");
                    local.Type = null;
                }
                localList.Add(local);
            }
            body.Locals = localList.ToArray();

            var ehList = new List<ExceptionHandlingClauseInfo>(ehCount);
            for (int i = 0; i < ehCount; i++)
            {
                ExceptionHandlingClause clause = eh[i];
                var info = new ExceptionHandlingClauseInfo { CatchTypeToken = 0 };
                try
                {
                    info.Kind = (int)clause.Flags;
                    info.TryOffset = clause.TryOffset;
                    info.TryLength = clause.TryLength;
                    info.HandlerOffset = clause.HandlerOffset;
                    info.HandlerLength = clause.HandlerLength;
                    // BCL 语义：CatchType 仅对 typed-catch（Clause）子句可读；
                    // Finally/Fault 读取抛 InvalidOperationException，Filter 子句同样不可按 catch 类型读。
                    // 非 Clause 一律置 null，类型读取异常在本 try 内收拢降级，不逃逸。
                    if (info.Kind == (int)ExceptionHandlingClauseOptions.Clause)
                        info.CatchType = clause.CatchType;
                    else
                        info.CatchType = null;
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e))
                {
                    SafeCatch.Note(e, "decode.eh_clause");
                    info.CatchType = null;
                }
                ehList.Add(info);
            }
            body.Eh = ehList.ToArray();

            EnsureOpcodeTable();
            var instrs = new List<IlInstruction>();
            int pos = 0;
            string failErr = null;

            while (pos < il.Length)
            {
                if (instrs.Count >= SafeIlLimits.MaxInstrPerMethod)
                {
                    failErr = "too_many_instructions";
                    break;
                }

                ushort opVal;
                OpCode op;
                int opSize;
                byte b0 = il[pos];
                if (b0 == 0xFE)
                {
                    if (pos + 1 >= il.Length) { failErr = "bad_stream"; break; }
                    op = TwoByteOps[il[pos + 1]];
                    opVal = unchecked((ushort)(0xFE00 | il[pos + 1]));
                    opSize = 2;
                }
                else
                {
                    op = OneByteOps[b0];
                    opVal = b0;
                    opSize = 1;
                }
                if (op.Size == 0) { failErr = "unknown_opcode"; break; }

                OperandType ot = op.OperandType;
                int operandOffset = pos + opSize;
                int operandSize = OperandSizeOf(ot);
                int switchCount = 0;

                if (ot == OperandType.InlineSwitch)
                {
                    if (operandOffset + 4 > il.Length) { failErr = "bad_stream"; break; }
                    switchCount = ReadInt32LE(il, operandOffset);
                    if (switchCount < 0
                        || switchCount > SafeIlLimits.MaxSwitchCases
                        || switchCount > (il.Length - operandOffset - 4) / 4)
                    {
                        failErr = "bad_switch";
                        break;
                    }
                    operandSize = 4 + 4 * switchCount;
                }

                if (operandSize < 0) { failErr = "unknown_operand"; break; }
                if (operandSize > 0 && operandOffset + operandSize > il.Length) { failErr = "bad_stream"; break; }

                IlInstruction ins = new IlInstruction
                {
                    Offset = pos,
                    Size = opSize + operandSize,
                    OpCode = opVal,
                    Class = IlOperandClass.None,
                    OperandOffset = operandOffset,
                    OperandSize = operandSize,
                    Token = 0,
                    BranchTarget = -1,
                    SwitchTargets = null,
                    IntValue = 0,
                    FloatValue = 0,
                    WritesMemory = IsMemoryWrite(op.Name)
                };

                bool decodeFail = false;
                switch (ot)
                {
                    case OperandType.InlineNone:
                        ins.Class = IlOperandClass.None;
                        // 短形式槽位 opcode 本身编码槽号（ldarg.0-3=0x02-05、ldloc.0-3=0x06-09、stloc.0-3=0x0A-0D，ECMA-335）。
                        if (opVal >= 0x02 && opVal <= 0x05) ins.IntValue = opVal - 0x02;
                        else if (opVal >= 0x06 && opVal <= 0x09) ins.IntValue = opVal - 0x06;
                        else if (opVal >= 0x0A && opVal <= 0x0D) ins.IntValue = opVal - 0x0A;
                        break;
                    case OperandType.ShortInlineI:
                        ins.Class = IlOperandClass.Int8;
                        ins.IntValue = (sbyte)il[operandOffset];
                        break;
                    case OperandType.InlineI:
                        ins.Class = IlOperandClass.Int32;
                        ins.IntValue = ReadInt32LE(il, operandOffset);
                        break;
                    case OperandType.InlineI8:
                        ins.Class = IlOperandClass.Int64;
                        ins.IntValue = ReadInt64LE(il, operandOffset);
                        break;
                    case OperandType.ShortInlineR:
                        ins.Class = IlOperandClass.Float32;
                        ins.FloatValue = BitConverter.ToSingle(il, operandOffset);
                        break;
                    case OperandType.InlineR:
                        ins.Class = IlOperandClass.Float64;
                        ins.FloatValue = BitConverter.ToDouble(il, operandOffset);
                        break;
                    case OperandType.ShortInlineBrTarget:
                        ins.Class = IlOperandClass.BranchShort;
                        ins.BranchTarget = operandOffset + 1 + (sbyte)il[operandOffset];
                        break;
                    case OperandType.InlineBrTarget:
                        ins.Class = IlOperandClass.Branch32;
                        ins.BranchTarget = operandOffset + 4 + ReadInt32LE(il, operandOffset);
                        break;
                    case OperandType.InlineSwitch:
                    {
                        ins.Class = IlOperandClass.Switch;
                        int baseOffset = operandOffset + operandSize;
                        int[] targets = new int[switchCount];
                        for (int k = 0; k < switchCount; k++)
                            targets[k] = baseOffset + ReadInt32LE(il, operandOffset + 4 + 4 * k);
                        ins.SwitchTargets = targets;
                        break;
                    }
                    case OperandType.ShortInlineVar:
                    case OperandType.InlineVar:
                        ins.Class = IsArgSlot(op.Name) ? IlOperandClass.Arg : IlOperandClass.Local;
                        ins.IntValue = ot == OperandType.InlineVar
                            ? BitConverter.ToInt16(il, operandOffset)
                            : il[operandOffset];
                        break;
                    case OperandType.InlineString:
                        ins.Class = IlOperandClass.String;
                        ins.Token = ReadInt32LE(il, operandOffset);
                        break;
                    case OperandType.InlineSig:
                        ins.Class = IlOperandClass.Sig;
                        ins.Token = ReadInt32LE(il, operandOffset);
                        break;
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                        ins.Class = IlOperandClass.Token;
                        ins.Token = ReadInt32LE(il, operandOffset);
                        break;
                    default:
                        decodeFail = true;
                        break;
                }
                if (decodeFail) { failErr = "unknown_operand"; break; }

                instrs.Add(ins);
                pos += ins.Size;
            }

            body.Instructions = instrs.ToArray();
            body.CodeSize = il.Length;
            if (failErr != null)
            {
                body.DecodeError = failErr;
                error = failErr;
                return false;
            }
            body.DecodeError = null;
            return true;
        }

        private static bool IsAllowedTokenTable(int table)
        {
            switch (table)
            {
                case 0x01: // TypeRef
                case 0x02: // TypeDef
                case 0x04: // Field
                case 0x06: // MethodDef
                case 0x0A: // MemberRef
                case 0x11: // StandAloneSig
                case 0x1B: // MethodSpec
                case 0x1C: // TypeSpec
                case 0x2B: // MethodSpec (备用段)
                case 0x70: // String
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>按泛型上下文解析 token；仅 Token/String/Sig 类别可调用；解析失败返回 false 带错误码。</summary>
        public static bool TryResolveToken(IlBody body, in IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            out MemberInfo member, out string error)
        {
            member = null;
            error = null;
            if (body == null) { error = "null_body"; return false; }
            if (ins.Class != IlOperandClass.Token && ins.Class != IlOperandClass.String && ins.Class != IlOperandClass.Sig)
            {
                error = "not_token";
                return false;
            }
            int token = ins.Token;
            int table = token >> 24;
            if (!IsAllowedTokenTable(table)) { error = "bad_token_table"; return false; }

            if (typeArgs != null && typeArgs.Length > SafeIlLimits.MaxGenericArgs) typeArgs = null;
            if (methodArgs != null && methodArgs.Length > SafeIlLimits.MaxGenericArgs) methodArgs = null;
            bool noContext = (typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0);
            if ((table == 0x1B || table == 0x1C || table == 0x2B) && noContext)
            {
                error = "no_generic_context";
                return false;
            }
            if (body.Method == null) { error = "no_module"; return false; }
            Module mod = body.Method.Module;
            if (mod == null) { error = "no_module"; return false; }

            try
            {
                if (table == 0x70)
                {
                    mod.ResolveString(token);
                    return true;
                }
                if (table == 0x11)
                {
                    mod.ResolveSignature(token);
                    return true;
                }
                member = mod.ResolveMember(token, typeArgs, methodArgs);
                if (member == null) { error = "resolve_null"; return false; }
                return true;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "resolve_token");
                error = "resolve_exception";
                return false;
            }
        }

        /// <summary>归一化窗口编码（DESIGN §5.1.1）：逐指令 [opcode:u16][class:u8][操作数归一化]。</summary>
        public static byte[] NormalizeWindow(IlInstruction[] win, int start, int end, int bodyLen)
        {
            var ms = new MemoryStream();
            if (win == null || start >= end) return ms.ToArray();
            int last = end > win.Length ? win.Length : end;
            int windowStart = win[start].Offset;
            for (int i = start; i < last; i++)
            {
                IlInstruction ins = win[i];
                ms.Write(BitConverter.GetBytes(ins.OpCode), 0, 2);
                ms.WriteByte((byte)ins.Class);
                switch (ins.Class)
                {
                    case IlOperandClass.Int8:
                    case IlOperandClass.Int32:
                    case IlOperandClass.Int64:
                        ms.Write(BitConverter.GetBytes(ins.IntValue), 0, 8);
                        break;
                    case IlOperandClass.Float32:
                        ms.Write(BitConverter.GetBytes(ins.FloatValue), 0, 4);
                        break;
                    case IlOperandClass.Float64:
                        ms.Write(BitConverter.GetBytes(ins.FloatValue), 0, 8);
                        break;
                    case IlOperandClass.BranchShort:
                    case IlOperandClass.Branch32:
                        WriteBranchRel(ms, ins.BranchTarget, windowStart, bodyLen);
                        break;
                    case IlOperandClass.Switch:
                        WriteSwitchRel(ms, ins.SwitchTargets, windowStart, bodyLen);
                        break;
                    case IlOperandClass.Local:
                    case IlOperandClass.Arg:
                        WriteStrUtf8(ms, (ins.Class == IlOperandClass.Local ? "L" : "A") + ins.IntValue);
                        break;
                    case IlOperandClass.Token:
                    case IlOperandClass.String:
                    case IlOperandClass.Sig:
                        ms.Write(BitConverter.GetBytes(ins.Token), 0, 4);
                        break;
                    default:
                        break;
                }
            }
            return ms.ToArray();
        }

        private static void WriteBranchRel(MemoryStream ms, int target, int windowStart, int bodyLen)
        {
            if (target >= windowStart && target < bodyLen)
                WriteStrUtf8(ms, "->" + (target - windowStart));
            else
                WriteStrUtf8(ms, "->EXT");
        }

        private static void WriteSwitchRel(MemoryStream ms, int[] targets, int windowStart, int bodyLen)
        {
            if (targets == null) { WriteStrUtf8(ms, "->"); return; }
            var sb = new StringBuilder("->");
            for (int i = 0; i < targets.Length; i++)
            {
                if (i > 0) sb.Append(',');
                if (targets[i] >= windowStart && targets[i] < bodyLen)
                    sb.Append(targets[i] - windowStart);
                else
                    sb.Append("EXT");
            }
            WriteStrUtf8(ms, sb.ToString());
        }

        private static void WriteStrUtf8(MemoryStream ms, string s)
        {
            if (s == null) { ms.WriteByte(0xFF); return; }
            byte[] utf8 = Encoding.UTF8.GetBytes(s);
            ms.Write(BitConverter.GetBytes(utf8.Length), 0, 4);
            ms.Write(utf8, 0, utf8.Length);
        }

        private static bool ByteArrayEqual(byte[] a, byte[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>
        /// 局部锚点匹配（DESIGN §5.1.2）：A1 归一化滑窗全等 + A3 分支 / EH / handler / 栈差守卫。
        /// </summary>
        public static AnchorMatchResult MatchLocalAnchor(IlBody body, LocalAnchor a)
        {
            var nomatch = new AnchorMatchResult
            {
                Matched = false,
                MatchCount = 0,
                FirstOffset = -1,
                LastOffset = -1,
                FailReason = "NO_MATCH"
            };
            if (body == null || body.DecodeError != null || body.Instructions == null)
            {
                nomatch.FailReason = "IL_UNREADABLE";
                return nomatch;
            }
            if (a == null || a.NormalizedPattern == null || a.PatternInstrCount <= 0)
            {
                nomatch.FailReason = "NO_MATCH";
                return nomatch;
            }
            int n = a.PatternInstrCount;
            if (n > body.Instructions.Length) { nomatch.FailReason = "NO_MATCH"; return nomatch; }

            var matches = new List<int>();
            int bodyLen = body.Il != null ? body.Il.Length : 0;
            for (int i = 0; i + n <= body.Instructions.Length; i++)
            {
                byte[] pat = NormalizeWindow(body.Instructions, i, i + n, bodyLen);
                if (ByteArrayEqual(pat, a.NormalizedPattern)) matches.Add(i);
            }

            int count = matches.Count;
            if (count == 0) { nomatch.FailReason = "NO_MATCH"; return nomatch; }
            if (a.Mode == AnchorMatchMode.Unique && count > 1)
            {
                nomatch.MatchCount = count;
                nomatch.FailReason = "MULTI_MATCH";
                return nomatch;
            }
            if (a.Mode == AnchorMatchMode.AtLeastOne && count < a.MinMatch)
            {
                nomatch.MatchCount = count;
                nomatch.FailReason = "NO_MATCH";
                return nomatch;
            }

            foreach (int idx in matches)
            {
                int first = body.Instructions[idx].Offset;
                int last = body.Instructions[idx + n - 1].Offset;
                string guardErr = CheckGuards(body, a, idx, n, first, last);
                if (guardErr != null)
                {
                    return new AnchorMatchResult
                    {
                        Matched = false,
                        MatchCount = count,
                        FirstOffset = first,
                        LastOffset = last,
                        FailReason = guardErr
                    };
                }
            }

            int f0 = body.Instructions[matches[0]].Offset;
            int l0 = body.Instructions[matches[matches.Count - 1] + n - 1].Offset;
            return new AnchorMatchResult
            {
                Matched = true,
                MatchCount = count,
                FirstOffset = f0,
                LastOffset = l0,
                FailReason = ""
            };
        }

        private static string CheckGuards(IlBody body, LocalAnchor a, int idx, int n, int first, int last)
        {
            AnchorGuard g = a.Guards;
            IlInstruction[] all = body.Instructions;

            // NoExternalBranchIntoWindow：窗口外指令跳入 (FirstOffset, LastOffset]。
            if ((g & AnchorGuard.NoExternalBranchIntoWindow) != 0)
            {
                for (int j = 0; j < all.Length; j++)
                {
                    IlInstruction ins = all[j];
                    bool hit = ins.BranchTarget > first && ins.BranchTarget <= last;
                    if (!hit && ins.SwitchTargets != null)
                    {
                        for (int k = 0; k < ins.SwitchTargets.Length; k++)
                        {
                            if (ins.SwitchTargets[k] > first && ins.SwitchTargets[k] <= last) { hit = true; break; }
                        }
                    }
                    if (hit && ins.Offset < first) return "BRANCH_INTO_WINDOW";
                }
            }

            // NoBranchOutOfWindow：窗口内分支必须落回 [FirstOffset, LastOffset]。
            if ((g & AnchorGuard.NoBranchOutOfWindow) != 0)
            {
                for (int j = idx; j < idx + n; j++)
                {
                    IlInstruction ins = all[j];
                    bool outOf = false;
                    if (ins.Class == IlOperandClass.BranchShort || ins.Class == IlOperandClass.Branch32)
                        outOf = ins.BranchTarget < first || ins.BranchTarget > last;
                    else if (ins.Class == IlOperandClass.Switch && ins.SwitchTargets != null)
                    {
                        for (int k = 0; k < ins.SwitchTargets.Length; k++)
                            if (ins.SwitchTargets[k] < first || ins.SwitchTargets[k] > last) { outOf = true; break; }
                    }
                    if (outOf) return "BRANCH_OUT_OF_WINDOW";
                }
            }

            // NoEhBoundaryCuttingWindow：EH 的 try / handler 边界不得切穿窗口。
            if ((g & AnchorGuard.NoEhBoundaryCuttingWindow) != 0 && body.Eh != null)
            {
                for (int i = 0; i < body.Eh.Length; i++)
                {
                    ExceptionHandlingClauseInfo eh = body.Eh[i];
                    if (eh.TryOffset < first && first < eh.TryOffset + eh.TryLength) return "EH_CUTS_WINDOW";
                    if (eh.HandlerOffset < first && first < eh.HandlerOffset + eh.HandlerLength) return "EH_CUTS_WINDOW";
                    if (first <= eh.TryOffset && eh.TryOffset <= last) return "EH_CUTS_WINDOW";
                    if (first <= eh.HandlerOffset && eh.HandlerOffset <= last) return "EH_CUTS_WINDOW";
                }
            }

            // RequireNoHandlerTarget：窗口首指令不得为 handler 入口。
            if ((g & AnchorGuard.RequireNoHandlerTarget) != 0 && body.Eh != null)
            {
                for (int i = 0; i < body.Eh.Length; i++)
                {
                    if (body.Eh[i].HandlerOffset == first) return "HANDLER_ENTRY";
                }
            }

            // RequireStackBalance：窗口首末抽象栈深差必须等于声明值；入边不一致 / 未知效果按 fail-closed。
            if ((g & AnchorGuard.RequireStackBalance) != 0)
            {
                int? delta = WindowStackDelta(all, idx, n);
                if (delta == null || delta.Value != a.RequiredStackDelta) return "STACK_DELTA";
            }
            return null;
        }

        private static int? WindowStackDelta(IlInstruction[] all, int idx, int n)
        {
            int depth = 0;
            for (int k = idx; k < idx + n; k++)
            {
                OpCode op = FindOp(all[k].OpCode);
                if (op.Size == 0) return null;
                int? pop = StackCount(op.StackBehaviourPop);
                int? push = StackCount(op.StackBehaviourPush);
                if (pop == null || push == null) return null;
                depth -= pop.Value;
                depth += push.Value;
            }
            return depth;
        }

        // StackBehaviour 枚举成员名在 .NET Framework / Mono 两套运行时拼写不同，
        // 这里按名称做保守计数：可变栈形（PopAll/PopVar/Varpop、PushVar/Varpush）判未知，fail-closed。
        private static int UnderscoreCount(string n)
        {
            int c = 0;
            for (int i = 0; i < n.Length; i++) if (n[i] == '_') c++;
            return c;
        }

        private static int? StackCount(StackBehaviour behaviour)
        {
            string n = behaviour.ToString();
            if (n == "PopAll" || n == "PopVar" || n == "Varpop" || n == "PushVar" || n == "Varpush")
                return null;
            if (n == "Pop0" || n == "Push0") return 0;
            return 1 + UnderscoreCount(n);
        }

        /// <summary>
        /// 逐字节复刻现行 Gate.TryComputeNormalizedIlSha16（Core.cs:4731-4886）的序列化格式，
        /// 输出 SHA256 前 8 字节小写 hex；解码 / 解析失败返回 null。
        /// </summary>
        public static string NormalizeIlSha16(IlBody body)
        {
            if (body == null || body.Il == null) return null;
            EnsureOpcodeTable();

            Module mod = body.Method != null ? body.Method.Module : null;
            Type[] typeArgs = null;
            Type[] methodArgs = null;
            if (body.Method != null)
            {
                if (body.Method.DeclaringType != null && body.Method.DeclaringType.IsGenericType)
                    typeArgs = body.Method.DeclaringType.GetGenericArguments();
                if (!(body.Method is ConstructorInfo) && body.Method.IsGenericMethod)
                    methodArgs = body.Method.GetGenericArguments();
            }

            try
            {
                using (var ms = new MemoryStream(body.Il.Length * 4 + 128))
                {
                    ms.Write(BitConverter.GetBytes(body.Il.Length), 0, 4);

                    IlInstruction[] instrs = body.Instructions ?? new IlInstruction[0];
                    for (int i = 0; i < instrs.Length; i++)
                    {
                        IlInstruction ins = instrs[i];
                        ms.Write(BitConverter.GetBytes(ins.OpCode), 0, 2);
                        switch (ins.Class)
                        {
                            case IlOperandClass.None:
                                break;
                            case IlOperandClass.Int8:
                            case IlOperandClass.Int32:
                            case IlOperandClass.Int64:
                            case IlOperandClass.Float32:
                            case IlOperandClass.Float64:
                            case IlOperandClass.BranchShort:
                            case IlOperandClass.Branch32:
                            case IlOperandClass.Local:
                            case IlOperandClass.Arg:
                            case IlOperandClass.Switch:
                                ms.Write(body.Il, ins.OperandOffset, ins.OperandSize);
                                break;
                            case IlOperandClass.String:
                            {
                                if (mod == null) { ms.Write(body.Il, ins.OperandOffset, ins.OperandSize); break; }
                                string sVal = mod.ResolveString(ins.Token);
                                WriteStrUtf8(ms, "S:" + sVal);
                                break;
                            }
                            case IlOperandClass.Sig:
                            {
                                if (mod == null) { ms.Write(body.Il, ins.OperandOffset, ins.OperandSize); break; }
                                byte[] sig = mod.ResolveSignature(ins.Token);
                                ms.Write(BitConverter.GetBytes(sig.Length), 0, 4);
                                ms.Write(sig, 0, sig.Length);
                                break;
                            }
                            case IlOperandClass.Token:
                            {
                                if (mod == null) { ms.Write(body.Il, ins.OperandOffset, ins.OperandSize); break; }
                                MemberInfo resolved = mod.ResolveMember(ins.Token, typeArgs, methodArgs);
                                WriteStrUtf8(ms, StableIlFormat.FormatMember(resolved));
                                break;
                            }
                            default:
                                ms.Write(body.Il, ins.OperandOffset, ins.OperandSize);
                                break;
                        }
                    }

                    StructLocalInfo[] locals = body.Locals ?? new StructLocalInfo[0];
                    ms.Write(BitConverter.GetBytes(locals.Length), 0, 4);
                    for (int i = 0; i < locals.Length; i++)
                    {
                        ms.WriteByte(locals[i].IsPinned ? (byte)1 : (byte)0);
                        WriteStrUtf8(ms, StableIlFormat.FormatType(locals[i].Type));
                    }

                    ExceptionHandlingClauseInfo[] ehs = body.Eh ?? new ExceptionHandlingClauseInfo[0];
                    ms.Write(BitConverter.GetBytes(ehs.Length), 0, 4);
                    for (int i = 0; i < ehs.Length; i++)
                    {
                        ExceptionHandlingClauseInfo eh = ehs[i];
                        ms.Write(BitConverter.GetBytes(eh.Kind), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.TryOffset), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.TryLength), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.HandlerOffset), 0, 4);
                        ms.Write(BitConverter.GetBytes(eh.HandlerLength), 0, 4);
                        WriteStrUtf8(ms, eh.Kind == (int)ExceptionHandlingClauseOptions.Clause
                            ? StableIlFormat.FormatType(eh.CatchType)
                            : "");
                    }

                    ms.Position = 0;
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(ms);
                        var hex = new StringBuilder(16);
                        for (int i = 0; i < 8; i++) hex.Append(digest[i].ToString("x2"));
                        return hex.ToString();
                    }
                }
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "normalize_sha16");
                return null;
            }
        }
    }
}
