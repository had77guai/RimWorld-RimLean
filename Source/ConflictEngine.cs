using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    public enum CoexistState
    {
        Coexistable = 0,
        Yieldable = 1,
        AdjustTargetOrStage = 2,
        CoreConflict = 3
    }

    public enum ConflictStage
    {
        None = 0,
        Target = 1,
        PatchStage = 2,
        WriteSet = 3,
        ReturnValue = 4,
        ControlFlow = 5,
        Rng = 6,
        SaveSemantics = 7,
        LoadOrder = 8,
        RuntimeBehavior = 9
    }

    /// <summary>
    /// 钩子绑定来源（P1-05，DESIGN §6.2）：
    /// Attribute=特性显式绑定；InstallCallSite=Install(Harmony) 调用点静态还原；
    /// KnownTable=人工逐行复核的已知表兜底；Unknown=无法归因，触发保守拦截。
    /// </summary>
    public enum HookBindingSource : byte
    {
        Attribute = 0,
        InstallCallSite = 1,
        KnownTable = 2,
        Unknown = 3
    }

    public sealed class HookSemantic
    {
        public string TargetKey;
        public string HookName; // 补丁方法名（Install 逐目标绑定改正表用）
        public string Stage; // Prefix, Postfix, Transpiler, Finalizer
        public bool CanSkipOriginal;
        public bool WritesResult;
        public bool IsReadOnly;
        public bool HasPairedScope;
        public bool HasClampZero;
        public HookBindingSource BindingSource;
        public int BindingIlOffset; // Install 体内调用点 IL 偏移（诊断用）
        public readonly HashSet<string> ConditionTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> TranspilerSegments = new HashSet<string>(StringComparer.Ordinal);
    }

    public sealed class ModuleSemanticProfile
    {
        public string Id;
        public int Tier;
        public bool IsMeterTimer;
        public bool IsPureObserver;
        public readonly List<string> TargetKeys = new List<string>();
        // M6 靶索引化预计算：Stage1 归一化靶键（NormalizeKeyString(TargetKeys) 逐条，含空串键与 Evaluate 的空串匹配同口径）；ExtractProfile 完成时一次填好。null 表示该画像未经 ExtractProfile 预计算，由 CandidateConflictIndices 惰性现算。
        public List<string> Stage1TargetKeys;
        public readonly HashSet<string> TargetMethodIds = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> WatchKeys = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> DownstreamCallees = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<HookSemantic> Hooks = new List<HookSemantic>();
        public readonly HashSet<string> HostFieldsWritten = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> SelfStatesWritten = new HashSet<string>(StringComparer.Ordinal);
        public bool ChangesRngCount;
        public bool ConsumesRngStream;
        public bool WritesSaveIdentity;
        public bool UsesObjectIdentityCache;
        public bool InstallBindingsParsed; // Install 存在且其调用点全部可解析
        public int UnknownHookCount;       // 未能归因到任何目标的钩子数
        public readonly Dictionary<string, bool> InvalidationDeps = new Dictionary<string, bool>(StringComparer.Ordinal);
        public readonly HashSet<string> ExternalRedirects = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> ModuleVersionMismatchTargets = new HashSet<string>(StringComparer.Ordinal);
    }

    public sealed class ConflictEvaluation
    {
        public CoexistState State = CoexistState.Coexistable;
        public ConflictStage HighestStage = ConflictStage.None;
        public string Reason = "";
        public readonly string[] StageNotes = new string[10];
        public readonly List<string> SharedTargets = new List<string>();

        public string StateLabel()
        {
            switch (State)
            {
                case CoexistState.Coexistable: return "可共存";
                case CoexistState.Yieldable: return "可让渡";
                case CoexistState.AdjustTargetOrStage: return "需调整挂载点或阶段";
                case CoexistState.CoreConflict: return "核心冲突";
                default: return State.ToString();
            }
        }
    }

    public static class ConflictEngine
    {
        public static string NormalizeTargetKey(MethodBase m)
        {
            if (m == null) return "";
            string decl;
            try { decl = m.DeclaringType != null ? m.DeclaringType.FullName + "::" + m.Name : m.Name; }
            catch { decl = m.Name ?? ""; }
            string ps;
            try
            {
                ParameterInfo[] args = m.GetParameters();
                string[] pnames = new string[args.Length];
                for (int i = 0; i < args.Length; i++) pnames[i] = ShortParamType(args[i].ParameterType.Name);
                ps = "(" + string.Join(",", pnames) + ")";
            }
            catch { ps = "()"; }
            return decl + ps;
        }

        public static string NormalizeKeyString(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            int lp = raw.IndexOf('(');
            int rp = raw.LastIndexOf(')');
            if (lp < 0 || rp <= lp) return raw;
            string head = raw.Substring(0, lp);
            string inner = raw.Substring(lp + 1, rp - lp - 1);
            if (inner.Length == 0) return head + "()";
            string[] parts = inner.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                int dot = t.LastIndexOf('.');
                if (dot >= 0) t = t.Substring(dot + 1);
                parts[i] = ShortParamType(t);
            }
            return head + "(" + string.Join(",", parts) + ")";
        }

        private static string ShortParamType(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            switch (name)
            {
                case "int": case "int32": return "Int32";
                case "bool": return "Boolean";
                case "float": return "Single";
                case "string": return "String";
                case "object": return "Object";
                default: return name;
            }
        }

        private static MethodInfo[] CollectHookMethods(Type t, out Dictionary<MethodInfo, string> explicitStages)
        {
            explicitStages = new Dictionary<MethodInfo, string>();
            var result = new List<MethodInfo>();
            if (t == null) return result.ToArray();

            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MethodInfo[] methods = t.GetMethods(BF);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.GetCustomAttributes(typeof(HarmonyPrefix), false).Length > 0) explicitStages[m] = "Prefix";
                else if (m.GetCustomAttributes(typeof(HarmonyPostfix), false).Length > 0) explicitStages[m] = "Postfix";
                else if (m.GetCustomAttributes(typeof(HarmonyTranspiler), false).Length > 0) explicitStages[m] = "Transpiler";
                else if (m.GetCustomAttributes(typeof(HarmonyFinalizer), false).Length > 0) explicitStages[m] = "Finalizer";
                else if (m.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0)
                {
                    if (m.Name.StartsWith("Prefix", StringComparison.Ordinal)) explicitStages[m] = "Prefix";
                    else if (m.Name.StartsWith("Postfix", StringComparison.Ordinal)) explicitStages[m] = "Postfix";
                    else if (m.Name.StartsWith("Transpiler", StringComparison.Ordinal)) explicitStages[m] = "Transpiler";
                    else if (m.Name.StartsWith("Finalizer", StringComparison.Ordinal)) explicitStages[m] = "Finalizer";
                }
                else
                {
                    string n = m.Name;
                    if (n == "Prefix" || n.StartsWith("Prefix_", StringComparison.Ordinal) || n == "Transpiler" ||
                        n == "Postfix" || n.StartsWith("Postfix_", StringComparison.Ordinal) ||
                        n == "Finalizer" || n.StartsWith("Finalizer_", StringComparison.Ordinal))
                    {
                        if (n.StartsWith("Prefix", StringComparison.Ordinal)) explicitStages[m] = "Prefix";
                        else if (n.StartsWith("Postfix", StringComparison.Ordinal)) explicitStages[m] = "Postfix";
                        else if (n.StartsWith("Transpiler", StringComparison.Ordinal)) explicitStages[m] = "Transpiler";
                        else if (n.StartsWith("Finalizer", StringComparison.Ordinal)) explicitStages[m] = "Finalizer";
                    }
                }
                if (explicitStages.ContainsKey(m)) result.Add(m);
            }

            
            MethodInfo inst = t.GetMethod("Install", BF);
            if (inst != null)
            {
                ScanInstallHooks(t, inst, methods, explicitStages, result);
            }
            return result.ToArray();
        }

        private static void ScanInstallHooks(Type owner, MethodInfo inst, MethodInfo[] allMethods,
            Dictionary<MethodInfo, string> explicitStages, List<MethodInfo> result)
        {
            byte[] il;
            try { MethodBody mb = inst.GetMethodBody(); il = mb == null ? null : mb.GetILAsByteArray(); }
            catch { return; }
            if (il == null) return;
            var nameMap = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
            for (int i = 0; i < allMethods.Length; i++)
                if (!nameMap.ContainsKey(allMethods[i].Name)) nameMap[allMethods[i].Name] = allMethods[i];

            int idx = 0;
            while (idx < il.Length)
            {
                int sz = Gate.IlLength(il, idx);
                if (sz <= 0 || idx + sz > il.Length) break;
                if (il[idx] == 0x72 && idx + 4 < il.Length) 
                {
                    int tok = BitConverter.ToInt32(il, idx + 1);
                    try
                    {
                        string str = inst.Module.ResolveString(tok);
                        MethodInfo cand;
                        if (str != null && nameMap.TryGetValue(str, out cand) && !explicitStages.ContainsKey(cand))
                        {
                            string stage = InferStageFromMethod(cand, str);
                            if (stage != null) { explicitStages[cand] = stage; result.Add(cand); }
                        }
                    }
                    catch { }
                }
                else if (il[idx] == 0xFE && idx + 5 < il.Length && il[idx + 1] == 0x06) 
                {
                    int tok = BitConverter.ToInt32(il, idx + 2);
                    try
                    {
                        MethodInfo m = inst.Module.ResolveMethod(tok) as MethodInfo;
                        if (m != null && m.DeclaringType == owner && !explicitStages.ContainsKey(m))
                        {
                            string stage = InferStageFromMethod(m, m.Name);
                            if (stage != null) { explicitStages[m] = stage; result.Add(m); }
                        }
                    }
                    catch { }
                }
                idx += sz;
            }
        }

        private static string InferStageFromMethod(MethodInfo m, string name)
        {
            if (m == null) return null;
            if (typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(m.ReturnType)) return "Transpiler";
            string ln = name.ToLowerInvariant();
            if (ln.Contains("final")) return "Finalizer";
            if (ln.Contains("post") || ln.StartsWith("after", StringComparison.Ordinal)) return "Postfix";
            if (ln.Contains("pre") || ln.Contains("before") || m.ReturnType == typeof(bool)) return "Prefix";
            foreach (ParameterInfo p in m.GetParameters())
                if (p.Name == "__result" && !p.ParameterType.IsByRef) return "Postfix";
            return "Prefix";
        }

        private static void AnalyzeMethodIl(MethodInfo m, Type gameAsmType, out bool canEmitFalse,
            HashSet<string> hostFields, out bool touchesRng, out bool touchesSaveId, out bool callsHostMethod)
        {
            canEmitFalse = false;
            touchesRng = false;
            touchesSaveId = false;
            callsHostMethod = false;
            if (m == null) return;
            MethodBody body = null;
            try { body = m.GetMethodBody(); } catch { }
            if (body == null) return;
            byte[] il = null;
            try { il = body.GetILAsByteArray(); } catch { }
            if (il == null) return;
            Assembly gameAsm = gameAsmType.Assembly;

            int i = 0;
            bool isBool = m.ReturnType == typeof(bool);
            while (i < il.Length)
            {
                int sz = Gate.IlLength(il, i);
                if (sz <= 0 || i + sz > il.Length) break;
                byte op = il[i];
                if (isBool && op == 0x16)
                {
                    
                    if (i + 1 < il.Length && il[i + 1] == 0x2A)
                        canEmitFalse = true;
                    else if (i + 2 < il.Length && ((il[i + 1] >= 0x0A && il[i + 1] <= 0x0D) || il[i + 1] == 0x13))
                    {
                        int brPos = i + (il[i + 1] == 0x13 ? 3 : 2);
                        if (brPos < il.Length && (il[brPos] == 0xDD || il[brPos] == 0xDE || il[brPos] == 0x2B || il[brPos] == 0x38))
                        {
                            
                            int targetOff = -1;
                            if (il[brPos] == 0xDE || il[brPos] == 0x2B) targetOff = brPos + 2 + (sbyte)il[brPos + 1];
                            else if (brPos + 4 < il.Length) targetOff = brPos + 5 + BitConverter.ToInt32(il, brPos + 1);
                            if (targetOff >= 0 && targetOff + 1 < il.Length)
                            {
                                byte top = il[targetOff];
                                bool nextRet = ((top >= 0x06 && top <= 0x09 && il[targetOff + 1] == 0x2A) ||
                                                (top == 0x11 && targetOff + 2 < il.Length && il[targetOff + 2] == 0x2A));
                                if (nextRet) canEmitFalse = true;
                            }
                        }
                    }
                    else if (i + 1 < il.Length && (il[i + 1] == 0xDE || il[i + 1] == 0xDD))
                        canEmitFalse = true;
                }
                if ((op == 0x7D || op == 0x80) && i + 4 < il.Length) 
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try
                    {
                        FieldInfo fi = m.Module.ResolveField(tok);
                        if (fi != null && fi.DeclaringType != null && fi.DeclaringType.Assembly == gameAsm)
                        {
                            string fn = fi.DeclaringType.FullName + "." + fi.Name;
                            hostFields.Add(fn);
                            if (fi.Name == "thingIDNumber") touchesSaveId = true;
                        }
                    }
                    catch { }
                }
                else if ((op == 0x28 || op == 0x6F) && i + 4 < il.Length) 
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    try
                    {
                        MethodBase callee = m.Module.ResolveMethod(tok);
                        if (callee != null && callee.DeclaringType != null)
                        {
                            if (callee.DeclaringType.FullName == "Verse.Rand") touchesRng = true;
                            if (callee.DeclaringType.Assembly == gameAsm) callsHostMethod = true;
                        }
                    }
                    catch { }
                }
                i += sz;
            }
        }

    /// <summary>
    /// Install(Harmony) 调用点静态还原出的一条钩子绑定（P1-05，DESIGN §6.3）。
    /// TargetKey 为空串表示目标不可还原（Unknown）。
    /// </summary>
    public sealed class InstallBinding
    {
        public string TargetKey;
        public string Stage;
        public MethodInfo PatchMethod;
        public int IlOffset;
    }

    /// <summary>
    /// 基于 SafeIlReader 的 Install 体有界前向抽象解释：识别 Targets()[k]、ldftn、
    /// newobj HarmonyMethod、Harmony.Patch(...) / PatchProcessor.Add* 调用，还原 (目标, 阶段, 补丁方法)。
    /// 解码失败、污点未收敛或超出迭代上限 ⇒ 返回 null（调用方整模块记 Unknown）；
    /// 单个实参不可还原 ⇒ 该条目 TargetKey=""（Unknown 绑定）。本类不重复实现 IL 解码器，
    /// 指令解码/令牌解析一律走 SafeIlReader 冻结签名。
    /// </summary>
    internal static class InstallBindingScanner
    {
        // 紧凑 OpCode 编码（与 SafeIlReader 输出的 IlInstruction.OpCode 同口径；仅做指令形态判别，不做长度解码）。
        private const ushort Op_LdcI4 = 0x15;
        private const ushort Op_LdcI4_S = 0x1F;
        private const ushort Op_Ldloc = 0x11;
        private const ushort Op_Ldloc_S = 0x0E;
        private const ushort Op_Stloc = 0x12;
        private const ushort Op_Stloc_S = 0x0F;
        private const ushort Op_Ldsfld = 0x7E;
        private const ushort Op_Ldfld = 0x7B;
        private const ushort Op_Ldelem_Ref = 0x91;
        private const ushort Op_Call = 0x28;
        private const ushort Op_Callvirt = 0x6F;
        private const ushort Op_Newobj = 0x73;
        private const ushort Op_Ldftn = 0xFE06;

        private enum LabelKind { Unknown, Target, TargetArray, PatchMethod, HarmonyRef, ConstInt }

        private sealed class Label
        {
            public LabelKind Kind;
            public MethodBase Method;
            public MethodInfo Patch;
            public int Index;
        }

        public static List<InstallBinding> Scan(Type owner, MethodInfo inst, MethodInfo[] allMethods, ModuleState s)
        {
            if (owner == null || inst == null) return null;
            IlBody body;
            var budget = new IlWorkBudget();
            if (!SafeIlReader.TryDecode(inst, budget, out body) || body == null || body.Instructions == null) return null;

            int localCount = body.Locals == null ? 0 : body.Locals.Length;
            if (localCount > SafeIlLimits.MaxLocals) localCount = SafeIlLimits.MaxLocals;
            var locals = new Label[localCount];
            var stack = new List<Label>();
            var bindings = new List<InstallBinding>();
            int steps = 0;
            int taintRevisits = 0;
            var visited = new HashSet<int>();

            Type[] typeArgs = owner.IsGenericType ? owner.GetGenericArguments() : null;
            Type[] methodArgs = inst.IsGenericMethod ? inst.GetGenericArguments() : null;

            foreach (IlInstruction ins in body.Instructions)
            {
                steps++;
                if (steps > SafeIlLimits.MaxInstrPerMethod) return null;
                if (!visited.Add(ins.Offset))
                {
                    taintRevisits++;
                    if (taintRevisits > SafeIlLimits.MaxTaintIterations) return null; // 回边/污点不收敛 ⇒ 整模块 Unknown
                }

                ushort op = ins.OpCode;
                switch (op)
                {
                    case Op_LdcI4:
                    case Op_LdcI4_S:
                        Push(stack, ConstInt((int)ins.IntValue)); break;
                    case ushort c when c >= 0x16 && c <= 0x1E:
                        Push(stack, ConstInt(c - 0x16)); break;

                    case Op_Ldloc:
                    case Op_Ldloc_S:
                        {
                            int idx = (int)ins.IntValue;
                            Push(stack, idx >= 0 && idx < locals.Length ? locals[idx] ?? Unknown() : Unknown());
                            break;
                        }
                    case ushort c when c >= 0x06 && c <= 0x09:
                        {
                            int idx = c - 0x06;
                            Push(stack, idx < locals.Length ? locals[idx] ?? Unknown() : Unknown());
                            break;
                        }
                    case Op_Stloc:
                    case Op_Stloc_S:
                        {
                            int idx = (int)ins.IntValue;
                            Label v = Pop(stack);
                            if (idx >= 0 && idx < locals.Length) locals[idx] = v;
                            break;
                        }
                    case ushort c when c >= 0x0A && c <= 0x0D:
                        {
                            int idx = c - 0x0A;
                            Label v = Pop(stack);
                            if (idx < locals.Length) locals[idx] = v;
                            break;
                        }

                    case Op_Ldsfld:
                    case Op_Ldfld:
                        Push(stack, Unknown()); break;

                    case Op_Ldelem_Ref:
                        {
                            Label arr = Pop(stack);
                            Label idx = Pop(stack);
                            if (arr != null && arr.Kind == LabelKind.TargetArray && idx != null && idx.Kind == LabelKind.ConstInt)
                                Push(stack, ResolveArrayElement(idx.Index, s));
                            else
                                Push(stack, Unknown());
                            break;
                        }

                    case Op_Ldftn:
                        {
                            MethodInfo m = ResolveMethod(ins, body, typeArgs, methodArgs) as MethodInfo;
                            if (m != null && ReferenceEquals(m.DeclaringType, owner))
                                Push(stack, Patch(m));
                            else
                                Push(stack, Unknown());
                            break;
                        }

                    case Op_Newobj:
                        {
                            ConstructorInfo ctor = ResolveMethod(ins, body, typeArgs, methodArgs) as ConstructorInfo;
                            if (ctor != null && ctor.DeclaringType != null && ctor.DeclaringType.Name == "HarmonyMethod")
                            {
                                int paramCount = ctor.GetParameters().Length;
                                var args = new Label[paramCount];
                                for (int k = paramCount - 1; k >= 0; k--) args[k] = Pop(stack);
                                MethodInfo patch = null;
                                foreach (Label a in args)
                                    if (a != null && a.Kind == LabelKind.PatchMethod) { patch = a.Patch; break; }
                                Push(stack, HarmonyRef(patch));
                            }
                            else
                            {
                                Push(stack, Unknown());
                            }
                            break;
                        }

                    case Op_Call:
                    case Op_Callvirt:
                        {
                            MethodBase callee = ResolveMethod(ins, body, typeArgs, methodArgs);
                            if (callee == null) { Push(stack, Unknown()); break; }
                            string cn = callee.DeclaringType == null ? "" : callee.DeclaringType.Name;
                            if (ReferenceEquals(callee.DeclaringType, owner) && callee.Name == "Targets")
                            {
                                Push(stack, TargetArray()); break;
                            }
                            if (cn == "Harmony" && callee.Name == "Patch")
                            {
                                HandleHarmonyPatch(stack, bindings, ins.Offset, s);
                                break;
                            }
                            if (cn == "Harmony" && callee.Name == "PatchAll") break; // PatchAll 无逐目标绑定信息
                            if (callee.Name.StartsWith("AddPrefix", StringComparison.Ordinal) ||
                                callee.Name.StartsWith("AddPostfix", StringComparison.Ordinal) ||
                                callee.Name.StartsWith("AddTranspiler", StringComparison.Ordinal) ||
                                callee.Name.StartsWith("AddFinalizer", StringComparison.Ordinal))
                            {
                                HandlePatchProcessorAdd(stack, bindings, ins.Offset, callee.Name);
                                break;
                            }
                            Push(stack, Unknown()); // 其它调用：结果标签保守 Unknown
                            break;
                        }

                    default:
                        // 未识别指令不崩：栈与局部保持现状（保守归因）。
                        break;
                }
            }
            return bindings;
        }

        private static Label Unknown() { return new Label { Kind = LabelKind.Unknown }; }
        private static Label ConstInt(int v) { return new Label { Kind = LabelKind.ConstInt, Index = v }; }
        private static Label Target(MethodBase m) { return new Label { Kind = LabelKind.Target, Method = m }; }
        private static Label TargetArray() { return new Label { Kind = LabelKind.TargetArray }; }
        private static Label Patch(MethodInfo m) { return new Label { Kind = LabelKind.PatchMethod, Patch = m }; }
        private static Label HarmonyRef(MethodInfo patch) { return new Label { Kind = LabelKind.HarmonyRef, Patch = patch }; }

        private static Label Pop(List<Label> st)
        {
            if (st.Count == 0) return Unknown();
            Label v = st[st.Count - 1];
            st.RemoveAt(st.Count - 1);
            return v ?? Unknown();
        }

        private static void Push(List<Label> st, Label v) { st.Add(v ?? Unknown()); }

        private static MethodBase ResolveMethod(IlInstruction ins, IlBody body, Type[] typeArgs, Type[] methodArgs)
        {
            string err;
            MemberInfo member;
            if (!SafeIlReader.TryResolveToken(body, ins, typeArgs, methodArgs, out member, out err)) return null;
            return member as MethodBase;
        }

        private static Label ResolveArrayElement(int index, ModuleState s)
        {
            if (s == null || s.Targets == null || index < 0 || index >= s.Targets.Length) return Unknown();
            MethodBase m = s.Targets[index];
            return m == null ? Unknown() : Target(m);
        }

        private static void HandleHarmonyPatch(List<Label> st, List<InstallBinding> bindings, int offset, ModuleState s)
        {
            // 栈：target, prefix, postfix, transpiler, finalizer（自底向上）；自顶向下弹出。
            Label finalizer = Pop(st);
            Label transpiler = Pop(st);
            Label postfix = Pop(st);
            Label prefix = Pop(st);
            Label target = Pop(st);
            AddBinding(bindings, target, prefix, "Prefix", offset, s);
            AddBinding(bindings, target, postfix, "Postfix", offset, s);
            AddBinding(bindings, target, transpiler, "Transpiler", offset, s);
            AddBinding(bindings, target, finalizer, "Finalizer", offset, s);
        }

        private static void HandlePatchProcessorAdd(List<Label> st, List<InstallBinding> bindings, int offset, string methodName)
        {
            Label harmony = Pop(st); // PatchProcessor 实例（原始方法不可还原 ⇒ Unknown 目标）
            Label processor = Pop(st);
            string stage;
            if (methodName.StartsWith("AddPrefix", StringComparison.Ordinal)) stage = "Prefix";
            else if (methodName.StartsWith("AddPostfix", StringComparison.Ordinal)) stage = "Postfix";
            else if (methodName.StartsWith("AddTranspiler", StringComparison.Ordinal)) stage = "Transpiler";
            else stage = "Finalizer";
            AddBinding(bindings, Unknown(), harmony, stage, offset, null);
        }

        private static void AddBinding(List<InstallBinding> bindings, Label target, Label harmony, string stage, int offset, ModuleState s)
        {
            if (harmony == null || harmony.Kind != LabelKind.HarmonyRef || harmony.Patch == null) return;
            string tk = "";
            if (target != null && target.Kind == LabelKind.Target && target.Method != null)
                tk = NormalizeTargetKey(target.Method);
            bindings.Add(new InstallBinding { TargetKey = tk, Stage = stage, PatchMethod = harmony.Patch, IlOffset = offset });
        }
    }

        public static ModuleSemanticProfile ExtractProfile(ModuleState s)
        {
            var prof = new ModuleSemanticProfile();
            if (s == null) return prof;
            prof.Id = s.Id ?? "";
            prof.Tier = s.Tier;
            prof.IsMeterTimer = prof.Id == "G1";

            if (s.Targets != null)
            {
                for (int i = 0; i < s.Targets.Length; i++)
                {
                    MethodBase m = s.Targets[i];
                    if (m == null) continue;
                    string tk = NormalizeTargetKey(m);
                    prof.TargetKeys.Add(tk);
                    try { prof.TargetMethodIds.Add(m.Module.ModuleVersionId.ToString() + ":" + m.MetadataToken.ToString()); }
                    catch { }
                }
            }
            if (s.Dependencies != null)
            {
                for (int i = 0; i < s.Dependencies.Length; i++)
                {
                    MethodBase m = s.Dependencies[i];
                    if (m == null) continue;
                    string k = NormalizeTargetKey(m);
                    if (!prof.TargetKeys.Contains(k)) prof.WatchKeys.Add(k);
                }
            }

            if (s.PatchClass != null)
            {
                foreach (FieldInfo f in s.PatchClass.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (f.FieldType.Name.StartsWith("ConditionalWeakTable", StringComparison.Ordinal))
                        prof.UsesObjectIdentityCache = true;
                }

                Dictionary<MethodInfo, string> stageMap;
                MethodInfo[] hooks = CollectHookMethods(s.PatchClass, out stageMap);

                // P1-05：Install(Harmony) 调用点静态还原（失败/不收敛 ⇒ installBindings=null，整模块记 Unknown）。
                List<InstallBinding> installBindings = null;
                MethodInfo installMethod = s.PatchClass.GetMethod("Install", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (installMethod != null)
                {
                    installBindings = InstallBindingScanner.Scan(s.PatchClass, installMethod, hooks, s);
                    prof.InstallBindingsParsed = installBindings != null;
                }

                bool anyWrite = false, anySkip = false, anyRes = false, anyTranspiler = false;
                foreach (MethodInfo hm in hooks)
                {
                    string stage = stageMap[hm];
                    if (stage == "Transpiler") anyTranspiler = true;
                    bool writesRes = false;
                    foreach (ParameterInfo p in hm.GetParameters())
                        if (p.Name == "__result" && p.ParameterType.IsByRef) { writesRes = true; break; }
                    bool canSkip, rng, saveId, hostCall;
                    var hf = new HashSet<string>(StringComparer.Ordinal);
                    AnalyzeMethodIl(hm, typeof(Verse.Thing), out canSkip, hf, out rng, out saveId, out hostCall);
                    if (stage != "Prefix") canSkip = false;
                    if (canSkip) anySkip = true;
                    if (writesRes) anyRes = true;
                    if (hf.Count > 0) { anyWrite = true; foreach (string x in hf) prof.HostFieldsWritten.Add(x); }
                    if (hostCall) anyWrite = true;
                    if (rng) prof.ConsumesRngStream = true;
                    if (saveId) prof.WritesSaveIdentity = true;

                    // 绑定来源归因（DESIGN §6.3 #3）：特性 → Install 调用点 →（已知表最后兜底）→ 否则 Unknown。
                    object[] patAttrs = hm.GetCustomAttributes(typeof(HarmonyPatch), false);
                    var boundTargets = new List<string>();
                    for (int a = 0; a < patAttrs.Length; a++)
                    {
                        HarmonyPatch hp = patAttrs[a] as HarmonyPatch;
                        if (hp != null && hp.info != null && hp.info.declaringType != null && !string.IsNullOrEmpty(hp.info.methodName))
                        {
                            MethodBase resolved = AccessTools.Method(hp.info.declaringType, hp.info.methodName, hp.info.argumentTypes);
                            if (resolved != null) boundTargets.Add(NormalizeTargetKey(resolved));
                        }
                    }

                    List<InstallBinding> hookBindings = null;
                    if (installBindings != null)
                    {
                        foreach (InstallBinding b in installBindings)
                        {
                            if (!ReferenceEquals(b.PatchMethod, hm)) continue;
                            if (hookBindings == null) hookBindings = new List<InstallBinding>();
                            hookBindings.Add(b);
                        }
                    }

                    if (boundTargets.Count > 0)
                    {
                        // 来源：HarmonyPatch 特性显式绑定
                        foreach (string bt in boundTargets)
                        {
                            var hs = new HookSemantic
                            {
                                TargetKey = bt,
                                HookName = hm.Name,
                                Stage = stage,
                                CanSkipOriginal = canSkip,
                                WritesResult = writesRes,
                                IsReadOnly = (stage != "Transpiler" && !canSkip && !writesRes && hf.Count == 0 && !hostCall),
                                BindingSource = HookBindingSource.Attribute,
                                BindingIlOffset = 0
                            };
                            ApplyKnownHookHints(prof.Id, hs);
                            prof.Hooks.Add(hs);
                        }
                    }
                    else if (hookBindings != null && hookBindings.Count > 0)
                    {
                        // 来源：Install 调用点还原（目标不可还原的条目暂记 Unknown，由末尾 UnknownHookCount 计数）
                        foreach (InstallBinding b in hookBindings)
                        {
                            bool bound = !string.IsNullOrEmpty(b.TargetKey);
                            var hs = new HookSemantic
                            {
                                TargetKey = bound ? b.TargetKey : "",
                                HookName = hm.Name,
                                Stage = !string.IsNullOrEmpty(b.Stage) ? b.Stage : stage,
                                CanSkipOriginal = canSkip,
                                WritesResult = writesRes,
                                IsReadOnly = (stage != "Transpiler" && !canSkip && !writesRes && hf.Count == 0 && !hostCall),
                                BindingSource = bound ? HookBindingSource.InstallCallSite : HookBindingSource.Unknown,
                                BindingIlOffset = b.IlOffset
                            };
                            ApplyKnownHookHints(prof.Id, hs);
                            prof.Hooks.Add(hs);
                        }
                    }
                    else
                    {
                        // 既无特性、又无 Install 调用点绑定：先暂记 Unknown；ApplyKnownHookBinding 已知表最后兜底，
                        // 仍未归因的条目计入 UnknownHookCount（保守拦截）。
                        var hs = new HookSemantic
                        {
                            TargetKey = "",
                            HookName = hm.Name,
                            Stage = stage,
                            CanSkipOriginal = canSkip,
                            WritesResult = writesRes,
                            IsReadOnly = (stage != "Transpiler" && !canSkip && !writesRes && hf.Count == 0 && !hostCall),
                            BindingSource = HookBindingSource.Unknown,
                            BindingIlOffset = 0
                        };
                        ApplyKnownHookHints(prof.Id, hs);
                        prof.Hooks.Add(hs);
                    }
                }
                prof.IsPureObserver = (!prof.IsMeterTimer && !anyTranspiler && !anyWrite && !anySkip && !anyRes && hooks.Length > 0);
            }

            ApplyKnownHookBinding(prof);
            // 已知表兜底之后，仍未归因到任何目标的钩子计入 UnknownHookCount（DESIGN §6.3 #4）。
            foreach (HookSemantic h in prof.Hooks)
                if (h.BindingSource == HookBindingSource.Unknown) prof.UnknownHookCount++;
            ApplyKnownProfileHints(prof);
            // M6：Stage1 归一化靶键一次预计算，供 CandidateConflictIndices 靶索引复用（与 Evaluate 内 NormalizeKeyString(TargetKeys) 逐条同口径）。
            prof.Stage1TargetKeys = new List<string>();
            foreach (string tk in prof.TargetKeys) prof.Stage1TargetKeys.Add(NormalizeKeyString(tk));
            return prof;
        }

        // 部分模块用 Install(Harmony) 逐目标手工绑定钩子（无 [HarmonyPatch] 特性），
        //   通用提取器在 boundTargets.Count==0 时会把类内所有钩子都归到所有目标上（过度归因）。
        //   下面按各模块 Install() 源码逐条改正：目标方法串 → 该目标真正绑定的补丁方法名。
        //   ⚠ 只删「Install() 里从未绑到该目标」的钩子；不新增、不改写任何阶段语义。
        private static void ApplyKnownHookBinding(ModuleSemanticProfile prof)
        {
            switch (prof.Id)
            {
                case "G2377": // Install: mSsm(SetSizeMode) 只挂 PostfixSsm
                    KeepHooks(prof, "FloatMenuOption::SetSizeMode", "PostfixSsm");
                    break;
                case "G7000": // Install: dereg 只挂 PostfixDeregisterInCell；reg 挂 PrefixRegisterInCell+PostfixRegisterInCell；ctor/ThingAt 各一前缀
                    KeepHooks(prof, "ThingGrid::DeregisterInCell", "PostfixDeregisterInCell");
                    KeepHooks(prof, "ThingGrid::RegisterInCell", "PrefixRegisterInCell,PostfixRegisterInCell");
                    KeepHooks(prof, "ThingGrid::.ctor", "PrefixCtor");
                    KeepHooks(prof, "ThingGrid::ThingAt", "PrefixThingAtDef,PrefixThingAtCategory");
                    break;
                case "G7015": // Install: dereg/reg 只挂 Postfix*；Prefix 属 PathGrid::CalculatedCostAt
                    KeepHooks(prof, "ThingGrid::DeregisterInCell", "PostfixDeregisterInCell");
                    KeepHooks(prof, "ThingGrid::RegisterInCell", "PostfixRegisterInCell");
                    KeepHooks(prof, "CalculatedCostAt", "PrefixCalculatedCostAt");
                    break;
                case "G2450": // Install: CurrentTargetUnderMouse = PrefixCurrentTargetUnderMouse+PostfixCurrentTargetUnderMouse
                    KeepHooks(prof, "Targeter::CurrentTargetUnderMouse", "PrefixCurrentTargetUnderMouse,PostfixCurrentTargetUnderMouse");
                    KeepHooks(prof, "Targeter::OrderVerbForceTarget", "PrefixOrderVerbForceTarget,FinalizerOrderVerbForceTarget");
                    break;
                case "G8012": // Install: mCalc = CalcPrefix+CalcPostfix；NhWatch 属 mNothing
                    KeepHooks(prof, "DangerWatcher::CalculateDangerRating", "CalcPrefix,CalcPostfix");
                    break;
                case "G8050": // Install: 只给 mCalc 挂 Guard+Transpiler；mNothing 从未 Patch
                    KeepHooks(prof, "DangerWatcher::CalculateDangerRating", "Guard,Transpiler");
                    KeepHooks(prof, "NothingHappeningInGame", "");
                    break;
                case "G334": // Install: MClosestTouch = PrefixMemo+PostfixMemo；MCanReach = PrefixScope+FinalizerScope
                    KeepHooks(prof, "GenPath::ResolveClosestTouchPathMode", "PrefixMemo,PostfixMemo");
                    KeepHooks(prof, "Reachability::CanReach(", "PrefixScope,FinalizerScope");
                    break;
                case "G8034": // Install: mIHD = IhdPrefix+IhdPostfix；mCTG = CtgWatch
                    KeepHooks(prof, "InHorDistOf", "IhdPrefix,IhdPostfix");
                    KeepHooks(prof, "ClosestThing_Global", "CtgWatch");
                    break;
                case "N4": // Install: closestGlobal = GlobalPrefix+GlobalFinalizer；closestGlobalReachable 同理；canReach = CanReachPrefix+CanReachPostfix
                    KeepHooks(prof, "ClosestThing_Global(", "GlobalPrefix,GlobalFinalizer");
                    KeepHooks(prof, "ClosestThing_Global_Reachable(", "GlobalReachablePrefix,GlobalReachableFinalizer");
                    KeepHooks(prof, "Reachability::CanReach(", "CanReachPrefix,CanReachPostfix");
                    break;
                case "N7": // Install: t[0](get_ShouldDrawBackground) = BackgroundPrefix；AfterInsert/AfterRemove 属另两个目标
                    KeepHooks(prof, "Message::get_ShouldDrawBackground", "BackgroundPrefix");
                    KeepHooks(prof, "Message::Insert", "AfterInsert");
                    KeepHooks(prof, "Message::Remove", "AfterRemove");
                    break;
                case "R233S1": 
                    KeepHooks(prof, "CurrentEnergyGainRate", "GainPrefix,GainPostfix");
                    KeepHooks(prof, "CurrentStoredEnergy", "StoredPrefix,StoredPostfix");
                    KeepHooks(prof, "HasActivePowerSource", "ActivePrefix,ActivePostfix");
                    KeepHooks(prof, "GameConditionManager::ElectricityDisabled", "CondPrefix,CondPostfix");
                    KeepHooks(prof, "CompPowerTrader::set_PowerOutput", "PowerOutBefore");
                    KeepHooks(prof, "CompPowerTrader::set_PowerOn", "PowerOnBefore");
                    KeepHooks(prof, "ResetPowerVars", "TraderWriteAfter");
                    KeepHooks(prof, "CompPowerTrader::PostDeSpawn", "TraderWriteAfter");
                    KeepHooks(prof, "CompPowerBattery::", "BatteryWriteAfter");
                    KeepHooks(prof, "PowerNet::RegisterAllComponentsOf", "NetWriteAfter");
                    KeepHooks(prof, "PowerNet::DeregisterAllComponentsOf", "NetWriteAfter");
                    KeepHooks(prof, "PowerNet::RegisterConnector", "NetWriteAfter");
                    KeepHooks(prof, "PowerNet::DeregisterConnector", "NetWriteAfter");
                    KeepHooks(prof, "PowerNetManager::DeletePowerNet", "NetGoneAfter");
                    KeepHooks(prof, "MapEvents::Notify_GameConditionAdded", "CondBroadcastAfter");
                    KeepHooks(prof, "MapEvents::Notify_GameConditionRemoved", "CondBroadcastAfter");
                    KeepHooks(prof, "GameConditionManager::ExposeData", "CondExposeAfter");
                    KeepHooks(prof, "StunHandler::", "StunStateAfter");
                    KeepHooks(prof, "CompStunnable::", "StunRefAfter");
                    KeepHooks(prof, "CompPowerTrader::PostSpawnSetup", "StunRefAfter");
                    KeepHooks(prof, "CompPowerBattery::PostSpawnSetup", "StunRefAfter");
                    break;
                case "G812": // Install: m[0] = ElectricityPrefix+ElectricityPostfix；其余三个目标只挂 Postfix
                    KeepHooks(prof, "GameConditionManager::ElectricityDisabled", "ElectricityPrefix,ElectricityPostfix");
                    KeepHooks(prof, "MapEvents::Notify_GameConditionAdded", "InvalidateOnRegister");
                    KeepHooks(prof, "GameConditionManager::OnConditionEnd", "InvalidateOnEnd");
                    KeepHooks(prof, "GameConditionManager::ExposeData", "InvalidateOnExpose");
                    break;
                case "R35": // Install: targets[0]=GetAverage→Transpiler；[1]=AddValue→PrefixAddValue；[2]=Reset→PostfixReset
                    KeepHooks(prof, "SimpleMovingAverage::GetAverage", "Transpiler");
                    KeepHooks(prof, "SimpleMovingAverage::AddValue", "PrefixAddValue");
                    KeepHooks(prof, "SimpleMovingAverage::Reset", "PostfixReset");
                    break;
                case "G742": // Install: add→Transpiler；get→PrefixGetAverage；reset→PostfixReset
                    KeepHooks(prof, "SimpleMovingAverage::AddValue", "Transpiler");
                    KeepHooks(prof, "SimpleMovingAverage::GetAverage", "PrefixGetAverage");
                    KeepHooks(prof, "SimpleMovingAverage::Reset", "PostfixReset");
                    break;
                // ---- P1-05：TextLayout 系（G9004/G9005/G9007/G9008）逐行实读各模块 Install() 实参落表，禁臆造 ----
                case "G9004": // 出处 G9004.cs:229-239 Install()；Targets() :220-227
                    KeepHooks(prof, "TextLayout::IndexAt", "PrefixIndexAt");
                    KeepHooks(prof, "TextLayout::Layout", "PrefixLayout");
                    break;
                case "G9005": // 出处 G9005.cs:133-146 Install()；Targets() :123-131
                    KeepHooks(prof, "TextLayout::LineAt", "PrefixLineAt");
                    KeepHooks(prof, "TextLayout::IndexAt", "TranspilerIndexAt");
                    KeepHooks(prof, "TextLayout::Layout", "PrefixLayout");
                    break;
                case "G9007": // 出处 G9007.cs:149-159 Install()；Targets() :140-147
                    KeepHooks(prof, "TextLayout::LineStartIndex", "PrefixLineStartIndex");
                    KeepHooks(prof, "TextLayout::Layout", "PrefixLayout");
                    break;
                case "G9008": // 出处 G9008.cs:239-250 Install()；Targets() :230-237
                    KeepHooks(prof, "TextLayout::PositionOf", "PrefixPositionOf,TranspilerPositionOf");
                    KeepHooks(prof, "TextLayout::Layout", "PrefixLayout");
                    break;
                case "R06": // Install R06.cs:231-240；Targets R06.cs:209-214（update/tick 共用 Update* 三钩）
                    KeepHooks(prof, "ResourceCounter::", "UpdatePrefix,UpdatePostfix,Finalizer");
                    KeepHooks(prof, "CheckUpdateResource", "CheckPrefix,CheckPostfix");
                    KeepHooks(prof, "ThingGrid::RegisterInCell", "EventRegisterInCell");
                    KeepHooks(prof, "ThingGrid::DeregisterInCell", "EventDeregisterInCell");
                    KeepHooks(prof, "SlotGroup::Notify_AddedCell", "EventCellGained");
                    KeepHooks(prof, "SlotGroup::Notify_LostCell", "EventCellLost");
                    break;
                case "R28": // Install R28.cs:132,136-146；Targets 索引 R28.cs:103-115（m[1] get_PowerOn 刻意不挂，无行）
                    KeepHooks(prof, "PowerNet::PowerNetTick", "TickBefore,TickFault");
                    KeepHooks(prof, "CompPowerTrader::ResetPowerVars", "ResetVarsAfter");
                    KeepHooks(prof, "CompFlickable::set_SwitchIsOn", "FlickAfter");
                    KeepHooks(prof, "CompSchedule::set_Allowed", "ScheduleAfter");
                    KeepHooks(prof, "CompBreakdownable::DoBreakdown", "BrokeAfter");
                    KeepHooks(prof, "CompBreakdownable::Notify_Repaired", "RepairedAfter");
                    KeepHooks(prof, "PowerNet::RegisterAllComponentsOf", "MemberAddAfter");
                    KeepHooks(prof, "PowerNet::DeregisterAllComponentsOf", "MemberRemoveBefore");
                    KeepHooks(prof, "PowerNetManager::RegisterPowerNet", "NetAddAfter");
                    KeepHooks(prof, "PowerNetManager::DeletePowerNet", "NetRemoveBefore");
                    KeepHooks(prof, "PowerNet::DistributeEnergyAmongBatteries", "DistributeBefore");
                    KeepHooks(prof, "CompPowerPlantSolar::get_RoofedPowerOutputFactor", "RoofBefore,RoofAfter");
                    break;
                case "G1531": // Install G1531.cs:205-211；MarkDirty 共用 Discard/ExposeData（Verse.Thing:: 恰中此二目标）
                    KeepHooks(prof, "WorldPawnsTick", "Transpiler");
                    KeepHooks(prof, "Verse.Thing::", "MarkDirty");
                    break;
                case "G9117": // Install G9117.cs:161；单目标 RimWorld.DateReadout::Reset（G9117.cs:104-106,147-151）
                    KeepHooks(prof, "DateReadout::Reset", "Prefix");
                    break;
            }
        }

        private static void KeepHooks(ModuleSemanticProfile prof, string targetSubstr, string hookNames)
        {
            string allow = "," + hookNames + ",";
            for (int i = prof.Hooks.Count - 1; i >= 0; i--)
            {
                HookSemantic h = prof.Hooks[i];
                string hn = h.HookName ?? "";
                bool nameAllowed = allow.IndexOf("," + hn + ",", StringComparison.Ordinal) >= 0;

                if (h.BindingSource == HookBindingSource.Unknown)
                {
                    // 已知表兜底：尚未归因的钩子按表归到本 substr 命中的全目标（保留旧 KeepHooks 按全目标归因的语义）；
                    // 未列入任何表行的钩子保持 Unknown，由末尾 UnknownHookCount 计数。
                    if (!nameAllowed) continue;
                    List<string> matched = null;
                    foreach (string tk in prof.TargetKeys)
                    {
                        if (tk.IndexOf(targetSubstr, StringComparison.Ordinal) < 0) continue;
                        if (matched == null) matched = new List<string>();
                        matched.Add(tk);
                    }
                    if (matched == null) continue;
                    h.TargetKey = matched[0];
                    h.BindingSource = HookBindingSource.KnownTable;
                    for (int k = 1; k < matched.Count; k++)
                    {
                        var copy = new HookSemantic
                        {
                            TargetKey = matched[k],
                            HookName = hn,
                            Stage = h.Stage,
                            CanSkipOriginal = h.CanSkipOriginal,
                            WritesResult = h.WritesResult,
                            IsReadOnly = h.IsReadOnly,
                            HasPairedScope = h.HasPairedScope,
                            HasClampZero = h.HasClampZero,
                            BindingSource = HookBindingSource.KnownTable,
                            BindingIlOffset = 0
                        };
                        foreach (string t in h.ConditionTags) copy.ConditionTags.Add(t);
                        foreach (string t in h.TranspilerSegments) copy.TranspilerSegments.Add(t);
                        prof.Hooks.Add(copy);
                    }
                    continue;
                }

                if (h.TargetKey == null || h.TargetKey.IndexOf(targetSubstr, StringComparison.Ordinal) < 0) continue;
                if (!nameAllowed)
                    prof.Hooks.RemoveAt(i);
                else
                    h.BindingSource = HookBindingSource.KnownTable; // 已知表保留的绑定来源记 KnownTable（DESIGN §6.3 #3）
            }
        }

        private static void ApplyKnownHookHints(string id, HookSemantic hs)
        {
            // 跳过条件标签（只登记源码实读的守卫条件，供控制流阶段判「两个 Prefix 跳过原方法体的条件是否同一谓词」）。
            //   G1468 只在 MapDrawLayer.Visible==false 时 return false；G1348 只在零覆盖节时 return false。
            //   G2450 只在 OrderVerbForceTarget 窗口内（inWindow && memoValid）return false；G2455 只在同帧同参记忆命中时。
            //   G3469 只在 ShouldSatify 命中时 return false；G3491 只在同 tick 记忆命中时。
            if (id == "G1468") { hs.ConditionTags.Add("LayerInvisible"); }
            else if (id == "G1348") { hs.ConditionTags.Add("ZeroCoverage"); }
            else if (id == "G2450" && hs.TargetKey.Contains("CurrentTargetUnderMouse"))
            {
                hs.ConditionTags.Add("ForceTargetWindow");
                // 后缀声明 ref __result 但只读该值写入自有窗口槽（不回写 __result）
                if (hs.Stage == "Postfix") { hs.WritesResult = false; hs.IsReadOnly = true; }
            }
            else if (id == "G2455" && hs.TargetKey.Contains("CurrentTargetUnderMouse"))
            {
                hs.ConditionTags.Add("SameFrameMemo");
                // 后缀只在 __state==0 && __exception==null && pendingValid 时抄 __result 进自有 Memo（不回写 __result）
                if (hs.Stage == "Postfix") { hs.WritesResult = false; hs.IsReadOnly = true; }
            }
            else if (id == "G3469" && hs.TargetKey.Contains("SatifyChemicalDependency")) { hs.ConditionTags.Add("SatifyOpen"); }
            else if (id == "G3491") { hs.ConditionTags.Add("TickMemo"); }   // G3491 各目标前缀守卫都是「同 tick 记忆命中」
            else if (id == "N3" && (hs.TargetKey.Contains("FoodUtility::ShouldBeFedBySomeone") || hs.TargetKey.Contains("RestUtility::CanFallAsleep"))) { hs.ConditionTags.Add("InputClosureMemo"); }   // N3 守卫是「输入闭包快照逐项相等」
            else if (id == "G02" && hs.TargetKey.Contains("JobGiver_Work::TryIssueJobPackage")) { hs.ConditionTags.Add("NegativeMemo"); }

            else if (id == "G2490") { hs.ConditionTags.Add("MarketValue"); hs.ConditionTags.Add("Cleanliness"); }
            else if (id == "G2491") { hs.ConditionTags.Add("Beauty"); hs.ConditionTags.Add("BeautyOutdoors"); }
            else if (id == "G7030")
            {
                hs.ConditionTags.Add("Flammability");
                // StatPostfix 声明 ref __result 但只读该值记进自有表、不回写 __result
                if (hs.Stage == "Postfix" && hs.TargetKey.Contains("GetStatValue")) { hs.WritesResult = false; hs.IsReadOnly = true; }
            }
            else if (id == "G2462" && hs.TargetKey.Contains("GetStatValue")) { hs.ConditionTags.Add("RoomStatWorker"); hs.HasClampZero = true; }
            else if (id == "G2462") { hs.HasClampZero = true; }   // ScopeFinalizer: depth-- 后 if (depth < 0) depth = 0 钳零
            else if (id == "G6902") { hs.TranspilerSegments.Add("SegB"); hs.CanSkipOriginal = false; }
            else if (id == "G6903") { hs.TranspilerSegments.Add("SegEF"); hs.CanSkipOriginal = false; }
            else if (id == "G6904") { hs.TranspilerSegments.Add("SegCD"); hs.CanSkipOriginal = false; }
            else if (id == "G1531") { hs.TranspilerSegments.Add("DeadPoolMoveNext"); }
            else if (id == "G2531") { hs.TranspilerSegments.Add("ShouldAutoTendTo"); }
            else if (id == "G2427") { hs.HasPairedScope = true; hs.HasClampZero = true; }
            else if (id == "G8006" && hs.TargetKey.Contains("DoSingleTick"))
            {
                hs.IsReadOnly = true; hs.CanSkipOriginal = false; hs.WritesResult = false;
            }
            else if (id == "R03" || id == "N16" || id == "G1213")
            {
                hs.IsReadOnly = true; hs.CanSkipOriginal = false; hs.WritesResult = false;
            }
        }

        private static void ApplyKnownProfileHints(ModuleSemanticProfile p)
        {
            if (p.Id == "G318" || p.Id == "G05")
                p.DownstreamCallees.Add("Verse.RegionTraverser::BreadthFirstTraverse(Region,RegionEntryPredicate,RegionProcessor,Int32,RegionType)");
            if (p.Id == "R03" || p.Id == "N16" || p.Id == "G1213")
                p.IsPureObserver = true;
            if (p.Id == "G6994") p.InvalidationDeps["G344"] = true;
            p.SelfStatesWritten.Add("RimLean." + p.Id + ".SelfState");
        }

        private static void Upgrade(ConflictEvaluation ev, CoexistState state, ConflictStage stage, string note)
        {
            ev.StageNotes[(int)stage] = note;
            if ((int)state > (int)ev.State)
            {
                ev.State = state;
                ev.HighestStage = stage;
                ev.Reason = note;
            }
        }

        
        // M6 靶索引化候选生成：返回 others 中与 pending 可能产生非 Coexistable 评估的下标（升序、去重）。
        // 覆盖 Evaluate 九阶段全部 Upgrade 路径（逐项对照 Evaluate 实现）：
        //   Stage1 共享归一化靶键（byNormKey 倒排索引，键=Stage1TargetKeys 预计算值）/ TargetMethodId 交集（byMethodId 倒排索引，含 matchedKeys 路径）；
        //   Stage3 HostFieldsWritten / SelfStatesWritten 交集；
        //   Stage6 ChangesRngCount x ConsumesRngStream、Stage7 WritesSaveIdentity x UsesObjectIdentityCache 交叉旗标；
        //   Stage8 InvalidationDeps 按 Id 断裂联动（双向）；
        //   Stage9 ExternalRedirects 精确键交叉（pending 的 redirect 精确命中 other.TargetKeys，或 other 的 redirect 精确命中 pending.TargetKeys；
        //         归一化共享键情形已由 Stage1 倒排索引覆盖）与任一侧 ModuleVersionMismatchTargets 非空（该侧与任何对都升级）。
        // Stage2/4/5 只在 SharedTargets 非空时升级、Stage8 让渡分支与 Stage2 计时分支均以 hasDirectOverlap 为门，皆被 Stage1 倒排索引覆盖。
        // 等价性：未入选对在 Evaluate 中无任何 Upgrade 路径可达，恒 Coexistable，与原 O(N^2) 全扫逐对结果集一致；入选对由调用方按下标升序逐对 Evaluate，结果串的遇到序不变。
        public static List<int> CandidateConflictIndices(ModuleSemanticProfile pending, List<ModuleSemanticProfile> others)
        {
            var result = new List<int>();
            if (pending == null || others == null || others.Count == 0) return result;
            var chosen = new HashSet<int>();
            // Stage1 倒排索引：归一化靶键 / TargetMethodId -> others 下标
            var byNormKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var byMethodId = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < others.Count; i++)
            {
                ModuleSemanticProfile o = others[i];
                if (o == null) continue;
                foreach (string nk in Stage1KeysOf(o)) AddToIndex(byNormKey, nk, i);
                foreach (string mid in o.TargetMethodIds) AddToIndex(byMethodId, mid, i);
            }
            foreach (string nk in Stage1KeysOf(pending))
            {
                List<int> hit;
                if (byNormKey.TryGetValue(nk, out hit))
                    foreach (int i in hit) if (chosen.Add(i)) result.Add(i);
            }
            foreach (string mid in pending.TargetMethodIds)
            {
                List<int> hit;
                if (byMethodId.TryGetValue(mid, out hit))
                    foreach (int i in hit) if (chosen.Add(i)) result.Add(i);
            }
            // 其余维度逐个直扫（标识集小、每调用 O(N)，无全量 Evaluate 成本）
            bool pendingMismatch = pending.ModuleVersionMismatchTargets.Count > 0;
            var pendingExactKeys = new HashSet<string>(pending.TargetKeys, StringComparer.Ordinal);
            for (int i = 0; i < others.Count; i++)
            {
                if (chosen.Contains(i)) continue;
                ModuleSemanticProfile o = others[i];
                if (o == null) continue;
                bool cand = false;
                if (pendingMismatch || o.ModuleVersionMismatchTargets.Count > 0) cand = true; // Stage9 版本不一致（任一侧非空即升级，与配对无关）
                if (!cand)
                {
                    foreach (string hf in pending.HostFieldsWritten) if (o.HostFieldsWritten.Contains(hf)) { cand = true; break; } // Stage3 写集
                }
                if (!cand)
                {
                    foreach (string sf in pending.SelfStatesWritten) if (o.SelfStatesWritten.Contains(sf)) { cand = true; break; } // Stage3 写集
                }
                if (!cand && ((pending.ChangesRngCount && o.ConsumesRngStream) || (o.ChangesRngCount && pending.ConsumesRngStream))) cand = true; // Stage6 RNG
                if (!cand && ((pending.WritesSaveIdentity && o.UsesObjectIdentityCache) || (o.WritesSaveIdentity && pending.UsesObjectIdentityCache))) cand = true; // Stage7 存档
                if (!cand)
                {
                    bool v;
                    if (o.Id != null && pending.InvalidationDeps.TryGetValue(o.Id, out v) && !v) cand = true; // Stage8 pending->other 断裂
                    else if (pending.Id != null && o.InvalidationDeps.TryGetValue(pending.Id, out v) && !v) cand = true; // Stage8 other->pending 断裂
                }
                if (!cand)
                {
                    foreach (string rk in pending.ExternalRedirects) if (o.TargetKeys.Contains(rk)) { cand = true; break; } // Stage9 pending redirect 精确命中 other 靶
                }
                if (!cand)
                {
                    foreach (string rk in o.ExternalRedirects) if (pendingExactKeys.Contains(rk)) { cand = true; break; } // Stage9 other redirect 精确命中 pending 靶
                }
                if (cand) { chosen.Add(i); result.Add(i); }
            }
            result.Sort();
            return result;
        }

        private static List<string> Stage1KeysOf(ModuleSemanticProfile p)
        {
            if (p.Stage1TargetKeys != null) return p.Stage1TargetKeys;
            var list = new List<string>(p.TargetKeys.Count);
            foreach (string tk in p.TargetKeys) list.Add(NormalizeKeyString(tk));
            return list;
        }

        private static void AddToIndex(Dictionary<string, List<int>> index, string key, int i)
        {
            if (key == null) return;
            List<int> hits;
            if (!index.TryGetValue(key, out hits)) { hits = new List<int>(); index[key] = hits; }
            hits.Add(i);
        }

        public static ConflictEvaluation Evaluate(ModuleSemanticProfile a, ModuleSemanticProfile b,
            Func<string, string, string, bool> legacyExempt)
        {
            var ev = new ConflictEvaluation();
            if (a == null || b == null) return ev;

            // Stage 1: Target overlap (MVID:Token + NormalizedTargetKey + DownstreamCallee)
            var matchedKeys = new HashSet<string>(StringComparer.Ordinal);
            if (a.TargetMethodIds.Count > 0 && b.TargetMethodIds.Count > 0)
            {
                foreach (string mid in a.TargetMethodIds)
                    if (b.TargetMethodIds.Contains(mid)) matchedKeys.Add("id:" + mid);
            }
            var aKeySet = new HashSet<string>(a.TargetKeys, StringComparer.Ordinal);
            for (int i = 0; i < b.TargetKeys.Count; i++)
            {
                string nk = NormalizeKeyString(b.TargetKeys[i]);
                for (int j = 0; j < a.TargetKeys.Count; j++)
                {
                    if (string.Equals(NormalizeKeyString(a.TargetKeys[j]), nk, StringComparison.Ordinal))
                        if (!ev.SharedTargets.Contains(nk)) ev.SharedTargets.Add(nk);
                }
            }
            bool downstreamOverlap = false;
            foreach (string dc in a.DownstreamCallees)
                if (b.DownstreamCallees.Contains(dc)) downstreamOverlap = true;

            bool hasDirectOverlap = ev.SharedTargets.Count > 0 || matchedKeys.Count > 0;
            ev.StageNotes[1] = hasDirectOverlap
                ? "目标交集=" + string.Join("、", ev.SharedTargets.ToArray())
                : (downstreamOverlap ? "间接下游同域(不终止判定,继续②-⑨)" : "目标无直接交集(继续②-⑨检查跨目标语义)");

            // P1-05 保守拦截（DESIGN §6.3 #4）：共享目标且任一模块存在未能归因的钩子 ⇒ 不放宽，
            // 只维持拦截（AdjustTargetOrStage / Target），待未知钩子归因补齐后再放行。
            if (hasDirectOverlap && (a.UnknownHookCount > 0 || b.UnknownHookCount > 0))
                Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.Target, "钩子绑定未知（保守拦截）");

            // Stage 2: PatchStage (Transpiler / Prefix / Postfix / Finalizer orthogonality & meter exemption)
            var targetStageNotes = new List<string>();
            bool allSharedExempted = ev.SharedTargets.Count > 0;
            for (int i = 0; i < ev.SharedTargets.Count; i++)
            {
                string tk = ev.SharedTargets[i];
                bool exempted = legacyExempt != null && legacyExempt(a.Id, b.Id, tk);
                if (!exempted) allSharedExempted = false;

                if (a.IsMeterTimer || b.IsMeterTimer)
                {
                    targetStageNotes.Add(tk + ":计时器与被测者共存(Yieldable)");
                    continue;
                }
                if (a.IsPureObserver || b.IsPureObserver)
                {
                    targetStageNotes.Add(tk + ":纯观测者正交");
                    continue;
                }

                List<HookSemantic> ah = HooksForTarget(a, tk);
                List<HookSemantic> bh = HooksForTarget(b, tk);
                bool aHasTr = HasStage(ah, "Transpiler"), bHasTr = HasStage(bh, "Transpiler");
                bool aHasRt = HasRuntimeStage(ah), bHasRt = HasRuntimeStage(bh);
                bool aRo = AllReadOnly(ah), bRo = AllReadOnly(bh);

                if (aRo || bRo)
                {
                    targetStageNotes.Add(tk + ":只读挂载点正交");
                    continue;
                }
                if (aHasTr && bHasTr)
                {
                    if (HasAnySegments(ah) && HasAnySegments(bh))
                    {
                        if (DisjointTranspilerSegments(ah, bh))
                            targetStageNotes.Add(tk + ":双Transpiler分段正交");
                        else
                            Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.PatchStage,
                                tk + " 双Transpiler改写分段重叠");
                    }
                    else if (!exempted)
                    {
                        Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.PatchStage,
                            tk + " 双Transpiler未分段正交");
                    }
                }
                else if ((aHasTr && !aHasRt && !bHasTr) || (bHasTr && !bHasRt && !aHasTr))
                {
                    targetStageNotes.Add(tk + ":Transpiler×运行期阶段正交");
                }
            }
            if ((a.IsMeterTimer || b.IsMeterTimer) && hasDirectOverlap)
            {
                Upgrade(ev, CoexistState.Yieldable, ConflictStage.PatchStage,
                    "G1细粒度计时与" + (a.IsMeterTimer ? b.Id : a.Id) + "可让渡共存");
            }
            else if (ev.StageNotes[2] == null)
                ev.StageNotes[2] = targetStageNotes.Count > 0 ? string.Join("；", targetStageNotes.ToArray()) : "阶段无直接碰撞";

            
            var hostOverlap = new List<string>();
            foreach (string hf in a.HostFieldsWritten)
                if (b.HostFieldsWritten.Contains(hf)) hostOverlap.Add(hf);
            var selfOverlap = new List<string>();
            foreach (string sf in a.SelfStatesWritten)
                if (b.SelfStatesWritten.Contains(sf)) selfOverlap.Add(sf);

            if (hostOverlap.Count > 0)
            {
                Upgrade(ev, CoexistState.CoreConflict, ConflictStage.WriteSet,
                    "同写宿主字段: " + string.Join(", ", hostOverlap.ToArray()));
            }
            else if (selfOverlap.Count > 0)
            {
                Upgrade(ev, CoexistState.CoreConflict, ConflictStage.WriteSet,
                    "同写共享缓存结构: " + string.Join(", ", selfOverlap.ToArray()));
            }
            else
            {
                ev.StageNotes[3] = "写集不相交";
            }

            // Stage 4: ReturnValue (__result mutual exclusion / filter overlap)
            bool s4Issue = false;
            for (int i = 0; i < ev.SharedTargets.Count; i++)
            {
                string tk = ev.SharedTargets[i];
                List<HookSemantic> ah = HooksForTarget(a, tk);
                List<HookSemantic> bh = HooksForTarget(b, tk);
                bool aWr = WritesAnyResult(ah), bWr = WritesAnyResult(bh);
                if (!aWr || !bWr) continue;

                bool exempted = legacyExempt != null && legacyExempt(a.Id, b.Id, tk);
                HashSet<string> atags = CollectConditionTags(ah);
                HashSet<string> btags = CollectConditionTags(bh);
                if (atags.Count > 0 && btags.Count > 0)
                {
                    bool overlap = false;
                    foreach (string tag in atags) if (btags.Contains(tag)) { overlap = true; break; }
                    if (overlap)
                    {
                        s4Issue = true;
                        Upgrade(ev, CoexistState.CoreConflict, ConflictStage.ReturnValue,
                            tk + " 返回值条件集重叠");
                    }
                }
                else if (!exempted && !a.IsPureObserver && !b.IsPureObserver)
                {
                    s4Issue = true;
                    Upgrade(ev, CoexistState.CoreConflict, ConflictStage.ReturnValue,
                        tk + " 双方写__result且无互斥门证");
                }
            }
            if (!s4Issue && ev.StageNotes[4] == null) ev.StageNotes[4] = "返回值无冲突";

            // Stage 5: ControlFlow (mutual return false skip / unclamped paired Prefix+Postfix)
            bool s5Issue = false;
            for (int i = 0; i < ev.SharedTargets.Count; i++)
            {
                string tk = ev.SharedTargets[i];
                List<HookSemantic> ah = HooksForTarget(a, tk);
                List<HookSemantic> bh = HooksForTarget(b, tk);
                bool exempted = legacyExempt != null && legacyExempt(a.Id, b.Id, tk);
                bool aSkip = AnyCanSkip(ah), bSkip = AnyCanSkip(bh);
                bool aDisjoint = AreConditionTagsDisjoint(ah, bh);

                if (aSkip && bSkip && !aDisjoint)
                {
                    s5Issue = true;
                    Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.ControlFlow,
                        tk + " 双Prefix皆可return false相互截断");
                }
                else if ((aSkip && NeedsClampClosure(bh)) || (bSkip && NeedsClampClosure(ah)))
                {
                    s5Issue = true;
                    Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.ControlFlow,
                        tk + " 跳过原体导致配对Postfix计数未钳回泄漏");
                }
                else if (!exempted && ((aSkip && !AllReadOnly(bh) && !b.IsMeterTimer && HasRuntimeStage(bh) && !b.IsPureObserver)
                      || (bSkip && !AllReadOnly(ah) && !a.IsMeterTimer && HasRuntimeStage(ah) && !a.IsPureObserver)))
                {
                    if (HasSameStagePrefixOverlap(ah, bh) && !aDisjoint)
                    {
                        s5Issue = true;
                        Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.ControlFlow,
                            tk + " 控制流跳过原方法体影响同行挂载点");
                    }
                }
            }
            if (!s5Issue && ev.StageNotes[5] == null) ev.StageNotes[5] = "控制流无截断破坏";

            // Stage 6: RNG (consumption count/order perturbation across targets)
            if ((a.ChangesRngCount && b.ConsumesRngStream) || (b.ChangesRngCount && a.ConsumesRngStream))
            {
                Upgrade(ev, CoexistState.CoreConflict, ConflictStage.Rng,
                    "RNG消耗次数/顺序被改变（跨目标或同一目标干扰随机流）");
            }
            else
            {
                ev.StageNotes[6] = "未采集到改RNG次数特征（本阶段特征未接入）";
            }

            // Stage 7: SaveSemantics (persisted identity or ExposeData/Scribe mutation vs CWT cache)
            if ((a.WritesSaveIdentity && b.UsesObjectIdentityCache) || (b.WritesSaveIdentity && a.UsesObjectIdentityCache))
            {
                Upgrade(ev, CoexistState.CoreConflict, ConflictStage.SaveSemantics,
                    "改写存档对象身份/序列化字段导致对象身份缓存错位");
            }
            else
            {
                ev.StageNotes[7] = "存档语义无冲突";
            }

            // Stage 8: LoadOrder & Invalidation Coupling
            bool brokenLink = false;
            bool val;
            if (a.InvalidationDeps.TryGetValue(b.Id, out val) && !val) brokenLink = true;
            if (b.InvalidationDeps.TryGetValue(a.Id, out val) && !val) brokenLink = true;
            if (brokenLink)
            {
                Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.LoadOrder,
                    "失效联动回调断裂（需补回失效联动，防止陈旧缓存）");
            }
            else if (hasDirectOverlap && !allSharedExempted && ev.State == CoexistState.Coexistable
                     && !a.IsMeterTimer && !b.IsMeterTimer && !a.IsPureObserver && !b.IsPureObserver
                     && !HasVerifiedOrthogonalHooks(a, b, ev.SharedTargets))
            {
                // Unexempted same-target overlap that is neither meter/observer nor proven orthogonal (e.g. duplicate cache modules)
                Upgrade(ev, CoexistState.Yieldable, ConflictStage.LoadOrder,
                    string.Join("、", ev.SharedTargets.ToArray()) + " 未登记同一目标同类优化按序让渡");
            }
            else
            {
                ev.StageNotes[8] = "加载序与失效联动完整";
            }

            // Stage 9: RuntimeBehavior (external redirect / MVID drift)
            bool redirectHit = false;
            foreach (string rk in a.ExternalRedirects)
                if (b.TargetKeys.Contains(rk) || ev.SharedTargets.Contains(rk)) redirectHit = true;
            foreach (string rk in b.ExternalRedirects)
                if (a.TargetKeys.Contains(rk) || ev.SharedTargets.Contains(rk)) redirectHit = true;
            if (a.ModuleVersionMismatchTargets.Count > 0 || b.ModuleVersionMismatchTargets.Count > 0) redirectHit = true;
            if (redirectHit)
            {
                Upgrade(ev, CoexistState.AdjustTargetOrStage, ConflictStage.RuntimeBehavior,
                    "检测到外部调用改写或程序集身份不一致（须改挂载点或让渡）");
            }
            else
            {
                ev.StageNotes[9] = "未采集到外部改写/身份漂移特征（本阶段特征未接入）";
            }

            return ev;
        }

        private static List<HookSemantic> HooksForTarget(ModuleSemanticProfile p, string normalizedTarget)
        {
            var res = new List<HookSemantic>();
            for (int i = 0; i < p.Hooks.Count; i++)
            {
                HookSemantic h = p.Hooks[i];
                if (h.BindingSource == HookBindingSource.Unknown) continue; // Unknown 不归因到任何目标，不进入逐目标比对
                if (string.Equals(NormalizeKeyString(h.TargetKey), normalizedTarget, StringComparison.Ordinal))
                    res.Add(h);
            }
            return res;
        }

        private static bool HasStage(List<HookSemantic> hooks, string stage)
        {
            for (int i = 0; i < hooks.Count; i++) if (hooks[i].Stage == stage) return true;
            return false;
        }

        private static bool HasRuntimeStage(List<HookSemantic> hooks)
        {
            for (int i = 0; i < hooks.Count; i++)
                if (hooks[i].Stage == "Prefix" || hooks[i].Stage == "Postfix" || hooks[i].Stage == "Finalizer") return true;
            return false;
        }

        private static bool AllReadOnly(List<HookSemantic> hooks)
        {
            if (hooks.Count == 0) return false;
            for (int i = 0; i < hooks.Count; i++) if (!hooks[i].IsReadOnly) return false;
            return true;
        }

        private static bool WritesAnyResult(List<HookSemantic> hooks)
        {
            for (int i = 0; i < hooks.Count; i++) if (hooks[i].WritesResult) return true;
            return false;
        }

        private static bool AnyCanSkip(List<HookSemantic> hooks)
        {
            for (int i = 0; i < hooks.Count; i++) if (hooks[i].CanSkipOriginal) return true;
            return false;
        }

        private static bool HasSameStagePrefixOverlap(List<HookSemantic> a, List<HookSemantic> b)
        {
            return HasStage(a, "Prefix") && HasStage(b, "Prefix");
        }

        private static bool NeedsClampClosure(List<HookSemantic> hooks)
        {
            bool hasPre = false, hasPostOrFin = false, clamped = false, paired = false;
            for (int i = 0; i < hooks.Count; i++)
            {
                if (hooks[i].Stage == "Prefix" && (!hooks[i].IsReadOnly || hooks[i].HasPairedScope)) hasPre = true;
                if ((hooks[i].Stage == "Postfix" || hooks[i].Stage == "Finalizer") && (!hooks[i].IsReadOnly || hooks[i].HasPairedScope)) hasPostOrFin = true;
                if (hooks[i].HasPairedScope) paired = true;
                if (hooks[i].HasClampZero) clamped = true;
            }
            return (paired || (hasPre && hasPostOrFin)) && !clamped;
        }
        private static bool HasAnySegments(List<HookSemantic> hooks)
        {
            for (int i = 0; i < hooks.Count; i++)
                if (hooks[i].Stage == "Transpiler" && hooks[i].TranspilerSegments.Count > 0) return true;
            return false;
        }

        private static HashSet<string> CollectConditionTags(List<HookSemantic> hooks)
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < hooks.Count; i++)
                foreach (string t in hooks[i].ConditionTags) s.Add(t);
            return s;
        }

        private static bool AreConditionTagsDisjoint(List<HookSemantic> ah, List<HookSemantic> bh)
        {
            HashSet<string> a = CollectConditionTags(ah);
            HashSet<string> b = CollectConditionTags(bh);
            if (a.Count == 0 || b.Count == 0) return false;
            foreach (string t in a) if (b.Contains(t)) return false;
            return true;
        }

        private static bool DisjointTranspilerSegments(List<HookSemantic> ah, List<HookSemantic> bh)
        {
            var sa = new HashSet<string>(StringComparer.Ordinal);
            var sb = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ah.Count; i++) if (ah[i].Stage == "Transpiler") foreach (string s in ah[i].TranspilerSegments) sa.Add(s);
            for (int i = 0; i < bh.Count; i++) if (bh[i].Stage == "Transpiler") foreach (string s in bh[i].TranspilerSegments) sb.Add(s);
            if (sa.Count == 0 || sb.Count == 0) return false;
            foreach (string s in sa) if (sb.Contains(s)) return false;
            return true;
        }

        private static bool HasVerifiedOrthogonalHooks(ModuleSemanticProfile a, ModuleSemanticProfile b, List<string> shared)
        {
            for (int i = 0; i < shared.Count; i++)
            {
                string tk = shared[i];
                List<HookSemantic> ah = HooksForTarget(a, tk);
                List<HookSemantic> bh = HooksForTarget(b, tk);
                if (AllReadOnly(ah) || AllReadOnly(bh)) continue;
                bool aOnlyTr = HasStage(ah, "Transpiler") && !HasRuntimeStage(ah);
                bool bOnlyTr = HasStage(bh, "Transpiler") && !HasRuntimeStage(bh);
                if (aOnlyTr != bOnlyTr) continue;
                if (AreConditionTagsDisjoint(ah, bh)) continue;
                if (DisjointTranspilerSegments(ah, bh)) continue;
                return false;
            }
            return true;
        }
    }
}
