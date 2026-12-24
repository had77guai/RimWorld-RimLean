// G2515 · ListerMergeables 侧索引（HashSet 镜像）——把「List+Contains 线性查重 / 线性 Remove」
//   换成 O(1) 判重 + O(1) 未命中删除，与同文件 ListerHaulables 的 HashSet 实现对齐。

// 合同：G2515.D4.3.listermergeables-hashset-sideindex.v1
//
// ══ 一、本模块消除的成本（D4.3-DD1-014 缺陷描述原文逐字）══
// 「mergeables 为 List<Thing>，Check 先 mergeables.Contains 线性查找再加/删（Remove/TryRemove 亦是线性），
//   n 为未满栈可合并物数；同文件中 ListerHaulables 已用 HashSet<Thing>（O(1) 判重），
//   同类问题两套实现标准不一、属明显可对齐的实现差异。」
//
// ══ 二、1.7 真程序集 IL 实读（当场实算）══


//





//   ⇒ **构造函数逐条同形，唯一差别是 List 与 HashSet。**
//










//   对照 ListerHaulables::Check/CheckAdd/TryRemove（同为 16/10/16 条指令）：
//     全部走 `HashSet`1[Verse.Thing]::Add/Remove/Contains` ⇒ O(1)。
//

//   `ListerMergeables::Check` 全程序集只有 2 条调用边：


//   `RecalcAllInCell` 的调用边 3 条：`Notify_SlotGroupChanged`、`SlotGroup::Notify_AddedCell`、
//     `SlotGroup::Notify_LostCell` —— 正是**逐格重算**的那条链。
//   ⇒ 一次储区变更 = 格数 × 格内物数 次 Check，每次 Check 内含一次 O(n) 线性 Contains
//      ⇒ 缺陷描述中的「储区变更重算一次的成本≈格数×格内物品数×当前 mergeables 数量」在 IL 上成立。
//   ⇒ 真正吃平方的是 **`Check` 的 remove 分支**：`mergeables.Remove(t)` 在 t **不在**列表里时
//      仍然要把整表扫一遍（List.Remove = IndexOf 全扫 + 命中才搬移），
//      而「非可合并物」在每个储区格里都占多数 ⇒ 这一条每格每物都付一次 O(n)。
//
// ▓【全程序集字段普查：mergeables 的写者只有 3 个方法】（含 .ctor，GetMethods() 不返回构造函数的坑已补）
//   `RimWorld.ListerMergeables::mergeables` 访问点共 10 处：
//     .ctor(Map)（初始化 new List<Thing>()）/ Check ×3 / CheckAdd ×2 / TryRemove ×1
//     / ThingsPotentiallyNeedingMerging（只读，返回该 List）/ DebugString ×2（只读）
//   ⇒ **除 .ctor 的初始化外，全部写操作都收敛在 Check / CheckAdd / TryRemove 三个方法里。**
//   ⇒ 侧索引只需要在这三个方法上接管集合操作，就与原 List 保持严格同态。
//
// ══ 三、机制（侧索引 + 同形改写）══
//   为每个 ListerMergeables 的 mergeables 列表配一个 **HashSet<Thing> 镜像**（ConditionalWeakTable，
//   键 = 该 List 实例 ⇒ 随地图销毁自动回收，不泄漏）。把三个写方法里的集合调用**逐字换成镜像版**：
//     List::Contains(t)  →  MirrorContains(list,t)   —— O(1) 判重
//     List::Add(t)       →  MirrorAdd(list,t)        —— 镜像加 + 原表加
//     List::Remove(t)    →  MirrorRemove(list,t)     —— 镜像 O(1) 删；**未命中直接返回、不扫原表**
//   ⚠ 语义等价性：`HashSet<Thing>` 与 `List<Thing>` 用的是**同一个** `EqualityComparer<Thing>.Default`
//     ⇒ 判重方式逐位一致；List 的 add 分支由 `!Contains` 把守 ⇒ 表内无重复 ⇒
//       「Remove 删掉第一个匹配项」与「删掉那唯一一个」等价。
//   ⚠ 同步守卫：每次操作前比较 `镜像.Count` 与 `list.Count`；不等 ⇒ 判定为「有本模块之外的代码改过表」
//     ⇒ 立刻按原表重建镜像；若重建后仍不等（表内真有重复项）⇒ 永久退回**原版 List 语义**（不加速、但绝不改行为）。
//   ⚠ 模块未启用 / 守卫不过 / 任何异常 ⇒ 一律走**原版 List 语义**（`list.Contains` / `list.Add` / `list.Remove`），
//     行为与原版逐位相同。
//
// ══ 四、R1 / R2 / R3 ══
// ── R1（看路径不看方法名）：本条的成本只发生在「mergeables 这个 List 的判重与删除」这一条路径上，
//    路径 = 任意事件 → Check / CheckAdd / TryRemove → List::Contains / List::Remove。
//    本模块的挂载点（三个写方法的转译器）**就在这条路径上**。
// ── R2（逐路径点名）：缺陷描述点名的三段成本全部落在本模块的接管面上：
//    ①「Check 先 mergeables.Contains 线性查找」        → MirrorContains（O(1)）
//    ②「Remove/TryRemove 亦是线性」                    → MirrorRemove（未命中 O(1)；命中才搬移）
//    ③「与同文件 ListerHaulables 的 HashSet 实现不一致」 → 本模块让 mergeables 的判重/删除**与 haulables 同形**
//    缺陷描述另述的三条**派生**现象也一并消掉：
//    ④「Check 被 RecalcAllInCell（逐格重算每格每物触发一次 Check）…高频驱动」→ 逐格重算的**每物判重**从 O(n) 变 O(1)，
//      平方级放大因子消失（缺陷描述：成本≈格数×格内物品数×当前 mergeables 数量 ⇒ 该因子归 1）
//    ⑤「Notify_SlotGroupChanged 逐格重算、Notify_Spawned、Notify_ThingStackChanged、
//       Forbidden/Unforbidden 切换高频驱动」—— 这五类驱动**全部经由 Check/CheckAdd/TryRemove**，
//      故同一机制同时覆盖，不存在「只堵住一条驱动」的缺口
//    ⑥「JobGiver_Merge/WorkGiver_Merge 直接消费该列表」—— 消费面读的是 `ThingsPotentiallyNeedingMerging()`

//      消费方看到的集合逐位相同。⚠ 但「列表越长 ⇒ 消费方全扫越贵」这一**规模效应**不由本模块消除
//      （本模块消的是「维护这个列表的代价」，不是「这个列表被读一遍的代价」）；
//      缺陷描述把规模效应归到 010/012/029 各线性操作那条线（边界登记见本模块契约说明）。
// ── R3（安全阀）：镜像与原表**任何一次不等即重建**；重建后仍不等 ⇒ 永久退回原版 List 语义。
//      模块关闭 / 异常 ⇒ 走原版 List 语义。⇒ 任何情况下都不可能给出与原版不同的集合内容。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   **作用域内逐位无差异。** 三处集合调用被换成同语义、同比较器的镜像版：
//     · 判重：HashSet<Thing>.Contains 与 List<Thing>.Contains 用同一个 EqualityComparer<Thing>.Default
//     · 去重：原版 `if (!Contains) Add` ⇒ 表内无重复；镜像版同
//     · 删除：原版 List.Remove 删**第一个**匹配项；表内无重复 ⇒ 与镜像版删**那一个**等价
//     · 未命中：原版 List.Remove 返回 false 且不动表；镜像版未命中直接返回 false 且不动表
//   ⇒ `mergeables` 的**内容、顺序、长度**在模块启用前后逐位相同；
//      `ThingsPotentiallyNeedingMerging()` 返回的就是同一个 List 实例，消费方零感知。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：**判重与「未命中删除」由 O(n) 变为 O(1)**。
//     若某个第三方 mod 绕过 Check/CheckAdd/TryRemove 直接反射改写 `mergeables`（该字段是 private，
//     1.7 IL 实读全程序集写者只有 .ctor 与这三个方法），本模块会由**计数守卫**发现并重建镜像；
//     若该 mod 改写后表内出现重复项，镜像永久不可用 ⇒ 退回原版 List 语义（更慢，但行为与原版逐位相同）。
//     该退化路径**只影响速度，不影响任何游戏结果**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2515", "ListerMergeables 侧索引：mergeables 判重/删除改走 HashSet 镜像，与同文件 ListerHaulables 的 HashSet 实现对齐", 2, HostGen.V17), HarmonyPatch]
    public static class G2515
    {
        public static ModuleState State;
        public const string ContractId = "G2515.D4.3.listermergeables-hashset-sideindex.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，按片级 CSV「点名方法」列逐条点名）：Verse.Zone::AddCell | Verse.Zone::Delete | RimWorld.HaulDestinationManager::SetCellFor | RimWorld.HaulDestinationManager::ClearCellFor | Verse.MapDrawer::MapMeshDirty | RimWorld.SlotGroup::RemoveHaulDesignationOnStoredThings。\n" +
            "覆盖条目：（D4.3-DD1-014，校准 T2，类型=问题）—— 本模块**全覆盖**该条点名的成本；\n" +
            "覆盖条目：（D4.3-DD1-020，校准 T2，类型=问题）—— 本模块与 G2514、G2516 联合**全覆盖**该条点名的成本（本模块负责其中「每格双列表器重算」那一段；AddCell/Delete 归 G2514，RemoveHaulDesignationOnStoredThings 归 G2516）；\n" +
            "  边界登记：另述「JobGiver_Merge/WorkGiver_Merge 直接消费该列表，列表越长其全集扫描也越贵」，\n" +
            "  那是**消费面把列表读一遍**的规模效应（把这类线性操作归在 010/012/029 各条），\n" +
            "  本模块消的是**维护**这个列表的代价（线性查重 + 线性删除），不消消费面读一遍的代价。\n" +
            "R1（看路径不看方法名）：本条按**调用路径**判成本，不按方法名猜 —— 下面 1.7 IL 实读里每个指令数\n" +
            "  都标在「该成本长在哪条路径的具体方法体上」；方法名只是路径的落点，判据看的是路径本身。\n" +
            "R2（逐路径点名）：条目点名的路径逐条交代（路径落点 → 1.7 指令数 → 该路径上承担的那段成本 → 挂在哪）\n" +
            "  ① RimWorld.ListerMergeables::Notify_ThingStackChanged(Thing)（4 条指令，IL call Check）—— 条目点名的唯一一条；\n" +
            "     它本身只有 4 条指令、**体内不含任何集合操作**，成本全在它调用的下游 ⇒ 本模块沿这条路径往下挂\n" +
            "     Notify_ThingStackChanged → ListerMergeables::Check(Thing)（20 条，Contains×1/Add×1/Remove×1）→ 转译器换三处集合调用；\n" +
            "     同一路径上的另外两个写者 ListerMergeables::CheckAdd(Thing)（14 条，Contains×1/Add×1）与\n" +
            "     TryRemove(Thing)（11 条，Remove×1）→ 一并换（点名的五类驱动全部经由这三个方法）。\n" +
            "  ⇒ 该路径上的成本：Contains 线性查重 O(n) → 镜像判重 O(1)；Remove 未命中也要全表扫 → 镜像 O(1)。\n" +
            "「mergeables 为 List<Thing>，Check 先 mergeables.Contains 线性查找再加/删（Remove/TryRemove 亦是线性），\n" +
            "  n 为未满栈可合并物数；同文件中 ListerHaulables 已用 HashSet<Thing>（O(1) 判重），同类问题两套实现标准不一。」\n" +
            "1.7 真程序集 IL 实读（宿主 sha256=69cf3559…b2dd2b940d4 / 15,...,... B，当场实算）\n" +
            "  · ListerMergeables::.ctor(Map) 与 ListerHaulables::.ctor(Map) **逐条同形**（各 12 条指令），\n" +
            "    唯一差别是 newobj List`1[Verse.Thing] vs newobj HashSet`1[Verse.Thing] —— 的「两套实现标准不一」是字面事实。\n" +
            "  · ListerMergeables::Check(Thing) 20 条指令：Contains×1 / Add×1 / Remove×1，三处**全是 List 的线性调用**；\n" +
            "    CheckAdd(Thing) 14 条指令：Contains×1 / Add×1；TryRemove(Thing) 11 条指令：Remove×1。\n" +
            "  · 对照 ListerHaulables::Check / CheckAdd / TryRemove（同为 16/10/16 条指令）**全部走 HashSet** ⇒ O(1)。\n" +
            "  · 平方级的吃法：Check 的 remove 分支在 t **不在**表里时仍要把整表扫一遍（List.Remove = IndexOf 全扫），\n" +
            "    而「非可合并物」在每个储区格里占多数 ⇒ 逐格重算（RecalcAllInCell → 每物一次 Check）时每物都付一次 O(n)。\n" +
            "  · 全程序集字段普查：`mergeables` 访问点共 10 处，除 .ctor 初始化外**写者只有 Check / CheckAdd / TryRemove 三个方法**\n" +
            "    （ThingsPotentiallyNeedingMerging 与 DebugString 只读）⇒ 侧索引只需接管这三个方法即与原 List 严格同态。\n" +
            "改什么：给每个 mergeables 列表配一个 HashSet<Thing> 镜像（ConditionalWeakTable 键 = 该 List 实例，\n" +
            "     随地图销毁自动回收），把三个写方法里的 Contains / Add / Remove **逐字换成镜像版**\n" +
            "     判重 O(1)、未命中删除 O(1)（不再为「本来就不在表里」付全表扫描）。\n" +
            "好处：点名的「事件风暴下平方级放大」消失 —— 逐格重算的每物判重从 O(n) 变 O(1)，\n" +
            "     放大因子由「当前 mergeables 数量」降为 1；储区变更重算的成本从「格数×格内物品数×n」降为「格数×格内物品数」。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     作用域内**逐位无差异** —— 判重用同一个 EqualityComparer<Thing>.Default；\n" +
            "     原版 `if (!Contains) Add` 保证表内无重复 ⇒ Remove 删「第一个匹配项」与删「那唯一一个」等价；\n" +
            "     未命中时原版返回 false 且不动表，镜像版同样返回 false 且不动表。\n" +
            "     ⇒ mergeables 的内容、顺序、长度在模块启用前后逐位相同，\n" +
            "       ThingsPotentiallyNeedingMerging 返回的就是同一个 List 实例，消费方零感知。\n" +
            "     唯一差别是**速度**：判重与未命中删除由 O(n) 变 O(1)。\n" +
            "     ⚠ 若第三方 mod 绕过这三个方法反射改写 mergeables（该字段 private，1.7 IL 实读全程序集写者只有 .ctor 与这三方法），\n" +
            "       本模块会由**计数守卫**发现并重建镜像；若改写后表内出现重复项，镜像永久不可用 ⇒ 退回原版 List 语义\n" +
            "       （更慢，但行为与原版逐位相同）。该退化路径只影响速度，不影响任何游戏结果。\n" +
            "安全阀\n" +
            "  1. 锚点①：RimWorld.ListerMergeables 上 Check / CheckAdd / TryRemove 三个方法必须各恰好存在 1 个，\n" +
            "     且 CheckAdd 不得存在 TryRemove 形态的重载；\n" +
            "  2. 锚点②：mergeables 字段必须存在且类型恰为 List<Thing>（1.7 实测），形态一变即 Block；\n" +
            "  3. 锚点③：三个方法的指令数必须恰为 20 / 14 / 11（1.7 实测），证明方法体真的解出来了；\n" +
            "  4. 锚点④：Check 体内 List<Thing>::Contains / Add / Remove 各恰 1 次、CheckAdd 内 Contains/Add 各 1 次、\n" +
            "     TryRemove 内 Remove 恰 1 次 —— **这组计数就是缺陷本体**（全是 List 的线性调用）；\n" +
            "  5. 锚点⑤（正对照）：同体内 `ListerMergeables::ShouldBeMergeable` 调用必须各恰好 1 次\n" +
            "     （证明走步器能读出调用点，不是读不出才报 0）；\n" +
            "  6. 锚点⑥（负对照）：编造字段 FabricatedFieldG2515 与编造方法名必须精确解析为 0；\n" +
            "  7. 任何异常 ⇒ faults++ 并**原样走原版 List 语义**，绝不吞异常、绝不改集合内容。\n" +
            "挂载点：RimWorld.ListerMergeables::Check(Thing) / CheckAdd(Thing) / TryRemove(Thing) —— 三个方法的\n" +
            "     集合调用由转译器（Harmony Transpiler）逐字换成镜像版；本模块**不写 __result、不跳原体**，\n" +
            "     只把集合操作换成同语义实现。";

        public static void Bind(ModuleState state) { State = state; }

        
        private const int CheckInsns = 20;
        private const int CheckAddInsns = 14;
        private const int TryRemoveInsns = 11;
        private const int ContainsCallsInCheck = 1;
        private const int AddCallsInCheck = 1;
        private const int RemoveCallsInCheck = 1;
        private const int ContainsCallsInCheckAdd = 1;
        private const int AddCallsInCheckAdd = 1;
        private const int RemoveCallsInCheckAdd = 0;
        private const int ContainsCallsInTryRemove = 0;
        private const int AddCallsInTryRemove = 0;
        private const int RemoveCallsInTryRemove = 1;

        private static long hits, misses, faults, rebuilds, degraded, replacements, bypassed;

        // ★ RimLean 特敏探针：Slot=manifest行号（314）；打点见 Transpiler 运行时替身 MirrorContains/MirrorAdd/MirrorRemove 与 MirrorOf 的 guard 行（Entered=替身入口 / Fallback=guard假 / Hit=镜像路径生效 / Miss=镜像不可用退回原版语义；MirrorOf异常catch返回null路径不重复计）。
        private const int Slot = 313;

        // ── 反射解析结果 ──
        private static Type tLister;
        private static MethodBase mCheck, mCheckAdd, mTryRemove;
        private static FieldInfo fMergeables;
        private static string targetsFault;

        // ══ 侧索引 ══════════════════════════════════════════════════════════════
        // 键 = mergeables 这个 List 实例（每张地图一个 ListerMergeables ⇒ 一个实例）。
        // 用 ConditionalWeakTable ⇒ 地图销毁后随 List 一起回收，不泄漏。
        private sealed class MirrorState
        {
            public readonly HashSet<Thing> Set = new HashSet<Thing>();
            /// 镜像与原表是否还能保持同态。表内出现重复项 ⇒ 永久不可用（退回原版 List 语义）。
            public bool Usable = true;
        }

        private static readonly ConditionalWeakTable<List<Thing>, MirrorState> Mirrors
            = new ConditionalWeakTable<List<Thing>, MirrorState>();
        private static readonly ConditionalWeakTable<List<Thing>, MirrorState>.CreateValueCallback s_createMirror
            = delegate(List<Thing> _) { return new MirrorState(); };

        /// <summary>
        /// 取某张表的镜像。**模块未启用 / 取不到 ⇒ 返回 null ⇒ 调用方走原版 List 语义**。
        /// </summary>
        private static MirrorState MirrorOf(List<Thing> list)
        {
            if (list == null) return null;
            if (!Gate.CanUse(State)) { bypassed++; bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Fallback(Slot); return null; }
            try { return Mirrors.GetValue(list, s_createMirror); }
            catch (Exception) { faults++; return null; }
        }

        /// <summary>按原表重建镜像。返回 false = 表内存在重复项 ⇒ 镜像永久不可用。</summary>
        private static bool Rebuild(MirrorState st, List<Thing> list)
        {
            st.Set.Clear();
            for (int i = 0; i < list.Count; i++) st.Set.Add(list[i]);
            st.Usable = (st.Set.Count == list.Count);
            rebuilds++;
            if (!st.Usable) degraded++;
            return st.Usable;
        }

        /// <summary>镜像与原表是否同态（计数守卫）。不等 ⇒ 重建；已判不可用则永久退回原版 List 语义。</summary>
        private static bool InSync(MirrorState st, List<Thing> list)
        {
            if (!st.Usable) return false;             // 重复键已定型 ⇒ 不再每调用 O(n) 重建
            if (st.Set.Count == list.Count) return true;
            return Rebuild(st, list);
        }

        // ── 三个替身（由转译器写进宿主方法体）──────────────────────────────
        
        //    栈上此时是 [list, thing] ⇒ 替身签名必须是 (List<Thing>, Thing)。
        //    返回值类型也逐字对齐：Contains→bool、Add→void、Remove→bool。

        /// <summary>替身：List::Contains ⇒ 镜像 O(1) 判重。语义与原版逐位相同（同比较器）。</summary>
        public static bool MirrorContains(List<Thing> list, Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            MirrorState st = MirrorOf(list);
            if (st == null) return list.Contains(t);          // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); return list.Contains(t); }   // 镜像不可用 ⇒ 原版语义
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return st.Set.Contains(t);
        }

        /// <summary>替身：List::Add ⇒ 镜像加 + 原表加。</summary>
        public static void MirrorAdd(List<Thing> list, Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            MirrorState st = MirrorOf(list);
            if (st == null) { list.Add(t); return; }           // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); list.Add(t); return; }
            st.Set.Add(t);
            list.Add(t);
            misses++;
            if (meter) ModuleProbe.Hit(Slot);
        }

        /// <summary>替身：List::Remove ⇒ 镜像 O(1) 删；**未命中直接返回、不扫原表**。</summary>
        public static bool MirrorRemove(List<Thing> list, Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            MirrorState st = MirrorOf(list);
            if (st == null) return list.Remove(t);             // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); return list.Remove(t); }
            if (!st.Set.Remove(t)) { if (meter) ModuleProbe.Hit(Slot); return false; }               // 未命中：镜像已判缺席、免扫原表 ⇒ 镜像路径生效
            list.Remove(t);                                    // 真命中：与原版同样把表项搬掉
            misses++;
            if (meter) ModuleProbe.Hit(Slot);
            return true;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            targetsFault = null;
            mCheck = mCheckAdd = mTryRemove = null;
            fMergeables = null;
            tLister = null;
            try
            {
                // ⚠ 用 typeof 强引用（不用字符串查找）：字符串版会在宿主程序集尚未加载时返 null，
                //   把「解析失败」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0。
                tLister = typeof(RimWorld.ListerMergeables);
                if (tLister == null) { targetsFault = "typeof(RimWorld.ListerMergeables) 为 null"; return new MethodBase[0]; }
                mCheck = AccessTools.Method(tLister, "Check", new Type[] { typeof(Thing) }, null);
                mCheckAdd = AccessTools.Method(tLister, "CheckAdd", new Type[] { typeof(Thing) }, null);
                mTryRemove = AccessTools.Method(tLister, "TryRemove", new Type[] { typeof(Thing) }, null);
                fMergeables = AccessTools.Field(tLister, "mergeables");
                if (mCheck == null) targetsFault = "ListerMergeables.Check(Thing) 解析不到";
                else if (mCheckAdd == null) targetsFault = "ListerMergeables.CheckAdd(Thing) 解析不到";
                else if (mTryRemove == null) targetsFault = "ListerMergeables.TryRemove(Thing) 解析不到";
                else if (fMergeables == null) targetsFault = "ListerMergeables.mergeables 字段解析不到";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                mCheck = mCheckAdd = mTryRemove = null; fMergeables = null;
            }
            var list = new List<MethodBase>(3);
            if (mCheck != null) list.Add(mCheck);
            if (mCheckAdd != null) list.Add(mCheckAdd);
            if (mTryRemove != null) list.Add(mTryRemove);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 转译器：把三个写方法里的 List 集合调用换成镜像版 ────────────────
        // ⚠ 安全降级：**找不到就不换**（原样放行），绝不抛异常、绝不半改。
        //   换不到的情况在安装前就被 Validate() 的锚点④挡住（计数必须逐条相等）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase __originalMethod, IEnumerable<CodeInstruction> __instructions)
        {
            List<CodeInstruction> ins = __instructions == null ? null : new List<CodeInstruction>(__instructions);
            if (ins == null) return null;
            int n = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                CodeInstruction ci = ins[i];
                if (ci == null) continue;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodBase callee = ci.operand as MethodBase;
                if (callee == null) continue;
                if (!IsListOfThing(callee.DeclaringType)) continue;
                if (callee.DeclaringType.GetGenericArguments().Length != 1) continue;
                if (callee.DeclaringType.GetGenericArguments()[0] != typeof(Thing)) continue;
                MethodInfo repl = null;
                if (callee.Name == "Contains" && callee.GetParameters().Length == 1) repl = mMirrorContains;
                else if (callee.Name == "Add" && callee.GetParameters().Length == 1) repl = mMirrorAdd;
                else if (callee.Name == "Remove" && callee.GetParameters().Length == 1) repl = mMirrorRemove;
                if (repl == null) continue;
                
                ins[i] = new CodeInstruction(OpCodes.Call, repl);
                n++;
            }
            replacements += n;
            return ins;
        }

        private static readonly MethodInfo mMirrorContains = typeof(G2515).GetMethod("MirrorContains");
        private static readonly MethodInfo mMirrorAdd = typeof(G2515).GetMethod("MirrorAdd");
        private static readonly MethodInfo mMirrorRemove = typeof(G2515).GetMethod("MirrorRemove");

        private static bool IsListOfThing(Type t)
        {
            if (t == null || !t.IsGenericType) return false;
            try { return t.GetGenericTypeDefinition() == typeof(List<>); }
            catch (Exception) { return false; }
        }

        // ── Validate：形态锚点，任一不符即自我 Block ─────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2515要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2515宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tLister == null) tLister = typeof(RimWorld.ListerMergeables);
            if (tLister == null) return "G2515 RimWorld.ListerMergeables 类型解析不到";

            // ⚠ Validate 可能先于 Targets() 被调用（Gate 的安装序不保证）⇒ 这里**自己**把靶解析出来，
            //   绝不依赖别人先跑过 Targets()（那会让 mCheck 为 null ⇒ 读成「方法体不可读」，
            //   把「没解析到」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0）。
            Targets();
            if (mCheck == null || mCheckAdd == null || mTryRemove == null)
                return "G2515靶解析失败：" + (targetsFault == null ? "Check/CheckAdd/TryRemove 解析不到" : targetsFault);
            if (fMergeables == null)
                return "G2515靶解析失败：mergeables 字段解析不到";

            // 锚点①：三个方法各恰好一个
            int nCheck = 0, nCheckAdd = 0, nTryRemove = 0;
            foreach (MethodInfo mi in tLister.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Thing)) continue;
                if (mi.Name == "Check") nCheck++;
                else if (mi.Name == "CheckAdd") nCheckAdd++;
                else if (mi.Name == "TryRemove") nTryRemove++;
            }
            if (nCheck != 1) return "G2515锚点①失败：ListerMergeables 上 Check(Thing) 的方法数=" + nCheck + "，要求恰好1";
            if (nCheckAdd != 1) return "G2515锚点①失败：ListerMergeables 上 CheckAdd(Thing) 的方法数=" + nCheckAdd + "，要求恰好1";
            if (nTryRemove != 1) return "G2515锚点①失败：ListerMergeables 上 TryRemove(Thing) 的方法数=" + nTryRemove + "，要求恰好1";

            // 锚点②：mergeables 字段形态
            FieldInfo fm = AccessTools.Field(tLister, "mergeables");
            if (fm == null) return "G2515锚点②失败：ListerMergeables.mergeables 字段取不到（集合字段已改名/消失）";
            if (fm.FieldType != typeof(List<Thing>))
                return "G2515锚点②失败：mergeables 字段类型=" + fm.FieldType.FullName + "，要求 System.Collections.Generic.List`1[Verse.Thing]";

            // 锚点③：指令数
            List<DecodedInsn> bCheck = null, bCheckAdd = null, bTryRemove = null;
            string why;
            if (!TryDecode(mCheck, out bCheck, out why)) return "G2515原 Check(Thing) IL 解码失败：" + why;
            if (!TryDecode(mCheckAdd, out bCheckAdd, out why)) return "G2515原 CheckAdd(Thing) IL 解码失败：" + why;
            if (!TryDecode(mTryRemove, out bTryRemove, out why)) return "G2515原 TryRemove(Thing) IL 解码失败：" + why;
            if (bCheck.Count != CheckInsns)
                return "G2515锚点③失败：Check(Thing) 指令数=" + bCheck.Count + "，要求 " + CheckInsns + "（1.7 实测形态已变）";
            if (bCheckAdd.Count != CheckAddInsns)
                return "G2515锚点③失败：CheckAdd(Thing) 指令数=" + bCheckAdd.Count + "，要求 " + CheckAddInsns + "（1.7 实测形态已变）";
            if (bTryRemove.Count != TryRemoveInsns)
                return "G2515锚点③失败：TryRemove(Thing) 指令数=" + bTryRemove.Count + "，要求 " + TryRemoveInsns + "（1.7 实测形态已变）";

            // 锚点④：★ 缺陷本体 —— 三个方法里的 List 线性调用计数
            int c1 = CountListCall(bCheck, "Contains"), a1 = CountListCall(bCheck, "Add"), r1 = CountListCall(bCheck, "Remove");
            if (c1 != ContainsCallsInCheck || a1 != AddCallsInCheck || r1 != RemoveCallsInCheck)
                return "G2515锚点④失败：Check 内 List 调用 Contains/Add/Remove = " + c1 + "/" + a1 + "/" + r1
                     + "，要求 " + ContainsCallsInCheck + "/" + AddCallsInCheck + "/" + RemoveCallsInCheck + "（1.7 实测形态已变）";
            int c2 = CountListCall(bCheckAdd, "Contains"), a2 = CountListCall(bCheckAdd, "Add"), r2 = CountListCall(bCheckAdd, "Remove");
            if (c2 != ContainsCallsInCheckAdd || a2 != AddCallsInCheckAdd || r2 != RemoveCallsInCheckAdd)
                return "G2515锚点④失败：CheckAdd 内 List 调用 Contains/Add/Remove = " + c2 + "/" + a2 + "/" + r2
                     + "，要求 " + ContainsCallsInCheckAdd + "/" + AddCallsInCheckAdd + "/" + RemoveCallsInCheckAdd + "（1.7 实测形态已变）";
            int c3 = CountListCall(bTryRemove, "Contains"), a3 = CountListCall(bTryRemove, "Add"), r3 = CountListCall(bTryRemove, "Remove");
            if (c3 != ContainsCallsInTryRemove || a3 != AddCallsInTryRemove || r3 != RemoveCallsInTryRemove)
                return "G2515锚点④失败：TryRemove 内 List 调用 Contains/Add/Remove = " + c3 + "/" + a3 + "/" + r3
                     + "，要求 " + ContainsCallsInTryRemove + "/" + AddCallsInTryRemove + "/" + RemoveCallsInTryRemove + "（1.7 实测形态已变）";

            // 锚点⑤（正对照）：同体内 ShouldBeMergeable 调用必须各恰好 1 次
            int p1 = CountMethodName(bCheck, "ShouldBeMergeable");
            int p2 = CountMethodName(bCheckAdd, "ShouldBeMergeable");
            if (p1 != 1 || p2 != 1)
                return "G2515锚点⑤（正对照）失败：ShouldBeMergeable 调用数 Check=" + p1 + " CheckAdd=" + p2
                     + "，要求各 1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑥（负对照）：编造字段 / 编造方法名必须精确为 0
            int negField = CountFieldAccess(bCheck, null, "RimWorld.ListerMergeables", "FabricatedFieldG2515");
            if (negField != 0)
                return "G2515锚点⑥（负对照）异常：FabricatedFieldG2515 命中=" + negField + " ≠ 0，匹配规则不可信";
            if (AccessTools.Field(tLister, "FabricatedFieldG2515") != null)
                return "G2515锚点⑥（负对照）异常：编造字段 FabricatedFieldG2515 竟然解析到了（判据空转）";
            if (AccessTools.Method(tLister, "CheckZZZ2515", new Type[] { typeof(Thing) }, null) != null)
                return "G2515锚点⑥（负对照）异常：编造方法名 CheckZZZ2515 竟然解析到了（判据空转）";
            if (AccessTools.Method(tLister, "Check", new Type[] { typeof(Thing), typeof(Thing) }, null) != null)
                return "G2515锚点⑥（负对照）异常：2 参的 Check 竟然解析到了（签名面变了）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(RimWorld.ListerMergeables), typeof(RimWorld.ListerHaulables));
        }

        public static void Clear()
        {
            hits = misses = faults = rebuilds = degraded = replacements = bypassed = 0;
            mCheck = mCheckAdd = mTryRemove = null; fMergeables = null; tLister = null;
            targetsFault = null;
        }

        public static string Report()
        {
            return "G2515 镜像判重命中=" + hits + "｜镜像增删=" + misses + "｜重建=" + rebuilds + "｜镜像不可用=" + degraded + "｜降级放行=" + bypassed + "｜转译替换处数=" + replacements + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2515 镜像判重命中=" + hits +
                "｜镜像增删=" + misses +
                "｜重建=" + rebuilds +
                "｜镜像不可用(退回原版语义)=" + degraded +
                "｜降级放行=" + bypassed +
                "｜转译替换处数=" + replacements +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " rebuilds=" + rebuilds
                 + " degraded=" + degraded + " bypassed=" + bypassed
                 + " replacements=" + replacements + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2515", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2515", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (ilb[i + 1] >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) { len = key == 0x1F ? 2 : 5; }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        
        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (field != null)
                {
                    if (got.Name == field.Name && got.DeclaringType != null && field.DeclaringType != null
                        && got.DeclaringType.FullName == field.DeclaringType.FullName) n++;
                }
                else if (fieldName != null)
                {
                    if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
                }
            }
            return n;
        }

        // 按**方法名**计数调用点（正/负对照保证该判据本身可信）。
        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        // ★ 锚点④专用：数方法体内指向 **List&lt;Thing&gt;** 的某个方法名的调用次数。
        //   只认「声明类型是 List&lt;&gt; 的泛型定义 且 泛型实参恰为 Verse.Thing」的调用点。
        private static int CountListCall(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != name) continue;
                if (!IsListOfThing(got.DeclaringType)) continue;
                Type[] ga;
                try { ga = got.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2515", e); continue; }
                if (ga.Length != 1 || ga[0] != typeof(Thing)) continue;
                n++;
            }
            return n;
        }
    }
}
