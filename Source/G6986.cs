using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   Named cost (ONE plane), quoted from the module contract:
    //   (host signature verified against the installed 1.7 assembly):
    //   "TooltipGiverList.DispenseAllThingTooltips 每帧全量遍历 givers 列表并对视野内物件
    //    逐一 MapToUIPosition 相机矩阵换算，无空间索引与粗筛 ... 绝大多数帧换算结果作废".
    //
    //   1.7 host IL shape:
    
    
    
    
    
    
    
    //     a [HarmonyTranspiler] is the only shape (Prefix/Postfix cannot reach the loop body).
    
    //     G2209.cs proves the shape works; the Unity types used (Vector2/Vector3/Rect/Camera/Event) are public API.
    //
    //   Mechanism (ONE [HarmonyPrefix] + ONE [HarmonyTranspiler], ILGenerator-injected,
    
    //     Prefix (always return true, zero behavior change) computes UI.MouseCell() ONCE
    //     per Dispense call into a [ThreadStatic] cache, so the per-giver cost is a pure
    //     BCL integer compare, NOT another camera inverse. The Transpiler inserts, right
    
    
    
    //       SKIP: [label on the instruction AFTER the TipRegion call = loop increment]
    //     CoarseSkip(thing) = !CoarseHit(thing.Position, cachedMouseCell). For every giver
    //     whose Position is NOT within a +/-1 cell window of the mouse cell, the WHOLE
    //     conversion / hit-test / GetTooltip / TipRegion sequence is skipped (a coarse
    //     continue). The one giver whose rect could contain the mouse is always inside
    //     the window, so the activeTips set (uniqueId + signal.text) is byte-identical.
    //     The host's own instructions are left byte-for-byte in place; we only add a
    //     branch around them. NO new UnityEngine.* API surface introduced by us.
    //     ⚠ Anchor-count assertion (get_Item==1, TipRegion(Rect,TipSignal)==1,
    
    //       emit the ORIGINAL instruction list unchanged (NOP fallback / fail-open) and
    //       bump a guarded counter. A version bump degrades to vanilla, never mis-patches
    //       (anchor not found => NOP fallback).
    //     ⚠ ILGenerator is injected by Harmony as a transpiler parameter so labels come
    //       from il.DefineLabel() (no recycled new Label() collision). Stack shape proven
    
    //
    //   Zero behavior change:
    //     - Rect.Contains(mousePosition) hit test is UNCHANGED for any giver inside the
    //       coarse window; skipped givers could never win it. activeTips set identical.
    //     - No host field writes, no RNG, no TipRegion reorder; loop body after the
    //       branch is the exact original instruction sequence.
    //     - Registered residual (behavior_risk MEDIUM, NOT absolute-zero): (a) a mod
    //       overriding Thing.DrawPos far from Position; (b) extreme zoom where one cell
    //       spans many pixels; (c) mouse exactly on a cell boundary. Severity is decided by review.
    //
    //   Failable checks:
    //     ① fixed givers set + fixed mouse: patched vs unpatched activeTips set
    //        (uniqueId+signal.text) byte-identical; missing/extra => FAIL.
    //     ② 2nd unchanged frame: probe UI::MapToUIPosition call count; patched must
    
    //     ③ mouse onto giver A, then zoom out (more visible things): A's tooltip must
    //        not vanish and conversion count must not scale with giver count; else FAIL.
    //     Validate anchors (policy v4 / V17 / Targets==1 / DispenseAllThingTooltips sig /
    //       MapToUIPosition sig / MouseCell+get_Item+TipRegion+get_DrawPos present / givers
    //       field / Prefix+Transpiler+CoarseSkip sig / synthetic absent) => Block.
    //
    
    
    //     (UIToMapPosition) are different methods, NOT the cost body. No merge needed.
    
    
    // =====================================================================
    [LeanModule("G6986", "DispenseAllThingTooltips loop-head coarse cell guard (Prefix+Transpiler, NOP fallback)", 2, HostGen.V17), HarmonyPatch]
    public static class G6986
    {
        public static ModuleState State;
        public const string ContractId = "G6986.D9.6.00004.dispense-coarse-cell-guard.v1";

        public const string ContractDescription =
            @"What: DispenseAllThingTooltips runs a full
for-loop over givers every frame; each view-rect+Fogged survivor pays
thing.DrawPos.MapToUIPosition() (camera WorldToScreenPoint matrix math) + Rect hit
test. With no spatial index / coarse filter, the camera conversion is paid for every
visible thing though almost every frame the mouse is on nothing and the result is
discarded. 1.7 host IL: the waste is INSIDE the
loop body (IL get_DrawPos / IL call UI::MapToUIPosition), so Prefix/Postfix
cannot reach it; a Transpiler is the only shape.

How: ONE [HarmonyPrefix] (always return true) computes UI.MouseCell() ONCE per Dispense
call into a [ThreadStatic] cache. ONE [HarmonyTranspiler] with an injected ILGenerator
inserts, right after the loop's List<Thing>::get_Item (stack top = giver Thing), a
stack-balanced guard: dup / call CoarseSkip(Thing)->bool / brfalse CONT / pop / br
SKIP, with CONT on the original stloc thing and SKIP on the instruction after the
TipRegion call (loop increment). CoarseSkip = !CoarseHit(thing.Position, cachedMouseCell);
givers whose Position is not within a +/-1 cell window of the mouse cell skip the WHOLE
conversion/hit/GetTooltip/TipRegion sequence (a coarse continue). The one giver whose
rect could contain the mouse is always inside the window, so activeTips is byte-identical.
Host instructions stay byte-for-byte; we only add a branch. The per-giver cost is a BCL
integer compare, NOT another camera inverse. NO new UnityEngine.* API surface.
Anchor-count assertion (get_Item==1 / TipRegion(Rect,TipSignal)==1 / MapToUIPosition==1
/ stloc-after-get_Item==1): any !=1 => emit the ORIGINAL instruction list unchanged
(NOP fallback / fail-open). State off / Gate false / exception => vanilla. Labels from
il.DefineLabel() (no recycled-Label collision); dup/pop proven stack-balanced, no
LocalBuilder dependency.

Equivalence: Rect.Contains(mousePosition) UNCHANGED for in-window givers; skipped givers
could never win it. activeTips set (uniqueId+signal.text) identical. No host writes, no
RNG, no reorder. Registered residual (MEDIUM, NOT absolute-zero): mod overriding
Thing.DrawPos far from Position; extreme zoom; exact cell-boundary mouse. Severity is decided by
independent review, not claimed as fixed.

Safety: all GetMethod reflection uses explicit new Type[] parameter-type arrays
(so overloads resolve exactly); NO host static field VALUE is read in Validate
(avoids triggering the host cctor chain). Transpiler used only because Prefix/Postfix cannot reach the loop.

Coexist: no other Harmony patch targets DispenseAllThingTooltips / TooltipGiverList /
GetTooltip; G2442/G1153/G2209 are different methods, NOT the cost body.

Boundary: isolated candidate; not deployed, not recorded anywhere, no terminal state. ";

        public const string CoveredEntries =
            @"Covers one audit row (#00004).
Named cost: the per-giver camera-matrix conversion paid on the full givers loop each
frame. Elimination: the single Transpiler loop-head guard removes that conversion for
every non-candidate giver (the whole named plane, not a partial/measurement-only fix),
hit set unchanged. The MEDIUM residual surfaces above are registered for the gate;
THIS ISOLATED CANDIDATE does not claim a full fix. ";

        public const string BehaviorRisk = "MEDIUM";
        private const string SyntheticMember = "DispenseAllThingTooltips_G6986_SYNTHETIC_zzz";

        // [ThreadStatic] mouse-cell cache: one camera inverse per Dispense call, not per giver.
        [ThreadStatic] private static IntVec3 cachedMouseCell;
        [ThreadStatic] private static bool haveCell;

        private static MethodInfo mMapToUI, mMouseCell, mGetItem, mTipRegion, mDrawPos, mGetTooltip;
        private static FieldInfo fGivers;
        private static int resolved; // 0=untried 1=ok 2=failed
        // Probe slot: manifest row index (398); the four probe branches live in each patch method.
        private const int Slot = 397;
        private static long guardHits, guarded, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(TooltipGiverList), "DispenseAllThingTooltips", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(TooltipGiverList)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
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
                mMapToUI = AccessTools.Method(typeof(UI), "MapToUIPosition",
                    new Type[] { typeof(UnityEngine.Vector3) });
                mMouseCell = AccessTools.Method(typeof(UI), "MouseCell", new Type[0]);
                mGetItem = AccessTools.Method(typeof(List<Thing>), "get_Item",
                    new Type[] { typeof(int) });
                mTipRegion = AccessTools.Method(typeof(TooltipHandler), "TipRegion",
                    new Type[] { typeof(UnityEngine.Rect), typeof(TipSignal) });
                mDrawPos = AccessTools.Method(typeof(Thing), "get_DrawPos", new Type[0]);
                mGetTooltip = AccessTools.Method(typeof(Thing), "GetTooltip", new Type[0]);
                fGivers = AccessTools.Field(typeof(TooltipGiverList), "givers");
                bool ok = mMapToUI != null && mMouseCell != null && mGetItem != null &&
                    mTipRegion != null && mDrawPos != null && mGetTooltip != null && fGivers != null;
                resolved = ok ? 1 : 2;
                return ok;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6986", e); resolved = 2; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6986 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6986 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6986 anchor fail: Targets()=" + tg.Length + ", require 1, Block.";
            if (!EnsureResolved())
                return "G6986 anchor fail: host members (MapToUIPosition/MouseCell/get_Item/TipRegion/DrawPos/GetTooltip/givers) missing, Block.";
            MethodInfo pre = typeof(G6986).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(TooltipGiverList) }, null);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G6986 anchor fail: Prefix signature (TooltipGiverList)->bool.";
            MethodInfo tr = typeof(G6986).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(IEnumerable<CodeInstruction>), typeof(ILGenerator) }, null);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G6986 anchor fail: Transpiler signature (IEnumerable<CodeInstruction>, ILGenerator)->IEnumerable<CodeInstruction>.";
            MethodInfo cs = typeof(G6986).GetMethod("CoarseSkip",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(Thing) }, null);
            if (cs == null || cs.ReturnType != typeof(bool))
                return "G6986 anchor fail: CoarseSkip signature (Thing)->bool.";
            if (AccessTools.Method(typeof(TooltipGiverList), SyntheticMember, new Type[0]) != null)
                return "G6986 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        // Prefix: cache the mouse cell ONCE per Dispense call. Always returns true (vanilla runs).
        [HarmonyPrefix]
        private static bool Prefix(TooltipGiverList __instance)
        {
            if (State == null) return true;
            if (!Gate.CanUse(State)) return true;
            try
            {
                cachedMouseCell = UI.MouseCell();
                haveCell = true;
            }
            catch (Exception e)
            {
                haveCell = false;
                faults++;
                Gate.Block(State, "G6986.MouseCellCache/" + Gate.Desc(e));
            }
            return true;
        }

        // Coarse predicate: is giver.Position within the +/-1 cell window of the mouse cell?
        public static bool CoarseHit(IntVec3 giverPos, IntVec3 mouseCell)
        {
            int dx = giverPos.x - mouseCell.x; if (dx < 0) dx = -dx;
            int dz = giverPos.z - mouseCell.z; if (dz < 0) dz = -dz;
            return dx <= 1 && dz <= 1;
        }

        // Returns TRUE when this giver can be SKIPPED (conversion result could never win).
        // Fail-open: if the prefix cache is unavailable, never skip (return false => vanilla).
        public static bool CoarseSkip(Thing thing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return false; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return false; }
            if (!haveCell) { if (meter) ModuleProbe.Miss(Slot); return false; }
            try
            {
                if (thing == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                bool hit = CoarseHit(thing.Position, cachedMouseCell);
                if (hit) { guardHits++; if (meter) ModuleProbe.Miss(Slot); return false; }
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6986", e); return false; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            if (!EnsureResolved()) { guarded++; return code; }

            // ── Anchor scan: all four must be exactly 1, else NOP fallback ──
            int getItem = -1, tipRegion = -1, mapToUI = -1, stloc = -1;
            for (int i = 0; i < code.Count; i++)
            {
                CodeInstruction c = code[i];
                MethodInfo mi = c.operand as MethodInfo;
                if ((c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && mi != null)
                {
                    if (mi == mGetItem) { if (getItem >= 0) { getItem = -2; } else getItem = i; }
                    if (mi == mTipRegion) { if (tipRegion >= 0) { tipRegion = -2; } else tipRegion = i; }
                    if (mi == mMapToUI) { if (mapToUI >= 0) { mapToUI = -2; } else mapToUI = i; }
                }
            }
            if (getItem < 0 || tipRegion < 0 || mapToUI < 0) { guarded++; return code; }
            
            if (getItem + 1 < code.Count && IsStloc(code[getItem + 1].opcode)) stloc = getItem + 1;
            // SKIP label goes on the instruction AFTER the TipRegion call (loop increment).
            int skipAt = tipRegion + 1;
            if (stloc < 0 || skipAt >= code.Count) { guarded++; return code; }

            Label cont = il.DefineLabel();
            Label skip = il.DefineLabel();
            MethodInfo cs = typeof(G6986).GetMethod("CoarseSkip",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(Thing) }, null);
            if (cs == null) { guarded++; return code; }

            
            code[stloc].labels.Add(cont);
            code[skipAt].labels.Add(skip);

            
            // Stack at get_Item result: [Thing].
            List<CodeInstruction> guard = new List<CodeInstruction>();
            guard.Add(new CodeInstruction(OpCodes.Dup));                    // [Thing, Thing]
            guard.Add(new CodeInstruction(OpCodes.Call, cs));               // [Thing, bool]
            guard.Add(new CodeInstruction(OpCodes.Brfalse, cont));          // [Thing]  (false => vanilla)
            guard.Add(new CodeInstruction(OpCodes.Pop));                     // []       (true => skip)
            guard.Add(new CodeInstruction(OpCodes.Br, skip));                // jump to increment
            code.InsertRange(stloc, guard);

            return code;
        }

        private static bool IsStloc(OpCode oc)
        {
            return oc == OpCodes.Stloc || oc == OpCodes.Stloc_S ||
                   oc == OpCodes.Stloc_0 || oc == OpCodes.Stloc_1 ||
                   oc == OpCodes.Stloc_2 || oc == OpCodes.Stloc_3;
        }

        public static string Report()
        {
            return "G6986 粗筛守卫: 窗口内放行=" + guardHits + "｜NOP回退=" + guarded + "｜故障=" + faults + "｜resolved=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear() { guardHits = guarded = faults = 0; }
        public static string Diagnostics()
        {
            return "G6986 Dispense coarse guard: guardHits(in-window)=" + guardHits +
                   ", guarded(NOP-fallback)=" + guarded + ", faults=" + faults + ", resolved=" + resolved;
        }
    }
}
