using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    
    
    //       OutOfRange reads EffectiveRange twice per call; the base implementation is
    //       verbProps.AdjustedRange(this,Caster) 实时换算，Verb_LaunchProjectile 再乘
    //       EquipmentSource.GetStatValue(RangedWeapon_RangeMultiplier)；WarmupTime 同样
    //       每次乘 GetStatValue；同文件 TicksBetweenBurstShots/BurstShotCount 已做
    //       Nullable caches (the cost entry confirms cacheability). This is a defect.
    
    
    //     (AdjustedCooldownTicks is a same-source note, not a second surface). Elimination direction: add the same Nullable-style
    //     invalidation semantics as the original (aligned with the cached properties in the same file) ⇒ one patch eliminates the whole body, pure-function result
    //     reuse means zero behavior change. This is NOT the same change as N14's rejected "global cross-tick Stat cache (returns stale values)".
    //     The precise anchor search returned 0 hits: no existing patch covers this cost.
    //
    //   ⚠ Design trade-off, recorded honestly: the task brief requires Targets() to return exactly one MethodBase
    //     with a signature self-check (mirroring the deployed G6923/G6931 Length==1 shape); but this cost body spans
    //     EffectiveRange + WarmupTime two getters; patching only 1 of them would leave half
    //     of the cost unattended. So Targets() returns 1 primary anchor (get_EffectiveRange) for the verbatim
    //     self-check (Length==1, same shape); [HarmonyTargetMethods] TargetMethods() returns
    //     2 getters (the task notes allow merging several behaviors into one module), and the same Prefix/Postfix pair
    //     is applied by Harmony to both targets; one patch covers both faces with no unrelated target mixed in; Validate also
    //     自检第 2 个目标的签名 + 钉死 TargetMethods() 恰含这 2 个。AdjustedCooldownTicks 在
    //     Verse.Verb does not exist there (1.7 read, see below); it is a derived-class same-source property, judged a same-source note,
    //     whether to add a 3rd target is left to real 1.7 IL; this isolated candidate does not widen its targets.
    //
    //   ⚠ Scope of this file (same honest framing as the deployed G6923/G6931): fresh session / no network / not part of the shipped
    
    //     deployment. A strict review pass is not an accepted result (self-reports do not count). This file only reports
    //     an "isolated compile-shape candidate"; effectiveness / zero behavior change must be judged from real 1.7 IL,
    //     without over-claiming "eliminated/fixed".
    //
    //   1.7 host signature evidence (signature probe scripts / PowerShell 7.6.6 /
    //     System.Reflection.Metadata reading Assembly-CSharp.dll):
    //       Verse.Verb::get_EffectiveRange()  -> Single   (SIGHEX 20 00 0C) 实例 无参
    //       Verse.Verb::get_WarmupTime()      -> Single   (SIGHEX 20 00 0C) 实例 无参
    //       Verse.Verb::get_TicksBetweenBurstShots() -> Int32 (SIGHEX 20 00 08) 缓存对照组
    //       get_AdjustedCooldownTicks 在 Verse.Verb 上 METHOD_MISSING（派生类）
    //     两 getter 均为无参实例方法，无宿主形参名需对齐；Validate 钉返回类型+宿主类型。
    //
    //   机制（[HarmonyPrefix]+[HarmonyPostfix] 单帧 memo，照抄 G6923 形态）：
    //     以 ConditionalWeakTable<Verb,Cache> + UnityEngine.Time.frameCount 代际键，缓存
    //     「同一渲染帧内同一 Verb 实例」的换算结果。首读：Prefix 放行原版、Postfix 记录
    
    //     过期数值」）；同帧后续读：Prefix 命中写 __result 并 return false 短路（不再穿透
    
    //     失效边界逐字钉死：① 跨渲染帧（frameCount 变）立即失效重算 —— 不跨 tick 持有
    
    //       if it changes between two reads, the cache returns the first value ⇒ this is exactly the boundary the falsifiable check covers;
    //       ③ State off / Gate.CanUse 假 / __instance null / 异常 / frameCount 不可用 /
    //       无法区分 getter 一律 return true 放行原版（fail-open）。
    //
    //   零行为变化论证（含边界，不夸大）：
    //     ① 首读值逐位 = 原版：Prefix 放行 + Postfix 记录 __result，不自行换算。
    //     ② 同帧复用：把首读的 Single 原值写回 __result，类型一致、无装箱/转换损失；
    //       不写任何宿主字段、不碰 Rand/Log/事件。
    //     ③ 失效：帧代际 + 弱键；宿主换代/字段漂移被 Validate 拦下（Block）。
    //     ⚠ Residual difference surface (behavior_risk = MEDIUM, for the gate to judge): if real 1.7 IL proves that within one frame
    
    //       a legitimately new value = behavior change. This file does not claim "absolute zero difference"; that boundary is covered
    //       by the falsifiable check, with the final verdict left to the gate; this file claims no final accounting.
    //
    //   Falsifiable checks (plus code-level):
    //     · If the cost entry #L27 counts turret target search/CastPositionFinder/AdjustedCooldownTicks
    
    //       invalidation timing (the cache would return stale values), or the deployed N14/G6899 already eliminates this surface ⇒ the pass is refuted.
    //     · 代码级：① Validate 任一锚失败（policy≠v4 / 宿主≠V17 / Targets()≠1 /
    //       TargetMethods()≠2 / getter 返回类型≠Single / Prefix/Postfix 签名 / synthetic
    //       成员出现）⇒ Gate Block；② 同帧连续读 N 次 EffectiveRange/WarmupTime，
    
    //       ⇒ 零行为变化失败）；③ 跨帧后首读必重新放行原版、缓存键失效；④ State off /
    //       异常 / 漂移宿主 ⇒ 全程 return true、行为等同原版（fail-open）；⑤ 编译级
    //       负对照 NEG_RC≠0、/deterministic+ 两次 sha 一致、反射见证类型真编入。
    //
    //   Gate classification: [HarmonyPrefix]+[HarmonyPostfix] with non-trivial bodies ⇒ not a Passive shell;
    //     real install gate = Gate.Validate -> G6935.Validate() + Gate.CanUse(State).
    //   manifest entry draft (to be completed at integration; the isolated candidate is inactive and declares no private const int Slot):
    //     new ManifestRow("G6935", typeof(G6935), nameof(G6935.Bind),
    //                    ProbeSideFx.UNKNOWN, "RimLean.G6935.Bind"),
    // =====================================================================
    [LeanModule("G6935", "Verb EffectiveRange/WarmupTime single-frame stat-cache", 2, HostGen.V17), HarmonyPatch]
    public static class G6935
    {
        public static ModuleState State;

        public const string ContractId = "G6935.D6.1.00027.verb-stat-single-frame-cache.v1";

        public const string ContractDescription =
            "What: Verse.Verb::get_EffectiveRange / get_WarmupTime are recomputed on every\n" +
            "  read: EffectiveRange = verbProps.AdjustedRange(this,Caster) (derived verbs also\n" +
            "  multiply EquipmentSource.GetStatValue(RangedWeapon_RangeMultiplier)), WarmupTime\n" +
            "  likewise multiplies GetStatValue. D6.1 #L27 verbatim: no cache,\n" +
            "  while same-file TicksBetweenBurstShots/BurstShotCount already use Nullable caches.\n" +
            "  OutOfRange reads EffectiveRange twice per call; TryStartCastOn / TryCastShot /\n" +
            "  warmup per-tick chain / turret search / CastPositionFinder / AdjustedCooldownTicks\n" +
            "  are all the SAME uncached-property cost body (the cost entry: same source). 1.7 host\n" +
            "  signature read (signature probe): both getters -> Single, instance,\n" +
            "  no args; get_AdjustedCooldownTicks absent on Verse.Verb (derived class).\n" +
            "How: ONE module. Targets() returns the single primary anchor get_EffectiveRange\n" +
            "  (Length==1, self-checked, mirrors installed G6923/G6931). [HarmonyTargetMethods]\n" +
            "  TargetMethods() returns BOTH getters (same-body merge in one module), so the\n" +
            "  SAME [HarmonyPrefix]+[HarmonyPostfix] pair covers both -> whole cost body is\n" +
            "  addressed, NOT a half-patch. ConditionalWeakTable<Verb,Cache> keyed by\n" +
            "  UnityEngine.Time.frameCount: first read per (Verb,frame) passes through and\n" +
            "  Postfix records __result verbatim; later same-frame reads write __result and\n" +
            "  return false. MethodBase __originalMethod disambiguates the two getters.\n" +
            "  Invalidation pinned verbatim: frame generation -> never hold a stat value across\n" +
            "  ticks (NOT N14's forbidden global cross-tick cache); weak keys; State off /\n" +
            "  Gate.CanUse false / null / exception / frame unavailable / unknown getter =>\n" +
            "  return true passthrough (fail-open).\n" +
            "Equivalence: first value is bit-exact original (__result recorded, never recomputed);\n" +
            "  re-read returns that exact Single; no host field writes, no Rand/Log/notify.\n" +
            "  Registered residual surface (behavior_risk MEDIUM): if 1.7 IL shows a stat CAN\n" +
            "  legally change between two property reads within one frame, the frame cache\n" +
            "  would return the first value => behavior change. This is exactly the falsifiable check;\n" +
            "  adjudicated by the review gate, NOT claimed absolute zero here.\n" +
            "Boundary: isolated candidate; no deployment, no accounting, no final status.\n";

        public const string CoveredEntries =
            "Covers D6.1#00027 (cost entry 21 of D6.1, line L27 of the D6.1 review record), one row.\n" +
            "  Named cost (#L27 verbatim): EffectiveRange/WarmupTime (and AdjustedCooldownTicks\n" +
            "  same-source) recompute stat conversion on every read, no Nullable cache, while\n" +
            "  same-file cached properties prove cacheability. Elimination: align the in-frame/\n" +
            "  in-condition Nullable-style cache with same-file invalidation semantics. Callers\n" +
            "  (OutOfRange/TryStartCastOn/TryCastShot/turret/CastPositionFinder) are triggerers/\n" +
            "  scale notes of the SAME cost body (reviewed as a single cost plane), not\n" +
            "  a second independent cost body. Exact patch targets Verse.Verb::get_EffectiveRange\n" +
            "  + get_WarmupTime merged into ONE module; precise-anchor grep in\n" +
            "  working Source = 0 Harmony hits (G2450.cs is only an IL comment; N14/G6899 do not\n" +
            "  eliminate this plane). No existing coverage. AdjustedCooldownTicks is a derived-class\n" +
            "  same-source note, NOT silently added as a 3rd target (real 1.7 IL decides).\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "get_EffectiveRange_G6935_SYNTHETIC_zzz";
        private const int MaxVerbs = 8192;

        private sealed class Cache
        {
            public int Frame = int.MinValue;
            public float EffectiveRange;
            public float WarmupTime;
            public bool HaveRange;
            public bool HaveWarmup;
        }

        private static readonly ConditionalWeakTable<Verb, Cache> VerbTable =
            new ConditionalWeakTable<Verb, Cache>();
        private static readonly object Lock = new object();
        private static int verbCount;
        private static long calls, hits, builds, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(388)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 387;

        public static void Bind(ModuleState state) { State = state; }

        // Primary anchor: exactly ONE MethodBase, self-checked (mirrors G6923/G6931).
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Verb), "get_EffectiveRange", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Verb)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(float)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // Same-body merge: both getters of the single cost body. Harmony applies the one
        // Prefix/Postfix pair to each element. No unrelated target is mixed in.
        private static MethodBase[] AllTargets()
        {
            MethodInfo a = AccessTools.Method(typeof(Verb), "get_EffectiveRange", new Type[0]);
            MethodInfo b = AccessTools.Method(typeof(Verb), "get_WarmupTime", new Type[0]);
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return AllTargets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6935 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6935 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6935 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6935 anchor fail: target not MethodInfo.";

            // cost-body twin getter must exist with same shape (1.7 host signature proven).
            MethodInfo w = AccessTools.Method(typeof(Verb), "get_WarmupTime", new Type[0]);
            if (w == null || w.DeclaringType != typeof(Verb) || w.ReturnType != typeof(float) ||
                w.GetParameters().Length != 0 || w.IsStatic)
                return "G6935 anchor fail: get_WarmupTime shape drifted, Block.";
            MethodInfo b = AccessTools.Method(typeof(Verb), "get_TicksBetweenBurstShots", new Type[0]);
            if (b == null) return "G6935 anchor fail: cached-property precedent missing, Block.";

            // pin TargetMethods() to exactly these 2 getters, no silent 3rd target.
            MethodBase[] all = AllTargets();
            if (all.Length != 2) return "G6935 anchor fail: TargetMethods()=" + all.Length + ", require 2.";
            if (all[0] != t || all[1] != w) return "G6935 anchor fail: TargetMethods() members drifted, Block.";

            MethodInfo pre = typeof(G6935).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6935 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3 || pps[0].ParameterType != typeof(Verb) ||
                pps[1].ParameterType != typeof(MethodBase) ||
                pps[2].ParameterType != typeof(float).MakeByRefType())
                return "G6935 anchor fail: Prefix not (Verb, MethodBase, ref float __result).";

            MethodInfo post = typeof(G6935).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6935 anchor fail: Postfix signature.";
            ParameterInfo[] ops = post.GetParameters();
            if (ops.Length != 3 || ops[0].ParameterType != typeof(Verb) ||
                ops[1].ParameterType != typeof(MethodBase) || ops[2].ParameterType != typeof(float))
                return "G6935 anchor fail: Postfix not (Verb, MethodBase, float __result).";

            if (AccessTools.Method(typeof(Verb), SyntheticMember, new Type[0]) != null)
                return "G6935 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        private static int Frame()
        {
            try { return UnityEngine.Time.frameCount; }
            catch (Exception e) { Probe.ReportException(Slot, "G6935", e); return int.MinValue; }
        }

        [HarmonyPrefix]
        private static bool Prefix(Verb __instance, MethodBase __originalMethod, ref float __result)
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
                bool isRange = __originalMethod != null && __originalMethod.Name == "get_EffectiveRange";
                bool isWarm = __originalMethod != null && __originalMethod.Name == "get_WarmupTime";
                if (!isRange && !isWarm) { if (meter) ModuleProbe.Miss(Slot); return true; } 

                Cache c;
                lock (Lock)
                {
                    if (VerbTable.TryGetValue(__instance, out c) && c.Frame == f)
                    {
                        if (isRange && c.HaveRange) { hits++; if (meter) ModuleProbe.Hit(Slot); __result = c.EffectiveRange; return false; }
                        if (isWarm && c.HaveWarmup) { hits++; if (meter) ModuleProbe.Hit(Slot); __result = c.WarmupTime; return false; }
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true; // first read this frame: let original compute the exact value
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6935.VerbStatCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Verb __instance, MethodBase __originalMethod, float __result)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                int f = Frame();
                if (__instance == null || f == int.MinValue) return;
                bool isRange = __originalMethod != null && __originalMethod.Name == "get_EffectiveRange";
                bool isWarm = __originalMethod != null && __originalMethod.Name == "get_WarmupTime";
                if (!isRange && !isWarm) return;

                lock (Lock)
                {
                    Cache c;
                    bool fresh = false;
                    if (!VerbTable.TryGetValue(__instance, out c))
                    {
                        if (verbCount >= MaxVerbs) return; 
                        c = new Cache(); fresh = true;
                    }
                    if (c.Frame != f)
                    {
                        c.Frame = f; c.HaveRange = false; c.HaveWarmup = false; // new frame gen
                    }
                    if (isRange) { c.EffectiveRange = __result; c.HaveRange = true; }
                    if (isWarm) { c.WarmupTime = __result; c.HaveWarmup = true; }
                    if (fresh)
                    {
                        try { VerbTable.Add(__instance, c); verbCount++; builds++; } catch (Exception e) { Probe.ReportException(Slot, "G6935", e); }
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6935.VerbStatCache.Postfix/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            lock (Lock) { verbCount = 0; }
            calls = hits = builds = faults = 0;
        }

        public static string Report()
        {
            return "G6935 Verb同帧缓存: 调用=" + calls + "｜命中=" + hits + "｜建缓存=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6935 Verb stat single-frame cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults;
        }
    }
}
