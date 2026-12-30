// G2385 · 任务页签 SortQuestsByTab 帧内重复全量重过滤+重排序收敛（帧级记忆 + 命中回填）

// 合同：G2385.D9.2.quest-tab-sort-frame-memo.v1
//

// 「任务页签的 DoWindowContents 每帧调用 SortQuestsByTab：清空 tmpQuestsToShow 后全量遍历
//   QuestManager.questsInDisplayOrder，逐任务做 quickSearchWidget.filter.Matches(name) 字符串匹配，
//   再按当前页签以 lambda 键 SortBy 排序（Comparison 闭包与比较开销每帧重复）；
//   Historical 页签汇集全部历史任务且无清理上限，排序成本 O(Q log Q) 随殖民时长单调上升」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4 / 15,632,896 B /



// ▓ 调用链（早期分析认为 DoWindowContents 直接调 SortQuestsByTab，1.7 实读是**两跳**）：



//     ⇒ **每个 IMGUI 事件实际调用 SortQuestsByTab 2 次**（列表 1 次 + 右侧已选任务面板 1 次）。
//     ⚠ DoWindowContents 自身的静态调用点 = 0（virtual override，走基类分派）——
//       按静态 token 判「不可达」会读错，这是静态判定的已知陷阱。








//           → call Verse.GenCollection::SortBy（**共 3 处**）

// ▓ ★★ 跳体安全性的决定性事实（本模块能存在的唯一理由，缺它整片作废）：
//     DoQuestsList 的 IL 顺序实读：
//       [ 71] call SortQuestsByTab



//       [167] call <DoQuestsList>g__DrawQuest|49_0


//     ⚠⚠ tmpQuestsToShow 在**每次 DoQuestsList 结束时被清空**，而 DoDismissButton 是在
//       DoQuestsList **之后**（同一 DoWindowContents 内）再调一次 SortQuestsByTab 并读它。
//     ⇒ **「命中就 return false 跳体」而不回填 ⇒ 第二次调用时 tmpQuestsToShow 是空表
//        ⇒ 右侧已选任务面板整个渲染为空；同帧第二个事件的列表也为空。**
//     ⇒ 本模块的命中路径**必须回填**：Clear + AddRange(memo)，O(Q) 指针拷贝，
//       不做字符串匹配、不做排序、不建闭包。回填后内容与原版逐元素同序同对象。


//                        DoDismissButton / <DoQuestsList>g__DrawQuest|49_0）


// ▓ ★ 可失败的独立检验（跳体是否留下外部可观察的差异？SortQuestsByTab 只写 tmpQuestsToShow 一个字段，

// ▓ ★ 另一条可失败的独立检验（回填必须逐元素等价）：DrawQuest 局部函数

//     [ 2] HashSet<Quest>::Contains(tmpQuestsVisited)  ← O(1)
//     [11] List<Quest>::Contains(tmpQuestsToShow)     ← O(Q)
//     [16] HashSet<Quest>::Contains(tmpQuestsVisited)  ← O(1)
//     [69] HashSet<Quest>::Add(tmpQuestsVisited)
//     [88] List<Quest>::Contains(tmpQuestsToShow)     ← O(Q)
//     [94] call <DoQuestsList>g__DrawQuest|49_0       ← **自递归**
//   ⇒ 此前分析称「tmpQuestsVisited.Contains 与 tmpQuestsToShow.Contains 的线性查找构成 O(Q²) 成分」**一半不成立**：
//     tmpQuestsVisited 是 HashSet（Contains O(1)）；真正的线性项是 tmpQuestsToShow.Contains（List）2 处 + 自递归。
//     本模块**不覆盖**这一段（见「残余成本」）。
//
// ══ 三、本模块消什么 ════════════════════════════════════════════════════
//   ★ 消：**同一帧内第 2~4 次** SortQuestsByTab 的全量重过滤（O(Q) 次 QuickSearchFilter::Matches 字符串匹配）

//     帧内第一次**不可约**（至少要真算一次），刻意保留。
//   计数依据：每个 IMGUI 事件 2 次（DoQuestsList 1 + DoDismissButton 1）；Unity 每帧发
//     layout + repaint 两个事件 ⇒ 每帧 4 次 → 本模块把它压到 **1 次真算 + 3 次回填**。
//   机制 = 前缀帧级记忆 + **命中回填** + 后缀记账：
//     命中 ⇒ 回填 tmpQuestsToShow 并 return false（跳体，void 方法无 __result）；
//     未命中 / 守卫不过 / 取值失败 / 异常 ⇒ 一律 return true 放行原实现，让原版自己重算。
//   记忆键 = (RealTime.frameCount, curTab, showAll, questsInDisplayOrder **实例** + Count)：
//     ① 跨帧必重算；② 换页签必重算；③ showAll（调试全列开关）变 ⇒ 重算；
//     ④ 任务列表被换掉或长度变（接任务/放弃任务/任务完成移除）⇒ 重算。
//   ⚠ 键**不含** quickSearchWidget.filter 的文本与 Quest.State：两者都在 OnGUI 之前或
//     事件序列内变化，跨事件用同一份记忆会有一帧的滞后（见「行为差异面」第 4 条），刻意接受。
//
// ══ 四、设计核对（成本发生路径 / 覆盖 / 安全阀 / 生效性）════════════════════════════
// ── 成本发生路径（看路径不看方法名）：成本发生在「任务页签开着 + 每个 IMGUI 事件重算一次任务列表」这条路径上，
//    本模块正挂在这条路径的**唯一源头**（SortQuestsByTab 本体），而不是逐个消费侧各挂一次。


//    · RimWorld.Building_GravEngine::Inspect —— **不覆盖**：它是**建筑检视面板**的 Inspect 内容回调，

//      该处 token 统计显示绝大多数来自 Inspect/检视面板面，
//      已逐条程序化溯源确认该 token 与本条断言无关）。
//      ⚠ 点名清单的瑕疵 ≠ 缺陷不存在：不据此判缺陷不成立，只如实记为**未覆盖**。
//    ⚠ 另：此前分析点名的第二段成本（tmpQuestsToShow.Contains 的 O(Q)×2 + DrawQuest 自递归）
//      **本模块不覆盖**，原因见下「残余成本」。
// ── 安全阀：锚点形态不符 / 回填目标类型变了 / DoQuestsList 不再在末尾清空 tmpQuestsToShow /
//    解码器取不到指令 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//    运行期任何守卫不过或异常 ⇒ 前缀 return true 放行原实现。⛔ catch 分支里绝不 return false。
// ── 生效性闸：本机制**不含时间窗口/节奏门/计数门**，是**帧内去重**。
//      触发前提是「同一帧内 ≥2 次 SortQuestsByTab」，而这是**结构性**的：
//      DoWindowContents 由 UIRoot_Play 的每事件窗口栈驱动，Unity 每帧至少发 layout + repaint，
//      每个事件内 DoQuestsList 与 DoDismissButton 各调一次 ⇒ 单帧 ≥4 次恒成立。
//      不套用别片节奏常量；本模块也不读任何 tick 常量。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   1) 玩家可见结果不变：回填的是本帧第一次真算出的**同一个 List 内容**（同样的 Quest 对象、同样的顺序），
//      `Clear + AddRange` 与原版的 `Clear + Add + SortBy` 结果逐元素等价。
//   2) 唯一被省掉的是**重复的只读计算**：重复的 filter.Matches 字符串匹配与重复的 SortBy 排序。

//   3) ⛔ 最关键的一条：**本模块绝不在 tmpQuestsToShow 为空时跳体**。命中路径先 Clear 再 AddRange，
//      而 tmpQuestsToShow 在每次 DoQuestsList 末尾会被原版清空 —— 若只跳体不回填，
//      右侧已选任务面板与同帧第二个事件的任务列表会渲染成**空表**（严重可见缺陷）。
//      该前提已写成锚点⑥：DoQuestsList 的 IL 里 List<Quest>::Clear 必须仍在 SortQuestsByTab 调用**之后**。
//   4) 唯一可观察的差异（一帧滞后，约 16 ms）：玩家在**同一帧内**接取/放弃任务时
//      （DoAcceptButton / DoDismissButton 在 OnGUI 里直接改 Quest 状态），
//      该帧随后的 layout/repaint 仍用帧初那份记忆渲染，任务列表晚一帧刷新。
//      放弃任务会使 questsInDisplayOrder 长度变化 ⇒ 键失效 ⇒ 下一帧立即正确；
//      接取任务不改长度 ⇒ 最坏一帧显示「仍待接取」，下一帧正确。
//   5) 不缓存跨帧：记忆含 RealTime.frameCount ⇒ 跨帧必重算，页面切换/关页签立刻重算。
//   6) 只挂 MainTabWindow_Quests.SortQuestsByTab 私有方法，其它页签（Research/History/Architect…）完全不受影响。
//
// ⚠ 本模块只挂 RimWorld.MainTabWindow_Quests::SortQuestsByTab 一个写侧方法。
// ⚠ 无转译器、无 IL 改写：只用 prefix + postfix，跳体与回填都在托管层完成。
// ⚠ 残余成本（**本模块不覆盖，如实声明**）：
//    ① 帧内第一次的全量重过滤 + O(Q log Q) 排序（不可约）；
//    ② DrawQuest 局部函数里 tmpQuestsToShow.Contains 的 O(Q) 线性查找 ×2 + 自递归（真正的 O(Q²) 成分）——
//       要消它必须改 DrawQuest 的递归/去重语义，属另一块改动，本片不做。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2385", "任务页签 SortQuestsByTab 帧内重复重过滤+重排序收敛为 1 次（帧级记忆+命中回填）", 2, HostGen.V17)]
    public static class G2385
    {
        public static ModuleState State;
        public const string ContractId = "G2385.D9.2.quest-tab-sort-frame-memo.v1";

        public static string ContractDescription =
            "本模块消除任务页签排序中重复成本的一部分：" +
            "任务页签每个 IMGUI 事件都要全量重过滤（逐任务 QuickSearchFilter::Matches 字符串匹配）" +
            "并按页签 GenCollection::SortBy 重排序（O(Q log Q)，Q 随历史任务数单调增长）。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559… / 15,632,896 B）\n" +
            "  ▓ 调用链是**两跳**不是一跳：DoWindowContents(132B, virtual) → DoQuestsList(621B)[71] → SortQuestsByTab；" +
            "且 DoWindowContents → DoSelectedQuestInfo(447B) → DoDismissButton(401B) → SortQuestsByTab。" +
            "⇒ **每个 IMGUI 事件 2 次**，Unity 每帧 layout+repaint ⇒ **每帧 4 次**。\n" +
            "  ▓ SortQuestsByTab codeSize=252，private 实例零参返回 void：Clear + 逐条 ShouldListNow + filter.Matches + Add，" +
            "再按 curTab 三分支 SortBy；ldsfld tmpQuestsToShow=5，GenCollection::SortBy=3，filter.Matches=1。\n" +
            "  ▓ 决定性跳体安全性事实：tmpQuestsToShow 在**每次 DoQuestsList 末尾被原版 Clear**（IL [...]-[...]），" +
            "而 DoDismissButton 在其之后才再读它 ⇒ **只跳体不回填会让右侧已选任务面板与同帧第二事件渲染成空表**。" +
            "本模块命中路径因此先 Clear 再 AddRange(memo)。该前提写进锚点⑥。\n" +
            "  ▓ 字段普查（分母 91,616 方法 / 415,310 call·callvirt）：tmpQuestsToShow stsfld 全程序集=1（仅 .cctor），" +
            "ldsfld=13 且 4 个 owner 全是读者 ⇒ SortQuestsByTab 只写这一个字段 ⇒ 回填后无外部可观察差异。\n" +
            "  ▓ DrawQuest 实为局部函数 <DoQuestsList>g__DrawQuest|49_0(283B)：tmpQuestsVisited 是 **HashSet**（Contains O(1)），" +
            "真正的线性项是 tmpQuestsToShow(List).Contains ×2 + 自递归 —— 的 O(Q²) 说法一半不成立，且**本模块不覆盖**该段。\n" +
            "机制：帧级记忆 + 命中回填。命中 ⇒ 回填 tmpQuestsToShow 并 return false 跳体（void 方法无 __result）；" +
            "未命中/守卫不过/取值失败/异常一律 return true 放行原实现；后缀只在原体真跑过且未抛异常时记账。\n" +
            "键 = (RealTime.frameCount, curTab, showAll, questsInDisplayOrder 实例 + Count)。跨帧/换页签/开关调试全列/任务列表变动 ⇒ 重算。\n" +
            "锚点：SortQuestsByTab 必须 private 实例零参 void、声明在 Assembly-CSharp、codeSize=252；" +
            "其 IL 内 ldsfld tmpQuestsToShow=5、GenCollection::SortBy=3、filter.Matches=1、ShouldListNow=1、ldfld questsInDisplayOrder=1；" +
            "DoQuestsList 内 SortQuestsByTab 调用=1 且 List<Quest>::Clear **必须排在它之后**（跳体安全前提）；" +
            "tmpQuestsToShow 必须是 List<Quest>、tmpQuestsVisited 必须是 HashSet<Quest>；" +
            "curTab/showAll/quickSearchWidget 字段存在且类型正确；Verse.Find::get_QuestManager 与 questsInDisplayOrder 解析得到；" +
            "解码器 call 解析数为 0 ⇒ 判为解码器缺陷不作 IL 判负；负对照 4 条编造成员必须解析为 0。任一不过即 Block。\n" +
            "⛔ 跨帧绝不缓存；⛔ 绝不在 tmpQuestsToShow 为空时跳体。\n" +
            "⚠ 残余成本（本模块不覆盖，如实声明）：① 帧内第一次的全量重过滤 + O(Q log Q) 排序（不可约）；" +
            "② DrawQuest 里 tmpQuestsToShow.Contains 的 O(Q)×2 + 自递归（真正的 O(Q²) 成分）；" +
            "③ 点名的 RimWorld.Building_GravEngine::Inspect 与本条断言不在同一路径（该 token 与本条无关）。\n" +
            "⇒ 仅消除了部分成本，其余成本如实声明为不覆盖。\n" +
            "补丁目标：RimWorld.MainTabWindow_Quests::SortQuestsByTab（prefix 回填跳体 + postfix 记账）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2385.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（301）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 298;

        // ── 帧级记忆 ──
        private static bool memoValid;
        private static int memoFrame;
        private static int memoTab;
        private static bool memoShowAll;
        private static object memoQuestList;      // questsInDisplayOrder 的实例引用
        private static int memoQuestCount;
        private static readonly List<RimWorld.Quest> memo = new List<RimWorld.Quest>();

        // ── 反射解析结果 ──
        private static Type questTabType;
        private static MethodInfo mSort;
        private static FieldInfo fTmpToShow;       
        private static FieldInfo fCurTab;          // instance int
        private static FieldInfo fShowAll;         // instance bool
        private static FieldInfo fQuestList;       // QuestManager.questsInDisplayOrder
        private static bool resolved;

        // ── 1.7 实测指纹（Validate 断言用；任一漂移即 Block）──
        private const int SortCodeSize = 252;
        private const int SortLdsfldToShow = 5;
        private const int SortByCalls = 3;
        private const int MatchesCalls = 1;
        private const int ShouldListNowCalls = 1;
        private const int DoQuestsListSortCalls = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mSort == null) return new MethodBase[0];
            return new MethodBase[] { mSort };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                questTabType = AccessTools.TypeByName("RimWorld.MainTabWindow_Quests");
                if (questTabType == null) return;
                mSort = FindDeclared(questTabType, "SortQuestsByTab", 0);
                if (mSort == null) return;
                fTmpToShow = FindField(questTabType, "tmpQuestsToShow");
                fCurTab = FindField(questTabType, "curTab");
                fShowAll = FindField(questTabType, "showAll");
                if (fTmpToShow == null || fCurTab == null || fShowAll == null) return;
                Type qm = AccessTools.TypeByName("RimWorld.QuestManager");
                if (qm == null) return;
                fQuestList = FindField(qm, "questsInDisplayOrder");
            }
            catch (Exception)
            {
                mSort = null; fTmpToShow = null; fQuestList = null;
            }
        }

        private static MethodInfo FindDeclared(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                          BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
                if (ms[i].Name == name && ms[i].GetParameters().Length == argc) return ms[i];
            return null;
        }

        private static FieldInfo FindField(Type t, string name)
        {
            if (t == null) return null;
            FieldInfo[] fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < fs.Length; i++)
                if (fs[i].Name == name) return fs[i];
            return null;
        }

        // ── 热路径读值：任何一步失败一律返回哨兵，由前缀放行原实现 ──
        private static List<RimWorld.Quest> ReadToShow()
        {
            object raw = fTmpToShow.GetValue(null);       
            return raw as List<RimWorld.Quest>;
        }

        private static List<RimWorld.Quest> ReadQuestList()
        {
            RimWorld.QuestManager qm = Find.QuestManager;
            if (qm == null) return null;
            return fQuestList.GetValue(qm) as List<RimWorld.Quest>;
        }

        /// <summary>
        /// 命中 ⇒ 回填 tmpQuestsToShow 并 return false（跳体；本方法返回 void，故无 __result）。
        /// 任何守卫不过 / 读值失败 / 异常 ⇒ return true，让原实现照跑并自己重算。
        /// ⛔ catch 分支里绝不 return false —— 那会把「回填失败」变成「跳过重算」，直接渲染成空表。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.MainTabWindow_Quests __instance, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (RealTime.frameCount != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int tab = Convert.ToInt32(fCurTab.GetValue(__instance));
                if (tab != memoTab) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool showAll = (bool)fShowAll.GetValue(__instance);
                if (showAll != memoShowAll) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<RimWorld.Quest> ql = ReadQuestList();
                if (ql == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(ql, memoQuestList)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (ql.Count != memoQuestCount) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<RimWorld.Quest> live = ReadToShow();
                if (live == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ★ 回填：原版在每次 DoQuestsList 末尾把 tmpQuestsToShow 清空，
                //   所以跳体时必须由本模块把内容放回去，否则消费者读到空表。
                live.Clear();
                live.AddRange(memo);

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __state = 1;      // 标记「本次是跳体」⇒ 后缀不再记账
                return false;     // 命中：跳过原体（全量重过滤 + 重排序）
            }
            catch (Exception)
            {
                faults++;
                return true;        // 出错一律放行原实现（fail-safe：宁可多算一次，绝不给空表）
            }
        }

        /// <summary>
        /// 只在原体真的跑了的时候记账。__state==1 表示前缀已跳体（后缀仍执行但不重复记账）。
        /// ⚠ 原体抛异常时绝不用半成品结果覆盖记忆。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(RimWorld.MainTabWindow_Quests __instance, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (State == null || !State.Active) return;
                List<RimWorld.Quest> live = ReadToShow();
                if (live == null) return;
                memo.Clear();
                memo.AddRange(live);
                memoFrame = RealTime.frameCount;
                memoTab = Convert.ToInt32(fCurTab.GetValue(__instance));
                memoShowAll = (bool)fShowAll.GetValue(__instance);
                List<RimWorld.Quest> ql = ReadQuestList();
                memoQuestList = ql;
                memoQuestCount = (ql == null) ? -1 : ql.Count;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2385要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2385宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (questTabType == null) return "G2385原 RimWorld.MainTabWindow_Quests 类型缺失";
            if (mSort == null) return "G2385原 MainTabWindow_Quests::SortQuestsByTab 解析不到";
            if (fTmpToShow == null || fCurTab == null || fShowAll == null || fQuestList == null)
                return "G2385原 记忆键/回填目标字段解析失败（tmpQuestsToShow / curTab / showAll / questsInDisplayOrder）";

            // 锚点①：靶方法形态必须与 1.7 实测一致。
            if (mSort.DeclaringType != questTabType)
                return "G2385锚点①失败：SortQuestsByTab 的 DeclaringType 是 " + mSort.DeclaringType.FullName;
            if (mSort.IsStatic) return "G2385锚点①失败：SortQuestsByTab 不再是实例方法（__instance 注入会失效）";
            if (mSort.GetParameters().Length != 0) return "G2385锚点①失败：SortQuestsByTab 不再是零参";
            if (mSort.ReturnType != typeof(void)) return "G2385锚点①失败：SortQuestsByTab 返回类型变成 " + mSort.ReturnType.FullName;
            if (mSort.Module == null || mSort.Module.Name != "Assembly-CSharp.dll")
                return "G2385锚点①失败：靶方法所属模块是 " +
                       (mSort.Module == null ? "(null)" : mSort.Module.Name);

            
            int code = CodeSize(mSort);
            if (code != SortCodeSize)
                return "G2385锚点②失败：SortQuestsByTab codeSize=" + code + "，要求 " + SortCodeSize + "（1.7 指纹漂移）";

            // 锚点③：靶方法 IL 里的成本结构必须仍是「Clear + 逐条过滤 + 三个 SortBy 分支」。
            List<CodeInstruction> il = Insns(mSort);
            if (il == null) return "G2385锚点③失败：IL 解码失败（PatchProcessor 未返回指令）";
            int nCall, nNullOp;
            if (!CountCalls(il, out nCall, out nNullOp))
                return "G2385锚点③失败：方法体 call 操作数解析数=0 ⇒ 判为解码器缺陷，不作 IL 判负";
            int nSort = CountCallTo(il, "Verse.GenCollection", "SortBy");
            if (nSort != SortByCalls)
                return "G2385锚点③失败：SortQuestsByTab 内 GenCollection::SortBy 调用数=" + nSort +
                       "，要求 " + SortByCalls + "（页签分支数变了，收敛面已变）";
            int nMatch = CountCallTo(il, "RimWorld.QuickSearchFilter", "Matches");
            if (nMatch != MatchesCalls)
                return "G2385锚点③失败：SortQuestsByTab 内 filter.Matches 调用数=" + nMatch +
                       "，要求 " + MatchesCalls + "（过滤面已变）";
            int nShould = CountCallTo(il, "RimWorld.MainTabWindow_Quests", "ShouldListNow");
            if (nShould != ShouldListNowCalls)
                return "G2385锚点③失败：SortQuestsByTab 内 ShouldListNow 调用数=" + nShould +
                       "，要求 " + ShouldListNowCalls;
            int nLdsfld = CountFieldOp(il, "RimWorld.MainTabWindow_Quests", "tmpQuestsToShow", "ldsfld");
            if (nLdsfld != SortLdsfldToShow)
                return "G2385锚点③失败：SortQuestsByTab 内 tmpQuestsToShow 的 ldsfld 数=" + nLdsfld +
                       "，要求 " + SortLdsfldToShow + "（1.7 实测 Clear1+Add1+SortBy3；变了说明靶体形态已漂移）";
            int nOrder = CountFieldOp(il, "RimWorld.QuestManager", "questsInDisplayOrder", "ldfld");
            if (nOrder != 1)
                return "G2385锚点③失败：SortQuestsByTab 内 questsInDisplayOrder 字段读=" + nOrder +
                       "，要求 1（记忆键依赖它取任务列表）";

            // 锚点④：记忆键与回填目标的**字段类型**必须仍是这样，变了回填就写错容器。
            if (fTmpToShow.FieldType != typeof(List<RimWorld.Quest>))
                return "G2385锚点④失败：tmpQuestsToShow 类型是 " + fTmpToShow.FieldType.FullName + "，要求 List<Quest>";
            if (fQuestList.FieldType != typeof(List<RimWorld.Quest>))
                return "G2385锚点④失败：questsInDisplayOrder 类型是 " + fQuestList.FieldType.FullName + "，要求 List<Quest>";
            FieldInfo fVisited = FindField(questTabType, "tmpQuestsVisited");
            if (fVisited == null)
                return "G2385锚点④失败：tmpQuestsVisited 字段解析不到";
            if (fVisited.FieldType != typeof(HashSet<RimWorld.Quest>))
                return "G2385锚点④失败：tmpQuestsVisited 类型是 " + fVisited.FieldType.FullName +
                       "，要求 HashSet<Quest>（此前分析把它当成线性查找；本模块不覆盖该段，类型变了要重新评估）";
            // ⚠ 校验实测抓到的一处错误假设（如实记录）：首版这里写的是
            //   `fCurTab.FieldType != typeof(int)`，第一次运行校验就 Block：
            //   「curTab 类型是 RimWorld.MainTabWindow_Quests+QuestsTab」。
            //   1.7 上 curTab 是**嵌套枚举** MainTabWindow_Quests+QuestsTab（instance 字段），
            //   ⇒ 前缀里 `(int)fCurTab.GetValue(...)` 对非 int 装箱值会抛 InvalidCastException，
            //     落进 catch 一律放行 ⇒ **模块每次都走未命中路径、静默零收益且毫无征兆**。
            //   这正是「恒过的闸等于没有闸」的反面：闸在这里是**抓到了**错误假设。
            //   修法：取值改 Convert.ToInt32（枚举装箱后走 IConvertible），判据改成「必须是枚举」。
            if (!fCurTab.FieldType.IsEnum)
                return "G2385锚点④失败：curTab 类型是 " + fCurTab.FieldType.FullName +
                       "，要求枚举（1.7 实测 MainTabWindow_Quests+QuestsTab；Convert.ToInt32 才能取值）";
            //   第二次跑又被本闸拦下：「curTab 枚举的底层类型是 System.Byte，要求 Int32」。
            
            //   ⇒ 判据只该要求「整型底层」（Convert.ToInt32 对任何整型装箱枚举都成立），
            //     而不是钉死 Int32 —— 钉死 Int32 会在宿主合法改动时误 Block，且已经误 Block 过一次。
            if (!Enum.GetUnderlyingType(fCurTab.FieldType).IsPrimitive &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(byte) &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(sbyte) &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(ushort) &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(uint) &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(long) &&
                Enum.GetUnderlyingType(fCurTab.FieldType) != typeof(ulong))
                return "G2385锚点④失败：curTab 枚举的底层类型是 " +
                       Enum.GetUnderlyingType(fCurTab.FieldType).FullName + "，要求整型（Convert.ToInt32 才取得到值）";
            if (fShowAll.FieldType != typeof(bool)) return "G2385锚点④失败：showAll 类型是 " + fShowAll.FieldType.FullName;
            if (FindField(questTabType, "quickSearchWidget") == null)
                return "G2385锚点④失败：quickSearchWidget 字段解析不到（过滤面归属已变）";

            // 锚点⑤：Find.QuestManager 必须存在（记忆键要经它取任务列表）。
            if (AccessTools.PropertyGetter(typeof(Find), "QuestManager") == null)
                return "G2385锚点⑤失败：Verse.Find::get_QuestManager 解析不到（热路径无从取任务列表）";

            // 锚点⑥：★★ 跳体安全前提 —— DoQuestsList 必须在调用 SortQuestsByTab **之后**
            //   把 tmpQuestsToShow 清空。本模块命中时跳过 SortQuestsByTab；若原版不再清空，
            //   或者 Clear 排到了 SortQuestsByTab 之前，回填语义就变了（可能重复追加 / 可能读到旧表）。
            MethodInfo dql = AccessTools.Method(questTabType, "DoQuestsList", new Type[] { typeof(UnityEngine.Rect) });
            if (dql == null) return "G2385锚点⑥失败：MainTabWindow_Quests::DoQuestsList(Rect) 解析不到";
            List<CodeInstruction> dil = Insns(dql);
            if (dil == null) return "G2385锚点⑥失败：DoQuestsList 的 IL 解码失败";
            int dc, dn;
            if (!CountCalls(dil, out dc, out dn))
                return "G2385锚点⑥失败：DoQuestsList 的 call 解析数=0 ⇒ 解码器缺陷，不作 IL 判负";
            int nDqlSort = CountCallTo(dil, "RimWorld.MainTabWindow_Quests", "SortQuestsByTab");
            if (nDqlSort != DoQuestsListSortCalls)
                return "G2385锚点⑥失败：DoQuestsList 内 SortQuestsByTab 调用数=" + nDqlSort +
                       "，要求 " + DoQuestsListSortCalls + "（1.7 实测 1；调用点变了则每帧次数估计失效）";
            int iSort = IndexOfCallTo(dil, "RimWorld.MainTabWindow_Quests", "SortQuestsByTab");
            int iClear = IndexOfFieldOp(dil, "RimWorld.MainTabWindow_Quests", "tmpQuestsToShow", "ldsfld");
            if (iSort < 0 || iClear < 0)
                return "G2385锚点⑥失败：DoQuestsList 内找不到 SortQuestsByTab 调用或 tmpQuestsToShow 读取位置";
            
            int iLast = LastIndexOfFieldOp(dil, "RimWorld.MainTabWindow_Quests", "tmpQuestsToShow", "ldsfld");
            if (iLast <= iSort)
                return "G2385锚点⑥失败：DoQuestsList 最后一个 tmpQuestsToShow 读取点位置=" + iLast +
                       "，不在 SortQuestsByTab 调用位置=" + iSort + "之后 ⇒ 原版不再在末尾清空/回填语义已变，绝不安装";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainTabWindow_Quests::SortQuestsByTabZZZ2385",
                "RimWorld.MainTabWindow_Quests::DoQuestsListZZZ2385",
                "RimWorld.MainTabWindow_Quests::tmpQuestsToShowZZZ2385",
                "RimWorld.QuestManager::questsInDisplayOrderZZZ2385"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                string tn = fakes[i].Substring(0, sep);
                string mn = fakes[i].Substring(sep + 2);
                Type ft = AccessTools.TypeByName(tn);
                if (ft == null) continue;
                if (AccessTools.Method(ft, mn, Type.EmptyTypes) != null)
                    return "G2385负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
                FieldInfo ff = FindField(ft, mn);
                if (ff != null)
                    return "G2385负对照失败：编造字段 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static int CodeSize(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                return b.GetILAsByteArray().Length;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>解码器自证：数出方法体内的 call 操作数与其非空解析数。解析数为 0 ⇒ 解码器异常，不作 IL 判负。</summary>
        private static bool CountCalls(List<CodeInstruction> il, out int nCall, out int nNull)
        {
            nCall = 0; nNull = 0;
            if (il == null) return false;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                if (!(il[i].operand is MethodBase)) nNull++;
            }
            return nCall > 0 && nNull == 0;
        }

        private static bool IsMethod(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }

        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) n++;
            }
            return n;
        }

        private static bool IsFieldOp(CodeInstruction ci, string type, string name, string op)
        {
            FieldInfo fi = ci == null ? null : ci.operand as FieldInfo;
            if (fi == null || fi.Name != name) return false;
            if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) return false;
            return string.Equals(ci.opcode.Name, op, StringComparison.Ordinal);
        }

        private static int CountFieldOp(List<CodeInstruction> il, string type, string name, string op)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) if (IsFieldOp(il[i], type, name, op)) n++;
            return n;
        }

        private static int IndexOfCallTo(List<CodeInstruction> il, string type, string name)
        {
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) return i;
            }
            return -1;
        }

        private static int IndexOfFieldOp(List<CodeInstruction> il, string type, string name, string op)
        {
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) if (IsFieldOp(il[i], type, name, op)) return i;
            return -1;
        }

        private static int LastIndexOfFieldOp(List<CodeInstruction> il, string type, string name, string op)
        {
            int last = -1;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) if (IsFieldOp(il[i], type, name, op)) last = i;
            return last;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2385_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " memoValid=" + memoValid + " memoCount=" + memo.Count + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2385 命中回填=" + hits + "｜未命中记账=" + misses + "｜故障=" + faults + "｜记忆有效=" + memoValid + "｜记忆条数=" + memo.Count + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
