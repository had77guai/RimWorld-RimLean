using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    
    //   the loop bound is tempDestList.Count but the LineOfSight(source,dest,map,...) operand
    
    
    
    // Mechanism: transpiler redirects ONLY the first tempDestList.Count getter (indices[0])
    //   to FirstCount, which returns Math.Min(count,1) when State.Active && Gate.MainThread,
    
    
    
    //   G_NS030 is a fresh LIVE carrier that adds a hard Validate anchor and the V17 gate.
    // CellCanSeeCell is STATIC (no __instance/__0 position binding); the transpiler rewrites
    //   a getter call in-place, so no Harmony argument binding is used -> no silent-skip risk.
    [LeanModule("G_NS030", "NS030 D6.1-016 CellCanSeeCell first redundant ray loop compaction (fresh live carrier)", 2, HostGen.V17), HarmonyPatch]
    public static class G_NS030
    {
        public static ModuleState State;
        private const int Slot = 526;
        public const string ContractId = "G_NS030.contract.v1";
        public const string ContractDescription =
            "Eliminate the named cost body: the redundant repeated " +
            "GenSight.LineOfSight rays in ShootLeanUtility.CellCanSeeCell first loop. A full IL read " +
            "on host sha16=2cb3c7a43d312f988 (codeSize=225, 103 instructions) proves the loop bound is " +
            "tempDestList.Count while the LineOfSight operand is the constant (source,dest,map) and never " +
            "uses the index i; GenSight.LineOfSight (token 0x06003880) is a pure Bresenham geometry query " +
            "with only local stores and no state writes. Redirect the FIRST tempDestList.Count getter to " +
            "FirstCount = State.Active && Gate.MainThread ? Math.Min(count,1) : count, so the single ray " +
            "decides the result exactly as the original repeated identical rays did. The second matrix " +
            "inner-loop Count is left untouched (separate entry D6.1-028, not part of this named cost). " +
            "behavior_risk=LOW: only redundant identical rays removed; miss landing, LOS result and all " +
            "downstream assignments unchanged. Safe degrade to original count when inactive/off-thread/" +
            "IL shape drift. STATIC target, no Harmony argument binding.";

        private static MethodInfo targetMethod;
        private static FieldInfo destListField;
        private static MethodInfo countGetter;
        private static long calls, hits, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Resolve()
        {
            try
            {
                if (targetMethod == null)
                    targetMethod = AccessTools.Method(typeof(ShootLeanUtility), "CellCanSeeCell",
                        new Type[] { typeof(IntVec3), typeof(IntVec3), typeof(Map) });
                if (destListField == null)
                    destListField = AccessTools.Field(typeof(ShootLeanUtility), "tempDestList");
                if (countGetter == null)
                    countGetter = AccessTools.PropertyGetter(typeof(List<IntVec3>), "Count");
                return targetMethod != null && destListField != null && countGetter != null;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS030", e); return false; }
        }

        public static MethodBase[] Targets()
        {
            MethodBase[] r;
            try { r = Resolve() ? new MethodBase[] { targetMethod } : new MethodBase[0]; }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS030", e); r = new MethodBase[0]; }
            return r;
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static int FirstCount(List<IntVec3> list)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            int count = list.Count;
            if (State != null && State.Active && Gate.MainThread)
            { hits++; if (meter) ModuleProbe.Hit(Slot); return Math.Min(count, 1); }
            fallbacks++;
            if (meter) ModuleProbe.Fallback(Slot);
            return count;
        }

        private static bool IsDestCountPair(CodeInstruction prev, CodeInstruction cur)
        {
            return prev != null && cur != null
                && prev.opcode == OpCodes.Ldsfld && Equals(prev.operand, destListField)
                && (cur.opcode == OpCodes.Callvirt || cur.opcode == OpCodes.Call) && Equals(cur.operand, countGetter);
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return instructions;
            List<CodeInstruction> body = new List<CodeInstruction>(instructions);
            if (State != null && State.Blocked) return body;
            try
            {
                if (!Resolve()) { faults++; return body; }
                List<int> idx = new List<int>();
                for (int i = 1; i < body.Count; i++)
                    if (IsDestCountPair(body[i - 1], body[i])) idx.Add(i);
                // Host 2cb3c7a4 has exactly two tempDestList.Count pairs: first loop + matrix inner loop.
                if (idx.Count != 2) { faults++; return body; }
                MethodInfo helper = AccessTools.Method(typeof(G_NS030), "FirstCount", new Type[] { typeof(List<IntVec3>) });
                if (helper == null) { faults++; return body; }
                body[idx[0]].opcode = OpCodes.Call;
                body[idx[0]].operand = helper;
                return body;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G_NS030", e); faults++; return body; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G_NS030 requires contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G_NS030 host generation=" + Gate.HostGenerationName + ", requires V17";
            if (!Resolve()) return "G_NS030 target/field/getter resolution failed (host drift)";
            MethodBody mb = targetMethod.GetMethodBody();
            if (mb == null) return "G_NS030 no method body";
            byte[] il = mb.GetILAsByteArray();
            if (il == null || il.Length != 225) return "G_NS030 codeSize=" + (il == null ? -1 : il.Length) + " requires 225";
            Module mod = targetMethod.Module;
            int pairs = 0, p = 0;
            while (p + 4 < il.Length)
            {
                byte op = il[p];
                if (op == 0x7E && p + 10 < il.Length) 
                {
                    int tok = BitConverter.ToInt32(il, p + 1);
                    FieldInfo fi = null;
                    try { fi = mod.ResolveField(tok) as FieldInfo; } catch (Exception e) { Probe.ReportException(Slot, "G_NS030", e);}
                    if (Equals(fi, destListField))
                    {
                        byte op2 = il[p + 5];
                        if (op2 == 0x6F || op2 == 0x28)
                        {
                            int tok2 = BitConverter.ToInt32(il, p + 6);
                            MethodInfo mi = null;
                            try { mi = mod.ResolveMethod(tok2) as MethodInfo; } catch (Exception e) { Probe.ReportException(Slot, "G_NS030", e);}
                            // MemberRef get_Count lives in System.Private.CoreLib; match by name,
                            // not by raw token (generic MethodDef/MemberRef tokens never equal).
                            if (mi != null && mi.Name == "get_Count") pairs++;
                        }
                    }
                }
                p += Step(il, p);
            }
            if (pairs != 2) return "G_NS030 tempDestList.Count pairs=" + pairs + " requires 2";
            return null;
        }

        private static int Step(byte[] il, int i)
        {
            byte op = il[i];
            if (op == 0xFE)
            {
                byte o2 = il[i + 1];
                if (o2 == 0x06 || o2 == 0x07 || o2 == 0x15 || o2 == 0x16 || o2 == 0x1B) return 6;
                if (o2 == 0x09 || o2 == 0x0A || o2 == 0x0B || o2 == 0x0C || o2 == 0x0D || o2 == 0x0E) return 4;
                if (o2 == 0x12 || o2 == 0x19) return 3;
                return 2;
            }
            if (op == 0x28 || op == 0x6F || op == 0x29 || op == 0x6A || op == 0x72 || op == 0x7B || op == 0x7D || op == 0x7E ||
                op == 0x73 || op == 0x74 || op == 0x75 || op == 0x79 || op == 0x8C || op == 0x8D || op == 0x8F || op == 0xA3 ||
                op == 0x7C || op == 0x81 || op == 0xA4 || op == 0xA5 || op == 0x70 || op == 0x71 || op == 0x27 || op == 0x20 ||
                op == 0x22 || op == 0x23 || op == 0x45) return 5;
            if (op == 0x1F || op == 0x2B || op == 0x2C || op == 0x2D || op == 0x2E || op == 0x2F || op == 0x30 || op == 0x31 ||
                op == 0x32 || op == 0x33 || op == 0x1C || op == 0x1D || op == 0x1E || op == 0x11 || op == 0x10 || op == 0x12 ||
                op == 0x13 || op == 0x14 || op == 0x15 || op == 0x16 || op == 0x17 || op == 0x18 || op == 0x19 || op == 0x1A ||
                op == 0x0E || op == 0x0F || op == 0x1B) return 2;
            return 1;
        }

        public static void Clear() { calls = hits = fallbacks = faults = 0; }
        public static string Report()
        {
            return "G_NS030 calls=" + calls + " hits=" + hits + " fallbacks=" + fallbacks + " faults=" + faults + "｜探针 Entered=" + ModuleProbe.EnteredCount(Slot) + " Hit=" + ModuleProbe.HitCount(Slot) + " Miss=" + ModuleProbe.MissCount(Slot) + " Fallback=" + ModuleProbe.FallbackCount(Slot);
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " fallbacks=" + fallbacks + " faults=" + faults;
        }
    }
}
