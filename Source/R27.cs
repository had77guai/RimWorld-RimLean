using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // R27 时钟与 R07.R07Clock 语义逐字一致：Due=T+15+id%15∈[T+15,T+29]（T 为当前刻，id 为小人编号）。
    
    public sealed class R27Clock
    {
        public const int MaximumDelay = DeferralTiming.WorkRetryDeadlineTicks,
            NextOpportunityBound = DeferralTiming.WorkRetryStepTicks;
        public int LastFailure = -1, Due = -1;
        public bool Waiting;
        public bool RecordFailure(int now)
        {
            bool recent = LastFailure >= 0 && now > LastFailure &&
                (long)now - LastFailure <= DeferralTiming.WorkRetryHoldOffsetTicks;
            LastFailure = now; Waiting = false; Due = -1; return recent;
        }
        public bool Arm(int now, int identity)
        {
            if (now != LastFailure || now < 0 || now > int.MaxValue - MaximumDelay) return false;
            Due = now + NextOpportunityBound + (int)((uint)identity % (uint)NextOpportunityBound);
            Waiting = true; return true;
        }
        public bool CanHold(int now)
        { return Waiting && now >= LastFailure && (long)now + NextOpportunityBound <= Due; }
        public void Cancel(bool clearHistory)
        { Waiting = false; Due = -1; if (clearHistory) LastFailure = -1; }
    }

    // R27＝R07 扩域·普通非紧急求职重试全量面（QC2-001/QC2-002）。
    // 形态决策：独立新模块（R27），不改 R07 基线源码——R07 的证据链已闭合（二次核验 + 部署哈希固定），
    // 且两模块以工作表构成静态划分域：恰一 CleanFilth＝R07 域（R27 永不认领），其余全非紧急表＝R27 域。
    // 挂载形态：显式 Install(Harmony)（手工挂载；不与注解混用）。
    [LeanModule("R27", "普通求职重试有界等待全量面", 2)]
    public static class R27
    {
        public static ModuleState State;
        public const string ContractId = "R27.A2.work-retry-fullface.v1";
        public const string ContractDescription = "注意：本模块会改变游戏行为（与 R07 同族，作用面不重叠）。\n改什么：小人的普通工作清单全部由非紧急工种组成、且刚做完全部工作扫描没找到活时，让他原地等 1 至 15 刻再重扫（按小人编号错开，15 刻为四分之一秒），期间跳过整张工作表的重复扫描；物件生成或消失、地形与通路变化、预约、开门、搬运途中、阵营、职责、屋顶、建筑损伤、天候等事件一发生，下一拍就不再跳过、走原时点重扫；地图上出现敌对目标或火情时同样立即不跳过。\n好处：大批无业小人不必每个节拍重扫上百条工作项；能省下多少取决于实际等到的刻数，本机未实测，收益待测。\n代价：不经上述信号的缓慢变化（植物成熟、账单增删、开采或砍伐标记、燃料液位等）最晚 15 刻后才被扫到；等待期间小人短暂站立；工作竞争顺序、闲逛路线与随机消费的消耗顺序与原版不同；与 R08 同开时单个小人两段等待合计上限 17 刻。安全网另设 29 刻的到期硬上界，真出现超时就整模块停用并弹信。\n不想要任何行为变化，请取消本项；只做清扫的专责小人由 R07 另行管理，本模块不碰他们。";
        public const int MaxPawns = 128, MaxMaps = 8, MaxGivers = 160, MaxNodes = 1024;
        private static readonly Dictionary<Pawn, Record> Records = new Dictionary<Pawn, Record>(RefComparer<Pawn>.Instance);
        private static readonly Dictionary<Map, MapEpoch> Maps = new Dictionary<Map, MapEpoch>(RefComparer<Map>.Instance);
        private static MethodBase[] targets;
        private static Func<Pawn_JobTracker, Pawn> trackerPawn;
        private static Func<ThinkNode_Tagger, JobTag> tagValue;
        private static Func<ThinkNode_Subtree, ThinkTreeDef> subtreeDef;
        private static Func<List<WorkGiver>, int> workVersion;
        private static Func<List<ThinkNode>, int> nodeVersion;
        [ThreadStatic] private static TickFrame currentTick;
        [ThreadStatic] private static ScanFrame currentScan;
        [ThreadStatic] private static int bypass;
        private static long fullFailures, deferred, idleSuppressed, wakes, deadlineViolations;
        private static long domainR07, domainEmergency, domainOther;

        // 跨图求职补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool CrossMapPresent = DetectCrossMap();

        private static bool DetectCrossMap()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "R27", e); asmName = null; }
                    if (asmName == "VehicleMapFramework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "R27", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "Patch_JobGiver_Work_TryIssueJobPackage") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        private sealed class RefComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefComparer<T> Instance = new RefComparer<T>();
            public bool Equals(T a, T b) { return ReferenceEquals(a, b); }
            public int GetHashCode(T value) { return RuntimeHelpers.GetHashCode(value); }
        }
        // 输入代：比 R07 的 12 事件多挂 HaulEnroute×2/ThingFactionChanged/Lord×2/BuildingHitPointsChanged/
        // RoofChanged/GameCondition×2（全量面覆盖搬运/阵营/职责/建筑损伤/屋顶/天候）。
        
        private sealed class MapEpoch
        {
            public readonly Map Map;
            public long Value;
            public MapEpoch(Map map) { Map = map; Hook(true); }
            private void Bump()
            {
                if (Interlocked.Increment(ref Value) < 0) Gate.Block(State, "R27输入代耗尽");
            }
            private void ThingChanged(Thing value) { Bump(); }
            private void CellChanged(IntVec3 value) { Bump(); }
            private void FogChanged(IntVec3 value, bool fog) { Bump(); }
            private void ReservationChanged(ReservationManager.Reservation value) { Bump(); }
            private void DoorChanged(Building_Door value) { Bump(); }
            private void HaulAdded(Thing t, Pawn p, ThingDef d, int i) { Bump(); }
            private void HaulReleased(Thing t, Pawn p) { Bump(); }
            private void FactionChanged(Faction oldFaction, Faction newFaction) { Bump(); }
            private void LordChanged(Lord l) { Bump(); }
            private void BuildingChanged(Building b) { Bump(); }
            private void ConditionChanged(GameCondition c) { Bump(); }
            public void Hook(bool add)
            {
                MapEvents e = Map.events;
                if (add)
                {
                    e.ThingSpawned += ThingChanged; e.ThingDespawned += ThingChanged;
                    e.TerrainChanged += CellChanged; e.PathCostRecalculate += CellChanged;
                    e.CellFogChanged += FogChanged; e.MapFogged += Bump; e.RegionsRoomsChanged += Bump;
                    e.ReservationAdded += ReservationChanged; e.ReservationRemoved += ReservationChanged;
                    e.DoorOpened += DoorChanged; e.DoorClosed += DoorChanged;
                    e.HaulEnrouteAdded += HaulAdded; e.HaulEnrouteReleased += HaulReleased;
                    e.ThingFactionChanged += FactionChanged; e.LordAdded += LordChanged; e.LordRemoved += LordChanged;
                    e.BuildingHitPointsChanged += BuildingChanged; e.RoofChanged += CellChanged;
                    e.GameConditionAdded += ConditionChanged; e.GameConditionRemoved += ConditionChanged;
                }
                else
                {
                    e.ThingSpawned -= ThingChanged; e.ThingDespawned -= ThingChanged;
                    e.TerrainChanged -= CellChanged; e.PathCostRecalculate -= CellChanged;
                    e.CellFogChanged -= FogChanged; e.MapFogged -= Bump; e.RegionsRoomsChanged -= Bump;
                    e.ReservationAdded -= ReservationChanged; e.ReservationRemoved -= ReservationChanged;
                    e.DoorOpened -= DoorChanged; e.DoorClosed -= DoorChanged;
                    e.HaulEnrouteAdded -= HaulAdded; e.HaulEnrouteReleased -= HaulReleased;
                    e.ThingFactionChanged -= FactionChanged; e.LordAdded -= LordChanged; e.LordRemoved -= LordChanged;
                    e.BuildingHitPointsChanged -= BuildingChanged; e.RoofChanged -= CellChanged;
                    e.GameConditionAdded -= ConditionChanged; e.GameConditionRemoved -= ConditionChanged;
                }
            }
        }
        private sealed class Record
        {
            public Pawn Pawn;
            public int Touched;
            public readonly R27Clock Clock = new R27Clock();
            public Stamp Pending;
            public JobGiver_Work Node;
            public JobIssueParams Parameters;
        }
        private sealed class TickFrame
        {
            public Pawn_JobTracker Tracker;
            public TickFrame Previous;
            public bool ForceWork, DirectCommand;
        }
        private sealed class GraphEntry
        {
            public ThinkNode Node, Parent;
            public List<ThinkNode> Children;
            public int Count, Version;
        }
        private sealed class ScanFrame
        {
            public ScanFrame Previous;
            public TickFrame Tick;
            public Pawn Pawn;
            public Pawn_JobTracker Tracker;
            public Record Record;
            public ThinkNode Root, ErrorNode;
            public readonly HashSet<ThinkNode> IdleNodes = new HashSet<ThinkNode>(RefComparer<ThinkNode>.Instance);
            public readonly List<GraphEntry> Graph = new List<GraphEntry>();
            public JobGiver_Work Node;
            public JobIssueParams Parameters;
            public Stamp FailureStamp;
            public bool CanArm, Deferred, Error, SawWork;
        }
        // 全量面印章：不做逐物件 Fact 表（142 giver 域不可负担），以「事件代 + 工作表身份 +
        // 表内逐项 def 引用与紧急位 + 小人位置/节拍/课表」为失效证书；事件代由 MapEpoch 20 事件驱动。
        private sealed class Stamp
        {
            public Map Map;
            public MapEpoch Epoch;
            public long Generation;
            public List<WorkGiver> Work;
            public int WorkVersion, Count;
            public WorkGiverDef[] Defs;
            public IntVec3 Position;
            public int UpdateRate;
            public TimeAssignmentDef Assignment;
        }
        private sealed class WorkCall
        {
            public ScanFrame Scan;
            public Stamp Before;
        }

        public static void Bind(ModuleState state) { State = state; }
        private static Func<T, V> Reader<T, V>(Type owner, string name)
        {
            FieldInfo field = AccessTools.Field(owner, name) ?? throw new MissingFieldException(owner.FullName, name);
            var method = new DynamicMethod("R27Read" + name, typeof(V), new[] { typeof(T) }, typeof(R27).Module, true);
            var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
            return (Func<T, V>)method.CreateDelegate(typeof(Func<T, V>));
        }
        private static Func<List<T>, int> Clock<T>()
        {
            string name = AccessTools.Field(typeof(List<T>), "_version") != null ? "_version" : "version";
            return Reader<List<T>, int>(typeof(List<T>), name);
        }
        private static MethodInfo Named(Type type, string name)
        {
            var found = AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name).ToArray();
            if (found.Length != 1) throw new MissingMethodException(type.FullName, name);
            return found[0];
        }
        // 延期域判定（逐实际 giver 过滤：normal 名称不代表安全分类）：
        // 返回 1=可延期；0=拒绝（空表/超 MaxGivers/def 缺损）；-1=R07 专责域（恰一 CleanFilth，永不认领）；
        // -2=表内含 emergency=true 的 giver（仍原时点求值，不延期）。
        internal static int DeferredDomain(List<WorkGiver> work)
        {
            if (work == null || work.Count == 0 || work.Count > MaxGivers) return 0;
            if (work.Count == 1 && work[0].GetType() == typeof(WorkGiver_CleanFilth)) return -1;
            for (int i = 0; i < work.Count; i++)
            {
                WorkGiverDef def = work[i].def;
                if (def == null || def.GetType() != typeof(WorkGiverDef) || def.workType == null) return 0;
                if (def.emergency) return -2;
            }
            return 1;
        }
        public static MethodBase[] Targets()
        {
            if (targets != null) return targets;
            trackerPawn = Reader<Pawn_JobTracker, Pawn>(typeof(Pawn_JobTracker), "pawn");
            tagValue = Reader<ThinkNode_Tagger, JobTag>(typeof(ThinkNode_Tagger), "tagToGive");
            subtreeDef = Reader<ThinkNode_Subtree, ThinkTreeDef>(typeof(ThinkNode_Subtree), "treeDef");
            workVersion = Clock<WorkGiver>(); nodeVersion = Clock<ThinkNode>();
            targets = new MethodBase[] {
                Named(typeof(Pawn_JobTracker), "JobTrackerTickInterval"), Named(typeof(Pawn_JobTracker), "TryFindAndStartJob"),
                Named(typeof(JobGiver_Work), "TryIssueJobPackage"), Named(typeof(ThinkNode_Tagger), "TryIssueJobPackage"),
                Named(typeof(ThinkNode_JobGiver), "TryIssueJobPackage"),
                Named(typeof(Pawn_JobTracker), "TryTakeOrderedJob"),
                Named(typeof(Pawn_JobTracker), "StopAll"), AccessTools.Method(typeof(Log), "Error", new[] { typeof(string) }),
                AccessTools.Method(typeof(Log), "ErrorOnce", new[] { typeof(string), typeof(int) }),
                AccessTools.Method(typeof(Log), "Warning", new[] { typeof(string) }),
                AccessTools.Method(typeof(Log), "WarningOnce", new[] { typeof(string), typeof(int) }),
                AccessTools.Method(typeof(Log), "Message", new[] { typeof(string) }) };
            if (targets.Any(m => m == null)) throw new MissingMethodException("R27 target");
            return targets;
        }
        // 计量轴（ModuleProbe 槽位计数）。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
        //   `harmony.Patch(m[i], prefix/postfix/finalizer: ...)` 手工挂 8 个目标共 12 个挂载点槽。
        //   ⇒ 「补丁体第一行」的约定在这里仍成立，但**每个挂载点都要各自接齐四槽**，
        //   而且 12 个挂载点里 prefix/postfix/finalizer 的 guard 形态各不相同（逐点注释见各方法体）。
        
        //   行号漂移由 ModuleProbe.SelfCheck 在**加载期**指名报错。
        //   S2SlotsReady 门：自检未过 ⇒ 计量轴整体静默停摆，补丁行为与未接线时逐字一致
        
        private const int Slot = 48;
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R27), name)); }
        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            harmony.Patch(m[0], prefix: Patch(nameof(TickBefore)), finalizer: Patch(nameof(TickAfter)));
            harmony.Patch(m[1], prefix: Patch(nameof(ScanBefore)), postfix: Patch(nameof(StartAfter)), finalizer: Patch(nameof(ScanAfter)));
            harmony.Patch(m[2], prefix: Patch(nameof(WorkBefore)), postfix: Patch(nameof(WorkAfter)), finalizer: Patch(nameof(WorkFault)));
            harmony.Patch(m[3], prefix: Patch(nameof(IdleBefore)));
            harmony.Patch(m[4], prefix: Patch(nameof(ErrorIdleBefore)));
            harmony.Patch(m[5], prefix: Patch(nameof(CommandBefore)));
            harmony.Patch(m[6], prefix: Patch(nameof(CommandBefore)));
            harmony.Patch(m[7], prefix: Patch(nameof(LogErrorBefore)));
            
            
            
            harmony.Patch(m[8], prefix: Patch(nameof(LogErrorOnceBefore)));
            harmony.Patch(m[9], prefix: Patch(nameof(LogWarningBefore)));
            harmony.Patch(m[10], prefix: Patch(nameof(LogWarningOnceBefore)));
            harmony.Patch(m[11], prefix: Patch(nameof(LogMessageBefore)));
        }
        public static MethodBase[] Watches()
        {
            
            // R27 独有且必须保留的两型：MapEvents（20 事件纪元，本模块唯一的观测通道）、
            // TimeAssignmentDef（ScanFrame.Assignment 读其字段）。
            // 保留 WorkGiver：同 R07——只值 1 处冲突，删与不删都不改变能否解封，分歧项不冒险。
            // ⚠ 只喂 s.Dependencies（Core 的 Initialize：Dependencies = Targets ∪ Watches），
            //   挂载只读 Targets()，所以不改变挂载行为；
            
            //   `Array.IndexOf(s.Dependencies, original) < 0` 决定是否纳入判定，
            //   而 Dependencies = Targets ∪ Watches。删掉那四型后，落在 Pawn / Thing /
            //   ReservationManager 上的外部补丁此后不再通过本方法的展开进入 Block 判定。
            
            //     4 个 Pawn_JobTracker 方法，它们照旧进 Dependencies，外部补丁**仍会**触发 Block。
            //   这是有意的取舍，取舍依据与 R07.Watches() 上方注释同源。
            return Gate.Methods(typeof(JobGiver_Work), typeof(WorkGiver), typeof(WorkGiver_CleanFilth),
                typeof(ThinkNode_Priority), typeof(ThinkNode_PrioritySorter), typeof(ThinkNode_Tagger), typeof(ThinkNode_JobGiver),
                typeof(JobGiver_IdleError), typeof(JobGiver_Wander), typeof(Pawn_Thinker), typeof(Pawn_WorkSettings),
                typeof(GenTicks), typeof(AttackTargetsCache),
                typeof(MapEvents), typeof(TimeAssignmentDef),
                typeof(List<Thing>), typeof(List<WorkGiver>), typeof(List<ThinkNode>));
        }
        public static string Validate()
        {
            Targets();
            if (Gate.ContractPolicyVersion < 2) return "R27要求G0合同政策v2";
            var sampleNodes = new List<ThinkNode> { null };
            int v0 = nodeVersion(sampleNodes);
            sampleNodes.Add(null);
            sampleNodes.Clear();
            if (nodeVersion(sampleNodes) == v0) return "R27列表版本号递增语义不符";
            return null;
        }
        private static bool Enabled() { return bypass == 0 && Gate.CanUse(State) && !CrossMapPresent; }
        private static Record Get(Pawn pawn)
        {
            Record r;
            if (Records.TryGetValue(pawn, out r)) { r.Touched = GenTicks.TicksGame; return r; }
            Prune(); if (Records.Count == MaxPawns) return null;
            r = new Record { Pawn = pawn, Touched = GenTicks.TicksGame }; Records.Add(pawn, r); return r;
        }
        private static void Prune()
        {
            int now = GenTicks.TicksGame;
            foreach (Pawn pawn in Records.Keys.ToArray())
                if (!pawn.Spawned || (long)now - Records[pawn].Touched > 120 || now < Records[pawn].Touched)
                    Records.Remove(pawn);
            foreach (Map map in Maps.Keys.ToArray())
                if (Find.Maps == null || !Find.Maps.Contains(map)) { Maps[map].Hook(false); Maps.Remove(map); }
        }
        // 安全过滤与 R07.SafePawn 逐字同源（已在实机链上验证）：仅加 timetable 空值容错。
        private static bool SafePawn(Pawn pawn, Pawn_JobTracker tracker)
        {
            if (pawn == null || pawn.GetType() != typeof(Pawn) || tracker.GetType() != typeof(Pawn_JobTracker) ||
                !pawn.Spawned || !pawn.IsColonistPlayerControlled || pawn.DevelopmentalStage != DevelopmentalStage.Adult ||
                pawn.Dead || pawn.Downed || pawn.Drafted || pawn.InMentalState || pawn.GetLord() != null ||
                tracker.curJob != null || tracker.jobQueue == null || tracker.jobQueue.Count != 0 ||
                pawn.health == null || pawn.health.hediffSet == null || pawn.health.hediffSet.hediffs.Count != 0 ||
                pawn.needs?.food == null || pawn.needs.rest == null || pawn.needs.food.CurLevelPercentage < 0.6f ||
                pawn.needs.rest.CurLevelPercentage < 0.5f || pawn.UpdateRateTicks < 1 || pawn.UpdateRateTicks > R27Clock.NextOpportunityBound) return false;
            Map map = pawn.Map;
            return map != null && map.events != null && map.attackTargetsCache != null &&
                map.attackTargetsCache.TargetsHostileToColony.Count == 0 &&
                map.listerThings.ThingsInGroup(ThingRequestGroup.Fire).Count == 0;
        }
        private static bool NativeTree(ScanFrame scan)
        {
            ThinkTreeDef tree = scan.Pawn.thinker?.MainThinkTree;
            return ReadGraph(scan, tree);
        }
        private static bool ReadGraph(ScanFrame scan, ThinkTreeDef tree)
        {
            if (tree == null || tree.defName != "Humanlike" || tree.thinkRoot == null ||
                tree.thinkRoot.GetType() != typeof(ThinkNode_Priority)) return false;
            scan.Root = tree.thinkRoot;
            List<ThinkNode> tail = scan.Root.subNodes;
            if (tail == null || tail.Count < 2 || tail[tail.Count - 1] == null ||
                tail[tail.Count - 1].GetType() != typeof(JobGiver_IdleError)) return false;
            var lastIdle = tail[tail.Count - 2] as ThinkNode_Tagger;
            if (lastIdle == null || lastIdle.GetType() != typeof(ThinkNode_Tagger) || tagValue(lastIdle) != JobTag.Idle ||
                lastIdle.subNodes == null || lastIdle.subNodes.Count != 1 || lastIdle.subNodes[0] == null ||
                lastIdle.subNodes[0].GetType() != typeof(JobGiver_WanderAnywhere)) return false;
            scan.ErrorNode = tail[tail.Count - 1]; scan.IdleNodes.Add(lastIdle);
            var stack = new Stack<ThinkNode>(); var seen = new HashSet<ThinkNode>(RefComparer<ThinkNode>.Instance);
            stack.Push(scan.Root); bool colonistIdle = false;
            while (stack.Count != 0)
            {
                ThinkNode node = stack.Pop();
                if (node == null || !seen.Add(node) || seen.Count > MaxNodes || node.GetType().Assembly != typeof(ThinkNode).Assembly ||
                    node.subNodes == null || node.subNodes.Count > MaxNodes - seen.Count - stack.Count) return false;
                scan.Graph.Add(new GraphEntry { Node = node, Parent = node.parent, Children = node.subNodes,
                    Count = node.subNodes.Count, Version = nodeVersion(node.subNodes) });
                var tagger = node as ThinkNode_Tagger;
                if (tagger != null && tagger.GetType() == typeof(ThinkNode_Tagger) && tagValue(tagger) == JobTag.Idle &&
                    tagger.subNodes.Count == 2 && tagger.subNodes[1] != null && tagger.subNodes[0] != null &&
                    tagger.subNodes[1].GetType() == typeof(JobGiver_WanderColony) &&
                    tagger.subNodes[0].GetType() == typeof(ThinkNode_ConditionalNeedPercentageAbove) &&
                    tagger.subNodes[0].subNodes != null && tagger.subNodes[0].subNodes.Count == 1 &&
                    tagger.subNodes[0].subNodes[0] != null && tagger.subNodes[0].subNodes[0].GetType() == typeof(JobGiver_IdleJoy))
                { scan.IdleNodes.Add(tagger); colonistIdle = true; }
                foreach (ThinkNode child in node.subNodes) stack.Push(child);
            }
            return colonistIdle;
        }
        private static bool GraphMatches(ScanFrame scan)
        {
            if (!ReferenceEquals(scan.Pawn.thinker.MainThinkNodeRoot, scan.Root)) return false;
            foreach (GraphEntry row in scan.Graph)
                if (!ReferenceEquals(row.Node.parent, row.Parent) || !ReferenceEquals(row.Node.subNodes, row.Children) ||
                    row.Children.Count != row.Count || nodeVersion(row.Children) != row.Version) return false;
            return true;
        }
        private static bool InRoot(ScanFrame scan, ThinkNode node)
        {
            for (int i = 0; node != null && i <= MaxNodes; i++, node = node.parent)
                if (ReferenceEquals(node, scan.Root)) return true;
            return false;
        }
        private static bool OrdinaryContext(ScanFrame scan, JobGiver_Work node)
        {
            if (node.parent == null || node.parent.GetType() != typeof(ThinkNode_PrioritySorter)) return false;
            var tagger = node.parent.parent as ThinkNode_Tagger;
            if (tagger == null || tagger.GetType() != typeof(ThinkNode_Tagger) || tagValue(tagger) != JobTag.SatisfyingNeeds) return false;
            var subtree = tagger.parent as ThinkNode_Subtree;
            return subtree != null && subtree.GetType() == typeof(ThinkNode_Subtree) &&
                subtreeDef(subtree)?.defName == "MainColonistBehaviorCore" && InRoot(scan, node);
        }
        private static Stamp Capture(ScanFrame scan)
        {
            if (!SafePawn(scan.Pawn, scan.Tracker) || !GraphMatches(scan)) return null;
            List<WorkGiver> work = scan.Pawn.workSettings?.WorkGiversInOrderNormal;
            int domain = DeferredDomain(work);
            if (domain == -1) { domainR07++; return null; }
            if (domain == -2) { domainEmergency++; return null; }
            if (domain == 0) { domainOther++; return null; }
            Map map = scan.Pawn.Map;
            MapEpoch epoch;
            if (!Maps.TryGetValue(map, out epoch))
            {
                Prune(); if (Maps.Count == MaxMaps) return null;
                epoch = new MapEpoch(map); Maps.Add(map, epoch);
            }
            var s = new Stamp { Map = map, Epoch = epoch, Generation = Volatile.Read(ref epoch.Value),
                Work = work, WorkVersion = workVersion(work), Count = work.Count, Defs = new WorkGiverDef[work.Count],
                Position = scan.Pawn.Position, UpdateRate = scan.Pawn.UpdateRateTicks,
                Assignment = scan.Pawn.timetable == null ? null : scan.Pawn.timetable.CurrentAssignment };
            for (int i = 0; i < work.Count; i++) s.Defs[i] = work[i].def;
            return s;
        }
        private static bool Matches(ScanFrame scan, Stamp s)
        {
            if (s == null || scan.Error || !SafePawn(scan.Pawn, scan.Tracker) || !GraphMatches(scan) ||
                !ReferenceEquals(scan.Pawn.Map, s.Map) || scan.Pawn.Position != s.Position ||
                scan.Pawn.UpdateRateTicks != s.UpdateRate ||
                (scan.Pawn.timetable == null ? null : scan.Pawn.timetable.CurrentAssignment) != s.Assignment ||
                Volatile.Read(ref s.Epoch.Value) != s.Generation ||
                !ReferenceEquals(scan.Pawn.workSettings.WorkGiversInOrderNormal, s.Work) ||
                workVersion(s.Work) != s.WorkVersion || s.Work.Count != s.Count || s.Work.Count != s.Defs.Length) return false;
            for (int i = 0; i < s.Defs.Length; i++)
            {
                WorkGiverDef def = s.Work[i].def;
                if (!ReferenceEquals(def, s.Defs[i]) || def == null || def.emergency) return false;
            }
            return Volatile.Read(ref s.Epoch.Value) == s.Generation && workVersion(s.Work) == s.WorkVersion;
        }
        private static void Cancel(Pawn_JobTracker tracker, bool history, bool direct)
        {
            Pawn pawn = trackerPawn(tracker); Record r;
            if (pawn == null) return;
            if (Records.TryGetValue(pawn, out r)) { r.Clock.Cancel(history); r.Pending = null; wakes++; }
            if (currentTick != null && ReferenceEquals(currentTick.Tracker, tracker))
            { currentTick.ForceWork = true; currentTick.DirectCommand |= direct; }
            if (currentScan != null && ReferenceEquals(currentScan.Tracker, tracker)) currentScan.CanArm = false;
        }
        private static void TickBefore(Pawn_JobTracker __instance, int delta, out TickFrame __state)
        {
            // 计量：四条出路各写恰好一个槽 —— guard 假⇒Fallback；delta 出窗⇒Miss；
            //   装填成功⇒Hit。Entered 置于任何 guard 求值**之前**（活性见证）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (delta < 1 || delta > R27Clock.NextOpportunityBound) { if (meter) ModuleProbe.Miss(Slot); Cancel(__instance, true, true); return; }
            __state = new TickFrame { Tracker = __instance, Previous = currentTick }; currentTick = __state;
            if (meter) ModuleProbe.Hit(Slot);
        }
        private static Exception TickAfter(Exception __exception, TickFrame __state)
        {
            // 计量：finalizer 也是独立「每调用点」。`__state == null` ⇔ 本次挂载的前缀没装填
            //   （模块整体让路）⇒ Fallback；装填了 ⇒ 有异常记 Hit、无异常记 Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state == null) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }
            if (__exception != null) Cancel(__state.Tracker, true, true);
            currentTick = __state.Previous;
            if (meter) { if (__exception != null) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            return __exception;
        }
        private static void ScanBefore(Pawn_JobTracker __instance, out ScanFrame __state)
        {
            // 计量：原来是一条复合早退 `if (A || B || C || D || E) return;`，四槽无法区分
            //   哪一类成立 ⇒ 拆成「Enabled() 假 ⇒ Fallback」与「其余四项 ⇒ Miss」两条早退。
            //   **短路语义逐字等价**：原式里 Enabled() 为真时其余四项照样求值，拆开后一样求值。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (currentTick == null || !ReferenceEquals(currentTick.Tracker, __instance) || currentTick.DirectCommand || currentScan != null)
            { if (meter) ModuleProbe.Miss(Slot); return; }
            try
            {
                Pawn pawn = trackerPawn(__instance);
                if (!SafePawn(pawn, __instance)) { if (meter) ModuleProbe.Miss(Slot); Cancel(__instance, true, false); return; }
                var frame = new ScanFrame { Previous = currentScan, Tick = currentTick, Pawn = pawn, Tracker = __instance };
                if (!NativeTree(frame)) { if (meter) ModuleProbe.Miss(Slot); return; }
                frame.Record = Get(pawn); if (frame.Record == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                // 跨调用的待重试记录不等于本次已经到达 Work 节点；不可在 Idle 处绕过原优先级补造一次 Work 调用。
                __state = frame; currentScan = frame;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27作用域退出/" + Gate.Desc(e)); }
        }
        private static Exception ScanAfter(Exception __exception, ScanFrame __state)
        {
            // 计量：同 TickAfter 的约定（见该处注释）：__state==null ⇒ 前缀没装填 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state == null) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }
            if (__exception != null || __state.Error || !__state.SawWork)
            { __state.Record.Clock.Cancel(true); __state.Record.Pending = null; }
            currentScan = __state.Previous;
            if (meter) { if (__exception != null) ModuleProbe.Hit(Slot); else ModuleProbe.Miss(Slot); }
            return __exception;
        }
        private static bool WorkBefore(JobGiver_Work __instance, Pawn pawn, JobIssueParams jobParams,
            ref ThinkResult __result, out WorkCall __state)
        {
            // 计量：guard 假⇒Fallback；扫描上下文四项任一不成立⇒Miss；
        //   命中已证等待期⇒Hit（短路原方法）；正常走过⇒Hit；超期与异常⇒Miss。
        bool meter = Probe.S2SlotsReady;
        if (meter) ModuleProbe.Entered(Slot);
        __state = null; ScanFrame scan = currentScan;
        if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
        if (scan == null || !ReferenceEquals(scan.Pawn, pawn) || __instance.GetType() != typeof(JobGiver_Work) ||
            __instance.emergency || !OrdinaryContext(scan, __instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
        try
        {
            scan.SawWork = true; scan.Node = __instance; scan.Parameters = jobParams;
            Record r = scan.Record; int now = GenTicks.TicksGame;
            if (r.Clock.Waiting && now > r.Clock.Due)
            { deadlineViolations++; if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27原合法机会超过已证时限"); r.Clock.Cancel(true); r.Pending = null; return true; }
            if (!scan.Tick.ForceWork && ReferenceEquals(r.Node, __instance) && r.Clock.CanHold(now) && Matches(scan, r.Pending))
            {
                scan.Deferred = true; __result = ThinkResult.NoJob; deferred++; State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            bool validPrevious = r.Pending != null && Matches(scan, r.Pending);
            r.Clock.Cancel(!validPrevious && r.Pending != null); r.Pending = null; scan.Deferred = false;
            Stamp stamp = Capture(scan);
            if (stamp != null) __state = new WorkCall { Scan = scan, Before = stamp };
        }
        catch (Exception e) { scan.Record.Clock.Cancel(true); if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27输入核证退出/" + Gate.Desc(e)); return true; }
        if (meter) ModuleProbe.Hit(Slot);
        return true;
    }
        private static void WorkAfter(ThinkResult __result, WorkCall __state)
        {
            // 计量：__state==null 或 guard 假 ⇒ Fallback；原方法出了合法 Job / 事实变了 ⇒ Miss；
            //   记下失败证书并武装等待 ⇒ Hit（模块确实改了自身状态并改变了下一次 Idle 的走向）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__state == null || !Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            ScanFrame scan = __state.Scan;
            try
            {
                if (__result.IsValid || !Matches(scan, __state.Before)) { scan.Record.Clock.Cancel(true); if (meter) ModuleProbe.Miss(Slot); return; }
                scan.FailureStamp = __state.Before;
                scan.CanArm = scan.Record.Clock.RecordFailure(GenTicks.TicksGame);
                fullFailures++; State.Misses++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { scan.CanArm = false; if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27失败证书退出/" + Gate.Desc(e)); }
        }
        private static Exception WorkFault(Exception __exception)
        {
            // 计量：真异常且扫描帧在位 ⇒ 模块做了事（作废本帧）⇒ Hit；其余 ⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__exception != null && currentScan != null)
            { currentScan.Error = true; currentScan.Record.Clock.Cancel(true); if (meter) ModuleProbe.Hit(Slot); return __exception; }
            if (meter) ModuleProbe.Fallback(Slot);
            return __exception;
        }
        private static ThinkResult Flush(ScanFrame scan)
        {
            bool owesWork = scan.Deferred && scan.SawWork;
            scan.Record.Clock.Cancel(false); scan.Record.Pending = null; scan.CanArm = false; scan.Deferred = false; wakes++;
            if (!owesWork || scan.Tick.DirectCommand || scan.Node == null ||
                !SafePawn(scan.Pawn, scan.Tracker) || !GraphMatches(scan)) return ThinkResult.NoJob;
            try { bypass++; return scan.Node.TryIssueJobPackage(scan.Pawn, scan.Parameters); }
            finally { bypass--; }
        }
        private static bool IdleBefore(ThinkNode_Tagger __instance, Pawn pawn, ref ThinkResult __result)
        {
            // 计量：本挂载点的 guard **在 try 之内**（`Enabled()` 只决定 hold，不决定早退），
            //   所以结构早退一律记 Miss（进来——、条件不成立、走原方法），不改那行判断的位置。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ScanFrame scan = currentScan;
            if (scan == null || !ReferenceEquals(scan.Pawn, pawn) || tagValue(__instance) != JobTag.Idle ||
                !InRoot(scan, __instance) || (!scan.Deferred && !scan.CanArm)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool hold = false;
            try
            {
                if (Enabled() && !scan.Tick.DirectCommand && !scan.Error && scan.IdleNodes.Contains(__instance))
                {
                    if (scan.Deferred) hold = scan.Record.Clock.CanHold(GenTicks.TicksGame) && Matches(scan, scan.Record.Pending);
                    else if (Matches(scan, scan.FailureStamp) && scan.Record.Clock.Arm(GenTicks.TicksGame, pawn.thingIDNumber))
                    {
                        scan.Record.Pending = scan.FailureStamp; scan.Record.Node = scan.Node; scan.Record.Parameters = scan.Parameters;
                        scan.Deferred = true; scan.CanArm = false; hold = true;
                    }
                }
            }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27等待入口退出/" + Gate.Desc(e)); }
            if (hold) { __result = ThinkResult.NoJob; idleSuppressed++; if (meter) ModuleProbe.Hit(Slot); return false; }
            if (scan.Deferred)
            {
                ThinkResult actual = Flush(scan);
                if (actual.IsValid) { __result = actual; if (meter) ModuleProbe.Hit(Slot); return false; }
            }
            scan.CanArm = false;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }
        private static bool ErrorIdleBefore(ThinkNode_JobGiver __instance, Pawn pawn, ref ThinkResult __result)
        {
            // 计量：同 IdleBefore 的约定 —— 结构早退 Miss、hold/Flush 出 Job 走 Hit、其余 Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ScanFrame scan = currentScan;
            if (scan == null || !ReferenceEquals(scan.Pawn, pawn) || !ReferenceEquals(scan.ErrorNode, __instance) ||
                !scan.Deferred) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool hold = false;
            try { hold = Enabled() && scan.Record.Clock.CanHold(GenTicks.TicksGame) && Matches(scan, scan.Record.Pending); }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R27最终等待核证退出/" + Gate.Desc(e)); }
            if (hold) { __result = ThinkResult.NoJob; if (meter) ModuleProbe.Hit(Slot); return false; }
            ThinkResult actual = Flush(scan);
            if (actual.IsValid) { __result = actual; if (meter) ModuleProbe.Hit(Slot); return false; }
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }
        // R34·路径A：起 Job 观测点由 StartJob/EndCurrentJob 迁到 TryFindAndStartJob 的 postfix
        //（与 R07.StartAfter 同源）。该 postfix 跑在整次思考树遍历之后、所有外部 StartJob 补丁之后，
        // 读到的是最终 curJob 与 jobQueue。
        private static void StartAfter(Pawn_JobTracker __instance)
        {
            // 计量：无本模块扫描帧 ⇒ 模块整体让路 ⇒ Fallback；有帧 ⇒ 本挂载点走完三条分支之一 ⇒ Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (currentScan == null || !ReferenceEquals(currentScan.Tracker, __instance)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (__instance.curJob != null)
            {
                // 复刻 StartBefore：闲逛不清历史，真实起 Job 清历史并作废本次装填。
                bool idle = !__instance.curJob.playerForced &&
                    (__instance.curJob.def == JobDefOf.GotoWander || __instance.curJob.def == JobDefOf.Wait_Wander);
                Cancel(__instance, !idle, false);
            }
            // 未走 TryTakeOrderedJob 入队的排队：按该方法的 direct 语义清账。
            else if (__instance.jobQueue != null && __instance.jobQueue.Count != 0) Cancel(__instance, true, true);
            // 本次遍历没产出 Job：作废装填位，让渡不跨出本次扫描帧。
            else currentScan.CanArm = false;
            if (meter) ModuleProbe.Hit(Slot);
        }
        // 计量：**这两个是「无 guard 的纯作废前缀」**，它们不读任何模块级 guard，恒执行。
        //   四槽语义的扩展说明（是否收窄见 ModuleProbe 的槽位约定）：
        //   本处 Hit 读作「挂载点执行了它的工作（清账/作废）」，**不等于** ModuleProbe.cs 里
        //   「改变了宿主本次调用」那一定义 —— void 前缀改不了宿主控制流。
        //   CommandBefore 对同一个方法体被挂了两遍（TryTakeOrderedJob 与 StopAll），
        //   两次都落进**同一个槽**：entered 记 2 次。这是刻意的 —— 槽是「模块级」的，
        //   不是「挂载点级」的；R07/R27/R28 三者在中央槽位表里也各只占一行。
        private static void CommandBefore(Pawn_JobTracker __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            Cancel(__instance, true, true);
        }
        // 限频门覆盖 Log 的五个槽（Error / ErrorOnce / Warning / WarningOnce / Message）。
        //   LogErrorBefore 已由 void 改成 bool 前缀（解决「结构性坏补丁」问题），
        //   但当时只挂了 Error 一个槽，另外三条腿的抑制并不成立：
    
    //       栈提取与双写仍是每条全额付，ExtractStackTrace + LogMessage 新建（含时间戳格式化）
    //       的成本在 ErrorOnce/WarningOnce 的**槽内**，不挂就照付。
    
    //       五槽共用一个门之后，这些成本才随返回 false 一并消失。
    
    
    
    
        
        //       综上：五槽必须一起接门，漏接任何一槽都会留下未被抑制的成本。
        //   下面的 LogGate 五槽共用一个门：返回 false ⇒ 该槽的整个原方法**不执行**，
        //   于是 栈提取 / LogMessage 新建+时间戳格式化 / 日志文件 IO / lock+HashSet / TickManager 暂停
        //   这些成本全部不再发生。
        //   策略：首见放行（保留排障价值，与 ErrorOnce 同精神）+ 重复抑制 +
        //   每窗口不同消息条数上限（防「每条都不同」的洪泛）。窗口按游戏内 tick 滚动。
        //   ⚠⚠ 唯一的一键退回：LogGateEnabled 改 false ⇒ 五个前缀全部立刻 return true，
        //     与原版逐字一致、零行为差异。阈值改 LogMessageBudget / LogWindowTicks 即可调松紧。
        internal const bool LogGateEnabled = true;
        private const int LogWindowTicks = 600, LogMessageBudget = 64;
        private static readonly Dictionary<string, int> LogSeen =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static int logWindow = -1, logPassed;
        // ⚠ 注意：Log.* 是静态方法、任意线程可调；原版自己就在方法体里 lock 住 HashSet。
        //   前缀落在原版锁外 ⇒ LogSeen/logWindow/logPassed 的全部读写必须自持同一把锁。
        private static readonly object LogLock = new object();
        private static bool LogThrottle(string text)
        {
            int now;
            try
            {
                TickManager tm = Verse.Find.TickManager;
                now = tm == null ? -1 : tm.TicksGame;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R27", e); return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
            lock (LogLock)
            {
                if (now != logWindow || now < logWindow)
                { logWindow = now; logPassed = 0; LogSeen.Clear(); }
                string key = text ?? string.Empty;
                int seen;
                if (LogSeen.TryGetValue(key, out seen)) { LogSeen[key] = seen + 1; return false; }
                if (logPassed >= LogMessageBudget) return false;
                LogSeen.Add(key, 1); logPassed++;
                return true;
            }
        }
        // 抑制前缀：返回 false ⇒ 原 Log.Error 不执行。
        //   簿记部分与未接线时逐字一致（作废当前扫描帧与武装资格）。
        //   另有 LogGateEnabled 早退（一键退回开关），簿记其余部分逐字不变。
        private static bool LogErrorBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (currentScan != null)
            {
                currentScan.Error = true; currentScan.CanArm = false;
                currentScan.Record.Clock.Cancel(true); currentScan.Record.Pending = null;
            }
            if (meter) ModuleProbe.Hit(Slot);
            // ⚠ 此处原有无条件 logPassed++（与 LogGateEnabled/预算无关的越账，且不在 LogLock 内）⇒ 已删。
            return LogThrottle(__0);
        }
        // 四槽抑制前缀。四者与 LogErrorBefore 逐字同构，只有簿记段不同：
        //   它们不参与本模块的扫描帧（currentScan 只在求职异常路径上有意义），
        //   故**只做限频**，不碰 Clock / Pending —— 插进来只会写出「与本行主张无关的副作用」。
        private static bool LogErrorOnceBefore(string __0, int __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            return LogThrottle(__0);
        }
        private static bool LogWarningBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            return LogThrottle(__0);
        }
        private static bool LogWarningOnceBefore(string __0, int __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            return LogThrottle(__0);
        }
        private static bool LogMessageBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            return LogThrottle(__0);
        }
        public static void Clear()
        {
            foreach (Record r in Records.Values) { r.Clock.Cancel(true); r.Pending = null; }
            Records.Clear(); foreach (MapEpoch epoch in Maps.Values) epoch.Hook(false); Maps.Clear();
            if (currentScan != null) currentScan.CanArm = false;
            lock (LogLock) { LogSeen.Clear(); logWindow = -1; logPassed = 0; }
        }
        public static string Report()
        {
            return "R27 full-failure=" + fullFailures + " deferred=" + deferred + " idle-suppressed=" + idleSuppressed + " wake=" + wakes + " deadline-violation=" + deadlineViolations + " domain-r07=" + domainR07 + " domain-emergency=" + domainEmergency + " domain-other=" + domainOther + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R27 full-failure=" + fullFailures + " deferred=" + deferred + " idle-suppressed=" + idleSuppressed +
                " wake=" + wakes + " deadline-violation=" + deadlineViolations + " records=" + Records.Count +
                " pending=" + Records.Values.Count(r => r.Clock.Waiting) + " maps=" + Maps.Count +
                " log-gate=" + (LogGateEnabled ? "on" : "OFF") + " log-window-ticks=" + LogWindowTicks +
                " log-budget=" + LogMessageBudget + " log-passed=" + logPassed +
                " domain-r07=" + domainR07 + " domain-emergency=" + domainEmergency + " domain-other=" + domainOther +
                " extra-delay-bound=" + DeferralTiming.WorkRetryExtraDelayTicks +
                " combined-extra-bound=" + DeferralTiming.CombinedExtraDelayTicks +
                " deadline-offset-bound=" + R27Clock.MaximumDelay;
        }
    }
}
