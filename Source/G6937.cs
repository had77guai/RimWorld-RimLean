using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    
    //     「DangerMusicMode 无缓存的多点重复求值、单帧可十余次全地图循环｜【详述】
    //       DangerMusicMode getter 每次调用都遍历 Find.Maps 全部地图查
    //       dangerWatcher.DangerRating；MusicUpdate 每帧调 1-2 次……CheckTransitions 里
    //       每个 MusicTransition 基类判定各调至多 2 次，MusicSequenceWorker.ShouldTransition
    //       /ShouldEnd 亦各自调用，AppropriateNow 每首候选歌再调一次。虽然底层
    //       DangerRating 有 101 tick 结果缓存，但 getter 侧的地图循环、枚举比较在单帧内
    //       重复执行多次……属可一次性缓存布尔值的重复计算……」
    //     Type: issue (several cost entries) /
    
    //       成本面 = 「DangerMusicMode getter 侧同一布尔结果在单帧内被多点重复求值的
    //       Find.Maps full-map walk + enum compare, no single-frame memoization; the underlying DangerRating already has its own 101-tick cache.
    
    //
    //   ⚠ Scope of this file (same honest framing as the deployed G6923/G6931): fresh session / no network / not part of the shipped
    
    //     deployment. A strict review pass is not an accepted result (self-reports do not count). This file only reports
    //     an "isolated compile-shape candidate"; effectiveness / zero behavior change must be judged from real 1.7 IL.
    //
    //   1.7 host signature evidence （signature probe scripts / PowerShell 7.6.6 /
    //     System.Reflection.Metadata reading Assembly-CSharp.dll）：
    //       RimWorld.MusicManagerPlay::get_DangerMusicMode() -> Boolean (SIGHEX 20 00 02)
    //       实例、无参 getter；RimWorld.MusicManagerPlay::MusicUpdate() 存在。
    //     Full-Source precise anchor get_DangerMusicMode / DangerMusicMode Harmony hooks = 0 hits
    //       （G2381.cs:39/108 仅在注释提及 MusicManagerPlay::MusicUpdate 是 ForcePause
    //       count source, not this hook; M09.cs anchors on Verse.Sound/MusicManagerPlay's
    //       PlaySong/UpdateMusicFadeout/MusicUpdate 形态分解记录、非 getter）。
    //     Consistent with the earlier review: no shared hook with G2381/M09; Core.cs CoexistExemptions 0 hits for this target.
    //
    //   机制（[HarmonyPrefix] 单帧布尔记忆，照抄 G6923 形态）：
    //     在 RimWorld.MusicManagerPlay::get_DangerMusicMode() 上挂前缀，以
    //       UnityEngine.Time.frameCount 代际键缓存「同一渲染帧内」首读的布尔结果。
    //     首读：放行原版并用 [HarmonyPostfix] 记录 __result（故首读值 100% = 原版
    //       全图遍历结果，绝不自行重算 DangerRating）；同帧后续读：前缀命中写 __result
    //       并 return false 短路（不再做 Find.Maps 全图遍历+枚举比较）。
    //     ⚠ Why the bottom layer is untouched: the review note says verbatim "the underlying DangerRating already has a 101-tick result cache",
    //       故只缓存 getter 侧的布尔结果即可零行为变化；本件不写 DangerRating /
    //       attackTargetsCache / combatPower / audioSource.time 任何宿主字段。
    //     失效边界逐字钉死：① 跨渲染帧（frameCount 变）立即失效重算 —— 单帧记忆，
    //       never hold a bool across frames/ticks (avoids "cross-tick staleness -> tension judgment lag");
    //       ② State off / Gate.CanUse 假 / __instance null / 异常 / frameCount 不可用
    //       一律 return true 放行原版（fail-open）。
    //
    //   零行为变化论证（含边界，不夸大）：
    //     ① 首读值逐位 = 原版：Prefix 放行 + Postfix 记录 __result，不自行遍历。
    //     ② 同帧复用：把首读的 bool 原值写回 __result，类型一致、无装箱/转换损失；
    //       不写任何宿主字段、不碰 Rand/Log/事件。
    //     ③ 底层不变：DangerRating 的 101 tick 缓存、attackTargetsCache、combatPower、
    //       audioSource.time 链全部原样；本件只在 getter 侧做「同帧重复读」的短路。
    //     ⚠ Residual difference surface (behavior_risk = LOW, for the gate to judge): if real 1.7 IL proves
    //       DangerMusicMode 的布尔结果在单帧内可能合法变化（如同帧中间切换地图导致
    //       a map switch，the memo returns the first value = behavior change. The 101-tick cache and
    //       "unchanged within a frame" are the stated premise; that boundary is covered by the falsifiable check, and the
    //       final verdict is left to the gate. This file claims no "absolute zero difference" and no final accounting.
    //
    //   Falsifiable checks (plus code-level):
    //     · After the patch, the per-frame Find.Maps walk count for the DangerMusicMode getter must
    //       降为 1（若仍十余次 ⇒ 成本面未整体消除）；若单帧缓存跨 tick 未失效导致紧张度
    //       判定滞后、或施工须同时改底层 DangerRating/attackTargetsCache/combatPower 与
    //       audioSource.time 链才能消掉成本，则行为对照失败或「不止一个面」被坐实
    //       ⇒ this pass should be refuted.
    //     · 代码级：① Validate 任一锚失败（policy≠v4 / 宿主≠V17 / Targets()≠1 /
    //       getter 返回类型≠bool / Prefix/Postfix 签名 / synthetic 成员出现）⇒ Gate Block；
    //       ② 同帧连续读 N 次 DangerMusicMode，hits=N-1 且每次 __result 与原版首读
    //       逐位相同、Find.Maps 遍历次数=1；③ 跨帧后首读必重新放行原版、键失效；
    //       ④ State off / 异常 / 漂移宿主 ⇒ 全程 return true、行为等同原版（fail-open）；
    //       ⑤ 编译级负对照 NEG_RC≠0、/deterministic+ 两次 sha 一致、反射见证类型真编入。
    //
    //   Gate classification: [HarmonyPrefix]+[HarmonyPostfix] with non-trivial bodies ⇒ not a Passive shell;
    //     real install gate = Gate.Validate -> G6937.Validate() + Gate.CanUse(State).
    //   manifest entry draft (to be completed at integration; the isolated candidate is inactive and declares no private const int Slot):
    //     new ManifestRow("G6937", typeof(G6937), nameof(G6937.Bind),
    //                    ProbeSideFx.UNKNOWN, "RimLean.G6937.Bind"),
    // =====================================================================
    [LeanModule("G6937", "MusicManagerPlay DangerMusicMode single-frame boolean memo", 2, HostGen.V17), HarmonyPatch]
    public static class G6937
    {
        public static ModuleState State;

        public const string ContractId = "G6937.D10.2.00016.dangermusicmode-single-frame-memo.v1";

        public const string ContractDescription =
            "What: RimWorld.MusicManagerPlay::get_DangerMusicMode walks Find.Maps and each\n" +
            "  map's dangerWatcher.DangerRating on EVERY call. D10.2 #L16 \n" +
            "  verbatim: MusicUpdate calls it 1-2x/frame, CheckTransitions up to 2x per\n" +
            "  MusicTransition, ShouldTransition/ShouldEnd each again, AppropriateNow once\n" +
            "  per candidate song => a dozen+ full-map walks on the SAME boolean within one\n" +
            "  frame, with no memoization. The underlying DangerRating already has a 101-tick\n" +
            "  result cache, so memoizing the boolean itself changes no bottom-layer value.\n" +
            "  1.7 host signature read (signature probe): get_DangerMusicMode -> Boolean,\n" +
            "  instance, no args; MusicUpdate exists; precise-anchor Harmony hits in the working Source\n" +
            "  = 0 (no G2381/M09 hook on the same target; Core.cs CoexistExemptions 0 hit).\n" +
            "How: ONE [HarmonyPrefix]+[HarmonyPostfix] on the getter, keyed by\n" +
            "  UnityEngine.Time.frameCount. First read per frame passes through and Postfix\n" +
            "  records __result verbatim; later same-frame reads write __result and return\n" +
            "  false (short-circuit the Find.Maps walk). Invalidation pinned verbatim: frame\n" +
            "  generation -> single-frame memo, NEVER held across tick/frame (avoids the earlier review's\n" +
            "  'cross-tick staleness -> tension judgment lag' failure); State off /\n" +
            "  Gate.CanUse false / null / exception / frame unavailable => return true\n" +
            "  passthrough. Does NOT touch DangerRating / attackTargetsCache / combatPower /\n" +
            "  audioSource.time (the cost entry: bottom layer unchanged).\n" +
            "Equivalence: first value is bit-exact original (__result recorded, never\n" +
            "  recomputed); re-read returns that exact bool; no host field writes, no\n" +
            "  Rand/Log/notify. Registered residual surface (behavior_risk LOW): if 1.7 IL\n" +
            "  shows the boolean can legally change within one frame (e.g. mid-frame map\n" +
            "  switch), the frame memo returns the first value. Exactly the falsifiable\n" +
            "  check; adjudicated by the review gate, NOT claimed absolute zero.\n" +
            "Boundary: isolated candidate; no deployment, no accounting, no final status.\n";

        public const string CoveredEntries =
            "Covers D10.2#00016 (cost entry 3 of D10.2, line L16 of the D10.2 review record), one row.\n" +
            "  Named cost (#L16 + per the earlier review): DangerMusicMode getter side, the SAME\n" +
            "  boolean re-evaluated at multiple points within one frame, each doing a\n" +
            "  Find.Maps full-map walk + enum compare, no single-frame memoization. Underlying\n" +
            "  DangerRating has a 101-tick result cache => caching the boolean is zero behavior\n" +
            "  change. Elimination direction = single-frame memoization on the getter (or the\n" +
            "  caller group). Exact patch target RimWorld.MusicManagerPlay::get_DangerMusicMode;\n" +
            "  precise-anchor grep in the working Source = 0 Harmony hits; G2381/M09 no shared hook;\n" +
            "  Core.cs CoexistExemptions 0 hit. No existing coverage, no transfer needed.\n";

        public const string BehaviorRisk = "LOW";

        private const string SyntheticMember = "get_DangerMusicMode_G6937_SYNTHETIC_zzz";

        private sealed class Memo
        {
            public int Frame = int.MinValue;
            public bool Value;
            public bool Have;
        }

        private static readonly object Lock = new object();
        private static Memo slot = new Memo();
        private static long calls, hits, builds, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(389)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 388;

        public static void Bind(ModuleState state) { State = state; }

        // Exactly ONE MethodBase, self-checked (mirrors installed G6923/G6931).
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(MusicManagerPlay), "get_DangerMusicMode", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(MusicManagerPlay)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6937 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6937 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6937 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6937 anchor fail: target not MethodInfo.";

            
            MethodInfo upd = AccessTools.Method(typeof(MusicManagerPlay), "MusicUpdate", new Type[0]);
            if (upd == null) return "G6937 anchor fail: MusicUpdate missing, Block.";

            MethodInfo pre = typeof(G6937).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6937 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(MusicManagerPlay) ||
                pps[1].ParameterType != typeof(bool).MakeByRefType())
                return "G6937 anchor fail: Prefix not (MusicManagerPlay, ref bool __result).";

            MethodInfo post = typeof(G6937).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6937 anchor fail: Postfix signature.";
            ParameterInfo[] ops = post.GetParameters();
            if (ops.Length != 2 || ops[0].ParameterType != typeof(MusicManagerPlay) ||
                ops[1].ParameterType != typeof(bool))
                return "G6937 anchor fail: Postfix not (MusicManagerPlay, bool __result).";

            if (AccessTools.Method(typeof(MusicManagerPlay), SyntheticMember, new Type[0]) != null)
                return "G6937 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        private static int Frame()
        {
            try { return UnityEngine.Time.frameCount; }
            catch (Exception e) { Probe.ReportException(Slot, "G6937", e); return int.MinValue; }
        }

        [HarmonyPrefix]
        private static bool Prefix(MusicManagerPlay __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                int f = Frame();
                if (__instance == null || f == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                lock (Lock)
                {
                    if (slot.Frame == f && slot.Have)
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = slot.Value;
                        return false; // same-frame repeat: skip the Find.Maps walk
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true; // first read this frame: let original compute the exact bool
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6937.DangerMusicModeMemo/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(MusicManagerPlay __instance, bool __result)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                int f = Frame();
                if (__instance == null || f == int.MinValue) return;
                lock (Lock)
                {
                    if (slot.Frame != f) { slot.Frame = f; slot.Have = false; } // new frame gen
                    slot.Value = __result;
                    slot.Have = true;
                    builds++;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6937.DangerMusicModeMemo.Postfix/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            lock (Lock) { slot = new Memo(); }
            calls = hits = builds = faults = 0;
        }

        public static string Report()
        {
            return "G6937 DangerMusicMode同帧记忆: 调用=" + calls + "｜命中=" + hits + "｜建缓存=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6937 DangerMusicMode single-frame memo: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults;
        }
    }
}
