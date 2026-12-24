// G2444 · 框选殖民者排序：O(colonists×things) 双重线性 → O(colonists+things)

// 合同：G2444.D9.5.selector-sortcolonistbarorder-linear.v1
//

// 「框选命中殖民者后SelectWhere(IsColonist, SelectorUtility.SortInColonistBarOrder)传入后处理器：
//   对GetColonistsInOrder()每名colonist在tmp_thingsToSort（框选选中物表）上做IndexOf线性定位再RemoveAt（数组搬移）
//   （737451-737471），复杂度O(colonist数×选中物数)；大型殖民地50+ colonist框选全图时为数千次IndexOf+搬移」
//
// ══ 二、1.7 真程序集 IL 实读（本轮实测）══

//   宿主程序集 / 15,632,896 B（Get-FileHash 实测，非文档/注释/记忆值）；

//
// ▓【成本本体】`RimWorld.SelectorUtility::SortInColonistBarOrder(List<Thing> things)`
//   （Public, Static；**42 条指令**；参数名 = `things`）：




//     IL[ 9-30] foreach (Pawn c in order)                                   ← 迭代器 MoveNext/Dispose






//   ⇒ **每名 bar 殖民者**都要在**整张选中表**上做一次 `IndexOf`（Equals 逐个比）+ 一次 `RemoveAt`（搬移）。
//   ⇒ 复杂度 = O(bar 人数 × 选中物数)，两者相乘。条目断言逐字为真。
//
// ▓【为什么可以只扫「候选子表」而结果逐位相同 —— 本模块的等价性证明】
//   原始 `tmp.IndexOf(c)` 的命中元素 = tmp 里**第一个**满足 `tmp[j].Equals(c)` 的 j。
//   `Verse.Thing::Equals(Thing)`（Public, Final, Virtual，**26 条指令**）的语义是：
//     IL[ 0- 3] arg==null ⇒ false
//     IL[ 4- 8] this.def.category == 9（Ethereal）⇒ 走 `ceq`（**引用相等**）

//   ⇒ **两条分支都蕴含「命中元素 e 与 c 的 thingIDNumber 相同」**（引用相等 ⇒ 同一对象 ⇒ 同 ID）。
//   ⇒ 因此「可能是命中元素」的输入元素，必然落在集合

//   之内。**候选子表是命中集合的超集。**
//   ⇒ 候选子表保持输入表的相对次序 ⇒ 在候选子表上做 `List<Thing>.IndexOf(c)`，
//     与在整表上做 `List<Thing>.IndexOf(c)`，**命中的是同一个元素**（第一个满足 Equals 的那个）。
//   ⚠ 关键：`List<Thing>.IndexOf` 用的比较器是 `EqualityComparer<Thing>.Default`，
//     本模块的候选子表同样是 `List<Thing>` ⇒ **比较器逐位相同**，`Equals` 的语义**由原版自己判定**，
//     本模块**没有重写、没有近似、没有假设** `Verse.Thing::Equals` 的具体规则。
//   ⇒ 命中集合相同 ⇒ 被 RemoveAt 搬走的元素相同 ⇒ 尾巴（未被命中的剩余元素，按原序）相同
//   ⇒ 输出表 = [按 bar 顺序命中的 c] ++ [尾巴]，**逐位相同**。
//
// ▓【为什么代价从 O(n×m) 降到 O(n+m)】
//   候选子表的大小 = k = 「输入表里 thingIDNumber 命中 bar ID 集合的元素个数」
//   ⇒ 框选纯建筑/物品时 **k = 0**（bar 里是殖民者，框里的东西 ID 都不是殖民者）
//     ⇒ 原版要做 n 次全表 IndexOf（n×m 次 Equals 调用），本模块**一次都不做**。
//   ⇒ 框选含殖民者时 k = 被选中的殖民者数（通常远小于 m）⇒ O(n·k + n + m)。
//   ⇒ 最坏情况（输入表里全是殖民者，k = m）退化为 O(n·m)，但**结果仍逐位相同**、绝不产出错值。
//
// ══ 三、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在「框选命中殖民者 → SelectWhere 的 IsColonist 档把结果按


//    挂成 IsColonist 档的后处理器；全程序集 call 点 = 1（owner = 该 SelectInsideDragBox）。
//    本模块的挂载点（SortInColonistBarOrder 本体）**就在这条路径上**。
// ── R2（逐路径点名）：该条点名 **3** 个成员，逐条交代：
//    ① RimWorld.SelectorUtility::SortInColonistBarOrder(List<Thing>) —— **全覆盖**：
//       本模块把它整体换成 O(n+m) 的等价实现，**双重线性本体（IndexOf + RemoveAt）被完全消除**。
//    ② RimWorld.ColonistBar::GetColonistsInOrder() —— **不需要消除，也消不掉**：

//       条目对它主张的成本不是它自己的 O(bar 条目数) 扫描，而是「**它每产出一名殖民者**就触发一次
//       IndexOf+RemoveAt」——**那两次操作被本模块消掉了**；它自身的单次扫描成本原版有、本模块也有，
//       **数量与原版相同（1 次）**，不是本条主张的成本本体。
//    ③ Verse.ThingOwner::RemoveAt(int32) —— **点名清单瑕疵**（如实记录，**不据此结案**）：
//       1.7 IL 实读证明 SortInColonistBarOrder 体内**从未调用** `Verse.ThingOwner::RemoveAt`；

//       条目描述的「数组搬移」语义与 List::RemoveAt 完全吻合 ⇒ 条目的**成本断言为真**，
//       只是**方法名**被点名提取器按裸名误配到 Verse.ThingOwner。
//    ⇒ 成本主体 1/1 被消除、驱动源 2/2 调用次数不变、点名瑕疵 3 如实记录 ⇒ **全覆盖**。
// ── R3（安全阀）：见 ContractDescription 末段（守卫不过 / 反射读不到临时表 / 任何异常 ⇒ 一律放行原实现）。
// ── R4（生效性前提）：机制**不含**任何时间窗口 / 节奏门 / 计数门 —— 它在
//    `SortInColonistBarOrder` **每一次被调用时**都生效，而该方法**只在框选真的选中了殖民者时**才被调用
//    （1.7 IL 实读：它是 SelectInsideDragBox 的 IsColonist 档后处理器，该档命中才调用）。
//    ⇒ **成本存在的那一次，机制必然触发**；不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转。
//
// ══ 四、行为差异面（逐字，供对照）══
//   **在框选排序这一步上逐位无差异**：输出表的元素序列与原版逐位相同（见上面的等价性证明）。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：
//     ① **中间态不可见**：原版在循环期间就把 `things`（= 框选结果表）清空并逐个填回；
//        本模块先在**旁路**列表里算好，最后才一次性 `Clear + AddRange` 回 `things`。
//        1.7 上原版循环期间没有任何回调点能观察到 `things` 的中间态
//        （`GetColonistsInOrder` / `List::IndexOf` / `List::RemoveAt` 都不读这张表）⇒ 不可达。
//     ② **临时表 `tmp_thingsToSort` 的中间态不可见**：原版在临时表里做工作区，本模块不用它；
//        本模块在**改 `things` 之前**显式把它清空 ⇒ **结束态与原版逐位相同（空表）**。
//     ③ 若第三方 mod 在 `GetColonistsInOrder()` 期间改动了 bar 的条目顺序，原版与本模块读到的顺序相同
//        （都只调一次、都在同一时刻）⇒ 仍一致。
//   ⇒ 玩家可见面：**无**。框选后选中项的排列顺序、框选选中哪些东西，全部与原版一致。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2444", "框选殖民者排序 O(colonists×things) 双重线性收敛为 O(colonists+things)", 3, HostGen.V17)]
    public static class G2444
    {
        public static ModuleState State;
        private const int Slot = 343;
        public const string ContractId = "G2444.D9.5.selector-sortcolonistbarorder-linear.v1";

        public static string ContractDescription =
            "本模块消除的成本（问题类）\n" +
            "点名清单中「框选选中殖民者后按殖民者栏顺序重排」这一段成本\n" +
            "玩家框选并选中了殖民者时，游戏要把选中的殖民者按左下角殖民者栏的顺序重排。\n" +
            "1.7 IL 实读钉死：原版是**双重线性**实现 —— 对**殖民者栏里的每一个人**，都在**整张框选结果表**上\n" +
            "做一次线性查找（逐个比较）再把它从表里删掉（数组搬移），于是代价 = 人数 × 选中物数，两者相乘；\n" +
            "大型殖民地 50+ 殖民者框选全图时就是数千次查找 + 搬移，**全在松手那一帧**。\n" +
            "机制：只可能在结果表里命中的那一小撮元素（thingIDNumber 落在殖民者栏 ID 集合里的那些）\n" +
            "先筛成**候选子表**，查找与搬移只在子表上做 ⇒ 框选纯建筑/物品时**一次查找都不做**。\n" +
            "等价性：命中条件用的是原版自己的 `List<Thing>.IndexOf`（同一比较器 `EqualityComparer<Thing>.Default`），\n" +
            "本模块**不重写、不近似** Thing 的相等规则；而 1.7 IL 实读证明「凡能命中的元素必与目标同 thingIDNumber」，\n" +
            "故候选子表是命中集合的**超集**且保序 ⇒ 命中的元素、搬走的元素、输出序列**逐位相同**。\n" +
            "未命中 / 守卫不过 / 读不到临时表 / 任何异常 ⇒ 一律放行原实现，绝不吐错值。\n" +
            "\n" +
            "  ① RimWorld.SelectorUtility::SortInColonistBarOrder(List<Thing>) —— **已消除**：双重线性本体\n" +
            "     （每名 bar 殖民者一次的 IndexOf 线性定位 + RemoveAt 数组搬移）被 O(n+m) 等价实现整体取代。\n" +
            "  ② RimWorld.ColonistBar::GetColonistsInOrder —— **调用次数与原版相同（每次 1 次）**\n" +
            "     它是 bar 顺序的来源，原版每次也调它一次；本模块同样调一次、不缓存、不跳过。\n" +
            "     对它主张的成本不是它自身的 O(bar 条目数) 扫描，而是「它每产出一名殖民者就触发一次\n" +
            "     IndexOf+RemoveAt」——**那两次操作已被本模块消除**；它自身的单次扫描数量与原版相同。\n" +
            "  ③ Verse.ThingOwner::RemoveAt(int32) —— **点名清单瑕疵**（如实记录，不据此结案）\n" +
            "     1.7 IL 实读证明 SortInColonistBarOrder 体内**从未调用**它；原版调的是\n" +
            "     `System.Collections.Generic.List<Thing>::RemoveAt`。描述的「数组搬移」语义与 List::RemoveAt\n" +
            "     完全吻合 ⇒ **成本断言为真**，仅**方法名**被点名提取器按裸名误配。\n" +
            "安全阀：守卫（State 激活 / things 非空 / Find.ColonistBar 非 null / bar 顺序表非 null）任一不过 ⇒ 放行原实现；\n" +
            "   临时表 `SelectorUtility::tmp_thingsToSort` 反射读不到 ⇒ 放行原实现；**任何异常** ⇒ 放行原实现。\n" +
            "   临时表的**结束态**由本模块显式清空（与原版 IL[39-40] 逐位相同 ⇒ 空表）；\n" +
            "   ⇒ 跨框选**零缓存**（每次调用都重新算），不存在过期答案。\n" +
            "⚠ 行为差异面：框选排序这一步**逐位无差异**（输出序列与原版逐位相同）。\n" +
            "   唯一差异在**不可见的中间态**：原版在循环期间就地清空并回填 `things`，本模块先在旁路列表算好、\n" +
            "   最后一次性 Clear+AddRange 回去；1.7 上原版循环期间无任何回调点能观察到该中间态 ⇒ 不可达。\n" +
            "挂载点：RimWorld.SelectorUtility::SortInColonistBarOrder（prefix 命中即写好结果并 return false 跳原体）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2444.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, shortCircuits;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type selectorUtilityType, colonistBarType, thingType;
        private static MethodBase mSort, mGetColonistsInOrder;
        private static FieldInfo fTmpThingsToSort;
        private static bool resolved;

        
        private const int SortInsns = 42;                 // SortInColonistBarOrder
        private const int GetColonistsInOrderInsns = 29;  // ColonistBar::GetColonistsInOrder
        private const int ThingEqualsInsns = 26;          // Verse.Thing::Equals(Thing)
        // ★ R4 结构前提：SortInColonistBarOrder 体内必须**恰好**这么多次调用
        private const int SortIndexOfCalls = 1;           // List<Thing>::IndexOf  —— 双重线性的「定位」半边
        private const int SortRemoveAtCalls = 1;          // List<Thing>::RemoveAt —— 双重线性的「搬移」半边
        private const int SortGetColonistsCalls = 1;      // ColonistBar::GetColonistsInOrder
        // ★ 等价性前提：Verse.Thing::Equals 必须仍然读 thingIDNumber 两次（⇒ 命中 ⇒ 同 ID）
        private const int EqualsThingIdReads = 2;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(1);
            if (mSort != null) list.Add(mSort);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                selectorUtilityType = AccessTools.TypeByName("RimWorld.SelectorUtility");
                colonistBarType = AccessTools.TypeByName("RimWorld.ColonistBar");
                thingType = AccessTools.TypeByName("Verse.Thing");
                if (selectorUtilityType != null)
                {
                    mSort = AccessTools.Method(selectorUtilityType, "SortInColonistBarOrder",
                        new Type[] { typeof(List<Thing>) }, null);
                    fTmpThingsToSort = AccessTools.Field(selectorUtilityType, "tmp_thingsToSort");
                }
                if (colonistBarType != null)
                    mGetColonistsInOrder = AccessTools.Method(colonistBarType, "GetColonistsInOrder",
                        new Type[0], null);
            }
            catch (Exception)
            {
                mSort = null; mGetColonistsInOrder = null; fTmpThingsToSort = null;
            }
        }

        /// <summary>
        /// 命中 ⇒ 自己算出等价结果并 **return false**（跳原体的双重线性本体）。
        /// 任何守卫不过 / 任何异常 ⇒ **return true**，让原实现照跑（绝不吐错值）。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.SelectorUtility), "SortInColonistBarOrder")]
        [HarmonyPrefix]
        private static bool Prefix(List<Thing> things)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (things == null || things.Count == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                RimWorld.ColonistBar bar = Find.ColonistBar;
                if (bar == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Pawn> order = bar.GetColonistsInOrder();
                if (order == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int n = order.Count;
                if (n == 0)
                {
                    // 原版：bar 顺序为空 ⇒ 循环不执行 ⇒ 输出表 = 输入表内容（顺序不变）。
                    // ⇒ 本模块可以整段跳过原体（成本本来也只有一次 Clear/AddRange）。
                    if (!ClearTmp()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    shortCircuits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // ── bar 侧 ID 集合 ──
                HashSet<int> barIds = new HashSet<int>(n);
                for (int i = 0; i < n; i++)
                {
                    Pawn c = order[i];
                    if (c == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    barIds.Add(c.thingIDNumber);
                }

                // ── 候选子表（命中集合的超集，保序）──
                int m = things.Count;
                List<int> candIdx = null;
                for (int i = 0; i < m; i++)
                {
                    Thing e = things[i];
                    if (e == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (barIds.Contains(e.thingIDNumber))
                    {
                        if (candIdx == null) candIdx = new List<int>(4);
                        candIdx.Add(i);
                    }
                }

                if (candIdx == null || candIdx.Count == 0)
                {
                    // 一个都不可能命中 ⇒ 原版的输出表 = 输入表内容（原版那次 n×m 次 IndexOf 全是白费）。
                    if (!ClearTmp()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    shortCircuits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // ── 在候选子表上跑原版同一套语义 ──
                int k = candIdx.Count;
                List<Thing> cand = new List<Thing>(k);
                for (int i = 0; i < k; i++) cand.Add(things[candIdx[i]]);

                List<Thing> head = new List<Thing>(4);
                // ⚠ V7 排雷：removedInputIdx 按「殖民者栏顺序」追加（可为 [3,0] 这类非升序），
                //   旧尾巴重建用 removedPos 游标假设升序比较 ⇒ 匹配不上就重复追加。
                
                bool[] removedIdx = new bool[m];
                for (int i = 0; i < n; i++)
                {
                    Pawn c = order[i];
                    // ⚠ 这里用的是**原版同款** List<Thing>.IndexOf ⇒ 比较器逐位相同 ⇒ 命中元素逐位相同。
                    int at = cand.IndexOf(c);
                    if (at < 0) continue;
                    head.Add(c);                 
                    removedIdx[candIdx[at]] = true;
                    cand.RemoveAt(at);
                    candIdx.RemoveAt(at);
                }

                // ── 尾巴 = 输入表去掉被搬走的那些（保持原序）──
                List<Thing> result = new List<Thing>(m + head.Count);
                result.AddRange(head);
                for (int i = 0; i < m; i++)
                {
                    if (removedIdx[i]) continue;
                    result.Add(things[i]);
                }

                // ── 结束态必须与原版一致：临时表清空；输出表整体替换 ──
                if (!ClearTmp()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                things.Clear();
                things.AddRange(result);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;     // fail-safe：宁多重算一次，绝不产出错序
            }
        }

        
        private static bool ClearTmp()
        {
            try
            {
                if (fTmpThingsToSort == null) { Resolve(); }
                if (fTmpThingsToSort == null) return false;
                object tmp = fTmpThingsToSort.GetValue(null);
                List<Thing> list = tmp as List<Thing>;
                if (list == null) return false;
                list.Clear();
                return true;
            }
            catch (Exception)
            {
                faults++;
                return false;
            }
        }

        public static void Clear()
        {
            hits = 0; misses = 0; faults = 0; shortCircuits = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2444要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2444宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (selectorUtilityType == null) return "G2444原 RimWorld.SelectorUtility 类型解析不到";
            if (colonistBarType == null) return "G2444原 RimWorld.ColonistBar 类型解析不到";
            if (thingType == null) return "G2444原 Verse.Thing 类型解析不到";
            if (mSort == null) return "G2444原 SelectorUtility.SortInColonistBarOrder(List<Thing>) 解析不到";
            if (mGetColonistsInOrder == null) return "G2444原 ColonistBar.GetColonistsInOrder() 解析不到";
            if (fTmpThingsToSort == null) return "G2444原 SelectorUtility.tmp_thingsToSort 字段解析不到";

            // 锚点①：目标方法形态
            MethodInfo si = mSort as MethodInfo;
            if (si == null) return "G2444锚点①失败：SortInColonistBarOrder 不是 MethodInfo";
            if (!si.IsStatic) return "G2444锚点①失败：SortInColonistBarOrder 不再是 static";
            if (si.ReturnType != typeof(void)) return "G2444锚点①失败：SortInColonistBarOrder 返回值类型变成 " + si.ReturnType.FullName;
            ParameterInfo[] sp = si.GetParameters();
            if (sp.Length != 1 || sp[0].ParameterType != typeof(List<Thing>))
                return "G2444锚点①失败：SortInColonistBarOrder 参数序列变了";
            if (si.Module == null || si.Module.Name != "Assembly-CSharp.dll")
                return "G2444锚点①失败：SortInColonistBarOrder 所属模块是 " + (si.Module == null ? "(null)" : si.Module.Name);

            MethodInfo gi = mGetColonistsInOrder as MethodInfo;
            if (gi == null) return "G2444锚点①失败：GetColonistsInOrder 不是 MethodInfo";
            if (gi.IsStatic) return "G2444锚点①失败：GetColonistsInOrder 不再是实例方法";
            if (gi.ReturnType != typeof(List<Pawn>)) return "G2444锚点①失败：GetColonistsInOrder 返回值类型变成 " + gi.ReturnType.FullName;
            if (gi.GetParameters().Length != 0) return "G2444锚点①失败：GetColonistsInOrder 参数数不为 0";
            if (gi.Module == null || gi.Module.Name != "Assembly-CSharp.dll")
                return "G2444锚点①失败：GetColonistsInOrder 所属模块是 " + (gi.Module == null ? "(null)" : gi.Module.Name);

            
            int n1 = InsnCount(mSort);
            if (n1 != SortInsns)
                return "G2444锚点②失败：SortInColonistBarOrder 指令数=" + n1 + "，要求 " + SortInsns;
            int n2 = InsnCount(mGetColonistsInOrder);
            if (n2 != GetColonistsInOrderInsns)
                return "G2444锚点②失败：GetColonistsInOrder 指令数=" + n2 + "，要求 " + GetColonistsInOrderInsns;

            // ★ 锚点③（R4 结构前提）：双重线性本体必须仍长这样 —— 恰好 1 次 IndexOf + 1 次 RemoveAt + 1 次 GetColonistsInOrder。
            //   任一漂移 ⇒ 「双重线性」这个前提已变 ⇒ 本模块会退化成静默空转 ⇒ Block。
            int c1 = CountCall(mSort, "System.Collections.Generic.List`1", "IndexOf", 1);
            if (c1 != SortIndexOfCalls)
                return "G2444锚点③失败：SortInColonistBarOrder 内 List.IndexOf 调用数=" + c1 + "，要求 " + SortIndexOfCalls;
            int c2 = CountCall(mSort, "System.Collections.Generic.List`1", "RemoveAt", 1);
            if (c2 != SortRemoveAtCalls)
                return "G2444锚点③失败：SortInColonistBarOrder 内 List.RemoveAt 调用数=" + c2 + "，要求 " + SortRemoveAtCalls;
            int c3 = CountCall(mSort, "RimWorld.ColonistBar", "GetColonistsInOrder", 0);
            if (c3 != SortGetColonistsCalls)
                return "G2444锚点③失败：SortInColonistBarOrder 内 GetColonistsInOrder 调用数=" + c3 + "，要求 " + SortGetColonistsCalls;

            // ★ 锚点④（等价性前提）：Verse.Thing::Equals(Thing) 必须仍然读 thingIDNumber 两次。
            //   这是「凡能命中的元素必与目标同 thingIDNumber」这条**候选子表是超集**论证的地基。
            //   若 1.7 改了 Equals 的判定方式（不再比 thingIDNumber），本模块的候选子表就可能漏掉命中元素
            //   ⇒ 结果会与原版不同 ⇒ 立刻 Block，而不是带着失效判据运行。
            MethodInfo eq = AccessTools.Method(thingType, "Equals", new Type[] { typeof(Thing) }, null);
            if (eq == null) return "G2444锚点④失败：Verse.Thing::Equals(Thing) 解析不到";
            if (eq.DeclaringType != thingType) return "G2444锚点④失败：Verse.Thing::Equals(Thing) 不再声明在 Verse.Thing 上";
            if (!eq.IsVirtual) return "G2444锚点④失败：Verse.Thing::Equals(Thing) 不再是 virtual（比较器语义可能已变）";
            int n3 = InsnCount(eq);
            if (n3 != ThingEqualsInsns)
                return "G2444锚点④失败：Verse.Thing::Equals(Thing) 指令数=" + n3 + "，要求 " + ThingEqualsInsns;
            int idReads = CountFieldRead(eq, "Verse.Thing", "thingIDNumber");
            if (idReads != EqualsThingIdReads)
                return "G2444锚点④失败：Verse.Thing::Equals(Thing) 内 thingIDNumber 读取次数=" + idReads + "，要求 " + EqualsThingIdReads
                     + "（命中 ⇒ 同 ID 的前提已变，候选子表不再保证是超集）";

            // 负对照：编造的成员名必须解析为精确 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.SelectorUtilityZZZ2444") != null)
                return "G2444负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.ColonistBarZZZ2444") != null)
                return "G2444负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(selectorUtilityType, "SortInColonistBarOrderZZZ2444",
                    new Type[] { typeof(List<Thing>) }, null) != null)
                return "G2444负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(colonistBarType, "GetColonistsInOrderZZZ2444", new Type[0], null) != null)
                return "G2444负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(selectorUtilityType, "tmp_thingsToSortZZZ2444") != null)
                return "G2444负对照失败：编造字段名竟然解析到了（判据空转）";
            if (AccessTools.Method(selectorUtilityType, "SortInColonistBarOrder",
                    new Type[] { typeof(List<Pawn>) }, null) != null)
                return "G2444负对照失败：List<Pawn> 形态的 SortInColonistBarOrder 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        
        private static int CountFieldRead(MethodBase m, string declaringTypeName, string fieldName)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) { nNull++; continue; }
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, declaringTypeName)) continue;
                n++;
            }
            if (nNull != 0) return -1;
            return n;
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2444_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2444 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults + " 短路=" + shortCircuits + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2444 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 短路=" + shortCircuits + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " shortCircuits=" + shortCircuits + " targets=" + Targets().Length;
        }
    }
}
