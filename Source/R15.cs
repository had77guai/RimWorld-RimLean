using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    public static class R15Kernel
    {
        public const int MaximumWorkers = 64, MinimumChunk = 4096;
        public static int Classify(object[] identities, object target, byte[] remove, int length,
            int requestedWorkers, int[] counts, int[] threadIds)
        {
            if (identities == null || remove == null || length < 0 || length > identities.Length || length > remove.Length ||
                counts == null || threadIds == null || counts.Length < MaximumWorkers || threadIds.Length < MaximumWorkers)
                throw new ArgumentException("R15私有缓冲范围不符");
            int workers = Math.Max(1, Math.Min(MaximumWorkers, Math.Min(Environment.ProcessorCount, requestedWorkers)));
            int parts = Math.Max(1, Math.Min(workers, (length + MinimumChunk - 1) / MinimumChunk));
            Array.Clear(counts, 0, counts.Length); Array.Clear(threadIds, 0, threadIds.Length);
            Action<int> run = part =>
            {
                int begin = (int)((long)length * part / parts), end = (int)((long)length * (part + 1) / parts);
                int found = 0;
                for (int i = begin; i < end; i++)
                {
                    bool match = ReferenceEquals(identities[i], target);
                    remove[i] = match ? (byte)1 : (byte)0;
                    if (match) found++;
                }
                counts[part] = found; threadIds[part] = Thread.CurrentThread.ManagedThreadId;
            };
            if (parts == 1) run(0);
            else Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = parts }, run);
            int total = 0;
            for (int i = 0; i < parts; i++) total += counts[i];
            return total;
        }
    }

    [LeanModule("R15", "原GC通知稳定记忆清理", 2), HarmonyPatch]
    public static class R15
    {
        public static ModuleState State;
        public const string ContractId = "R15.A0.original-discard-memory.v1";
        public const string ContractDescription = "改什么：游戏把不再需要的角色移出世界时，会逐条扫一遍记忆列表、删掉属于他的条目；本模块先把每条记下来、标出该删的，再一次性压紧并删掉。\n好处：大批角色被清理的那一下更顺（平时几乎无感）；本批一条都不属于被丢弃的小人时，直接跳过原版那遍扫描。\n代价：需要一个临时数组常驻复用（最大 65536 条，缓冲上限 1.1MB），每次用完把内容清零，模块关闭时释放。\n安全：删哪些、留哪些完全由原版决定；列表在处理期间被改动、记忆类型带自定义相等语义、条数不在 64 到 65536 之间时，一律交还原版逐条删除。默认关闭。";
        public const int MinimumCount = 64, MaximumCount = 65536, MaximumTypes = 512;
        public static int WorkerBudget = 1;
        private static readonly Dictionary<Type, bool> Types = new Dictionary<Type, bool>();
        private static Func<List<Thought_Memory>, int> version;
        private static Action<List<Thought_Memory>, int> setVersion;
        private static Buffer buffer;
        private static bool releasePending;
        [ThreadStatic] private static int depth;
        private static long invocations, captured, removed, original, parallelBatches, noMatch;
        private static int lastWorkerThreads;

        private sealed class Buffer
        {
            public Thought_Memory[] Items;
            public object[] Others;
            public byte[] Remove;
            public int Used;
            public readonly int[] Counts = new int[R15Kernel.MaximumWorkers];
            public readonly int[] ThreadIds = new int[R15Kernel.MaximumWorkers];
        }
        public static void Bind(ModuleState s) { State = s; }
        private static void Resolve()
        {
            if (version != null) return;
            Type type = typeof(List<Thought_Memory>);
            FieldInfo field = AccessTools.Field(type, "_version") ?? AccessTools.Field(type, "version");
            if (field == null || field.FieldType != typeof(int)) throw new MissingFieldException(type.FullName, "int version");
            var read = new DynamicMethod("R15ReadVersion", typeof(int), new[] { type }, typeof(R15).Module, true);
            var il = read.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
            var write = new DynamicMethod("R15WriteVersion", typeof(void), new[] { type, typeof(int) }, typeof(R15).Module, true);
            il = write.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, field); il.Emit(OpCodes.Ret);
            setVersion = (Action<List<Thought_Memory>, int>)write.CreateDelegate(typeof(Action<List<Thought_Memory>, int>));
            version = (Func<List<Thought_Memory>, int>)read.CreateDelegate(typeof(Func<List<Thought_Memory>, int>));
        }
        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { AccessTools.Method(typeof(MemoryThoughtHandler), "Notify_PawnDiscarded", new[] { typeof(Pawn) }) };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            Resolve();
            var list = new List<MethodBase>(Gate.Methods(typeof(List<Thought_Memory>), typeof(EqualityComparer<Thought_Memory>),
                EqualityComparer<Thought_Memory>.Default.GetType(), typeof(Parallel)));
            list.Add(AccessTools.Method(typeof(MemoryThoughtHandler), "RemoveMemoriesWhereOtherPawnIs", new[] { typeof(Pawn) }));
            list.Add(AccessTools.Method(typeof(MemoryThoughtHandler), "RemoveMemory", new[] { typeof(Thought_Memory) }));
            list.Add(AccessTools.PropertyGetter(typeof(MemoryThoughtHandler), "Memories"));
            list.Add(typeof(object).GetMethod("Equals", new[] { typeof(object) }));
            list.Add(typeof(object).GetMethod("ReferenceEquals", new[] { typeof(object), typeof(object) }));
            return list.Distinct().ToArray();
        }
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R15要求G0合同政策v2";
            if (typeof(IEquatable<Thought_Memory>).IsAssignableFrom(typeof(Thought_Memory))) return "R15原记忆相等语义改变";
            var sample = new List<Thought_Memory> { null }; int old = version(sample); sample.Remove(null);
            if (version(sample) != unchecked(old + 1)) return "R15 List.Remove版本行为不符";
            return null;
        }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 41（R15），从 ModuleProbe.Manifest[] 顺序实数得出。
        private const int Slot = 41;

        private static bool PlainEquality(Thought_Memory memory)
        {
            Type type = memory.GetType(); bool allowed;
            if (Types.TryGetValue(type, out allowed)) return allowed;
            MethodInfo method = type.GetMethod("Equals", new[] { typeof(object) });
            allowed = type.Assembly == typeof(Thought_Memory).Assembly && method != null && method.DeclaringType == typeof(object);
            if (Types.Count < MaximumTypes) Types.Add(type, allowed);
            return allowed;
        }
        private static Buffer Rent(int count)
        {
            if (buffer == null || buffer.Items.Length < count)
            {
                int capacity = MinimumCount;
                while (capacity < count) capacity *= 2;
                buffer = new Buffer { Items = new Thought_Memory[capacity], Others = new object[capacity], Remove = new byte[capacity] };
            }
            buffer.Used = 0; return buffer;
        }
        private static bool Capture(List<Thought_Memory> list, Buffer b, int count, int oldVersion)
        {
            for (int i = 0; i < count; i++)
            {
                Thought_Memory memory = list[i];
                if (memory == null || !PlainEquality(memory)) return false;
                b.Items[i] = memory; b.Others[i] = memory.otherPawn; b.Used = i + 1;
            }
            return list.Count == count && version(list) == oldVersion;
        }
        private static bool Unchanged(MemoryThoughtHandler handler, List<Thought_Memory> list, Buffer b, int count, int oldVersion)
        {
            if (!ReferenceEquals(handler.Memories, list) || list.Count != count || version(list) != oldVersion) return false;
            for (int i = 0; i < count; i++)
                if (!ReferenceEquals(list[i], b.Items[i]) || !ReferenceEquals(list[i].otherPawn, b.Others[i])) return false;
            return version(list) == oldVersion;
        }
        [HarmonyPrefix]
        private static bool Prefix(MemoryThoughtHandler __instance, Pawn discarded, out bool __state)
        {
            // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 41（R15），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   执行路径 = Prefix / Finalizer 这一对（记忆去重的进与出）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (!Gate.CanUse(State) || depth != 0) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            depth++; __state = true;
            List<Thought_Memory> list = __instance.Memories;
            if (list == null || list.GetType() != typeof(List<Thought_Memory>) || list.Count < MinimumCount || list.Count > MaximumCount)
            { if (meter) ModuleProbe.Fallback(Slot); original++; return true; }
            int count = list.Count, oldVersion = version(list), revision = Gate.ContractRevision;
            Buffer b; int matches;
            try
            {
                bool found = false;
                for (int i = 0; i < count; i++)
                {
                    Thought_Memory item = list[i];
                    if (item == null) { if (meter) ModuleProbe.Fallback(Slot); original++; return true; }
                    if (ReferenceEquals(item.otherPawn, discarded)) { found = true; break; }
                }
                if (!found)
                {
                    if (ReferenceEquals(__instance.Memories, list) && list.Count == count && version(list) == oldVersion &&
                        Gate.CanUse(State) && Gate.ContractRevision == revision)
                    { if (meter) ModuleProbe.Hit(Slot); noMatch++; invocations++; State.Hits++; lastWorkerThreads = 1; return false; }
                    if (meter) ModuleProbe.Miss(Slot);   // 扫描到但没找到目标 ⇒ 无法省事，走原版
                    original++; return true;
                }
                b = Rent(count);
                if (!Capture(list, b, count, oldVersion)) { if (meter) ModuleProbe.Fallback(Slot); original++; return true; }
                matches = R15Kernel.Classify(b.Others, discarded, b.Remove, count, WorkerBudget, b.Counts, b.ThreadIds);
                if (!Gate.CanUse(State) || Gate.ContractRevision != revision ||
                    !Unchanged(__instance, list, b, count, oldVersion)) { if (meter) ModuleProbe.Fallback(Slot); original++; return true; }
            }
            catch (Exception e)
            { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R15未提交分类退出/" + Gate.Desc(e)); original++; return true; }
            // 下方为已核权威List同步提交；任何异常由finalizer上抛，不能重复原通知。
            if (meter) ModuleProbe.Hit(Slot);   // 分类已提交（本模块的命中面）
            if (matches != 0)
            {
                int write = 0;
                for (int i = 0; i < count; i++)
                    if (b.Remove[i] == 0) { if (write != i) list[write] = b.Items[i]; write++; }
                list.RemoveRange(write, matches);
                setVersion(list, unchecked(oldVersion + matches));
            }
            captured += count; removed += matches; invocations++; State.Hits++;
            lastWorkerThreads = b.ThreadIds.Where(id => id != 0).Distinct().Count();
            if (lastWorkerThreads > 1) parallelBatches++;
            return false;
        }
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__state) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }   // Prefix 早退 ⇒ 本层没接管
            if (meter) ModuleProbe.Hit(Slot);
            if (__exception != null) Gate.Block(State, "R15原通知或同步提交异常/" + Gate.Desc(__exception));
            if (buffer != null)
            {
                Array.Clear(buffer.Items, 0, buffer.Used); Array.Clear(buffer.Others, 0, buffer.Used); buffer.Used = 0;
            }
            depth--;
            if (releasePending || State == null || !State.Active) { buffer = null; releasePending = false; }
            return __exception;
        }
        public static void Clear()
        {
            Types.Clear();
            if (depth != 0) releasePending = true;
            else { buffer = null; releasePending = false; }
        }
        public static string Diagnostics()
        {
            return "R15 calls=" + invocations + " captured=" + captured + " original-removed=" + removed + " fallback=" + original + " no-match=" + noMatch +
                " capacity=" + (buffer == null ? 0 : buffer.Items.Length) + " worker-budget=" + WorkerBudget +
                " last-worker-threads=" + lastWorkerThreads + " parallel-batches=" + parallelBatches;
        }

        public static string Report()
        {
            return "R15 calls=" + invocations + " captured=" + captured + " original-removed=" + removed + " fallback=" + original + " no-match=" + noMatch + " capacity=" + (buffer == null ? 0 : buffer.Items.Length) + " worker-budget=" + WorkerBudget + " last-worker-threads=" + lastWorkerThreads + " parallel-batches=" + parallelBatches + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
