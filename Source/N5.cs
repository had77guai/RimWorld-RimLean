// N5 · HealthTick 空转早退
// 条目：D2.5-G11-002（检索复核结论）
// 合同：N5.A0.hediff-tick-noop.v1
//
// ══ 一、原结论与本模块复核的差异（先读这里） ═══════════════════════════
// 30 代原文断言「vanilla 无任何 hediff 子类 override Tick()」，据此认为 HealthTick
// 的循环体本身是空的。本模块用反射探针实测 Assembly-CSharp 全部类型
//（探针与原始输出见 evidence\N5\probe-output.txt、
//  evidence\N5\probe-output2.txt），逐条拆开：
//


//       Verse.HediffWithComps（L199722 类 / L199923-199937 方法）覆盖了 PostTick：
//           public override void PostTick()









//       实测 51 个 Hediff 派生类：有效 PostTick 落到 Verse.Hediff 空体的只有 14 个，
//       其余 37 个（含 Hediff_Injury / Hediff_Pregnant / Hediff_AddedPart / Hediff_Implant /
//       Hediff_Addiction / HediffWithComps 自身等）继承链上的有效落点都是
//       HediffWithComps 的上述非空实现。
//   (3) 「基类 Hediff.Tick 与 Hediff.PostTick 均为空体」成立：反射实测 IL 各 1 字节 [2A]。
//   (4) 「两次列表复制 + O(n²) Contains」成立（L217621-217623、L217626）。
//   (5) TickInterval/PostTickInterval 与 Tick/PostTick 是两套不同的虚方法：
//       基类 TickInterval IL=1019 字节（非空），19 个类型覆盖 TickInterval、
//       9 个覆盖 PostTickInterval。故 HealthTickInterval 不在本模块改造范围内。
//       〔勘误（2026-09-28）：本行原写「21 个」，二次审验重跑探针实测
//         override void TickInterval(int) 覆盖数 = 19（与早期基线 probe-output.txt


//
// 复核总结：结构性浪费存在，但「循环体本身是空的」这句被推翻。因此本模块
// 不能无条件跳过，必须当场逐个 hediff 实例判定 Tick/PostTick 的最终落点是否
// 为空体；只要有一个非空，立刻走原路径。
//
// ══ 二、源码依据（Assembly-CSharp 程序集） ══════════════════
//   L194433        public class Hediff : IExposable, ILoadReferenceable
//   L194852-194854 public virtual void Tick() { }（空体）
//   L195052-195054 public virtual void PostTick() { }（空体）
//   L194856-195050 TickInterval(int delta)：非空
//   L195056-195058 PostTickInterval(int delta)：空体
//   L199722        public class HediffWithComps : Hediff
//   L199923-199937 HediffWithComps.PostTick()：非空（CompPostTick 累积 severityAdjustment）
//   L199939-199953 HediffWithComps.PostTickInterval(int)：非空
//   L204769        public class HediffSet : IExposable

//   L216640        public HediffSet hediffSet;（Pawn_HealthTracker 字段）



//   L216861-216873 RemoveHediff：hediffSet.hediffs.Remove(hediff) ... 末尾 tmpRemovedHediffs.Add(hediff)
//   L217615-217660 public void HealthTick()：

//       L217621  tmpRemovedHediffs.Clear();                       // 第 1 次 Clear
//       L217622  tmpHediffs.Clear();                              // 第 2 次 Clear
//       L217623  tmpHediffs.AddRange(hediffSet.hediffs);          // 整表复制
//       L217624  foreach (Hediff tmpHediff in tmpHediffs)
//       L217626      if (tmpRemovedHediffs.Contains(tmpHediff)) continue;   // O(n²)




//   L208919        Verse.Pawn protected override void Tick()
//   L208956        health.HealthTick();（每 tick 一次）
//   L209019        health.HealthTickInterval(delta);（Pawn.TickInterval，L208999）
//   L217662-217698 HealthTickInterval(int)：结构对称但调用 TickInterval/PostTickInterval，另有后续逻辑
//   L254828        patient.health.HealthTickInterval(1);（Tend 单次驱动）
//
// ══ 三、拦截点 ═══════════════════════════════════════════════════════════
//   单点 transpiler：Verse.Pawn_HealthTracker.HealthTick()

//   重定向到 N5.InvokeTick / N5.InvokePostTick。
//   两个 Invoke 内部对当前 hediff 实例的运行时类型做落点核验：
//     落点仍是 Verse.Hediff 的空体 → 跳过（等效于调用什么都没做的空方法）
//     落点不是空体              → 调用原虚方法，一个参数不少、异常照抛
//       （异常由 HealthTick 自己的 catch 处理，L217635-217645）
//   tmpRemovedHediffs.Clear / tmpHediffs.Clear / AddRange / Contains /

//
// ══ 四、mod 兼容 ═════════════════════════════════════════════════════════
//   第三方 mod 只要给任何 Hediff 子类加了 override Tick() 或 PostTick()，
//   该类型的 Declared() 就不再返回 Verse.Hediff → 核验判为非空 → 走原路径。
//   核验结果按运行时类型缓存（Dictionary<Type,int>），一个类型只核一次。
//   此外 Watches() 把 Hediff / HediffWithComps / HediffSet / Pawn_HealthTracker /
//   HediffComp 全方法纳入依赖审计面，任一被第三方 patch 即触发 Gate 合同修订，
//   模块整体停用（ContractRevision 语义）。

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("N5", "HealthTick 空转早退", 2), HarmonyPatch]
    public static class N5
    {
        public static ModuleState State;
        public const string ContractId = "N5.A0.hediff-tick-noop.v1";
        // 人话四段式：改什么 / 好处 / 代价 / 安全网（\n 必须是转义字符，禁止真实换行）
        public const string ContractDescription = "改什么：游戏每帧都会把 pawn 身上全部伤病抄进一张临时名单，逐个通知它们「又过了一帧」，然后回头清掉该痊愈的。其中「通知」这一步，系统在最基础的伤病类型里写的是两个什么都不做的空方法。本模块在这趟遍历里先核实这个伤病类型的通知方法最终是否确实落在那两个空方法上，确认是的就跳过这一次通知，不是的原样执行。\n好处：理论上去掉一部分抄名单与逐个通知的固定动作；收益待测，本机没有实测毫秒数字，不对帧数作任何承诺。\n代价：本模块每次都要判定通知方法落在继承链的哪一环，这段判定本身是净开销；判定按类型缓存，同一类型之后不再重判。本机实测 vanilla 里 51 个伤病类型有 37 个的通知方法并不落在这两个空方法上，命中率天然偏低，收益为零不算意外。模块默认关闭，开启属于实验，没效果属正常。\n安全：只要判定结果不是「确定落在空方法」，一律恢复原方法调用，一个参数不少、异常照原样抛给游戏自己处理；读不到方法体按「不确定」处理，同样恢复原路，既不记故障也不发降级信。给伤病加了真实通知逻辑的第三方模组会被自动认出来并走原路；伤病自身的除名、死亡判定、传染与治疗流程一概不经过本模块。";

        // 宿主程序集指纹：Assembly-CSharp.dll（与 Core.cs 中 Gate 的已知宿主哈希同源）

        
        private const byte OpRet = 0x2A;

        private const int VerdictNoop = 1;
        private const int VerdictNotNoop = 2;

        private static MethodInfo tickMethod;
        private static MethodInfo postTickMethod;
        private static MethodInfo invokeTick;
        private static MethodInfo invokePostTick;

        // 运行时类型 -> 落点核验结论。写入后只读，Clear() 时整体丢弃。
        private static readonly Dictionary<Type, int> TickVerdict = new Dictionary<Type, int>();
        private static readonly Dictionary<Type, int> PostTickVerdict = new Dictionary<Type, int>();

        private static long invokes, noopSkips, calls, nonNoopTick, nonNoopPostTick;

        public static void Bind(ModuleState state) { State = state; }

        // ── 反射目标解析 ─────────────────────────────────────────────────
        private static void Resolve()
        {
            if (tickMethod != null) return;
            tickMethod = (MethodInfo)AccessTools.Method(typeof(Hediff), "Tick", Type.EmptyTypes);
            postTickMethod = (MethodInfo)AccessTools.Method(typeof(Hediff), "PostTick", Type.EmptyTypes);
            invokeTick = (MethodInfo)AccessTools.Method(typeof(N5), nameof(InvokeTick));
            invokePostTick = (MethodInfo)AccessTools.Method(typeof(N5), nameof(InvokePostTick));
            if (tickMethod == null) throw new MissingMethodException("N5 Hediff.Tick 签名缺失");
            if (postTickMethod == null) throw new MissingMethodException("N5 Hediff.PostTick 签名缺失");
            if (invokeTick == null) throw new MissingMethodException("N5.InvokeTick 缺失");
            if (invokePostTick == null) throw new MissingMethodException("N5.InvokePostTick 缺失");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { AccessTools.Method(typeof(Pawn_HealthTracker), "HealthTick", Type.EmptyTypes) };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 审计面：第三方动了这些类型上的任何方法 -> Gate 合同修订 -> 模块整体停用
        public static MethodBase[] Watches()
        {
            Resolve();
            List<MethodBase> methods = new List<MethodBase>();
            methods.AddRange(Gate.Methods(typeof(Hediff), typeof(HediffWithComps), typeof(HediffSet),
                typeof(Pawn_HealthTracker), typeof(HediffComp)));
            methods.Add(AccessTools.PropertyGetter(typeof(Hediff), "Severity"));
            methods.Add(AccessTools.PropertySetter(typeof(Hediff), "Severity"));
            methods.Add(AccessTools.PropertyGetter(typeof(Hediff), "ShouldRemove"));
            return methods.Where(m => m != null).Distinct().ToArray();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N5要求G0合同政策v2";
            // 宿主 DLL 必须是被认定过的那颗；GameHash 是 Gate 的常量
            if (Gate.HostGeneration != HostGen.V17) return "N5宿主代际未认证";
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 12（N5），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   两个执行路径 = 两个被重定向的调用点。⚠ `Recognize` 是两个落点内部的 helper，不单独插桩。
        private const int Slot = 12;

        // ── 落点核验 ─────────────────────────────────────────────────────
        
        // （中间若有别的 override，Declared 会先命中它）。
        
        private static bool Recognize(Hediff hediff, Dictionary<Type, int> table, string name)
        {
            if (hediff == null) return false;
            Type type = hediff.GetType();
            int verdict;
            if (table.TryGetValue(type, out verdict)) return verdict == VerdictNoop;
            verdict = VerdictNotNoop;
            try
            {
                MethodInfo declared = Declared(type, name);
                if (declared != null && declared.DeclaringType == typeof(Hediff))
                {
                    MethodBody body = declared.GetMethodBody();
                    byte[] il = body == null ? null : body.GetILAsByteArray();
                    if (il != null && il.Length == 1 && il[0] == OpRet && body.ExceptionHandlingClauses.Count == 0)
                        verdict = VerdictNoop;
                }
            }
            catch (Exception)
            {
                // 读不到方法体 -> 维持 VerdictNotNoop（不确定即保守）
                verdict = VerdictNotNoop;
            }
            table[type] = verdict;
            return verdict == VerdictNoop;
        }

        // 沿继承链向上找第一个 DeclaredOnly 声明的无参方法
        private static MethodInfo Declared(Type type, string name)
        {
            Type current = type;
            while (current != null)
            {
                MethodInfo m = current.GetMethod(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (m != null) return m;
                current = current.BaseType;
            }
            return null;
        }

        // ── 被重定向的调用点 ─────────────────────────────────────────────
        // 替代 HealthTick 体内的 tmpHediff.Tick()（L217632）。
        // 语义等价：落点为空体则什么都不做，否则原样调用。
        public static void InvokeTick(Hediff hediff)
        {
            // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 12（N5），从 ModuleProbe.Manifest[] 顺序实数得出。
            //   两个执行路径 = 两个被重定向的调用点（HealthTick 体内的 Tick / PostTick）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            invokes++;
            if (!Current(Gate.ContractRevision)) { if (meter) ModuleProbe.Fallback(Slot); calls++; hediff.Tick(); return; }
            try
            {
                if (Recognize(hediff, TickVerdict, "Tick"))
                {
                    if (meter) ModuleProbe.Hit(Slot);   // 判为空体 ⇒ 省掉这次调用（本模块的命中面）
                    noopSkips++;
                    State.Hits++;
                    return;
                }
                if (meter) ModuleProbe.Miss(Slot);      // 非空体 ⇒ 原样调用（本模块的未命中面）
                nonNoopTick++;
                State.Misses++;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                Gate.Block(State, "N5.InvokeTick/" + Gate.Desc(e));
            }
            calls++;
            hediff.Tick();
        }

        // 替代 HealthTick 体内的 tmpHediff.PostTick()（L217633）。
        public static void InvokePostTick(Hediff hediff)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            invokes++;
            if (!Current(Gate.ContractRevision)) { if (meter) ModuleProbe.Fallback(Slot); calls++; hediff.PostTick(); return; }
            try
            {
                if (Recognize(hediff, PostTickVerdict, "PostTick"))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    noopSkips++;
                    State.Hits++;
                    return;
                }
                if (meter) ModuleProbe.Miss(Slot);
                nonNoopPostTick++;
                State.Misses++;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                Gate.Block(State, "N5.InvokePostTick/" + Gate.Desc(e));
            }
            calls++;
            hediff.PostTick();
        }

        // ── 合同成员 ─────────────────────────────────────────────────────
        public static void Clear()
        {
            TickVerdict.Clear();
            PostTickVerdict.Clear();
            invokes = 0; noopSkips = 0; calls = 0; nonNoopTick = 0; nonNoopPostTick = 0;
        }

        public static string Report()
        {
            return "N5 通知次数=" + invokes + "｜跳过=" + noopSkips + "｜原调用=" + calls + "｜Tick非空=" + nonNoopTick + "｜PostTick非空=" + nonNoopPostTick + "｜已核型Tick=" + TickVerdict.Count + "｜已核型PostTick=" + PostTickVerdict.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N5 通知次数=" + invokes + "｜跳过=" + noopSkips + "｜原调用=" + calls
                + "｜Tick非空=" + nonNoopTick + "｜PostTick非空=" + nonNoopPostTick
                + "｜已核型Tick=" + TickVerdict.Count + "｜已核型PostTick=" + PostTickVerdict.Count;
        }

        // HealthTick 内有且仅有这两条 Hediff 家族调用：
        
        // （静态实验实测：evidence\N5\probe-output.txt [4]，HealthTick IL=269 字节）。
        // 匹配数不为 1 就抛异常，Harmony 记录失败，HealthTick 保持原样。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            List<CodeInstruction> body = IL.Copy(instructions);

            List<CodeInstruction> tickCalls = new List<CodeInstruction>();
            List<CodeInstruction> postTickCalls = new List<CodeInstruction>();
            for (int i = 0; i < body.Count; i++)
            {
                if (IL.Calls(body[i], tickMethod)) tickCalls.Add(body[i]);
                if (IL.Calls(body[i], postTickMethod)) postTickCalls.Add(body[i]);
            }
            if (tickCalls.Count != 1)
                throw new InvalidOperationException("N5 原Hediff.Tick调用数=" + tickCalls.Count + "，要求1");
            if (postTickCalls.Count != 1)
                throw new InvalidOperationException("N5 原Hediff.PostTick调用数=" + postTickCalls.Count + "，要求1");

            IL.Redirect(tickCalls[0], invokeTick);
            IL.Redirect(postTickCalls[0], invokePostTick);
            return body;
        }

        // 补丁目标与回退：
        // Verse.Pawn_HealthTracker｜HealthTick｜N5.Transpiler｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    }
}
