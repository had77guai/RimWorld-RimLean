using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // Named cost: GrammarResolverSimple reentrancy (formatterWorking/symbolParserWorking true)
    
    // + new StringBuilder x1 and argsLabels/argsObjects.ToList() x2 (Formatted), on the real host.
    
    
    
    
    // => no reference escapes.
    
    //   prefix increments tlsDepth; ONLY the finalizer decrements it (Harmony wraps calls as
    //   try { prefix; original; postfix } catch(e) { __exception = e } finally { finalizer(__exception) },
    //   so on the success path BOTH postfix and finalizer run: decrementing in both double-decrements
    //   and eats the outer nesting level. The finalizer runs exactly once on success and failure, and
    //   an out __state guard makes it decrement only when the prefix actually ran). A transpiler replaces the 9
    //   reentrancy allocation sites with calls that take a per-depth pre-allocated scratch buffer (GetSB slot / CopyLabels / CopyObjects), cleared on
    
    
    //   Statics in the original remain for the non-reentrant path and are untouched.
    // Both targets are STATIC (STATIC=True), a transpiler edits IL directly: no named-parameter
    // binding, so positional __instance/__0 binding does not apply here.
    
    [LeanModule("GNS027", "GrammarResolverSimple reentrancy scratch-buffer pooling (depth-indexed, behavior-equivalent)", 3, HostGen.V17)]
    [HarmonyPatch]
    public static class GNS027
    {
        public static ModuleState State;
        public const string ContractId = "GNS027.D13.5.grammar-reentrancy-pool.v1";
        public const string ContractDescription =
            "Eliminate the recurring per-reentrancy scratch allocations in GrammarResolverSimple.Formatted and " +
            "TryResolveInner by serving those local-only, clear-before-use buffers from a depth-indexed thread-static " +
            "pool. Each active nesting level gets its own set, so nested calls never clobber each other; content is " +
            "cleared on take and consumed into strings before return. Same output, zero recurring allocation.";

        // counters read by the real Harmony.Patch probe
        private static long applied, rewrites, faults, skipped;

        
        [ThreadStatic] private static int tlsDepth;
        [ThreadStatic] private static List<BufSet> sets;

        private sealed class BufSet
        {
            public readonly StringBuilder[] SB = new StringBuilder[8];
            public readonly List<string> Labels = new List<string>();
            public readonly List<object> Objects = new List<object>();
        }

        private static BufSet EnsureSet(int depth)
        {
            if (sets == null) sets = new List<BufSet>();
            while (sets.Count <= depth) sets.Add(null);
            BufSet s = sets[depth];
            if (s == null) { s = new BufSet(); sets[depth] = s; }
            return s;
        }

        public static StringBuilder GetSB(int slot)
        {
            BufSet s = EnsureSet(tlsDepth);
            StringBuilder sb = s.SB[slot];
            if (sb == null) { sb = new StringBuilder(); s.SB[slot] = sb; }
            sb.Length = 0;
            return sb;
        }
        public static List<string> CopyLabels(List<string> src)
        {
            BufSet s = EnsureSet(tlsDepth);
            s.Labels.Clear();
            if (src != null) s.Labels.AddRange(src);
            return s.Labels;
        }
        public static List<object> CopyObjects(List<object> src)
        {
            BufSet s = EnsureSet(tlsDepth);
            s.Objects.Clear();
            if (src != null) s.Objects.AddRange(src);
            return s.Objects;
        }

        // ---- Harmony prefix/finalizer: exception-safe depth balance (NO postfix decrement) ----
        
        // finally { finalizer(__exception) } => postfix AND finalizer both run on success, so
        // decrementing in both double-decrements and eats the outer nesting level (the depth-indexed
        
        // finalizer closes the depth (exactly once on success and failure); out __state marks that
        // the prefix actually ran, so the finalizer decrements only in that case.
        public static void Prefix(out int __state)
        {
            __state = 0;
            tlsDepth++;
            __state = 1;
        }
        public static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state != 0)
            {
                tlsDepth--;
                if (tlsDepth < 0) tlsDepth = 0;
            }
            return __exception;
        }

        public static void Bind(ModuleState state) { State = state; }
        // 探针说明（纯转译型）：Prefix 为 void 仅 tlsDepth 簿记（Finalizer 对称递减、无决策分支，与 G1544/G8070 的 void 簿记前缀保守处理一致），GetSB/CopyLabels/CopyObjects 为 Transpiler 织入替身无 Gate 每调用守卫 ⇒ ProbeNoCallPoint，不声明 Slot、不产生恒为 0 的假读数。
        public const bool ProbeNoCallPoint = true;
        public static void Clear() { tlsDepth = 0; sets = null; applied = 0; rewrites = 0; faults = 0; skipped = 0; }

        private static MethodBase TargetFormatted()
        {
            Type t = AccessTools.TypeByName("Verse.GrammarResolverSimple");
            return t == null ? null : AccessTools.Method(t, "Formatted", new Type[] { typeof(TaggedString), typeof(List<string>), typeof(List<object>) }, null);
        }
        private static MethodBase TargetInner()
        {
            Type t = AccessTools.TypeByName("Verse.GrammarResolverSimple");
            return t == null ? null : AccessTools.Method(t, "TryResolveInner", new Type[] { typeof(TaggedString), typeof(int), typeof(StringBuilder), typeof(List<string>), typeof(List<object>), typeof(bool) }, null);
        }
        public static MethodBase[] Targets()
        {
            MethodBase a = TargetFormatted(), b = TargetInner();
            var list = new List<MethodBase>();
            if (a != null) list.Add(a);
            if (b != null) list.Add(b);
            return list.ToArray();
        }
        public static void Install(Harmony harmony)
        {
            HarmonyMethod pre = new HarmonyMethod(typeof(GNS027), nameof(Prefix));
            HarmonyMethod fin = new HarmonyMethod(typeof(GNS027), nameof(Finalizer));
            HarmonyMethod tr = new HarmonyMethod(typeof(GNS027), nameof(Transpiler));
            foreach (MethodBase t in Targets())
                if (t != null) harmony.Patch(t, prefix: pre, transpiler: tr, finalizer: fin);
        }

        private static MethodInfo mGetSB, mCopyLabels, mCopyObjects;
        static GNS027()
        {
            Type self = typeof(GNS027);
            mGetSB = self.GetMethod("GetSB", BindingFlags.Public | BindingFlags.Static);
            mCopyLabels = self.GetMethod("CopyLabels", BindingFlags.Public | BindingFlags.Static);
            mCopyObjects = self.GetMethod("CopyObjects", BindingFlags.Public | BindingFlags.Static);
        }

        
        public static int AnchorMatches()
        {
            MethodBase m = TargetFormatted();
            if (m == null) return -1;
            List<CodeInstruction> list;
            try { list = new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(m)); }
            catch (Exception) { return -2; }
            int n = 0;
            foreach (CodeInstruction ci in list)
                if (ci.opcode == OpCodes.Call && ci.operand is MethodInfo mi && mi.Name == "TryResolveInner") n++;
            return n;
        }

        public static string Stats()
        {
            return "applied=" + applied + " rewrites=" + rewrites + " faults=" + faults +
                   " skipped=" + skipped + " anchor=" + AnchorMatches();
        }

        public static string Report()
        {
            return "GNS027 纯转译池化(无每调用补丁回调)｜转译调用=" + applied + "｜改写成功=" + rewrites + "｜未改写放行=" + skipped + "｜转译故障=" + faults;
        }

        public static string Validate()
        {
            MethodBase a = TargetFormatted(), b = TargetInner();
            if (a == null || b == null) return "BLOCK: GrammarResolverSimple targets not resolved";
            byte[] ba = a.GetMethodBody() == null ? null : a.GetMethodBody().GetILAsByteArray();
            byte[] bb = b.GetMethodBody() == null ? null : b.GetMethodBody().GetILAsByteArray();
            if (ba == null || ba.Length != 169) return "BLOCK: Formatted codeSize=" + (ba == null ? -1 : ba.Length) + " != 169";
            if (bb == null || bb.Length != 1248) return "BLOCK: TryResolveInner codeSize=" + (bb == null ? -1 : bb.Length) + " != 1248";
            if (AnchorMatches() != 1) return "BLOCK: transpiler structural anchor count != 1";
            if (mGetSB == null || mCopyLabels == null || mCopyObjects == null) return "BLOCK: pool helpers not resolved";
            // Depth-balance regression lock (category 6): no Postfix closer may exist, and
            // Prefix/Finalizer must keep the out __state contract so depth closes exactly once.
            if (typeof(GNS027).GetMethod("Postfix", BindingFlags.Public | BindingFlags.Static) != null) return "BLOCK: Postfix closer must not exist (double-decrement)";
            MethodInfo mPre = typeof(GNS027).GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static);
            MethodInfo mFin = typeof(GNS027).GetMethod("Finalizer", BindingFlags.Public | BindingFlags.Static);
            ParameterInfo[] preP = mPre == null ? null : mPre.GetParameters();
            ParameterInfo[] finP = mFin == null ? null : mFin.GetParameters();
            // 订正：out int 形参的 ParameterType 是 Int32&（ByRef），原判据拿 typeof(int) 比必然不等，
            //   导致前置契约检查恒假（模块永远自 Block）。改为按 ByRef 类型比对，同时保留 IsOut。
            if (preP == null || preP.Length != 1 || !preP[0].IsOut || preP[0].ParameterType != typeof(int).MakeByRefType()) return "BLOCK: Prefix out __state contract broken";
            if (mFin == null || finP == null || mFin.ReturnType != typeof(Exception) || finP.Length != 2 || finP[0].ParameterType != typeof(Exception) || finP[1].ParameterType != typeof(int)) return "BLOCK: Finalizer contract broken";
            if (AccessTools.TypeByName("Verse.GrammarResolverSimple_FAKE_NS027") != null) return "BLOCK: negative control resolved";
            return null;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            
            // and every failure path returns a fresh unmodified copy of the snapshot.
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            if (mGetSB == null || mCopyLabels == null || mCopyObjects == null) { faults++; return IL.Copy(snapshot); }
            List<CodeInstruction> list = IL.Copy(snapshot);
            long before = rewrites;
            try
            {
                int sbSlot = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci.opcode == OpCodes.Newobj && ci.operand is ConstructorInfo ctor &&
                        ctor.DeclaringType == typeof(StringBuilder) &&
                        ctor.GetParameters().Length == 0)
                    {
                        int slot = sbSlot++;
                        CodeInstruction repl = new CodeInstruction(OpCodes.Ldc_I4, slot);
                        repl.labels = ci.labels;
                        repl.blocks = ci.blocks;
                        list[i] = repl;
                        list.Insert(i + 1, new CodeInstruction(OpCodes.Call, mGetSB));
                        i++;
                        rewrites++;
                        continue;
                    }
                    if (ci.opcode == OpCodes.Call && ci.operand is MethodInfo mi && mi.Name == "ToList" &&
                        mi.DeclaringType != null && mi.DeclaringType.FullName == "System.Linq.Enumerable")
                    {
                        Type[] ga = mi.ReturnType.IsGenericType ? mi.ReturnType.GetGenericArguments() : Type.EmptyTypes;
                        MethodInfo helper = (ga.Length > 0 && ga[0] == typeof(string)) ? mCopyLabels : mCopyObjects;
                        CodeInstruction repl = new CodeInstruction(OpCodes.Call, helper);
                        repl.labels = ci.labels;
                        repl.blocks = ci.blocks;
                        list[i] = repl;
                        rewrites++;
                        continue;
                    }
                }
                // expected per-target allocation sites: Formatted=3 (1 SB + 2 ToList), TryResolveInner=6 (6 SB)
                long done = rewrites - before;
                if (done <= 0) { faults++; skipped++; applied++; return IL.Copy(snapshot); }
                applied++;
                return list;
            }
            catch (Exception)
            {
                rewrites = before;
                faults++;
                skipped++;
                return IL.Copy(snapshot);
            }
        }
    }
}
