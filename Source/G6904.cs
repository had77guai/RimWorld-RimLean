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
    //   成本段：段 C + 段 D —— pawnsInAggroMentalState 与 factionlessHumanlikes 两个 HashSet
    
    //   做法：把段 C、段 D 各自那一条 `call GenHostility::HostileTo(Thing,Thing)` 用 IL.Redirect
    //         换成同签名 G6904.HostileToMemo(Thing,Thing)。helper 在【单次 GetPotentialTargetsFor
    //         调用作用域内】以 (a,b) 记忆结果，命中即复用；作用域由 [HarmonyPrefix]（depth++/建表）
    //         + [HarmonyFinalizer]（depth--/归零清表，finally 语义）配对界定，用完即弃。
    //   ⚠⚠ 记忆寿命 = **单次方法调用内（用完即弃）**，绝不跨调用、不跨 tick。
    //     硬约束：⛔ 禁「整 tick 内跨十几个搜索者共用」——
    //     GenHostility::HostileTo(Thing,Thing) 依赖 20+ 世界状态 getter，同 tick 内状态可变；
    //     跨搜索者共用会让战场状态一变就选错目标 = 玩家可见风险。收窄到单次调用内后失效面收敛为空，
    
    //   ⚠ 本模块【只改段 C/D】：段 B 由 G6902、段 E/F 由 G6903 各管各的；三模块段区间互不重叠；
    //     段边界靠【不被任何模块 redirect 的骨架指令】界定 ⇒ 三个转译链式作用时顺序无关。
    //   ⚠ 键充分性：HostileTo 是 (Thing,Thing)->bool 确定性谓词，与候选来自 aggro 集还是
    //     factionless 集无关 ⇒ 键 (a,b) 充分；C/D 两段的重复候选（L72 提到的双通道重叠面）
    //     仍能被同一张表命中（本表只在本模块管辖的 C/D 段内复用，不跨到兄弟模块的段）。
    //
    // ── 1.7 实读 IL（2026-10-25 实跑复核 IL 取证，found=1 walked=1，161 指令）──
    //   宿主 sha16=fe9b615cf5918955 / 15,633,920 B（开工实算，未漂）
    
    
    
    
    
    
    
    
    //
    // ── 等价性 ──
    //   HostileToMemo 未命中时逐字调原版 GenHostility.HostileTo(a,b) 并缓存；命中时返回缓存值。
    //   单次调用内同一 (a,b) 的 HostileTo 结果不变 ⇒ 缓存值与原版逐位相同；
    //   Add 判定/顺序/内容/共享静态 targets 引用契约全部不变。
    //   helper 任何异常 / 表超上限 ⇒ 退回原版 GenHostility.HostileTo(a,b)（fail-safe）。
    //   prefix/finalizer 只写本模块私有 [ThreadStatic] 状态，不写宿主字段、不 return false 跳体。
    //
    // ── 安全阀（能失败的检验）──
    //   · 段边界锚点缺失 / 每段区间内 call HostileTo 命中数 ≠ 1 ⇒ 整段不改写、IL.Copy 原样放行 + Gate.Block 自己。
    //   · 宿主成员取不到 ⇒ 原样放行；Transpiler 任何异常 ⇒ return IL.Copy(instructions)。
    //   · prefix/finalizer 均带 try/catch 与 depth 归零保护；原体抛异常时 Postfix 不执行而 Finalizer 必跑，异常路径下记忆表同样必定清空（不跨调用残留）。
    //   · Validate() 锚点断言不符 ⇒ 返回非 null ⇒ Gate Block，模块永不安装。
    //
    // ── 分类判定（Core.cs Passive()/ObservationPostfix() 形状）──
    //   含 [HarmonyPrefix]（void 带 out int __state，含 depth++/建表）、[HarmonyFinalizer]（返回 Exception，含 depth--/清表）、
    //   [HarmonyTranspiler]。
    //   Core.Passive()（Core.cs:980）逐字复算（产物 dll 反射实测）：
    //   静态字段均无初值 ⇒ 类型无 .cctor（TypeInitializer=null，不污染 Passive 第一判据）；
    
    
    //   属主动改写/记忆型的期望分类（本地逐字复算已确认）。
    
    //   零控制流改动、不写宿主字段、不改共享 targets 引用契约、RNG 流不动。
    //   ⚠ 非零的原因（后续订正）：原关作用域挂 Postfix 时原体抛异常 Postfix 不执行，
    //     Depth/Memo 永久残留跨调用复用陈旧结果；现改挂 [HarmonyFinalizer]（finally 语义，
    //     原样回传 __exception），深度必配平、归零时**无条件清表**，且 helper 命中前先校验 depth>0，
    //     否则视作未命中直接调原版（fail-closed，绝不给出过期判定）。
    //
    // ── 合同校验 ──
    
    //   本版本仅「写补丁 + 隔离编译验证」，不宣布任何终态（验证通过 ≠ 已定案）。
    //
    // ── 共存 / 兼容声明 ──
    //   · 既有补丁清单：GetPotentialTargetsFor 命中 0、AttackTargetsCache 命中 0 ⇒ 本体不撞
    //     第三方补丁；GenHostility::HostileTo 有 2 条外部补丁（L21/L22），
    //     本模块**不改 HostileTo 本体**，只改 GetPotentialTargetsFor 内 call 目标 ⇒ 不叠加。
    //   · RimLean 既有 384 个 .cs：GetPotentialTargetsFor 方法级补丁 = 0；R07.cs:268 / R27.cs:283
    //     仅 Gate.Methods(typeof(AttackTargetsCache)) 类型级观察 ⇒ 按共存豁免登记 CoexistExemption
    //     声明（有交集但不弃修）。
    //   · 同簇兄弟模块：G6902（段 B）、G6903（段 E/F）与本模块段区间互不重叠；
    //     本模块的 prefix 不是 void 返回值控制方（不 return false）、finalizer 在成功与异常路径都执行；
    //     三套 [ThreadStatic] 记忆表与 depth 分属各自的类静态字段，写集互不相交。
    //     ⚠ 兼容豁免仅覆盖第三方 mod 补丁，不覆盖自家模块重叠；本簇已用段互斥 + 独立表消除重叠。
    //
    // ── manifest 登记行示例（由 Source\ModuleProbe.cs 统一登记，本文件不写）──
    //   new ManifestRow("G6904", typeof(G6904), nameof(G6904.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6904.Bind"),
    // ── const int Slot 说明（逐字等于生成器输出，由 ModuleProbe 统一登记）──
    
    // =====================================================================
    [LeanModule("G6904", "攻击目标缓存段CD aggro与无阵营集 HostileTo 单次调用内记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G6904
    {
        public static ModuleState State;
        public const string ContractId = "G6904.D6.3.00086.aggro-factionless-scope-memo.v1";

        public const string ContractDescription =
            "本模块承载条目 D6.3#00086 点名的成本\n" +
            "  GetPotentialTargetsFor 除阵营敌对集外，每次都对 pawnsInAggroMentalState 与\n" +
            "  factionlessHumanlikes 两个 HashSet 全量遍历并逐个 GenHostility::HostileTo(Thing,Thing)；\n" +
            "  两集合随规模增长（大规模精神崩溃连环 aggro / mod 注入的无阵营人类like），\n" +
            "  即便大多数 searcher 并不关心这些类别也无法跳过；RegisterTarget 处按双条件维护，无惰性化机制。\n" +
            "什么：1.7 实读（宿主 sha16=fe9b615cf5918955 / 15,633,920 B）：本体 codeSize=464 / insns=161；\n" +
            "  段 C（aggro 集）区间内唯一 HostileTo 调用点；\n" +
            "  段 D（无阵营人类like 集）区间内唯一 HostileTo 调用点；\n" +
            "  两处各一个 HashSet<Pawn>.GetEnumerator 的 foreach（共 2 处）。\n" +
            "怎么：Transpiler 用骨架锚点界定段 C/D，各把一条 call HostileTo 用 IL.Redirect 换成同签名\n" +
            "  G6904.HostileToMemo(Thing,Thing)；零控制流改动、无 new Label/Brfalse。\n" +
            "  helper 在【单次 GetPotentialTargetsFor 调用作用域内】以 (a,b) 记忆结果，命中即复用；\n" +
            "  作用域由 [HarmonyPrefix] 开（depth++/首次建表）+ [HarmonyFinalizer] 闭（depth--/归零清表，finally 语义）配对界定。\n" +
            "⚠ 记忆寿命收窄到单次调用内（用完即弃），绝不整 tick 跨十几个搜索者共用（硬约束）；\n" +
            "  收窄后失效面收敛为空。\n" +
            "等价性：单次调用内同一 (a,b) 的 HostileTo 结果不变 ⇒ 缓存值与原版逐位相同；\n" +
            "  Add 判定/顺序/内容/共享静态 targets 引用契约全部不变；helper 异常或超上限 ⇒ 退回原版。\n" +
            "键充分性：HostileTo 是 (Thing,Thing)->bool 确定性谓词，与候选来自 aggro 集还是 factionless\n" +
            "  集无关 ⇒ 键 (a,b) 充分。\n" +
            "只覆盖段 C/D：段 B 由 G6902、段 E/F 由 G6903 各管各的，三模块各算各的。\n" +
            "安全阀：段边界缺失 / 每段命中数≠1 / 宿主成员取不到 / Transpiler 异常 ⇒ 原样放行；\n" +
            "  Validate 锚点断言不符 ⇒ Gate Block，模块永不安装。\n" +
            "生效状态：本版本仅隔离编译验证，不宣布任何终态；正式启用与登记由维护者统一决定。\n";

        public const string CoveredEntries =
            "【覆盖条目】本模块仅承载 D6.3#00086（D6.3-069）一条，\n" +
            "覆盖其所列成本的两个段（要求两段各自完整承载、不半途而废）：\n" +
            "  ① 段 C：pawnsInAggroMentalState HashSet 全量 foreach 逐候选 HostileTo；\n" +
            "  ② 段 D：factionlessHumanlikes HashSet 全量 foreach 逐候选 HostileTo。\n" +
            "  · 段 B/E/F 本模块一律不改，由 G6902 / G6903 各自独立承载。\n" +
            "  · 本模块对宿主 targets 静态列表只读不写、不新建列表、不改返回引用契约。\n" +
            "  · 同簇 D6.3#00072 / L72（对同一 pawn 可重复返回）是不同成本面，本模块不覆盖。";

        // ── 1.7 实测指纹（实跑复核 IL 取证）──
        private const int TargetCodeSize = 464;
        private const int TargetInsns = 161;
        private const int TotalHostileToCalls = 5;
        private const int ExpectedTotalHashSetEnumerator = 3;  // 段B 1 + 段C 1 + 段D 1（全方法形状正对照）
        private const int MaxMemoKeys = 4096;             // 记忆表上限：超过后退化为逐次调原版

        // ── 单次调用作用域记忆（[ThreadStatic]：各线程独立，绝不跨调用/跨 tick 残留）──
        [ThreadStatic] private static Dictionary<long, bool> Memo;
        [ThreadStatic] private static int Depth;

        private static long calls, rewrites, memoHits, memoMisses, faults;
        // ★ 诊断槽位：Slot=377（manifest 行号），实际分支打点在 HostileToMemo 记录。
        private const int Slot = 377;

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
        // ⚠ __state 守卫：仅增量成功后置 1，Finalizer 据此才关作用域（G2471 同形）。
        [HarmonyPrefix]
        private static void ScopeOpen(out int __state)
        {
            __state = 0;                 // 默认「前缀没跑通」⇒ Finalizer 不关（不漏减）
            try
            {
                if (Depth == 0) Memo = new Dictionary<long, bool>();
                Depth++;
                __state = 1;             // 前缀确实把作用域开起来了
            }
            catch (Exception ex) { Probe.ReportException(Slot, "G6904", ex); try { Memo = null; Depth = 0; } catch (Exception e) { Probe.ReportException(Slot, "G6904", e); } }
        }

        // ── 作用域闭（Finalizer）：depth--，归零时无条件清表（异常路径也必跑）──
        // ⚠ 关作用域必须挂 [HarmonyFinalizer]、不能挂 Postfix（HIGH 类别6 订正，与 G2471/G6899 同形）：
        
        //   ⇒ 原体抛异常时 Postfix 不执行，Depth/Memo 会永久残留并跨调用复用陈旧 HostileTo 结果；
        //   Finalizer 在成功/失败两条路径各恰好执行一次 ⇒ 深度必配平、归零必清表。原样回传 __exception，绝不吞异常。
        [HarmonyFinalizer]
        private static Exception ScopeClose(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0)
                {
                    if (Depth > 0) Depth--;
                    if (Depth <= 0) { Memo = null; Depth = 0; }
                }
            }
            catch (Exception ex) { Probe.ReportException(Slot, "G6904", ex); try { Memo = null; Depth = 0; } catch (Exception e) { Probe.ReportException(Slot, "G6904", e); } }
            return __exception;          // ★ 原样回传，绝不吞异常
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
                Probe.ReportException(Slot, "G6904", e);
                // 重试原版取回真值；原版若再次抛异常则原样上抛（与未改写时行为等价），绝不 return false 吞异常改行为。
                return GenHostility.HostileTo(a, b);
            }
        }

        // ── 段边界骨架锚点（这些指令三个转译都不 redirect，故顺序无关）──
        private static MethodInfo MHostileTo()
        {
            return AccessTools.Method(typeof(GenHostility), "HostileTo",
                                      new Type[] { typeof(Thing), typeof(Thing) });
        }
        private static FieldInfo FAggro()
        {
            return AccessTools.Field(typeof(AttackTargetsCache), "pawnsInAggroMentalState");
        }
        private static FieldInfo FFactionless()
        {
            return AccessTools.Field(typeof(AttackTargetsCache), "factionlessHumanlikes");
        }
        private static MethodInfo MIsPrisonBreaking()
        {
            return AccessTools.Method(typeof(PrisonBreakUtility), "IsPrisonBreaking",
                                      new Type[] { typeof(Pawn) });
        }

        private static int IndexOfField(List<CodeInstruction> body, FieldInfo f)
        {
            if (f == null) return -1;
            for (int i = 0; i < body.Count; i++)
                if (body[i].operand is FieldInfo fi && fi == f) return i;
            return -1;
        }
        private static int IndexOfCall(List<CodeInstruction> body, MethodInfo m)
        {
            for (int i = 0; i < body.Count; i++) if (IL.Calls(body[i], m)) return i;
            return -1;
        }

        // ── Transpiler：只改段 C 与段 D 各一条 call HostileTo（调用替换，零控制流改动）──
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mHostile = MHostileTo();
                FieldInfo fAggro = FAggro();
                FieldInfo fFactionless = FFactionless();
                MethodInfo mBreak = MIsPrisonBreaking();
                MethodInfo mHelper = AccessTools.Method(typeof(G6904), "HostileToMemo",
                                                       new Type[] { typeof(Thing), typeof(Thing) });
                if (mHostile == null || fAggro == null || fFactionless == null || mBreak == null || mHelper == null)
                    return body;

                int cStart = IndexOfField(body, fAggro);       
                int dStart = IndexOfField(body, fFactionless); 
                int dEnd = IndexOfCall(body, mBreak);          // call IsPrisonBreaking（段 E 起点 / 段 D 终点）
                if (cStart < 0 || dStart < 0 || dEnd < 0 || !(cStart < dStart && dStart < dEnd)) return body;

                // 段 C：[cStart, dStart) 内恰好 1 条 call HostileTo
                int cHit = -1, cCnt = 0;
                for (int i = cStart; i < dStart; i++)
                    if (IL.Calls(body[i], mHostile)) { cCnt++; cHit = i; }
                if (!IL.One(State, cCnt)) return body;
                // 段 D：[dStart, dEnd) 内恰好 1 条 call HostileTo
                int dHit = -1, dCnt = 0;
                for (int i = dStart; i < dEnd; i++)
                    if (IL.Calls(body[i], mHostile)) { dCnt++; dHit = i; }
                if (!IL.One(State, dCnt)) return body;

                IL.Redirect(body[cHit], mHelper);
                IL.Redirect(body[dHit], mHelper);
                rewrites += 2;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6904.段CD记忆/" + Gate.Desc(e));
                return IL.Copy(instructions);               // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── 自检小工具：按名查特性（兼容 Harmony 特性类的两种类名写法：HarmonyFinalizer 与 HarmonyFinalizerAttribute）──
        private static bool HasAttr(MemberInfo m, string attrName)
        {
            foreach (object at in m.GetCustomAttributes(false))
            {
                string n = at.GetType().Name;
                if (n == attrName || n == attrName + "Attribute") return true;
            }
            return false;
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6904要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6904仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G6904锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || n != TargetInsns)
                return "G6904锚点失败：GetPotentialTargetsFor 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            if (S062IlScan.CountCall(t, "HostileTo", "GenHostility") != TotalHostileToCalls)
                return "G6904锚点失败：本方法内 GenHostility::HostileTo 命中≠" + TotalHostileToCalls + "，必须 Block。";
            // 段 C/D 边界：两个字段各 1 处；IsPrisonBreaking=1（段 D 终点）
            if (S062IlScan.CountField(t, "pawnsInAggroMentalState", "AttackTargetsCache") != 1)
                return "G6904锚点失败：pawnsInAggroMentalState 命中≠1，段 C 边界不成立，必须 Block。";
            if (S062IlScan.CountField(t, "factionlessHumanlikes", "AttackTargetsCache") != 1)
                return "G6904锚点失败：factionlessHumanlikes 命中≠1，段 D 边界不成立，必须 Block。";
            if (S062IlScan.CountCall(t, "IsPrisonBreaking", "PrisonBreakUtility") != 1)
                return "G6904锚点失败：IsPrisonBreaking 命中≠1，段 D 终点边界不成立，必须 Block。";
            // 全方法 HashSet foreach 形状正对照：段B 1 + 段C 1 + 段D 1 = 3 处 GetEnumerator
            if (S062IlScan.CountCall(t, "GetEnumerator", "HashSet") != ExpectedTotalHashSetEnumerator)
                return "G6904锚点失败：HashSet.GetEnumerator 命中≠" + ExpectedTotalHashSetEnumerator + "，必须 Block。";
            if (S062IlScan.CountField(t, "targets", "AttackTargetsCache") != 7)
                return "G6904锚点失败：targets 静态缓冲引用命中≠7，必须 Block。";

            if (MHostileTo() == null || MIsPrisonBreaking() == null || FAggro() == null || FFactionless() == null)
                return "G6904锚点失败：宿主侧 HostileTo/字段/IsPrisonBreaking 成员缺失，必须 Block。";
            if (AccessTools.Method(typeof(G6904), "HostileToMemo",
                    new Type[] { typeof(Thing), typeof(Thing) }) == null)
                return "G6904锚点失败：自有 helper HostileToMemo 缺失，必须 Block。";
            // 关作用域必须挂 Finalizer（HIGH 类别6）：挂 Postfix 时原体抛异常不执行 ⇒ Depth/Memo 永久残留。硬断言在自有回调上，防回退假绿。
            MethodInfo scopeOpen = typeof(G6904).GetMethod("ScopeOpen", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo scopeClose = typeof(G6904).GetMethod("ScopeClose", BindingFlags.NonPublic | BindingFlags.Static);
            if (scopeOpen == null || scopeClose == null || !HasAttr(scopeOpen, "HarmonyPrefix")
                || !HasAttr(scopeClose, "HarmonyFinalizer") || HasAttr(scopeClose, "HarmonyPostfix")
                || scopeClose.ReturnType != typeof(Exception))
                return "G6904锚点失败：作用域开/关未按 Prefix+Finalizer 配平挂载（关作用域必须是 [HarmonyFinalizer] 且返回 Exception、不得再挂 Postfix），必须 Block。";
            ParameterInfo[] openPs = scopeOpen.GetParameters();
            ParameterInfo[] closePs = scopeClose.GetParameters();
            if (openPs.Length != 1 || !openPs[0].IsOut || openPs[0].ParameterType.GetElementType() != typeof(int)
                || closePs.Length != 2 || closePs[0].ParameterType != typeof(Exception) || closePs[1].ParameterType != typeof(int))
                return "G6904锚点失败：作用域回调签名不符（Prefix 须为 out int __state、Finalizer 须为 (Exception, int)），必须 Block。";

            // 负对照：编造成员名必须查不到
            if (AccessTools.Method(typeof(AttackTargetsCache), "GetPotentialTargetsFor_G6904_SYNTHETIC_zzz",
                    new Type[] { typeof(IAttackTargetSearcher) }) != null)
                return "G6904锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            Memo = null; Depth = 0;
            calls = rewrites = memoHits = memoMisses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6904 段CD 单次调用内记忆：进入=" + calls + "，段改写=" + rewrites +
                   "，记忆命中=" + memoHits + "，未命中=" + memoMisses + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G6904 转译进入=" + calls + "｜段改写=" + rewrites + "｜记忆命中=" + memoHits + "｜记忆未命中=" + memoMisses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
