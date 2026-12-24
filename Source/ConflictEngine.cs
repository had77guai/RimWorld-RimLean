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

        public static ModuleSemanticProfile ExtractProfile(ModuleState s)
        {
            var prof = new ModuleSemanticProfile();
            if (s == null) return prof;
            prof.Id = s.Id ?? "";
            prof.Tier = s.Tier;
            prof.IsMeterTimer = prof.Id == "G1";

            var targetIsVoid = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (s.Targets != null)
            {
                for (int i = 0; i < s.Targets.Length; i++)
                {
                    MethodBase m = s.Targets[i];
                    if (m == null) continue;
                    string tk = NormalizeTargetKey(m);
                    prof.TargetKeys.Add(tk);
                    MethodInfo rmi = m as MethodInfo;
                    targetIsVoid[tk] = (rmi == null || rmi.ReturnType == typeof(void));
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

                    // Bind hook to target(s)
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
                    bool inferredTargets = (boundTargets.Count == 0);
                    if (inferredTargets) boundTargets.AddRange(prof.TargetKeys);

                    for (int t = 0; t < boundTargets.Count; t++)
                    {
                        string bt = boundTargets[t];
                        bool isVoid;
                        bool wr = writesRes && !(inferredTargets && targetIsVoid.TryGetValue(bt, out isVoid) && isVoid);
                        var hs = new HookSemantic
                        {
                            TargetKey = bt,
                            HookName = hm.Name,
                            Stage = stage,
                            CanSkipOriginal = canSkip,
                            WritesResult = wr,
                            IsReadOnly = (stage != "Transpiler" && !canSkip && !wr && hf.Count == 0 && !hostCall)
                        };
                        ApplyKnownHookHints(prof.Id, hs);
                        prof.Hooks.Add(hs);
                    }
                }
                prof.IsPureObserver = (!prof.IsMeterTimer && !anyTranspiler && !anyWrite && !anySkip && !anyRes && hooks.Length > 0);
            }

            ApplyKnownHookBinding(prof);
            ApplyKnownProfileHints(prof);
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
                case "R07":
                case "R27": 
                    KeepHooks(prof, "JobTrackerTickInterval", "TickBefore,TickAfter");
                    KeepHooks(prof, "TryFindAndStartJob", "ScanBefore,StartAfter,ScanAfter");
                    KeepHooks(prof, "JobGiver_Work::TryIssueJobPackage", "WorkBefore,WorkAfter,WorkFault");
                    KeepHooks(prof, "ThinkNode_Tagger::TryIssueJobPackage", "IdleBefore");
                    KeepHooks(prof, "ThinkNode_JobGiver::TryIssueJobPackage", "ErrorIdleBefore");
                    KeepHooks(prof, "TryTakeOrderedJob", "CommandBefore");
                    KeepHooks(prof, "Pawn_JobTracker::StopAll", "CommandBefore");
                    KeepHooks(prof, "Log::Error(", "LogErrorBefore");
                    KeepHooks(prof, "Log::ErrorOnce(", "LogErrorOnceBefore");
                    KeepHooks(prof, "Log::Warning(", "LogWarningBefore");
                    KeepHooks(prof, "Log::WarningOnce(", "LogWarningOnceBefore");
                    KeepHooks(prof, "Log::Message(", "LogMessageBefore");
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
            }
        }

        private static void KeepHooks(ModuleSemanticProfile prof, string targetSubstr, string hookNames)
        {
            string allow = "," + hookNames + ",";
            for (int i = prof.Hooks.Count - 1; i >= 0; i--)
            {
                HookSemantic h = prof.Hooks[i];
                if (h.TargetKey == null || h.TargetKey.IndexOf(targetSubstr, StringComparison.Ordinal) < 0) continue;
                string hn = h.HookName ?? "";
                if (allow.IndexOf("," + hn + ",", StringComparison.Ordinal) < 0)
                    prof.Hooks.RemoveAt(i);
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
            else if (id == "R07" && hs.TargetKey.Contains("JobGiver_Work::TryIssueJobPackage")) { hs.ConditionTags.Add("WorkHoldWindow"); }
            else if (id == "R27" && hs.TargetKey.Contains("JobGiver_Work::TryIssueJobPackage")) { hs.ConditionTags.Add("WorkRetryWindow"); }
            // R07 与 R27 按工作表静态划分域：R07 只认「唯一工作=WorkGiver_CleanFilth」的清扫专责小人，R27 只认其余非紧急工作；
            // 两者在 ThinkNode_Tagger / ThinkNode_JobGiver 的 IdleBefore 只在各自扫描帧（scan）存在时才会 return false ⇒ 守卫域不相交。
            else if (id == "R07" && (hs.TargetKey.Contains("ThinkNode_Tagger::TryIssueJobPackage") || hs.TargetKey.Contains("ThinkNode_JobGiver::TryIssueJobPackage"))) { hs.ConditionTags.Add("CleanOnlyDomain"); }
            else if (id == "R27" && (hs.TargetKey.Contains("ThinkNode_Tagger::TryIssueJobPackage") || hs.TargetKey.Contains("ThinkNode_JobGiver::TryIssueJobPackage"))) { hs.ConditionTags.Add("NonCleanDomain"); }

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
                if (string.Equals(NormalizeKeyString(p.Hooks[i].TargetKey), normalizedTarget, StringComparison.Ordinal))
                    res.Add(p.Hooks[i]);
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
