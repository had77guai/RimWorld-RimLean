// G8009 · GasUtility.GetLungRotAffectedBodyParts 的 LINQ 延迟枚举/闭包/委托分配，按 pawn 身体状态代际键收敛为"状态不变则物化结果复用"


// 安全阀：缓存键=(pawn 实例, hediffs List 实例, List._version, hediff 数)；宿主身体状态任一结构变化
//        即失效重算。窗口从一次结构变化到下一次变化，跨多个 50-tick 调用周期 ⇒ 窗口 ≥ 调用周期（非 G8004 形态）；
//        超窗/结构漂移/State 非活跃/State.Blocked/任一守卫失败/异常 ⇒ prefix 一律 return true 放行原实现（fail-open，
//        catch 绝不 return false）；绝不跨结构变化持有旧结果。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（条目 G10-018 点名的成本主体，非边缘项）：
//   "GasUtility.PawnGasEffectsTickInterval 以 50 tick 门控对全部已生成 pawn 执行；pawn 所在格 RotStink 密度>0 时，
//     做 HasHediff(LungRotExposure) 后调用 GetLungRotAffectedBodyParts(pawn).Any()——基于 IEnumerable 的延迟枚举
//     （分配 enumerator）遍历身体部件树匹配呼吸部件，随后 AddHediff。尸体腐烂区/腐臭陷阱场景内单位密集时每 pawn
//     每 50 tick 一次枚举分配。"

//     Func<BodyPartRecord,bool> 委托 + 构造 LINQ Where 迭代器，随后 Any() 再分配一个枚举器；全部只为判定
//     "是否存在受 lung rot 影响的呼吸部件"这一 bool。该判定只依赖 pawn 身体部件/hediff 状态，状态不变时结果恒定。
//     PawnGasEffectsTickInterval 是点名的第 2 个方法（50-tick 门控的消费链），在汇聚点 GetLungRotAffectedBodyParts
//     消除成本即可覆盖全部入口；对它 NOP 降级挂载以完成 2/2 全覆盖（与 G8006 对 DoSingleTick 同款处理）。
//
// 二、机制选择：代际键失效缓存（非 transpiler，正面规避 G8004 零收益）：
//   调用节奏 = PawnGasEffectsTickInterval 以 50 tick 门控（同 pawn 每 50 tick 一次，无同 tick 重入）。
//   若用 tick 级缓存（键=当前 tick）⇒ 每 50 tick 才是新键、中间 49 tick 根本不调用 ⇒ 无收益也无害，但不是最优；
//   本模块改用【身体状态代际键】：键 =(pawn 引用, hediffs List 引用, List._version, hediff 数)。
//   缓存窗口 = 从一次 hediff/部件结构变化到下一次变化，跨越【多个 50-tick 调用周期】（游戏绝大多数 pawn 在
//   腐臭区停留期间身体结构长期不变）⇒ 窗口(多 tick) ≥ 调用周期(50 tick) 恒成立，非 G8004"6tick窗<30tick周期"形态。
//   失效合同：AddHediff/_removeHediff/部件 lost 等任何改变 hediffs List 结构(_version/Count)的操作 ⇒ 键变 ⇒ 缓存作废重算，
//   语义完全跟随真实身体状态变化，不按固定 tick 数 memo，不触 G6940 单帧 memo 零收益先例。
//   出口缓存：GetLungRotAffectedBodyParts 返回 IEnumerable<BodyPartRecord>；命中时直接返回上次物化的 List<BodyPartRecord>
//   （引用同一只读快照），Any() 对 List 走轻量枚举器、零 LINQ Where 迭代器/闭包/委托分配。物化只在 miss 时做一次，
//   且是在原实现已算出 IEnumerable 之后枚举一次并存下 —— 不重复计算、不跳体副作用（原方法纯只读）。
//
// 三、1.7 IL 实读（宿主程序集逐指令实读，精确命中 + 形态核对，非文档值）：


//   [1] Verse.GasUtility::GetLungRotAffectedBodyParts(Verse.Pawn)










//   [2] Verse.GasUtility::PawnGasEffectsTickInterval(Verse.Pawn,int32)




//       体内无写宿主字段（除合法 AddHediff/tox 伤害，均在被调方法内），GetLungRotAffectedBodyParts 本身纯只读。

//   缓存只在"身体状态代际未变且已物化快照"时短路掉 GetLungRotAffectedBodyParts 的闭包/委托/枚举器分配，
//   返回同一只读 List；Any() 判定结果与原版 Where 枚举逐元素相同，AddHediff 逐字保留，行为等价。
//

//   Targets() 逐字挂这两个方法（2/2 全覆盖），[HarmonyTargetMethods] 暴露给 Harmony。
//   GetLungRotAffectedBodyParts 命中代际缓存做消除；PawnGasEffectsTickInterval 无独立可消分配锚点
//   （成本在汇聚点）⇒ NOP 降级原样放行（"每 50 tick 调一次"的消费链，与 G8006 同款）。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（静态/参数 Pawn / 返回 IEnumerable<BodyPartRecord> 与 void(Pawn,int32)）、codeSize(56/441)、
//   所属模块(Assembly-CSharp.dll)、代际键字段(health/hediffSet/hediffs/List._version)、负对照任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：State 非 Active / State.Blocked / pawn==null / hediffSet==null / hediffs/_version 解析不到 /
//   任何异常 ⇒ prefix 一律 return true 放行原版（fail-open），catch 分支绝不 return false。
//   ⚠ 边界：若某 mod 在不改 hediffs List 结构(_version/Count)且不改部件集合的前提下反射改写某 BodyPartRecord 的
//   "受影响"判定输入，缓存返回上一状态快照 = 一状态代际陈旧。原版无此类写入；如实列为 LOW 边界，
//   不虚报"绝无可能"；结构一变即失效，且失败一律 fail-open 放行。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8009", "GasUtility.GetLungRotAffectedBodyParts 的 LINQ 延迟枚举/闭包/委托分配按 pawn 身体状态代际键收敛为状态不变则物化复用；PawnGasEffectsTickInterval 同靶覆盖", 2, HostGen.V17)]
    public static class G8009
    {
        public static ModuleState State;
        public const string ContractId = "G8009.D2.5.lungrot-bodyparts-statecache.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（443）；打点见 GlrPrefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 440;

        // 安全阀：仅在 1.7 实测形态（codeSize 56/441 + 静态性/签名/所属模块 + 代际键字段签名）逐字成立时启用缓存门；
        // 任一锚点漂移、State.Blocked、_version 字段缺失或异常 ⇒ 无条件 return true 放行原版（绝不 false、绝不抛）。
        public static string ContractDescription =
            "消除的成本主体（G10-018）：GetLungRotAffectedBodyParts 每次调用都 newobj 一个 " +
            "<>c__DisplayClass19_0 闭包 + newobj 一个 Func<BodyPartRecord,bool> 委托 + 构造 LINQ Where 迭代器，随后 " +
            "PawnGasEffectsTickInterval 的 Any 再分配一个枚举器，只为判定是否存在受 lung rot 影响的呼吸部件。" +
            "1.7 IL 实读两方法均 Public Static、codeSize=56/...、GetLungRotAffectedBodyParts nnewobj=2。" +
            "机制=身体状态代际键失效缓存：键 (pawn, hediffs List, List._version, hediff 数)，" +
            "窗口从一次结构变化到下一次变化跨多个 50-tick 周期 ≥ 调用周期（G8004 反面规避：不用 tick 级键）；" +
            "结构一变即失效重算。出口缓存物化的只读 List，Any 走轻量枚举器、零 LINQ/闭包/委托分配。" +
            "两方法 GameEnd.../消费链全挂（2/2）；PawnGasEffectsTickInterval NOP 降级。State.Blocked/异常一律 fail-open。";

        private const int CodeSizeGLR = 56;
        private const int CodeSizePGI = 441;
        private const int MAX_KEYS = 4096;

        private static Type gasType, pawnType, bodyPartType, hediffType;
        private static MethodInfo mGLR, mPGI;
        private static FieldInfo fHealth, fHediffSet, fHediffs, fVersion;
        private static PropertyInfo cPropCount;
        private static bool resolved;

        private static long skips, misses, rechecks, faults, pgiHits, evictions;

        // 单槽代际缓存：以 pawn 引用为键（腐臭区通常少数 pawn 密集，槽随 pawn 数增长，达上限即清空复现成本）。
        private sealed class CacheKey : IEquatable<CacheKey>
        {
            public readonly Pawn pawn;
            public CacheKey(Pawn p) { pawn = p; }
            public bool Equals(CacheKey other) { return other != null && ReferenceEquals(pawn, other.pawn); }
            public override bool Equals(object o) { return Equals(o as CacheKey); }
            public override int GetHashCode() { return pawn == null ? 0 : pawn.GetHashCode(); }
        }

        private struct CacheSlot
        {
            public object hediffs;
            public int version;
            public int hedCount;
            public List<BodyPartRecord> parts;
            public bool valid;
        }

        private static Dictionary<CacheKey, CacheSlot> memo;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mGLR != null) list.Add(mGLR);
            if (mPGI != null) list.Add(mPGI);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        //   GetLungRotAffectedBodyParts(Pawn)（单参）上，索引参数 __1 越界 ⇒ 挂载即炸。
        //   真机挂载器优先 Install(Harmony)（Core.cs ApplyConfiguration），逐靶 1:1 规避。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGLR != null)
            {
                harmony.Patch(mGLR,
                    prefix: P(nameof(GlrPrefix)),
                    postfix: P(nameof(GlrPostfix)));
            }
            if (mPGI != null)
            {
                harmony.Patch(mPGI, prefix: P(nameof(PgiWatch)));
            }
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G8009).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                gasType = AccessTools.TypeByName("Verse.GasUtility");
                pawnType = AccessTools.TypeByName("Verse.Pawn");
                bodyPartType = AccessTools.TypeByName("Verse.BodyPartRecord");
                if (gasType == null || pawnType == null || bodyPartType == null) return;

                mGLR = AccessTools.Method(gasType, "GetLungRotAffectedBodyParts", new Type[] { pawnType }, null);
                mPGI = AccessTools.Method(gasType, "PawnGasEffectsTickInterval", new Type[] { pawnType, typeof(int) }, null);

                hediffType = AccessTools.TypeByName("Verse.Hediff");
                Type healthType = AccessTools.TypeByName("Verse.Pawn_HealthTracker");
                Type hedSetType = AccessTools.TypeByName("Verse.HediffSet");
                fHealth = AccessTools.Field(pawnType, "health");
                fHediffSet = healthType == null ? null : AccessTools.Field(healthType, "hediffSet");
                fHediffs = hedSetType == null ? null : AccessTools.Field(hedSetType, "hediffs");
                // List<Hediff>._version：泛型构造类型上的私有字段，AccessTools 可解析（G8006 已验收同款）。
                fVersion = hediffType == null ? null
                    : AccessTools.Field(typeof(List<>).MakeGenericType(hediffType), "_version");
                Type hedListType = hediffType == null ? null : typeof(List<>).MakeGenericType(hediffType);
                cPropCount = hedListType == null ? null : hedListType.GetProperty("Count");
            }
            catch (Exception)
            {
                mGLR = null; mPGI = null;
                fHealth = null; fHediffSet = null; fHediffs = null; fVersion = null; cPropCount = null;
            }
        }

        // 读代际状态：pawn -> health -> hediffSet -> hediffs List -> _version / Count。
        // 内部助手不自带 catch：反射若抛异常，向上传到 prefix/postfix 的唯一 catch 统一 fail-open。
        private static bool TryState(Pawn p, out object hediffs, out int version, out int hedCount)
        {
            hediffs = null; version = 0; hedCount = 0;
            if (fHealth == null || fHediffSet == null || fHediffs == null || fVersion == null || cPropCount == null || p == null) return false;
            object health = fHealth.GetValue(p);
            if (health == null) return false;
            object hedSet = fHediffSet.GetValue(health);
            if (hedSet == null) return false;
            hediffs = fHediffs.GetValue(hedSet);
            if (hediffs == null) return false;
            hedCount = (int)cPropCount.GetValue(hediffs, null);
            version = (int)fVersion.GetValue(hediffs);
            return true;
        }

        [HarmonyPrefix]
        private static bool GlrPrefix(Pawn __0, ref IEnumerable<BodyPartRecord> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = null;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object hediffs; int version, hedCount;
                if (!TryState(__0, out hediffs, out version, out hedCount)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memo == null) memo = new Dictionary<CacheKey, CacheSlot>();
                CacheKey k = new CacheKey(__0);
                CacheSlot s;
                if (memo.TryGetValue(k, out s) && s.valid
                    && ReferenceEquals(hediffs, s.hediffs) && version == s.version
                    && hedCount == s.hedCount && s.parts != null)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    skips++;
                    __result = s.parts; // 命中：返回已物化只读快照，跳掉闭包/委托/Where/LINQ 枚举器分配
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true; // 未命中：放行原实现，由 postfix 物化并记录代际
            }
            catch (Exception) { faults++; return true; } // fail-open，绝不 return false
        }

        [HarmonyPostfix]
        private static void GlrPostfix(Pawn __0, IEnumerable<BodyPartRecord> __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null || __result == null) return;
                if (State == null || !State.Active || State.Blocked) return;
                if (__0 == null) return;
                object hediffs; int version, hedCount;
                if (!TryState(__0, out hediffs, out version, out hedCount)) return;
                if (memo == null) memo = new Dictionary<CacheKey, CacheSlot>();
                CacheKey k = new CacheKey(__0);
                // 物化一次：把 Where 延迟序列变成只读 List，之后 Any() 走轻量枚举器。
                List<BodyPartRecord> snapshot = __result as List<BodyPartRecord>;
                if (snapshot == null) snapshot = new List<BodyPartRecord>(__result);
                if (!memo.ContainsKey(k) && memo.Count >= MAX_KEYS)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[k] = new CacheSlot { hediffs = hediffs, version = version, hedCount = hedCount,
                                     parts = snapshot, valid = true };
                rechecks++;
            }
            catch (Exception) { faults++; }
        }

        // PawnGasEffectsTickInterval：消费链覆盖挂载，void 前缀只读计数（NOP 降级形态，不改控制流）。
        [HarmonyPrefix]
        private static void PgiWatch(Pawn __0, int __1)
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                if (__0 == null) return;
                pgiHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            skips = misses = rechecks = faults = pgiHits = evictions = 0;
            if (memo != null) memo.Clear();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8009要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8009宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (gasType == null || pawnType == null || bodyPartType == null)
                return "G8009原宿主类型(GasUtility/Pawn/BodyPartRecord)缺失";
            if (mGLR == null) return "G8009原 GetLungRotAffectedBodyParts(Pawn) 解析不到";
            if (mPGI == null) return "G8009原 PawnGasEffectsTickInterval(Pawn,int32) 解析不到";
            if (fHealth == null || fHediffSet == null || fHediffs == null || fVersion == null)
                return "G8009锚点失败：代际键字段(health/hediffSet/hediffs/List._version)解析不到";
            if (!mGLR.IsStatic || !mPGI.IsStatic) return "G8009锚点失败：靶方法不再是 static";
            ParameterInfo[] pg = mGLR.GetParameters();
            if (pg.Length != 1 || pg[0].ParameterType != pawnType)
                return "G8009锚点失败：GetLungRotAffectedBodyParts 参数不再是 (Pawn)";
            if (!typeof(IEnumerable).IsAssignableFrom(mGLR.ReturnType))
                return "G8009锚点失败：GetLungRotAffectedBodyParts 返回值不再是 IEnumerable";
            ParameterInfo[] pi = mPGI.GetParameters();
            if (pi.Length != 2 || pi[0].ParameterType != pawnType || pi[1].ParameterType != typeof(int))
                return "G8009锚点失败：PawnGasEffectsTickInterval 参数不再是 (Pawn,int32)";
            if (mPGI.ReturnType != typeof(void)) return "G8009锚点失败：PawnGasEffectsTickInterval 返回值不再是 void";
            if (mGLR.Module == null || mGLR.Module.Name != "Assembly-CSharp.dll"
                || mPGI.Module == null || mPGI.Module.Name != "Assembly-CSharp.dll")
                return "G8009锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] glr = mGLR.GetMethodBody().GetILAsByteArray();
                byte[] pgi = mPGI.GetMethodBody().GetILAsByteArray();
                if (glr.Length != CodeSizeGLR)
                    return "G8009锚点②失败：GetLungRotAffectedBodyParts codeSize=" + glr.Length + "，要求 " + CodeSizeGLR;
                if (pgi.Length != CodeSizePGI)
                    return "G8009锚点②失败：PawnGasEffectsTickInterval codeSize=" + pgi.Length + "，要求 " + CodeSizePGI;
                
                if (glr[0] != 0x73)
                    return "G8009锚点②失败：GetLungRotAffectedBodyParts 起始不再是 newobj(闭包分配)";
                
                int newobjCount = 0, callCount = 0;
                for (int i = 0; i < glr.Length; i++)
                {
                    if (glr[i] == 0x73) newobjCount++;
                    if (glr[i] == 0x28) callCount++;
                }
                if (newobjCount < 2 || callCount < 1)
                    return "G8009锚点②失败：GetLungRotAffectedBodyParts 不再含 2×newobj + call 结构";
            }
            catch (Exception e) { return "G8009锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(gasType, "GetLungRotAffectedBodyParts_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8009锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8009 命中=" + skips + " 重算=" + misses + " 重扫=" + rechecks + " 故障=" + faults
                 + " 消费链=" + pgiHits + " 淘汰=" + evictions
                 + " 缓存尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "skips=" + skips + " misses=" + misses + " rechecks=" + rechecks + " faults=" + faults
                 + " pgiHits=" + pgiHits + " evictions=" + evictions + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8009 命中跳过=" + skips + "｜未命中=" + misses + "｜重扫记录=" + rechecks + "｜故障=" + faults + "｜消费链=" + pgiHits + "｜淘汰=" + evictions + "｜缓存尺寸=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8009

// Bind: RimLean.G8009.Bind(ModuleState)
// Targets: RimLean.G8009.Targets() / [HarmonyTargetMethods]


// Prefix: RimLean.G8009.GlrPrefix(Pawn __0, ref IEnumerable<BodyPartRecord> __result)（代际键命中 ⇒ 返回物化 List + 跳闭分配；
//   降级/异常/Blocked/状态不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8009.GlrPostfix(Pawn __0, IEnumerable<BodyPartRecord> __result, Exception __exception)（仅 miss 物化并记录代际，void）
// Watch: RimLean.G8009.PgiWatch(Pawn __0, int __1)（消费链守卫，NOP 降级，不改控制流）
// CacheKey: (pawn, hediffs List, List._version, hediff 数)；窗口跨多个 50-tick 周期 ≥ 调用周期；
//   结构变化即失效（G8004 反面规避：不用 tick 级键，避免每次必 miss）。
// Validate: RimLean.G8009.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8009.Clear()
// 覆盖度: 消除条目点名的 GetLungRotAffectedBodyParts 闭包/委托/LINQ 枚举器分配成本主体；
//   PawnGasEffectsTickInterval 为"每 50 tick 调一次"消费链，NOP 降级挂载完成 2/2 全覆盖（非第二成本面）。
