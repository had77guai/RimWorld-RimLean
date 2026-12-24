// ============================================================================
// G9089 · Verse.ProfilerUI.ProfilerTypeNames::Append(StringBuilder,Type)
//          类型名整段格式化结果按 Type 身份缓存（Prefix 白名单）
//



//


//   形态：静态方法（mdStatic=True），形参 builder(StringBuilder)、type(Type)，返回 System.Void。


//     fat 头返回的是「12 字节方法头 + codeSize」，故 147=135+12；同一宿主上 Get=64+12=76、




//   被调者清单（逐个 token 解引用，不按方法名猜）：
//     Verse.ProfilerUI.ProfilerTypeNames::Append          x1（自递归：数组元素类型）
//     Verse.ProfilerUI.ProfilerTypeNames::AppendSegments  x1
//     System.Collections.Generic.Dictionary`2::TryGetValue x1
//     System.Text.StringBuilder::Append                    x5
//     System.Type::get_IsArray / GetElementType / get_IsGenericParameter /
//       get_IsGenericType / GetGenericArguments           各 x1
//     System.Reflection.MemberInfo::get_Name               x1


//


























































//
// ── 由上面 IL 逐条还原的宿主源码形态 ──────────────────────────────────────────


//      全项目递归检索因目录过大超时、未完成，故不宣称全项目不存在），一切以 IL 为权威。






//           Append(builder, type.GetElementType());          // 自递归










//
// ── 被调方源码摘录 ──────────────────────────────────────────────────────────
//   同上：宿主无源码在盘，以下一律标注出处形态，不冒充源码。
//   [1] ProfilerTypeNames::AppendSegments(StringBuilder,Type,Type[],ref int)
//       元数据逐字签名：形参名 = builder, type, genericArgs, argsConsumed（1.7 Param 表实读）；
//       返回 System.Void；静态。其方法体 IL 已由同批姐妹模块 G9090 在

//       不重复实现它、只在 Validate 里校验它仍可解析且为静态。

//       1.7 Module.ResolveMethod 实测返回：
//       System.Collections.Generic.Dictionary`2[[System.Type, System.Private.CoreLib, ...],
//       [System.String, System.Private.CoreLib, ...]]::TryGetValue
//       语义：命中返回 true 并写 out 值；本模块只读该字典，不写。

//       与 System.Type 的 5 个成员（get_IsArray / GetElementType / get_IsGenericParameter /
//       get_IsGenericType / GetGenericArguments）均为 BCL 成员，工作区无其源码；本模块不改写
//       它们的调用，只在 Validate 里断言调用仍在位。
//   [4] 调用方 ProfilerTypeNames::Get(Type)（76 字节 / 22 条指令，1.7 实读）：




//           Builder.Clear();                                     // 静态 StringBuilder Builder(128)





//       ⇒ Get 已有整段缓存，但 AppendSegments 对泛型实参是**直接**调 Append（绕开该缓存），
//         同一实参类型在不同封闭泛型里会被反复重新格式化，这就是本模块的收益面。
//
// ── 本模块做什么 ────────────────────────────────────────────────────────────
//   Prefix 先查按 Type 身份建的 ConditionalWeakTable 缓存：
//     · 命中：只做一次 builder.Append(缓存文本)，跳过整个原方法；
//     · 未命中：调用宿主原版 Append 一次（重入位放行其内部递归/自递归），
//       再把 builder 这次真实增长的文本登记进缓存。
//   缓存值不是本模块「重算」的，而是宿主原版对同一 Type 的真实输出 ⇒ 不存在
//   「缓存键由待消除成本本体算出」的假绿形态（键是 Type 身份，不是格式化结果）。
//
// ── 为什么等价（逐条对 IL 核对）────────────────────────────────────────────────
//   · 键 = Type 身份本身；值 = 宿主原版输出。Type 元数据进程内不可变 ⇒ 同键必同值。



//   · 命中路径追加的字符序列与宿主对同一 Type 的追加逐字符一致（那段文本就是宿主自己产出的）。
//   · 未命中路径完整执行原版一次、随后 return false（原版已跑），绝不重复追加。
//   · 无 Rand / 枚举序 / 存档字段改动；不写任何宿主状态；缓存随 Assembly 卸载释放。
//   · 主线程：宿主 Get 共用静态 StringBuilder Builder，本身非线程安全，隐含主线程前提；
//     Gate.CanUse 已含 MainThread 判定，非主线程一律放行。缓存本身是线程安全的弱表。
//
// ── 已知残差（如实声明）────────────────────────────────────────────────────────
//   · 第三方 mod 若在静态构造后用反射改写 PrimitiveNames，缓存条目会陈旧
//     （1.7 普查无此写入点，但反射可绕过只读字段）。
//   · 条目数达 CacheCapacity 后不再新增（只继续服务既有条目），最坏退化为原版路径。


//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 非主线程 / 模块未启用 / 未通过 Validate / 重入 / 任何异常 ⇒ return true 交还原生执行；
//   异常路径先把 builder 长度裁回本次入口长度，避免半截追加后重复写入。
//   Validate 锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9089", "类型名整段格式化按类型缓存", 2, HostGen.V17)]
    public static class G9089
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(845)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 844;

        public const string ContractId = "G9089.VC-RH-PROFILER_TYPE_NAME_FORMAT.append-typename-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerTypeNames::Append(System.Text.StringBuilder,System.Type)@0x06003EF0"
            + "（1.7 实测 codeSize=135 / 57 条指令 / 静态方法 / 形参 builder,type / 返回 System.Void / 回边 0 / newobj 0；"
            + "字节数不作硬编码锚点，见 Validate 的自校准说明）。\n"
            + "消除的成本：同一个 Type 被反复格式化时的整段类型名重建——数组分支的 GetElementType+GetArrayRank 拼串、"
            + "泛型分支的 GetGenericArguments 数组分配、AppendSegments 的逐层递归与多次 StringBuilder.Append；"
            + "改为按 Type 身份缓存宿主自己算出的整段文本，命中只做一次 Append(string)。\n"
            + "做法：Prefix 先查缓存，命中即追加缓存文本并跳过原方法；未命中则调用宿主原版 Append 一次"
            + "（重入位放行其内部递归与自递归），再把 builder 这次真实增长的文本登记进缓存。\n"
            + "行为严格等价依据：缓存键是 Type 身份、值是宿主原版对同一 Type 的输出；Type 元数据进程内不可变；"
            + "唯一外部输入 PrimitiveNames 经全程序集普查只有 .cctor 一处写入（Validate 亦断言本方法 stsfld=0）；"
            + "命中路径追加的字符与宿主逐字符一致；未命中路径完整执行原版一次且不重复追加。\n"
            + "安全阀：Gate 关闭、非主线程、模块未启用、未通过 Validate、重入或任何异常 => return true 交还原生执行；"
            + "异常路径先把 builder 长度裁回入口长度再放行。\n"
            + "触发条件：性能分析器把类型名格式化成显示文本时（WARM_TICK）；宿主 Get(Type) 自带字典缓存，"
            + "故收益主要落在 AppendSegments 对泛型实参直接调用 Append、绕开该缓存的那部分。";

        // ── 1.7 实测锚点（2026-12-16 实读；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        // ⚠ 刻意不设 codeSize 常量：字节数随编译器短/长编码选择漂移（实测时曾把 135 误读成 147），
        //   它只判「编码形态」不判「结构是否等价」。字节层面的自校准改由 ScanIl 兜住：
        //   按权威 OpCodes 表解码实际方法体，消耗字节必须恰好等于方法体长度，否则报「指令流未对齐」。
        private const int TargetInstructions = 57;
        private const int TargetCalls = 15;
        private const int TargetNewObjs = 0;
        private const int TargetRets = 4;
        private const int TargetBackBranches = 0;
        private const int CacheCapacity = 4096;

        private sealed class NameBox
        {
            public string Text;
        }

        private delegate void AppendTypeFn(StringBuilder builder, Type type);

        // 弱表：键是 Type 身份，随 Assembly 卸载自动释放；本表不入存档。
        private static ConditionalWeakTable<Type, NameBox> Cache = new ConditionalWeakTable<Type, NameBox>();

        private static Type profilerType;
        private static MethodInfo targetMethod;
        private static MethodInfo appendSegmentsMethod;
        private static FieldInfo primitiveNamesField;
        private static AppendTypeFn appendFn;
        private static Dictionary<short, OpCode> opcodeMap;
        private static bool resolved, ready;
        private static int cacheEntries;
        private static long hits, misses, bypassed, reentered, fallbacks, shadowMismatches;
        [ThreadStatic] private static bool reentering;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            profilerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerTypeNames");
            if (profilerType == null) return;
            targetMethod = AccessTools.Method(profilerType, "Append", new Type[] { typeof(StringBuilder), typeof(Type) });
            appendSegmentsMethod = AccessTools.Method(profilerType, "AppendSegments",
                new Type[] { typeof(StringBuilder), typeof(Type), typeof(Type[]), typeof(int).MakeByRefType() });
            primitiveNamesField = AccessTools.Field(profilerType, "PrimitiveNames");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 框架安装序：有 Install(Harmony) 就只调它、不再走类处理器，故这里手动逐靶挂载。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9089).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        [HarmonyPrefix]
        private static bool Prefix(StringBuilder builder, Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (reentering) { reentered++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!ready || appendFn == null || builder == null || type == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            int start = builder.Length;
            try
            {
                NameBox box;
                if (Cache.TryGetValue(type, out box) && box != null && box.Text != null)
                {
                    builder.Append(box.Text);
                    hits++;
                    State.Hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                reentering = true;
                try { appendFn(builder, type); }
                finally { reentering = false; }
                // 影子校验点：文本取自 builder 的真实增长量，与同键既有条目逐字比对，不一致即弃用该条目。
                string text = builder.ToString(start, builder.Length - start);
                NameBox existing;
                if (Cache.TryGetValue(type, out existing))
                {
                    if (existing == null || !string.Equals(existing.Text, text, StringComparison.Ordinal))
                    {
                        Cache.Remove(type);
                        shadowMismatches++;
                    }
                }
                else if (cacheEntries < CacheCapacity)
                {
                    try { Cache.Add(type, new NameBox { Text = text }); cacheEntries++; }
                    catch (ArgumentException) { }
                }
                misses++;
                State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9089", e);
                reentering = false;
                if (builder.Length > start) builder.Length = start;
                fallbacks++;
                return true;
            }
        }

        
        private sealed class IlScan
        {
            public int Instructions, Calls, NewObjs, Rets, BackBranches;
            public Dictionary<string, int> Named;
            public Dictionary<string, int> Fields;
            public List<string> CallSeq;
            public int NamedCount(string name)
            {
                int n;
                return Named != null && Named.TryGetValue(name, out n) ? n : 0;
            }
            public int FieldCount(string key)
            {
                int n;
                return Fields != null && Fields.TryGetValue(key, out n) ? n : 0;
            }
        }

        private static void EnsureOpcodeMap()
        {
            if (opcodeMap != null) return;
            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                map[op.Value] = op;
            }
            opcodeMap = map;
        }

        // 操作数宽度按 CIL 规范由 OperandType 决定（不是逐 opcode 手写表）。
        private static int OperandSize(OpCode op, byte[] il, int operandPos, int end, out string error)
        {
            error = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineString:
                case OperandType.InlineSig:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (operandPos + 4 > end) { error = "switch 计数越界"; return -1; }
                    int n = BitConverter.ToInt32(il, operandPos);
                    if (n < 0 || n > (end - operandPos - 4) / 4) { error = "switch 目标越界"; return -1; }
                    return 4 + n * 4;
                default:
                    error = "未处理的操作数类型 " + op.OperandType;
                    return -1;
            }
        }

        private static string TypeKey(Type dt)
        {
            if (dt == null) return "?";
            if (dt.IsGenericType && !dt.IsGenericTypeDefinition)
            {
                Type def = dt.GetGenericTypeDefinition();
                return def.FullName ?? def.Name;
            }
            return dt.FullName ?? dt.Name;
        }

        private static string CalleeName(MethodBase m)
        {
            return TypeKey(m.DeclaringType) + "::" + m.Name;
        }

        private static string FieldName(FieldInfo f)
        {
            return TypeKey(f.DeclaringType) + "::" + f.Name;
        }

        private static string ScanIl(byte[] il, Module module, IlScan scan)
        {
            EnsureOpcodeMap();
            scan.Named = new Dictionary<string, int>();
            scan.Fields = new Dictionary<string, int>();
            scan.CallSeq = new List<string>();
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                short value = il[pos++];
                if (value == 0xFE)
                {
                    if (pos >= il.Length) return "0xFE 前缀后无第二字节 @" + start;
                    value = (short)(0xFE00 | il[pos++]);
                }
                OpCode op;
                if (!opcodeMap.TryGetValue(value, out op))
                    return "未知操作码 0x" + value.ToString("X4") + " @" + start;
                int operandPos = pos;
                string err;
                int size = OperandSize(op, il, operandPos, il.Length, out err);
                if (size < 0) return err + " @" + start;
                if (pos + size > il.Length)
                    return "操作数越界 @" + start + "（操作码 " + op.Name + "，需 " + size + " 字节，仅剩 " + (il.Length - pos) + "）";
                pos += size;
                scan.Instructions++;

                if (op.Value == OpCodes.Newobj.Value)
                {
                    scan.NewObjs++;
                }
                else if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value)
                {
                    scan.Calls++;
                    int token = BitConverter.ToInt32(il, operandPos);
                    string fname;
                    try
                    {
                        MethodBase callee = module.ResolveMethod(token);
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        fname = CalleeName(callee);
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                    int seen;
                    scan.Named.TryGetValue(fname, out seen);
                    scan.Named[fname] = seen + 1;
                    scan.CallSeq.Add(fname);
                }
                else if (op.Value == OpCodes.Ret.Value)
                {
                    scan.Rets++;
                }
                else if (op.Value == OpCodes.Ldsfld.Value || op.Value == OpCodes.Stsfld.Value
                      || op.Value == OpCodes.Ldfld.Value || op.Value == OpCodes.Stfld.Value)
                {
                    int ftoken = BitConverter.ToInt32(il, operandPos);
                    string fkey;
                    try
                    {
                        FieldInfo f = module.ResolveField(ftoken);
                        if (f == null || f.DeclaringType == null)
                            return "字段 token 0x" + ftoken.ToString("X8") + " 解析不到声明类型";
                        fkey = op.Name + ":" + FieldName(f);
                    }
                    catch (Exception e)
                    {
                        return "解析字段 token 0x" + ftoken.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                    int seen;
                    scan.Fields.TryGetValue(fkey, out seen);
                    scan.Fields[fkey] = seen + 1;
                }
                else if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch)
                {
                    int target = -1;
                    if (op.OperandType == OperandType.ShortInlineBrTarget) target = pos + (sbyte)il[operandPos];
                    else if (op.OperandType == OperandType.InlineBrTarget) target = pos + BitConverter.ToInt32(il, operandPos);
                    if (target >= 0 && target <= start) scan.BackBranches++;
                }
            }
            // 自校准断言：解码消耗的字节数必须与 codeSize 逐字节吻合。
            if (pos != il.Length)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + il.Length;
            return null;
        }

        // ── Validate：真实校验（代际 / 靶 / 极性 / 形参名型 / 局部变量 / IL 结构 / 负对照）──
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9089 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (profilerType == null)
                return "G9089 类型缺失：Verse.ProfilerUI.ProfilerTypeNames";
            if (targetMethod == null)
                return "G9089 目标方法缺失：ProfilerTypeNames::Append(StringBuilder,Type)";
            if (!targetMethod.IsStatic)
                return "G9089 目标方法必须是静态方法";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null)
                return "G9089 目标方法不是 MethodInfo";
            if (mi.ReturnType != typeof(void))
                return "G9089 目标方法返回类型必须为 System.Void，现=" + mi.ReturnType;
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2)
                return "G9089 目标形参数量=" + ps.Length + "，期望 2";
            if (ps[0].ParameterType != typeof(StringBuilder) || ps[0].Name != "builder")
                return "G9089 形参0 必须为 StringBuilder builder（现=" + ps[0].ParameterType.Name + " " + ps[0].Name + "）";
            if (ps[1].ParameterType != typeof(Type) || ps[1].Name != "type")
                return "G9089 形参1 必须为 Type type（现=" + ps[1].ParameterType.Name + " " + ps[1].Name + "）";

            if (appendSegmentsMethod == null)
                return "G9089 依赖方法缺失：ProfilerTypeNames::AppendSegments(StringBuilder,Type,Type[],ref int)";
            if (!appendSegmentsMethod.IsStatic || appendSegmentsMethod.ReturnType != typeof(void))
                return "G9089 依赖方法 AppendSegments 必须是无返回值的静态方法";
            if (primitiveNamesField == null)
                return "G9089 依赖字段缺失：ProfilerTypeNames::PrimitiveNames";
            if (!primitiveNamesField.IsStatic)
                return "G9089 依赖字段 PrimitiveNames 必须是静态字段";
            if (primitiveNamesField.FieldType != typeof(Dictionary<Type, string>))
                return "G9089 依赖字段 PrimitiveNames 类型=" + primitiveNamesField.FieldType + "，期望 Dictionary<Type,string>";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9089 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9089 目标方法 IL 字节为空";

            
            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals.Count != 3)
                return "G9089 局部变量数=" + locals.Count + "，期望 3";
            if (locals[0].LocalType != typeof(string) || locals[1].LocalType != typeof(Type[]) || locals[2].LocalType != typeof(int))
                return "G9089 局部变量类型漂移：" + locals[0].LocalType + "," + locals[1].LocalType + "," + locals[2].LocalType;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, mi.Module, scan);
            if (scanErr != null) return "G9089 IL 解码失败：" + scanErr;

            
            
            if (scan.Instructions != TargetInstructions)
                return "G9089 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9089 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9089 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.Rets != TargetRets)
                return "G9089 锚点：ret=" + scan.Rets + "，期望 " + TargetRets;
            if (scan.BackBranches != TargetBackBranches)
                return "G9089 锚点：回边=" + scan.BackBranches + "，期望 " + TargetBackBranches;

            // 结构锚点（自校准：按方法自身身份与 BCL 成员名断言存在性/极性，不依赖历史计数）。
            string selfName = CalleeName(targetMethod);
            if (scan.NamedCount(selfName) < 1)
                return "G9089 锚点：缺少自递归调用 " + selfName;
            string segName = CalleeName(appendSegmentsMethod);
            if (scan.NamedCount(segName) < 1)
                return "G9089 锚点：缺少调用 " + segName;
            string[] requiredCalls =
            {
                "System.Text.StringBuilder::Append",
                "System.Type::get_IsArray",
                "System.Type::GetElementType",
                "System.Type::get_IsGenericParameter",
                "System.Type::get_IsGenericType",
                "System.Type::GetGenericArguments",
                "System.Reflection.MemberInfo::get_Name",
                "System.Collections.Generic.Dictionary`2::TryGetValue",
            };
            for (int i = 0; i < requiredCalls.Length; i++)
            {
                if (scan.NamedCount(requiredCalls[i]) < 1)
                    return "G9089 锚点：缺少调用 " + requiredCalls[i];
            }
            // 有序被调者序列：编码无关的语义指纹（字节数会随长短编码漂移，这条不会）。
            
            string[] expectedSeq =
            {
                "System.Collections.Generic.Dictionary`2::TryGetValue",
                "System.Text.StringBuilder::Append",
                "System.Type::get_IsArray",
                "System.Type::GetElementType",
                selfName,
                "System.Text.StringBuilder::Append",
                "System.Type::GetArrayRank",
                "System.Text.StringBuilder::Append",
                "System.Text.StringBuilder::Append",
                "System.Type::get_IsGenericParameter",
                "System.Reflection.MemberInfo::get_Name",
                "System.Text.StringBuilder::Append",
                "System.Type::get_IsGenericType",
                "System.Type::GetGenericArguments",
                segName,
            };
            int seqCount = scan.CallSeq == null ? -1 : scan.CallSeq.Count;
            if (seqCount != expectedSeq.Length)
                return "G9089 锚点：调用序列长度=" + seqCount + "，期望 " + expectedSeq.Length;
            for (int i = 0; i < expectedSeq.Length; i++)
            {
                if (!string.Equals(scan.CallSeq[i], expectedSeq[i], StringComparison.Ordinal))
                    return "G9089 锚点：第 " + i + " 个调用是 " + scan.CallSeq[i] + "，期望 " + expectedSeq[i];
            }
            string primName = FieldName(primitiveNamesField);
            if (scan.FieldCount("ldsfld:" + primName) < 1)
                return "G9089 锚点：缺少读取 " + primName;
            if (scan.FieldCount("stsfld:" + primName) != 0)
                return "G9089 锚点：目标方法竟然写入 " + primName + "（只读前提被破坏）";
            if (scan.FieldCount("ldsfld:System.Type::EmptyTypes") < 1)
                return "G9089 锚点：缺少读取 System.Type::EmptyTypes";

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(profilerType, "AppendX", new Type[] { typeof(StringBuilder), typeof(Type) }) != null)
                return "G9089 负对照失守：编造方法 AppendX 竟然存在（判据空转）";
            if (scan.NamedCount("System.String::StartsWith") != 0)
                return "G9089 负对照失守：未出现的 String::StartsWith 被计成非零";
            if (scan.FieldCount("stsfld:System.Type::EmptyTypes") != 0)
                return "G9089 负对照失守：Type::EmptyTypes 竟然被写入";

            // Prefix 形参名型机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo prefix = typeof(G9089).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9089 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9089 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 2) return "G9089 Prefix 形参数量=" + pp.Length + "，期望 2";
            if (pp[0].ParameterType != typeof(StringBuilder) || pp[0].Name != "builder")
                return "G9089 Prefix 形参0 必须与宿主同名同型（StringBuilder builder）";
            if (pp[1].ParameterType != typeof(Type) || pp[1].Name != "type")
                return "G9089 Prefix 形参1 必须与宿主同名同型（Type type）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                appendFn = (AppendTypeFn)Delegate.CreateDelegate(typeof(AppendTypeFn), targetMethod);
            }
            catch (Exception ex)
            {
                return "G9089 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (appendFn == null) return "G9089 运行期句柄建立失败：委托为空";

            ready = true;
            return null;
        }

        public static void Clear()
        {
            hits = 0; misses = 0; bypassed = 0; reentered = 0; fallbacks = 0; shadowMismatches = 0;
            Cache = new ConditionalWeakTable<Type, NameBox>();
            cacheEntries = 0;
        }

        public static string Report()
        {
            return "G9089 接管=" + hits + "｜未命中=" + misses + "｜未启用=" + bypassed
                + "｜重入放行=" + reentered + "｜故障回落=" + fallbacks
                + "｜影子不一致=" + shadowMismatches + "｜缓存项=" + cacheEntries;
        }
    }
}
