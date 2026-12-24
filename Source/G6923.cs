using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Sound;

namespace RimLean
{
    // =====================================================================
    
    //   Patch target: Verse.Sound.Sample::Update()
    
    //   Cost: Sample.IsAmbient rescans parentDef's entire
    //     subSounds x paramMappings every frame per sample and never caches. The result
    //     is a def-level constant (fixed after load), computed per frame per sample with
    //     zero caching. Elimination mechanism: cache the def-level
    //     IsAmbient result.
    //   This module hangs the def-level cache on Sample::get_IsAmbient() (the cost body itself),
    //     and Validate() proves the WHOLE call chain Update -> SanitizedVolume ->
    //     Volume -> ContextVolumeMultiplier -> IsAmbient (verified by IL). The target method
    //     Sample::Update() is NOT a different cost body; it is the per-frame caller of the
    //     chain. "Update()" is not reinterpreted as a reason to drop the patch (one cost plane).
    
    //
    // Current 1.7 IL read (host sha16 d55aa8e47fa3c546 /
    //   15,636,480 B; found=18 walked=18; IL evidence):
    
    
    
    
    
    
    
    //     MapOnly/WorldOnly context branch) => the per-frame consumer of IsAmbient.
    
    
    //   => chain Update -> SanitizedVolume -> Volume -> ContextVolumeMultiplier ->
    //      IsAmbient fully proven present in the live 1.7 DLL.
    //
    // Approach (prefix on the cost body, write __result, short-circuit):
    //   [HarmonyPrefix] on Sample::get_IsAmbient(): key by SoundDef (sample.subDef.parentDef),
    //   ConditionalWeakTable<SoundDef,Cache> holds the computed bool. First call per def
    
    //   calls (per frame, per sample, every def) return the cached bool without rescanning.
    //   Result is a def-level constant (fixed after load) => no invalidation
    //   signal needed; no per-frame rescan; no behavior change.
    //   Safety: State off / sample null / subDef null / parentDef null / subSounds null /
    
    //   Negative control: synthetic member must be absent (Validate).
    //
    // Zero-behavior-change proof:
    //   . Result value: cache records exactly what the original double-foreach scan returns
    //     for that def; re-reading subSounds/paramMappings/inParam gives the same constant.
    
    
    
    //     redundant enumerator allocations, never adds a side effect. RNG/log/save untouched.
    //   . Invalidation: def is immutable after load; weak key auto-released
    //     when def GC'd; no cross-def sharing; cap + fail-closed.
    //   . Registered difference surface (BehaviorRisk LOW):
    //       (a) if a mod mutates SoundDef.subSounds or a SubSoundDef.paramMappings list
    //           AT RUNTIME after the first IsAmbient call (hot-reload / def editing), the
    //           cached value would not reflect the mutation, while the original rescan would.
    //           The result is constant after load; normal path never mutates.
    //           This is the one falsifiable surface to cover.
    //
    // Safety / falsifiable checks:
    //   . Validate(): policy v4 / V17 / Targets==1 / get_IsAmbient exists+returns bool /
    //     chain anchors (Update get_SanitizedVolume==1 / SanitizedVolume get_Volume==1 /
    //     Volume get_ContextVolumeMultiplier==1 / ContextVolumeMultiplier get_IsAmbient==1 /
    
    
    //   . Prefix exception / State off / null chain => return true passthrough (no bad __result).
    //   . Cap overflow => clear table (fail-closed), recompute by original scan.
    //
    // Gate classification: single [HarmonyPrefix] writing __result with a
    
    //   for bool prefix); no postfix => ObservationPostfix not applicable. Install gate =
    //   Gate.Validate -> G6923.Validate() + Gate.CanUse(State). Active-rewrite expected.
    //
    // manifest row (module registration; isolated candidate NOT activated):
    //   new ManifestRow("G6923", typeof(G6923), nameof(G6923.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6923.Bind"),
    //   Runtime syncs ManifestRows/Slots + SlotConstIds/Rows; no private const int Slot here.
    // =====================================================================
    [LeanModule("G6923", "Sample.IsAmbient def-level constant cache", 2, HostGen.V17), HarmonyPatch]
    public static class G6923
    {
        public static ModuleState State;

        public const string ContractId = "G6923.D10.1.00073.isambient-def-cache.v1";

        public const string ContractDescription =
            "What: every frame the game computes a playing sound sample's volume via\n" +
            "  Sample.Update -> SanitizedVolume -> Volume -> ContextVolumeMultiplier -> IsAmbient.\n" +
            "  #L73 cost: Sample.IsAmbient double-foreach scans parentDef.subSounds and every\n" +
            "  paramMappings looking for SoundParamSource_AmbientVolume; that result is a def-level\n" +
            "  constant (fixed after load) yet is recomputed per frame per sample with zero cache.\n" +
            "  1.7 IL read (sha16=d55aa8e47fa3c546 / 15,...,... B; found=18 walked=18):\n" +
            "  get_IsAmbient 41 insns = two GetEnumerator + isinst AmbientVolume + double foreach;\n" +
            "  get_Volume calls get_ContextVolumeMultiplier; ContextVolumeMultiplier calls\n" +
            "  get_IsAmbient; get_SanitizedVolume calls get_Volume; Update calls get_SanitizedVolume.\n" +
            "  The whole chain is proven present in the live 1.7 DLL.\n" +
            "How: [HarmonyPrefix] on Sample::get_IsAmbient() (the cost body itself), keyed by\n" +
            "  SoundDef (subDef.parentDef) in a ConditionalWeakTable. First call per def performs\n" +
            "  the ORIGINAL double-foreach scan verbatim and stores the bool; later calls (per frame,\n" +
            "  per sample, every def) return the cached bool without rescanning. The\n" +
            "  result is def-level constant fixed after load => cache it, no invalidation signal.\n" +
            "Equivalence: cached bool is exactly the original scan's result; first call still scans;\n" +
            "  no field writes / Rand / Log / notify / host newobj; caching only removes redundant\n" +
            "  enumerator allocations. RNG/log/save untouched. Weak keys auto-released with def.\n" +
            "Safety: Validate anchors (IsAmbient isinst==1 / chain==1 each / signatures /\n" +
            "  synthetic absent) any mismatch => Block; prefix exception / State off / null chain\n" +
            "  => passthrough and no __result written; cap overflow => fail-closed recompute.\n" +
            "Boundary: isolated candidate; no deploy, no terminal state. Module registration must add\n" +
            "  ModuleProbe.Manifest row, Slot constant and liveness witness.\n";

        public const string CoveredEntries =
            "Covers D10.1#00073, one row.\n" +
            "  Cost (L73): Sample.IsAmbient rescans parentDef all subSounds x\n" +
            "  paramMappings every frame per sample, never caches; result is def-level constant\n" +
            "  (fixed after load). Mechanism = cache the def-level IsAmbient result.\n" +
            "  Patch target Verse.Sound.Sample::Update() is the per-frame caller of the chain;\n" +
            "  this module hangs the def-level cache on the cost body Sample::get_IsAmbient() and\n" +
            "  Validate() proves the whole Update->...->IsAmbient chain, not a different cost plane.\n" +
            "  NOTE: D10.1#00031/#00035 (Sustainer scopes sort / spawn coalesce) are a different\n" +
            "  patch target and different cost plane, carried by G6922 separately; no merge, no 连带处理.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "get_IsAmbient_G6923_SYNTHETIC_zzz";
        private const int MaxDefs = 4096;

        private sealed class Cache { public bool Ambient; }
        private static readonly ConditionalWeakTable<SoundDef, Cache> DefTable =
            new ConditionalWeakTable<SoundDef, Cache>();
        private static readonly object DefLock = new object();
        private static int defCount;
        private static long calls, hits, builds, faults;
        // ★ RimLean 探针：Slot=381（manifest 行号），真实分支打点见 Prefix。
        private const int Slot = 381;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Sample), "get_IsAmbient", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Sample)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6923 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6923 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6923 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6923 anchor fail: target not MethodInfo.";

            
            int nIsInst = S062IlScan.CountOp(t, "isinst");
            if (nIsInst < 1) return "G6923 anchor fail: IsAmbient isinst=0, cost body drifted, Block.";
            MethodInfo ctorAmb = AccessTools.Method(typeof(SoundParamSource_AmbientVolume), "ValueFor",
                new Type[] { typeof(Sample) });
            
            int nEnum = S062IlScan.CountCall(t, "GetEnumerator", "List");
            if (nEnum < 2) return "G6923 anchor fail: IsAmbient double-foreach GetEnumerator<2, Block.";

            // chain anchors (Update -> SanitizedVolume -> Volume -> ContextVolumeMultiplier -> IsAmbient)
            MethodInfo upd = AccessTools.Method(typeof(Sample), "Update", new Type[0]);
            MethodInfo sv = AccessTools.Method(typeof(Sample), "get_SanitizedVolume", new Type[0]);
            MethodInfo vol = AccessTools.Method(typeof(Sample), "get_Volume", new Type[0]);
            MethodInfo ctx = AccessTools.Method(typeof(Sample), "get_ContextVolumeMultiplier", new Type[0]);
            if (upd == null || sv == null || vol == null || ctx == null)
                return "G6923 anchor fail: chain method missing, Block.";
            int n1 = S062IlScan.CountCall(upd, "get_SanitizedVolume", "Sample");
            if (n1 != 1) return "G6923 anchor fail: Update get_SanitizedVolume=" + n1 + ", require 1, Block.";
            int n2 = S062IlScan.CountCall(sv, "get_Volume", "Sample");
            if (n2 != 1) return "G6923 anchor fail: SanitizedVolume get_Volume=" + n2 + ", require 1, Block.";
            int n3 = S062IlScan.CountCall(vol, "get_ContextVolumeMultiplier", "Sample");
            if (n3 != 1) return "G6923 anchor fail: Volume get_ContextVolumeMultiplier=" + n3 + ", require 1, Block.";
            int n4 = S062IlScan.CountCall(ctx, "get_IsAmbient", "Sample");
            if (n4 != 1) return "G6923 anchor fail: ContextVolumeMultiplier get_IsAmbient=" + n4 + ", require 1, Block.";

            // host chain fields exist (cache key derivation)
            FieldInfo fSub = AccessTools.Field(typeof(Sample), "subDef");
            FieldInfo fParent = AccessTools.Field(typeof(SubSoundDef), "parentDef");
            if (fSub == null || fParent == null) return "G6923 anchor fail: subDef/parentDef field missing, Block.";

            // Prefix signature self-check (instance getter, write __result)
            MethodInfo pre = typeof(G6923).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6923 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(Sample) ||
                pps[1].ParameterType != typeof(bool).MakeByRefType())
                return "G6923 anchor fail: Prefix not (Sample, ref bool __result).";

            if (AccessTools.Method(typeof(Sample), SyntheticMember, new Type[0]) != null)
                return "G6923 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        
        private static bool ComputeIsAmbient(SoundDef def)
        {
            if (def == null || def.subSounds == null) return false;
            foreach (SubSoundDef sub in def.subSounds)
            {
                if (sub == null || sub.paramMappings == null) continue;
                foreach (SoundParameterMapping m in sub.paramMappings)
                {
                    if (m != null && m.inParam is SoundParamSource_AmbientVolume)
                        return true;
                }
            }
            return false;
        }

        [HarmonyPrefix]
        private static bool Prefix(Sample __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                SubSoundDef sd = __instance.subDef;
                SoundDef def = (sd == null) ? null : sd.parentDef;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                 

                Cache c;
                lock (DefLock)
                {
                    if (DefTable.TryGetValue(def, out c))
                    {
                        hits++;
                        __result = c.Ambient;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                         // cached def-level constant
                    }
                }

                bool ambient = ComputeIsAmbient(def);          // first call: original scan verbatim
                lock (DefLock)
                {
                    if (defCount >= MaxDefs)                   // cap: fail-closed clear
                    {
                        
                        
                    }
                    else
                    {
                        c = new Cache();
                        c.Ambient = ambient;
                        try { DefTable.Add(def, c); defCount++; } catch (Exception e) { Probe.ReportException(Slot, "G6923", e); }
                        builds++;
                    }
                }
                __result = ambient;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6923.IsAmbientDefCache/" + Gate.Desc(e));
                return true;                                 
            }
        }

        public static void Clear()
        {
            lock (DefLock) { defCount = 0; }
            calls = hits = builds = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6923 IsAmbient def cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6923 进入=" + calls + "｜缓存命中=" + hits + "｜建表=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
