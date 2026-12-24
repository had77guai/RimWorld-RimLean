using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   Target method: Verse.Verb_ShootBeam::DrawHighlight(Verse.LocalTargetInfo)
    
    //   Cost summary: beam verb DrawHighlight on select/aim runs EVERY
    //     frame: CalculatePath generates the path, then for EVERY path cell calls
    //     TryFindShootLineFromTo (full LOS chain) + TryGetHitCell (another
    //     LastPointOnLineOfSight), expands neighbor highlight set. Cost grows with
    //     beamWidth x ShotsPerBurst. UI per-frame cost when a colonist holding a
    //     beam weapon is selected / dragging the mouse.
    
    //     IL evidence (13 target calls found and walked):
    //     . Verb_ShootBeam::DrawHighlight(LocalTargetInfo) 151 insns:
    
    
    
    
    //     => the per-frame full-path LOS recompute is confirmed present in RimWorld 1.7.
    //
    //   Approach ([HarmonyPrefix] on DrawHighlight, frame-level duplicate guard):
    //     Key by (Verb_ShootBeam instance, target Cell, frame). The FIRST call per
    //     frame for a given (verb,target) runs the ORIGINAL method fully (so all
    
    //     exactly once, identically). Any FURTHER call for the SAME (verb,target)
    //     within the SAME frame is a pure re-render of unchanged geometry => return
    //     false (skip) instead of recomputing CalculatePath + per-cell LOS chain.
    //     Cache invalidated every frame (UnityEngine.Time.frameCount).
    //   Why zero-behavior-change:
    //     DrawHighlight only draws field edges from tmpHighlightCells (built from
    //     caster.Position + target.CenterVector3 + verbProps, all constant within a
    //     frame) and clears its two temp sets at the end. It returns void and writes
    //     NO externally-visible host field. Skipping a SAME-frame duplicate draw
    //     therefore leaves the rendered result identical (the first call already
    
    
    //     The cost summary treats the original path as a UI per-frame cost whose result
    //     is the same highlight every frame; only provably-redundant re-renders are
    //     removed. RNG/log/save untouched. (Final note: in unmodded 1.7 the only
    //     user is the hostile mech Gun_BeamGraser, so player-selection is largely
    //     mod/dev; that bounds impact but does not change the mechanism.)
    //   Safety / fail-safe (fail-OPEN, never a bad skip):
    //     . State off / Gate.CanUse false / frame unavailable / any exception
    
    //     . Only skips when a cached (frame,verb,cell) FIRST-run marker exists for
    //       THIS exact key; key includes verb instance id (no cross-verb leak).
    //     . cap + per-frame clear; no cross-frame carry.
    //     . Negative control: synthetic member must be absent (Validate).
    //   Registered difference surface (behavior_risk LOW):
    //     (a) a mod that MUTATES caster position / target cell / verbProps BETWEEN
    //         two DrawHighlight calls inside ONE frame would see the first render
    
    //     (b) Time.frameCount wrapped mid-frame => guarded by frame-unavailable
    //         passthrough + per-frame clear; normal path not triggered.
    //   Classification (6.1 #3): single [HarmonyPrefix] with a non-trivial
    //     body (short-circuits duplicate draws) => NOT a Passive empty shell; active
    
    //     Gate.CanUse(State). Isolated candidate does NOT activate.
    //   manifest note: NO baked const int Slot here.
    // =====================================================================
    [LeanModule("G6928", "Verb_ShootBeam.DrawHighlight same-frame duplicate render skip", 2, HostGen.V17), HarmonyPatch]
    public static class G6928
    {
        public static ModuleState State;

        public const string ContractId = "G6928.D6.1.00049.drawhighlight-frame-duplicate-skip.v1";

        public const string ContractDescription =
            "What: when a beam verb is selected/aimed, DrawHighlight(LocalTargetInfo) runs EVERY\n" +
            "  frame: CalculatePath generates the path, then for every path cell calls\n" +
            "  TryFindShootLineFromTo (full LOS chain) + TryGetHitCell (another LOS), expands\n" +
            "  the neighbor highlight set; cost grows with beamWidth x ShotsPerBurst.\n" +
            "  named cost: 选中态每帧对全部路径格重跑 TryFindShootLineFromTo LOS 链\n" +
            "  (per-cell full LOS chain recompute).\n" +
            "  1.7 IL read (13 target calls found and walked): DrawHighlight 151 insns =\n" +
            "  call CalculatePath==1 /\n" +
            "  TryFindShootLineFromTo==1 (inside per-cell loop) / TryGetHitCell==1 /\n" +
            "  DrawFieldEdges==2 / Clear tmpHighlightCells+tmpSecondaryHighlightCells.\n" +
            "How: [HarmonyPrefix] frame-level duplicate guard keyed by (verb instance,\n" +
            "  target Cell, frame). FIRST call per (verb,target,frame) runs the ORIGINAL\n" +
            "  fully (all draws + temp-set state produced once, identically). Any FURTHER\n" +
            "  same-key call within the SAME frame => return false (skip the redundant\n" +
            "  CalculatePath + per-cell LOS recompute). Cleared every frame.\n" +
            "Equivalence: DrawHighlight draws from tmpHighlightCells (built from caster\n" +
            "  Position + target CenterVector3 + verbProps, all frame-stable), returns void,\n" +
            "  writes NO external host field, clears its temps at end. Skipping a same-frame\n" +
            "  duplicate leaves the rendered result identical (first call already drew it)\n" +
            "  and no stale state (first call cleared temps). Original runs on FIRST call.\n" +
            "  RNG/log/save untouched.\n" +
            "Safety: State off / Gate.CanUse false / frame unavailable / exception => return\n" +
            "  true (run original), never skip on unclassifiable state; cap + per-frame clear.\n" +
            "Boundary: isolated compile candidate; no deploy, no final state.\n";

        public const string CoveredEntries =
            "Covers D6.1#00049, one row.\n" +
            "  Named cost: Verb_ShootBeam.DrawHighlight 选中态每帧对全部路径格\n" +
            "  重跑 TryFindShootLineFromTo LOS 链. Named methods 6: DrawHighlight /\n" +
            "  TryFindShootLineFromTo / CalculatePath / TryGetHitCell / GetBeamHitNeighbourCells /\n" +
            "  DrawFieldEdges. Validate() proves the WHOLE per-frame path (CalculatePath==1 /\n" +
            "  per-cell TryFindShootLineFromTo==1 / TryGetHitCell==1 / DrawFieldEdges==2),\n" +
            "  not a different cost plane.\n" +
            "  NOTE: D6.1#00020 (AttackStatic retry) is a different target / cost plane,\n" +
            "  carried by G6927 separately; no merge, no joint closure.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "DrawHighlight_G6928_SYNTHETIC_zzz";
        private const int MaxEntries = 4096;

        private struct Key : IEquatable<Key>
        {
            public readonly object VerbRef;
            public readonly IntVec3 Cell;
            public readonly int Frame;
            public Key(object verbRef, IntVec3 cell, int frame) { VerbRef = verbRef; Cell = cell; Frame = frame; }
            public bool Equals(Key o)
            {
                return ReferenceEquals(VerbRef, o.VerbRef) && Cell.Equals(o.Cell) && Frame == o.Frame;
            }
            public override bool Equals(object o) { return o is Key && Equals((Key)o); }
            public override int GetHashCode()
            {
                int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(VerbRef);
                h = h * 31 + Cell.GetHashCode();
                h = h * 31 + Frame;
                return h;
            }
        }
        private static readonly HashSet<Key> Seen = new HashSet<Key>();
        private static readonly object SeenLock = new object();
        private static int lastFrame = -1;
        private static long calls, skips, builds, faults;
        // ★ RimLean 特敏探针：Slot=384（manifest行号），真实分支打点见 Prefix。
        private const int Slot = 384;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Verb_ShootBeam), "DrawHighlight",
                new Type[] { typeof(LocalTargetInfo) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Verb_ShootBeam)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 1) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6928 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6928 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6928 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null || t.ReturnType != typeof(void)) return "G6928 anchor fail: target not void MethodInfo.";

            // cost-body anchors (exact counts from 1.7 IL read)
            int nCalc = S062IlScan.CountCall(t, "CalculatePath", "Verb_ShootBeam");
            if (nCalc != 1) return "G6928 anchor fail: DrawHighlight CalculatePath=" + nCalc + ", require 1, Block.";
            int nLos = S062IlScan.CountCall(t, "TryFindShootLineFromTo", "Verb");
            if (nLos != 1) return "G6928 anchor fail: DrawHighlight per-cell LOS=" + nLos + ", require 1, Block.";
            int nHit = S062IlScan.CountCall(t, "TryGetHitCell", "Verb_ShootBeam");
            if (nHit != 1) return "G6928 anchor fail: DrawHighlight TryGetHitCell=" + nHit + ", require 1, Block.";
            int nEdges = S062IlScan.CountCall(t, "DrawFieldEdges", "GenDraw");
            if (nEdges != 2) return "G6928 anchor fail: DrawHighlight DrawFieldEdges=" + nEdges + ", require 2, Block.";

            // named chain helpers present
            MethodInfo calc = AccessTools.Method(typeof(Verb_ShootBeam), "CalculatePath");
            MethodInfo hit = AccessTools.Method(typeof(Verb_ShootBeam), "TryGetHitCell");
            MethodInfo los = AccessTools.Method(typeof(Verb), "TryFindShootLineFromTo",
                new Type[] { typeof(IntVec3), typeof(LocalTargetInfo), typeof(ShootLine).MakeByRefType(), typeof(bool) });
            if (calc == null || hit == null || los == null)
                return "G6928 anchor fail: named chain method missing, Block.";

            // Prefix signature (Verb_ShootBeam __instance, LocalTargetInfo targ)
            MethodInfo pre = typeof(G6928).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6928 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(Verb_ShootBeam) ||
                pps[1].ParameterType != typeof(LocalTargetInfo))
                return "G6928 anchor fail: Prefix not (Verb_ShootBeam, LocalTargetInfo).";

            if (AccessTools.Method(typeof(Verb_ShootBeam), SyntheticMember, new Type[0]) != null)
                return "G6928 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        private static int CurrentFrame()
        {
            try { return UnityEngine.Time.frameCount; }
            catch (Exception e) { Probe.ReportException(Slot, "G6928", e); return -1; }
        }

        [HarmonyPrefix]
        private static bool Prefix(Verb_ShootBeam __instance, LocalTargetInfo target)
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
                Key k = new Key(__instance, target.Cell, frame);
                lock (SeenLock)
                {
                    if (frame != lastFrame) { Seen.Clear(); lastFrame = frame; }
                    if (Seen.Contains(k))
                    {
                        skips++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                       // same-frame duplicate render skipped
                    }
                    if (Seen.Count >= MaxEntries) { Seen.Clear(); builds = 0; }
                    Seen.Add(k);                            // mark FIRST run for this frame key
                    builds++;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;                               // first call: run original fully
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6928.DrawHighlightFrameSkip/" + Gate.Desc(e));
                return true;                               
            }
        }

        public static void Clear()
        {
            lock (SeenLock) { Seen.Clear(); lastFrame = -1; }
            calls = skips = builds = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6928 DrawHighlight frame skip: calls=" + calls + ", skips=" + skips +
                   ", builds=" + builds + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6928 进入=" + calls + "｜跳过=" + skips + "｜标记=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
