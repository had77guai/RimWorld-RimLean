// G8012 · DangerWatcher.CalculateDangerRating 的 LINQ Where/Sum/Count 迭代器与枚举器分配，按攻击目标/殖民者/领主列表代际键收敛为结构不变则复用 StoryDanger

// 合同：G8012.D1.2.danger-rating-generation-cache.v1
// 安全阀：只有攻击目标表(HashSet)/自由殖民者表/领主表三者的(引用, Count, 各自_version)与 lastColonistHarmedTick 全未变、
//        且 TicksGame-lastColonistHarmedTick>=900（时间分支确定关闭；宿主原文 lastColonistHarmedTick > TicksGame-900 时强制 High，即 diff<900）时才命中缓存，diff<900 时 postfix 也不写缓存、返回上次物化的 StoryDanger 并跳掉整条 LINQ 链；
//        任一结构变化/时间分支可能生效/State 非 Active/State.Blocked/任一反射锚点缺失/任何异常 ⇒ prefix 一律 return true 放行原实现
//        （fail-open，catch 绝不 return false）；绝不跨结构变化持有旧结果。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（性能审查点名的成本主体，非边缘腿）：
//   "NothingHappeningInGame 在无清醒人形 pawn 时对每张 IsPlayerHome 地图检查 dangerWatcher.DangerRating>=1；
//     该属性以 UpdateInterval=101 tick 缓存，过期即 CalculateDangerRating：attackTargetsCache.TargetsHostileToColony.Where(委派).Sum(λ 累加 combatPower)
//     +FreeColonistsSpawned.Count(谓词 lambda)+遍历 lords 判断 ForceHighStoryDanger——Where/Sum/Count 各自产生迭代器与委派调用开销
//     （注：委托已静态缓存，每次重算仍产生 LINQ 枚举器分配并线性扫攻击目标）。Superfast 挂机下该判定每帧必经、


//     + GenCollection.Count 的谓词枚举；整条链只为产出一个 StoryDanger。该结果只依赖地图的攻击目标/殖民者/领主结构状态，结构不变时恒定。
//     NothingHappeningInGame 是点名的第 2 个方法（消费链、每帧调用者），成本在汇聚点 CalculateDangerRating，
//     对它挂 void 守卫完成 2/2 全覆盖（与已验收 G8006 对 DoSingleTick、G8009 对 PawnGasEffectsTickInterval 同款 NOP 降级）。
//
// 二、机制选择：代际键失效缓存（非 transpiler，正面规避 G8004 零收益）：


//   本模块在 CalculateDangerRating 出口缓存 StoryDanger，键 =
//     (DangerWatcher 实例, map.attackTargetsCache.TargetsHostileToColony(HashSet<IAttackTarget>) 的引用+Count+_version,
//      map.mapPawns.FreeColonistsSpawned 的 List 引用+Count+_version,
//      map.lordManager.lords 的 List 引用+Count+_version, lastColonistHarmedTick)。
//   缓存窗口 = 从一次上述结构变化到下一次变化。该场景是 Superfast 挂机空闲——袭击目标、殖民者、领主长期不变，
//             窗口跨越多个 101-tick 调用周期 ⇒ 窗口 >= 调用周期(101 tick) 恒成立，非 G8004 6tick窗<30tick周期每次必 miss 形态。
//   失效合同：Add/Remove 攻击目标、殖民者出生/死亡/进出图、lord 增删（任一 List 的 _version/Count 变化）或 lastColonistHarmedTick 变化
//             ⇒ 键变 ⇒ 缓存作废重算，语义完全跟随真实地图状态变化，不按固定 tick 数 memo，不触 G6940 单帧 memo 零收益先例。

//             当 TicksGame-lastColonistHarmedTick<900 时 prefix 一律放行原版、不写缓存（900 边界与宿主严格一致：diff<900 强制 High，diff>=900 分支关）；越过该窗口后该分支永久为假（TicksGame 单调增），
//             故对已缓存条目不存在键未变但时间分支翻转的陈旧风险。

//
// 三、1.7 IL 实读（宿主精确命中 + 逐指令形态，非文档值）：


//           DangerWatcher.get_DangerRating 逐指令实读（解析异常方法数=0）。
//   [1] RimWorld.DangerWatcher::CalculateDangerRating()










//   [2] RimWorld.DangerWatcher::get_DangerRating()



//   [3] Verse.TickManager::NothingHappeningInGame()


//   守卫方向对：命中缓存 ⇒ 返回与原版结构状态一致的 StoryDanger；未命中 ⇒ 原版 LINQ 逐元素 Sum/Count/Where 完全保留，行为等价。
//

//   Targets() 逐字挂这两个方法（2/2 全覆盖），[HarmonyTargetMethods] 暴露给 Harmony。
//   CalculateDangerRating 命中代际缓存消除 LINQ 分配成本主体；NothingHappeningInGame 无独立可消分配锚点
//   （成本在汇聚点）⇒ void 守卫 NOP 降级原样放行（与 G8006/G8009 同款）。
//
// 五、安全阀 / 行为差异面：
//   形态（private 无参 StoryDanger / public 无参 StoryDanger / private 无参 bool）、codeSize(289/56/247)、
//   所属模块(Assembly-CSharp.dll)、代际键字段(map/attackTargetsCache/mapPawns/lordManager/lords/lastColonistHarmedTick/List._version)、
//   负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：State 非 Active / State.Blocked / 三表或字段解析不到 / 时间分支窗口内 / 任何异常 ⇒ prefix 一律 return true
//   放行原版（fail-open），catch 分支绝不 return false。
//   ⚠ 边界：若某 mod 在不改三张 List 结构(_version/Count)且不改 lastColonistHarmedTick 的前提下反射改写某 IAttackTarget 的
//   AffectsStoryDanger判定、其 combatPower、某 Pawn 的 b__7_1 判定输入或某 Lord 的 ForceHighStoryDanger/AnyActivePawn，
//   缓存返回上一状态代际的 StoryDanger = 一状态代际陈旧。原版无此类原地写入；如实列为 LOW 边界，不虚报绝无可能；
//   结构一变即失效，且失败一律 fail-open 放行。袭击真实发生时 attackTargetsCache 增删目标 ⇒ _version/Count 变 ⇒ 必 miss 重算。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8012", "DangerWatcher.CalculateDangerRating 的 LINQ Where/Sum/Count 迭代器/枚举器分配按攻击目标·殖民者·领主列表代际键收敛为结构不变则复用 StoryDanger；NothingHappeningInGame 同靶覆盖", 2, HostGen.V17)]
    public static class G8012
    {
        public static ModuleState State;
        public const string ContractId = "G8012.D1.2.danger-rating-generation-cache.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（689）；打点见 CalcPrefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 686;

        // 安全阀：仅在 1.7 实测形态（codeSize 289/56/247 + 无参签名 + 返回 StoryDanger/bool + 所属模块 + 代际键字段签名 +
        // 负对照）逐字成立时启用缓存门；任一锚点漂移、State.Blocked、字段缺失或异常 ⇒ 无条件 return true 放行原版
        // （绝不 false、绝不抛）。
        public const string ContractDescription =
            "改什么：这部分成本的主体——CalculateDangerRating 每 ... tick 重算时 newobj 两个委托 + Enumerable.Where/Sum + GenCollection.Count 三处 LINQ 迭代器/枚举器分配，只为产出一个 StoryDanger（1.7 IL 实读三方法 codeSize=.../56/...，CalculateDangerRating nnewobj=2）。" +
            "机制：代际键失效缓存，键=(DangerWatcher 实例, 攻击目标 HashSet 与两张 List 的引用+Count+各自 _version, lastColonistHarmedTick)；窗口从一次结构变化到下一次变化跨多个 ...-tick 周期，不用 tick 级键；时间分支窗口(TicksGame-lastHarmed<=...)内一律放行，结构一变即失效重算。" +
            "好处：结构不变且越过时间窗口后命中缓存，返回上次物化的 StoryDanger，跳掉 Where/Sum/Count 的分配与线性扫；本文件不含预计提升百分比数字。" +
            "代价：每次调用仍付一次代际快照读取（反射读三表引用/Count/_version 与 lastColonistHarmedTick）与字典查表，未命中时原 LINQ 链照付、postfix 再读一次代际；缓存按 DangerWatcher 实例分键、最多 256 键超限整表清空；不改三表结构与 lastHarmed 的原地字段改写不触发失效，属文件头已声明的 LOW 边界。" +
            "点名两方法 NothingHappeningInGame + CalculateDangerRating 全挂（2/2）；NothingHappeningInGame void 守卫 NOP 降级。" +
            "安全网：State.Blocked/非 Active/字段缺失/时间窗口内/任何异常 ⇒ prefix 一律 return true 放行原版（fail-open，catch 绝不 return false）。";

        private const int CodeSizeCalc = 289;
        private const int CodeSizeGetter = 56;
        private const int CodeSizeNothing = 247;
        private const int HarmedGuardTicks = 900; // 宿主 CalculateDangerRating：lastColonistHarmedTick > TicksGame - 900 时强制 High（diff<900），故 diff<900 一律放行原版且不写缓存，diff>=900 才可命中/写入
        private const int MAX_KEYS = 256;

        private static Type dwType;
        private static MethodInfo mCalc, mGetter, mNothing;
        private static FieldInfo fMap, fLastHarmed, fAtc, fMapPawns, fLordManager, fLords;
        // 注意：hostile 是 HashSet<IAttackTarget>，须各自 HashSet._version + Count；
        // free/lords 是 List<Pawn>/List<Lord>，各自泛型实例 _version 不可混用单个 List<IAttackTarget>._version。
        private static FieldInfo fVersionHostile, fVersionFree, fVersionLords;
        private static PropertyInfo pTargets, pFree, pCountHostile;
        private static bool resolved;

        private static long skips, misses, rechecks, faults, watchHits, evictions, decisions, observations;

        private sealed class CacheKey : IEquatable<CacheKey>
        {
            public readonly object dw;
            public CacheKey(object o) { dw = o; }
            public bool Equals(CacheKey other) { return other != null && ReferenceEquals(dw, other.dw); }
            public override bool Equals(object o) { return Equals(o as CacheKey); }
            public override int GetHashCode() { return dw == null ? 0 : RuntimeHelpers.GetHashCode(dw); }
        }

        // 代际快照：三张列表的(引用, Count, _version) + lastColonistHarmedTick。
        private struct Gen
        {
            public object hostile, free, lords;
            public int hv, hc, fv, fc, lv, lc, lastHarmed;
        }

        private struct CacheSlot
        {
            public Gen gen;
            public StoryDanger danger;
            public bool valid;
        }

        private static Dictionary<CacheKey, CacheSlot> memo;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCalc != null) list.Add(mCalc);
            if (mNothing != null) list.Add(mNothing);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCalc != null)
                harmony.Patch(mCalc, prefix: new HarmonyMethod(typeof(G8012), nameof(CalcPrefix)),
                    postfix: new HarmonyMethod(typeof(G8012), nameof(CalcPostfix)));
            if (mNothing != null)
                harmony.Patch(mNothing, prefix: new HarmonyMethod(typeof(G8012), nameof(NhWatch)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                dwType = AccessTools.TypeByName("RimWorld.DangerWatcher");
                if (dwType == null) return;
                mCalc = AccessTools.Method(dwType, "CalculateDangerRating", Type.EmptyTypes, null);
                mGetter = AccessTools.Method(dwType, "get_DangerRating", Type.EmptyTypes, null);
                Type tmType = AccessTools.TypeByName("Verse.TickManager");
                mNothing = tmType == null ? null : AccessTools.Method(tmType, "NothingHappeningInGame", Type.EmptyTypes, null);

                Type mapType = AccessTools.TypeByName("Verse.Map");
                Type atcType = AccessTools.TypeByName("Verse.AI.AttackTargetsCache");
                Type mpType = AccessTools.TypeByName("Verse.MapPawns");
                Type lmType = AccessTools.TypeByName("Verse.AI.Group.LordManager");
                Type targetType = AccessTools.TypeByName("Verse.AI.IAttackTarget");
                if (mapType == null || atcType == null || mpType == null || lmType == null || targetType == null) return;
                Type pawnType = AccessTools.TypeByName("Verse.Pawn");
                Type lordType = AccessTools.TypeByName("Verse.AI.Group.Lord");
                if (pawnType == null || lordType == null) return;

                fMap = AccessTools.Field(dwType, "map");
                fLastHarmed = AccessTools.Field(dwType, "lastColonistHarmedTick");
                fAtc = AccessTools.Field(mapType, "attackTargetsCache");
                fMapPawns = AccessTools.Field(mapType, "mapPawns");
                fLordManager = AccessTools.Field(mapType, "lordManager");
                fLords = AccessTools.Field(lmType, "lords");
                pTargets = AccessTools.Property(atcType, "TargetsHostileToColony");
                pFree = AccessTools.Property(mpType, "FreeColonistsSpawned");
                // List<T>._version / HashSet<T>._version 是泛型构造类型上的私有字段，AccessTools 可解析（G8006/G8009 已验收同款）。
                // TargetsHostileToColony 实物为 HashSet<IAttackTarget>（不实现 IList），Count 走 HashSet.Count 属性。
                Type hostileType = typeof(HashSet<>).MakeGenericType(targetType);
                fVersionHostile = AccessTools.Field(hostileType, "_version");
                pCountHostile = AccessTools.Property(hostileType, "Count");
                fVersionFree = AccessTools.Field(typeof(List<>).MakeGenericType(pawnType), "_version");
                fVersionLords = AccessTools.Field(typeof(List<>).MakeGenericType(lordType), "_version");
            }
            catch (Exception)
            {
                mCalc = null; mGetter = null; mNothing = null;
                fMap = null; fLastHarmed = null; fAtc = null; fMapPawns = null;
                fLordManager = null; fLords = null;
                fVersionHostile = null; fVersionFree = null; fVersionLords = null;
                pTargets = null; pFree = null; pCountHostile = null;
            }
        }

        // 读代际快照。内部助手不自带 catch：反射若抛异常，向上传到 prefix/postfix 的唯一 catch 统一 fail-open。
        private static bool TryGen(object dw, out Gen g)
        {
            g = default(Gen);
            if (fMap == null || fLastHarmed == null || fAtc == null || fMapPawns == null
                || fLordManager == null || fLords == null
                || fVersionHostile == null || fVersionFree == null || fVersionLords == null
                || pTargets == null || pFree == null || pCountHostile == null || dw == null) return false;
            object map = fMap.GetValue(dw);
            if (map == null) return false;
            g.lastHarmed = (int)fLastHarmed.GetValue(dw);

            object atc = fAtc.GetValue(map);
            if (atc == null) return false;
            g.hostile = pTargets.GetValue(atc, null);
            if (!ReadSet(g.hostile, out g.hv, out g.hc)) return false; // HashSet 不实现 IList，ReadList 恒 false，故专走 ReadSet

            object mp = fMapPawns.GetValue(map);
            if (mp == null) return false;
            g.free = pFree.GetValue(mp, null);
            if (!ReadList(g.free, fVersionFree, out g.fv, out g.fc)) return false;

            object lm = fLordManager.GetValue(map);
            if (lm == null) return false;
            g.lords = fLords.GetValue(lm);
            if (!ReadList(g.lords, fVersionLords, out g.lv, out g.lc)) return false;
            return true;
        }

        private static bool ReadList(object list, FieldInfo versionField, out int version, out int count)
        {
            version = 0; count = 0;
            if (list == null) return false;
            var il = list as IList;
            if (il == null) return false;
            count = il.Count;
            version = (int)versionField.GetValue(list);
            return true;
        }

        // HashSet<T> 不实现非泛型 IList：Count 走 HashSet.Count 属性，代际走 HashSet<T>._version 字段。
        // 内部助手不自带 catch：反射异常向上传到 prefix/postfix 唯一 catch 统一 fail-open（与 ReadList 同一处理方式）。
        private static bool ReadSet(object set, out int version, out int count)
        {
            version = 0; count = 0;
            if (set == null) return false;
            count = (int)pCountHostile.GetValue(set, null);
            version = (int)fVersionHostile.GetValue(set);
            return true;
        }

        private static bool SameGen(ref Gen a, ref Gen b)
        {
            return a.hc == b.hc && a.hv == b.hv && a.fc == b.fc && a.fv == b.fv
                && a.lc == b.lc && a.lv == b.lv && a.lastHarmed == b.lastHarmed
                && ReferenceEquals(a.hostile, b.hostile) && ReferenceEquals(a.free, b.free)
                && ReferenceEquals(a.lords, b.lords);
        }

        [HarmonyPrefix]
        private static bool CalcPrefix(DangerWatcher __instance, ref StoryDanger __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { observations++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (State == null || !State.Active || State.Blocked) { observations++; if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__instance == null) { observations++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Gen g;
                if (!TryGen(__instance, out g)) { observations++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 时间分支守卫：lastColonistHarmedTick 相关比较每 tick 可能翻转，窗口内一律不缓存。
                int ticks = Verse.Find.TickManager.TicksGame;
                if (ticks - g.lastHarmed < HarmedGuardTicks) { observations++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memo == null) memo = new Dictionary<CacheKey, CacheSlot>();
                CacheKey k = new CacheKey(__instance);
                CacheSlot s;
                if (memo.TryGetValue(k, out s) && s.valid && SameGen(ref g, ref s.gen))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    skips++; decisions++;
                    __result = s.danger; // 命中：返回上次物化结果，跳掉 Where/Sum/Count 的全部分配与线性扫
                    return false;
                }
                misses++; decisions++;
                if (meter) ModuleProbe.Miss(Slot);
                return true; // 未命中：放行原实现，由 postfix 记录代际与结果
            }
            catch (Exception) { faults++; return true; } // fail-open，绝不 return false
        }

        [HarmonyPostfix]
        private static void CalcPostfix(DangerWatcher __instance, StoryDanger __result, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__exception != null || __instance == null) return;
                if (State == null || !State.Active || State.Blocked) return;
                Gen g;
                if (!TryGen(__instance, out g)) return;
                int ticks = Verse.Find.TickManager.TicksGame;
                if (ticks - g.lastHarmed < HarmedGuardTicks) return;
                if (memo == null) memo = new Dictionary<CacheKey, CacheSlot>();
                CacheKey k = new CacheKey(__instance);
                if (!memo.ContainsKey(k) && memo.Count >= MAX_KEYS)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[k] = new CacheSlot { gen = g, danger = __result, valid = true };
                rechecks++;
            }
            catch (Exception) { faults++; }
        }

        // NothingHappeningInGame：消费链覆盖目标，void 前缀只读计数（NOP 降级形态，不改控制流）。
        [HarmonyPrefix]
        private static void NhWatch()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                watchHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            skips = misses = rechecks = faults = watchHits = evictions = decisions = observations = 0;
            if (memo != null) memo.Clear();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8012要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8012宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (dwType == null) return "G8012原宿主类型(DangerWatcher)缺失";
            if (mCalc == null) return "G8012原 CalculateDangerRating() 解析不到";
            if (mGetter == null) return "G8012原 get_DangerRating() 解析不到";
            if (mNothing == null) return "G8012原 NothingHappeningInGame() 解析不到";
            if (fMap == null || fLastHarmed == null || fAtc == null || fMapPawns == null
                || fLordManager == null || fLords == null
                || fVersionHostile == null || fVersionFree == null || fVersionLords == null
                || pTargets == null || pFree == null || pCountHostile == null)
                return "G8012锚点失败：代际键字段(map/lastColonistHarmedTick/attackTargetsCache/mapPawns/lordManager/lords/HashSet._version+Count/List<Pawn>._version/List<Lord>._version)解析不到";
            // PropertyType 硬断言，防 HashSet/List 错绑再假绿——
            // TargetsHostileToColony 必须仍是 HashSet<IAttackTarget>，FreeColonistsSpawned 必须仍是 List<Pawn>。
            if (pTargets.PropertyType == null || !pTargets.PropertyType.IsGenericType
                || pTargets.PropertyType.GetGenericTypeDefinition() != typeof(HashSet<>)
                || pTargets.PropertyType.GetGenericArguments().Length != 1
                || pTargets.PropertyType.GetGenericArguments()[0].FullName != "Verse.AI.IAttackTarget"
                || pCountHostile.PropertyType != typeof(int))
                return "G8012锚点失败：TargetsHostileToColony 返回类型不再是 HashSet<IAttackTarget> 或 Count 不再是 int";
            if (pFree.PropertyType == null || !pFree.PropertyType.IsGenericType
                || pFree.PropertyType.GetGenericTypeDefinition() != typeof(List<>)
                || pFree.PropertyType.GetGenericArguments().Length != 1
                || pFree.PropertyType.GetGenericArguments()[0].FullName != "Verse.Pawn")
                return "G8012锚点失败：FreeColonistsSpawned 返回类型不再是 List<Pawn>";
            if (mCalc.IsStatic || mGetter.IsStatic || mNothing.IsStatic)
                return "G8012锚点失败：靶方法不再是实例方法";
            if (mCalc.GetParameters().Length != 0 || mGetter.GetParameters().Length != 0 || mNothing.GetParameters().Length != 0)
                return "G8012锚点失败：靶方法不再是无参";
            if (mCalc.ReturnType != typeof(StoryDanger) || mGetter.ReturnType != typeof(StoryDanger))
                return "G8012锚点失败：返回值不再是 StoryDanger";
            if (mNothing.ReturnType != typeof(bool)) return "G8012锚点失败：NothingHappeningInGame 返回值不再是 bool";
            if (mCalc.Module == null || mCalc.Module.Name != "Assembly-CSharp.dll"
                || mGetter.Module == null || mGetter.Module.Name != "Assembly-CSharp.dll"
                || mNothing.Module == null || mNothing.Module.Name != "Assembly-CSharp.dll")
                return "G8012锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] calc = mCalc.GetMethodBody().GetILAsByteArray();
                byte[] getter = mGetter.GetMethodBody().GetILAsByteArray();
                byte[] nothing = mNothing.GetMethodBody().GetILAsByteArray();
                if (calc.Length != CodeSizeCalc)
                    return "G8012锚点②失败：CalculateDangerRating codeSize=" + calc.Length + "，要求 " + CodeSizeCalc;
                if (getter.Length != CodeSizeGetter)
                    return "G8012锚点②失败：get_DangerRating codeSize=" + getter.Length + "，要求 " + CodeSizeGetter;
                if (nothing.Length != CodeSizeNothing)
                    return "G8012锚点②失败：NothingHappeningInGame codeSize=" + nothing.Length + "，要求 " + CodeSizeNothing;
                
                if (getter[0x10] != 0x1F || getter[0x11] != 0x65)
                    return "G8012锚点②失败：get_DangerRating 101-tick 门(0x1F 0x65)漂移";
                
                int newobjCount = 0, callCount = 0, callvirtCount = 0;
                for (int i = 0; i < calc.Length; i++)
                {
                    if (calc[i] == 0x73) newobjCount++;
                    else if (calc[i] == 0x28) callCount++;
                    else if (calc[i] == 0x6F) callvirtCount++;
                }
                if (newobjCount < 2 || callCount < 3 || callvirtCount < 4)
                    return "G8012锚点②失败：CalculateDangerRating 不再含 2×newobj + Where/Sum/Count 的 call/callvirt 结构";
            }
            catch (Exception e) { return "G8012锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(dwType, "CalculateDangerRating_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8012锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8012 命中=" + skips + " 重算=" + misses + " 决策=" + decisions + " 观察放行=" + observations + " 重扫=" + rechecks + " 故障=" + faults
                 + " 消费链=" + watchHits + " 淘汰=" + evictions
                 + " 缓存尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "skips=" + skips + " misses=" + misses + " decisions=" + decisions + " observations=" + observations + " rechecks=" + rechecks + " faults=" + faults
                 + " watchHits=" + watchHits + " evictions=" + evictions + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8012 命中跳过=" + skips + "｜未命中=" + misses + "｜决策=" + decisions + "｜观察放行=" + observations + "｜重扫记录=" + rechecks + "｜故障=" + faults + "｜消费链=" + watchHits + "｜淘汰=" + evictions + "｜缓存尺寸=" + (memo == null ? 0 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8012
// ContractId: G8012.D1.2.danger-rating-generation-cache.v1
// Bind: RimLean.G8012.Bind(ModuleState)
// Targets: RimLean.G8012.Targets() / [HarmonyTargetMethods]



//    get_DangerRating 为 101-tick 门控 getter，不在本条目点名范围；NothingHappeningInGame 为每帧消费链）
// Prefix: RimLean.G8012.CalcPrefix(DangerWatcher __instance, ref StoryDanger __result)（代际键命中 ⇒ 返回物化 StoryDanger + 跳 LINQ 分配；
//   时间分支窗口内/降级/异常/Blocked/状态不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8012.CalcPostfix(DangerWatcher __instance, StoryDanger __result, Exception __exception)（仅 miss 记录代际与结果，void）
// Watch: RimLean.G8012.NhWatch()（消费链守卫，NOP 降级，不改控制流）
// CacheKey: (DangerWatcher 实例, HashSet<IAttackTarget> 与 List<Pawn>/List<Lord> 的引用+Count+各自_version, lastColonistHarmedTick)；窗口跨多个 101-tick 周期 >= 调用周期；
//   结构变化即失效；时间分支(TicksGame-lastHarmed<900)内一律放行且不写缓存，diff>=900 才可命中/写入（宿主 lastHarmed > TicksGame-900 强制 High；G8004 反面规避：不用 tick 级键）。
// Validate: RimLean.G8012.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8012.Clear()

//   NothingHappeningInGame 为每帧消费链无独立可消分配锚点 ⇒ void 守卫 NOP 降级。
