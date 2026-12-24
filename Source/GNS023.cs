using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    
    
    
    //   Verse.Profile.MemoryUtility::UnloadUnusedUnityAssets() (cs=37, wraps
    
    //   unload result; only timing moves from the interactive frame to the long-event tail, exactly
    //   as the game's other discrete sites do. No CLR type-definition change, no behavior result change.
    // F4 fix: AnchorMatches() runs the SAME match predicate on the real 1.7 IL bytes and prints the
    //   match count (=1), so the transpiler anchor-match count is actually demonstrated, not self-reported.
    // Instance target: Verse.Map::Dispose is STATIC=False; a transpiler edits IL directly, so no
    //   named-parameter binding is involved (lesson (1) applies to prefix/postfix only).
    [LeanModule("GNS023", "D13.1#00016 Map.Dispose route UnloadUnusedAssets through the game's own deferred wrapper", 3, HostGen.V17)]
    [HarmonyPatch]
    public static class GNS023
    {
        public static ModuleState State;
        public const string ContractId = "GNS023.D13.1.mapdispose-deferred-unload.v1";
        public const string ContractDescription =
            "Eliminate the named synchronous full-asset-scan stall in Verse.Map::Dispose by routing its single naked " +
            "Resources.UnloadUnusedAssets call through the game's own MemoryUtility::UnloadUnusedUnityAssets deferred " +
            "wrapper, identical to the other four discrete sites. Same Unity API and same eventual unload result; " +
            "only the timing moves off the player's interactive frame.";
        private static long rewrites, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针（母版型二·纯Transpiler型）：仅安装期Transpiler把裸调用改指宿主自有延迟包装，无模块自身运行时回调/替换体 ⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        public static void Clear() { }
        private static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("Verse.Map");
            return t == null ? null : AccessTools.Method(t, "Dispose", new Type[0], null);
        }
        private static MethodInfo DeferMethod()
        {
            Type t = AccessTools.TypeByName("Verse.Profile.MemoryUtility");
            return t == null ? null : AccessTools.Method(t, "UnloadUnusedUnityAssets", new Type[0], null);
        }
        public static MethodBase[] Targets()
        {
            MethodBase m = TargetMethod();
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        // Match predicate shared by the transpiler and the anchor counter: a Call to
        // UnityEngine.Resources::UnloadUnusedAssets immediately followed by Pop.
        private static bool IsAnchor(CodeInstruction ci)
        {
            MethodInfo mi = ci.operand as MethodInfo;
            return ci.opcode == OpCodes.Call && mi != null && mi.Name == "UnloadUnusedAssets" &&
                   mi.DeclaringType != null && mi.DeclaringType.FullName == "UnityEngine.Resources";
        }
        // F4: run the exact transpiler match logic against REAL 1.7 IL instructions.
        // PatchProcessor.GetOriginalInstructions decodes the live method body into CodeInstructions.
        public static int AnchorMatches()
        {
            MethodBase m = TargetMethod();
            if (m == null) return -1;
            List<CodeInstruction> list;
            try { list = new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(m)); }
            catch (Exception) { return -2; }
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (IsAnchor(list[i]) && i + 1 < list.Count && list[i + 1].opcode == OpCodes.Pop) n++;
            return n;
        }
        public static long Rewrites { get { return rewrites; } }
        public static long Faults { get { return faults; } }

        public static string Report()
        {
            return "GNS023 纯转译(无每调用点)｜改写成功=" + rewrites + "｜转译故障=" + faults;
        }

        public static string Validate()
        {
            MethodBase m = TargetMethod();
            if (m == null) return "BLOCK: Verse.Map::Dispose() not resolved";
            byte[] body = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (body == null || body.Length != 330) return "BLOCK: Map::Dispose codeSize=" + (body == null ? -1 : body.Length) + " != 330";
            if (DeferMethod() == null) return "BLOCK: MemoryUtility::UnloadUnusedUnityAssets not resolved";
            if (AnchorMatches() != 1) return "BLOCK: transpiler anchor match count != 1";
            if (AccessTools.TypeByName("Verse.Map_FAKE") != null) return "BLOCK: negative control resolved";
            return null;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            // any failure faults + Blocks and returns an unmodified copy instead of throwing through patching.
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G-NS023 transpiler snapshot failed: " + ex.GetType().Name);
                return instructions;
            }
            try
            {
                int callIdx = -1;
                int anchors = 0;
                for (int i = 0; i < snapshot.Count; i++)
                    if (IsAnchor(snapshot[i]) && i + 1 < snapshot.Count && snapshot[i + 1].opcode == OpCodes.Pop)
                    { anchors++; if (callIdx < 0) callIdx = i; }
                MethodInfo defer = DeferMethod();
                if (anchors != 1 || defer == null)
                {
                    faults++;
                    Gate.Block(State, "G-NS023 transpiler anchor count=" + anchors + " defer=" + (defer == null ? "null" : "ok"));
                    return IL.Copy(instructions);
                }
                CodeInstruction old = snapshot[callIdx];
                snapshot[callIdx] = new CodeInstruction(OpCodes.Call, defer);
                snapshot[callIdx].labels = old.labels;
                snapshot[callIdx].blocks = old.blocks;
                snapshot.RemoveAt(callIdx + 1); 
                rewrites++;
                return snapshot;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G-NS023 transpiler failed: " + ex.GetType().Name);
                return IL.Copy(instructions);
            }
        }
    }
}
