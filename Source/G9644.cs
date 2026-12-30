using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9644 — GetRelations/Children 关系查询缓存 + 全关系写点统一失效
    
    // 模块职责：本模块只缓存纯读关系查询 GetRelations 与 Children/ChildrenCount，
    // 并在所有已确认关系结构写点前清空，消除重复全def/反向关系枚举而不改关系语义。
    //
    // 1.7 真 IL 实读（Assembly-CSharp 1.7）：
    //   GetRelations 22B/9指令只创建迭代器；MoveNext 147指令逐 AllDefsListForReading
    //     调 Worker.InRelation，血亲worker递归，末尾 Kin Worker.InRelation。
    //   get_Children 15B/6指令创建迭代器；MoveNext 88指令枚举反向HashSet并扫各directRelations。
    //   get_ChildrenCount 12B/4指令=Children+Enumerable.Count。
    //   Add/Remove/Elevate/Cleanup/ClearAllNonBloodRelations 均写 directRelations/
    //     virtualRelations/pawnsWithDirectRelationsWithMe，已逐个真IL确认。
    //
    // 机制：
    //   · GetRelations 按有序(pawnA,pawnB)缓存只读物化序列；Children 按tracker缓存只读List；
    //   · ChildrenCount 直接回放缓存计数；
    //   · 9个结构写点 Prefix 先 Invalidate，再让原版执行；异常/部分写也已在写前失效；
    //   · 只读包装禁止调用方把缓存当可变List；原版消费者均只枚举。
    //
    // 覆盖边界：
    //   · 重复 GetRelations 的全def/血亲递归主体完整缓存；
    //   · Children/ChildrenCount 双扫主体完整缓存；
    //   · OpinionOf/TotalOpinionOffset/UI 调用方只受益，不宣称其成本已修复；
    //   · 与 G6970 FamilyByBlood 缓存同链但目标方法不同，可并存。
    //
    // 行为差异（风险中等）：
    //   · 迭代器惰性改为一次性物化只读序列；若 mod 在获取 IEnumerable 后、枚举前改关系，
    //     原版会看到新关系，缓存版返回旧快照；1.7 消费点均立即枚举；
    //   · 未覆盖通过反射直接改 private 关系字段的 mod；所有原版结构写点已覆盖；
    //   · 不写宿主字段、不改 RNG/日志/信件/存档。
    // =====================================================================
    [LeanModule("G9644", "GetRelations/Children 纯读关系查询缓存与结构写点统一失效", 2, HostGen.V17), HarmonyPatch]
    public static class G9644
    {
        public static ModuleState State;
        private const int Slot = 511;
        public const string ContractId = "G9644.D7.5.relation-query-cache.v1";

        public const string ContractDescription =
            "本模块只缓存纯读关系查询 GetRelations 与 Children/ChildrenCount，并在所有已确认关系结构写点前清空，消除重复全def/反向关系枚举而不改关系语义。\n" +
            "覆盖 GetRelations 与 Children/ChildrenCount 的查询主体；OpinionOf/TotalOpinionOffset/UI 调用方只受益。\n" +
            "机制：有序pawn对缓存GetRelations只读物化序列；tracker缓存Children只读List与Count；Add/RemoveDirectRelation×2/RemoveRelation(RelationshipRecord)/TryRemove/Elevate/Cleanup/ClearAll/ExposeData写点Prefix先清空。\n" +
            "安全：State/Gate不通过、空参数、物化异常均return true；Validate 固定查询与写点签名/指纹、只读返回形状和负对照。\n" +
            "残余：获取IEnumerable后到枚举前若关系被mod改写，原版惰性迭代会看到新值而缓存返回旧快照；1.7消费点均立即枚举。不写宿主字段、不改RNG/日志/信件/存档。";

        private struct PairKey : IEquatable<PairKey>
        {
            public readonly Pawn A;
            public readonly Pawn B;
            public PairKey(Pawn a, Pawn b) { A = a; B = b; }
            public bool Equals(PairKey other) { return ReferenceEquals(A, other.A) && ReferenceEquals(B, other.B); }
            public override bool Equals(object obj) { return obj is PairKey && Equals((PairKey)obj); }
            public override int GetHashCode() { return (RuntimeHelpers.GetHashCode(A) * 397) ^ RuntimeHelpers.GetHashCode(B); }
        }

        private static readonly Dictionary<PairKey, ReadOnlyCollection<PawnRelationDef>> RelationsCache =
            new Dictionary<PairKey, ReadOnlyCollection<PawnRelationDef>>();
        private static readonly Dictionary<Pawn_RelationsTracker, ReadOnlyCollection<Pawn>> ChildrenCache =
            new Dictionary<Pawn_RelationsTracker, ReadOnlyCollection<Pawn>>();
        private static readonly Dictionary<Pawn_RelationsTracker, int> CountCache =
            new Dictionary<Pawn_RelationsTracker, int>();

        private static MethodInfo mGetRelations, mChildren, mChildrenCount;
        private static MethodInfo[] mMutations;
        private static bool resolved, resolveFailed;
        private static long generation, calls, hits, misses, faults, invalidations;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (!resolved) return new MethodBase[0];
            var list = new List<MethodBase>(11) { mGetRelations, mChildren, mChildrenCount };
            list.AddRange(mMutations);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            if (resolveFailed) return;
            try
            {
                Type tracker = typeof(Pawn_RelationsTracker);
                mGetRelations = AccessTools.Method(typeof(PawnRelationUtility), "GetRelations", new Type[] { typeof(Pawn), typeof(Pawn) });
                mChildren = AccessTools.Method(tracker, "get_Children", Type.EmptyTypes);
                mChildrenCount = AccessTools.Method(tracker, "get_ChildrenCount", Type.EmptyTypes);
                mMutations = new MethodInfo[]
                {
                    AccessTools.Method(tracker, "AddDirectRelation", new Type[] { typeof(PawnRelationDef), typeof(Pawn) }),
                    AccessTools.Method(tracker, "RemoveDirectRelation", new Type[] { typeof(DirectPawnRelation) }),
                    AccessTools.Method(tracker, "RemoveDirectRelation", new Type[] { typeof(PawnRelationDef), typeof(Pawn) }),
                    AccessTools.Method(tracker, "TryRemoveDirectRelation", new Type[] { typeof(PawnRelationDef), typeof(Pawn) }),
                    AccessTools.Method(tracker, "ElevateToVirtualRelation", new Type[] { typeof(DirectPawnRelation) }),
                    AccessTools.Method(tracker, "CleanupVirtualRelationReferences", Type.EmptyTypes),
                    AccessTools.Method(tracker, "ClearAllNonBloodRelations", Type.EmptyTypes),
                    AccessTools.Method(tracker, "ExposeData", Type.EmptyTypes),
                    
                    //   RemoveRelation(RelationshipRecord) 内部会 virtualRelations.RemoveAt；GetRelations/Children 快路径读这些结构，
                    
                    AccessTools.Method(tracker, "RemoveRelation", new Type[] { typeof(RelationshipRecord) })
                };
                if (mGetRelations == null || mChildren == null || mChildrenCount == null)
                {
                    resolveFailed = true;
                    return;
                }
                for (int i = 0; i < mMutations.Length; i++)
                    if (mMutations[i] == null) { resolveFailed = true; return; }
                resolved = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9644", e);
                resolveFailed = true;
            }
        }

        private static HarmonyMethod Patch(string name)
        {
            MethodInfo m = typeof(G9644).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("G9644." + name);
            return new HarmonyMethod(m);
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new ArgumentNullException("harmony");
            if (!resolved) throw new MissingMethodException("G9644 targets unresolved");
            harmony.Patch(mGetRelations, prefix: Patch(nameof(RelationsPrefix)), postfix: Patch(nameof(RelationsPostfix)));
            harmony.Patch(mChildren, prefix: Patch(nameof(ChildrenPrefix)), postfix: Patch(nameof(ChildrenPostfix)));
            harmony.Patch(mChildrenCount, prefix: Patch(nameof(CountPrefix)), postfix: Patch(nameof(CountPostfix)));
            for (int i = 0; i < mMutations.Length; i++)
                harmony.Patch(mMutations[i], prefix: Patch(nameof(InvalidatePrefix)));
        }

        private static void Invalidate()
        {
            RelationsCache.Clear();
            ChildrenCache.Clear();
            CountCache.Clear();
            generation++;
            invalidations++;
        }

        // 不检查 Gate：即使模块暂时处于审计/非主线程降级，写点也必须清掉旧快照。
        [HarmonyPrefix]
        private static void InvalidatePrefix(Pawn_RelationsTracker __instance)
        {
            Invalidate();
        }

        [HarmonyPrefix]
        private static bool RelationsPrefix(Pawn __0, Pawn __1, ref IEnumerable<PawnRelationDef> __result, out bool __state)
        {
            __state = false;
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__0 == null || __1 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                PairKey key = new PairKey(__0, __1);
                ReadOnlyCollection<PawnRelationDef> value;
                if (RelationsCache.TryGetValue(key, out value))
                {
                    __result = value;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.RelationsPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void RelationsPostfix(Pawn __0, Pawn __1, IEnumerable<PawnRelationDef> __result,
            bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || __result == null || !Gate.CanUse(State)) return;
            try
            {
                var list = new List<PawnRelationDef>();
                foreach (PawnRelationDef def in __result) list.Add(def);
                if (RelationsCache.Count >= 4096) RelationsCache.Clear();
                RelationsCache[new PairKey(__0, __1)] = list.AsReadOnly();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.RelationsPostfix/" + Gate.Desc(e)); }
        }

        [HarmonyPrefix]
        private static bool ChildrenPrefix(Pawn_RelationsTracker __instance, ref IEnumerable<Pawn> __result, out bool __state)
        {
            __state = false;
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                ReadOnlyCollection<Pawn> value;
                if (ChildrenCache.TryGetValue(__instance, out value))
                {
                    __result = value;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.ChildrenPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void ChildrenPostfix(Pawn_RelationsTracker __instance, IEnumerable<Pawn> __result,
            bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || __result == null || !Gate.CanUse(State)) return;
            try
            {
                var list = new List<Pawn>();
                foreach (Pawn pawn in __result) list.Add(pawn);
                ReadOnlyCollection<Pawn> ro = list.AsReadOnly();
                if (ChildrenCache.Count >= 2048) { ChildrenCache.Clear(); CountCache.Clear(); }
                ChildrenCache[__instance] = ro;
                CountCache[__instance] = list.Count;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.ChildrenPostfix/" + Gate.Desc(e)); }
        }

        [HarmonyPrefix]
        private static bool CountPrefix(Pawn_RelationsTracker __instance, ref int __result, out bool __state)
        {
            __state = false;
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                int count;
                if (CountCache.TryGetValue(__instance, out count))
                {
                    __result = count;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                ReadOnlyCollection<Pawn> children;
                if (ChildrenCache.TryGetValue(__instance, out children))
                {
                    __result = children.Count;
                    CountCache[__instance] = children.Count;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.CountPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void CountPostfix(Pawn_RelationsTracker __instance, int __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || !Gate.CanUse(State)) return;
            try { CountCache[__instance] = __result; }
            catch (Exception e) { faults++; Gate.Block(State, "G9644.CountPostfix/" + Gate.Desc(e)); }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9644要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9644只在1.7实测锚点下取证";
            if (!resolved || Targets().Length != 12) return "G9644查询/写点目标方法不完整，要求12";
            if (!mGetRelations.IsStatic || mGetRelations.ReturnType != typeof(IEnumerable<PawnRelationDef>) ||
                S062IlScan.CodeSize(mGetRelations) != 22 || S062IlScan.CountInstructions(mGetRelations) != 9)
                return "G9644 GetRelations 指纹漂移，要求22/9";
            if (mChildren.DeclaringType != typeof(Pawn_RelationsTracker) || mChildren.IsStatic ||
                mChildren.ReturnType != typeof(IEnumerable<Pawn>) || S062IlScan.CodeSize(mChildren) != 15 ||
                S062IlScan.CountInstructions(mChildren) != 6)
                return "G9644 get_Children 指纹漂移，要求15/6";
            if (mChildrenCount.DeclaringType != typeof(Pawn_RelationsTracker) || mChildrenCount.IsStatic ||
                mChildrenCount.ReturnType != typeof(int) || S062IlScan.CodeSize(mChildrenCount) != 12 ||
                S062IlScan.CountInstructions(mChildrenCount) != 4)
                return "G9644 get_ChildrenCount 指纹漂移，要求12/4";
            int[] sizes = { 611, 19, 104, 540, 72, 74, 205, 579, 57 };
            int[] insns = { 249, 7, 53, 201, 24, 23, 81, 207, 26 };
            for (int i = 0; i < mMutations.Length; i++)
            {
                if (mMutations[i].DeclaringType != typeof(Pawn_RelationsTracker) ||
                    S062IlScan.CodeSize(mMutations[i]) != sizes[i] || S062IlScan.CountInstructions(mMutations[i]) != insns[i])
                    return "G9644关系写点指纹漂移：" + mMutations[i].Name;
            }
            if (AccessTools.Method(typeof(PawnRelationUtility), "GetRelations_G9644_SYNTHETIC",
                    new Type[] { typeof(Pawn), typeof(Pawn) }) != null)
                return "G9644负对照失守";
            return null;
        }

        public static void Clear()
        {
            Invalidate();
            calls = hits = misses = faults = invalidations = 0;
            generation = 0;
        }

        public static string Report()
        {
            return "G9644 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults +
                   " invalidations=" + invalidations + " generation=" + generation +
                   "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Diagnostics()
        {
            return "G9644 calls=" + calls + " hits=" + hits + " misses=" + misses +
                   " faults=" + faults + " invalidations=" + invalidations +
                   " generation=" + generation + " relations=" + RelationsCache.Count + " children=" + ChildrenCache.Count;
        }
    }
}

// ── manifest 尾注（由框架主入口统一接线；本文件不改动其它源码/正式清单）────────────────────────
// Id: G9644
// ContractId: G9644.D7.5.relation-query-cache.v1
// Bind: RimLean.G9644.Bind(ModuleState)
// Targets: GetRelations / get_Children / get_ChildrenCount + 9个关系结构写点
// Install: 显式逐目标；查询Prefix+Postfix，写点Prefix先Invalidate
// RuntimeGate: 查询Gate.CanUse(State)，异常=>true；写点清缓存不依赖Gate
// Validate: 查询22/9、15/6、12/4 + 写点指纹 + 负对照

// Coexist: G6970 目标 FamilyByBlood，不同方法/不同写集；G6939 目标 Notify dirty，可并存
// Clear: RimLean.G9644.Clear()
