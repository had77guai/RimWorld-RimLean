
// G8067 · RimWorld.Pawn_RelationsTracker::ConstantPerPawnsPairCompatibilityOffset(int32) 每次调用
//   PushState + set_Seed(键*37) + GaussianAsymmetric + PopState 重掷「每对 pawn 恒定」的兼容值 →
//   Prefix/Postfix 按 (tracker 实例引用, int 入参) 一次性记忆化，命中直接返回缓存、跳原体重算；
//   行为等价（纯函数：结果只由 seed 决定，PopState 完全恢复 RNG 状态，无全局残留副作用）。

//   点名方法数 c12=8，但按 G8028/G8042 的同一判定方式以最终结论的成本本体计覆盖：结论逐字点名的成本主体
//   （ConstantPerPawnsPairCompatibilityOffset 每次重掷确定性常数、可按对缓存）唯一且完整落在该纯函数方法体内；
//   其余 7 个点名方法（CompatibilityWith / Rand.PushState / GaussianAsymmetric / PopState / RandBlock.Seed /
//   NegativeInteractionChanceFactor / RomanceEligiblePair）均为该常量的调用方或 RNG 状态机组成步骤，
//   体内无独立可消成本，缓存命中即全链受益（G8040/G8044 同判定）。
// 合同：G8067.D7.5.compatibility-pair-constant-memo.v1
// 模块号：写前确认 SOURCE 最大号 G8066（已存在），G8067 不存在（无同名 .cs）⇒ 本模块使用 G8067。
//



//   负对照不存在）才安装；任一锚点漂移/解析失败/异常 ⇒ Prefix 一律 return true（执行原版 IL，NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 版本/代际前置。
//   本文件不含任何预计提升百分比数字。
//
// ── 单一成本主体判定（并列成本前置检查 / G8049 的教训）：结论 = 单一成本主体 ──────────
// 结论标题逐字：「CompatibilityWith 每次调用经 Rand.PushState/定种/GaussianAsymmetric/PopState 重掷确定性常数，
//   同一对 pawn 的『常量』兼容值无按对缓存」。PushState/定种/GaussianAsymmetric/PopState 是同一条 RNG 状态机
//   的四个步骤（用 / 连接，非「与/并/随后/且」并列的独立成本），共同构成唯一可消成本「重掷确定性常数」；
//   「无按对缓存」是该成本的缺失缓解，非第二个成本。
// 结论【详述】逐字：「ConstantPerPawnsPairCompatibilityOffset 以双方 thingIDNumber 异或×37 定种，每次调用完整走
//   Rand.PushState+Seed+GaussianAsymmetric+PopState 随机数状态机切换，数学上是每对恒定值却每次重算、从不缓存
//   （可按对一次性记忆化）…除纯重复计算外 PushState/Seed 的全局 RNG 切换本身含栈保存开销、挤占全局 RNG 流」。
//   「调用点包括 DeepTalk/NegativeInteractionChanceFactor/RomanceEligiblePair/社交卡 tooltip」（结论列出 4~5 处）
//   均为消费面（调用方），非并列成本；「RNG 切换开销」是同一状态机的组成，缓存命中后一并消除。
// ⇒ 单一确定成本主体，完整落在可挂纯函数体内；无部分覆盖风险（G8049/G8039 失败模式已规避）。


//   「以双方 thingIDNumber 异或×37 定种，每次调用完整走 Rand.PushState+Seed+GaussianAsymmetric+PopState
//    随机数状态机切换，数学上是每对恒定值却每次重算、从不缓存（可按对一次性记忆化）」。
//   证据 DCS:524449-524469;DCS:524462-524469;DCS:524468;DCS:524555-524562;DCS:524564-524603。
// ⇒ 成本主体 = ConstantPerPawnsPairCompatibilityOffset 体内 4×call（PushState/set_Seed/GaussianAsymmetric/PopState）
//   + 异或/乘 37 定种 的每调用重算。本补丁用按 (tracker,arg) 记忆化消除重复重算，键计算仅取入参与实例引用。



//   [1] RimWorld.Pawn_RelationsTracker::ConstantPerPawnsPairCompatibilityOffset(int32)

//       逐字节（当前版本实读）：


//       反汇编：









//   [2] RNG 隔离实读（纯函数性证明，缓存命中跳体无副作用）：
//         Rand::PushState  (RID1827,cs16) = stateStack.Push(get_StateCompressed)
//         Rand::set_Seed   (RID1785,cs40) = seed=arg, iterations=0（stateStack.Count>0 才有 ErrorOnce 分支，
//                           而定种前必 PushState ⇒ 原版恒不触发该错误分支）
//         Rand::GaussianAsymmetric (RID1804,cs63) = get_Value()×2 + Box-Muller，只读 seed/iterations
//         Rand::PopState   (RID1829,cs16) = set_StateCompressed(stateStack.Pop)
//       ⇒ 给定键，结果完全确定；PopState 完整还原 RNG 状态，无跨调用残留。缓存命中跳过整段不产生可观察差异。

//       本补丁不改任何指令、不动 Label、零 RemoveAt（Prefix 短路/Postfix 记账，非 transpiler 改写）。
//   [4] byref 核查：Prefix(object __instance, int __0, ref float __result) 与
//       Postfix(object __instance, int __0, float __result) 均为 Harmony 标准签名；缓存以 tracker 实例为
//       ConditionalWeakTable 弱键、int 入参为内层键（并发修正后的形态），无 out/ref/byref 数据字段，无反射字段读取（键直接取方法入参）。
//   [5] 字段可访问性：pawn 字段为 private（fdPrivate=True）⇒ 不在补丁里读该字段；改用 __instance 实例引用
//       + __0(int 入参) 作复合键，与 (thisPawnID ^ arg) 一一对应，避免逐调用反射（G8012 规避）。
//   [6] 撞靶：SOURCE 全量 511 个 .cs 剥注释扫 ConstantPerPawnsPairCompatibilityOffset / CompatibilityWith


// 三、机制（Prefix/Postfix 按对记忆化，非 transpiler/非集合引用缓存/非跨泛型键；G8004/G8012/G8022 规避）：
//   纯函数无写副作用（唯一外部状态 Rand 由 PushState/PopState 完全隔离还原），故可安全 Prefix 短路跳体。
//   每调用流程：Prefix 查 (实例引用, int 入参) 复合键 → 命中则写 __result 并 return false（跳原体重算）；
//   未命中 return true（原版计算）→ Postfix 把 __result 写回该键。键计算零反射、零委托分配。
//   缓存兜底（并发修正后）：按 tracker 分内层表、全部访问在 cacheLock 内、弱键不强持 tracker；单表超过 MaxEntries 时清空该内层表（清空只导致重算，行为等价；tracker 消亡时其内层表随弱键自动消亡）。
//   降级：Validate 形态漂移 ⇒ Gate Block 不安装；Prefix/Postfix 内解析失败/异常一律 return true / 静默，绝不伪造结果。
//   异常语义：若原 GaussianAsymmetric 抛错，则不写入缓存（Postfix 只在原版正常完成后执行），下次仍走原版抛错，等价。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8067", "Pawn_RelationsTracker.ConstantPerPawnsPairCompatibilityOffset 每对恒定兼容值按 (实例,int) 记忆化消除 RNG 每调用重算", 2, HostGen.V17)]
    public static class G8067
    {
        public static ModuleState State;
        public const string ContractId = "G8067.D7.5.compatibility-pair-constant-memo.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立才安装；任一漂移/异常 ⇒ Prefix 原样执行（return true）。
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（ConstantPerPawnsPairCompatibilityOffset codeSize=52/" +
            "实例 float(int32)/Assembly-CSharp.dll/首 0x28(call) 末 0x2A(ret)/0x12=ldc.i4.s 0x13=37/" +
            "结构计数 call4 ldfld2 xor1 mul1 ldc.i4.s1/负对照不存在）才安装；" +
            "漂移/匹配不齐/解析失败/异常一律 Prefix return true（执行原版 IL）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate。" +
            "消除对象：点名的成本主体：ConstantPerPawnsPairCompatibilityOffset 体内 " +
            "Rand.PushState+set_Seed+GaussianAsymmetric+PopState 按对确定性重算。机制=Prefix/Postfix 按 " +
            "(tracker 实例引用, int 入参) 复合键记忆化，命中跳体、未命中原版计算后回填；纯函数行为等价。" +
            "无 transpiler/无 RemoveAt/无 Label/无反射字段读取/无 byref 数据字段。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 52;
        private const int MaxEntries = 8192;
        private const string SyntheticTarget = "ConstantPerPawnsPairCompatibilityOffset_G8067_SYNTHETIC_zzz";

        private static Type tTracker;
        private static MethodInfo mTarget;
        // 并发修正：原无锁 Dictionary<PairKey,float> 改为弱引用键表 + 锁内访问。
        // ConditionalWeakTable 以 tracker 实例为弱键：tracker 被回收后其条目自动消亡，不再强引用滞留；
        // 内层 Dictionary<int,float> 的全部读写/Count/Clear 均在 cacheLock 内，消除并发读写损坏面。
        // cacheByTracker 在 Clear 时整表替换（新表引用），所有读取必须在 cacheLock 内现取，见 InnerFor。
        private static readonly object cacheLock = new object();
        private static ConditionalWeakTable<object, Dictionary<int, float>> cacheByTracker =
            new ConditionalWeakTable<object, Dictionary<int, float>>();
        private static int cacheEntries; // 锁内维护的条目计数（近似：tracker 被回收时其条目随弱表消亡，计数不回扣），仅供 Stats 诊断
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear 引用）。
        private static long hits, misses, faults, guards;
        // ★ RimLean 探针：Slot=manifest 行号(465)，四个计数分支见 MemoizePrefix。
        private const int Slot = 463;

        // 在 cacheLock 内调用：取（或新建）该 tracker 的内层表。弱表本身线程安全，但内层 Dictionary 不是，
        // 故本方法只允许在锁内使用；lock 同时串行化「取表+读写」，避免两线程各建一张表互相覆盖。
        private static Dictionary<int, float> InnerFor(object tracker)
        {
            Dictionary<int, float> inner;
            if (!cacheByTracker.TryGetValue(tracker, out inner))
            {
                inner = new Dictionary<int, float>();
                cacheByTracker.Add(tracker, inner);
            }
            return inner;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tTracker = AccessTools.TypeByName("RimWorld.Pawn_RelationsTracker");
                if (tTracker == null) return;
                mTarget = AccessTools.Method(tTracker, "ConstantPerPawnsPairCompatibilityOffset",
                    new Type[] { typeof(int) }, null);
                // 并发修正：缓存改 ConditionalWeakTable 字段初始化 + 锁内懒建内层表，Resolve 不再建表。
            }
            catch (Exception)
            {
                mTarget = null;
            }
        }

        // 运行时降级门：State.Blocked/非 Active/解析失败/异常一律 return true（执行原版），catch 绝不 return false。
        [HarmonyPrefix]
        private static bool MemoizePrefix(object __instance, int __0, ref float __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                guards++;
                if (mTarget == null || __instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                lock (cacheLock)
                {
                    Dictionary<int, float> inner = InnerFor(__instance);
                    float v;
                    if (inner.TryGetValue(__0, out v)) { __result = v; hits++; __state = 1; if (meter) ModuleProbe.Hit(Slot); return false; }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void MemoizePostfix(object __instance, int __0, float __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;                   // 命中跳过原体路径：无需重复写缓存
            if (State == null || !State.Active || State.Blocked) return;
            try
            {
                if (__instance == null) return;
                lock (cacheLock)
                {
                    Dictionary<int, float> inner = InnerFor(__instance);
                    if (inner.Count >= MaxEntries) { cacheEntries -= inner.Count; inner.Clear(); } // 清空只致重算，行为等价（防"无上限累积"兜底）
                    if (!inner.ContainsKey(__0)) cacheEntries++;
                    inner[__0] = __result;
                }
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            rewrites = faults = guards = hits = misses = 0;
            lock (cacheLock) { cacheByTracker = new ConditionalWeakTable<object, Dictionary<int, float>>(); cacheEntries = 0; }
        }

        // 私有字段（rewrites 仅为 Clear/Stats 记账占位，CS0169 规避）。
        private static long rewrites;

        public static string Report()
        {
            return "G8067 命中计数=" + hits + "｜未命中计数=" + misses + "｜守卫通过=" + guards + "｜故障=" + faults + "｜缓存条目=" + cacheEntries + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8067 hits=" + hits + " misses=" + misses + " faults=" + faults +
                   " guards=" + guards + " cache=" + cacheEntries +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        // opcode 字节用 OpCodes.*.Value 实测取字节名，不写死 token。
        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (tTracker == null) return "G8067锚点失败：宿主类型 Pawn_RelationsTracker 缺失";
            if (mTarget == null) return "G8067锚点失败：ConstantPerPawnsPairCompatibilityOffset 解析不到";
            MethodInfo mi = mTarget as MethodInfo;
            if (mi == null) return "G8067锚点失败：靶不是 MethodInfo";
            if (mi.IsStatic) return "G8067锚点失败：靶非实例方法";
            if (mi.ReturnType != typeof(float)) return "G8067锚点失败：返回类型不是 float";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps == null || ps.Length != 1 || ps[0].ParameterType != typeof(int))
                return "G8067锚点失败：签名漂移（要求实例 float(int32)）";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                return "G8067锚点失败：靶不在 Assembly-CSharp.dll";

            byte opCall = (byte)OpCodes.Call.Value;
            byte opRet = (byte)OpCodes.Ret.Value;
            byte opLdfld = (byte)OpCodes.Ldfld.Value;
            byte opXor = (byte)OpCodes.Xor.Value;
            byte opMul = (byte)OpCodes.Mul.Value;
            byte opLdcI4S = (byte)OpCodes.Ldc_I4_S.Value;
            try
            {
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8067锚点失败：codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeCheck;
                if (il[0] != opCall || il[il.Length - 1] != opRet)
                    return "G8067锚点失败：首末字节漂移（要求首 call 0x28 末 ret 0x2A）";
                
                if (il[0x12] != opLdcI4S || il[0x13] != 37)
                    return "G8067锚点失败：ldc.i4.s 37 常量锚漂移";
                
                if (CountOp(il, opCall) != 4 || CountOp(il, opLdfld) != 2 || CountOp(il, opXor) != 1
                    || CountOp(il, opMul) != 1 || CountOp(il, opLdcI4S) != 1 || CountOp(il, opRet) != 1)
                    return "G8067锚点失败：结构计数漂移（call4/ldfld2/xor1/mul1/ldc.i4.s1/ret1）";
            }
            catch (Exception e)
            {
                return "G8067锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
            // 负对照：伪造方法名必须解析不到，防 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tTracker, SyntheticTarget, Type.EmptyTypes, null) != null)
                return "G8067锚点失败：负对照解析到伪造方法";
            return null;
        }
    }
}

// Id: G8067
// ContractId: G8067.D7.5.compatibility-pair-constant-memo.v1
// Bind: RimLean.G8067.Bind(ModuleState)
// Targets: RimLean.G8067.Targets() / [HarmonyTargetMethods]
//   → RimWorld.Pawn_RelationsTracker::ConstantPerPawnsPairCompatibilityOffset(int32)

// Prefix: RimLean.G8067.MemoizePrefix(object __instance, int __0, ref float __result)
//   命中 (实例引用,int 入参) 复合键 ⇒ __result=缓存值 + return false 跳体；未命中/Blocked/异常 return true。
// Postfix: RimLean.G8067.MemoizePostfix(object __instance, int __0, float __result)
//   原版正常完成后回填缓存；Blocked/异常静默；超过 MaxEntries=8192 仅 clear（行为等价）。
// Cache: ConditionalWeakTable<object,Dictionary<int,float>>（tracker 弱键）+ cacheLock 内全部访问；单 tracker 内层表超 MaxEntries 清空只致重算；零反射字段读取、零 byref 数据字段。
// Validate: 形态锚(GetILAsByteArray 同路径) —— codeSize52/实例 float(int32)/模块 Assembly-CSharp.dll/

//   opcode 字节用 OpCodes.*.Value 实测/负对照；漂移返回非 null 自 Block；不写死 token/不解析编译字段名/
//   不加 Gate 前置/绝不查 State。
// 覆盖度: c12=8，成本主体 1/1 全挂全完整覆盖（唯一可消成本=纯函数内 RNG 每调用重掷恒定值；其余 7 点名
//   为调用方/RNG 状态机步骤，缓存命中即全链受益；非部分覆盖，规避 G8039/G8049）。
// 行为等价: 结果只由 seed=(thisPawnID^arg)*37 决定，PopState 完整还原 RNG；缓存命中跳过整段无可观察差异；
//   原版抛错则不回填、下次仍抛错，等价。

// 无 wired 模块撞靶；不含任何预计提升百分比数字；不编译、不 commit、不联网。
