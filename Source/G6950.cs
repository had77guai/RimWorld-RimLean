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
    //       目标成本（单点一面）：「ThoughtWorker_Precept 每次求值都线性扫
    //     precepts×comps 定位匹配 precept」；详述「CurrentStateInternal 每次执行先
    //     GetFirstPreceptAllowingSituationalThought（对 pawn.Ideo 的 precepts 列表逐个
    //     展开 def.comps 找 PreceptComp_SituationalThought.thought==def，
    //     O(precepts×comps)），UpdateAllMoodThoughts 的 precept 循环与
    //     TryCreateThought/TryCreateSocialThought 中也各调一次……该查询处于每
    //     150tick 每 pawn 的 situational 求值热路径上且无结果缓存」。
    
    //     四个调用点全部穿过同一链根 GetFirstPreceptAllowingSituationalThought，
    //     一补丁打在链根即整体消除「无结果缓存线性扫描」的全部成本。
    //
    
    
    //     Validate() 主动 Block 是正确防崩设计（宿主/签名/字段漂移即永不安装）。
    //
    //   1.7 宿主现场签名取证（只读反射 /
    //     System.Reflection.Metadata 现场读 Assembly-CSharp.dll）：
    //       RimWorld.Ideo::GetFirstPreceptAllowingSituationalThought(RimWorld.ThoughtDef) -> Precept（形参名 def）
    
    //       Ideo.precepts : System.Collections.Generic.List<Precept>
    //       Ideo.cachedPossibleSituationalThoughts : HashSet<ThoughtDef>
    //       Ideo.currentCacheId : int32
    //       List<Precept>._version 私有字段（G6938 同款手法）
    //     补丁实参名一律用真宿主名 def（G6931 教训：名字漂移 ⇒ 加载期 Block）。
    //
    
    
    
    
    
    
    //   ⇒ 结果只依赖 (ideo.precepts 列表结构+内容, def)，是纯函数查询；
    //     comps 是 def 静态数据、运行期不变；precepts 结构变化由 AddPrecept/
    //     RemovePrecept/ClearPrecepts/RecachePrecepts 触发，均动 List._version 或
    //     currentCacheId 或 cachedPossibleSituationalThoughts 引用。
    //
    //   机制（[HarmonyPrefix]+[HarmonyPostfix] 结果缓存，照抄 G6938 形态）：
    //     ConditionalWeakTable<Ideo,Cache>，每个 Cache 持 Dictionary<ThoughtDef,Precept>
    //     （允许 null 值，用 TryGetValue 区分「记录为 null」与「无键」）。
    //     失效条件 = precepts 列表引用 + List._version + Count + currentCacheId +
    //       cachedPossibleSituationalThoughts 引用，五者任一变化即整表清空重绑。
    //     首算 / 失效后：Prefix return true 放行原版，Postfix 把原版自己算出的
    //       __result（Precept 或 null）记入表；失效条件不变且该 def 已记录：Prefix 写
    //       __result 并 return false 短路，彻底跳过线性扫描。Postfix 幂等（命中短路时
    //       __result 即缓存回放值，再写同值无害），故无需 ThreadStatic 标记。
    //
    //   fail-open 全覆盖：State null / Gate.CanUse 假 / 任一反射句柄探测失败 /
    //     precepts 不是 List<Precept> / 任何异常 ⇒ Prefix return true 放行原版、
    //     Postfix 不写表；最坏只是优化不触发，行为逐字等同原版。
    //   写集：对宿主字段零写入；全部写自有 CWT/Dictionary + 计数器。
    //
    //   ⚠ 残留差异面（behavior_risk = MEDIUM，不宣称绝对零差异）：
    //     若某 mod 在「precepts 列表结构不变」前提下就地改写某 precept 的
    //     def.comps 内容或 thought 指向（_version / currentCacheId 均不变），
    //     失效条件不触发 ⇒ 返回旧 Precept。本次未发现原版存在此类写入，但不虚报
    //     「绝无可能」，与 G6938 同为已知边界。
    //
    //   可证伪的检验：
    //     · 编译级：负对照（故意写坏源）NEG_RC≠0；/deterministic+ 两次产物 sha256
    //       逐字相同；反射见证产物 DLL 元数据真含 RimLean.G6950。
    //     · Validate 可失败锚点（任一即非 null ⇒ Gate Block，永不安装）：
    //       policy≠v4 / 宿主≠V17 / Targets()≠1 / 签名或形参名 def 漂移 /
    //       precepts·currentCacheId·cachedPossibleSituationalThoughts·List._version
    //       字段缺失 / Prefix·Postfix 签名不符 / synthetic 成员出现。
    //     · 行为级：① 失效条件不变时连续 N 次同 def 调用 hits=N-1 且每次 __result 与
    //       原版首读引用逐位相同（含 null 情形）；② AddPrecept/RemovePrecept/
    //       RecachePrecepts 后首读必重新放行原版（失效条件重算）；③ State off /
    //       异常 / 句柄缺失 ⇒ 全程 return true、行为等同原版；④ 把字段探测集故意
    //       改错 ⇒ 命中恒 0、行为逐字等同原版；⑤ 把 comps 就地改写（mod 场景）
    //       观察残留差异面是否实际表现为行为差异。
    //
    //   分类：[HarmonyPrefix]+[HarmonyPostfix] 带非平凡体 ⇒ 非 Passive
    //     空壳；真安装门 = Gate.Validate -> G6950.Validate() + Gate.CanUse(State)。
    //       =====================================================================
    [LeanModule("G6950", "Ideo.GetFirstPreceptAllowingSituationalThought result cache (fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6950
    {
        public static ModuleState State;

        public const string ContractId = "G6950.D7.2.00045.getfirstprecept-resultcache.v1";

        public const string ContractDescription =
            "What: ThoughtWorker_Precept evaluation on\n" +
            "  the 150-tick-per-pawn situational hot path linearly scans pawn.Ideo.precepts\n" +
            "  x def.comps for PreceptComp_SituationalThought.thought==def with NO result\n" +
            "  cache; CurrentStateInternal, UpdateAllMoodThoughts precept loop, TryCreateThought\n" +
            "  and TryCreateSocialThought are all callers of the SAME chain-root method.\n" +
            "  1.7 IL read (read-only reflection):\n" +
            "  Ideo::GetFirstPreceptAllowingSituationalThought(ThoughtDef)\n" +
            "  -> Precept, param name 'def'; body = HashSet cachedPossibleSituationalThoughts\n" +
            "  gate then nested precepts[i].def.comps[j] isinst/comp.thought==def, ret first\n" +
            "  match or null. Pure function of (precepts list, def). Add/Remove/Clear/\n" +
            "  RecachePrecepts mutate the list/generation; comps are static def data.\n" +
            "How: ONE [HarmonyPrefix]+[HarmonyPostfix] on that chain root. Per-Ideo\n" +
            "  ConditionalWeakTable cache with Dictionary<ThoughtDef,Precept> (null allowed).\n" +
            "  Invalidation gate = bound precepts list ref + List._version + Count +\n" +
            "  currentCacheId + cachedPossibleSituationalThoughts ref; ANY change clears the\n" +
            "  table. First read / after invalidation: Prefix passes through, Postfix records\n" +
            "  the ORIGINAL __result verbatim. Gate unchanged + def recorded: Prefix writes\n" +
            "  __result and returns false -> the linear scan is fully skipped (whole cost\n" +
            "  body eliminated, not a half-patch). Postfix is idempotent (writes same value).\n" +
            "Equivalence: replayed value is the exact Precept reference (or null) the original\n" +
            "  itself computed; the gate proves the inputs did not change, so the original\n" +
            "  would have returned bit-identical. No host field writes, no Rand/Log/Notify,\n" +
            "  no control-flow/timing change. fail-open covers every other path.\n" +
            "  Residual surface (behavior_risk MEDIUM): an in-place rewrite of a\n" +
            "  precept's def.comps/thought without touching list structure would not trip the\n" +
            "  gate -> stale Precept. Same boundary as G6938, NOT claimed absolute zero.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / sig + param name 'def' /\n" +
            "  precepts,currentCacheId,cachedPossibleSituationalThoughts,List._version present /\n" +
            "  Prefix,Postfix signatures / synthetic absent) any mismatch => Block; any\n" +
            "  exception / State off / probe miss => passthrough, never a bad short-circuit.\n";

        public const string CoveredEntries =
                        "  Target cost: uncached O(precepts x comps) linear match in\n" +
            "  GetFirstPreceptAllowingSituationalThought on the situational hot path. One patch\n" +
            "  targets the chain root and eliminates the full scan as a whole (subsequent reads\n" +
            "  in the same precepts generation are O(1)); all four callers pass through it.\n" +
            "  Coexist check: precise method-level grep of the Source tree for\n" +
            "  GetFirstPreceptAllowingSituationalThought = 0 real Harmony hits (the 5 hits in\n" +
            "  G602.cs are HasActiveGene / get_Paused comments, NOT this patch target). G6899\n" +
            "  (mood-group same-round memo) is a DIFFERENT patch target and non-overlapping write\n" +
            "  set => 可并存; a possible extension into G6899's mood evaluation\n" +
            "  round contract is noted (different cost plane, same evaluation domain) -\n" +
            "  No same-target overlap.\n" +
            "  This module does not claim the HashSet gate or the callers' own costs\n" +
            "  are removed - only the targeted uncached linear scan body.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "GetFirstPreceptAllowingSituationalThought_G6950_SYNTHETIC_zzz";

        private sealed class Cache
        {
            public object BoundPrecepts;          // List<Precept> reference
            public int BoundVersion = int.MinValue;
            public int BoundCount = -1;
            public int BoundCacheId = int.MinValue;
            public object BoundPossible;          // cachedPossibleSituationalThoughts reference
            public readonly Dictionary<ThoughtDef, Precept> Results =
                new Dictionary<ThoughtDef, Precept>();
        }

        private static readonly ConditionalWeakTable<Ideo, Cache> Table =
            new ConditionalWeakTable<Ideo, Cache>();
        private static readonly object Lock = new object();

        private static FieldInfo fPrecepts, fVersion, fPossible, fCacheId;
        private static bool resolved, resolveFailed;

        private static long calls, hits, misses, rebuilds, faults;
        // 探针槽位：Slot = manifest 行号（393），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 392;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Ideo), "GetFirstPreceptAllowingSituationalThought",
                new Type[] { typeof(ThoughtDef) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Ideo)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(Precept)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1) return new MethodBase[0];
            if (ps[0].ParameterType != typeof(ThoughtDef)) return new MethodBase[0];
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
                fPrecepts = AccessTools.Field(typeof(Ideo), "precepts");
                fPossible = AccessTools.Field(typeof(Ideo), "cachedPossibleSituationalThoughts");
                fCacheId = AccessTools.Field(typeof(Ideo), "currentCacheId");
                fVersion = AccessTools.Field(typeof(List<Precept>), "_version");
                resolved = (fPrecepts != null && fPossible != null && fCacheId != null && fVersion != null);
                if (!resolved) resolveFailed = true;
                return resolved;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6950", e); resolveFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6950 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6950 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6950 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6950 anchor fail: target not MethodInfo.";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1) return "G6950 anchor fail: GetFirstPrecept params=" + ps.Length + ".";
            // Harmony binds prefix/postfix args BY NAME; pin the real 1.7 host name (G6931 lesson).
            if (ps[0].Name != "def")
                return "G6950 anchor fail: GetFirstPrecept parameter name drifted (def), Block.";

            if (!EnsureResolved())
                return "G6950 anchor fail: host members (precepts/cachedPossibleSituationalThoughts/currentCacheId/List._version) not all present, Block.";

            MethodInfo pre = typeof(G6950).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6950 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 3 || pps[0].ParameterType != typeof(Ideo) ||
                pps[1].ParameterType != typeof(ThoughtDef) ||
                pps[2].ParameterType != typeof(Precept).MakeByRefType())
                return "G6950 anchor fail: Prefix not (Ideo, ThoughtDef, ref Precept)->bool.";

            MethodInfo post = typeof(G6950).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6950 anchor fail: Postfix signature.";
            ParameterInfo[] ops = post.GetParameters();
            if (ops.Length != 3 || ops[0].ParameterType != typeof(Ideo) ||
                ops[1].ParameterType != typeof(ThoughtDef) || ops[2].ParameterType != typeof(Precept))
                return "G6950 anchor fail: Postfix not (Ideo, ThoughtDef, Precept)->void.";

            if (AccessTools.Method(typeof(Ideo), SyntheticMember,
                    new Type[] { typeof(ThoughtDef) }) != null)
                return "G6950 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Ideo __instance, ThoughtDef def, ref Precept __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object listObj = fPrecepts.GetValue(__instance);
                List<Precept> precepts = listObj as List<Precept>;
                if (precepts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int ver = (int)fVersion.GetValue(precepts);
                int cnt = precepts.Count;
                int cid = (int)fCacheId.GetValue(__instance);
                object possible = fPossible.GetValue(__instance);

                Cache c;
                lock (Lock)
                {
                    if (!Table.TryGetValue(__instance, out c))
                    {
                        c = new Cache();
                        try { Table.Add(__instance, c); } catch (Exception e) { Probe.ReportException(Slot, "G6950", e); return true; }
                    }
                    // Invalidation gate: ANY of the five inputs changed -> clear results.
                    if (!ReferenceEquals(c.BoundPrecepts, precepts) || c.BoundVersion != ver ||
                        c.BoundCount != cnt || c.BoundCacheId != cid ||
                        !ReferenceEquals(c.BoundPossible, possible))
                    {
                        c.Results.Clear();
                        c.BoundPrecepts = precepts;
                        c.BoundVersion = ver;
                        c.BoundCount = cnt;
                        c.BoundCacheId = cid;
                        c.BoundPossible = possible;
                        rebuilds++;
                    }
                    Precept cached;
                    if (c.Results.TryGetValue(def, out cached))
                    {
                        __result = cached;   // exact Precept reference (or null) from original
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;        // whole linear scan eliminated for this read
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true; // first read in this generation: let original compute the exact value
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6950.GetFirstPreceptCache/" + Gate.Desc(e));
                return true; // fail-open: never break the original on any exception
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Ideo __instance, ThoughtDef def, Precept __result)
        {
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) return;
                if (__instance == null) return;
                object listObj = fPrecepts.GetValue(__instance);
                List<Precept> precepts = listObj as List<Precept>;
                if (precepts == null) return;
                int ver = (int)fVersion.GetValue(precepts);
                int cnt = precepts.Count;
                int cid = (int)fCacheId.GetValue(__instance);
                object possible = fPossible.GetValue(__instance);

                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(__instance, out c))
                    {
                        c = new Cache();
                        try { Table.Add(__instance, c); } catch (Exception e) { Probe.ReportException(Slot, "G6950", e); return; }
                    }
                    if (!ReferenceEquals(c.BoundPrecepts, precepts) || c.BoundVersion != ver ||
                        c.BoundCount != cnt || c.BoundCacheId != cid ||
                        !ReferenceEquals(c.BoundPossible, possible))
                    {
                        c.Results.Clear();
                        c.BoundPrecepts = precepts;
                        c.BoundVersion = ver;
                        c.BoundCount = cnt;
                        c.BoundCacheId = cid;
                        c.BoundPossible = possible;
                    }
                    // Record the ORIGINAL's own value; idempotent when Prefix replayed it.
                    c.Results[def] = __result;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6950.GetFirstPreceptCache.Postfix/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            calls = hits = misses = rebuilds = faults = 0;
        }

        public static string Report()
        {
            return "G6950 首戒律缓存: 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6950 GetFirstPrecept cache: calls=" + calls + ", hits=" + hits +
                   ", misses=" + misses + ", rebuilds=" + rebuilds + ", faults=" + faults;
        }
    }
}
