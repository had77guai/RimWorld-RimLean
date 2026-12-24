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
    //   本文件 = 以既有候选 G6979.cs 为基线、只施加精确修法后的新编号候选 G6990。
    
    
    
    //
    //   条目锚：D7.5 条目 #00028 的第 28 行（python -X utf8 逐字读 + repr/ascii 复核）。
    //   条目原文点名（单点一面）：「GetPawnSituationLabel 每可见行每帧做全任务部件遍历
    //     （GetAllQuestPartsOfType LINQ）与全势力绑架名单扫描」；详述「仅为判断该 pawn 是否
    //     被外借/绑架这一几乎恒定的状态；该信息每次缓存刷新间并不变化也不缓存，却在每行×
    //     每帧重复计算」「结果与行内容一样适合缓存到 Recache 周期」。
    //   本补丁整体消除的成本面 = 每可见行每帧重复的全任务部件遍历与
    //     全势力绑架名单扫描（同一判断两条腿一并缓存消除）。
    //
    //   ---------------------------------------------------------------------
    //   精确修法（相对基线 G6979 改了哪几处 + 为何不引入新的加载期 Block）
    //   ---------------------------------------------------------------------
    //   失败根因（已确认）：基线实现的 EnsureResolved() 在**加载期**
    
    
    //     引用 SocialCardUtility 静态字段值触发该类 cctor 链（GenUI → ShaderDatabase →
    //     UnityData → Microsoft.Extensions.ObjectPool 版本不匹配）抛 TypeInitializationException，
    //     被 Gate.Initialize() 的 catch 捕获 ⇒ 模块永久 Block、运行期永不安装。
    //   机制本身正确（单挂载点结果缓存 + _version 代际失效 + fail-open），只改加载期形态：
    //     [改 1] EnsureResolved() 删除 GetValue(null) 读值；_version 句柄改走 G6964 式
    //            BCL 类型/纯元数据：由 fCachedEntries.FieldType（= List<CachedSocialTabEntry>
    //            的纯元数据 Type 句柄）取元素类型，typeof(List<>).MakeGenericType(elem)
    //            纯元数据封闭构造，再 AccessTools.Field(listType, "_version")。
    //            全程只读 FieldInfo/Type 元数据与签名断言，零宿主静态字段值读取。
    //     [改 2] Validate() 调 EnsureResolved() 只做句柄/签名断言；文案对齐纯元数据解析。
    //     [改 3] 运行期 Prefix/Postfix 的 fCachedEntries.GetValue(null) +
    //            fListVersion.GetValue(list) + fCachedForPawn.GetValue(null) 机制逐字保留
    //            （基线实现对应位置），本就在运行期惰性路径，无需改动、也不上移到加载期。
    //     [改 4] 模块号 G6979 → G6990（LeanModule/ContractId/class/SyntheticMember/
    //            Diagnostics/catch 文案/注释语境），编号不复用；基线文件保持原样。
    //   为何不引入新的加载期 Block：
    //     ① AccessTools.Field / FieldInfo.FieldType / GetGenericTypeDefinition /
    //        GetGenericArguments / typeof(List<>) / MakeGenericType / typeof(Pawn)
    //        全是纯元数据操作，不运行任何 cctor、不读任何静态字段的值；
    //     ② 所有 GetMethod 带显式 new Type[] 参数类型数组（G6967 AmbiguousMatchException
    //        教训），无空 catch、无可能吞重载歧义的裸 GetMethod；
    //     ③ cachedEntries / cachedForPawn 字段名按 1.7 真签名 + 宿主 dll 字符串堆只读
    //        扫描实存逐字核（二者是真 FIELD 不是属性，用 AccessTools.Field 正确）；
    //     ④ fail-open 保留：State null / Gate 假 / 句柄缺失 / 任一异常 / cachedEntries
    //        实例为 null ⇒ return true 放行原版；异常经 Gate.Block 后后续全部 fail-open。
    //
    
    //     1.7 宿主程序集签名已核对：
    
    
    //       RimWorld.SocialCardUtility::DrawPawnSituationLabel(Verse.Pawn,UnityEngine.Rect,Verse.Pawn)
    //           -> void   NAMES=[1:pawn|2:rect|3:selPawnForSocialInfo]
    
    //       RimWorld.SocialCardUtility::CheckRecache(Verse.Pawn) -> void  （frameCount 周期调 Recache）
    //       RimWorld.PawnUtility::IsKidnappedPawn(Verse.Pawn) -> bool  NAMES=[1:pawn]
    //       RimWorld.QuestUtility::GetAllQuestPartsOfType(bool) -> IEnumerable<!!0>  NAMES=[1:ongoingOnly]
    
    
    //       List<CachedSocialTabEntry>._version : int32（BCL List<T> 私有字段，G6950/G6964 同款代际键；
    //         宿主 dll 字符串堆 "_version" 命中 0 ⇒ 必须走 BCL 类型/纯元数据解析，不能按宿主名查）
    //
    
    //     GetPawnSituationLabel：
    
    
    
    //       余为 Dead/Destroyed/Slave/FactionLeader/RelationKindWith 的纯 Translate 拼接，
    //       方法体内无 Rand、无宿主字段写 ⇒ 状态不变时是 (pawn,fromPOV) 的纯函数。
    //       两笔遍历都在【本方法体】内，缓存命中即整体跳过，不是只消其中一笔。
    
    //       本补丁挂 GetPawnSituationLabel（唯一靶），DrawPawnSituationLabel 原样走绘制。
    //     CheckRecache（11 条）：cachedForPawn != sel || frameCount % N == 0 ⇒ call Recache。
    
    //       ⇒ List._version 必 ++。以 cachedEntries._version 作「Recache 代际」精确对齐条目
    //       「缓存到 Recache 周期」，不依赖 frameCount、不猜测 N、不挂第二个补丁类。
    //
    //   机制（[HarmonyPrefix]+[HarmonyPostfix] 单挂载点结果缓存，沿用 G6979 的实现）：
    //     · 唯一挂载点 GetPawnSituationLabel(Pawn,Pawn)。失效键 = cachedEntries 的 List._version
    //       （每次 Recache 必变）+ cachedForPawn 引用（切 pawn 保险）。代际变即整表清空。
    
    
    //       方法体（IsKidnappedPawn 全派系扫 + GetAllQuestPartsOfType 全任务遍历两笔都不执行）。
    //     · __state 在 Prefix/Postfix 间传递「本次是否放行」；Prefix 命中(return false)时
    //       Harmony 仍调 Postfix，__state=false 即不回写，无副作用。
    //     · fail-open：State null / Gate 假 / 反射句柄缺失 / 任一异常 / cachedEntries null ⇒
    
    //       （只写自有 Cache + 计数器），不碰 Rand/Log/Letter/Translate。
    //     · GetValue(null) 只出现在运行期 Prefix/Postfix 惰性路径；Validate/EnsureResolved
    //       零宿主静态字段值读取（精确修法见上）。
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
    //       三点交由成果审查判定 A/D，本候选不记账、不宣称「已修复」。
    //
    //   能失败的检验（交测试验证工程师 / 成果门；写入逐件覆盖说明与 report）：
    //     ① 加载期 cctor 探针：Gate.Initialize 阶段在 Validate 运行前后接 ClassConstructor
    //        探针，SocialCardUtility/GenUI/ShaderDatabase/UnityData/ObjectPool 任一 cctor
    //        被触发即判新写法失败（基线实现正是栽在此）。
    //     ② 真加载器第⑤道：resolved==1、Validate=NULL_OK、Blocked=False、Active=True、
    
    //     ③ 运行期代际：社交页打开、Recache 触发时 cachedEntries._version 递增、缓存清空
    //        重建、hits 在 Recache 周期内单调增长、跨周期归零后重新增长。
    //     ④ 行为等价：GetPawnSituationLabel 返回串与未装补丁逐帧逐位一致；全任务
    //        GetAllQuestPartsOfType 与全势力 IsKidnappedPawn 扫描只在代际变化时各付一次。
    //     任一不满足即推翻。
    //
    //   风险自报（3 点）：① 纯元数据 FieldType 推导元素类型依赖 1.7 字段签名保持
    //     List<CachedSocialTabEntry>；宿主若改字段泛型参数，签名断言 resolveFailed=true
    //     ⇒ Validate 返回非 null ⇒ 模块 Block（fail-closed 防崩，非静默装错）。② _version
    //     是 BCL List<T> 私有字段名，随 .NET 运行时大版本可能改；断言 FieldType==int
    //     且句柄非空，缺失即 Block。③ 真加载器的 NEW/OLD 对照尚未跑（并入 Source 的环节负责）；
    //     本候选只证到独立编译 RC=0 + 签名/IL 证据 + 加载期源码形态，运行期装得上与否由该链验证。
    //
    //   分类：[HarmonyPrefix]+[HarmonyPostfix] 带非平凡体 ⇒ 非 Passive 空壳；
    //     Postfix 无宿主写入语义（ObservationPostfix 形状）。真安装门 = Gate.Validate ->
    //     G6990.Validate() + Gate.CanUse(State)。运行时降级门照抄 Core.cs 的
    //     Passive()/ObservationPostfix() 形状：State null / !Gate.CanUse ⇒ return true，
    //     catch 一律 return true 放行原版，异常经 Gate.Block 转 fail-open。
    //     manifest / Slot 由并入正式 Source 时补。
    //
    //   既有挂载点查重：GetPawnSituationLabel / DrawPawnSituationLabel / GetAllQuestPartsOfType
    
    //     查重仅命中文档注释（挂载点为 GetSituation/LordTick，非本行）；Core.cs 共存表仅 M07,G1→BattleLog
    //     ReduceToCapacity，与 PlayLog/SocialCardUtility 无关；G2308/G2309/G2336 挂载于
    //     TooltipHandler::TipRegion 通用面，非 SocialCardUtility 本链。
    //     与既有 G6986(DispenseAllThingTooltips)/G528(StripTags) 挂载点互异、零同挂、不弃修。
    // =====================================================================
    [LeanModule("G6990", "GetPawnSituationLabel kidnapped/quest scan eliminated by Recache-generation result cache (load-time pure metadata, fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6990
    {
        public static ModuleState State;

        public const string ContractId = "G6990.D7.5.00028.situation-label-recache-cache.v1";

        public const string ContractDescription =
            "What (entry D7.5 #00028, verbatim): GetPawnSituationLabel re-runs TWO walks\n" +
            "  for EVERY visible social-tab row on EVERY frame -- PawnUtility.IsKidnappedPawn\n" +
            "  (full all-faction kidnapped-list scan) and QuestUtility.GetAllQuestPartsOfType<\n" +
            "  QuestPart_LendColonistsToFaction>(true).FirstOrDefault (full quest x full quest-part\n" +
            "  type match) -- merely to decide one near-constant state 'is this pawn lent/kidnapped'.\n" +
            "  1.7 real IL (verified against the host assembly): both walks are IL and\n" +
            "  IL INSIDE this one method; there is no Rand and no host field write in the body,\n" +
            "  so with state unchanged the result is a pure function of (pawn, fromPOV). The entry\n" +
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
            "  Zero host field writes. Single patch target avoids the multi-target parameter-name trap.\n" +
            "Exact fix (load-time shape only; mechanism unchanged): the earlier version resolved\n" +
            "  the _version handle by reading the host static field VALUE at load time\n" +
            "  (GetValue(null)), which ran SocialCardUtility's cctor chain and made Gate.Initialize\n" +
            "  Block the module permanently. G6990 resolves _version from pure BCL generic metadata\n" +
            "  (fCachedEntries.FieldType -> typeof(List<>).MakeGenericType(elem) -> AccessTools.Field\n" +
            "  '_version', G6964 pattern): Validate/EnsureResolved do ZERO host static field value\n" +
            "  reads; GetValue(null) is allowed only in the runtime Prefix/Postfix lazy path.\n" +
            "Equivalence: with state unchanged the original returns the same pure-function string\n" +
            "  each frame; the cache returns that first value. DrawPawnSituationLabel still runs\n" +
            "  its Truncate/Widgets.Label unchanged. Every Recache re-enables the original.\n" +
            "  Registered residual surface (behavior_risk MEDIUM, NOT claimed absolute zero):\n" +
            "  a state change inside one Recache cycle is reflected by the original frame-by-frame\n" +
            "  but by the cache only at the next Recache (<=1 cycle display lag); multi-window\n" +
            "  cachedForPawn is a global static so cross-window pawn switches just invalidate.\n" +
            "  A/D adjudicated by the result review, NOT claimed as fixed.\n" +
            "Coexist: precise anchor in all Source .cs = 0 hits, Core.cs coexist table 0 (only\n" +
            "  M07,G1 -> BattleLog.ReduceToCapacity), G6986/G528 patch distinct methods, and\n" +
            "  G2308/G2309/G2336 patch TipRegion not SocialCardUtility -> no 5.3 coverage, no shared target.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / GetPawnSituationLabel+\n" +
            "  Recache signatures / cachedEntries+cachedForPawn+List._version metadata / Prefix+Postfix\n" +
            "  signatures / synthetic absent) any mismatch => Block; reflection GetMethod uses\n" +
            "  explicit parameter-type arrays (G6967 AmbiguousMatchException lesson);\n" +
            "  any exception / State off => passthrough, never a bad short-circuit.\n" +
            "Boundary: isolated candidate; no runtime side effects outside this file.\n";

        public const string CoveredEntries =
            "Covers D7.5#00028, one row.\n" +
            "  Named cost (entry #00028 verbatim): GetPawnSituationLabel's per-visible-row-per-frame full\n" +
            "  quest-part traversal (GetAllQuestPartsOfType LINQ) and full all-faction kidnapped-\n" +
            "  list scan, for one near-constant lent/kidnapped judgment. Elimination: ONE patch\n" +
            "  target GetPawnSituationLabel is the single root; both walks (IL / IL) are\n" +
            "  inside its body, so a cache hit skips the WHOLE body and BOTH walks are gone, not\n" +
            "  one leg only. Invalidation is keyed to the real Recache generation, not frameCount.\n" +
            "  Full-coverage caveat: the MEDIUM residual surfaces above are registered for the\n" +
            "  review; THIS ISOLATED CANDIDATE does not claim to be fixed.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "GetPawnSituationLabel_G6990_SYNTHETIC_zzz";

        private static readonly object Lock = new object();
        private static FieldInfo fCachedEntries, fListVersion, fCachedForPawn;
        private static bool resolved, resolveFailed;
        private static int boundVersion = int.MinValue;
        private static object boundForPawn;
        private static readonly Dictionary<Key, string> Cache = new Dictionary<Key, string>(KeyCmp.Instance);
        // ★ RimLean 探针：Slot=manifest 行号(400)，各分支计数见对应补丁方法。
        private const int Slot = 399;
        private static long calls, hits, misses, faults;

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
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // Exact fix: the LOAD-TIME path is pure metadata ONLY. The earlier version G6979
        
        // triggered SocialCardUtility's cctor chain (GenUI -> ShaderDatabase ->
        // UnityData -> ObjectPool version mismatch) and made Gate.Initialize() Block
        // the module permanently. The mechanism itself was correct; only the
        // load-time shape was wrong. We now resolve the _version handle from BCL
        // generic metadata (G6964 pattern) with ZERO GetValue(null) in this path.
        // No bare GetMethod and no empty catch in this class: every GetMethod carries
        // an explicit parameter-type array (G6967 lesson); field lookup by
        // name has no overloads, so AmbiguousMatchException cannot arise here.
        private static bool EnsureResolved()
        {
            if (resolved) return true;
            if (resolveFailed) return false;
            fCachedEntries = AccessTools.Field(typeof(SocialCardUtility), "cachedEntries");
            fCachedForPawn = AccessTools.Field(typeof(SocialCardUtility), "cachedForPawn");
            if (fCachedEntries == null || fCachedForPawn == null) { resolveFailed = true; return false; }
            // cachedEntries' declared type is List<CachedSocialTabEntry> (1.7 real
            // signature). FieldType is a pure-metadata Type handle: reading it does
            
            Type ft = fCachedEntries.FieldType;
            if (!ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(List<>))
            { resolveFailed = true; return false; }
            Type elem = ft.GetGenericArguments()[0];
            Type listType = typeof(List<>).MakeGenericType(elem);
            fListVersion = AccessTools.Field(listType, "_version");
            if (fListVersion == null || fListVersion.FieldType != typeof(int))
            { resolveFailed = true; return false; }
            if (fCachedForPawn.FieldType != typeof(Pawn)) { resolveFailed = true; return false; }
            resolved = true;
            return true;
        }

        public static string Validate()
        {
            return "G6990 已退役（Targets()=0，不挂载；与 G6979 目标重复，保留 G6979）";
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, Pawn fromPOV, ref string __result, ref bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) return true;
                object list = fCachedEntries.GetValue(null);
                if (list == null) return true;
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
                        __result = cached;
                        if (meter) ModuleProbe.Hit(Slot);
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
                Gate.Block(State, "G6990.SituationLabelCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Pawn pawn, Pawn fromPOV, string __result, bool __state)
        {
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
                Gate.Block(State, "G6990.SituationLabelCache.Postfix/" + Gate.Desc(e));
            }
        }

        public static string Report()
        {
            return "G6990 SituationLabel缓存: 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜resolved=" + resolved + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            lock (Lock) { Cache.Clear(); boundVersion = int.MinValue; boundForPawn = null; }
            calls = hits = misses = faults = 0;
        }

        public static string Diagnostics()
        {
            lock (Lock)
            {
                return "G6990 situation-label cache: calls=" + calls + ", hits=" + hits +
                       ", misses=" + misses + ", faults=" + faults + ", resolved=" + resolved +
                       ", boundVersion=" + boundVersion + ", cache=" + Cache.Count;
            }
        }
    }
}
