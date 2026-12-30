using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Sound;

namespace RimLean
{
    // =====================================================================
    
    //   Single shared patch target (1 patch covers both entries, NEVER 2 patches on the same method):
    //     Verse.Sound.SustainerManager::UpdateAllSustainerScopes()
    
    
    //
    //   ################################################################
    //   # Revision (2026-11-07)              #
    //   # 修 #00035 跳过方向，保留 #00031 transpiler（下方不改）。   #
    //   # 原 G6922 的 [HarmonyPrefix] = "keep frame-first Scopes, skip 2nd+"。
    
    //   # 在 RegisterSustainer 后调 Scopes)，于是保留了本该跳过的构造调用、
    
    //   # 且「新 sustainer inScope 延一帧」=> 零行为变化不成立（阻断性缺陷）。
    //   # D10.1 #L35：构造注册后立即调 Scopes「属纯重复、与同帧
    //   # 稍后的常规调用叠加」；#00035 判定理由 =
    //   # 「合并/跳过生成时刻重复调用」+「零行为变化（同帧常规调用仍在、排序结果不变）」。
    //   # => 正确形态：按调用栈识别构造/生成时刻来源 -> Prefix return false 短路；
    
    //   #    任何异常 / State off / 无法判定 => return true 放行原版（安全降级）。
    //   # 本次修改只改 #00035 Prefix 分支 + 其字段/Clear/Diagnostics/注释/合同 #00035 句；
    //   #   #00031 帧内排序键缓存 transpiler 分支（Transpiler / SortWithFrameKeyCache /
    //   #   CachedCompare / KeyTable / Validate 的 #00031 锚点）保持不变。
    //   ################################################################
    //
    
    
    
    
    //   . <>c::<.cctor>b__12_0 (8 insns):
    
    
    
    //     => comparer RECOMPUTES distance for BOTH sides on EVERY compare (O(n log n) per Sort)
    //   . UpdateAllSustainerScopes() (181 insns):
    
    
    //   . Sustainer::get_CameraDistanceSquared() (52 insns):
    //       Find::get_CameraDriver / CameraDriver::get_MapPosition /
    //       worldRootObject.transform.position / IntVec3Utility::ToIntVec3 /
    //       IntVec3::op_Subtraction / get_LengthHorizontalSquared -> conv.r4
    
    
    //       UpdateAllSustainerScopes (constructor duplicate). N spawns => O(N^2) full re-sorts.
    //
    // Approach (ONE patch, TWO patch methods, SAME patch target, no collision):
    
    //       SortWithFrameKeyCache(List<Sustainer>, Comparison<Sustainer>). Helper computes
    //       CameraDistanceSquared ONCE per sustainer per frame (ConditionalWeakTable keyed by
    //       UnityEngine.Time.frameCount), then sorts with a cache-key comparer. Multiple Sort
    //       groups in one Scopes call reuse the same frame keys (distances do not
    //       change between sort groups within one frame; compute once). Never reflect-write the
    
    //       Match count != 1 or any exception => IL.Copy passthrough + IL.One(Gate.Block) self-lock.
    //       (#00031 - 保持不变，本次修改不改)
    //   (2) [HarmonyPrefix] #00035 spawn-time skip (rewritten):
    
    
    //       after RegisterSustainer) or "SustainerManager.RegisterSustainer" (registration path).
    
    
    //       per-frame regular call - => return true (run original, NEVER coalesced away).
    
    
    
    //
    // Zero-behavior-change proof:
    
    
    //     (CameraDriver.MapPosition) and worldRootObject.transform.position do not change
    //     => distance values bit-identical => sort order / maxVoices
    //     assignment / scopeFader.inScope/inScopePercent identical. Weak keys per instance.
    //   . Scopes result (#00035 rewrite): the ONLY call skipped is the constructor spawn-time
    
    //     ALWAYS allowed (return true) and is never coalesced away. So within each frame the
    //     exact same single regular Scopes run as the original executes, over the FULL sustainer
    //     set (every spawn already registered) => sort order / maxVoices / inScope identical
    //     to original. The old wrong direction's "new sustainer inScope delayed one frame"
    //     regression is GONE (that came from skipping the regular call, which we no longer do).
    
    //     reads host getter + List.Sort. NO host field writes, NO Rand/Log/notify/event, NO host
    
    //   . Invalidation: frameCount generation; CWT weak keys; cap + fail-closed; any exception
    //     => helper falls back to ORIGINAL comparer, never bad sort.
    //   . Registered difference surfaces (BehaviorRisk LOW):
    
    
    //           the full set. The spawn-time call is defined as PURE DUPLICATE that
    
    //       (a2) Environment.StackTrace classification: if a future host inlines Sustainer..ctor
    //           so the marker is absent, the spawn-time call is NOT shorted (fail-open
    //           passthrough) => zero behavior change, only the optimization is lost (safe).
    //       (b) a mod overriding CameraDistanceSquared to be non-pure within one Scopes call:
    //           cache freezes first value. Host getter is pure (IL proven); unusual mod contract.
    //       (c) Time.frameCount externally wrapped mid-frame: guarded by frame-unavailable
    //           passthrough + cross-frame clear. Normal path not triggered.
    //
    // Safety / falsifiable checks:
    //   . Validate(): policy v4 / V17 / Targets==1 / Scopes Sort==1 / comparer lambda
    //     get_CameraDistanceSquared==2 / CameraDistanceSquared ToIntVec3==1 /
    //     SustainerManagerUpdate Scopes call==1 / Sustainer..ctor Scopes call==1 /
    //     Prefix/Transpiler/Helper/IsSpawnTimeCall signatures / synthetic member must be absent.
    
    //   . Transpiler match != 1 or exception => passthrough + self-lock.
    
    
    //     "SustainerManager.RegisterSustainer" => spawn-time skip; SustainerManagerUpdate
    //     per-frame call has neither => allowed. Falsifiable: inlined-ctor host => spawnSkip
    
    //
    
    //   the spawn-time duplicate only) + [HarmonyTranspiler] (patch-time call redirect). Prefix is NOT a Passive
    //   empty shell; no postfix so ObservationPostfix not applicable. Install gate =
    //   Gate.Validate -> G6922.Validate() + Gate.CanUse(State). Active-rewrite shape expected.
    //
    // manifest row (module registration; isolated candidate does NOT activate):
    //   new ManifestRow("G6922", typeof(G6922), nameof(G6922.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6922.Bind"),
    //   Runtime syncs ManifestRows/Slots + SlotConstIds/Rows; no private const int Slot declared here.
    // =====================================================================
    [LeanModule("G6922", "UpdateAllSustainerScopes frame sort-key cache + spawn-time skip", 2, HostGen.V17), HarmonyPatch]
    public static class G6922
    {
        public static ModuleState State;

        public const string ContractId = "G6922.D10.1.00031-00035.sustainerscopes-framecache-coalesce.v1";

        public const string ContractDescription =
            "What: every frame the game maintains which sustainers are within voice slots via\n" +
            "  Verse.Sound.SustainerManager::UpdateAllSustainerScopes: group by SoundDef, List.Sort each group.\n" +
            "  #L31 cost: the comparer recomputes Sustainer.CameraDistanceSquared\n" +
            "  (Unity transform native read + coord convert + distance squared) for BOTH sides on\n" +
            "  EVERY compare; one Sort calls it O(n log n) times, same sustainer distance recomputed\n" +
            "  repeatedly, no sort-key / frame cache.\n" +
            "  #L35 cost: each world sustainer constructor calls UpdateAllSustainerScopes\n" +
            "  right after registration (full re-sort), while the method already runs once per frame;\n" +
            "  spawning N => O(N^2) full re-sorts; the spawn-time call is a pure duplicate that\n" +
            "  overlays the regular call later in the same frame (merge/skip it).\n" +
            "  1.7 IL read (sha16=d55aa8e47fa3c546 / 15,...,... B;\n" +
            "  found=18 walked=18): .cctor binds static comparer to lambda b__12_0 whose 8 insns\n" +
            "  are two callvirt get_CameraDistanceSquared + Single::CompareTo; Scopes IL/...\n" +
            "  ldsfld comparer + List<Sustainer>::Sort; Sustainer..ctor IL Scopes call;\n" +
            "  SustainerManagerUpdate IL per-frame call. All three cost bodies proven.\n" +
            "How: ONE patch, TWO patch methods, SAME patch target (never two patches on one method).\n" +
            "  (1) transpiler redirects the single list.Sort(comparer) to SortWithFrameKeyCache:\n" +
            "  per-frame weak-key table computes distance ONCE per sustainer; multiple Sort groups\n" +
            "  reuse the frame keys (distances constant between groups in one frame).\n" +
            "  (2) prefix (#00035 rewrite) skips ONLY the spawn-time constructor Scopes call (IL,\n" +
            "  identified via Environment.StackTrace marker Verse.Sound.Sustainer..ctor /\n" +
            "  RegisterSustainer) and ALWAYS allows the per-frame regular call (SustainerManagerUpdate\n" +
            "  IL). Wrong old 'keep frame-first, skip 2nd+' direction is fixed. Any exception /\n" +
            "  State off / unclassifiable stack => passthrough. 修 #00035 跳过方向，保留 #00031 transpiler.\n" +
            "Equivalence: camera/transform static within a frame => cached distances bit-identical\n" +
            "  to recomputation => sort order / maxVoices / inScope identical. The regular per-frame\n" +
            "  Scopes call is never coalesced away, so no 'inScope delayed one frame' regression.\n" +
            "  No reflect-write of readonly static, no control-flow change, no playingPerDef timing\n" +
            "  change, no host field writes, RNG untouched.\n" +
            "Safety: Validate anchors (Sort=1 / lambda dist getter=2 / signatures / synthetic absent)\n" +
            "  any mismatch => Block; transpiler match!=1 or exception => passthrough + self-lock;\n" +
            "  prefix exception/stack unavailable/unclassifiable => passthrough; helper exception => original comparer.\n" +
            "Boundary: isolated candidate; no deploy, no terminal state. Module registration must add\n" +
            "  ModuleProbe.Manifest row, Slot constant and liveness witness.\n";

        public const string CoveredEntries =
            "Covers D10.1#00031 and\n" +
            "  D10.1#00035 merged. Shared patch target\n" +
            "  Verse.Sound.SustainerManager::UpdateAllSustainerScopes(); use ONE patch\n" +
            "  to cover both costs, NEVER a 2nd patch on the same method.\n" +
            "  #00031 cost (L31): comparer recomputes CameraDistanceSquared every compare,\n" +
            "  no sort-key cache; mechanism (distances constant between groups in one frame,\n" +
            "  compute once) = frame sort-key cache.\n" +
            "  #00035 cost (L35): ctor inline triggers full rebuild, O(N^2) on batch spawn,\n" +
            "  pure duplicate overlaying the regular call = merge/skip the spawn-time duplicate.\n" +
            "  NOTE: D10.1#00073 (Sample.IsAmbient def-level scan) is a different patch target and\n" +
            "  different cost plane, carried by G6923 separately; no merge, no 连带处理.\n" +
            "  NOTE: D10.1-039 (worldRootObject GameObject / LongEventHandler closure alloc) is\n" +
            "  explicitly assigned to another entry by #L35, not a 2nd plane of this patch.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "UpdateAllSustainerScopes_G6922_SYNTHETIC_zzz";
        private const int MaxKeys = 8192;

        private sealed class Key { public int Frame; public float Dist; }
        private static readonly ConditionalWeakTable<Sustainer, Key> KeyTable =
            new ConditionalWeakTable<Sustainer, Key>();
        private static readonly object KeyLock = new object();
        private static int keyFrame = int.MinValue;
        private static int keyCount;
        private static Comparison<Sustainer> cachedCmp;
        private static Comparison<Sustainer> origCmp;

        
        private static long transpileCalls, transpileHits, sortCalls, keyBuilds, spawnSkips, faults, prefixCalls;
        // ★ RimLean 探针：Slot=380（manifest 行号），真实分支打点见 Prefix。
        private const int Slot = 378;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(SustainerManager), "UpdateAllSustainerScopes", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(SustainerManager)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6922 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6922 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6922 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6922 anchor fail: target not MethodInfo.";

            int nSort = S062IlScan.CountCall(t, "Sort", "List");
            if (nSort != 1) return "G6922 anchor fail: Scopes List::Sort=" + nSort + ", require 1, Block.";

            FieldInfo cmpField = AccessTools.Field(typeof(SustainerManager), "SortSustainersByCameraDistanceCached");
            if (cmpField == null) return "G6922 anchor fail: comparer field missing, Block.";
            Delegate cmpDel = null;
            try { cmpDel = cmpField.GetValue(null) as Delegate; } catch (Exception e) { Probe.ReportException(Slot, "G6922", e); }
            if (cmpDel == null || cmpDel.Method == null) return "G6922 anchor fail: comparer delegate missing, Block.";
            MethodInfo lam = cmpDel.Method;
            int nCam = S062IlScan.CountCall(lam, "get_CameraDistanceSquared", "Sustainer");
            if (nCam != 2) return "G6922 anchor fail: lambda get_CameraDistanceSquared=" + nCam + ", require 2, Block.";

            MethodInfo cam = AccessTools.Method(typeof(Sustainer), "get_CameraDistanceSquared", new Type[0]);
            MethodInfo toI = AccessTools.Method(typeof(IntVec3Utility), "ToIntVec3",
                                               new Type[] { typeof(UnityEngine.Vector3) });
            if (cam == null || cam.ReturnType != typeof(float)) return "G6922 anchor fail: CameraDistanceSquared signature.";
            if (toI == null) return "G6922 anchor fail: IntVec3Utility::ToIntVec3 missing.";
            int nToI = S062IlScan.CountCall(cam, "ToIntVec3", "IntVec3Utility");
            if (nToI != 1) return "G6922 anchor fail: CameraDistanceSquared ToIntVec3=" + nToI + ", require 1, Block.";

            MethodInfo upd = AccessTools.Method(typeof(SustainerManager), "SustainerManagerUpdate", new Type[0]);
            if (upd == null) return "G6922 anchor fail: SustainerManagerUpdate missing.";
            int nUpd = S062IlScan.CountCall(upd, "UpdateAllSustainerScopes", "SustainerManager");
            if (nUpd != 1) return "G6922 anchor fail: SustainerManagerUpdate Scopes call=" + nUpd + ", require 1, Block.";

            ConstructorInfo ctor = AccessTools.Constructor(typeof(Sustainer),
                new Type[] { typeof(SoundDef), typeof(SoundInfo) });
            if (ctor == null) return "G6922 anchor fail: Sustainer..ctor missing.";
            int nCtor = S062IlScan.CountCall(ctor, "UpdateAllSustainerScopes", "SustainerManager");
            if (nCtor != 1) return "G6922 anchor fail: Sustainer..ctor Scopes call=" + nCtor + ", require 1, Block.";

            MethodInfo pre = typeof(G6922).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6922 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(SustainerManager))
                return "G6922 anchor fail: Prefix not (SustainerManager __instance).";

            MethodInfo tr = typeof(G6922).GetMethod("Transpiler",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G6922 anchor fail: Transpiler signature.";

            MethodInfo hp = typeof(G6922).GetMethod("SortWithFrameKeyCache",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (hp == null || hp.ReturnType != typeof(void)) return "G6922 anchor fail: Helper signature.";

            MethodInfo sp = typeof(G6922).GetMethod("IsSpawnTimeCall",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (sp == null || sp.ReturnType != typeof(bool))
                return "G6922 anchor fail: IsSpawnTimeCall signature.";

            if (AccessTools.Method(typeof(SustainerManager), SyntheticMember, new Type[0]) != null)
                return "G6922 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(SustainerManager __instance)
        {
            prefixCalls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // #00035: skip ONLY the spawn-time (constructor) Scopes call.
                
                
                
                if (!IsSpawnTimeCall()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                spawnSkips++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6922.ScopesSpawnTimeSkip/" + Gate.Desc(e));
                return true;
            }
        }

        
        
        // "SustainerManager.RegisterSustainer" = registration path (defensive, in case of refactor).
        
        
        // assembly reference needed under /nostdlib+). Anything unexpected => false => passthrough.
        private static bool IsSpawnTimeCall()
        {
            try
            {
                string st = Environment.StackTrace;
                if (string.IsNullOrEmpty(st)) return false;
                if (st.IndexOf("Verse.Sound.Sustainer..ctor", StringComparison.Ordinal) >= 0) return true;
                if (st.IndexOf("SustainerManager.RegisterSustainer", StringComparison.Ordinal) >= 0) return true;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G6922", e);
                return false;
            }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            transpileCalls++;
            try
            {
                MethodInfo mSort = AccessTools.Method(typeof(List<Sustainer>), "Sort",
                                                     new Type[] { typeof(Comparison<Sustainer>) });
                MethodInfo mHelper = AccessTools.Method(typeof(G6922), "SortWithFrameKeyCache",
                                                       new Type[] { typeof(List<Sustainer>),
                                                                    typeof(Comparison<Sustainer>) });
                if (mSort == null || mHelper == null) return body;

                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mSort)) { cnt++; hit = i; }
                if (!IL.One(State, cnt)) return body;

                IL.Redirect(body[hit], mHelper);
                transpileHits++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6922.ScopesSortKeyTranspile/" + Gate.Desc(e));
                return IL.Copy(instructions);
            }
        }

        public static void SortWithFrameKeyCache(List<Sustainer> list, Comparison<Sustainer> orig)
        {
            sortCalls++;
            if (list == null || orig == null) return;
            try
            {
                if (State == null || !Gate.CanUse(State)) { list.Sort(orig); return; }

                int frame;
                try { frame = UnityEngine.Time.frameCount; }
                catch (Exception e) { Probe.ReportException(Slot, "G6922", e); list.Sort(orig); return; }

                lock (KeyLock)
                {
                    origCmp = orig;
                    if (frame != keyFrame)
                    {
                        keyFrame = frame;
                        keyCount = 0;
                        cachedCmp = CachedCompare;
                    }
                    foreach (Sustainer s in list)
                    {
                        if (s == null) continue;
                        Key k;
                        if (!KeyTable.TryGetValue(s, out k))
                        {
                            k = new Key();
                            KeyTable.Add(s, k);
                        }
                        if (k.Frame != frame)
                        {
                            if (keyCount >= MaxKeys)
                            {
                                keyFrame = frame; keyCount = 0;
                            }
                            k.Frame = frame;
                            k.Dist = s.CameraDistanceSquared;
                            keyCount++;
                            keyBuilds++;
                        }
                    }
                }
                list.Sort(cachedCmp);
            }
            catch (Exception e)
            {
                faults++;
                try { list.Sort(orig); } catch (Exception ex) { Probe.ReportException(Slot, "G6922", ex); }
                Gate.Block(State, "G6922.SortWithFrameKeyCache/" + Gate.Desc(e));
            }
        }

        private static int CachedCompare(Sustainer a, Sustainer b)
        {
            Key ka, kb;
            int frame = UnityEngine.Time.frameCount;
            if (a == null || b == null ||
                !KeyTable.TryGetValue(a, out ka) || !KeyTable.TryGetValue(b, out kb) ||
                ka.Frame != frame || kb.Frame != frame)
            {
                if (origCmp != null) return origCmp(a, b);
                return a.CameraDistanceSquared.CompareTo(b.CameraDistanceSquared);
            }
            return ka.Dist.CompareTo(kb.Dist);
        }

        public static void Clear()
        {
            lock (KeyLock) { keyFrame = int.MinValue; keyCount = 0; cachedCmp = null; origCmp = null; }
            transpileCalls = transpileHits = sortCalls = keyBuilds = spawnSkips = faults = prefixCalls = 0;
        }

        public static string Diagnostics()
        {
            return "G6922 frame-sort-key-cache+spawn-time-skip: transpile=" + transpileCalls +
                   ", prefixCall=" + prefixCalls + ", hit=" + transpileHits + ", Sort=" + sortCalls + ", keyBuild=" + keyBuilds +
                   ", spawnSkip=" + spawnSkips + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6922 转译进入=" + transpileCalls + "｜转译命中=" + transpileHits + "｜Sort进入=" + sortCalls + "｜键构建=" + keyBuilds + "｜生成跳过=" + spawnSkips + "｜Prefix总调用=" + prefixCalls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
