
//
// 条目点名的成本（逐字）：「DrawDynamicThings 每帧 new NativeArray<ThingCullDetails>
// (drawThings.Count, Allocator.TempJob)，帧末 finally details.Dispose()；ThingCullDetails 为
// 含 CellRect/Bounds/trs(Matrix4x4 64B)/IntVec3×2/float/bool×4 等字段约 120~130B/项的胖结构，
// 数千物件时每帧约数百 KB 原生内存 malloc/free churn」
//
// ── 1.7 实读证据（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9
//    / 15,468,032 B；解码器 = 本模块自带 IL 解码器，已过三条硬性校验）────────────────────────













// ⇒ 该条的成本断言在 1.7 **逐条成立**：每渲染帧一次 TempJob 分配 + 一次 Dispose，无跨帧复用。
//
// ⚠ 1.7 命名漂移实测（照抄条目原文的 DCS 名字会拿到假 0）：
//   · 条目原文写的「Ensure Graphics Initialized」「Prepare cull job」「Prepare matrices job」
//     在 1.7 分别对应 Verse.DynamicDrawManager::PreDrawVisibleThings /
//     ComputeCulledThings / DrawSilhouettes 三个**独立方法**，不再是 DrawDynamicThings 的内联段；
//   · ThingCullDetails / CullJob / PreDrawThings / ComputeSilhouetteMatricesJob
//     全部是 **Verse.DynamicDrawManager+ 的私有嵌套类型**（typenames 实测 kind=NESTED），
//     扁平名 Verse.ThingCullDetails 在 1.7 解析不到；
//   · ThingCullDetails 是 **IsNestedPrivate** ⇒ **源码里不能直接命名它**
//     （写 NativeArray<DynamicDrawManager.ThingCullDetails> 过不了编译）。
//     ⇒ 本模块的替身一律写成**泛型** void 静态方法，运行期用 MakeGenericMethod 绑定到真实闭包类型；
//       锚点方法（ctor / Dispose / ComputeCulledThings）也一律用 typeof(NativeArray<>).MakeGenericType 反射取。
//
// 改什么：两处 call(5 字节) -> call(5 字节) 同宽替换
//   ① NativeArray<ThingCullDetails>::.ctor(int32,Allocator,NativeArrayOptions)
//        -> G572.RentOrInit<ThingCullDetails>(ref NativeArray<ThingCullDetails>, int32, Allocator, NativeArrayOptions)
//   ② NativeArray<ThingCullDetails>::Dispose()
//        -> G572.ReleaseOrDispose<ThingCullDetails>(ref NativeArray<ThingCullDetails>)
// 栈形逐槽相同：原 ① 是实例 ctor（this=&loc1 + 3 实参 = 压 4 槽 / 弹 4 / 推 0），

// 原 ② 是实例 void（压 this 1 槽 / 弹 1 / 推 0），替身同形。

//
// ⚠ 池化带来的三处语义变化，全部写在这里，不藏：
//   (a) 池的底缓冲用 Allocator.Persistent 分配（不是宿主传进来的 TempJob）。
//       理由：TempJob 的语义是「4 帧内必须归还」，跨帧持有会被 Unity 的 TempJob 泄漏检测判失败；
//       而本池**故意**跨帧持有，所以底缓冲必须是长生命周期分配器。宿主拿到的仍是
//       `GetSubArray(0,length)` 视图，只活一帧（finally 里交还），与原版寿命一致。



//       此后 PreDrawVisibleThings / DrawSilhouettes / Draw Visible 三个循环全部以 `details.Length`
//       为上界读，越界部分（上一帧更大容量留下的残留）**永不被读**。

//       单调不增（池只增不减），进程生命周期内不增长。
//
// 安全阀：
//   1. 门未开 / allocator 非 TempJob / length<=0 / 同帧重入 / 池的元素类型不符
//      ⇒ 一律走**原版** new NativeArray<T>(length, allocator, options)，行为逐字相同；
//   2. 池化途中任何异常 ⇒ Gate.Block 并回落到原版 new(...)，不留半初始化状态；
//   3. ⚠ 释放端**不依赖任何 Unity 实现对 GetSubArray 视图 Dispose 的语义**
//      （UnityStubs 是重写子集，不是真 Unity；若真实现对视图 Dispose 非空操作，
//        无条件 Dispose 就是 use-after-free）。
//      ⇒ 本模块**自己按层记账**（depth + viewMask 位图）：该层交出去的是池视图 ⇒ 跳过释放；
//        是原版独立数组 ⇒ 原样 Dispose（与原版行为逐字相同）。
//   4. 重入安全：借还用 depth 层计数而不是布尔，重入时内层走原版分配、
//      内层先交还并只清自己那一层位，不会误把外层的池视图当原版数组释放掉。
//   5. 并发前提已实测：全程序集对 DrawDynamicThings **恰好 1 处调用点**

//      主线程入口，且方法体内三段作业全部 Schedule 后立刻 Complete

//      ⇒ finally 交还时无任何在途作业引用该缓冲。
//   6. Transpiler 锚点命中数 ≠ 1 ⇒ **原样返回方法体**（不改写），
//      即 1.7 方法体若变形，本模块自动退化为「零改动」。
//

//   Verse.DynamicDrawManager::DrawDynamicThings() **一个**方法，
//   而该条的成本载体（TempJob 分配 + Dispose）**只存在于该方法体内**
//   （ComputeCulledThings / PreDrawVisibleThings / DrawSilhouettes 三个方法体的实测 IL 里
//   对该 ctor 的命中数均为 **0**，本模块已把它们设为负对照）。
//   ⇒ 逐条消除该唯一成本，**无缺项** ⇒ 条目终态可记「已修复」。
//
// R4（生效性检查）：本机制**不含任何时间窗口 / 节奏门 / 计数门** —— 判据是
//   「本次 Transpiler 有没有命中那两个锚点 call」，命中即池化、未命中即原样放行，
//   与 tick 节奏、IsHashIntervalTick 等任何节奏常量完全解耦
//   ⇒ 不存在「窗口 < 节奏 ⇒ 机制一次都不触发」的静默空转风险面。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Collections;
using Verse;

namespace RimLean
{
    [LeanModule("G572", "渲染剔除 details NativeArray 每帧池化", 2, HostGen.V17), HarmonyPatch]
    public static class G572
    {
        public static ModuleState State;
        public const string ContractId = "G572.D13.4.drawdynamicthings-culldetails-array-pool.v1";

        public const string ContractDescription =
            "本模块消除点名的成本\n" +
            "Verse.DynamicDrawManager.DrawDynamicThings 每渲染帧都新建一个\n" +
            "NativeArray<ThingCullDetails>(drawThings.Count, Allocator.TempJob, ClearMemory)，\n" +
            "帧末在 finally 里 Dispose —— 约 120~130B/项的胖结构，数千物件时每帧数百 KB\n" +
            "原生 malloc/free 加一次全量清零，数组寿命只有一帧、从不跨帧复用。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9\n" +
            "/ 15468032 B）：DrawDynamicThings 165 条指令，\n" +
            "  IL ldloca.s 1 / IL ldfld drawThings / IL get_Count\n" +
            "  IL ldc.i4.3 (=Allocator.TempJob) / IL ldc.i4.1 (=ClearMemory)\n" +
            "  IL call NativeArray<ThingCullDetails>::.ctor       （补丁点①）\n" +
            "  IL call ComputeCulledThings(NativeArray)          （承重步骤，原样保留）\n" +
            "  IL call NativeArray<ThingCullDetails>::Dispose   （补丁点②，finally 内）\n" +
            "改什么：两处 call(5 字节) -> call(5 字节) 同宽替换\n" +
            "  ① .ctor    -> G572.RentOrInit<T>(ref NativeArray<T>, int32, Allocator, NativeArrayOptions)\n" +
            "  ② Dispose  -> G572.ReleaseOrDispose<T>(ref NativeArray<T>)\n" +
            "栈形逐槽相同（原 ① 压 4 槽/弹 4/推 0，替身首参 ref 同样压 4 槽；原 ② 压 1 槽，替身同形）\n" +
            "⇒ 分支偏移与 endfinally/leave 异常子句原样保留，不需要任何跳板。\n" +
            "⚠ ThingCullDetails 是 Verse.DynamicDrawManager 的**私有**嵌套类型，源码不能命名\n" +
            "⇒ 替身写成泛型静态方法，运行期 MakeGenericMethod 绑定；锚点用\n" +
            "  typeof(NativeArray<>).MakeGenericType(...) 反射取，避免任何桩类型/私有类型直引。\n" +
            "安全阀\n" +
            "  1. 门未开 / allocator 非 TempJob / length<=0 / 同帧重入 / 池元素类型不符\n" +
            "     ⇒ 走原版 new NativeArray<T>(...)，行为逐字相同；\n" +
            "  2. 池化途中异常 ⇒ Gate.Block 并回落原版 new(...)，不留半初始化状态；\n" +
            "  3. 释放端**不依赖任何 Unity 实现对 GetSubArray 视图 Dispose 的语义**（UnityStubs 是\n" +
            "     重写子集不是真 Unity）：本模块按层记账（depth + viewMask），池视图跳过释放、\n" +
            "     原版独立数组原样 Dispose；\n" +
            "  4. 重入用层计数而非布尔，内层先交还只清自己那一位，不会误释放外层池视图；\n" +
            "  5. 并发前提已实测：全程序集对 DrawDynamicThings 恰好 1 处调用点\n" +
            "     （Verse.Map::MapUpdate @IL callvirt，分母 扫描 107479 / 有体 106007），\n" +
            "     主线程入口，三段作业全部 Schedule 后立即 Complete ⇒ finally 交还时无在途引用；\n" +
            "  6. Transpiler 锚点命中数 ≠ 1 ⇒ 原样返回方法体（零改动），1.7 方法体变形即自动退化。\n" +
            "池化路径的三处语义变化（不藏）\n" +
            "  (a) 池底缓冲用 Allocator.Persistent（TempJob 的「4 帧内归还」语义与跨帧持有互斥）；\n" +
            "      宿主拿到的仍是 GetSubArray(0,length) 视图，只活一帧，寿命与原版一致；\n" +
            "  (b) 跳过原版的 ClearMemory 全量清零 —— 由**锚点③**保证安全\n" +
            "      ComputeCulledThings（IL）在任何读取之前对 [0,drawThings.Count) 全量覆写，\n" +
            "      其后所有循环均以 details.Length 为上界，容量残段永不被读；\n" +
            "  (c) 缓冲常驻不归零：常驻开销 = 历史峰值 drawable 数 × sizeof(ThingCullDetails)，单调不增。\n" +
                        "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "R4：本机制无任何时间窗口/节奏门/计数门，判据是「锚点 call 是否命中」，与节奏常量完全解耦。";

        // ── 池状态 ────────────────────────────────────────────────────────────
        // ⚠ 元素类型是私有嵌套类型，源码里不能声明该类型的字段
        //   ⇒ 底缓冲以 object 装箱持有（实际类型即 NativeArray<ThingCullDetails>），
        //     取用时按泛型实参 T 断言回来；断言失败即走原版分配（见 RentOrInit 的类型守卫）。
        private static object poolBox;
        private static int poolCap;

        // ⚠ 在途借出**按层记账**：depth=当前借出层数，viewMask 第 i 位=第 i 层是否池视图。
        
        //   会进 mod 覆写，理论上可重入；布尔会在内层先交还时把外层的池视图误判成原版数组。
        private static int depth;
        private static uint viewMask;

        // ── 计数 ──────────────────────────────────────────────────────────────
        private static int rents, pooled, passthru, releases, frees, faults, grown;
        // ★ RimLean 特敏探针：Slot=manifest行号(131)，打点见 RentOrInit（Transpiler 织入替身，运行时被调）（Probe.S2SlotsReady 门控）。
        private const int Slot = 130;

        public static MethodBase Target;
        private static MethodBase MCtor, MDispose, MCompute;
        private static Type TDetails, NAofDetails;
        private static MethodInfo RentMI, RelMI;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(DynamicDrawManager), "DrawDynamicThings", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 165;   // 1.7 实测
        private const int NegComputeInstr = 144; // 1.7 实测 ComputeCulledThings
        private const int NegSilhouetteInstr = 134; // 1.7 实测 DrawSilhouettes

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G572要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G572宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(DynamicDrawManager), "DrawDynamicThings", new Type[0]);
            if (self == null) return "G572原Verse.DynamicDrawManager.DrawDynamicThings()缺失（补丁靶不存在）";
            Target = self;

            // ⚠ 元素类型是**私有嵌套**类型：只能反射取，源码里不得书写其名字。
            TDetails = typeof(DynamicDrawManager).GetNestedType("ThingCullDetails",
                        BindingFlags.Public | BindingFlags.NonPublic);
            if (TDetails == null)
                return "G572原Verse.DynamicDrawManager+ThingCullDetails 嵌套类型缺失（1.7 命名漂移）";
            if (!TDetails.IsValueType)
                return "G572 ThingCullDetails 实测不是值类型（IsValueType=false），池化前提不成立";

            NAofDetails = typeof(NativeArray<>).MakeGenericType(new Type[] { TDetails });

            MCtor = AccessTools.Constructor(NAofDetails, new Type[] { typeof(int), typeof(Allocator), typeof(NativeArrayOptions) });
            if (MCtor == null) return "G572原NativeArray<ThingCullDetails>.ctor(int32,Allocator,NativeArrayOptions)缺失（补丁锚点①不存在）";
            MDispose = AccessTools.Method(NAofDetails, "Dispose", new Type[0]);
            if (MDispose == null) return "G572原NativeArray<ThingCullDetails>.Dispose()缺失（补丁锚点②不存在）";
            MCompute = AccessTools.Method(typeof(DynamicDrawManager), "ComputeCulledThings", new Type[] { NAofDetails });
            if (MCompute == null) return "G572原Verse.DynamicDrawManager.ComputeCulledThings(NativeArray)缺失（承重步骤锚点）";

            // 转写目标自身必须真实存在，否则 Transpiler 会把 call 指向空气。
            // ⚠ 替身是**泛型**方法 RentOrInit<T>/ReleaseOrDispose<T>：
            //   AccessTools.Method(type, name, new Type[0]) 对泛型方法定义返回 null
            //   （真程序集验证实测：G572 首次跑出 BLOCK「泛形声明丢失」）
            //   ⇒ 必须用「只给名字 + BindingFlags」的取法拿**开放泛型定义**，再 MakeGenericMethod 闭包。
            MethodInfo rentOpen = typeof(G572).GetMethod("RentOrInit",
                            BindingFlags.Public | BindingFlags.Static);
            MethodInfo relOpen = typeof(G572).GetMethod("ReleaseOrDispose",
                            BindingFlags.Public | BindingFlags.Static);
            if (rentOpen == null || relOpen == null)
                return "G572转写目标 RentOrInit / ReleaseOrDispose 缺失（泛形声明丢失）";
            if (!rentOpen.IsGenericMethodDefinition || !relOpen.IsGenericMethodDefinition)
                return "G572转写目标 RentOrInit / ReleaseOrDispose 不是泛型方法定义（形状已变）";
            RentMI = rentOpen.MakeGenericMethod(new Type[] { TDetails });
            RelMI = relOpen.MakeGenericMethod(new Type[] { TDetails });

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G572原DrawDynamicThings IL 解码失败：" + why;

            if (body.Count != ExpectedInstr)
                return "G572原DrawDynamicThings 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 165；不符说明方法体已变，须重新取证）";

            // ★锚点①：池化目标构造必须恰为 1 处
            int nCtor = CountCall(body, MCtor, OpCodes.Call) + CountCall(body, MCtor, OpCodes.Callvirt);
            if (nCtor != 1)
                return "G572原DrawDynamicThings 内 NativeArray<ThingCullDetails>.ctor 命中数=" + nCtor + "，要求1（补丁锚点①）";

            // ★锚点②：Dispose 必须恰为 1 处
            int nDisp = CountCall(body, MDispose, OpCodes.Call) + CountCall(body, MDispose, OpCodes.Callvirt);
            if (nDisp != 1)
                return "G572原DrawDynamicThings 内 NativeArray<ThingCullDetails>.Dispose 命中数=" + nDisp + "，要求1（补丁锚点②）";

            // ★锚点③（承重）：ComputeCulledThings 必须恰为 1 处，且必须在 ctor 之后 ——
            //   它是「跳过 ClearMemory 仍然安全」的唯一依据（对 [0,Count) 全量覆写先于任何读取）。
            int nAll = CountCall(body, MCompute, OpCodes.Call) + CountCall(body, MCompute, OpCodes.Callvirt);
            if (nAll != 1)
                return "G572原DrawDynamicThings 内 ComputeCulledThings 命中数=" + nAll + "，要求1（承重步骤锚点）";
            int ctorAt = -1, computeAt = -1;
            for (int i = 0; i < body.Count; i++)
            {
                bool isCall = body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt;
                if (ctorAt < 0 && isCall && Equals(body[i].operand, MCtor)) ctorAt = i;
                if (computeAt < 0 && isCall && Equals(body[i].operand, MCompute)) computeAt = i;
            }
            if (ctorAt < 0 || computeAt < 0 || computeAt < ctorAt)
                return "G572承重步骤 ComputeCulledThings 不在 ctor 之后（ctor@" + ctorAt + " compute@" + computeAt +
                       "）⇒ 「跳过 ClearMemory 仍安全」的依据不成立";

            // ★负对照①：ComputeCulledThings（真实方法，144 条指令）内该 ctor 必须为 **0**
            MethodBase nc1 = AccessTools.Method(typeof(DynamicDrawManager), "ComputeCulledThings", new Type[] { NAofDetails });
            if (nc1 == null) return "G572负对照宿主 ComputeCulledThings 缺失";
            List<G240.Ins> b1;
            if (!TryDecode(nc1, out b1, out why)) return "G572负对照 ComputeCulledThings IL 解码失败：" + why;
            if (b1.Count != NegComputeInstr)
                return "G572负对照 ComputeCulledThings 指令条数=" + b1.Count + "，要求" + NegComputeInstr + "（1.7 实测）";
            int n1 = CountCall(b1, MCtor, OpCodes.Call) + CountCall(b1, MCtor, OpCodes.Callvirt);
            if (n1 != 0)
                return "G572负对照失败：ComputeCulledThings 内 NativeArray<ThingCullDetails>.ctor 命中数=" + n1 + "，要求0";

            // ★负对照②：DrawSilhouettes（真实方法，134 条指令）内该 ctor 同样必须为 **0**
            MethodBase nc2 = AccessTools.Method(typeof(DynamicDrawManager), "DrawSilhouettes", new Type[] { NAofDetails });
            if (nc2 == null) return "G572负对照宿主 DrawSilhouettes 缺失";
            List<G240.Ins> b2;
            if (!TryDecode(nc2, out b2, out why)) return "G572负对照 DrawSilhouettes IL 解码失败：" + why;
            if (b2.Count != NegSilhouetteInstr)
                return "G572负对照 DrawSilhouettes 指令条数=" + b2.Count + "，要求" + NegSilhouetteInstr + "（1.7 实测）";
            int n2 = CountCall(b2, MCtor, OpCodes.Call) + CountCall(b2, MCtor, OpCodes.Callvirt);
            if (n2 != 0)
                return "G572负对照失败：DrawSilhouettes 内 NativeArray<ThingCullDetails>.ctor 命中数=" + n2 + "，要求0";

            // ★正对照：DrawSilhouettes 内 ComputeCulledThings 必须为 **0**
            //   —— 证明同一计数器、同一目标，在「有它」的方法上得 1、在「无它」的方法上得 0，
            //      不是恒 0 的空计数器。
            int n2c = CountCall(b2, MCompute, OpCodes.Call) + CountCall(b2, MCompute, OpCodes.Callvirt);
            if (n2c != 0)
                return "G572正对照失败：DrawSilhouettes 内 ComputeCulledThings 命中数=" + n2c + "，要求0";

            // 转写目标栈形必须与被替换 call 的栈形一致（4 槽 / 1 槽）
            if (RentMI.GetParameters().Length != 4 || RelMI.GetParameters().Length != 1)
                return "G572转写目标栈形不符（RentOrInit 需 4 槽 / ReleaseOrDispose 需 1 槽）";

            return null;
        }

        // ── Transpiler：两处同宽 call 替换；命中数 ≠ 1 ⇒ 原样放行 ────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (MCtor == null || MDispose == null || RentMI == null || RelMI == null) return body;
            
            //   原写法 `if (!Gate.CanUse(State)) return body;   // 运行时降级门` ——
            //   Harmony 在 Patch() 期调转译器，那一刻 Gate.MainThread（主线程 id + 审计代际）
            //   未必成立 ⇒ Gate.CanUse 恒假 ⇒ 恒走「原样放行」⇒ 装上去是**零效果空补丁**。
            //   降级门**已在运行期**下沉到两个替身方法体内部：
            //   RentOrInit / ReleaseOrDispose 的 `!Gate.CanUse(State)` ⇒ 走原版 new NativeArray<T>(...)，
            //   行为与原版逐字相同。转译器此处**不得**再查运行期门。
            
            
            
            //   `NativeArray<T>::Dispose` ⇒ 第二处锚点恒 0。修它要重定 Dispose 锚并复核池化语义（值类型装箱/副本），
            //   风险高，故本次**保留原门、不改行为**，另行专项处理。
            
            //   用真 Harmony.Patch 方式 + IL 逐条对照实测）：
            //   ① 「Dispose 锚恒 0」在本宿主上**不成立**：DrawDynamicThings 实读 165 条，
            //      其中 `call NativeArray`1<ThingCullDetails>::Dispose()` **恰 1 处**（finally 段内），
            
            //      本模块的 MDispose 只瞄前者 ⇒ 命中数 = 1，**锚点是对的**。
            
            //   ② 「命中数=0」的真因是**本模块自己的计数器初值写成 -1**（见下方注释），
            
            
            
            //      原 ctor 压 4 槽/弹 4/推 0，与替身 RentOrInit(ref T, int, Allocator, options) 逐槽相同。

            
            //   ⇒ IL.One(State, 0) 判「命中数≠1」⇒ 每次都 Block 自己 ⇒ **本模块从来没有真正改写过任何指令**
            //   （这是与「打补丁期门」相互独立的第二个零效果根因：即使把门下沉了，这里仍恒 Block）。
            //   订正：初值改为 0（命中计数从 0 起累加）。
            int nCtor = 0, nDisp = 0, ctorAt = -1, dispAt = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (IL.Calls(body[i], MCtor)) { nCtor++; if (ctorAt < 0) ctorAt = i; }
                else if (IL.Calls(body[i], MDispose)) { nDisp++; if (dispAt < 0) dispAt = i; }
            }
            // 命中数必须各为 1：≠1 ⇒ Block 自己 + 原样放行（安全降级，不改写）
            if (!IL.One(State, nCtor) || !IL.One(State, nDisp)) return body;
            if (ctorAt < 0 || dispAt < 0) return body;

            
            IL.Redirect(body[ctorAt], RentMI);
            IL.Redirect(body[dispAt], RelMI);
            State.Hits++;
            return body;
        }

        // 复用 G240.Ins 的 operand 做次序断言用的等价判定已内联在 Validate 里
        // （只比 opcode + operand 身份，不重建 CodeInstruction，避免掺入 ILManipulator 的宽度语义）。

        // ── 补丁点①的替身：与原实例 ctor **同栈形**（压 4 槽 / 弹 4 / 推 0）──────
        // ⚠ 泛型：T 在运行期绑定为 Verse.DynamicDrawManager+ThingCullDetails（私有嵌套类型）。
        public static void RentOrInit<T>(ref NativeArray<T> dest, int length,
                                         Allocator allocator, NativeArrayOptions options)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            rents++;
            int slot = depth;
            bool passthruCase =
                !Gate.CanUse(State) || length <= 0 || allocator != Allocator.TempJob ||
                slot >= 31 || (poolBox != null && poolBox.GetType() != typeof(NativeArray<T>));
            if (passthruCase)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                passthru++;
                Push(slot, false);
                dest = new NativeArray<T>(length, allocator, options);
                return;
            }
            try
            {
                if (poolBox == null || poolCap < length)
                {
                    // 有在途视图时不能替换/释放共享池：本次走原版独立分配，避免外层视图指向已释放内存。
                    if (depth > 0)
                    {
                        passthru++;
                        Push(slot, false);
                        dest = new NativeArray<T>(length, allocator, options);
                        return;
                    }
                    // 主线程入口，方法体内三段作业全部 Schedule 后立刻 Complete
                    // ⇒ 扩容时必无在途视图，可安全 Dispose 旧缓冲。
                    object old = poolBox;
                    poolBox = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    poolCap = length;
                    grown++;
                    if (old != null)
                    {
                        NativeArray<T> oa = (NativeArray<T>)old;
                        if (oa.IsCreated) oa.Dispose();
                    }
                }
                // 纯指针视图（零分配）；⚠ **本次交给宿主的是本模块的池视图**
                // ⇒ 释放端必须跳过 Dispose（见 ReleaseOrDispose 的说明：不能依赖任何 Unity 实现的语义）
                NativeArray<T> pool = (NativeArray<T>)poolBox;
                dest = pool.GetSubArray(0, length);
                Push(slot, true);
                if (meter) ModuleProbe.Hit(Slot);
                pooled++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G572.取用门/" + Gate.Desc(e));
                passthru++;
                Push(slot, false);
                dest = new NativeArray<T>(length, allocator, options);
            }
        }

        // ── 补丁点②的替身：与原实例 Dispose **同栈形**（压 1 槽 / 弹 1 / 推 0）────
        //
        // ⚠ 释放端**不依赖任何 Unity 实现对 `GetSubArray` 视图的 `Dispose` 语义**：
        //   UnityStubs.dll 是重写子集、不是真 Unity；若真 Unity 的 Dispose 对视图
        
        //   则本模块在 1.7 上（gen-gate=ALLOW，确实会安装）就是 use-after-free。
        //   ⇒ 改为**本侧按层记账**：该层交出去的是池视图 ⇒ 跳过释放
        //     （视图本就不拥有任何东西，跳过必然安全）；是原版独立数组 ⇒ 原样 Dispose。
        public static void ReleaseOrDispose<T>(ref NativeArray<T> arr)
        {
            releases++;
            int d = depth - 1;
            if (d < 0)
            {
                // 配对失序：理论上不可达（Transpiler 只在 Rent 命中时才同时改 Dispose）。
                // 此时 arr 必定是原版 new 出来的独立数组 ⇒ 原样释放即与未打补丁时逐字相同。
                Gate.Block(State, "G572.配对失序：Dispose 时在途层数=" + depth);
                arr.Dispose();
                return;
            }
            depth = d;
            bool isView = ((viewMask >> d) & 1u) != 0;
            viewMask &= ~(1u << d);
            if (isView)
            {
                // 本层交出去的是本模块的池视图（不拥有缓冲）⇒ 不释放。
                // 池本身由扩容路径与 Clear() 负责释放。
                return;
            }
            // 原版 new 出来的独立数组 ⇒ 原样释放，与原版行为逐字相同
            arr.Dispose();
            frees++;
        }

        private static void Push(int slot, bool isView)
        {
            if (slot < 31)
            {
                viewMask &= ~(1u << slot);
                if (isView) viewMask |= (1u << slot);
            }
            depth = slot + 1;
        }

        public static void Clear()
        {
            rents = pooled = passthru = releases = frees = faults = grown = 0;
            depth = 0;
            viewMask = 0;
            if (depth == 0 && poolBox != null)
            {
                try
                {
                    // ⚠ 泛型无法在源码侧书写元素类型 ⇒ 走 IDisposable 通道释放底缓冲。
                    IDisposable d = poolBox as IDisposable;
                    if (d != null) d.Dispose();
                }
                catch (Exception e) { Probe.ReportException(Slot, "G572", e); }
            }
            poolBox = null;
            poolCap = 0;
        }

        
        internal static string Stats()
        {
            return "rents=" + rents + " pooled=" + pooled + " passthru=" + passthru +
                   " releases=" + releases + " faults=" + faults +
                   " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blocked=" + (State != null && State.Blocked);
        }

        public static string Report()
        {
            return "G572 取用=" + rents + "｜命中池化=" + pooled + "｜原样分配=" + passthru + "｜交还=" + releases + "｜真释放=" + frees + "｜扩容=" + grown + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G572 取用=" + rents + "｜命中池化=" + pooled + "｜原样分配=" + passthru +
                "｜交还=" + releases + "｜其中真释放=" + frees + "（池视图按本侧记账跳过释放）" +
                "｜扩容=" + grown + "｜池容量=" + poolCap + "｜在途层数=" + depth +
                "｜故障=" + faults + "｜DrawDynamicThings 指令条数指纹=" + ExpectedInstr;
        }

        // ── 栈形自检：替身首参是 byref，按反射读形参个数 ─────────────────────────
        // （已并入 Validate 末尾的 RentMI/RelMI 形参个数断言）

        // ── IL 走步器（与 G352 同一份实现：按指令边界解码，OpCodes 反射建表 + ECMA 补四条）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;               
            t[0x1F] = 2;               
            t[0x22] = 5;               
            t[0x23] = 9;               
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G572", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G572", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }
    }
}
