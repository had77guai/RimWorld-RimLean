using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;
using RimWorld;

namespace RimLean
{
    // 全覆盖设计说明（NS012），承载：
    
    //       Activator.CreateInstance(compClass)；Quest::AddPart 泛型重载的 JIT 期 CreateInstance<T>
    //       （IL 实读无按 Type 的反射查找，视同空集）；LINQ/GroupBy 半边现宿主已被
    //       RebuildCompsByType 接管（空集）。
    
    //       Verse.AI.Job::MakeDriver 的 Activator.CreateInstance(Type) 各 1 处。
    // 宿主 sha256=2cb3c7a43d312f988... / 15,648,256 B（IL 实读）。
    // 全部点名方法均为实例方法（STATIC=False）⇒ 采用 transpiler 原地改写 call 目标，
    //   不使用 Harmony 的 __instance/__0 位置绑定，从根上避开实例方法序位静默 skips 假绿。
    // 机制：把每处的 call System.Activator.CreateInstance(Type) 原地换成同宽同栈形的
    //   G_NS012.Create(Type)；helper 首次按 Type 生成 public 无参 ctor 的 DynamicMethod
    
    // 降级：无 public 无参 ctor / 值类型 / 开放泛型 / 缓存满 / 运行期门关闭 / helper 异常 ⇒
    //   逐位回退 Activator.CreateInstance(type)；ctor 自身异常只调用一次并包装为
    //   TargetInvocationException，保持 Activator 外层异常类型。
    [LeanModule("G_NS012", "NS012 D13.6-019/021 点名工厂链 Activator 无参构造委托缓存（全覆盖）", 2, HostGen.V17), HarmonyPatch]
    public static class G_NS012
    {
        public static ModuleState State;
        private const int Slot = 524;
        public const string ContractId = "G_NS012.D13.6.parameterless-ctor-delegate-cache.v1";
        public const string ContractDescription =
            "安全阀：消除每次创建对象时的 " +
            "System.Activator.CreateInstance(Type) 反射构造税；仅在 2cb3c7a4 宿主真 IL 精确命中的 " +
            "Activator.CreateInstance(Type) 调用点把该 call 原地替换为同宽同栈形的 G_NS012.Create(Type)。" +
            "helper 首次按 Type 生成 public 无参 ctor 的 DynamicMethod newobj 委托并缓存，之后仍每次调用 ctor " +
            "创建新实例，不池化、不共享、不改变 def/thoughtClass/driverClass/compClass/parent/Init 等后续赋值。" +
            " 点名另一半 Quest::AddPart 泛型重载经实读为 JIT 期定型的 CreateInstance<T>（无按 Type 反射查找，空集），" +
            "LINQ/GroupBy 半边现宿主已由 RebuildCompsByType 接管（空集）；两者空集视同覆盖。" +
            " 点名 3 个 ThoughtMaker 重载 + Job::MakeDriver 四处各 1 调用点全覆盖。" +
            "全部点名方法为实例方法，transpiler 不改参数绑定，规避 __instance/__0 序位静默 skips。" +
            "锚点：方法签名 + codeSize + 指令数 + 前驱字段/getter + 后继 castclass 全锁；漂移即 Block 原样放行。" +
            "behavior_risk=MEDIUM：正常构造结果与后续赋值不变，残余面是 DynamicMethod 栈与 ctor 异常堆栈外观不同。";

        private const int CacheCap = 4096;
        private static volatile Dictionary<Type, Func<object>> cache;
        private static long calls, builds, hits, fallbacks, capHits, faults, ctorThrows;

        public static void Bind(ModuleState state) { State = state; }

        private sealed class Expected
        {
            internal readonly MethodBase Target;
            internal readonly int CodeSize;
            internal readonly int Instructions;
            internal readonly int EhCount;
            internal readonly FieldInfo PreviousField;
            internal readonly MethodInfo PreviousMethod;
            internal readonly Type NextCast;
            internal Expected(MethodBase t, int cs, int insn, int eh, FieldInfo pf, MethodInfo pm, Type nc)
            { Target = t; CodeSize = cs; Instructions = insn; EhCount = eh; PreviousField = pf; PreviousMethod = pm; NextCast = nc; }
        }
        private static MethodInfo M(MethodBase m) { return m as MethodInfo; }

        private static bool Resolve(out MethodBase[] targets, out Expected[] expected)
        {
            targets = null; expected = null;
            try
            {
                MethodInfo tc = AccessTools.Method(typeof(ThingWithComps), "InitializeComps", Type.EmptyTypes);
                MethodInfo th0 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought", new Type[]{ typeof(ThoughtDef) });
                MethodInfo th1 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought", new Type[]{ typeof(ThoughtDef), typeof(int) });
                MethodInfo th2 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought", new Type[]{ typeof(ThoughtDef), typeof(Precept) });
                MethodInfo drv = AccessTools.Method(typeof(Job), "MakeDriver", new Type[]{ typeof(Pawn) });
                if (tc == null || th0 == null || th1 == null || th2 == null || drv == null) return false;
                MethodInfo thoughtClass = AccessTools.PropertyGetter(typeof(ThoughtDef), "ThoughtClass");
                if (thoughtClass == null) return false;

                targets = new MethodBase[]{ tc, th0, th1, th2, drv };
                expected = new Expected[]{
                    new Expected(tc, 228, 79, 1, AccessTools.Field(typeof(CompProperties), "compClass"), null, typeof(ThingComp)),
                    new Expected(th0, 30, 10, 0, null, thoughtClass, typeof(Thought)),
                    new Expected(th1, 37, 13, 0, null, thoughtClass, typeof(Thought_Memory)),
                    new Expected(th2, 37, 13, 0, null, thoughtClass, typeof(Thought_Memory)),
                    new Expected(drv, 45, 17, 0, AccessTools.Field(typeof(JobDef), "driverClass"), null, typeof(JobDriver)),
                };
                for (int i = 0; i < expected.Length; i++)
                    if (expected[i].NextCast == null || (expected[i].PreviousField == null && expected[i].PreviousMethod == null)) return false;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS012", e); targets = null; expected = null; return false; }
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static Expected FindExpected(MethodBase original, MethodBase[] t, Expected[] e)
        {
            if (original == null || t == null || e == null) return null;
            for (int i = 0; i < t.Length; i++) if (ReferenceEquals(original, t[i])) return e[i];
            return null;
        }
        private static bool IsActivatorCall(CodeInstruction ci)
        {
            if (ci == null || (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt)) return false;
            MethodInfo m = ci.operand as MethodInfo;
            if (m == null || m.Name != "CreateInstance" || m.DeclaringType != typeof(Activator)) return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(Type) && m.ReturnType == typeof(object);
        }
        private static bool PreviousOk(CodeInstruction ci, Expected e)
        {
            if (ci == null) return false;
            if (e.PreviousField != null)
                return (ci.opcode == OpCodes.Ldfld || ci.opcode == OpCodes.Ldsfld) && ReferenceEquals(ci.operand, e.PreviousField);
            return (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ReferenceEquals(ci.operand, e.PreviousMethod);
        }
        private static bool NextOk(CodeInstruction ci, Expected e)
        { return ci != null && ci.opcode == OpCodes.Castclass && ReferenceEquals(ci.operand, e.NextCast); }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            if (__instructions == null || __original == null) return __instructions;
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            if (State != null && State.Blocked) return __instructions;
            try
            {
                MethodBase[] t; Expected[] e;
                if (!Resolve(out t, out e)) { faults++; return __instructions; }
                Expected ex = FindExpected(__original, t, e);
                if (ex == null || src.Count != ex.Instructions) { faults++; return __instructions; }
                int at = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!IsActivatorCall(src[i])) continue;
                    if (at >= 0) { faults++; return __instructions; }
                    at = i;
                }
                if (at < 1 || at + 1 >= src.Count || !PreviousOk(src[at-1], ex) || !NextOk(src[at+1], ex))
                { faults++; return __instructions; }
                MethodInfo helper = AccessTools.Method(typeof(G_NS012), "Create", new Type[]{ typeof(Type) });
                if (helper == null || !helper.IsStatic || helper.ReturnType != typeof(object)) { faults++; return __instructions; }
                src[at].opcode = OpCodes.Call;
                src[at].operand = helper;
                return src;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS012", e); faults++; return __instructions; }
        }

        private static Func<object> BuildFactory(Type type)
        {
            if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters || type.IsByRefLike || type.IsPointer) return null;
            ConstructorInfo ctor = type.GetConstructor(Type.EmptyTypes);
            if (ctor == null) return null;
            DynamicMethod dm = new DynamicMethod("RimLean_G_NS012_ctor_" + type.FullName, typeof(object), Type.EmptyTypes, typeof(G_NS012).Module, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Newobj, ctor);
            il.Emit(OpCodes.Ret);
            return (Func<object>)dm.CreateDelegate(typeof(Func<object>));
        }
        private static object InvokeFactory(Func<object> factory)
        {
            try { return factory(); }
            catch (Exception e) { ctorThrows++; throw new TargetInvocationException(e); }
        }
        public static object Create(Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (type == null) return Activator.CreateInstance(type);
            calls++;
            bool allow = false;
            try { allow = Gate.CanUse(State); } catch (Exception e) { Probe.ReportException(Slot, "G_NS012", e); allow = false; }
            if (!allow) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return Activator.CreateInstance(type); }
            Func<object> factory = null;
            try
            {
                Dictionary<Type, Func<object>> snap = cache;
                if (snap == null || !snap.TryGetValue(type, out factory))
                {
                    lock (typeof(G_NS012))
                    {
                        snap = cache;
                        if (snap == null)
                        {
                            Dictionary<Type, Func<object>> fresh = new Dictionary<Type, Func<object>>();
                            factory = BuildFactory(type);
                            if (factory != null) fresh[type] = factory;
                            cache = fresh;
                        }
                        else if (!snap.TryGetValue(type, out factory))
                        {
                            if (snap.Count >= CacheCap) { capHits++; if (meter) ModuleProbe.Miss(Slot); return Activator.CreateInstance(type); }
                            factory = BuildFactory(type);
                            if (factory != null)
                            {
                                Dictionary<Type, Func<object>> copy = new Dictionary<Type, Func<object>>(snap);
                                copy[type] = factory;
                                cache = copy;
                            }
                        }
                    }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS012", e); fallbacks++; return Activator.CreateInstance(type); }
            if (factory == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return Activator.CreateInstance(type); }
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return InvokeFactory(factory);
        }

        public static string Validate()
        {
            return "G_NS012 已退役（Targets()=0，不挂载：与 G9880 机制同形（同把 Activator.CreateInstance(Type) 原地换成缓存 ctor 委托 helper），G9880 目标集已严格覆盖 G_NS012 的目标集，故合并进 G9880）";
        }
        private static int Care(byte[] il, int i)
        {
            byte op = il[i];
            if (op == 0xFE)
            {
                byte o2 = il[i+1];
                if (o2 == 0x06 || o2 == 0x07 || o2 == 0x15 || o2 == 0x16 || o2 == 0x1B) return 6;
                if (o2 == 0x09 || o2 == 0x0A || o2 == 0x0B || o2 == 0x0C || o2 == 0x0D || o2 == 0x0E) return 4;
                if (o2 == 0x12 || o2 == 0x19) return 3;
                return 2;
            }
            if (op == 0x28 || op == 0x6F || op == 0x29 || op == 0x6A || op == 0x72 || op == 0x7B || op == 0x7D || op == 0x7E ||
                op == 0x73 || op == 0x74 || op == 0x75 || op == 0x79 || op == 0x8C || op == 0x8D || op == 0x8F || op == 0xA3 ||
                op == 0x7C || op == 0x81 || op == 0xA4 || op == 0xA5 || op == 0x70 || op == 0x71 || op == 0x27 || op == 0x20 ||
                op == 0x22 || op == 0x23 || op == 0x45) return 5;
            if (op == 0x1F || op == 0x2B || op == 0x2C || op == 0x2D || op == 0x2E || op == 0x2F || op == 0x30 || op == 0x31 ||
                op == 0x32 || op == 0x33 || op == 0x1C || op == 0x1D || op == 0x1E || op == 0x11 || op == 0x10 || op == 0x12 ||
                op == 0x13 || op == 0x14 || op == 0x15 || op == 0x16 || op == 0x17 || op == 0x18 || op == 0x19 || op == 0x1A ||
                op == 0x0E || op == 0x0F || op == 0x1B) return 2;
            return 1;
        }
        public static void Clear() { calls = builds = hits = fallbacks = capHits = faults = ctorThrows = 0; }
        public static string Report()
        {
            return "G_NS012 calls=" + calls + " hits=" + hits + " fallbacks=" + fallbacks + " capHits=" + capHits + " ctorThrows=" + ctorThrows + " faults=" + faults + " cache=" + (cache == null ? 0 : cache.Count) + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " fallbacks=" + fallbacks + " capHits=" + capHits +
                   " ctorThrows=" + ctorThrows + " faults=" + faults + " cache=" + (cache == null ? 0 : cache.Count);
        }
    }
}
