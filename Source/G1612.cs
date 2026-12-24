using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //                 校准阈值取较严的 **T4**（原条目归类：类型问题）。
    //
    
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
    //                 / 15,622,656 B，此处为实际计算所得，非抄录文档）──
    
    
    //     正对照 3/3 非零；负对照 5/5 精确为 0。
    //
    
    
    
    
    
    //          ★★ Quest::get_State 是 40 条指令的**非缓存**计算属性，内含
    //             Quest::get_TicksUntilExpiry（14 条 → Find::get_TickManager /
    //             TickManager::get_TicksGame / sub / Mathf::Max）—— 每个元素都要付一次。
    
    
    
    
    //          ← ★ 同上，纯字段读 + 引用比较
    
    //
    //   ⇒ 原条目「逐项求 State 链」属实：条件 ①②（贵）对**列表每一个元素**求值，
    //     条件 ③④（便宜）对每个元素求值。调用规模 = 每 pawn × 每 situational thought def ×
    //     每 100 tick（SituationalThoughtHandler::UpdateAllMoodThoughts），外加
    
    //
    // ── 本模块的机制：把 4 个条件的求值顺序从「贵→便宜」改成「便宜→贵」 ──
    
    //   只有**同时**命中 def 且 pawn 的极少数元素才去付 get_State 的 40 条指令链。
    //   语义完全不变：见下面的等价性论据。
    //
    // ── ★ 等价性论据（IL 级，可逐条复核；不是「大概等价」）──
    //   前提 P：**4 个条件全部无副作用**。逐条实测（锚点④在加载期强制复核）。
    
    //                                         call(get_TicksUntilExpiry) / 比较分支，均为纯读、无写操作。
    
    
    
    
    
    
    
    //   由前提 P：两个版本对同一个元素求值的那 4 个谓词值**完全相同**；
    //   合取式 C1∧C2∧C3∧C4 与 C3∧C4∧C1∧C2 在**同一 list 顺序**下满足的元素集合相同
    //   ⇒ 第一个满足者的索引相同 ⇒ 返回**同一个** QuestPart_SituationalThought 实例。
    //   ⇒ 对宿主状态、对随机数消费序列、对玩家可见行为，逐位一致。
    //   ⇒ 本模块**不是**近似优化，是谓词求值顺序的交换（短路的等价变形）。
    //
    
    //   ① RimWorld.ThoughtWorker_QuestPart::FindQuestPart()  ← ★ 本模块覆盖（成本本体）
    //   ② SituationalThoughtHandler::UpdateAllMoodThoughts()  ← **不覆盖**：它是**消费点**
    //      （每 100 tick × 每 pawn × 每 thought def 触发重算），本模块不动它的调度语义。
    //   ③ Thought_Situational::RecalculateState()             ← **不覆盖**：同为消费点。
    //   ④ QuestManager::Remove()                              ← **不覆盖**：原条目在这条上点的是另一段
    //      成本 ——「cached列表的RemoveFromCache仅在QuestManager.Remove时调用、与自然结束进历史的
    //      quest脱钩，理论上可残留历史部件（依赖CleanupQuestParts是否移除，需另行复核）」，
    //      即**缓存陈旧度**成本。要消除它必须让自然结束的 quest 也把自己从缓存里摘掉，
    //      那会让本来仍在生效的 situational thought 提前失效 ⇒ 是行为差异，不是优化。
    //   ⑤ Quest::CleanupQuestParts()                         ← **不覆盖**：同 ④。
    //   ⑥ Thought_DecreeUnmet::TicksSinceQuestUnmet()        ← **不覆盖**：它是 UI 标签路径的
    
    //      本模块只让那次 FindQuestPart 变便宜，不改变它的调用与结果。
    //   ⇒ 6 条里消掉 1 条 ⇒ **按部分覆盖判据 ⇒ 该条目仍有部分未覆盖，不记已修复**。
    //     （模块照建：它交付的是一条真实、可验证、行为等价的每元素成本消除。）
    //
    // R3（安全阀）：见 ContractDescription 末尾与 Validate() 的锚点①–⑥。
    // R4（生效性闸）：本模块**不含任何时间窗口 / 节奏门 / 计数门** ——
    //   它没有自造节流器，只是在每一次真实调用里少算一些。因此不适用「窗口 > 节奏」论证，
    //   也不存在「窗口小于 1.7 节奏 ⇒ 静默空转」的风险（R4 生效性闸的事故形态对本模块不成立）。
    [LeanModule("G1612", "ThoughtWorker_QuestPart.FindQuestPart 条件重排（先比 def/pawn，再求 State 链）", 2, HostGen.V17)]
    public static class G1612
    {
        public static ModuleState State;
        public const string ContractId = "G1612.D11.2.situationalthought-findquestpart-reorder.v1";

        public const string ContractDescription =
            "本模块消除原条目点名的 ThoughtWorker_QuestPart::FindQuestPart " +
            "线性扫描里的谓词求值成本。\n" +
            "改什么：原版对 SituationalThoughtQuestParts 缓存列表的**每一个元素**都先求 quest.State（" +
            "40 条指令的非缓存计算属性，内含 TicksUntilExpiry → TickManager.TicksGame 链）与 " +
            "part.State，然后才比 def 与 pawn。改成先比 def 与 pawn（两次字段读 + 两次引用比较，" +
            "4 条指令、零调用），只有同时命中 def 且 pawn 的元素才去付 State 链。\n" +
            "好处：对同一个列表，每次调用少做「列表长度 − 命中数」次 40 指令的 State 求值；" +
            "该方法由 SituationalThoughtHandler 每 100 tick × 每 pawn × 每 thought def 调用，" +
            "外加 Thought_DecreeUnmet::get_LabelCap 的 UI 标签路径调用。\n" +
            "代价：每次调用多一次委托层判断；命中路径上 State 链照算不省。\n" +
            "安全：4 个条件全部实测无副作用（get_State / get_TicksUntilExpiry / get_SituationalThoughtQuestParts " +
            "方法体 store 族操作码均为 0，且不调任何 set_ 方法），合取式换序在同一 list 顺序下满足元素集合不变 " +
            "⇒ 返回同一个实例、同一随机数消费序列。该前提由 Validate 的锚点④在加载期逐方法复核，" +
            "任一条不成立即 Block 不装。\n" +
            "部分覆盖：原条目点名 6 个方法，本模块只消掉第 ① 条（成本本体）；" +
            "②③⑥ 是消费点，④⑤ 是缓存陈旧度成本（消除它会让仍在生效的 thought 提前失效，属行为差异）。" +
            "⇒ 部分覆盖，该条目仍有部分未覆盖，不记已修复。\n" +
            "安全阀：宿主不是 1.7（sha256=a97a01c4…b4e751）不放行；FindQuestPart 签名漂移、" +
            "codeSize≠108、四个条件中任一消失、State getter 出现写操作码、枚举常量漂移，" +
            "一律 Block 不装；运行期任何异常 ⇒ 原样放行，绝不吞异常、绝不改变原版返回值。";

        // 覆盖条目段（只写真正证明全覆盖的条目；部分覆盖照实写「不记已修复」）
        public const string CoveredEntries =
            "覆盖条目：D11.2#00046（条目 D11.2-022）—— 仅覆盖其点名 6 方法中的第 ① 条\n" +
            "（ThoughtWorker_QuestPart::FindQuestPart 的逐元素 State 链求值）\n" +
            "第 ②③⑥（UpdateAllMoodThoughts / RecalculateState / TicksSinceQuestUnmet）是消费点，不覆盖；\n" +
            "第 ④⑤（QuestManager::Remove / Quest::CleanupQuestParts）指向缓存陈旧度成本，不覆盖\n" +
            "⇒ 部分覆盖 ⇒ 该条目仍有部分未覆盖，不记已修复。\n";

        // codeSize 指纹：直接读 IL 字节数组，与任何解码器无关。
        private const int AnchorCodeSize = 108;
        // 被保留的 State getter 的 codeSize 指纹（确保仍要调用的那条链没变）。
        private const int QuestStateCodeSize = 75;
        private const int TicksUntilExpiryCodeSize = 35;
        private const int PartStateCodeSize = 7;
        private const int SituationalPartsCodeSize = 7;

        
        private const int QuestStateOngoing = 1;        // QuestState.Ongoing
        private const int QuestPartStateEnabled = 1;    // QuestPartState.Enabled

        private static int served, hits, misses, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(198)，四槽真实分支见 Prefix。
        private const int Slot = 197;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.ThoughtWorker_QuestPart), "FindQuestPart",
                                             new Type[] { typeof(Pawn) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.ThoughtWorker_QuestPart)) return new MethodBase[0];
            if (t.ReturnType != typeof(RimWorld.QuestPart_SituationalThought)) return new MethodBase[0];
            if (t.IsAbstract) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：前缀重排条件求值顺序，命中后不再执行原方法体 ──────────────
        private static bool Prefix(RimWorld.ThoughtWorker_QuestPart __instance, Pawn p,
                                   ref RimWorld.QuestPart_SituationalThought __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 门未开 ⇒ 一个字节都不写
            if (__instance == null || p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                QuestManager qm = Find.QuestManager;
                if (qm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 加载期兜底 ⇒ 放行
                List<RimWorld.QuestPart_SituationalThought> parts = qm.SituationalThoughtQuestParts;
                if (parts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                ThoughtDef def = __instance.def;                  
                int n = parts.Count;                               
                for (int i = 0; i < n; i++)
                {
                    RimWorld.QuestPart_SituationalThought qp = parts[i];   

                    // ★★★ 便宜的先判（这是本模块的全部收益来源）★★★
                    // 原版把这两条排在两个 State getter 之后；这里提到最前。
                    
                    if (!ReferenceEquals(qp.def, def)) continue;     // 原版条件③（顺序前移）
                    if (!ReferenceEquals(qp.pawn, p)) continue;      // 原版条件④（顺序前移）

                    // ★ 贵的后判：只有同时命中 def 与 pawn 的元素才付这条 40 指令的链。
                    if ((int)qp.quest.State != QuestStateOngoing) continue;                  // 原版条件①
                    if ((int)((QuestPartActivable)qp).State != QuestPartStateEnabled) continue; // 原版条件②

                    __result = qp;                                  
                    hits++;
                    served++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                                   // 跳过原方法体
                }
                __result = null;                                    
                misses++;
                served++;
                if (meter) ModuleProbe.Miss(Slot);   // 循环走完无命中部件（与本模块自有 misses 同一计数方式）
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1612.ThoughtWorker_QuestPart.FindQuestPart条件重排/" + Gate.Desc(e));
                return true;                                        // 绝不吞异常、绝不改变原版行为
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1612要求合同政策v4";
            // ⚠ fail-closed：本模块的取证只在 1.7（sha256=a97a01c4…b4e751 / 15,622,656 B）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G1612宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            // 锚点①：目标签名与归属。1.7 实测：1 个重载 / 1 个 Pawn 参 / 返回类型 QuestPart_SituationalThought。
            
            MethodInfo[] ms = typeof(RimWorld.ThoughtWorker_QuestPart).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            MethodInfo target = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "FindQuestPart") continue;
                overloads++;
                if (ms[i].GetParameters().Length == 1 && ms[i].GetParameters()[0].ParameterType == typeof(Pawn))
                    target = ms[i];
            }
            if (overloads != 1)
                return "G1612锚点①失败：ThoughtWorker_QuestPart 上名为 FindQuestPart 的重载数=" + overloads +
                       "，要求恰好1（重载漂移 ⇒ 本模块可能漏挂或多挂）";
            if (target == null)
                return "G1612锚点①失败：FindQuestPart(Verse.Pawn) 缺失（签名漂移）";
            if (target.ReturnType != typeof(RimWorld.QuestPart_SituationalThought))
                return "G1612锚点①失败：返回类型是 " + target.ReturnType.FullName + "，要求 QuestPart_SituationalThought";
            if (target.GetParameters()[0].ParameterType != typeof(Pawn))
                return "G1612锚点①失败：第 1 参类型是 " + target.GetParameters()[0].ParameterType.FullName + "，要求 Verse.Pawn";
            if (target.IsAbstract)
                return "G1612锚点①失败：FindQuestPart 变成 abstract（override 面变了）";

            // 锚点②：类型关系（原版 IL 里 get_Item 出来的元素被直接当 QuestPartActivable 调 get_State）
            if (!typeof(RimWorld.QuestPart_SituationalThought).IsSubclassOf(typeof(QuestPartActivable)))
                return "G1612锚点②失败：QuestPart_SituationalThought 不再继承 QuestPartActivable" +
                       "（原版 IL 的 ... 目标变了，本模块的强转前提不成立）";
            if (!typeof(RimWorld.ThoughtWorker_QuestPart).IsSubclassOf(typeof(RimWorld.ThoughtWorker)))
                return "G1612锚点②失败：ThoughtWorker_QuestPart 不再继承 ThoughtWorker（__instance.def 取不到）";

            
            // ⚠ 必须经 Convert.ToInt32 取值：直接写 (int)QuestState.Ongoing 会被 Roslyn 当常量折叠，
            //   整个 if 变成编译期可证真 ⇒ return 被判 CS0162（/warnaserror+ 直接编译失败）。
            //   走 Convert 后是运行期读取，判据才是活的（锚点仍能在枚举漂移时拦住）。
            int qStateOngoingLive = Convert.ToInt32(QuestState.Ongoing);
            int qPartEnabledLive = Convert.ToInt32(QuestPartState.Enabled);
            if (qStateOngoingLive != QuestStateOngoing)
                return "G1612锚点③失败：QuestState.Ongoing=" + qStateOngoingLive + "，要求 " + QuestStateOngoing +
                       "（原版 IL 的 ldc.i4.1 语义变了）";
            if (qPartEnabledLive != QuestPartStateEnabled)
                return "G1612锚点③失败：QuestPartState.Enabled=" + qPartEnabledLive + "，要求 " +
                       QuestPartStateEnabled + "（原版 IL 的 ldc.i4.1 语义变了）";

            // 锚点④（★等价性命门 —— 4 个条件必须**全部无副作用**，否则换序改变可观测行为）
            //   本模块的整个收益都建立在「合取式换序等价」上；只要有一个谓词有副作用，换序就会改变可观测行为。
            
            string purity = PurityScan(target);
            if (purity != null) return "G1612锚点④失败（谓词纯度门）：" + purity;

            // 锚点⑤（★成本形状门）：原版的 4 个条件必须都还在，各恰好一次。
            //   任一不见 ⇒ 成本结构已不在（游戏自己修了，或换了实现）⇒ 本模块失去对象，必须 Block。
            //
            // ⚠⚠ 判据自带正对照（锚点⑤首跑实测踩到）：S062IlScan.TypeIs 比的是
            //   **Type.Name（短名）**，不是 FullName。首跑传入 "RimWorld.Quest" ⇒
            //   恒不匹配 ⇒ CountCall 返回 0 ⇒ 本该 PASS 的模块被判 BLOCK。
            //   （方向上是 fail-closed，但那是「因为判据空转而 Block」，不是「因为成本没了而 Block」，
            //     两者含义完全不同，故必须能区分。）⇒ 先用一条**已知非零**的调用把计数器本身验活，
            //   再用**短名**去数真正的 4 个条件。
            int nGetItem = S062IlScan.CountCall(target, "get_Item", "List");   // 1.7 实测 = 4
            if (nGetItem <= 0)
                return "G1612锚点⑤失败（判据空转）：连已知非零的 List::get_Item 调用数都是 " + nGetItem +
                       " ⇒ S062IlScan 计数器或类型短名匹配失效，本节其余计数不可信，必须 Block";
            int nQuestState = S062IlScan.CountCall(target, "get_State", "Quest");
            int nPartState = S062IlScan.CountCall(target, "get_State", "QuestPartActivable");
            int nPartDef = S062IlScan.CountField(target, "def", "QuestPart_SituationalThought");
            int nPartPawn = S062IlScan.CountField(target, "pawn", "QuestPart_SituationalThought");
            int nWorkerDef = S062IlScan.CountField(target, "def", "ThoughtWorker");
            if (nQuestState < 0 || nPartState < 0 || nPartDef < 0 || nPartPawn < 0 || nWorkerDef < 0)
                return "G1612锚点⑤失败：方法体不可读（IL 解码失败）";
            if (nQuestState != 1)
                return "G1612锚点⑤失败：Quest::get_State 调用数=" + nQuestState + "，要求1（正对照 nGetItem=" +
                       nGetItem + " 说明计数器是活的）；★ 贵的那个条件不见了 ⇒ 本模块失去对象（不是变慢，是空转）";
            if (nPartState != 1)
                return "G1612锚点⑤失败：QuestPartActivable::get_State 调用数=" + nPartState + "，要求1（正对照 nGetItem=" + nGetItem + "）";
            if (nPartDef != 1 || nWorkerDef != 1)
                return "G1612锚点⑤失败：def 字段读数 part=" + nPartDef + " / worker=" + nWorkerDef + "，要求各1" +
                       "（便宜的 def 条件形状变了，换序论据要重算）";
            if (nPartPawn != 1)
                return "G1612锚点⑤失败：pawn 字段读数=" + nPartPawn + "，要求1（pawn 条件形状变了）";

            // 锚点⑥（形状指纹 + 负对照 / 归属证明）
            int nBytes = S062IlScan.CodeSize(target);
            if (nBytes != AnchorCodeSize)
                return "G1612锚点⑥失败：codeSize=" + nBytes + "，要求 " + AnchorCodeSize +
                       "（字节长度指纹，与解码器无关）；方法体变了必须重新取证";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1612锚点⑥失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.ThoughtWorker_QuestPart))
                return "G1612锚点⑥失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.ThoughtWorker_QuestPart";
            // 负对照：证明查找不是大小写不敏感、合成名确实查不到（否则判据空转）
            if (AccessTools.Field(typeof(RimWorld.ThoughtWorker_QuestPart), "FINDQUESTPART_SYNTHETIC") != null ||
                AccessTools.Method(typeof(RimWorld.ThoughtWorker_QuestPart), "FindQuestPart_SYNTHETIC") != null)
                return "G1612锚点⑥失败：合成成员查找被匹配上了（探针失效，判据不可信）";

            return null;
        }

        // 谓词纯度扫描：返回 null = 全部干净；返回字符串 = 第一个违例的说明。
        private static string PurityScan(MethodBase target)
        {
            // 被本模块换序的 4 个条件所读到的成员，逐个验证「只读」。
            
            MethodBase[] callees = new MethodBase[] {
                AccessTools.PropertyGetter(typeof(Quest), "State"),
                AccessTools.PropertyGetter(typeof(Quest), "TicksUntilExpiry"),
                AccessTools.PropertyGetter(typeof(QuestPartActivable), "State"),
                AccessTools.PropertyGetter(typeof(QuestManager), "SituationalThoughtQuestParts"),
            };
            string[] names = new string[] {
                "Quest::get_State", "Quest::get_TicksUntilExpiry",
                "QuestPartActivable::get_State", "QuestManager::get_SituationalThoughtQuestParts",
            };
            int[] sizes = new int[] { QuestStateCodeSize, TicksUntilExpiryCodeSize, PartStateCodeSize, SituationalPartsCodeSize };

            int scanned = 0;
            for (int i = 0; i < callees.Length; i++)
            {
                MethodBase m = callees[i];
                if (m == null)
                    return names[i] + " 缺失（getter 漂移）⇒ 条件①/②的读法已变，必须 Block";
                scanned++;
                List<S062IlScan.Ins> ins;
                string derr;
                if (!S062IlScan.TryDecode(m, out ins, out derr))
                    return names[i] + " 方法体解码失败 " + derr;
                for (int k = 0; k < ins.Count; k++)
                {
                    string op = ins[k].Op.Name;
                    if (op.StartsWith("stfld", StringComparison.Ordinal) ||
                        op.StartsWith("stsfld", StringComparison.Ordinal) ||
                        op.StartsWith("stobj", StringComparison.Ordinal) ||
                        op.StartsWith("stind", StringComparison.Ordinal) ||
                        op.StartsWith("stelem", StringComparison.Ordinal) ||
                        op == "initobj" || op == "cpobj")
                        return names[i] + " 含写操作码 " + op +
                               " ⇒ 该条件不是纯读，本模块的换序等价论据失效，必须 Block";
                    MethodBase mb = ins[k].Operand as MethodBase;
                    if (mb != null && mb.Name.StartsWith("set_", StringComparison.Ordinal))
                        return names[i] + " 调用了写方法 " + mb.Name +
                               " ⇒ 纯读前提失效，必须 Block";
                }
                int sz = S062IlScan.CodeSize(m);
                if (sz != sizes[i])
                    return names[i] + " 的 codeSize=" + sz + "，要求 " + sizes[i] +
                           "；★ 本模块仍然要调的那条链变了，必须 Block";
            }
            if (scanned == 0)
                return "纯度门一个对象都没扫到（探针空转）⇒ 不可证 ⇒ 必须 Block";

            // 另加一道：目标方法体内不得有随机数消费（换序不得改变随机数序列）
            // ⚠ 同样必须用**短名**（Type.Name），见锚点⑤的正对照说明。
            int nRand = S062IlScan.CountCall(target, "Value", "Rand");
            if (nRand < 0)
                return "目标方法体不可读（IL 解码失败），无法证明换序不改变随机数消费顺序 ⇒ 必须 Block";
            if (nRand > 0)
                return "G1612目标方法体内出现 Rand::Value 调用 " + nRand +
                       " 次 ⇒ 换序可能改变随机数消费顺序，必须 Block";
            return null;
        }

        public static void Clear()
        {
            served = hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G1612 已接管=" + served + "｜命中部件=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1612 ThoughtWorker_QuestPart.FindQuestPart 条件重排｜已接管=" + served +
                   "｜命中部件=" + hits + "｜未命中(返回null)=" + misses + "｜判据故障=" + faults;
        }
    }
}
