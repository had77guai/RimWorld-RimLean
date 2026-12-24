// ============================================================================
// G9090 · Verse.ProfilerUI.ProfilerTypeNames::AppendSegments(StringBuilder,Type,Type[],ref int)
//          类型名分段格式化：段名与泛型序号解析结果按类型缓存
//


//
// ── IL 实读（2026-12-14，逐条解码 211 字节 / 112 条指令）────────────
//   形态：静态方法（mdStatic=True），形参 builder(StringBuilder)、type(Type)、genericArgs(Type[])、
//         argsConsumed(ref int，第 4 个形参），返回 System.Void。

//   结构（按原指令序归纳）：取段名/反引号位/泛型序号/声明类型（按 Type 身份缓存）→ 有声明类型则递归展开并追加 '.'，否则重置 argsConsumed 并追加命名空间段 → 追加段名 → 反引号位存在且解析成功、arity>0 时追加 '<'、逐个追加实参、追加 '>' 并 argsConsumed += arity。


















//   被调者清单（逐个 token 解引用）：AppendSegments(递归)x1、Append(StringBuilder,Type)x1、
//     MemberInfo::get_DeclaringType x1、Type::get_Namespace x2、MemberInfo::get_Name x1、
//     String::IndexOf x1、String::IsNullOrEmpty x1、MemoryExtensions::AsSpan x1、Int32::TryParse x1、
//     StringBuilder::Append x8。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）──────────────────────────────────
//   Prefix 按原指令序整体重放 AppendSegments，并把「纯粹由 Type 决定」的中间量按 Type 身份记忆：
//   段名 name、反引号位 tick、泛型序号 arity（含解析成功标志）、DeclaringType。
//   命中时不再执行 String::IndexOf + MemoryExtensions::AsSpan + Int32::TryParse 这三步解析，
//   也不再重复取 Type::get_Name / Type::get_DeclaringType。
//   如实说明：宿主自己的 Get(Type) 已用静态 Cache 缓存整段类型名，故同一个 Type 的重复格式化早已短路；
//   本模块收益落在「同一个 Type 作为不同封闭泛型实参或声明链段被反复展开」的那部分（Append 对实参不查 Cache）。
//
// ── 为什么等价（逐条对 IL 核对）────────────────────────────────────────────────
//   · 缓存键是 Type 身份本身，不是由待消除成本算出的值；条目值全部是 Type.Name / Type.DeclaringType
//     的纯函数，Type 元数据在进程内不可变 ⇒ 同键必同值。
//   · 唯一受文化影响的是 Int32::TryParse(ReadOnlySpan<char>)（NumberStyles.Integer + CurrentCulture）：
//     条目记录解析时的 CultureInfo，CurrentCulture 换了引用即重算，不返回跨文化的陈旧值。
//   · 追加顺序与实参逐条照抄；ref argsConsumed 的两个写点（else 分支置 0、尾部 += arity）位置一致；
//     数组越界守卫（i < arity 且 argsConsumed + i < genericArgs.Length）保持原顺序先判后取。
//   · 泛型实参的格式化仍调用宿主自己的 Append(StringBuilder, Type)，不自行重写它的格式。
//   · 主线程独占（宿主自身共用静态 StringBuilder Builder，隐含同一前提），Cache 只在主线程读写。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · CultureInfo 若被原地改写（同一对象内改 NumberFormat），缓存不会失效。
//   · 重放途中若宿主自身抛异常：catch 先复原 argsConsumed 与 builder 长度再 return true，原版从干净
//     状态重跑；但宿主本就会抛的那次异常仍照常抛出（与不装本模块一致）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 未就绪 / 未通过 Validate / 任何异常 => return true 交还原生执行；
//   Validate 锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9090", "类型名分段解析结果按类型缓存", 1, HostGen.V17)]
    public static class G9090
    {
        public static ModuleState State;
        // ★ 探针：Slot=清单行号(846)；Entered/Miss/Hit/Fallback 四个计数点见 Prefix（由 Probe.S2SlotsReady 门控）。
        private const int Slot = 845;

        public const string ContractId = "G9090.VC-RH-PROFILER_TYPE_NAME_FORMAT.appendsegments-segment-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerTypeNames::AppendSegments(StringBuilder,Type,Type[],ref int)@0x06003EF1"
            + "（1.7 实测 codeSize=211 / 112 条指令 / 静态方法 / 形参 builder,type,genericArgs,argsConsumed / 返回 System.Void / 回边 1）。\n"
            + "消除的成本：每个类型层级重复执行的 String::IndexOf + MemoryExtensions::AsSpan + Int32::TryParse 泛型序号解析，"
            + "以及重复取用的 Type::get_Name / Type::get_DeclaringType；改为按 Type 身份记忆后只算一次。\n"
            + "做法：Prefix 按原指令序整体重放 AppendSegments，段名/反引号位/泛型序号/声明类型取自 Type 键缓存；"
            + "泛型实参仍调用宿主自己的 Append(StringBuilder,Type)。\n"
            + "行为严格等价依据：缓存键是 Type 身份、条目值全是 Type 元数据的纯函数（进程内不可变）；"
            + "唯一受文化影响的是 Int32::TryParse，条目记录解析时的 CultureInfo，文化引用变了即重算；"
            + "追加顺序、实参、ref argsConsumed 的读写点与数组越界守卫逐条照抄原 IL。\n"
            + "安全阀：Gate 关闭、未就绪、未通过 Validate 或任何异常 => 复原 argsConsumed 与 builder 长度后 return true 交还原生执行。\n"
            + "触发条件：性能分析器把类型名格式化成显示文本时（WARM_TICK）；宿主自己的 Get(Type) 已缓存整段类型名，"
            + "故收益落在同一 Type 作为不同封闭泛型实参或声明链段被反复展开的部分。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 211;
        private const int TargetInstructions = 112;
        private const int TargetCalls = 18;
        private const int TargetNewObjs = 0;
        private const int TargetBackBranches = 1;
        private const int TargetRets = 3;
        private const int CacheCapacity = 4096;

        private static Type profilerType;
        private static MethodInfo targetMethod;
        private static MethodInfo appendMethod;
        private static bool resolved;
        private static bool ready;

        private delegate void AppendTypeFn(StringBuilder builder, Type type);
        private static AppendTypeFn appendFn;

        // 段解析缓存：键 = Type 身份；值 = 该 Type 的纯函数派生量。
        private static readonly Dictionary<Type, Segment> Cache = new Dictionary<Type, Segment>();

        // 静态字段一律不给运行态初值（不读 Find.* / DefDatabase / Current.Game），存档中途启用安全。
        private static long hits, passes, bypassed, fallbacks;

        private struct Segment
        {
            public string Name;
            public Type Declaring;
            public int Tick;
            public int Arity;
            public bool ParseOk;
            public CultureInfo Culture;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            profilerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerTypeNames");
            if (profilerType == null) return;
            targetMethod = AccessTools.Method(profilerType, "AppendSegments",
                new Type[] { typeof(StringBuilder), typeof(Type), typeof(Type[]), typeof(int).MakeByRefType() });
            appendMethod = AccessTools.Method(profilerType, "Append",
                new Type[] { typeof(StringBuilder), typeof(Type) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 框架安装序：有 Install(Harmony) 就只调它，不再走类处理器；故这里手动逐靶挂载。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9090).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        // 段解析结果按 Type 记忆：键是身份，值全是 Type 元数据的纯函数。
        private static Segment GetSegment(Type type)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            Segment seg;
            if (Cache.TryGetValue(type, out seg) && ReferenceEquals(seg.Culture, culture))
                return seg;
            seg.Name = type.Name;
            seg.Declaring = type.DeclaringType;
            seg.Tick = seg.Name.IndexOf('`');
            seg.Arity = 0;
            seg.ParseOk = false;
            seg.Culture = culture;
            if (seg.Tick >= 0)
            {
                int parsed;
                if (int.TryParse(seg.Name.AsSpan(seg.Tick + 1), out parsed))
                {
                    seg.Arity = parsed;
                    seg.ParseOk = true;
                }
            }
            if (Cache.Count >= CacheCapacity) Cache.Clear();
            Cache[type] = seg;
            return seg;
        }

        // 整体重放：与原版逐段对应，差异只在解析结果取自缓存。
        private static void Replay(StringBuilder builder, Type type, Type[] genericArgs, ref int argsConsumed)
        {
            Segment seg = GetSegment(type);
            if (seg.Declaring != null)
            {
                Replay(builder, seg.Declaring, genericArgs, ref argsConsumed);
                builder.Append('.');
            }
            else
            {
                argsConsumed = 0;
                string ns = type.Namespace;
                if (!string.IsNullOrEmpty(ns))
                {
                    builder.Append(ns);
                    builder.Append('.');
                }
            }
            if (seg.Tick < 0)
            {
                builder.Append(seg.Name);
                return;
            }
            builder.Append(seg.Name, 0, seg.Tick);
            int arity = seg.Arity;
            if (!seg.ParseOk || arity <= 0) return;
            builder.Append('<');
            for (int i = 0; i < arity; i++)
            {
                if (argsConsumed + i >= genericArgs.Length) break;
                if (i > 0) builder.Append(", ");
                appendFn(builder, genericArgs[argsConsumed + i]);
            }
            builder.Append('>');
            argsConsumed += arity;
        }

        [HarmonyPrefix]
        private static bool Prefix(StringBuilder builder, Type type, Type[] genericArgs, ref int argsConsumed)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || appendFn == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            int savedConsumed = argsConsumed;
            int savedLength = builder != null ? builder.Length : 0;
            try
            {
                Replay(builder, type, genericArgs, ref argsConsumed);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9090", e);
                // fail-safe：先复原被改写的 ref 与已追加的文本，再交还原生执行。
                argsConsumed = savedConsumed;
                if (builder != null && builder.Length > savedLength) builder.Length = savedLength;
                fallbacks++;
                return true;
            }
        }

        
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;
        private static string opTableErr;

        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort value = (ushort)op.Value;
                if (op.Size == 1) one[value & 0xFF] = op;
                else two[value & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
            // 自校准：不拿「条目数」当通过条件（权威表规模随 .NET 版本变，硬编码期望值必然误报），
            // 改用已知 opcode 逐个自证「名字 + OperandType」。宽度由 OperandType 决定：
            
            
            
            
            if (one[0x00].Name != "nop" || one[0x00].OperandType != OperandType.InlineNone)
                opTableErr = "0x00 应为 nop/InlineNone（宽度0），现=" + Describe(one[0x00]);
            else if (one[0x02].Name != "ldarg.0" || one[0x02].OperandType != OperandType.InlineNone)
                opTableErr = "0x02 应为 ldarg.0/InlineNone（宽度0），现=" + Describe(one[0x02]);
            else if (one[0x1F].Name != "ldc.i4.s" || one[0x1F].OperandType != OperandType.ShortInlineI)
                opTableErr = "0x1F 应为 ldc.i4.s/ShortInlineI（宽度1），现=" + Describe(one[0x1F]);
            else if (one[0x22].Name != "ldc.r4" || one[0x22].OperandType != OperandType.ShortInlineR)
                opTableErr = "0x22 应为 ldc.r4/ShortInlineR（宽度4），现=" + Describe(one[0x22]);
            else if (one[0x23].Name != "ldc.r8" || one[0x23].OperandType != OperandType.InlineR)
                opTableErr = "0x23 应为 ldc.r8/InlineR（宽度8），现=" + Describe(one[0x23]);
            else if (one[0x28].Name != "call" || one[0x28].OperandType != OperandType.InlineMethod)
                opTableErr = "0x28 应为 call/InlineMethod（宽度4），现=" + Describe(one[0x28]);
            else if (one[0x72].Name != "ldstr" || one[0x72].OperandType != OperandType.InlineString)
                opTableErr = "0x72 应为 ldstr/InlineString（宽度4），现=" + Describe(one[0x72]);
            else if (two[0x01].Name != "ceq" || (ushort)two[0x01].Value != 0xFE01)
                opTableErr = "0xFE01 应为 ceq，现=" + Describe(two[0x01]);
            else opTableErr = null;
        }

        private static string Describe(OpCode op)
        {
            return (op.Name ?? "null") + "/" + op.OperandType + "/0x" + ((ushort)op.Value).ToString("X4");
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }

        private sealed class IlScan
        {
            public int Instructions;
            public int Calls;
            public int NewObjs;
            public int BackBranches;
            public int Rets;
            public int LdcTick;
            public int LdcDot;
            public int LdcOpen;
            public int LdcClose;
            public int CommaSpace;
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int NamedCount(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        private static string ScanIl(byte[] il, Module module, IlScan scan)
        {
            if (il == null) return "IL 字节为空";
            if (module == null) return "模块为空";
            EnsureOpcodeTable();
            if (opTableErr != null) return "操作码表自校准未通过：" + opTableErr;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @" + start;
                    op = twoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = oneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0)
                    return "未知操作码 @IL_" + start.ToString("X4") + " 字节 0x" + first.ToString("X2");
                scan.Instructions++;
                int operandPos = pos;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                        size = 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @" + start;
                        int n = ReadInt32(il, pos);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @" + start;
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @" + start;
                }
                if (pos + size > count)
                    return "操作数越界 @IL_" + start.ToString("X4") + "（字节 0x" + first.ToString("X2")
                        + "，类型 " + op.OperandType + "，需 " + size + " 字节，仅剩 " + (count - pos) + "）";
                pos += size;

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                {
                    if (op.Value == OpCodes.Newobj.Value) scan.NewObjs++;
                    else scan.Calls++;
                    int token = ReadInt32(il, operandPos);
                    string name;
                    try
                    {
                        MethodBase callee = module.ResolveMethod(token);
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        name = callee.DeclaringType.FullName + "::" + callee.Name;
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;
                }
                else if (op.Value == OpCodes.Ret.Value)
                {
                    scan.Rets++;
                }
                else if (op.Value == OpCodes.Ldstr.Value)
                {
                    int strToken = ReadInt32(il, operandPos);
                    try
                    {
                        if (string.Equals(module.ResolveString(strToken), ", ", StringComparison.Ordinal))
                            scan.CommaSpace++;
                    }
                    catch (Exception e)
                    {
                        return "解析字符串 token 失败：" + Gate.Desc(e);
                    }
                }
                else if (op.Value == OpCodes.Ldc_I4_S.Value)
                {
                    int value = (sbyte)il[operandPos];
                    if (value == 96) scan.LdcTick++;
                    else if (value == 46) scan.LdcDot++;
                    else if (value == 60) scan.LdcOpen++;
                    else if (value == 62) scan.LdcClose++;
                }
                else if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch)
                {
                    int target = -1;
                    if (op.OperandType == OperandType.ShortInlineBrTarget) target = pos + (sbyte)il[operandPos];
                    else if (op.OperandType == OperandType.InlineBrTarget) target = pos + ReadInt32(il, operandPos);
                    if (target >= 0 && target <= start) scan.BackBranches++;
                }
            }
            // 自校准断言：解码消耗的字节数必须与 codeSize 逐字节吻合。
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count
                    + "，首个不吻合偏移 IL_" + pos.ToString("X4");
            return null;
        }

        // ── Validate：真实校验（代际 / 靶 / 极性 / 形参名型 / IL 结构 / 负对照）────
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9090 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9090 目标方法缺失：Verse.ProfilerUI.ProfilerTypeNames::AppendSegments(StringBuilder,Type,Type[],ref int)";
            if (!targetMethod.IsStatic)
                return "G9090 目标方法必须是静态方法";
            if (targetMethod.ReturnType != typeof(void))
                return "G9090 目标方法返回类型必须为 System.Void，现=" + targetMethod.ReturnType;

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4)
                return "G9090 目标方法形参数量=" + ps.Length + "，期望 4";
            if (ps[0].ParameterType != typeof(StringBuilder) || ps[0].Name != "builder")
                return "G9090 形参0 必须为 StringBuilder builder（现=" + ps[0].ParameterType.Name + " " + ps[0].Name + "）";
            if (ps[1].ParameterType != typeof(Type) || ps[1].Name != "type")
                return "G9090 形参1 必须为 Type type（现=" + ps[1].ParameterType.Name + " " + ps[1].Name + "）";
            if (ps[2].ParameterType != typeof(Type[]) || ps[2].Name != "genericArgs")
                return "G9090 形参2 必须为 Type[] genericArgs（现=" + ps[2].ParameterType.Name + " " + ps[2].Name + "）";
            if (ps[3].ParameterType != typeof(int).MakeByRefType() || ps[3].Name != "argsConsumed")
                return "G9090 形参3 必须为 ref int argsConsumed（现=" + ps[3].ParameterType.Name + " " + ps[3].Name + "）";

            if (appendMethod == null)
                return "G9090 依赖方法缺失：ProfilerTypeNames::Append(StringBuilder,Type)";
            if (!appendMethod.IsStatic || appendMethod.ReturnType != typeof(void))
                return "G9090 依赖方法 Append 必须是无返回值的静态方法";
            ParameterInfo[] ap = appendMethod.GetParameters();
            if (ap.Length != 2 || ap[0].ParameterType != typeof(StringBuilder) || ap[1].ParameterType != typeof(Type))
                return "G9090 依赖方法 Append 签名不符（需 StringBuilder, Type）";

            // 方法头交给运行时解析：GetILAsByteArray() 返回的是已按 tiny/fat 定界后的指令字节，
            // 本模块不自己读 RVA 首字节，故不存在「tiny 头当 fat 读」的定界错。
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9090 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9090 目标方法 IL 字节为空";
            if (il.Length != TargetCodeSize)
                return "G9090 锚点：codeSize=" + il.Length + "，期望 " + TargetCodeSize;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, targetMethod.Module, scan);
            if (scanErr != null) return "G9090 IL 解码失败：" + scanErr;
            if (scan.Instructions != TargetInstructions)
                return "G9090 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9090 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9090 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.BackBranches != TargetBackBranches)
                return "G9090 锚点：回边=" + scan.BackBranches + "，期望 " + TargetBackBranches;
            if (scan.Rets != TargetRets)
                return "G9090 锚点：ret=" + scan.Rets + "，期望 " + TargetRets;

            string[] required =
            {
                "Verse.ProfilerUI.ProfilerTypeNames::AppendSegments",
                "Verse.ProfilerUI.ProfilerTypeNames::Append",
                "System.Reflection.MemberInfo::get_DeclaringType",
                "System.Reflection.MemberInfo::get_Name",
                "System.Type::get_Namespace",
                "System.String::IndexOf",
                "System.String::IsNullOrEmpty",
                "System.MemoryExtensions::AsSpan",
                "System.Int32::TryParse",
                "System.Text.StringBuilder::Append",
            };
            int[] expected = { 1, 1, 1, 1, 2, 1, 1, 1, 1, 8 };
            for (int i = 0; i < required.Length; i++)
            {
                int actual = scan.NamedCount(required[i]);
                if (actual != expected[i])
                    return "G9090 锚点：" + required[i] + "=" + actual + "，期望 " + expected[i];
            }
            if (scan.LdcTick != 1) return "G9090 锚点：ldc.i4.s 96（反引号）=" + scan.LdcTick + "，期望 1";
            if (scan.LdcDot != 2) return "G9090 锚点：ldc.i4.s 46（点号）=" + scan.LdcDot + "，期望 2";
            if (scan.LdcOpen != 1) return "G9090 锚点：ldc.i4.s 60（左尖括号）=" + scan.LdcOpen + "，期望 1";
            if (scan.LdcClose != 1) return "G9090 锚点：ldc.i4.s 62（右尖括号）=" + scan.LdcClose + "，期望 1";
            if (scan.CommaSpace != 1) return "G9090 锚点：ldstr 逗号空格=" + scan.CommaSpace + "，期望 1";

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(profilerType, "AppendSegmentsX",
                    new Type[] { typeof(StringBuilder), typeof(Type), typeof(Type[]), typeof(int).MakeByRefType() }) != null)
                return "G9090 负对照失守：编造方法 AppendSegmentsX 竟然存在（判据空转）";
            if (scan.NamedCount("System.String::StartsWith") != 0)
                return "G9090 负对照失守：未出现的 String::StartsWith 被计成非零";
            if (scan.NamedCount("System.Text.StringBuilder::Insert") != 0)
                return "G9090 负对照失守：未出现的 StringBuilder::Insert 被计成非零";

            // Prefix 形参名型机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo prefix = typeof(G9090).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9090 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9090 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 4) return "G9090 Prefix 形参数量=" + pp.Length + "，期望 4";
            if (pp[0].ParameterType != typeof(StringBuilder) || pp[0].Name != "builder")
                return "G9090 Prefix 形参0 必须与宿主同名同型（StringBuilder builder）";
            if (pp[1].ParameterType != typeof(Type) || pp[1].Name != "type")
                return "G9090 Prefix 形参1 必须与宿主同名同型（Type type）";
            if (pp[2].ParameterType != typeof(Type[]) || pp[2].Name != "genericArgs")
                return "G9090 Prefix 形参2 必须与宿主同名同型（Type[] genericArgs）";
            if (pp[3].ParameterType != typeof(int).MakeByRefType() || pp[3].Name != "argsConsumed")
                return "G9090 Prefix 形参3 必须与宿主同名同型（ref int argsConsumed）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                appendFn = (AppendTypeFn)Delegate.CreateDelegate(typeof(AppendTypeFn), appendMethod);
            }
            catch (Exception ex)
            {
                return "G9090 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (appendFn == null) return "G9090 运行期句柄建立失败：委托为空";

            ready = true;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            passes = 0;
            bypassed = 0;
            fallbacks = 0;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G9090 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks + "｜缓存项=" + Cache.Count;
        }
    }
}
