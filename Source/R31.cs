using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // ═══════════════════════════════════════════════════════════════════════════
    
    // ─────────────────────────────────────────────────────────────────────────────
    // 职责：给「已证等价的计算域」提供受控三段式执行器——
    //   [主线程·快照段] 允许一切引擎调用（第三方补丁在此被观测）
    //   [worker·计算段] 只碰快照 + 本模组纯函数：零引擎调用、零全局 Rand、零静态写
    //   [主线程·提交段] 校验 → 提交；异常/不一致 → 整批丢弃 → 串行等价重算一次
    // 四级分级降级（逐档落实）：
    //   Tier0 并行档     —— 域 Closure 全干净 → 三段式并行执行
    //   Tier1 域串行降级 —— 仅 Closure 命中第三方非白名单补丁 → 快照照拍、计算走
    //                        串行等价路径（第三方语义全程生效，本模组并行让位）
    //   Tier2 目标面 Block —— Targets/Dependencies 命中（G0 现行语义，消费方模块
    //                        自己的 Watch 面由 G0 Block；W1 对 owner 已 Block 的域
    //                        执行串行并计量）+ W1 自身连续 3 次并行批失败 → Block
    //   Tier3 异常兜底   —— worker 核异常不抛穿：整批丢弃 → 主线程串行重算一次 →
    //                        连续 3 次 → Gate.Block（信件告知）
    
    //   Stack<ulong>；两线程同时 Push/Pop 会互相破坏）：
    
    //   提供 W1Rng 派生种子接口（主线程预取基种子，per-item 确定性派生，
    //   与串行全局序列不逐值一致——行为级合同，消费方合同必须披露）。
    // 本模块挂载面最小化：Targets = Rand 六守卫（诊断钩子性质）；Watches = 空。
    // 不修改 Core.cs；闭包审计复用 Gate 的 revision/Owne/Approved/Passive 语义
    // （Approved 经同程序集反射调用，Passive 判据逐字复制保持 G0 判决一致性）。
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>三段式执行实际走的路径（计量与诊断用）。</summary>
    public enum W1RunKind
    {
        Parallel,       // Tier0：三段式并行成功
        SerialClosure,  // Tier1：闭包命中第三方补丁 → 串行等价路径
        SerialSmall,    // 粒度门（itemCount < MinItems）：任务太小，走串行更划算
        SerialRecompute,// Tier3：并行批失败 → 整批丢弃 → 串行重算兜底
        SerialInactive, // W1 未启用：串行路径照走（能力保留）
        SerialBlocked,  // owner 已被 Block（Tier2）：串行路径照走
        SerialImpure    // 快照/输出类型审计未过（含引擎引用）：串行 + Block
    }

    /// <summary>worker 纯核委托。签名即纪律：除 (index, 快照, 输出槽, 派生RNG) 外不可触达任何东西。</summary>
    public delegate void W1Kernel<in TSnapshot, TOutput>(int index, TSnapshot snapshot, TOutput[] outputs, W1Rng rng);

    /// <summary>并行域描述（消费方在 Bind/初始化期注册一次）。</summary>
    public sealed class W1Domain
    {
        public string Id;
        public ModuleState Owner;                       // Tier2/Tier3 的 Block 对象
        public MethodBase[] Closure = new MethodBase[0];// 快照段实际调用的引擎方法清单（闭包审计面）
        public int MinItems = 1;                        // 粒度门：低于此数走串行（C4）
        public long RandBaseSeed;                       // 派生种子基（主线程预取后设置）
        internal readonly long Salt;
        internal volatile bool ClosureHit;              // Tier1 状态位
        internal volatile string ClosureReason = "";
        internal int ConsecutiveFailures;               // Tier3 连败梯（成功清零）
        internal Type AuditedSnapshot, AuditedOutput;
        internal string TypeProblem;
        internal long CountParallel, CountSerialClosure, CountSerialSmall, CountSerialInactive,
            CountSerialBlocked, CountRecompute, CountWorkerFailures, CountCommitFailures,
            CountSnapshotFailures, CountOffMain, CountDegrades, CountImpure, ParallelItems;
        internal long TicksParallel, TicksSerial;
        internal W1Domain(string id, long salt) { Id = id; Salt = salt; }
    }

    /// <summary>SplitMix64 派生 RNG——worker 域唯一合法随机源（零静态状态，线程安全）。</summary>
    public struct W1Rng
    {
        private ulong _state;
        public W1Rng(long seed) { _state = (ulong)seed; }
        private ulong Mix()
        {
            _state += 0x9E3779B97F4A7C15UL;
            ulong z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        public uint NextUInt() { return (uint)(Mix() >> 32); }
        public int NextInt() { return unchecked((int)NextUInt()); }
        public double NextDouble() { return NextUInt() * (1.0 / 4294967296.0); }
        public float NextFloat() { return (float)NextDouble(); }
        public bool Chance(float probability) { return NextFloat() < probability; }
        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            ulong range = (ulong)(long)(maxExclusive - minInclusive);
            return minInclusive + (int)((NextUInt() * range) >> 32);
        }
        public int RangeInclusive(int minInclusive, int maxInclusive)
        { return Range(minInclusive, maxInclusive + 1); }
    }

    /// <summary>W1 运行时（游戏无关核心 + 执行器 + 闭包审计 + 计量）。全部公开面仅供消费方模块调用。</summary>
    public static class W1
    {
        internal static ModuleState Self;                       
        private static readonly Dictionary<string, W1Domain> Domains = new Dictionary<string, W1Domain>(StringComparer.Ordinal);
        private static readonly object Sync = new object();
        private static long _lastAuditTimestamp;
        private static int _lastAuditedRevision = int.MinValue;
        internal static int _audits;
        internal static bool UseJobSystem;                      // 实机 Install 后置 true；探针/回退可强制便携
        internal static long ExecutorFallbacks;
        internal static Func<Type, bool> TypeIsEngineTest = null; // 测试缝（net8 探针注入；null=默认名前缀判据）

        /// <summary>W1 worker 作用域标记：Rand 守卫只在此时拦截（第三方线程不受影响）。</summary>
        [ThreadStatic] internal static bool InWorker;

        internal const int JobInnerloopBatch = 32;              // Job System 内循环批（N10R 阶段重标定）
        private static readonly long AuditIntervalTicks = Stopwatch.Frequency; // 1 秒周期审计

        public static bool Active
        { get { var s = Self; return s != null && !s.Blocked && s.Active; } }
        private static bool OnMain
        { get { int id = Gate.MainId; return id == 0 || Thread.CurrentThread.ManagedThreadId == id; } }

        // ── 注册/注销 ───────────────────────────────────────────────────────────
        public static W1Domain Register(string id, ModuleState owner, int minItems, params MethodBase[] closure)
        {
            if (id == null) throw new ArgumentNullException("id");
            var domain = new W1Domain(id, StableHash(id))
            {
                Owner = owner,
                MinItems = Math.Max(1, minItems),
                Closure = closure == null ? new MethodBase[0] : closure.Where(m => m != null).ToArray()
            };
            lock (Sync) { Domains[id] = domain; }
            AuditDomain(domain);
            return domain;
        }
        public static void Unregister(W1Domain domain)
        { if (domain != null) lock (Sync) { Domains.Remove(domain.Id); } }

        
        private static long StableHash(string text)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                for (int i = 0; i < text.Length; i++)
                { hash ^= (ulong)text[i]; hash *= 1099511628211UL; }
                return (long)hash;
            }
        }

        /// <summary>派生种子：seed = mix(基种子, 域盐, item 序号)。同输入恒同输出，与线程调度无关。</summary>
        public static long DeriveSeed(long baseSeed, long domainSalt, int itemIndex)
        {
            unchecked
            {
                ulong z = (ulong)baseSeed ^ ((ulong)domainSalt * 0x9E3779B97F4A7C15UL);
                z += (ulong)(uint)itemIndex * 0x94D049BB133111EBUL;
                z ^= z >> 31; z *= 0xBF58476D1CE4E5B9UL; z ^= z >> 27;
                return (long)z;
            }
        }
        public static long DeriveSeed(W1Domain domain, int itemIndex)
        { return DeriveSeed(domain.RandBaseSeed, domain.Salt, itemIndex); }

        // ── 三段式入口 ─────────────────────────────────────────────────────────
        public static W1RunKind Run<TSnapshot, TOutput>(W1Domain domain, int itemCount,
            Func<TSnapshot> snapshot, W1Kernel<TSnapshot, TOutput> kernel,
            Func<TSnapshot, TOutput[]> serial, Action<TSnapshot, TOutput[]> commit)
            where TSnapshot : class
        {
            if (domain == null) throw new ArgumentNullException("domain");
            if (snapshot == null || kernel == null || serial == null || commit == null)
                throw ArgumentNullExceptions();
            ModuleState owner = domain.Owner;
            Stopwatch clock = Stopwatch.StartNew();
            W1RunKind kind = W1RunKind.SerialInactive;
            try
            {
                if (!OnMain)
                {
                    domain.CountOffMain++;
                    if (owner != null) Gate.Block(owner, "W1：" + domain.Id + " 非主线程调用（三段式入口仅限主线程）");
                }
                MaybeAuditAll();

                TSnapshot snap;
                try { snap = snapshot(); }
                catch (Exception e)
                {
                    domain.CountSnapshotFailures++;
                    if (owner != null) Gate.Block(owner, "W1：" + domain.Id + " 快照段异常/" + Gate.Desc(e));
                    throw;
                }

                bool w1Active = Active;
                bool ownerBlocked = owner != null && owner.Blocked;
                if (!w1Active || ownerBlocked)
                {
                    // W1 未启用 / owner 已 Block（Tier2）：串行等价路径照走（能力保留，仅并行关闭）。
                    // 注意两判据相互独立——owner 被 G0 Block 时 W1 自身仍可 Active。
                    kind = ownerBlocked ? W1RunKind.SerialBlocked : W1RunKind.SerialInactive;
                    if (ownerBlocked) domain.CountSerialBlocked++;
                    else domain.CountSerialInactive++;
                    CommitSerial(domain, snap, serial, commit);
                }
                else kind = RunInner(domain, owner, snap, itemCount, kernel, serial, commit);
                return kind;
            }
            finally
            {
                clock.Stop();
                if (kindIsSerial(kind)) domain.TicksSerial += clock.ElapsedTicks;
                else domain.TicksParallel += clock.ElapsedTicks;
            }
        }
        private static ArgumentNullException ArgumentNullExceptions()
        { return new ArgumentNullException("snapshot/kernel/serial/commit"); }
        private static bool kindIsSerial(W1RunKind kind) { return kind != W1RunKind.Parallel; }

        private static W1RunKind RunInner<TSnapshot, TOutput>(W1Domain domain, ModuleState owner,
            TSnapshot snap, int itemCount, W1Kernel<TSnapshot, TOutput> kernel,
            Func<TSnapshot, TOutput[]> serial, Action<TSnapshot, TOutput[]> commit)
        {
            if (itemCount < 1)
            {
                commit(snap, new TOutput[0]);
                domain.CountSerialSmall++;
                return W1RunKind.SerialSmall;
            }
            if (itemCount < domain.MinItems)
            {
                CommitSerial(domain, snap, serial, commit);
                domain.CountSerialSmall++;
                return W1RunKind.SerialSmall;
            }
            if (domain.ClosureHit)
            {
                CommitSerial(domain, snap, serial, commit);
                domain.CountSerialClosure++;
                return W1RunKind.SerialClosure;
            }
            if (!SnapshotTypesClean(domain, owner, typeof(TSnapshot), typeof(TOutput)))
            {
                CommitSerial(domain, snap, serial, commit);
                domain.CountImpure++;
                return W1RunKind.SerialImpure;
            }

            TOutput[] outputs = new TOutput[itemCount];
            Exception failure = Dispatch(domain, itemCount, snap, kernel, outputs);
            if (failure == null)
            {
                try
                {
                    commit(snap, outputs);
                    domain.ConsecutiveFailures = 0;
                    domain.CountParallel++; domain.ParallelItems += itemCount;
                    return W1RunKind.Parallel;
                }
                catch (Exception e)
                {
                    domain.CountCommitFailures++;
                    failure = e; // 提交段校验失败：整批丢弃 → 串行重算
                }
            }
            else domain.CountWorkerFailures++;

            domain.ConsecutiveFailures++;
            if (domain.ConsecutiveFailures >= 3 && owner != null && !owner.Blocked)
                Gate.Block(owner, "W1：" + domain.Id + " 并行批连续失败×3/" + Gate.Desc(failure) + "——已停用该域并行，串行等价路径继续");
            CommitSerial(domain, snap, serial, commit);
            domain.CountRecompute++;
            return W1RunKind.SerialRecompute;
        }
        private static void CommitSerial<TSnapshot, TOutput>(W1Domain domain, TSnapshot snap,
            Func<TSnapshot, TOutput[]> serial, Action<TSnapshot, TOutput[]> commit)
        {
            TOutput[] fallback = serial(snap);
            try { commit(snap, fallback); }
            catch (Exception e)
            {
                if (domain.Owner != null) Gate.Block(domain.Owner, "W1：" + domain.Id + " 串行等价提交失败/" + Gate.Desc(e));
                throw;
            }
        }

        // ── 执行器 ─────────────────────────────────────────────────────────────
        private static Exception Dispatch<TSnapshot, TOutput>(W1Domain domain, int itemCount,
            TSnapshot snap, W1Kernel<TSnapshot, TOutput> kernel, TOutput[] outputs)
        {
            if (UseJobSystem)
            {
                try { return DispatchViaJobs(domain, itemCount, snap, kernel, outputs); }
                catch (Exception)
                {
                    Interlocked.Increment(ref ExecutorFallbacks);
                    UseJobSystem = false; // 失败一次即本会话回落便携执行器（诊断计数留痕）
                }
            }
            return DispatchPortable(itemCount, domain, snap, kernel, outputs);
        }

        // 官方托管作业桥（Gilzoide.ManagedJobs.ManagedJobParallelFor，Assembly-CSharp 自带，
        // 该桥把托管 IJobParallelFor 类包进 Unity Job System，自带 Dispose 生命周期）。
        private sealed class W1JobKernel<TSnapshot, TOutput> : global::Unity.Jobs.IJobParallelFor
        {
            internal W1DispatchClosure<TSnapshot, TOutput> Ctx;
            public void Execute(int index)
            {
                InWorker = true;
                try { Ctx.RunItem(index); }
                catch (Exception e) { Ctx.Fail(e); } // 不抛穿（worker 线程零异常逃逸纪律）
                finally { InWorker = false; }
            }
        }
        private static Exception DispatchViaJobs<TSnapshot, TOutput>(W1Domain domain, int itemCount,
            TSnapshot snap, W1Kernel<TSnapshot, TOutput> kernel, TOutput[] outputs)
        {
            var ctx = new W1DispatchClosure<TSnapshot, TOutput>(domain, snap, kernel, outputs);
            var job = new W1JobKernel<TSnapshot, TOutput> { Ctx = ctx };
            var wrapper = new global::Gilzoide.ManagedJobs.ManagedJobParallelFor(job);
            global::Unity.Jobs.JobHandle handle = wrapper.Schedule(itemCount, JobInnerloopBatch, default(global::Unity.Jobs.JobHandle));
            handle.Complete(); // 三段式为同帧同步语义：快照→算→提交一气呵成
            return ctx.Failure;
        }

        // 便携执行器（net8 探针宿主 / Job System 不可用时的回落位）：ThreadPool 切片，
        // 与 GenThreading.ParallelForEach 同基底但失败必须回报（不复制其 catch-Log-继续）。
        private sealed class W1DispatchClosure<TSnapshot, TOutput>
        {
            internal readonly W1Domain Domain; internal readonly TSnapshot Snapshot;
            internal readonly W1Kernel<TSnapshot, TOutput> Kernel; internal readonly TOutput[] Outputs;
            private Exception _failure;
            internal W1DispatchClosure(W1Domain domain, TSnapshot snapshot, W1Kernel<TSnapshot, TOutput> kernel, TOutput[] outputs)
            { Domain = domain; Snapshot = snapshot; Kernel = kernel; Outputs = outputs; }
            internal void RunItem(int index)
            { Kernel(index, Snapshot, Outputs, new W1Rng(DeriveSeed(Domain, index))); }
            internal void Fail(Exception e) { Interlocked.CompareExchange(ref _failure, e, null); }
            internal Exception Failure { get { return Volatile.Read(ref _failure); } }
        }
        private static Exception DispatchPortable<TSnapshot, TOutput>(int itemCount, W1Domain domain,
            TSnapshot snap, W1Kernel<TSnapshot, TOutput> kernel, TOutput[] outputs)
        {
            var ctx = new W1DispatchClosure<TSnapshot, TOutput>(domain, snap, kernel, outputs);
            int workers = Math.Min(itemCount, Math.Max(1, Environment.ProcessorCount - 1));
            var done = new CountdownEvent(workers);
            for (int w = 0; w < workers; w++)
            {
                int begin = (int)((long)itemCount * w / workers);
                int end = (int)((long)itemCount * (w + 1) / workers);
                if (begin == end) { done.Signal(); continue; }
                ThreadPool.QueueUserWorkItem(delegate (object unused)
                {
                    InWorker = true;
                    try { for (int i = begin; i < end; i++) ctx.RunItem(i); }
                    catch (Exception e) { ctx.Fail(e); } // 不抛穿
                    finally { InWorker = false; done.Signal(); }
                }, null);
            }
            done.Wait();
            return ctx.Failure;
        }

        // ── 快照类型纪律（运行期层）：快照/输出类型不得携带引擎程序集类型、委托、指针 ──
        private static bool SnapshotTypesClean(W1Domain domain, ModuleState owner, Type snapshotType, Type outputType)
        {
            if (domain.AuditedSnapshot == snapshotType && domain.AuditedOutput == outputType)
                return domain.TypeProblem == null;
            string problem = TypeWalk(snapshotType, 0, new HashSet<Type>()) ?? TypeWalk(outputType, 0, new HashSet<Type>());
            domain.AuditedSnapshot = snapshotType; domain.AuditedOutput = outputType; domain.TypeProblem = problem;
            if (problem != null && owner != null)
                Gate.Block(owner, "W1：" + domain.Id + " 快照/输出类型含非纯引用：" + problem);
            return problem == null;
        }
        private static string TypeWalk(Type type, int depth, HashSet<Type> seen)
        {
            if (type == null) return null;
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)) return null;
            string full = type.FullName ?? type.Name;
            // 官方 Job 形态的 Native 容器为允许的不透明值（如 NativeArray）
            if (full.StartsWith("Unity.Collections.NativeArray", StringComparison.Ordinal) ||
                full == "Unity.Collections.NativeBitArray") return null;
            if (IsEngineAssembly(type)) return "引擎程序集类型：" + full;
            if (typeof(Delegate).IsAssignableFrom(type)) return "委托字段：" + full;
            if (type.IsPointer) return "指针字段：" + full;
            if (!seen.Add(type)) return null;
            if (depth >= 6) return "字段走查深度超限：" + full;
            if (type.IsArray) return TypeWalk(type.GetElementType(), depth + 1, seen);
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                string problem = TypeWalk(field.FieldType, depth + 1, seen);
                if (problem != null) return field.Name + " → " + problem;
            }
            return null;
        }
        private static bool IsEngineAssembly(Type type)
        {
            var test = TypeIsEngineTest;
            if (test != null) return test(type); // 测试缝（net8 探针注入）
            Assembly assembly = type == null ? null : type.Assembly;
            string name = assembly == null ? "" : (assembly.GetName().Name ?? "");
            return name == "Assembly-CSharp" ||
                name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                name.StartsWith("Unity.", StringComparison.Ordinal);
        }

        // ── 闭包审计（运行期层，Tier1 判定）────────────────────────────────────
        private static void MaybeAuditAll()
        {
            bool revisionChanged = Gate.ContractRevision != _lastAuditedRevision;
            bool due = Stopwatch.GetTimestamp() - _lastAuditTimestamp >= AuditIntervalTicks;
            if (!revisionChanged && !due) return;
            AuditAllDomains();
        }
        public static void AuditNow() { AuditAllDomains(); }
        private static void AuditAllDomains()
        {
            _lastAuditedRevision = Gate.ContractRevision;
            _lastAuditTimestamp = Stopwatch.GetTimestamp();
            _audits++;
            W1Domain[] snapshot;
            lock (Sync) snapshot = Domains.Values.ToArray();
            foreach (W1Domain domain in snapshot) AuditDomain(domain);
        }
        private static void AuditDomain(W1Domain domain)
        {
            foreach (MethodBase method in domain.Closure)
            {
                string hit = ForeignEffect(method);
                if (hit == null) continue;
                if (!domain.ClosureHit)
                {
                    domain.CountDegrades++;
                    NotifyDegradation(domain, hit);
                }
                domain.ClosureHit = true; domain.ClosureReason = hit;
                return;
            }
            domain.ClosureHit = false; domain.ClosureReason = "";
        }
        // Tier1 信件通道：借 owner 现有 LetterPending 机制（Pump 只读 Label 文本，
        // 直接写 Label 后置 LetterPending 即可送达，无需改 Core）。
        private static void NotifyDegradation(W1Domain domain, string reason)
        {
            ModuleState owner = domain.Owner;
            if (owner == null || owner.Blocked) return;
            owner.Label = owner.Id + " " + owner.Name + "：并行已自动让位（" + reason +
                "）。改用串行等价计算，结果不变；可在设置页查看各域状态。";
            owner.LetterPending = true;
        }
        // HarmonyLib.Patches 的公开成员面：公开字段恰
        // Prefixes/Postfixes/Transpilers/Finalizers 四列表（postfix 即 suffix 位，无 Suffixes 成员）。
        private static IEnumerable<Patch> AllPatches(Patches info)
        {
            if (info == null) yield break;
            foreach (Patch p in info.Prefixes) yield return p;
            foreach (Patch p in info.Postfixes) yield return p;
            foreach (Patch p in info.Transpilers) yield return p;
            foreach (Patch p in info.Finalizers) yield return p;
        }
        private static string ForeignEffect(MethodBase original)
        {
            try
            {
                foreach (Patch patch in AllPatches(Harmony.GetPatchInfo(original)))
                {
                    if (patch == null) continue;
                    if (Gate.Own(patch.owner)) continue;          // 我方自patch
                    if (ApprovedHost(original, patch)) continue;  // G0 白名单宿主（同判据）
                    if (Passive(patch.PatchMethod)) continue;     // 惰性补丁（空体）观察上惰性
                    return "闭包命中第三方补丁：" + original.DeclaringType.FullName + "." + original.Name +
                        " ← " + (patch.owner ?? "?") +
                        (patch.PatchMethod == null ? "" : "/" + patch.PatchMethod.Name);
                }
            }
            catch (Exception e) { return "闭包审计异常/" + Gate.Desc(e); }
            return null;
        }
        private static MethodInfo _approvedProbe;
        private static bool ApprovedHost(MethodBase original, Patch patch)
        {
            try
            {
                if (_approvedProbe == null)
                    _approvedProbe = typeof(Gate).GetMethod("Approved", BindingFlags.NonPublic | BindingFlags.Static);
                if (_approvedProbe == null) return false;
                return (bool)_approvedProbe.Invoke(null, new object[] { original, patch });
            }
            catch { return false; }
        }
        // Passive 判据逐字复制自 Core.cs Gate.Passive（nop 过滤 + 空体/恒真两形态），
        // 但不限补丁件类别：void 空体与 bool 恒真在任意挂件位均观察惰性。
        private static bool Passive(MethodInfo method)
        {
            if (method == null || !method.IsStatic || method.ContainsGenericParameters ||
                method.DeclaringType == null || method.DeclaringType.TypeInitializer != null) return false;
            MethodBody body = method.GetMethodBody();
            if (body == null || body.ExceptionHandlingClauses.Count != 0) return false;
            byte[] code = body.GetILAsByteArray().Where(b => b != 0).ToArray();
            if (method.ReturnType == typeof(void)) return code.Length == 1 && code[0] == 0x2a;
            return method.ReturnType == typeof(bool) && code.Length == 2 && code[0] == 0x17 && code[1] == 0x2a;
        }

        // ── 诊断/计量 ─────────────────────────────────────────────────────────
        public static int TierOf(W1Domain domain)
        {
            if (domain == null) return 2;
            if (!Active || (domain.Owner != null && domain.Owner.Blocked)) return 2;
            return domain.ClosureHit ? 1 : 0;
        }
        public static string StatusOf(W1Domain domain)
        {
            if (domain == null) return "未注册";
            int tier = TierOf(domain);
            if (tier == 2) return "Tier2 已停用（" + (domain.Owner != null && domain.Owner.Blocked ? domain.Owner.Reason : "W1 未启用") + "）";
            if (tier == 1) return "Tier1 域串行降级（" + domain.ClosureReason + "）";
            return "Tier0 并行";
        }
        public static string Diagnostics()
        {
            var builder = new StringBuilder();
            W1Domain[] snapshot;
            lock (Sync) snapshot = Domains.Values.ToArray();
            builder.Append("W1 domains=").Append(snapshot.Length)
                .Append(" executor=").Append(UseJobSystem ? "jobs" : "portable")
                .Append(" fallbacks=").Append(ExecutorFallbacks)
                .Append(" audits=").Append(_audits);
            foreach (W1Domain d in snapshot)
            {
                builder.Append("\nW1[").Append(d.Id).Append("] tier=").Append(TierOf(d))
                    .Append(" par=").Append(d.CountParallel).Append("(").Append(d.ParallelItems).Append("项 ")
                    .Append(Ms(d.TicksParallel)).Append("ms)")
                    .Append(" t1=").Append(d.CountSerialClosure).Append(" small=").Append(d.CountSerialSmall)
                    .Append(" inactive=").Append(d.CountSerialInactive).Append(" blocked=").Append(d.CountSerialBlocked)
                    .Append(" impure=").Append(d.CountImpure)
                    .Append(" recompute=").Append(d.CountRecompute).Append(" wfail=").Append(d.CountWorkerFailures)
                    .Append(" cfail=").Append(d.CountCommitFailures).Append(" sfail=").Append(d.CountSnapshotFailures)
                    .Append(" offmain=").Append(d.CountOffMain).Append(" degrades=").Append(d.CountDegrades)
                    .Append(" ser=").Append(Ms(d.TicksSerial)).Append("ms");
                if (d.ClosureHit) builder.Append(" reason=").Append(d.ClosureReason);
            }
            return builder.ToString();
        }
        private static string Ms(long ticks)
        { return ticks == 0 ? "0" : TimeSpan.FromTicks(ticks).TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture); }

        // ── 生命周期 ───────────────────────────────────────────────────────────
        internal static void Reset()
        {
            lock (Sync) Domains.Clear();
            UseJobSystem = false; ExecutorFallbacks = 0; _audits = 0;
            _lastAuditedRevision = Gate.ContractRevision;
            _lastAuditTimestamp = Stopwatch.GetTimestamp();
        }
        internal static void EnableJobSystemExecutor() { UseJobSystem = true; }
        internal static void ForcePortableExecutor() { UseJobSystem = false; }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    
    // ═══════════════════════════════════════════════════════════════════════════
    [LeanModule("R31", "并行域运行时 W1", 2)]
    public static class R31
    {
        public static ModuleState State;
        public const string ContractId = "R31.A0.parallel-domain-runtime.v1";
        public const string ContractDescription =
            "注意：本模块是并行基础设施，自身不改变任何游戏计算；开启它本身没有直接收益，作用是让后续并行模块（屏障增量、资源核对、视线批算等）有可用的受控多核通道。\n改什么：提供「主线程拍快照→多核只算我们自己的纯函数→主线程校验提交」的受控三段式执行通道；工作线程受两条硬纪律限制：快照与输出类型逐字段走查，不得携带引擎程序集类型、委托或指针，因此工作线程拿不到引擎对象；对全局随机数入口挂守卫，工作线程一旦取用就抛错（改用按域派生的独立随机流）。任一步出错都整批丢弃、回到主线程串行重算一遍。\n好处：已证等价的计算域可以在不改变任何游戏结果的前提下用上多核，且与任何打 Harmony 补丁的普通模组共存：检测到外来补丁落在某域的读取范围内时，该域自动退回串行计算，其余域不受牵连。需要随机数的域改用按域派生的独立随机流，它的取值与串行全局序列不逐个相同，这类域的行为差异要由使用它的模块在自己的合同里写明。\n代价：常驻一个调度入口与每域少量结果缓冲；对全局随机数入口挂六个轻量守卫（仅拦截本模块工作线程内的误用，主线程与其它模组线程不受影响）；空转时每刻净成本目标 0.05ms 以内（以实测为准）。\n安全：默认关闭。工作线程拿不到引擎对象，普通模组的补丁只会由主线程执行；任何并行异常整批作废、主线程串行重算兜底，连续失败三次自动停用并弹信指名；快照或输出类型走查出引擎引用时该域改走串行并停用；各域可单独回退串行，游戏行为不变。";

        private static MethodBase[] guardTargets;

        public static void Bind(ModuleState s) { State = s; W1.Self = s; }

        public static MethodBase[] Targets()
        {
            if (guardTargets == null)
            {
                Type rand = typeof(Rand);
                PropertyInfo pv = rand.GetProperty("Value");
                PropertyInfo pi = rand.GetProperty("Int");
                PropertyInfo ps = rand.GetProperty("Seed");
                MethodInfo mPush0 = rand.GetMethod("PushState", Type.EmptyTypes);
                MethodInfo mPush1 = rand.GetMethod("PushState", new[] { typeof(int) });
                MethodInfo mPop0 = rand.GetMethod("PopState", Type.EmptyTypes);
                // 逐个成员先判空，避免在缺失成员上解引用抛 NRE/参数异常
                MethodBase[] resolved = new MethodBase[] {
                    pv == null ? null : pv.GetGetMethod(),
                    pi == null ? null : pi.GetGetMethod(),
                    mPush0,
                    mPush1,
                    mPop0,
                    ps == null ? null : ps.GetSetMethod() };
                guardTargets = resolved;
                if (resolved.Any(m => m == null)) throw new MissingMethodException("R31 Rand守卫签名缺失");
            }
            return (MethodBase[])guardTargets.Clone();
        }
        public static MethodBase[] Watches() { return new MethodBase[0]; } // 挂载面最小化：无额外观察面
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R31要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R31宿主二进制未认证";
            if (typeof(global::Gilzoide.ManagedJobs.ManagedJobParallelFor).Assembly != typeof(Rand).Assembly)
                return "R31托管作业桥非游戏自带（要求 Assembly-CSharp 内 Gilzoide.ManagedJobs）";
            if (Targets().Any(m => m == null)) return "R31 Rand守卫签名缺失";
            return null;
        }
        // 计量轴：Slot = manifest 行号 52（编译期常量，不触达 ModuleProbe 静态构造）；
        //   行号漂移由 ModuleProbe.SelfCheck 在加载期指名报错。S2SlotsReady 门未过时不计入计量。
        
        private const int Slot = 49;
        public static void Install(Harmony harmony)
        {
            MethodInfo guard = typeof(R31).GetMethod("RandGuard", BindingFlags.NonPublic | BindingFlags.Static);
            var hook = new HarmonyMethod(guard);
            foreach (MethodBase method in Targets()) harmony.Patch(method, prefix: hook);
            W1.Reset();
            W1.EnableJobSystemExecutor(); // 实机默认 Job System 档（探针宿主可强制便携档）
        }
        // 守卫：仅 W1 worker 作用域内抛出（第三方线程/主线程零影响）。抛出即 worker 批失败 →
        // 整批丢弃 → 主线程串行重算 → 连续 3 次 Block——与 Tier3 纪律闭环。
        private static bool RandGuard()
        {
            // ★ 计量轴。**此处的「每调用点」是 RandGuard 一个方法**：
            //   Install 里 `foreach (MethodBase method in Targets()) harmony.Patch(method, prefix: hook)`，
            //   全部目标共用同一个 HarmonyMethod ⇒ 只有**一个**补丁体，不存在多补丁体
            //   并存的情况，也就不存在「插桩点选哪一个」的问题。
            //   四槽：守卫拦下 ⇒ Hit（它确实改变了宿主本次调用：抛异常让整批丢弃）；
            //   守卫放行 ⇒ Miss。**本守卫没有模块级 guard**（它本身就是 guard）
            //   ⇒ Fallback 槽在此处结构性恒 0，这是正确读数。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State != null && !State.Active) return true; // T24 软旁路：旁路期放行原体（worker 线程禁 CanUse 主线程门）
            if (W1.InWorker)
            {
                if (meter) ModuleProbe.Hit(Slot);
                throw new InvalidOperationException("W1：并行 worker 域禁用全局 Rand（全局随机源是静态共享状态）——改用 W1Rng 派生种子");
            }
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }
        public static void Clear() { W1.Reset(); }
        public static string Report()
        {
            return "R31 " + Diagnostics() + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics() { return W1.Diagnostics(); }
    }
}
