using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("M04", "首循环LOS消重", 1, HostGen.V17), HarmonyPatch]
    // 互斥声明：与 G_NS030 作用于同一目标，只保留 G_NS030（由它继续承载该优化），后装的一方由框架阻断。
    public static class M04
    {
        public static ModuleState State;
        public const string ContractId = "M04.A0.first-loop-los-dedup.v1";
        public const string ContractDescription = "射击 LOS 首循环消重：把 CellCanSeeCell 第一循环里对 tempDestList.Count 的重复读取收敛为一次，第二处矩阵内循环不动；IL 结构不是恰好两处同型 Count 时整模块不改写。";
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(ShootLeanUtility), "CellCanSeeCell", new[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(GenSight)).Concat(new MethodBase[] {
                AccessTools.Method(typeof(GenGrid), "CanBeSeenOver", new[] { typeof(IntVec3), typeof(Map) }),
                AccessTools.Method(typeof(GenGrid), "CanBeSeenOver", new[] { typeof(Building) }),
                AccessTools.Method(typeof(GenGrid), "CanBeSeenOverFast", new[] { typeof(IntVec3), typeof(Map) }),
                AccessTools.Method(typeof(GenGrid), "InBounds", new[] { typeof(IntVec3), typeof(Map) }),
                AccessTools.Method(typeof(GridsUtility), "GetEdifice", new[] { typeof(IntVec3), typeof(Map) }),
                AccessTools.PropertyGetter(typeof(ThingDef), "Fillage"),
                AccessTools.PropertyGetter(typeof(Building_Door), "Open"),
                AccessTools.Method(typeof(EdificeGrid), "get_Item", new[] { typeof(IntVec3) }),
                AccessTools.Method(typeof(CellIndices), "CellToIndex", new[] { typeof(IntVec3) })
            }).ToArray();
        }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 3;
        public static int FirstCount(List<IntVec3> list)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            int count = list.Count;
            if (State != null && State.Active && Gate.MainThread)
            { if (meter) ModuleProbe.Hit(Slot); return Math.Min(count, 1); }
            if (meter) ModuleProbe.Fallback(Slot);
            return count;
        }
        
        
        
        
        public static string Validate()
        {
            return "M04 已退役（与 G_NS030 作用于同一目标，只保留 G_NS030；G1 计量器的 Targets() 并集依赖 M04.Targets()，仅 Validate 自停用）";
        }
        public static string Report()
        {
            return "M04 首循环LOS消重" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            try
            {
                var field = AccessTools.Field(typeof(ShootLeanUtility), "tempDestList");
                var getter = AccessTools.PropertyGetter(typeof(List<IntVec3>), "Count");
                var indices = new List<int>();
                for (int i = 1; i < body.Count; i++)
                    if (body[i - 1].opcode == OpCodes.Ldsfld && Equals(body[i - 1].operand, field) && IL.Calls(body[i], getter))
                        indices.Add(i);
                // 原方法有第一循环及第二矩阵内循环两处同型Count。
                if (indices.Count != 2)
                { if (State != null) Gate.Block(State, "LOS双循环IL结构不符"); return body; }
                IL.Redirect(body[indices[0]], AccessTools.Method(typeof(M04), nameof(FirstCount)));
            }
            catch (Exception e)
            {
                // fail-closed：异常时整条指令流原样返回（不半途改写），只记 Block 供诊断面读。
                if (State != null) Gate.Block(State, "M04 Transpiler 异常：" + Gate.Desc(e));
            }
            return body;
        }
    }
}
