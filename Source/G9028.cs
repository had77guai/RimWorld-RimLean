
// 合同：G9028.VC-RH-AI_JOBGIVER_REACHABLE_DELEGATE.rope-validator-reuse.v1
//
// ── 目标成本（ExactKey）──────────────────────────────────────────────────


//

//   private bool FindAnotherAnimalToRope()




//           ThingRequest.ForGroup(ThingRequestGroup.Pawn), PathEndMode.Touch, TraverseParms.For(pawn),




//       bool AnimalValidator(Thing thing2)







//
// ── 本模块做什么（Prefix 接管方法体，语义逐条照抄）────────────────────────


//      全进程只分配一次 ⇒ 每次调用零委托分配。
//   2) 谓词需要知道「当前是哪个 JobDriver」⇒ 用 [ThreadStatic] 字段在调用期间传递，
//      try/finally 逐层保存-恢复（嵌套调用也不会串味）。
//   3) 两个受保护成员（ShouldOpportunisticallyRopeAnimal / FindDistantAnimalToRope）
//      按**具体运行类型**建一次开放实例委托并缓存：不持有任何 JobDriver/Pawn 实例引用
//      （缓存键是 Type，Type 永不回收），也不改它们的虚调用语义（T 就是运行类型）。
//
// ── 行为等价性 ───────────────────────────────────────────────────────────
//   ① 早退分支逐字相同（同 pawn.mindState?.duty?.ropeeLimit ?? 10、同 >= 比较、同返回 false）；
//   ② GenClosest 的四个实参 + 半径 10f + PathEndMode.Touch + TraverseParms.For(pawn) 逐字相同；
//   ③ 谓词判定链相同：is Pawn 失败即 false，否则调同一个 ShouldOpportunisticallyRopeAnimal；
//   ④ thing 为 null 时同样转调 FindDistantAnimalToRope，非空时同样 job.SetTarget(TargetIndex.A, thing)；
//   ⑤ 无随机数调用被增删：本模块不引入任何 Rand.*，谓词与原版一样只读状态；
//   ⑥ 异常一律 return true 交还原生执行（此时 currentDriver 已在 finally 里恢复）。
//
// ── 安全阀 / 降级门 ──────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一锚点不符 ⇒ Block；
//   委托缓存建不出来 ⇒ Prefix 直接 return true（原版照跑）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("G9028", "绳索目标重选时 动物校验委托与可达扫描去分配", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9028
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（571）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 570;

        public const string ContractId = "G9028.VC-RH-AI_JOBGIVER_REACHABLE_DELEGATE.rope-validator-reuse.v1";

        public const string ContractDescription =
            "消除 JobDriver_RopeToDestination.FindAnotherAnimalToRope 每次调用的委托分配："
            + "该方法的局部函数 AnimalValidator 捕获 this，编译器因此每次调用都 newobj 一个 Func<Thing,bool>。"
            + "本模块用 Prefix 接管方法体，谓词改成不捕获任何变量的静态方法（由编译器缓存成 <>9__N 单例，只分配一次），"
            + "当前 JobDriver 通过 [ThreadStatic] 字段传入并在 finally 中恢复；"
            + "两个受保护成员按具体运行类型缓存开放实例委托，不持有实例引用。"
            + "严格等价依据：早退判定、GenClosest 全部实参、谓词判定链、目标写入 job.SetTarget(TargetIndex.A, thing) "
            + "与返回值为逐条照抄，且不增删任何随机数调用。任一锚点不符即 Block，异常一律回落原生执行。";

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;
        private static long validatorCalls;

        // 谓词与受保护成员的「当前调用」通道：只在一次 FindAnotherAnimalToRope 调用期间有效。
        [ThreadStatic] private static JobDriver_RopeToDestination currentDriver;
        [ThreadStatic] private static Type invokerType;
        [ThreadStatic] private static Invoker invoker;

        private sealed class Invoker
        {
            public Func<JobDriver_RopeToDestination, Pawn, bool> ShouldRope;
            public Func<JobDriver_RopeToDestination, Thing> FindDistant;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = typeof(JobDriver_RopeToDestination).GetMethod(
                    "FindAnotherAnimalToRope",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, Type.EmptyTypes, null);
            }
            catch (Exception) { targetMethod = null; }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9028 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9028 目标方法缺失：JobDriver_RopeToDestination.FindAnotherAnimalToRope()";
            if (targetMethod.IsStatic)
                return "G9028 极性异常：目标方法应为实例方法（当前 IsStatic=True）";
            if (targetMethod.ReturnType != typeof(bool))
                return "G9028 目标方法返回值=" + targetMethod.ReturnType.Name + "，要求 Boolean";
            if (targetMethod.GetParameters().Length != 0)
                return "G9028 目标方法参数个数=" + targetMethod.GetParameters().Length + "，要求 0";
            if (targetMethod.DeclaringType != typeof(JobDriver_RopeToDestination))
                return "G9028 目标方法声明类型=" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                     + "，要求 RimWorld.JobDriver_RopeToDestination";

            MethodBody body = null;
            try { body = targetMethod.GetMethodBody(); } catch (Exception) { body = null; }
            if (body == null) return "G9028 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9028 目标方法 IL 读取失败";
            if (il.Length != 201)
                return "G9028 目标方法 codeSize=" + il.Length + "，要求 201（1.7 实测基线，方法体已漂移）";

            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo should = typeof(JobDriver_RopeToDestination).GetMethod(
                "ShouldOpportunisticallyRopeAnimal", Any, null, new[] { typeof(Pawn) }, null);
            if (should == null) return "G9028 受保护成员缺失：ShouldOpportunisticallyRopeAnimal(Pawn)";
            if (should.IsStatic) return "G9028 极性异常：ShouldOpportunisticallyRopeAnimal 不应是静态方法";
            MethodInfo distant = typeof(JobDriver_RopeToDestination).GetMethod(
                "FindDistantAnimalToRope", Any, null, Type.EmptyTypes, null);
            if (distant == null) return "G9028 受保护成员缺失：FindDistantAnimalToRope()";
            if (distant.IsStatic) return "G9028 极性异常：FindDistantAnimalToRope 不应是静态方法";

            PropertyInfo ropees = typeof(Pawn_RopeTracker).GetProperty("Ropees", Any);
            if (ropees == null || ropees.GetGetMethod(true) == null)
                return "G9028 成员缺失：Pawn_RopeTracker.Ropees";
            if (ropees.GetGetMethod(true).IsStatic)
                return "G9028 极性异常：Pawn_RopeTracker.Ropees 不应是静态属性";
            FieldInfo limit = typeof(PawnDuty).GetField("ropeeLimit", Any);
            if (limit == null) return "G9028 成员缺失：PawnDuty.ropeeLimit";
            if (limit.IsStatic) return "G9028 极性异常：PawnDuty.ropeeLimit 不应是静态字段";

            MethodInfo pre = typeof(G9028).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9028 Prefix 方法缺失";
            ParameterInfo[] ps = pre.GetParameters();
            if (pre.ReturnType != typeof(bool))
                return "G9028 Prefix 返回值=" + pre.ReturnType.Name + "，要求 Boolean";
            if (ps.Length != 2 || ps[0].ParameterType != typeof(JobDriver_RopeToDestination)
                || ps[1].ParameterType != typeof(bool).MakeByRefType())
                return "G9028 Prefix 签名异常：要求 (JobDriver_RopeToDestination, ref Boolean)";
            return null;
        }

        // ⚠ 极性：自己把原方法体该做的事全做完了才 return false；任何异常一律 return true。
        [HarmonyPrefix]
        private static bool Prefix(JobDriver_RopeToDestination __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Pawn pawn = __instance.pawn;
                if (pawn == null || pawn.roping == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int limit = (pawn.mindState?.duty?.ropeeLimit) ?? 10;
                if (pawn.roping.Ropees.Count >= limit)
                {
                    __result = false;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                Invoker inv = InvokerFor(__instance.GetType());
                if (inv == null || inv.ShouldRope == null || inv.FindDistant == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Thing found = null;
                JobDriver_RopeToDestination previous = currentDriver;
                currentDriver = __instance;
                try
                {
                    found = GenClosest.ClosestThingReachable(
                        pawn.Position, pawn.Map, ThingRequest.ForGroup(ThingRequestGroup.Pawn),
                        PathEndMode.Touch, TraverseParms.For(pawn), 10f, (Thing t) => AnimalValidator(t));
                }
                finally { currentDriver = previous; }

                if (found == null) found = inv.FindDistant(__instance);
                if (found != null)
                {
                    __instance.job.SetTarget(TargetIndex.A, found);
                    __result = true;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                __result = false;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return true;
            }
        }

        // 不捕获任何变量 ⇒ 编译器缓存成静态单例委托，每次调用零分配。
        private static bool AnimalValidator(Thing thing)
        {
            validatorCalls++;
            Pawn animal = thing as Pawn;
            if (animal == null) return false;
            JobDriver_RopeToDestination driver = currentDriver;
            if (driver == null) return false;
            Invoker inv = InvokerFor(driver.GetType());
            if (inv == null || inv.ShouldRope == null) return false;
            return inv.ShouldRope(driver, animal);
        }

        private static Invoker InvokerFor(Type t)
        {
            if (t == null) return null;
            if (invoker != null && invokerType == t) return invoker;
            Invoker built = BuildInvoker(t);
            if (built == null) return null;
            invokerType = t;
            invoker = built;
            return built;
        }

        private static Invoker BuildInvoker(Type t)
        {
            try
            {
                MethodInfo core = typeof(G9028).GetMethod("BuildInvokerCore",
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (core == null) return null;
                return (Invoker)core.MakeGenericMethod(t).Invoke(null, null);
            }
            catch (Exception) { return null; }
        }

        
        private static Invoker BuildInvokerCore<T>() where T : JobDriver_RopeToDestination
        {
            try
            {
                const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo should = typeof(T).GetMethod(
                    "ShouldOpportunisticallyRopeAnimal", Any, null, new[] { typeof(Pawn) }, null);
                MethodInfo distant = typeof(T).GetMethod(
                    "FindDistantAnimalToRope", Any, null, Type.EmptyTypes, null);
                if (should == null || distant == null) return null;
                Func<T, Pawn, bool> s = (Func<T, Pawn, bool>)Delegate.CreateDelegate(
                    typeof(Func<T, Pawn, bool>), should);
                Func<T, Thing> d = (Func<T, Thing>)Delegate.CreateDelegate(
                    typeof(Func<T, Thing>), distant);
                Invoker v = new Invoker();
                v.ShouldRope = delegate (JobDriver_RopeToDestination inst, Pawn p) { return s((T)inst, p); };
                v.FindDistant = delegate (JobDriver_RopeToDestination inst) { return d((T)inst); };
                return v;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G9028 hits=" + hits + " fallbacks=" + guardedFallbacks + " validatorCalls=" + validatorCalls;
        }
    }
}
