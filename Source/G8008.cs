// G8008 · FeedPatientUtility.IsHungry 同 tick 按 pawn 重复饥饿判定收敛为每 tick 每 pawn 一次

// 合同：G8008.D7.1.feedpatient-ishungry-tick-memo.v1
// 安全阀：缓存有效期=单一游戏 tick（tick 变即整表 Clear），MAX_KEYS=4096 达上限即整表清空、成本按原版复现；
//        超窗/超限/State.Blocked/任一守卫失败/异常 ⇒ prefix return true 放行原实现（fail-open，catch 绝不 return false）；
//        绝不跨 tick 持有结果；本文件不含任何收益预测数字。
//

//   "SpawnedHungryPawns 名义上持有 spawnedHungryPawnsResult 缓存字段，但 getter 每次访问都 Clear 后
//    遍历 AllPawnsSpawned 全量列表逐个 FeedPatientUtility.IsHungry（读 needs.food.CurLevelPercentage
//    与 PercentageThreshHungry，后者再调 RaceProps 链/经 MaxLevel→GetStatValue(MaxNutrition,15)
//    缓存检查）重建结果，无脏标记、无失效窗口、无时间维度记忆化。"
//   "该 getter 被 WorkGiver_Breastfeed、WorkGiver_FeedPatient、WorkGiver_DoctorFeed 等三个喂食类
//    WorkGiver 的 PotentialWorkThingsGlobal 直接返回——工作分配系统高频扫描时每次触发全量重扫，
//    同一批饥饿 pawn 在同一 think 周期内被重复全图扫描、三个调用方互不共享。"
//   ⇒ 成本主体 = 同一 pawn 在同一 tick 的 think/工作扫描内被 3+ 次 IsHungry 重复判定，

//     点名方法恰为 FeedPatientUtility::IsHungry(Verse.Pawn) 这 1 个，本补丁 1 个全挂、全覆盖。
//

//   RimWorld.FeedPatientUtility::IsHungry(Verse.Pawn)





//     bool IsHungry(Pawn p){ if (p.needs!=null && p.needs.food!=null)





//   ⇒ 纯只读判定，返回值只由该 pawn 当前 need 状态决定，跳体无外部可观察副作用差异。
//
// 三、缓存窗口 vs 调用周期（G8004 教训：窗口必须 ≥ 调用周期或有同窗口重入者，否则零收益）：
//   窗口 = 单一游戏 tick（GenTicks.TicksGame 变即清空）。调用周期 = 同一 think 周期内 3+ 个
//   喂食类 WorkGiver 的 PotentialWorkThingsGlobal 各自触发 SpawnedHungryPawns getter，
//   每次都对全部 pawn 逐个调 IsHungry ⇒ 同一 pawn 的 IsHungry 在同一 tick 内被调用 3+ 次

//   窗口(1 tick) ≥ 调用周期(同一 tick 内多次重入) ⇒ 首判写槽、后续同 tick 同 pawn 命中跳体，
//   非 G8004 那种"窗口 6tick < 周期 30tick 每次必 miss"的形态，确有消除。
//   注：本补丁只缓存 IsHungry(单 pawn) 的纯读结果，不改 SpawnedHungryPawns 返回的 List 内容或下发时刻
//   ⇒ 与 G3553 刻意规避的"缓存整表导致本 tick 新饿病人晚一 tick 进候选"玩法变更不同形。
//
// 四、覆盖度：
//   点名恰这 1 个方法，本模块 1 个全挂、全完整覆盖 ⇒ 可记「已修复」，模块列填 G8008。

//
// 五、安全阀 / 行为差异面：
//   形态、codeSize(=67)、参数类型(Pawn)、返回类型(bool)、静态性、可见性(public)、声明类型、
//   所属模块、gTicks(int getter)、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行期任何守卫失败/State 非活跃/State.Blocked/tick 不可用/pawn==null/未知目标/异常
//   ⇒ prefix return true 放行原实现（fail-open，宁可多判一次绝不给错值）；catch 分支绝不 return false。
//   ⚠ 残留差异面：同 tick 内若该 pawn 的 food need 在两次 IsHungry 之间合法改变（如中途进食），
//   缓存返回首判值 = 不足一 tick 的滞后，下个 tick 立即重判；与 G8002/G8005/G3494 帧级/刻级缓存
//   同形，属可登记的行为边界（不宣称绝对零差异）。
//
// 六、manifest 登记（由外层接线，本文件只登记不自行注册）：



//   SOURCE 零占用已核（本补丁写入前全仓 .cs 剥注释无一真实挂 IsHungry：G3494 挂 CombinedDisabledWorkTags
//   getter、G3553 挂 TryFindBestFoodSourceFor 私有包装、N3 挂 ShouldBeFedBySomeone/CanFallAsleep、G3491 的 11 个目标无 IsHungry）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8008", "FeedPatientUtility.IsHungry 同 tick 按 pawn 重复饥饿判定收敛为每 tick 每 pawn 一次（刻级记忆+pawn 引用键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8008
    {
        public static ModuleState State;
        public const string ContractId = "G8008.D7.1.feedpatient-ishungry-tick-memo.v1";
        // ★ RimLean 探针：Slot=模块清单行号（442）；打点见 Prefix（Entered=入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 439;

        public static string ContractDescription =
            "安全阀：缓存有效期=单一游戏 tick（tick 变即整表 Clear），MAX_KEYS=4096 达上限即整表清空、成本按原版复现；" +
            "超窗/超限/State.Blocked/守卫失败/异常 ⇒ prefix return true 放行原实现（fail-open，catch 绝不 return false）；绝不跨 tick 持有结果。" +
            "本模块消除这部分成本：SpawnedHungryPawns getter 每次访问全量重扫 " +
            "AllPawnsSpawned 逐 pawn 调 IsHungry（读 CurLevelPercentage + PercentageThreshHungry→GetStatValue 链），" +
            "被 3+ 个喂食类 WorkGiver 在同一 think 周期重复触发、互不共享。1.7 IL 实读 IsHungry " +
            "Public Static bool(Pawn) codeSize=67/nops=23/ncallvirt=2/nnewobj=0/零写宿主字段的纯读方法。" +
            "以 (tick + pawn thingIDNumber) 复合键刻级记忆，同 tick 同 pawn 只判一次，行为等价消除。" +
            "点名恰这 1 个方法，1/1 全挂全完整覆盖。";

        private struct MemoSlot
        {
            public int tick;
            public bool value;
            public bool valid;
        }

        private static Dictionary<int, MemoSlot> memo;
        private static int memoTick = -1;
        private static long hits, misses, faults, evictions;
        private const int TargetCodeSize = 67;
        private const int MAX_KEYS = 4096;

        private static Type fpuType, pawnType;
        private static MethodInfo mIsHungry;
        private static MethodInfo gTicks;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mIsHungry != null) list.Add(mIsHungry);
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
                fpuType = AccessTools.TypeByName("RimWorld.FeedPatientUtility");
                pawnType = AccessTools.TypeByName("Verse.Pawn");
                if (fpuType == null || pawnType == null) return;
                mIsHungry = AccessTools.Method(fpuType, "IsHungry", new Type[] { pawnType }, null);
                gTicks = AccessTools.PropertyGetter(typeof(GenTicks), "TicksGame");
            }
            catch (Exception) { mIsHungry = null; gTicks = null; }
        }

        // 直接静态属性调用（G3494/G8002/G8005 现有模块同款），避免每次付反射 Invoke + 装箱；
        // gTicks（反射）只用于 Validate 的漂移指纹校验，不参与运行期取值。
        private static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static int PawnId(Pawn p)
        {
            try { return p == null ? int.MinValue : p.thingIDNumber; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<int, MemoSlot>();
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn __0, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = false;
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int id = PawnId(__0);
                if (id == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                MemoSlot s;
                if (memo.TryGetValue(id, out s) && s.valid && s.tick == tick)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    __result = s.value;
                    return false; // 命中：写 __result + 跳体（G1432 极性已钉死）
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true; // 未命中：放行原实现，由 Postfix 记账
            }
            catch (Exception) { faults++; return true; } // fail-open，绝不 return false
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn __0, bool __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null) return;
                if (State == null || !State.Active || State.Blocked) return;
                if (__0 == null) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                int id = PawnId(__0);
                if (id == int.MinValue) return;
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                if (!memo.ContainsKey(id) && memo.Count >= MAX_KEYS)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[id] = new MemoSlot { tick = tick, value = __result, valid = true };
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            memoTick = -1;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8008要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8008宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (fpuType == null) return "G8008原 RimWorld.FeedPatientUtility 类型缺失";
            if (pawnType == null) return "G8008原 Verse.Pawn 类型缺失";
            if (mIsHungry == null) return "G8008原 IsHungry(Verse.Pawn) 解析不到";
            if (gTicks == null || gTicks.ReturnType != typeof(int))
                return "G8008原 Verse.GenTicks.TicksGame 不再是 int getter";
            if (!mIsHungry.IsStatic) return "G8008锚点①失败：IsHungry 不再是 static";
            if (!mIsHungry.IsPublic) return "G8008锚点①失败：IsHungry 不再是 public";
            if (mIsHungry.DeclaringType == null || mIsHungry.DeclaringType.FullName != "RimWorld.FeedPatientUtility")
                return "G8008锚点①失败：IsHungry 声明类型漂移";
            ParameterInfo[] ps = mIsHungry.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != pawnType)
                return "G8008锚点①失败：IsHungry 参数不再是 (Verse.Pawn)";
            if (mIsHungry.ReturnType != typeof(bool))
                return "G8008锚点①失败：IsHungry 返回值变成 " + mIsHungry.ReturnType.FullName;
            if (mIsHungry.Module == null || mIsHungry.Module.Name != "Assembly-CSharp.dll")
                return "G8008锚点①失败：IsHungry 所属模块漂移";
            try
            {
                byte[] il = mIsHungry.GetMethodBody().GetILAsByteArray();
                if (il.Length != TargetCodeSize)
                    return "G8008锚点②失败：IsHungry codeSize=" + il.Length + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
            }
            catch (Exception e) { return "G8008锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(fpuType, "IsHungry_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8008锚点③失败：负对照解析到了";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8008 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 记忆刻=" + memoTick
                 + " 记忆尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8008 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜记忆尺寸=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8008
// ContractId: G8008.D7.1.feedpatient-ishungry-tick-memo.v1
// Bind: RimLean.G8008.Bind(ModuleState)

// Validate: RimLean.G8008.Validate()  (形态+codeSize+签名+负对照，漂移返回非 null ⇒ Gate Block)
// 安全阀: 窗口=单 tick；超限/超窗/State.Blocked/异常 ⇒ prefix return true 放行（catch 绝不 return false）
// HostGen: V17
// 挂载: HarmonyTargetMethods Targets() → Prefix(Pawn __0, ref bool __result) / Postfix(Pawn __0, bool __result, Exception __exception)

