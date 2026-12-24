using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using AttackTargetReservation = Verse.AI.AttackTargetReservationManager.AttackTargetReservation;

namespace RimLean
{
    // =====================================================================
    // G3587 · 攻击目标「同目标预约计数」按目标取子集
    //       把「每次问都线性扫全表」变成「每个目标扫一次全表，之后只扫该目标的子集」。
    //   模块组 G3586-G3591（本文件为 G3587）
    //
    
    //   ② Verse.AI.AttackTargetReservationManager::GetReservationsCount(IAttackTarget, Faction)
    //   （其余 3 项由同组的 G3586 处理）
    //
    
    
    //   宿主 Assembly-CSharp.dll sha256 0be7a7ea…29e16 / 15,632,896 B（实读）
    //   全程序集解码统计：methods=92363 / walked=91358 / insns=2365939（完整遍历）
    
    //
    //   METHOD Verse.AI.AttackTargetReservationManager::GetReservationsCount(IAttackTarget, Faction)
    
    
    
    
    
    
    
    //     ⇒ 每次调用都把**全表**（本图全部攻击目标预约）扫一遍；
    
    //
    //   全类型普查（Verse.AI.AttackTargetReservationManager 共 11 个方法）：
    //     Reserve / Release / CanReserve / IsReservedBy / ReleaseAllForTarget /
    //     ReleaseClaimedBy / ReleaseAllClaimedBy / FirstReservationFor / ExposeData /
    //     GetReservationsCount / GetMaxPreferredReservationsCount
    //   ⇒ **恰好 6 个方法会改 reservations 列表**，另 5 个只读：
    
    
    
    
    
    //     ExposeData           → Scribe_Collections::Look（读档时会 Clear+Add）＋ 2×RemoveAll
    //   ⇒ 失效面**穷举**：这 6 个入口全部添加 Postfix 清缓存，一个不多一个不少。
    //
    // ── 本模块的做法 ──
    //   GetReservationsCount 的 Prefix：
    //     取（或建）「该目标在 reservations 里的子集」缓存，再在**这个小子集**上数
    //     「claimant.Faction 与入参 faction 引用相同」的条数，写 __result 后 return false。
    //   ⚠ 子集只按**目标**缓存，**不按阵营**缓存 ⇒ 阵营是**每次调用时读取** claimant.Faction 得到的
    //     ⇒ pawn 换阵营时结果自动跟着变，**不需要**额外的阵营失效钩子（原版也是每次读取的）。
    //
    // ── 等价性论证（逐句）──
    //   原版 = |{ r ∈ reservations : RefEq(r.target, target) ∧ RefEq(r.claimant.Faction, faction) }|
    //   本模块 = |{ r ∈ subset : RefEq(r.claimant.Faction, faction) }|，
    //     其中 subset ≡ { r ∈ reservations : RefEq(r.target, target) }。
    //   ⇒ 两式相等，当且仅当「建子集时 reservations 与查询时 reservations 相同」；
    //     而 reservations 的**全部**变更入口就是上面穷举出的 6 个 ⇒ 每次变更都整表清缓存 ⇒ 恒成立。
    //   ⇒ 返回值逐位相同。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回值：逐位相同（上面的论证）。
    //   · 原体**无副作用**（实读 34 条指令：只有读列表 + 读字段 + 调 get_Faction 纯读）⇒ 无差异。
    
    //     本模块检测到 null 就**放行原体**（return true）⇒ 异常照原样抛出，行为一致。
    //   · 本模块**不写任何宿主字段**、不改控制流、不动 RNG 流、不引入时间窗/计数门。
    //   · 唯一差异面：**「省掉全表扫描」这件事本身** —— 被省掉的全是纯读 ⇒ 无玩家可见差异。
    //
    // ── RNG 纯度 ──
    //   GetReservationsCount 的 34 条指令里**零** RNG 调用 ⇒ 改变调用次数不改变全局随机流。
    //
    // ── 生效性核对 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「reservations 列表自上次建子集后没变过」，
    //   每次调用都重新读取 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言目标方法体形状（codeSize/insns）与成本本体锚点（reservations 字段读 2 处），
    //     以及 6 个失效入口的形状；任一不符 ⇒ 返回非 null ⇒ Gate Block 自己，永不安装。
    //   · 任何异常 ⇒ 一律 return true（原样放行），绝不吐 default 错值。
    //   · 缓存子集表超过 256 项即整表清空（防止长期无预约变动时堆积）。
    // =====================================================================
    [LeanModule("G3587", "攻击目标同目标预约计数按目标取子集，免每次问都线性扫全表", 2, HostGen.V17)]
    public static class G3587
    {
        public static ModuleState State;
        public const string ContractId = "RimLean.G3587.AttackTargetReservationManager.GetReservationsCount.SubsetCache.v1";

        public const string ContractDescription =
            "本模块优化 Verse.AI.AttackTargetReservationManager::GetReservationsCount(IAttackTarget, Faction)：\n" +
            "  每次查询不再线性扫描全部预约，而是按攻击目标缓存预约子集，只在子集上按阵营计数。\n" +
            "1.7 实读（宿主 Assembly-CSharp.dll sha256 0be7a7ea…29e16 / 15,632,896 B）：\n" +
            "  GetReservationsCount codeSize=66 insns=34：原实现每次调用都遍历全部 reservations，\n" +
            "  逐条比较 r.target（引用比较）与 r.claimant.Faction（引用比较）后计数。\n" +
            "  reservations 包含整张地图的全部攻击目标预约（袭击规模越大越长）⇒ 每名战斗员对每个候选目标都要全表扫描一次。\n" +
            "问题描述（原文）：「CanReserve 先 IsReservedBy 线性扫，再 GetReservationsCount 对全表按目标+阵营计数，\n" +
            "  最后 GetMaxPreferredReservationsCount ……（无缓存）；战斗重决策中每战斗员每候选目标一次，\n" +
            "  袭击规模越大放大越明显」。\n" +
            "做法：Prefix 按**目标**取出（或建立）该目标在 reservations 中的子集缓存，\n" +
            "  再在子集上统计「claimant.Faction 与入参 faction 引用相同」的条数，写 __result 后 return false。\n" +
            "  子集**只按目标缓存、不按阵营缓存** ⇒ 阵营在每次调用时读取 claimant.Faction ⇒ 单位换阵营后自动跟上。\n" +
            "  失效面穷举（该类型共 11 个方法，其中恰好 6 个会修改 reservations）\n" +
            "    Reserve / Release / ReleaseAllForTarget / ReleaseClaimedBy / ReleaseAllClaimedBy / ExposeData\n" +
            "  这 6 个入口各加一个 Postfix，把该 manager 的子集缓存整表清空。\n" +
            "等价性：原实现 = |{r ∈ 全表 : RefEq(r.target,target) ∧ RefEq(r.claimant.Faction,faction)}|；\n" +
            "  本模块 = |{r ∈ 子集 : RefEq(r.claimant.Faction,faction)}|，子集 ≡ {r ∈ 全表 : RefEq(r.target,target)}。\n" +
            "  reservations 的全部修改入口就是上面那 6 个 ⇒ 每次修改都清缓存 ⇒ 子集恒等于当前全表投影 ⇒ 两式恒等。\n" +
            "  claimant 为 null 时放行原方法（原实现会在 callvirt get_Faction 上抛空引用异常，行为一致）。\n" +
            "  原方法 34 条指令**零副作用**（全是纯读）⇒ 跳过原方法不丢任何副作用 ⇒ 返回值逐位相同。\n" +
            "安全阀：Validate 断言目标形状（codeSize/insns）与成本锚点（reservations 字段读恰好 2 处），\n" +
            "  以及 6 个失效入口的形状；任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。\n" +
            "  任何异常 ⇒ return true 原样放行（绝不吐 default 值）。子集表 >256 项即整表清空。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 判据是「reservations 自上次建子集后没变过」，每次调用都重新读取。\n" +
            "随机性：目标方法 34 条指令里没有 Verse.Rand 调用（实测）⇒ 不改变全局随机流。\n" +
            "失败保护：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖范围】本模块处理该成本面中的 1 项：\n"
            + "  GetReservationsCount(IAttackTarget, Faction) —— ✅ 已消除：全表线性计数改为在目标子集上计数。\n"
            + "  GetMaxPreferredReservationsCount(IAttackTarget) / GenAdj::OccupiedRect / GenGrid::Standable\n"
            + "     —— 由**同组 G3586** 处理（逐格 Standable 现算上限 → 按目标缓存）。\n"
            + "     两个模块合起来 = 覆盖 4/8 项。\n"
            + "  **未覆盖**（不在本模块的消除范围内）：\n"
            + "  Verse.AI.AttackTargetReservationManager::CanReserve(Pawn,IAttackTarget) ——\n"
            + "     其中的 IsReservedBy 线性扫描（经全程序集独立检索确认：该调用点集合与本项成本面没有交集）；\n"
            + "  Verse.AI.AttackTargetReservationManager::ReleaseAllForTarget(IAttackTarget) ——\n"
            + "     其中的 RemoveAll 全表扫描（带闭包）。\n"
            + "  ⇒ 属部分覆盖（4/8）⇒ 不应记为完全修复。\n"
            + "  ⚠ 边界说明：本模块**不**把「全表扫描」变成零 —— 每个目标第一次被查询时\n"
            + "    仍要扫描一次全表建立子集；省掉的是**同一目标被 N 名战斗员反复查询**时的其余 N-1 次全表扫描。\n"
            + "  ⛔ 与 G3586 的说明保持一致：两者描述同一成本面，结论一致。";

        // ---- 1.7 实测指纹（逐指令实读）----
        private const int CountCodeSize = 66, CountInsns = 34;
        private const int ReserveCodeSize = 83, ReserveInsns = 35;
        private const int ReleaseCodeSize = 196, ReleaseInsns = 94;
        private const int ReleaseAllForTargetCodeSize = 38, ReleaseAllForTargetInsns = 13;
        private const int ReleaseClaimedByCodeSize = 77, ReleaseClaimedByInsns = 33;
        private const int ReleaseAllClaimedByCodeSize = 57, ReleaseAllClaimedByInsns = 26;
        private const int ExposeDataCodeSize = 128, ExposeDataInsns = 38;

        private const string SyntheticMember = "GetReservationsCount_G3587_SYNTHETIC_zzz";
        private const int MaxSubsetEntries = 256;

        private sealed class ResCache
        {
            public readonly Dictionary<Verse.AI.IAttackTarget, List<AttackTargetReservation>> Subsets =
                new Dictionary<Verse.AI.IAttackTarget, List<AttackTargetReservation>>(RefEq.Instance);
        }

        
        private sealed class RefEq : IEqualityComparer<Verse.AI.IAttackTarget>
        {
            internal static readonly RefEq Instance = new RefEq();
            public bool Equals(Verse.AI.IAttackTarget a, Verse.AI.IAttackTarget b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Verse.AI.IAttackTarget o)
            {
                return o == null ? 0 : RuntimeHelpers.GetHashCode(o);
            }
        }

        private static readonly ConditionalWeakTable<Verse.AI.AttackTargetReservationManager, ResCache> Cache =
            new ConditionalWeakTable<Verse.AI.AttackTargetReservationManager, ResCache>();

        private static FieldInfo fReservations;   // Verse.AI.AttackTargetReservationManager::reservations
        private static bool fieldsReady;

        private static long calls, hits, misses, invalidations, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针：Slot=manifest 行号(372)；打点见 Prefix(GetReservationsCount)：Entered=入口 / Fallback=Gate 假放行 / Hit=子集计数写 __result 跳原体 / Miss=各 misses++ 放行路；6 个失效面 Postfix 只做簿记不打点，catch 异常放行不计。
        private const int Slot = 371;

        private static ResCache MakeResCache(Verse.AI.AttackTargetReservationManager ignored) { return new ResCache(); }

        private static bool EnsureFields()
        {
            if (fieldsReady) return fReservations != null;
            fieldsReady = true;
            fReservations = AccessTools.Field(typeof(Verse.AI.AttackTargetReservationManager), "reservations");
            return fReservations != null;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Verse.AI.AttackTargetReservationManager),
                                             "GetReservationsCount",
                                             new Type[] { typeof(Verse.AI.IAttackTarget), typeof(Faction) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        // ── Prefix：在「该目标的子集」上计数，跳过原体的全表扫描 ────────────────
        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "GetReservationsCount",
                      new Type[] { typeof(Verse.AI.IAttackTarget), typeof(Faction) })]
        private static bool Prefix(Verse.AI.AttackTargetReservationManager __instance,
                                   Verse.AI.IAttackTarget target,
                                   Faction faction,
                                   ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || target == null || faction == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureFields()) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                List<AttackTargetReservation> subset = GetSubset(__instance, target);
                if (subset == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int n = 0;
                for (int i = 0; i < subset.Count; i++)
                {
                    Pawn claimant = subset[i].claimant;
                    if (claimant == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版此处会抛 NRE ⇒ 放行原版保持一致
                    if (ReferenceEquals(claimant.Faction, faction)) n++; 
                }
                __result = n;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;          // 命中：跳过原体的全表线性扫描
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3587.子集计数/" + Gate.Desc(e));
                return true;           // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        // ── 子集缓存 ──────────────────────────────────────────────────────────
        private static List<AttackTargetReservation> GetSubset(Verse.AI.AttackTargetReservationManager mgr,
                                                              Verse.AI.IAttackTarget target)
        {
            ResCache c = Cache.GetValue(mgr, MakeResCache);
            List<AttackTargetReservation> sub;
            if (c.Subsets.TryGetValue(target, out sub)) return sub;

            object raw = fReservations.GetValue(mgr);
            List<AttackTargetReservation> all = raw as List<AttackTargetReservation>;
            sub = new List<AttackTargetReservation>();
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    AttackTargetReservation r = all[i];
                    if (r == null) continue;
                    if (ReferenceEquals(r.target, target)) sub.Add(r);
                }
            }
            if (c.Subsets.Count > MaxSubsetEntries) c.Subsets.Clear();
            c.Subsets[target] = sub;
            return sub;
        }

        // ── 失效面：改 reservations 的全部 6 个入口 ────────────────────────────
        private static void Invalidate(Verse.AI.AttackTargetReservationManager mgr)
        {
            if (mgr == null) return;
            invalidations++;
            ResCache c;
            if (Cache.TryGetValue(mgr, out c)) c.Subsets.Clear();
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "Reserve",
                      new Type[] { typeof(Pawn), typeof(Verse.AI.Job), typeof(Verse.AI.IAttackTarget) })]
        private static void PostfixReserve(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.Reserve/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "Release",
                      new Type[] { typeof(Pawn), typeof(Verse.AI.Job), typeof(Verse.AI.IAttackTarget) })]
        private static void PostfixRelease(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.Release/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseAllForTarget",
                      new Type[] { typeof(Verse.AI.IAttackTarget) })]
        private static void PostfixReleaseAllForTarget(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.ReleaseAllForTarget/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseClaimedBy",
                      new Type[] { typeof(Pawn), typeof(Verse.AI.Job) })]
        private static void PostfixReleaseClaimedBy(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.ReleaseClaimedBy/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseAllClaimedBy",
                      new Type[] { typeof(Pawn) })]
        private static void PostfixReleaseAllClaimedBy(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.ReleaseAllClaimedBy/" + Gate.Desc(e)); }
        }

        [HarmonyPatch(typeof(Verse.AI.AttackTargetReservationManager), "ExposeData", new Type[0])]
        private static void PostfixExposeData(Verse.AI.AttackTargetReservationManager __instance)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance); }
            catch (Exception e) { faults++; Gate.Block(State, "G3587.作废.ExposeData/" + Gate.Desc(e)); }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3587要求Gate合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3587仅在宿主代际 1.7 上验证过";

            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3587锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];

            // ① 目标方法形状
            if (S062IlScan.CodeSize(t) != CountCodeSize || S062IlScan.CountInstructions(t) != CountInsns)
                return "G3587锚点失败：GetReservationsCount 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       CountCodeSize + "/" + CountInsns + "，必须 Block。";

            // ② 成本本体锚点：全表扫描就是靠这两次 reservations 读完成的
            int nField = S062IlScan.CountField(t, "reservations", "AttackTargetReservationManager");
            if (nField != 2)
                return "G3587锚点失败：目标方法内 reservations 字段读=" + nField +
                       "，要求 2（取表头 + 取表长），必须 Block。";

            // ③ 失效面：6 个入口逐一断言 1.7 指纹
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "Reserve",
                       new Type[] { typeof(Pawn), typeof(Verse.AI.Job), typeof(Verse.AI.IAttackTarget) },
                       ReserveCodeSize, ReserveInsns, "Reserve(Pawn,Job,IAttackTarget)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "Release",
                       new Type[] { typeof(Pawn), typeof(Verse.AI.Job), typeof(Verse.AI.IAttackTarget) },
                       ReleaseCodeSize, ReleaseInsns, "Release(Pawn,Job,IAttackTarget)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseAllForTarget",
                       new Type[] { typeof(Verse.AI.IAttackTarget) },
                       ReleaseAllForTargetCodeSize, ReleaseAllForTargetInsns, "ReleaseAllForTarget(IAttackTarget)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseClaimedBy",
                       new Type[] { typeof(Pawn), typeof(Verse.AI.Job) },
                       ReleaseClaimedByCodeSize, ReleaseClaimedByInsns, "ReleaseClaimedBy(Pawn,Job)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "ReleaseAllClaimedBy",
                       new Type[] { typeof(Pawn) },
                       ReleaseAllClaimedByCodeSize, ReleaseAllClaimedByInsns, "ReleaseAllClaimedBy(Pawn)")) return LastShapeError;
            if (!Shape(typeof(Verse.AI.AttackTargetReservationManager), "ExposeData", new Type[0],
                       ExposeDataCodeSize, ExposeDataInsns, "ExposeData()")) return LastShapeError;

            // ④ 缓存键所需的字段必须还在
            if (!EnsureFields())
                return "G3587锚点失败：AttackTargetReservationManager::reservations 字段缺失，子集缓存不再成立，必须 Block。";

            // ⑤ 合成成员负对照
            if (AccessTools.Method(typeof(Verse.AI.AttackTargetReservationManager), SyntheticMember,
                                  new Type[] { typeof(Verse.AI.IAttackTarget), typeof(Faction) }) != null)
                return "G3587锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        private static string LastShapeError;

        private static bool Shape(Type owner, string name, Type[] args, int cs, int ins, string label)
        {
            MethodBase m = AccessTools.Method(owner, name, args);
            if (m == null)
            {
                LastShapeError = "G3587锚点失败：" + owner.Name + "::" + label + " 缺失，必须 Block。";
                return false;
            }
            int a = S062IlScan.CodeSize(m), b = S062IlScan.CountInstructions(m);
            if (a != cs || b != ins)
            {
                LastShapeError = "G3587锚点失败：" + owner.Name + "::" + label + " 形状已变（codeSize=" + a +
                                " insns=" + b + "），要求 " + cs + "/" + ins + "，必须 Block。";
                return false;
            }
            return true;
        }

        public static void Clear()
        {
            calls = hits = misses = invalidations = faults = 0;
        }

        public static string Report()
        {
            return "G3587 攻击目标同目标预约计数子集缓存：进入=" + calls + "｜命中=" + hits + "｜未命中放行=" + misses + "｜作废=" + invalidations + "｜异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3587 攻击目标同目标预约计数子集缓存：进入=" + calls + "，命中=" + hits + "，放行=" + misses +
                   "，作废=" + invalidations + "，异常=" + faults;
        }
    }
}
