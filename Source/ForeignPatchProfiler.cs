using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HarmonyLib;

namespace RimLean
{
    /// <summary>补丁通道（DESIGN §12.3：5 值，逐字冻结）。</summary>
    public enum PatchChannel : byte
    {
        Prefix = 0,
        Postfix = 1,
        Transpiler = 2,
        Finalizer = 3,
        Unknown = 4
    }

    /// <summary>画像分析状态（DESIGN §3.6：Complete / Truncated / Opaque）。</summary>
    public enum AnalysisStatus : byte
    {
        Complete = 0,
        Truncated = 1,
        Opaque = 2
    }

    /// <summary>
    /// 外来补丁方法画像（DESIGN §3.1 字段表 + 任务书 §2.2 共 41 字段，字段名逐字冻结）。
    /// 只读补丁方法自身 IL；所有判定 fail-closed（不可归类一律上靠 Unknown / Opaque）。
    /// </summary>
    public sealed class ForeignPatchProfile
    {
        // —— 标识与归属（7 非 bool）——
        public string ProfileKey;
        public PatchChannel Channel;
        public string DeclaringAssemblyName;
        public string DeclaringAssemblyLocation;
        public string PatchClassFullName;
        public string PatchMethodFullName;
        public string HostSha16;

        // —— 规模与耗时（3 非 bool）——
        public int InstrCount;
        public int CalleeExpandedCount;
        public long AnalysisMs;

        // —— 状态与结论（2 非 bool）——
        public AnalysisStatus Status;
        public string OpaqueReason;

        // —— 归属 / 结构（10 bool）——
        public bool IsDynamic;
        public bool IsOwnGeneratedAssembly;
        public bool IsItselfPatched;
        public bool HasExceptionHandlers;
        public bool HasFinallyOnlyEh;
        public bool HasCatchOrFilterOrFaultEh;
        public bool HasBackEdges;
        public bool HasTailCall;
        public bool HasBranchIntoHandler;
        public bool HasUnresolvedTokens;

        // —— 调用与预算（3 bool）——
        public bool HasOpaqueCall;
        public bool CalleeBudgetExceeded;
        public bool CallsHarmonyOrReflection;

        // —— 读侧（3 bool）——
        public bool ReadsTargetInstanceOrArgs;
        public bool ReadsResult;
        public bool ReadsTargetFields;

        // —— 写侧（10 bool）——
        public bool WritesResult;
        public bool WritesRefOrOutArgs;
        public bool WritesTargetFields;
        public bool WritesVanillaExternalFields;
        public bool WritesOwnState;
        public bool CapturesVanillaReference;
        public bool WritesOwnModPrivateStateOnly;
        public bool HasUnattributedWrite;
        public bool TouchesCollectionMutation;
        public bool WritesSaveIdentity;

        // —— 调用族（3 bool）——
        public bool CallsVanillaMutators;
        public bool CallsVanillaDiagnostics;
        public bool CallsRng;

        // —— 辅助位（DESIGN §3.4，非冻结 41 字段）——
        /// <summary>仅 Prefix 且返回 bool 时的“可否跳过原体”保守上界（true = 不能证明恒 true ⇒ 可能 return false）。</summary>
        public bool CanSkipOriginal;
        /// <summary>是否存在任一归类明确的写（供 §3.2 私有状态判定）。</summary>
        public bool HasAnyWrite;
    }

    /// <summary>被调方法在分类阶梯（DESIGN §3.2.1）中的归属。</summary>
    internal enum CallClass : byte
    {
        Other = 0,
        Self = 1,
        Vanilla = 2,
        Diag = 3,
        Rng = 4,
        BclPure = 5,
        BclByRef = 6,
        BclContainer = 7,
        Reflection = 8
    }

    /// <summary>污点抽象值域（DESIGN §3.2：Untainted &lt; OwnNew &lt; Tainted &lt; Unknown，⊔ 取最大）。</summary>
    internal enum TaintCell : byte
    {
        Untainted = 0,
        OwnNew = 1,
        Tainted = 2,
        Unknown = 3
    }

    /// <summary>抽象栈槽的地址标签（DESIGN §3.2 转移表）。</summary>
    internal enum AddrKind : byte
    {
        None = 0,
        Result = 1,
        RefArg = 2,
        TaintedField = 3,
        OwnField = 4,
        VanillaStatic = 5,
        OwnState = 6,
        StateSlot = 7,
        Unknown = 8
    }

    internal sealed class TaintSlot
    {
        public TaintCell T = TaintCell.Untainted;
        public AddrKind A = AddrKind.None;
    }

    internal static class TaintFold
    {
        /// <summary>压入一个抽象栈槽。</summary>
        public static void Push(List<TaintSlot> stack, TaintCell t, AddrKind a)
        {
            stack.Add(new TaintSlot { T = t, A = a });
        }

        /// <summary>污点合流 ⊔（取最大格；Unknown 为顶）。</summary>
        public static TaintCell Join(TaintCell x, TaintCell y)
        {
            return x >= y ? x : y;
        }
    }

    /// <summary>
    /// 陌生补丁行为画像器（DESIGN §3 / §12.1）。只读、无状态副作用（画像缓存除外），
    /// 所有可恢复异常经 <see cref="SafeCatch"/> 隔离；资源类异常原样上抛。
    /// </summary>
    internal static class ForeignPatchProfiler
    {
        /// <summary>画像缓存容量上限（DESIGN §3.5：4096，超限整表清空并计数）。</summary>
        private const int MaxCacheEntries = 4096;
        /// <summary>污点折叠不动点迭代上限（DESIGN §3.2；本轮单趟前向扫描 + 前向合流点快照合并（R6-B1），含回边方法按 taint_no_fixpoint 整体置 Opaque fail-closed，CFG 全不动点迭代留待 T12-B）。</summary>
        private const int MaxTaintIterations = SafeIlLimits.MaxTaintIterations;

        private static readonly Dictionary<string, ForeignPatchProfile> _cache =
            new Dictionary<string, ForeignPatchProfile>(StringComparer.Ordinal);
        // 注：Core.cs:487 的 Gate.Sync 现为 private，本轮不得改 Core.cs；按任务书补充条款回退为本类自有静态锁。
        private static readonly object _cacheLock = new object();
        private static int _cacheHits;
        private static int _cacheMisses;
        private static readonly Dictionary<string, string> _hostHashCache =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>缓存命中次数（诊断对账用）。</summary>
        public static int CacheHits { get { return _cacheHits; } }
        /// <summary>缓存未命中次数。</summary>
        public static int CacheMisses { get { return _cacheMisses; } }
        /// <summary>当前缓存条目数。</summary>
        public static int CacheCount { get { lock (_cacheLock) { return _cache.Count; } } }

        // —— opcode 反射表（与 SafeIlReader 同口径，不手写第二张长度表）——
        private static readonly OpCode[] _oneByte = new OpCode[256];
        private static readonly OpCode[] _twoByte = new OpCode[256];

        static ForeignPatchProfiler()
        {
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort v = unchecked((ushort)op.Value);
                if (v < 0x100) _oneByte[v] = op;
                else if ((v & 0xFF00) == 0xFE00) _twoByte[v & 0xFF] = op;
            }
        }

        private static OpCode ResolveOp(ushort opVal)
        {
            if ((opVal & 0xFF00) == 0xFE00) return _twoByte[opVal & 0xFF];
            return _oneByte[opVal];
        }

        /// <summary>Harmony Patches 字段名 → 通道映射（DESIGN §3 输入约定）。匹配大小写不敏感：Harmony 实际字段为大写复数（Prefixes/Postfixes/Transpilers/Finalizers 及 Inner*），旧小写 switch 恒落 Unknown。</summary>
        public static PatchChannel FromFieldName(string fieldName)
        {
            if (string.IsNullOrEmpty(fieldName)) return PatchChannel.Unknown;
            string n = fieldName.Trim().ToLowerInvariant();
            switch (n)
            {
                case "prefix":
                case "prefixes":
                case "innerprefixes": return PatchChannel.Prefix;
                case "postfix":
                case "postfixes":
                case "innerpostfixes": return PatchChannel.Postfix;
                case "transpiler":
                case "transpilers":
                case "innertranspilers": return PatchChannel.Transpiler;
                case "finalizer":
                case "finalizers":
                case "innerfinalizers": return PatchChannel.Finalizer;
                default: return PatchChannel.Unknown;
            }
        }

        /// <summary>当前时刻刻度（UtcNow 100ns 刻度；跨框架可移植，避免依赖 TickCount64 门面转发）。</summary>
        private static long NowTicks()
        {
            return DateTime.UtcNow.Ticks;
        }

        /// <summary>取补丁方法画像（带缓存；键 = &lt;asmName&gt;:&lt;MetadataToken&gt;|&lt;channel&gt;）。</summary>
        private static int _warmState; // 0=未预热 1=已预热（并发首调时后者让先到者预热，尽力而为）

        private static void WarmUpOnce()
        {
            if (Interlocked.CompareExchange(ref _warmState, 1, 0) != 0) return;
            try
            {
                MethodInfo anchor = typeof(ForeignPatchProfiler).GetMethod("WarmAnchor",
                    BindingFlags.NonPublic | BindingFlags.Static);
                if (anchor == null) return;
                for (int i = 0; i < 4; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var budget = new IlWorkBudget
                    {
                        DeadlineTicks = NowTicks() + SafeIlLimits.BootProfileBudgetMs * TimeSpan.TicksPerMillisecond
                    };
                    IlBody body;
                    if (SafeIlReader.TryDecode(anchor, budget, out body) && body != null)
                    {
                        var ctx = new AnalysisContext
                        {
                            Body = body,
                            SelfAsm = typeof(ForeignPatchProfiler).Assembly,
                            Seen = new HashSet<string>(StringComparer.Ordinal),
                            Depth = 0,
                            Budget = budget
                        };
                        ScanBody(body, new ForeignPatchProfile(), ctx, false);
                    }
                    sw.Stop();
                    if (sw.ElapsedMilliseconds <= 1) break;
                }
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "profiler.warmup");
            }
        }

        private static int WarmAnchor(int a)
        {
            if (a > 0) return WarmCallee(a);
            return 0;
        }

        private static int WarmCallee(int a)
        {
            return a + 1;
        }

        public static ForeignPatchProfile GetProfile(MethodInfo patchMethod, PatchChannel ch)
        {
            Interlocked.Increment(ref CoexistStats.ProfileRequests);
            if (patchMethod == null)
            {
                return new ForeignPatchProfile
                {
                    Channel = ch,
                    Status = AnalysisStatus.Opaque,
                    OpaqueReason = "no_method"
                };
            }

            Assembly asm = patchMethod.DeclaringType != null ? patchMethod.DeclaringType.Assembly : patchMethod.Module.Assembly;
            string key = CacheKeyFor(asm, patchMethod, ch); // R17-B02：键含物理位置/MVID，同简单名不同程序集不串话

            lock (_cacheLock)
            {
                ForeignPatchProfile cached;
                if (_cache.TryGetValue(key, out cached))
                {
                    Interlocked.Increment(ref _cacheHits);
                    Interlocked.Increment(ref CoexistStats.ProfileCacheHits);
                    return cached;
                }
                Interlocked.Increment(ref _cacheMisses);
                Interlocked.Increment(ref CoexistStats.ProfileCacheMisses);
            }

            // 首调 JIT 预热：把解码/扫描路径的冷启动 JIT 成本排除在 PatchProfileSoftMs 软预算之外。
            WarmUpOnce();

            // 全局启动总预算覆写已移除（T14 F3）：旧 1500ms 硬截止会把启动稍慢之后的全部补丁连坐成假 Opaque。现仅保留 Analyze 内的单补丁软预算（PatchProfileSoftMs）。

            var sw = Stopwatch.StartNew();
            var p = new ForeignPatchProfile { Channel = ch, ProfileKey = key };
            try
            {
                Analyze(patchMethod, ch, p);
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "profiler.analyze");
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = "profiler_exception";
            }
            sw.Stop();
            p.AnalysisMs = sw.ElapsedMilliseconds;
            Interlocked.Add(ref CoexistStats.ProfileMs, p.AnalysisMs);
            if (p.Status == AnalysisStatus.Truncated) Interlocked.Increment(ref CoexistStats.ProfileTruncated);
            else if (p.Status == AnalysisStatus.Opaque) Interlocked.Increment(ref CoexistStats.ProfileOpaque);

            lock (_cacheLock)
            {
                if (_cache.Count >= MaxCacheEntries)
                {
                    _cache.Clear();
                    Interlocked.Increment(ref CoexistStats.ProfileCacheFlush);
                }
                _cache[key] = p;
            }
            return p;
        }

        /// <summary>清空画像缓存（DESIGN §3.5；画像只依赖 IL，与配置无关）。</summary>
        public static void ResetCache()
        {
            lock (_cacheLock)
            {
                _cache.Clear();
                _cacheHits = 0;
                _cacheMisses = 0;
            }
            Interlocked.Increment(ref CoexistStats.ProfileCacheFlush);
        }

        /// <summary>诊断单行摘要（供 Probe / 报告；不含口令等敏感串）。</summary>
        public static string Summary(ForeignPatchProfile p)
        {
            if (p == null) return "<null>";
            var sb = new StringBuilder();
            sb.Append(p.PatchMethodFullName ?? "?");
            sb.Append(" [").Append(p.Channel).Append(']');
            sb.Append(" Status=").Append(p.Status);
            if (!string.IsNullOrEmpty(p.OpaqueReason)) sb.Append(" (").Append(p.OpaqueReason).Append(')');
            sb.Append(" writes:").Append(p.WritesOwnState ? "Own" : "-")
                .Append(p.WritesResult ? ",Result" : "")
                .Append(p.WritesTargetFields ? ",TargetField" : "")
                .Append(p.WritesVanillaExternalFields ? ",VanillaField" : "")
                .Append(p.WritesRefOrOutArgs ? ",RefArg" : "")
                .Append(p.TouchesCollectionMutation ? ",Collection" : "")
                .Append(p.HasUnattributedWrite ? ",UnknownWrite" : "");
            if (p.CallsVanillaMutators) sb.Append(" Mutator");
            if (p.CallsHarmonyOrReflection) sb.Append(" Reflection");
            if (p.HasOpaqueCall) sb.Append(" OpaqueCall");
            if (p.CapturesVanillaReference) sb.Append(" Capture");
            return sb.ToString();
        }

        // ============================ 分析主流程 ============================

        private static void Analyze(MethodInfo patchMethod, PatchChannel ch, ForeignPatchProfile p)
        {
            Assembly asm = patchMethod.DeclaringType != null ? patchMethod.DeclaringType.Assembly : patchMethod.Module.Assembly;
            p.DeclaringAssemblyName = asm != null && asm.GetName() != null ? asm.GetName().Name : "?";
            p.DeclaringAssemblyLocation = SafeLocation(asm);
            p.IsDynamic = asm == null || asm.IsDynamic || string.IsNullOrEmpty(p.DeclaringAssemblyLocation);
            try
            {
                p.IsOwnGeneratedAssembly = Gate.OwnsGeneratedAssembly(asm, null);
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "profiler.owns_generated");
                p.IsOwnGeneratedAssembly = false;
            }
            p.PatchClassFullName = patchMethod.DeclaringType != null ? patchMethod.DeclaringType.FullName : "?";
            p.PatchMethodFullName = p.PatchClassFullName + "::" + patchMethod.Name;
            p.HostSha16 = HostHashOf(p.DeclaringAssemblyLocation);

            // 自身被补丁 ⇒ 读到的可能是 detour 后视图，Opaque（DESIGN §3.1 IsItselfPatched）。
            try
            {
                Patches ownInfo = Harmony.GetPatchInfo(patchMethod);
                p.IsItselfPatched = ownInfo != null;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "profiler.get_patchinfo");
                p.IsItselfPatched = false;
            }
            if (p.IsItselfPatched)
            {
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = "itself_patched";
                return;
            }

            var budget = new IlWorkBudget
            {
                DeadlineTicks = NowTicks() + SafeIlLimits.PatchProfileSoftMs * TimeSpan.TicksPerMillisecond
            };
            IlBody body;
            bool decoded = SafeIlReader.TryDecode(patchMethod, budget, out body);
            if (!decoded || body == null)
            {
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = body != null && body.DecodeError != null ? body.DecodeError : "no_body";
                return;
            }
            p.InstrCount = body.Instructions != null ? body.Instructions.Length : 0;

            ClassifyEh(body, p);

            var ctx = new AnalysisContext
            {
                Body = body,
                SelfAsm = asm,
                Seen = new HashSet<string>(StringComparer.Ordinal),
                Depth = 0,
                Budget = budget
            };
            ScanBody(body, p, ctx, false);
            p.CalleeExpandedCount = budget.CalleesExpanded;

            // 未知 opcode 已在解码层置 DecodeError；解码不完整 ⇒ fail-closed。
            if (body.DecodeError != null)
            {
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = body.DecodeError;
                return;
            }
            if (p.HasBranchIntoHandler)
            {
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = "branch_into_handler";
                return;
            }
            // R3-3 B1（DESIGN §3.2 强制不动点）：本轮污点折叠为单趟前向扫描，不做 CFG 回边二次回传；
            // 含回边（循环）的方法在收敛前可能低估污点 ⇒ fail-closed 整体置 Opaque，绝不产出 Complete 画像。
            if (p.HasBackEdges)
            {
                p.Status = AnalysisStatus.Opaque;
                p.OpaqueReason = "taint_no_fixpoint";
                return;
            }
            if (budget.Exhausted)
            {
                p.Status = AnalysisStatus.Truncated;
                p.OpaqueReason = "budget_exhausted";
                return;
            }

            p.CanSkipOriginal = ComputeCanSkipOriginal(patchMethod, ch, body);

            // §3.2 私有状态写严格合取。
            p.HasAnyWrite = p.WritesResult || p.WritesRefOrOutArgs || p.WritesTargetFields ||
                p.WritesVanillaExternalFields || p.WritesOwnState || p.TouchesCollectionMutation ||
                p.HasUnattributedWrite;
            p.WritesOwnModPrivateStateOnly = p.Status == AnalysisStatus.Complete
                && !p.HasOpaqueCall && !p.HasUnresolvedTokens && !p.CalleeBudgetExceeded
                && p.HasAnyWrite && p.WritesOwnState
                && !p.WritesResult && !p.WritesRefOrOutArgs && !p.WritesTargetFields
                && !p.WritesVanillaExternalFields && !p.TouchesCollectionMutation
                && !p.CallsVanillaMutators && !p.CallsHarmonyOrReflection
                && !p.WritesSaveIdentity && !p.CallsRng
                && !p.CapturesVanillaReference && !p.HasUnattributedWrite;
        }

        private static void ClassifyEh(IlBody body, ForeignPatchProfile p)
        {
            ExceptionHandlingClauseInfo[] ehs = body.Eh;
            if (ehs == null || ehs.Length == 0) return;
            p.HasExceptionHandlers = true;
            bool allFinally = true;
            // ExceptionHandlingClauseOptions: Clause=0, Filter=1, Finally=2, Fault=4。
            for (int i = 0; i < ehs.Length; i++)
            {
                if (ehs[i].Kind != (int)ExceptionHandlingClauseOptions.Finally) allFinally = false;
            }
            p.HasFinallyOnlyEh = allFinally;
            // 任一非 Finally 即置位（与 ObservationPostfixCore:2668-2669 同口径，宽限仅 finally-only）。
            for (int i = 0; i < ehs.Length; i++)
            {
                if (ehs[i].Kind != (int)ExceptionHandlingClauseOptions.Finally)
                {
                    p.HasCatchOrFilterOrFaultEh = true;
                    break;
                }
            }
        }

        private sealed class AnalysisContext
        {
            public IlBody Body;
            public Assembly SelfAsm;
            public HashSet<string> Seen;
            public int Depth;
            public IlWorkBudget Budget;
        }

        private sealed class MergeSnap
        {
            public TaintSlot[] Locals;
            public Dictionary<int, TaintSlot> Args;
            public List<TaintSlot> Stack;
        }

        // ============================ 指令扫描 / 污点折叠 ============================

        private static TaintCell ScanBody(IlBody body, ForeignPatchProfile p, AnalysisContext ctx, bool isCallee)
        {
            // R15-B02：被扫方法返回值判定（ret 槽污点仅对返回值方法记录，供 callee 返回溯源）。
            bool methodReturnsValue = false;
            { MethodInfo rmi = body.Method as MethodInfo; if (rmi != null) { try { methodReturnsValue = rmi.ReturnType != typeof(void); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.method_return"); methodReturnsValue = true; } } }
            TaintCell retTaint = TaintCell.Untainted;
            bool retSeenValue = false;
            IlInstruction[] instrs = body.Instructions;
            if (instrs == null) return methodReturnsValue ? TaintCell.Unknown : TaintCell.Untainted;

            Type[] typeArgs = null;
            Type[] methodArgs = null;
            if (body.Method != null)
            {
                if (body.Method.DeclaringType != null && body.Method.DeclaringType.IsGenericType)
                    typeArgs = body.Method.DeclaringType.GetGenericArguments();
                MethodBase mb = body.Method;
                if (!mb.IsGenericMethodDefinition && mb.IsGenericMethod) methodArgs = mb.GetGenericArguments();
            }

            var argSlots = BuildArgSlots(body.Method);
            var locals = new TaintSlot[body.Locals != null ? body.Locals.Length : 0];
            for (int i = 0; i < locals.Length; i++) locals[i] = new TaintSlot();
            var stack = new List<TaintSlot>();

            // EH handler 区间（用于 HasBranchIntoHandler 判定）。
            var handlers = new List<KeyValuePair<int, int>>();
            if (body.Eh != null)
            {
                for (int i = 0; i < body.Eh.Length; i++)
                    handlers.Add(new KeyValuePair<int, int>(body.Eh[i].HandlerOffset, body.Eh[i].HandlerOffset + body.Eh[i].HandlerLength));
            }

            // R6-B1 前向合流（DESIGN §3.2:404）：偏移→下标表 + 分支边快照汇合表（每 ScanBody 调用独立）。
            var idxByOffset = new Dictionary<int, int>(instrs.Length);
            for (int i = 0; i < instrs.Length; i++) idxByOffset[instrs[i].Offset] = i;
            var mergeSnaps = new Dictionary<int, List<MergeSnap>>();
            // R12-N1：EH handler 入口下标→子句Kind（入口处 sim 栈/局部不可信，循环头重置；catch/filter 入口栈含异常对象，finally/fault 空栈）。
            var handlerKinds = new Dictionary<int, int>();
            if (body.Eh != null)
            {
                for (int i = 0; i < body.Eh.Length; i++)
                {
                    int hi;
                    if (idxByOffset.TryGetValue(body.Eh[i].HandlerOffset, out hi)) handlerKinds[hi] = body.Eh[i].Kind;
                }
            }

            for (int idx = 0; idx < instrs.Length; idx++)
            {
                IlInstruction ins = instrs[idx];
                List<MergeSnap> mergeList;
                if (mergeSnaps.TryGetValue(idx, out mergeList))
                {
                    for (int s = 0; s < mergeList.Count; s++) ApplyMergeJoin(mergeList[s], locals, argSlots, stack, p);
                    mergeSnaps.Remove(idx);
                }
                int handlerKind;
                if (handlerKinds.TryGetValue(idx, out handlerKind))
                {
                    // R12-N1：handler 入口重置——布局续扫的栈/局部不可信，整体 Unknown 化 fail-closed（catch/filter 入口另压异常槽，finally/fault 空栈）。
                    stack.Clear();
                    if (handlerKind == 0 || handlerKind == 1) TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None);
                    argSlots = BuildArgSlots(body.Method); // R14-N1：参数槽同步重置，布局续扫写入的干净槽值不得带入 handler
                    for (int li = 0; li < locals.Length; li++) { locals[li].T = TaintCell.Unknown; locals[li].A = AddrKind.Unknown; }
                }
                OpCode op = ResolveOp(ins.OpCode);
                string name = op.Size == 0 ? null : op.Name;
                if (name == null)
                {
                    p.HasUnresolvedTokens = true;
                    continue;
                }

                switch (name)
                {
                    case "nop":
                    case "break":
                        // R7-B01：nop/break 无栈效果，不得压栈（否则合流点深度漂移掩盖真实值流）。
                        break;
                    case "ldnull":
                        TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None);
                        break;
                    case "ldc.i4.0":
                    case "ldc.i4.1":
                    case "ldc.i4.m1":
                    case "ldc.i4.s":
                    case "ldc.i4":
                    case "ldc.i8":
                    case "ldc.r4":
                    case "ldc.r8":
                    case "ldstr":
                        TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None);
                        break;
                    case "dup":
                        if (stack.Count > 0) TaintFold.Push(stack, stack[stack.Count - 1].T, stack[stack.Count - 1].A);
                        break;
                    case "pop":
                        if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        break;

                    case "ldarg.0": case "ldarg.1": case "ldarg.2": case "ldarg.3":
                    case "ldarg.s": case "ldarga.s": case "ldarg":
                    case "ldarga":
                        LoadArg(ins, argSlots, stack, p);
                        break;
                    case "ldloc.0": case "ldloc.1": case "ldloc.2": case "ldloc.3":
                    case "ldloc.s": case "ldloca.s": case "ldloc": case "ldloca":
                        LoadLocal(ins, locals, stack, p);
                        break;
                    case "stloc.0": case "stloc.1": case "stloc.2": case "stloc.3":
                    case "stloc.s": case "stloc":
                        StoreLocal(ins, locals, stack);
                        break;
                    case "starg.s":
                    case "starg":
                        if (stack.Count > 0) { StoreArg(ins, argSlots, stack[stack.Count - 1], p); stack.RemoveAt(stack.Count - 1); } // R9-B01：真实 starg 弹栈
                        break;

                    case "ldfld": ReadField(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "ldsfld": ReadStaticField(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "ldflda": FieldAddress(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "ldsflda": StaticFieldAddress(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "stfld": WriteField(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "stsfld": WriteStaticField(ins, typeArgs, methodArgs, stack, p, ctx); break;

                    case "newobj": NewObj(ins, typeArgs, methodArgs, stack, p, ctx); break;
                    case "call":
                    case "callvirt": Call(ins, typeArgs, methodArgs, stack, p, ctx, name == "callvirt"); break;
                    case "calli":
                        p.HasOpaqueCall = true;
                        break;
                    case "jmp":
                        p.HasOpaqueCall = true; // R12-M02：jmp 跳转目标不可静态确证，按不透明调用收口
                        ClassifyBranch(ins, handlers, p);
                        break;
                    case "throw":
                        p.HasOpaqueCall = true; // R14-B01：throw 传播异常对象（控制流+身份可观察副作用），按不透明收口并弹 1 槽
                        if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        break;
                    case "rethrow":
                        p.HasOpaqueCall = true; // R15-N04：rethrow 传播当前异常（身份/控制流不可见），按不透明收口；栈效果 Pop0/Push0（OpCodes 实测）
                        break;

                    case "stind.i1": case "stind.i2": case "stind.i4": case "stind.i8":
                    case "stind.r4": case "stind.r8": case "stind.ref":
                    case "stobj":
                        WriteThroughAddress(stack, p, 2);
                        break;
                    case "initobj":
                        WriteMemoryBlock(stack, p, 1, true); // R10-N3：initobj 仅 addr 一操作数，按栈顶归类
                        break;
                    case "stelem.i1": case "stelem.i2": case "stelem.i4": case "stelem.i8":
                    case "stelem.r4": case "stelem.r8": case "stelem.ref":
                        WriteElement(stack, p);
                        break;
                    case "cpobj":
                        WriteMemoryBlock(stack, p, 2, false);
                        break;
                    case "cpblk":
                        WriteMemoryBlock(stack, p, 3, false);
                        break;
                    case "initblk":
                        WriteMemoryBlock(stack, p, 3, true); // R10-N4：initblk 真实弹 3
                        break;
                    case "ldelem.i1": case "ldelem.i2": case "ldelem.i4": case "ldelem.i8":
                    case "ldelem.u1": case "ldelem.u2": case "ldelem.u4": case "ldelem.u8":
                    case "ldelem.i": case "ldelem.r4": case "ldelem.r8": case "ldelem.ref":
                        LoadElement(stack);
                        break;
                    case "ldelema":
                        LoadElementAddress(stack);
                        break;

                    case "box":
                    case "unbox.any":
                    case "unbox":
                        break; // 污点格保持原值（DESIGN §3.2）
                    case "ldtoken":
                        TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None);
                        break;
                    case "tail.":
                        p.HasTailCall = true;
                        break;
                    case "ret":
                    case "br": case "br.s": case "brtrue": case "brtrue.s":
                    case "brfalse": case "brfalse.s": case "beq": case "beq.s":
                    case "bge": case "bge.s": case "bgt": case "bgt.s":
                    case "ble": case "ble.s": case "blt": case "blt.s":
                    case "bne.un": case "bne.un.s": case "bge.un": case "bge.un.s":
                    case "bgt.un": case "bgt.un.s": case "ble.un": case "ble.un.s":
                    case "blt.un": case "blt.un.s":
                    case "leave": case "leave.s": case "endfinally":
                        if (name == "ret" && methodReturnsValue) { TaintCell rv = stack.Count > 0 ? stack[stack.Count - 1].T : TaintCell.Unknown; retTaint = retSeenValue ? TaintFold.Join(retTaint, rv) : rv; retSeenValue = true; } // R15-B02：ret 返回槽污点（多 ret 取上界）
                        // R6-B1：分支边快照须按真实 IL 语义弹出条件操作数，否则合流点栈深因漂移恒不等。
                        if (name == "brtrue" || name == "brtrue.s" || name == "brfalse" || name == "brfalse.s")
                        {
                            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        }
                        else if (name.StartsWith("beq") || name.StartsWith("bge") || name.StartsWith("bgt") ||
                                 name.StartsWith("ble") || name.StartsWith("blt") || name.StartsWith("bne"))
                        {
                            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        }
                        ClassifyBranch(ins, handlers, p);
                        RecordForwardEdge(ins.BranchTarget, ins.Offset, idxByOffset, mergeSnaps, locals, argSlots, stack);
                        break;
                    case "switch":
                        if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                        ClassifySwitch(ins, handlers, p);
                        if (ins.SwitchTargets != null)
                        {
                            for (int t = 0; t < ins.SwitchTargets.Length; t++)
                                RecordForwardEdge(ins.SwitchTargets[t], ins.Offset, idxByOffset, mergeSnaps, locals, argSlots, stack);
                        }
                        break;
                    default:
                        // R9-B01：未建模指令按真实栈效果弹压（结果污点取弹出槽上界；无弹出则 Untainted）。
                        ApplyStackEffect(op, stack);
                        break;
                }

                if (ctx.Budget.Steps++ > SafeIlLimits.MaxInstrPerMethod) ctx.Budget.Exhausted = true;
                if (ctx.Budget.DeadlineTicks != 0 && NowTicks() > ctx.Budget.DeadlineTicks)
                    ctx.Budget.Exhausted = true;
            }
            return methodReturnsValue ? (retSeenValue ? retTaint : TaintCell.Unknown) : TaintCell.Untainted; // R15-B02：无 ret 记录的返回值方法按 Unknown fail-closed
        }

        private static TaintSlot CloneSlot(TaintSlot s)
        {
            return s == null ? new TaintSlot { T = TaintCell.Unknown, A = AddrKind.Unknown } : new TaintSlot { T = s.T, A = s.A };
        }

        private static TaintSlot JoinSlot(TaintSlot x, TaintSlot y)
        {
            if (x == null) return CloneSlot(y);
            if (y == null) return CloneSlot(x);
            TaintCell tt = TaintFold.Join(x.T, y.T); // 合流取最大格（Unknown 顶格），DESIGN §3.2:404
            AddrKind aa;
            if (x.A == y.A) aa = x.A;
            else if (x.A == AddrKind.Unknown || y.A == AddrKind.Unknown) aa = AddrKind.Unknown;
            else aa = AddrKind.None;
            return new TaintSlot { T = tt, A = aa };
        }

        // R6-B1：记录前向分支边在分支点的槽位快照，汇合目标处与布局序状态取合流。
        // 回边（target<=src）不记录：含回边方法由 taint_no_fixpoint 整体 Opaque（R3 闸）覆盖。
        private static void RecordForwardEdge(int targetOffset, int srcOffset, Dictionary<int, int> idxByOffset,
            Dictionary<int, List<MergeSnap>> pending, TaintSlot[] locals, Dictionary<int, TaintSlot> args, List<TaintSlot> stack)
        {
            if (targetOffset <= srcOffset) return;
            int ti;
            if (!idxByOffset.TryGetValue(targetOffset, out ti)) return;
            var snap = new MergeSnap();
            snap.Locals = new TaintSlot[locals.Length];
            for (int i = 0; i < locals.Length; i++) snap.Locals[i] = CloneSlot(locals[i]);
            snap.Args = new Dictionary<int, TaintSlot>();
            foreach (KeyValuePair<int, TaintSlot> kv in args) snap.Args[kv.Key] = CloneSlot(kv.Value);
            snap.Stack = new List<TaintSlot>(stack.Count);
            for (int i = 0; i < stack.Count; i++) snap.Stack.Add(CloneSlot(stack[i]));
            List<MergeSnap> list;
            if (!pending.TryGetValue(ti, out list)) { list = new List<MergeSnap>(); pending[ti] = list; }
            list.Add(snap);
        }

        private static void ApplyMergeJoin(MergeSnap snap, TaintSlot[] locals, Dictionary<int, TaintSlot> args, List<TaintSlot> stack, ForeignPatchProfile p)
        {
            if (snap == null) return;
            if (snap.Locals != null)
            {
                int m = Math.Min(locals.Length, snap.Locals.Length);
                for (int i = 0; i < m; i++) locals[i] = JoinSlot(locals[i], snap.Locals[i]);
            }
            if (snap.Args != null)
            {
                foreach (KeyValuePair<int, TaintSlot> kv in snap.Args)
                {
                    TaintSlot cur;
                    if (args.TryGetValue(kv.Key, out cur)) args[kv.Key] = JoinSlot(cur, kv.Value);
                    else args[kv.Key] = CloneSlot(kv.Value);
                }
            }
            if (snap.Stack != null)
            {
                // R9-B01：栈深不等且被丢弃底部槽含 Tainted ⇒ 合流可能掩盖捕获 ⇒ fail-closed 置未归属。
                if (snap.Stack.Count != stack.Count)
                {
                    List<TaintSlot> deeper = snap.Stack.Count > stack.Count ? snap.Stack : stack;
                    int common = Math.Min(snap.Stack.Count, stack.Count);
                    for (int i = 0; i < deeper.Count - common; i++)
                    {
                        if (deeper[i].T == TaintCell.Tainted || deeper[i].T == TaintCell.Unknown) { p.HasUnattributedWrite = true; break; } // R10-N5：Unknown 底部同防
                    }
                }
                // 栈按自顶对齐逐位合流（DESIGN §3.2:404 同深度逐位合并之 sim 口径）：
                // 验证合法 IL 合流点各前驱栈深必等；sim 栈深可因既有宽松建模（如未建模算术 op）漂移（nop/break 已改为不压栈，R7-B01；写指令已按真实栈效果弹栈，R9-B01），
                // 底部多余槽是漂移残留而非值流，丢弃之；公共后缀逐位取上界，值流不被深度错位掩盖。
                int depth = Math.Min(stack.Count, snap.Stack.Count);
                if (depth > 0)
                {
                    var joined = new List<TaintSlot>(depth);
                    for (int i = 0; i < depth; i++)
                    {
                        TaintSlot a = stack[stack.Count - depth + i];
                        TaintSlot b = snap.Stack[snap.Stack.Count - depth + i];
                        joined.Add(JoinSlot(a, b));
                    }
                    stack.Clear();
                    stack.AddRange(joined);
                }
            }
        }

        // R9-B01：按 OpCode.StackBehaviourPush/Pop 调整抽象栈；压入槽污点取弹出槽上界（Addr None）。
        // 枚举成员名按段数计数（Pop1_pop1=弹2、Push1_push1=压2；Varpop 整栈弹），不依赖框架成员集差异。
        private static void ApplyStackEffect(OpCode op, List<TaintSlot> stack)
        {
            string popName = op.StackBehaviourPop.ToString();
            int pops = popName.StartsWith("Var") ? stack.Count : (popName == "Pop0" ? 0 : popName.Split('_').Length); // R14-N7：Varpop/Var_pop 双名兼容
            TaintCell joined = TaintCell.Untainted;
            for (int i = 0; i < pops && stack.Count > 0; i++)
            {
                joined = TaintFold.Join(joined, stack[stack.Count - 1].T);
                stack.RemoveAt(stack.Count - 1);
            }
            string pushName = op.StackBehaviourPush.ToString();
            int pushes = pushName.StartsWith("Var") ? 1 : (pushName == "Push0" ? 0 : pushName.Split('_').Length); // R14-N7：Varpush/Var_push 双名兼容
            for (int i = 0; i < pushes; i++) TaintFold.Push(stack, joined, AddrKind.None);
        }

        // R10-B02：值类型字段可传递持有引用（struct 含 object 字段）——ldfld/stsfld 整值拷贝同样捕获。
        private static bool TypeContainsRef(Type t)
        {
            return TypeContainsRef(t, new HashSet<Type>(), 0);
        }

        private static bool TypeContainsRef(Type t, HashSet<Type> seen, int depth)
        {
            if (t == null || depth > 4) return false;
            if (!t.IsValueType) return true;
            if (!seen.Add(t)) return false;
            FieldInfo[] fs;
            try { fs = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.type_fields"); return true; }
            for (int i = 0; i < fs.Length; i++)
            {
                if (TypeContainsRef(fs[i].FieldType, seen, depth + 1)) return true;
            }
            return false;
        }

        private static Dictionary<int, TaintSlot> BuildArgSlots(MethodBase method)
        {
            var map = new Dictionary<int, TaintSlot>();
            if (method == null) return map;
            ParameterInfo[] ps;
            try { ps = method.GetParameters(); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.get_params"); return map; }
            for (int i = 0; i < ps.Length; i++)
            {
                TaintSlot slot = new TaintSlot();
                string n = ps[i].Name ?? "";
                bool byRef = ps[i].ParameterType.IsByRef;
                if (n == "__instance") { slot.T = TaintCell.Tainted; }
                else if (n == "__result") { slot.T = TaintCell.Tainted; slot.A = AddrKind.Result; }
                else if (n == "__state")
                {
                    slot.T = ps[i].ParameterType.IsValueType ? TaintCell.OwnNew : TaintCell.Tainted;
                    slot.A = AddrKind.StateSlot;
                }
                else if (n == "__runOriginal" || n == "__originalMethod" || n == "__exception" || n == "__args")
                {
                    slot.T = TaintCell.Tainted;
                }
                else if (n.StartsWith("___", StringComparison.Ordinal))
                {
                    slot.T = TaintCell.Tainted;
                    slot.A = AddrKind.TaintedField;
                }
                else
                {
                    slot.T = TaintCell.Tainted;
                    if (byRef) slot.A = AddrKind.RefArg;
                }
                map[i] = slot;
            }
            return map;
        }

        private static void LoadArg(IlInstruction ins, Dictionary<int, TaintSlot> args, List<TaintSlot> stack, ForeignPatchProfile p)
        {
            int idx = (int)ins.IntValue;
            TaintSlot slot;
            if (args.TryGetValue(idx, out slot))
            {
                TaintFold.Push(stack, slot.T, slot.A);
                if (slot.T == TaintCell.Tainted) p.ReadsTargetInstanceOrArgs = true;
                if (slot.A == AddrKind.Result) p.ReadsResult = true;
            }
            else TaintFold.Push(stack, TaintCell.Unknown, AddrKind.Unknown);
        }

        private static void LoadLocal(IlInstruction ins, TaintSlot[] locals, List<TaintSlot> stack, ForeignPatchProfile p)
        {
            int idx = (int)ins.IntValue;
            if (idx >= 0 && idx < locals.Length) TaintFold.Push(stack, locals[idx].T, locals[idx].A);
            else TaintFold.Push(stack, TaintCell.Unknown, AddrKind.Unknown);
        }

        private static void StoreLocal(IlInstruction ins, TaintSlot[] locals, List<TaintSlot> stack)
        {
            int idx = (int)ins.IntValue;
            if (stack.Count == 0 || idx < 0 || idx >= locals.Length) return;
            TaintSlot v = stack[stack.Count - 1];
            locals[idx] = v;
            stack.RemoveAt(stack.Count - 1); // R9-B01：真实 stloc 弹栈
        }

        private static void StoreArg(IlInstruction ins, Dictionary<int, TaintSlot> args, TaintSlot v, ForeignPatchProfile p)
        {
            int idx = (int)ins.IntValue;
            TaintSlot oldSlot;
            AddrKind a = args.TryGetValue(idx, out oldSlot) ? oldSlot.A : AddrKind.Unknown;
            // R12-B01：starg 写形参槽须按旧槽归属落写标志（__result/ref-out/__state 等），不得静默覆盖。
            if (a == AddrKind.Result) p.WritesResult = true;
            else if (a == AddrKind.RefArg) p.WritesRefOrOutArgs = true;
            else if (a == AddrKind.TaintedField) p.WritesTargetFields = true;
            else if (a == AddrKind.VanillaStatic) p.WritesVanillaExternalFields = true;
            else if (a == AddrKind.StateSlot || a == AddrKind.OwnField || a == AddrKind.OwnState)
            {
                p.WritesOwnState = true;
                if (v != null && v.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                else if (v != null && v.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
            }
            else p.HasUnattributedWrite = true;
            args[idx] = v;
        }

        private static void ReadField(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            if (stack.Count == 0) { TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); return; }
            TaintSlot obj = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1); // R10-N2：真实 ldfld 弹对象槽（净 0）
            if (fi == null) { TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); return; }

            bool own = IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            if (obj.T == TaintCell.Tainted)
            {
                p.ReadsTargetFields = true;
                TaintFold.Push(stack, TaintCell.Tainted, AddrKind.None);
            }
            else if (obj.T == TaintCell.OwnNew && own)
            {
                TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.None);
            }
            else if (obj.T == TaintCell.Unknown)
            {
                TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None);
            }
            else
            {
                TaintFold.Push(stack, own ? TaintCell.OwnNew : TaintCell.Tainted, AddrKind.None);
            }
        }

        private static void ReadStaticField(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            if (fi == null) { TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); return; }
            bool own = IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            if (own) ExpandTypeInitializer(fi.DeclaringType, p, ctx); // R15-B01：静态读触发 .cctor
            if (own) TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.None);
            else { p.ReadsTargetFields = true; TaintFold.Push(stack, TaintCell.Tainted, AddrKind.None); }
        }

        private static void FieldAddress(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            if (stack.Count == 0) { TaintFold.Push(stack, TaintCell.Unknown, AddrKind.Unknown); return; }
            TaintSlot obj = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1); // R10-N2：真实 ldflda 弹对象槽（净 0）
            bool own = fi != null && IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            if (obj.T == TaintCell.Tainted) TaintFold.Push(stack, TaintCell.Tainted, AddrKind.TaintedField);
            else if (obj.T == TaintCell.OwnNew && own) TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.OwnField);
            else TaintFold.Push(stack, TaintCell.Unknown, AddrKind.Unknown);
        }

        private static void StaticFieldAddress(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            bool own = fi != null && IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            if (own) ExpandTypeInitializer(fi.DeclaringType, p, ctx); // R15-B01：静态地址同样触发 .cctor
            if (own) TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.OwnField);
            else TaintFold.Push(stack, TaintCell.Tainted, AddrKind.VanillaStatic);
        }

        private static void WriteField(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            if (stack.Count == 0) return;
            TaintSlot value = stack[stack.Count - 1];
            TaintSlot obj = stack.Count > 1 ? stack[stack.Count - 2] : new TaintSlot { T = TaintCell.Unknown };
            bool own = fi != null && IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            bool refType = fi != null && !fi.FieldType.IsValueType;

            if (obj.T == TaintCell.Tainted)
            {
                p.WritesTargetFields = true;
                if (fi != null && IsSaveIdentityField(fi.Name)) p.WritesSaveIdentity = true;
                if (value.T == TaintCell.Tainted && (refType || TypeContainsRef(fi != null ? fi.FieldType : null))) p.CapturesVanillaReference = true;
            }
            else if (obj.T == TaintCell.OwnNew && own)
            {
                p.WritesOwnState = true;
                if (value.T == TaintCell.Tainted && (refType || TypeContainsRef(fi != null ? fi.FieldType : null))) p.CapturesVanillaReference = true;
                else if (value.T == TaintCell.Unknown) p.HasUnattributedWrite = true; // R7-B3 对称守卫
            }
            else if (obj.T == TaintCell.Unknown)
            {
                p.HasUnattributedWrite = true;
            }
            else if (!own)
            {
                p.HasUnattributedWrite = true;
            }
            else
            {
                p.WritesOwnState = true;
                if (value.T == TaintCell.Tainted && (refType || TypeContainsRef(fi != null ? fi.FieldType : null))) p.CapturesVanillaReference = true; // R7-N2 对称
                else if (value.T == TaintCell.Unknown) p.HasUnattributedWrite = true; // R7-B3 对称守卫
            }
            for (int i = 0; i < 2 && stack.Count > 0; i++) stack.RemoveAt(stack.Count - 1); // R9-B01：真实 stfld 弹栈x2
        }

        private static void WriteStaticField(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            FieldInfo fi = ResolveField(ins, typeArgs, methodArgs, p, ctx);
            if (stack.Count == 0) return;
            TaintSlot value = stack[stack.Count - 1];
            bool own = fi != null && IsOwnAssembly(fi.DeclaringType, ctx.SelfAsm);
            bool refType = fi != null && !fi.FieldType.IsValueType;

            if (own) ExpandTypeInitializer(fi.DeclaringType, p, ctx); // R15-B01：静态写同样触发 .cctor
            if (own)
            {
                p.WritesOwnState = true;
                if (value.T == TaintCell.Tainted && (refType || TypeContainsRef(fi != null ? fi.FieldType : null))) p.CapturesVanillaReference = true;
                // R6-B1 合流后值可为 Unknown（多前驱未定）：写入自有静态不得静默归为自有状态写。
                else if (value.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
            }
            else
            {
                p.WritesVanillaExternalFields = true;
                if (fi != null && IsSaveIdentityField(fi.Name)) p.WritesSaveIdentity = true;
            }
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); // R9-B01：真实 stsfld 弹栈
        }

        private static void NewObj(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx)
        {
            MemberInfo member;
            if (!TryResolve(ins, typeArgs, methodArgs, p, ctx, out member)) { TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); return; }
            // R9-B01：真实 newobj 弹构造实参；参数数不可得时整栈弹尽并置未归属（fail-closed）。
            var ctorArgs = new List<TaintSlot>();
            {
                ConstructorInfo ctor = member as ConstructorInfo;
                int pc = -1;
                if (ctor != null)
                {
                    try { pc = ctor.GetParameters().Length; }
                    catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.ctor_params"); }
                }
                if (pc < 0) { ctorArgs.AddRange(stack); stack.Clear(); p.HasUnresolvedTokens = true; }
                else { for (int i = 0; i < pc && stack.Count > 0; i++) { ctorArgs.Add(stack[stack.Count - 1]); stack.RemoveAt(stack.Count - 1); } }
            }
            Type t = member.DeclaringType;
            CallClass cc = Classify(member, t, ctx.SelfAsm, out _);
            // R10-B01：Self/BclContainer 构造实参含 Tainted ⇒ 捕获（镜像 Call 弹参捕获，DESIGN §3.2:399/:408(ii)）；Unknown ⇒ 未归属。
            if (cc == CallClass.Self || cc == CallClass.BclContainer)
            {
                for (int i = 0; i < ctorArgs.Count; i++)
                {
                    TaintSlot a = ctorArgs[i];
                    if (a == null || a.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
                    else if (a.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                }
            }
            switch (cc)
            {
                case CallClass.Self:
                    ExpandTypeInitializer(t, p, ctx); // R15-B01：.cctor 先于 .ctor 执行
                    { ConstructorInfo ctorSelf = member as ConstructorInfo; if (ctorSelf != null) ExpandCallee(ctorSelf, p, ctx); } // R15-B01：.ctor 体展开合并旗标（newobj 结果仍恒 OwnNew）
                    TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.None);
                    break;
                case CallClass.BclPure:
                    TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None);
                    break;
                case CallClass.BclContainer:
                    // 新建 BCL 容器：归补丁自身所有（§3.2 #4 自有状态白名单；R2 备忘 #12 捕获归属另计）。
                    TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.None);
                    break;
                case CallClass.Reflection:
                    p.CallsHarmonyOrReflection = true;
                    p.HasOpaqueCall = true;
                    TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None);
                    break;
                default:
                    // 原版 / 未列名 BCL / 异常族构造 ⇒ 不可见副作用，Opaque（R-06 闭合）。
                    p.HasOpaqueCall = true;
                    TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None);
                    break;
            }
        }

        private static void Call(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            List<TaintSlot> stack, ForeignPatchProfile p, AnalysisContext ctx, bool isVirtual)
        {
            MemberInfo member;
            if (!TryResolve(ins, typeArgs, methodArgs, p, ctx, out member))
            {
                p.HasOpaqueCall = true;
                return;
            }
            MethodBase callee = member as MethodBase;
            if (callee == null) { p.HasOpaqueCall = true; return; }

            // 真虚 / 抽象 / 接口方法分派不可静态定靶 ⇒ Opaque（DESIGN §3.3 · PS-06/PS-07）。
            // 委托 Invoke / DynamicInvoke 同样不可定靶（PS-08）。仅 callvirt 需按虚派发处理；`call` 静态绑定可定靶。
            bool dispatchOpaque = (isVirtual && IsVirtualOrInterface(callee)) || IsDelegateInvoke(callee);
            if (dispatchOpaque)
            {
                p.HasOpaqueCall = true;
                if (IsDelegateInvoke(callee)) p.CallsHarmonyOrReflection = true;
            }

            // R15-B02：callee 返回类型决定是否压栈（void 调用不得留幻影槽污染后续弹栈归属）。
            bool returnsValue = false;
            { MethodInfo cmi = callee as MethodInfo; if (cmi != null) { try { returnsValue = cmi.ReturnType != typeof(void); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.callee_return"); returnsValue = true; } } }
            CallClass cc = Classify(member, callee.DeclaringType, ctx.SelfAsm, out bool isWriteName);
            int paramCount = 0;
            bool hasByRefParam = false;
            try
            {
                ParameterInfo[] ps = callee.GetParameters();
                paramCount = ps.Length;
                for (int pi = 0; pi < ps.Length; pi++) if (ps[pi].ParameterType.IsByRef) { hasByRefParam = true; break; }
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.callee_params"); }
            bool instance = !callee.IsStatic;

            // 弹出实参（含接收者）；保留接收者槽位供容器调用归属判定。
            var popped = new List<TaintSlot>(paramCount + (instance ? 1 : 0));
            for (int i = 0; i < paramCount + (instance ? 1 : 0) && stack.Count > 0; i++)
            {
                TaintSlot a = stack[stack.Count - 1];
                if (a.T == TaintCell.Tainted && cc == CallClass.Self) p.CapturesVanillaReference = true;
                popped.Add(a);
                stack.RemoveAt(stack.Count - 1);
            }
            TaintSlot receiver = instance && popped.Count > 0 ? popped[popped.Count - 1] : null;

            switch (cc)
            {
                case CallClass.Self:
                    { TaintCell srt = dispatchOpaque ? TaintCell.Unknown : ExpandCallee(callee, p, ctx); if (returnsValue) TaintFold.Push(stack, srt, AddrKind.None); } // R15-B01/B02：Self 返回污点溯源；虚派发不可定靶或 void 不压栈
                    break;
                case CallClass.Vanilla:
                    if (!IsReadOnlyVanilla(callee)) p.CallsVanillaMutators = true;
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Tainted, AddrKind.None); // R15-B02：void 原版调用不压栈
                    break;
                case CallClass.Diag:
                    p.CallsVanillaDiagnostics = true;
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None); // R15-B02
                    break;
                case CallClass.Rng:
                    p.CallsRng = true;
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Tainted, AddrKind.None); // R15-B02
                    break;
                case CallClass.BclPure:
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None); // R15-B02
                    break;
                case CallClass.BclByRef:
                    // 按地址归属归类（DESIGN §3.2.1 BclByRef）；逐枚实参槽位按 AddrKind/TaintCell 归属（R4-1 B-1）。
                    ClassifyByRefCall(popped, p);
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); // R15-B02：void ByRef 调用（Enter 等）不压栈

                    break;
                case CallClass.BclContainer:
                    ClassifyContainerCall(receiver, popped, p, isWriteName);
                    if (!isWriteName)
                    {
                        // R7-B2：容器读方法返回值按接收者污点回推（元素溯源），否则读出原版元素再存自有状态不可见。
                        TaintCell rt = receiver == null ? TaintCell.Unknown : receiver.T;
                        if (rt == TaintCell.Tainted) p.ReadsTargetFields = true;
                        if (returnsValue) TaintFold.Push(stack, rt, AddrKind.None); // R15-B02：void 读方（如 CopyTo）不压栈
                        // R9-B02：读方法带 out/ref 实参（或 CopyTo 目标数组）时，Tainted 元素经该槽流入补丁自有状态 = 捕获。
                        if (rt == TaintCell.Tainted && (hasByRefParam || callee.Name == "CopyTo")) p.CapturesVanillaReference = true;
                    }
                    else if (returnsValue) TaintFold.Push(stack, TaintCell.Untainted, AddrKind.None); // R15-B02：容器写方法返回值一律 Untainted
                    break;
                case CallClass.Reflection:
                    p.CallsHarmonyOrReflection = true;
                    // Harmony 自改/探查补丁树仅置反射族位，不强制 Opaque（R1 订正 §3.3）；其余反射置 Opaque。
                    if (!IsHarmonyType(callee.DeclaringType)) p.HasOpaqueCall = true;
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); // R15-B02

                    break;
                default:
                    // 真虚 / 接口 / 委托 Invoke / 未列名第三方 / P/Invoke ⇒ 定靶不可得。
                    p.HasOpaqueCall = true;
                    if (returnsValue) TaintFold.Push(stack, TaintCell.Unknown, AddrKind.None); // R15-B02

                    break;
            }
        }

        private static void ClassifyContainerCall(TaintSlot receiver, List<TaintSlot> popped, ForeignPatchProfile p, bool isWriteName)
        {
            if (receiver == null) { p.HasUnattributedWrite = true; return; }
            if (!isWriteName) return; // 读方法（get_Item / Count / TryGetValue…）纯读，无副作用。
            if (receiver.T == TaintCell.Tainted) p.TouchesCollectionMutation = true;
            else if (receiver.T == TaintCell.OwnNew)
            {
                p.WritesOwnState = true;
                // R6-B1（DESIGN §3.2:408(i) + 01 §2#12）：自身容器写入 Tainted 实参即捕获原版引用。
                if (popped != null)
                {
                    for (int i = 0; i < popped.Count - 1; i++)
                    {
                        if (popped[i] != null && popped[i].T == TaintCell.Tainted) { p.CapturesVanillaReference = true; break; }
                    }
                }
                if (!p.CapturesVanillaReference && popped != null)
                {
                    // R7-B3：Unknown 实参同样不得静默归为自有状态写。
                    for (int i = 0; i < popped.Count - 1; i++)
                    {
                        if (popped[i] != null && popped[i].T == TaintCell.Unknown) { p.HasUnattributedWrite = true; break; }
                    }
                }
            }
            else p.HasUnattributedWrite = true;
        }

        /// <summary>
        /// BclByRef（Interlocked/Volatile/Monitor）实参归属（DESIGN §3.2.1 · R4-1 B-1 闭合）：
        /// 按栈上实参槽位的 AddrKind/TaintCell 归类；传对象本身（非 by-ref 地址）且为 Tainted ⇒ 不透明调用。
        /// 缺参（popped 不足）或空槽一律 fail-closed 记 HasUnattributedWrite。
        /// </summary>
        private static void ClassifyByRefCall(List<TaintSlot> popped, ForeignPatchProfile p)
        {
            if (popped == null || popped.Count == 0) { p.HasUnattributedWrite = true; return; }
            for (int i = 0; i < popped.Count; i++)
            {
                TaintSlot a = popped[i];
                if (a == null) { p.HasUnattributedWrite = true; continue; }
                switch (a.A)
                {
                    case AddrKind.OwnField:
                    case AddrKind.OwnState:
                    case AddrKind.StateSlot:
                        p.WritesOwnState = true;
                        if (a.A == AddrKind.StateSlot && a.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                        else if (a.A == AddrKind.StateSlot && a.T == TaintCell.Unknown) p.HasUnattributedWrite = true; // R9-N1 对称守卫
                        break;
                    case AddrKind.TaintedField:
                        p.WritesTargetFields = true;
                        break;
                    case AddrKind.VanillaStatic:
                        p.WritesVanillaExternalFields = true;
                        break;
                    case AddrKind.Result:
                        p.WritesResult = true;
                        break;
                    case AddrKind.RefArg:
                        p.WritesRefOrOutArgs = true;
                        break;
                    case AddrKind.Unknown:
                        p.HasUnattributedWrite = true;
                        break;
                    default: // AddrKind.None：非 by-ref 槽位（对象本身 / 值）
                        if (a.T == TaintCell.Tainted) p.HasOpaqueCall = true;
                        else if (a.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
                        else if (a.T == TaintCell.OwnNew) p.WritesOwnState = true;
                        break;
                }
            }
        }

        private static void WriteThroughAddress(List<TaintSlot> stack, ForeignPatchProfile p, int popCount)
        {
            if (stack.Count == 0) return;
            TaintSlot value = stack[stack.Count - 1];
            TaintSlot addr = stack.Count > 1 ? stack[stack.Count - 2] : new TaintSlot { T = TaintCell.Unknown, A = AddrKind.Unknown };
            switch (addr.A)
            {
                case AddrKind.Result: p.WritesResult = true; break;
                case AddrKind.RefArg: p.WritesRefOrOutArgs = true; break;
                case AddrKind.TaintedField: p.WritesTargetFields = true; break;
                case AddrKind.OwnField:
                case AddrKind.OwnState:
                    p.WritesOwnState = true;
                    // R6-B1：经自有地址写入 Tainted 值同样是把原版引用存入自有状态（DESIGN §3.2:408(i) stobj）。
                    if (value.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                    else if (value.T == TaintCell.Unknown) p.HasUnattributedWrite = true; // R7-B3 对称守卫
                    break;
                case AddrKind.VanillaStatic: p.WritesVanillaExternalFields = true; break;
                case AddrKind.StateSlot:
                    p.WritesOwnState = true;
                    if (value.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                    else if (value.T == TaintCell.Unknown) p.HasUnattributedWrite = true; // R9-N1 对称守卫
                    break;
                default: p.HasUnattributedWrite = true; break;
            }
            for (int i = 0; i < popCount && stack.Count > 0; i++) stack.RemoveAt(stack.Count - 1); // R9-B01：真实 stind/stobj 弹栈x2、initobj x1
        }

        // R7-B1：元素读取按数组污点回推（与 stelem 写侧对偶，DESIGN §3.2:408 捕获通道读侧）。
        private static void LoadElement(List<TaintSlot> stack)
        {
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); // idx
            TaintSlot arr = stack.Count > 0 ? stack[stack.Count - 1] : null;
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            TaintFold.Push(stack, arr == null ? TaintCell.Unknown : arr.T, AddrKind.None);
        }

        private static void LoadElementAddress(List<TaintSlot> stack)
        {
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); // idx
            TaintSlot arr = stack.Count > 0 ? stack[stack.Count - 1] : null;
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            if (arr == null || arr.T == TaintCell.Unknown) TaintFold.Push(stack, TaintCell.Unknown, AddrKind.Unknown);
            else if (arr.T == TaintCell.Tainted) TaintFold.Push(stack, TaintCell.Tainted, AddrKind.TaintedField);
            else if (arr.T == TaintCell.OwnNew) TaintFold.Push(stack, TaintCell.OwnNew, AddrKind.OwnField);
            else TaintFold.Push(stack, arr.T, AddrKind.None);
        }

        // R10-B02：cpobj/cpblk/initblk 按目标地址归类（dst 为弹出段底部槽；initblk 零初始化无源值）。
        private static void WriteMemoryBlock(List<TaintSlot> stack, ForeignPatchProfile p, int popCount, bool isInit)
        {
            int dstIdx = stack.Count - popCount;
            TaintSlot dst = dstIdx >= 0 ? stack[dstIdx] : new TaintSlot { T = TaintCell.Unknown, A = AddrKind.Unknown };
            TaintSlot src = (!isInit && dstIdx + 1 < stack.Count) ? stack[dstIdx + 1] : null;
            AddrKind a = dst.A;
            if (a == AddrKind.Result) p.WritesResult = true;
            else if (a == AddrKind.RefArg) p.WritesRefOrOutArgs = true;
            else if (a == AddrKind.TaintedField) p.WritesTargetFields = true;
            else if (a == AddrKind.VanillaStatic) p.WritesVanillaExternalFields = true;
            else if (a == AddrKind.OwnField || a == AddrKind.OwnState || a == AddrKind.StateSlot)
            {
                p.WritesOwnState = true;
                if (!isInit && src != null)
                {
                    if (src.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                    else if (src.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
                }
            }
            else p.HasUnattributedWrite = true;
            for (int i = 0; i < popCount && stack.Count > 0; i++) stack.RemoveAt(stack.Count - 1);
        }

        private static void WriteElement(List<TaintSlot> stack, ForeignPatchProfile p)
        {
            if (stack.Count == 0) return;
            // 栈：array, index, value
            TaintSlot arr = stack.Count > 2 ? stack[stack.Count - 3] : new TaintSlot { T = TaintCell.Unknown };
            TaintSlot value = stack[stack.Count - 1];
            if (arr.T == TaintCell.Tainted) p.TouchesCollectionMutation = true;
            else if (arr.T == TaintCell.OwnNew)
            {
                p.WritesOwnState = true;
                // R6-B1（DESIGN §3.2:408(i)）：Tainted 值写入自身数组（stelem）即捕获原版引用。
                if (value != null && value.T == TaintCell.Tainted) p.CapturesVanillaReference = true;
                // R7-B3：Unknown 值（多前驱合流/BclByRef 回推）同样不得静默归为自有状态写。
                else if (value != null && value.T == TaintCell.Unknown) p.HasUnattributedWrite = true;
            }
            else p.HasUnattributedWrite = true;
            for (int i = 0; i < 3 && stack.Count > 0; i++) stack.RemoveAt(stack.Count - 1); // R9-B01：真实 stelem 弹栈x3
        }

        private static void ClassifyBranch(IlInstruction ins, List<KeyValuePair<int, int>> handlers, ForeignPatchProfile p)
        {
            if (ins.Class != IlOperandClass.BranchShort && ins.Class != IlOperandClass.Branch32) return;
            if (ins.BranchTarget >= 0 && ins.BranchTarget <= ins.Offset) p.HasBackEdges = true;
            for (int i = 0; i < handlers.Count; i++)
            {
                if (ins.BranchTarget >= handlers[i].Key && ins.BranchTarget < handlers[i].Value)
                {
                    p.HasBranchIntoHandler = true;
                    break;
                }
            }
        }

        private static void ClassifySwitch(IlInstruction ins, List<KeyValuePair<int, int>> handlers, ForeignPatchProfile p)
        {
            if (ins.SwitchTargets == null) return;
            for (int i = 0; i < ins.SwitchTargets.Length; i++)
            {
                int t = ins.SwitchTargets[i];
                if (t >= 0 && t <= ins.Offset) p.HasBackEdges = true;
                for (int h = 0; h < handlers.Count; h++)
                {
                    if (t >= handlers[h].Key && t < handlers[h].Value) { p.HasBranchIntoHandler = true; return; }
                }
            }
        }

        // ============================ 被调下钻（有界） ============================

        private static TaintCell ExpandCallee(MethodBase callee, ForeignPatchProfile p, AnalysisContext ctx) // R15-B02：返回被扫体 ret 污点合流（不可展开恒 Unknown）
        {
            if (ctx.Depth >= SafeIlLimits.MaxCalleeDepth || ctx.Budget.CalleesExpanded >= SafeIlLimits.MaxCalleeMethods)
            {
                p.CalleeBudgetExceeded = true;
                return TaintCell.Unknown; // R15-B02
            }
            string key;
            try { key = callee.Module.ModuleVersionId + ":" + callee.MetadataToken.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.callee_key"); p.CalleeBudgetExceeded = true; return TaintCell.Unknown; } // R15-B02
            if (!ctx.Seen.Add(key)) return TaintCell.Unknown; // 递归环：返回不可确证，按 Unknown fail-closed（R15-B02）

            var subBudget = new IlWorkBudget
            {
                MaxCallees = ctx.Budget.MaxCallees,
                MaxDepth = ctx.Budget.MaxDepth,
                DeadlineTicks = ctx.Budget.DeadlineTicks
            };
            IlBody body;
            bool ok;
            try { ok = SafeIlReader.TryDecode(callee, subBudget, out body); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.callee_decode"); p.CalleeBudgetExceeded = true; return TaintCell.Unknown; } // R15-B02
            if (!ok || body == null) { p.CalleeBudgetExceeded = true; return TaintCell.Unknown; } // R15-B02

            ctx.Budget.CalleesExpanded++;
            var subCtx = new AnalysisContext
            {
                Body = body,
                SelfAsm = ctx.SelfAsm,
                Seen = ctx.Seen,
                Depth = ctx.Depth + 1,
                Budget = subBudget
            };
            // R15-B01：静态 callee 入口先展开声明类型 .cctor（运行时先于被调体执行）；实例 .ctor 不在此触发（newobj 显式展开）。
            if (callee.IsStatic && !(callee is ConstructorInfo)) ExpandTypeInitializer(callee.DeclaringType, p, ctx);
            var child = new ForeignPatchProfile();
            TaintCell childReturnTaint = ScanBody(body, child, subCtx, true);

            // R2 备忘 #12：callee 的 EH / 未解析 token 向上并入父画像。
            p.HasCatchOrFilterOrFaultEh |= child.HasCatchOrFilterOrFaultEh;
            p.HasUnresolvedTokens |= child.HasUnresolvedTokens;
            p.WritesTargetFields |= child.WritesTargetFields;
            p.WritesVanillaExternalFields |= child.WritesVanillaExternalFields;
            p.WritesOwnState |= child.WritesOwnState;
            p.WritesResult |= child.WritesResult;
            p.WritesRefOrOutArgs |= child.WritesRefOrOutArgs;
            p.TouchesCollectionMutation |= child.TouchesCollectionMutation;
            p.HasUnattributedWrite |= child.HasUnattributedWrite;
            p.CapturesVanillaReference |= child.CapturesVanillaReference;
            p.CallsVanillaMutators |= child.CallsVanillaMutators;
            p.CallsHarmonyOrReflection |= child.CallsHarmonyOrReflection;
            p.HasOpaqueCall |= child.HasOpaqueCall;
            p.WritesSaveIdentity |= child.WritesSaveIdentity;
            p.CallsRng |= child.CallsRng;
            // R10-S2-B01：深链预算/回边/读侧等旗标必须逐项合并，否则截断可被洗白为干净画像。
            p.CalleeBudgetExceeded |= child.CalleeBudgetExceeded;
            p.ReadsTargetFields |= child.ReadsTargetFields;
            p.ReadsResult |= child.ReadsResult;
            p.ReadsTargetInstanceOrArgs |= child.ReadsTargetInstanceOrArgs;
            p.HasBackEdges |= child.HasBackEdges;
            p.HasBranchIntoHandler |= child.HasBranchIntoHandler;
            p.HasExceptionHandlers |= child.HasExceptionHandlers;
            p.HasFinallyOnlyEh |= child.HasFinallyOnlyEh;
            p.HasTailCall |= child.HasTailCall;
            p.IsItselfPatched |= child.IsItselfPatched;
            p.CallsVanillaDiagnostics |= child.CallsVanillaDiagnostics; // R14-N3：诊断位补齐合并
            return childReturnTaint; // R15-B02
        }

        /// <summary>R15-B01：展开自有类型 .cctor（同 Seen/预算口径）。非自有类型或无 .cctor 不展开；取 .cctor 失败按预算超限 fail-closed。</summary>
        private static void ExpandTypeInitializer(Type t, ForeignPatchProfile p, AnalysisContext ctx)
        {
            if (t == null || ctx == null || p == null) return;
            // R16-B01：沿基类链逐级展开自有基类 .cctor（运行时派生类型初始化必先初始化基类）；链在自有程序集外截断。
            for (Type b = t; b != null; b = b.BaseType)
            {
                if (!IsOwnAssembly(b, ctx.SelfAsm)) break;
                ConstructorInfo cctor;
                try { cctor = b.TypeInitializer; }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.cctor_get"); p.CalleeBudgetExceeded = true; return; }
                if (cctor != null) ExpandCallee(cctor, p, ctx);
            }
        }

        // ============================ 分类阶梯（DESIGN §3.2.1） ============================

        // R17-B02：画像缓存键。物理程序集用 Location 区分（同简单名不同路径不同键）；动态程序集用简单名+MVID。
        private static string CacheKeyFor(Assembly asm, MethodBase method, PatchChannel ch)
        {
            string idPart;
            string loc = SafeLocation(asm);
            if (!string.IsNullOrEmpty(loc)) idPart = loc;
            else
            {
                string mvid = "?";
                try { if (asm != null && asm.ManifestModule != null) mvid = asm.ManifestModule.ModuleVersionId.ToString(); }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.cachekey_mvid"); }
                string an = "?";
                try { if (asm != null && asm.GetName() != null && asm.GetName().Name != null) an = asm.GetName().Name; }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.cachekey_asmname"); }
                idPart = "dyn:" + an + ":" + mvid;
            }
            string tok = "?";
            try { tok = method.MetadataToken.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.cachekey_token"); }
            return idPart + "|" + tok + "|" + (byte)ch;
        }

        // R18-B01：名单分支程序集身份校验（真 BCL 程序集 / Unity 模块程序集）。身份不符落 Other 不透明（跨程序集同名伪装不得借纯名单藏写；同简单名伪造本体仍属 §7.3 非声称残差）。
        private static bool IsGenuineBclAssembly(Assembly a)
        {
            if (a == null) return false;
            return a == typeof(object).Assembly || a == typeof(System.Collections.Generic.List<int>).Assembly || a == typeof(System.Text.StringBuilder).Assembly;
        }

        private static bool IsUnityEngineAssembly(Assembly a)
        {
            if (a == null) return false;
            string n = a.GetName() != null ? a.GetName().Name : null;
            // R19-B01：真模块简单名封闭集（旧版单程序集 UnityEngine / 新版 CoreModule，Debug 与 Mathf 均存活于此）；任意 UnityEngine.* 前缀命名不放行（同名伪造本体属 §7.3 残差）。
            return n == "UnityEngine" || n == "UnityEngine.CoreModule";
        }

        private static CallClass Classify(MemberInfo member, Type dt, Assembly selfAsm, out bool isWriteName)
        {
            isWriteName = false;
            if (dt == null) return CallClass.Other;
            string full = dt.FullName ?? dt.Name;
            string ns = dt.Namespace ?? "";
            string name = member.Name;
            isWriteName = IsContainerWriteName(name);

            // 反射 / 动态发码 / Harmony 族（含 R2 备忘 #5：Type.GetType(string)）。反射前置：自有程序集内的反射族类型亦不得因 Self 展开被洗白。
            if (IsReflectionNamespace(ns) || IsReflectionMethod(full, name) || IsHarmonyType(dt))
                return CallClass.Reflection;
            // R17-B01：Self 居首（DESIGN §3.2.1）——补丁程序集自带同名 System.Math/Verse.Log/List 等伪装类型必须展开审体，不得按全名落入纯名单分支。
            if (IsOwnAssembly(dt, selfAsm)) return CallClass.Self;
            if (full == "Verse.Log")
            {
                if (IsVanillaAssembly(dt.Assembly)) return CallClass.Diag;
                return CallClass.Other; // R18-B01：伪装 Verse.Log（非原版程序集）不透明
            }
            if (full == "UnityEngine.Debug")
            {
                if (IsUnityEngineAssembly(dt.Assembly)) return CallClass.Diag;
                return CallClass.Other; // R18-B01
            }
            if (full == "System.Diagnostics.Stopwatch")
            {
                if (dt.Assembly == typeof(System.Diagnostics.Stopwatch).Assembly) return CallClass.Diag;
                return CallClass.Other; // R18-B01
            }
            if (full == "System.Diagnostics.Debug")
            {
                if (dt.Assembly == typeof(System.Diagnostics.Debug).Assembly) return CallClass.Diag;
                return CallClass.Other; // R18-B01
            }
            if (full == "Verse.Rand")
            {
                if (IsVanillaAssembly(dt.Assembly)) return CallClass.Rng;
                return CallClass.Other; // R18-B01
            }
            if (full == "System.Threading.Interlocked" || full == "System.Threading.Volatile" || full == "System.Threading.Monitor")
            {
                if (IsGenuineBclAssembly(dt.Assembly)) return CallClass.BclByRef;
                return CallClass.Other; // R18-B01
            }
            if (IsContainerType(dt))
            {
                if (dt.IsArray || IsGenuineBclAssembly(dt.Assembly)) return CallClass.BclContainer;
                return CallClass.Other; // R18-B01：伪装容器类型不透明
            }
            if (IsBclPure(dt, name))
            {
                if (full == "UnityEngine.Mathf")
                {
                    if (IsUnityEngineAssembly(dt.Assembly)) return CallClass.BclPure;
                    return CallClass.Other; // R18-B01
                }
                if (IsGenuineBclAssembly(dt.Assembly)) return CallClass.BclPure;
                return CallClass.Other; // R18-B01：伪装纯类不透明
            }

            if (IsVanillaAssembly(dt.Assembly)) return CallClass.Vanilla;
            return CallClass.Other;
        }

        private static bool IsReadOnlyVanilla(MethodBase callee)
        {
            string n = callee.Name;
            // R1 硬规则：set_ / 事件订阅 / 集合写名单一律不得判只读。
            if (n.StartsWith("set_", StringComparison.Ordinal) ||
                n.StartsWith("add_", StringComparison.Ordinal) ||
                n.StartsWith("remove_", StringComparison.Ordinal)) return false;
            if (n == "Add" || n == "Remove" || n == "Clear" || n == "Insert" || n == "Set" ||
                n == "AddRange" || n == "Enqueue" || n == "Dequeue" || n == "Push" || n == "Pop" ||
                n == "Sort" || n == "Reverse" || n == "Resize") return false;
            // 读取器 / 运算符视为只读（与现行 ReadOnlyTarget:1601 同口径）。
            if (n.StartsWith("get_", StringComparison.Ordinal) || n.StartsWith("op_", StringComparison.Ordinal)) return true;
            // 不可判 ⇒ 保守按非只读（fail-closed）。
            return false;
        }

        private static bool IsVirtualOrInterface(MethodBase callee)
        {
            MethodInfo mi = callee as MethodInfo;
            if (mi == null) return false;
            Type dt = mi.DeclaringType;
            if (dt == null) return false;
            // 接口方法 / 抽象方法 / 可被覆写的虚方法（非 final）⇒ 分派不可静态定靶。
            // final 的虚方法（如 List<T>.get_Count 的 sealed override）不可再覆写，静态绑定可定靶，不计 Opaque。
            return dt.IsInterface || mi.IsAbstract || (mi.IsVirtual && !mi.IsFinal);
        }

        private static bool IsDelegateInvoke(MethodBase callee)
        {
            Type dt = callee.DeclaringType;
            if (dt == null) return false;
            if (typeof(Delegate).IsAssignableFrom(dt)) return callee.Name == "Invoke" || callee.Name == "DynamicInvoke";
            return callee.Name == "DynamicInvoke";
        }

        // ============================ 白名单表 ============================

        private static readonly HashSet<string> _pureTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.Math", "System.MathF", "UnityEngine.Mathf", "System.Guid", "System.TimeSpan",
            "System.DateTime", "System.ValueTuple", "System.Nullable`1", "System.Enum",
            "System.Int32", "System.Int64", "System.Single", "System.Double", "System.Decimal",
            "System.Byte", "System.Boolean", "System.Collections.Generic.EqualityComparer`1",
            "System.Object", "System.ValueType" // R15-B01：隐式基类 ctor（Object/ValueType）展开不得把每次 newobj 染 Opaque；GetType 由 IsBclPure 显式排除（R16-N04）
        };

        private static bool IsBclPure(Type dt, string methodName)
        {
            if (dt == null) return false;
            if (methodName == "GetType") return false; // R16-N04：System.Object.GetType 不在反射名单，纯类口径显式排除（落 Other 不透明）
            string full = dt.FullName ?? dt.Name;
            if (_pureTypeNames.Contains(full)) return true;
            if (full == "System.String")
            {
                return methodName == "Concat" || methodName == "Format" || methodName == "IsNullOrEmpty" ||
                    methodName == "IsNullOrWhiteSpace" || methodName == "Equals" || methodName.StartsWith("op_", StringComparison.Ordinal);
            }
            return false;
        }

        private static bool IsContainerType(Type dt)
        {
            if (dt == null) return false;
            if (dt.IsArray) return true;
            Type def = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
            string n = def.FullName ?? def.Name;
            return n == "System.Collections.Generic.List`1" || n == "System.Collections.Generic.HashSet`1" ||
                n == "System.Collections.Generic.Dictionary`2" || n == "System.Collections.Generic.Queue`1" ||
                n == "System.Collections.Generic.Stack`1" || n == "System.Collections.Generic.LinkedList`1" ||
                n == "System.Text.StringBuilder";
        }

        /// <summary>容器写方法名（读方法 get_Item/Count/TryGetValue/Contains 不计写）。</summary>
        private static bool IsContainerWriteName(string name)
        {
            switch (name)
            {
                case "Add": case "Remove": case "RemoveAt": case "Clear": case "Insert":
                case "Set": case "AddRange": case "Enqueue": case "Dequeue":
                case "Push": case "Pop": case "Sort": case "Reverse": case "Resize":
                case "Append": case "AppendLine": case "EnsureCapacity": case "set_Item":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsReflectionNamespace(string ns)
        {
            return ns == "System.Reflection" || ns == "System.Reflection.Emit" ||
                ns == "System.Linq.Expressions" || ns == "MonoMod";
        }

        private static bool IsReflectionMethod(string typeFullName, string methodName)
        {
            if (typeFullName == "System.Type") return methodName == "GetType" || methodName == "InvokeMember";
            return methodName == "Invoke" || methodName == "DynamicInvoke" || methodName == "InvokeMember" ||
                methodName == "SetValue" || methodName == "GetValue" || methodName == "CreateInstance" ||
                methodName == "Traverse";
        }

        private static bool IsHarmonyType(Type dt)
        {
            if (dt == null) return false;
            string ns = dt.Namespace ?? "";
            return ns == "HarmonyLib";
        }

        // ============================ 归属 / 字段判定辅助 ============================

        private static bool IsOwnAssembly(Type dt, Assembly selfAsm)
        {
            if (dt == null || selfAsm == null) return false;
            try { return dt.Assembly == selfAsm; }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.own_asm"); return false; }
        }

        private static bool IsVanillaAssembly(Assembly asm)
        {
            if (asm == null) return false;
            try
            {
                string n = asm.GetName() != null ? asm.GetName().Name : "";
                return n == "Assembly-CSharp" || n == "Assembly-CSharp-firstpass";
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.vanilla_asm"); return false; }
        }

        /// <summary>存档身份字段名集合（口径同 ConflictEngine.cs:328：thingIDNumber）。</summary>
        private static bool IsSaveIdentityField(string fieldName)
        {
            return fieldName == "thingIDNumber";
        }

        private static FieldInfo ResolveField(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            ForeignPatchProfile p, AnalysisContext ctx)
        {
            MemberInfo member;
            if (!TryResolve(ins, typeArgs, methodArgs, p, ctx, out member)) return null;
            return member as FieldInfo;
        }

        private static bool TryResolve(IlInstruction ins, Type[] typeArgs, Type[] methodArgs,
            ForeignPatchProfile p, AnalysisContext ctx, out MemberInfo member)
        {
            member = null;
            if (ins.Class != IlOperandClass.Token && ins.Class != IlOperandClass.String && ins.Class != IlOperandClass.Sig)
                return true;
            IlBody body = ctx != null ? ctx.Body : null;
            string error;
            bool ok = SafeIlReader.TryResolveToken(body, ins, typeArgs, methodArgs, out member, out error);
            if (!ok)
            {
                p.HasUnresolvedTokens = true;
                return false;
            }
            return true;
        }

        private static string SafeLocation(Assembly asm)
        {
            if (asm == null) return "";
            try { return asm.IsDynamic ? "" : asm.Location ?? ""; }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "profiler.asm_loc"); return ""; }
        }

        private static string HostHashOf(string location)
        {
            if (string.IsNullOrEmpty(location)) return "";
            lock (_cacheLock)
            {
                string cached;
                if (_hostHashCache.TryGetValue(location, out cached)) return cached;
            }
            try
            {
                using (var fs = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var sha = SHA256.Create())
                {
                    byte[] digest = sha.ComputeHash(fs);
                    var sb = new StringBuilder(16);
                    for (int i = 0; i < 8; i++) sb.Append(digest[i].ToString("x2"));
                    string hex = sb.ToString();
                    lock (_cacheLock) { _hostHashCache[location] = hex; }
                    return hex;
                }
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "profiler.host_hash");
                return "";
            }
        }

        // ============================ CanSkipOriginal（DESIGN §3.4） ============================

        private const int SkipTopBottom = 0;      // 尚未到达
        private const int SkipTopUnknown = 1;    // 栈顶/局部槽非"恒真常量"（含常量 0 / 参数 / 字段 / 调用 / 合流到非常量）
        private const int SkipTopConstTrue = 2;  // 栈顶/局部槽为恒非零常量（ldc.i4.1..8 / ldc.i4.m1 / ldc.i4.s|ldc.i4 非零）

        private static int JoinSkipState(int a, int b)
        {
            if (a == SkipTopBottom) return b;
            if (b == SkipTopBottom) return a;
            return a == b ? a : SkipTopUnknown;
        }

        // ldloc/stloc 系列 → 局部槽索引（非局部指令返回 -1）。
        private static int LocalOpIndex(OpCode op, IlInstruction ins, out bool isStore)
        {
            isStore = false;
            string nm = op.Name;
            if (nm == "stloc.0" || nm == "ldloc.0") { isStore = nm[0] == 's'; return 0; }
            if (nm == "stloc.1" || nm == "ldloc.1") { isStore = nm[0] == 's'; return 1; }
            if (nm == "stloc.2" || nm == "ldloc.2") { isStore = nm[0] == 's'; return 2; }
            if (nm == "stloc.3" || nm == "ldloc.3") { isStore = nm[0] == 's'; return 3; }
            if (nm == "stloc.s" || nm == "stloc") { isStore = true; return (int)ins.IntValue; }
            if (nm == "ldloc.s" || nm == "ldloc") { isStore = false; return (int)ins.IntValue; }
            return -1;
        }

        // 单条指令的抽象转移（保守）：state[0] = 栈顶，state[1..] = 各局部槽。
        // 仅常量压栈产 ConstTrue；nop/br/br.s 不改状态；dup 保持栈顶；stloc/ldloc 在栈顶与局部槽间传递；其余一律 Unknown。
        private static int[] TransferSkipState(IlInstruction ins, int[] inState, int localsCount)
        {
            int[] outS = (int[])inState.Clone();
            OpCode op = ResolveOp(ins.OpCode);
            string nm = op.Name;
            if (nm == "nop" || nm == "br" || nm == "br.s") return outS;
            if (nm == "ldc.i4.1" || nm == "ldc.i4.2" || nm == "ldc.i4.3" || nm == "ldc.i4.4" ||
                nm == "ldc.i4.5" || nm == "ldc.i4.6" || nm == "ldc.i4.7" || nm == "ldc.i4.8" || nm == "ldc.i4.m1")
            {
                outS[0] = SkipTopConstTrue;
                return outS;
            }
            if (nm == "ldc.i4.s" || nm == "ldc.i4")
            {
                outS[0] = ins.IntValue != 0 ? SkipTopConstTrue : SkipTopUnknown;
                return outS;
            }
            bool isStore;
            int li = LocalOpIndex(op, ins, out isStore);
            if (li >= 0)
            {
                if (isStore)
                {
                    if (li < localsCount) outS[1 + li] = outS[0];
                    outS[0] = SkipTopUnknown;
                }
                else
                {
                    outS[0] = li < localsCount ? outS[1 + li] : SkipTopUnknown;
                }
                return outS;
            }
            if (nm == "dup") return outS;
            outS[0] = SkipTopUnknown;
            return outS;
        }

        /// <summary>
        /// DESIGN §3.4 保守上界（R5-1 B-1 修复）：逐条 ret 的全部 CFG 前驱（直线落下边 + 分支/switch 跳转边）
        /// 的最后压栈必须均为恒非零常量，否则 CanSkipOriginal=true（上界）。CFG 无法重建 / 存在不可达指令 /
        /// 存在 leave·endfinally·endfilter·jmp ⇒ 一律 true。合并点取格 join（任一前驱非恒真 ⇒ Unknown）。
        /// 抽象状态：栈顶 + 各局部槽（常量/Unknown），沿 CFG 做单调前向数据流至不动点（高度 2，必收敛）。
        /// </summary>
        private static bool ComputeCanSkipOriginal(MethodInfo mi, PatchChannel ch, IlBody body)
        {
            if (ch != PatchChannel.Prefix) return false;
            if (mi.ReturnType != typeof(bool)) return false; // 非 bool 返回 ⇒ 不可能 return false 跳过原体。
            if (body.DecodeError != null) return true;       // 解码不完整 ⇒ 保守上界。
            if (body.Eh != null && body.Eh.Length > 0) return true; // 存在 EH ⇒ 上界。

            IlInstruction[] instrs = body.Instructions;
            if (instrs == null || instrs.Length == 0) return true;
            int n = instrs.Length;

            // 偏移表 + 连续性校验：偏移必须从 0 起、逐条等于前一条 Offset+Size；否则 CFG 不可重建 ⇒ 上界。
            var idxByOffset = new Dictionary<int, int>(n);
            for (int i = 0; i < n; i++)
            {
                int off = instrs[i].Offset;
                if (off < 0 || idxByOffset.ContainsKey(off)) return true;
                idxByOffset.Add(off, i);
                if (i == 0) { if (off != 0) return true; }
                else if (off != instrs[i - 1].Offset + instrs[i - 1].Size) return true;
            }

            // 后继表：直线落下边 + 分支 / switch 跳转边（DESIGN §3.4 前驱口径）。
            var succ = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                succ[i] = new List<int>(2);
                OpCode op = ResolveOp(instrs[i].OpCode);
                if (op.Size == 0) return true; // 未知 opcode ⇒ 上界
                string nm = op.Name;
                if (nm == "leave" || nm == "leave.s" || nm == "endfinally" || nm == "endfilter" || nm == "jmp")
                    return true; // leave/endfinally 等异常控制流 ⇒ 上界（DESIGN §3.4）
                if (nm == "ret" || nm == "throw" || nm == "rethrow") continue; // 无后继
                if (nm == "switch")
                {
                    int[] ts = instrs[i].SwitchTargets;
                    if (ts == null) return true;
                    for (int k = 0; k < ts.Length; k++)
                    {
                        int ti;
                        if (!idxByOffset.TryGetValue(ts[k], out ti)) return true; // 目标不落指令 ⇒ 不可重建
                        succ[i].Add(ti);
                    }
                    if (i + 1 < n) succ[i].Add(i + 1); // 默认落空
                    continue;
                }
                if (op.FlowControl == FlowControl.Branch)
                {
                    int ti;
                    if (instrs[i].BranchTarget < 0 || !idxByOffset.TryGetValue(instrs[i].BranchTarget, out ti)) return true;
                    succ[i].Add(ti);
                    continue;
                }
                if (op.FlowControl == FlowControl.Cond_Branch)
                {
                    int ti;
                    if (instrs[i].BranchTarget < 0 || !idxByOffset.TryGetValue(instrs[i].BranchTarget, out ti)) return true;
                    succ[i].Add(ti);
                    if (i + 1 < n) succ[i].Add(i + 1); // 条件不成立时直线落下
                    continue;
                }
                if (i + 1 < n) succ[i].Add(i + 1); // 普通指令直线落下
            }

            // 可达性：存在不可达指令 ⇒ 上界（DESIGN §3.4）。
            var reachable = new bool[n];
            var visit = new Stack<int>(n);
            reachable[0] = true;
            visit.Push(0);
            while (visit.Count > 0)
            {
                int u = visit.Pop();
                List<int> su = succ[u];
                for (int k = 0; k < su.Count; k++)
                {
                    int v = su[k];
                    if (!reachable[v]) { reachable[v] = true; visit.Push(v); }
                }
            }
            for (int i = 0; i < n; i++) if (!reachable[i]) return true;

            int localsCount = body.Locals != null ? body.Locals.Length : 0;
            if (localsCount < 0 || localsCount > SafeIlLimits.MaxLocals) return true;
            int width = 1 + localsCount;

            // 入口状态全 Unknown；沿 CFG 做单调格上的前向数据流（高度 2，必收敛）。
            var states = new int[n][];
            var queued = new bool[n];
            var wl = new Queue<int>(n);
            var entry = new int[width];
            for (int k = 0; k < width; k++) entry[k] = SkipTopUnknown;
            states[0] = entry;
            wl.Enqueue(0);
            queued[0] = true;
            long guard = 0;
            long guardMax = (long)n * (width + 2) + 256;
            while (wl.Count > 0)
            {
                if (++guard > guardMax) return true; // 数据流非预期不收敛 ⇒ 上界
                int u = wl.Dequeue();
                queued[u] = false;
                int[] inU = states[u];
                if (inU == null) continue;
                int[] outS = TransferSkipState(instrs[u], inU, localsCount);
                List<int> su = succ[u];
                for (int k = 0; k < su.Count; k++)
                {
                    int v = su[k];
                    int[] cur = states[v];
                    if (cur == null)
                    {
                        var copy = new int[width];
                        Array.Copy(outS, copy, width);
                        states[v] = copy;
                        if (!queued[v]) { queued[v] = true; wl.Enqueue(v); }
                    }
                    else
                    {
                        bool changed = false;
                        for (int c = 0; c < width; c++)
                        {
                            int j = JoinSkipState(cur[c], outS[c]);
                            if (j != cur[c]) { cur[c] = j; changed = true; }
                        }
                        if (changed && !queued[v]) { queued[v] = true; wl.Enqueue(v); }
                    }
                }
            }

            // 逐条 ret：其全部 CFG 前驱的最后压栈（即 ret 入口栈顶状态）必须为恒非零常量；否则上界 true。
            for (int i = 0; i < n; i++)
            {
                OpCode op = ResolveOp(instrs[i].OpCode);
                if (op.Size == 0 || op.Name != "ret") continue;
                if (states[i] == null || states[i][0] != SkipTopConstTrue) return true;
            }
            return false;
        }
    }
}
