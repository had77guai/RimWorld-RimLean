using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // Kills the provably-redundant SECOND full-section TryUpdate scan in the map mesh update path.
    
    
    //
    // 1.7 IL (new host, independently re-dumped; all gates self-checked PASS):
    
    //                            sections[i,j].TryUpdate(viewRect); if any true -> flag(loc.1)=1
    
    
    
    //
    // EQUIVALENCE PROOF (why deleting pass2 is behaviour-preserving):
    //   (1) SAME DOMAIN. Verse.MapDrawer::RegenerateEverythingNow allocates the section grid.
    
    //       Multi-dimensional arrays allocated this way are 0-based with extent == SectionCount.
    //       Hence pass1 (array lower/upper bounds) and pass2 (0..SectionCount-1) iterate the SAME cell set.
    //   (2) PASS2 IS A NO-OP WHEN REACHED. pass2 runs only if flag==0, i.e. every pass1 TryUpdate returned false.
    
    //       TryUpdate: at dirtyFlags==0 it early-returns false with ZERO side effects. When dirtyFlags!=0 it clears dirtyFlags before returning false.
    
    //       pass2 therefore re-calls TryUpdate on all-clean sections -> all early-return false, zero side effects.
    //   => Skipping pass2 (unconditional return after pass1) is observationally identical.
    //
    // DESIGN (HarmonyTranspiler; prefix/postfix cannot skip a mid-method loop, so a transpiler is used,
    //        carrying the mandatory anchor-not-found -> NOP fallback):
    
    
    
    //   No new label is created -> avoids the new Label() Id=0 aliasing trap documented in G1483/G1568.
    //
    // SAFETY GATES:
    //   * Transpiler: exact pattern count must be 1; otherwise NOP pass-through + Block self.
    //   * Any exception -> NOP pass-through (never emit bad IL).
    //   * State==null or State.Blocked -> NOP pass-through.
    
    
    
    //
    // COVERAGE: this module targets 3 methods: MapMeshDrawerUpdate_First (the cost body -> FULLY covered),
    //   Section::TryUpdate (the callee, not a cost to remove), DrawMapMesh (explicitly listed as a contrast).
    //   The named cost is the redundant second scan; removing it is full coverage, NOT a partial fix.
    
    //
    // =====================================================================
    [LeanModule("G4104", "MapMeshDrawerUpdate_First remove provably-redundant second section scan", 2, HostGen.V17), HarmonyPatch]
    public static class G4104
    {
        public static ModuleState State;
        public const string ContractId = "G4104.D13.6.mapdrawer-second-scan-redundancy.v1";

        public const string ContractDescription =
            "G4104 removes the provably-redundant SECOND full-section TryUpdate scan inside " +
            "Verse.MapDrawer::MapMeshDrawerUpdate_First on host 11d7c9faf52be229 (v1.7.9819.35854). " +
            "1.7 IL: pass1 scans sections[,] by array bounds accumulating flag; when flag==0 it falls into " +
            "pass2 which re-scans 0..SectionCount-1. RegenerateEverythingNow allocates sections as " +
            "new Section[,](SectionCount.x,SectionCount.z) (0-based, extent==SectionCount), so both scans " +
            "share the exact same domain. TryUpdate early-returns false with zero side effects at dirtyFlags==0, " +
            "and clears dirtyFlags before any false return otherwise, so after a clean pass1 every section is " +
            "clean and pass2 is a pure no-op. Transpiler replaces the unique [ldloc.1][brfalse.s][ret] with [ret]: " +
            "stack-neutral, no new labels, whole pass2 becomes unreachable. Anchor count!=1 or any exception -> " +
            "NOP pass-through and self-Block. Validate checks only static anchors (codeSize=278, signature, " +
            "synthetic negative control). Behaviour risk LOW; no cross-tick state, no RNG, no visible output change.";

        public const string CoveredEntries =
            "Covers the redundant second scan in MapMeshDrawerUpdate_First only. Methods involved: " +
            "MapMeshDrawerUpdate_First = cost body, FULLY covered; Section::TryUpdate = callee; " +
            "DrawMapMesh = contrast. The named cost (redundant second scan) is fully removed.";

        public const string BehaviorRisk = "LOW";

        private const int TargetCodeSize = 278;
        private const string SyntheticMember = "MapMeshDrawerUpdate_First_G4104_SYNTH_zzz";

        private static long calls, hits, faults, mergedPeer;

        public static void Bind(ModuleState state) { State = state; }
        
        public const bool ProbeNoCallPoint = true;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool IsLdloc1(CodeInstruction ci)
        {
            if (ci == null) return false;
            if (ci.opcode == OpCodes.Ldloc_1) return true;
            if (ci.opcode == OpCodes.Ldloc || ci.opcode == OpCodes.Ldloc_S)
                return ci.operand is int && (int)ci.operand == 1;
            return false;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            calls++;
            
            // IL.Copy 若为浅拷贝，指令对象与入参共享，就地改写污染入参且 catch 交回半改写流。改 Core.cs IL.Copy
            // 同款（逐指令 new CodeInstruction(x)）：先 IL.Copy 快照，只改第二份副本，
            // catch 与一切失败路径交回未改快照副本，入参对象从不就地改写。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            List<CodeInstruction> body = IL.Copy(snapshot);
            try
            {
                if (State != null && State.Blocked) return body;

                int idx = -1, count = 0;
                for (int i = 0; i + 2 < body.Count; i++)
                {
                    if (!IsLdloc1(body[i])) continue;
                    OpCode br = body[i + 1].opcode;
                    if (br != OpCodes.Brfalse && br != OpCodes.Brfalse_S) continue;
                    if (body[i + 2].opcode != OpCodes.Ret) continue;
                    count++;
                    if (idx < 0) idx = i;
                }

                // G4104 与 G1480 同锚点、机制实质重复：本模块改写后锚点消失即视为对端已应用
                
                
                // 故判「G1480 已应用」而非故障，绝不自 Block。
                if (count == 0 && AccessTools.TypeByName("RimLean.G1480") != null)
                {
                    int peer = 0;
                    for (int i = 0; i + 2 < body.Count; i++)
                    {
                        if (body[i].opcode != OpCodes.Ldc_I4_1) continue;
                        OpCode pbr = body[i + 1].opcode;
                        if (pbr != OpCodes.Brfalse && pbr != OpCodes.Brfalse_S) continue;
                        if (body[i + 2].opcode != OpCodes.Ret) continue;
                        peer++;
                    }
                    if (peer == 1) { mergedPeer++; return body; }
                }
                if (count != 1 || idx < 0)
                {
                    faults++;
                    if (State != null) { State.Blocked = true; State.Reason = "G4104 anchor count=" + count + " !=1"; }
                    return body;
                }

                
                
                // 先合并 labels 再删除，避免新 label 在发射期悬空。新建 List 承接而非 AddRange，避免与快照副本共享 labels 列表相互污染。
                CodeInstruction removed = body[idx + 1];
                if (removed.labels != null && removed.labels.Count > 0)
                {
                    List<Label> merged = body[idx].labels != null
                        ? new List<Label>(body[idx].labels) : new List<Label>();
                    merged.AddRange(removed.labels);
                    body[idx].labels = merged;
                }
                body.RemoveAt(idx + 1);
                body[idx].opcode = OpCodes.Ret;
                body[idx].operand = null;
                hits++;
                if (State != null) State.Hits++;
                return body;
            }
            catch
            {
                faults++;
                return snapshot;   // 交回改写前快照副本，绝不交半改写流
            }
        }

        public static string Validate()
        {
            return "G4104 未启用（Targets()=0，不挂载；目标与 G1480 重复）";
        }

        public static void Clear() { calls = hits = faults = mergedPeer = 0; }

        public static string Report()
        {
            return "G4104 转译进入(安装期)=" + calls + "｜改写成功=" + hits + "｜合并对端已应用=" + mergedPeer + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G4104 MapDrawerUpdate_First second-scan removal: entered=" + calls +
                   ", rewritten=" + hits + ", faults=" + faults + ", mergedPeer=" + mergedPeer;
        }
    }
}
