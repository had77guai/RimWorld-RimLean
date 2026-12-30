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
    //   Named cost (ONE plane): GetPawnSituationLabel performs, for every visible row
    //     every frame, a full quest-part traversal (GetAllQuestPartsOfType LINQ) and a
    //     full all-faction kidnapped-list scan; details: it only decides the near-constant
    //     "is this pawn lent/kidnapped" state, which does not change between cache
    //     refreshes and is not cached, so it is recomputed per row x per frame; the result,
    //     like the row content, is suitable for caching to the Recache cycle.
    //   The cost plane eliminated by one patch = the per-visible-row-per-frame repetition of both walks (both legs of one judgment cached together).
    //
    
    
    //     Validate() 主动 Block 是正确防崩设计（宿主/签名/字段漂移即永不安装）。
    //
    //   1.7 host signature verification (metadata-only read + full IL walk;
    //     host assembly hash d55aa8e47fa3c546):
    
    
    //       RimWorld.SocialCardUtility::DrawPawnSituationLabel(Verse.Pawn,UnityEngine.Rect,Verse.Pawn)
    //           -> void   NAMES=[1:pawn|2:rect|3:selPawnForSocialInfo]
    
    //       RimWorld.SocialCardUtility::CheckRecache(Verse.Pawn) -> void  （frameCount 周期调 Recache）
    //       RimWorld.PawnUtility::IsKidnappedPawn(Verse.Pawn) -> bool  NAMES=[1:pawn]
    //       RimWorld.QuestUtility::GetAllQuestPartsOfType(bool) -> IEnumerable<!!0>  NAMES=[1:ongoingOnly]
    
    
    //       List<CachedSocialTabEntry>._version : int32（List<T> 私有字段，G6950/G6964 同款代际键）
    //
    
    //     GetPawnSituationLabel（131 条）：
    
    
    //               + FirstOrDefault(lambda)          ← 全任务×全部件遍历（行点名其二）
    //       余为 Dead/Destroyed/Slave/FactionLeader/RelationKindWith 的纯 Translate 拼接，
    //       方法体内无 Rand、无宿主字段写 ⇒ 状态不变时是 (pawn,fromPOV) 的纯函数。
    //       两笔遍历都在【本方法体】内，缓存命中即整体跳过，不是只消其中一笔。
    
    //       The patch targets GetPawnSituationLabel only; DrawPawnSituationLabel keeps drawing unchanged.
    //     CheckRecache（11 条）：cachedForPawn != sel || frameCount % N == 0 ⇒ call Recache。
    
    //       ⇒ cachedEntries._version is the exact Recache-generation key (the "Recache
    //         cycle"), not frameCount; no second patch class, so no multi-target pitfalls.
    //
    //   Mechanism ([HarmonyPrefix]+[HarmonyPostfix] single-target result cache):
    //     · Single patch target GetPawnSituationLabel(Pawn,Pawn). Invalidation key = cachedEntries' List._version
    //       （每次 Recache 必变）+ cachedForPawn 引用（切 pawn 保险）。代际变即整表清空。
    
    
    //       方法体（IsKidnappedPawn 全派系扫 + GetAllQuestPartsOfType 全任务遍历两笔都不执行）。
    //     · __state 在 Prefix/Postfix 间传递「本次是否放行」；Prefix 命中(return false)时
    //       Harmony 仍调 Postfix，__state=false 即不回写，无副作用。
    //     · fail-open：State null / Gate 假 / 反射句柄缺失 / 任一异常 / cachedEntries null ⇒
    
    //       （只写自有 Cache + 计数器），不碰 Rand/Log/Letter/Translate。
    //
    //   零行为变化论证（含边界，不夸大）：① 同一局面（pawn/fromPOV 不变、无绑架/外借/派系关系/
    //     奴隶/领袖事件）下，原版每次调用返回 (pawn,fromPOV) 的纯函数结果，缓存返回首次求得值
    //     ⇒ 逐位一致；② 绘制链路 DrawPawnSituationLabel 的 Truncate/Widgets.Label 完全不变；
    //     ③ 每次 Recache（切 pawn 或定期）自动失效，状态变化后下一个 Recache 周期由原版重算。
    //     ⚠ 残留差异面（behavior_risk = MEDIUM，如实登记、不宣称绝对零差异）：
    //       (a) 绑架/外借/派系关系/身份在 Recache 周期内变化时，原版逐帧反映标签、缓存版
    //           至下一个 Recache 才刷新（≤1 周期显示延迟）；(b) 多社交窗口并存时
    //           cachedForPawn 为全局静态单例，跨窗口切 pawn 会互相触发失效（退化为不命中，
    //           非错误结果）；(c) 缓存表以 Pawn 引用为键、每代际清空，若单周期内出现极多
    //           distinct (pawn,fromPOV) 组合则表短时增长（有界、周期末释放）。
    //       These three points are for acceptance review; this module does not claim them resolved.
    //
    //   Falsifiable checks:
    //     · 编译级：负对照 NEG_RC≠0；/deterministic+ 两次产物 sha256 逐字相同；反射见证
    //       产物 DLL 元数据真含 RimLean.G6979。
    //     · Validate 可失败锚点：policy≠v4 / 宿主≠V17 / Targets()≠1 /
    
    //       cachedEntries|cachedForPawn|List._version 缺失 / Prefix·Postfix 签名不符 /
    //       synthetic 成员出现 ⇒ Gate Block。
    //     · 行为级：① 同一局面下每行 situation label 文本补丁前后逐帧逐位一致；② 断言
    //       IsKidnappedPawn / GetAllQuestPartsOfType 每帧调用数降为每 Recache 周期一次；
    //       ③ 绑架/外借/派系状态变化后一个 Recache 周期内正确更新（延迟上限即一周期）；
    //       ④ 切 pawn / 定期 Recache 后首帧必重新放行原版；⑤ State off / 异常 / 句柄缺失
    //       ⇒ 全程 return true、行为等同原版。
    //
    //   门分类：[HarmonyPrefix]+[HarmonyPostfix] 带非平凡体 ⇒ 非 Passive 空壳；
    //     Postfix 无宿主写入语义（ObservationPostfix 形状）。真安装门 = Gate.Validate ->
    //     G6979.Validate() + Gate.CanUse(State). The manifest entry is supplied at integration.
    //
    //   Coexist check: no existing module targets GetPawnSituationLabel /
    //     DrawPawnSituationLabel / GetAllQuestPartsOfType (the modules that patch
    //     social tooltips hang GetSituation/LordTick or TooltipHandler::TipRegion,
    //     not this SocialCardUtility chain); the shared Core.cs coexistence table has
    //     no entry for PlayLog/SocialCardUtility => no existing-module coverage,
    //     no same-hang, no hand-off needed.
    // =====================================================================
    [LeanModule("G6979", "GetPawnSituationLabel kidnapped/quest scan eliminated by Recache-generation result cache (fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6979
    {
        public static ModuleState State;

        public const string ContractId = "G6979.D7.5.00028.situation-label-recache-cache.v1";

        public const string ContractDescription =
            "What (final D7.5 #L28 /  verbatim): GetPawnSituationLabel re-runs TWO walks\n" +
            "  for EVERY visible social-tab row on EVERY frame -- PawnUtility.IsKidnappedPawn\n" +
            "  (full all-faction kidnapped-list scan) and QuestUtility.GetAllQuestPartsOfType<\n" +
            "  QuestPart_LendColonistsToFaction>(true).FirstOrDefault (full quest x full quest-part\n" +
            "  type match) -- merely to decide one near-constant state 'is this pawn lent/kidnapped'.\n" +
            "  1.7 real IL (host assembly hash d55aa8e47fa3c546): both walks are IL and\n" +
            "  IL INSIDE this one method; there is no Rand and no host field write in the body,\n" +
            "  so with state unchanged the result is a pure function of (pawn, fromPOV). The final\n" +
            "  says the result is suitable for caching to the Recache cycle (G10). Named cost = the\n" +
            "  per-row-per-frame repetition of BOTH walks (one face, two legs of one judgment).\n" +
            "How: ONE [HarmonyPrefix]+[HarmonyPostfix] on GetPawnSituationLabel(Pawn,Pawn).\n" +
            "  Invalidation key = SocialCardUtility.cachedEntries List<T>._version (Recache always\n" +
            "  calls List.Sort -> _version++), plus cachedForPawn reference as a switch guard.\n" +
            "  On a generation change the whole table is cleared. Within a generation the first\n" +
            "  (pawn,fromPOV) call runs the original and Postfix stores the string; later calls\n" +
            "  hit the cache -> Prefix sets ref string __result and returns false, so the ENTIRE\n" +
            "  method body (both the kidnapped scan and the quest-part walk) is skipped, not half.\n" +
            "  __state carries 'passed through' between Prefix and Postfix; a cache hit (return\n" +
            "  false) still runs Postfix which then does nothing. fail-open covers State off /\n" +
            "  Gate false / probe miss / exception / null cachedEntries; Gate.Block on any fault.\n" +
            "  Zero host field writes. Single hang point avoids the multi-target parameter-name trap.\n" +
            "Equivalence: with state unchanged the original returns the same pure-function string\n" +
            "  each frame; the cache returns that first value. DrawPawnSituationLabel still runs\n" +
            "  its Truncate/Widgets.Label unchanged. Every Recache re-enables the original.\n" +
            "  Registered residual surface (behavior_risk MEDIUM, NOT claimed absolute zero):\n" +
            "  a state change inside one Recache cycle is reflected by the original frame-by-frame\n" +
            "  but by the cache only at the next Recache (<=1 cycle display lag); multi-window\n" +
            "  cachedForPawn is a global static so cross-window pawn switches just invalidate.\n" +
            "  Final acceptance is decided outside this module; the issue is NOT claimed fixed.\n" +
            "Coexist: precise anchor in live 407 .cs = 0 hits, Core.cs coexist table 0 (only\n" +
            "  M07,G1 -> BattleLog.ReduceToCapacity), live G2308/G2309/G2336 hang TipRegion not\n" +
            "  SocialCardUtility -> no 5.3 coverage, no same-hang collision.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / GetPawnSituationLabel+\n" +
            "  Recache signatures / cachedEntries+cachedForPawn+List._version / Prefix+Postfix\n" +
            "  signatures / synthetic absent) any mismatch => Block; reflection GetMethod uses\n" +
            "  explicit parameter-type arrays (G6967 AmbiguousMatchException lesson);\n" +
            "  any exception / State off => passthrough, never a bad short-circuit.\n" +
            "Boundary: isolated candidate; not deployed, no bookkeeping entry, no terminal state.\n";

        public const string CoveredEntries =
            "Covers one named cost row.\n" +
            "  Named cost (L28 verbatim): GetPawnSituationLabel's per-visible-row-per-frame full\n" +
            "  quest-part traversal (GetAllQuestPartsOfType LINQ) and full all-faction kidnapped-\n" +
            "  list scan, for one near-constant lent/kidnapped judgment. Elimination: ONE hang\n" +
            "  point GetPawnSituationLabel is the single root; both walks (IL / IL) are\n" +
            "  inside its body, so a cache hit skips the WHOLE body and BOTH walks are gone, not\n" +
            "  one leg only. Invalidation is keyed to the real Recache generation, not frameCount.\n" +
            "  Full-coverage caveat: the MEDIUM residual surfaces above are registered for the\n" +
            "  gate; THIS ISOLATED CANDIDATE does not claim the issue fixed.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "GetPawnSituationLabel_G6979_SYNTHETIC_zzz";

        private static readonly object Lock = new object();
        private static FieldInfo fCachedEntries, fListVersion, fCachedForPawn;
        private static bool resolved, resolveFailed;
        private static int boundVersion = int.MinValue;
        private static object boundForPawn;
        private static readonly Dictionary<Key, string> Cache = new Dictionary<Key, string>(KeyCmp.Instance);
        private static long calls, hits, misses, faults;
        // Probe slot 538: sampled in Prefix (gated by Probe.S2SlotsReady).
        private const int Slot = 535;

        private sealed class Key
        {
            public readonly Pawn A, B;
            public Key(Pawn a, Pawn b) { A = a; B = b; }
        }

        private sealed class KeyCmp : IEqualityComparer<Key>
        {
            public static readonly KeyCmp Instance = new KeyCmp();
            public bool Equals(Key x, Key y) { return ReferenceEquals(x.A, y.A) && ReferenceEquals(x.B, y.B); }
            public int GetHashCode(Key k)
            { return RuntimeHelpers.GetHashCode(k.A) * 397 ^ RuntimeHelpers.GetHashCode(k.B); }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(SocialCardUtility), "GetPawnSituationLabel",
                new Type[] { typeof(Pawn), typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(SocialCardUtility)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(string)) return new MethodBase[0];
            if (t.GetParameters().Length != 2) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // No bare catch: every caller (Prefix/Postfix try, or Core.cs Validate invoke) owns
        // the fault path. Field-by-name lookup cannot raise AmbiguousMatchException (fields
        // have no overloads); GetMethod below always carries explicit parameter-type arrays.
        private static bool EnsureResolved()
        {
            if (resolved) return true;
            if (resolveFailed) return false;
            fCachedEntries = AccessTools.Field(typeof(SocialCardUtility), "cachedEntries");
            fCachedForPawn = AccessTools.Field(typeof(SocialCardUtility), "cachedForPawn");
            if (fCachedEntries == null || fCachedForPawn == null) { resolveFailed = true; return false; }
            object list = fCachedEntries.GetValue(null);
            if (list == null) { resolveFailed = true; return false; }
            fListVersion = AccessTools.Field(list.GetType(), "_version");
            if (fListVersion == null) { resolveFailed = true; return false; }
            resolved = true;
            return true;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6979 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6979 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6979 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo lbl = AccessTools.Method(typeof(SocialCardUtility), "GetPawnSituationLabel",
                new Type[] { typeof(Pawn), typeof(Pawn) });
            if (lbl == null || lbl.ReturnType != typeof(string) || !lbl.IsStatic)
                return "G6979 anchor fail: GetPawnSituationLabel(Pawn,Pawn) drifted, Block.";
            MethodInfo rec = AccessTools.Method(typeof(SocialCardUtility), "Recache",
                new Type[] { typeof(Pawn) });
            if (rec == null || rec.ReturnType != typeof(void) || !rec.IsStatic)
                return "G6979 anchor fail: SocialCardUtility::Recache(Pawn) drifted, Block.";
            if (!EnsureResolved())
                return "G6979 anchor fail: cachedEntries/_version/cachedForPawn missing, Block.";
            MethodInfo pre = typeof(G6979).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(Pawn), typeof(Pawn), typeof(string).MakeByRefType(), typeof(bool).MakeByRefType() }, null);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6979 anchor fail: Prefix signature.";
            MethodInfo post = typeof(G6979).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(Pawn), typeof(Pawn), typeof(string), typeof(bool) }, null);
            if (post == null || post.ReturnType != typeof(void)) return "G6979 anchor fail: Postfix signature.";
            if (AccessTools.Method(typeof(SocialCardUtility), SyntheticMember, new Type[0]) != null)
                return "G6979 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, Pawn fromPOV, ref string __result, ref bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object list = fCachedEntries.GetValue(null);
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int ver = (int)fListVersion.GetValue(list);
                object forPawn = fCachedForPawn.GetValue(null);
                Key k = new Key(pawn, fromPOV);
                lock (Lock)
                {
                    if (ver != boundVersion || !ReferenceEquals(forPawn, boundForPawn))
                    {
                        boundVersion = ver;
                        boundForPawn = forPawn;
                        Cache.Clear();
                    }
                    string cached;
                    if (Cache.TryGetValue(k, out cached))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        __result = cached;
                        return false;
                    }
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    __state = true;
                    return true;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6979.SituationLabelCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, Pawn fromPOV, string __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!__state) return;
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) return;
                object list = fCachedEntries.GetValue(null);
                if (list == null) return;
                int ver = (int)fListVersion.GetValue(list);
                object forPawn = fCachedForPawn.GetValue(null);
                lock (Lock)
                {
                    if (ver != boundVersion || !ReferenceEquals(forPawn, boundForPawn))
                    {
                        boundVersion = ver;
                        boundForPawn = forPawn;
                        Cache.Clear();
                    }
                    Cache[new Key(pawn, fromPOV)] = __result;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6979.SituationLabelCache.Postfix/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            lock (Lock) { Cache.Clear(); boundVersion = int.MinValue; boundForPawn = null; }
            calls = hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G6979 情境标签缓存: 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜已解析=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            lock (Lock)
            {
                return "G6979 situation-label cache: calls=" + calls + ", hits=" + hits +
                       ", misses=" + misses + ", faults=" + faults + ", resolved=" + resolved +
                       ", boundVersion=" + boundVersion + ", cache=" + Cache.Count;
            }
        }
    }
}
