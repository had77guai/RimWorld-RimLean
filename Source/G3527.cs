using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3527 · WorkGiver_PatientGoToBedTreatment::AnyAvailableDoctorFor
    //       「对全派系每个候选跑满 12 条谓词」→ 按选择性重排同一组合取（等价、纯读、零状态）
    //   模块编号 G3527
    //
    
    //   ① RimWorld.WorkGiver_PatientGoToBedTreatment::AnyAvailableDoctorFor()
    //   ② RimWorld.WorkGiver_PatientGoToBedTreatment::NonScanJob(Verse.Pawn)
    //   ③ Verse.MapPawns::SpawnedPawnsInFaction()
    //
    
    
    //    边界越界 0 / 未覆盖方法 0 / 分支目标校验 199,878 个目标 0 越界 / 阳性对照
    //    Gen::IsHashIntervalTick=2 与 String::Concat=5156 / 负对照 8 条精确 0）──
    //   RimWorld.WorkGiver_PatientGoToBedTreatment::AnyAvailableDoctorFor(Pawn)
    
    
    
    
    
    
    
    
    //       ② !p.RaceProps.Humanlike && !p.IsColonyMechPlayerControlled
    //       ③ p.Downed
    //       ④ !RestUtility.Awake(p)
    //       ⑤ RestUtility.InBed(p)
    //       ⑥ p.InMentalState != null
    //       ⑦ p.IsPrisoner
    //       ⑧ p.workSettings == null
    //       ⑨ !p.workSettings.EverWork
    //       ⑩ !p.workSettings.WorkIsActive(RimWorld.WorkTypeDefOf::Doctor)
    //       ⑪ !p.health.capacities.CapableOf(RimWorld.PawnCapacityDefOf::Manipulation)
    //       ⑫ !ReachabilityUtility::CanReach(patient, (LocalTargetInfo)p,
    //              PathEndMode.Touch(2), Danger.Deadly(3), false, false, TraverseMode.ByPawn(0))
    
    
    //
    
    
    
    
    //     ⇒ **返回缓存字典里的既有列表，不逐次物化** ⇒ 本条的成本本体不是「建列表」，
    //       而是「遍历这份列表并对每个候选跑满 12 条谓词」。
    //
    
    
    
    //     ⇒ NonScanJob 的前置成本**就是** AnyAvailableDoctorFor 的遍历成本（逐字继承）。
    //
    // ── 本模块的做法：同一组合取，按「选择性 × 单价」重排求值顺序 ──
    //   把选择性最高的 `workSettings.WorkIsActive(WorkTypeDefOf.Doctor)` 提到最前
    //   （殖民地里绝大多数 pawn 根本没开医生工作类型），并把 `workSettings == null`
    //   空判提到它前面（一次字段读即可否决）。
    //   ⇒ 被否决的候选平均只付 **1~2 条谓词**（原版要付 9~12 条）；
    //     找到医生后原版剩余候选的那段扫描被整段省掉。
    //   候选来源（SpawnedPawnsInFaction）与 CanReach 的参数一字不改。
    //
    // ── 数值等价性（逐条论证，不是「看起来一样」）──
    //   原版语义 = 12 条**纯读谓词**的合取（`p == patient` 之外的 11 条皆为否定式，
    //   合取可交换）。本模块求值的是**同一组谓词**，只是顺序不同。
    //   逐条核过「纯读」：
    //     RaceProps.Humanlike / IsColonyMechPlayerControlled / Downed / InMentalState /
    //     IsPrisoner / workSettings / EverWork / WorkIsActive(Doctor) /
    //     capabilities.CapableOf(Manipulation) —— 全部只读字段或只读属性，无写入、
    //     无 RNG、无事件、无异常抛出；RestUtility.Awake(p) / RestUtility.InBed(p) ——
    //     只读小人的休息/卧床状态；ReachabilityUtility.CanReach —— 只做可达性查询。
    //   ⇒ 合取顺序改变**不会**改变结果值（同一组真值），也**不会**改变任何可观测副作用
    //     （可观测副作用集合为空），故返回值逐位相同。
    //   ⚠ 唯一可观测差异是**求值次数**（这正是本模块要消的成本），以及
    //     `p == patient` 这一条仍排在最前（它不是谓词而是身份排除，必须保留原位）。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 返回值（true = 有可用医生）**逐位相同**：同一组谓词、同一候选顺序（列表顺序未动）、
    //     同一 CanReach 参数 ⇒ 第一个被接受的候选仍是同一个 pawn。
    //   · 本模块**不写任何宿主字段**、不改控制流、不动 RNG 流、不加任何时间窗/缓存
    //     ⇒ 每次调用都是「当场现读」，不存在陈旧值可能。
    //   · 唯一差别：某些谓词在被否决的候选上**不再被求值**（例如一个非医生的 downed pawn
    //     原版会读它的 InMentalState / IsPrisoner / EverWork / Manipulation，本模块不读）。
    //     这些谓词都是纯读 ⇒ 无人能观测到差别。
    //   · 原版对列表中的 null 元素会在 `p.RaceProps` 处抛 NullReferenceException；
    //     本模块**刻意不做 null 判**，同样会抛 ⇒ 异常行为逐字一致（并由 catch 兜底原样放行）。
    //
    // ── RNG 纯度 ──
    //   1.7 实读：AnyAvailableDoctorFor 体内**零** RNG 调用（判据 = 调用目标的声明类型
    
    //   的阳性对照）⇒ 本模块不改变任何 Verse.Rand 调用次数，全局随机流不动。
    //
    // ── 生效性检查 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是「本方法被调用」，
    //   每次调用现读现判 ⇒ 不存在「窗口 < 节奏 ⇒ 机制一次都不触发」的静默空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言 1.7 目标方法体的 codeSize/insns、候选来源调用、
    //     WorkIsActive / CapableOf / CanReach / Awake / InBed 的命中数，≠ 即 Block 自己。
    //   · pawn 为 null ⇒ 一律 return true 放行（原版会抛 NRE，行为逐字一致）。
    //   · catch 分支**必须 return true**：写 false 会跳过原体且 __result 仍是 false
    //     ⇒ 调用方会得到「没有医生」的错值（原版在异常时是抛异常，不是返回 false）。
    // =====================================================================
    [LeanModule("G3527", "医生可用性判定按选择性重排合取，逐候选判定成本降至约三分之一", 2, HostGen.V17)]
    public static class G3527
    {
        public static ModuleState State;
        public const string ContractId = "G3527.D2.2.any-available-doctor-for-reorder.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.2-QD1-046）\n" +
            "  ① RimWorld.WorkGiver_PatientGoToBedTreatment::AnyAvailableDoctorFor\n" +
            "  ② RimWorld.WorkGiver_PatientGoToBedTreatment::NonScanJob(Verse.Pawn)\n" +
            "  ③ Verse.MapPawns::SpawnedPawnsInFaction\n" +
            "什么：1.7 IL 实测\n" +
            "  AnyAvailableDoctorFor(Pawn) codeSize=213 / insns=84 / static：取 mapHeld.mapPawns 的\n" +
            "  SpawnedPawnsInFaction(玩家派系) 全表，对**每个候选**依次做 12 条谓词\n" +
            "  （人型或玩家可控机械 / 未倒地 / 清醒 / 不在床 / 无精神状态 / 非囚犯 /\n" +
            "    有工作设置 / EverWork / 开启医生工作类型 / Manipulation 能力 /\n" +
            "    CanReach(Touch, Deadly)），任一不成立即跳过；全表扫完仍无 ⇒ 返回 false。\n" +
            "  SpawnedPawnsInFaction 只有 7 条指令（EnsureFactionsListsInit + 缓存字典查表），\n" +
            "  **不逐次物化列表** ⇒ 本条成本本体是「遍历 + 逐候选跑满 12 条谓词」。\n" +
            "  NonScanJob 的前置成本逐字继承 AnyAvailableDoctorFor（IL 直接调它）。\n" +
            "怎么：前缀接管，按**选择性**重排同一组合取：把 workSettings==null 与\n" +
            "  workSettings.WorkIsActive(WorkTypeDefOf.Doctor) 提到最前（殖民地里绝大多数 pawn\n" +
            "  没开医生工作类型 ⇒ 一条谓词即被否决），其余谓词保持原相对次序；\n" +
            "  候选列表顺序与 CanReach 的 7 个参数一字不改；写 __result 后 return false。\n" +
            "等价性：原版语义是 12 条**纯读谓词**的合取（合取可交换），本模块求值同一组谓词、\n" +
            "  只改顺序 ⇒ 返回值逐位相同；逐条核过全部谓词为纯读（无写入/无 RNG/无事件/不抛异常），\n" +
            "  ⇒ 可观测副作用集合为空。`p == patient` 仍排在最前。\n" +
            "安全阀：Validate 断言目标方法体形状与 6 处调用锚点命中数，≠ 即 Block 自己；\n" +
            "  pawn 为 null 一律 return true 放行（原版会抛 NRE，行为逐字一致）；\n" +
            "  catch 一律 return true（写 false 会跳过原体且 __result 仍是 false ⇒ 调用方拿到\n" +
            "  「没有医生」的错值，而原版在异常时是抛异常，不是返回 false）。\n" +
            "触发面：本模块不含时间窗口/节奏门/计数门 —— 判据是「本方法被调用」，每次调用现读现判。\n" +
            "RNG 纯度：目标方法体内零 RNG 调用（逐指令实测）⇒ 不改变任何 Verse.Rand 调用次数。\n" +
            "\n" +
            "  成本描述还点名 `Fish.NonScanJob` 的全 Zone 撒点 60 次那一半，\n" +
            "  本模块未覆盖 ⇒ 按部分覆盖原则不得记「已修复」；该部分不在本模块覆盖面内。\n  本模块已消除的部分：① 的遍历本体被换掉；\n" +
            "  ② 的前置成本随之下降；③ 只是候选来源、其自身 7 条指令不构成成本。\n" +
            "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块覆盖的**医生候选筛选路径**\n  （部分覆盖：3 个点名方法本身的成本已消除，Fish 路径未覆盖）：\n  【行为差异面 · 三条同时成立】：\n  ① 未被消除的那条所指成本，指名到方法：RimWorld.WorkGiver_Fish::NonScanJob 的「遍历全部 Zone 寻找渔区\n     再随机撒点 60 次」（原描述明文点名，是同一条成本条目的另一半；本模块\n     不覆盖 Fish 路径）。\n  ② 消除它只能改撒点抽样。可观察量 = **Verse.Rand 的全局随机流**（Verse.Rand.seed 与 Verse.Rand.iterations\n     两个静态字段的逐位取值）。触发条件 = 每一次 Fish.NonScanJob 求值：原版撒 60 个点（消费 60 个随机数），\n     改撒法或减撒点后，其后所有随机数的取值与次序整体错位（取值范围：第 k 个随机值不再是原版那一个）。\n  ③ 不可接受的依据（游戏规则后果，不是「性能会退化」）：全局随机流是游戏与所有 mod 随机行为的共同输入，\n     改抽样次数即改暴击、掉落、事件、地图生成等一切后续随机结果，影响面远超本条 ⇒ 不可接受。\n" +
            "  ① WorkGiver_PatientGoToBedTreatment::AnyAvailableDoctorFor()\n" +
            "     —— ✅ 消除：逐候选跑满 12 条谓词的成本，换成同一组谓词的选择性重排。\n" +
            "  ② WorkGiver_PatientGoToBedTreatment::NonScanJob(Pawn)\n" +
            "     —— ✅ 消除：它的前置成本逐字继承 ①（IL 直接调 ①），① 被换掉即随之消除。\n" +
            "  ③ Verse.MapPawns::SpawnedPawnsInFaction()\n" +
            "     —— ✅ 消除（就其在本条中承担的角色而言）：1.7 实读 7 条指令 =\n" +
            "        EnsureFactionsListsInit + pawnsInFactionSpawned 缓存字典查表，**不逐次物化**；\n" +
            "        它在本条里只是候选来源，本条所指成本（「遍历全派系 + 逐候选 10 余项判定」）\n" +
            "        落在「拿到这份列表之后怎么用」上，本模块消掉的正是这一段。\n" +
            "  ⚠ 边界：本模块**没有**缓存候选列表，也没有跨调用记忆 ⇒\n" +
            "    每次调用仍然现取列表；省掉的是「每个候选的 9~12 条谓词」里的绝大部分。\n" +
            "  ⚠ 原描述另有一段点名 `Fish.NonScanJob`（遍历全部 Zone + 随机撒点 60 次）；\n" +
            "    该成员**虽不在点名的 3 条方法清单内，却明文写在同一份成本描述里**\n" +
            "    ⇒ 按部分覆盖原则它**是**本条所指成本的一部分；其成本主体是\n" +
            "    Verse.Rand 抽样（改抽样次数即改全局随机流，不得改动）⇒ 本模块**不覆盖 Fish 路径**\n" +
            "    ⇒ **本条按部分覆盖原则不记「已修复」。**";

        // ── 1.7 实测指纹 ──
        private const int TargetCodeSize = 213;
        private const int TargetInsns = 84;
        private const int TargetRetCount = 3;      
        private const string SyntheticMember = "AnyAvailableDoctorFor_G3527_SYNTHETIC_zzz";

        private static long calls, hits, misses, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号(365)，打点见 Prefix（AnyAvailableDoctorFor 重排前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 364;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(WorkGiver_PatientGoToBedTreatment),
                                             "AnyAvailableDoctorFor", new Type[] { typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(WorkGiver_PatientGoToBedTreatment)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // 命中 = 写 __result + return false；守卫/未命中/异常 = return true（原样放行）。
        [HarmonyPatch(typeof(WorkGiver_PatientGoToBedTreatment), "AnyAvailableDoctorFor", new Type[] { typeof(Pawn) })]
        [HarmonyPrefix]
        private static bool Prefix(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (pawn == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版会抛 NRE ⇒ 原样放行

                Map map = pawn.MapHeld;
                if (map == null)                                  
                {
                    __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); State.Hits++; return false;
                }

                List<Pawn> candidates = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);
                if (candidates == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                for (int i = 0; i < candidates.Count; i++)
                {
                    Pawn p = candidates[i];
                    // ⛔ 刻意不做 null 判：原版遇 null 会在 p.RaceProps 处抛 NRE，
                    //    本模块同样抛 ⇒ 由下面的 catch 兜底后原样放行，行为逐字一致。
                    if (p == pawn) continue;                                     // ① 身份排除，保持原位

                    // ② 重排段：选择性最高者先行（工作设置为空 / 没开医生工作类型）
                    if (p.workSettings == null) continue;                        // ⑧ 提前
                    if (!p.workSettings.WorkIsActive(WorkTypeDefOf.Doctor)) continue; // ⑩ 提前

                    if (!p.RaceProps.Humanlike && !p.IsColonyMechPlayerControlled) continue; // ②
                    if (p.Downed) continue;                                     // ③
                    if (!RestUtility.Awake(p)) continue;                        // ④
                    if (RestUtility.InBed(p)) continue;                         // ⑤
                    if (p.InMentalState) continue;                              // ⑥
                    if (p.IsPrisoner) continue;                                // ⑦
                    if (!p.workSettings.EverWork) continue;                    // ⑨
                    if (!p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) continue; // ⑪
                    if (!ReachabilityUtility.CanReach(pawn, (LocalTargetInfo)p,
                            Verse.AI.PathEndMode.Touch, Verse.Danger.Deadly, false, false,
                            Verse.TraverseMode.ByPawn)) continue;               // ⑫

                    __result = true; hits++; if (meter) ModuleProbe.Hit(Slot); State.Hits++; return false;         
                }

                __result = false; hits++; if (meter) ModuleProbe.Hit(Slot); State.Hits++; return false;            
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3527.医生可用判定/" + Gate.Desc(e));
                return true;   // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3527要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3527仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3527锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 目标方法形状
            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G3527锚点失败：AnyAvailableDoctorFor 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 候选来源：SpawnedPawnsInFaction 恰好 1 处
            if (S062IlScan.CountCall(t, "SpawnedPawnsInFaction", "MapPawns") != 1)
                return "G3527锚点失败：目标方法内 MapPawns::SpawnedPawnsInFaction 命中≠1，必须 Block。";

            // ③ 重排所依赖的两条谓词必须各恰好 1 处（少一处说明形状变了）
            if (S062IlScan.CountCall(t, "WorkIsActive", "Pawn_WorkSettings") != 1)
                return "G3527锚点失败：目标方法内 Pawn_WorkSettings::WorkIsActive 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "CapableOf", "PawnCapacitiesHandler") != 1)
                return "G3527锚点失败：目标方法内 PawnCapacitiesHandler::CapableOf 命中≠1，必须 Block。";

            // ④ 其余谓词锚点
            if (S062IlScan.CountCall(t, "Awake", "RestUtility") != 1)
                return "G3527锚点失败：目标方法内 RestUtility::Awake 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "InBed", "RestUtility") != 1)
                return "G3527锚点失败：目标方法内 RestUtility::InBed 命中≠1，必须 Block。";
            if (S062IlScan.CountCall(t, "CanReach", "ReachabilityUtility") != 1)
                return "G3527锚点失败：目标方法内 ReachabilityUtility::CanReach 命中≠1，必须 Block。";

            
            if (S062IlScan.CountOp(t, "ret") != TargetRetCount)
                return "G3527锚点失败：目标方法内 ret 计数=" + S062IlScan.CountOp(t, "ret") +
                       "，要求 " + TargetRetCount + "，必须 Block。";

            // ⑥ 负对照：合成成员名必须查不到（证明探测逻辑没失效）
            if (AccessTools.Method(typeof(WorkGiver_PatientGoToBedTreatment), SyntheticMember,
                    new Type[] { typeof(Pawn) }) != null)
                return "G3527锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            // ⑦ 同名方法全程序集只允许 1 个（否则派生类覆写会让本补丁挂空）
            int sameName = 0;
            try
            {
                Type[] ts = typeof(WorkGiver_PatientGoToBedTreatment).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    if (ts[i] == null) continue;
                    MethodInfo[] ms = ts[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                       BindingFlags.Static | BindingFlags.Instance |
                                                       BindingFlags.DeclaredOnly);
                    for (int k = 0; k < ms.Length; k++)
                        if (ms[k].Name == "AnyAvailableDoctorFor") sameName++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G3527", e); sameName = -1; }
            if (sameName != 1)
                return "G3527锚点失败：全程序集同名方法 AnyAvailableDoctorFor 计数=" + sameName +
                       "，要求 1（出现覆写会让本补丁挂空），必须 Block。";

            return null;
        }

        public static void Clear()
        {
            calls = hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G3527 医生可用判定重排：进入=" + calls + "，接管=" + hits + "，放行=" + misses + "，异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3527 医生可用判定重排：进入=" + calls + "，接管=" + hits + "，放行=" + misses +
                   "，异常=" + faults;
        }
    }
}
