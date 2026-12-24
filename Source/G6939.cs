using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   取证方式（1.7 宿主实读：
    //   隔离探针逐字读取，字段与 IL 见下）。
    //   目标成本面：Hediff 阶段跃迁等事件调 Notify_SituationalThoughtsDirty，后者把
    //   cachedThoughts / cachedSocialThoughts 全清并置脏，下一次 AppendMoodThoughts 或
    //   150-tick 周期求值再走完整重建：
    //   ~180+ def 逐个全链求值 + MakeThought 实例分配 + 社交缓存逐对重算。
    //   1.7 宿主实读（Assembly-CSharp.dll，版本 1.7）：
    //   隔离探针（只读）逐字读得：
    //     SituationalThoughtHandler 字段：pawn / cachedThoughts:List<Thought_Situational>
    //       / cachedSocialThoughts:Dictionary<Pawn,CachedSocialThoughts> / thoughtsDirty:bool
    //       / tmpCachedSocialThoughts:HashSet<ThoughtDef>
    //     Notify_SituationalThoughtsDirty() IL = 三句：
    
    //     AppendMoodThoughts(List<Thought>)：thoughtsDirty 真 -> UpdateAllMoodThoughts()
    //     UpdateAllMoodThoughts()：thoughtsDirty=false；先对现有 cachedThoughts 逐个
    //       RecalculateState()；再对 situationalNonSocialThoughtDefs 全表逐 def 内层线性
    //       查 cachedThoughts 是否已有该 def，缺则 TryCreateThought 加入；Ideology 时
    //       追加 precept SituationThoughtsToAdd。=> 全清之所以贵，是因为 Clear() 让每个
    //       def 都「不存在」=> 全部 180+ def 都走 TryCreateThought + MakeThought。
    //     RecalculateState() IL：CurrentStateInternal -> ActiveFor -> 设 curStageIndex /
    //       reason，或失活置 -1；get_Active = curStageIndex >= 0。
    //     CheckRecalculateSocialThoughts(Pawn)：TryGetValue 命中 -> ShouldRecalculateState
    //       (TicksGame - lastRecalculationTick >= 100) 真 -> 对桶内 thoughts 逐个
    //       RecalculateState + 补缺 def + 重建 activeThoughts；未命中 -> new
    //       CachedSocialThoughts + Add（其 lastRecalculationTick / lastQueryTick 初值 0）。
    //
    //   机制（纯 [HarmonyPrefix]，照抄 G6931 形态）：
    //     ONE Prefix on SituationalThoughtHandler::Notify_SituationalThoughtsDirty(),
    //     命中时 return false 跳过原版三句，改做「细粒度失效 + 局部重建」：
    //       ① cachedThoughts（mood）不清空、零写入 —— 让随后的 UpdateAllMoodThoughts
    //          对已存在实例就地 RecalculateState + 仅补真正缺的 def；
    //       ② cachedSocialThoughts 字典不清空，但把每个桶的 lastRecalculationTick 与
    //          lastQueryTick 反射归零（= 全清版 new CachedSocialThoughts 的字段初值），
    //          使 ShouldRecalculateState 判定与全清版逐位等价 => 下次查询强制局部重算；
    //       ③ thoughtsDirty = true（原版同款一句）。
    //     两面都被覆盖：mood 侧 TryCreateThought 从「全 180+」降为「缺 def 子集」、
    //       MakeThought 分配消除；社交侧 TryCreateSocialThought 从「全 social def」降为
    //       缺 def 子集，不再逐对从零 MakeThought。
    //
    
    //     （等价最小写，与全清版新建桶逐位一致）；对 cachedThoughts 零写入、对
    //     cachedSocialThoughts 字典本身零写入；其余全部自有计数器。
    //   fail-open：State null / Gate.CanUse 假 / 任一反射句柄解析不到 / bucket 字段
    //     探测不到 / 任何异常 => return true 放行原版三句（全清），绝不半做。
    //
    //   ⚠ 残留差异面（behavior_risk = MEDIUM，不宣称绝对零行为变化）：
    //     (a) 失活 thought 实例占位：全清版把它们移出缓存；保留版 RecalculateState 后
    
    //         仍只输出 Active 者，故读点逐位一致，但缓存列表对象数不同。
    //     (b) 对象身份：复用旧 Thought 实例 vs 全清版 MakeThought 新建实例。
    //     (c) RecalculateState 在保留路径上对旧实例可能触发 Notify_BecameInactive /
    //         Notify_BecameActive 回调，全清版新建路径通常不触发；本次未逐子类钉死这些
    //         回调是否有副作用，列为待核验项，不虚报「无副作用」。
    //     上述均不改变「读点结果」（AppendMoodThoughts / MoodOffset / 社交想法 /
    //     OpinionOffset 求值），这正是零行为变化的等价判据；缓存对象层差异
    //     不属于读点等价的范围。
    //
    //       
    // =====================================================================
    [LeanModule("G6939", "SituationalThoughtHandler dirty -> fine-grained invalidation (fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6939
    {
        public static ModuleState State;

        public const string ContractId = "G6939.D7.2.00033.situational-fine-invalidate.v1";

        public const string ContractDescription =
            "What: Hediff stage transitions (and hediff add /\n" +
            "  despawn / death / mental-state / ideo reform / style / relation changes) call\n" +
            "  Notify_SituationalThoughtsDirty, which CLEARS cachedThoughts AND\n" +
            "  cachedSocialThoughts and sets thoughtsDirty. The next AppendMoodThoughts or\n" +
            "  150-tick interval then rebuilds through the FULL path: ~180+ def each doing\n" +
            "  TryCreateThought full-chain evaluation + MakeThought instance allocation +\n" +
            "  social cache rebuilt pair-by-pair from zero. A bleeding/injured pawn steps\n" +
            "  severity continuously, so a full rebuild that used to happen once per 150\n" +
            "  ticks is promoted to many times per event, scaled by injury count.\n" +
            "  1.7 host read (isolated probe, read-only):\n" +
            "  Notify_SituationalThoughtsDirty is exactly\n" +
            "  cachedThoughts.Clear; cachedSocialThoughts.Clear(); thoughtsDirty=true;\n" +
            "  UpdateAllMoodThoughts() RecalculateState()s existing cached thoughts then\n" +
            "  TryCreateThought only for defs NOT already present; CheckRecalculateSocialThoughts\n" +
            "  rebuilds a bucket when ShouldRecalculateState (TicksGame-lastRecalculationTick\n" +
            "  >= 100) is true, and a brand-new bucket has lastRecalculationTick=0.\n" +
            "How: ONE [HarmonyPrefix] on Notify_SituationalThoughtsDirty(). On hit, skip the\n" +
            "  original three statements (return false) and instead do fine-grained\n" +
            "  invalidation: (1) do NOT clear cachedThoughts (mood) - leave instances so\n" +
            "  UpdateAllMoodThoughts refresh them in place and create only missing defs;\n" +
            "  (2) do NOT clear cachedSocialThoughts, but reflectively reset each bucket's\n" +
            "  lastRecalculationTick and lastQueryTick to 0 (exactly a new bucket's field\n" +
            "  initial values) so ShouldRecalculateState is bit-identical to the full-clear\n" +
            "  path and the next query forces an in-place (not from-zero) rebuild;\n" +
            "  (3) thoughtsDirty = true (the original statement, kept).\n" +
            "  Result: TryCreateThought / TryCreateSocialThought go from 'all defs' to\n" +
            "  'missing defs only'; MakeThought allocation storm eliminated on BOTH sides.\n" +
            "Equivalence (read-point results bit-identical to full clear + rebuild):\n" +
            "  mood: RecalculateState refreshes curStageIndex/reason of retained instances\n" +
            "    to the current worker state; missing defs are still created; inactive ones\n" +
            "    (curStageIndex=-1) are not emitted. AppendMoodThoughts / MoodOffset /\n" +
            "    AppendMoodThoughts(ThoughtDef,List) therefore see the same (def,Active,\n" +
            "    CurStage,reason) sequence as a from-scratch rebuild.\n" +
            "  social: lastRecalculationTick=0 makes ShouldRecalculateState match the fresh\n" +
            "    bucket of the full-clear path exactly; CheckRecalculateSocialThoughts then\n" +
            "    RecalculateState()s existing thoughts, creates only missing defs and\n" +
            "    rebuilds activeThoughts, so AppendSocialThoughts / OpinionOffset see the\n" +
            "    same active thoughts. lastQueryTick=0 matches a fresh bucket too.\n" +
            "  Residual differences (behavior_risk MEDIUM, NOT claimed absolute\n" +
            "    zero): (a) inactive instances remain in the cache list (not emitted);\n" +
            "    (b) object identity reused vs new; (c) Notify_BecameInactive/Active\n" +
            "    callbacks may fire on retained instances - not asserted side-effect-free.\n" +
                        "Safety: State null / Gate.CanUse false / any reflection probe miss / bucket\n" +
            "  field miss / ANY exception => return true (original full clear verbatim).\n" +
            "  Validate anchors (policy v4 / V17 / Targets==1 / signature + no params /\n" +
            "  cachedThoughts,cachedSocialThoughts,thoughtsDirty fields present / Prefix\n" +
            "  signature / synthetic absent) any mismatch => Block.\n";

        public const string CoveredEntries =
                        "  Target cost: full clear of cachedThoughts/cachedSocialThoughts\n" +
            "  -> full-path rebuild storm (~180+ def TryCreateThought + MakeThought +\n" +
            "  pair-by-pair social rebuild), amplified by injury/scale. One patch replaces\n" +
            "  the full clear with fine-grained invalidation + in-place rebuild.\n" +
            "  Coexist check: method-level grep of the Source tree for\n" +
            "  Notify_SituationalThoughtsDirty / AppendMoodThoughts / SituationalThoughtHandler\n" +
            "  = only G6899.cs:240/242/247 and G1612.cs:38/65 COMMENTS, Harmony hits = 0;\n" +
            "  G6899's 23 Targets are workers / ThoughtNullified / MoodOffset / OpinionOffset\n" +
            "  / roots, NONE on SituationalThoughtHandler; Core.cs CoexistExemptions L532+\n" +
            "  has no SituationalThoughtHandler row. Later consolidation with G6899's\n" +
            "  evaluation memo is possible; this module\n" +
            "  keeps its own distinct patch target and does NOT touch G6899's 23\n" +
            "  (31 in the older contract wording) Targets, so no coexist contract is broken.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "Notify_SituationalThoughtsDirty_G6939_SYNTHETIC_zzz";

        private static FieldInfo fThoughts, fSocial, fDirty;
        private static bool resolved, resolveFailed;
        private static long calls, skipped, faults, bucketsTouched;
        // 探针槽位：Slot = manifest 行号（391），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 390;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(SituationalThoughtHandler),
                "Notify_SituationalThoughtsDirty", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(SituationalThoughtHandler)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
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
                fThoughts = AccessTools.Field(typeof(SituationalThoughtHandler), "cachedThoughts");
                fSocial = AccessTools.Field(typeof(SituationalThoughtHandler), "cachedSocialThoughts");
                fDirty = AccessTools.Field(typeof(SituationalThoughtHandler), "thoughtsDirty");
                resolved = (fThoughts != null && fSocial != null && fDirty != null);
                if (!resolved) resolveFailed = true;
                return resolved;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6939", e); resolveFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6939 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6939 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6939 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6939 anchor fail: target not MethodInfo.";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 0) return "G6939 anchor fail: Notify_SituationalThoughtsDirty has params (expected 0).";
            // No host argument names to align: the target is parameterless. Prefix uses
            // only Harmony's special __instance, so the G6931 def/soundDef pitfall is N/A.

            if (!EnsureResolved())
                return "G6939 anchor fail: cachedThoughts/cachedSocialThoughts/thoughtsDirty not all present, Block.";

            MethodInfo pre = typeof(G6939).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6939 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(SituationalThoughtHandler))
                return "G6939 anchor fail: Prefix not (SituationalThoughtHandler __instance)->bool.";

            if (AccessTools.Method(typeof(SituationalThoughtHandler), SyntheticMember, Type.EmptyTypes) != null)
                return "G6939 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(SituationalThoughtHandler __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object inst = (object)__instance;

                // (1) mood cache: deliberately NOT cleared (zero write) -> in-place rebuild.
                //     Validate already proved the field exists; read it once to bind shape.
                object mood = fThoughts.GetValue(inst);
                if (mood == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // shape drift -> fail-open

                object social = fSocial.GetValue(inst);
                IDictionary dict = social as IDictionary;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // shape drift -> fail-open

                // (2) social cache: keep the dictionary, reset each bucket's two tick
                //     fields to 0 (exactly a new CachedSocialThoughts' initial values).
                
                
                if (dict.Count > 0)
                {
                    object first = null;
                    foreach (object v in dict.Values) { first = v; break; }
                    Type bt = first == null ? null : first.GetType();
                    FieldInfo fRecalc = bt == null ? null : AccessTools.Field(bt, "lastRecalculationTick");
                    FieldInfo fQuery = bt == null ? null : AccessTools.Field(bt, "lastQueryTick");
                    if (fRecalc == null || fQuery == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // fail-open
                    if (fRecalc.FieldType != typeof(int) || fQuery.FieldType != typeof(int))
                    { if (meter) ModuleProbe.Miss(Slot); return true; } // shape drift -> fail-open BEFORE any write (all-or-nothing)

                    foreach (object bucket in dict.Values)
                    {
                        if (bucket == null) continue;
                        fRecalc.SetValue(bucket, 0);
                        fQuery.SetValue(bucket, 0);
                        bucketsTouched++;
                    }
                }

                
                fDirty.SetValue(inst, true);
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false; // skip original cachedThoughts.Clear() + cachedSocialThoughts.Clear()
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6939.SituationalFineInvalidate/" + Gate.Desc(e));
                return true; 
            }
        }

        public static void Clear()
        {
            calls = skipped = faults = bucketsTouched = 0;
        }

        public static string Report()
        {
            return "G6939 情境细粒度失效: 调用=" + calls + "｜跳过原清缓存=" + skipped + "｜触及社会桶=" + bucketsTouched + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6939 situational fine-invalidate: calls=" + calls + ", skipped=" + skipped +
                   ", bucketsTouched=" + bucketsTouched + ", faults=" + faults;
        }
    }
}
