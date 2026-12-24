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
    //   成本段：段 B —— TargetsHostileToFaction(faction) 的 HashSet<IAttackTarget> 枚举循环
    
    
    //   做法：段 B（阵营敌对集 TargetsHostileToFaction 的逐候选循环）内原版
    //         `call RimWorld.GenHostility::HostileTo(Thing,Thing)` 复查保持原样，
    //         本模块不替换、不短路该调用。
    //   说明：Thing-Thing 与 Thing-Faction 两个重载语义不对称——前者含 Destroyed/a==b、
    //         特质 DisableHostilityFrom、捕食者双向距离、非攻击游荡者、机兵监管、
    //         Shambler、心理隐形对炮塔等仅 Thing-Thing 有的提前返回；
    //         「桶成员必为敌对」的全称前提不成立，故不做恒真短路。
    //   ⚠ 本模块【不建缓存、不记忆、无失效面】：不改写任何谓词求值（设计硬约束）。
    //   ⚠ 本模块【只校验段 B】：段 C/D/E/F 由 G6904/G6903 各管各的，三模块段区间互不重叠；
    //     段边界靠【不被任何模块 redirect 的骨架指令】界定 ⇒ 三个转译依次链式作用时顺序无关。
    //   ⚠ 记忆寿命收窄：本模块没有任何跨调用记忆表，连「单次调用内记忆」都不做（那是另外两行）。
    //     严禁做成「整 tick 内跨十几个搜索者共用」—— 战场状态一变会选错目标（设计硬约束）。
    //
    // ── 1.7 IL 实读（2026-10-25 复跑 IL 反汇编，found=1 walked=1，161 指令）──
    //   宿主指纹与体量以 Validate 锚点为准（开工实算，未漂移）
    
    //     call AttackTargetsCache::TargetsHostileToFaction = 1（001d，段 B 起点）
    
    
    //     call PrisonBreakUtility::IsPrisonBreaking = 1（0100）/ SlaveRebellionUtility::IsRebelling = 1（016d）
    
    
    
    //
    // ── 等价性 ──
    //   段 B 每个候选照常由原版 Thing-Thing HostileTo 判定后 Add 进 targets，
    //   targets 列表内容、顺序、共享静态引用契约与原版逐位一致；本模块不产生改写面。
    //   锚点校验仅确认段 B 边界与该唯一 HostileTo 调用在位，不替换其目标。
    //
    // ── 安全阀（能失败的检验）──
    //   · 段边界锚点缺失 / 区间内 call HostileTo 命中数 ≠ 1 ⇒ 整段不改写、IL.Copy 原样放行 + Gate.Block 自己。
    //   · 宿主成员（Targets() / HostileTo(Thing,Thing)）取不到 ⇒ 原样放行。
    //   · Transpiler 任何异常 ⇒ return IL.Copy(instructions)（绝不产出坏 IL）。
    //   · Validate() 锚点断言不符 ⇒ 返回非 null ⇒ Gate Block，模块永不安装。
    //
    // ── 分类判定（Core.cs Passive()/ObservationPostfix() 形状）──
    //   本模块只有 [HarmonyTranspiler]（打补丁期改 IL），无运行期 prefix/postfix。
    //   Core.Passive()（Core.cs:980）逐字复算（产物 dll 反射实测）：
    //   静态字段均无初值 ⇒ 类型无 .cctor（TypeInitializer=null，不污染 Passive 第一判据）；
    
    //   本模块 Transpiler 不产出 IL 改写，行为面为空（观察/校验型）。
    
    //   不建缓存、RNG 流不动（本方法体内零 Verse.Rand 调用）。
    //
    // ── 合同自检 ──
    
    //   本模块为只读锚点校验：不建缓存、不记忆、不替换调用、不改写方法体；锚点不符时原样放行。
    //
    // ── 让渡 / 共存声明 ──
    //   · 第三方补丁点清单：GetPotentialTargetsFor 命中 0、AttackTargetsCache 命中 0 ⇒ 本体不撞；
    //     GenHostility::HostileTo 有 2 条第三方前缀补丁（L21/L22），
    //     本模块**不改 HostileTo 本体**，也不替换 GetPotentialTargetsFor 内对它的 call 目标 ⇒ 不叠加，
    //     无需 CeYieldSkip 让渡（CeYieldSkip 键=ForeignPatchClass+ForeignHostSha256，仅覆盖第三方 mod 补丁）。
    //   · RimLean 既有 384 个 .cs：GetPotentialTargetsFor 方法级补丁 = 0；R07.cs:268 / R27.cs:283
    //     仅 Gate.Methods(typeof(AttackTargetsCache)) 类型级依赖/观察（非方法补丁）⇒ 按共存规则
    //     登记 CoexistExemption 声明（有交集但不弃修）。
    //   · 同簇兄弟模块：G6903（段 E/F）、G6904（段 C/D）与本模块段区间互不重叠，
    //     三者写集只有各自私有状态，互不读写对方判据；转译链式作用顺序无关。
    //     ⚠ 该让渡不覆盖本模组内部模块重叠（本簇已用段互斥从设计上消除重叠）。
    //
    // ── manifest 登记行草案（正式合并时串行写入 Source\ModuleProbe.cs，本模块不写）──
    //   new ManifestRow("G6902", typeof(G6902), nameof(G6902.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6902.Bind"),
    // ── const int Slot 草案（逐字等于生成器输出，正式合并时写入）──
    
    // =====================================================================
    [LeanModule("G6902", "攻击目标缓存段B 原版 Thing-Thing HostileTo 复查保留（不短路）", 2, HostGen.V17), HarmonyPatch]
    public static class G6902
    {
        public static ModuleState State;
        public const string ContractId = "G6902.D6.3.00018.faction-index-redundant-hostileto.v1";

        public const string ContractDescription =
            "本模块对应条目点名的成本段：GetPotentialTargetsFor 每次调用清空静态 targets 后，\n" +
            "  对 TargetsHostileToFaction(faction) 返回的 HashSet<IAttackTarget> 全量枚举，\n" +
            "  并对每个候选调一次 GenHostility::HostileTo(Thing,Thing)（完整谓词链）后才 Add 进结果列表。\n" +
            "1.7 锚点指纹（Validate 实读）：本体 codeSize=464、指令数=161；\n" +
            "  段 B 唯一 Thing-Thing HostileTo 调用在位，段 B 边界与该调用由 Transpiler 锚点校验。\n" +
            "判定：Thing-Thing 与 Thing-Faction 两个重载语义不对称，「桶成员必为敌对」的全称前提不成立，\n" +
            "  故段 B 不做恒真短路；Transpiler 仅用骨架锚点校验段 B 边界与该唯一调用在位，\n" +
            "  不替换其目标、不改写方法体。\n" +
            "等价性：段 B 每个候选仍由原版 Thing-Thing HostileTo 判定后 Add 进共享静态 targets，\n" +
            "  列表内容/顺序/引用契约逐位不变；本模块不产生改写面。\n" +
            "机制：不建缓存、不记忆、无失效面（设计硬约束）。\n" +
            "只校验段 B：段 C/D/E/F 由同簇兄弟模块各管各的，三模块段区间互不重叠、各算各的。\n" +
            "安全阀：段边界缺失 / 区间 HostileTo 命中数≠1 / 宿主成员取不到 / Transpiler 异常 ⇒ 原样放行；\n" +
            "  Validate 锚点断言不符 ⇒ Gate Block，模块永不安装。\n" +
            "RNG 纯度：目标方法体内零 Verse.Rand 调用，不改变任何随机数调用次数。\n" +
            "生效状态：本模块为只读锚点校验，不替换调用、不改写方法体；锚点不符时 Gate Block，模块不安装。\n";

        public const string CoveredEntries =
            "【覆盖条目】本模块对应 D6.3#00018（校准文档 L18 / D6.3-001）一条，\n" +
            "对应其所列成本中的段 B（阵营敌对集 TargetsHostileToFaction 的逐候选\n" +
            "GenHostility::HostileTo(Thing,Thing) 复查）；本模块对该段不改写、不短路，原版复查保留。\n" +
            "  · 段 C（pawnsInAggroMentalState）/ 段 D（factionlessHumanlikes）/ 段 E（暴动/越狱）/\n" +
            "    段 F（起义）本模块一律不改，由 G6904 / G6903 各自独立承载。\n" +
            "  · 本模块对宿主 targets 静态列表只读不写、不新建列表、不改返回引用契约。\n" +
            "  · 同簇 D6.3#00072 / L72（对同一 pawn 可重复返回）是不同成本面，本模块不覆盖。";

        // ── 1.7 实测指纹（IL 反汇编复跑）──
        private const int TargetCodeSize = 464;
        private const int TargetInsns = 161;
        private const int TotalHostileToCalls = 5;
        private const int ExpectedListAdds = 5;
        private const int ExpectedTargetsLdsfld = 7;

        private static long calls, hits, faults;
        // ★ RimLean 特敏探针：Slot=375（manifest行号）；本模块不产生运行时分支探针打点，hits 计数段 B 锚点校验通过次数。
        private const int Slot = 375;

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

        // 段 B 不做短路改写：原版 Thing-Thing HostileTo 复查在运行时完整执行，
        // 本模块不替换该调用（两个重载语义不对称，恒真短路与原版不等价）。

        // ── 段边界骨架锚点（这些指令三个转译都不 redirect，故顺序无关）──
        private static MethodInfo MHostileTo()
        {
            return AccessTools.Method(typeof(GenHostility), "HostileTo",
                                      new Type[] { typeof(Thing), typeof(Thing) });
        }
        private static MethodInfo MTargetsHostileToFaction()
        {
            return AccessTools.Method(typeof(AttackTargetsCache), "TargetsHostileToFaction",
                                      new Type[] { typeof(RimWorld.Faction) });
        }
        private static FieldInfo FAggro()
        {
            return AccessTools.Field(typeof(AttackTargetsCache), "pawnsInAggroMentalState");
        }

        private static int IndexOfCall(List<CodeInstruction> body, MethodInfo m)
        {
            for (int i = 0; i < body.Count; i++) if (IL.Calls(body[i], m)) return i;
            return -1;
        }
        private static int IndexOfField(List<CodeInstruction> body, FieldInfo f)
        {
            if (f == null) return -1;
            for (int i = 0; i < body.Count; i++)
                if (body[i].operand is FieldInfo fi && fi == f) return i;
            return -1;
        }

        // ── Transpiler：校验段 B 边界与唯一 HostileTo 调用在位，不替换其目标 ──
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mHostile = MHostileTo();
                MethodInfo mFactionSet = MTargetsHostileToFaction();
                FieldInfo fAggro = FAggro();
                if (mHostile == null || mFactionSet == null || fAggro == null) return body;

                int bStart = IndexOfCall(body, mFactionSet);          // call TargetsHostileToFaction
                int bEnd = IndexOfField(body, fAggro);
                if (bStart < 0 || bEnd < 0 || bEnd <= bStart) return body;

                int cnt = 0;
                for (int i = bStart; i < bEnd; i++)
                    if (IL.Calls(body[i], mHostile)) { cnt++; }
                if (!IL.One(State, cnt)) return body;                  // ≠1 ⇒ 原样放行 + Block 自己

                // 锚点校验通过：段 B 原版 Thing-Thing HostileTo 调用保持原样，不做重定向。
                hits++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6902.段B校验/" + Gate.Desc(e));
                return IL.Copy(instructions);                           // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6902要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6902仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G6902锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G6902锚点失败：GetPotentialTargetsFor 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // 全方法 5 段 HostileTo 总数（能失败的检验：宿主若优化掉任一处 ⇒ 立即 Block）
            int nHostile = S062IlScan.CountCall(t, "HostileTo", "GenHostility");
            if (nHostile != TotalHostileToCalls)
                return "G6902锚点失败：本方法内 GenHostility::HostileTo 命中=" + nHostile +
                       "，要求 " + TotalHostileToCalls + "（5 段各 1），必须 Block。";

            // 段 B 起点：TargetsHostileToFaction 恰好 1 处
            if (S062IlScan.CountCall(t, "TargetsHostileToFaction", "AttackTargetsCache") != 1)
                return "G6902锚点失败：TargetsHostileToFaction 命中≠1，段 B 边界不成立，必须 Block。";
            // 段 B 终点边界：pawnsInAggroMentalState 恰好 1 处
            if (S062IlScan.CountField(t, "pawnsInAggroMentalState", "AttackTargetsCache") != 1)
                return "G6902锚点失败：pawnsInAggroMentalState 命中≠1，段 B 边界不成立，必须 Block。";
            
            if (S062IlScan.CountField(t, "targets", "AttackTargetsCache") != ExpectedTargetsLdsfld)
                return "G6902锚点失败：targets 静态缓冲引用命中≠" + ExpectedTargetsLdsfld + "，必须 Block。";

            // 宿主侧成员可取到
            if (MHostileTo() == null)
                return "G6902锚点失败：GenHostility::HostileTo(Thing,Thing) 缺失，必须 Block。";
            if (MTargetsHostileToFaction() == null)
                return "G6902锚点失败：AttackTargetsCache::TargetsHostileToFaction 缺失，必须 Block。";
            if (FAggro() == null)
                return "G6902锚点失败：AttackTargetsCache::pawnsInAggroMentalState 字段缺失，必须 Block。";

            // 负对照：编造成员名必须查不到
            if (AccessTools.Method(typeof(AttackTargetsCache), "GetPotentialTargetsFor_G6902_SYNTHETIC_zzz",
                    new Type[] { typeof(IAttackTargetSearcher) }) != null)
                return "G6902锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            calls = hits = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6902 段B锚点校验：进入=" + calls + "，校验通过=" + hits + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G6902 转译进入=" + calls + "｜段B校验通过=" + hits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }
    }
}
