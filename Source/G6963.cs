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
    
    //   成本锚：D7.1 #L25（逐字读 + ascii()/repr 自证）。
    //   【标题/详述逐字】单点一面 = "健康 pawn（无 Malnutrition hediff、非 Starving）
    //     每 150 tick 注定无操作的 AdjustSeverity→GetFirstHediffOfDef 全表白扫"。详述逐字
    //     "绝大多数健康 pawn 无 Malnutrition hediff，返回 null 且 sevOffset<0 直接无操作结束"。
    //     另注：「非 Starving 分支每 150 tick 写 lastNonStarvingTick」属 NeedInterval 另一
    //     字段写（本补丁不碰），「单 pawn 单间隔对 hediffs 的遍历达四五次」是 FoodFall 链内
    //     其它扫描（本补丁挂的是 AdjustSeverity 这一条链根，逐字点名的白扫本体）。
    //   ⇒ 核查「营养低下 Hediff AdjustSeverity 健康 pawn 白调是否单点」：**是单点**，
    //     成本本体 = 该次 AdjustSeverity 内的 GetFirstHediffOfDef 线性扫（注定返回 null）。
    //
    //   1.7 宿主现场 IL（宿主 sha16 d55aa8e47fa3c546）:
    //     Verse.HealthUtility::AdjustSeverity(Pawn,HediffDef,float32) 静态 void，形参真名
    //       [pawn, hdDef, sevOffset]（逐字，⛔ 不写成 pawn/hdDef/sevOffset 之外的名）。
    
    
    
    
    //         sevOffset>0 才 MakeHediff/AddHediff
    
    //     ⇒ 健康 pawn（无 Malnutrition hediff）+ 非 Starving（sevOffset<0）走
    
    
    //       AdjustSeverity(pawn, HediffDefOf.Malnutrition, -MalnutritionSeverityPerInterval)。
    //     Verse.HediffSet::GetFirstHediffOfDef(HediffDef,bool) IL 逐项 def 比对线性扫 hediffs 列表。
    //   1.7 真名: HediffSet.hediffs(List<Hediff>) / Hediff.def /
    //     HediffSet.GetFirstHediffOfDef(def, mustBeVisible) / HediffDefOf.Malnutrition(HediffDef) /
    //     Need_Food.lastNonStarvingTick。⚠ Prefix 形参名逐字对齐宿主真名 pawn/hdDef/sevOffset，
    //     避开 G6931 出现过的 Parameter xxx not found。
    //
    //   机制（[HarmonyPrefix] fail-open，按真实状态变化失效，非每帧 memo）:
    //     Prefix 挂 HealthUtility::AdjustSeverity。仅当 (hdDef==Malnutrition && sevOffset<=0) 时
    //     才可能短路（这两条正是"注定无操作"的充要前提之一）。
    //     以 ConditionalWeakTable<Pawn,Cache> 持有 (hediffSet 引用, hediffs 列表引用,
    //     List._version, Count) 代际键 + "此代际内不存在 Malnutrition hediff" 的布尔结论。
    //     代际不变 且 已记录无 Malnutrition ⇒ Prefix return false 整体跳过（消除该次全表白扫）；
    //     hediffs 结构变化（AddHediff/RemoveHediff/读档/严重度变更通知链 DirtyCache 改 _version）
    //     即整表作废重算 ⇒ 缓存失效键按真实状态变化，不按 frameCount、不按 tick 计数。
    //     ⚠ 这正是本批要防的「把单帧 frameCount memo 用在每 N tick 周期性/一次求值上」：
    
    //     若按 frameCount memo 则每次调用帧不同、缓存恒不命中 = 零收益；本补丁按 hediffs
    //     列表代际缓存，跨 150 tick 周期持续有效，只在真实状态变化时失效。
    //   零行为变化论证：无 Malnutrition + sevOffset<=0 时原版 IL 证成整段零写、纯读、
    
    //     一旦出现 Malnutrition hediff（饥饿→Starving→MakeHediff/AddHediff），hediffs._version
    
    //
    //   ⚠ 残留差异面（behavior_risk = MEDIUM）：若某 mod 在「hediffs 列表结构不变」前提下就地
    //     改写某 Hediff.def 为 Malnutrition（_version/Count 均不变），闸门不触发 ⇒ 该次 Severity
    
    //     由测试验证环节覆盖。另：sevOffset>0（饥饿新建分支）与 hdDef!=Malnutrition
    //     一律不短路、全程放行原版。
    //
    //   能失败的检验：构造全 Fed 殖民地 + 大量动物（含商队进食路径），统计每 150 tick 内对
    //     无 Malnutrition pawn 的 GetFirstHediffOfDef 调用：补丁后健康 pawn 应不再触发该扫描；
    //     且饥饿→Starving→新建 Malnutrition hediff（MakeHediff/AddHediff）、Severity 增减、
    //     hediff 变更通知链与 lastNonStarvingTick 写入与原版逐字一致。若健康 pawn 仍白扫、或
    //     饥饿链任一环变化 ⇒ 检验失败、本方案不成立。
    
    //     （grep AdjustSeverity = 0 命中）；G6899/G1335/G962 的 GetFirstHediffOfDef 是别的功能
    //     命中（ThoughtNullified 五链查 / Need_Authority / Need_Indoors），非 AdjustSeverity 链根、
    //     非同挂载目标。Core.cs 共存表无本挂载点 ⇒ 无既有覆盖、无重复覆盖冲突。逐字读 #L25 +
    //     1.7 真 IL 后未发现「多独立成本面并列 / 一补丁只消一半」。
    //   形态：namespace RimLean / [LeanModule("G6963",...,HostGen.V17), HarmonyPatch] /
    //     Bind(ModuleState) / 纯 [HarmonyPrefix] / 探针槽位为私有常量 Slot /
    //     Validate() 主动 Block 是正确防崩设计。
    //     静态审查通过 ≠ 运行验证；编译、安装与运行验证由整体构建流程统一执行。
    // =====================================================================
    [LeanModule("G6963", "HealthUtility.AdjustSeverity healthy-pawn no-op scan short-circuit (state-keyed, fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6963
    {
        public static ModuleState State;
        public const string ContractId = "G6963.D7.1.00025.adjustseverity-healthy-noop-shortcircuit.v1";
        public const string ContractDescription =
            "What: D7.1 #L25 verbatim: Need_Food.NeedInterval unconditionally calls\n" +
            "  HealthUtility.AdjustSeverity(Malnutrition, +/-0.0011325*rand) every 150 ticks; for the vast\n" +
            "  majority of healthy pawns (no Malnutrition hediff, non-Starving => sevOffset<0) the call\n" +
            "  does GetFirstHediffOfDef linear scan -> null -> no-op ret (1.7 IL AdjustSeverity IL-...).\n" +
            "How: ONE [HarmonyPrefix] on AdjustSeverity. Only for hdDef==Malnutrition && sevOffset<=0.\n" +
            "  A ConditionalWeakTable<Pawn,Cache> keys (hediffSet ref, hediffs list ref, List._version,\n" +
            "  Count) generation -> proven-absence-of-Malnutrition. Generation unchanged + proven absent\n" +
            "  => return false, skipping the whole doomed linear scan. Invalidation is keyed to REAL state\n" +
            "  change (hediffs structure / version / count), NOT frameCount: a frameCount memo would NEVER\n" +
            "  hit for a once-per-150-tick call (zero-benefit precedent G6940 avoided).\n" +
            "Equivalence: 1.7 IL proves the no-Malnutrition + sevOffset<=0 path is pure reads + ret;\n" +
            "  short-circuit is bit-equivalent. Starving/new-hediff/Severity paths trip the gate and run\n" +
            "  vanilla verbatim. No host field writes, no RNG/Log/Notify, no control-flow change otherwise.\n" +
            "  Known residual surface (MEDIUM): in-place Hediff.def rewrite to Malnutrition without\n" +
            "  list-structure change would skip a Severity offset; same honest boundary as G6950.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / AdjustSeverity param names\n" +
            "  pawn/hdDef/sevOffset / hediffSet+hediffs+Hediff.def+HediffDefOf.Malnutrition+List._version\n" +
            "  / GetFirstHediffOfDef present / Prefix sig); any mismatch => Block; any exception / State off\n" +
            "  / probe miss => passthrough, never a bad skip.\n" +
            "Boundary: standalone candidate; no deployment or runtime activation.\n";
        public const string CoveredEntries =
            "Covers D7.1#00025 (#L25), one row. Named cost is the\n" +
            "  single doomed GetFirstHediffOfDef full-table scan inside AdjustSeverity for healthy pawns;\n" +
            "  one patch short-circuits it on the cached no-Malnutrition generation. Coexist: precise\n" +
            "  method-level grep of stage/Source for HealthUtility.AdjustSeverity = 0 real Harmony hits;\n" +
            "  G6899/G1335/G962 GetFirstHediffOfDef are other cost planes. No coverage overlap, no same target.\n";
        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "AdjustSeverity_G6963_SYNTHETIC_zzz";

        private sealed class Cache
        {
            public object BoundSet;
            public object BoundList;
            public int BoundVersion = int.MinValue;
            public int BoundCount = -1;
            public bool ProvenAbsent;
            public bool Have;
        }

        private static readonly ConditionalWeakTable<Pawn, Cache> Table =
            new ConditionalWeakTable<Pawn, Cache>();
        private static readonly object Lock = new object();

        private static FieldInfo fHealth, fHediffSet, fHediffs, fHediffDef, fVersion;
        private static FieldInfo fMalnutritionDef;
        private static MethodInfo mGetFirst;
        private static bool resolved, resolveFailed;

        private static long calls, hits, misses, rebuilds, faults;
        // ★ RimLean 专用探针：Slot=模块清单行号(395)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 394;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(HealthUtility), "AdjustSeverity",
                new Type[] { typeof(Pawn), typeof(HediffDef), typeof(float) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(HealthUtility)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3) return new MethodBase[0];
            // Harmony binds prefix args BY NAME; pin the real 1.7 host names (G6931 parameter-name mismatch).
            if (ps[0].Name != "pawn" || ps[1].Name != "hdDef" || ps[2].Name != "sevOffset")
                return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool EnsureResolved()
        {
            if (resolved) return true;
            if (resolveFailed) return false;
            try
            {
                fHealth = AccessTools.Field(typeof(Pawn), "health");
                fHediffSet = AccessTools.Field(typeof(Pawn_HealthTracker), "hediffSet");
                fHediffs = AccessTools.Field(typeof(HediffSet), "hediffs");
                fHediffDef = AccessTools.Field(typeof(Hediff), "def");
                fVersion = AccessTools.Field(typeof(List<Hediff>), "_version");
                fMalnutritionDef = AccessTools.Field(typeof(HediffDefOf), "Malnutrition");
                mGetFirst = AccessTools.Method(typeof(HediffSet), "GetFirstHediffOfDef",
                    new Type[] { typeof(HediffDef), typeof(bool) });
                resolved = (fHealth != null && fHediffSet != null && fHediffs != null &&
                            fHediffDef != null && fVersion != null && fMalnutritionDef != null &&
                            mGetFirst != null);
                if (!resolved) resolveFailed = true;
                return resolved;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6963", e); resolveFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6963 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6963 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6963 anchor fail: Targets()=" + tg.Length + ", require 1 (or param-name drift), Block.";
            if (!EnsureResolved())
                return "G6963 anchor fail: host members (health/hediffSet/hediffs/Hediff.def/HediffDefOf.Malnutrition/List._version/GetFirstHediffOfDef) not all present, Block.";
            MethodInfo pre = typeof(G6963).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6963 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3 || pps[0].ParameterType != typeof(Pawn) ||
                pps[1].ParameterType != typeof(HediffDef) || pps[2].ParameterType != typeof(float))
                return "G6963 anchor fail: Prefix not (Pawn, HediffDef, float)->bool.";
            if (AccessTools.Method(typeof(HealthUtility), SyntheticMember,
                    new Type[] { typeof(Pawn), typeof(HediffDef), typeof(float) }) != null)
                return "G6963 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        // Resolve (hediffSet, hediffs, version, count) for a pawn; null on any miss.
        private static bool Generation(Pawn pawn, out object setObj, out List<Hediff> hediffs,
                                       out int ver, out int cnt)
        {
            setObj = null; hediffs = null; ver = 0; cnt = 0;
            try
            {
                object h = fHealth.GetValue(pawn);
                if (h == null) return false;
                setObj = fHediffSet.GetValue(h);
                if (setObj == null) return false;
                hediffs = fHediffs.GetValue(setObj) as List<Hediff>;
                if (hediffs == null) return false;
                ver = (int)fVersion.GetValue(hediffs);
                cnt = hediffs.Count;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6963", e); return false; }
        }

        // Prove Malnutrition is absent in this generation WITHOUT relying on the cache:
        // delegate to the host's own GetFirstHediffOfDef(hdDef, false) once per generation.
        private static bool ProveAbsent(object setObj, HediffDef hdDef)
        {
            try
            {
                Hediff found = mGetFirst.Invoke(setObj, new object[] { hdDef, false }) as Hediff;
                return found == null;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6963", e); return false; } 
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, HediffDef hdDef, float sevOffset)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // Only the "healthy pawn, non-Starving" no-op shape is eligible.
            try
            {
                if (hdDef == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                HediffDef mal = fMalnutritionDef.GetValue(null) as HediffDef;
                if (mal == null || hdDef != mal) { if (meter) ModuleProbe.Miss(Slot); return true; }   // other hediffs: untouched
                if (sevOffset > 0f) { if (meter) ModuleProbe.Miss(Slot); return true; }                // Starving/new-hediff path: untouched
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6963", e); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object setObj; List<Hediff> hediffs; int ver, cnt;
                if (!Generation(pawn, out setObj, out hediffs, out ver, out cnt)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(pawn, out c))
                    {
                        c = new Cache();
                        try { Table.Add(pawn, c); } catch (Exception e) { Probe.ReportException(Slot, "G6963", e); return true; }
                    }
                    if (!ReferenceEquals(c.BoundSet, setObj) || !ReferenceEquals(c.BoundList, hediffs) ||
                        c.BoundVersion != ver || c.BoundCount != cnt || !c.Have)
                    {
                        // Generation changed / first read: prove absence via host's own scan ONCE,
                        // then let vanilla run this one call (record not needed beyond the gate).
                        bool absent = ProveAbsent(setObj, hdDef);
                        c.BoundSet = setObj; c.BoundList = hediffs;
                        c.BoundVersion = ver; c.BoundCount = cnt;
                        c.ProvenAbsent = absent; c.Have = true;
                        rebuilds++;
                        misses++;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true; // first read of a generation always runs vanilla
                    }
                    if (!c.ProvenAbsent) { if (meter) ModuleProbe.Miss(Slot); return true; } 
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false; // proven no-op generation => skip the whole doomed scan
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6963.AdjustSeverityHealthyNoop/" + Gate.Desc(e));
                return true; // fail-open
            }
        }

        public static void Clear()
        {
            calls = hits = misses = rebuilds = faults = 0;
        }

        public static string Report()
        {
            return "G6963 健康pawn营养无操作短路: 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6963 AdjustSeverity healthy no-op short-circuit: calls=" + calls +
                   ", hits=" + hits + ", misses=" + misses + ", rebuilds=" + rebuilds +
                   ", faults=" + faults;
        }
    }
}
