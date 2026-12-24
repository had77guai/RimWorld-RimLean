using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   Named cost (ONE plane, verbatim):
    //     the daily Kin / OpinionOf / ThoughtWorker path re-runs the full family-graph DFS.
    //   "FamilyByBlood 的 HashSet 缓存仅在 RelatedPawns 枚举期间生效，日常 Kin 判定每次触发
    //    FamilyByBlood_Internal 全家族图遍历".
    //
    //   1.7 real IL (host assembly hash d55aa8e47fa3c546):
    
    //       "return get_FamilyByBlood_Internal()". The canCache=true branch is ONLY entered
    //       inside the RelatedPawns enumeration window (get_RelatedPawns sets it, finally
    //       resets). Any independent FamilyByBlood call (Kin.InRelation via
    //       GetRelations/OpinionOf daily path, ThoughtWorker) therefore returns a BRAND-NEW
    //       iterator from get_FamilyByBlood_Internal() every time -> full family-graph DFS
    
    
    
    //       no side effects. PawnRelationWorker_Kin::InRelation consumes it via
    //       Enumerable.Contains (short-circuit) or HashSet fast path.
    //     AddDirectRelation(PawnRelationDef,Pawn) / TryRemoveDirectRelation(...) both call
    //       GainedOrLostDirectRelation and mutate directRelations (List<DirectPawnRelation>)
    //       and pawnsWithDirectRelationsWithMe (HashSet<Pawn>) -> relaying the family graph.
    //
    //   Mechanism (ONE [HarmonyPrefix] on the single getter, fail-open):
    //     A module-owned persistent cache Dictionary<Pawn_RelationsTracker,HashSet<Pawn>>
    //     materializes the FamilyByBlood result ONCE (via reflecting the private
    //     get_FamilyByBlood_Internal, then foreach into a HashSet) and returns that SAME
    
    //     read (reflection) from directRelations.Count and pawnsWithDirectRelationsWithMe
    
    //     changes directRelations.Count -> next Prefix sees a mismatch -> rebuild. This is
    //     a CROSS-CALL (persistent) cache, NOT the host's enumeration-window-only cache,
    //     so the daily Kin/OpinionOf DFS is eliminated WHOLLY (not half).
    //
    
    //     - The returned element SET is the exact full-DFS result; Kin.InRelation Contains
    //       boolean is identical element-by-element.
    //     - get_FamilyByBlood_Internal is a pure iterator; the DFS reads no Rand, writes no
    //       host field, emits no message/letter, does not change call order of any host
    
    
    //     - Prefix returns a HashSet<Pawn> instead of the original iterator; the host's own
    
    //       concrete return type is one the host already produces on the same property.
    //     - fail-open: State off / Gate false / reflection miss / exception => return true,
    //       original getter runs untouched. Zero host field writes (only module counters +
    //       module cache). All GetMethod reflection uses explicit parameter-type arrays
    //       (the G6967 AmbiguousMatchException lesson).
    //
    //   Residual (behavior_risk MEDIUM, registered, NOT claimed absolute zero):
    //     (a) a mod replacing a relation in place with the SAME directRelations.Count would
    //       not trip the count gate (content swap with equal Count); (b) the FIRST call
    //       materializes the full set (one full DFS) whereas the original short-circuits on
    //       the first match for Contains; (c) a mod reflecting on DFS invocation counts or
    //       returning a different IEnumerable identity could observe the substitution.
    //     Final acceptance is decided outside this module; it keeps no bookkeeping.
    //
    
    //   metadata witness TYPE RimLean.G6970; Validate anchors (policy v4 / V17 / Targets==1
    //   / get_FamilyByBlood sig / get_FamilyByBlood_Internal present / both count fields /
    //   Prefix (Pawn_RelationsTracker, ref IEnumerable<Pawn>) -> bool / synthetic absent)
    
    
    //   after AddDirectRelation/TryRemoveDirectRelation the next call rebuilds correctly.
    //
    
    
    // =====================================================================
    [LeanModule("G6970", "FamilyByBlood persistent cross-call cache (single getter Prefix, count-gated, fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6970
    {
        public static ModuleState State;

        public const string ContractId = "G6970.D7.5.00017.familybyblood-persistent-cache.v1";

        public const string ContractDescription =
            @"What (final D7.5 #L17 /  verbatim): the HashSet cache is gated by
canCacheFamilyByBlood and is enabled ONLY inside the RelatedPawns enumeration
window; every independent FamilyByBlood call on the daily Kin / GetRelations /
OpinionOf / ThoughtWorker path returns a fresh get_FamilyByBlood_Internal iterator
and runs the WHOLE family-graph DFS (ancestor+descendant stacks, per-node Children
enumeration) with no memoization. 1.7 real IL (host assembly hash
d55aa8e47fa3c546): get_FamilyByBlood brfalse -> return get_FamilyByBlood_Internal();
get_FamilyByBlood_Internal is a pure iterator ctor (no Rand / no host writes / no side
effect). Named cost = the repeated full-family DFS on every Kin query (ONE plane).

How: ONE [HarmonyPrefix] on Pawn_RelationsTracker::get_FamilyByBlood(). A
module-owned persistent cache Dictionary<tracker,HashSet<Pawn>> materializes the full
result ONCE (reflect private get_FamilyByBlood_Internal, foreach into a HashSet) and
returns that same set on every later call, so ... daily Kin queries yield 1 DFS instead
of ... (the whole named plane removed, not half). Invalidation = real structure counts
read by reflection from directRelations.Count and pawnsWithDirectRelationsWithMe.Count;
any relation add/remove (AddDirectRelation / TryRemoveDirectRelation) changes the List
count -> next call rebuilds. State off / Gate false / probe miss / exception => return
true, original untouched (fail-open). All GetMethod reflection uses explicit parameter-
type arrays (the G6967 AmbiguousMatchException lesson).

Equivalence: returned element set is the exact DFS result (Kin.Contains boolean
identical); the DFS touches no Rand and writes no host field, so skipping repeats cannot
shift the random stream or any host-visible state; the host own canCache=true branch also
returns a HashSet<Pawn> on this same property. Registered residual (behavior_risk
MEDIUM, NOT absolute-zero claim): equal-Count in-place relation content swap; first-call
full materialization vs short-circuit Contains; a mod reflecting on DFS call counts. A/D
by external acceptance review, NOT claimed fixed.

Coexist: no existing module targets get_FamilyByBlood (or its private Internal);
the reader-side OpinionOf
in G6899/G6938/G6939.cs is a different method (not a real same-hang). No merger needed.

Safety: Validate anchors (policy v4 / V17 / Targets==1 / getter sig / private Internal
present / directRelations + pawnsWithDirectRelationsWithMe fields / Prefix
(Pawn_RelationsTracker, ref IEnumerable<Pawn>) -> bool / synthetic absent) any mismatch
=> Block.

Boundary: isolated candidate; not deployed, no bookkeeping entry, no terminal state. ";

        public const string CoveredEntries =
        @"Covers one named cost row.
Named cost: cachedFamilyByBlood works only in the RelatedPawns enumeration window, so
daily Kin/OpinionOf/ThoughtWorker calls each redo the full FamilyByBlood_Internal DFS.
Elimination: the single Prefix makes the cache cross-call persistent and count-gated, so
the whole repeated DFS disappears (not a partial/measurement-only fix). The MEDIUM
residual surfaces above are registered for the gate; THIS ISOLATED CANDIDATE does not
claim the issue fixed. ";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "get_FamilyByBlood_G6970_SYNTHETIC_zzz";

        private sealed class CacheEntry
        {
            public int DirectCount;
            public int ReverseCount;
            public HashSet<Pawn> Set;
        }

        private static readonly object Lock = new object();
        private static readonly Dictionary<Pawn_RelationsTracker, CacheEntry> Cache =
            new Dictionary<Pawn_RelationsTracker, CacheEntry>();
        private static MethodInfo miGetter;
        private static MethodInfo miInternal;
        private static FieldInfo fDirect;
        private static FieldInfo fReverse;
        private static int resolved; // 0=untried 1=ok 2=failed
        private static long calls, hits, builds, faults;
        // Probe slot 397: sampled in Prefix (gated by Probe.S2SlotsReady).
        private const int Slot = 396;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Pawn_RelationsTracker), "get_FamilyByBlood", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Pawn_RelationsTracker)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            if (t.ReturnType != typeof(IEnumerable<Pawn>)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                miGetter = AccessTools.Method(typeof(Pawn_RelationsTracker), "get_FamilyByBlood", new Type[0]);
                miInternal = AccessTools.Method(typeof(Pawn_RelationsTracker), "get_FamilyByBlood_Internal", new Type[0]);
                fDirect = AccessTools.Field(typeof(Pawn_RelationsTracker), "directRelations");
                fReverse = AccessTools.Field(typeof(Pawn_RelationsTracker), "pawnsWithDirectRelationsWithMe");
                if (miGetter == null || miInternal == null || fDirect == null || fReverse == null)
                {
                    resolved = 2; return false;
                }
                if (miInternal.ReturnType != typeof(IEnumerable<Pawn>))
                {
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6970", e); resolved = 2; return false; }
        }

        private static int ReadCount(FieldInfo field, Pawn_RelationsTracker tracker)
        {
            object value = field.GetValue(tracker);
            if (value == null) return -1;
            PropertyInfo p = value.GetType().GetProperty("Count", new Type[0]);
            if (p == null) return -1;
            object c = p.GetValue(value, new object[0]);
            return (c is int) ? (int)c : -1;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6970 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6970 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6970 anchor fail: Targets()=" + tg.Length + ", require 1.";
            if (!EnsureResolved()) return "G6970 anchor fail: host members (getter/Internal/count fields) missing, Block.";
            MethodInfo pre = typeof(G6970).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new Type[] { typeof(Pawn_RelationsTracker), typeof(IEnumerable<Pawn>).MakeByRefType() },
                null);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G6970 anchor fail: Prefix signature (return bool).";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Pawn_RelationsTracker) ||
                pp[1].ParameterType != typeof(IEnumerable<Pawn>).MakeByRefType())
                return "G6970 anchor fail: Prefix not (Pawn_RelationsTracker, ref IEnumerable<Pawn>)->bool.";
            MethodInfo add = AccessTools.Method(typeof(Pawn_RelationsTracker), "AddDirectRelation",
                new Type[] { typeof(PawnRelationDef), typeof(Pawn) });
            MethodInfo rem = AccessTools.Method(typeof(Pawn_RelationsTracker), "TryRemoveDirectRelation",
                new Type[] { typeof(PawnRelationDef), typeof(Pawn) });
            if (add == null || rem == null)
                return "G6970 anchor fail: relation-change methods drifted, Block.";
            if (AccessTools.Method(typeof(Pawn_RelationsTracker), SyntheticMember, new Type[0]) != null)
                return "G6970 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn_RelationsTracker __instance, ref IEnumerable<Pawn> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int dc = ReadCount(fDirect, __instance);
                int rc = ReadCount(fReverse, __instance);
                if (dc < 0 || rc < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CacheEntry existing;
                lock (Lock)
                {
                    if (Cache.TryGetValue(__instance, out existing) &&
                        existing.DirectCount == dc && existing.ReverseCount == rc && existing.Set != null)
                    {
                        __result = existing.Set;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                IEnumerable<Pawn> seq;
                try { seq = (IEnumerable<Pawn>)miInternal.Invoke(__instance, new object[0]); }
                catch (Exception e) { Probe.ReportException(Slot, "G6970", e); return true; }
                if (seq == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                HashSet<Pawn> set = new HashSet<Pawn>();
                foreach (Pawn pawn in seq) set.Add(pawn);
                lock (Lock)
                {
                    Cache[__instance] = new CacheEntry { DirectCount = dc, ReverseCount = rc, Set = set };
                    builds++;
                }
                if (meter) ModuleProbe.Hit(Slot);
                __result = set;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6970.FamilyByBloodCache/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear()
        {
            lock (Lock) { Cache.Clear(); }
            calls = hits = builds = faults = 0;
        }

        public static string Report()
        {
            return "G6970 血亲集合缓存: 调用=" + calls + "｜命中=" + hits + "｜建缓存=" + builds + "｜故障=" + faults + "｜已解析=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6970 FamilyByBlood cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults + ", resolved=" + resolved;
        }
    }
}
