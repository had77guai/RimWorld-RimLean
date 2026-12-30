using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   Named cost (ONE plane), quoted from the module contract:
    //   (host signature verified against the installed 1.7 assembly):
    //   "Pawn.GetTooltip 悬停期间每帧全量重建：翻译插值拼串 + HealthUtility.GetGeneralConditionLabel
    //    遍历全部 hediffs，无冷却与缓存".
    //
    //   1.7 host IL shape:
    
    
    
    
    
    
    
    
    //     State-key invalidation chain:
    //       Hediff::set_Severity -> Pawn_HealthTracker::Notify_HediffChanged
    
    //       => a Severity edit / hediff add-remove is observable via O(1) fields.
    //
    
    //     A ConditionalWeakTable<Pawn, Cache> holds the previously computed TipSignal
    
    //     HediffSet.cachedPain, LanguageDatabase.activeLanguage ref, pawn.nameInt ref,
    //     pawn.equipment.Primary ref, gender, Downed, Deathresting, CanBeAwake,
    //     InPainShock). On a call: if State off / Gate false / any reflection miss /
    
    //     => write cached TipSignal into __result and return false (skip the WHOLE body,
    //     both the Translate interp AND the hediffs traversal). If generation changed
    //     => let original run, then record the new TipSignal + generation in Postfix.
    //     ⚠ NO frameCount memo (a frame key would miss on unchanged state): the cache is
    
    //     registration callers (Dispense / Mechanitor / ColonistBar / equipment row).
    //     ⚠ NO O(n) Severity read: that would re-introduce a hediffs traversal and
    //     only remove half the named cost. Severity edits are caught by
    //     cachedPain / _version via the host's own DirtyCache chain.
    
    //     all anchor checks are Type/method/field metadata only; field VALUE reads
    //     happen lazily in Prefix/Postfix at runtime, never during Gate.Initialize().
    //
    //   Zero behavior change:
    
    //       only pawn fields / Translate / GetGeneralConditionLabel / TipSignal ctor.
    //       No RNG, no Log, no host field writes, no activeTips registration inside the body
    
    
    
    
    //       Registered residual (behavior_risk MEDIUM, NOT absolute-zero claim):
    
    
    //       (c) a custom Translate provider whose output drifts without a language change.
    //       Adjudication belongs to independent review; this module keeps no separate record.
    //
    //   Failable checks:
    //     ① hover a pawn, then add/remove a hediff or change its Severity -> tooltip text
    
    
    //        call count; 2nd frame MUST be 0 (cache hit); else FAIL.
    //     ③ four registration callers (Dispense/Mechanitor/ColonistBar/equipment row) ->
    //        each text identical to unpatched, no cross-pawn cache bleed; else FAIL.
    
    
    //     Validate anchors (policy v4 / V17 / Targets==1 / GetTooltip sig / GetGeneralConditionLabel
    //     sig / hediffs + _version + cachedPain + capacities + activeLanguage fields / Prefix & Postfix sig /
    //     synthetic absent) any mismatch => Gate Block.
    //
    
    //     No other Harmony patch targets GetGeneralConditionLabel / DispenseAllThingTooltips / TooltipGiverList.
    //     G6963 (HealthUtility::AdjustSeverity) and G2535 are different methods; no module
    //     patches Pawn::GetTooltip. No same-target overlap, no merge needed.
    
    
    // =====================================================================
    [LeanModule("G6987", "Pawn.GetTooltip state-keyed result cache (single Prefix+Postfix, fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6987
    {
        public static ModuleState State;
        public const string ContractId = "G6987.D9.6.00008.gettooltip-state-cache.v1";

        public const string ContractDescription =
            @"What: Pawn.GetTooltip rebuilds its whole text every
hover frame - multiple TranslatorFormattedStringExtensions::Translate interpolation branches
plus HealthUtility.GetGeneralConditionLabel walking hediffSet.hediffs (find non-permanent
Hediff_Injury) - with no cooldown and no cache. 1.7 host IL shape:
Pawn::GetTooltip -> Verse.TipSignal (STRUCT), IL calls
GetGeneralConditionLabel(pawn,false), four Translate branches, IL
newobj TipSignal. GetGeneralConditionLabel loops hediffs. Named cost =
the whole per-frame full reconstruction (ONE plane).

How: ONE [HarmonyPrefix] + ONE [HarmonyPostfix] on Pawn::GetTooltip. A
ConditionalWeakTable<Pawn,Cache> stores the exact TipSignal returned plus a generation
key = (hediffs ref, List<Hediff>._version, Count, HediffSet.cachedPain,
LanguageDatabase.activeLanguage ref, nameInt ref, equipment.Primary ref, gender,
Downed, Deathresting, CanBeAwake, InPainShock). Generation unchanged => Prefix writes
the cached TipSignal into __result and returns false (skips BOTH the Translate interp
AND the hediffs traversal - the whole named plane, not half). Generation changed or
first call => original runs, Postfix records the new result+generation. Invalidation
is keyed to REAL state (Hediff.set_Severity -> Notify_HediffChanged -> DirtyCache changes
cachedPain/_version), NOT frameCount (a frame key would miss on unchanged state). No O(n)
Severity enumeration (that would re-add a hediffs walk). State off / Gate false /
reflection miss / exception => return true, original untouched (fail-open). All GetMethod
reflection uses explicit new Type[] parameter-type arrays; NO
host static field VALUE is read in Validate (avoids triggering the host cctor chain).

Equivalence: GetTooltip is a pure function of pawn state + active language (1.7 IL: only
field reads / Translate / GetGeneralConditionLabel / TipSignal ctor; no RNG, no Log,
no host writes, no TipRegion inside the body). The cached TipSignal is a struct copy of
the exact original value (uniqueId is a per-pawn constant), and the caller TipRegion
still runs on it. Registered residual (MEDIUM, NOT absolute-zero): in-place LabelCap
rewrite / equal-version hediff content swap / custom Translate drift. Severity is decided by
independent review, not claimed as fixed.

Safety: Validate anchors (policy v4 / V17 / Targets==1 / GetTooltip sig / GetGeneralConditionLabel
sig / hediffs+_version+cachedPain+capacities+activeLanguage fields / Prefix+Postfix sig / synthetic
absent) any mismatch => Block.

Coexist: no other Harmony patch targets Pawn::GetTooltip / GetTooltip / GetGeneralConditionLabel /
DispenseAllThingTooltips / TooltipGiverList;
no module patches this target. G6963 (AdjustSeverity) is a different method.

Boundary: isolated candidate; not deployed, not recorded anywhere, no terminal state. ";

        public const string CoveredEntries =
            @"Covers one audit row (#00008).
Named cost: per-frame full rebuild of Pawn.GetTooltip (Translate interp + GetGeneralConditionLabel
hediffs traversal). Elimination: the single Prefix makes the result state-keyed cached, so
the whole rebuild disappears on unchanged state (not a partial/measurement-only fix).
The MEDIUM residual surfaces above are registered for the gate; THIS ISOLATED CANDIDATE
does not claim a full fix. ";

        public const string BehaviorRisk = "MEDIUM";
        private const string SyntheticMember = "GetTooltip_G6987_SYNTHETIC_zzz";

        private sealed class Cache
        {
            public object BoundHediffs;
            public int BoundVersion = int.MinValue;
            public int BoundCount = -1;
            public float BoundPain = float.NaN;
            public object BoundLang, BoundName, BoundPrimary;
            public object BoundGender;
            public bool BoundDowned, BoundDeathresting, BoundCanBeAwake, BoundInPainShock;
            public TipSignal Value;
            public bool Have;
        }

        private static readonly ConditionalWeakTable<Pawn, Cache> Table =
            new ConditionalWeakTable<Pawn, Cache>();
        private static readonly object Lock = new object();

        private static FieldInfo fHealth, fHediffSet, fHediffs, fVersion, fCachedPain;
        private static FieldInfo fActiveLanguage, fNameInt, fEquipment, fCapacities;
        // Correction: Primary on the 1.7 host is a property, not a field.
        //   Was: fPrimary = AccessTools.Field(typeof(Pawn_EquipmentTracker), "Primary") (unresolvable => Validate always Block).
        //   Now: pPrimary = AccessTools.Property(typeof(Pawn_EquipmentTracker), "Primary"); read via pPrimary.GetValue(eq, null).
        //   Basis: IL inspection of the installed Assembly-CSharp.dll shows Pawn_EquipmentTracker exposes it only as a property.
        
        //         (the same correction is recorded in G6989; the other 15 of this module's 16 named members are all present).
        // Hardening: capacities was resolved at runtime inside Snapshot and was not part of EnsureResolved/Validate; on field drift, GetValue on null threw and was swallowed, Validate still passed, and the module silently did nothing. It is now the named field fCapacities included in the ok conjunction (Validate blocks through EnsureResolved). Host signature: NONSTATIC public PawnCapacitiesHandler capacities; (Verse.Pawn_HealthTracker).
        private static PropertyInfo pPrimary;
        private static FieldInfo fGender;
        private static FieldInfo fHediffSeverityInt;
        private static MethodInfo mGetCondition, mGetDowned, mGetDeathresting;
        private static MethodInfo mCanBeAwake, mInPainShock;
        private static int resolved; // 0=untried 1=ok 2=failed

        private static long calls, hits, rebuilds, faults;

        // Probe slot: manifest row index (640); the four probe branches live in each patch method.
        private const int Slot = 637;
        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Pawn), "GetTooltip", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Pawn)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            if (t.ReturnType != typeof(TipSignal)) return new MethodBase[0];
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
                fHealth = AccessTools.Field(typeof(Pawn), "health");
                fHediffSet = AccessTools.Field(typeof(Pawn_HealthTracker), "hediffSet");
                fHediffs = AccessTools.Field(typeof(HediffSet), "hediffs");
                fVersion = AccessTools.Field(typeof(List<Hediff>), "_version");
                fCachedPain = AccessTools.Field(typeof(HediffSet), "cachedPain");
                fCapacities = AccessTools.Field(typeof(Pawn_HealthTracker), "capacities");
                fActiveLanguage = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                fNameInt = AccessTools.Field(typeof(Pawn), "nameInt");
                fEquipment = AccessTools.Field(typeof(Pawn), "equipment");
                pPrimary = AccessTools.Property(typeof(Pawn_EquipmentTracker), "Primary");
                fGender = AccessTools.Field(typeof(Pawn), "gender");
                fHediffSeverityInt = AccessTools.Field(typeof(Hediff), "severityInt");
                mGetCondition = AccessTools.Method(typeof(HealthUtility), "GetGeneralConditionLabel",
                    new Type[] { typeof(Pawn), typeof(bool) });
                mGetDowned = AccessTools.Method(typeof(Pawn), "get_Downed", new Type[0]);
                mGetDeathresting = AccessTools.Method(typeof(Pawn), "get_Deathresting", new Type[0]);
                mCanBeAwake = AccessTools.Method(typeof(PawnCapacitiesHandler), "get_CanBeAwake", new Type[0]);
                mInPainShock = AccessTools.Method(typeof(Pawn_HealthTracker), "get_InPainShock", new Type[0]);
                bool ok = fHealth != null && fHediffSet != null && fHediffs != null &&
                    fVersion != null && fCachedPain != null && fCapacities != null && fActiveLanguage != null &&
                    fNameInt != null && fEquipment != null && pPrimary != null &&
                    fGender != null && fHediffSeverityInt != null && mGetCondition != null &&
                    mGetDowned != null && mGetDeathresting != null && mCanBeAwake != null &&
                    mInPainShock != null;
                resolved = ok ? 1 : 2;
                return ok;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6987", e); resolved = 2; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6987 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6987 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6987 anchor fail: Targets()=" + tg.Length + ", require 1, Block.";
            if (!EnsureResolved())
                return "G6987 anchor fail: host members (health/hediffSet/hediffs/_version/cachedPain/capacities/activeLanguage/nameInt/equipment/Primary/gender/severityInt/GetGeneralConditionLabel/getters) missing, Block.";
            MethodInfo pre = typeof(G6987).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(Pawn), typeof(TipSignal).MakeByRefType(), typeof(bool).MakeByRefType() }, null);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G6987 anchor fail: Prefix signature (Pawn, ref TipSignal, ref bool)->bool.";
            MethodInfo post = typeof(G6987).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(Pawn), typeof(TipSignal).MakeByRefType(), typeof(bool) }, null);
            if (post == null || post.ReturnType != typeof(void))
                return "G6987 anchor fail: Postfix signature (Pawn, ref TipSignal, bool)->void.";
            if (AccessTools.Method(typeof(Pawn), SyntheticMember, new Type[0]) != null)
                return "G6987 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        // Build the O(1) generation snapshot. Returns false on ANY miss => caller runs vanilla.
        private static bool Snapshot(Pawn pawn, out object hediffs, out int ver, out int cnt,
            out float pain, out object lang, out object name, out object primary,
            out object gender, out bool downed, out bool deathrest, out bool awake, out bool shock)
        {
            hediffs = null; ver = 0; cnt = 0; pain = float.NaN;
            lang = name = primary = gender = null;
            downed = deathrest = awake = shock = false;
            try
            {
                object h = fHealth.GetValue(pawn);
                if (h == null) return false;
                object hs = fHediffSet.GetValue(h);
                if (hs == null) return false;
                hediffs = fHediffs.GetValue(hs);
                if (hediffs == null) return false;
                ver = (int)fVersion.GetValue(hediffs);
                cnt = (hediffs as System.Collections.ICollection).Count;
                pain = (float)fCachedPain.GetValue(hs);
                lang = fActiveLanguage.GetValue(null);
                name = fNameInt.GetValue(pawn);
                object eq = fEquipment.GetValue(pawn);
                primary = eq == null ? null : pPrimary.GetValue(eq, null);
                gender = fGender.GetValue(pawn);
                downed = (bool)mGetDowned.Invoke(pawn, new object[0]);
                deathrest = (bool)mGetDeathresting.Invoke(pawn, new object[0]);
                object caps = fCapacities.GetValue(h);
                awake = caps == null ? false : (bool)mCanBeAwake.Invoke(caps, new object[0]);
                shock = (bool)mInPainShock.Invoke(h, new object[0]);
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6987", e); return false; }
        }

        private static bool Same(Cache c, object hediffs, int ver, int cnt, float pain,
            object lang, object name, object primary, object gender,
            bool downed, bool deathrest, bool awake, bool shock)
        {
            return c.Have && ReferenceEquals(c.BoundHediffs, hediffs) &&
                c.BoundVersion == ver && c.BoundCount == cnt &&
                c.BoundPain.Equals(pain) &&
                ReferenceEquals(c.BoundLang, lang) && ReferenceEquals(c.BoundName, name) &&
                ReferenceEquals(c.BoundPrimary, primary) && object.Equals(c.BoundGender, gender) &&
                c.BoundDowned == downed && c.BoundDeathresting == deathrest &&
                c.BoundCanBeAwake == awake && c.BoundInPainShock == shock;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn __instance, ref TipSignal __result, ref bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = true; // 默认放行原体；命中跳体时置 false
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureResolved()) return true;
                if (__instance == null) return true;
                object hediffs; int ver, cnt; float pain; object lang, name, primary, gender;
                bool downed, deathrest, awake, shock;
                if (!Snapshot(__instance, out hediffs, out ver, out cnt, out pain,
                    out lang, out name, out primary, out gender,
                    out downed, out deathrest, out awake, out shock)) return true;
                calls++;
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(__instance, out c)) { if (meter) ModuleProbe.Miss(Slot); return true; } // first call: run vanilla, Postfix records
                    if (Same(c, hediffs, ver, cnt, pain, lang, name, primary, gender,
                        downed, deathrest, awake, shock))
                    {
                        __result = c.Value;
                        hits++;
                        __state = false;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false; // whole rebuild eliminated
                    }
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6987.GetTooltipCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn __instance, ref TipSignal __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            if (!__state) return; // 命中跳体路径：原体未运行，无需回填快照
            try
            {
                if (!EnsureResolved()) return;
                if (__instance == null) return;
                object hediffs; int ver, cnt; float pain; object lang, name, primary, gender;
                bool downed, deathrest, awake, shock;
                if (!Snapshot(__instance, out hediffs, out ver, out cnt, out pain,
                    out lang, out name, out primary, out gender,
                    out downed, out deathrest, out awake, out shock)) return;
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(__instance, out c))
                    {
                        c = new Cache();
                        try { Table.Add(__instance, c); } catch (Exception e) { Probe.ReportException(Slot, "G6987", e); return; }
                    }
                    c.BoundHediffs = hediffs; c.BoundVersion = ver; c.BoundCount = cnt;
                    c.BoundPain = pain; c.BoundLang = lang; c.BoundName = name;
                    c.BoundPrimary = primary; c.BoundGender = gender;
                    c.BoundDowned = downed; c.BoundDeathresting = deathrest;
                    c.BoundCanBeAwake = awake; c.BoundInPainShock = shock;
                    c.Value = __result; c.Have = true;
                    rebuilds++;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6987.GetTooltipCache.Postfix/" + Gate.Desc(e));
            }
        }

        public static string Report()
        {
            return "G6987 Pawn.GetTooltip状态缓存: 调用=" + calls + "｜命中=" + hits + "｜重建=" + rebuilds + "｜故障=" + faults + "｜resolved=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            calls = hits = rebuilds = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6987 Pawn.GetTooltip state cache: calls=" + calls + ", hits=" + hits +
                   ", rebuilds=" + rebuilds + ", faults=" + faults + ", resolved=" + resolved;
        }
    }
}
