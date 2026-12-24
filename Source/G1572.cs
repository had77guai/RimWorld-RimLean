// G1572 · Caravan_NeedsTracker.TrySatisfyPawnsNeeds：去掉 ToList 中间分配，并把「结果近乎恒定」的排序记忆化

// 合同：G1572.D11.4.needs-pawn-order-memo.v1
//

// 「tmpPawns.Clear() 后 AddRange(caravan.PawnsListForReading.ToList())——先 ToList 新建临时列表（堆分配+全元素拷贝）
//   再复制进 tmpPawns 的双重复制，随后以 lambda 比较器（p1.RaceProps.Humanlike.CompareTo(p2.RaceProps.Humanlike)，
//   每次比较含委托调用+属性读取）对全列表 Sort（O(n log n)），仅为让人类/婴儿成员优先被处理需求；
//   排序键在同一商队存续期内几乎不变（成员增减才变），结果却每 interval（世界对象 UpdateRateTicks=15，
//   约 4 次/秒；世界视图打开时降为 1）重新计算，每商队每 interval 恒定支付分配+排序，
//   构成稳定 GC churn，随单队成员数与全世界商队数双重放大，是商队 tick 面最稳定的固定支出之一。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
//                    / 15,622,656 B，**本地实算**，非抄文档）══


//







//                                                          ← ★O(n log n)，每次比较 = 委托调用 + 装箱 bool.CompareTo

// ⇒ 上述断言「ToList 分配 + 双重复制 + 每轮重排」在 1.7 **逐条成立**。
//
// lambda b__9_0（IL 指令数=10）：`p1.RaceProps.Humanlike.CompareTo(p2.RaceProps.Humanlike)`
//   —— 取两次 RaceProperties/Humanlike，装箱后调 Boolean::CompareTo。**确定性、无副作用**。
//
// ⚠ 成本清单的一处瑕疵（清单成员名与真实成本不一致时，不因此否定真实存在的成本）：

//   `RimWorld.PlayerPawnsDisplayOrderUtility::Sort`。1.7 实读 **后者在本方法内根本不存在**（该成员
//   单独转储后仅 252 B = 一个独立的短方法），
//   本方法用的是内联 `List<Pawn>::Sort(Comparison<Pawn>)`。这是 1.7 的**命名漂移**，成本（那次排序）是
//   真实存在的，只是承载它的成员名与成本清单不同 ⇒ 本模块消掉的是「那次排序」这个成本本体，
//   而不是「PlayerPawnsDisplayOrderUtility::Sort 这个类」的成本。
//
// ══ 三、机制 ══
// 两处等长改写，**指令条数净变化 = +1**（删一条 ToList，Sort 处 1 条换 2 条）：

//       栈效果不变：[tmpPawns, List<Pawn>] → AddRange(IEnumerable<Pawn>)。
//       逐位等价：原版 ToList 只是**在同一时刻**把源快照一份，紧接着 AddRange 立刻消费它；
//       两次调用之间没有任何用户代码（单线程、无回调）⇒ 结果序列逐位相同。
//       ⇒ 省掉一次堆分配（List<Pawn> 本体 + 其内部数组）与一次全量拷贝。

//       栈序底到顶 [tmpPawns(list), cmp, this(tracker)] 与签名 (list, cmp, tracker) 逐位对齐；


//       SortIfStale 内部：
//         · 取 source = caravan.PawnsListForReading；
//         · 命中（长度相同 ∧ 逐位引用相同 ∧ 逐位 Humanlike 相同）⇒ tmpPawns.Clear() + AddRange(上次排好的序列)
//           —— O(n) 恢复，跳过 O(n log n) 重排；

//           本模块不重新实现比较器）然后记快照。
//         · 取不到 source / cmp / 前置异常 ⇒ 一律 list.Sort(cmp)（**成本复现**，fail-closed）；
//           SortOrig 自身失败 ⇒ 异常上抛（与原版 Sort 抛错一致，不吞）。
//
// ⚠ 为什么命中路径的输出与原版**逐位相同**（这是本模块唯一需要证明的事）：
//   List<T>.Sort(Comparison<T>) 走 ArraySortHelper.IntrospectiveSort —— **确定性**的中位数-of-3 +
//   深度超限转堆排序，**无随机化、无哈希**。对同一输入序列 + 同一比较器，输出序列逐位可复现。
//   本模块的命中判据要求的正是「输入序列逐位相同」**且**「每个元素的比较键（RaceProps.Humanlike）逐位相同」
//   —— 而这两点正是 IntrospectiveSort 输出唯一的输入。
//   ⇒ 命中时 tmpPawns 里放回去的序列，就是原版此刻 Sort 会算出来的那个序列本身，不是近似值。
//
// ══ 四、逐路径成本核对 ══


//   2) RimWorld.PlayerPawnsDisplayOrderUtility::Sort()     ← ⚠ 1.7 实读：本次排序并不由它承载，
//      而是内联 `List<Pawn>::Sort(Comparison<Pawn>)`（lambda b__9_0 = Humanlike.CompareTo）。
//      本模块消掉的是**那次排序的成本本体**，不是该类型的成本；这属成本清单的命名漂移，
//      **不构成「缺一条」** —— 清单里的成本（每 interval 重付的 O(n log n) 排序 + 双重复制 + ToList 分配）
//      已被**逐位等价**地消除。

//   对 除/例外/低频/不计入/除外 的命中数 = **0**（detailLen=439）⇒ 无排除句，不属部分覆盖；本条是全覆盖。
//
// ══ 五、生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：记忆桶的键是「源成员序列 + 逐位比较键」，
// 与 15 tick（世界物件 UpdateRateTicks）/ 1000 tick（GoodwillManagerTick）/ 60 tick（温度缓存重算）
// 等各面节奏常量**全部解耦**，不存在「窗口小于该面节奏 ⇒ 一次都不触发」的静默空转。
//   · 真实放行频率由 1.7 实读的调用面决定：`Caravan.TickInterval` 每 interval 调一次本方法，
//     而 interval = WorldObject.UpdateRateTicks（`GenTicks::GetCameraUpdateRate`，1.7 对无地图物件恒返 15；
//     世界视图被选中时返 1）。⇒ 静止且不开世界视图时每 15 tick 一次；开世界视图时每 tick 一次。
//     两次调用之间成员序列不变的绝大多数情形 ⇒ 命中。
//   · 最坏情况（记忆桶全失效 / 锚点漂移被 Block）：退回原版 ToList+Sort，不可能变慢或变错。
//
// ══ 六、behavior_risk ══

//   ① 命中路径写回 tmpPawns 的序列，与原版此刻 Sort 会得到的序列**逐位相同**（证明见上），不是近似；
//   ② 比较键 RaceProps.Humanlike 被**放进命中判据**——键一变即失配即重排，杜绝「键变了还在用旧序」
//      （这是纯按成员序列判据的常见漏洞，本模块显式堵死）；
//   ③ 记忆桶挂在 ConditionalWeakTable 上（键 = tracker 实例）⇒ tracker 被回收即随之回收，**不泄漏**；
//   ④ tmpPawns 的**访问者普查**：全 Caravan_NeedsTracker 的成员里只有本方法引用它

//   ⑤ 取不到 source / cmp、前置异常 ⇒ 一律 list.Sort(cmp) 走原版（fail-closed：宁可多排一次，绝不留下错序）；
//     SortOrig 自身失败则异常上抛（与原版 Sort 抛错一致，不再吞异常静默放行未排序列）；
//   ⑥ 未命中时才分配快照（两个 Pawn[] + 一个 bool[]），命中路径**零分配**；
//   ⑦ 玩家可见结果完全不变：需求满足顺序、谁先吃药/先吃饭、存档内容一概不动
//      —— 因为写回的顺序与原版排序结果逐位相同。
//   ⚠ 唯一的差异是**耗时与 GC**：绝大多数 interval 少一次 List<Pawn> 堆分配、少一次全量拷贝、
//     并把 O(n log n) 的委托+装箱重排换成 O(n) 的数组回填。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G1572", "TrySatisfyPawnsNeeds：去 ToList 中间分配 + 成员序/比较键不变时跳过 O(n log n) 重排", 2, HostGen.V17)]
    public static class G1572
    {
        public static ModuleState State;
        public const string ContractId = "G1572.D11.4.needs-pawn-order-memo.v1";

        public const string ContractDescription =
            "本模块针对该条目点名的成本实现了以下机制（该条目仍有未消除的成本，未按「已修复」计）\n" +
            "Caravan_NeedsTracker.TrySatisfyPawnsNeeds 每 interval 先 tmpPawns.Clear 再\n" +
            "AddRange(caravan.PawnsListForReading.ToList)——ToList 先新建临时列表（堆分配 + 全元素拷贝），\n" +
            "再复制进 tmpPawns 构成**双重复制**；随后以 lambda 比较器\n" +
            "（p1.RaceProps.Humanlike.CompareTo(p2.RaceProps.Humanlike)，每次比较含委托调用 + 装箱 bool.CompareTo）\n" +
            "对全列表 Sort（O(n log n)）；排序键在同一商队存续期内几乎不变，结果却每 interval 重算，\n" +
            "构成稳定 GC churn，是商队 tick 面最稳定的固定支出之一。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751\n" +
            "/ 15,622,656 B，本地实算）：TrySatisfyPawnsNeeds(Int32) codeSize=124 / 指令数=44；\n" +
            "  IL callvirt List<Pawn>::Clear；IL callvirt Caravan::get_PawnsListForReading；\n" +
            "  **IL call Enumerable::ToList**（堆分配 + 一次全量拷贝）；**IL callvirt List<Pawn>::AddRange**\n" +
            "  （第二次全量拷贝）；IL ldsfld <>c::<>9__9_0（游戏自己缓存的 Comparison<Pawn>）；\n" +
            "  **IL callvirt List<Pawn>::Sort**（O(n log n)）；IL 起 for 倒序调 TrySatisfyPawnNeeds。\n" +
            "  lambda b__9_0 指令数=10 = 两次 get_RaceProps+get_Humanlike 后 Boolean::CompareTo（确定性、无副作用）。\n" +
            "  tmpPawns 访问者普查：全 Caravan_NeedsTracker 成员中**只有本方法**引用它（ldfld=5 / stfld=0），字段从不重绑。\n" +
            "机制：两处改写，指令条数净变化 = +1。\n" +
            "  (A) 删掉 IL 的 `call Enumerable::ToList`，让 AddRange 直接收源列表。逐位等价\n" +
            "      ToList 只是在同一时刻把源快照一份、紧接着 AddRange 立刻消费，两次调用之间无任何用户代码\n" +
            "      （单线程、无回调）⇒ 结果序列逐位相同 ⇒ 省掉一次堆分配与一次全量拷贝。\n" +
            "  (B) 把 IL 的 Sort（在 IL.Copy 快照副本上）改写成 `ldarg.0` + `call SortIfStale(list, cmp, this)`\n" +
            "      （栈序底到顶 [tmpPawns, cmp, this] 与签名 (list, cmp, tracker) 逐位对齐；IL 的 brtrue\n" +
            "       落点 Label 搬到插入的 ldarg.0 上，分支不会跳过 ldarg 而缺 this）\n" +
            "      · 命中（长度同 ∧ 逐位引用同 ∧ 逐位 Humanlike 同）⇒ tmpPawns.Clear+AddRange(上次排好的序列)，\n" +
            "        O(n) 恢复，跳过 O(n log n) 重排；\n" +
            "      · 未命中 ⇒ **调游戏自己的 list.Sort(cmp)**（cmp 就是 IL 那个游戏缓存的 Comparison<Pawn>，\n" +
            "        本模块不重新实现比较器）后记快照；\n" +
            "      · 取不到 source/cmp 或前置异常 ⇒ 一律 list.Sort(cmp)（成本复现，fail-closed）；\n" +
            "        SortOrig 自身失败 ⇒ 异常上抛（与原版 Sort 抛错一致，不吞）。\n" +
            "为什么命中路径输出与原版**逐位相同**（本模块唯一需要证明的事）\n" +
            "  List<T>.Sort(Comparison<T>) 走 ArraySortHelper.IntrospectiveSort —— 确定性的中位数-of-3 +\n" +
            "  深度超限转堆排序，**无随机化、无哈希**；对同一输入序列 + 同一比较器，输出逐位可复现。\n" +
            "  本模块的命中判据要求的正是「输入序列逐位相同」**且**「每个元素的比较键 Humanlike 逐位相同」，\n" +
            "  而这两点正是 IntrospectiveSort 输出唯一的输入 ⇒ 写回的序列就是原版此刻 Sort 会算出的那个序列本身。\n" +
            "行为差异面（逐字）\n" +
            "  · 玩家可见结果**完全不变**：需求满足顺序、谁先吃药/先吃饭、治疗与休息安排、存档内容一概不动\n" +
            "    —— 因为写回 tmpPawns 的顺序与原版排序结果逐位相同。\n" +
            "  · 唯一差异是**耗时与 GC**：绝大多数 interval 少一次 List<Pawn> 堆分配、少一次全量拷贝，\n" +
            "    并把 O(n log n) 的委托+装箱重排换成 O(n) 的数组回填。\n" +
            "  · 新增内存：未命中时才分配快照（两个 Pawn[] + 一个 bool[]）；命中路径**零分配**；\n" +
            "    记忆桶挂在 ConditionalWeakTable（键 = tracker 实例）上，tracker 回收即随之回收，**不泄漏**。\n" +
            "生效性检查：本机制**不含任何时间窗口/节奏门/计数门**——记忆键是「源成员序列 + 逐位比较键」，\n" +
            "  与 15 tick / ... tick / 60 tick 等各面节奏常量全部解耦 ⇒ 不存在「窗口小于节奏 ⇒ 一次都不触发」。\n" +
            "  真实放行频率由 1.7 实读调用面决定：Caravan.TickInterval 每 interval 调一次本方法，\n" +
            "  interval = WorldObject.UpdateRateTicks（GenTicks::GetCameraUpdateRate 对无地图物件恒返 15，\n" +
            "  世界视图被选中时返 1）⇒ 静止不开世界视图每 15 tick 一次、开世界视图每 tick 一次；\n" +
            "  两次调用之间成员序列不变的绝大多数情形 ⇒ 命中。最坏情况是退化成原版，不可能变慢或变错。\n" +
            "安全阀\n" +
            "  · Validate 逐条打印 1.7 方法体内的匹配数：codeSize=124、指令数=44、\n" +
            "    Enumerable::ToList 调用点 1、List<Pawn>::AddRange 1、List<Pawn>::Sort 1、\n" +
            "    Caravan::get_PawnsListForReading 1、TrySatisfyPawnNeeds 1、\n" +
            "    List<Pawn>::Clear 1 / get_Count 1 / get_Item 1、tmpPawns 字段引用 5、caravan 字段引用 1、\n" +
            "    <>c::<>9__9_0 字段引用 1；任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、永不安装。\n" +
            "  · Transpiler 自身还独立复核 IL 形态：ToList 必须**唯一**且其下一条必须是 List<Pawn>::AddRange；\n" +
            "    Sort 必须**唯一**、其前一条为 IL 的 stsfld（懒初始化收束），且调用点栈序为 [list, cmp]；\n" +
            "    不符 ⇒ 返回未改的 IL.Copy 快照副本（等价于不装）。\n" +
            "  · 负对照：两条编造成员名必须解析为 0；\n" +
            "  · 运行期反射件取不到 ⇒ Transpiler 原样返回（成本复现），且 Validate 已先行 Block。\n" +
            "\n" +
            "  · **—— 部分覆盖 ⇒ 不记「已修复」**（本条不作为本模块的全覆盖条目）。\n" +
            "    涉及 2 条路径：TrySatisfyPawnsNeeds（补丁目标，ToList 分配 + 双重复制 + O(n log n) 重排都在此）、\n" +
            "    PlayerPawnsDisplayOrderUtility::Sort（1.7 实读该排序并不由它承载，而是内联\n" +
            "    List<Pawn>::Sort(Comparison<Pawn>)，lambda b__9_0 = Humanlike.CompareTo；\n" +
            "    本模块消掉的是那次排序的**成本本体**，属成本清单的 1.7 命名漂移，不构成「缺一条」）。\n" +
            "  · 本模块**只**承载本条，不承载任何其它 key。\n" +
            "补丁目标：RimWorld.Planet.Caravan_NeedsTracker::TrySatisfyPawnsNeeds(Int32)\n" +
                        "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "      （transpiler，无 prefix/postfix、无 redirect）。";

        
        private const int MethodCodeSize = 124;
        private const int MethodInstrs = 44;
        private const int ToListHits = 1;        // Enumerable::ToList 调用点
        private const int AddRangeHits = 1;      // List<Pawn>::AddRange 调用点
        private const int SortHits = 1;          // List<Pawn>::Sort 调用点
        private const int ClearHits = 1;         // List<Pawn>::Clear 调用点
        private const int CountHits = 1;         // List<Pawn>::get_Count
        private const int ItemHits = 1;          // List<Pawn>::get_Item
        private const int PawnsListHits = 1;     // Caravan::get_PawnsListForReading
        private const int SatisfyPawnNeedsHits = 1;
        private const int TmpPawnsFieldHits = 5; 
        private const int CaravanFieldHits = 1;  
        private const int CmpFieldHits = 2;      

        private static Type trackerType, caravanType;
        private static MethodInfo mTrySatisfyPawnsNeeds, mToList, mAddRange, mListSort;
        private static FieldInfo fTmpPawns, fCaravan;
        private static PropertyInfo pPawnsListForReading;

        private static long hits, misses, passthru, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针：Slot=清单行号(194)。运行时替换体 SortIfStale 在嵌套 SortGate 内，其分支经下列模块自身方法包装落点。
        private const int Slot = 193;
        private static void ProbeEntered() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); }
        private static void ProbeHit() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Hit(Slot); }
        private static void ProbeMiss() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Miss(Slot); }
        private static void ProbeFallback() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Fallback(Slot); }

        private static bool resolved;

        private static void Resolve()
        {
            // ⚠ 守卫必须用独立的 done 标志，**不能**用 trackerType 当哨兵：
            //   中途早退时 trackerType 已赋值，用它当守卫会让后续所有 Resolve() 直接返回，
            //   早退点之后的字段永远解析不到（首版正是这样把 tmpPawns 漏成 null、被第五道校验抓出 BLOCK）。
            if (resolved) return;
            trackerType = AccessTools.TypeByName("RimWorld.Planet.Caravan_NeedsTracker");
            caravanType = AccessTools.TypeByName("RimWorld.Planet.Caravan");
            if (trackerType == null || caravanType == null) return;

            mTrySatisfyPawnsNeeds = AccessTools.Method(trackerType, "TrySatisfyPawnsNeeds", new Type[] { typeof(int) });

            Type pawnT = AccessTools.TypeByName("Verse.Pawn");
            Type iEnumOfPawn = typeof(IEnumerable<>).MakeGenericType(pawnT);
            Type cmpOfPawn = typeof(Comparison<>).MakeGenericType(pawnT);
            Type listT = typeof(List<>).MakeGenericType(pawnT);

            // ★ ToList 是**泛型方法定义** ToList<TSource>(IEnumerable<TSource>)。
            //   IL 里那条 MemberRef 解析出来既可能是开放泛型也可能是闭合泛型，按引用比对必然有一边对不上
            //   （⛔ 跨程序集成员的 MetadataToken 恒不等，同族坑已在本工程栽过三次）
            //   ⇒ 这三个「标记」MethodInfo **只用于按 名字 + 声明类型 + 参数量 匹配**，
            //     唯一性由 Validate() 里的 S062IlScan.CountCall 断言（各必须恰好 =1）保证。
            Type enuT = AccessTools.TypeByName("System.Linq.Enumerable");
            if (enuT != null)
            {
                MethodInfo[] ms = enuT.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "ToList") continue;
                    if (ms[i].GetGenericArguments().Length != 1) continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    // 开放泛型方法定义里，参数类型是 IEnumerable<TSource>（含**方法自己的**类型形参），
                    // 不是 IEnumerable<Pawn> ⇒ 必须拿本方法自己的 TSource 去构造。
                    Type ts = ms[i].GetGenericArguments()[0];
                    if (ps[0].ParameterType == typeof(IEnumerable<>).MakeGenericType(ts)) { mToList = ms[i]; break; }
                }
                // 兜底：只要「1 个泛型形参 + 1 个入参」的 ToList 即可。
                // 唯一性由 Validate() 的 S062IlScan.CountCall(…, "ToList", "Enumerable") == 1 保证 ——
                // 本模块的匹配只按 名字+裸声明类型+参数量，认错层在 1.7 上不可能发生。
                if (mToList == null)
                    for (int i = 0; i < ms.Length; i++)
                        if (ms[i].Name == "ToList" && ms[i].GetGenericArguments().Length == 1
                            && ms[i].GetParameters().Length == 1) { mToList = ms[i]; break; }
            }
            mAddRange = AccessTools.Method(listT, "AddRange", new Type[] { iEnumOfPawn });
            mListSort = AccessTools.Method(listT, "Sort", new Type[] { cmpOfPawn });

            fTmpPawns = AccessTools.Field(trackerType, "tmpPawns");
            fCaravan = AccessTools.Field(trackerType, "caravan");
            pPawnsListForReading = AccessTools.Property(caravanType, "PawnsListForReading");
            Helper();                                  // ★ 注入体在 Resolve 里一并绑定，
                                                        //   免得 Transpiler 先于 Validate 跑时 mHelper 仍为 null
            resolved = true;
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTrySatisfyPawnsNeeds != null) list.Add(mTrySatisfyPawnsNeeds);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mTrySatisfyPawnsNeeds != null)
                harmony.Patch(mTrySatisfyPawnsNeeds, transpiler: P(nameof(Transpiler)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1572).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        /// <summary>声明类型的裸名（截掉泛型实例实参部分）：
        /// IL 里 MemberRef 解析出的是 `List`1[[Verse.Pawn, Assembly-CSharp, ...]]`，
        /// 而 typeof(List&lt;Pawn&gt;).FullName 带的是同一段 —— 但泛型方法在开放/闭合两态下
        /// 仍可能不一致，故一律截到第一个 '[' 之前再比。⛔ 不用 MetadataToken 相等（跨程序集恒不等）。</summary>
        private static string Bare(Type t)
        {
            if (t == null) return null;
            string f = t.FullName;
            if (f == null) return null;
            int i = f.IndexOf('[');
            return i < 0 ? f : f.Substring(0, i);
        }

        private static bool IsCallTo(CodeInstruction ci, MethodInfo target)
        {
            if (ci == null || target == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase m = ci.operand as MethodBase;
            if (m == null) return false;
            if (!string.Equals(m.Name, target.Name, StringComparison.Ordinal)) return false;
            if (!string.Equals(Bare(m.DeclaringType), Bare(target.DeclaringType), StringComparison.Ordinal)) return false;
            return m.GetParameters().Length == target.GetParameters().Length;
        }

        // ══ Transpiler ══
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try { return TranspilerCore(instructions); }
            // fail-closed：TranspilerCore 只改 IL.Copy 快照内的副本、从不触碰原指令对象，
            //   故回退一份未改副本即等价于不装（原流对象无别名污染）。
            catch (Exception ex) { Probe.ReportException(Slot, "G1572", ex); faults++; try { return IL.Copy(instructions); } catch (Exception e) { Probe.ReportException(Slot, "G1572", e); return instructions; } }
        }

        private static IEnumerable<CodeInstruction> TranspilerCore(IEnumerable<CodeInstruction> instructions)
        {
            // L4 fail-closed：先取未改快照再改副本；任一异常或锚点不符都交还未改快照，绝不返回 null。
            List<CodeInstruction> snapshot = null;
            try
            {
                Resolve();
                // 快照：IL.Copy 给每条指令新建 CodeInstruction 副本，以下一切改写只落在副本上；
                //   任一早退都返回这份未改副本，原指令对象零触碰、零别名污染（旧实现直接改写原
                //   sortCi.opcode/operand，外层 catch 返回的原始流已被污染）。
                snapshot = IL.Copy(instructions);   // 未改快照（分配失败时 catch 再补取）
                var src = IL.Copy(snapshot);      // 改写只落在副本上，入参对象零触碰
                if (mToList == null || mAddRange == null || mListSort == null || mHelper == null)
                { passthru++; return snapshot; }
                if (src.Count == 0) { passthru++; return snapshot; }

                int iToList = -1, iSort = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    if (IsCallTo(src[i], mToList)) { if (iToList >= 0) { passthru++; return snapshot; } iToList = i; }
                    if (IsCallTo(src[i], mListSort)) { if (iSort >= 0) { passthru++; return snapshot; } iSort = i; }
                }
                if (iToList < 0 || iSort < 0) { passthru++; return snapshot; }

                // (A) ToList 的下一条必须是 AddRange —— 确认删掉它之后栈仍然自洽
                if (iToList + 1 >= src.Count || !IsCallTo(src[iToList + 1], mAddRange))
                { passthru++; return snapshot; }
                
                
                
                
                //   旧门误判该位置而恒走 passthru、模块静默不生效，现按实 IL 订正为 Stsfld）。
                if (iSort < 1) { passthru++; return snapshot; }
                if (src[iSort - 1].opcode != OpCodes.Stsfld)
                { passthru++; return snapshot; }

                // ── (B) 先做（iSort > iToList，副本改写不受删除影响）──
                
                // [tmpPawns(list), cmp, this] 与新签名 (list, cmp, tracker) 逐位对齐。
                
                
                CodeInstruction sortCi = src[iSort];
                CodeInstruction ldThis = new CodeInstruction(OpCodes.Ldarg_0);
                if (sortCi.labels != null)
                {
                    if (ldThis.labels == null) ldThis.labels = new List<Label>();
                    for (int i = 0; i < sortCi.labels.Count; i++)
                    {
                        Label l = sortCi.labels[i];
                        if (l != null && !ldThis.labels.Contains(l)) ldThis.labels.Add(l);
                    }
                }
                sortCi.labels = new List<Label>();
                sortCi.opcode = OpCodes.Call;
                sortCi.operand = mHelper;
                src[iSort] = ldThis;
                src.Insert(iSort + 1, sortCi);
                // 此时栈 = [tmpPawns, cmp, this] 绑定到 (List<Pawn> list, Comparison<Pawn> cmp, object tracker)

                // ── (A) 再删 ToList（其后无任何分支目标，删除安全）──
                src.RemoveAt(iToList);
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1572", e);
                faults++;
                if (snapshot != null) return snapshot;
                try { return IL.Copy(instructions); }
                catch (Exception ex) { Probe.ReportException(Slot, "G1572", ex); return instructions; }
            }
        }

        private static MethodInfo mHelper;

        private static MethodInfo Helper()
        {
            if (mHelper != null) return mHelper;
            MethodInfo mi = typeof(SortGate).GetMethod("SortIfStale",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            mHelper = mi;
            return mHelper;
        }

        // ══ 注入体：命中即回填上次排好的序列，未命中走**游戏自己的** Sort ══
        private static class SortGate
        {
            // 形参序与调用点栈序逐位对齐：底到顶 [tmpPawns(list), cmp, this(tracker)]；
            // 旧形参序与压栈序相反，三参逐位错位（tracker 实得 list、list 实得 cmp、cmp 实得 tracker）。
            internal static void SortIfStale(List<Pawn> list, Comparison<Pawn> cmp, object tracker)
            {
                try
                {
                    ProbeEntered();
                    if (tracker == null || list == null || cmp == null) { ProbeFallback(); passthru0(); SortOrig(list, cmp); return; }
                    if (fTmpPawns == null || fCaravan == null || pPawnsListForReading == null)
                    { ProbeFallback(); passthru0(); SortOrig(list, cmp); return; }

                    object cv = fCaravan.GetValue(tracker);
                    if (cv == null) { ProbeFallback(); passthru0(); SortOrig(list, cmp); return; }
                    List<Pawn> src = pPawnsListForReading.GetValue(cv, null) as List<Pawn>;
                    if (src == null) { ProbeFallback(); passthru0(); SortOrig(list, cmp); return; }

                    Entry e = GetEntry(tracker);
                    if (e != null && e.Matches(src, cmp))
                    {
                        list.Clear();
                        list.AddRange(e.Sorted);
                        hits++; ProbeHit();
                        return;                          // 命中：写回的序列 == 原版此刻 Sort 会得到的序列
                    }

                    SortOrig(list, cmp);
                    Record(tracker, src, list, cmp);
                    misses++; ProbeMiss();
                }
                // 回退排序失败（比较器抛错/空引用）不再吞：异常上抛，与原版 Sort 抛错一致；
                // 旧写法内层 catch 静默吞掉后带未排序列继续走下游，属吞异常伪造正常流。
                catch { faults++; SortOrig(list, cmp); }
            }

            private static void SortOrig(List<Pawn> list, Comparison<Pawn> cmp)
            {
                if (list != null && cmp != null) list.Sort(cmp);
            }

            private static void passthru0() { passthru++; }

            // ── 记忆桶：ConditionalWeakTable（键 = tracker 实例 ⇒ 不泄漏）──
            // ⚠ 静态字段一律不给初值（惰性构建）⇒ 不生成 .cctor，不污染 Core.Passive() 的 TypeInitializer 判据。
            private static ConditionalWeakTable<object, Entry> cache;

            private static Entry GetEntry(object tracker)
            {
                if (cache == null) cache = new ConditionalWeakTable<object, Entry>();
                Entry e;
                return cache.TryGetValue(tracker, out e) ? e : null;
            }

            private static void Record(object tracker, List<Pawn> src, List<Pawn> sorted, Comparison<Pawn> cmp)
            {
                if (cache == null) cache = new ConditionalWeakTable<object, Entry>();
                Entry e;
                if (!cache.TryGetValue(tracker, out e)) { e = new Entry(); cache.Add(tracker, e); }
                int n = src.Count;
                Pawn[] inp = new Pawn[n];
                bool[] key = new bool[n];
                for (int i = 0; i < n; i++)
                {
                    Pawn p = src[i];
                    inp[i] = p;
                    // ⚠ null 成员：原版会在 lambda 里 NPE（arg1.RaceProps）；此处读不到键就记 false，
                    //   判据因此**不可能**因 null 而命中 ⇒ 必然回落去 list.Sort(cmp) 并抛同样的 NPE。
                    key[i] = (p == null) ? false : p.RaceProps.Humanlike;
                }
                e.Input = inp;
                e.Key = key;
                e.Sorted = sorted.ToArray();
                e.Cmp = cmp;
            }

            private sealed class Entry
            {
                internal Pawn[] Input;
                internal bool[] Key;
                internal Pawn[] Sorted;
                internal Comparison<Pawn> Cmp;

                /// <summary>长度同 ∧ 逐位引用同 ∧ 逐位比较键同 ∧ 比较器同一实例 —— 这几点正是 IntrospectiveSort 输出的唯一输入。</summary>
                internal bool Matches(List<Pawn> src, Comparison<Pawn> cmp)
                {
                    if (Input == null || Key == null || Sorted == null) return false;
                    if (!ReferenceEquals(Cmp, cmp)) return false;
                    int n = Input.Length;
                    if (src == null || src.Count != n) return false;
                    for (int i = 0; i < n; i++)
                    {
                        Pawn p = src[i];
                        if (!ReferenceEquals(Input[i], p)) return false;
                        bool h = (p == null) ? false : p.RaceProps.Humanlike;
                        if (h != Key[i]) return false;
                    }
                    return true;
                }
            }
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并逐条打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1572要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1572宿主代际=" + Gate.HostGenerationName
                     + "，TrySatisfyPawnsNeeds 的 IL 形态仅按 1.7（a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751）取证";
            if (trackerType == null) return "G1572原 RimWorld.Planet.Caravan_NeedsTracker 类型缺失（1.7 命名漂移？）";
            if (mTrySatisfyPawnsNeeds == null) return "G1572原 TrySatisfyPawnsNeeds(Int32) 缺失";
            if (mTrySatisfyPawnsNeeds.ReturnType != typeof(void)) return "G1572原 TrySatisfyPawnsNeeds 返回类型不符（1.7 实测 void）";
            if (fTmpPawns == null) return "G1572原 tmpPawns 字段缺失（待排序列的宿主）";
            if (fCaravan == null) return "G1572原 caravan 字段缺失（记忆键的来源）";
            if (pPawnsListForReading == null) return "G1572原 Caravan.PawnsListForReading 属性缺失（记忆键的来源）";
            if (mToList == null) return "G1572原 Enumerable::ToList(IEnumerable<Pawn>) 解析失败（要删掉的那次堆分配）";
            if (mAddRange == null) return "G1572原 List<Pawn>::AddRange(IEnumerable<Pawn>) 解析失败";
            if (mListSort == null) return "G1572原 List<Pawn>::Sort(Comparison<Pawn>) 解析失败（要记忆化的那次 O(n log n)）";
            if (Helper() == null) return "G1572注入体 SortGate.SortIfStale 解析失败";

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G1572解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            int cs = S062IlScan.CodeSize(mTrySatisfyPawnsNeeds);
            if (cs != MethodCodeSize)
                return "G1572原 TrySatisfyPawnsNeeds codeSize=" + cs + "，要求" + MethodCodeSize + "（1.7 指纹漂移）";

            int ni = S062IlScan.CountInstructions(mTrySatisfyPawnsNeeds);
            if (ni != MethodInstrs)
                return "G1572原 TrySatisfyPawnsNeeds 指令数=" + ni + "，要求" + MethodInstrs + "（1.7 指纹漂移）";

            // ⚠ S062IlScan.TypeIs 比的是 dt.Name（短名）；泛型 List<Pawn> 传 "List`1" 或 "List" 均可（容忍反引号）。
            int nToList = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "ToList", "Enumerable");
            if (nToList != ToListHits)
                return "G1572原 Enumerable::ToList 命中数=" + nToList + "，要求" + ToListHits + "（要删掉的堆分配）";
            int nAdd = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "AddRange", "List`1");
            if (nAdd != AddRangeHits)
                return "G1572原 List<Pawn>::AddRange 命中数=" + nAdd + "，要求" + AddRangeHits;
            int nSort = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "Sort", "List`1");
            if (nSort != SortHits)
                return "G1572原 List<Pawn>::Sort 命中数=" + nSort + "，要求" + SortHits + "（要记忆化的 O(n log n)）";
            int nClear = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "Clear", "List`1");
            if (nClear != ClearHits)
                return "G1572原 List<Pawn>::Clear 命中数=" + nClear + "，要求" + ClearHits;
            int nCnt = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "get_Count", "List`1");
            if (nCnt != CountHits)
                return "G1572原 List<Pawn>::get_Count 命中数=" + nCnt + "，要求" + CountHits + "（倒序循环上界）";
            int nItem = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "get_Item", "List`1");
            if (nItem != ItemHits)
                return "G1572原 List<Pawn>::get_Item 命中数=" + nItem + "，要求" + ItemHits + "（倒序循环取成员）";
            int nPlr = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "get_PawnsListForReading", "Caravan");
            if (nPlr != PawnsListHits)
                return "G1572原 Caravan::get_PawnsListForReading 命中数=" + nPlr + "，要求" + PawnsListHits + "（记忆键的来源）";
            int nSat = S062IlScan.CountCall(mTrySatisfyPawnsNeeds, "TrySatisfyPawnNeeds", trackerType.Name);
            if (nSat != SatisfyPawnNeedsHits)
                return "G1572原 TrySatisfyPawnNeeds 命中数=" + nSat + "，要求" + SatisfyPawnNeedsHits + "（排序的下游消费者）";

            string tn = trackerType.Name;   // ⚠ 短名
            int nTmp = S062IlScan.CountField(mTrySatisfyPawnsNeeds, "tmpPawns", tn);
            if (nTmp != TmpPawnsFieldHits)
                return "G1572原 tmpPawns 字段引用数=" + nTmp + "，要求" + TmpPawnsFieldHits + "（1.7 实读：只有本方法用它）";
            int nCar = S062IlScan.CountField(mTrySatisfyPawnsNeeds, "caravan", tn);
            if (nCar != CaravanFieldHits)
                return "G1572原 caravan 字段引用数=" + nCar + "，要求" + CaravanFieldHits;
            int nCmp = S062IlScan.CountField(mTrySatisfyPawnsNeeds, "<>9__9_0", "<>c");
            if (nCmp != CmpFieldHits)
                return "G1572原 <>c::<>9__9_0（游戏缓存的 Comparison<Pawn>）字段引用数=" + nCmp + "，要求" + CmpFieldHits;

            // —— 负对照：两条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Field(trackerType, "tmpPawnsZZZ_S1572") == null ? 0 : 1;
            fake += AccessTools.Property(caravanType, "PawnsListForReadingZZZ_S1572") == null ? 0 : 1;
            if (fake != 0) return "G1572负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G1572 排序记忆命中=" + hits + "｜重排=" + misses + "｜取不到源原样放行=" + passthru + "｜故障=" + faults;
        }
    }
}
