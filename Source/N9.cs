using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // N9 · 加载期交叉引用解析：官方三段模板 + 失败整批作废回收敛重跑
    //
    // 官方原版已经在 Verse.DirectXmlCrossRefLoader.ResolveAllWantedCrossReferences
    // 里用了「并行 TryResolve -> lock 收集 -> 主线程 Apply」三段模板
    // （并行段、加锁段、串行 Apply 段）。
    // 本模块沿用同一套模板，只改三处：
    //   1) 分份数：官方固定 Environment.ProcessorCount 份。
    //      待处理条目少时，每份摊到的工作量低于实测的派发盈亏点，
    //      本模块改成分份数上限 = 条目数 / MinItemsPerBatch，且不超过处理器数。
    //   2) 结果槽：官方用 lock 保护的 HashSet；
    
    //   3) 失败处置：官方 GenThreading.ParallelForEach 在 worker 里逐项捕获异常、
    //      Log.Error("Error in ParallelForEach(): " + ex) 后继续跑同批其余项，
    //      失败项不落地。本模块保持同一日志口径（反射 Invoke 的
    //      TargetInvocationException 先解包再记，与宿主直调的原异常一致）；
    //      异常项计为未解析、不串行重跑。仅结构前提不满足（无异常、成功声称
    //      与字段实况不符）才在 Apply 前整批作废，用单线程原路重跑一遍。
    //
    // 回退登记（目标类型｜方法｜补丁方法短名｜宿主 DLL SHA256）：
    //   Verse.DirectXmlCrossRefLoader｜ResolveAllWantedCrossReferences(FailMode)｜N9.Prefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //   宿主 = Assembly-CSharp.dll，哈希常量见 Core.cs 的宿主指纹常量。
    //   回退：Gate.Release(s) 对本方法 Unpatch(All, owner) 并调 Clear()。
    [LeanModule("N9", "加载期交叉引用三段并行", 2), HarmonyPatch]
    public static class N9
    {
        public static ModuleState State;
        public const string ContractId = "N9.A1.load-crossref-3phase.v1";
        public const string ContractDescription = "改什么：游戏读 mod 定义时要把定义里写的名字换成真正的对象。这一步原版已经分给多个工作线程在跑；本模块沿用原版同一套「多线程各自算、收拢结果、主线程落地」的做法，只改三点：待解析条目数低于本机实测的接管线时直接走原版不并行；把并行份数从原版的处理器核数降到实测更优的档，并按条目数摊薄；结果改为按下标写入不再加锁。\n好处：有限。本机静态实测显示，条目数达到 1024 以上时最优并行相对单线程为 1.10 倍，条目数低于 1024 时为净亏损，因此本模块把接管线设在 2048 并放行——这意味着绝大多数中小型 mod 列表下本模块什么也不做。\n代价：默认关闭。第三方 mod 提供的自定义定义若在这一步里做了只能在主线程做的事（取贴图、掷随机数、弹窗），在工作线程上会得到错误结果；本模块只能事后核对，不能事前拦住。遇到字典型待解析项时整批不接管，交回原版处理。接管时会额外占用若干工作线程。\n安全：接管前逐条确认类型全落在已知的两类里，出现不认识的类型就不接管、直接走原版；算完逐条核对结构前提（声称成功的必须真取到了东西、声称成功的列表必须没有剩下未解析项），任一条不满足立即作废并用单线程重跑（工作线程抛异常的条目按原版口径逐项记错误日志后视为未解析，不重跑、不落地）；整批作废累计三次后，本模块在本次游戏进程内不再尝试接管，之后一律走原版，其中一次成功即把该计数清零；只要走原版以外的路径就一定停在本次调用内部，不会让半解析状态流出这一步。";

        // 接管线取自本机实测：
        
        // 条目数 512 时最优并行相对串行 0.94x（净亏损），1024 时首次越过 1（1.10x）。
        // 故接管线取 2048，为实测交点留出余量；低于该线的整批走原版，不进并行。
        private const int MinEngageCount = 2048;
        // 同一实测表：条目数达到接管线后，batch=4/8/16/28 四档最优值互有胜负且差距在噪声量级，
        // 而 batch=28（即官方默认的 ProcessorCount）从不优于 batch=8。取 8 为上限。
        private const int MaxBatchCount = 8;

        // ★ 探针槽位。Slot = 模块清单行号 16（由 Manifest[] 顺序实算得出，非抄录）。
        //   挂载形态与「为什么插桩点只能在 Prefix 里」见 `Install` 处注释。
        private const int Slot = 16;
        private const int MinItemsPerBatch = 8;
        private const long MaxRollbacks = 3;

        private static MethodInfo targetMethod;
        private static FieldInfo wantedRefsField;
        private static MethodInfo tryResolveMethod;
        private static MethodInfo applyMethod;
        private static FieldInfo resolvedDefField;
        private static readonly Dictionary<Type, FieldInfo> DefNamesFields = new Dictionary<Type, FieldInfo>();
        private static Type objectRefType;
        private static bool nestedResolved;

        private static long attempts, engaged, declined, rollbacks, faults, workerFaults;
        private static long lastCount, lastBatches, lastDone;
        
        /// 历史最大条目数：只做观测记录，不改任何阈值、不改行为。
        /// 与 lastCount（末次值）互补，便于观察条目规模波动。
        private static long maxCount;
        private static double lastParallelMs, lastSerialMs;
        private static string lastReason = "无";

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (targetMethod != null) return;
            targetMethod = AccessTools.Method(typeof(DirectXmlCrossRefLoader), "ResolveAllWantedCrossReferences",
                new[] { typeof(FailMode) });
            wantedRefsField = AccessTools.Field(typeof(DirectXmlCrossRefLoader), "wantedRefs");
        }

        private static void ResolveNested()
        {
            if (nestedResolved) return;
            nestedResolved = true;
            Type[] nested = typeof(DirectXmlCrossRefLoader).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++)
            {
                Type candidate = nested[i];
                if (candidate == null || candidate.IsAbstract) continue;
                string name = candidate.Name;
                if (name == "WantedRefForObject")
                {
                    objectRefType = candidate;
                    resolvedDefField = AccessTools.Field(candidate, "resolvedDef");
                }
            }
            Type baseType = typeof(DirectXmlCrossRefLoader).GetNestedType("WantedRef",
                BindingFlags.Public | BindingFlags.NonPublic);
            if (baseType == null) return;
            tryResolveMethod = AccessTools.Method(baseType, "TryResolve");
            applyMethod = AccessTools.Method(baseType, "Apply");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod == null ? new MethodBase[0] : new MethodBase[] { targetMethod };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            // ★ 探针槽位。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 1 个目标 1 个挂载点（Core.cs 中的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**不生效的特性**）⇒ 插桩点只能落在 `Prefix` 这一个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            Resolve();
            if (targetMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(typeof(N9).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic)));
        }

        public static MethodBase[] Watches()
        {
            Resolve();
            ResolveNested();
            List<MethodBase> list = new List<MethodBase>();
            list.AddRange(Gate.Methods(typeof(DirectXmlCrossRefLoader)));
            Type baseType = typeof(DirectXmlCrossRefLoader).GetNestedType("WantedRef",
                BindingFlags.Public | BindingFlags.NonPublic);
            if (baseType != null) list.AddRange(Gate.Methods(baseType));
            if (objectRefType != null) list.AddRange(Gate.Methods(objectRefType));
            MethodBase[] anchors = new MethodBase[]
            {
                AccessTools.Method(typeof(GenThreading), "ParallelForEach"),
                AccessTools.Method(typeof(GenThreading), "ParallelFor"),
                AccessTools.Method(typeof(GenDefDatabase), "GetDefSilentFail")
            };
            for (int i = 0; i < anchors.Length; i++)
                if (anchors[i] != null && list.IndexOf(anchors[i]) < 0) list.Add(anchors[i]);
            List<MethodBase> clean = new List<MethodBase>();
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && clean.IndexOf(list[i]) < 0) clean.Add(list[i]);
            return clean.ToArray();
        }

        // Validate 只在确凿的版本不符时返回非空（那本来就该由 G0 全表拦下）。
        // 运行期发现的一切「不适用」都走静默让步（记 State.Reason 与 Diagnostics），不发降级信：
        // 加载期模块一旦在固定环境里恒定降级，玩家看到的就是每次进游戏都弹信。
        public static string Validate()
        {
            Resolve();
            ResolveNested();
            if (Gate.ContractPolicyVersion < 4) return "N9要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "N9游戏二进制版本未认证";
            if (targetMethod == null) return "N9原入口签名缺失";
            if (wantedRefsField == null) return "N9原待解析集合字段缺失";
            if (!wantedRefsField.IsStatic) return "N9原待解析集合不是静态字段";
            if (tryResolveMethod == null) return "N9原解析方法缺失";
            if (applyMethod == null) return "N9原落地方法缺失";
            if (objectRefType == null || resolvedDefField == null) return "N9原单值型待解析项形状不符";
            if (AccessTools.Method(typeof(GenThreading), "ParallelForEach") == null) return "N9官方并行模板缺失";
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 返回 0 = 可接管，非 0 = 让步原因
        private static int Guard(List<object> items)
        {
            // 作废达上限后整个会话内不再尝试接管：省掉每批注定作废的往返。
            if (Volatile.Read(ref rollbacks) >= MaxRollbacks) return 4;
            if (items.Count < MinEngageCount) return 1;
            for (int i = 0; i < items.Count; i++)
            {
                Type type = items[i].GetType();
                string name = type.Name;
                if (name.IndexOf("WantedRefForDictionary", StringComparison.Ordinal) >= 0) return 2;
                if (name == "WantedRefForObject") continue;
                if (name.IndexOf("WantedRefForList", StringComparison.Ordinal) >= 0) continue;
                return 3;
            }
            return 0;
        }

        // 官方固定 ProcessorCount 份，本机即 28 份。
        // 实测：batch=28 在全部条目数档上都不优于 batch=8，故取 8 为上限。
        private static int BatchCount(int count)
        {
            int cores = Environment.ProcessorCount;
            if (cores < 1) cores = 1;
            int cap = MaxBatchCount < cores ? MaxBatchCount : cores;
            int byWork = count / MinItemsPerBatch;
            if (byWork < 1) byWork = 1;
            return byWork < cap ? byWork : cap;
        }

        [HarmonyPrefix]
        private static bool Prefix(FailMode failReportMode)
        {
            // ★ 探针**四槽齐全**——守卫假⇒Fallback；集合不可读/未达接管线/版本变化
            //   ⇒ 让步⇒Miss；并行通过核验并落地⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int revision = Gate.ContractRevision;
            attempts++;
            List<object> items;
            try
            {
                object raw = wantedRefsField.GetValue(null);
                System.Collections.IEnumerable source = raw as System.Collections.IEnumerable;
                if (raw == null || source == null) { lastReason = "待解析集合不可读"; declined++; State.Misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                items = new List<object>();
                foreach (object item in source) if (item != null) items.Add(item);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N9.读取待解析集合/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
            lastCount = items.Count;
            if (items.Count > maxCount) maxCount = items.Count;   
            int verdict = Guard(items);
            if (verdict != 0 || !Current(revision))
            {
                lastReason = verdict == 1 ? "条目数低于接管线" : verdict == 2 ? "含字典型待解析项" :
                    verdict == 3 ? "含未知待解析项类型" : verdict == 4 ? "作废次数已达上限" : "执行链版本变化";
                declined++;
                State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }

            bool[] outcomes = new bool[items.Count];
            int batches = BatchCount(items.Count);
            long done = 0;
            lastBatches = batches;
            Stopwatch watch = new Stopwatch();
            bool profiler = DeepProfiler.enabled;
            try
            {
                DeepProfiler.enabled = false;
                watch.Start();
                GenThreading.ParallelForEach(Indices(items.Count), delegate (int index)
                {
                    try
                    {
                        object value = tryResolveMethod.Invoke(items[index], new object[] { failReportMode });
                        outcomes[index] = value is bool && (bool)value;
                    }
                    catch (Exception e)
                    {
                        // 与宿主 GenThreading.ParallelForEach 同口径：逐项记日志后继续，
                        // 失败项保持 outcomes=false 不落地；这里不静默吞异常。
                        // 反射 Invoke 会把原异常包成 TargetInvocationException，先解包
                        // 使日志内容与宿主直调同一原异常一致。
                        Interlocked.Increment(ref workerFaults);
                        Log.Error("Error in ParallelForEach(): " + Unwrap(e));
                    }
                    finally
                    {
                        // 尝试过的条目计数（与宿主 tasksDone 按批计数同口径），
                        // 异常项也计入，避免把单项异常误判成整批未跑完。
                        Interlocked.Increment(ref done);
                    }
                }, batches);
                watch.Stop();
            }
            catch (Exception e)
            {
                watch.Stop();
                faults++;
                Gate.Block(State, "N9.并行段/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
            finally
            {
                DeepProfiler.enabled = profiler;
            }
            lastParallelMs = watch.Elapsed.TotalMilliseconds;
            lastDone = Interlocked.Read(ref done);

            // 出库浓度核对：逐条结构前提。任一项不满足 -> 作废并行结果，单线程重跑；
            // 但若已有工作线程异常（已按宿主口径记日志、失败项按未解析处理），
            // 不再串行重跑整批——重跑会让同一原异常重复记日志且改变失败项结局，与原版背离。
            long workerFaultCount = Interlocked.Read(ref workerFaults);
            bool intact = Consistent(items, outcomes);
            if (!intact && workerFaultCount == 0)
            {
                // 作废并重算 outcomes，但暂不落地：若 Guardian 在结算后判出宿主合同已变，
                // 交由原版重跑更安全（两侧都能得到正确结论，而本侧已有一部分 wanter 被写过）。
                SerialRerun(items, failReportMode, outcomes);
            }
            else if (workerFaultCount > 0)
            {
                lastReason = "工作线程异常" + workerFaultCount + "项（已按宿主口径记日志，失败项不落地不重跑）";
            }
            if (!Current(revision))
            {
                lastReason = "结算后执行链版本变化";
                declined++;
                State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            try
            {
                ApplyAndDrop(items, outcomes);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N9.落地段/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
            engaged++;
            State.Hits++;
            lastReason = "并行通过核验";
            rollbacksDoneReset();
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // 一次成功即为「该承载 twice 可持续」，把作废计数清零，
        // 避免偶发的一次作废（例如瞬时线程池饥饿）把本模块永久钉在让步分支上。
        private static void rollbacksDoneReset()
        { Interlocked.Exchange(ref rollbacks, 0); }

        // 反射 Invoke 抛出的 TargetInvocationException 解包为原异常，
        // 使日志内容与宿主直调同一路径时记录的原异常一致。
        private static Exception Unwrap(Exception e)
        {
            TargetInvocationException tie = e as TargetInvocationException;
            return (tie != null && tie.InnerException != null) ? tie.InnerException : e;
        }

        private static List<int> Indices(int count)
        {
            List<int> result = new List<int>(count);
            for (int i = 0; i < count; i++) result.Add(i);
            return result;
        }

        // 结构前提全部取自源码：
        //   WantedRefForObject.TryResolve 返回真时，它的 resolvedDef 字段必须非空
        //   WantedRefForList.TryResolve 返回真时，它的 defNames 必须被取空
        private static bool Consistent(List<object> items, bool[] outcomes)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (!outcomes[i]) continue;
                object reference = items[i];
                Type type = reference.GetType();
                if (type == objectRefType)
                {
                    object got = resolvedDefField.GetValue(reference);
                    if (got == null) return false;
                    continue;
                }
                FieldInfo pending = PendingField(type);
                if (pending == null) return false;
                object list = pending.GetValue(reference);
                System.Collections.ICollection collection = list as System.Collections.ICollection;
                if (collection == null || collection.Count != 0) return false;
            }
            return true;
        }

        private static FieldInfo PendingField(Type type)
        {
            FieldInfo found;
            if (DefNamesFields.TryGetValue(type, out found)) return found;
            found = AccessTools.Field(type, "defNames");
            DefNamesFields[type] = found;
            return found;
        }

        // 作废后的单线程重跑：整批逐条重新解析，结果覆盖同一个 outcomes 数组。
        // 之所以敢重算而不回滚，是因为接管的两类 TryResolve 重复调用是幂等的：
        //   单值型 → 同一个 FieldInfo 写同一个 Def
        //   列表型 → 每成功一条就把该条从 defNames 摘掉，重算只会读到空待办
        // 重算完不在这里落地，交回 Prefix 统一 ApplyAndDrop，保证落地路径只有一条。
        private static void SerialRerun(List<object> items, FailMode failReportMode, bool[] outcomes)
        {
            rollbacks++;
            lastReason = "结构前提不满足";
            Stopwatch watch = new Stopwatch();
            watch.Start();
            for (int i = 0; i < items.Count; i++)
            {
                try
                {
                    object value = tryResolveMethod.Invoke(items[i], new object[] { failReportMode });
                    outcomes[i] = value is bool && (bool)value;
                }
                catch (Exception e)
                {
                    // 不静默吞：记日志后按未解析处理（串行重跑是本模块内部恢复路径，
                    // 日志前缀与宿主并行模板区分，不冒充同一来源）。
                    outcomes[i] = false;
                    Log.Error("N9 serial rerun failed: " + Unwrap(e));
                }
            }
            watch.Stop();
            lastSerialMs = watch.Elapsed.TotalMilliseconds;
            if (rollbacks >= MaxRollbacks) lastReason = lastReason + "（已达作废上限，转交原版）";
        }

        // 落地顺序按 wantedRefs 原顺序，不再依赖 HashSet 的枚举顺序。
        // 本模块接管的两类里 Apply 都是基类空实现，
        // 真正的写入发生在 TryResolve 内部；这里保留调用只为与原版形态完全一致。
        private static void ApplyAndDrop(List<object> items, bool[] outcomes)
        {
            for (int i = 0; i < items.Count; i++)
                if (outcomes[i]) applyMethod.Invoke(items[i], null);
            object raw = wantedRefsField.GetValue(null);
            System.Collections.IList live = raw as System.Collections.IList;
            if (live == null) return;
            HashSet<object> settled = new HashSet<object>();
            for (int i = 0; i < items.Count; i++) if (outcomes[i]) settled.Add(items[i]);
            for (int i = live.Count - 1; i >= 0; i--)
                if (live[i] != null && settled.Contains(live[i])) live.RemoveAt(i);
        }

        public static void Clear()
        {
            attempts = 0;
            engaged = 0;
            declined = 0;
            rollbacks = 0;
            faults = 0;
            workerFaults = 0;
            lastCount = 0;
            maxCount = 0;                                        
            lastBatches = 0;
            lastDone = 0;
            lastParallelMs = 0;
            lastSerialMs = 0;
            lastReason = "无";
            DefNamesFields.Clear();
        }

        public static string Report()
        {
            return "N9 尝试=" + attempts + "｜接管=" + engaged + "｜让步=" + declined + "｜作废重跑=" + rollbacks + "｜故障=" + faults + "｜末次条目=" + lastCount + "｜最大条目=" + maxCount + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "N9 " + status + "｜尝试=" + attempts + "｜接管=" + engaged + "｜让步=" + declined +
                "｜作废重跑=" + rollbacks + "｜故障=" + faults + "｜末次条目=" + lastCount +
                "｜最大条目=" + maxCount + "｜" +   
                "｜末次份数=" + lastBatches + "｜末次跑完=" + lastDone +
                "｜并行毫秒=" + lastParallelMs.ToString("F3") + "｜重跑毫秒=" + lastSerialMs.ToString("F3") +
                "｜末次原因=" + lastReason;
        }
    }
}
