using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("R22", "种植原序候选类型索引", 2), HarmonyPatch]
    public static class R22
    {
        public static ModuleState State;
        public const string ContractId = "R22.A0.grower-type-positions.v1";
        public const string ContractDescription = "改什么：农夫找种植格子时，游戏会把储区格和种植区挨个过一遍，每查一个先问「这是不是种植建筑或种植区」；本模块记住这些列表里哪些下标是答案，直接跳到下一个答案。\n好处：农田、储物区多时工作分配更快。\n代价：每类最多给 8 个列表各存一份下标索引（每个列表最多 65536 项），列表一改动就整份重建。\n安全：只跳过类型注定不符的条目，枚举顺序与原版一致；只对播种与收获两种种植工作生效；索引与当前列表对不上时当次退回原本这一项并自动停用。默认关闭。";
        public const int MinSize = 64, MaxSize = 65536, MaxListsPerKind = 8;
        private static MethodInfo moveNext;
        private static FieldInfo giverField;
        private static readonly Predicate<Building> BuildingMatch = value => value is Building_PlantGrower;
        private static readonly Predicate<Zone> ZoneMatch = value => value is Zone_Growing;
        private static long scanned, skippedBuildings, skippedZones, rebuilds, fallbacks;

        private sealed class Index
        {
            public int Count, Version;
            public int[] Positions;
        }
        private static class Store<T> where T : class
        {
            public static ConditionalWeakTable<List<T>, Index> Table = new ConditionalWeakTable<List<T>, Index>();
            public static readonly List<WeakReference> Slots = new List<WeakReference>();
            public static readonly Func<List<T>, int> Clock = MakeClock<T>();
            public static void Clear() { Table = new ConditionalWeakTable<List<T>, Index>(); Slots.Clear(); }
        }
        public static void Bind(ModuleState state) { State = state; }
        private static Func<List<T>, int> MakeClock<T>()
        {
            Type type = typeof(List<T>);
            FieldInfo version = AccessTools.Field(type, "_version") ?? AccessTools.Field(type, "version");
            if (version == null || version.FieldType != typeof(int)) throw new MissingFieldException(type.FullName, "int version");
            var method = new DynamicMethod("R22ListVersion", typeof(int), new[] { type }, typeof(R22).Module, true);
            ILGenerator il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, version); il.Emit(OpCodes.Ret);
            return (Func<List<T>, int>)method.CreateDelegate(typeof(Func<List<T>, int>));
        }
        private static void Resolve()
        {
            if (moveNext != null) return;
            MethodInfo producer = AccessTools.Method(typeof(WorkGiver_Grower), "PotentialWorkCellsGlobal", new[] { typeof(Pawn) });
            var attribute = producer == null ? null :
                (IteratorStateMachineAttribute)Attribute.GetCustomAttribute(producer, typeof(IteratorStateMachineAttribute));
            if (attribute == null) throw new MissingMethodException("Grower原迭代器元数据不符");
            Type type = attribute.StateMachineType;
            FieldInfo[] owners = type.GetFields(AccessTools.all).Where(f => f.FieldType == typeof(WorkGiver_Grower)).ToArray();
            if (owners.Length != 1) throw new MissingFieldException("Grower迭代器owner字段不唯一");
            giverField = owners[0];
            moveNext = AccessTools.Method(type, "MoveNext", Type.EmptyTypes);
            if (moveNext == null || moveNext.ReturnType != typeof(bool)) throw new MissingMethodException("Grower MoveNext不符");
        }
        public static MethodBase[] Targets() { Resolve(); return new MethodBase[] { moveNext }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            Resolve();
            return Gate.Methods(moveNext.DeclaringType, typeof(List<Building>), typeof(List<Zone>));
        }
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R22要求G0合同政策v2";
            var sample = new List<Building> { null };
            int v = Store<Building>.Clock(sample); sample[0] = null;
            if (Store<Building>.Clock(sample) != unchecked(v + 1)) return "R22 List索引写版本行为不符";
            return null;
        }
        private static bool Allowed(WorkGiver_Grower owner)
        {
            if (owner == null) return false;
            Type type = owner.GetType();
            return type == typeof(WorkGiver_GrowerSow) || type == typeof(WorkGiver_GrowerHarvest);
        }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 47（R22），从 ModuleProbe.Manifest[] 顺序实数得出。
        private const int Slot = 47;
        private static Index GetIndex<T>(List<T> source, Predicate<T> matches) where T : class
        {
            int count = source.Count, version = Store<T>.Clock(source);
            Index index;
            bool exists = Store<T>.Table.TryGetValue(source, out index);
            if (exists && index.Positions != null && index.Count == count && index.Version == version) return index;
            if (!exists)
            {
                Store<T>.Slots.RemoveAll(w => !w.IsAlive);
                if (Store<T>.Slots.Count >= MaxListsPerKind) return null;
            }
            var positions = new List<int>(Math.Min(count, 64));
            for (int i = 0; i < count; i++) if (matches(source[i])) positions.Add(i);
            if (source.Count != count || Store<T>.Clock(source) != version) return null;
            if (!exists)
            {
                index = new Index(); Store<T>.Table.Add(source, index);
                Store<T>.Slots.Add(new WeakReference(index));
            }
            index.Positions = positions.ToArray(); index.Count = count; index.Version = version;
            scanned += count; rebuilds++; return index;
        }
        private static int AtOrAfter(int[] positions, int minimum)
        {
            int lo = 0, hi = positions.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (positions[mid] < minimum) lo = mid + 1; else hi = mid;
            }
            return lo == positions.Length ? -1 : positions[lo];
        }
        private static T Next<T>(List<T> source, int requested, ref int cursor, WorkGiver_Grower owner,
            Predicate<T> matches, ref long skipped) where T : class
        {
            // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 47（R22），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   执行路径 = 替换体 Next<,>（转译把 List<Building|Zone>.get_Item 改道到 NextBuilding/NextZone，
            //   两者都只是本泛型方法的薄包装）。⚠ `Finalizer` 是**原协程**的异常记录器，
            //   它挂在被改道的原方法上，每次都会进；把探针打在那里会把「原方法抛过异常」
            //   读成「本模块做了事」⇒ Entered 打在 Next 上，Finalizer 不插。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 原索引读在任何自有捕获之前：保持null/越界异常；原本即命中时不做新工作。
            T first = source[requested];
            if (matches(first) || cursor != requested || source.Count < MinSize || source.Count > MaxSize ||
                source.GetType() != typeof(List<T>) || !Allowed(owner) || !Gate.CanUse(State))
            { if (meter) ModuleProbe.Fallback(Slot); return first; }
            int revision = Gate.ContractRevision;
            try
            {
                Index index = GetIndex(source, matches);
                if (index == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return first; }
                int next = AtOrAfter(index.Positions, requested);
                if (source.Count != index.Count || Store<T>.Clock(source) != index.Version ||
                    !Gate.CanUse(State) || Gate.ContractRevision != revision)
                { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return first; }
                if (next < 0)
                {
                    if (meter) ModuleProbe.Hit(Slot);   // 游标之后无同类 ⇒ 跳到末尾（本模块的命中面）
                    skipped += source.Count - requested; State.Hits++;
                    cursor = source.Count - 1; return null;
                }
                T value = source[next];
                if (!matches(value))
                {
                    if (meter) ModuleProbe.Fallback(Slot);
                    Gate.Block(State, "R22：位置证书与当前类型不符"); return first;
                }
                if (meter) ModuleProbe.Hit(Slot);
                skipped += next - requested; State.Hits++; cursor = next; return value;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                // 尚未改变原游标/业务状态，失败回到原本这一项；原协程继续负责其余工作。
                Gate.Block(State, "R22：位置索引退出/" + Gate.Desc(e)); return first;
            }
        }
        public static Building NextBuilding(List<Building> source, int requested, ref int cursor, WorkGiver_Grower owner)
        { return Next(source, requested, ref cursor, owner, BuildingMatch, ref skippedBuildings); }
        public static Zone NextZone(List<Zone> source, int requested, ref int cursor, WorkGiver_Grower owner)
        { return Next(source, requested, ref cursor, owner, ZoneMatch, ref skippedZones); }
        public static void Clear() { Store<Building>.Clear(); Store<Zone>.Clear(); }
        public static string Report()
        {
            return "R22 index-scanned=" + scanned + " rebuilds=" + rebuilds + " skipped-building=" + skippedBuildings + " skipped-zone=" + skippedZones + " fallback=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R22 index-scanned=" + scanned + " rebuilds=" + rebuilds + " skipped-building=" + skippedBuildings +
                " skipped-zone=" + skippedZones + " fallback=" + fallbacks +
                " building-slots=" + Store<Building>.Slots.Count + " zone-slots=" + Store<Zone>.Slots.Count;
        }
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__exception != null) Gate.Block(State, "R22：原候选协程异常/" + Gate.Desc(__exception));
            return __exception;
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            List<CodeInstruction> body = IL.Copy(instructions);
            try
            {
                var result = new List<CodeInstruction>(); int buildings = 0, zones = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction instruction = body[i];
                    MethodInfo method = instruction.operand as MethodInfo;
                    bool building = method != null && method.DeclaringType == typeof(List<Building>) && method.Name == "get_Item";
                    bool zone = method != null && method.DeclaringType == typeof(List<Zone>) && method.Name == "get_Item";
                    if ((building || zone) && (instruction.opcode == OpCodes.Callvirt || instruction.opcode == OpCodes.Call))
                    {
                        Type wanted = building ? typeof(Building_PlantGrower) : typeof(Zone_Growing);
                        FieldInfo cursor = i > 0 ? body[i - 1].operand as FieldInfo : null;
                        if (i < 2 || i + 1 >= body.Count || body[i - 2].opcode != OpCodes.Ldarg_0 ||
                            body[i - 1].opcode != OpCodes.Ldfld || cursor == null || cursor.FieldType != typeof(int) ||
                            cursor.DeclaringType != moveNext.DeclaringType || body[i + 1].opcode != OpCodes.Isinst ||
                            !Equals(body[i + 1].operand, wanted) || instruction.blocks.Count != 0)
                            throw new InvalidOperationException("R22原类型过滤的IL邻域不符");
                        var load = new CodeInstruction(OpCodes.Ldarg_0);
                        load.labels.AddRange(instruction.labels); instruction.labels.Clear();
                        result.Add(load); result.Add(new CodeInstruction(OpCodes.Ldflda, cursor));
                        result.Add(new CodeInstruction(OpCodes.Ldarg_0)); result.Add(new CodeInstruction(OpCodes.Ldfld, giverField));
                        IL.Redirect(instruction, AccessTools.Method(typeof(R22), building ? nameof(NextBuilding) : nameof(NextZone)));
                        if (building) buildings++; else zones++;
                    }
                    result.Add(instruction);
                }
                if (buildings != 1 || zones != 1) throw new InvalidOperationException("R22 get_Item匹配数=" + buildings + "/" + zones + "，要求1/1");
                return result;
            }
            catch (Exception e)
            {
                fallbacks++;
                try { Gate.Block(State, "R22转译锚点不符，整段放行/" + Gate.Desc(e)); } catch { }
                return IL.Copy(instructions);   // fail-closed：交还原始指令流，不抛到安装面
            }
        }
    }
}
