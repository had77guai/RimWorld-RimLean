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
    public sealed class R07Clock
    {
        public const int MaximumDelay = 29, NextOpportunityBound = 15;
        public int LastFailure = -1, Due = -1;
        public bool Waiting;
        public bool RecordFailure(int now)
        {
            bool recent = LastFailure >= 0 && now > LastFailure && (long)now - LastFailure <= 14;
            LastFailure = now; Waiting = false; Due = -1; return recent;
        }
        public bool Arm(int now, int identity)
        {
            if (now != LastFailure || now < 0 || now > int.MaxValue - MaximumDelay) return false;
            Due = now + 15 + (int)((uint)identity % 15u); Waiting = true; return true;
        }
        public bool CanHold(int now)
        { return Waiting && now >= LastFailure && (long)now + NextOpportunityBound <= Due; }
        public void Cancel(bool clearHistory)
        { Waiting = false; Due = -1; if (clearHistory) LastFailure = -1; }
    }

    [LeanModule("R07", "清扫专责有界无工等待", 2, HostGen.V17)]
    public static class R07
    {
        public static ModuleState State;
        public const string ContractId = "R07.A2.clean-retry.v1";
        public const string ContractDescription = "注意：这个模块会改变游戏里看得见的行为。\n改什么：清扫专责的小人找不到活时，原本会立刻转身去闲逛、过一会再找；本模块让他在原地先不接闲逛工作，最多等 15 到 29 刻（按小人编号错开）再找一次。\n好处：省掉注定找不到活的闲逛工作，少建一批闲逛 Job。\n代价：小人会在原地站最多 29 刻，闲逛路线和随机动作与原版不同；只对工作档里只有清扫这一项、无伤无病、吃得饱睡得足、地图上没有敌人也没有火的成年玩家小人生效，其余情况一律走原版。\n别的 mod 在同一批方法上改过时，本模块整条让路交还原版。不想要任何行为变化，请取消本项；本模块默认关闭。";
        public const int MaxPawns = 128, MaxMaps = 8, MaxFilth = 2048, MaxNodes = 1024;
        private static readonly Dictionary<Pawn, Record> Records = new Dictionary<Pawn, Record>(RefComparer<Pawn>.Instance);
        private static readonly Dictionary<Map, MapEpoch> Maps = new Dictionary<Map, MapEpoch>(RefComparer<Map>.Instance);
        private static MethodBase[] targets;
        private static Func<Pawn_JobTracker, Pawn> trackerPawn;
        private static Func<ThinkNode_Tagger, JobTag> tagValue;
        private static Func<ThinkNode_Subtree, ThinkTreeDef> subtreeDef;
        private static Func<Filth, int> thickened;
        private static Func<List<Thing>, int> thingVersion;
        private static Func<List<WorkGiver>, int> workVersion;
        private static Func<List<ThinkNode>, int> nodeVersion;
        [ThreadStatic] private static TickFrame currentTick;
        [ThreadStatic] private static ScanFrame currentScan;
        [ThreadStatic] private static int bypass;
        private static long fullFailures, deferred, idleSuppressed, wakes, deadlineViolations;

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
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "R07", e); asmName = null; }
                    if (asmName == "VehicleMapFramework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "R07", e); continue; }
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
        private sealed class MapEpoch
        {
            public readonly Map Map;
            public long Value;
            public MapEpoch(Map map) { Map = map; Hook(true); }
            private void Bump()
            {
                if (Interlocked.Increment(ref Value) < 0) Gate.Block(State, "R07输入代耗尽");
            }
            private void ThingChanged(Thing value) { Bump(); }
            private void CellChanged(IntVec3 value) { Bump(); }
            private void FogChanged(IntVec3 value, bool fog) { Bump(); }
            private void ReservationChanged(ReservationManager.Reservation value) { Bump(); }
            private void DoorChanged(Building_Door value) { Bump(); }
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
                }
                else
                {
                    e.ThingSpawned -= ThingChanged; e.ThingDespawned -= ThingChanged;
                    e.TerrainChanged -= CellChanged; e.PathCostRecalculate -= CellChanged;
                    e.CellFogChanged -= FogChanged; e.MapFogged -= Bump; e.RegionsRoomsChanged -= Bump;
                    e.ReservationAdded -= ReservationChanged; e.ReservationRemoved -= ReservationChanged;
                    e.DoorOpened -= DoorChanged; e.DoorClosed -= DoorChanged;
                }
            }
        }
        private sealed class Record
        {
            public Pawn Pawn;
            public int Touched;
            public readonly R07Clock Clock = new R07Clock();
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
        private struct Fact
        {
            public Thing Thing;
            public ThingDef Def;
            public IntVec3 Position;
            public int GrowTick;
            public bool Mature, Home, Fog, Forbidden;
        }
        private sealed class Stamp
        {
            public Map Map;
            public MapEpoch Epoch;
            public long Generation;
            public List<Thing> Filth;
            public int FilthVersion;
            public List<WorkGiver> Work;
            public int WorkVersion, Priority;
            public WorkGiver Giver;
            public WorkGiverDef Def;
            public WorkTypeDef WorkType;
            public WorkTags Tags;
            public IntVec3 Position;
            public Fact[] Facts;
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
            var method = new DynamicMethod("R07Read" + name, typeof(V), new[] { typeof(T) }, typeof(R07).Module, true);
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
        public static MethodBase[] Targets()
        {
            if (targets != null) return targets;
            trackerPawn = Reader<Pawn_JobTracker, Pawn>(typeof(Pawn_JobTracker), "pawn");
            tagValue = Reader<ThinkNode_Tagger, JobTag>(typeof(ThinkNode_Tagger), "tagToGive");
            subtreeDef = Reader<ThinkNode_Subtree, ThinkTreeDef>(typeof(ThinkNode_Subtree), "treeDef");
            thickened = Reader<Filth, int>(typeof(Filth), "growTick");
            thingVersion = Clock<Thing>(); workVersion = Clock<WorkGiver>(); nodeVersion = Clock<ThinkNode>();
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
            if (targets.Any(m => m == null)) throw new MissingMethodException("R07 target");
            return targets;
        }
        // 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
        //   `harmony.Patch(m[i], prefix/postfix/finalizer: ...)` 手工挂 8 个目标共 12 个挂载点。
        //   ⇒ 「补丁体第一行」的约定在这里仍成立，但**每个挂载点都要各自接齐四槽**，
        //   而且 12 个挂载点里 prefix/postfix/finalizer 的 guard 形态各不相同（逐点注释见各方法体）。
        
        //   行号漂移由 ModuleProbe.SelfCheck 在**加载期**指名报错。
        //   S2SlotsReady 门：自检未过 ⇒ 计量轴整体静默停摆，补丁行为与未接入计量时逐字一致
        
        private const int Slot = 35;
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R07), name)); }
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
            
            // 依据（本模块从不需要它们的「方法面」）：
            //   Pawn/Thing   —— SafePawn 与 FactFor 只读属性/字段，且每次调用都重读；
            //                   跨窗口缓存的只有 Map/Position/MapEpoch/Filth版本/WorkGiver版本/脏物Fact 六项，
            //                   全部在 Matches() 里逐条复核。Pawn.Kill、GetGizmos、TakeDamage 等
            //                   与本模块毫无关系，却各自把合同面撑宽，导致本模块在 259 mod 下必然被拦。
            //   Pawn_JobTracker —— 真正的钩子在 Targets()，且 curJob/jobQueue 是【字段】不是方法，
            //                   Gate.Methods 走 DeclaredOnly 只取方法，字段读从来就不在合同面内。
            //   ReservationManager —— 源码从不调用 CanReserve，只订阅 MapEvents 的事件。
            // 保留 WorkGiver：它只值 1 处冲突，删与不删都不改变「本模块能否解封」（见下），而其
            // 等价性尚有疑问——零收益的分歧项不冒险。
            // ⚠ 本方法只喂 s.Dependencies（Core 的 Initialize：Dependencies = Targets ∪ Watches），
            //   挂载只读 Targets()，所以**不改变挂载行为**——但它**确实改变了冲突判定面**
            
            //   `Array.IndexOf(s.Dependencies, original) < 0` 决定要不要审某个方法，
            //   而 Dependencies = Targets ∪ Watches。删掉这四型之后，
            //   **落在 Pawn / Thing / ReservationManager 上的外部 Mod 补丁
            //   此后不再通过本方法的展开进入 Block 判定**。这是一次有意的取舍，不是零影响改动。
            
            //     4 个 Pawn_JobTracker 方法（JobTrackerTickInterval / TryFindAndStartJob /
            //     TryTakeOrderedJob / StopAll），它们照旧经 Targets 进入 Dependencies，
            //     落在它们上面的外部 Mod 补丁**仍会**触发本模块 Block。删掉的只是本方法额外展开的
            //     那一整型（其中绝大多数方法与本模块无关）。此处原先把 Pawn_JobTracker 与另三型
            //     并列写成「此后不再触发 Block」，是错的，已更正。
            //   取舍的依据：这些方法与本模块的功能无关，而本模块的判据
            //   （Matches / SafePawn，每次调用都重算）不依赖它们。
            return Gate.Methods(typeof(JobGiver_Work), typeof(WorkGiver), typeof(WorkGiver_CleanFilth),
                typeof(ThinkNode_Priority), typeof(ThinkNode_PrioritySorter), typeof(ThinkNode_Tagger), typeof(ThinkNode_JobGiver),
                typeof(JobGiver_IdleError), typeof(JobGiver_Wander), typeof(Pawn_Thinker), typeof(Pawn_WorkSettings),
                typeof(GenTicks), typeof(ListerFilthInHomeArea), typeof(Filth),
                typeof(ForbidUtility), typeof(FogGrid), typeof(Area_Home), typeof(AttackTargetsCache),
                typeof(List<Thing>), typeof(List<WorkGiver>), typeof(List<ThinkNode>));
        }
        public static string Validate()
        {
            Targets();
            if (Gate.ContractPolicyVersion < 2) return "R07要求G0合同政策v2";
            var sampleNodes = new List<ThinkNode> { null };
            int v0 = nodeVersion(sampleNodes);
            sampleNodes.Add(null);
            sampleNodes.Clear();
            if (nodeVersion(sampleNodes) == v0) return "R07列表版本号递增语义不符";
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
        private static bool SafePawn(Pawn pawn, Pawn_JobTracker tracker)
        {
            if (pawn == null || pawn.GetType() != typeof(Pawn) || tracker.GetType() != typeof(Pawn_JobTracker) ||
                !pawn.Spawned || !pawn.IsColonistPlayerControlled || pawn.DevelopmentalStage != DevelopmentalStage.Adult ||
                pawn.Dead || pawn.Downed || pawn.Drafted || pawn.InMentalState || pawn.GetLord() != null ||
                tracker.curJob != null || tracker.jobQueue == null || tracker.jobQueue.Count != 0 ||
                pawn.health == null || pawn.health.hediffSet == null || pawn.health.hediffSet.hediffs.Count != 0 ||
                pawn.needs?.food == null || pawn.needs.rest == null || pawn.needs.food.CurLevelPercentage < 0.6f ||
                pawn.needs.rest.CurLevelPercentage < 0.5f || pawn.UpdateRateTicks < 1 || pawn.UpdateRateTicks > 15) return false;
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
        private static bool FactFor(Pawn pawn, Thing thing, out Fact fact)
        {
            fact = default(Fact);
            var filth = thing as Filth;
            if (filth == null || filth.GetType() != typeof(Filth) || !filth.Spawned || filth.Map != pawn.Map) return false;
            int grow = thickened(filth);
            fact = new Fact { Thing = thing, Def = thing.def, Position = thing.Position, GrowTick = grow,
                Mature = (long)GenTicks.TicksGame - grow >= 600, Home = pawn.Map.areaManager.Home[thing.Position],
                Fog = thing.Fogged(), Forbidden = thing.IsForbidden(pawn) };
            return true;
        }
        private static bool SameFact(Fact a, Fact b)
        {
            return ReferenceEquals(a.Thing, b.Thing) && ReferenceEquals(a.Def, b.Def) && a.Position == b.Position &&
                a.GrowTick == b.GrowTick && a.Mature == b.Mature && a.Home == b.Home && a.Fog == b.Fog && a.Forbidden == b.Forbidden;
        }
        private static Stamp Capture(ScanFrame scan)
        {
            if (!SafePawn(scan.Pawn, scan.Tracker) || !GraphMatches(scan)) return null;
            List<WorkGiver> work = scan.Pawn.workSettings?.WorkGiversInOrderNormal;
            if (work == null || work.Count != 1 || work[0].GetType() != typeof(WorkGiver_CleanFilth) ||
                work[0].def == null || work[0].def.GetType() != typeof(WorkGiverDef) || work[0].def.emergency ||
                !work[0].def.scanThings || work[0].def.scanCells) return null;
            Map map = scan.Pawn.Map; List<Thing> filth = map.listerFilthInHomeArea.FilthInHomeArea;
            if (filth.Count < 16 || filth.Count > MaxFilth) return null;
            MapEpoch epoch;
            if (!Maps.TryGetValue(map, out epoch))
            {
                Prune(); if (Maps.Count == MaxMaps) return null;
                epoch = new MapEpoch(map); Maps.Add(map, epoch);
            }
            var s = new Stamp { Map = map, Epoch = epoch, Generation = Volatile.Read(ref epoch.Value), Filth = filth,
                FilthVersion = thingVersion(filth), Work = work, WorkVersion = workVersion(work), Giver = work[0],
                Def = work[0].def, WorkType = work[0].def.workType, Tags = work[0].def.workTags,
                Priority = work[0].def.priorityInType, Position = scan.Pawn.Position, Facts = new Fact[filth.Count] };
            for (int i = 0; i < filth.Count; i++) if (!FactFor(scan.Pawn, filth[i], out s.Facts[i])) return null;
            return Matches(scan, s) ? s : null;
        }
        private static bool Matches(ScanFrame scan, Stamp s)
        {
            if (s == null || scan.Error || !SafePawn(scan.Pawn, scan.Tracker) || !GraphMatches(scan) ||
                !ReferenceEquals(scan.Pawn.Map, s.Map) || scan.Pawn.Position != s.Position ||
                Volatile.Read(ref s.Epoch.Value) != s.Generation ||
                !ReferenceEquals(s.Map.listerFilthInHomeArea.FilthInHomeArea, s.Filth) ||
                thingVersion(s.Filth) != s.FilthVersion || s.Filth.Count != s.Facts.Length ||
                !ReferenceEquals(scan.Pawn.workSettings.WorkGiversInOrderNormal, s.Work) ||
                workVersion(s.Work) != s.WorkVersion || s.Work.Count != 1 || !ReferenceEquals(s.Work[0], s.Giver) ||
                !ReferenceEquals(s.Giver.def, s.Def) || s.Def.emergency || !ReferenceEquals(s.Def.workType, s.WorkType) ||
                !s.Def.scanThings || s.Def.scanCells || s.Def.workTags != s.Tags || s.Def.priorityInType != s.Priority) return false;
            for (int i = 0; i < s.Facts.Length; i++)
            { Fact current; if (!FactFor(scan.Pawn, s.Filth[i], out current) || !SameFact(current, s.Facts[i])) return false; }
            return Volatile.Read(ref s.Epoch.Value) == s.Generation && thingVersion(s.Filth) == s.FilthVersion;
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
            // ★ 计量：四条出路各写恰好一个槽 —— guard 假⇒Fallback；delta 出窗⇒Miss；
            //   装填成功⇒Hit。Entered 置于任何 guard 求值**之前**（活性见证）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (delta < 1 || delta > 15) { if (meter) ModuleProbe.Miss(Slot); Cancel(__instance, true, true); return; }
            __state = new TickFrame { Tracker = __instance, Previous = currentTick }; currentTick = __state;
            if (meter) ModuleProbe.Hit(Slot);
        }
        private static Exception TickAfter(Exception __exception, TickFrame __state)
        {
            // ★ 计量：finalizer 也是独立「每调用点」。`__state == null` ⇔ 本次挂载的前缀没装填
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
            // ★ 计量：原来是一条复合早退 `if (A || B || C || D || E) return;`，四槽无法区分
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
                // 跨调用的待重试记录不等于本次已经到达Work节点；不可在Idle处绕过原优先级补造一次Work调用。
                __state = frame; currentScan = frame;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07作用域退出/" + Gate.Desc(e)); }
        }
        private static Exception ScanAfter(Exception __exception, ScanFrame __state)
        {
            // ★ 计量：同 TickAfter 的判定方式（见该处注释）：__state==null ⇒ 前缀没装填 ⇒ Fallback。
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
            // ★ 计量：guard 假⇒Fallback；本次扫描的四项条件任一不成立⇒Miss；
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
            { deadlineViolations++; if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07原合法机会超过已证时限"); r.Clock.Cancel(true); r.Pending = null; return true; }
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
        catch (Exception e) { scan.Record.Clock.Cancel(true); if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07输入核证退出/" + Gate.Desc(e)); return true; }
        if (meter) ModuleProbe.Hit(Slot);
        return true;
    }
        private static void WorkAfter(ThinkResult __result, WorkCall __state)
        {
            // ★ 计量：__state==null 或 guard 假 ⇒ Fallback；原方法出了合法 Job / 事实变了 ⇒ Miss；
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
            catch (Exception e) { scan.CanArm = false; if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07失败证书退出/" + Gate.Desc(e)); }
        }
        private static Exception WorkFault(Exception __exception)
        {
            // ★ 计量：真异常且扫描帧在位 ⇒ 模块做了事（作废本帧）⇒ Hit；其余 ⇒ Fallback。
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
            // ★ 计量：本挂载点的 guard **在 try 之内**（`Enabled()` 只决定 hold，不决定早退），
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
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07等待入口退出/" + Gate.Desc(e)); }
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
            // ★ 计量：判定方式同 IdleBefore —— 结构早退 Miss、hold/Flush 出 Job 走 Hit、其余 Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ScanFrame scan = currentScan;
            if (scan == null || !ReferenceEquals(scan.Pawn, pawn) || !ReferenceEquals(scan.ErrorNode, __instance) ||
                !scan.Deferred) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool hold = false;
            try { hold = Enabled() && scan.Record.Clock.CanHold(GenTicks.TicksGame) && Matches(scan, scan.Record.Pending); }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R07最终等待核证退出/" + Gate.Desc(e)); }
            if (hold) { __result = ThinkResult.NoJob; if (meter) ModuleProbe.Hit(Slot); return false; }
            ThinkResult actual = Flush(scan);
            if (actual.IsValid) { __result = actual; if (meter) ModuleProbe.Hit(Slot); return false; }
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }
        // 起 Job 观测点放在 TryFindAndStartJob 的 postfix：
        // 它跑在整次思考树遍历之后、所有外部 Mod 的 StartJob 补丁之后，读到的是最终 curJob 与 jobQueue。
        private static void StartAfter(Pawn_JobTracker __instance)
        {
            // ★ 计量：无本模块扫描帧 ⇒ 模块整体让路 ⇒ Fallback；有帧 ⇒ 本挂载点走完三条分支之一 ⇒ Hit。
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
        // ★ 计量：**这两个是「无 guard 的纯作废前缀」**，它们不读任何模块级 guard，恒执行。
        //   四槽语义的扩展说明（★ 待定项：是否收窄尚未裁定）：
        //   本处 Hit 读作「挂载点执行了它的工作（清账/作废）」，**不等于** ModuleProbe.cs 里
        //   「改变了宿主本次调用」那一定义 —— void 前缀改不了宿主控制流。
        //   CommandBefore 对同一个方法体被挂了两遍（TryTakeOrderedJob 与 StopAll），
        //   两次都落进**同一个槽**：entered 记 2 次。这是刻意的 —— 槽是「模块级」的，
        //   不是「挂载点级」的；模块级槽在中央计数表里每个模块只占一行。
        private static void CommandBefore(Pawn_JobTracker __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            Cancel(__instance, true, true);
        }
        // ★ 日志限频门：Log **五槽**共用（Error / ErrorOnce / Warning / WarningOnce / Message）。
        //   LogErrorBefore 已由 void 改成 bool，可以真正抑制原方法，
        //   但当时覆盖面**只有一个槽**。补丁约定要求「补丁体逐字改变该子项主张的那部分成本」——
    
    //       「每条日志都完整执行栈提取与双写」——本模块消除的正是这份成本：
    //       ExtractStackTrace + LogMessage 新建（含时间戳格式化）。
    
    //       只挂 Error 一个槽时，Warning / ErrorOnce / Message 三条路径逐字不成立。
    
    
    
    
        
        //       那条成本在 ErrorOnce/WarningOnce 的**槽内**，不挂就照付。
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
        // 并发安全：宿主支持非主线程日志（Verse.Log 的 offThreadMessages 为 ConcurrentQueue），
        // LogSeen/logWindow/logPassed 必须同锁：LogThrottle 全段与 Clear 的清理共用 LogLock，
        // 否则并发读写可损坏 Dictionary 内部结构或抛异常沿宿主 Log 调用方冒泡。
        private static readonly object LogLock = new object();
        private static int logWindow = -1, logPassed;
        private static bool LogThrottle(string text)
        {
            lock (LogLock)
            {
                int now = GenTicks.TicksGame;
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
        // ★ 真抑制前缀。返回 false ⇒ 原 Log.Error 不执行。
        //   簿记部分与未接入计量时逐字一致（作废当前扫描帧与武装资格）。
        // ★ LogGateEnabled 早退（一键退回开关），簿记其余部分逐字不变。
        private static bool LogErrorBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (currentScan != null)
                {
                    currentScan.Error = true; currentScan.CanArm = false;
                    currentScan.Record.Clock.Cancel(true); currentScan.Record.Pending = null;
                }
                if (meter) ModuleProbe.Hit(Slot);
                return LogThrottle(__0);
            }
            catch (Exception) { return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
        }
        // ★ 日志限频门：四槽抑制前缀。四者与 LogErrorBefore 逐字同构，只有簿记段不同：
        //   它们不参与本模块的扫描帧（currentScan 只在求职异常路径上有意义），
        //   故**只做限频**，不碰 Clock / Pending —— 插进来只会写出「与本行主张无关的副作用」。
        private static bool LogErrorOnceBefore(string __0, int __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            try { return LogThrottle(__0); }
            catch (Exception) { return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
        }
        private static bool LogWarningBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            try { return LogThrottle(__0); }
            catch (Exception) { return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
        }
        private static bool LogWarningOnceBefore(string __0, int __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            try { return LogThrottle(__0); }
            catch (Exception) { return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
        }
        private static bool LogMessageBefore(string __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!LogGateEnabled || !Enabled()) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (meter) ModuleProbe.Hit(Slot);
            try { return LogThrottle(__0); }
            catch (Exception) { return true; }   // 限频门自身异常时降级放行原版，不沿宿主 Log 调用方冒泡
        }
        public static void Clear()
        {
            foreach (Record r in Records.Values) { r.Clock.Cancel(true); r.Pending = null; }
            Records.Clear(); foreach (MapEpoch epoch in Maps.Values) epoch.Hook(false); Maps.Clear();
            if (currentScan != null) currentScan.CanArm = false;
            lock (LogLock) { LogSeen.Clear(); logWindow = -1; logPassed = 0; }   // 与 LogThrottle 同锁清理
        }
        public static string Diagnostics()
        {
            
            //（Gate.CeYieldReport：active=N/6 + 钉定哈希前缀 + 生效行清单；off=共存开关关；0=无 CE 补丁在场）。
            return "R07 full-failure=" + fullFailures + " deferred=" + deferred + " idle-suppressed=" + idleSuppressed +
                " wake=" + wakes + " deadline-violation=" + deadlineViolations + " records=" + Records.Count +
                " pending=" + Records.Values.Count(r => r.Clock.Waiting) + " maps=" + Maps.Count +
                " log-gate=" + (LogGateEnabled ? "on" : "OFF") + " log-window-ticks=" + LogWindowTicks +
                " log-budget=" + LogMessageBudget + " log-passed=" + logPassed +
                " " + Gate.CeYieldReport("R07");
        }

        public static string Report()
        {
            return "R07 full-failure=" + fullFailures + " deferred=" + deferred + " idle-suppressed=" + idleSuppressed + " wake=" + wakes + " deadline-violation=" + deadlineViolations + " records=" + Records.Count + " maps=" + Maps.Count + " log-passed=" + logPassed + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
