using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    
    
    
    
    //   fallback Log.Error("Ran out of zone names.") + return "Zone X".
    
    //   zone labels once (O(zones)), then finds the first free candidate in O(candidates). Same
    
    //   same fallback. Single-threaded game; prefix replaces the whole method body => behavior
    //   identical, but the O(candidates x zones) full-list scan is removed. No CLR type layout change.
    // Instance target: NewZoneName is STATIC=False; prefix binds by POSITION (__instance, __0),
    //   never by named-parameter name (lesson (1)).
    [LeanModule("G-NS014", "D4.3#00054 NewZoneName O(candidates x zones) scan to O(zones+cand) via one-shot label HashSet prefix", 3, HostGen.V17)]
    [HarmonyPatch]
    public static class GNS014
    {
        public static ModuleState State;
        public const string ContractId = "G-NS014.D4.3.zone-newname-labelset.v1";
        public const string ContractDescription =
            "Eliminate the named O(candidates x zones) full-list LINQ scan in Verse.ZoneManager::NewZoneName. " +
            "A prefix collects all current zone labels into one HashSet (O(zones)) then returns the first free " +
            "candidate labelPrefix + \" \" + num in O(candidates), comparing zone.label == cand exactly as the " +
            "original b__0 does. Same candidate string format, same 1..1000 bound, same fallback error+string. " +
            "Behavior-identical; only the redundant repeated full-list scan is removed.";
        private static long calls, faults;
        private const int Slot = 527;

        // 反射成员首次解析后缓存：FieldInfo 与宿主类型在进程内稳定，避免每次调用重复 TypeByName 全程序集搜索。
        private static FieldInfo _allZonesField;
        private static FieldInfo _labelField;
        private static bool _fieldsResolved;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear() { }
        private static void ResolveFields()
        {
            if (_fieldsResolved) return;
            _fieldsResolved = true;
            Type zoneManager = AccessTools.TypeByName("Verse.ZoneManager");
            if (zoneManager != null) _allZonesField = AccessTools.Field(zoneManager, "allZones");
            Type zone = AccessTools.TypeByName("Verse.Zone");
            if (zone != null) _labelField = AccessTools.Field(zone, "label");
        }
        private static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("Verse.ZoneManager");
            return t == null ? null : AccessTools.Method(t, "NewZoneName", new Type[] { typeof(string) }, null);
        }
        private static FieldInfo AllZonesField()
        {
            ResolveFields();
            return _allZonesField;
        }
        private static FieldInfo ZoneLabelField()
        {
            ResolveFields();
            return _labelField;
        }
        public static MethodBase[] Targets()
        {
            MethodBase m = TargetMethod();
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        public static long Calls { get { return calls; } }
        public static long Faults { get { return faults; } }

        public static string Report()
        {
            return "GNS014 calls=" + calls + " faults=" + faults + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Validate()
        {
            MethodBase m = TargetMethod();
            if (m == null) return "BLOCK: Verse.ZoneManager::NewZoneName(string) not resolved";
            if (Gate.HostGeneration != HostGen.V17) return "BLOCK: host generation mismatch";
            byte[] body = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (body == null || body.Length != 94) return "BLOCK: NewZoneName codeSize=" + (body == null ? -1 : body.Length) + " != 94";
            if (AllZonesField() == null) return "BLOCK: allZones field not resolved";
            if (ZoneLabelField() == null) return "BLOCK: Zone.label field not resolved";
            if (AccessTools.TypeByName("Verse.ZoneManager_FAKE") != null) return "BLOCK: negative control resolved";
            return null;
        }

        
        
        private static bool Prefix(object __instance, string __0, ref string __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                FieldInfo fAll = AllZonesField();
                FieldInfo fLabel = ZoneLabelField();
                object allObj = fAll == null ? null : fAll.GetValue(__instance);
                System.Collections.IEnumerable seq = allObj as System.Collections.IEnumerable;
                if (fAll == null || fLabel == null || seq == null)
                {
                    faults++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;   
                }
                HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
                foreach (object z in seq)
                {
                    if (z == null) continue;
                    object lab = fLabel.GetValue(z);
                    if (lab != null) used.Add((string)lab);
                }
                for (int num = 1; num <= 1000; num++)
                {
                    string cand = __0 + " " + num.ToString();
                    if (!used.Contains(cand))
                    {
                        __result = cand;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                Log.Error("Ran out of zone names.");
                __result = "Zone X";
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;   
            }
        }
    }
}
