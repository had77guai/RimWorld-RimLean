using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("M03", "纯类型分类", 1, HostGen.V17), HarmonyPatch]
    public static class M03
    {
        public static ModuleState State;
        public const string ContractId = "M03.A0.pure-type-classify.v1";
        public const string ContractDescription = "ThingListGroupHelper.Includes 的纯类型分类缓存：按 ThingDef.thingClass 缓存它属于哪些 ThingRequestGroup；类型不认识、缓存满或非主线程时放行原逻辑。";
        private static readonly Type RuntimeType = typeof(Thing).GetType();
        private static readonly Type[] Bases = { typeof(Corpse), typeof(MinifiedThing), typeof(IAttackTarget),
            typeof(Building_Grave), typeof(IActiveTransporter), typeof(Fire), typeof(Building_ResearchBench),
            typeof(Building_MusicalInstrument), typeof(Building_Throne), typeof(SignalAction_Delay),
            typeof(Building_MechGestator), typeof(Building_SubcoreScanner), typeof(MapPortal),
            typeof(BuildingGroundSpawner), typeof(Building_PassengerShuttle), typeof(IPathFindCostProvider), typeof(IHaulSource) };
        private static readonly Dictionary<Type, uint> Cache = new Dictionary<Type, uint>();
        private static Type last;
        private static uint lastMask;
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(ThingListGroupHelper), "Includes", new[] { typeof(ThingRequestGroup), typeof(ThingDef) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches() { return new MethodBase[] {
            AccessTools.Method(RuntimeType, "IsAssignableFrom", new[] { typeof(Type) }),
            AccessTools.Method(typeof(Type), "IsAssignableFrom", new[] { typeof(Type) }) }; }
        private static int Index(ThingRequestGroup g)
        {
            switch (g)
            {
                case ThingRequestGroup.Corpse: return 0;
                case ThingRequestGroup.MinifiedThing: return 1;
                case ThingRequestGroup.AttackTarget: return 2;
                case ThingRequestGroup.Grave: return 3;
                case ThingRequestGroup.ActiveTransporter: return 4;
                case ThingRequestGroup.Fire: return 5;
                case ThingRequestGroup.ResearchBench: return 6;
                case ThingRequestGroup.MusicalInstrument: return 7;
                case ThingRequestGroup.Throne: return 8;
                case ThingRequestGroup.ActionDelay: return 9;
                case ThingRequestGroup.MechGestator: return 10;
                case ThingRequestGroup.SubcoreScanner: return 11;
                case ThingRequestGroup.MapPortal: return 12;
                case ThingRequestGroup.BuildingGroundSpawner: return 13;
                case ThingRequestGroup.PassengerShuttle: return 14;
                case ThingRequestGroup.CostProvider: return 15;
                case ThingRequestGroup.ApparelSource: return 16;
                default: return -1;
            }
        }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 2;
        [HarmonyPrefix]
        public static bool Prefix(ThingRequestGroup group, ThingDef def, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            int index = Index(group);
            Type t = def.thingClass;
            if (index < 0 || t == null || t.GetType() != RuntimeType)
            { if (meter) ModuleProbe.Miss(Slot); return true; }
            uint mask;
            if (ReferenceEquals(t, last)) mask = lastMask;
            else if (!Cache.TryGetValue(t, out mask))
            {
                if (Cache.Count >= 4096) { if (meter) ModuleProbe.Miss(Slot); return true; }
                for (int i = 0; i < Bases.Length; i++) if (Bases[i].IsAssignableFrom(t)) mask |= 1u << i;
                Cache.Add(t, mask);
                State.Misses++;
            }
            else State.Hits++;
            last = t; lastMask = mask;
            __result = (mask & (1u << index)) != 0;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }
        
        
        
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "M03仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t == null || t.Length != 1 || t[0] == null) return "M03原ThingListGroupHelper.Includes(ThingRequestGroup,ThingDef)签名缺失";
            MethodInfo host = t[0] as MethodInfo;
            if (host == null || !host.IsStatic || host.ReturnType != typeof(bool)) return "M03原方法签名漂移（要求静态 bool）";
            ParameterInfo[] ps = host.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(ThingRequestGroup) || ps[1].ParameterType != typeof(ThingDef))
                return "M03原方法参数漂移（要求 ThingRequestGroup,ThingDef）";
            FieldInfo thingClass = AccessTools.Field(typeof(ThingDef), "thingClass");
            if (thingClass == null || thingClass.IsStatic || thingClass.FieldType != typeof(Type))
                return "M03 ThingDef.thingClass 字段缺失/极性不符（要求实例 Type）";
            if (Bases.Length != 17) return "M03分类基表长度=" + Bases.Length + "，要求17（Index() 映射 0..16）";
            for (int i = 0; i < Bases.Length; i++) if (Bases[i] == null) return "M03分类基表第" + i + "项为 null";
            MethodInfo prefix = typeof(M03).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public);
            if (prefix == null) return "M03 Prefix(ThingRequestGroup,ThingDef,ref bool) 缺失";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 3 || pp[0].ParameterType != typeof(ThingRequestGroup) ||
                pp[1].ParameterType != typeof(ThingDef) || pp[2].ParameterType != typeof(bool).MakeByRefType())
                return "M03 Prefix 形参漂移";
            return null;
        }
        public static string Report()
        {
            return "M03 纯类型分类｜缓存条目=" + Cache.Count + "｜缓存命中计数=" + (State != null ? State.Hits : 0) + "｜缓存新增计数=" + (State != null ? State.Misses : 0) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { Cache.Clear(); last = null; lastMask = 0; }
    }
}
