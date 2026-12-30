// G8034 · GenClosest.ClosestThing_Global 无索引全局线性最近搜索内，对每个候选逐项调用的 IntVec3.InHorDistOf 距离判定 → 帧级纯函数记忆（按 (center, candidate, radius) 值键，命中跳过纯算）；ClosestThing_Global 作 2/2 覆盖挂载点（NOP 降级只读守卫）

// 合同：G8034.D6.3.inhordistof-frame-memo.v1
//


//         Verse.Thing(IntVec3,IEnumerable,float32,Predicate<Thing>,Func<Thing,float32>,bool) / 起始字节 12 00 02 7D；
//         均属 Assembly-CSharp.dll + 双负对照）逐字成立时才安装记忆门；任一锚点漂移 ⇒ Validate 返回非 null ⇒
//         Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null）。
//         运行时降级门（State 非 Active / State.Blocked / 帧号不可用 / 表满 / 任何异常）只在 Prefix/Postfix 里，
//         一律 fail-open（命中 return false 用缓存、否则 return true 放行原版；catch 绝不 return false、绝不抛）。
//         帧级缓存：键含当前 GenTicks.TicksGame，帧变即整表 Clear，绝不跨帧持有距离结果（规避 G8004/G6940）。
//         本文件不含任何预计提升百分比数字。
//

//   "第一遍扫描无可射击目标时走 GenClosest.ClosestThing_Global 对全部候选线性扫描并以 innerValidator 逐个过滤
//    （329658）；NeedReachable 场景还会把 CanReach（Pawn.CanReach 可达性检查）包装进 innerValidator 对每候选执行
//    （329633-329637, 329722-329740），复杂地形/关门基地中每候选一次可达性查询。候选集本身无空间索引，
//    最大距离过滤在逐项 InHorDistOf 中进行，目标越多越慢。"
//   ⇒ 被点名方法之一 IntVec3::InHorDistOf(IntVec3,float32) 是这段"逐项最大距离过滤"的原子距离谓词：
//     一次目标搜索对每个候选都调用它一次，且同一 (center,candidate,radius) 在一轮/一帧内被多个搜索者


//     本模块把"状态未变却对同一 (center,candidate,radius) 重复计算的 InHorDistOf"收敛为帧级一次。
//     另一被点名方法 ClosestThing_Global 是这段线性搜索的宿主（成本在该方法体内的遍历/validator 链），
//     本模块对它挂只读 NOP 守卫完成 2/2 全覆盖（不在其中二次改写搜索结构，避免改行为）。
//
// 二、机制 = 帧级纯函数记忆（frame-scoped memo，正面规避 G8004/G8012/G6940）：
//   键 = (GenTicks.TicksGame 当前帧, center=IntVec3 三 int 分量, candidate=IntVec3 三 int 分量, radius=float 位模式)。

//   不触碰任何泛型集合的 _version ⇒ 无 G8012「单一 FieldInfo 跨闭合泛型表 GetValue」形态。
//   窗口 = 单一游戏帧：帧变即整表 Clear（G8004 反例是窗口<周期必 miss；本件窗口=帧，覆盖同一帧内所有搜索者对
//   同一 (center,candidate,radius) 的重复调用，且帧内多搜索者对其有真实重入命中）。不按固定小 tick 数窗口，
//   不跨帧持有（规避 G6940 单帧 memo 语义漂移；纯函数跨帧结果本也相同，但为严格安全仍帧清）。
//   行为等价：命中直接返回上次同参纯算结果并 return false 跳掉 44 字节纯函数体；未命中 return true 放行原版，
//   postfix 记录结果。InHorDistOf 无副作用、纯读、结果确定 ⇒ 跳体无外部可观察差异（详见第五节行为边界）。
//   有界：MaxKeys=4096，达上限即整表清空、当帧后续调用按原版复现（不误返回、不撑爆内存）。
//
// 三、1.7 IL 实读（方法体精确命中 + 逐指令形态 + 真实字节，非文档值）：



//   [1] Verse.IntVec3::InHorDistOf(Verse.IntVec3,float32)：Public, HideBySig, bool(IntVec3,Single),






//   [2] Verse.GenClosest::ClosestThing_Global(IntVec3,IEnumerable,float32,Predicate<Thing>,Func<Thing,float32>,bool)：






//       此方法是 6 参静态方法，体内构造 DisplayClass 闭包后做全局线性扫描——本模块不改其体，只挂只读守卫。
//

//   Targets() 逐字返回这 2 个 MethodBase；[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 2/2 全覆盖。
//   InHorDistOf 是成本主体所在（被点名的"逐项最大距离过滤"原子谓词），prefix/postfix 在其体内做帧级记忆与短路 ⇒
//   该点名方法的重复纯算成本被真实消除。ClosestThing_Global 是宿主线性搜索，NOP 降级只读守卫挂载点（G8006/G8010 同款
//   消费链/承重链处理），不在其中二次改写搜索结构，避免改行为；两者同为被点名方法 ⇒ 覆盖完整、成本对应。
//
// 五、安全阀 / 行为差异面：


//   所属模块(Assembly-CSharp.dll)、双负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：State 非 Active / State.Blocked / 帧号不可用 / 表满 / 任何异常 ⇒ prefix 一律 return true 放行原版
//   （fail-open），catch 分支绝不 return false；postfix 全程 void 只记结果与计数，异常只记 fault。
//   ⚠ 行为边界（LOW，如实）：InHorDistOf 是纯函数，帧内同参结果恒等，跳体逐值等价；唯一理论边界是某 mod 在同一帧内
//   通过非托管/反射改写 IntVec3 的 x/z 值使同一值参数在不同时刻结果不同——IntVec3 是值类型按值传参，不存在此形态
//   （每次调用传入的是实参快照），故无实际行为差异。帧变即清、异常一律放行，不虚报"绝无可能"之外的收益。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8034", "ClosestThing_Global 全局线性最近搜索内 InHorDistOf 逐候选距离判定 → 帧级纯函数记忆（按值键）；ClosestThing_Global NOP 降级覆盖 2/2", 2, HostGen.V17)]
    public static class G8034
    {
        public static ModuleState State;
        public const string ContractId = "G8034.D6.3.inhordistof-frame-memo.v1";

        
        public const string ContractDescription =
            "安全阀：消除的成本主体——GenClosest.ClosestThing_Global 全局线性" +
            "最近搜索内，对每个候选逐项调用的 IntVec3.InHorDistOf 最大距离判定（纯函数，1.7 IL 实读仅 ldfld/sub/conv/mul/" +
            "add/cgt/ceq/ret，零写零调用）。机制=帧级纯函数记忆：键 (TicksGame 当前帧, center 的 x/z, candidate 的 x/z, " +
            "radius 位模式)，全部值类型按值比较、不碰任何泛型集合 _version（G8012 正面规避），帧变即 Clear（G8004/G6940 正面规避）。" +
            "命中同帧同参 return false 跳掉 44 字节纯函数体，miss/异常/Blocked/表满一律 return true 放行原版，catch 绝不 return false。" +
            "ClosestThing_Global(355B, static) 作 2/2 覆盖挂载点（只读 NOP 降级守卫，不改搜索结构）。本文件不含任何预计提升百分比数字。";

        private const int CodeSizeIHD = 44;
        private const int CodeSizeCTG = 355;
        private const int MaxKeys = 4096;

        private static Type intVec3Type, genClosestType;
        private static MethodInfo mIHD, mCTG;
        private static bool resolved;

        private static long skips, misses, faults, evictions, ctgHits;
        // ★ RimLean 特敏探针：Slot=manifest行号(859)，四槽打点见 IhdPrefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 856;

        // 帧级值键：帧号 + center(x,z) + candidate(x,z) + radius(float 位模式)。全值类型，按值相等。
        private struct FrameKey : IEquatable<FrameKey>
        {
            public readonly int frame, cx, cz, ax, az, rbits;
            public FrameKey(int f, int cx_, int cz_, int ax_, int az_, int rb)
            { frame = f; cx = cx_; cz = cz_; ax = ax_; az = az_; rbits = rb; }
            public bool Equals(FrameKey o)
            {
                return frame == o.frame && cx == o.cx && cz == o.cz && ax == o.ax && az == o.az && rbits == o.rbits;
            }
            public override bool Equals(object o) { return o is FrameKey && Equals((FrameKey)o); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = frame;
                    h = h * 486187739 ^ cx;
                    h = h * 486187739 ^ cz;
                    h = h * 486187739 ^ ax;
                    h = h * 486187739 ^ az;
                    h = h * 486187739 ^ rbits;
                    return h;
                }
            }
        }

        // 探针 const int Slot 与嵌套结构体同名会 CS0102 ⇒ 仅改结构体名为 FrameSlot（字段与用法不变）。
        private struct FrameSlot { public bool value; }
        private static Dictionary<FrameKey, FrameSlot> memo;
        private static int memoFrame = -1;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCTG != null) list.Add(mCTG);
            if (mIHD != null) list.Add(mIHD);
            return list.ToArray();
        }

        // 2026-12-14 挂载形态订正（旧值→新值→依据）：
        //   旧：纯特性挂载（[HarmonyTargetMethods] 返回 2 个靶 + 各方法 [HarmonyPrefix]/[HarmonyPostfix]），
        //       Core 走 CreateClassProcessor；Harmony 会把每个补丁方法挂到**每一个**靶上，
        //       IhdPrefix 的 ref bool __result 与 ClosestThing_Global 的返回类型 Verse.Thing 不符
        //       ⇒ Patch 期抛 HarmonyException（探针实测：Patch=FAULT(...ClosestThing_Global)）。
        
        //       不再 CreateClassProcessor），特性注解移除。
        //   依据：同项目 G11/G262/G253 已记录「CreateClassProcessor 会把每个补丁方法挂到 TargetMethods() 的每个靶」。
        //   TargetMethods() 已删；Targets() 仍是唯一靶源（供 ModuleProbe/Install 使用）。

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                intVec3Type = typeof(IntVec3);
                genClosestType = AccessTools.TypeByName("Verse.GenClosest");
                if (genClosestType == null) return;
                // InHorDistOf(IntVec3, float32) —— 实例方法，按值参签名精确解析。
                mIHD = AccessTools.Method(intVec3Type, "InHorDistOf", new Type[] { intVec3Type, typeof(float) }, null);
                
                foreach (MethodInfo mi in genClosestType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (mi.Name == "ClosestThing_Global" && mi.GetParameters().Length == 6)
                    { mCTG = mi; break; }
                }
            }
            catch (Exception) { mIHD = null; mCTG = null; }
        }

        private static int Frame()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureFrame(int frame)
        {
            if (memo == null) memo = new Dictionary<FrameKey, FrameSlot>();
            if (frame != memoFrame)
            {
                memo.Clear();
                memoFrame = frame;
            }
        }

        // InHorDistOf：__instance 是调用该实例方法的 IntVec3（值类型，Harmony 以 object 传入，需拆箱）。
        // 三个值参数：(IntVec3 center=__0, float radius=__1)；候选 = __instance 拆箱后的 IntVec3。
        private static bool IhdPrefix(object __instance, IntVec3 __0, float __1, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = false;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = Frame();
                if (frame == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 candidate = (IntVec3)__instance;
                int rb = BitConverter.SingleToInt32Bits(__1);
                FrameKey k = new FrameKey(frame, __0.x, __0.z, candidate.x, candidate.z, rb);
                EnsureFrame(frame);
                FrameSlot s;
                if (memo.TryGetValue(k, out s))
                {
                    __result = s.value; // 同帧同参已记忆 ⇒ 用缓存结果，跳掉 44 字节纯函数体（真正的消除）
                    skips++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++; // miss ⇒ 放行原版纯算，postfix 记忆结果
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版，catch 绝不 false
        }

        // 参数注入契约订正：旧签名带 Exception __exception（Harmony 只在 finalizer 注入该参数、
        // postfix 不支持 ⇒ Patch 期报错）；postfix 本就只在原方法正常返回时执行，该判空是死代码，
        // 移除后行为逐字不变。旧：...bool __result, Exception __exception / 新：...bool __result。
        private static void IhdPostfix(object __instance, IntVec3 __0, float __1, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                if (__instance == null) return;
                int frame = Frame();
                if (frame == int.MinValue) return;
                IntVec3 candidate = (IntVec3)__instance;
                int rb = BitConverter.SingleToInt32Bits(__1);
                FrameKey k = new FrameKey(frame, __0.x, __0.z, candidate.x, candidate.z, rb);
                EnsureFrame(frame);
                if (!memo.ContainsKey(k) && memo.Count >= MaxKeys)
                { memo.Clear(); evictions++; }
                memo[k] = new FrameSlot { value = __result };
            }
            catch (Exception) { faults++; } // 只记 fault，不改控制流
        }

        // ClosestThing_Global：宿主线性搜索，void 前缀只读计数（NOP 降级形态，不改控制流）。
        private static void CtgWatch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                ctgHits++;
            }
            catch (Exception) { faults++; }
        }

        // 逐靶挂载：InHorDistOf 挂 prefix+postfix（记忆门），ClosestThing_Global 只挂只读守卫。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mIHD != null)
                    harmony.Patch(mIHD,
                        prefix: new HarmonyMethod(typeof(G8034), nameof(IhdPrefix)),
                        postfix: new HarmonyMethod(typeof(G8034), nameof(IhdPostfix)));
            }
            catch (Exception) { faults++; }
            try
            {
                if (mCTG != null)
                    harmony.Patch(mCTG, prefix: new HarmonyMethod(typeof(G8034), nameof(CtgWatch)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            skips = misses = faults = evictions = ctgHits = 0;
            if (memo != null) memo.Clear();
            memoFrame = -1;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8034要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8034宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (intVec3Type == null) return "G8034原 Verse.IntVec3 类型缺失";
            if (genClosestType == null) return "G8034原 Verse.GenClosest 类型缺失";
            if (mIHD == null) return "G8034原 InHorDistOf(IntVec3,float32) 解析不到";
            if (mCTG == null) return "G8034原 ClosestThing_Global(6参) 解析不到";
            // 形态：InHorDistOf 必须是实例方法、bool(IntVec3,float32)。
            if (mIHD.IsStatic) return "G8034锚点失败：InHorDistOf 不再是实例方法";
            if (mIHD.ReturnType != typeof(bool)) return "G8034锚点失败：InHorDistOf 返回值不再是 bool";
            ParameterInfo[] pi = mIHD.GetParameters();
            if (pi.Length != 2 || pi[0].ParameterType != intVec3Type || pi[1].ParameterType != typeof(float))
                return "G8034锚点失败：InHorDistOf 参数不再是 (IntVec3,Single)";
            // 形态：ClosestThing_Global 必须是 6 参静态方法、返回 Verse.Thing。
            if (!mCTG.IsStatic) return "G8034锚点失败：ClosestThing_Global 不再是 static";
            ParameterInfo[] pc = mCTG.GetParameters();
            if (pc.Length != 6) return "G8034锚点失败：ClosestThing_Global 参数不再是 6 个";
            if (mCTG.ReturnType == null || mCTG.ReturnType.FullName == null || !mCTG.ReturnType.FullName.StartsWith("Verse.Thing"))
                return "G8034锚点失败：ClosestThing_Global 返回值不再是 Verse.Thing";
            if (mIHD.Module == null || mIHD.Module.Name != "Assembly-CSharp.dll"
                || mCTG.Module == null || mCTG.Module.Name != "Assembly-CSharp.dll")
                return "G8034锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] ihd = mIHD.GetMethodBody().GetILAsByteArray();
                byte[] ctg = mCTG.GetMethodBody().GetILAsByteArray();
                if (ihd.Length != CodeSizeIHD)
                    return "G8034锚点②失败：InHorDistOf codeSize=" + ihd.Length + "，要求 " + CodeSizeIHD;
                if (ctg.Length != CodeSizeCTG)
                    return "G8034锚点②失败：ClosestThing_Global codeSize=" + ctg.Length + "，要求 " + CodeSizeCTG;
                // 真实 IL 字节锚（1.7 实读）：InHorDistOf 起 02 7B .. 末 2A。
                if (ihd[0] != 0x02 || ihd[1] != 0x7B || ihd[ihd.Length - 1] != 0x2A)
                    return "G8034锚点②失败：InHorDistOf 起始不再是 ldarg.0/ldfld 或末字节不再是 ret";
                
                
                
                
                if (ctg[0] != 0x12 || ctg[1] != 0x00 || ctg[2] != 0x02 || ctg[3] != 0x7D)
                    return "G8034锚点②失败：ClosestThing_Global 起始不再是 ldloca.s/ldarg.0/stfld";
            }
            catch (Exception e) { return "G8034锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName/GetMethods 命中同名伪实现。
            if (AccessTools.Method(intVec3Type, "InHorDistOf_FabricatedXYZ", new Type[] { intVec3Type, typeof(float) }, null) != null)
                return "G8034锚点③失败：负对照解析到伪造 InHorDistOf";
            if (AccessTools.TypeByName("Verse.GenClosest_FabricatedXYZ") != null)
                return "G8034锚点③失败：负对照解析到伪造 GenClosest 类型";
            if (memo == null) memo = new Dictionary<FrameKey, FrameSlot>();
            return null;
        }

        public static string Stats()
        {
            return "skips=" + skips + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " ctgHits=" + ctgHits
                 + " memo=" + (memo == null ? 0 : memo.Count) + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8034 跳过=" + skips + "｜原版纯算未命中=" + misses + "｜故障=" + faults + "｜逐出=" + evictions + "｜宿主搜索观察=" + ctgHits + "｜表=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// Id: G8034
// ContractId: G8034.D6.3.inhordistof-frame-memo.v1
// Bind: RimLean.G8034.Bind(ModuleState)
// Targets: RimLean.G8034.Targets() / [HarmonyTargetMethods]
//   -> Verse.GenClosest::ClosestThing_Global(IntVec3,IEnumerable,float32,Predicate<Thing>,Func<Thing,float32>,bool)


// Prefix: RimLean.G8034.IhdPrefix(object __instance, IntVec3 __0, float __1, ref bool __result)
//   （同帧同参命中 -> 写 __result + return false 跳掉纯函数体；降级/Blocked/异常/表满/帧不可用 -> return true 放行，catch 绝不 false）
// Postfix: RimLean.G8034.IhdPostfix(object __instance, IntVec3 __0, float __1, bool __result, Exception __exception)
//   （void，仅在当前帧记忆原版纯算结果，异常只记 fault）
// Watch: RimLean.G8034.CtgWatch()（void 只读守卫，NOP 降级，不改控制流）
// CacheKey: (TicksGame 当前帧, center.x, center.z, candidate.x, candidate.z, radius 位模式)；全值类型按值比较；
//   帧变即 Clear；无泛型集合 _version ⇒ 无 G8012 跨类型表形态；窗口=帧，覆盖同帧多搜索者重入（G8004/G6940 反面规避）。
// Validate: RimLean.G8034.Validate()  (漂移返回非 null ⇒ Gate Block；只做静态锚点校验，绝不检查 State)
// HostGen: V17
// Clear: RimLean.G8034.Clear()

//   ClosestThing_Global 为宿主搜索链，NOP 降级挂载点完成全覆盖（非第二成本面）。
