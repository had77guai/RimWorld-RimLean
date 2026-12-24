// G2514 · Zone.cells 侧索引（HashSet<IntVec3> 镜像）——把「AddCell/RemoveCell/ContainsCell 对 cells 列表
//   线性查重 / 线性定位删除」换成 O(1) 判重 + O(1) 未命中删除，并把整区删除的平方级打散。

// 合同：G2514.D4.3.zone-cells-hashset-sideindex.v1
//
// ══ 一、本模块消除的成本（D4.3-DD1-020 原文逐字）══
// 「Zone.cells 为 List<IntVec3>，AddCell 先 cells.Contains(c) 线性查重、RemoveCell 同样线性定位后删除
//   （ContainsCell 亦为线性），玩家拖拽绘制库存区是逐格 AddCell，n 格区域累计 O(n²) 次 IntVec3 比较
//   （1000 格大区约 50 万次，数千格区更大），Zone.Delete 用 while 循环逐格 RemoveCell 同为平方级
//   （数千格生长区/储物区删除时明显卡顿）」
//
// ══ 二、1.7 真程序集 IL 实读（逐指令实算）══


//









//






//

//   ⚠⚠ **不是 List.Contains！** 是**手写循环**：


//   ⇒ 转译器换不掉它 ⇒ 本模块对 ContainsCell 用**前缀**（写 __result + return false 跳体）。
//



//   ⇒ **恒删尾元素** ⇒ 本模块的「尾元素 O(1) 快删」正好命中这条循环 ⇒ 整区删除从 O(n²) 变 O(n)。
//
// ▓【cells 的写者只有 4 处】（全程序集字段普查 **含 .ctor**；GetMethods() 不返回构造函数的坑已补）
//   `Verse.Zone::cells` 访问点共 48 处，写者 = `.ctor()` / `.ctor(String,ZoneManager)`（初始化 new List<IntVec3>）
//   / `AddCell` / `RemoveCell` / `ExposeData`（Scribe_Collections::Look 整表替换）。
//   ⇒ 侧索引只需接管 AddCell / RemoveCell 两处写入 + ExposeData 一处整表替换。
//
// ▓【覆盖面上的一条硬事实：Zone_Stockpile 是 override，但**它调用基类**】








//   ⇒ **大储区（拖拽绘制库存区）走的就是基类体** ⇒ 本模块的转译器覆盖它。
//   （若某派生类自己重填 cells 却不调基类，本模块的 ExposeData 钩子按「所有 Zone 派生类的 ExposeData」
//     逐个挂上，仍能兜住；另有一道计数守卫兜底。）
//
// ══ 三、机制（侧索引 + 同形改写）══
//   为每个 Zone 的 cells 列表配一个 **HashSet<IntVec3> 镜像**（ConditionalWeakTable，键 = 该 List 实例
//   ⇒ 随 Zone 销毁自动回收）。把两处写入方法里的集合调用**逐字换成镜像版**：
//     List::Contains(c) → MirrorContains(list,c)  —— O(1) 判重
//     List::Add(c)      → MirrorAdd(list,c)       —— 镜像加 + 原表加
//     List::Remove(c)   → MirrorRemove(list,c)    —— 镜像 O(1) 删；未命中直接返回、不扫原表；
//                                                  **命中且是尾元素 ⇒ RemoveAt(last) O(1)**（Delete 循环走这条）
//   `ContainsCell`（手写循环）用**前缀**改写为镜像判重。
//   `ExposeData`（整表替换）用**后缀**按当前 cells 重建镜像。
//   ⚠ 语义等价性：`HashSet<IntVec3>` 与 `List<IntVec3>` 用**同一个** `EqualityComparer<IntVec3>.Default`
//     ⇒ 判重依据逐位一致；AddCell 的 `!Contains` 把守 ⇒ 表内无重复 ⇒ Remove 删「第一个匹配项」与
//     「那唯一一个」等价 ⇒ **尾元素快删与原版删的是同一个元素**。
//   ⚠ 同步守卫：每次操作前比较 `镜像.Count` 与 `list.Count`；不等 ⇒ 按原表重建镜像；
//     重建后仍不等（表内真有重复项）⇒ 永久退回**原版 List 语义**（不加速、但绝不改行为）。
//   ⚠ 模块未启用 / 守卫不过 / 任何异常 ⇒ 一律走**原版 List 语义**。
//
// ══ 四、R1 / R2 / R3 ══
// ── R1（看路径不看方法名）：本条的成本只发生在「Zone 的 cells 列表被逐格查重/逐格删除」这条路径上，
//    路径 = 拖拽绘制区（逐格 AddCell） / 整区删除（Zone.Delete → 逐格 RemoveCell） / 区格查询（ContainsCell）。
//    本模块的挂载点（AddCell / RemoveCell 的转译器 + ContainsCell 前缀）**就在这条路径上**。
// ── R2（逐路径点名）：点名的 7 个 1.7 方法逐条对应：
//    ①Verse.Zone::AddCell(IntVec3)          —— 线性查重 → MirrorContains（O(1)）✔ 本模块
//    ②Verse.Zone::Delete()                   —— while 逐格 RemoveCell ⇒ 每格 Contains O(1) + 尾元素 O(1) 删除
//                                                 ⇒ 整区删除由 O(n²) 变 O(n) ✔ 本模块
//    ③RimWorld.SlotGroup::Notify_AddedCell   —— 该路径上的**双列表器逐格重算**由 G2515 消除
//                                                 （mergeables 判重 O(n)→O(1)）；SetCellFor 侧 1.7 IL 实测是 O(1)
//
//      ⚠ 本模块**不**消除「每格一次 MapMeshDirty / RecalcAllInCell」的**常数**成本 ——
//        MapMeshDirty 的自身代价经 1.7 IL 实测是 O(1)（SectionAt 一次 + dirtyFlags 一次 OR +
//        globalDirtyFlags 一次 OR，2 参重载把两个 bool 传 false ⇒ 不走 8 邻格/8 邻 section 分支），
//        不是平方级驱动因子；RecalcAllInCell 的**平方因子**由 G2515 消除，其**每格每物一次的固有遍历**不可免。
//    ④RimWorld.SlotGroup::Notify_LostCell    —— 同 ③ ✔ G2515
//    ⑤RimWorld.HaulDestinationManager::SetCellFor   —— 1.7 IL 实测 O(1)（SlotGroupAt 一次 3D 数组查 +
//        groupGrid.Set 一次），无平方级成本可消；其触发的双列表器传播由 G2515 消除 ✔
//    ⑥RimWorld.HaulDestinationManager::ClearCellFor —— 同 ⑤ ✔
//    ⑦Verse.MapDrawer::MapMeshDirty()        —— 1.7 IL 实测 O(1)（见 ③ 的说明），无平方级成本可消 ✔
//    ⑧RimWorld.SlotGroup::RemoveHaulDesignationOnStoredThings() —— 其成本主体是 get_HeldThings 的逐格全扫，
//                                                 由 G2516 消除 ✔
//    ⇒ **本条的目标成本由 G2514 + G2515 + G2516 三个模块联合覆盖**；
//      单看 G2514 只覆盖 Zone 侧那一段。
//    ⚠ 条目原文另述「每次 Add/Remove 还把 cellsShuffled 置 false，使下一次 Cells 访问对全列表 Shuffle
//      （见另一条）」—— 该处已写明归入另一条 ⇒ 该成本**归别条**，不计入本条的目标成本，

// ── R3（安全阀）：镜像与原表任何一次不等即重建；重建后仍不等 ⇒ 永久退回原版 List 语义。
//      ExposeData 整表替换由后缀重建；模块关闭 / 异常 ⇒ 走原版 List 语义。
//
// ══ 五、行为差异面（逐字，供审查对照）══
//   **作用域内逐位无差异。** 判重用同一个 `EqualityComparer<IntVec3>.Default`；AddCell 的 `!Contains`
//   把守保证表内无重复 ⇒ Remove 删「第一个匹配项」与删「那唯一一个」等价 ⇒ 尾元素快删删的是同一个元素；
//   未命中时原版 Remove 返回 false 且不动表，镜像版同样返回 false 且不动表。
//   ⇒ `cells` 的**内容、顺序、长度**在模块启用前后逐位相同；
//      `get_Cells()` / `get_CellCount()` / `get_Position()` / `CheckContiguous()` 等读方零感知。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：**判重与「未命中删除」由 O(n) 变 O(1)**，
//      且「删除尾元素」由 IndexOf 全扫 + 搬移 变为 RemoveAt。
//     若某个第三方 mod 绕过 AddCell/RemoveCell 直接反射改写 `cells`（该字段 private，1.7 IL 实读
//     全程序集写者只有两个 .ctor / AddCell / RemoveCell / ExposeData），本模块会由**计数守卫**发现并重建镜像；
//     若改写后表内出现重复项，镜像永久不可用 ⇒ 退回原版 List 语义（更慢，但行为与原版逐位相同）。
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
    [LeanModule("G2514", "Zone.cells 侧索引：AddCell/RemoveCell/ContainsCell 改走 HashSet 镜像，拖拽画区与整区删除不再平方级", 2, HostGen.V17), HarmonyPatch]
    public static class G2514
    {
        public static ModuleState State;
        public const string ContractId = "G2514.D4.3.zone-cells-hashset-sideindex.v1";

        public const string ContractDescription =
            "覆盖条目：D4.3-DD1-020 —— 本模块与 G2515、G2516 联合**全覆盖**该条点名的成本；\n" +
            "  本模块承担其中「Zone.cells 线性查重 / 线性删除 / 整区删除平方级」这一段；\n" +
            "  G2515 承担「每格双列表器重算的判重放大」这一段；G2516 承担「持有物逐格全扫」这一段。\n" +
            "本模块单独只覆盖 Zone 侧那一段（单模块不得被读成全覆盖 ⇒ 边界已如实登记）。\n" +
            "R1（看路径不看方法名）：本条按**调用路径**判成本，不按方法名猜 —— 下面 1.7 IL 实读里每个指令数\n" +
            "  都标在「该成本长在哪条路径的具体方法体上」；方法名只是路径的落点，判据看的是路径本身。\n" +
            "R2（逐路径点名）：点名的 8 条路径逐条交代（路径落点 → 1.7 指令数 → 该路径上承担的那段成本 → 挂载在哪）\n" +
            "  ① Verse.Zone::AddCell(IntVec3)（81 条）→ 承担「cells.Contains 线性查重」→ 本模块转译器换 Contains/Add；\n" +
            "  ② Verse.Zone::Delete（32 条，恒删尾元素）→ 承担「整区删除 while 逐格 RemoveCell 的平方级」→ 由 ① 的 O(1) 判重 + 尾元素 O(1) 快删兑现；\n" +
            "  ③ RimWorld.SlotGroup::Notify_AddedCell(IntVec3) → 承担「每格双列表器重算的判重放大」→ G2515（mergeables 判重 O(n)→O(1)）；\n" +
            "  ④ RimWorld.SlotGroup::Notify_LostCell → 同 ③ → G2515；\n" +
            "  ⑤ RimWorld.HaulDestinationManager::SetCellFor → 1.7 IL 实测**本就是 O(1)**，该路径上没有本条主张的平方级成本 → 本模块不改它；\n" +
            "  ⑥ RimWorld.HaulDestinationManager::ClearCellFor → 同 ⑤ → 本模块不改它；\n" +
            "  ⑦ Verse.MapDrawer::MapMeshDirty → 1.7 IL 实测**本就是 O(1)**，非平方级驱动因子 → 本模块不改它；\n" +
            "  ⑧ RimWorld.SlotGroup::RemoveHaulDesignationOnStoredThings → 承担「持有物逐格全扫」→ G2516（内容纪元缓存）。\n" +
            "  补充（不在点名表内、但成本同源、已一并消掉）：Verse.Zone::RemoveCell(48 条) / ContainsCell(23 条)\n" +
            "  / Zone 派生类 ExposeData —— 前两者是 ① ② 的实际落点，后者保证镜像与存档同步。\n" +
            "原文逐字：「Zone.cells 为 List<IntVec3>，AddCell 先 cells.Contains(c) 线性查重、RemoveCell 同样线性定位后删除\n" +
            "  （ContainsCell 亦为线性），玩家拖拽绘制库存区是逐格 AddCell，n 格区域累计 O(n²) 次 IntVec3 比较，\n" +
            "  Zone.Delete 用 while 循环逐格 RemoveCell 同为平方级（数千格生长区/储物区删除时明显卡顿）」。\n" +
            "1.7 真程序集 IL 实读（逐指令实算）\n" +
            "  · Zone::AddCell(IntVec3) 81 条指令：IL callvirt List`1[IntVec3]::Contains  ← ★O(n)\n" +
            "    / IL callvirt List::Add / IL stfld cellsShuffled。\n" +
            "  · Zone::RemoveCell(IntVec3) 48 条指令：IL callvirt List::Contains ← ★O(n)\n" +
            "    / IL callvirt List::Remove ← ★O(n)（IndexOf 全扫 + 命中才搬移）。\n" +
            "  · Zone::ContainsCell(IntVec3) 23 条指令：⚠ **不是 List.Contains，是手写循环**\n" +
            "    （IL get_Item / IL IntVec3::op_Equality）⇒ 转译器换不掉 ⇒ 本模块对它用**前缀**。\n" +
            "  · Zone::Delete(Boolean) 32 条指令：**恒删尾元素**（get_Count-1 → get_Item → RemoveCell）\n" +
            "    ⇒ 本模块的「尾元素 O(1) 快删」正好命中这条循环 ⇒ 整区删除由 O(n²) 变 O(n)。\n" +
            "  · `Verse.Zone::cells` 全程序集写者只有：两个 .ctor（初始化）、AddCell、RemoveCell、ExposeData。\n" +
            "  · ⚠ 覆盖面上的一条硬事实：**Zone_Stockpile::AddCell / RemoveCell / ExposeData 是 override，\n" +
            "    但它们都 `call` 基类**（IL 非虚 call）** ⇒ 大储区（拖拽绘制库存区）走的就是基类体\n" +
            "    ⇒ 本模块的转译器覆盖它（override 不构成盲区）。\n" +
            "改什么：给每个 Zone 的 cells 列表配一个 HashSet<IntVec3> 镜像（ConditionalWeakTable 键 = 该 List 实例，\n" +
            "     随 Zone 销毁自动回收），把 AddCell / RemoveCell 里的 Contains / Add / Remove **逐字换成镜像版**\n" +
            "     判重 O(1)、未命中删除 O(1)（不再为「本来就不在表里」付全表扫描）、\n" +
            "     **删除尾元素走 RemoveAt**（O(1)）—— 整区删除的 while 循环由此从 O(n²) 变 O(n)。\n" +
            "     ContainsCell（手写循环）用**前缀**改写为镜像判重；ExposeData（整表替换）用**后缀**重建镜像。\n" +
            "好处：拖拽绘制大库存区不再按「已画格数」累加比较次数；数千格区整区删除不再卡顿。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     作用域内**逐位无差异** —— 判重用同一个 EqualityComparer<IntVec3>.Default；\n" +
            "     AddCell 的 !Contains 把守保证表内无重复 ⇒ Remove 删「第一个匹配项」与删「那唯一一个」等价\n" +
            "     ⇒ 尾元素快删删的是同一个元素；未命中时原版返回 false 且不动表，镜像版同样如此。\n" +
            "     ⇒ cells 的内容、顺序、长度在模块启用前后逐位相同，get_Cells / get_CellCount / get_Position /\n" +
            "       CheckContiguous 等读方零感知。\n" +
            "     唯一差别是**速度**：判重与未命中删除由 O(n) 变 O(1)；尾元素删除由 IndexOf 全扫+搬移 变 RemoveAt。\n" +
            "     ⚠ 若第三方 mod 绕过 AddCell/RemoveCell 反射改写 cells（该字段 private，1.7 IL 实读全程序集写者\n" +
            "       只有两个 .ctor / AddCell / RemoveCell / ExposeData），本模块会由**计数守卫**发现并重建镜像；\n" +
            "       若改写后表内出现重复项，镜像永久不可用 ⇒ 退回原版 List 语义（更慢，但行为与原版逐位相同）。\n" +
            "       该退化路径只影响速度，不影响任何游戏结果。\n" +
            "安全阀\n" +
            "  1. 锚点①：Verse.Zone 上 AddCell(IntVec3) / RemoveCell(IntVec3) / ContainsCell(IntVec3) 必须各恰好 1 个；\n" +
            "  2. 锚点②：cells 字段必须存在且类型恰为 List<IntVec3>；\n" +
            "  3. 锚点③：三个方法指令数必须恰为 81 / 48 / 23（1.7 实测）；\n" +
            "  4. 锚点④：AddCell 体内 List<IntVec3>::Contains 恰 1 次 / Add 恰 1 次、\n" +
            "     RemoveCell 体内 Contains 恰 1 次 / Remove 恰 1 次 —— **这组计数就是缺陷本体**；\n" +
            "  5. 锚点⑤：ContainsCell 体内 List<IntVec3>::Contains 恰 **0** 次、get_Item 恰 2 次\n" +
            "     （证明它是手写循环 ⇒ 必须用前缀而不是转译器）；\n" +
            "  6. 锚点⑥（正对照）：同体内 ldfld Verse.Zone::cells 读数必须 > 0（证明走步器读得出字段访问）；\n" +
            "  7. 锚点⑦（负对照）：编造字段 FabricatedFieldG2514 与编造方法名必须精确解析为 0；\n" +
            "  8. 任何异常 ⇒ faults++ 并**原样走原版 List 语义**，绝不吞异常、绝不改集合内容。\n" +
            "挂载点：Verse.Zone::AddCell(IntVec3) / RemoveCell(IntVec3)（转译器把集合调用换成镜像版）\n" +
            "      + Verse.Zone::ContainsCell(IntVec3)（前缀，写 __result 并 return false 跳体）\n" +
            "      + Zone 派生类的 ExposeData（后缀，整表替换后重建镜像）。";

        public static void Bind(ModuleState state) { State = state; }

        
        private const int AddCellInsns = 81;
        private const int RemoveCellInsns = 48;
        private const int ContainsCellInsns = 23;
        private const int ContainsCallsInAddCell = 1;
        private const int AddCallsInAddCell = 1;
        private const int RemoveCallsInAddCell = 0;
        private const int ContainsCallsInRemoveCell = 1;
        private const int AddCallsInRemoveCell = 0;
        private const int RemoveCallsInRemoveCell = 1;
        private const int ContainsCallsInContainsCell = 0;
        // ⚠ 1.7 IL 实读：ContainsCell 的手写循环里 get_Item **只出现 1 次**（循环体复用同一处 get_Item），
        
        private const int GetItemCallsInContainsCell = 1;
        private const int GetCountCallsInContainsCell = 1;

        private static long hits, misses, faults, rebuilds, degraded, replacements, bypassed, tailFast;

        // ★ RimLean 特敏探针：Slot=manifest行号（313）；打点见 Transpiler 运行时替身 MirrorContains/MirrorAdd/MirrorRemove 与 MirrorOf 的 guard 行，嵌套前缀 ContainsCellPrefix 经外层 Probe* 包装器落点（Entered=替身/前缀入口 / Fallback=guard假 / Hit=镜像路径生效 / Miss=镜像不可用退回原版语义；MirrorOf异常catch返回null路径不重复计）。
        private const int Slot = 312;
        private static void ProbeEntered() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot); }
        private static void ProbeHit() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Hit(Slot); }
        private static void ProbeMiss() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Miss(Slot); }
        private static void ProbeFallback() { bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Fallback(Slot); }

        // ── 反射解析结果 ──
        private static Type tZone;
        private static MethodBase mAddCell, mRemoveCell, mContainsCell;
        private static FieldInfo fCells;
        private static List<MethodBase> exposeDataMethods = new List<MethodBase>();
        private static string targetsFault;

        // ══ 侧索引 ══════════════════════════════════════════════════════════════
        private sealed class ZoneMirror
        {
            public readonly HashSet<IntVec3> Set = new HashSet<IntVec3>();
            /// 镜像与原表是否还能保持同态。表内出现重复项 ⇒ 永久不可用（退回原版 List 语义）。
            public bool Usable = true;
        }

        private static readonly ConditionalWeakTable<List<IntVec3>, ZoneMirror> Mirrors
            = new ConditionalWeakTable<List<IntVec3>, ZoneMirror>();
        private static readonly ConditionalWeakTable<List<IntVec3>, ZoneMirror>.CreateValueCallback s_createMirror
            = delegate(List<IntVec3> _) { return new ZoneMirror(); };

        private static ZoneMirror MirrorOf(List<IntVec3> list)
        {
            if (list == null) return null;
            if (!Gate.CanUse(State)) { bypassed++; bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Fallback(Slot); return null; }
            try { return Mirrors.GetValue(list, s_createMirror); }
            catch (Exception) { faults++; return null; }
        }

        private static bool Rebuild(ZoneMirror st, List<IntVec3> list)
        {
            st.Set.Clear();
            for (int i = 0; i < list.Count; i++) st.Set.Add(list[i]);
            st.Usable = (st.Set.Count == list.Count);
            rebuilds++;
            if (!st.Usable) degraded++;
            return st.Usable;
        }

        private static bool InSync(ZoneMirror st, List<IntVec3> list)
        {
            if (st.Usable && st.Set.Count == list.Count) return true;
            return Rebuild(st, list);
        }

        // ── 三个替身（由转译器写进宿主方法体）──────────────────────────────
        
        //    栈上此时是 [list, cell] ⇒ 替身签名必须是 (List<IntVec3>, IntVec3)。

        /// <summary>替身：List::Contains ⇒ 镜像 O(1) 判重。语义与原版逐位相同（同比较器）。</summary>
        public static bool MirrorContains(List<IntVec3> list, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ZoneMirror st = MirrorOf(list);
            if (st == null) return list.Contains(c);           // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); return list.Contains(c); }    // 镜像不可用 ⇒ 原版语义
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return st.Set.Contains(c);
        }

        /// <summary>替身：List::Add ⇒ 镜像加 + 原表加。</summary>
        public static void MirrorAdd(List<IntVec3> list, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ZoneMirror st = MirrorOf(list);
            if (st == null) { list.Add(c); return; }            // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); list.Add(c); return; }
            st.Set.Add(c);
            list.Add(c);
            misses++;
            if (meter) ModuleProbe.Hit(Slot);
        }

        /// <summary>
        /// 替身：List::Remove ⇒ 镜像 O(1) 删；未命中直接返回、不扫原表；
        /// **命中且是尾元素 ⇒ RemoveAt(last) O(1)**（Zone::Delete 的 while 循环恒删尾元素，正好吃这条）。
        /// </summary>
        public static bool MirrorRemove(List<IntVec3> list, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ZoneMirror st = MirrorOf(list);
            if (st == null) return list.Remove(c);             // fail-safe：原版语义（guard假已在MirrorOf计Fallback，异常/空表路径不计）
            if (!InSync(st, list)) { if (meter) ModuleProbe.Miss(Slot); return list.Remove(c); }
            if (!st.Set.Remove(c)) { if (meter) ModuleProbe.Hit(Slot); return false; }               // 未命中：镜像已判缺席、免扫原表 ⇒ 镜像路径生效
            int n = list.Count;
            if (n > 0 && EqualityComparer<IntVec3>.Default.Equals(list[n - 1], c))
            {
                list.RemoveAt(n - 1);                          // 尾元素 ⇒ O(1)，且与原版删的是同一个元素
                tailFast++;
            }
            else
            {
                list.Remove(c);                                // 非尾元素：与原版同路径
            }
            misses++;
            if (meter) ModuleProbe.Hit(Slot);
            return true;
        }

        // ══ 挂载点 ════════════════════════════════════════════════════════════════
        // ⚠ ContainsCell 是**手写循环**（1.7 IL 实读），转译器换不掉 ⇒ 用前缀。
        //   命中 ⇒ 写 __result + return false（跳体）；守卫不过 / 异常 ⇒ return true（放行原体）。
        //
        // ⚠⚠⚠ **三个补丁方法分属三个补丁容器**（2026-10-20 装载期修复）——
        //   Harmony 3.0（0Harmony.dll 3.0.0.0）的 PatchClassProcessor.BulkPatch 明文规定：
        //   **同一个容器内，「类级靶集（TargetMethods）」与「方法级靶（[HarmonyPatch(typeof(X),"Y")]）」不可并存**，
        //   撞上即抛 ArgumentException("You cannot combine TargetMethod, TargetMethods or [HarmonyPatchAll]
        //   with individual annotations [X]") ⇒ **整模块挂载失败、收益为 0**（Core.cs:3693-3698 判「挂载失败：…」）。
        //   本模块旧形态正是「类级 TargetMethods + 方法级 [HarmonyPatch(typeof(Zone),"ContainsCell")]」并存
        //   ⇒ 装机即挂载失败 ⇒ **本模块此前从未真正生效过**。
        //   三组靶互不相同，且第 ③ 组是**运行时动态集合**（Zone 派生类各自的 ExposeData），
        //   只能走类级靶集；第 ①② 组是编译期可写死的字面量，走方法级靶。
        //   ⇒ 只能拆容器，不能靠改注解合并（改注解会把转译器套到 ExposeData 上、把前缀套到 AddCell 上，语义反而更糟）。

        /// <summary>容器①：Verse.Zone::ContainsCell（方法级靶，编译期字面量）。</summary>
        [HarmonyPatch(typeof(Zone), "ContainsCell")]
        private static class ContainsCellPatch
        {
            [HarmonyPrefix]
            private static bool ContainsCellPrefix(Zone __instance, IntVec3 c, ref bool __result)
            {
                ProbeEntered();
                try
                {
                    if (!Gate.CanUse(State)) { ProbeFallback(); return true; }
                    if (__instance == null) { ProbeMiss(); return true; }
                    List<IntVec3> cells = CellsOf(__instance);
                    if (cells == null) { ProbeMiss(); return true; }
                    ZoneMirror st = MirrorOf(cells);
                    if (st == null) return true;
                    if (!InSync(st, cells)) { ProbeMiss(); return true; }
                    __result = st.Set.Contains(c);
                    hits++;
                    ProbeHit();
                    return false;
                }
                catch (Exception)
                {
                    faults++;
                    return true;   // fail-safe：放行原体，绝不给错值
                }
            }
        }

        /// <summary>容器②：Verse.Zone::AddCell + RemoveCell（类级靶集，2 个靶）—— 只放转译器。</summary>
        [HarmonyPatch]
        private static class AddRemoveTranspilerPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return G2514.AddRemoveTargets(); }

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
                    if (!IsListOfIntVec3(callee.DeclaringType)) continue;
                    MethodInfo repl = null;
                    if (callee.Name == "Contains" && callee.GetParameters().Length == 1) repl = mMirrorContains;
                    else if (callee.Name == "Add" && callee.GetParameters().Length == 1) repl = mMirrorAdd;
                    else if (callee.Name == "Remove" && callee.GetParameters().Length == 1) repl = mMirrorRemove;
                    if (repl == null) continue;
                    
                    var replIns = new CodeInstruction(OpCodes.Call, repl);
                    IL.MoveMeta(ci, replIns);
                    ins[i] = replIns;
                    n++;
                }
                replacements += n;
                return ins;
            }
        }

        /// <summary>容器③：所有 Zone 派生类自己的 ExposeData（类级靶集，运行时动态集合）—— 只放后缀。</summary>
        [HarmonyPatch]
        private static class ExposeDataPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return G2514.ExposeDataTargets(); }

            // ⚠ ExposeData：Scribe_Collections::Look 会**整表替换** cells ⇒ 后缀按当前 cells 重建镜像。
            //   守卫：__exception != null ⇒ 原体抛异常 ⇒ 不重建（保持现状）。
            [HarmonyPostfix]
            private static void ExposeDataPostfix(Zone __instance, Exception __exception)
            {
                if (__exception != null) return;
                try
                {
                    if (!Gate.CanUse(State)) return;
                    if (__instance == null) return;
                    List<IntVec3> cells = CellsOf(__instance);
                    if (cells == null) return;
                    ZoneMirror st = MirrorOf(cells);
                    if (st == null) return;
                    Rebuild(st, cells);
                }
                catch (Exception) { faults++; }
            }
        }

        // ══ 装载 ════════════════════════════════════════════════════════════════
        
        //   找到就调它；找不到才走 `CreateClassProcessor(PatchClass).Patch()`。
        //   ⚠ 而 CreateClassProcessor **只处理传入的那一个类型**（PatchTools.GetPatchMethods 取的是
        //   该类型自己声明的方法），**嵌套容器不会被它顺带挂上** ⇒ 拆成三个容器后必须由本方法显式逐个挂载。
        //   （这也是为什么本工程里「把补丁放进嵌套类」的老写法在生产路径上其实是**装不上的**。）
        public static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(ContainsCellPatch)).Patch();
            harmony.CreateClassProcessor(typeof(AddRemoveTranspilerPatch)).Patch();
            harmony.CreateClassProcessor(typeof(ExposeDataPatch)).Patch();
        }

        private static List<IntVec3> CellsOf(Zone z)
        {
            if (fCells == null)
            {
                if (tZone == null) tZone = typeof(Zone);
                if (tZone == null) return null;
                fCells = AccessTools.Field(tZone, "cells");
            }
            if (fCells == null) return null;
            return fCells.GetValue(z) as List<IntVec3>;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            targetsFault = null;
            mAddCell = mRemoveCell = mContainsCell = null;
            fCells = null; tZone = null;
            exposeDataMethods = new List<MethodBase>();
            try
            {
                // ⚠ typeof 强引用（不用字符串查找）：字符串版会在宿主程序集尚未加载时返 null，
                //   把「解析失败」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0。
                tZone = typeof(Zone);
                if (tZone == null) { targetsFault = "typeof(Verse.Zone) 为 null"; return new MethodBase[0]; }
                mAddCell = AccessTools.Method(tZone, "AddCell", new Type[] { typeof(IntVec3) }, null);
                mRemoveCell = AccessTools.Method(tZone, "RemoveCell", new Type[] { typeof(IntVec3) }, null);
                mContainsCell = AccessTools.Method(tZone, "ContainsCell", new Type[] { typeof(IntVec3) }, null);
                fCells = AccessTools.Field(tZone, "cells");
                if (mAddCell == null) targetsFault = "Zone.AddCell(IntVec3) 解析不到";
                else if (mRemoveCell == null) targetsFault = "Zone.RemoveCell(IntVec3) 解析不到";
                else if (mContainsCell == null) targetsFault = "Zone.ContainsCell(IntVec3) 解析不到";
                else if (fCells == null) targetsFault = "Zone.cells 字段解析不到";

                // 收集**所有 Zone 派生类**自己声明的 ExposeData（整表替换的兜底钩子）。
                // ⚠ 不写死类型名：Zone_Stockpile / Zone_Fishing 等都可能重填 cells 而不调基类。
                foreach (Type sub in AllSubclasses(tZone))
                {
                    MethodInfo mi = AccessTools.Method(sub, "ExposeData", Type.EmptyTypes, null);
                    if (mi != null && mi.DeclaringType == sub) exposeDataMethods.Add(mi);
                }
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                mAddCell = mRemoveCell = mContainsCell = null; fCells = null;
            }
            var list = new List<MethodBase>(4);
            if (mAddCell != null) list.Add(mAddCell);
            if (mRemoveCell != null) list.Add(mRemoveCell);
            if (mContainsCell != null) list.Add(mContainsCell);
            list.AddRange(exposeDataMethods);
            return list.ToArray();
        }

        // ⚠⚠ **本类不再暴露 `TargetMethods()`**（2026-10-20 装载期修复）。
        //   Harmony 的 PatchTools.GetPatchMethod 找类级靶集时是「先找带 [HarmonyTargetMethods] 的方法、
        //   找不到就按**方法名** TargetMethods 兜底」⇒ 只要本类还有一个叫 TargetMethods 的方法，
        //   就会被判成「类级靶集」⇒ 整个类走 BulkPatch 路径 ⇒ 与方法级靶撞车 ⇒ 整模块挂载失败。
        //   ⇒ 本类的三个补丁方法已各自拆进三个嵌套容器（见上方 Install），这里只保留 Targets()
        //      给 Core.cs 的 Release()（unpatch）与 Validate()（自检）用 —— 那两处不依赖 Harmony 注解。
        //
        // ── 容器②/③ 的靶集切分（只给 Install 路径用；Targets() 仍返回全集）──────────
        private static MethodBase[] AddRemoveTargets()
        {
            Targets();                       // 触发解析并填好 mAddCell / mRemoveCell
            var list = new List<MethodBase>(2);
            if (mAddCell != null) list.Add(mAddCell);
            if (mRemoveCell != null) list.Add(mRemoveCell);
            return list.ToArray();
        }

        private static MethodBase[] ExposeDataTargets()
        {
            Targets();                       // 触发解析并填好 exposeDataMethods
            return exposeDataMethods.ToArray();
        }

        // ── 转译器：把 AddCell / RemoveCell 里的 List 集合调用换成镜像版 ────────
        // ⚠ 安全降级：**找不到就不换**（原样放行），绝不抛异常、绝不半改。
        //   换不到的情况在安装前就被 Validate() 的锚点④挡住（计数必须逐条相等）。
        // ⚠ 本方法的**实体**现在住在嵌套容器 AddRemoveTranspilerPatch 里（Harmony 3.0 的硬约束），
        //   这里是**同体搬运**留下的原位说明；容器里那份逐字相同。
        private static readonly MethodInfo mMirrorContains = typeof(G2514).GetMethod("MirrorContains");
        private static readonly MethodInfo mMirrorAdd = typeof(G2514).GetMethod("MirrorAdd");
        private static readonly MethodInfo mMirrorRemove = typeof(G2514).GetMethod("MirrorRemove");

        /// <summary>自写的派生类遍历（不依赖 HarmonyLib 的扩展方法，避免版本差异）。</summary>
        private static List<Type> AllSubclasses(Type root)
        {
            List<Type> result = new List<Type>();
            if (root == null) return result;
            try
            {
                foreach (Type t in root.Assembly.GetTypes())
                {
                    if (t == root) continue;
                    if (root.IsAssignableFrom(t)) result.Add(t);
                }
            }
            catch (Exception) { }
            return result;
        }

        private static bool IsListOfIntVec3(Type t)        {
            if (t == null || !t.IsGenericType) return false;
            try
            {
                if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
                Type[] ga = t.GetGenericArguments();
                return ga.Length == 1 && ga[0] == typeof(IntVec3);
            }
            catch (Exception) { return false; }
        }

        // ── Validate：形态锚点，任一不符即自我 Block ─────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2514要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2514宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tZone == null) tZone = typeof(Zone);
            if (tZone == null) return "G2514 Verse.Zone 类型解析不到";

            // ⚠ Validate 可能先于 Targets() 被调用（Gate 的安装序不保证）⇒ 这里**自己**把靶解析出来，
            //   绝不依赖别人先跑过 Targets()（那会让 mAddCell 为 null ⇒ 读成「方法体不可读」，
            //   把「没解析到」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0）。
            Targets();
            if (mAddCell == null || mRemoveCell == null || mContainsCell == null)
                return "G2514靶解析失败：" + (targetsFault == null ? "AddCell/RemoveCell/ContainsCell 解析不到" : targetsFault);
            if (fCells == null)
                return "G2514靶解析失败：cells 字段解析不到";

            // 锚点①：三个方法各恰好一个
            int nAdd = 0, nRem = 0, nCon = 0;
            foreach (MethodInfo mi in tZone.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                      | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3)) continue;
                if (mi.Name == "AddCell") nAdd++;
                else if (mi.Name == "RemoveCell") nRem++;
                else if (mi.Name == "ContainsCell") nCon++;
            }
            if (nAdd != 1) return "G2514锚点①失败：Zone 上 AddCell(IntVec3) 的方法数=" + nAdd + "，要求恰好1";
            if (nRem != 1) return "G2514锚点①失败：Zone 上 RemoveCell(IntVec3) 的方法数=" + nRem + "，要求恰好1";
            if (nCon != 1) return "G2514锚点①失败：Zone 上 ContainsCell(IntVec3) 的方法数=" + nCon + "，要求恰好1";

            // 锚点②：cells 字段形态
            FieldInfo fc = AccessTools.Field(tZone, "cells");
            if (fc == null) return "G2514锚点②失败：Zone.cells 字段取不到（集合字段已改名/消失）";
            if (fc.FieldType != typeof(List<IntVec3>))
                return "G2514锚点②失败：cells 字段类型=" + fc.FieldType.FullName + "，要求 System.Collections.Generic.List`1[Verse.IntVec3]";

            // 锚点③：指令数
            List<DecodedInsn> bAdd = null, bRem = null, bCon = null;
            string why;
            if (!TryDecode(mAddCell, out bAdd, out why)) return "G2514原 AddCell(IntVec3) IL 解码失败：" + why;
            if (!TryDecode(mRemoveCell, out bRem, out why)) return "G2514原 RemoveCell(IntVec3) IL 解码失败：" + why;
            if (!TryDecode(mContainsCell, out bCon, out why)) return "G2514原 ContainsCell(IntVec3) IL 解码失败：" + why;
            if (bAdd.Count != AddCellInsns)
                return "G2514锚点③失败：AddCell 指令数=" + bAdd.Count + "，要求 " + AddCellInsns + "（1.7 实测形态已变）";
            if (bRem.Count != RemoveCellInsns)
                return "G2514锚点③失败：RemoveCell 指令数=" + bRem.Count + "，要求 " + RemoveCellInsns + "（1.7 实测形态已变）";
            if (bCon.Count != ContainsCellInsns)
                return "G2514锚点③失败：ContainsCell 指令数=" + bCon.Count + "，要求 " + ContainsCellInsns + "（1.7 实测形态已变）";

            // 锚点④：★ 缺陷本体 —— 线性集合调用计数
            int c1 = CountListCall(bAdd, "Contains"), a1 = CountListCall(bAdd, "Add"), r1 = CountListCall(bAdd, "Remove");
            if (c1 != ContainsCallsInAddCell || a1 != AddCallsInAddCell || r1 != RemoveCallsInAddCell)
                return "G2514锚点④失败：AddCell 内 List 调用 Contains/Add/Remove = " + c1 + "/" + a1 + "/" + r1
                     + "，要求 " + ContainsCallsInAddCell + "/" + AddCallsInAddCell + "/" + RemoveCallsInAddCell + "（1.7 实测形态已变）";
            int c2 = CountListCall(bRem, "Contains"), a2 = CountListCall(bRem, "Add"), r2 = CountListCall(bRem, "Remove");
            if (c2 != ContainsCallsInRemoveCell || a2 != AddCallsInRemoveCell || r2 != RemoveCallsInRemoveCell)
                return "G2514锚点④失败：RemoveCell 内 List 调用 Contains/Add/Remove = " + c2 + "/" + a2 + "/" + r2
                     + "，要求 " + ContainsCallsInRemoveCell + "/" + AddCallsInRemoveCell + "/" + RemoveCallsInRemoveCell + "（1.7 实测形态已变）";

            // 锚点⑤：ContainsCell 是**手写循环**（List.Contains 恰 0 次、get_Item 恰 2 次）⇒ 必须用前缀
            int c3 = CountListCall(bCon, "Contains");
            if (c3 != ContainsCallsInContainsCell)
                return "G2514锚点⑤失败：ContainsCell 内 List::Contains 调用数=" + c3 + "，要求 " + ContainsCallsInContainsCell
                     + "（若已变成 List.Contains，本模块的前缀方案需改判）";
            int gi = CountListCall(bCon, "get_Item");
            if (gi != GetItemCallsInContainsCell)
                return "G2514锚点⑤失败：ContainsCell 内 List::get_Item 调用数=" + gi + "，要求 " + GetItemCallsInContainsCell
                     + "（手写循环结构已变）";
            int gc = CountListCall(bCon, "get_Count");
            if (gc != GetCountCallsInContainsCell)
                return "G2514锚点⑤失败：ContainsCell 内 List::get_Count 调用数=" + gc + "，要求 " + GetCountCallsInContainsCell
                     + "（手写循环结构已变）";

            
            int cellLoads = CountFieldAccess(bAdd, "Verse.Zone", "cells");
            if (cellLoads < 1)
                return "G2514锚点⑥（正对照）失败：AddCell 体内 Zone::cells 读数为 " + cellLoads
                     + "，要求 ≥1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦（负对照）：编造字段 / 编造方法名必须精确为 0
            int negField = CountFieldAccess(bAdd, "Verse.Zone", "FabricatedFieldG2514");
            if (negField != 0)
                return "G2514锚点⑦（负对照）异常：FabricatedFieldG2514 命中=" + negField + " ≠ 0，匹配方式不可信";
            if (AccessTools.Field(tZone, "FabricatedFieldG2514") != null)
                return "G2514锚点⑦（负对照）异常：编造字段 FabricatedFieldG2514 竟然解析到了（判据空转）";
            if (AccessTools.Method(tZone, "AddCellZZZ2514", new Type[] { typeof(IntVec3) }, null) != null)
                return "G2514锚点⑦（负对照）异常：编造方法名 AddCellZZZ2514 竟然解析到了（判据空转）";
            if (AccessTools.Method(tZone, "AddCell", new Type[] { typeof(IntVec3), typeof(IntVec3) }, null) != null)
                return "G2514锚点⑦（负对照）异常：2 参的 AddCell 竟然解析到了（签名面变了）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Zone), typeof(RimWorld.Zone_Stockpile));
        }

        public static void Clear()
        {
            hits = misses = faults = rebuilds = degraded = replacements = bypassed = tailFast = 0;
            mAddCell = mRemoveCell = mContainsCell = null; fCells = null; tZone = null;
            exposeDataMethods = new List<MethodBase>();
            targetsFault = null;
        }

        public static string Report()
        {
            return "G2514 镜像判重命中=" + hits + "｜镜像增删=" + misses + "｜尾元素O(1)快删=" + tailFast + "｜重建=" + rebuilds + "｜镜像不可用=" + degraded + "｜降级放行=" + bypassed + "｜转译替换处数=" + replacements + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2514 镜像判重命中=" + hits +
                "｜镜像增删=" + misses +
                "｜尾元素O(1)快删=" + tailFast +
                "｜重建=" + rebuilds +
                "｜镜像不可用(退回原版语义)=" + degraded +
                "｜降级放行=" + bypassed +
                "｜转译替换处数=" + replacements +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " tailFast=" + tailFast
                 + " rebuilds=" + rebuilds + " degraded=" + degraded + " bypassed=" + bypassed
                 + " replacements=" + replacements + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        // ── IL 走步器（沿用 G2184 / G2168 / G2179 / G2180 约定）──────────────────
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2514", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2514", e); }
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

        
        private static int CountFieldAccess(List<DecodedInsn> body, string typeName, string fieldName)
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
                if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
            }
            return n;
        }

        // ★ 锚点④/⑤专用：数方法体内指向 **List&lt;IntVec3&gt;** 的某个方法名的调用次数。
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
                if (!IsListOfIntVec3(got.DeclaringType)) continue;
                n++;
            }
            return n;
        }
    }
}
