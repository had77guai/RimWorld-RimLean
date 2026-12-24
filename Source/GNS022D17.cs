using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    
    
    
    
    
    
    
    
    
    //   Threshold / pathsCreated / ReturnPath observation faces untouched -> full coverage, not partial.
    // AnchorMatches() runs the same match predicate on the real 1.7 IL:
    
    // Instance target: PawnPathPool::GetPath STATIC=False; transpiler edits IL directly (no named-param
    //   binding), so positional __instance/__0 binding does not apply here.
    [LeanModule("GNS022D17", "D13.1#00013 PawnPathPool cold-path diagnostic string block-head guard skip", 3, HostGen.V17)]
    [HarmonyPatch]
    public static class GNS022D17
    {
        public static ModuleState State;
        public const string ContractId = "GNS022D17.D13.1.pawnpathpool-coldpath-string.v1";
        public const string ContractDescription =
            "Eliminate the named cold-path wasted interpolated-diagnostic-string construction in " +
            "Verse.PawnPathPool::GetPath by a block-head guard: when ErrorOnce's usedKeys already contains " +
            "the diagnostic key, the original ErrorOnce would return without logging, so the whole string " +
            "build block is observationally skippable. Log output byte-identical, threshold/counter untouched.";
        private const int DIAG_KEY = 664788;
        private const int GETPATH_CODESIZE = 211;
        private static long applied, skipped, faults, rewrites, guards;
        private static string lastSkip = "";

        public static void Bind(ModuleState state) { State = state; }
        // 探针说明（纯转译型）：仅安装期 Transpiler 改写 + 织入守卫替身 AlreadyLogged，无 Harmony 每调用补丁回调（替身无 Gate 每调用守卫，真假为纯函数内部分支、catch 返 false 不计 Fallback）⇒ ProbeNoCallPoint，不声明 Slot、不产生恒为 0 的假读数。
        public const bool ProbeNoCallPoint = true;
        public static void Clear() { }
        private static bool Blocked() { return State == null || State.Blocked; }

        private static MethodBase TargetMethod()
        {
            try
            {
                Type t = AccessTools.TypeByName("Verse.PawnPathPool");
                if (t == null) return null;
                return AccessTools.Method(t, "GetPath", new Type[0], null);
            }
            catch (Exception) { return null; }
        }

        public static MethodBase[] Targets()
        {
            MethodBase m = TargetMethod();
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ---- shared match predicates: used by BOTH Transpiler and AnchorMatches (name-faithful) ----
        private static bool IsErrorOnceCall(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Call) return false;
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == "ErrorOnce" && mb.DeclaringType != null &&
                   mb.DeclaringType.FullName == "Verse.Log";
        }
        private static bool IsInterpCtor(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Call) return false;
            MethodBase mb = ci.operand as MethodBase;
            return mb != null && mb.Name == ".ctor" && mb.DeclaringType != null &&
                   mb.DeclaringType.FullName != null &&
                   mb.DeclaringType.FullName.Contains("DefaultInterpolatedStringHandler");
        }

        // Run the exact transpiler match predicate against real 1.7 IL bytes.
        
        // with a DefaultInterpolatedStringHandler::.ctor earlier in the same method.
        public static int AnchorMatches()
        {
            MethodBase m = TargetMethod();
            if (m == null) return -1;
            List<CodeInstruction> list;
            try { list = new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(m)); }
            catch (Exception) { return -2; }
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (!IsErrorOnceCall(list[i])) continue;
                if (i < 1 || list[i - 1].opcode != OpCodes.Ldc_I4) continue;
                int key;
                try { key = (int)list[i - 1].operand; } catch (Exception) { continue; }
                if (key != DIAG_KEY) continue;
                bool ctorBefore = false;
                for (int j = 0; j < i; j++) if (IsInterpCtor(list[j])) { ctorBefore = true; break; }
                if (!ctorBefore) continue;
                n++;
            }
            return n;
        }

        
        public static bool AlreadyLogged(int key)
        {
            try
            {
                Type log = AccessTools.TypeByName("Verse.Log");
                if (log == null) return false;
                FieldInfo used = AccessTools.Field(log, "usedKeys");
                HashSet<int> set = used == null ? null : used.GetValue(null) as HashSet<int>;
                return set != null && set.Contains(key);
            }
            catch (Exception) { return false; }
        }

        public static string Stats()
        {
            return "applied=" + applied + " rewrites=" + rewrites + " skipped=" + skipped +
                   " faults=" + faults + " guards=" + guards + " lastSkip=" + lastSkip +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "GNS022D17 纯转译(无每调用点)｜改写成功=" + applied + "｜插入守卫=" + guards + "｜新增指令=" + rewrites + "｜未改写放行=" + skipped + "｜转译故障=" + faults + "｜末次放行=" + lastSkip;
        }

        public static string Validate()
        {
            try
            {
                MethodBase m = TargetMethod();
                if (m == null) return "BLOCK: Verse.PawnPathPool::GetPath() not resolved";
                if (m.Name != "GetPath") return "BLOCK: target name drift";
                byte[] body = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
                if (body == null || body.Length != GETPATH_CODESIZE)
                    return "BLOCK: GetPath codeSize=" + (body == null ? -1 : body.Length) + " != " + GETPATH_CODESIZE;
                Type log = AccessTools.TypeByName("Verse.Log");
                if (log == null) return "BLOCK: Verse.Log not resolved";
                FieldInfo used = AccessTools.Field(log, "usedKeys");
                if (used == null || !used.IsStatic || used.FieldType != typeof(HashSet<int>))
                    return "BLOCK: Log.usedKeys not static HashSet<int>";
                int am = AnchorMatches();
                if (am != 1) return "BLOCK: transpiler anchor match count=" + am + " != 1";
                if (AccessTools.TypeByName("Verse.PawnPathPool_FAKE") != null) return "BLOCK: negative control resolved";
                return null;
            }
            catch (Exception ex) { return "Validate exception: " + ex.GetType().Name; }
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions, ILGenerator __generator)
        {
            if (__instructions == null) return null;
            
            // guard 标签只写入工作流副本对象, 任一失败/异常路径一律返回 pristine, 入参永不就地改写。
            List<CodeInstruction> pristine = IL.Copy(__instructions);
            List<CodeInstruction> list = IL.Copy(pristine);
            try
            {
                if (Blocked()) { skipped++; lastSkip = "G01-blocked"; return pristine; }
                int errorCall = -1;
                for (int i = 0; i < list.Count; i++) if (IsErrorOnceCall(list[i])) { errorCall = i; break; }
                if (errorCall < 1 || list[errorCall - 1].opcode != OpCodes.Ldc_I4) { skipped++; lastSkip = "G02-noErrorOnceKey"; return pristine; }
                int key;
                try { key = (int)list[errorCall - 1].operand; } catch (Exception) { skipped++; lastSkip = "G03-keyCast"; return pristine; }
                if (key != DIAG_KEY) { skipped++; lastSkip = "G04-keyMismatch"; return pristine; }
                int ctorIdx = -1;
                for (int i = 0; i < errorCall; i++) if (IsInterpCtor(list[i])) { ctorIdx = i; break; }
                int start = ctorIdx - 3;
                if (ctorIdx < 3 || start < 0 || start >= list.Count || errorCall + 1 >= list.Count)
                { skipped++; lastSkip = "G05-shape"; return pristine; }
                MethodInfo already = typeof(GNS022D17).GetMethod("AlreadyLogged", BindingFlags.Public | BindingFlags.Static);
                if (already == null) { skipped++; lastSkip = "G06-helper"; return pristine; }

                
                // 取不到生成器 => 返回 pristine 快照整表放行, 绝不发射未声明标签。落点确定: G05 已保证
                
                if (__generator == null) { skipped++; lastSkip = "G07-noGenerator"; return pristine; }
                Label skip = __generator.DefineLabel();
                list[errorCall + 1].labels.Add(skip);   // KeepLabels: guard target lands AFTER ErrorOnce in the original loop
                List<CodeInstruction> outIl = new List<CodeInstruction>(list.Count + 3);
                for (int i = 0; i < list.Count; i++)
                {
                    if (i == start)
                    {
                        outIl.Add(new CodeInstruction(OpCodes.Ldc_I4, key));
                        outIl.Add(new CodeInstruction(OpCodes.Call, already));
                        outIl.Add(new CodeInstruction(OpCodes.Brtrue, skip));
                        guards++;
                    }
                    outIl.Add(list[i]);
                }
                rewrites += 3;
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "GNS022D17转译异常/" + (ex == null ? "null" : ex.GetType().Name); } catch (Exception) { }
                return pristine;
            }
        }
    }
}
// -- manifest 尾注 --
// Id: GNS022D17
// Bind: RimLean.GNS022D17.Bind(ModuleState)
// Targets: RimLean.GNS022D17.Targets() = Verse.PawnPathPool::GetPath() (instance, cs=211)

// AnchorMatches: RimLean.GNS022D17.AnchorMatches() = 1 (real 1.7 IL, same predicate)

