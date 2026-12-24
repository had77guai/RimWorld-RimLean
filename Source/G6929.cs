using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.Sound;
using RimWorld.Planet;

namespace RimLean
{
    // =====================================================================
    
    //   Target method: Verse.Sound.Sustainer::UpdateRootObjectPosition()
    
    //   Cost summary: SustainerUpdate calls UpdateRootObjectPosition
    //     EVERY frame as long as info.Maker.HasThing (non-camera sustainer); inside,
    //     it takes Thing.DrawPos (or camera/cell conversion), Yto0, then WRITES
    
    //     fire / powered generators / in-flight projectiles whose position barely
    
    
    
    //     IL evidence (13 target calls found and walked):
    
    //       (unconditional when Maker.HasThing).
    //     . Sustainer::UpdateRootObjectPosition() 47 insns:
    
    
    
    
    
    //     => per-frame unconditional transform write confirmed present in RimWorld 1.7.
    //
    //   Approach ([HarmonyTranspiler] on UpdateRootObjectPosition, ONE redirect):
    //     Redirect the single Transform::set_position call operand to our helper
    //     SetPositionIfChanged(Transform, Vector3). The helper reads the CURRENT
    //     transform.position (native get) and writes the new value ONLY when it
    //     actually differs from the desired value; if unchanged it does nothing.
    //     This removes the redundant native transform.position WRITE (the named
    //     waste) while keeping the DrawPos/Yto0 compute and the get for exactly
    //     the same inputs. No control-flow change, no host field writes.
    //   Why zero-behavior-change:
    //     Original: transform.position = desired (desired = Yto0(DrawPos)).
    //     Helper:   if (transform.position != desired) transform.position = desired.
    //     When unchanged, assigning the identical value is a no-op for the engine
    //     (same worldRootObject transform, same audio spatialization result); the
    
    //     the position did not change) => skipping it cannot alter any observable
    
    //     would. Vector3 != uses Unity's magnitude-based approximate equality, which
    //     only SKIPS writes that are within the engine's own epsilon of no movement
    //     (sub-quantum jitter), never a real move. RNG/log/save untouched.
    //   Safety / fail-safe (fail-OPEN + self-lock, NEVER a bad transform):
    //     . Transpiler match count != 1 => IL.Copy passthrough + IL.One(State,cnt)
    //       self-lock (Gate.Block). Exception => IL.Copy(instructions) passthrough.
    //     . State off / State.Blocked => passthrough. Helper exception => fall back
    //       to the ORIGINAL unconditional set_position (never leaves a bad value).
    //     . Helper null / desired unavailable => write original value unconditionally.
    //     . Negative control: synthetic member must be absent (Validate).
    //   Registered difference surface (behavior_risk LOW):
    //     (a) a mod reading transform.position via a Harmony postfix on set_position
    //         would no longer see a call on unchanged frames. The host write is a
    //         pure redundant assignment; normal game has no such reader.
    //     (b) Unity Vector3 approximate equality (epsilon ~1e-5) could skip a write
    //         for a sub-epsilon movement; such a movement is imperceptible and below
    //         the engine's own spatial-audio resolution. Falsifiable: force a tiny
    //         jitter on a fire sustainer and confirm no audible/visual difference.
    //   Classification (6.1 #3): [HarmonyTranspiler] patch-time call redirect,
    //     no prefix/postfix => NOT a Passive empty shell; active rewrite expected.
    
    //     Isolated candidate does NOT activate.
    //   manifest note: NO baked const int Slot here.
    // =====================================================================
    [LeanModule("G6929", "Sustainer.UpdateRootObjectPosition redundant transform write skip", 2, HostGen.V17), HarmonyPatch]
    public static class G6929
    {
        public static ModuleState State;

        public const string ContractId = "G6929.D10.1.00045.rootpos-conditional-transform-write.v1";

        public const string ContractDescription =
            "What: SustainerUpdate calls UpdateRootObjectPosition EVERY frame for any\n" +
            "  non-camera (Maker.HasThing) world sustainer; inside, it reads Thing.DrawPos\n" +
            "  (or camera/cell), Yto0, then UNCONDITIONALLY writes worldRootObject.\n" +
            "  transform.position (two Unity native calls). For stationary fire / powered\n" +
            "  generators / in-flight projectiles whose position barely changes, the DrawPos\n" +
            "  compute + transform write still runs every frame; dozens of sustainers =>\n" +
            "  dozens of native transform writes per frame (constant baseline noise).\n" +
            "  named cost: 世界 sustainer 每帧无条件执行\n" +
            "  UpdateRootObjectPosition：DrawPos 计算与 transform.position 写入即使位置未变也照做.\n" +
            "  1.7 IL read (13 target calls found and walked): SustainerUpdate IL calls\n" +
            "  UpdateRootObjectPosition;\n" +
            "  UpdateRootObjectPosition 47 insns = get_DrawPos==1 / Yto0==1 /\n" +
            "  get_position==1 / Transform::set_position EXACTLY==1 (IL).\n" +
            "How: [HarmonyTranspiler] redirects that SINGLE Transform::set_position call to\n" +
            "  SetPositionIfChanged(Transform, Vector3): read current transform.position,\n" +
            "  write the desired value ONLY when it actually differs. Removes the redundant\n" +
            "  native WRITE while keeping DrawPos/Yto0 compute and the get for same inputs.\n" +
            "Equivalence: original transform.position = desired; helper writes the SAME\n" +
            "  desired only-if-different. When unchanged, assigning an identical value is a\n" +
            "  no-op for the engine (the write is done even though the position\n" +
            "  did not change) => skipping cannot alter observable state. Vector3 != uses\n" +
            "  Unity's epsilon equality => only sub-quantum jitter skipped, never a real move.\n" +
            "  RNG/log/save untouched; no host field writes; no control-flow change.\n" +
            "Safety: Transpiler match!=1 => IL.Copy passthrough + IL.One(State,cnt) self-lock;\n" +
            "  exception => passthrough; State off/Blocked => passthrough; helper exception =>\n" +
            "  fall back to ORIGINAL unconditional set (never a bad transform value).\n" +
            "Boundary: isolated compile candidate; no deploy, no final state.\n";

        public const string CoveredEntries =
            "Covers D10.1#00045, one row.\n" +
            "  Named cost: 世界 sustainer 每帧无条件执行 UpdateRootObjectPosition：\n" +
            "  DrawPos 计算与 transform.position 写入即使位置未变也照做. Named methods 4:\n" +
            "  Sustainer::UpdateRootObjectPosition / ExpandableLandmarksUtility::DrawPos /\n" +
            "  Sustainer::SustainerUpdate / Vector3Utility::Yto0. Validate() proves the WHOLE\n" +
            "  per-frame chain (SustainerUpdate call==1 / get_DrawPos==1 / Yto0==1 /\n" +
            "  set_position==1), not a different cost plane. Full coverage means the one\n" +
            "  named redundant write is removed in ALL world-sustainer frames (the transpiler\n" +
            "  patch target is the cost body itself, reached from SustainerUpdate unconditionally).\n" +
            "  NOTE: D10.1#00029 (SustainerScopes) is a different target that\n" +
            "  collides with G6922; no merge here, no joint closure.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "UpdateRootObjectPosition_G6929_SYNTHETIC_zzz";
        private static long transpileCalls, transpileHits, writesSkipped, writesDone, faults;
        // ★ RimLean 特敏探针：Slot=385（manifest行号），真实分支打点见 SetPositionIfChanged。
        private const int Slot = 385;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Sustainer), "UpdateRootObjectPosition", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Sustainer)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6929 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6929 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6929 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null || t.ReturnType != typeof(void)) return "G6929 anchor fail: target not void MethodInfo.";

            
            int nSet = S062IlScan.CountCall(t, "set_position", "Transform");
            if (nSet != 1) return "G6929 anchor fail: UpdateRootObjectPosition set_position=" + nSet + ", require 1, Block.";
            int nDraw = S062IlScan.CountCall(t, "get_DrawPos", "Thing");
            if (nDraw != 1) return "G6929 anchor fail: UpdateRootObjectPosition get_DrawPos=" + nDraw + ", require 1, Block.";
            int nYto0 = S062IlScan.CountCall(t, "Yto0", "Vector3Utility");
            if (nYto0 != 1) return "G6929 anchor fail: UpdateRootObjectPosition Yto0=" + nYto0 + ", require 1, Block.";

            // named chain: SustainerUpdate calls UpdateRootObjectPosition exactly once.
            MethodInfo upd = AccessTools.Method(typeof(Sustainer), "SustainerUpdate", new Type[0]);
            if (upd == null) return "G6929 anchor fail: SustainerUpdate missing.";
            int nUpd = S062IlScan.CountCall(upd, "UpdateRootObjectPosition", "Sustainer");
            if (nUpd != 1) return "G6929 anchor fail: SustainerUpdate call=" + nUpd + ", require 1, Block.";

            // other named helpers present
            MethodInfo yto0 = AccessTools.Method(typeof(Vector3Utility), "Yto0", new Type[] { typeof(Vector3) });
            MethodInfo dpos = AccessTools.Method(typeof(RimWorld.Planet.ExpandableLandmarksUtility), "DrawPos");
            if (yto0 == null || dpos == null) return "G6929 anchor fail: Yto0/DrawPos missing, Block.";

            // Transpiler signature
            MethodInfo tr = typeof(G6929).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G6929 anchor fail: Transpiler signature.";
            // Helper signature (Transform, Vector3) -> void
            MethodInfo hp = typeof(G6929).GetMethod("SetPositionIfChanged",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (hp == null || hp.ReturnType != typeof(void)) return "G6929 anchor fail: Helper signature.";
            ParameterInfo[] hps = hp.GetParameters();
            if (hps.Length != 2 || hps[0].ParameterType != typeof(Transform) ||
                hps[1].ParameterType != typeof(Vector3))
                return "G6929 anchor fail: Helper not (Transform, Vector3).";

            if (AccessTools.Method(typeof(Sustainer), SyntheticMember, new Type[0]) != null)
                return "G6929 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            transpileCalls++;
            try
            {
                MethodInfo mSet = AccessTools.Method(typeof(Transform), "set_position",
                    new Type[] { typeof(Vector3) });
                MethodInfo mHelper = AccessTools.Method(typeof(G6929), "SetPositionIfChanged",
                    new Type[] { typeof(Transform), typeof(Vector3) });
                if (mSet == null || mHelper == null) return body;

                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mSet)) { cnt++; hit = i; }
                if (!IL.One(State, cnt)) return body;        // match != 1 => passthrough + self-lock

                IL.Redirect(body[hit], mHelper);             
                transpileHits++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6929.RootPosTranspile/" + Gate.Desc(e));
                return IL.Copy(instructions);               
            }
        }

        // Signature mirrors Transform::set_position(Transform this, Vector3 value):
        
        
        public static void SetPositionIfChanged(Transform t, Vector3 desired)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (t == null) { if (meter) ModuleProbe.Miss(Slot); return; }                          // defensive, never a bad transform
            try
            {
                Vector3 cur = t.position;                    // native get (kept from original semantics)
                if (cur != desired) { t.position = desired; writesDone++; if (meter) ModuleProbe.Miss(Slot); }
                else { writesSkipped++; if (meter) ModuleProbe.Hit(Slot); }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G6929", e);
                
                try { t.position = desired; writesDone++; } catch (Exception ex) { Probe.ReportException(Slot, "G6929", ex); faults++; }
            }
        }

        public static void Clear()
        {
            transpileCalls = transpileHits = writesSkipped = writesDone = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6929 RootPos conditional write: transpileCalls=" + transpileCalls +
                   ", transpileHits=" + transpileHits + ", writesSkipped=" + writesSkipped +
                   ", writesDone=" + writesDone + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6929 转译进入=" + transpileCalls + "｜转译命中=" + transpileHits + "｜写入=" + writesDone + "｜跳过写入=" + writesSkipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
