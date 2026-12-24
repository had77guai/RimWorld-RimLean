using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("M07", "战斗日志计数", 2, HostGen.V17), HarmonyPatch]
    public static class M07
    {
        public static ModuleState State;
        public const string ContractId = "M07.A0.combat-log-count.v1";
        public const string ContractDescription = "战斗日志计数替换：把 ReduceToCapacity 里对 Battle 列表的 Count(predicate) 换成等价的「AbsorbedBy == null」计数循环；谓词不是原版那个时放行原方法。";
        private static MethodInfo originalPredicate;
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(BattleLog), "ReduceToCapacity", Type.EmptyTypes) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        private static MethodInfo CountMethod()
        {
            return typeof(GenCollection).GetMethods().Single(m => m.Name == "Count" && m.IsGenericMethodDefinition &&
                m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType.IsGenericType &&
                m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(List<>)).MakeGenericMethod(typeof(Battle));
        }
        public static MethodBase[] Watches()
        {
            var body = PatchProcessor.GetOriginalInstructions(Targets()[0]);
            originalPredicate = (MethodInfo)body.Single(c => c.opcode == OpCodes.Ldftn).operand;
            return new MethodBase[] { CountMethod(), originalPredicate, AccessTools.PropertyGetter(typeof(Battle), "AbsorbedBy") };
        }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 6;
        public static int Count(List<Battle> list, Predicate<Battle> predicate)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return GenCollection.Count(list, predicate); }
            if (predicate == null || predicate.Method != originalPredicate)
            { if (meter) ModuleProbe.Miss(Slot); return GenCollection.Count(list, predicate); }
            int result = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].AbsorbedBy == null) result++;
            if (meter) ModuleProbe.Hit(Slot);
            return result;
        }
        
        
        
        
        // GenCollection 的 Count 全库仅此 1 个重载（CountMethod 的 Single 不会抛）；Battle.AbsorbedBy = 实例属性。
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "M07仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t == null || t.Length != 1 || t[0] == null) return "M07原BattleLog.ReduceToCapacity()签名缺失";
            MethodInfo host = t[0] as MethodInfo;
            if (host == null || host.GetParameters().Length != 0) return "M07原方法签名漂移（要求无参）";
            MethodInfo count;
            try { count = CountMethod(); }
            catch (Exception e) { return "M07 GenCollection.Count<Battle> 解析失败：" + Gate.Desc(e); }
            if (count == null) return "M07 GenCollection.Count<Battle> 解析不到";
            MethodInfo absorbed = AccessTools.PropertyGetter(typeof(Battle), "AbsorbedBy");
            if (absorbed == null || absorbed.IsStatic) return "M07 Battle.AbsorbedBy 属性缺失或极性不符";
            int ldftn = 0, calls = 0;
            try
            {
                List<CodeInstruction> body = IL.Copy(PatchProcessor.GetOriginalInstructions(host));
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode == OpCodes.Ldftn) ldftn++;
                    if (IL.Calls(body[i], count)) calls++;
                }
            }
            catch (Exception e) { return "M07读原方法体失败：" + Gate.Desc(e); }
            if (ldftn != 1) return "M07原方法 ldftn 数=" + ldftn + "，要求1（Watches 用 Single 取谓词）";
            if (calls != 1) return "M07原方法 Count<Battle> 调用数=" + calls + "，要求1";
            if (typeof(M07).GetMethod("Count", BindingFlags.Static | BindingFlags.Public) == null) return "M07 Count 替换体缺失";
            if (typeof(M07).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public) == null) return "M07 Transpiler 缺失";
            return null;
        }
        public static string Report()
        {
            return "M07 战斗日志计数｜原谓词已解析=" + (originalPredicate != null) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            try
            {
                var old = CountMethod();
                var found = body.Where(c => IL.Calls(c, old)).ToArray();
                if (IL.One(State, found.Length)) IL.Redirect(found[0], AccessTools.Method(typeof(M07), nameof(Count)));
            }
            catch (Exception e)
            {
                // fail-closed：异常时整条指令流原样返回（不半途改写），只记 Block 供诊断面读。
                if (State != null) Gate.Block(State, "M07 Transpiler 异常：" + Gate.Desc(e));
            }
            return body;
        }
    }
}
