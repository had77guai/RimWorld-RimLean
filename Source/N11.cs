using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // N11 · 官方并行段竞态修复（官方多线程寻路数据汇总方法）
    //
    // 四元组回退列（宿主 DLL 均为 Assembly-CSharp.dll；SHA256 常量在 Core.cs 中 Gate 的已知宿主哈希名单）：
    //   Verse.PathFinderMapData ｜ GatherData ｜ GatherData_Transpiler ｜ 宿主哈希校验
    //
    
    // 该判断的官方方法体保留原结构与调用顺序，
    // 仅在并行窗口内把共享标记的写升级为 Interlocked。
    [LeanModule("N11", "官方并行段竞态修复", 2, HostGen.V17), HarmonyPatch]
    public static class N11
    {
        public static ModuleState State;
        
        //   **不得**声明 `Slot` 字段（SelfCheck 双向对账会抛）。
        //   依据：`Validate()` 的最后一个出口**无条件**返回非空理由 ——
        //   「目标调用位于编译器闭包内，转译器永不命中；竞态前提经复核不成立，本版诚实禁用」
        //   ⇒ `return null` 路径数 = 0（逐个 return 复核确认：3 个出口全非空），
        //   ⇒ 本模块**设计上永不启用**，`CreateClassProcessor(...).Patch()` 不产生任何有效挂载。
        //   与 N10 的区别：N10 是零挂载形态（Install 空体），
        //   本模块是**自禁用**形态（仍会被挂载，但 Validate 恒非空 ⇒ 门不放行）。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "N11.A2.vanilla-race-fix.v1";
        public const string ContractDescription = "改什么：本模块当前处于停用状态，一个补丁都不会安装。它原本要做的事是把官方多线程寻路数据汇总里"
            + "一处无同步的布尔写入改成原子写入。本机复核认定这条待修的竞态前提不成立——写入是同值幂等的布尔写，读取发生在并行段的汇合"
            + "屏障之后，写与读之间已有先后关系；同时原有转译器所瞄的方法体内并不含目标调用点，真实调用点被编译器搬进了闭包，转译器"
            + "永远不会命中。判定结果是「无可修之缺陷」，因此本模块选择诚实停用，而不是装一个永远不生效的补丁。\n"
            + "好处：没有运行期收益可言。它的实际作用是把「为什么不做」写成可复核的判据，免得后续世代重复考古。\n"
            + "代价：启用后不会得到任何提速，也不会得到任何稳定性改善。停用原因在启用核验时就指名本模块并弹一封信告知，这是恒定结果，"
            + "不是运行时故障。\n"
            + "安全网：停用发生在打补丁之前，官方寻路数据汇总方法保持原样，代码路径零改动；本模块不包装官方多线程写入，也不引入原子操作。"
            + "将来若拿到运行时证据证明确有竞态，再按新证据重写。";

        private static long gatherCalls, shapeMatched, shapeMismatch, fixApplied, blocked;
        private static bool dedupBusy;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodBase m in Targets()) if (m != null) yield return m;
        }

        public static string Validate()
        {
            return "N11 已退役（Targets()=0，不挂载；目标调用位于编译器闭包内、转译器永不命中，竞态前提经复核不成立，本版诚实禁用 ⇒ 正式退役）";
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // Verse.PathFinderMapData.GatherData 转译：
        //  官方原文（并行段数据汇总片段）：
        //    Parallel.ForEach(sources, delegate(IPathFinderDataSource source)
        
        //  其中 anyChanged 是闭包提升到 <>c__DisplayClass 实例字段的 bool，多线程并发写，无同步。
        
        //  → call bool MarkChanged(this, requests, cellDeltas)（三槽栈形逐槽对齐，委托回原调用取结果）；
        
        //  本转译器当前不可达，仅保证将来启用时栈形正确且失败不返回半改写流。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> GatherData_Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                MethodInfo hook = AccessTools.Method(typeof(N11), nameof(MarkChanged));
                MethodBase target = AnyIncrementally;
                var body = IL.Copy(instructions);
                if (hook == null || target == null)
                {
                    Interlocked.Increment(ref shapeMismatch);
                    return IL.Copy(instructions);     // 替换体不可得或锚点不可得：返回未改写新流
                }
                // 先只收集命中序号、不改任何指令；仅恰好 1 处时才在副本上改写该一处。
                var hits = new List<int>();
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction c = body[i];
                    if (IL.Calls(c, target) && c.opcode == OpCodes.Callvirt && FollowedByPlainTrueStore(body, i))
                        hits.Add(i);
                }
                if (hits.Count != 1)
                {
                    Interlocked.Increment(ref shapeMismatch);
                    return IL.Copy(instructions);     // 形态不符（含 0 处/多处）：返回未改写新流，绝不返回半改写副本
                }
                CodeInstruction hit = body[hits[0]];
                hit.opcode = OpCodes.Call;
                hit.operand = hook;
                Interlocked.Increment(ref shapeMatched);
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "N11.GatherData转译/" + Gate.Desc(e));
                return IL.Copy(instructions);         // 失败返回未改副本，禁止返回可能半改写的 body
            }
        }
        
        private static bool FollowedByPlainTrueStore(List<CodeInstruction> body, int callIndex)
        {
            for (int j = callIndex + 1; j < body.Count && j <= callIndex + 4; j++)
            {
                CodeInstruction c = body[j];
                if (c.opcode == OpCodes.Brfalse || c.opcode == OpCodes.Brfalse_S) continue;
                if (c.opcode == OpCodes.Ldc_I4_1)
                {
                    for (int k = j + 1; k < body.Count && k <= j + 3; k++)
                    {
                        CodeInstruction s = body[k];
                        if (s.opcode == OpCodes.Stfld && IsBoolField(s.operand)) return true;
                        if (s.opcode != OpCodes.Nop) return false;
                    }
                    return false;
                }
                return false;
            }
            return false;
        }

        private static bool IsBoolField(object operand)
        {
            FieldInfo f = operand as FieldInfo;
            return f != null && f.FieldType == typeof(bool);
        }

        private static MethodBase AnyIncrementally
        {
            get
            {
                Type t = typeof(PathFinderMapData).Assembly.GetType("Verse.IPathFinderDataSource", false);
                if (t == null) return null;
                return t.GetMethod("UpdateIncrementally", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
        }

        
        // bool UpdateIncrementally(IEnumerable<PathRequest>, List<IntVec3>) 逐槽对齐，返回值语义一致
        // （true 表示该 source 确认有变更）。本方法只委托回原调用取结果并累计诊断计数；其后原有的
        
        // 本模块 Validate 恒非空（本版诚实禁用），本方法当前不可达。
        public static bool MarkChanged(IPathFinderDataSource self, IEnumerable<PathRequest> requests, List<IntVec3> cellDeltas)
        {
            Interlocked.Increment(ref gatherCalls);
            try
            {
                bool result = self != null && self.UpdateIncrementally(requests, cellDeltas);
                if (result)
                {
                    if (Gate.CanUse(State)) Interlocked.Increment(ref fixApplied);
                    Interlocked.CompareExchange(ref SharedFlags.AnyChanged, 1, 0);
                }
                return result;
            }
            catch (Exception e)
            {
                Gate.Block(State, "N11.MarkChanged/" + Gate.Desc(e));
                throw;                                        
            }
        }

        private static class SharedFlags
        {
            public static int AnyChanged;
        }

        public static void Clear()
        {
            if (dedupBusy) return;
            dedupBusy = true;
            try
            {
                gatherCalls = 0; shapeMatched = 0; shapeMismatch = 0;
                fixApplied = 0; blocked = 0;
            }
            finally { dedupBusy = false; }
        }

        public static string Report()
        {
            return "N11 gatherCalls=" + gatherCalls + " fixApplied=" + fixApplied + " shapeMatched=" + shapeMatched + " shapeMismatch=" + shapeMismatch + " blocked=" + blocked;
        }

        public static string Diagnostics()
        {
            return "N11 gatherCalls=" + gatherCalls + " fixApplied=" + fixApplied
                + " shapeMatched=" + shapeMatched + " shapeMismatch=" + shapeMismatch
                + " blocked=" + blocked;
        }
    }
}
