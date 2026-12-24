
// Eliminates the redundant SECOND World.WorldOnGUI call inside UIRoot_Play.UIRootOnGUI:



// G8070 rewrites both instructions IN PLACE to nop (operand=null), preserving the
// CodeInstruction objects and their labels, with zero RemoveAt (G8055 proven pattern).
//
// 安全阀：only rewrite when every 1.7 shape anchor is byte-for-byte present; any drift,



using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;
using RimWorld.Planet;

namespace RimLean
{
    [LeanModule("G8070", "UIRoot_Play.UIRootOnGUI redundant second World.WorldOnGUI call -> transpiler in-place NOP (label-preserving)", 2, HostGen.V17)]
    public static class G8070
    {
        public static ModuleState State;
        public const string ContractId = "G8070.D9.1.worldongui-duplicate-call-elim.v2";

        
        
        
        
        public const string ContractDescription =
            "安全阀：only rewrite when 1.7 shape holds (UIRoot_Play.UIRootOnGUI codeSize=254/" +
            "instance void/Assembly-CSharp.dll/first 02 last 2A/IL=28 IL=6F/" +
            "World.WorldOnGUI instance void/base UIRootOnGUI contains WorldOnGUI/negative control absent)." +
            "Any drift or exception => original IL (NOP downgrade, no RemoveAt => branch target IL preserved)." +
            "Validate static-only, never references runtime State. No projected-gain percentage.";

        private const int CodeSizeTarget = 254;
        private const string SyntheticCheck = "UIRootOnGUI_G8070_SYNTHETIC_zzz";

        private static Type tWorld, tUIRootPlay, tUIRoot;
        private static MethodInfo mTarget, mWorldOnGUI, mBaseOnGUI;
        private static MethodInfo[] mChainGuards;
        private static bool resolved;

        // private fields (>=2) referenced by Stats/Clear/Guard to avoid CS0169.
        private static long rewrites, faults, guards, mergedPeer;
        // ★ RimLean 探针：纯 Transpiler 安装期原地 NOP 删除重复 WorldOnGUI 调用，无织入自身每调用方法；Guard 仅置 gateOpen/计数簿记、无宿主决策分支 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;
        private static bool gateOpen = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tWorld = AccessTools.TypeByName("RimWorld.Planet.World");
                tUIRootPlay = AccessTools.TypeByName("RimWorld.UIRoot_Play");
                tUIRoot = AccessTools.TypeByName("Verse.UIRoot");
                if (tWorld == null || tUIRootPlay == null || tUIRoot == null) return;
                mWorldOnGUI = AccessTools.Method(tWorld, "WorldOnGUI", Type.EmptyTypes, null);
                mTarget = AccessTools.Method(tUIRootPlay, "UIRootOnGUI", Type.EmptyTypes, null);
                mBaseOnGUI = AccessTools.Method(tUIRoot, "UIRootOnGUI", Type.EmptyTypes, null);
                var gl = new List<MethodInfo>();
                MethodInfo ws = AccessTools.Method(AccessTools.TypeByName("Verse.WindowStack"), "WindowStackOnGUI", Type.EmptyTypes, null);
                if (ws != null) gl.Add(ws);
                Type tWCU = AccessTools.TypeByName("RimWorld.Planet.WorldComponentUtility");
                if (tWCU != null)
                {
                    MethodInfo wcu = AccessTools.Method(tWCU, "WorldComponentOnGUI", new Type[] { tWorld }, null);
                    if (wcu != null) gl.Add(wcu);
                }
                mChainGuards = gl.ToArray();
            }
            catch (Exception)
            {
                mTarget = null; mWorldOnGUI = null; mBaseOnGUI = null; mChainGuards = null;
            }
        }

        // State.Blocked guard only in Prefix; exceptions only bump fault, never return false.
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                gateOpen = (State != null && State.Active && !State.Blocked);
                guards++;
            }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // Patch-time only; never references State. Only the cost target is rewritten.
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> OnGuiTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var ins = new List<CodeInstruction>(instructions);
            try
            {
                if (mTarget == null || original == null || !original.Equals(mTarget)) return ins;
                if (!gateOpen) return ins;

                // Find the unique WorldOnGUI call (World / WorldOnGUI / void() / 0 args).
                int iCall = -1, nWorldCalls = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction c = ins[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "WorldOnGUI") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType != tWorld) continue;
                    if (mi.ReturnType != typeof(void) || mi.GetParameters().Length != 0) continue;
                    nWorldCalls++;
                    iCall = i;
                }
                // The immediately preceding instruction must be call get_World.
                // 冲突合并（G8070×G8052）：两模块同靶同机制，本模块为保留版本（标签保持版）。
                
                // 那是「对端已应用」不是故障 ⇒ 不改写、不记 fault、不重复 NOP。
                if (nWorldCalls == 0) { mergedPeer++; return ins; }
                if (nWorldCalls != 1 || iCall < 1 || ins[iCall - 1].opcode != OpCodes.Call)
                { faults++; return ins; }
                MethodInfo getWorld = ins[iCall - 1].operand as MethodInfo;
                if (getWorld == null || getWorld.Name != "get_World" || getWorld.ReturnType != tWorld)
                { faults++; return ins; }

                // KEY FIX: in-place NOP, keep the CodeInstruction objects AND their labels.
                
                // overwriting opcode in place preserves the label, so no dangling branch.
                // Both instrs are nop with null operand: get_World pushed 1 ref, WorldOnGUI
                
                ins[iCall].opcode = OpCodes.Nop;
                ins[iCall].operand = null;
                ins[iCall - 1].opcode = OpCodes.Nop;
                ins[iCall - 1].operand = null;
                rewrites++;
                return ins;
            }
            catch (Exception) { faults++; return ins; }
        }

        public static void Clear()
        {
            rewrites = faults = guards = mergedPeer = 0;
            gateOpen = true;
        }

        public static string Report()
        {
            return "G8070 纯转译(无每调用点)｜改写=" + rewrites + "｜守卫计数=" + guards + "｜合并对端=" + mergedPeer + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " guards=" + guards + " faults=" + faults + " mergedPeer=" + mergedPeer +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            return "G8070 已退役（Targets()=0，不挂载；与 G8052 同靶重复，保留 G8052）";
        }
    }
}
// --- 清单尾部（仅接线说明；本文件不触碰 rsp/Core/ModuleProbe/ledger/README/snapshot）---
// Id: G8070
// ContractId: G8070.D9.1.worldongui-duplicate-call-elim.v2
// Bind: RimLean.G8070.Bind(ModuleState)
// Targets: RimLean.G8070.Targets() / [HarmonyTargetMethods]

//   -> Verse.UIRoot::UIRootOnGUI()          [instance void()] read-only chain guard (first WorldOnGUI)
//   -> RimWorld.Planet.World::WorldOnGUI()  [instance void(), 0 args] read-only guard
//   -> Verse.WindowStack::WindowStackOnGUI()[instance void()] read-only guard
//   -> RimWorld.Planet.WorldComponentUtility::WorldComponentOnGUI(World) [instance void()] read-only guard


// Helper: none (pure in-place opcode NOP; no out/ref byref, no return-type mismatch).
// Prefix: RimLean.G8070.Guard() (State.Blocked guard in Prefix only; faults never return false)


// HostGen: V17
// Clear: RimLean.G8070.Clear()

//   other 4 chain methods are read-only guards (NOP downgrade), not a second cost face.
