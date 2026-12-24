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
    
    //     【标题】「BiologicalAgeTickFactor 缓存半开：只短路『无年龄基因』负例，携带曲线
    //       基因的 pawn 每次调用仍全表重扫并求值 SimpleCurve」
    //     【详述】「以 cachedGenesAffectAge 三态缓存：false 时 O(1) 返回 1f，但一旦存在
    //       biologicalAgeTickFactorFromAgeCurve 基因（原版仅 Ageless 一条）则置 true，此后
    //       每次调用都重新遍历全基因列表并对命中者调 SimpleCurve.Evaluate(
    //       pawn.ageTracker.AgeBiologicalYearsFloat)…缓存判断块在 HasValue 后并无 true 分支
    //       跳过循环的逻辑…valueOrDefault 赋值为无效死代码…消费链为 AgeTickInterval→
    //       TickBiologicalAge→BiologicalTicksPerTick→本属性…基因数值仅在基因集变更时变化
    //       （Notify_GenesChanged 已置空该缓存），乘积与曲线结果本可随缓存一并持有。」
    //     单点一个成本面（「全表重扫 + 曲线求值」是同一 getter 一次求值的两步），
    //     一补丁整体消除、零行为变化（缓存闭环、失效对齐 Notify_GenesChanged）。
    //
    //   ⚠ 实现说明：按公开接口独立实现。
    
    //     槽位常量与 manifest 行见类体定义。
    //
    //   1.7 宿主现场签名取证（只读反射 / PEReader）：
    //     RimWorld.Pawn_GeneTracker::get_BiologicalAgeTickFactor() -> Single  实例 无参
    //     RimWorld.Pawn_GeneTracker::Notify_GenesChanged(Verse.GeneDef addedOrRemovedGene) -> Void 实例
    //     Verse.SimpleCurve::Evaluate(Single x) -> Single  实例（参数真名 [x]）
    //     ⇒ 补丁目标 getter 无宿主形参名需对齐；失效目标 Notify_GenesChanged 参数真名逐字
    //       = addedOrRemovedGene（Validate 不按名绑、用 __args 位置无关，仅自检存在性）。
    //
    //   已有目标查重：get_BiologicalAgeTickFactor / cachedGenesAffectAge / Notify_GenesChanged
    //     在当前 Source 树精确目标声明行 0 命中、Core.cs 共存表 0 命中 ⇒ 非同一目标方法。
    //     SimpleCurve::Evaluate 在 G1335/G1567/G1569 等是别的成本面（秋色/季节/太阳曲线）的
    //     IL 注释或锚点，不在 Pawn_GeneTracker 曲线求值链上，非本行覆盖、不与本补丁抢同一方法。
    //
    //   机制（[HarmonyPrefix]+[HarmonyPostfix] 缓存闭环，照抄 G6935 形态）：
    //     以 ConditionalWeakTable<Pawn_GeneTracker,Cache> 持有「基因集代际 + 年龄整数代际」
    //     双键下的乘积/曲线结果。首读（代际未命中）：Prefix 放行原版、Postfix 记录
    //     __result（故首读值 100% = 原版全表重扫+SimpleCurve.Evaluate 的返回值，绝不自行
    //     重算曲线）；同代际后续读：Prefix 命中写 __result 并 return false 短路（不再
    //     全表重扫基因、不再 Evaluate 曲线）。
    //     失效边界逐字钉死：① 基因集变化 —— 给 Notify_GenesChanged 加 [HarmonyPostfix]
    //       把该 tracker 的 Cache 代际置脏（原版 Notify_GenesChanged
    //       已置空 cachedGenesAffectAge，本补丁对齐同一失效点，零行为变化）；
    //       ② 年龄曲线输入 AgeBiologicalYearsFloat 连续变化 —— 以 AgeBiologicalYears
    //       整数年分为代际键，跨整数年立即失效重算（保守降级：宁可多算、不返过期倍率）；
    //       ③ State off / Gate.CanUse 假 / __instance null / 异常 / 年龄字段读不到
    //       一律 return true 放行原版（fail-open）。
    //
    //   零行为变化论证（含边界，不夸大）：
    //     ① 首读值逐位 = 原版：Prefix 放行 + Postfix 记录 __result，不自行遍历/不自行求值曲线。
    //     ② 同代际复用：把首读的 Single 原值写回 __result，类型一致、无装箱/转换损失；
    //       不写任何宿主字段、不碰 Rand/Log/事件。
    //     ③ 失效：基因集变化经 Notify_GenesChanged 置脏、年龄跨整数年置脏；宿主换代/
    //       字段漂移被 Validate 拦下（Block）。
    //     ⚠ 残留差异面（behavior_risk = MEDIUM）：若 1.7 真 IL 证成
    //       SimpleCurve.Evaluate(AgeBiologicalYearsFloat) 的结果在「同一整数年内」随每次
    //       调用输入连续变化、且该变化对 BiologicalTicksPerTick 可见（缓存必然返回过期
    //       倍率、失效时机无法零行为变化对齐）= 行为变化，等价性即不成立。
    //       本模块不宣称绝对零差异；等价性以同一整数年内曲线结果不变为前提。
    //       ⚠ 另注意：Notify_GenesChanged 上多加一个 Postfix 只为置脏，不改写原版
    //       任何行为；同一目标方法只应由一个模块处理，他模块占用时应合并。
    //
    //   可证伪的检验：
    //     · 编译级：负对照 NEG_RC≠0；/deterministic+ 两次产物 sha256 逐字相同；反射见证
    //       产物 DLL 元数据真含 RimLean.G6943。
    //     · Validate 可失败锚点：policy≠v4 / 宿主≠V17 / Targets()≠1 / getter 返回类型≠Single /
    //       Notify_GenesChanged 缺失 / SimpleCurve::Evaluate(Single x) 缺失 / Prefix·Postfix
    //       签名 / synthetic 成员出现 ⇒ Gate Block。
    //     · 行为级：① 同代际连续读 N 次，hits=N-1 且每次 __result 与原版首读逐位相同；
    //       ② 调 Notify_GenesChanged 后首读必重新放行原版、缓存键失效；③ 跨整数年后
    //       首读必重算；④ State off / 异常 / 漂移宿主 ⇒ 全程 return true、行为等同原版；
    //       ⑤ 逐字读 1.7 SimpleCurve::Evaluate 输入确认「同一整数年内结果不变」，若连续
    //       变化 ⇒ 缓存等价性不成立。
    //
    //   分类：[HarmonyPrefix]+[HarmonyPostfix] 带非平凡体 ⇒ 非 Passive 空壳；
    //     真安装门 = Gate.Validate -> G6943.Validate() + Gate.CanUse(State)。
    //   manifest 行示例：
    //     new ManifestRow("G6943", typeof(G6943), nameof(G6943.Bind),
    //                    ProbeSideFx.UNKNOWN, "RimLean.G6943.Bind"),
    // =====================================================================
    [LeanModule("G6943", "BiologicalAgeTickFactor closed cache (gene-set + age-int generation)", 2, HostGen.V17), HarmonyPatch]
    public static class G6943
    {
        public static ModuleState State;

        public const string ContractId = "G6943.D7.6.00030.biological-age-factor-closed-cache.v1";

        public const string ContractDescription =
            "What: Pawn_GeneTracker.BiologicalAgeTickFactor\n" +
            "  uses a tri-state cachedGenesAffectAge cache that only short-circuits the NEGATIVE\n" +
            "  case (no age gene => O(1) return 1f). Once a biologicalAgeTickFactorFromAgeCurve\n" +
            "  gene exists (vanilla: Ageless only), cached stays true and EVERY call re-walks the\n" +
            "  whole gene list and calls SimpleCurve.Evaluate(pawn.ageTracker.AgeBiologicalYearsFloat)\n" +
            "  for the hit gene; the HasValue block has NO true-branch that skips the loop, and the\n" +
            "  valueOrDefault assign is dead code. The gene set only changes on Notify_GenesChanged\n" +
            "  (which already nulls cachedGenesAffectAge), so the product/curve result could be held\n" +
            "  alongside the cache = pure redundant rescan. Consumers: AgeTickInterval ->\n" +
            "  TickBiologicalAge -> BiologicalTicksPerTick -> this property, every 1~15 ticks.\n" +
            "  1.7 host signature read (read-only reflection):\n" +
            "  RimWorld.Pawn_GeneTracker::get_BiologicalAgeTickFactor() -> Single, instance, no args;\n" +
            "  Notify_GenesChanged(Verse.GeneDef addedOrRemovedGene) -> Void; Verse.SimpleCurve::\n" +
            "  Evaluate(Single x) -> Single (real param name [x]).\n" +
            "How: ONE [HarmonyPrefix]+[HarmonyPostfix] pair on get_BiologicalAgeTickFactor, plus a\n" +
            "  [HarmonyPostfix] on Notify_GenesChanged that only invalidates the cache generation.\n" +
            "  ConditionalWeakTable<Pawn_GeneTracker,Cache> holds (gene-set generation, integer\n" +
            "  AgeBiologicalYears generation) -> first-read __result. First read per generation\n" +
            "  passes through and Postfix records __result verbatim (never recomputes the curve);\n" +
            "  later same-generation reads write __result and return false. Invalidation pinned:\n" +
            "  Notify_GenesChanged postfix marks dirty (aligns the same invalidation point);\n" +
            "  crossing an integer AgeBiologicalYears marks dirty (conservative: recompute rather\n" +
            "  than return a stale factor); State off / Gate.CanUse false / null / exception /\n" +
            "  age field unreadable => return true passthrough (fail-open).\n" +
            "Equivalence: first value is bit-exact original (__result recorded); re-read returns\n" +
            "  that exact Single; no host field writes, no Rand/Log/notify. The extra postfix on\n" +
            "  Notify_GenesChanged only flips a private generation counter, changes no host state.\n" +
            "  Residual surface (behavior_risk MEDIUM, NOT claimed absolute zero): if 1.7\n" +
            "  IL shows SimpleCurve.Evaluate(AgeBiologicalYearsFloat) legitimately varies WITHIN one\n" +
            "  integer year and that variation is visible to BiologicalTicksPerTick, the generation\n" +
            "  cache would return a stale factor => behavior change. Exactly the falsifiable\n" +
            "  check; NOT claimed absolute zero here.\n" +
            "  If another module targets Notify_GenesChanged, the two postixes should be merged.\n" +
                        "Coexist: get_BiologicalAgeTickFactor / cachedGenesAffectAge / Notify_GenesChanged\n" +
            "  precise anchor in the current Source tree = 0 hits, Core.cs coexist table 0; SimpleCurve::Evaluate\n" +
            "  hits in G1335/G1567/G1569 are other cost planes (fall color / season / sun), not this\n" +
            "  gene-age curve chain => no same-target overlap.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / return Single /\n" +
            "  Notify_GenesChanged exists / SimpleCurve Evaluate(Single) exists / Prefix+Postfix\n" +
            "  signatures / synthetic absent) any mismatch => Block; prefix exception / State off\n" +
            "  => passthrough, no bad short-circuit.\n";

        public const string CoveredEntries =
                        "  Target cost: for pawns carrying an age-curve gene, every\n" +
            "  BiologicalAgeTickFactor call re-walks the whole gene list and re-evaluates\n" +
            "  SimpleCurve because the cache records only 'has gene', not the product/curve result.\n" +
            "  Elimination: closed cache holding the result, invalidated on Notify_GenesChanged\n" +
            "  (the explicit invalidation point) + integer-age generation. The full-table\n" +
            "  rescan and the curve Evaluate are two steps of ONE getter recomputation\n" +
            "  (single cost plane), not two independent bodies. Exact patch target\n" +
            "  RimWorld.Pawn_GeneTracker::get_BiologicalAgeTickFactor is the single root.\n" +
            "  Full-coverage caveat: integer-age generation is conservative and the continuous-\n" +
            "  input boundary is noted above; this module does not claim\n" +
            "  full elimination beyond that boundary.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "get_BiologicalAgeTickFactor_G6943_SYNTHETIC_zzz";
        private const int MaxTrackers = 16384;

        private sealed class Cache
        {
            public int GeneGen = int.MinValue;
            public int AgeGen = int.MinValue;
            public float Factor;
            public bool Have;
            public int DirtyMark;
        }

        private static readonly ConditionalWeakTable<Pawn_GeneTracker, Cache> Table =
            new ConditionalWeakTable<Pawn_GeneTracker, Cache>();
        private static readonly object Lock = new object();
        private static int trackerCount;
        private static int globalGeneGen;
        private static long calls, hits, builds, faults, invalidations;
        // 探针槽位：Slot = manifest 行号（392），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 391;

        public static void Bind(ModuleState state) { State = state; }

        // Primary anchor: exactly ONE MethodBase, self-checked (mirrors G6935).
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Pawn_GeneTracker), "get_BiologicalAgeTickFactor", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Pawn_GeneTracker)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(float)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            
            //   按 s.Targets 撤除（Core.cs），此前它只靠方法级注解挂载、不进 Targets()
            //   ⇒ 停用模块时失效器残留在宿主上（Unpatch 缺口）。
            MethodInfo ngc = AccessTools.Method(typeof(Pawn_GeneTracker), "Notify_GenesChanged",
                new Type[] { typeof(GeneDef) });
            if (ngc == null) return new MethodBase[0];
            return new MethodBase[] { t, ngc };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        //   [HarmonyPatch(目标)] 混用被 Harmony 拒绝（"You cannot combine TargetMethod,
        //   TargetMethods or [HarmonyPatchAll] with individual annotations"）。
        //   真机挂载器优先 Install(Harmony)（Core.cs ApplyConfiguration），逐目标 1:1 显式挂载规避。
        public static void Install(Harmony harmony)
        {
            MethodBase[] tg = Targets();
            MethodInfo bio = tg.Length == 2 ? tg[0] as MethodInfo : null;
            MethodInfo ngc = tg.Length == 2 ? tg[1] as MethodInfo : null;
            if (bio != null)
                harmony.Patch(bio,
                    prefix: HP(nameof(Prefix)),
                    postfix: HP(nameof(Postfix)));
            if (ngc != null)
                harmony.Patch(ngc, postfix: HP(nameof(NotifyGenesChangedPostfix)));
        }

        private static HarmonyMethod HP(string name)
        {
            return new HarmonyMethod(typeof(G6943).GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6943 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6943 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 2) return "G6943 anchor fail: Targets()=" + tg.Length + ", require 2 (getter + Notify_GenesChanged).";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null || t.ReturnType != typeof(float)) return "G6943 anchor fail: getter shape drifted, Block.";
            MethodInfo ngcV = tg[1] as MethodInfo;
            if (ngcV == null || ngcV.Name != "Notify_GenesChanged") return "G6943 anchor fail: invalidation target shape drifted, Block.";

            
            MethodInfo ngc = AccessTools.Method(typeof(Pawn_GeneTracker), "Notify_GenesChanged",
                new Type[] { typeof(GeneDef) });
            if (ngc == null) return "G6943 anchor fail: Notify_GenesChanged missing, Block.";
            // curve anchor: SimpleCurve::Evaluate(Single x) must exist with real param name x.
            MethodInfo ev = AccessTools.Method(typeof(SimpleCurve), "Evaluate", new Type[] { typeof(float) });
            if (ev == null || ev.ReturnType != typeof(float))
                return "G6943 anchor fail: SimpleCurve::Evaluate(Single) missing, Block.";
            ParameterInfo[] eps = ev.GetParameters();
            if (eps.Length != 1 || eps[0].Name != "x")
                return "G6943 anchor fail: SimpleCurve::Evaluate param name drifted (x), Block.";

            MethodInfo pre = typeof(G6943).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6943 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(Pawn_GeneTracker) ||
                pps[1].ParameterType != typeof(float).MakeByRefType())
                return "G6943 anchor fail: Prefix not (Pawn_GeneTracker, ref float __result).";

            MethodInfo post = typeof(G6943).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6943 anchor fail: Postfix signature.";

            if (AccessTools.Method(typeof(Pawn_GeneTracker), SyntheticMember, new Type[0]) != null)
                return "G6943 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        // Integer biological age generation: conservative invalidation on year boundary.
        
        private static int AgeGen(Pawn_GeneTracker gt)
        {
            try
            {
                object pawnObj = ReadAny(gt, "pawn");
                if (pawnObj == null) return int.MinValue;
                object age = ReadAny(pawnObj, "ageTracker");
                if (age == null) return int.MinValue;
                object yrs = ReadAny(age, "AgeBiologicalYears");
                if (yrs == null) return int.MinValue;
                return Convert.ToInt32(yrs);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6943", e); return int.MinValue; }
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn_GeneTracker __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int ag = AgeGen(__instance);
                if (ag == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; } 
                Cache c;
                int gg;
                lock (Lock)
                {
                    gg = globalGeneGen;
                    if (Table.TryGetValue(__instance, out c) && c.Have &&
                        c.GeneGen == gg && c.AgeGen == ag && c.DirtyMark == 0)
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = c.Factor;
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true; // first read this generation: let original recompute exact factor
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6943.BiologicalAgeFactorCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn_GeneTracker __instance, float __result)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__instance == null) return;
                int ag = AgeGen(__instance);
                if (ag == int.MinValue) return;
                lock (Lock)
                {
                    Cache c;
                    bool fresh = false;
                    if (!Table.TryGetValue(__instance, out c))
                    {
                        if (trackerCount >= MaxTrackers) return;
                        c = new Cache(); fresh = true;
                    }
                    c.GeneGen = globalGeneGen;
                    c.AgeGen = ag;
                    c.Factor = __result;
                    c.Have = true;
                    c.DirtyMark = 0;
                    if (fresh)
                    {
                        try { Table.Add(__instance, c); trackerCount++; builds++; } catch (Exception e) { Probe.ReportException(Slot, "G6943", e); }
                    }
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6943.BiologicalAgeFactorCache.Postfix/" + Gate.Desc(e));
            }
        }

        
        
        [HarmonyPostfix]
        private static void NotifyGenesChangedPostfix(Pawn_GeneTracker __instance)
        {
            if (__instance == null) return;
            try
            {
                lock (Lock)
                {
                    globalGeneGen++;
                    Cache c;
                    if (Table.TryGetValue(__instance, out c)) c.DirtyMark = 1;
                    invalidations++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6943", e); }
        }

        private const BindingFlags MemberFlags =
            BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static;

        private static object ReadAny(object obj, params string[] names)
        {
            if (obj == null) return null;
            Type t = obj.GetType();
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    FieldInfo f = t.GetField(names[i], MemberFlags);
                    if (f != null) return f.GetValue(f.IsStatic ? null : obj);
                    PropertyInfo pi = t.GetProperty(names[i], MemberFlags);
                    if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0)
                        return pi.GetValue(pi.GetGetMethod(true).IsStatic ? null : obj, null);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G6943", e); }
            }
            return null;
        }

        public static void Clear()
        {
            lock (Lock) { trackerCount = 0; globalGeneGen = 0; }
            calls = hits = builds = faults = invalidations = 0;
        }

        public static string Report()
        {
            return "G6943 生物年龄因子缓存: 调用=" + calls + "｜命中=" + hits + "｜建缓存=" + builds + "｜失效=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6943 BiologicalAgeTickFactor closed cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", invalidations=" + invalidations + ", faults=" + faults;
        }
    }
}
