using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    
    //   补丁目标：Verse.AI.AttackTargetsCache::GetPotentialTargetsFor(IAttackTargetSearcher)
    //   成本段：段 E + 段 F —— 暴动囚徒/越狱分支（IsPrisonBreaking → HostFaction →
    
    //           起义奴隶分支（IsRebelling → 自身 Faction → SpawnedPawnsInFaction 全表 index
    
    
    //   做法：把段 E、段 F 各自那一条 `call GenHostility::HostileTo(Thing,Thing)` 用 IL.Redirect
    //         换成同签名 G6903.HostileToMemo(Thing,Thing)。该 helper 在【单次 GetPotentialTargetsFor
    //         调用作用域内】用 (a.thingIDNumber, b.thingIDNumber) 记忆 HostileTo 结果：命中直接返回，
    //         未命中调原版并存表。作用域由 [HarmonyPrefix]（depth++ / 首次建表）+
    //         [HarmonyFinalizer]（depth-- / 归零清表，finally 语义、原体抛异常时照样执行）配对界定。
    //   ⚠⚠ 记忆寿命 = **单次方法调用内（用完即弃）**，绝不跨到下一次调用、更不跨 tick。
    //     设计硬约束：⛔ 不许做成「整 tick 内跨十几个搜索者共用」——
    //     GenHostility::HostileTo(Thing,Thing) 依赖 20+ 世界状态 getter（Faction/HostFaction/
    //     MentalState/IsPrisoner/IsSlave/IsPrisonBreaking/IsRebelling/Invisibility/Trait/…），
    //     同一 tick 内状态可变；跨搜索者共用会让战场状态一变就选错目标 = 玩家可见风险。
    //     收窄到单次调用内后：世界状态在单次同步调用内不变（等价性依据在「单次调用内」更强），
    //     失效面收敛为空，无需任何 tick 边界补丁点、无需逐事件失效、无零通知写入原语问题。
    
    //   ⚠ 本模块【只改段 E/F】：段 B 由 G6902、段 C/D 由 G6904 各管各的；三模块段区间互不重叠；
    //     段边界靠【不被任何模块 redirect 的骨架指令】界定 ⇒ 三个转译链式作用时顺序无关。
    //   ⚠ 键充分性（复核要求核对）：HostileTo 是 (Thing,Thing)->bool 的确定性谓词，
    //     结果只由两个入参决定、与候选来自 HostFaction 全表还是自身 Faction 全表**无关** ⇒
    //     键 (a,b) 已充分，不需要分支标识；E/F 两段的重复候选仍能被同一张表命中。
    //
    // ── 1.7 IL 实读（2026-10-25 复跑 IL 反汇编，found=1 walked=1，161 指令）──
    //   宿主指纹与体量以 Validate 锚点为准（开工实算，未漂移）
    
    //     call PrisonBreakUtility::IsPrisonBreaking = 1（0100，段 E 边界起点）
    //     call SlaveRebellionUtility::IsRebelling = 1（016d，段 F 边界起点 / 段 E 终点边界）
    //     MapPawns::SpawnedPawnsInFaction = 2（0121 段 E / 0189 段 F）
    //     Pawn_GuestTracker::get_HostFaction = 1（010d）
    
    
    //   段 E 唯一 HostileTo 在 [call IsPrisonBreaking, call IsRebelling) 区间；
    
    //
    // ── 等价性 ──
    //   HostileToMemo 未命中时逐字调原版 GenHostility.HostileTo(a,b) 并缓存结果；命中时返回缓存值。
    //   单次调用内同一 (a,b) 的 HostileTo 结果不变 ⇒ 缓存值与原版逐位相同；
    //   结果列表 Add 的判定、顺序、内容、共享静态 targets 引用契约全部不变。
    //   helper 任何异常 / 表超上限 ⇒ 退回原版 GenHostility.HostileTo(a,b)（fail-safe，绝不改变行为）。
    //   prefix/finalizer 只写本模块私有 [ThreadStatic] 状态，不写任何宿主字段、不 return false 跳体。
    //
    // ── 安全阀（能失败的检验）──
    //   · 段边界锚点缺失 / 每段区间内 call HostileTo 命中数 ≠ 1 ⇒ 整段不改写、IL.Copy 原样放行 + Gate.Block 自己。
    //   · 宿主成员取不到 ⇒ 原样放行；Transpiler 任何异常 ⇒ return IL.Copy(instructions)。
    //   · prefix/finalizer 均带 try/catch 与 depth 归零保护；finalizer 为 finally 语义，原体抛异常时照样配平并清表（不跨调用残留）。
    //   · Validate() 锚点断言不符 ⇒ 返回非 null ⇒ Gate Block，模块永不安装。
    //
    // ── 分类判定（Core.cs Passive()/ObservationPostfix() 形状）──
    
    //   （Exception 回传形，含 depth--/清表逻辑）、[HarmonyTranspiler]。
    //   Core.Passive()（Core.cs:980）逐字复算（产物 dll 反射实测）：
    //   静态字段均无初值 ⇒ 类型无 .cctor（TypeInitializer=null，不污染 Passive 第一判据）；
    
    
    //   属主动改写/记忆型的期望分类（本地逐字复算）。
    
    //   零控制流改动、不写宿主字段、不改共享 targets 引用契约、RNG 流不动。
    //   ⚠ 非零的原因：关作用域若挂 postfix，原体抛异常时 postfix 不执行、记忆表可能残留到同线程下一次调用——
    //     故关作用域改挂 [HarmonyFinalizer] 且在 depth 归零时**无条件清表**，helper 命中前先校验 depth>0，否则视作未命中
    //     直接调原版（fail-closed，绝不给出过期判定）。
    //
    // ── 合同自检 ──
    
    //   本次仅「写补丁 + 隔离编译验证」，不改变任何最终状态（收敛 ≠ 可交付）。
    //
    // ── 让渡 / 共存声明 ──
    //   · 第三方补丁点清单：GetPotentialTargetsFor 命中 0、AttackTargetsCache 命中 0 ⇒ 本体不撞；
    //     GenHostility::HostileTo 有 2 条第三方前缀补丁（L21/L22），
    //     本模块**不改 HostileTo 本体**，只改 GetPotentialTargetsFor 内 call 目标 ⇒ 不叠加。
    //   · RimLean 既有 384 个 .cs：GetPotentialTargetsFor 方法级补丁 = 0；R07.cs:268 / R27.cs:283
    //     仅 Gate.Methods(typeof(AttackTargetsCache)) 类型级观察 ⇒ 按共存规则登记 CoexistExemption
    //     声明（有交集但不弃修）。
    //   · 同簇兄弟模块：G6902（段 B）、G6904（段 C/D）与本模块段区间互不重叠；
    //     本模块 prefix 为 void 且不 return false（谁也截断不了谁），关作用域走 [HarmonyFinalizer] 且异常路径也配平清表；
    //     三套 [ThreadStatic] 记忆表与 depth 分属各自的类静态字段，写集互不相交（Core.cs
    //     CoexistExemptions 里「两个前缀加一个后缀、写集不相交」同族先例）。
    //     ⚠ CeYieldSkip 让渡面仅覆盖第三方 mod 补丁（ForeignPatchClass + ForeignHostSha256），
    //     不覆盖本模组内部模块重叠；本簇已用段互斥 + 独立表从设计上消除重叠。
    //
    // ── manifest 登记行草案（正式合并时串行写入 Source\ModuleProbe.cs，本模块不写）──
    //   new ManifestRow("G6903", typeof(G6903), nameof(G6903.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6903.Bind"),
    // ── const int Slot 草案（逐字等于生成器输出，正式合并时写入）──
    
    // =====================================================================
    [LeanModule("G6903", "攻击目标缓存段EF 暴动起义全阵营扫描 HostileTo 单次调用内记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G6903
    {
        public static ModuleState State;
        public const string ContractId = "G6903.D6.3.00070.prison-rebel-scope-memo.v1";

        public const string ContractDescription =
            "本模块承载条目 （-校准.md#L70 / ）点名的成本\n" +
            "  searcher 为暴动囚徒/起义奴隶/越狱者时，对 map.mapPawns.SpawnedPawnsInFaction\n" +
            "  （宿主阵营/自身阵营）全列表逐 pawn 调 GenHostility::HostileTo(Thing,Thing) 物化进结果；\n" +
            "  GetPotentialTargetsFor 对每个搜索者都调 IsPrisonBreaking 与 IsRebelling，命中后全量遍历。\n" +
            "1.7 实读（宿主指纹以 Validate 锚点为准）：本体 codeSize=464 / insns=161；\n" +
            "  段 E（暴动/越狱）：唯一 HostileTo 调用位于 IL；\n" +
            "  段 F（起义）：唯一 HostileTo 调用位于 IL；两段各起 i=0 的独立 index 循环。\n" +
            "怎么：Transpiler 用骨架锚点界定段 E/F，各把一条 call HostileTo 用 IL.Redirect 换成同签名\n" +
            "  G6903.HostileToMemo(Thing,Thing)；零控制流改动、无 new Label/Brfalse。\n" +
            "  helper 在【单次 GetPotentialTargetsFor 调用作用域内】以 (a,b) 记忆结果，命中即复用；\n" +
            "  作用域由 [HarmonyPrefix] 开（depth++/首次建表）+ [HarmonyFinalizer] 闭（depth--/归零清表，finally 语义）配对界定。\n" +
            "⚠ 记忆寿命收窄到单次调用内（用完即弃），绝不整 tick 跨十几个搜索者共用（设计硬约束）；\n" +
            "  收窄后失效面收敛为空，无需 tick 边界补丁点、无需逐事件失效，与已否决先例不同病。\n" +
            "等价性：单次调用内同一 (a,b) 的 HostileTo 结果不变 ⇒ 缓存值与原版逐位相同；\n" +
            "  Add 判定/顺序/内容/共享静态 targets 引用契约全部不变；helper 异常或超上限 ⇒ 退回原版。\n" +
            "键充分性：HostileTo 是 (Thing,Thing)->bool 确定性谓词，与候选来自 HostFaction 全表还是自身\n" +
            "  Faction 全表无关 ⇒ 键 (a,b) 充分，不需分支标识（复核结论）。\n" +
            "只覆盖段 E/F：段 B 由 G6902、段 C/D 由 G6904 各管各的，三模块各算各的。\n" +
            "安全阀：段边界缺失 / 每段命中数≠1 / 宿主成员取不到 / Transpiler 异常 ⇒ 原样放行；\n" +
            "  Validate 锚点断言不符 ⇒ Gate Block，模块永不安装。\n" +
            "生效状态：本次仅隔离编译验证，不改变任何最终状态；正式合并与交付由独立审查裁定。\n";

        public const string CoveredEntries =
            "【覆盖条目】本模块仅承载 D6.3#00070（校准文档 L70 / D6.3-053）一条，\n" +
            "覆盖其所列成本的两个段（两段各自完整承载、不半途而废）：\n" +
            "  ① 段 E：暴动囚徒/越狱分支 SpawnedPawnsInFaction(HostFaction) 全表逐 pawn HostileTo；\n" +
            "  ② 段 F：起义奴隶分支 SpawnedPawnsInFaction(自身 Faction) 全表逐 pawn HostileTo。\n" +
            "  · 段 B/C/D 本模块一律不改，由 G6902 / G6904 各自独立承载。\n" +
            "  · 本模块对宿主 targets 静态列表只读不写、不新建列表、不改返回引用契约。\n" +
            "  · 同簇 D6.3#00072 / L72（对同一 pawn 可重复返回）是不同成本面，本模块不覆盖。";

        // ── 1.7 实测指纹（IL 反汇编复跑）──
        private const int TargetCodeSize = 464;
        private const int TargetInsns = 161;
        private const int TotalHostileToCalls = 5;
        private const int ExpectedSpawnedPawnsInFaction = 2;
        private const int MaxMemoKeys = 4096;             // 记忆表上限：超过后退化为逐次调原版

        // ── 单次调用作用域记忆（[ThreadStatic]：各线程独立，绝不跨调用/跨 tick 残留）──
        [ThreadStatic] private static Dictionary<long, bool> Memo;
        [ThreadStatic] private static int Depth;

        private static long calls, rewrites, memoHits, memoMisses, faults;
        // ★ RimLean 特敏探针：Slot=376（manifest行号），真实分支打点见 HostileToMemo。
        private const int Slot = 376;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(AttackTargetsCache), "GetPotentialTargetsFor",
                                             new Type[] { typeof(IAttackTargetSearcher) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(AttackTargetsCache)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(List<IAttackTarget>)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IAttackTargetSearcher)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 作用域开（前缀）：depth++，最外层进入时新建本次调用的记忆表 ──
        // void 前缀，恒不 return false（谁也截断不了谁）；异常也绝不影响宿主流程。
        [HarmonyPrefix]
        private static void ScopeOpen()
        {
            try
            {
                if (Depth == 0) Memo = new Dictionary<long, bool>();
                Depth++;
            }
            catch (Exception ex) { Probe.ReportException(Slot, "G6903", ex); try { Memo = null; Depth = 0; } catch (Exception e) { Probe.ReportException(Slot, "G6903", e); } }
        }

        // ── 作用域闭（Finalizer）：depth--，归零时无条件清表（异常路径也不残留）──
        
        //   ⇒ 原体抛异常时 postfix 不执行，Depth 将永久卡在 >=1、Memo 永不重建，后续调用跨作用域复用陈旧结果。
        //   故关作用域挂 [HarmonyFinalizer]（finally 语义，正常/异常路径都执行一次），并原样回传 __exception。
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception)
        {
            try
            {
                if (Depth > 0) Depth--;
                if (Depth <= 0) { Memo = null; Depth = 0; }
            }
            catch (Exception ex) { Probe.ReportException(Slot, "G6903", ex); try { Memo = null; Depth = 0; } catch (Exception e) { Probe.ReportException(Slot, "G6903", e); } }
            return __exception;   // 原样回传，绝不吞异常改行为
        }

        // ── 运行时 helper：单次调用内 (a,b)→HostileTo 结果记忆（同签名 (Thing,Thing)->bool）──
        public static bool HostileToMemo(Thing a, Thing b)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                Dictionary<long, bool> m = Memo;
                if (m == null || Depth <= 0)                 // 作用域外（含配对被打断）⇒ 绝不查表，退回原版
                {
                    if (meter) ModuleProbe.Fallback(Slot);
                    return GenHostility.HostileTo(a, b);
                }
                int idA = a == null ? 0 : a.thingIDNumber;
                int idB = b == null ? 0 : b.thingIDNumber;
                long key = ((long)idA << 32) | (uint)idB;
                bool v;
                if (m.TryGetValue(key, out v)) { memoHits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                if (m.Count >= MaxMemoKeys)                   // 上限保护 ⇒ 退化为原版（仍得真值）
                {
                    if (meter) ModuleProbe.Miss(Slot);
                    return GenHostility.HostileTo(a, b);
                }
                v = GenHostility.HostileTo(a, b);
                m[key] = v;
                memoMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                return v;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G6903", e);
                // 退回原版重试；重试再抛必须原样透出（与原版在该调用点抛异常等价），禁止 return false 吞异常改行为。
                try { return GenHostility.HostileTo(a, b); } catch (Exception ex) { Probe.ReportException(Slot, "G6903", ex); throw; }
            }
        }

        // ── 段边界骨架锚点（这些指令三个转译都不 redirect，故顺序无关）──
        private static MethodInfo MHostileTo()
        {
            return AccessTools.Method(typeof(GenHostility), "HostileTo",
                                      new Type[] { typeof(Thing), typeof(Thing) });
        }
        private static MethodInfo MIsPrisonBreaking()
        {
            return AccessTools.Method(typeof(PrisonBreakUtility), "IsPrisonBreaking",
                                      new Type[] { typeof(Pawn) });
        }
        private static MethodInfo MIsRebelling()
        {
            return AccessTools.Method(typeof(SlaveRebellionUtility), "IsRebelling",
                                      new Type[] { typeof(Pawn) });
        }

        private static int IndexOfCall(List<CodeInstruction> body, MethodInfo m)
        {
            for (int i = 0; i < body.Count; i++) if (IL.Calls(body[i], m)) return i;
            return -1;
        }

        // ── Transpiler：只改段 E 与段 F 各一条 call HostileTo（调用替换，零控制流改动）──
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mHostile = MHostileTo();
                MethodInfo mBreak = MIsPrisonBreaking();
                MethodInfo mRebel = MIsRebelling();
                MethodInfo mHelper = AccessTools.Method(typeof(G6903), "HostileToMemo",
                                                       new Type[] { typeof(Thing), typeof(Thing) });
                if (mHostile == null || mBreak == null || mRebel == null || mHelper == null) return body;

                int eStart = IndexOfCall(body, mBreak);       // call IsPrisonBreaking（段 E 起点）
                int fStart = IndexOfCall(body, mRebel);       // call IsRebelling（段 F 起点 / 段 E 终点）
                if (eStart < 0 || fStart < 0 || fStart <= eStart) return body;
                int end = body.Count;                         

                // 段 E：[eStart, fStart) 内恰好 1 条 call HostileTo
                int eHit = -1, eCnt = 0;
                for (int i = eStart; i < fStart; i++)
                    if (IL.Calls(body[i], mHostile)) { eCnt++; eHit = i; }
                if (!IL.One(State, eCnt)) return body;
                // 段 F：[fStart, end) 内恰好 1 条 call HostileTo
                int fHit = -1, fCnt = 0;
                for (int i = fStart; i < end; i++)
                    if (IL.Calls(body[i], mHostile)) { fCnt++; fHit = i; }
                if (!IL.One(State, fCnt)) return body;

                IL.Redirect(body[eHit], mHelper);
                IL.Redirect(body[fHit], mHelper);
                rewrites += 2;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6903.段EF记忆/" + Gate.Desc(e));
                return IL.Copy(instructions);               // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6903要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6903仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G6903锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G6903锚点失败：GetPotentialTargetsFor 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            if (S062IlScan.CountCall(t, "HostileTo", "GenHostility") != TotalHostileToCalls)
                return "G6903锚点失败：本方法内 GenHostility::HostileTo 命中≠" + TotalHostileToCalls + "，必须 Block。";
            // 段 E/F 边界：IsPrisonBreaking=1 / IsRebelling=1 / SpawnedPawnsInFaction=2
            if (S062IlScan.CountCall(t, "IsPrisonBreaking", "PrisonBreakUtility") != 1)
                return "G6903锚点失败：IsPrisonBreaking 命中≠1，段 E 边界不成立，必须 Block。";
            if (S062IlScan.CountCall(t, "IsRebelling", "SlaveRebellionUtility") != 1)
                return "G6903锚点失败：IsRebelling 命中≠1，段 F 边界不成立，必须 Block。";
            if (S062IlScan.CountCall(t, "SpawnedPawnsInFaction", "MapPawns") != ExpectedSpawnedPawnsInFaction)
                return "G6903锚点失败：SpawnedPawnsInFaction 命中≠" + ExpectedSpawnedPawnsInFaction + "，必须 Block。";
            // 两段独立 index 循环的形状正对照：get_Item=4 / get_Count=2 / get_HostFaction=1
            if (S062IlScan.CountField(t, "targets", "AttackTargetsCache") != 7)
                return "G6903锚点失败：targets 静态缓冲引用命中≠7，必须 Block。";

            if (MHostileTo() == null || MIsPrisonBreaking() == null || MIsRebelling() == null)
                return "G6903锚点失败：宿主侧 HostileTo/IsPrisonBreaking/IsRebelling 成员缺失，必须 Block。";
            if (AccessTools.Method(typeof(G6903), "HostileToMemo",
                    new Type[] { typeof(Thing), typeof(Thing) }) == null)
                return "G6903锚点失败：自有 helper HostileToMemo 缺失，必须 Block。";

            // 负对照：编造成员名必须查不到
            if (AccessTools.Method(typeof(AttackTargetsCache), "GetPotentialTargetsFor_G6903_SYNTHETIC_zzz",
                    new Type[] { typeof(IAttackTargetSearcher) }) != null)
                return "G6903锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            Memo = null; Depth = 0;
            calls = rewrites = memoHits = memoMisses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6903 段EF 单次调用内记忆：进入=" + calls + "，段改写=" + rewrites +
                   "，记忆命中=" + memoHits + "，未命中=" + memoMisses + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G6903 转译进入=" + calls + "｜段改写=" + rewrites + "｜记忆命中=" + memoHits + "｜记忆未命中=" + memoMisses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
