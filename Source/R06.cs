using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Verse;

namespace RimLean
{
    [LeanModule("R06", "原时点完整资源增量", 2), HarmonyPatch]
    public static class R06
    {
        public static ModuleState State;
        public const string ContractId = "R06.A0.validated-contributions.v1";
        public const string ContractDescription = "改什么：右上角的物资统计原本每次都把全地图的储组、格子和物件从头数一遍；本模块在原版数完第一次后留下账本，之后每一轮只把账本逐条复核一遍、只改动有出入的项，不再重复原版那遍全扫。\n好处：储区越多、物件越多，省下的重复扫描越多；原版每 204 游戏刻一次的全量统计仍然照跑。\n代价：内存随储区规模增长（每张地图最多 256 个储组、32768 个储格、65536 次物件出现、4096 个相关定义，最多 8 张地图）；每轮仍要逐条复核，复核量与原版全扫同一量级，省掉的只是原版那一遍。\n安全：结果与原版逐项一致；储组、格子、定义或物资明细表有对不上时，这一次直接走原版全扫并重建账本；拾起放下单件物资的重数请求仍由原版发起。默认关闭。";
        public const int MaxMaps = 8, MaxGroups = 256, MaxCells = 32768, MaxOccurrences = 65536, MaxDefs = 4096;
        private static readonly ConditionalWeakTable<ResourceCounter, Cache> Caches = new ConditionalWeakTable<ResourceCounter, Cache>();
        private static readonly List<WeakReference> Live = new List<WeakReference>();
        private static MethodInfo update, tick, reset, shouldCountMethod, checkUpdate;
        private static MethodInfo registerInCell, deregisterInCell, notifyAddedCell, notifyLostCell;
        private static Func<ResourceCounter, Map> counterMap;
        private static Func<ResourceCounter, Dictionary<ThingDef, int>> amounts;
        private static Func<List<ThingDef>> resources;
        private static Func<ThingGrid, List<Thing>[]> gridLists;
        private static Func<Building_Storage, List<IntVec3>> storageCells;
        private static Func<MinifiedThing, ThingOwner> miniContainer;
        private static Func<ThingOwner<Thing>, List<Thing>> ownerList;
        private static Func<Thing, sbyte> mapState;
        private static Func<Dictionary<ThingDef, int>, int> dictionaryVersion;
        private static Action<Dictionary<ThingDef, int>, int> setDictionaryVersion;
        private static Action<ResourceCounter> resetCounts;
        private static Func<ResourceCounter, Thing, bool> shouldCount;
        [ThreadStatic] private static int maintenanceDepth, updateDepth, bypassDepth;

        private sealed class RefComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefComparer<T> Instance = new RefComparer<T>();
            public bool Equals(T x, T y) { return ReferenceEquals(x, y); }
            public int GetHashCode(T x) { return RuntimeHelpers.GetHashCode(x); }
        }
        private static class ListClock<T>
        {
            public static readonly Func<List<T>, int> Read = Reader<List<T>, int>(VersionField(typeof(List<T>)));
        }
        private sealed class DefStamp
        {
            public ThingDef Def;
            public Type ThingClass;
            public ThingCategory Category;
            public ResourceCountPriority Priority;
            public bool HasCategories, Storable, Counted;
            public int Hash;
            public bool Matches()
            {
                return ReferenceEquals(ThingClass, Def.thingClass) && Category == Def.category &&
                    Priority == Def.resourceReadoutPriority && Hash == Def.defNameHash &&
                    HasCategories == (Def.thingCategories != null && Def.thingCategories.Count != 0);
            }
        }
        private sealed class GroupStamp
        {
            public SlotGroup Group;
            public ISlotGroupParent Parent;
            public List<IntVec3> Cells;
            public int Version, Count;
        }
        private sealed class CellStamp
        {
            public int Index, Version, Count;
            public List<Thing> Things;
        }
        private sealed class Entry
        {
            public Thing Outer, Inner;
            public DefStamp OuterDef, InnerDef;
            public ThingOwner Container;
            public List<Thing> InnerList;
            public int InnerVersion, InnerCount;
            public int Multiplicity, ResourceIndex = -1, Amount, NextAmount;
            public bool Included, NextIncluded;
        }
        private sealed class Snapshot
        {
            public List<SlotGroup> Groups;
            public int GroupsVersion, GroupsCount;
            public List<ThingDef> Resources;
            public int ResourcesVersion;
            public List<Thing>[] Grid;
            public ThingGrid ThingGrid;
            public HaulDestinationManager Destinations;
            public int SizeX, SizeZ, GridCellCount;
            public Dictionary<ThingDef, int> Dictionary;
            public int PublishedVersion;
            public ThingDef[] Keys;
            public int[] Totals, Working;
            public int CountedOccurrences;
            public readonly List<DefStamp> Defs = new List<DefStamp>();
            public readonly List<GroupStamp> GroupStamps = new List<GroupStamp>();
            public readonly List<CellStamp> Cells = new List<CellStamp>();
            public readonly List<Entry> Entries = new List<Entry>();
        }
        private sealed class Cache
        {
            public ResourceCounter Counter;
            public Map Map;
            public Snapshot Snapshot;
            public bool Busy, Closing;
            public long Original, Incremental, Maintenance, Rebuilt, Changed, Validated, Rejected;
            
            
            public long Events, CellMoves, Dirtied;
            public string Reason = "冷启动";
        }
        private struct CallState
        {
            public bool Tick, Update, Optimized, Check;
            public long Mark;
            public Cache Cache;
        }

        // 计量槽位常量。Slot = manifest 行号 34（由 Manifest[] 顺序实数得出，非抄）。
        //   挂载形态与「为什么插桩点只能在这 7 个自有钩子体里」见 `Install` 处注释。
        //   ⚠ 本模块类内无同名 `Slot` 成员（`CallState` 里的字段叫 `Tick/Update/...`）⇒ 无需改名避让。
        private const int Slot = 34;

        
        // 事件口位于 ThingGrid/SlotGroup 侧，拿不到 ResourceCounter，故用 [ThreadStatic] 暂存「本事件涉及的格」，
        // 由主线程的资源计量入口消费。事件与计量同在主线程，故无需加锁。
        [ThreadStatic] private static IntVec3 pendingCell;
        [ThreadStatic] private static bool pendingValid;
        private static long groupMoves;
        private static readonly ConditionalWeakTable<ResourceCounter, HashSet<IntVec3>> PendingCells =
            new ConditionalWeakTable<ResourceCounter, HashSet<IntVec3>>();

        // 主线程递增计数：CheckUpdateResource 的前缀记下当前值，后置比对差额即知原版
        // 是否在本次调用内真的触发了全量重数（该判定只读、不额外调 ShouldCount）。
        private static long updateMarks;

        public static void Bind(ModuleState state) { State = state; }
        private static FieldInfo Field(Type type, string name)
        { return AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name); }
        private static FieldInfo VersionField(Type type)
        {
            FieldInfo field = AccessTools.Field(type, "_version") ?? AccessTools.Field(type, "version");
            if (field == null || (field.FieldType != typeof(int) && field.FieldType != typeof(uint)))
                throw new MissingFieldException(type.FullName, "32-bit version");
            return field;
        }
        private static Func<T, V> Reader<T, V>(FieldInfo field)
        {
            var method = new DynamicMethod("R06Read" + field.Name, typeof(V), new[] { typeof(T) }, typeof(R06).Module, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field); il.Emit(OpCodes.Ret);
            return (Func<T, V>)method.CreateDelegate(typeof(Func<T, V>));
        }
        private static Action<T, V> Writer<T, V>(FieldInfo field)
        {
            var method = new DynamicMethod("R06Write" + field.Name, typeof(void), new[] { typeof(T), typeof(V) }, typeof(R06).Module, true);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, field); il.Emit(OpCodes.Ret);
            return (Action<T, V>)method.CreateDelegate(typeof(Action<T, V>));
        }
        private static void Resolve()
        {
            if (update != null) return;
            counterMap = Reader<ResourceCounter, Map>(Field(typeof(ResourceCounter), "map"));
            amounts = Reader<ResourceCounter, Dictionary<ThingDef, int>>(Field(typeof(ResourceCounter), "countedAmounts"));
            var resourceField = Field(typeof(ResourceCounter), "resources");
            var resourceRead = new DynamicMethod("R06Resources", typeof(List<ThingDef>), Type.EmptyTypes, typeof(R06).Module, true);
            var il = resourceRead.GetILGenerator(); il.Emit(OpCodes.Ldsfld, resourceField); il.Emit(OpCodes.Ret);
            resources = (Func<List<ThingDef>>)resourceRead.CreateDelegate(typeof(Func<List<ThingDef>>));
            gridLists = Reader<ThingGrid, List<Thing>[]>(Field(typeof(ThingGrid), "thingGrid"));
            storageCells = Reader<Building_Storage, List<IntVec3>>(Field(typeof(Building_Storage), "cachedOccupiedCells"));
            miniContainer = Reader<MinifiedThing, ThingOwner>(Field(typeof(MinifiedThing), "innerContainer"));
            ownerList = Reader<ThingOwner<Thing>, List<Thing>>(Field(typeof(ThingOwner<Thing>), "innerList"));
            mapState = Reader<Thing, sbyte>(Field(typeof(Thing), "mapIndexOrState"));
            dictionaryVersion = Reader<Dictionary<ThingDef, int>, int>(VersionField(typeof(Dictionary<ThingDef, int>)));
            setDictionaryVersion = Writer<Dictionary<ThingDef, int>, int>(VersionField(typeof(Dictionary<ThingDef, int>)));
            reset = AccessTools.Method(typeof(ResourceCounter), "ResetResourceCounts", Type.EmptyTypes);
            shouldCountMethod = AccessTools.Method(typeof(ResourceCounter), "ShouldCount", new[] { typeof(Thing) });
            resetCounts = (Action<ResourceCounter>)Delegate.CreateDelegate(typeof(Action<ResourceCounter>), reset);
            shouldCount = (Func<ResourceCounter, Thing, bool>)Delegate.CreateDelegate(typeof(Func<ResourceCounter, Thing, bool>), shouldCountMethod);
            tick = AccessTools.Method(typeof(ResourceCounter), "ResourceCounterTick", Type.EmptyTypes);
            update = AccessTools.Method(typeof(ResourceCounter), "UpdateResourceCounts", Type.EmptyTypes);
            
            // CheckUpdateResource 是「原版要不要重数」的触发器而非变化判定点，且在
            // Assembly-CSharp 内调用者为 0（唯一调用者 ThingOwner.TryTransferToContainer 在
            // 别的程序集），拿它当发现口会自饿死——已弃用（保留挂载点仅作对照计量）。
        // 保留挂载点仅作对照计量，所以仍要解析出来：Targets/Install/Validate 都用这个字段，
        // 它不进依赖面的话这条面会在审计里凭空消失。
        checkUpdate = AccessTools.Method(typeof(ResourceCounter), "CheckUpdateResource", new[] { typeof(Thing) });
            registerInCell = AccessTools.Method(typeof(ThingGrid), "RegisterInCell", new[] { typeof(Thing), typeof(IntVec3) });
            deregisterInCell = AccessTools.Method(typeof(ThingGrid), "DeregisterInCell", new[] { typeof(Thing), typeof(IntVec3) });
            // 储组格成员变化：格↔储组映射变了，快照里的格清单随之失效。
            notifyAddedCell = AccessTools.Method(typeof(SlotGroup), "Notify_AddedCell", new[] { typeof(IntVec3) });
            notifyLostCell = AccessTools.Method(typeof(SlotGroup), "Notify_LostCell", new[] { typeof(IntVec3) });
            if (tick == null || update == null) throw new MissingMethodException("ResourceCounter targets");
            if (checkUpdate == null) throw new MissingMethodException("ResourceCounter 触发口签名缺失");
            if (registerInCell == null || deregisterInCell == null)
                throw new MissingMethodException("ThingGrid 格内物变化口签名缺失");
            if (notifyAddedCell == null || notifyLostCell == null)
                throw new MissingMethodException("SlotGroup 格成员变化口签名缺失");
        }
        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { update, tick, checkUpdate,
                registerInCell, deregisterInCell, notifyAddedCell, notifyLostCell };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(AccessTools.Method(typeof(R06), name)); }
        
        // CheckUpdateResource 的参数面是 (Thing)，与另两点的 (void) 不同：类处理器无法把带 Thing 参数的前缀
        // 绑到无该参数的目标上，故拆成两组补丁分别挂。
        public static void Install(Harmony harmony)
        {
            // 计量槽位说明。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 5 个目标共 10 个挂载点（`update` 与 `tick` 共用同一组
            //   UpdatePrefix/UpdatePostfix/Finalizer，故实际挂载点方法体是 7 个）
            
            //   （本模块走 Install 手工挂载，`CreateClassProcessor(...).Patch()` 永不执行，类级 `[HarmonyPatch]` 是死特性）。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            Resolve();
            harmony.Patch(update, prefix: Patch(nameof(UpdatePrefix)), postfix: Patch(nameof(UpdatePostfix)),
                finalizer: Patch(nameof(Finalizer)));
            harmony.Patch(tick, prefix: Patch(nameof(UpdatePrefix)), postfix: Patch(nameof(UpdatePostfix)),
                finalizer: Patch(nameof(Finalizer)));
            harmony.Patch(checkUpdate, prefix: Patch(nameof(CheckPrefix)), postfix: Patch(nameof(CheckPostfix)));
            
            harmony.Patch(registerInCell, prefix: Patch(nameof(EventRegisterInCell)));
            harmony.Patch(deregisterInCell, prefix: Patch(nameof(EventDeregisterInCell)));
            harmony.Patch(notifyAddedCell, prefix: Patch(nameof(EventCellGained)));
            harmony.Patch(notifyLostCell, prefix: Patch(nameof(EventCellLost)));
        }
        public static MethodBase[] Watches()
        {
            Resolve();
            var result = new List<MethodBase>(Gate.Methods(typeof(ResourceCounter),
                typeof(ThingCompUtility), typeof(RottableUtility),
                typeof(CellIndices), typeof(CellIndicesUtility), typeof(GenGrid),
                typeof(NativeBitArray), typeof(NativeBitArray.ReadOnly), typeof(UnsafeBitArray),
                typeof(Dictionary<ThingDef, int>), typeof(List<Thing>), typeof(List<SlotGroup>),
                typeof(List<IntVec3>), typeof(List<ThingDef>), typeof(EqualityComparer<ThingDef>)));
            AddNamed(result, typeof(SlotGroup), "get_HeldThings", "get_CellsList", "get_Map");
            AddNamed(result, typeof(HaulDestinationManager), "get_AllGroupsListForReading");
            AddNamed(result, typeof(Zone_Stockpile), "AllSlotCellsList");
            AddNamed(result, typeof(Zone), "get_Map");
            AddNamed(result, typeof(Building_Storage), "AllSlotCellsList", "AllSlotCells");
            AddNamed(result, typeof(ThingGrid), "ThingsListAt");
            AddNamed(result, typeof(Thing), "get_Spawned", "get_SpawnedOrAnyParentSpawned", "get_SpawnedParentOrMe",
                "get_Map", "get_MapHeld", "get_Position", "get_PositionHeld", "get_ParentHolder");
            AddNamed(result, typeof(ThingWithComps), "GetComp");
            AddNamed(result, typeof(CompRottable), "get_RotProgress", "get_PropsRot", "get_Stage");
            AddNamed(result, typeof(CompProperties_Rottable), "get_TicksToRotStart", "get_TicksToDessicated");
            AddNamed(result, typeof(MinifiedThing), "get_InnerThing");
            AddNamed(result, typeof(MinifyUtility), "GetInnerIfMinified");
            AddNamed(result, typeof(ThingOwner<Thing>), "get_Count", "GetAt");
            AddNamed(result, typeof(ThingOwner), "get_Owner", "get_Item");
            AddNamed(result, typeof(ThingOwnerUtility), "SpawnedParentOrMe", "GetRootPosition", "GetRootMap");
            AddNamed(result, typeof(ThingDef), "get_CountAsResource", "EverStorable");
            AddNamed(result, typeof(Def), "GetHashCode", "Equals");
            AddNamed(result, typeof(FogGrid), "IsFogged");
            AddNamed(result, typeof(GridsUtility), "Fogged");
            AddNamed(result, typeof(Find), "get_Maps");
            AddNamed(result, typeof(Current), "get_Game");
            result.AddRange(Gate.Methods(EqualityComparer<ThingDef>.Default.GetType()));
            result.Add(AccessTools.Method(typeof(ThingWithComps), "GetComp").MakeGenericMethod(typeof(CompRottable)));
            foreach (MethodInfo m in typeof(ThingCompUtility).GetMethods(AccessTools.all))
                if (m.Name == "TryGetComp" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1)
                    result.Add(m.MakeGenericMethod(typeof(CompRottable)));
            MethodInfo held = AccessTools.PropertyGetter(typeof(SlotGroup), "HeldThings");
            var iterator = (IteratorStateMachineAttribute)Attribute.GetCustomAttribute(held, typeof(IteratorStateMachineAttribute));
            if (iterator == null) throw new MissingMethodException("SlotGroup.HeldThings执行体缺失");
            result.AddRange(Gate.Methods(iterator.StateMachineType));
            return result.Distinct().ToArray();
        }
        private static void AddNamed(List<MethodBase> result, Type type, params string[] names)
        {
            MethodInfo[] methods = type.GetMethods(AccessTools.all);
            foreach (string name in names)
            {
                MethodInfo[] found = methods.Where(m => m.Name == name).ToArray();
                if (found.Length == 0) throw new MissingMethodException(type.FullName, name);
                result.AddRange(found);
            }
        }
        public static string Validate()
        {
            if (Gate.HostGeneration == HostGen.V17) return "R06已退役：真宿主实测 WaylithClr 下 Dictionary.Clear（空表与非空）均不递增 _version（delta=0），版本检测前提不成立，正式退役不挂载";
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R06要求G0合同政策v2";
            if (checkUpdate == null || checkUpdate.ReturnType != typeof(void)) return "R06触发口签名未认证";
            var d = new Dictionary<ThingDef, int>();
            int v = dictionaryVersion(d); d.Clear();
            if (dictionaryVersion(d) != unchecked(v + 1)) return "R06空表Clear版本行为不符";
            var clock = Reader<Dictionary<int, int>, int>(VersionField(typeof(Dictionary<int, int>)));
            var test = new Dictionary<int, int>(); test.Add(1, 2); int before = clock(test);
            test[1] = 3;
            if (clock(test) != unchecked(before + 1)) return "R06字典覆盖版本行为不符";
            return null;
        }
        private static bool Enabled() { return Gate.CanUse(State) && bypassDepth == 0; }
        private static void Invalidate(Cache c, string reason)
        { if (c != null) { c.Snapshot = null; c.Reason = reason; c.Rejected++; } }
        private static void Fault(Cache c, string reason)
        { Invalidate(c, reason); Gate.Block(State, "R06：" + reason); }
        private static Cache Get(ResourceCounter counter)
        {
            Cache c;
            if (Caches.TryGetValue(counter, out c)) return c;
            Live.RemoveAll(w => !w.IsAlive);
            if (Live.Count >= MaxMaps) return null;
            Map map = counterMap(counter);
            if (map == null || Find.Maps == null || !Find.Maps.Contains(map)) return null;
            c = new Cache { Counter = counter, Map = map };
            Caches.Add(counter, c); Live.Add(new WeakReference(c)); return c;
        }
        private static bool PlainList<T>(List<T> list)
        { return list != null && list.GetType() == typeof(List<T>); }
        private static bool DirectOnMap(Thing thing, Map map)
        {
            int index = mapState(thing);
            return index >= 0 && Find.Maps != null && index < Find.Maps.Count && ReferenceEquals(Find.Maps[index], map);
        }
        private static List<IntVec3> ClosedCells(ISlotGroupParent parent, Map map)
        {
            if (parent == null) return null;
            if (parent.GetType() == typeof(Zone_Stockpile))
            {
                var zone = (Zone_Stockpile)parent;
                return zone.zoneManager != null && ReferenceEquals(zone.zoneManager.map, map) ? zone.cells : null;
            }
            if (parent.GetType() == typeof(Building_Storage) && DirectOnMap((Thing)parent, map))
                return storageCells((Building_Storage)parent);
            return null;
        }
        private static DefStamp AddDef(Snapshot s, Dictionary<ThingDef, DefStamp> lookup, ThingDef def)
        {
            if (def == null || def.GetType() != typeof(ThingDef)) return null;
            DefStamp found;
            if (lookup.TryGetValue(def, out found)) return found;
            if (s.Defs.Count == MaxDefs) return null;
            found = new DefStamp { Def = def, ThingClass = def.thingClass, Category = def.category,
                Priority = def.resourceReadoutPriority, Hash = def.defNameHash,
                HasCategories = def.thingCategories != null && def.thingCategories.Count != 0,
                Counted = def.CountAsResource, Storable = def.EverStorable(false) };
            s.Defs.Add(found); lookup.Add(def, found); return found;
        }
        private static bool BuildInner(Entry e)
        {
            var mini = e.Outer as MinifiedThing;
            if (mini == null) { e.Inner = e.Outer; return true; }
            if (mini.GetType() != typeof(MinifiedThing)) return false;
            ThingOwner container = miniContainer(mini);
            if (container == null || container.GetType() != typeof(ThingOwner<Thing>)) return false;
            List<Thing> list = ownerList((ThingOwner<Thing>)container);
            if (!PlainList(list) || list.Count == 0 || list.Count > MaxOccurrences) return false;
            e.Container = container; e.InnerList = list; e.InnerVersion = ListClock<Thing>.Read(list);
            e.InnerCount = list.Count; e.Inner = list[0]; return e.Inner != null;
        }
        private static bool InnerMatches(Entry e)
        {
            if (e.Container == null) return ReferenceEquals(e.Outer, e.Inner);
            var mini = (MinifiedThing)e.Outer;
            return ReferenceEquals(miniContainer(mini), e.Container) &&
                ReferenceEquals(ownerList((ThingOwner<Thing>)e.Container), e.InnerList) &&
                e.InnerList.Count == e.InnerCount && ListClock<Thing>.Read(e.InnerList) == e.InnerVersion &&
                ReferenceEquals(e.InnerList[0], e.Inner);
        }
        private static bool Sample(Cache c, Entry e, out int amount, out bool included)
        {
            amount = 0; included = false;
            if (!ReferenceEquals(e.Outer.def, e.OuterDef.Def)) return false;
            if (!e.OuterDef.Storable) return true;
            if (!InnerMatches(e) || !ReferenceEquals(e.Inner.def, e.InnerDef.Def)) return false;
            if (!e.InnerDef.Counted) return true;
            if (e.Container != null || e.ResourceIndex < 0 || e.Inner.GetType().Assembly != typeof(Thing).Assembly ||
                !DirectOnMap(e.Inner, c.Map)) return false;
            included = shouldCount(c.Counter, e.Inner);
            amount = included ? unchecked(e.Inner.stackCount * e.Multiplicity) : 0;
            return true;
        }
        private static bool DictionaryMatches(Snapshot s)
        {
            if (dictionaryVersion(s.Dictionary) != s.PublishedVersion || s.Dictionary.Count != s.Keys.Length ||
                !ReferenceEquals(s.Dictionary.Comparer, EqualityComparer<ThingDef>.Default)) return false;
            int i = 0;
            foreach (var pair in s.Dictionary)
            {
                if (i == s.Keys.Length || !ReferenceEquals(pair.Key, s.Keys[i]) || pair.Value != s.Totals[i]) return false;
                i++;
            }
            return i == s.Keys.Length;
        }
        private static bool StructureMatches(Cache c, Snapshot s)
        {
            if (!ReferenceEquals(counterMap(c.Counter), c.Map) || Find.Maps == null || !Find.Maps.Contains(c.Map) ||
                !ReferenceEquals(amounts(c.Counter), s.Dictionary) ||
                !ReferenceEquals(c.Map.haulDestinationManager, s.Destinations) ||
                !ReferenceEquals(c.Map.thingGrid, s.ThingGrid) ||
                c.Map.Size.x != s.SizeX || c.Map.Size.z != s.SizeZ || c.Map.cellIndices.NumGridCells != s.GridCellCount ||
                !ReferenceEquals(gridLists(s.ThingGrid), s.Grid) ||
                !ReferenceEquals(resources(), s.Resources) || ListClock<ThingDef>.Read(s.Resources) != s.ResourcesVersion ||
                s.Resources.Count != s.Keys.Length || !ReferenceEquals(s.Destinations.AllGroupsListForReading, s.Groups) ||
                ListClock<SlotGroup>.Read(s.Groups) != s.GroupsVersion || s.Groups.Count != s.GroupsCount) return false;
            foreach (DefStamp def in s.Defs) if (!def.Matches()) return false;
            foreach (GroupStamp group in s.GroupStamps)
                if (!ReferenceEquals(group.Group.parent, group.Parent) ||
                    !ReferenceEquals(ClosedCells(group.Parent, c.Map), group.Cells) || group.Cells.Count != group.Count ||
                    ListClock<IntVec3>.Read(group.Cells) != group.Version) return false;
            foreach (CellStamp cell in s.Cells)
                if (!ReferenceEquals(s.Grid[cell.Index], cell.Things) || cell.Things.Count != cell.Count ||
                    ListClock<Thing>.Read(cell.Things) != cell.Version) return false;
            return true;
        }
        private static Snapshot Build(Cache c)
        {
            var defs = resources(); var groups = c.Map.haulDestinationManager.AllGroupsListForReading;
            if (!PlainList(defs) || !PlainList(groups) || defs.Count > MaxDefs || groups.Count > MaxGroups) return null;
            var s = new Snapshot { Dictionary = amounts(c.Counter), Resources = defs, ResourcesVersion = ListClock<ThingDef>.Read(defs),
                Keys = defs.ToArray(), Totals = new int[defs.Count], Working = new int[defs.Count],
                Groups = groups, GroupsVersion = ListClock<SlotGroup>.Read(groups), GroupsCount = groups.Count,
                Destinations = c.Map.haulDestinationManager, ThingGrid = c.Map.thingGrid,
                Grid = gridLists(c.Map.thingGrid), SizeX = c.Map.Size.x, SizeZ = c.Map.Size.z,
                GridCellCount = c.Map.cellIndices.NumGridCells };
            if (s.Grid == null || s.Grid.Length != s.GridCellCount || s.SizeX <= 0 || s.SizeZ <= 0 ||
                (long)s.SizeX * s.SizeZ != s.GridCellCount) return null;
            var defLookup = new Dictionary<ThingDef, DefStamp>(RefComparer<ThingDef>.Instance);
            var indices = new Dictionary<ThingDef, int>(RefComparer<ThingDef>.Instance);
            var things = new Dictionary<Thing, Entry>(RefComparer<Thing>.Instance);
            for (int i = 0; i < s.Keys.Length; i++)
            {
                if (AddDef(s, defLookup, s.Keys[i]) == null || indices.ContainsKey(s.Keys[i])) return null;
                indices.Add(s.Keys[i], i);
            }
            int occurrences = 0;
            foreach (SlotGroup group in groups)
            {
                if (group == null || group.GetType() != typeof(SlotGroup)) return null;
                var cells = ClosedCells(group.parent, c.Map);
                if (!PlainList(cells) || cells.Count > MaxCells - s.Cells.Count) return null;
                s.GroupStamps.Add(new GroupStamp { Group = group, Parent = group.parent,
                    Cells = cells, Count = cells.Count, Version = ListClock<IntVec3>.Read(cells) });
                foreach (IntVec3 cell in cells)
                {
                    if (cell.x < 0 || cell.z < 0 || cell.x >= s.SizeX || cell.z >= s.SizeZ) return null;
                    int index = c.Map.cellIndices.CellToIndex(cell); List<Thing> list = s.Grid[index];
                    if (!PlainList(list) || list.Count > MaxOccurrences - occurrences) return null;
                    occurrences += list.Count;
                    s.Cells.Add(new CellStamp { Index = index, Things = list, Count = list.Count, Version = ListClock<Thing>.Read(list) });
                    foreach (Thing thing in list)
                    {
                        if (thing == null) return null;
                        Entry e;
                        if (things.TryGetValue(thing, out e)) { e.Multiplicity++; continue; }
                        DefStamp outer = AddDef(s, defLookup, thing.def);
                        if (outer == null) return null;
                        e = new Entry { Outer = thing, OuterDef = outer, Multiplicity = 1 };
                        if (outer.Storable)
                        {
                            if (thing.GetType().Assembly != typeof(Thing).Assembly || !BuildInner(e)) return null;
                            e.InnerDef = AddDef(s, defLookup, e.Inner.def);
                            if (e.InnerDef == null) return null;
                            int resourceIndex;
                            e.ResourceIndex = indices.TryGetValue(e.Inner.def, out resourceIndex) ? resourceIndex : -1;
                        }
                        things.Add(thing, e); s.Entries.Add(e);
                    }
                }
            }
            foreach (Entry e in s.Entries)
            {
                int value; bool included;
                if (!Sample(c, e, out value, out included)) return null;
                e.Amount = value; e.Included = included;
                if (included) { s.Totals[e.ResourceIndex] = AddDelta(s.Totals[e.ResourceIndex], 0, value); s.CountedOccurrences += e.Multiplicity; }
            }
            s.PublishedVersion = dictionaryVersion(s.Dictionary);
            if (!StructureMatches(c, s) || !DictionaryMatches(s)) return null;
            return s;
        }
        public static int AddDelta(int total, int previous, int current)
        { return unchecked(total - previous + current); }
        public static int OriginalVersionAfter(int before, int keys, int countedOccurrences)
        { return unchecked(before + 1 + keys + countedOccurrences); }
        private static bool TryIncrement(Cache c)
        {
            Snapshot s = c.Snapshot;
            if (s == null) return false;
            int revision = Gate.ContractRevision;
            try
            {
                if (!StructureMatches(c, s)) { Invalidate(c, "储组/格列表/Def输入变化"); return false; }
                if (!DictionaryMatches(s)) { Invalidate(c, "公开字典非受控写入或键序变化"); return false; }
                Array.Copy(s.Totals, s.Working, s.Totals.Length);
                int writes = 0, changed = 0;
                foreach (Entry e in s.Entries)
                {
                    int value; bool included;
                    if (!Sample(c, e, out value, out included)) { Invalidate(c, "未知物件/内物/父链输入"); return false; }
                    e.NextAmount = value; e.NextIncluded = included;
                    if (included) writes += e.Multiplicity;
                    if (value != e.Amount || included != e.Included)
                    {
                        if (e.ResourceIndex < 0) { Invalidate(c, "资源键未认证"); return false; }
                        s.Working[e.ResourceIndex] = AddDelta(s.Working[e.ResourceIndex], e.Amount, value); changed++;
                    }
                }
                if (!Enabled() || Gate.ContractRevision != revision || c.Closing ||
                    !StructureMatches(c, s) || !DictionaryMatches(s)) { Invalidate(c, "发布前合同变化"); return false; }
                c.Validated += s.Entries.Count; c.Changed += changed;
                int originalVersion = OriginalVersionAfter(s.PublishedVersion, s.Keys.Length, writes);
                Publish(c, s, originalVersion);
                foreach (Entry e in s.Entries) { e.Amount = e.NextAmount; e.Included = e.NextIncluded; }
                int[] old = s.Totals; s.Totals = s.Working; s.Working = old;
                s.CountedOccurrences = writes; s.PublishedVersion = originalVersion;
                
                // （发布前已采样并逐格核对结构），事件标脏的格已被覆盖，清空待重算集合。
                HashSet<IntVec3> consumed;
                if (PendingCells.TryGetValue(c.Counter, out consumed)) consumed.Clear();
                c.Incremental++; c.Reason = "原时点完整增量发布"; State.Hits++; return true;
            }
            catch (Exception e)
            {
                // 这里只接提交前纯采样失败；提交段以独立标志禁止原链重放。
                if (c.Snapshot == null) throw;
                Invalidate(c, "采样失败走原扫描/" + Gate.Desc(e)); return false;
            }
        }
        private static void Publish(Cache c, Snapshot s, int originalVersion)
        {
            // 清空派生入口作为“开始权威写”标记，异常后不重复Reset与原扫描。
            c.Snapshot = null;
            try
            {
                resetCounts(c.Counter);
                for (int i = 0; i < s.Keys.Length; i++) s.Dictionary[s.Keys[i]] = s.Working[i];
                setDictionaryVersion(s.Dictionary, originalVersion);
                c.Snapshot = s;
            }
            catch (Exception e) { Fault(c, "同步提交异常/" + Gate.Desc(e)); throw; }
        }
        [HarmonyPrefix]
        private static bool UpdatePrefix(ResourceCounter __instance, MethodBase __originalMethod, out CallState __state)
        {
            // 计量规则：模块让路⇒Fallback；维护（tick）路径⇒Hit（它是一趟完整动作：进出深度计数）；
            //   重入 / 取不到 cache⇒Fallback；TryIncrement 成功（跳过原扫描）⇒Hit；
            //   走原扫描⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(CallState);
            if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__originalMethod == tick) { maintenanceDepth++; __state.Tick = true; if (meter) ModuleProbe.Hit(Slot); return true; }
            updateDepth++; __state.Update = true; updateMarks++;
            if (updateDepth != 1) { Fault(null, "资源扫描重入"); if (meter) ModuleProbe.Fallback(Slot); return true; }
            Cache c = null;
            try { c = Get(__instance); }
            catch (Exception e) { Fault(c, "缓存入口失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); return true; }
            __state.Cache = c;
            if (c == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            c.Busy = true;
            
            // 吸收事件到待重算集合：事件是「真的变了」的直接证据，比 CheckUpdateResource 可靠
            // （后者在本程序集内无调用者，作发现口会自饿死）。
            try { AbsorbEvents(c); } catch (Exception e) { Invalidate(c, "事件吸收失败/" + Gate.Desc(e)); }
            int events = EventCount(c);
            if (events > 0) c.Events += events;
            if (groupMoves > 0) { c.CellMoves += groupMoves; groupMoves = 0; }
            if (!c.Closing && maintenanceDepth == 0 && TryIncrement(c))
            { __state.Optimized = true; if (meter) ModuleProbe.Hit(Slot); return false; }
            c.Original++; if (maintenanceDepth != 0) c.Maintenance++;
            State.Misses++; if (meter) ModuleProbe.Miss(Slot); return true;
        }
        // 该 counter 自上次发布以来被事件标脏的格数（未发布则返回 0）。
        private static int EventCount(Cache c)
        {
            HashSet<IntVec3> cells;
            return PendingCells.TryGetValue(c.Counter, out cells) ? cells.Count : 0;
        }
        
        // 这四个是「资源计数真的变了」的直接来源：资源进/出储格 → 格内物列表变化；
        // 储组格成员增删 → 快照的格清单失效。CheckUpdateResource 只是原版的重数触发器，
        // 且在本程序集内无调用者，作发现口会自饿死，故不再承担发现职责（保留作对照计量）。
        [HarmonyPrefix]
        private static void EventRegisterInCell(ThingGrid __instance, Thing t, IntVec3 c)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Mark(c); if (meter) MarkSlot(meter); }
        [HarmonyPrefix]
        private static void EventDeregisterInCell(ThingGrid __instance, Thing t, IntVec3 c)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); Mark(c); if (meter) MarkSlot(meter); }
        [HarmonyPrefix]
        private static void EventCellGained(SlotGroup __instance, IntVec3 c)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); MarkGroup(); Mark(c); if (meter) MarkSlot(meter); }
        [HarmonyPrefix]
        private static void EventCellLost(SlotGroup __instance, IntVec3 c)
        { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); MarkGroup(); Mark(c); if (meter) MarkSlot(meter); }
        // 四个事件口共用的收尾打点。`Mark` 内部有两条早退（模块让路 / 非主线程）
        //   ⇒ 那两条记 Fallback；本格暂存成功⇒记 Hit。
        //   ⚠ 为什么不插在 `Mark` 里而另起一个收尾：`Mark` 是**私有 helper**、不是挂载点，
        //   四个事件口各调它一次；打点放在收尾处可让「一个 hook 一次 entered 一次槽」严格 1:1。
        private static void MarkSlot(bool meter)
        {
            if (pendingValid) ModuleProbe.Hit(Slot); else ModuleProbe.Fallback(Slot);
        }
        // 储组格成员变化：格↔储组映射变了，快照的格清单随之失效（结构面信号）。
        // 走 MapDeiniter→Map.haulDestinationManager 反查代价高，故只计数并标脏本格；
        // 真正的结构校验仍由 TryIncrement 的 StructureMatches 全量把关。
        private static void MarkGroup() { groupMoves++; }
        // 事件与资源计量同在主线程（ThingGrid/SlotGroup 变更均由主线程驱动），故用
        // [ThreadStatic] 暂存本格即可，无需加锁；非主线程被调时直接丢弃（fail-open）。
        private static void Mark(IntVec3 cell)
        {
            if (!Enabled()) return;
            if (!Gate.MainThread) return;
            pendingCell = cell; pendingValid = true;
        }
        // 把本帧累积的事件格并入该 counter 的待重算集合（按地图归属）。
        private static void AbsorbEvents(Cache c)
        {
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                var map = c.Map;
                if (map == null || !GenGrid.InBounds(pendingCell, map)) return;
                HashSet<IntVec3> cells;
                if (!PendingCells.TryGetValue(c.Counter, out cells))
                { cells = new HashSet<IntVec3>(); PendingCells.Add(c.Counter, cells); }
                if (cells.Count < 65536) cells.Add(pendingCell);
                c.Dirtied++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R06", e); pendingValid = false; }
        }

        
        // 跳过或改写都会让物资统计停更）。本口**不再**作为变化发现依据（自饿死），
        // 仅保留对照计量：原版判定「该 Thing 要重数」的频次。
        [HarmonyPrefix]
        
        // 形参名是 t（Thing t，反射实测），不是 thing。Harmony 按名字取参，名字对不上就在挂载那一刻抛
        //   Exception: Parameter "thing" not found in method ...CheckUpdateResource(Thing t)
        // 本模块当前因依赖校验未通过而被挡在挂载之前，故该问题一直潜伏。
        private static void CheckPrefix(ResourceCounter __instance, Thing t, out CallState __state)
        {
            // 本钩子**无条件**只做记账、恒放行原调用，体内没有 guard 分支。
            //   ⇒ 唯一出路是「记到一次触发频次」⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Hit(Slot); }
            __state = default(CallState);
            __state.Check = true; __state.Mark = updateMarks;
        }
        [HarmonyPostfix]
        private static void CheckPostfix(CallState __state)
        {
            // 独立「每调用点」：本后缀是**空体**（源码原样，恒不做任何事）。
            //   ⚠ 它没有任何分支可插，故记 Fallback（本次调用点未产出任何计量动作）。
            bool meter = Probe.S2SlotsReady;
            if (meter) { ModuleProbe.Entered(Slot); ModuleProbe.Fallback(Slot); }
        }

        [HarmonyPostfix]
        private static void UpdatePostfix(CallState __state)
        {
            // 独立「每调用点」：已跳过原扫描 / 无 cache / 已关闭 / 模块让路⇒Fallback；
            //   建成完整基线⇒Hit；结构未封闭⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Cache cache = __state.Cache;
            if (!__state.Update || __state.Optimized || cache == null || cache.Closing || !Enabled())
            { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                cache.Snapshot = Build(cache);
                if (cache.Snapshot != null) { cache.Rebuilt++; cache.Reason = "原扫描完成并已核完整基线"; if (meter) ModuleProbe.Hit(Slot); }
                else { cache.Reason = "原扫描完成；当前结构/类型域未封闭"; cache.Rejected++; if (meter) ModuleProbe.Miss(Slot); }
            }
            catch (Exception e) { Invalidate(cache, "原扫描后建索引失败/" + Gate.Desc(e)); if (meter) ModuleProbe.Fallback(Slot); }
        }
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, CallState __state)
        {
            // 独立「每调用点」：两类收尾（维护深度回落 / 更新深度回落 + 异常处置）
            //   都记 Hit；两个深度都没进（模块早已让路）⇒Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool acted = false;
            if (__state.Tick) { maintenanceDepth--; acted = true; }
            if (__state.Update)
            {
                updateDepth--;
                Cache c = __state.Cache;
                if (c != null)
                {
                    c.Busy = false;
                    if (__exception != null) Fault(c, "原资源调用异常/" + Gate.Desc(__exception));
                    if (c.Closing && __exception == null) Drain(c);
                }
                acted = true;
            }
            if (meter) { if (acted) ModuleProbe.Hit(Slot); else ModuleProbe.Fallback(Slot); }
            return __exception;
        }
        private static void Drain(Cache c)
        {
            if (c.Busy) return;
            try
            {
                bypassDepth++;
                if (Find.Maps != null && Find.Maps.Contains(c.Map)) c.Counter.UpdateResourceCounts();
            }
            finally
            {
                bypassDepth--; c.Snapshot = null; Caches.Remove(c.Counter);
                Live.RemoveAll(w => !w.IsAlive || ReferenceEquals(w.Target, c));
            }
        }
        public static void Clear()
        {
            foreach (WeakReference reference in Live.ToArray())
            {
                Cache c = reference.Target as Cache;
                if (c == null) continue;
                c.Closing = true; Drain(c);
            }
            Live.RemoveAll(w => !w.IsAlive);
        }
        public static string Diagnostics()
        {
            var lines = new List<string>();
            foreach (WeakReference reference in Live)
            {
                Cache c = reference.Target as Cache; if (c == null) continue;
                lines.Add("R06 map=" + c.Map.uniqueID + " full=" + c.Original + " maintenance=" + c.Maintenance +
                    " incremental=" + c.Incremental + " rebuilt=" + c.Rebuilt + " validated=" + c.Validated +
                    " changed=" + c.Changed + " rejected=" + c.Rejected + " entries=" +
                    (c.Snapshot == null ? 0 : c.Snapshot.Entries.Count) +
                    "｜变化事件（发现口）：格内物变化=" + c.Events +
                    "｜标脏格累计=" + c.Dirtied + "｜待重算格=" + EventCount(c) +
                    "｜储组格成员变化=" + c.CellMoves + " reason=" + c.Reason);
            }
            return string.Join("\n", lines.ToArray());
        }

        public static string Report()
        {
            return "R06 缓存=" + Live.Count + "｜命中=" + (State == null ? 0 : State.Hits) + "｜未命中=" + (State == null ? 0 : State.Misses) + "｜待转组格变=" + groupMoves + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
