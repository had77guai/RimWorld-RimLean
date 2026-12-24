
// Eliminates the named cost: one new Color32[4] (64B) heap allocation per printed quad in





// consumes synchronously and never retains the array; nested ShadowGraphic.Print happens only

// Procedural gaps of the prior NP041 design are all fixed here: explicit TargetMethod() binding,
// Validate(), AnchorMatches() (=1 on real IL), Stats() counters and LeanModule/Gate.CanUse shape.
// Targets are instance methods (STATIC=False); a transpiler edits IL directly, so no named
// parameter binding is involved (lesson (1) applies to prefix/postfix only).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G-NS025", "D8.6#00067 Graphic/Graphic_Cluster.Print vertex-color array reuse transpiler", 2, HostGen.V17)]
    public static class GNS025
    {
        public static ModuleState State;
        public const string ContractId = "G-NS025.D8.6.graphic-print-color32-scratch.v1";
        public const string ContractDescription =
            "Eliminate the per-quad new Color32[4] allocation in Verse.Graphic::Print and Verse.Graphic_Cluster::Print " +
            "by rewriting the (ldc.i4.4; newarr Color32) anchor into a thread-static reused array. The four-slot " +
            "dup+stelem write is retained so every call fully rewrites the array; PrintPlane consumes synchronously " +
            "with no reference retention and no delayed read; nested ShadowGraphic.Print occurs after consumption.";
        private const int CS_GRAPHIC_PRINT = 335;
        private const int CS_CLUSTER_PRINT = 422;
        private const int CS_PRINT_PLANE = 593;
        private static long applied, rewrites, faults, skipped;

        [ThreadStatic]
        private static Color32[] scratch;

        internal static Color32[] Get()
        {
            Color32[] a = scratch;
            if (a == null) { a = new Color32[4]; scratch = a; }
            return a;
        }

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针（母版型二·纯Transpiler型）：仅安装期Transpiler改写newarr为织入替身Get()，替身无Gate每调用守卫、仅懒分配复用无决策分支（同G8650无分支直返取回器先例）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        public static void Clear() { }

        private static MethodBase Resolve(string typeName)
        {
            Type t = AccessTools.TypeByName(typeName);
            return t == null ? null : AccessTools.Method(t, "Print", new Type[] { typeof(Verse.SectionLayer), typeof(Verse.Thing), typeof(float) }, null);
        }
        private static MethodBase TargetGraphic() { return Resolve("Verse.Graphic"); }
        private static MethodBase TargetCluster() { return Resolve("Verse.Graphic_Cluster"); }

        public static MethodBase[] Targets()
        {
            List<MethodBase> l = new List<MethodBase>();
            MethodBase g = TargetGraphic(); if (g != null) l.Add(g);
            MethodBase c = TargetCluster(); if (c != null) l.Add(c);
            return l.ToArray();
        }

        // Anchor predicate shared by the transpiler and the anchor counter: a newarr whose
        // element type is UnityEngine.Color32, immediately preceded by Ldc_I4_4 (array length 4).
        private static bool IsNewarrColor32(CodeInstruction ci)
        {
            return ci.opcode == OpCodes.Newarr && ci.operand is Type ty && ty.FullName == "UnityEngine.Color32";
        }
        private static int CountAnchors(List<CodeInstruction> list)
        {
            int n = 0;
            for (int i = 1; i < list.Count; i++)
                if (IsNewarrColor32(list[i]) && list[i - 1].opcode == OpCodes.Ldc_I4_4) n++;
            return n;
        }

        // Runs the exact transpiler match predicate against REAL 1.7 IL instructions.
        public static int AnchorMatches()
        {
            MethodBase g = TargetGraphic(), c = TargetCluster();
            if (g == null || c == null) return -1;
            try
            {
                int ng = CountAnchors(new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(g)));
                int nc = CountAnchors(new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(c)));
                if (ng != 1 || nc != 1) return -(10 + ng * 2 + nc);
                return 1;
            }
            catch (Exception) { return -2; }
        }

        public static string Stats()
        {
            return "applied=" + applied + " rewrites=" + rewrites + " faults=" + faults + " skipped=" + skipped;
        }

        public static string Report()
        {
            return "GNS025 纯转译(无每调用点)｜转译调用=" + applied + "｜改写成功=" + rewrites + "｜未改写放行=" + skipped + "｜转译故障=" + faults;
        }

        public static string Validate()
        {
            MethodBase g = TargetGraphic(), c = TargetCluster();
            if (g == null || c == null) return "BLOCK: Graphic/Graphic_Cluster::Print not resolved";
            byte[] bg = g.GetMethodBody() == null ? null : g.GetMethodBody().GetILAsByteArray();
            byte[] bc = c.GetMethodBody() == null ? null : c.GetMethodBody().GetILAsByteArray();
            if (bg == null || bg.Length != CS_GRAPHIC_PRINT) return "BLOCK: Graphic::Print codeSize != 335";
            if (bc == null || bc.Length != CS_CLUSTER_PRINT) return "BLOCK: Cluster::Print codeSize != 422";
            if (AnchorMatches() != 1) return "BLOCK: transpiler anchor match count != 1";
            if (AccessTools.TypeByName("Verse.Graphic_FAKE_NS025") != null) return "BLOCK: negative control resolved";
            return null;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            applied++;
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            try
            {
                if (CountAnchors(list) != 1) { skipped++; return instructions; }
                for (int i = 1; i < list.Count; i++)
                {
                    if (IsNewarrColor32(list[i]) && list[i - 1].opcode == OpCodes.Ldc_I4_4)
                    {
                        CodeInstruction oldLen = list[i - 1];
                        CodeInstruction rep = CodeInstruction.Call(typeof(GNS025), "Get");
                        rep.labels = new List<Label>(oldLen.labels);
                        rep.blocks = new List<ExceptionBlock>(oldLen.blocks);
                        list[i - 1] = rep;
                        list[i] = new CodeInstruction(OpCodes.Nop);
                        rewrites++;
                        break;
                    }
                }
                return list;
            }
            catch (Exception) { faults++; return instructions; }
        }
        public static void Install(Harmony harmony)
        {
            MethodInfo tr = AccessTools.Method(typeof(GNS025), nameof(Transpiler));
            if (tr == null) return;
            foreach (MethodBase t in Targets())
                if (t != null) harmony.Patch(t, transpiler: new HarmonyMethod(tr));
        }
    }
}
