using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Verse;

namespace RimLean
{
    
    
    // cellRectDeltas / areaToDeltas / dirtyCells 填脏格表）、PathFinder.ScheduleGridJob
    // （转译 IJobParallelForExtensions.Schedule 调用发布增量输出）、ScheduleBatchedPathJobs、
    // RecycleGridJobData、ForceCompleteScheduledJobs、Dispose。
    // 其中 4 点被第三方 PathfindingAvoidance 覆盖（其 [HarmonyTargetMethods] 枚举
    // ScheduleBatchedPathJobs / ScheduleGridJobs / ScheduleGridJob / FindPathNow，另有
    // GatherData 与 ParameterizeGridJob 两个转译体），同法双改体 → 整模块 Block。
    //
    
    //   失效前提：PA 的 GatherData_Hook（PA 自带源码 Source\PathFinder.cs L43-94）把转译代码
    //   插在 cellDeltas.Clear() 之后，**直接往 cellDeltaSet 注入格子**，不经过
    //   PathFinderMapData.Notify_* 族 → 「从通知族采到的脏格 ⊇ 原版脏格」不成立，
    //   据此发布会漏格（漏格 = 寻路穿墙）。
    //   新的取值规则：脏格的权威汇点就是 PathFinderMapData 的两个私有字段本身——
    
    
    //   原版与 PA 的所有注入最终都落在这两个容器里，故直接读它们即与原版/PA 完全同源，
    //   不依赖「通知族是超集」这个已被证伪的前提。
    //   可读时点：PathFinder.PathFinderTick（活体登记表 0 条 + 离线 335 程序集类型感知
    //   扫描 0 引用）——它是本帧唯一的寻路驱动点，调用序为
    //     ForceCompleteScheduledJobs → FinalizeRecyclePathJobData → ComputeWorkThisTick
    //     → mapData.GatherData(tmpCurrentWork) → RecycleGridJobData → ScheduleGridJobs
    //   在其**前缀**里读 cellDeltas/cellDeltaSet，拿到的正是本帧 GatherData 即将消费的
    //   全量脏格（Notify_* 与 PA 注入均已在内），且早于 Clear。
    //
    
    //   ① PathFinder.PathFinderTick 前缀 —— 脏格权威读取口（本模块新增，本轮收益来源）
    //   ② PathFinderMapData.Notify_* 七点 —— 保留：作为「通知发生」计量与结构变更探测，
    //      不再参与脏格发布判定（取值已由 ① 接管）
    //   ② 之上的**发布层**（逐格免重算）不挂载，理由与探测见下方「发布层」段。
    //
    
    // 的判断不成立。活体登记表 1195 条 / 55 owner 内，消费侧目标方法（PathGridJob /
    // ScheduleGridJob / ScheduleGridJobs / ScheduleBatchedPathJobs / GatherData /
    // ParameterizeGridJob / RecycleGridJobData / GetOrCreateGridJobOutput / MapGridRequest.For）
    // 全部 0 条，55 个 owner 无一含 llunak；PA 虽在启用列表（载入位次 251/403）且其 DLL 带
    // 全套 Harmony 补丁类，登记表内却一条未挂。快照覆盖性已证：13 个 owner 的包名与
    // packageId 全等匹配者位次落在 259..387，全在 PA 位次之后，快照不是早采样。
    // 非 Harmony 面也查了：原版公开 PathFinderMapData.RegisterSource(IPathFinderDataSource)，
    // 全 workshop + 本地 Mods 树（1758 dll / 成功装载 775）内唯一调用者是 PA 的
    // PathCostSourceHandler::CreateSource；PA 另在转译钩子里写 MapGridRequest.customizer。
    //   ⇒ 消费侧在**本环境**干净，但这是环境属性不是代码属性：PA 一旦真正激活，
    //     转译点与 RegisterSource 面会同时被占。
    //
    // 发布层仍然不挂载，阻断项不是占用，而是原版自身语义（IL 实读）：
    //   · 输出网格 = 请求级池化缓冲：GetOrCreateGridJobOutput 从 Queue 取，取不到才由
    //     GridJobOutput.Initalize(NumGridCells) 以 NativeArrayOptions.ClearMemory 新建；
    
    //   · gridJobLookup（键 = MapGridRequest）在 RecycleGridJobData 里被清空，
    //     「请求 → 上一份网格」的对应关系在派发前已断。
    //   · GatherData 的 anyChanged 可在脏格集为空时为真（lastGatherTick<0 直接走全量重算分支）。
    //   按地图级脏格跳过非脏格，输出里留下的是别的请求的代价或全零值 = 寻路穿墙，属 fail-open。
    //   故采集层照旧、发布层关闭，并把六条阻断项做成可证伪读数（见 ProbePublishLayer）：
    //   任一阻断项消失读数即翻转，交维护者决定，不在本模块内自动开启。
    //
    // 采集规则自身的已知缺口（不因 PA 当前未激活而消失，必须随读数一起交底）：
    //   本读点在 PathFinderTick 前缀，即 GatherData **之前**；而 PA 的 GatherData_Hook
    //   （其 Source\PathFinder.cs L57-72）把注入插在 cellDeltas.Clear() **之后**、仍在
    //   GatherData **内部**。故一旦 PA 真正激活，它注入的格子在 GatherData 末尾清空前
    //   都不会进入本读点。后果：本读点的脏格集在那种环境下是 vanilla 消费集的真子集，
    //   只能当下界用，不能当发布依据——这与"发布层关闭"是同一条 fail-closed 理由的两面。
    [LeanModule("R03", "原屏障网格精确增量", 2), HarmonyPatch]
    public static class R03
    {
        public static ModuleState State;
        public const string ContractId = "R03.A0.integer-snapshot.v1";
        public const string ContractDescription = "改什么：小人寻路时，游戏每次遇到地形或建筑变化都要把整张地图的通行代价重算一遍；本模块在寻路主循环的入口处直读引擎当帧的权威脏格集合，把变动的格子记进一张脏格清单。原版的脏格通知点仍挂着，但只用来计量通知次数与探测整块结构变化（建筑变更与地图整体作废按整张图清空），不再是脏格的来源。每张地图最多记 4096 格，且不超过全图格数的八分之一，任一条超出即按整张图作废清空。\n好处：这一版只做脏格采集与计量，不发布增量结果，原版全量重算照常执行，所以实际提速是零。逐格免重算经逐条读引擎字节码判定为会写出错误的寻路代价（输出网格是按请求分配的池化缓冲、不继承上一轮的值，跳过非脏格会留下别的请求的代价或全零），按宁可不开也不出错的既定原则关闭；关闭所依据的条件已做成可证伪读数，条件一旦变化读数会翻转供复审，模块不会自行开启。\n代价：每张地图保存一份脏格索引，最多 8 张地图；只占内存，不改变计算量。\n安全：八个挂载点全部只读不改写，游戏行为与原版完全一致；依赖面里四个宿主程序集的版本对不上、或合同政策版本不够，即整模块不挂载；采集路径上出现异常会自动停用并弹信；发布层的关闭判定自身出错时只关闭发布层，不影响采集层。默认关闭。";
        public const int MaxMaps = 8, MaxCells = 262144, MaxDirty = 4096;
        
        private static readonly ConditionalWeakTable<PathFinderMapData, Table> Tables = new ConditionalWeakTable<PathFinderMapData, Table>();
        private static readonly List<WeakReference> Live = new List<WeakReference>();
        private static FieldInfo dataMap, cellDeltasField, cellDeltaSetField, mapDataField;
        private static MethodInfo notifyCell, notifyRect, notifyArea, notifyBuilding,
            notifyDirtied, notifyFog, notifyThing, tickMethod;
        private static readonly Type[] SourceTypes = {
            typeof(CostSource), typeof(CostSource), typeof(CostSource), typeof(AreaSource),
            typeof(PerceptualSource), typeof(ConnectivitySource), typeof(WaterSource),
            typeof(FenceSource), typeof(BuildingSource), typeof(FactionSource),
            typeof(FogSource), typeof(PersistentDangerSource), typeof(DarknessSource) };

        private sealed class Table
        {
            public PathFinderMapData Data;
            public Map Map;
            public int Cells, Width, Height;
            public bool Full;
            public long Notifications, Dirtied, FullSignals, Overflow, Rejected;
            
            // 原版脏格集的次数；AuthoritativeMax=单帧脏格峰值（评估增量收益上限用）；
            
            
            // 再除以 Cells 得「发布层理论可省比例」的上界读数）。
            public long Ticks, Authoritative, AuthoritativeMax, AuthoritativeSum, Cleared, RectNotifications;
            public readonly HashSet<int> DirtySet = new HashSet<int>();
            public readonly List<int> Dirty = new List<int>();
            public string Reason = "冷启动";
        }

        public static void Bind(ModuleState s) { State = s; }
        private static FieldInfo Field(Type t, string name)
        { return AccessTools.Field(t, name) ?? throw new MissingFieldException(t.FullName, name); }
        private static MethodInfo Method(Type t, string name, params Type[] args)
        { return AccessTools.Method(t, name, args) ?? throw new MissingMethodException(t.FullName, name); }
        private static void Resolve()
        {
            if (notifyCell != null) return;
            dataMap = Field(typeof(PathFinderMapData), "map");
            
            cellDeltasField = Field(typeof(PathFinderMapData), "cellDeltas");
            cellDeltaSetField = Field(typeof(PathFinderMapData), "cellDeltaSet");
            mapDataField = Field(typeof(PathFinder), "mapData");
            tickMethod = Method(typeof(PathFinder), "PathFinderTick");
            
            notifyCell = Method(typeof(PathFinderMapData), "Notify_CellDelta", typeof(IntVec3));
            notifyRect = Method(typeof(PathFinderMapData), "Notify_CellDelta", typeof(CellRect));
            notifyArea = Method(typeof(PathFinderMapData), "Notify_AreaDelta", typeof(Area), typeof(IntVec3));
            notifyBuilding = Method(typeof(PathFinderMapData), "Notify_BuildingChanged", typeof(Building));
            notifyDirtied = Method(typeof(PathFinderMapData), "Notify_MapDirtied");
            notifyFog = Method(typeof(PathFinderMapData), "Event_FogChanged", typeof(IntVec3), typeof(bool));
            notifyThing = Method(typeof(PathFinderMapData), "Notify_ThingSpawnedDespawned", typeof(Thing));
        }
        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { tickMethod, notifyCell, notifyRect, notifyArea, notifyBuilding,
                notifyDirtied, notifyFog, notifyThing };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R03), name)); }
        
        // 交给类处理器自动绑定会把某个前缀绑到签名不含该参数的目标上。
        public static void Install(Harmony harmony)
        {
            // ★ S2-2·B3-B 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 8 个目标共 8 个挂载点（Core.cs:3694 的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**死特性**；源码自述「类级 [HarmonyPatch] 不再参与挂载」）。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            //   ⚠ 本批的插桩分工（8 个钩子里 7 个是一行转发）：
            //     `Entered` 一律放在**钩子体第一行**（逐个「每调用点」见证）；
            //     `Hit/Miss/Fallback` 放在**真正含分支的 helper 体**里 ——
            //     `Count`（服务 NotifyCell/NotifyArea/NotifyFog/NotifyThing）、
            //     `CountRect`（服务 NotifyRect）、`Invalidate(data,reason)`（服务 NotifyBuildingChanged/NotifyMapDirtied），
            //     以及本身就是钩子体的 `TickPrefix`。
            //     理由：guard 与分支都在 helper 里，插在那里才能**不重复求值** `Enabled()`
            //     （它是纯读谓词，但重复求值等于把「本模块能否作数」判两次），
            //     且每个 hook 对每个 helper **恰好调用一次** ⇒ entered 与三槽仍严格 1:1。
            Resolve();
            harmony.Patch(notifyCell, prefix: Patch(nameof(NotifyCell)));
            harmony.Patch(notifyRect, prefix: Patch(nameof(NotifyRect)));
            harmony.Patch(notifyArea, prefix: Patch(nameof(NotifyArea)));
            harmony.Patch(notifyBuilding, prefix: Patch(nameof(NotifyBuildingChanged)));
            harmony.Patch(notifyDirtied, prefix: Patch(nameof(NotifyMapDirtied)));
            harmony.Patch(notifyFog, prefix: Patch(nameof(NotifyFog)));
            harmony.Patch(notifyThing, prefix: Patch(nameof(NotifyThing)));
            harmony.Patch(tickMethod, prefix: Patch(nameof(TickPrefix)));
        }

        // ★ S2-2·B3-B 计量轴常量。Slot = manifest 行号 31（**从 Manifest[] 顺序实数得出**，非抄）。
        private const int Slot = 31;
        public static MethodBase[] Watches()
        {
            Type[] nativeHelpers = typeof(NativeBitArray).Assembly.GetTypes()
                .Where(t => t.FullName == "Unity.Collections.CollectionHelper" || t.FullName == "Unity.Collections.Bitwise").ToArray();
            if (nativeHelpers.Length < 1) throw new TypeLoadException("Native格读取辅助类型不符");
            return Gate.Methods(new[] { typeof(PathFinder), typeof(PathFinderMapData), typeof(PathGridJob),
                typeof(PathRequest), typeof(PathFinder.MapGridRequest), typeof(PathFinder.UnmanagedGridTraverseParams),
                typeof(PathFinderCostTuning), typeof(CellIndices), typeof(CellIndicesUtility), typeof(CellRect),
                typeof(NativeArray<int>), typeof(NativeArray<int>.ReadOnly),
                typeof(NativeArray<ushort>.ReadOnly), typeof(NativeBitArray.ReadOnly),
                typeof(NativeBitArray), typeof(UnsafeUtility),
                typeof(SimplePathFinderDataSource<int>), typeof(SimplePathFinderDataSource<CellConnection>),
                typeof(SimpleBoolPathFinderDataSource),
                typeof(IJobParallelForExtensions), typeof(JobHandle) }.Concat(SourceTypes).Concat(nativeHelpers).Distinct().ToArray());
        }
        public static string Validate()
        {
            Resolve();
            
            // Gate.Block 停掉整模块并发信，而采集层不依赖消费侧，仍应可用。
            ProbePublishLayer();
            if (Gate.ContractPolicyVersion < 2) return "R03要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R03宿主二进制版本未认证";
            if (!typeof(JobHandle).IsValueType || typeof(JobHandle).GetMethod("Complete", Type.EmptyTypes) == null)
                return "R03作业句柄结构体签名缺失";
            return null;
        }
        
        // 全部探测只用 typeof(PathFinder)/PathFinderMapData/PathGridJob 与字符串比对，
        // 不新增任何编译期类型引用，Watches() 的依赖面一字不动。
        public const string PublishLayer = "关闭";
        private static string publishProbe = "未探测";
        private static string publishReason = "未探测";
        private static bool blockersHold, captureAbiOk;
        private static bool Item(List<string> notes, string name, bool ok, string detail)
        {
            notes.Add(name + (ok ? "=符合" : "=不符(" + detail + ")"));
            return ok;
        }
        private static bool Named(FieldInfo f, string prefix, string arg)
        {
            if (f == null) return false;
            Type t = f.FieldType;
            if (!t.IsGenericType) return false;
            if (!t.Name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            Type[] a = t.GetGenericArguments();
            return a.Length > 0 && a[0].Name == arg;
        }
        private static bool Plain(FieldInfo f, string name)
        { return f != null && f.FieldType.Name == name; }
        private static bool Method0(Type t, string name, int argc)
        {
            if (t == null) return false;
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (m.Name == name && m.GetParameters().Length == argc) return true;
            return false;
        }
        private static FieldInfo Field0(Type t, string name)
        { return t == null ? null : AccessTools.Field(t, name); }
        // 采集侧输入 ABI：与本轮取证的字段形态逐项比对（不符只降级并读数，不抛不 Block）。
        // 阻断项：成立 = 逐格免重算仍不安全；任一不成立 = 该阻断项已消失，读数翻转。
        private static void ProbePublishLayer()
        {
            List<string> notes = new List<string>();
            try
            {
                Type pfmd = typeof(PathFinderMapData), pf = typeof(PathFinder), pgj = typeof(PathGridJob);
                captureAbiOk = true;
                captureAbiOk &= Item(notes, "ABI.cellDeltaSet", Named(Field0(pfmd, "cellDeltaSet"), "HashSet`1", "IntVec3"), "非 HashSet<IntVec3>");
                captureAbiOk &= Item(notes, "ABI.cellDeltas", Named(Field0(pfmd, "cellDeltas"), "List`1", "IntVec3"), "非 List<IntVec3>");
                captureAbiOk &= Item(notes, "ABI.cellRectDeltas", Named(Field0(pfmd, "cellRectDeltas"), "List`1", "CellRect"), "非 List<CellRect>");
                captureAbiOk &= Item(notes, "ABI.lastGatherTick", Plain(Field0(pfmd, "lastGatherTick"), "Int32"), "非 int");
                bool b1 = Named(Field0(pf, "gridJobOutputs"), "Queue`1", "GridJobOutput");
                bool b2 = Named(Field0(pf, "gridJobLookup"), "Dictionary`2", "MapGridRequest");
                Type gjo = pf.GetNestedType("GridJobOutput");
                int gjoFields = 0; bool gjoExtra = false;
                if (gjo != null)
                    foreach (FieldInfo f in gjo.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    { gjoFields++; if (f.Name != "grid") gjoExtra = true; }
                bool b3 = gjo != null && gjoFields == 1 && !gjoExtra;
                bool b4 = Method0(pf, "RecycleGridJobData", 0);
                bool b5 = Method0(pfmd, "RegisterSource", 1);
                bool b6 = Named(Field0(pgj, "grid"), "NativeArray`1", "Int32") && Method0(pgj, "Execute", 1);
                blockersHold = b1 && b2 && b3 && b4 && b5 && b6;
                publishProbe = string.Join("｜", notes.ToArray()) +
                    "｜阻断项=" + (b1 ? "1" : "0") + (b2 ? "1" : "0") + (b3 ? "1" : "0") +
                    (b4 ? "1" : "0") + (b5 ? "1" : "0") + (b6 ? "1" : "0") +
                    "｜探针时刻=Validate";
                publishReason = !captureAbiOk
                    ? "采集侧输入 ABI 与本轮取证基线不符，采集规则需重判；发布层保持关闭"
                    : blockersHold
                        ? "输出网格为请求级池化缓冲且不继承旧值：跳过非脏格会留下别的请求的代价或全零值（寻路穿墙），属 fail-open"
                        : "阻断项已变化（见读数）；发布层仍保持关闭，待维护者确认后重开";
            }
            catch (Exception e)
            {
                captureAbiOk = false; blockersHold = false;
                publishProbe = "探测异常/" + Gate.Desc(e);
                publishReason = "发布层探测异常，保持关闭（fail-closed）";
            }
        }
        private static bool Enabled() { return Gate.CanUse(State); }
        private static void Fail(Table t, string reason)
        {
            if (t != null) { t.Full = true; t.Rejected++; t.Reason = reason; }
            if (State != null) Gate.Block(State, "R03：" + reason);
        }
        private static Table Get(PathFinderMapData data, bool create)
        {
            if (data == null) return null;
            Table t;
            if (Tables.TryGetValue(data, out t)) return t;
            if (!create) return null;
            Live.RemoveAll(w => !w.IsAlive);
            if (Live.Count >= MaxMaps) return null;
            Map map = dataMap.GetValue(data) as Map;
            if (map == null) return null;
            int n = map.cellIndices.NumGridCells;
            if (n <= 0 || n > MaxCells || map.Size.x <= 0 || map.Size.z <= 0 || (long)map.Size.x * map.Size.z != n) return null;
            t = new Table { Data = data, Map = map, Cells = n, Width = map.Size.x, Height = map.Size.z, Full = true };
            Tables.Add(data, t); Live.Add(new WeakReference(t)); return t;
        }
        
        // 非主线程被调时 Enabled() 内含的 Gate.MainThread 判定拒收，直接放行原版。
        
        // 原实现从 Notify_* 推断脏格，前提「通知族 ⊇ 原版脏格」已被 PA 的 cellDeltaSet
        // 直接注入证伪；脏格取值已由 TickPrefix 从 cellDeltas/cellDeltaSet 权威读取接管。
        // 保留本族挂载点的价值：① 通知发生频次计量（诊断用）；② 结构变更探测——地图整体
        // 作废与建筑变更没有逐格明细，仍按全表作废处理（fail-closed，不低估作废面）。
        [HarmonyPrefix]
        public static void NotifyCell(PathFinderMapData __instance, IntVec3 cell)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Count(__instance); }
        [HarmonyPrefix]
        public static void NotifyRect(PathFinderMapData __instance, CellRect rect)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); CountRect(__instance, rect); }
        
        // 调用序（IL 实读 PathFinderTick）：
        //   ForceCompleteScheduledJobs → FinalizeRecyclePathJobData → ComputeWorkThisTick
        //   → mapData.GatherData(tmpCurrentWork) → RecycleGridJobData → ScheduleGridJobs
        // 在本前缀处，cellDeltas / cellDeltaSet 里装的是**本帧 GatherData 即将消费的全量脏格**
        // （原版 Notify_* 的注入与 PA GatherData_Hook 的直接注入都已在内），且尚未被
        // GatherData 末尾的 Clear 抹掉。这与原版/PA 完全同源，不依赖「通知族是超集」。
        // 读到的脏格按格号并入脏格表；本帧无脏格则清空上一帧残留（否则表会跨帧虚高）。
        // 只读，不改原调用行为（void 前缀恒放行）。
        [HarmonyPrefix]
        public static void TickPrefix(PathFinder __instance)
        {
            // ★ B3-B：守卫假⇒Fallback；取不到 data / 表⇒Fallback；
            //   本帧脏格为空⇒Hit（清残留，是本模块的一次完整动作）；
            //   脏格读满容量门⇒Miss（**只记 Miss、不记 Hit**）；正常并入⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Table t = null;
            try
            {
                var data = mapDataField.GetValue(__instance) as PathFinderMapData;
                if (data == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                t = Get(data, true);
                if (t == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                t.Ticks++;
                int before = t.Dirty.Count;
                var set = cellDeltaSetField.GetValue(data) as HashSet<IntVec3>;
                var list = cellDeltasField.GetValue(data) as List<IntVec3>;
                // 权威取值：cellDeltaSet 是原版去重后的脏格集（PA 也往这里注入）；
                // cellDeltas 是其保序列表。两者取并集，缺一不可（任一为空即只按另一个采）。
                if (set != null)
                    foreach (IntVec3 cell in set) { AddCell(t, cell); if (t.Full) break; }
                if (!t.Full && list != null)
                    foreach (IntVec3 cell in list) { AddCell(t, cell); if (t.Full) break; }
                if (t.Dirty.Count == 0)
                {
                    // 本帧权威集为空：清掉上一帧残留，避免脏格表跨帧累积虚高。
                    if (before > 0) t.Cleared++;
                    t.Dirty.Clear(); t.DirtySet.Clear();
                    t.Reason = "本帧原版脏格集为空";
                    if (State != null) State.Hits++;
                    NoteHit();
                    return;
                }
                t.Authoritative++;
                t.AuthoritativeMax = Math.Max(t.AuthoritativeMax, t.Dirty.Count);
                t.AuthoritativeSum += t.Dirty.Count;
                if (t.Full) { t.Overflow++; if (State != null) State.Misses++; if (meter) ModuleProbe.Miss(Slot); }
                else { if (State != null) State.Hits++; NoteHit(); }
            }
            catch (Exception e) { Fail(t, "权威脏格读取失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        // ★ B3-B：**hit 打点集中在这里，而不是直接写在 TickPrefix 里。**
        
        //   `MethodBody.GetMethodBody()` **抛 TypeLoadException**
        //   （"Non-abstract, non-.cctor method in an interface."），
        //   `ModuleProbe.WalkMethodForProbeCalls` 走 `catch { CensusUnreadableMethods++; return; }`
        //   ⇒ **加载期普查（与它依赖的反射走步器）看不见 TickPrefix 体内的任何插桩点**。
        //   ⚠ 这是**既存**现象、与本批无关：在 batch-27 已交付的
        
        //   `R03::TickPrefix` 一个方法读不到体，其余 33 个方法全部可读
        //   （同宿主下 R04 29/29、N4 20/20、R06 48/48 全部可读）。
        //   ⇒ 若把 `ModuleProbe.Hit(Slot)` 直接写在 TickPrefix 里，运行期**照常计数**
        //   （那是真 IL、真的会执行），但**加载期普查数到 0** ⇒
        //   `SelfCheckSlotCensus` 会以「已插桩而 hit 槽插桩点为 0」**在加载期抛错**，
        //   整个 mod 起不来。
        //   ⇒ 这里把两处 hit 记到本 helper：它**体量小、可读**（普查逐方法独立走，
        //   与 TickPrefix 自身是否可读无关），且**只由 TickPrefix 在那两条路上调用**
        //   （本帧脏格为空 / 正常并入）⇒ 登记的是**真实会执行**的插桩点，不是恒 0 假点。
        //   ⚠ batch-29 修 2 后：**call site 恰好 2 个**（上面的空集分支 + TickPrefix 的
        
        //   那条路**只记 Miss、不记 Hit**。
        //   ⚠ 修 2 之前 `NoteHit()` 写在 if/else **之外**，于是尾部 3 条分支**全部**记 Hit
        //   ⇒ 容量门那条路上 State.Misses++ 与 ModuleProbe.Hit 同帧同时发生
        
        //   ⚠ **不采用**「把 R03·hit 登记进 SlotNotApplicable」：那等于宣称本模块
        //   设计上没有 hit 分支，而它**有**（TickPrefix 那两条）⇒ 那是 S1-⑥ 同型的假绿。
        //
        //   ⚠ **已知边界（batch-29 修 6 登记；batch-30 修 2 订正计数与措辞）**：
        //   普查数的是 **call site**，**读不到的方法体里的 call site 一个都数不到**
        //   （不是「数错」，是「看不见」）。
        //   `TickPrefix` 体内仍有 **6 个 call site** 因此**对普查隐形**：
        //   `ModuleProbe.Entered` ×1（:341）· `Fallback` ×4（:342,:347,:349,:376）·
        //   `Miss` ×1（:373）—— 按 `:335-377` 方法体**逐行枚举**实测。
        //   ⚠ 原写「3 个调用点」是**术语自相矛盾**：它数的是那 **3 类探针调用**
        //   （Entered/Miss/Fallback），不是 3 个 call site；读作 call site 就是错的。
        //   ⇒ 触发条件：某模块把**某槽唯一的**插桩点放进读不到体的方法里 ⇒
        //     普查记 0 ⇒ `SelfCheckSlotCensus` 加载期抛。
        //   ⇒ R03 当前**没有**此风险（`hit` 已在可读 helper 里），但**无任何不变量**禁止它发生。
        //   ⇒ 本条**无法在普查里加检测**——体读不到就加不了，只能靠登记。
        private static void NoteHit()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Hit(Slot);
        }
        [HarmonyPrefix]
        public static void NotifyArea(PathFinderMapData __instance, IntVec3 cell)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Count(__instance); }
        // 建筑变更与地图整体作废都没有逐格明细：按全表作废计（fail-closed，不低估作废面）。
        [HarmonyPrefix]
        public static void NotifyBuildingChanged(PathFinderMapData __instance)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Invalidate(__instance, "建筑变更按全表作废"); }
        [HarmonyPrefix]
        public static void NotifyMapDirtied(PathFinderMapData __instance)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Invalidate(__instance, "原版通知地图整体作废"); }
        [HarmonyPrefix]
        public static void NotifyFog(PathFinderMapData __instance, IntVec3 cell)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Count(__instance); }
        [HarmonyPrefix]
        public static void NotifyThing(PathFinderMapData __instance, Thing thing)
        {
            
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Count(__instance);
        }
        private static void Count(PathFinderMapData data)
        {
            // ★ B3-B：守卫假 / 取不到表⇒Fallback；登记到一条通知⇒Miss
            //   （本入口是「只计量」的通知口，`State.Misses++` 记的正是「收到一条通知」，语义即 miss）。
            bool meter = Probe.S2SlotsReady;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Table t = null;
            try
            {
                t = Get(data, true);
                if (t == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                t.Notifications++;
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Fail(t, "通知计量失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        private static void CountRect(PathFinderMapData data, CellRect rect)
        {
            bool meter = Probe.S2SlotsReady;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Table t = null;
            try
            {
                t = Get(data, true);
                if (t == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                t.Notifications++;
                t.RectNotifications++;
                // 整块通知无逐格明细（面积一旦超出 MaxDirty），按全表作废处理：
                // 低估作废面才会漏格，故宁高勿低（fail-closed）。
                if (t.Map != null)
                {
                    CellRect clipped = rect.ClipInsideMap(t.Map);
                    if (clipped.Area > MaxDirty || clipped.Area > t.Cells / 8) Invalidate(t, "整块通知面积门");
                }
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Fail(t, "整块通知计量失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        private static void Invalidate(PathFinderMapData data, string reason)
        {
            // ★ B3-B：守卫假 / 取不到表⇒Fallback；登记到一条全表作废⇒Miss
            //   （本入口是「只计量」的作废口，语义同 Count：收到一条作废信号即 miss）。
            bool meter = Probe.S2SlotsReady;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Table t = null;
            try
            {
                t = Get(data, true);
                if (t == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                t.Notifications++;
                Invalidate(t, reason);
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Fail(t, "整表作废失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        private static void Invalidate(Table t, string reason)
        { t.Full = true; t.FullSignals++; t.Dirty.Clear(); t.DirtySet.Clear(); t.Reason = reason; }
        private static void AddCell(Table t, IntVec3 cell)
        {
            if (t.Full || cell.x < 0 || cell.z < 0 || cell.x >= t.Width || cell.z >= t.Height) return;
            int index = t.Map.cellIndices.CellToIndex(cell);
            if (index < 0 || index >= t.Cells) { t.Full = true; t.Reason = "格索引越界"; return; }
            if (t.DirtySet.Add(index)) { t.Dirty.Add(index); t.Dirtied++; }
            if (t.Dirty.Count > MaxDirty || t.Dirty.Count > t.Cells / 8)
            { t.Full = true; t.Reason = "dirty容量或比例门"; }
        }
        public static void Clear()
        {
            foreach (WeakReference reference in Live.ToArray())
            {
                Table t = reference.Target as Table;
                if (t != null) Tables.Remove(t.Data);
            }
            Live.Clear();
        }
        public static string Diagnostics()
        {
            // 层位行：无论是否已有地图表都先报当前处在哪一层，以及发布层为何关闭。
            string head = "R03 层位：采集=开（PathFinderTick 前缀直读 cellDeltas/cellDeltaSet）｜发布=" +
                PublishLayer + "｜采集ABI符合=" + captureAbiOk + "｜阻断项全成立=" + blockersHold +
                "｜关闭理由=" + publishReason + "｜探针=" + publishProbe;
            string[] rows = Live.Select(reference =>
            {
                Table t = reference.Target as Table;
                if (t == null) return "R03 表已随地图数据失效";
                long mean = t.Authoritative > 0 ? t.AuthoritativeSum / t.Authoritative : 0;
                return "R03 map=" + t.Map.uniqueID + " cells=" + t.Cells +
                    "｜权威取值：tick=" + t.Ticks + " 非空帧=" + t.Authoritative +
                    " 单帧脏格峰值=" + t.AuthoritativeMax + " 单帧脏格均值=" + mean +
                    " 均值占全图=" + (t.Cells > 0 ? (mean * 100 / t.Cells) + "%" : "-") +
                    " 空集清残留=" + t.Cleared +
                    "｜脏格表：dirty=" + t.Dirty.Count + " dirtied=" + t.Dirtied +
                    " full_signals=" + t.FullSignals + " overflow=" + t.Overflow +
                    " rejected=" + t.Rejected + " full=" + t.Full +
                    "｜通知计量：通知=" + t.Notifications + " 整块=" + t.RectNotifications +
                    " reason=" + t.Reason;
            }).ToArray();
            return string.Join("\n", new string[] { head }.Concat(rows).ToArray());
        }

        public static string Report()
        {
            return "R03 表=" + Live.Count + "｜发布=" + PublishLayer + "｜采集ABI符合=" + captureAbiOk + "｜阻断项全成立=" + blockersHold + "｜关闭理由=" + publishReason + "｜命中=" + (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
