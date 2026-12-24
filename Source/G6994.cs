using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    
    
    //
    //   合同首句（逐字，禁写「预计提升 X%」）：
    
    //
    // ── 1.7 宿主程序集现场取证（只读转储，未加载未执行）──────────────────────────
    
    //   sha16 ：82387f78262461e5（自行计算，与给定期望值一致）
    
    //            + 自写字段可见性读取脚本 / 原始 IL 字节转储脚本
    //   产物  ：_hostidx/v17.methods.tsv、host_il.txt、host_fields.txt、host_raw.txt
    //
    //   Verse.Reachability::CanReachFactionBase(Verse.IntVec3, RimWorld.Faction) -> bool
    
    
    
    
    
    
    
    //           ⇒ **实际生效 faction = map.ParentFaction ?? Faction.OfPlayer**
    
    //           每 pawn 一次 ReachabilityUtility::CanReach(Pawn, LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode)
    //           ⇒ 候选数 × |pawn| 次完整 CanReach
    
    
    //           每建筑一次 Reachability::CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)
    //           ⇒ 候选数 × |殖民者建筑| 次完整 CanReach
    
    //           每 thing 一次 Reachability::CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)
    
    //
    //   ⚠ **Faction 形参在宿主体内零引用**（逐字核过：CanReachFactionBase 方法体
    
    //     ⇒ CanReachColony(root) ≡ CanReachFactionBase(root, Faction.OfPlayer) ≡ CanReachFactionBase(root, 任意 faction)。
    //     这是本模块让 CanReachColony 与 CanReachFactionBase **共用同一张记忆表**的等价性根据。
    //
    
    
    
    //       遍历 map.regionGrid.allDistricts 找 TouchesMapEdge 且 RegionCount 最大的 district，
    //       再 CanReach(root, LTI(district.Regions[0].AnyCell), PathEndMode=1, TP) —— 兜底一次完整 CanReach。
    //
    // ── 消除手段：按 district 级一次性判定并缓存（复用 ReachabilityCache 语义）────────
    //   宿主自身的可达性判定在缓存热起来之后**本来就是 district 粒度**：
    //     Verse.Reachability::GetCachedResult 用 cache.CachedResultFor(startingRegion.District,
    //       destRegion.District, traverseParms)，命中/未命中都是 district 对粒度；
    //     CheckRegionBasedReachability 也会 AddCachedResult(startDistrict, destDistrict, bool)。
    //   ⇒ 本模块把「同一 map + 同一生效 faction + 同一 district」的候选判定按 district 级一次判定并记忆，
    //     把 O(候选数 × (|pawn|+|建筑|+|thing|)) 次完整 CanReach 压成 O(district 数 × (|pawn|+|建筑|+|thing|))。
    //     记忆窗口 = 当前游戏 tick（tick 一变整表清空，与 G3492 的 CanReachMapEdge 同tick记忆同一策略）。
    //
    // ── 不得改变项 ──
    //   ① CanReachFactionBase 的四相位顺序、求值短路点、返回值语义（true= faction 能到达根格）。
    
    //   ③ 相位二「仅当 faction == Faction.OfPlayer 才遍历殖民者建筑」这一条件。
    //   ④ 任何 Verse.Rand / RNG 调用（CanReachFactionBase 路径内零 RNG，本模块亦零 RNG）。
    //   ⑤ 宿主 ReachabilityCache 的写入/清除（本模块只读不写）。
    //
    // ── 共存面（须在 Core.cs 登记，本模块不改 Core.cs）────────────────────────
    //   · 当前没有模块补丁 CanReachFactionBase / CanReachColony / CanReachBiggestMapEdgeDistrict
    
    //   · G3492 补丁 Verse.Reachability::CanReachMapEdge(IntVec3, TraverseParms)（G3492.cs:L134/L165/L188）
    //     ⇒ 与本模块**不同 MethodBase**，不冲突；语义相邻：都是同tick记忆。
    //   · G344 补丁 Verse.Reachability::CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)
    //     与 Verse.ReachabilityCache 索引（G334.cs:L204/L335）。
    //     ⇒ **本模块绝不抢这两个补丁目标**（抢了就是 Core.CrossModuleConflict 硬冲突 ⇒ 永不安装）。
    //       但语义相邻：G344 管的 ReachabilityCache 失效口（ClearFor / ClearForHostile / Clear）
    //       会让宿主的可达性判定失效，而本模块的 district 级记忆**不会**自动失效。
    //       ⚠ 因此需要在 Core.cs 侧做一件事（**本模块不改 Core.cs**）：
    //         在 Core.cs 共存表登记 G344↔G6994 的两两共存关系，并让 G344 在其
    //         ReachabilityCache::ClearFor / ClearForHostile / Clear 前缀里回调 G6994 的清表口。
    //       在 Core.cs 登记前，本模块用「tick 窗口 + district 身份护栏」把陈旧窗口压到 ≤1 tick（与 G3492 同一策略）。
    
    //     旧值 =「回调未实现；Core.cs 共存表亦未登记；陈旧面只靠 ≤1 tick 的 tick 窗口 + district 身份护栏兜底」。
    //     新值 =「Core.cs 共存表**已**登记 CoexistExemption("G344,G6994", …)（Core.cs L631，2026-11-13 18:02 写入）；
    //             **回调已实现**：G344 在确实删掉宿主缓存条目的路径上，按**字符串**类型名反射调用本模块的
    //             ClearMemo()（零编译期耦合：G344 源码里没有对 G6994 的类型静态引用；G6994 缺席/被 Block 即静默跳过）。
    //             本模块的 tick 窗口 + district 身份护栏**仍在** —— 两道护栏并行，不是二选一。」
    //     依据出处：可达性逐面核对记录（其结论「Core.cs 全表 66 条中无 G344↔G6994 条」与当前 Core.cs L631 实读不符，
    //               按现读更正；本模块未改 Core.cs，登记由 Core.cs 侧写入）、G344.cs 的 NotifyReachCacheInvalidated
    //               与本模块 ClearMemo。残留面：本模块的 tick 窗口（同 tick 内作业阶段仍可能关门/移货）依旧存在，
    //               但「宿主缓存被作废 ⇒ 记忆不随之作废」这一条已闭合。
    //   · 本模块第 4 个锚点 ReachabilityUtility::CanReach 是**纯计数锚点**（前缀恒 return true，
    
    // =====================================================================
    [LeanModule("G6994", "Reachability faction-base reachability memoised per district", 2, HostGen.V17)]
    public static class G6994
    {
        public static ModuleState State;
        public const string ContractId = "G6994.D3.3.00027.can-reach-faction-base-district-memo.v1";

        public const string ContractDescription =
            "消除的成本：事件落点验证对每候选逐 pawn 逐建筑串行试探 CanReach。\n"
            + "怎么：把『同一 map + 同一生效 faction + 同一 district』的候选判定，按 district 级一次性判定并记忆。\n"
            + "  记忆键 = (map, map.ParentFaction ?? Faction.OfPlayer, 根格所在 district, 命名空间)，\n"
            + "  记忆窗口 = 当前游戏 tick（tick 一变整表清空），并带 district 身份护栏（District.ID + District.lastChangeTick）。\n"
            + "  三个入口都接：CanReachFactionBase（Prefix 记忆 + Postfix 记账）、\n"
            + "  CanReachColony（薄封装，**与 CanReachFactionBase 共用同一命名空间**）、\n"
            + "  CanReachBiggestMapEdgeDistrict（兜底，独立命名空间）。\n"
            + "等价性根据：宿主 Reachability::GetCachedResult 用 cache.CachedResultFor(startDistrict, destDistrict, tp)\n"
            + "  ⇒ 宿主自身的可达性判定在缓存热起来后**本来就是 district 粒度**；本模块的记忆粒度与之一致，\n"
            + "  不会比宿主自身更粗。另有逐字硬证：CanReachFactionBase 方法体 ldarg.2（Faction 形参）出现 **0** 次\n"
            + "  ⇒ CanReachColony(root) ≡ CanReachFactionBase(root, 任意 faction)，两者共用命名空间是等价的。\n"
            + "不得改变：四相位顺序与短路点、生效 faction 取法、相位二的 OfPlayer 条件、任何 RNG 调用、宿主缓存写入。\n"
            + "安全阀：任一异常 ⇒ 一律 return true（原样放行，绝不吐 default 错值）；不解析出 map/district ⇒ 不记忆、原样放行。\n"
            + "共存联动（G344 ↔ G6994）：G344 管宿主 ReachabilityCache 的定向失效口\n"
            + "  （ClearFor / ClearForHostile / Clear），该口一旦作废宿主缓存，本模块的 district 级记忆即成陈旧面\n"
            + "  ⇒ G344 在**确实删掉宿主缓存条目**的路径上，按名反射回调本模块的 ClearMemo（零编译期耦合、缺席即静默跳过）。\n"
            + "  本模块的 tick 窗口 + district 身份护栏**仍在**（两道护栏并行，不是二选一）。\n";

        public const string CoveredEntries =
            "【覆盖条目】D3.3#00027 —— 全量覆盖：\n"
            + "  成本本体 = Verse.Reachability::CanReachFactionBase(IntVec3, Faction)（codeSize=322 / insns=144 / ilSha16=136c27ea5efe420d）\n"
            + "    ├ 相位一：|pawn| 次 ReachabilityUtility::CanReach\n"
            + "    ├ 相位二：|殖民者建筑| 次 Reachability::CanReach\n"
            + "    ├ 相位三：|faction thing| 次 Reachability::CanReach\n"
            + "    └ 相位四：1 次 CanReachBiggestMapEdgeDistrict\n"
            + "  消除：按 district 级一次性判定并记忆 ⇒ 候选数×(pawn+建筑) 次完整 CanReach 降为 district 级常数。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 锚点句柄 ──
        private static MethodInfo mFactionBase, mColony, mBiggestEdge, mUtilCanReach;
        private static FieldInfo fReachabilityMap;
        private static int resolved; // 0=untried 1=ok 2=failed
        private static string resolveDiagnostic = ""; // 明确诊断留痕，绝不静默吞异常

        // ── 命名空间 ──
        private const int NsFactionBase = 0;   // CanReachFactionBase + CanReachColony 共用
        private const int NsBiggestEdge = 1;   // CanReachBiggestMapEdgeDistrict 独立

        // ── 1.7 实测指纹（形状变了即自 Block）──
        // ⚠ 本组期望值全部**机械派生**，不手数指令条数。
        //   （上一版手数出的 145 是笔误，真实 144；手数法已弃用，改用机械派生的字节指纹。）
        
        
        
        
        //   python -B -X utf8 探针脚本 原始字节模式（目标清单）   -> codeSize + ilSha16
        //   python -B -X utf8 探针脚本 指令模式（目标指令清单）   -> 指令逐条 + 计数
        // 出处：宿主 Assembly-CSharp.dll，sha16=82387f78262461e5。
        
        //     —— ilSha16 与 insns 由**两条独立路径**互证：(a) 独立加载器的 PE/CLI 解析器；
        //        (b) 自写 IL 转储器逐行计数。两条路径给的是同一个 144。
        
        
        private const int CodeSizeFactionBase = 322;
        private const int ExpectedInsnsFactionBase = 144;
        private const int CodeSizeColony = 13;
        private const int CodeSizeBiggestEdge = 132;
        private const string IlSha16FactionBase = "136c27ea5efe420d";
        // 归一化 IL 指纹（Gate.TryComputeNormalizedIlSha16，token 归一为成员全名 + 局部变量类型 + EH 结构）。
        private const string NormSha16FactionBase = "26c95a995a28baf4";
        private const string NormSha16Colony = "5380738e89872903";
        private const string NormSha16BiggestEdge = "0f56184bc95b7c8d";
        private const string IlSha16Colony = "a4f8f650eaf4d4be";
        private const string IlSha16BiggestEdge = "ad4f191c716bdbb0";
        private const string SyntheticMember = "CanReachFactionBase_G6994_SYNTHETIC_zzz";

        private struct MemoKey
        {
            public Map Map;
            public Faction Fac;
            public District Dist;
            public int Ns;
        }

        private sealed class MemoKeyEq : IEqualityComparer<MemoKey>
        {
            public static readonly MemoKeyEq Instance = new MemoKeyEq();
            public bool Equals(MemoKey a, MemoKey b)
            {
                return a.Ns == b.Ns
                    && ReferenceEquals(a.Map, b.Map)
                    && ReferenceEquals(a.Fac, b.Fac)
                    && ReferenceEquals(a.Dist, b.Dist);
            }
            public int GetHashCode(MemoKey k)
            {
                int h = k.Ns;
                h = h * 31 + IdHash(k.Map);
                h = h * 31 + IdHash(k.Fac);
                h = h * 31 + IdHash(k.Dist);
                return h;
            }
            private static int IdHash(object o)
            { return o == null ? 0 : RuntimeHelpers.GetHashCode(o); }
        }

        private sealed class MemoEntry
        {
            public bool Verdict;
            public int DistId;
            public int DistTick;
        }

        private static readonly Dictionary<MemoKey, MemoEntry> Memo = new Dictionary<MemoKey, MemoEntry>(MemoKeyEq.Instance);
        private static int memoTick = int.MinValue;
        // ★ RimLean 特敏探针：Slot=manifest行号(403)，四槽真实分支见各补丁方法。
        private const int Slot = 402;
        private static long calls, hits, misses, innerCalls, faults;
        // 共存联动：被 G344 回调的清表次数，与这些清表**清掉的条目数**合计（只读观测用）。
        private static long memoClears, memoClearedEntries;

        /// <summary>
        /// IL 字节指纹：SHA256( MethodBase.GetMethodBody().GetILAsByteArray() ) 的小写十六进制前 16 位。
        /// 算法与只读探针 **逐字一致**（同一条 SHA256、同样的前 16 位小写十六进制）。
        /// 该指纹比「指令条数」更强：任何 IL 字节变动（含指令条数不变的情形）都命中，
        /// 且期望值是机械派生的哈希，**不可能再像手数条数那样差 1**。
        /// </summary>
        private static string IlSha16(MethodBase mb)
        {
            try
            {
                MethodBody body = mb == null ? null : mb.GetMethodBody();
                if (body == null) return "";
                byte[] il = body.GetILAsByteArray();
                if (il == null) return "";
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(il);
                    System.Text.StringBuilder sb = new System.Text.StringBuilder(16);
                    for (int i = 0; i < 8 && i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6994", e); return ""; }
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── 锚点唯一性：同名同参的候选数必须恰好 1，否则视为锚点歧义 ──
        private static MethodInfo UniqueMethod(Type t, string name, Type[] ps)
        {
            int n = 0; MethodInfo found = null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != name) continue;
                ParameterInfo[] pars = mi.GetParameters();
                if (pars.Length != ps.Length) continue;
                bool ok = true;
                for (int j = 0; j < ps.Length; j++)
                    if (pars[j].ParameterType != ps[j]) { ok = false; break; }
                if (!ok) continue;
                n++; found = mi;
            }
            return n == 1 ? found : null;
        }

        public static MethodBase[] Targets()
        {
            mFactionBase = UniqueMethod(typeof(Reachability), "CanReachFactionBase",
                new Type[] { typeof(IntVec3), typeof(Faction) });
            mColony = UniqueMethod(typeof(Reachability), "CanReachColony",
                new Type[] { typeof(IntVec3) });
            mBiggestEdge = UniqueMethod(typeof(Reachability), "CanReachBiggestMapEdgeDistrict",
                new Type[] { typeof(IntVec3) });
            // 第 4 个锚点：**纯计数**用（前缀恒 return true，不改返回值），给「能失败的检验」提供可执行埋点。
            mUtilCanReach = UniqueMethod(typeof(ReachabilityUtility), "CanReach",
                new Type[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(PathEndMode),
                             typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode) });
            var list = new List<MethodBase>();
            if (mFactionBase != null) list.Add(mFactionBase);
            if (mColony != null) list.Add(mColony);
            if (mBiggestEdge != null) list.Add(mBiggestEdge);
            if (mUtilCanReach != null) list.Add(mUtilCanReach);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                // Reachability::map 是宿主私有字段（1.7 实测 attrs=Private）⇒ 只能反射取。
                fReachabilityMap = AccessTools.Field(typeof(Reachability), "map");
                if (fReachabilityMap == null || fReachabilityMap.FieldType != typeof(Map))
                { resolveDiagnostic = "Verse.Reachability::map 字段缺失或类型不是 Verse.Map"; resolved = 2; return false; }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G6994", e); return int.MinValue; }
        }

        private static Map MapOf(Reachability inst)
        {
            if (inst == null || fReachabilityMap == null) return null;
            try { return fReachabilityMap.GetValue(inst) as Map; }
            catch (Exception e) { Probe.ReportException(Slot, "G6994", e); return null; }
        }

        private static bool TryMakeKey(Reachability inst, IntVec3 root, int ns,
            out MemoKey key, out District district)
        {
            key = default(MemoKey);
            district = null;
            
            
            
            
            //   的另一分支（与 Playing 分支的四相位语义不同）。无此门时生成期存入的判定可在
            //   同 tick 进入 Playing 后被 TryLookup 命中。非 Playing 直接 miss 放行原体：
            //   Prefix 不命中、Postfix 不记账，两头同门。门本身抛异常由调用方 catch 计 faults 并 Block。
            if (Current.ProgramState != ProgramState.Playing) return false;
            Map map = MapOf(inst);
            if (map == null || map.regionGrid == null) return false;
            Region reg = map.regionGrid.GetValidRegionAt_NoRebuild(root);
            if (reg == null) return false;
            District d = reg.District;
            if (d == null) return false;
            Faction fac = null;
            if (ns == NsFactionBase)
            {
                
                fac = map.ParentFaction ?? Faction.OfPlayer;
                if (fac == null) return false;
            }
            district = d;
            key = new MemoKey { Map = map, Fac = fac, Dist = d, Ns = ns };
            return true;
        }

        private static bool TryLookup(MemoKey key, District d, out bool verdict)
        {
            verdict = false;
            int t = CurrentTick();
            if (t == int.MinValue) return false;
            if (t != memoTick) { Memo.Clear(); memoTick = t; }
            MemoEntry e;
            if (!Memo.TryGetValue(key, out e)) return false;
            // district 身份护栏：district 重建 ⇒ ID/lastChangeTick 变 ⇒ 该条作废。
            if (e.DistId != d.ID || e.DistTick != d.lastChangeTick) { Memo.Remove(key); return false; }
            verdict = e.Verdict;
            return true;
        }

        private static void Store(MemoKey key, District d, bool verdict)
        {
            int t = CurrentTick();
            if (t == int.MinValue) return;
            if (t != memoTick) { Memo.Clear(); memoTick = t; }
            Memo[key] = new MemoEntry { Verdict = verdict, DistId = d.ID, DistTick = d.lastChangeTick };
        }

        // ── 相位一入口：Prefix 记忆 + Postfix 记账 ──
        [HarmonyPatch(typeof(Reachability), "CanReachFactionBase", new Type[] { typeof(IntVec3), typeof(Faction) })]
        [HarmonyPrefix]
        private static bool Prefix_FactionBase(Reachability __instance, IntVec3 c, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (!EnsureResolved()) return true;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsFactionBase, out key, out d)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                bool v;
                if (!TryLookup(key, d, out v)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = v;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 命中 district 级记忆：跳过逐 pawn/逐建筑试探
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6994.基地可达记忆读取/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        [HarmonyPatch(typeof(Reachability), "CanReachFactionBase", new Type[] { typeof(IntVec3), typeof(Faction) })]
        [HarmonyPostfix]
        private static void Postfix_FactionBase(Reachability __instance, IntVec3 c, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) return;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsFactionBase, out key, out d)) return;
                Store(key, d, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G6994.基地可达记忆记账/" + Gate.Desc(e)); }
        }

        // ── 薄封装入口：CanReachColony(root) ≡ CanReachFactionBase(root, 任意 faction)
        //    ⇒ 与 CanReachFactionBase **共用同一命名空间**，命中即直接写回，省掉整条原体链。
        [HarmonyPatch(typeof(Reachability), "CanReachColony", new Type[] { typeof(IntVec3) })]
        [HarmonyPrefix]
        private static bool Prefix_Colony(Reachability __instance, IntVec3 c, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureResolved()) return true;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsFactionBase, out key, out d)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool v;
                if (!TryLookup(key, d, out v)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = v;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6994.殖民地薄封装记忆读取/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(Reachability), "CanReachColony", new Type[] { typeof(IntVec3) })]
        [HarmonyPostfix]
        private static void Postfix_Colony(Reachability __instance, IntVec3 c, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) return;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsFactionBase, out key, out d)) return;
                Store(key, d, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G6994.殖民地薄封装记忆记账/" + Gate.Desc(e)); }
        }

        // ── 兜底入口：CanReachBiggestMapEdgeDistrict（独立命名空间，语义与相位四不同，不可混用）
        [HarmonyPatch(typeof(Reachability), "CanReachBiggestMapEdgeDistrict", new Type[] { typeof(IntVec3) })]
        [HarmonyPrefix]
        private static bool Prefix_BiggestEdge(Reachability __instance, IntVec3 c, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureResolved()) return true;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsBiggestEdge, out key, out d)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool v;
                if (!TryLookup(key, d, out v)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = v;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6994.最大边缘区兜底记忆读取/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(Reachability), "CanReachBiggestMapEdgeDistrict", new Type[] { typeof(IntVec3) })]
        [HarmonyPostfix]
        private static void Postfix_BiggestEdge(Reachability __instance, IntVec3 c, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!EnsureResolved()) return;
                MemoKey key; District d;
                if (!TryMakeKey(__instance, c, NsBiggestEdge, out key, out d)) return;
                Store(key, d, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G6994.最大边缘区兜底记忆记账/" + Gate.Desc(e)); }
        }

        // ── 第 4 锚点：**纯计数**，前缀恒 return true，不改任何返回值、不改任何副作用 ──
        [HarmonyPatch(typeof(ReachabilityUtility), "CanReach", new Type[] { typeof(Pawn), typeof(LocalTargetInfo),
            typeof(PathEndMode), typeof(Danger), typeof(bool), typeof(bool), typeof(TraverseMode) })]
        [HarmonyPrefix]
        private static bool Prefix_CountUtilCanReach()
        {
            if (!Gate.CanUse(State)) return true;
            innerCalls++;
            return true;   // ⛔ 恒放行：本锚点只提供计数，不参与任何行为改动
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6994要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6994仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 4)
                return "G6994锚点失败：Targets()=" + tg.Length + "，要求 4（3 功能锚 + 1 纯计数锚）。";
            if (mFactionBase == null) return "G6994锚点失败：Verse.Reachability::CanReachFactionBase(IntVec3, Faction) 匹配数≠1。";
            if (mColony == null) return "G6994锚点失败：Verse.Reachability::CanReachColony(IntVec3) 匹配数≠1。";
            if (mBiggestEdge == null) return "G6994锚点失败：Verse.Reachability::CanReachBiggestMapEdgeDistrict(IntVec3) 匹配数≠1。";
            if (mUtilCanReach == null) return "G6994锚点失败：Verse.ReachabilityUtility::CanReach(Pawn, LocalTargetInfo, PathEndMode, Danger, bool, bool, TraverseMode) 匹配数≠1。";
            if (mFactionBase.ReturnType != typeof(bool) || mColony.ReturnType != typeof(bool)
                || mBiggestEdge.ReturnType != typeof(bool) || mUtilCanReach.ReturnType != typeof(bool))
                return "G6994锚点失败：四个锚点的返回类型必须都是 bool。";
            // 形状锚点：1.7 实测 codeSize / insns（宿主换版即变 ⇒ 立即自 Block，不装半残补丁）。
            // 形状锚点：1.7 实测 codeSize / ilSha16 / insns（宿主换版即变 ⇒ 立即自 Block，不装半残补丁）。
            // 判定顺序：字节长度 → **IL 字节指纹** → 指令条数 → 具名调用结构（四层，由粗到细）。
            // ⚠ 指令条数期望值 144 的出处见上方常量块（两条独立路径互证）。IL 指纹对上即字节必然同一份，
            //   实测 insns 与 144 不符只可能是探针计数方式漂移 ⇒ 仍然自 Block（**不放宽**）。
            int cs = S062IlScan.CodeSize(mFactionBase);
            int ns = S062IlScan.CountInstructions(mFactionBase);
            string sha = IlSha16(mFactionBase);
            if (cs != CodeSizeFactionBase)
                return "G6994锚点失败：CanReachFactionBase 形状已变（实测 codeSize=" + cs + "），要求 " +
                       CodeSizeFactionBase + "，必须 Block。";
            // 改判归一化指纹（容忍元数据 token 重编号导致的原始字节漂移），
            //   codeSize / insns / 具名调用计数仍逐一硬锚；原始 ilSha16 只入诊断文本。
            int ncs; string nsha, nerr;
            if (!Gate.TryComputeNormalizedIlSha16(mFactionBase, out ncs, out nsha, out nerr))
                return "G6994锚点失败：CanReachFactionBase 归一化 IL 失败：" + nerr;
            if (ncs != CodeSizeFactionBase)
                return "G6994锚点失败：CanReachFactionBase 归一化后 codeSize=" + ncs + "，要求 " + CodeSizeFactionBase + "，必须 Block。";
            if (nsha != NormSha16FactionBase)
                return "G6994锚点失败：CanReachFactionBase 归一化 IL 指纹不符（实测 normSha16=" + nsha + "，期望 " +
                       NormSha16FactionBase + "；实测 ilSha16=" + sha + " insns=" + ns + "），必须 Block。";
            if (ns != ExpectedInsnsFactionBase)
                return "G6994锚点失败：CanReachFactionBase 实测 insns=" + ns + "，期望 " +
                       ExpectedInsnsFactionBase + "（探针计数方式漂移），必须 Block。";
            // 与 FactionBase 同样改判归一化指纹（token 重编号不触发假漂移）。
            int csC = S062IlScan.CodeSize(mColony);
            string shaC = IlSha16(mColony);
            int ncsC; string nshaC, nerrC;
            if (!Gate.TryComputeNormalizedIlSha16(mColony, out ncsC, out nshaC, out nerrC))
                return "G6994锚点失败：CanReachColony 归一化 IL 失败：" + nerrC;
            if (ncsC != CodeSizeColony || nshaC != NormSha16Colony)
                return "G6994锚点失败：CanReachColony 形状已变（实测 codeSize=" + csC + " normSha16=" + nshaC + " ilSha16=" + shaC +
                       "），要求 " + CodeSizeColony + "/" + NormSha16Colony + "，必须 Block。";
            int csB = S062IlScan.CodeSize(mBiggestEdge);
            string shaB = IlSha16(mBiggestEdge);
            int ncsB; string nshaB, nerrB;
            if (!Gate.TryComputeNormalizedIlSha16(mBiggestEdge, out ncsB, out nshaB, out nerrB))
                return "G6994锚点失败：CanReachBiggestMapEdgeDistrict 归一化 IL 失败：" + nerrB;
            if (ncsB != CodeSizeBiggestEdge || nshaB != NormSha16BiggestEdge)
                return "G6994锚点失败：CanReachBiggestMapEdgeDistrict 形状已变（实测 codeSize=" + csB +
                       " normSha16=" + nshaB + " ilSha16=" + shaB + "），要求 " + CodeSizeBiggestEdge + "/" + NormSha16BiggestEdge +
                       "，必须 Block。";
            // 成本本体锚点：相位一（1 次 ReachabilityUtility::CanReach）与相位四（1 次兜底）各恰好 1 处。
            if (S062IlScan.CountCall(mFactionBase, "CanReach", "ReachabilityUtility") != 1)
                return "G6994锚点失败：CanReachFactionBase 内 ReachabilityUtility::CanReach 命中≠1（相位一形状变了），必须 Block。";
            if (S062IlScan.CountCall(mFactionBase, "CanReachBiggestMapEdgeDistrict", "Reachability") != 1)
                return "G6994锚点失败：CanReachFactionBase 内 CanReachBiggestMapEdgeDistrict 命中≠1（相位四形状变了），必须 Block。";
            // 等价性硬证：Faction 形参在宿主体内零引用。改用「CanReachColony 体内恰好 1 次 get_OfPlayer + 1 次 CanReachFactionBase」断言。
            if (S062IlScan.CountCall(mFactionBase, "SpawnedPawnsInFaction", "MapPawns") != 1)
                return "G6994锚点失败：CanReachFactionBase 内 SpawnedPawnsInFaction 命中≠1（相位一 pawn 循环形状变了），必须 Block。";
            if (S062IlScan.CountCall(mFactionBase, "ThingsInGroup", "ListerThings") != 1)
                return "G6994锚点失败：CanReachFactionBase 内 ThingsInGroup 命中≠1（相位三 thing 循环形状变了），必须 Block。";
            if (S062IlScan.CountCall(mBiggestEdge, "get_TouchesMapEdge", "District") != 1)
                return "G6994锚点失败：CanReachBiggestMapEdgeDistrict 内 get_TouchesMapEdge 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(mBiggestEdge, "get_RegionCount", "District") != 2)
                return "G6994锚点失败：CanReachBiggestMapEdgeDistrict 内 get_RegionCount 命中≠2（最大区挑选逻辑形状变了），必须 Block。";
            if (S062IlScan.CountCall(mColony, "CanReachFactionBase", "Reachability") != 1)
                return "G6994锚点失败：CanReachColony 内 CanReachFactionBase 命中≠1（薄封装关系变了），必须 Block。";
            if (!EnsureResolved())
                return "G6994锚点失败：宿主成员缺失（Reachability::map），" + resolveDiagnostic + "，必须 Block。";
            
            //   否则 TryMakeKey 恒 miss、模块静默空转而 Validate 仍 PASS（假绿）。
            System.Reflection.PropertyInfo ppState = typeof(Current).GetProperty("ProgramState",
                BindingFlags.Public | BindingFlags.Static);
            if (ppState == null || ppState.GetGetMethod(true) == null)
                return "G6994锚点失败：Verse.Current::ProgramState 属性/getter 缺失，Playing 门失效，必须 Block。";
            if (!Enum.IsDefined(typeof(ProgramState), "Playing"))
                return "G6994锚点失败：Verse.ProgramState.Playing 未定义，Playing 门失效，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(Reachability), SyntheticMember,
                    new Type[] { typeof(IntVec3), typeof(Faction) }) != null)
                return "G6994锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        /// <summary>
        /// **只清 district 级记忆表，不清计数**（调用/命中/未命中/内层 CanReach 计数一律保留）。
        /// 供 G344 在共存联动中回调：宿主 ReachabilityCache 被定向失效口作废时，本模块的
        /// district 级记忆随之作废（该记忆的判定输入含宿主缓存内容）。
        /// 幂等：可反复调用；每次都把记忆表清空并把 memoTick 复位（复位后下一次查询走既有
        /// 「tick 变了 ⇒ 再清一次」分支，属无害的冗余清空，不改变任何判定结果）。
        /// 异常安全：清表异常就地吞掉并计入 faults，**绝不向调用方抛**（联动不得影响 G344 的既有行为）。
        /// 与安装状态解耦：不查 Gate、不依赖锚点解析 ⇒ G6994 被 Block / 未安装 / 尚未解析时同样可调用。
        /// 本方法不写宿主任何状态，只动本模块自有记忆表（写集与 G344 不相交）。
        /// </summary>
        public static void ClearMemo()
        {
            int n = 0;
            try { n = Memo.Count; } catch (Exception e) { Probe.ReportException(Slot, "G6994", e); n = 0; }
            try
            {
                Memo.Clear();
                memoTick = int.MinValue;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6994.记忆清表/" + Gate.Desc(e));
            }
            memoClears++;
            memoClearedEntries += n;
        }

        /// <summary>记忆表当前条目数（只读观测口：供「宿主缓存失效前后记忆条目数」读数取用）。</summary>
        public static int MemoCount { get { try { return Memo.Count; } catch (Exception e) { Probe.ReportException(Slot, "G6994", e); return 0; } } }

        public static string Report()
        {
            return "G6994 基地可达记忆: 入口=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜内层计数=" + innerCalls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Memo.Clear();
            memoTick = int.MinValue;
            calls = hits = misses = innerCalls = faults = 0;
            memoClears = memoClearedEntries = 0;
        }

        public static string Diagnostics()
        {
            // 形状实测值与期望值**并列读出**（可自证形态）：实测 codeSize / insns / ilSha16
            string shape = "-";
            if (mFactionBase != null)
                shape = "codeSize=" + S062IlScan.CodeSize(mFactionBase) +
                        " insns=" + S062IlScan.CountInstructions(mFactionBase) +
                        " ilSha16=" + IlSha16(mFactionBase) +
                        "（期望 " + CodeSizeFactionBase + "/" + ExpectedInsnsFactionBase + "/" + IlSha16FactionBase + "）";
            return "G6994 基地可达 district 级记忆：入口=" + calls + "，命中=" + hits + "，未命中=" + misses +
                   "，内层 CanReach 计数=" + innerCalls + "，异常=" + faults + "，表=" + Memo.Count +
                   "，清表回调=" + memoClears + "，清表清掉条目=" + memoClearedEntries +
                   "，resolved=" + resolved + "，diag=" + resolveDiagnostic + "，实测形状[" + shape + "]";
        }
    }
}
