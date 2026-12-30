using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //
    //   成本锚：#L59（逐字读 + repr/ascii 复核）。
    //   成本面逐字记载（单点一面）：「DateNotifierTick 每游戏 tick 全量重算季节与时区
    //     （FindPlayerHomeWithMinTimezone 全图扫描+LongLatOf 三角函数+GenDate.Season），
    //     而季节 900000 ticks（15 游戏日）才变化一次」；详述「早退判断建立在『先算完整结果』
    //     之后而非按 tick 间隔跳过」「季节每 15 天…时区/主地图近乎不变，纯数学开销每 tick
    //     重复支付…属每 tick 恒定冗余支出」。本模块要整体消除的成本面=
    //     「DateNotifierTick 每 tick 全量重算季节/时区的重复数学开销（结果缓存 + 边界 tick 早退）」。
    //
    
    
    //     ⛔ 探针槽位为下方私有常量 Slot，不自带清单草案。
    //     Validate() 主动 Block 是正确防崩设计（宿主/签名/字段漂移即永不安装）。
    //
    //   1.7 宿主签名核对（PEReader 纯元数据 + IL 逐条核对，
    //     宿主签名与 IL 逐条对照）：
    //       RimWorld.DateNotifier::DateNotifierTick() -> Void  实例 无参
    //       RimWorld.DateNotifier::FindPlayerHomeWithMinTimezone() -> Verse.Map  实例 无参
    //       RimWorld.GenDate::Season(int64,float32,float32) -> RimWorld.Season
    
    
    //       RimWorld.GenDate::TicksPerSeason : int32（public const）
    //       Verse.Find::get_Maps() -> List<Verse.Map> / get_TickManager() -> TickManager
    //         / get_WorldGrid() -> RimWorld.Planet.WorldGrid
    //       Verse.TickManager::get_TicksAbs() -> int32
    //       Verse.Map::get_IsPlayerHome() -> bool / get_Tile() -> RimWorld.Planet.PlanetTile
    //       RimWorld.Planet.WorldGrid::LongLatOf(RimWorld.Planet.PlanetTile) -> UnityEngine.Vector2
    //       System.Collections.Generic.List<Map>._version : int32（G6950 同款失效键）
    //
    
    
    
    
    
    //       ⇒ 季节不变时整个方法体**无任何玩家可见副作用**（不写信/不弹消息/不读 Rand/不 Notify）。
    //     GenDate::Season(long,float,float) -> YearPercent(absTicks,longitude) -> GetReportedSeason(..,lat)，
    //       是 (absTicks,latitude,longitude) 的纯函数；给定固定 lat/lon 季节随 absTicks 周期变化。
    
    //       （零收益先例）：DateNotifierTick 每 game tick 恰调用一次，同帧 memo 命中恒 0 = 零收益。
    //       本补丁改用**跨 tick 边界门**（结果缓存 + 按真实状态变化失效），非帧 memo。
    //
    //   机制（[HarmonyPrefix]+[HarmonyPostfix] 边界门结果缓存，单一挂载点 DateNotifierTick）：
    //     · 失效键 = ① 季节边界 absTick（真实状态变化：时间推进，由 GenDate.Season forward-probe
    
    //       List._version + Count（真实状态变化：地图增删/主地图候选集变化）。
    //     · 边界窗口外的 tick：Prefix 只做 O(1) 廉价判定（TicksAbs / _version / Count），
    //       命中即 return false **整体跳过方法体**（全图扫描+三角+Season 全部不执行）；
    //       因季节确定未变、原版本就早退且无副作用 ⇒ 零行为变化。
    //     · 放行 tick（首装 / 边界窗口 / 地图集变化）：放行原版完整计算（含季节切换的
    //       来信/消息/lastSeason 写入）；Postfix 只读地复刻 FindPlayerHomeWithMinTimezone
    //       取主地图经纬度，forward-probe 下一个季节切换 tick，设 nextEvalTick=边界-2（保守提前
    //       放行窗口保证切换 tick 必落在窗口内由原版精确执行）。
    //     · fail-open：State null / Gate 假 / 反射句柄缺失 / 任一异常 / 无 player home ⇒
    
    //       （只写自有缓存 + 计数器），不碰 Rand/Log/Letter/Message。
    //
    //   零行为变化论证（含边界，不夸大）：① 中间 tick 跳过的是「季节不变时本就无副作用」的
    
    //     季节切换的精确 tick 由原版自己判定与发信；③ forward-probe 直接用宿主 GenDate.Season，
    //     不自行重算季节、不自行写 season；④ 地图集结构变化立即失效重算。
    //     ⚠ 残留差异面（behavior_risk = MEDIUM，如实登记、不宣称绝对零差异）：
    //       (a) 若某 map 在 Find.Maps 列表结构不变前提下「原地翻转 IsPlayerHome」或改 Tile，
    //           _version/Count 不触发 ⇒ 边界可能过期（主地图经度漂移）；(b) 中间 tick 不再写
    //           lastSeason 的同值（若有 mod 反射监视该字段写入次数）；(c) 极地 latitude 下
    //           GetReportedSeason 返回恒定 PermanentSummer/Winter，forward-probe 判为永不过期、
    //           仅靠地图集失效重算。三点均留待成果验收判定，本模块不下结论。
    //
    //   能失败的检验（交测试验证环节）：
    //     · 编译级：负对照 NEG_RC≠0；/deterministic+ 两次产物 sha256 逐字相同；反射见证
    //       产物 DLL 元数据真含 RimLean.G6964。
    //     · Validate 可失败锚点：policy≠v4 / 宿主≠V17 / Targets()≠1 / Season(long,float,float)
    //       或 TimeZoneAt(float) 或 TicksPerSeason 或 List<Map>._version 缺失 / Prefix·Postfix
    //       签名不符 / synthetic 成员出现 ⇒ Gate Block。
    //     · 行为级：① 固定 TicksAbs 与地图集合，缓存版与原版在 900000 tick 窗口内逐 tick 的
    //       season/timezone 返回序列完全相等；② 季节切换边界 tick 因缓存未失效而漏切换（来信/
    //       消息/lastSeason 缺失）⇒ 失败；③ 建/弃殖民地（Find.Maps._version 变）后首 tick 必
    //       重新放行原版；④ 极地恒定季节地图 forward-probe 返回永不过期但地图变更后重算；
    //       ⑤ State off / 异常 / 句柄缺失 ⇒ 全程 return true、行为等同原版。
    //
    //   门分类：[HarmonyPrefix]+[HarmonyPostfix] 带非平凡体 ⇒ 非 Passive 空壳；
    //     实际安装判定 = Gate.Validate -> G6964.Validate() + Gate.CanUse(State)。
    //   清单 / Slot 由整体合并时统一维护；本候选不激活、不声明额外槽位常量。
    //
    //   既有挂载点查重：DateNotifierTick / FindPlayerHomeWithMinTimezone / GenDate::Season /
    //     TimeZoneAt 在源码 403 个 .cs 精确方法级挂载点 0 命中、Core.cs 共存表 0 命中、
    //     ModuleProbe 清单 19 件 G69xx（G6901..G6950）0 命中 ⇒ 无既有覆盖、无同挂载目标。
    //     SimpleCurve/GenDate 在 G1335/G1567/G1569 等是别的成本面（秋色/太阳曲线）IL 注释，非本链。
    // =====================================================================
    [LeanModule("G6964", "DateNotifierTick season/timezone full recompute eliminated by boundary-gated result cache (fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6964
    {
        public static ModuleState State;

        public const string ContractId = "G6964.D1.2.00059.datenotifier-boundary-cache.v1";

        public const string ContractDescription =
            "What (#L59 verbatim): DateNotifierTick re-walks the whole\n" +
            "  season/timezone chain EVERY game tick (FindPlayerHomeWithMinTimezone full-map scan\n" +
            "  + LongLatOf trig + GenDate.Season) before the beq early-exit, while the season only\n" +
            "  changes every 900000 ticks. 1.7 real IL (host sha16 d55aa8e47fa3c546):\n" +
            "  DateNotifierTick computes home map -> 2x LongLatOf -> GenDate.Season(TicksAbs,lat,lon)\n" +
            "  -> beq lastSeason (equal => early return, NO side effect); GenDate::Season is a pure\n" +
            "  function of (absTicks, latitude, longitude). Named cost = the per-tick redundant\n" +
            "  full recomputation. NOT a frame memo (that would be zero-hit, see G6940):\n" +
            "  DateNotifierTick is called exactly once per game tick.\n" +
            "How: ONE [HarmonyPrefix]+[HarmonyPostfix] on DateNotifierTick. Boundary-gated result\n" +
            "  cache: invalidation key = (next season-boundary absTick via GenDate.Season forward-\n" +
            "  probe, Find.Maps List._version + Count). Outside the boundary window Prefix does O(1)\n" +
            "  checks then returns false -> the ENTIRE method body (full-map scan + trig + Season)\n" +
            "  is skipped; the season is proven unchanged so skipping is behavior-neutral (original\n" +
            "  early-exits with no side effect). Pass-through tick lets the original run its full\n" +
            "  computation (letters/messages/lastSeason) and Postfix re-probes the next boundary\n" +
            "  (read-only replica of FindPlayerHomeWithMinTimezone using Find.Maps/WorldGrid/GenDate),\n" +
            "  setting nextEvalTick = boundary - 2 (conservative window guarantees the exact switch\n" +
            "  tick is executed by the original). fail-open covers State off / Gate false / probe\n" +
            "  miss / exception / no player home; Gate.Block on any fault. Zero host field writes.\n" +
            "Equivalence: skipped ticks are exactly the ones where the original would early-return\n" +
            "  with zero visible effect; every season switch still runs through the original.\n" +
            "  Registered residual surface (behavior_risk MEDIUM, NOT claimed absolute zero): a\n" +
            "  map flipping IsPlayerHome/Tile in place without changing Find.Maps list structure\n" +
            "  would not trip the _version gate; the skipped same-value lastSeason write; polar\n" +
            "  permanent-season latitude. Kept as open judgment items, NOT claimed fixed.\n" +
            "Coexist: precise anchor in live 403 .cs = 0 hits, Core.cs coexist table 0, live 19\n" +
            "  G69xx modules 0 -> no existing coverage, no same-target collision.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / Season+TimeZoneAt+TicksPerSeason\n" +
            "  + List<Map>._version present / Prefix+Postfix signatures / synthetic absent) any\n" +
            "  mismatch => Block; any exception / State off => passthrough, never a bad short-circuit.\n" +
            "Boundary: standalone candidate; no deployment or runtime activation.\n";

        public const string CoveredEntries =
            "Covers #00059 (#L59), one row.\n" +
            "  Named cost (L59 verbatim): DateNotifierTick's per-tick full recompute of season/\n" +
            "  timezone (FindPlayerHomeWithMinTimezone full-map scan + LongLatOf trig + GenDate.\n" +
            "  Season) although the season changes only every 900000 ticks. Elimination: the\n" +
            "  boundary-gated cache skips the WHOLE method body on every non-boundary tick (the\n" +
            "  full-map scan, the trig and Season are all gone, not half). One patch target\n" +
            "  RimWorld.DateNotifier::DateNotifierTick is the single root; FindPlayerHomeWith\n" +
            "  MinTimezone / LongLatOf / GenDate.Season are internal steps of the same chain.\n" +
            "  Full-coverage caveat: the MEDIUM residual surfaces above remain open for review;\n" +
            "  THIS STANDALONE CANDIDATE does not claim fixed.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "DateNotifierTick_G6964_SYNTHETIC_zzz";
        private const long GuardTicks = 2;

        private static readonly object Lock = new object();
        private static FieldInfo fListVersion;
        private static bool resolved, resolveFailed;
        private static bool Have;
        private static int boundVersion = int.MinValue;
        private static int boundCount = -1;
        private static long nextEvalTick;
        [ThreadStatic] private static bool passthrough;
        private static long calls, hits, builds, faults;
        // ★ RimLean 专用探针：Slot=模块清单行号(396)，计数点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 393;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(DateNotifier), "DateNotifierTick", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(DateNotifier)) return new MethodBase[0];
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
                fListVersion = AccessTools.Field(typeof(List<Map>), "_version");
                resolved = (fListVersion != null);
                if (!resolved) resolveFailed = true;
                return resolved;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6964", e); resolveFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6964 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6964 validated only on host gen 1.7";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6964 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo season = AccessTools.Method(typeof(GenDate), "Season",
                new Type[] { typeof(long), typeof(float), typeof(float) });
            if (season == null || season.ReturnType != typeof(Season) || !season.IsStatic)
                return "G6964 anchor fail: GenDate::Season(long,float,float) drifted, Block.";
            MethodInfo tz = AccessTools.Method(typeof(GenDate), "TimeZoneAt", new Type[] { typeof(float) });
            if (tz == null || tz.ReturnType != typeof(int) || !tz.IsStatic)
                return "G6964 anchor fail: GenDate::TimeZoneAt(float) drifted, Block.";
            if (AccessTools.Field(typeof(GenDate), "TicksPerSeason") == null)
                return "G6964 anchor fail: GenDate.TicksPerSeason missing, Block.";
            if (!EnsureResolved())
                return "G6964 anchor fail: List<Map>._version missing, Block.";
            MethodInfo pre = typeof(G6964).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6964 anchor fail: Prefix signature.";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 1 || pp[0].ParameterType != typeof(DateNotifier))
                return "G6964 anchor fail: Prefix not (DateNotifier)->bool.";
            MethodInfo post = typeof(G6964).GetMethod("Postfix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (post == null || post.ReturnType != typeof(void)) return "G6964 anchor fail: Postfix signature.";
            ParameterInfo[] op = post.GetParameters();
            if (op.Length != 1 || op[0].ParameterType != typeof(DateNotifier))
                return "G6964 anchor fail: Postfix not (DateNotifier)->void.";
            if (AccessTools.Method(typeof(DateNotifier), SyntheticMember, new Type[0]) != null)
                return "G6964 anchor fail: synthetic member found, detector broken, Block.";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(DateNotifier __instance)
        {
            passthrough = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) { passthrough = true; if (meter) ModuleProbe.Miss(Slot); return true; }
                long t = Find.TickManager.TicksAbs;
                List<Map> maps = Find.Maps;
                int ver = -1, cnt = -1;
                if (maps != null)
                {
                    ver = (int)fListVersion.GetValue(maps);
                    cnt = maps.Count;
                }
                lock (Lock)
                {
                    if (!Have || ver != boundVersion || cnt != boundCount || t >= nextEvalTick)
                    {
                        passthrough = true;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6964.DateNotifierBoundaryCache/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(DateNotifier __instance, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!passthrough) return;
            passthrough = false;
            if (State == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) { lock (Lock) { Have = false; } return; }
                List<Map> maps = Find.Maps;
                Map best = null;
                int bestTz = -1;
                if (maps != null)
                {
                    for (int i = 0; i < maps.Count; i++)
                    {
                        Map m = maps[i];
                        if (m == null) continue;
                        bool home;
                        try { home = m.IsPlayerHome; } catch (Exception e) { Probe.ReportException(Slot, "G6964", e); continue; }
                        if (!home) continue;
                        int tz = GenDate.TimeZoneAt(Find.WorldGrid.LongLatOf(m.Tile).x);
                        if (best == null || tz < bestTz) { best = m; bestTz = tz; }
                    }
                }
                float lat = 0f, lon = 0f;
                if (best != null)
                {
                    Vector2 ll = Find.WorldGrid.LongLatOf(best.Tile);
                    lat = ll.y; lon = ll.x;
                }
                long t = Find.TickManager.TicksAbs;
                long boundary = (best == null) ? (t + 1) : FindNextSeasonBoundary(t, lat, lon);
                int ver = -1, cnt = -1;
                if (maps != null)
                {
                    ver = (int)fListVersion.GetValue(maps);
                    cnt = maps.Count;
                }
                lock (Lock)
                {
                    boundVersion = ver;
                    boundCount = cnt;
                    Have = (best != null);
                    nextEvalTick = Have ? (boundary - GuardTicks) : (t + 1);
                    builds++;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6964.DateNotifierBoundaryCache.Postfix/" + Gate.Desc(e));
                lock (Lock) { Have = false; }
            }
        }

        // Pure-function forward probe: first absTick > t whose GenDate.Season differs.
        
        // TicksPerSeason/8 (shorter than the shortest season), then binary refines.
        // Polar permanent-season => long.MaxValue/4 (recompute on map-set change).
        private static long FindNextSeasonBoundary(long t, float lat, float lon)
        {
            Season cur;
            try { cur = GenDate.Season(t, lat, lon); } catch (Exception e) { Probe.ReportException(Slot, "G6964", e); return t + 1; }
            long step = GenDate.TicksPerSeason / 8;
            if (step < 1) step = 1;
            long lo = t, hi = t + step;
            int guard = 0;
            while (guard++ < 4096)
            {
                Season s;
                try { s = GenDate.Season(hi, lat, lon); } catch (Exception e) { Probe.ReportException(Slot, "G6964", e); return t + 1; }
                if (s != cur) break;
                lo = hi;
                hi += step;
            }
            if (guard >= 4096) return long.MaxValue / 4;
            while (hi - lo > 1)
            {
                long mid = lo + (hi - lo) / 2;
                Season s;
                try { s = GenDate.Season(mid, lat, lon); } catch (Exception e) { Probe.ReportException(Slot, "G6964", e); return t + 1; }
                if (s == cur) lo = mid; else hi = mid;
            }
            return hi;
        }

        public static void Clear()
        {
            lock (Lock)
            {
                Have = false; boundVersion = int.MinValue; boundCount = -1; nextEvalTick = 0;
            }
            calls = hits = builds = faults = 0;
        }

        public static string Report()
        {
            return "G6964 日期边界缓存: 调用=" + calls + "｜命中=" + hits + "｜建缓存=" + builds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6964 DateNotifier boundary cache: calls=" + calls + ", hits=" + hits +
                   ", builds=" + builds + ", faults=" + faults + ", have=" + Have +
                   ", nextEvalTick=" + nextEvalTick + ", resolved=" + resolved;
        }
    }
}
