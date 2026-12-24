using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Collections;
using Unity.Jobs;
using Verse;

namespace RimLean
{
    [LeanModule("M02", "句柄实参复用", 1, HostGen.V17), HarmonyPatch]
    
    public static class M02
    {
        public static ModuleState State;
        public const string ContractId = "M02.A0.job-handle-arg-reuse.v1";
        public const string ContractDescription = "路径同步等待的 JobHandle 缓冲复用：把 ForceCompleteScheduledJobs 里的 NativeArray<JobHandle> 分配改走常驻缓冲；长度/分配器/清零选项不符或重入时原路放行。";
        private static NativeArray<JobHandle> buffer;
        private static bool busy, releasePending;
        [ThreadStatic] private static int depth;
        [ThreadStatic] private static bool rented;
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(PathFinder), "ForceCompleteScheduledJobs", Type.EmptyTypes) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches() { return Gate.Methods(typeof(NativeArray<JobHandle>), typeof(JobHandle)); }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 1;
        [HarmonyPrefix] private static void Prefix(out int __state) { __state = ++depth; }
        public static void Construct(ref NativeArray<JobHandle> destination, int length,
            Allocator allocator, NativeArrayOptions options)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot);
              destination = new NativeArray<JobHandle>(length, allocator, options); return; }
            if (depth != 1 || busy || length <= 0 || length > 4096 ||
                allocator != Allocator.Persistent || options != NativeArrayOptions.ClearMemory)
            { if (meter) ModuleProbe.Miss(Slot);
              destination = new NativeArray<JobHandle>(length, allocator, options); return; }
            if (!buffer.IsCreated || buffer.Length < length)
            {
                if (buffer.IsCreated) buffer.Dispose();
                int capacity = 16;
                while (capacity < length) capacity *= 2;
                buffer = new NativeArray<JobHandle>(capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            }
            busy = true;
            rented = true;
            destination = buffer.GetSubArray(0, length);
            if (meter) ModuleProbe.Hit(Slot);             // 交出子数组 = 本次真的做了事
        }
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state == 1 && rented)
            {
                rented = false;
                busy = false;
                if (__exception != null)
                {
                    Gate.Block(State, "句柄同步调用异常：" + Gate.Desc(__exception));
                    releasePending = true;
                }
                if (releasePending || !State.Active) Clear();
            }
            if (__state > 0) depth--;
            return __exception;
        }
        
        
        // 体内恰有 1 处 call NativeArray<JobHandle>::.ctor(int,Allocator,NativeArrayOptions)
        
        public static string Validate()
        {
            return "M02 已退役（与 G352 作用于同一目标，仅保留 G352；G1 计量器的 Targets() 为 M01-M08 并集，故保留 M02.Targets() 不动，仅 Validate 自停用）";
        }
        public static string Report()
        {
            return "M02 句柄实参复用｜常驻缓冲长度=" + (buffer.IsCreated ? buffer.Length : 0) + "｜占用中=" + busy + "｜待释放=" + releasePending + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            if (busy) { releasePending = true; return; }
            if (buffer.IsCreated) buffer.Dispose();
            buffer = default(NativeArray<JobHandle>);
            releasePending = false;
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            try
            {
                var ctor = typeof(NativeArray<JobHandle>).GetConstructor(new[] {
                    typeof(int), typeof(Allocator), typeof(NativeArrayOptions) });
                var found = body.Where(c => c.opcode == OpCodes.Call && Equals(c.operand, ctor)).ToArray();
                if (IL.One(State, found.Length)) IL.Redirect(found[0], AccessTools.Method(typeof(M02), nameof(Construct)));
            }
            catch (Exception e)
            {
                // fail-closed：异常时整条指令流原样返回（不半途改写），只记 Block 供诊断面读。
                if (State != null) Gate.Block(State, "M02 Transpiler 异常：" + Gate.Desc(e));
            }
            return body;
        }
    }
}
