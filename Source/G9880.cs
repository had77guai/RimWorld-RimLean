

//
// 1.7 真 IL（宿主 sha256=11d7c9faf52be22933da840d906b1af7b48f7ea574a886c045b1fb12bd366124，

//   ThingMaker.MakeThing(ThingDef,ThingDef)             272B/121 指令，Activator.CreateInstance(Type) ×1 @ idx108
//   Job.MakeDriver(Pawn)                                45B/ 17 指令，Activator.CreateInstance(Type) ×1 @ idx3
//   HediffMaker.MakeHediff(HediffDef,Pawn,BodyPartRecord)98B/ 35 指令，Activator.CreateInstance(Type) ×1 @ idx17
//   ThoughtMaker.MakeThought(ThoughtDef)                30B/ 10 指令，Activator.CreateInstance(Type) ×1 @ idx2
//   ThoughtMaker.MakeThought(ThoughtDef,Precept)        37B/ 13 指令，Activator.CreateInstance(Type) ×1 @ idx2
//   ThoughtMaker.MakeThought(ThoughtDef,int)            37B/ 13 指令，Activator.CreateInstance(Type) ×1 @ idx2
//   ThingWithComps.InitializeComps()                   228B/ 79 指令，Activator.CreateInstance(Type) ×1 @ idx19
//   HediffWithComps.InitializeComps()                  181B/ 64 指令，Activator.CreateInstance(Type) ×1 @ idx18
//
// 机制：只在上述精确调用点把 System.Activator.CreateInstance(Type) 原地改成同宽同栈形的

// 之后按 Type 引用缓存 Func<object>；ctor 仍然每次执行，绝不池化/共享实例。
// 找不到 public 无参 ctor、值类型、开放泛型、缓存满或运行期门关闭时逐位回退 Activator。
// ctor 抛异常时只调用一次，并包装成 Activator 原有的 TargetInvocationException 语义。
//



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
    [LeanModule("G9880", "Thing/Hediff/Thought/Comp 无参构造委托缓存，保留每次新实例与 Activator 回退", 2, HostGen.V17), HarmonyPatch]
    public static class G9880
    {
        public static ModuleState State;
        private const int Slot = 517;
        public const string ContractId = "G9880.D13.6.parameterless-constructor-delegate-cache.v1";

        // 合同首句：本模块消除 D13.6 所列工厂链每次创建对象时的 Activator 无参反射构造税。
        public const string ContractDescription =
            "安全阀：本模块消除" +
            "工厂链中每次创建对象时的 System.Activator.CreateInstance(Type) 反射构造税；" +
            "仅在 1.7 真 IL 精确命中的八个无参构造调用点，把该 call 原地替换为同宽同栈形的 G9880.Create(Type)。" +
            "helper 首次按 Type 生成 public 无参 ctor 的 DynamicMethod newobj 委托并缓存，之后仍每次调用 ctor 创建新实例，" +
            "不池化、不共享对象、不改变 def/stuff/pawn/part/loadID/Init/PostMake 等后续赋值。" +
            "1.7 锚：MakeThing 272/121、MakeDriver 45/17、MakeHediff 98/35、MakeThought 30/10 与 37/13×2、" +
            "ThingWithComps.InitializeComps 228/79、HediffWithComps.InitializeComps 181/64；八处 CreateInstance(Type) 各恰1次，" +
            "并锁死调用下标、前驱字段/getter 与后续 castclass。签名/codeSize/指令数/EH/调用点漂移即 Block。" +
            "运行期 Gate.CanUse 假、State.Blocked、缓存满、非 public 无参 ctor、值类型、开放泛型或 helper 异常时回退原 Activator；" +
            "ctor 本身抛异常不重试、不二次构造，只包装为 TargetInvocationException，保持 Activator 的外层异常类型。" +
            "Transpiler 在 Patch 期只查 State.Blocked，不查 Active；Active 门下沉到运行期 helper，避免装成空补丁。" +
            "锚点找不到/不唯一/前驱或后继不符/任何转译异常一律原样返回未改指令，即 NOP 放行。" +
            "覆盖： 三个 ThoughtMaker 重载与旁路 Job.MakeDriver 全覆盖；" +
            "/#00026 仅覆盖 Thing/Hediff 本体及 Thing/HediffComp 无参构造链，ScribeExtractor 带参构造、" +
            "调试闭包、GameCondition/Letter/WeatherEvent/Tale 等旁路未覆盖，故这两条仍按部分覆盖处理、暂列待办。" +
            "与 G462 目标相同但机制不同：G462 处理 compsByType 的 LINQ/重建字典，本模块只替换 Activator 调用；" +
            "当前 1.7 上 G462 保持不变。旧 LINQ 实现下本模块 codeSize/指令数锚会先 Block，不会带着未知形态硬改。" +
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
            internal readonly int CallIndex;
            internal readonly FieldInfo PreviousField;
            internal readonly MethodInfo PreviousMethod;
            internal readonly Type NextCast;

            internal Expected(MethodBase target, int codeSize, int instructions, int ehCount, int callIndex,
                              FieldInfo previousField, MethodInfo previousMethod, Type nextCast)
            {
                Target = target;
                CodeSize = codeSize;
                Instructions = instructions;
                EhCount = ehCount;
                CallIndex = callIndex;
                PreviousField = previousField;
                PreviousMethod = previousMethod;
                NextCast = nextCast;
            }
        }

        private static MethodInfo M(MethodBase m) { return m as MethodInfo; }

        private static bool Resolve(out MethodBase[] targets, out Expected[] expected)
        {
            targets = null;
            expected = null;
            try
            {
                MethodInfo mk = AccessTools.Method(typeof(ThingMaker), "MakeThing",
                    new Type[] { typeof(ThingDef), typeof(ThingDef) });
                MethodInfo job = AccessTools.Method(typeof(Job), "MakeDriver", new Type[] { typeof(Pawn) });
                MethodInfo hd = AccessTools.Method(typeof(HediffMaker), "MakeHediff",
                    new Type[] { typeof(HediffDef), typeof(Pawn), typeof(BodyPartRecord) });
                MethodInfo th0 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought", new Type[] { typeof(ThoughtDef) });
                MethodInfo th1 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought",
                    new Type[] { typeof(ThoughtDef), typeof(Precept) });
                MethodInfo th2 = AccessTools.Method(typeof(ThoughtMaker), "MakeThought",
                    new Type[] { typeof(ThoughtDef), typeof(int) });
                MethodInfo tc = AccessTools.Method(typeof(ThingWithComps), "InitializeComps", Type.EmptyTypes);
                MethodInfo hc = AccessTools.Method(typeof(HediffWithComps), "InitializeComps", Type.EmptyTypes);
                if (mk == null || job == null || hd == null || th0 == null || th1 == null || th2 == null || tc == null || hc == null)
                    return false;

                MethodInfo thoughtClass = AccessTools.PropertyGetter(typeof(ThoughtDef), "ThoughtClass");
                if (thoughtClass == null) return false;

                targets = new MethodBase[] { mk, job, hd, th0, th1, th2, tc, hc };
                expected = new Expected[]
                {
                    new Expected(mk, 272, 121, 0, 108,
                        AccessTools.Field(typeof(ThingDef), "thingClass"), null, typeof(Thing)),
                    new Expected(job, 45, 17, 0, 3,
                        AccessTools.Field(typeof(JobDef), "driverClass"), null, typeof(JobDriver)),
                    new Expected(hd, 98, 35, 0, 17,
                        AccessTools.Field(typeof(HediffDef), "hediffClass"), null, typeof(Hediff)),
                    new Expected(th0, 30, 10, 0, 2, null, thoughtClass, typeof(Thought)),
                    new Expected(th1, 37, 13, 0, 2, null, thoughtClass, typeof(Thought_Memory)),
                    new Expected(th2, 37, 13, 0, 2, null, thoughtClass, typeof(Thought_Memory)),
                    new Expected(tc, 228, 79, 1, 19,
                        AccessTools.Field(typeof(CompProperties), "compClass"), null, typeof(ThingComp)),
                    new Expected(hc, 181, 64, 1, 18,
                        AccessTools.Field(typeof(HediffCompProperties), "compClass"), null, typeof(HediffComp)),
                };
                for (int i = 0; i < expected.Length; i++)
                    if (expected[i].PreviousField == null && expected[i].PreviousMethod == null)
                        return false;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9880", e);
                targets = null;
                expected = null;
                return false;
            }
        }

        public static MethodBase[] Targets()
        {
            MethodBase[] targets;
            Expected[] expected;
            return Resolve(out targets, out expected) ? targets : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static Expected FindExpected(MethodBase original, MethodBase[] targets, Expected[] expected)
        {
            if (original == null || targets == null || expected == null) return null;
            for (int i = 0; i < targets.Length; i++)
                if (ReferenceEquals(original, targets[i])) return expected[i];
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
                return (ci.opcode == OpCodes.Ldfld || ci.opcode == OpCodes.Ldsfld) &&
                       ReferenceEquals(ci.operand, e.PreviousField);
            return (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) &&
                   ReferenceEquals(ci.operand, e.PreviousMethod);
        }

        private static bool NextOk(CodeInstruction ci, Expected e)
        {
            return ci != null && ci.opcode == OpCodes.Castclass && ReferenceEquals(ci.operand, e.NextCast);
        }

        // 普通方法，不用 yield：任何失败都把原指令序列原封不动交回，绝不能交空序列。
        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original,
                                                                IEnumerable<CodeInstruction> __instructions)
        {
            if (__instructions == null || __original == null) return __instructions;
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            // Patch 期 Active 恒 false；这里只尊重显式 Block，运行期门在 Create()。
            if (State != null && State.Blocked) return __instructions;
            try
            {
                MethodBase[] targets;
                Expected[] expected;
                if (!Resolve(out targets, out expected)) { faults++; return __instructions; }
                Expected e = FindExpected(__original, targets, expected);
                if (e == null || src.Count != e.Instructions) { faults++; return __instructions; }

                int at = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!IsActivatorCall(src[i])) continue;
                    if (at >= 0) { faults++; return __instructions; }
                    at = i;
                }
                if (at != e.CallIndex || at < 1 || at + 1 >= src.Count ||
                    !PreviousOk(src[at - 1], e) || !NextOk(src[at + 1], e))
                {
                    faults++;
                    return __instructions;
                }

                MethodInfo helper = AccessTools.Method(typeof(G9880), "Create", new Type[] { typeof(Type) });
                if (helper == null || !helper.IsStatic || helper.ReturnType != typeof(object))
                {
                    faults++;
                    return __instructions;
                }

                // 保留 CodeInstruction 对象本身，任何指向原 call 的 label/分支仍保持对象身份。
                src[at].opcode = OpCodes.Call;
                src[at].operand = helper;
                return src;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9880", e);
                faults++;
                return __instructions;
            }
        }

        private static Func<object> BuildFactory(Type type)
        {
            if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters ||
                type.IsByRefLike || type.IsPointer)
                return null;
            ConstructorInfo ctor = type.GetConstructor(Type.EmptyTypes);
            if (ctor == null) return null;

            DynamicMethod dm = new DynamicMethod("RimLean_G9880_ctor_" + type.FullName,
                typeof(object), Type.EmptyTypes, typeof(G9880).Module, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Newobj, ctor);
            il.Emit(OpCodes.Ret);
            return (Func<object>)dm.CreateDelegate(typeof(Func<object>));
        }

        private static object InvokeFactory(Func<object> factory)
        {
            try
            {
                return factory();
            }
            catch (Exception e)
            {
                // Activator.CreateInstance(Type) 对 ctor 内部异常的外层类型是 TargetInvocationException。
                // 不重试 ctor，避免副作用/随机数/ID 消耗两次。
                ctorThrows++;
                throw new TargetInvocationException(e);
            }
        }

        
        public static object Create(Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (type == null) return Activator.CreateInstance(type);
            calls++;
            bool allow = false;
            try { allow = Gate.CanUse(State); }
            catch (Exception e) { Probe.ReportException(Slot, "G9880", e); allow = false; }
            if (!allow)
            {
                fallbacks++;
                if (meter) ModuleProbe.Fallback(Slot);
                return Activator.CreateInstance(type);
            }

            Func<object> factory = null;
            try
            {
                Dictionary<Type, Func<object>> snap = cache;
                if (snap == null || !snap.TryGetValue(type, out factory))
                {
                    // 读侧无锁；只在首次 Type 出现时复制发布，避免每对象创建都抢锁。
                    lock (typeof(G9880))
                    {
                        snap = cache;
                        if (snap == null) snap = new Dictionary<Type, Func<object>>();
                        if (!snap.TryGetValue(type, out factory))
                        {
                            if (snap.Count >= CacheCap)
                            {
                                capHits++;
                            }
                            else
                            {
                                factory = BuildFactory(type);
                                builds++;
                                Dictionary<Type, Func<object>> next = new Dictionary<Type, Func<object>>(snap);
                                next[type] = factory;
                                cache = next;
                            }
                        }
                    }
                }
                if (factory != null) { hits++; if (meter) ModuleProbe.Hit(Slot); }
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G9880.构造委托缓存/" + Gate.Desc(e)); } catch { }
                fallbacks++;
                return Activator.CreateInstance(type);
            }

            if (factory == null)
            {
                fallbacks++;
                if (meter) ModuleProbe.Miss(Slot);
                return Activator.CreateInstance(type);
            }
            // ctor 异常不落入上面的缓存 catch，绝不二次构造。
            return InvokeFactory(factory);
        }

        public sealed class ProbeCtor
        {
            public int Value;
            public ProbeCtor() { Value = 17; }
        }

        public abstract class AbstractProbe { }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9880要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9880宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证";
            if (S062IlScan.OpcodeTableEntries < 200) return "G9880 IL 解码器未就绪";

            MethodBase[] targets;
            Expected[] expected;
            if (!Resolve(out targets, out expected)) return "G9880目标签名解析失败";
            if (targets.Length != 8 || expected.Length != 8) return "G9880目标数不是8";
            if (AccessTools.Method(typeof(Activator), "CreateInstance", new Type[] { typeof(Type) }) == null)
                return "G9880 Activator.CreateInstance(Type) 缺失";
            if (AccessTools.Method(typeof(G9880), "Create", new Type[] { typeof(Type) }) == null)
                return "G9880 helper Create(Type) 缺失";

            for (int i = 0; i < targets.Length; i++)
            {
                MethodBase m = targets[i];
                Expected e = expected[i];
                if (S062IlScan.CodeSize(m) != e.CodeSize || S062IlScan.CountInstructions(m) != e.Instructions)
                    return "G9880锚点失败：" + m.DeclaringType.FullName + "::" + m.Name + " codeSize/指令数漂移";
                if (S062IlScan.CountCall(m, "CreateInstance", "Activator") != 1)
                    return "G9880锚点失败：" + m.DeclaringType.FullName + "::" + m.Name + " CreateInstance 计数不是1";
                MethodBody body = m.GetMethodBody();
                if (body == null || body.ExceptionHandlingClauses.Count != e.EhCount)
                    return "G9880锚点失败：" + m.DeclaringType.FullName + "::" + m.Name + " EH 形态漂移";
            }

            try
            {
                Func<object> probe = BuildFactory(typeof(ProbeCtor));
                if (probe == null) return "G9880自测失败：public 无参 ctor 未生成委托";
                object made = probe();
                if (!(made is ProbeCtor) || ((ProbeCtor)made).Value != 17)
                    return "G9880自测失败：DynamicMethod newobj 结果不符";
                if (BuildFactory(typeof(AbstractProbe)) != null)
                    return "G9880自测失败：抽象类不应生成构造委托";
            }
            catch (Exception e)
            {
                return "G9880自测异常：" + Gate.Desc(e);
            }

            if (AccessTools.Method(typeof(ThingMaker), "MakeThing_G9880_Fabricated",
                    new Type[] { typeof(ThingDef), typeof(ThingDef) }) != null)
                return "G9880负对照失败：伪造方法竟存在";
            return null;
        }

        public static void Clear()
        {
            calls = builds = hits = fallbacks = capHits = faults = ctorThrows = 0;
            lock (typeof(G9880)) cache = new Dictionary<Type, Func<object>>();
        }

        public static string Report()
        {
            return "G9880 calls=" + calls + " builds=" + builds + " hits=" + hits + " fallbacks=" + fallbacks + " capHits=" + capHits + " faults=" + faults + " ctorThrows=" + ctorThrows + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Diagnostics()
        {
            int n = cache == null ? 0 : cache.Count;
            return "G9880 calls=" + calls + " builds=" + builds + " hits=" + hits +
                   " fallbacks=" + fallbacks + " capHits=" + capHits + " faults=" + faults +
                   " ctorThrows=" + ctorThrows + " cachedTypes=" + n + " targets=" + Targets().Length;
        }
    }
}

// ── manifest 尾注（统一接线；本文件不改正式清单）────────────────────────
// Id: G9880
// ContractId: G9880.D13.6.parameterless-constructor-delegate-cache.v1
// Bind: RimLean.G9880.Bind(ModuleState)
// Targets: RimLean.G9880.Targets() / [HarmonyTargetMethods]
//   -> Verse.ThingMaker::MakeThing(ThingDef,ThingDef) [272B/121, call idx108]
//   -> Verse.AI.Job::MakeDriver(Pawn) [45B/17, call idx3]
//   -> Verse.HediffMaker::MakeHediff(HediffDef,Pawn,BodyPartRecord) [98B/35, call idx17]
//   -> RimWorld.ThoughtMaker::MakeThought(ThoughtDef) [30B/10, call idx2]
//   -> RimWorld.ThoughtMaker::MakeThought(ThoughtDef,Precept) [37B/13, call idx2]
//   -> RimWorld.ThoughtMaker::MakeThought(ThoughtDef,int) [37B/13, call idx2]
//   -> Verse.ThingWithComps::InitializeComps() [228B/79, EH1, call idx19]
//   -> Verse.HediffWithComps::InitializeComps() [181B/64, EH1, call idx18]
// Transpiler: Activator.CreateInstance(Type) -> G9880.Create(Type)，同宽同栈形；失败原样放行
// RuntimeGate: Gate.CanUse/Blocked/缓存满/无 public 无参 ctor => Activator 回退；ctor 异常不重试
// Validate: 八个目标签名+codeSize+指令数+EH+CreateInstance计数+自测+负对照；纯静态
// BehaviorRisk: MEDIUM（正常结果不变；DynamicMethod/异常堆栈外观不同）



// Clear: RimLean.G9880.Clear()
