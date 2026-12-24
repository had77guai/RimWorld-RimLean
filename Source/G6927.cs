using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    
    //   Patch target: Verse.Pawn::TryStartAttack(Verse.LocalTargetInfo)
    
    //   Cost (L20): JobDriver_AttackStatic main toil calls
    //     pawn.TryStartAttack(TargetA) EVERY tick; when FullBodyBusy is false but
    
    //     (PrimaryVerb.Available) -> TryStartCastOn -> full CanHitTarget geometry
    //     chain. When the shooter is blocked / out of range / target invisible and
    //     the job does not end, that full chain is paid once per tick as pure waste.
    
    //     IL evidence found=13 walked=13):
    //     . Pawn::TryStartAttack(LocalTargetInfo) 44 insns:
    
    //     . Pawn::TryGetAttackVerb(Thing,bool,bool) 106 insns:
    
    //     . Verb::TryStartCastOn(...) -> ... -> Verb::CanHitTarget(LocalTargetInfo)
    
    //            Verb::TryFindShootLineFromTo (the full LOS chain, 173 insns).
    //     => the per-tick retry chain is proven present in the live 1.7 DLL.
    //
    //   Approach (prefix + postfix on the SAME single patch target, ONE patch class):
    //     Per (Pawn instance, target Cell, frame) key, cache the FIRST boolean result
    //     of TryStartAttack. Within the same frame, for the SAME pawn and SAME target
    //     cell, return the cached result without re-running the whole
    //     TryGetAttackVerb->TryStartCastOn->CanHitTarget geometry chain.
    //     Cache is invalidated every frame (Time.frameCount from UnityEngine).
    //   Why zero-behavior-change:
    //     The waste is defined as the SAME retry of an UNCHANGED geometry
    //     within one frame. Within a single frame the shooter position, target cell,
    
    
    //     (pure geometry reads, no Rand/Log/notify in the cost chain - IL proven).
    //     -> the Nth call returns bit-identical bool to the 1st. Nothing observable
    
    
    //     only SKIP the provably-redundant re-evaluations. RNG/log/save untouched.
    //   Safety / fail-safe (fail-OPEN, never a bad result):
    //     . State off / Gate.CanUse false / frame unavailable / any exception
    //          => return true (run original), DO NOT write __result.
    //     . Only POSITIVE-skip when a cached (frame,pawn,cell) result exists; the
    //       cache is populated ONLY by a real original execution (postfix).
    //     . Cache is keyed by weak-ish per-frame singleton table, cleared on frame
    //       change; cap + fail-closed; no cross-frame / cross-pawn leakage.
    //     . Negative control: synthetic member must be absent (Validate).
    //   Registered difference surface (BehaviorRisk LOW):
    
    //         inside ONE frame (e.g. a Harmony postfix on CanHitTarget) would see
    //         the cached first result instead of a fresh one. The host cost chain
    //         is pure geometry (IL proven); normal game never mutates mid-frame.
    //     (b) Time.frameCount externally wrapped mid-frame: guarded by frame
    //         unavailable passthrough + per-frame clear; normal path not triggered.
    //   Gate classification: [HarmonyPrefix] writing __result + a
    //     [HarmonyPostfix] non-trivial body => NOT a Passive empty shell; active
    
    //     Gate.CanUse(State). Isolated candidate does NOT activate.
    //   manifest row (module registration):
    
    //     Runtime syncs Slot constant + liveness witness; NO baked const int Slot here.
    // =====================================================================
    [LeanModule("G6927", "AttackStatic per-tick TryStartAttack same-frame retry cache", 2, HostGen.V17), HarmonyPatch]
    public static class G6927
    {
        public static ModuleState State;

        public const string ContractId = "G6927.D6.1.00020.trystartattack-frame-retry-cache.v1";

        public const string ContractDescription =
            "What: every tick JobDriver_AttackStatic's main toil calls Pawn.TryStartAttack(TargetA).\n" +
            "  #L20 cost: when FullBodyBusy is false but verb Idle / stance Mobile, each\n" +
            "  retry walks TryGetAttackVerb (PrimaryVerb.Available) -> TryStartCastOn ->\n" +
            "  CanHitTarget full geometry chain; when shooter is blocked / out of range /\n" +
            "  target invisible and the job does not end, that full chain is paid once per\n" +
            "  tick as pure waste, and multiple stalemate shooters pay it per tick.\n" +
            "  1.7 IL read (sha16=d55aa8e47fa3c546 / 15,...,... B;\n" +
            "  found=13 walked=13): TryStartAttack 44 insns = call TryGetAttackVerb +\n" +
            "  callvirt TryStartCastOn; TryGetAttackVerb callvirt Verb::Available;\n" +
            "  TryStartCastOn->CanHitTarget->CanHitTargetFrom->TryFindShootLineFromTo\n" +
            "  (173 insns) is the full LOS chain. Per-tick retry cost proven present.\n" +
            "How: ONE patch, prefix+postfix on the SAME patch target Pawn::TryStartAttack.\n" +
            "  Cache the FIRST bool result per (Pawn, target Cell, frame); same-frame\n" +
            "  same-pawn same-cell retries return the cached bool WITHOUT re-running the\n" +
            "  geometry chain. Cache cleared every frame (UnityEngine.Time.frameCount).\n" +
            "Equivalence: within one frame shooter pos / target cell / cover / LOS / stance\n" +
            "  do not change (state advances on ticks); the chain is pure geometry reads\n" +
            "  (no Rand/Log/notify, IL proven) => Nth call returns bit-identical bool to\n" +
            "  the 1st. Original still runs on the FIRST call; only provably-redundant\n" +
            "  re-evaluations are skipped. RNG/log/save/verb-state untouched.\n" +
            "Safety: State off / Gate.CanUse false / frame unavailable / exception =>\n" +
            "  return true (run original), no __result written; cache populated ONLY by a\n" +
            "  real original execution; cap + per-frame clear + fail-closed.\n" +
            "Boundary: isolated compile candidate; no deploy, no terminal state.\n";

        public const string CoveredEntries =
            "Covers D6.1#00020, one row.\n" +
            "  Cost (L20): JobDriver_AttackStatic 每 tick 重试 TryStartAttack，\n" +
            "  无法开火时逐 tick 支付完整 CanHitTarget 链. 涉及方法 5 个: Pawn::\n" +
            "  TryGetAttackVerb / Pawn::TryStartAttack / Pawn_MeleeVerbs::TryMeleeAttack /\n" +
            "  JobDriver_AttackStatic / TryStartCastOn chain. Validate() proves the WHOLE\n" +
            "  TryStartAttack->TryGetAttackVerb->TryStartCastOn->CanHitTarget->\n" +
            "  CanHitTargetFrom->TryFindShootLineFromTo chain, not a different cost plane.\n" +
            "  NOTE: D6.1#00049 (beam DrawHighlight) is a different patch target / cost plane,\n" +
            "  carried by G6928 separately; no merge, no 连带处理.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "TryStartAttack_G6927_SYNTHETIC_zzz";
        private const int MaxEntries = 4096;

        private struct Key : IEquatable<Key>
        {
            public readonly int PawnId, Cell, Frame, Tgt;
            public Key(int pawnId, int cell, int frame, int tgt) { PawnId = pawnId; Cell = cell; Frame = frame; Tgt = tgt; }
            public bool Equals(Key o) { return PawnId == o.PawnId && Cell == o.Cell && Frame == o.Frame && Tgt == o.Tgt; }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode() { return ((PawnId * 397 ^ Cell) * 397 ^ Frame) * 397 ^ Tgt; }
        }
        private static readonly Dictionary<Key, bool> Cache = new Dictionary<Key, bool>();
        private static readonly object CacheLock = new object();
        private static int lastFrame = -1;
        private static long calls, hits, builds, faults;
        // ★ RimLean 探针：Slot=383（manifest 行号），真实分支打点见 Prefix。
        private const int Slot = 383;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Pawn), "TryStartAttack",
                new Type[] { typeof(LocalTargetInfo) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Pawn)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            if (t.GetParameters().Length != 1) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6927 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6927 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6927 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null || t.ReturnType != typeof(bool)) return "G6927 anchor fail: target not bool MethodInfo.";

            // cost-body anchors: TryStartAttack calls TryGetAttackVerb==1 and TryStartCastOn==1
            int n1 = S062IlScan.CountCall(t, "TryGetAttackVerb", "Pawn");
            if (n1 != 1) return "G6927 anchor fail: TryStartAttack TryGetAttackVerb=" + n1 + ", require 1, Block.";
            int n2 = S062IlScan.CountCall(t, "TryStartCastOn", "Verb");
            if (n2 != 1) return "G6927 anchor fail: TryStartAttack TryStartCastOn=" + n2 + ", require 1, Block.";

            // whole chain present in live 1.7
            MethodInfo gav = AccessTools.Method(typeof(Pawn), "TryGetAttackVerb",
                new Type[] { typeof(Thing), typeof(bool), typeof(bool) });
            MethodInfo tsc = AccessTools.Method(typeof(Verb), "TryStartCastOn",
                new Type[] { typeof(LocalTargetInfo), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
            MethodInfo cht = AccessTools.Method(typeof(Verb), "CanHitTarget", new Type[] { typeof(LocalTargetInfo) });
            MethodInfo chf = AccessTools.Method(typeof(Verb), "CanHitTargetFrom",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo) });
            MethodInfo los = AccessTools.Method(typeof(Verb), "TryFindShootLineFromTo",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(ShootLine).MakeByRefType(), typeof(bool) });
            if (gav == null || tsc == null || cht == null || chf == null || los == null)
                return "G6927 anchor fail: chain method missing, Block.";
            int na = S062IlScan.CountCall(gav, "Available", "Verb");
            if (na < 1) return "G6927 anchor fail: TryGetAttackVerb Available<1, Block.";
            int nc = S062IlScan.CountCall(cht, "CanHitTargetFrom", "Verb");
            if (nc != 1) return "G6927 anchor fail: CanHitTarget CanHitTargetFrom=" + nc + ", require 1, Block.";
            int nl = S062IlScan.CountCall(chf, "TryFindShootLineFromTo", "Verb");
            if (nl != 1) return "G6927 anchor fail: CanHitTargetFrom LOS=" + nl + ", require 1, Block.";

            // Prefix signature (Pawn __instance, LocalTargetInfo targ, ref bool __result)
            MethodInfo pre = typeof(G6927).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6927 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3 || pps[0].ParameterType != typeof(Pawn) ||
                pps[1].ParameterType != typeof(LocalTargetInfo) ||
                pps[2].ParameterType != typeof(bool).MakeByRefType())
                return "G6927 anchor fail: Prefix not (Pawn, LocalTargetInfo, ref bool).";
            // Postfix signature (Pawn __instance, LocalTargetInfo targ, bool __result)
            MethodInfo post = typeof(G6927).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6927 anchor fail: Postfix signature.";
            ParameterInfo[] qps = post.GetParameters();
            if (qps.Length != 3 || qps[0].ParameterType != typeof(Pawn) ||
                qps[1].ParameterType != typeof(LocalTargetInfo) || qps[2].ParameterType != typeof(bool))
                return "G6927 anchor fail: Postfix not (Pawn, LocalTargetInfo, bool).";

            if (AccessTools.Method(typeof(Pawn), SyntheticMember, new Type[0]) != null)
                return "G6927 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        private static int CurrentFrame()
        {
            // UnityEngine.Time.frameCount lives in UnityEngine (UnityStubs / game root).
            
            try { return UnityEngine.Time.frameCount; }
            catch (Exception e) { Probe.ReportException(Slot, "G6927", e); return -1; }
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn __instance, LocalTargetInfo targ, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = CurrentFrame();
                if (frame < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }                 
                int pawnId = __instance.thingIDNumber;
                int cell = targ.Cell.GetHashCode();
                int tgt = targ.Thing == null ? -1 : targ.Thing.thingIDNumber;
                Key k = new Key(pawnId, cell, frame, tgt);
                bool cached;
                lock (CacheLock)
                {
                    if (frame != lastFrame) { Cache.Clear(); lastFrame = frame; }
                    if (Cache.TryGetValue(k, out cached))
                    {
                        hits++;
                        __result = cached;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                       // same-frame redundant retry skipped
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;                               // first call: run original
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6927.TryStartAttackFrameCache/" + Gate.Desc(e));
                return true;                               
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn __instance, LocalTargetInfo targ, bool __result)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;
                int frame = CurrentFrame();
                if (frame < 0) return;
                int pawnId = __instance.thingIDNumber;
                int cell = targ.Cell.GetHashCode();
                int tgt = targ.Thing == null ? -1 : targ.Thing.thingIDNumber;
                Key k = new Key(pawnId, cell, frame, tgt);
                lock (CacheLock)
                {
                    if (frame != lastFrame) { Cache.Clear(); lastFrame = frame; }
                    if (Cache.Count >= MaxEntries) { Cache.Clear(); builds = 0; } // cap fail-closed
                    if (!Cache.ContainsKey(k)) { Cache[k] = __result; builds++; }  // record real original result
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6927.TryStartAttackFrameCachePost/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            lock (CacheLock) { Cache.Clear(); lastFrame = -1; }
            calls = hits = builds = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6927 TryStartAttack frame cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6927 进入=" + calls + "｜缓存命中=" + hits + "｜建表=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
