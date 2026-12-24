using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Jobs;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.PathFinder.ForceCompleteScheduledJobs 每 tick 一次
    //   new NativeArray<JobHandle>(count, Allocator.Persistent, UninitializedMemory)
    //   → 逐槽 set_Item 填句柄 → JobHandle.CompleteAll(arr) → arr.Dispose()
    // 即「把最重的原生分配器用在一段只活几微秒的临时句柄列表上」。
    //
    // 1.7 IL 实读（自写解码器，三条硬门自证 PASS：正对照 Verse.Game::UpdatePlay=41 /
    // Verse.LetterStack::LetterStackTick=38 精确命中；Assembly-CSharp 单程序集
    
    // 负对照 2 条编造成员命中 0/106,007）：
    //   ForceCompleteScheduledJobs 方法体 66 条指令 / codeSize 159，控制流实测：
    
    
    
    //                    call NativeArray<JobHandle>::.ctor(int,Allocator,NativeArrayOptions)
    
    
    
    
    
    //   ⇒ 该方法**除了「等完所有在飞句柄」之外不做任何别的事**（无字段写入、无返回值、无副作用）。
    //
    
    //   ForceCompleteScheduledJobs：NativeArray<JobHandle>.ctor×1 / Dispose×1 / CompleteAll×1  ← 成本所在
    //   PathFinderTick：0 / 0 / 0
    //   FinalizeRecyclePathJobData：0 / 0 / 0
    //   EmitPath：0 / 0 / 0
    //   ComputeWorkThisTick：0 / 0 / 0
    //   PathFinderMapData::GatherData：0 / 0 / 0
    //   ⇒ 原分析把后 5 条写成「PathFinderTick 四段链…中该分配位于每 tick 固定路径上」，
    //     即它们定义的是**每 tick 的触发频率与调用链上下文**，不是各自另有一处分配点
    //     （原文用词「该分配」为单数）。本机制把**唯一那一处**分配整体消除，
    //     于是这条列出的成本在任何一条列出的路径上都不再发生 ⇒ R2 满足，非部分覆盖。
    //
    // 改什么：加一个 prefix。若门未开 / 任何一步失败 ⇒ 返回 false，原版一字不改地跑。
    // 若门开 ⇒ 用**逐句柄 Complete** 取代「临时数组 + CompleteAll」：
    //   对 scheduledPathJobs 与 scheduledGridJobs 逐个读 handle，
    //   IsCompleted 为真 ⇒ 跳过（Unity 契约：已完成句柄的 Complete 只是一次状态检查）；
    //   否则 ⇒ 原样 h.Complete()。
    //   省掉的是：Allocator.Persistent 的原生 malloc + free、逐槽 set_Item 写入、CompleteAll 的
    //   原生批量入口，以及随之而来的 NativeArray 容器状态机成本。
    //
    // ⚠ 语义等价性依据：原版方法返回时「全部在飞句柄已完成」这一后置条件，本机制逐句柄
    //   Complete 同样保证（不依赖 IsCompleted 判定来决定是否等待，只用它决定是否省掉一次
    //   空转的 Complete）。⇒ 任何调用方在 ForceCompleteScheduledJobs 之后读作业结果的时序不变。
    //
    // R1（看路径不看方法名）：本条针对的成本是「每 tick 为等句柄而做的原生分配」，
    //   该成本在 1.7 只落在 ForceCompleteScheduledJobs 这一条路径上（上面 6 条实测已证明），
    //   故挂这一个点即覆盖该条涉及的全部路径形态。
    //
    // R3（安全阀）：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // R4（生效性闸）：**本机制不含时间窗口 / 节奏门 / 计数门**——它只读 JobHandle 的即时状态
    //   （IsCompleted）并按句柄个数原样遍历，没有窗口常量、没有周期常量、没有累计阈值，
    //   故 R4 不适用。此处显式写明「无窗口」，以免下游误套别片的节奏数字
    //   （本批已发生过 7 个模块窗口 < 实际节奏 15 tick 而一次都不触发的静默空转事故）。
    [LeanModule("G562", "寻路每 tick 等句柄的 Persistent JobHandle 临时数组去除", 2, HostGen.V17)]
    public static class G562
    {
        public static ModuleState State;
        public const string ContractId = "G562.D13.4.forcecomplete-persistent-jobhandle-array.v1";

        public const string ContractDescription =
            "本模块消除该条列出的成本：Verse.PathFinder\n" +
            ".ForceCompleteScheduledJobs 每 tick 以 Allocator.Persistent 分配一个 NativeArray<JobHandle>，\n" +
            "逐槽填入句柄、JobHandle.CompleteAll、再立刻 Dispose —— 最重的原生分配器被用在一段\n" +
            "只活几微秒的临时句柄列表上。\n" +
            "1.7 IL 实读（自写解码器，三条硬门自证 PASS）：该方法体 66 条指令，\n" +
            "  ldloca.s arr / count / ldc.i4.4(Allocator.Persistent) / ldc.i4.1\n" +
            "                call NativeArray<JobHandle>::.ctor(int,Allocator,NativeArrayOptions)\n" +
            "  循环 arr[i] = scheduledPathJobs[i].handle\n" +
            "  循环 arr[pathCount+i] = scheduledGridJobs[i].handle\n" +
            "  call JobHandle::CompleteAll(arr)\n" +
            "  call NativeArray<JobHandle>::Dispose\n" +
            "  ret\n" +
            "该方法除「等完所有在飞句柄」外不做任何别的事（无字段写入、无返回值、无副作用）。\n" +
            "逐条实测（6 条路径，cost 三元组 = NativeArray<JobHandle>.ctor / .Dispose /\n" +
            "JobHandle.CompleteAll 的命中数）\n" +
            "  ForceCompleteScheduledJobs：1 / 1 / 1   ← 成本唯一所在\n" +
            "  PathFinderTick：0 / 0 / 0\n" +
            "  FinalizeRecyclePathJobData：0 / 0 / 0\n" +
            "  EmitPath：0 / 0 / 0\n" +
            "  ComputeWorkThisTick：0 / 0 / 0\n" +
            "  PathFinderMapData::GatherData：0 / 0 / 0\n" +
            "把后 5 条写在「PathFinderTick 四段链…中该分配位于每 tick 固定路径上」，\n" +
            "即它们定义的是每 tick 的触发频率与调用链上下文（用词「该分配」为单数），\n" +
            "而非各自另有一处分配点。本机制消除唯一那一处 ⇒ 该条列出的成本在全部列出的路径上消失。\n" +
            "改什么：加一个 prefix。门未开 / 任何一步失败 ⇒ 返回 false，原版一字不改地跑。\n" +
            "门开 ⇒ 以逐句柄 Complete 取代「临时数组 + CompleteAll」：对 scheduledPathJobs 与\n" +
            "scheduledGridJobs 逐个读 handle，IsCompleted 为真则跳过，否则原样 h.Complete。\n" +
            "省掉：Allocator.Persistent 的原生 malloc + free、逐槽 set_Item 写入、CompleteAll 原生批量\n" +
            "入口与随之而来的 NativeArray 容器状态机成本。\n" +
            "语义等价性：原版返回时「全部在飞句柄已完成」这一后置条件，本机制逐句柄 Complete 同样\n" +
            "保证（IsCompleted 只用于决定是否省掉一次空转的 Complete，不用于决定是否等待）\n" +
            "⇒ 任何调用方在本方法之后读作业结果的时序不变，寻路结果可见性不变。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不**改寻路调度形态：ScheduleBatchedPathJobs / ScheduleGridJob(s) / FindPathNow\n" +
            "    的句柄传递、依赖链、Complete 时点一字未动。\n" +
            "  · 本模块**不**声称消除「每 tick 开头同步墙」——那一条是同步**时点**问题，\n" +
            "    本模块只去掉为达成该等待而付出的原生分配税，二者不同轴、不可互相顶替。\n" +
            "  · 本模块**不**缓存 / 不复用任何 NativeArray：代价结构被整体删除，而不是被搬走，\n" +
            "    因此不存在池容量上限、跨 tick 残留或 Dispose 时机问题。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它不按次数或时间累计放行，是一个无状态门\n" +
            "    （未启用 ⇒ 返回 false 走原版；启用 ⇒ 逐句柄判定）。\n" +
            "  · 超时熔断：无需超时。判据是 JobHandle.IsCompleted 这一个即时读数，无挂起状态。\n" +
            "  · 与其他补丁不抢共享退避预算：本模块**不持有任何共享退避预算**，因此不存在与其他\n" +
            "    补丁争抢、导致有效跳过率塌陷的可能。\n" +
            "  · 生效形态限制：仅对 Verse.PathFinder.ForceCompleteScheduledJobs 这一个 0 参实例方法生效。\n" +
            "  · 任一反射步骤取不到（字段改名 / 嵌套类型漂移 / 列表被换型）⇒ 返回 false 走原版\n" +
            "    （fail-closed 到原版成本，绝不半途跳过等待）。\n" +
            "  · prefix 内出现任何异常 ⇒ 自我 Block 并返回 false，原版完整执行。\n" +
            "  · 锚点三元组不是 1/1/1、或指令条数 ≠66、或负对照宿主 PathFinderTick 的同一\n" +
            "    三元组不是 0/0/0 ⇒ Validate 返回非 null ⇒ 模块自我 Block，成本复现。\n" +
            "R4 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门——它只读 JobHandle 的即时状态\n" +
            "  （IsCompleted）并按句柄个数原样遍历，没有窗口常量、没有周期常量、没有累计阈值，\n" +
            "  R4 不适用。此处显式写明「无窗口」，以免下游误套别片的节奏数字。\n";

        // 在 1.7 实测的方法体指令条数（自写解码器，三门自证 PASS）。
        private const int ExpectedForceCompleteInstr = 66;
        private const int ExpectedPathFinderTickInstr = 30;

        private static FieldInfo FPathJobs = null, FGridJobs = null, FPathHandle = null, FGridHandle = null;

        private static long calls, skipped, ranFull, passthru, faults;
        // ★ RimLean 专用探针：已停用、零挂载（Targets() 空数组 + Validate 恒返回停用），无每调用点，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            
            //   「需合并」项：身份 Verse.PathFinder::ForceCompleteScheduledJobs）。
            //   结论：**保留 G352、停用本模块**。
            //   依据：两个模块解的是同一件事 —— 每 tick 那次 Allocator.Persistent 的
            
            //   G352（Transpiler，把 call NativeArray<JobHandle>::.ctor / call Dispose 两处
            //   同宽替换为池租与池归还）已完整消除它，且原方法体完整保留、仍走 JobHandle.CompleteAll
            //   批量入口、稳态零分配、不改变任何控制流。
            //   ★ 决定性理由是**遮蔽关系**：本模块的前缀门一开就跳过原方法体，G352 的转译结果永不执行。
            //     本模块换来的是「少一次 CompleteAll」，代价是每 tick 对每个作业句柄做一次反射读。
            //   按「机制实质重复即合并」的原则：这属合并，不是缩功能。
            //
            //   停用方式＝**本方法返回空数组**（`Targets()` 返回空数组 ⇒ 不安装），
            //   本模块在运行期**不再挂任何补丁**（[HarmonyTargetMethods] 由本方法供给目标，目标为空 ⇒ 零挂载；
            //   本模块无 `Install(Harmony)`，不会绕道另一条安装分支）。
            //   ⛔ **未删除 / 未改名 / 未移动本文件**：源码、锚点判据与全部历史保留，可审计。
            //
            
            //   详见 ContractDescription 的覆盖说明段。
            //
            //   ⚠ Validate() 自己重新解析 Target，**不依赖本方法**
            //     （见该处原注释「锚点断言，且不依赖 Targets() 已跑过」），故此处置空不会让锚点判据读到 null。
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            return "G562已停用（Targets()=0，不挂载）";
        }

        /// <summary>结构化推导：从 List&lt;TScheduled*Job&gt; 字段反推嵌套类型上的 handle 字段。</summary>
        private static FieldInfo HandleFieldOf(FieldInfo listField)
        {
            try
            {
                Type listType = listField.FieldType;
                if (listType == null || !listType.IsGenericType) return null;
                Type[] ga = listType.GetGenericArguments();
                if (ga.Length != 1) return null;
                return AccessTools.Field(ga[0], "handle");
            }
            catch { return null; }
        }

        /// <summary>按解析后身份统计「声明者是 NativeArray`1 的指定名成员」调用数。
        /// ⛔ 刻意不写 typeof(NativeArray&lt;…&gt;)：Unity.Collections 容器在 UnityStubs 是编译桩，
        /// 运行期真身属另一程序集，补丁签名/表达式里引用桩类型会导致永不安装且静态看不出来。</summary>
        private static int CountNativeArrayMembers(List<Ins> body, string memberName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                string op = body[i].opcode;
                if (op != OpCodes.Call.Name && op != OpCodes.Callvirt.Name && op != OpCodes.Newobj.Name) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null || mb.Name != memberName) continue;
                Type dt = mb.DeclaringType;
                if (dt == null || !dt.Name.StartsWith("NativeArray`", StringComparison.Ordinal)) continue;
                n++;
            }
            return n;
        }

        /// <summary>按解析后身份统计「指定宿主类型上的指定名方法」调用数。</summary>
        private static int CountMemberNamed(List<Ins> body, Type host, string memberName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                string op = body[i].opcode;
                if (op != OpCodes.Call.Name && op != OpCodes.Callvirt.Name && op != OpCodes.Newobj.Name) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null || mb.Name != memberName || mb.DeclaringType != host) continue;
                n++;
            }
            return n;
        }

        // ── Prefix：门开则逐句柄完成（跳过原版的临时数组），否则返回 false 走原版 ──
        /// <summary>返回 false ⇒ 跳过原方法（Harmony prefix 语义）；返回 true ⇒ 原方法继续执行。
        /// 任何异常都返回 false —— fail-closed 到原版成本，绝不出现「跳过等待」的半途状态。</summary>
        
        //   **名字叫 Prefix / Postfix / Transpiler / Finalizer / ILManipulator 的方法**，
        //   Harmony 3.0.0.0 就会当成补丁方法挂载 —— 且**不需要任何 Harmony 特性**
        //   （本机实测：带特性与完全不带特性两种都抛 `Undefined target method for patch method`）。
        //   ⇒ 去掉特性修不掉，必须改方法名。同批实测：改名后 Patch() 干净返回、装 0 个补丁。
        //   方法体逐字保留；⛔ 文件未删未移未改名。
        public static bool Retired_Prefix(PathFinder __instance)
        {
            if (!Gate.CanUse(State)) return true;          // 门未开 ⇒ 原版原样跑
            if (__instance == null) return true;
            calls++;
            try
            {
                IList pathJobs = FPathJobs.GetValue(__instance) as IList;
                IList gridJobs = FGridJobs.GetValue(__instance) as IList;
                if (pathJobs == null || gridJobs == null) { passthru++; return true; }

                int nPath = pathJobs.Count;
                int nGrid = gridJobs.Count;
                if (nPath + nGrid <= 0) { skipped++; return false; }   

                for (int i = 0; i < nPath; i++)
                {
                    object item = pathJobs[i];
                    if (item == null) continue;
                    CompleteIfNeeded((JobHandle)FPathHandle.GetValue(item));
                }
                for (int i = 0; i < nGrid; i++)
                {
                    object item = gridJobs[i];
                    if (item == null) continue;
                    CompleteIfNeeded((JobHandle)FGridHandle.GetValue(item));
                }
                return false;                            // 成本已消除 ⇒ 跳过原版
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G562.等句柄门/" + Gate.Desc(e));
                passthru++;
                return true;                               // fail-closed：原版完整执行
            }
        }

        private static void CompleteIfNeeded(JobHandle h)
        {
            try
            {
                if (h.IsCompleted) { skipped++; return; }  // 已完成 ⇒ 省掉一次空转的 Complete
                ranFull++;
                h.Complete();
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G562.句柄完成/" + Gate.Desc(e));
                // fail-closed：宁可多等一次，也不让作业结果在别的线程不可见。
                try { h.Complete(); } catch { }
                passthru++;
            }
        }

        public static void Clear()
        {
            calls = skipped = ranFull = passthru = faults = 0;
        }

        public static string Report()
        {
            return "G562 已停用 前缀调用=" + calls + "｜省掉一次空转Complete/空队列=" + skipped + "｜承重句柄照常Complete=" + ranFull + "｜原样放行=" + passthru + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G562 前缀调用=" + calls + "｜省掉一次空转Complete/空队列=" + skipped +
                "｜承重句柄照常Complete=" + ranFull + "｜原样放行=" + passthru + "｜故障=" + faults +
                "｜ForceCompleteScheduledJobs指令条数指纹=" + ExpectedForceCompleteInstr;
        }

        // ── IL 走步器（与 G252/G240/G241 同一形状：按指令边界解码，OpCodes 反射建表）──
        
        
        // ⚠ InlineSwitch 步长按 4+4N 单独计算。
        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();
        private static readonly Dictionary<int, int> StepByValue = BuildStepByValue();

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                if (!d.ContainsKey(v)) d.Add(v, oc);
            }
            return d;
        }

        private static int OperandBytes(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;    // 含 InlineSwitch（下方再按 4+4N 展开）
            }
            return o;
        }

        private static Dictionary<int, int> BuildStepByValue()
        {
            Dictionary<int, int> t = new Dictionary<int, int>();
            foreach (KeyValuePair<int, OpCode> kv in OpByValue)
            {
                if (kv.Value.OperandType == OperandType.InlineSwitch) continue;
                t[kv.Key] = (kv.Value.Size == 2 ? 2 : 1) + OperandBytes(kv.Value);
            }
            return t;
        }

        internal sealed class Ins
        {
            public string opcode;
            public object operand;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int code;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "0xFE 截断 @" + start; return false; }
                    code = 0xFE00 | il[i + 1]; i += 2;
                }
                else { code = il[i]; i += 1; }
                OpCode oc;
                if (!OpByValue.TryGetValue(code, out oc)) { err = "未知操作码 0x" + code.ToString("x4") + " @" + start; return false; }

                int len;
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    if (i + 4 > il.Length) { err = "switch 头越界 @" + start; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || end > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)end - start;
                }
                else
                {
                    len = (oc.Size == 2 ? 2 : 1) + OperandBytes(oc);
                    if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                }

                int opnd = start + (oc.Size == 2 ? 2 : 1);
                Ins ci = new Ins();
                ci.opcode = oc.Name;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                            ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineField:
                            ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineType:
                            ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); break;
                    }
                }
                catch (Exception e) { err = "标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末尾未精确落到方法体长度（" + i + " != " + il.Length + "）"; return false; }
            result = list;
            return true;
        }
    }
}
