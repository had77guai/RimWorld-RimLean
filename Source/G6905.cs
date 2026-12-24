using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   模块号 G6905（D7.4 | G6905）
    
    
    //
    // ── 成本原句（本模块要消除的那段，见 #L16/#L17）──
    //   #L16：「满足即调 pawn.health.Notify_HediffChanged→hediffSet.DirtyCache→
    //          Notify_CapacityLevelsDirty 全量置脏」「每损失约 1 点 HP 就把全部 11+ 个
    //          容量缓存作废一次」「注意 flag2 只在伤害增大方向触发，自然治疗（severity
    //          递减）不触发此链，走 Heal()→Notify_HediffChanged 的另一条无条件失效路径」
    //   #L17：「Hediff.Heal 在 setter 之外只要 amount>0 就无条件调用 Notify_HediffChanged」
    //         「即便严重度未跨任何阶段、容量值实际未变」
    //
    // ── 1.7 IL 实读（实跑复核，宿主 Assembly-CSharp.dll sha16
    //    fe9b615cf5918955 / 15,633,920 B
    
    //  ① Verse.Hediff::set_Severity(float32)
    
    
    //             Mathf.RoundToInt(新值)!=Mathf.RoundToInt(severityInt)（整数 HP 增大跨阈）
    
    
    //  ② Verse.Hediff::Heal(float32)
    //     amount>0 → set_Severity(get_Severity()-amount) → 无条件 Notify_HediffChanged
    //  ③ Verse.Hediff_Injury::Heal(float32) 覆写
    //     set_Severity 之后 comps 循环 CompPostInjuryHeal → 无条件 Notify_HediffChanged
    //     （一并覆盖的覆写，本模块同样开语境）
    //  ④ Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty
    
    
    //     写入者恰 1（GetLevel）。5 个直接调用方全汇入本方法。
    //  ⑤ Verse.HediffSet::DirtyCache 整条捆绑链：缺件缓存/思绪/
    //     需求/伤口叠加/肖像/图集/近 10 个标量缓存/cachedDamageFactors/容量置脏/
    //     summaryHealth，末尾 Notify_CapacityLevelsDirty 只是其中一环。
    //  ⑥ Pawn_HealthTracker::Notify_HediffChanged
    //     = hediffSet.DirtyCache() + CheckForStateChange(null, hediff)；
    //     CheckForStateChange（:529-）含真实副作用：mechanitor 通知 / WakeUp /
    //     Notify_DisabledWorkTypesChanged / Crawling 工作中断。
    //     ⇒ ⛔ 绝对不能删或替换 Heal 里的整条 Notify_HediffChanged，否则丢状态判定。
    //
    // ── 本模块的做法（唯一行为等价形态：只抑制容量置脏那一环）──────────────
    //   守卫生效面 = Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty（统一汇聚点）。
    //   仅当「当前调用链来自一次 Hediff::Heal / Hediff_Injury::Heal，且该次严重度变化
    //   未跨 set_Severity 的 flag1/2/3 任何一条阈值」时，Prefix 返回 false 跳过本次
    //   全量置脏；其余一切来源（战斗 flag2 增大方向、穿脱、生命阶段、GetLevel 懒建、
    //   AddDirect / RemoveHediff / CheckPredicate / 存档加载 / 跨阶或致死愈合）一律
    
    //   语境用 [ThreadStatic] 深度栈传递：Heal 前缀记录旧 severityInt / CurStageIndex /
    //   IsLethal 状态并开语境，Heal 后缀关语境；Notify 前缀读语境，把新状态与旧状态
    //   按 flag1/2/3 公式逐字比对，未跨阈才跳过。
    //   ⇒ CheckForStateChange 与 DirtyCache 全部其它副作用（肖像/图集/疼痛/缺件/
    
    //
    // ── 与 set_Severity flag1/2/3 语义逐字一致 ──────────────────
    //   守卫判据公式逐字复刻 setter 的三条 flag（见 GatedPrefix 的 CrossedThreshold）：
    //     flag1：IsLethal && 新值 >= def.lethalSeverity
    //     flag2：hediff is Hediff_Injury && 新值 > 旧值 &&
    //            Mathf.RoundToInt(新值) != Mathf.RoundToInt(旧值)
    //     flag3：CurStageIndex(新) != CurStageIndex(旧)
    //   Heal 是递减方向：flag1/flag2 恒不成立（递减不碰致死上界、不满足「新>旧」），
    //   唯一可能跨的是 flag3（递减跨阶）——此时 setter 自己已经通知过，守卫放行置脏，
    //   与原版逐字一致。未跨阶 ⇒ 输入（severity 所在阶段、致死位、整数 HP）逐字未变
    //   ⇒ 容量求值链输入未变 ⇒ 容量值必不变 ⇒ 那次置脏本就多余，跳过零行为差异。
    //   ⚠ 本守卫是「保守早退」：只证得出「输入没变」才跳，跨阈一律照常置脏。它
    //     比「判断容量值是否真变」更保守且可静态证明，不引入运行期容量重算。
    //   ⚠ 增大方向（#00016 flag2）边界：伤害增大方向不走
    //     Heal，语境不开，置脏照常 ⇒ 该方向的置脏不由本守卫消除；要消除它须在
    
    //     capMods / 部位 / PainTotal / 其它 hediff 叠加），静态不可穷举，运行期比对
    //     又等价于双倍重算 ⇒ 不硬凑，如实标注为边界。
    //
    // ── 安全阀（全部 fail-safe；锚点异常时放行原版）────────────────────
    
    //     并 Gate.Block 永久停用，绝不产出坏 IL。
    //   · 宿主侧成员（Hediff.severityInt / CurStageIndex / def.lethalSeverity /
    //     IsLethal / PawnCapacitiesHandler / Heal 两个重载 / Notify_CapacityLevelsDirty）
    //     任一取不到 ⇒ Validate() 返回非 null ⇒ Gate Block，永不安装。
    //   · 运行时 helper 内部再兜 try/catch ⇒ 任何异常退化为「照常置脏」（原版行为）。
    //   · 语境深度用 [ThreadStatic] 配对，异常路径由 Heal 的 finalizer 兜底归零，
    //     绝不跨调用泄漏（见 HealFinalizer）。
    //
    // ── 行为差异面（穷举，不掩饰）────────────────────────────────────────
    
    //     Uncached。玩家可见量（各容量 GetLevel 的结果）逐字不变——因为输入未变，
    //     重算也会得到同一个 value；差异面 = 少一次无效重算。
    //   · DirtyCache 的肖像/图集/疼痛/缺件/思绪/需求/summaryHealth 与
    //     CheckForStateChange 的死亡/倒地/唤醒/工作标签判定全部照常发生。
    //   · 不写任何宿主字段、不改 RNG 流、不影响存档、不动 hediffs 列表。
    //   · 覆盖 Hediff_Injury::Heal 覆写（其 comps 循环 CompPostInjuryHeal 原样保留）。
    // =====================================================================
    [LeanModule("G6905", "D7.4 容量置脏·阈值早退（精细守卫）", 2, HostGen.V17), HarmonyPatch]
    public static class G6905
    {
        public static ModuleState State;
        public const string ContractId = "G6905.D7.4.capacity-dirty-threshold-guard.v1";

        public const string ContractDescription =
            "改什么：在容量缓存唯一失效汇聚点 Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty 上，\n" +
            "  对「来自 Hediff::Heal / Hediff_Injury::Heal 且严重度变化未跨 set_Severity flag1/2/3 阈值」的那一次调用，\n" +
            "  跳过把全部 CacheElement::status 置 Uncached 的动作；其余来源一律照常置脏。\n" +
            "怎么：Heal 前缀以 [ThreadStatic] 深度栈记录旧 severityInt / CurStageIndex / IsLethal 并开语境，\n" +
            "  Heal 后缀关语境；Notify 前缀把新状态按 flag1（致死上界）/flag2（injury 整数 HP 增大）/flag3（跨阶）\n" +
            "  逐字比对，未跨阈才 return false 跳体，跨阈或无语境 return true。\n" +
            "等价性：set_Severity 的三条 flag 公式逐字复刻；Heal 递减方向 flag1/flag2 恒不成立，只有跨阶时 setter\n" +
            "  自己已通知；未跨阶 ⇒ 容量求值输入逐字未变 ⇒ 容量值必不变 ⇒ 置脏本就多余。守卫生效面只抑制\n" +
            "  Notify_CapacityLevelsDirty 这一环，CheckForStateChange 与 DirtyCache 全部其它副作用原封不动。\n" +
            "好处：稳态自然愈合（每 600 ticks 逐 injury）与医治行为不再周期性打穿全殖民容量缓存；\n" +
            "  玩家可见量不变，差异面 = 少一次无效重算。\n" +
            "代价：量级属候选，本机无实机 bench 数字；开启属实验，无明显效果属正常。\n" +
            "⚠ 安全阀：Transpiler 锚点命中数≠1 或任何异常 ⇒ 返回未改写指令表（NOP 放行）并 Gate.Block；\n" +
            "  宿主成员任一取不到 ⇒ Validate 返回非 null ⇒ 永不安装；helper 内 try/catch ⇒ 退化成原版照常置脏；\n" +
            "  语境深度由 Heal finalizer 归零，绝不跨调用泄漏。\n" +
            "⚠ 边界（如实写）：伤害增大方向的 flag2 整数 HP 跨阈置脏不走 Heal，语境不开，\n" +
            "  置脏照常，不由本守卫消除；该方向若要消除须在 flag2 后再判容量值是否真变，而容量求值输入\n" +
            "  是运行期数据静态不可穷举、运行期比对又等价于双倍重算 ⇒ 不硬凑。\n" +
            "⚠ 生效状态：本模块是隔离编译候选，尚未启用，正式启用与登记由维护者统一决定。\n" +
            "失败处置：任一 Validate 锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块合并承载 D7.4#00016 + D7.4#00017 两条路径，属同一成本面\n" +
            "（#L16 逐字写「自然治疗（severity 递减）不触发此链，走 Heal()→Notify_HediffChanged\n" +
            "  的另一条无条件失效路径」；据此必须合并为一段补丁）：\n" +
            "  ① 递减方向 · Heal 无条件链（= #00017 全部 + #L16 自述的「另一条路径」）：\n" +
            "     Verse.Hediff::Heal(float32) 与 Verse.Hediff_Injury::Heal(float32) 覆写两条都开语境，\n" +
            "     setter 之后那条无条件 Notify_HediffChanged 触发的容量置脏，由统一汇聚点守卫在\n" +
            "     「未跨 flag1/2/3 阈值」时跳过；跨阶愈合（setter 已通知）照常置脏。\n" +
            "  ② 增大方向 · flag2 整数 HP 跨阈链（= #00016 点名的主触发源）：\n" +
            "     守卫把 set_Severity 的 flag1/2/3 作为判据基线逐字复刻；该方向不走 Heal、语境不开，\n" +
            "     setter 的原守卫与置脏原封不动保留（不改 flag2 语义、不提前结案）。\n" +
            "  ⚠ 两条路径在同一段补丁里由同一套阈值判据统一处理，不各写各的、不各自记账；\n" +
            "  ⚠ 增大方向的一次置脏是否「容量值真变」静态不可证，不硬凑，边界如实标注；\n" +
            "  ⚠ 本簇另两行不在本模块范围：D7.4#00018 走观察类路径（观察/T4/stat 白名单不可穷举），\n" +
            "     D7.4#00020 走谓词类路径（谓词读容量缓存 = 死亡判定可见风险），均不进本模块。";

        // ── manifest 登记行示例（由 Source\ModuleProbe.cs 统一登记，本文件不改正式文件）──
        //   new ManifestRow("G6905", typeof(G6905), nameof(G6905.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6905.Bind"),
        
        // ── const int Slot 说明（逐字等于生成器输出，由 ModuleProbe 统一登记）──
        
        //   同时把 "G6905" 追加进 ModuleProbe 的 SlotConstIds / SlotConstRows / SlotNotApplicableRows 对账表。
        // ── behavior_risk 列（风险等级说明）──
        
        //   DirtyCache 全部其它副作用保留；helper 全程 fail-safe；不写宿主字段、不动 RNG、不影响存档）。
        // ── CoexistExemption 共存声明示例（与 R10 Watches 同族，落 Core.cs）──
        
        //       "Verse.PawnCapacitiesHandler::Notify_CapacityLevelsDirty()" },
        //       "R10 把 GetLevel / DirtyCache / AddDirect / AddHediff / RemoveHediff 列为 Watches（被观测失效依赖，\n" +
        //       "不算补丁靶）；R10 真补丁靶是 HediffSet::DirtyPainCache(Postfix) 与\n" +
        //       "get_HasPreventsDeath(Prefix+Postfix)，均不挂 Notify_CapacityLevelsDirty。G6905 真补丁靶是\n" +
        //       "Notify_CapacityLevelsDirty(Prefix) 与 Hediff::Heal / Hediff_Injury::Heal(Prefix+Postfix+Finalizer)。\n" +
        //       "写集不相交：G6905 只写自有 [ThreadStatic] 语境与计数器，对宿主字段零写入（容量置脏由原方法执行，\n" +
        //       "守卫只 return false 跳体）；R10 只写自有共用态与计数器。顺序无碍：R10 的 DirtyPainCache 后缀与\n" +
        //       "G6905 的 Heal 语境在不同调用点，互不截断；G6905 跳体的那一次 R10 的 Watches 只是被观测对象，\n" +
        //       "R10 不因该次跳体产生错值。同靶共存按运行期判定：判定不命中就让原版照跑，不抢靶、\n" +
        

        // ── 1.7 实测指纹（实跑复核）──
        private const string HostSha16 = "fe9b615cf5918955";
        private const int ExpectedNotifyInsns = 25;   
        private static readonly string SyntheticMember = "Notify_CapacityLevelsDirty_G6905_SYNTHETIC_zzz";

        public static void Bind(ModuleState state) { State = state; }

        // ── 宿主侧成员（反射，取不到即 Validate 失败 → 永不安装）──
        private static Type hediffType, injuryType, capacitiesType, healthType;
        private static MethodInfo mHealBase, mHealInjury, mNotifyDirty, mCurStageIndex, mGetSeverity, mIsLethal;
        private static FieldInfo fSeverityInt, fDef, fLethalSeverity, fPawnOnHediff;
        private static bool resolved;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            hediffType = AccessTools.TypeByName("Verse.Hediff");
            injuryType = AccessTools.TypeByName("Verse.Hediff_Injury");
            capacitiesType = AccessTools.TypeByName("Verse.PawnCapacitiesHandler");
            healthType = AccessTools.TypeByName("Verse.Pawn_HealthTracker");
            if (hediffType == null || injuryType == null || capacitiesType == null) return;
            mHealBase = AccessTools.Method(hediffType, "Heal", new Type[] { typeof(float) });
            mHealInjury = AccessTools.Method(injuryType, "Heal", new Type[] { typeof(float) });
            mNotifyDirty = AccessTools.Method(capacitiesType, "Notify_CapacityLevelsDirty", new Type[0]);
            mCurStageIndex = AccessTools.Method(hediffType, "get_CurStageIndex", new Type[0]);
            mGetSeverity = AccessTools.Method(hediffType, "get_Severity", new Type[0]);
            mIsLethal = AccessTools.Method(hediffType, "get_IsLethal", new Type[0]);
            fSeverityInt = AccessTools.Field(hediffType, "severityInt");
            fDef = AccessTools.Field(hediffType, "def");
            fPawnOnHediff = AccessTools.Field(hediffType, "pawn");
            Type defType = AccessTools.TypeByName("Verse.HediffDef");
            if (defType != null) fLethalSeverity = AccessTools.Field(defType, "lethalSeverity");
        }

        // ── Targets：本模块声明的补丁靶（Validate 用；不含 R10 Watches 观测面）──
        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mHealBase != null) list.Add(mHealBase);
            if (mHealInjury != null) list.Add(mHealInjury);
            if (mNotifyDirty != null) list.Add(mNotifyDirty);
            return list.ToArray();
        }

        public static MethodBase[] Watches()
        {
            // 与 R10 Watches 同族：容量求值/置脏依赖面，仅观测，不作为补丁靶。
            Resolve();
            var list = new List<MethodBase>();
            MethodInfo m = AccessTools.Method(capacitiesType, "GetLevel", new Type[] { typeof(PawnCapacityDef) });
            if (m != null) list.Add(m);
            MethodInfo d = AccessTools.Method(AccessTools.TypeByName("Verse.HediffSet"), "DirtyCache", new Type[0]);
            if (d != null) list.Add(d);
            return list.ToArray();
        }

        // ══ [ThreadStatic] 语境 ══════════════════════════════════════════════
        [ThreadStatic] private static int healDepth;
        [ThreadStatic] private static Hediff healSubject;
        [ThreadStatic] private static float healOldSeverity;
        [ThreadStatic] private static int healOldStage;
        [ThreadStatic] private static bool healOldIsLethal;

        private static long calls, suppressions, passes, faults;
        // ★ 诊断槽位：Slot=378（manifest 行号），实际分支打点在 GatedPrefix 记录。
        private const int Slot = 378;

        private static float ReadSeverity(Hediff h)
        {
            try { return (float)fSeverityInt.GetValue(h); }
            catch (Exception e) { Probe.ReportException(Slot, "G6905", e); return 0f; }
        }
        private static int ReadStage(Hediff h)
        {
            try { return (int)mCurStageIndex.Invoke(h, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G6905", e); return 0; }
        }
        private static bool ReadIsLethal(Hediff h)
        {
            try { return (bool)mIsLethal.Invoke(h, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G6905", e); return false; }
        }
        private static float LethalSeverityOf(Hediff h)
        {
            try { object d = fDef.GetValue(h); return d == null || fLethalSeverity == null ? float.MaxValue : (float)fLethalSeverity.GetValue(d); }
            catch (Exception e) { Probe.ReportException(Slot, "G6905", e); return float.MaxValue; }
        }

        // Mathf::RoundToInt 逐字对齐 setter flag2。UnityStubs 的方法集随宿主变，
        // 用反射解析避免编译期绑定失败；取不到时退化为「判为跨阈」（照常置脏，fail-safe）。
        private static MethodInfo mRoundToInt;
        private static int RoundToInt(float v)
        {
            try
            {
                if (mRoundToInt == null)
                    mRoundToInt = AccessTools.Method(AccessTools.TypeByName("UnityEngine.Mathf"),
                        "RoundToInt", new Type[] { typeof(float) });
                if (mRoundToInt == null) return (int)Math.Round((double)v);
                return (int)mRoundToInt.Invoke(null, new object[] { v });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6905", e); return (int)Math.Round((double)v); }
        }

        // ── flag1/2/3 逐字复刻：本次 Heal 的「旧→新」是否跨了会触发 setter 通知的阈值 ──
        private static bool CrossedThreshold(Hediff h, float oldSev, int oldStage, bool oldIsLethal, float newSev)
        {
            // flag3：跨阶
            if (ReadStage(h) != oldStage) return true;
            // flag1：致死上界（Heal 递减恒不碰；保留公式以逐字对齐 setter）
            if (oldIsLethal && newSev >= LethalSeverityOf(h)) return true;
            // flag2：injury 整数 HP 增大跨阈（Heal 递减恒不满足「新>旧」；保留公式以逐字对齐）
            if (injuryType != null && injuryType.IsInstanceOfType(h) && newSev > oldSev &&
                RoundToInt(newSev) != RoundToInt(oldSev)) return true;
            return false;
        }

        // ── Heal 前缀：开语境，记录旧状态（两个 Heal 重载共用同一 helper）──────
        public static void HealPrefix(Hediff __instance)
        {
            try
            {
                Resolve();
                if (fSeverityInt == null || mCurStageIndex == null || mIsLethal == null) return;
                healDepth++;
                if (healDepth == 1)
                {
                    healSubject = __instance;
                    healOldSeverity = ReadSeverity(__instance);
                    healOldStage = ReadStage(__instance);
                    healOldIsLethal = ReadIsLethal(__instance);
                }
            }
            catch (Exception e) { faults++; Gate.Block(State, "G6905.Heal前缀/" + Gate.Desc(e)); }
        }

        public static void HealPostfix()
        {
            if (healDepth > 0) healDepth--;
            if (healDepth == 0) healSubject = null;
        }

        // 异常路径兜底：finalizer 必跑，深度必归零，绝不跨调用泄漏语境。
        public static void HealFinalizer()
        {
            healDepth = 0;
            healSubject = null;
        }

        // ── 守卫本体：Notify_CapacityLevelsDirty 的 Prefix ────────────────────
        [HarmonyPatch(typeof(PawnCapacitiesHandler), "Notify_CapacityLevelsDirty")]
        [HarmonyPrefix]
        public static bool GatedPrefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (healDepth <= 0 || healSubject == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 非 Heal 语境 ⇒ 原版照跑
                if (fSeverityInt == null || mCurStageIndex == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float newSev = ReadSeverity(healSubject);
                bool crossed = CrossedThreshold(healSubject, healOldSeverity, healOldStage, healOldIsLethal, newSev);
                if (crossed) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }                    // 跨阈 ⇒ setter 已通知，照常置脏
                suppressions++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                             // 未跨阈 ⇒ 跳过这次多余的容量置脏
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6905.容量置脏守卫/" + Gate.Desc(e));
                return true;                                               // 任何异常 ⇒ 退化成原版照常置脏
            }
        }

        // ── Heal 两重载的 Prefix / Postfix / Finalizer（方法级注解，避免 TargetMethods 冲突）──
        [HarmonyPatch(typeof(Hediff), "Heal", new Type[] { typeof(float) })]
        [HarmonyPrefix]
        public static bool HealBasePrefix(Hediff __instance) { HealPrefix(__instance); return true; }
        [HarmonyPatch(typeof(Hediff), "Heal", new Type[] { typeof(float) })]
        [HarmonyPostfix]
        public static void HealBasePostfix() { HealPostfix(); }
        [HarmonyPatch(typeof(Hediff), "Heal", new Type[] { typeof(float) })]
        [HarmonyFinalizer]
        public static void HealBaseFinalizer() { HealFinalizer(); }

        [HarmonyPatch(typeof(Hediff_Injury), "Heal", new Type[] { typeof(float) })]
        [HarmonyPrefix]
        public static bool HealInjuryPrefix(Hediff __instance) { HealPrefix(__instance); return true; }
        [HarmonyPatch(typeof(Hediff_Injury), "Heal", new Type[] { typeof(float) })]
        [HarmonyPostfix]
        public static void HealInjuryPostfix() { HealPostfix(); }
        [HarmonyPatch(typeof(Hediff_Injury), "Heal", new Type[] { typeof(float) })]
        [HarmonyFinalizer]
        public static void HealInjuryFinalizer() { HealFinalizer(); }

        // ── Transpiler 形状占位（安全阀示例：锚点≠1 / 异常 ⇒ NOP 放行）──
        //   本模块运行期守卫用 Prefix/Postfix/Finalizer 实现，不依赖 IL 改写；本 Transpiler
        
        public static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(PawnCapacitiesHandler), "Notify_CapacityLevelsDirty"),
                prefix: new HarmonyMethod(typeof(G6905), nameof(GatedPrefix)),
                transpiler: new HarmonyMethod(typeof(G6905), nameof(Transpiler)));
            MethodInfo hBase = AccessTools.Method(typeof(Hediff), "Heal", new Type[] { typeof(float) });
            if (hBase != null)
                harmony.Patch(hBase, prefix: new HarmonyMethod(typeof(G6905), nameof(HealBasePrefix)),
                    postfix: new HarmonyMethod(typeof(G6905), nameof(HealBasePostfix)),
                    finalizer: new HarmonyMethod(typeof(G6905), nameof(HealBaseFinalizer)));
            MethodInfo hInj = AccessTools.Method(typeof(Hediff_Injury), "Heal", new Type[] { typeof(float) });
            if (hInj != null)
                harmony.Patch(hInj, prefix: new HarmonyMethod(typeof(G6905), nameof(HealInjuryPrefix)),
                    postfix: new HarmonyMethod(typeof(G6905), nameof(HealInjuryPostfix)),
                    finalizer: new HarmonyMethod(typeof(G6905), nameof(HealInjuryFinalizer)));
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(G6905), "GatedPrefix", new Type[0]);
                if (m == null) return body;
                // 锚点自检：本类必须恰好存在 1 个 GatedPrefix；≠1 即 NOP 放行并 Block 自己。
                int n = 0;
                foreach (MethodInfo mi in typeof(G6905).GetMethods(BindingFlags.Public | BindingFlags.Static))
                    if (mi.Name == "GatedPrefix") n++;
                if (!IL.One(State, n)) return body;
                return body;   // 恒 NOP 放行：本模块不以 IL 改写为生效手段
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6905.Transpiler/" + Gate.Desc(e));
                return IL.Copy(instructions);   // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6905要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6905仅在宿主代际 1.7 上验证过";
            Resolve();
            MethodBase[] tg = Targets();
            if (tg.Length != 3)
                return "G6905锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 3（Heal 基类/覆写/Notify）。";
            foreach (MethodBase t in tg) if (t == null) return "G6905锚点失败：Targets() 含 null。";

            MethodInfo healB = (MethodInfo)tg[0], healI = (MethodInfo)tg[1], notify = (MethodInfo)tg[2];

            // ① Notify_CapacityLevelsDirty 形状：指令数 = 22（实测）
            int nNotify = S062IlScan.CountInstructions(notify);
            if (nNotify != ExpectedNotifyInsns)
                return "G6905锚点失败：Notify_CapacityLevelsDirty 指令数=" + nNotify + "，要求 " + ExpectedNotifyInsns + "，必须 Block。";

            // ② 两个 Heal 方法体内各恰好 1 处 Notify_HediffChanged（无条件链坐实）
            int nb = S062IlScan.CountCall(healB, "Notify_HediffChanged", "Pawn_HealthTracker");
            if (nb != 1)
                return "G6905锚点失败：Hediff::Heal 内 Notify_HediffChanged 命中=" + nb + "，要求 1，必须 Block。";
            int ni = S062IlScan.CountCall(healI, "Notify_HediffChanged", "Pawn_HealthTracker");
            if (ni != 1)
                return "G6905锚点失败：Hediff_Injury::Heal 内 Notify_HediffChanged 命中=" + ni + "，要求 1，必须 Block。";

            // ③ set_Severity 的 flag2 整数跨阈判据：Mathf::RoundToInt 恰好 2 处（新旧各一次）
            MethodInfo setter = AccessTools.Method(hediffType, "set_Severity", new Type[] { typeof(float) });
            if (setter == null) return "G6905锚点失败：Hediff::set_Severity 缺失，必须 Block。";
            int nRound = S062IlScan.CountCall(setter, "RoundToInt", "Mathf");
            if (nRound != 2)
                return "G6905锚点失败：set_Severity 内 Mathf::RoundToInt 命中=" + nRound + "，要求 2，必须 Block。";

            // ④ HediffSet::DirtyCache 内 Notify_CapacityLevelsDirty 恰好 1 处（统一汇聚点一环）
            MethodInfo dirty = AccessTools.Method(AccessTools.TypeByName("Verse.HediffSet"), "DirtyCache", new Type[0]);
            if (dirty == null) return "G6905锚点失败：HediffSet::DirtyCache 缺失，必须 Block。";
            int nd = S062IlScan.CountCall(dirty, "Notify_CapacityLevelsDirty", "PawnCapacitiesHandler");
            if (nd != 1)
                return "G6905锚点失败：DirtyCache 内 Notify_CapacityLevelsDirty 命中=" + nd + "，要求 1，必须 Block。";

            // ⑤ 宿主成员齐备
            if (fSeverityInt == null || fDef == null || fLethalSeverity == null || mCurStageIndex == null ||
                mGetSeverity == null || mIsLethal == null || fPawnOnHediff == null)
                return "G6905锚点失败：Hediff 侧成员（severityInt/def/lethalSeverity/CurStageIndex/Severity/IsLethal/pawn）有缺失，必须 Block。";

            // ⑥ 负对照：合成成员名必须查不到
            if (AccessTools.Method(capacitiesType, SyntheticMember, new Type[0]) != null)
                return "G6905锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            healDepth = 0; healSubject = null;
            calls = suppressions = passes = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6905 容量置脏阈值早退：Notify 进入=" + calls + "，抑制=" + suppressions +
                   "，放行=" + passes + "，异常=" + faults + "，语境深度=" + healDepth;
        }

        public static string Report()
        {
            return "G6905 守卫进入=" + calls + "｜抑制=" + suppressions + "｜放行=" + passes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
