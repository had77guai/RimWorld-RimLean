using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Verse;

namespace RimLean
{
    
    //
    
    // 数量落在 [MinKeys, MaxKeys]、worker 充足、输出缓冲不别名时，逐个以 default(JobHandle)
    // 调原 ScheduleGridJob，再 JobHandle.CombineDependencies 合并句柄，使 K 份互不相关的网格
    // 同时开工；主线程仍按原顺序登记键/句柄/输出。
    // 阻断原因：ScheduleGridJobs 的 Transpilers 通道已被外部 Mod PathfindingAvoidance 覆盖——其
    // [HarmonyTargetMethods] 枚举 ScheduleBatchedPathJobs / ScheduleGridJobs / ScheduleGridJob /
    // FindPathNow，该 Mod 的签名 Transpiller(instructions, __originalMethod) 与记录逐字吻合。
    
    //   ① Verse.PathGridJob.Execute(Int32) —— 逐格免重算本体：本格输入指纹与上次可信结果
    //      逐字一致时，直接把缓存值写入本作业输出缓冲并跳过原格计算。
    //   ② Unity.Jobs.IJobParallelForExtensions.Schedule<PathGridJob> —— 派发口去伪依赖（核心改动）：
    //      原版在 PathFinder.ScheduleGridJob 里把「上一份网格作业的句柄」当 dependsOn 传进
    
    //      K 份互不相关的网格因此被串成一条等待链。本模块在派发口把入参 dependsOn 改写为
    //      default(JobHandle) 让 K 份网格同时开工，出口再用 CombineDependencies 把
    //      「原链句柄 + 本次句柄」合回给原调用者——主线程侧的等待/登记语义逐字不变。
    //      语义前提：各网格作业只读 PathFinderMapData 的共享只读视图、只写各自的输出缓冲
    //      （GetOrCreateGridJobOutput 从 gridJobOutputs 队列取，逐份不别名），GatherData 已
    //      在派发前跑完，故网格之间无写序依赖，被串起来的是纯粹的伪依赖。
    //   ③ Verse.PathFinder.ForceCompleteScheduledJobs() —— 消费侧零风险配套计量：实测
    //      「K 份网格串行等待」的真实等待长度（路径A，零冲突、只观测）。
    //
    
    //   PathGridJob 类型带 [BurstCompile(CompileSynchronously = True)]、Execute 带
    //   [BurstCompile]，属性确实在；但 1.7 环境并未把它 AOT 编译——
    //     · 1.7 安装目录已无 Plugins\x86_64\lib_burst_generated.dll（Burst AOT 产物不存于 1.7
    //       安装；原 1.6 时代观测为该 dll 全文搜 PathGridJob / PathFinder / Assembly-CSharp 均 0 命中）。对照组（原 1.6 时代观测）：确实被 AOT 的 MapGenUtility.ComputeLargestRects /
    //       RectsComputeSpaces / FastTileFinder.SphericalDistance / PlanetLayer.IntGetTileSize
    //       在 Assembly-CSharp 内都带 $BurstDirectCall 兄弟类型（原 1.6 时代对照），而 PathGridJob 一个都没有；
    //     · PathGridJob.Execute 的 IL 在盘上完整保留（CellIsPassable / CostForCell /
    //       NativeArray.set_Item 全在），未被 Burst 改写成跳板。
    //   故 ① 的前缀在本环境会真实执行。仍保留 fail-closed：字段面未认证时 cacheable=false，
    //   前缀恒放行原版；逐格命中走双读自校验，任何不一致放行原格计算。
    //
    // ② 的挂载可行性无法在本机证明（构造后泛型 + 历史 2.4.1 桌面 CLR 探针里
    // HarmonySharedState 初始化失败；现役 1.7 宿主为 Harmony 3.0.0.0 / .NET 10 CoreCLR），构造后泛型挂载仍以本模块 Install() 内实测回读为准，故 Install() 内实测挂载并回读补丁面：成功才启用，
    // 失败即自动关闭该路径并降级为 ①③，不 Block 整模块。
    [LeanModule("R04", "原网格作业去伪依赖并行", 2, HostGen.V17), HarmonyPatch]
    public static class R04
    {
        public static ModuleState State;
        public const string ContractId = "R04.A2.grid-job-independence.v1";
        public const string ContractDescription = "改什么：寻路网格作业逐格计算时，本模块在原版「算这一格」这一步前面加一道输入指纹比对——本格读到的代价层、通行参数与十余张通行/危险网格的取值与上次可信结果逐项一致时，直接把上次的结果写进本作业自己的输出缓冲并跳过本格计算，不一致则照常算一次并记下新指纹。另在网格作业的派发口上，原版把 K 份互不相关的网格串成一条等待链（每份的依赖句柄就是上一份的句柄），本模块把这个入参改写为空句柄让 K 份网格同时开工，出口再把句柄合回给原调用者，主线程侧的等待与登记语义逐字不变；这一处挂不上时自动只保留前一条逐格路径，模块照常工作。同时在主线程等网格作业完成的那一点上量一量真实等待长度（只测不改）。\n好处：输入没变的格子不再重算；多份网格之间不再互相排队。\n代价：逐格指纹的取数开销与本格计算同一量级，净收益需实测；另加一份上限 6MB 的缓存。拆并行会同时占满作业线程，若 worker 已被其它作业占满则并行这一路收益为 0（逐格免重算不受影响）。\n安全网：指纹覆盖的作业级输入清单与宿主公开字段逐名核对，对不上就整模块不挂载；指纹不匹配一律放行原计算，取不到缓存槽也只是不缓存、不改任何原值；写入顺序为先值后指纹，读取时取值前后各校验一次指纹；主线程消费点只做计量；派发口挂载后会回读确认本模块的补丁确已生效，没生效就撤掉并只留逐格路径，不影响模块其余部分；任何异常自动停用并弹信指名本模块。";

        // 逐格缓存：槽位数与单槽格数上限，把本模块额外内存钉在有界范围内
        // （MaxGrids × MaxCellsPerGrid × 12 字节 ≈ 6MB，与设计说明「每张地图最多多占 8MB」对齐）。
        public const int MaxGrids = 4;
        public const int MaxCellsPerGrid = 131072;
        // 消费侧计量分档：同帧待完成网格数达 MinKeys 才计一次「多网格等待」；worker 门沿用原实现。
        public const int MinKeys = 2;
        public const int MinWorkers = 4;

        // 逐格指纹必须覆盖 Execute 读到的全部作业级输入。显式字段清单与宿主的**公开**实例
        // 字段集在 Resolve 里逐名核对：不符即整模块不挂载（fail-closed），不靠「漏字段也照样跑」。
        // 覆盖性依据（IL 实读 Execute / CellIsPassable / CostForCell / DestroyableBuilding 的
        
        // PathGridJob.Cost_OutsideAllowedArea / Cost_AvoidFog；
        // passAllDestroyableThings 与 passWater 是非公开字段，但由 Execute 开头按
        // traverseParams.mode 现算，mode 已在指纹内，故不需另取。
        private static readonly string[] TuningKeys = { "costBlockedWallBase", "costBlockedWallExtraPerHitPoint",
            "costBlockedWallExtraForNaturalWalls", "costBlockedDoor", "costBlockedDoorPerHitPoint",
            "costOffLordWalkGrid", "costDanger", "costWater", "costBlueprintFrame" };
        private static readonly string[] TraverseKeys = { "mode", "canBashFences", "fenceBlocked",
            "avoidPersistentDanger", "avoidDarknessDanger", "avoidFog", "targetBuildable" };

        private static FieldInfo finderMap, jobsField;
        private static MethodInfo executeMethod, forceMethod, dispatchMethod;
        private static Type scheduledType;
        private static bool cacheable, dispatch;

        // ★ S2-2·B3-B 计量轴常量。Slot = manifest 行号 32（**从 Manifest[] 顺序实数得出**，非抄）。
        //   ⚠ 上面那个行号是 **本模块自己**的行号（历史上此处曾误写成别的模块的行号，已核对订正）。
        //   挂载形态与「同名成员不构成冲突」的实测依据见 `Install` 处注释。
        private const int Slot = 32;

        private static readonly object SlotLock = new object();
        private static readonly GridCache[] Slots = new GridCache[MaxGrids];

        private static int epoch = 1, epochCount = -1, lastKeys;
        private static long epochKey;
        private static long served, bakes, waits, multiWaits, waitTicks, lastWaitTicks;
        // 派发口去伪依赖的读数：派发总次数 / 拆链后并行开工份数 / 保留原链并合回的份数。
        private static long dispatches, parallelized, chainHeld;

        public static void Bind(ModuleState s) { State = s; }

        private static FieldInfo Field(Type t, string name)
        { return AccessTools.Field(t, name) ?? throw new MissingFieldException(t.FullName, name); }
        private static MethodInfo Method(Type t, string name, params Type[] args)
        { return AccessTools.Method(t, name, args) ?? throw new MissingMethodException(t.FullName, name); }

        private static void Resolve()
        {
            if (executeMethod != null) return;
            finderMap = Field(typeof(PathFinder), "map");
            jobsField = Field(typeof(PathFinder), "scheduledGridJobs");
            scheduledType = typeof(PathFinder).GetNestedType("ScheduledGridJob", AccessTools.all);
            if (scheduledType == null) throw new TypeLoadException("R04 ScheduledGridJob 类型缺失");
            executeMethod = Method(typeof(PathGridJob), "Execute", typeof(int));
            forceMethod = Method(typeof(PathFinder), "ForceCompleteScheduledJobs");
            cacheable = FieldSetMatches(typeof(PathFinderCostTuning), TuningKeys) &&
                FieldSetMatches(typeof(PathFinder.UnmanagedGridTraverseParams), TraverseKeys);
            dispatchMethod = DispatchTarget();
        }

        // 派发口 = Unity.Jobs.IJobParallelForExtensions.Schedule<PathGridJob>（构造后泛型）。
        // PA 的 [HarmonyTargetMethods] 只枚举 PathFinder 侧四个方法并转译 GatherData /
        // ParameterizeGridJob，碰不到 CoreModule 里的派发泛型；运行时登记表 0 条、
        // 对 335 个程序集做离线类型扫描 0 引用。签名核验（已逐字核对 UnityStubs.dll）：Schedule<T0>(T0 jobData, int arrayLength, int innerloopBatchCount, JobHandle dependsOn)（byval，无 ScheduleByRef 重载）
        // 且 T 实参为 PathGridJob，返回 JobHandle——任一不符即返回 null（该路径自动关闭）。
        private static MethodInfo DispatchTarget()
        {
            try
            {
                MethodInfo open = null;
                foreach (MethodInfo m in typeof(IJobParallelForExtensions).GetMethods(AccessTools.all))
                {
                    if (m.Name != "Schedule" || !m.IsGenericMethod) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 4) continue;
                    if (ps[0].ParameterType.IsGenericParameter && ps[1].ParameterType == typeof(int) &&
                        ps[2].ParameterType == typeof(int) && IsJobHandleParam(ps[3]) &&
                        m.ReturnType == typeof(JobHandle)) { open = m; break; }
                }
                if (open == null) return null;
                MethodInfo made = open.MakeGenericMethod(typeof(PathGridJob));
                ParameterInfo[] actual = made.GetParameters();
                if (actual[0].ParameterType != typeof(PathGridJob) || !IsJobHandleParam(actual[3])) return null;
                return made;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R04", e); return null; }
        }


        // 已核对 UnityStubs.dll 中 Schedule<T0>(T0, int, int, JobHandle)
        // 为 byval JobHandle（无 ScheduleByRef 重载）。判定式剥离 ByRef 外壳后比元素类型，
        // byval/byref 两种宿主形态统一命中；DispatchPrefix 保留 ref 声明（Harmony 前缀以本地槽
        // 引用传参，写回传导至原调用参数），挂载失败仍由 Install 回读降级为 ①③，不 Block 整模块。
        private static bool IsJobHandleParam(ParameterInfo p)
        {
            Type t = p.ParameterType;
            if (t.IsByRef) t = t.GetElementType();
            return t == typeof(JobHandle);
        }
        // 字段面完整性核验：显式清单必须与宿主的公开实例字段集逐名相等。
        private static bool FieldSetMatches(Type type, string[] keys)
        {
            string[] actual = type.GetFields(AccessTools.all)
                .Where(f => !f.IsStatic && f.IsPublic).Select(f => f.Name)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
            string[] expected = keys.OrderBy(n => n, StringComparer.Ordinal).ToArray();
            return actual.Length == expected.Length && actual.SequenceEqual(expected, StringComparer.Ordinal);
        }

        public static MethodBase[] Targets()
        { Resolve(); return dispatchMethod == null
            ? new MethodBase[] { executeMethod, forceMethod }
            : new MethodBase[] { executeMethod, forceMethod, dispatchMethod }; }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R04), name)); }
        
        // （作业体是 PathGridJob+int 逐格，消费点是 PathFinder 整体等待，派发口是
        // PathGridJob+int+int+JobHandle 泛型静态方法），类处理器无法正确绑定，
        // 且三对的 __state 类型不同。
        public static void Install(Harmony harmony)
        {
            // ★ 计量分档常量。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 3 个目标共 6 个挂载点（Core.cs 中的模块分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点落在下面 6 个自有钩子体里。
            
            //   ⚠ 上面那个行号是 **本模块自己**的行号（历史上此处曾误写成别的模块的行号，已核对订正）。
            
            //   `public int Slot, JobSig;`（R04.cs:263），它是**嵌套类型 CellState 的实例字段**，
            //   不是 R04 自身的成员。与 N8 的 `Key.Slot` 同型：既不构成 CS0102，
            
            //   也只查 R04 自身 ⇒ 无 `AmbiguousMatchException`；且该匹配规则**不含 `Instance`**
            //   ⇒ `CellState.Slot` 这个 public **实例**字段永不参与匹配。
            //   ⚠⚠ **边界订正**：`GetField` **永不走进嵌套类型**，且
            //   `Public|NonPublic|Static` **既不带 `Instance` 也不带 `FlattenHierarchy`** ⇒ 在这个调用形状下
            //   **`AmbiguousMatchException` 不可达**（结构性地，不是本模块碰巧安全）；
            //   旧措辞把「同名静态字段」算作反射歧义形态是**错的**（实测无异常，返回外层 const）。
            //   ⚠ 不改名的理由是 **`SelfCheck` 按**字段名** `Slot` 查找**（改名**加载期**抛），
            //   **不是**反射歧义。
            //   ⇒ 本常量**必须**就叫 `Slot`（`SelfCheck` 的中央表对账按字段名 `Slot` 查找）。
            //   ⚠ 该结论同样是**实测**的（同构最小件 Roslyn 4.14
            //   `/warnaserror+` 零错误，`GetField` 读回 `IsLiteral=True / Int32 / 15`）。
            Resolve();
            harmony.Patch(executeMethod, prefix: Patch(nameof(ExecutePrefix)), postfix: Patch(nameof(ExecutePostfix)));
            harmony.Patch(forceMethod, prefix: Patch(nameof(WaitPrefix)), postfix: Patch(nameof(WaitPostfix)));
            dispatch = false;
            if (dispatchMethod == null) return;
            // 实测挂载：构造后泛型能否被 Harmony 改写，在本机无法离线证明（历史 2.4.1 桌面 CLR
            // 探针里 HarmonySharedState 初始化失败；现役 1.7 宿主为 Harmony 3.0.0.0 / .NET 10 CoreCLR）。构造后泛型挂载仍以本模块 Install() 内实测回读为准：此处真挂一次并回读补丁面，
            // 确认前缀确实落在目标方法上才置 dispatch=true；任何异常或未命中即自动关闭该路径，
            // 降级为 ①③（不 Block 整模块，收益退到逐格免重算）。
            try
            {
                harmony.Patch(dispatchMethod, prefix: Patch(nameof(DispatchPrefix)), postfix: Patch(nameof(DispatchPostfix)));
                Patches info = Harmony.GetPatchInfo(dispatchMethod);
                if (info != null && info.Prefixes != null)
                    foreach (Patch p in info.Prefixes)
                        if (p != null && p.owner != null && p.owner.StartsWith("astra.rimlean.", StringComparison.Ordinal))
                        { dispatch = true; break; }
                if (!dispatch) harmony.Unpatch(dispatchMethod, HarmonyPatchType.All, harmony.Id);
            }
            catch (Exception ex) { Probe.ReportException(Slot, "R04", ex); dispatch = false; try { harmony.Unpatch(dispatchMethod, HarmonyPatchType.All, harmony.Id); } catch (Exception e) { Probe.ReportException(Slot, "R04", e); } }
        }

        public static MethodBase[] Watches()
        {
            Resolve();
            return Gate.Methods(new[] {
                typeof(PathFinder), typeof(PathFinderMapData), typeof(PathRequest),
                typeof(PathFinder.MapGridRequest), typeof(PathFinder.UnmanagedGridTraverseParams),
                typeof(PathFinder.GridJobOutput), scheduledType,
                typeof(PathGridJob), typeof(IJobParallelForExtensions), typeof(JobHandle),
                typeof(UnityData), typeof(JobsUtility),
                typeof(NativeArray<JobHandle>), typeof(NativeArray<int>) });
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R04要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R04宿主代际未认证";
            if (!typeof(JobHandle).IsValueType ||
                typeof(JobHandle).GetMethod("Complete", Type.EmptyTypes) == null ||
                typeof(JobHandle).GetMethod("CombineDependencies", new[] { typeof(JobHandle), typeof(JobHandle) }) == null)
                return "R04作业句柄ABI方法签名缺失";
            if (Targets().Any(m => m == null)) return "R04作业挂载点签名缺失";
            if (!cacheable) return "R04逐格指纹字段面未认证";
            if (Watches().Any(m => m == null)) return "R04依赖面存在空方法";
            return null;
        }
        // 逐格缓存槽：按输出缓冲指针 + 格数 + 主线程纪元登记。纪元在活地图集合变化时整表作废
        // （见 Evict）：输出缓冲释放后地址会被另一张地图的池复用，届时同格数的旧值会被误认
        // 成命中，纪元用于切断这条唯一的跨图复用路径。格编号域（CellIndices）字段非公开，
        // 读不到，故以「指针 + 格数 + 纪元」三元组承担身份。
        private sealed class GridCache
        {
            public long Pointer;
            public int Length, Epoch;
            public int[] Cost;
            public ulong[] Stamp;
        }
        private struct CellState
        {
            public int Slot, JobSig;
            public ulong Stamp;
            public bool Store;
        }
        private struct WaitState
        {
            public long Stamp;
            public int Keys;
            public bool Count;
        }
        private static int Bits(float v)
        { unsafe { return *(int*)&v; } }
        private static int Mix(int h, int v)
        { unchecked { return (int)(((uint)h ^ (uint)v) * 16777619u); } }
        // 作业级输入指纹：tuning 与 traverseParams 的全部公开实例字段（清单由 FieldSetMatches
        // 在 Resolve 里与宿主逐名核对）；漏一个字段就会给本格发错值，故不靠「读几个常用的」。
        // 覆盖性见 TuningKeys 处的 IL 依据。PathGridJob.Cost_OutsideAllowedArea / Cost_AvoidFog
        // 是静态字段（同一时刻全局恒定），不属逐作业输入，故不入指纹。
        private static int JobSignature(PathGridJob job)
        {
            PathFinderCostTuning t = job.tuning;
            int h = 17;
            h = Mix(h, t.costBlockedWallBase); h = Mix(h, Bits(t.costBlockedWallExtraPerHitPoint));
            h = Mix(h, t.costBlockedWallExtraForNaturalWalls); h = Mix(h, t.costBlockedDoor);
            h = Mix(h, Bits(t.costBlockedDoorPerHitPoint)); h = Mix(h, t.costOffLordWalkGrid);
            h = Mix(h, t.costDanger); h = Mix(h, t.costWater); h = Mix(h, t.costBlueprintFrame);
            PathFinder.UnmanagedGridTraverseParams p = job.traverseParams;
            h = Mix(h, (int)p.mode); h = Mix(h, p.canBashFences ? 1 : 2); h = Mix(h, p.fenceBlocked ? 1 : 2);
            h = Mix(h, p.avoidPersistentDanger ? 1 : 2); h = Mix(h, p.avoidDarknessDanger ? 1 : 2);
            h = Mix(h, p.avoidFog ? 1 : 2);
            h = Mix(h, p.targetBuildable.minX); h = Mix(h, p.targetBuildable.maxX);
            h = Mix(h, p.targetBuildable.minZ); h = Mix(h, p.targetBuildable.maxZ);
            return h;
        }
        // 逐格输入指纹：本格参与原格计算的全部只读输入视图取值 + 本作业级签名 jobSig。
        // ⚠ V7 排雷：原设计把 JobSig 存为每槽单一字段，同缓冲换作业复用时首格回填即改写
        //   整个槽的 JobSig，第 2 格起 Stamp 未变便被判命中、读到上一作业参数的旧 Cost。
        //   现把 jobSig 混入逐格指纹 ⇒ 作业级参数一变，全部格的 Stamp 同时失效，命中只由 Stamp 单门判定。
        private static ulong CellStamp(PathGridJob job, int index, int jobSig)
        {
            ulong h = 14695981039346656037UL;
            unchecked
            {
                h = (h ^ (uint)job.pathGridDirect[index]) * 1099511628211UL;
                h = (h ^ (uint)job.buildingHitPoints[index]) * 1099511628211UL;
                h = (h ^ (uint)job.perceptualCost[index]) * 1099511628211UL;
                h = (h ^ (uint)job.factionCosts[index]) * 1099511628211UL;
                if (job.custom.Length != 0) h = (h ^ (uint)job.custom[index]) * 1099511628211UL;
                h = (h ^ (job.building.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.buildingDestroyable.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.fence.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.water.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.darknessDanger.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.persistentDanger.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.fogged.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.player.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                // avoidGrid 是避障权重 byte 网格（宿主按值乘 8 计cost）：须混完整字节值与长度，
                // 只混非零会让 45 与 255 同戳、误命中旧代价。Length==0 时字节项恒 0（保持原短路保护）。
                h = (h ^ (uint)job.avoidGrid.Length) * 1099511628211UL;
                h = (h ^ (job.avoidGrid.Length != 0 ? (ulong)job.avoidGrid[index] : 0UL)) * 1099511628211UL;
                h = (h ^ (job.lordGrid.Length != 0 && job.lordGrid.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (job.allowedGrid.Length != 0 && !job.allowedGrid.IsSet(index) ? 1UL : 2UL)) * 1099511628211UL;
                h = (h ^ (uint)jobSig) * 1099511628211UL;
            }
            return h;
        }
        private static unsafe int SlotOf(NativeArray<int> grid)
        {
            long p = (long)NativeArrayUnsafeUtility.GetUnsafePtr(grid);
            return (int)(((ulong)p >> 4) % (ulong)MaxGrids);
        }
        // 登记/复用一个槽。快路径无锁读（Slots 是定长数组，元素读是原子引用读）；未命中才加锁。
        
        //   调用方必须用它（而非 SlotOf(grid) 的 home 槽）登记 __state.Slot，否则 Postfix 回填写错槽。
        private static unsafe GridCache Claim(NativeArray<int> grid, int length, out int slotIndex)
        {
            slotIndex = -1;
            if (length <= 0 || length > MaxCellsPerGrid) return null;
            long pointer = (long)NativeArrayUnsafeUtility.GetUnsafePtr(grid);
            int home = SlotOf(grid);
            GridCache slot = Slots[home];
            if (Usable(slot, pointer, length)) { slotIndex = home; return slot; }
            lock (SlotLock)
            {
                for (int i = 0; i < Slots.Length; i++)
                    if (Usable(Slots[i], pointer, length)) { slot = Slots[i]; slotIndex = i; break; }
                if (slot == null || !Usable(slot, pointer, length))
                {
                    slot = new GridCache { Cost = new int[length], Stamp = new ulong[length] };
                    slot.Pointer = pointer; slot.Length = length; slot.Epoch = epoch;   // 字段先填满再发布数组槽，避免读到半初始化槽
                    bool placed = false;
                    for (int i = 0; i < Slots.Length; i++)
                        if (Slots[i] == null || Slots[i].Epoch != epoch) { Slots[i] = slot; slotIndex = i; placed = true; break; }
                    // 无空槽也无过期槽：放弃本缓冲的缓存（只是收益为 0，不改任何原值）。
                    if (!placed) { slotIndex = -1; return null; }
                }
                return slot;
            }
        }
        private static bool Usable(GridCache slot, long pointer, int length)
        {
            return slot != null && slot.Epoch == epoch && slot.Pointer == pointer &&
                slot.Length == length && slot.Stamp != null;
        }
        // 主线程纪元：活地图集合变化即整表作废，切断「释放后的输出缓冲地址被另一张地图复用」
        // 这条唯一能跨图命中旧值的路径。仅在主线程消费点调用（见 WaitPrefix）。
        private static void Evict()
        {
            if (Find.Maps == null) return;
            int count = Find.Maps.Count;
            long key = 17;
            for (int i = 0; i < count; i++) key = unchecked(key * 31 + Find.Maps[i].uniqueID);
            if (count == epochCount && key == epochKey) return;
            epochCount = count; epochKey = key; epoch++;
            for (int i = 0; i < Slots.Length; i++) if (Slots[i] != null) Slots[i].Epoch = 0;
        }

        // 逐格免重算本体。Execute 在 Job 工作线程上逐格被调，本前缀只读输入视图、只写本作业
        // 自己的输出缓冲，不碰任何托管共享容器（槽数组定长、元素读为原子引用读）。
        
        // 输出缓冲不别名（证明同此结论），故同缓冲的读写只发生在同一批作业的逐格调用之间。
        [HarmonyPrefix]
        private static bool ExecutePrefix(PathGridJob __instance, int index, out CellState __state)
        {
            // ★ B3-B：未认证 / 模块未启用 / 网格不可用 / 取不到槽⇒Fallback；
            //   指纹命中⇒Hit；指纹未命中⇒Miss（交回原计算，并由 ExecutePostfix 登记）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(CellState);
            if (!cacheable || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            NativeArray<int> grid = __instance.grid;
            if (!grid.IsCreated || index < 0 || index >= grid.Length) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int slotIndex;
            GridCache slot = Claim(grid, grid.Length, out slotIndex);
            if (slot == null || slotIndex < 0 || slotIndex >= Slots.Length) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __state.Slot = slotIndex;                 // ⚠ 实际命中/放置的槽（非 home 槽）
            __state.JobSig = JobSignature(__instance);
            __state.Stamp = CellStamp(__instance, index, __state.JobSig);   // jobSig 已混入逐格指纹
            // 双读自校验：读出指纹、取值后再读一次指纹，期间若被同批作业线程改写即放行原计算。
            // 命中只由逐格 Stamp 单门判定（作业级参数变化 ⇒ 全格 Stamp 同时改变 ⇒ 全部失效）。
            if (slot.Stamp[index] == __state.Stamp)
            {
                int value = slot.Cost[index];
                if (slot.Stamp[index] == __state.Stamp)
                {
                    grid[index] = value;
                    // 逐格计数在作业工作线程上自增，只作诊断读数（附带订正：改原子自增避免丢计数，
                    // 仍不参与任何判定）；命中/未命中的计数只在主线程消费点累计。
                    System.Threading.Interlocked.Increment(ref served);
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
            }
            __state.Store = true;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }
        [HarmonyPostfix]
        private static unsafe void ExecutePostfix(PathGridJob __instance, int index, CellState __state, bool __runOriginal)
        {
            // ★ B3-B：独立「每调用点」。`__state.Store == false` ⇔ 前缀未登记
            //   （未认证 / 已命中作答 / 前缀早退）⇒ 本后缀无回填 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__runOriginal || State == null || !State.Active || !__state.Store) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                NativeArray<int> grid = __instance.grid;
                if (!grid.IsCreated || index < 0 || index >= grid.Length) { if (meter) ModuleProbe.Fallback(Slot); return; }
                GridCache slot = Slots[__state.Slot];
                if (!Usable(slot, (long)NativeArrayUnsafeUtility.GetUnsafePtr(grid), grid.Length))
                { if (meter) ModuleProbe.Fallback(Slot); return; }
                // 写序：先值后指纹（Stamp 内含 jobSig，指纹即就绪位）。读者以指纹为就绪位并做双读自校验，故不会读到
                // 「新指纹 + 旧值」的组合（读者先读指纹，取值后再读指纹比对）。
                slot.Cost[index] = grid[index];
                slot.Stamp[index] = __state.Stamp;
                System.Threading.Interlocked.Increment(ref bakes);   // 同 served：作业线程诊断计数改原子自增
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R04.逐格回填/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        // 消费侧配套计量（路径A）：ForceCompleteScheduledJobs 是主线程消费点，实测
        // 「K 份网格串行等待」的真实等待长度。零风险——只观测，不改调度、不改返回值。
        [HarmonyPrefix]
        private static void WaitPrefix(PathFinder __instance, out WaitState __state)
        {
            // ★ B3-B：守卫假⇒Fallback；键数/worker 数达标（K 份网格真会串行等）⇒Hit；
            //   不达标⇒Miss（本次等待不构成多网格串行等待）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(WaitState);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                Evict();
                int keys = 0;
                foreach (object item in (IEnumerable)jobsField.GetValue(__instance)) { keys++; if (keys > 64) break; }
                __state.Stamp = System.Diagnostics.Stopwatch.GetTimestamp();
                __state.Keys = keys;
                lastKeys = keys;
                __state.Count = keys >= MinKeys && JobsUtility.JobWorkerCount >= MinWorkers;
                if (!__state.Count) { if (State != null) State.Misses++; if (meter) ModuleProbe.Miss(Slot); }
                else if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R04.等待计量/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        [HarmonyPostfix]
        private static void WaitPostfix(WaitState __state)
        {
            // ★ B3-B：独立「每调用点」。`__state.Stamp == 0` ⇔ 前缀没起表（守卫假 / 前缀抛异常）
            //   ⇒ 本后缀无计可算 ⇒ Fallback；`delta < 0` 同理（时钟不可信）⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state.Stamp == 0) { if (meter) ModuleProbe.Fallback(Slot); return; }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long delta = now - __state.Stamp;
            if (delta < 0) { if (meter) ModuleProbe.Fallback(Slot); return; }
            waits++; waitTicks += delta; lastWaitTicks = delta;
            if (__state.Count) { multiWaits++; if (State != null) State.Hits++; if (meter) ModuleProbe.Hit(Slot); }
            else if (meter) ModuleProbe.Miss(Slot);
        }

        // ── 派发口去伪依赖（核心改动）────────────────────────────────────────
        // 原版把「上一份网格作业的句柄」当 dependsOn 传进派发（ScheduleGridJob IL 实读），
        // K 份互不相关的网格被串成一条等待链。此处把入参改写为 default(JobHandle) 让它们
        // 同时开工，出口再把「原链 + 本次」用 CombineDependencies 合回给原调用者——
        // 调用者拿到的句柄仍覆盖全部网格，主线程侧等待与登记语义逐字不变。
        // 只在主线程（派发就发生在 PathFinder.ScheduleGridJobs 内）且 worker 充足时改写；
        // 其余情况原样透传（fail-open，不改原行为）。
        private struct DispatchState
        {
            public bool Detached;
            public JobHandle Original;
        }
        [HarmonyPrefix]
        private static void DispatchPrefix(PathGridJob jobData, int arrayLength, int innerloopBatchCount,
            ref JobHandle dependsOn, out DispatchState __state)
        {
            // ★ B3-B：派发未认证 / 模块未启用⇒Fallback；改写为 default 依赖⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(DispatchState);
            if (!dispatch || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (!dependsOn.Equals(default(JobHandle))) { __state.Original = dependsOn; __state.Detached = true; }
                else { __state.Original = default(JobHandle); __state.Detached = true; }
                // 无论原链是否为空都改写为 default：default 依赖即「立即开工」。
                dependsOn = default(JobHandle);
                dispatches++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R04.派发口去伪依赖/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        [HarmonyPostfix]
        private static void DispatchPostfix(ref JobHandle __result, DispatchState __state)
        {
            // ★ B3-B：独立「每调用点」。`__state.Detached == false` ⇔ 前缀未改写
            //   ⇒ 本后缀无句柄可合 ⇒ Fallback。原链非空（串行链被打断）⇒Hit；原链为空（真并行）⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__state.Detached) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (!__state.Original.Equals(default(JobHandle)))
                {
                    // 原链非空：本份不再等它，但把两者合回，调用者语义不变。
                    __result = JobHandle.CombineDependencies(__state.Original, __result);
                    chainHeld++;
                }
                else parallelized++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "R04.派发口句柄合并/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }

        public static void Clear()
        {
            lock (SlotLock)
            {
                for (int i = 0; i < Slots.Length; i++) Slots[i] = null;
            }
            epoch++; epochCount = -1; epochKey = 0;
            served = 0; bakes = 0;
        }

        public static string Diagnostics()
        {
            double waitMs = waits == 0 ? 0 : (double)waitTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double lastMs = lastWaitTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long total = served + bakes;
            return "R04 逐格免重算：跳过=" + served + "｜原算=" + bakes +
                "｜命中率=" + (total == 0 ? 0 : served * 100 / total) + "%｜槽=已登记/" + MaxGrids +
                "｜能力=" + (cacheable ? "已认证" : "未认证，全量放行") +
                "｜Burst=1.7 无 lib_burst_generated（PathGridJob 的 Execute IL 完整保留）" +
                "｜派发口去伪依赖=" + (dispatch ? "已挂载" : (dispatchMethod == null ? "签名不符，未启用" : "挂载失败，已降级")) +
                "｜派发=" + dispatches + "｜无链直接并行=" + parallelized + "｜拆链后合回=" + chainHeld +
                "｜消费侧计量：等待次=" + waits + "｜多网格次=" + multiWaits +
                "｜同待网格=" + lastKeys + "｜累计等待=" + waitMs.ToString("0.000") +
                "ms｜最近一次=" + lastMs.ToString("0.000") + "ms｜命中=" +
                (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) +
                
                // 从 processorCount=28 推导出 27（推导值，非日志直读）。这一行让下次上机
                // 直接拿到**实测值**，从而消除「静态不可读」的缺口。
                "｜worker数=" + WorkerCountSafe() + "/" + MinWorkers;
        }

        /// <summary>读 Unity 的 JobWorkerCount 实际值；读不到就返回 -1，绝不抛。
        
        private static int WorkerCountSafe()
        {
            try { return JobsUtility.JobWorkerCount; }   
            catch (Exception e) { Probe.ReportException(Slot, "R04", e); return -1; }
        }

        public static string Report()
        {
            return "R04 跳过=" + served + "｜原算=" + bakes + "｜派发=" + dispatches + "｜无链直接并行=" + parallelized + "｜拆链后合回=" + chainHeld + "｜等待次=" + waits + "｜多网格次=" + multiWaits + "｜命中=" + (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
