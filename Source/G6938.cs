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
    
    //   Anchor: D7.2 review record #L15（physical line sha16=c71c474e8139451b, read
    //   verbatim from disk in UTF-8, see the extracted term lines）。
    //   这部分成本：TaleManager::GetLatestTale 对 tales 全量线性扫描、无 def->tale
    //   索引；永久历史 tale 不受 350 易逝上限约束，随殖民时长增长。
    //   1.7 宿主实算：Assembly-CSharp.dll sha16=d55aa8e47fa3c546 / 15,636,480 B。
    //   Isolated host probes read verbatim:
    //     TaleManager::GetLatestTale(RimWorld.TaleDef,Verse.Pawn) 形参名 = def,pawn
    
    
    //       Tale_SinglePawn 重写为 pawnData.pawn）
    //     List<T>._version 私有字段（PowerShell 实算 LIST_PRIVATE_FIELDS=_items,_size,_version）
    
    //     for i in 0..tales.Count-1: if tales[i].def==def && tales[i].DominantPawn==pawn
    //        && (best==null || tales[i].AgeTicks < bestAge) -> best=tales[i], bestAge=AgeTicks
    
    //     Tale::get_AgeTicks IL = Find.TickManager.TicksAbs - Tale.date
    //     => 同一时刻所有 tale 共享同一 TicksAbs，「AgeTicks 最小」严格等价于
    //        「date 最大」，与当前 tick 无关 => 索引可长期缓存，只在列表结构变化时重建。
    //
    //   机制（纯 [HarmonyPrefix]，照抄 G6931/G6923 形态）：
    //     自有静态容器 Dictionary<TaleKey,Tale> _index + Dictionary<TaleKey,int> _date
    //       （TaleKey = (TaleDef def, Pawn dominantPawn)，ReferenceEquals 语义）。
    //     失效闸门 = 绑定的 tales 列表引用 + List._version + tales.Count 三者，
    //       any change rebuilds the whole table (one O(N)). This single gate covers
    //       「tale 新增 / 被 CheckCullUnusedVolatileTales 剔除 / 存读档重建」以及
    //       RemoveExpiredTales / CheckCullUnusedTalesWithMaxPerPawnLimit /
    //       ExposeData(Scribe_Collections.Look 可能替换整个列表对象) 等所有改列表路径，
    //       => no need to patch Add / RemoveTale / cull / ExposeData separately （no hook collision，
    //       不制造同挂）。命中时 Prefix 写 __result 并 return false 短路原版全量扫描。
    //
    //   fail-open 全覆盖：State null / Gate.CanUse 假 / 反射句柄解析不到 /
    //     tales 字段不是 List<Tale> / 任何异常 => return true 放行原版全量扫描。
    //   写集：对宿主字段零写入（只读 tales 与 tale 成员）；全部写自有静态容器+计数器。
    //
    //   ⚠ 残留差异面（behavior_risk = MEDIUM，如实登记、不宣称绝对零差异）：
    //     若某 mod 在「列表结构不变」的前提下就地改写 tale.def / tale.date /
    //     tale 的 DominantPawn 返回值，_version 不变 => 索引不重建 => 与全量扫描可能
    //     could disagree. No such write was found in vanilla, but we do not claim "impossible"; it is listed for the gate /
    //     test coverage (falsifiable checks below).
    //
    //   ⚠ Scope: isolated patch candidate only; not part of the shipped Source, no manifest entry, no full-tree build,
    
    
    //     triple and counters were all written without a lock while Prefix
    //     can be entered from any thread. One Lock now serializes Prefix /
    //     Rebuild / Clear / Diagnostics and EnsureResolved. Host signature
    //     and fail-open semantics unchanged.
    // =====================================================================
    [LeanModule("G6938", "TaleManager.GetLatestTale def(+dominantPawn)->latest-tale index (fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6938
    {
        public static ModuleState State;

        public const string ContractId = "G6938.D7.2.00015.getlatesttale-index.v1";

        public const string ContractDescription =
            "What (D7.2 #L15 verbatim): TaleManager::GetLatestTale linearly scans the\n" +
            "  ENTIRE tales list on every call to find the newest tale of (def + the same\n" +
            "  dominant pawn); there is NO def->tale index. 350 (MaxUnusedVolatileTales) caps\n" +
            "  only unused volatile tales; permanent historical tales and in-use tales are\n" +
            "  unbounded and grow with colony age. Callers: NullifyingTale (every MoodOffset\n" +
            "  for defs with nullifyingOwnTales), ThoughtWorker_Tale/DoublePawn (per pawn-pair\n" +
            "  per 100-tick social recalc), Thought_Tale.OpinionOffset (one more scan).\n" +
            "  1.7 host read (host metadata / IL segments,\n" +
            "  host sha16=d55aa8e47fa3c546): GetLatestTale(TaleDef,Pawn) parameter names\n" +
            "  def,pawn; tales:List<Tale>; get_AgeTicks = TicksAbs - Tale.date; original\n" +
            "  loop uses bge so it keeps the STRICTLY smallest AgeTicks, first wins ties.\n" +
            "How: ONE [HarmonyPrefix] on TaleManager::GetLatestTale(TaleDef,Pawn).\n" +
            "  Own static Dictionary<TaleKey,Tale> index + Dictionary<TaleKey,int> date,\n" +
            "  keyed by (def, DominantPawn) with ReferenceEquals semantics. Invalidation\n" +
            "  gate = bound list reference + List._version + Count; on ANY change rebuild\n" +
            "  once in O(N) using the SAME predicate and the SAME tie rule, then answer\n" +
            "  O(1) via __result and return false (short-circuit the full scan).\n" +
            "  One gate covers Add / RemoveTale / CheckCullUnusedVolatileTales /\n" +
            "  RemoveExpiredTales / CheckCullUnusedTalesWithMaxPerPawnLimit /\n" +
            "  ExposeData list replacement - no second patch, no hook collision.\n" +
            "Equivalence (why the newest tale is bit-identical): AgeTicks = TicksAbs - date,\n" +
            "  TicksAbs is common to all tales at a call => argmin(AgeTicks) == argmax(date),\n" +
            "  independent of the current tick. Rebuild keeps the tale with the strictly\n" +
            "  largest date, first wins ties - bit-identical to the original bge loop.\n" +
            "  DominantPawn is read through the very same virtual getter (Tale base -> null,\n" +
            "  Tale_SinglePawn -> pawnData.pawn), so (def,pawn) filtering is identical.\n" +
            "  Key explicitly supports pawn==null (original matches DominantPawn==null).\n" +
            "Safety: State null / Gate.CanUse false / any reflection probe miss / non-List\n" +
            "  field / ANY exception => return true (original full scan verbatim, fail-open).\n" +
            "  Validate anchors (policy v4 / V17 / Targets==1 / signature + names def,pawn /\n" +
            "  Tale.def,Tale.date,get_DominantPawn,List._version present / Prefix signature /\n" +
            "  synthetic absent) any mismatch => Block; never a bad short-circuit.\n" +
            "Boundary: isolated candidate; no deployment, no accounting, no final status.\n";

        public const string CoveredEntries =
            "Covers D7.2#00015 (cost entry 11 of D7.2, line L15 of the D7.2 review record), one row.\n" +
            "  Named cost (L15 verbatim): GetLatestTale full linear scan with no def->tale\n" +
            "  index; one patch adds the index and eliminates the full scan as a whole.\n" +
            "  Coexist check: method-level grep in the working Source for\n" +
            "  GetLatestTale / TaleManager / CheckCullUnusedVolatileTales / ThoughtWorker_Tale\n" +
            "  = 0 real Harmony hits (only G6899.cs:240/242/247 and G1612.cs comments mention\n" +
            "  AppendMoodThoughts); G6899's 23 Targets are workers / ThoughtNullified /\n" +
            "  MoodOffset / OpinionOffset / roots, NONE on TaleManager; Core.cs\n" +
            "  CoexistExemptions L532+ has no TaleManager row. The sibling\n" +
            "  G6899 (same-round memo on ThoughtUtility::ThoughtNullified) has a DIFFERENT\n" +
            "  hook and non-overlapping write set => they can coexist, no hand-off needed here.\n" +
            "  Full-coverage note: this ISOLATED candidate is compile-verified shape for\n" +
            "  the gate; it does NOT record a fix and does not claim the 350-cap background\n" +
            "  or the callers' own costs are removed - only the named full-scan body.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "GetLatestTale_G6938_SYNTHETIC_zzz";

        private struct TaleKey : IEquatable<TaleKey>
        {
            public readonly TaleDef Def;
            public readonly Pawn Pawn;
            public TaleKey(TaleDef d, Pawn p) { Def = d; Pawn = p; }
            public bool Equals(TaleKey o)
            {
                return ReferenceEquals(Def, o.Def) && ReferenceEquals(Pawn, o.Pawn);
            }
            public override bool Equals(object o) { return o is TaleKey && Equals((TaleKey)o); }
            public override int GetHashCode()
            {
                int a = Def == null ? 0 : RuntimeHelpers.GetHashCode(Def);
                int b = Pawn == null ? 0 : RuntimeHelpers.GetHashCode(Pawn);
                return (a * 397) ^ b;
            }
        }

        private static readonly Dictionary<TaleKey, Tale> _index = new Dictionary<TaleKey, Tale>();
        private static readonly Dictionary<TaleKey, int> _date = new Dictionary<TaleKey, int>();
        private static object _boundList;
        private static int _boundVersion = -1;
        private static int _boundCount = -1;
        private static readonly object Lock = new object(); // sole lock for _index/_date/_bound*/handles/counters

        private static FieldInfo fTales, fDef, fDate, fVersion;
        private static MethodInfo getDominant;
        private static bool resolved, resolveFailed;

        private static long calls, hits, rebuilds, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(390)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 389;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(TaleManager), "GetLatestTale",
                new Type[] { typeof(TaleDef), typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(TaleManager)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(Tale)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2) return new MethodBase[0];
            if (ps[0].ParameterType != typeof(TaleDef) || ps[1].ParameterType != typeof(Pawn))
                return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool EnsureResolved()
        {
            lock (Lock)
            {
                if (resolved) return true;
                if (resolveFailed) return false;
                try
                {
                    fTales = AccessTools.Field(typeof(TaleManager), "tales");
                    fDef = AccessTools.Field(typeof(Tale), "def");
                    fDate = AccessTools.Field(typeof(Tale), "date");
                    fVersion = AccessTools.Field(typeof(List<Tale>), "_version");
                    getDominant = AccessTools.Method(typeof(Tale), "get_DominantPawn");
                    resolved = (fTales != null && fDef != null && fDate != null &&
                                fVersion != null && getDominant != null);
                    if (!resolved) resolveFailed = true;
                    return resolved;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G6938", e); resolveFailed = true; return false; }
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6938 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6938 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6938 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6938 anchor fail: target not MethodInfo.";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2) return "G6938 anchor fail: GetLatestTale params=" + ps.Length + ".";
            // Harmony binds prefix args BY NAME; pin the real 1.7 host names (G6931 lesson).
            if (ps[0].Name != "def" || ps[1].Name != "pawn")
                return "G6938 anchor fail: GetLatestTale parameter names drifted (def,pawn), Block.";

            if (!EnsureResolved())
                return "G6938 anchor fail: host members (tales/def/date/_version/get_DominantPawn) not all present, Block.";

            MethodInfo pre = typeof(G6938).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6938 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 4 || pps[0].ParameterType != typeof(TaleDef) ||
                pps[1].ParameterType != typeof(Pawn) || pps[2].ParameterType != typeof(TaleManager) ||
                pps[3].ParameterType != typeof(Tale).MakeByRefType())
                return "G6938 anchor fail: Prefix not (TaleDef,Pawn,TaleManager,ref Tale)->bool.";

            if (AccessTools.Method(typeof(TaleManager), SyntheticMember,
                    new Type[] { typeof(TaleDef), typeof(Pawn) }) != null)
                return "G6938 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(TaleDef def, Pawn pawn, TaleManager __instance, ref Tale __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                lock (Lock)
                {
                    calls++;
                    if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    object listObj = fTales.GetValue(__instance);
                    List<Tale> tales = listObj as List<Tale>;
                    if (tales == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    int ver = (int)fVersion.GetValue(tales);

                    if (!ReferenceEquals(_boundList, tales) ||
                        _boundVersion != ver || _boundCount != tales.Count)
                    {
                        Rebuild(tales);
                        _boundList = tales;
                        _boundVersion = ver;
                        _boundCount = tales.Count;
                        rebuilds++;
                    }

                    Tale t;
                    __result = _index.TryGetValue(new TaleKey(def, pawn), out t) ? t : null;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false; // O(1) answer, short-circuit the original full linear scan
                }
            }
            catch (Exception e)
            {
                lock (Lock) { faults++; }
                Gate.Block(State, "G6938.GetLatestTaleIndex/" + Gate.Desc(e));
                return true; // fail-open: never break the original on any exception
            }
        }

        // Rebuild with the EXACT original predicate and tie rule, expressed on date:
        //   argmin(AgeTicks) == argmax(date) because AgeTicks = TicksAbs - date and
        
        private static void Rebuild(List<Tale> tales)
        {
            lock (Lock)
            {
                _index.Clear();
                _date.Clear();
                for (int i = 0; i < tales.Count; i++)
                {
                    Tale t = tales[i];
                    if (t == null) continue;
                    TaleDef d = fDef.GetValue(t) as TaleDef;
                    Pawn p = getDominant.Invoke(t, null) as Pawn;
                    int dt = (int)fDate.GetValue(t);
                    TaleKey k = new TaleKey(d, p);
                    int cur;
                    if (!_date.TryGetValue(k, out cur) || dt > cur)
                    {
                        _index[k] = t;
                        _date[k] = dt;
                    }
                }
            }
        }

        public static void Clear()
        {
            lock (Lock)
            {
                _index.Clear();
                _date.Clear();
                _boundList = null;
                _boundVersion = -1;
                _boundCount = -1;
                calls = hits = rebuilds = faults = 0;
            }
        }

        public static string Report()
        {
            return "G6938 最新Tale索引: 调用=" + calls + "｜命中=" + hits + "｜重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            long c, h, r, f;
            int n;
            lock (Lock) { c = calls; h = hits; r = rebuilds; f = faults; n = _index.Count; }
            return "G6938 GetLatestTale index: calls=" + c + ", hits=" + h +
                   ", rebuilds=" + r + ", faults=" + f +
                   ", indexKeys=" + n;
        }
    }
}
