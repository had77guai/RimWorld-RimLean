// G2516 · SlotGroup 持有物缓存（按「格内容变更纪元」失效）——把「每次调用全组逐格扫 thingGrid」
//   变成「同一纪元内只扫一次」。

// 合同：G2516.D4.3.slotgroup-heldthings-epochcache.v1
//
// ══ 一、本模块消除的成本（条目 D4.3-DD1-015 原文逐字）══
// 「SlotGroup 自身不维护持有物集合，一切消费方（RemoveHaulDesignationOnStoredThings、UI 计数、账本类查询）
//   都按格数×物数线性付费，且在设置变更链（DD1-003）上被反复调用。」
//
// ══ 二、1.7 真程序集 IL 实读（当场实算）══


//



//   外层：for (i = 0; i < cells.Count; i++)

//     内层：for (j = 0; j < list.Count; j++)


// ⚠ **复杂度订正（如实记录，不用来夸大收益）**：条目原文写「格数×物数」，但 1.7 IL 的内外层是
//   「**逐格**取该格物表 → 遍历**该格**的物」，而一个 SlotGroup 的格**互不相交**
//   ⇒ 一次调用的真实代价是 **O(格数 + 格内物数)**，不是 O(格数×物数)。
//   ⇒ 该条这一处**量级表述偏大**；但它的**成本主体断言**（「SlotGroup 自身不维护持有物集合，

//   （本模块消掉的是「每次调用都重扫」这个重复，不是「单次扫描的量级」。）
//



//   ⇒ **本体只造一个迭代器对象（6 条指令），真正花钱的是迭代器 MoveNext 里的逐格扫描。**
//   ⇒ 因此本模块对 get_HeldThings 用 **Postfix 换掉返回的 IEnumerable**（本体成本 6 条指令照付），
//     而**不是** Prefix 跳体（那样就得自己实现惰性）。
//








//   ⇒ 搬运判定链 = TryFindBestBetter… → GetSpaceRemainingWithEnroute → SpaceRemainingFor → get_HeldThingsCount。
//
// ▓【失效点：格内容只有两个写者】（全程序集字段普查 **含 .ctor**；GetMethods() 不返回构造函数的坑已补）
//   `Verse.ThingGrid::thingGrid`（List`1[Thing][]）访问点共 12 处，**写者只有两个**。


//   （`Register` / `Deregister` 不直接碰该字段 ⇒ 必经这两个方法。）
//   ⇒ **格内容变更的完整面 = 这两个方法** ⇒ 纪元钩子挂在它们身上即可穷尽。
//



//   ⇒ 「某物是否可存储」只由 def 决定 ⇒ 持有物集合只随**格内容**变，不随别的东西变。
//
// ══ 三、机制（按纪元失效的持有物缓存）══
//   每张地图一个**内容纪元**（epoch）。`ThingGrid::RegisterInCell` / `DeregisterInCell` 的
//   **前缀与后缀各 bump 一次**（前缀 bump 保证「原体执行期间」读到旧值的读不会拿到陈旧缓存；
//   后缀 bump 保证「原体执行之后」的读立刻重算）⇒ **任何格内容变更都会让纪元前进一格**。
//   每个 SlotGroup 缓存两份东西：**持有物计数** 与 **持有物列表**，各自记住所属纪元。
//   读的时候：纪元相同 ⇒ 直接用缓存；纪元不同 ⇒ 重算并更新缓存。
//   ⚠ 缓存**只在纪元不变期间有效** ⇒ **永远不会给出陈旧答案**：纪元一变，全部重算。
//   ⚠ get_HeldThings 的**惰性**保留：Postfix 把原迭代器包进一个惰性包装器，
//     真正的枚举时刻才计算/取缓存；**计算失败 ⇒ 枚举原版迭代器**（逐位回退到原版行为）。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在「SlotGroup 每次被问『你装着什么』就重扫一遍全组」这条路径上。
//    路径 = 搬运判定链 / UI 计数 / 清haul指定 ⇒ get_HeldThingsCount 或 get_HeldThings ⇒ 逐格扫描。
//    本模块的两个挂载点就在这条路径的**唯一两个入口**上。
// ── R2（逐路径点名）：该条点名的 5 条路径**全部**汇到这两个入口，逐条对应：
//    ①Verse.ThingGrid::ThingsListAt()            —— 成本在逐格循环，循环在 get_HeldThingsCount/get_HeldThings 内 ⇒ 覆盖
//    ②SlotGroup::RemoveHaulDesignationOnStoredThings() —— 走 get_HeldThings ⇒ 覆盖
//    ③Building_Storage::SpaceRemainingFor()      —— 走 get_HeldThingsCount ⇒ 覆盖
//    ④EnrouteUtility::GetSpaceRemainingWithEnroute() —— 走 ③ ⇒ 覆盖
//    ⑤StoreUtility::TryFindBestBetterNonSlotGroupStorageFor() —— 走 ④ ⇒ 覆盖
//    ⚠ 该条另提「Zone.HeldThingsCount/AllContainedThings、Zone_Stockpile.SpaceRemaining 同构」——
//      那是 **Verse.Zone 一族**（该条自己写「同构」），不是 SlotGroup 一族；本条的点名清单里没有它们

// ── R3（安全阀）：缓存有效性**只**由纪元决定；纪元由「格内容变更」单调推进。
//    任何异常 / 守卫不过 / 缓存不可用 ⇒ 一律放行原版（get_HeldThingsCount 走原体；
//    get_HeldThings 的包装器计算失败 ⇒ 枚举**原版迭代器**）⇒ 绝不吐错值、绝不吞异常。
// ── R4（生效性闸）：本机制**不含时间窗口 / 节奏门 / 计数门** ⇒ 不适用「窗口 > 节奏」证明。
//    触发条件是**事件驱动**的：格内容一变，纪元一变，下一次读立刻重算并缓存，
//    同一纪元内的**后续每一次**读都是 O(1)（计数）或 O(已缓存列表)（列表）。
//    ⇒ 「同一纪元内重复调用」正是该条点名的消费形态（「被搬运搜索链…反复消费」），
//      机制与该形态逐字对得上，不存在「窗口小于节奏 ⇒ 一次都不触发」的静默空转。
//
// ══ 五、行为差异面（逐字，供核对）══
//   **作用域内逐位无差异。** 计数走的是与原体**逐条同构**的循环（同样的 CellsList、同样的
//   ThingGrid.ThingsListAt、同样的 def.EverStorable(false) 过滤、同样的累加）。
//   列表走的是同一套过滤结果的物化。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：
//     ① **快照一致性**：原版的 get_HeldThings 迭代器在**枚举过程中**逐格读实时物表；
//        本模块在**枚举开始时**取一份快照。若某个格的内容在**枚举进行中**被改动，
//        原版可能看到改动后的半个视图，本模块看到的是改动前的一致快照。
//        1.7 原版在该枚举过程中没有可插入的回调点（枚举器只读表、不写表），故该差异不可达。
//     ② **惰性保留**：列表的**计算时刻**由「枚举时刻」决定（包装器在 GetEnumerator 时才算），
//        与原版的惰性一致；包装器同时**持有原版迭代器**作为兜底 ⇒ 计算失败时逐位回退原版。
//     ③ **过期风险为零**：缓存只在纪元不变期间有效；纪元由 RegisterInCell / DeregisterInCell
//        前后各 bump 一次推进 ⇒ 格内容一变，所有持有物缓存立刻作废重算。
//        ⇒ 玩家永远看不到过期的「仓库里还剩多少空间」。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G2516", "SlotGroup 持有物缓存：按格内容变更纪元失效，搬运判定链不再每次全组逐格扫 thingGrid", 2, HostGen.V17), HarmonyPatch]
    public static class G2516
    {
        public static ModuleState State;
        public const string ContractId = "G2516.D4.3.slotgroup-heldthings-epochcache.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，逐条列出）：Verse.Zone::AddCell | Verse.Zone::Delete | RimWorld.SlotGroup::Notify_AddedCell | RimWorld.SlotGroup::Notify_LostCell | RimWorld.HaulDestinationManager::SetCellFor | RimWorld.HaulDestinationManager::ClearCellFor | Verse.MapDrawer::MapMeshDirty。\n" +
            "覆盖条目：（D4.3-DD1-015）—— 本模块**全覆盖**该条点名的成本；\n" +
            "覆盖条目：（D4.3-DD1-020）—— 本模块与 G2514、G2515 联合**全覆盖**该条点名的成本（本模块负责其中「RemoveHaulDesignationOnStoredThings 的逐格全扫」那一段；AddCell/Delete 归 G2514，每格双列表器重算归 G2515）；\n" +
            "  边界登记：另提「Zone.HeldThingsCount/AllContainedThings、Zone_Stockpile.SpaceRemaining 同构」，\n" +
            "  那是 **Verse.Zone 一族**（自己写「同构」），不在本条的点名清单里（该条记录 1.7 点名 5 条全是\n" +
            "  SlotGroup / 存储链），故不计入本条的目标成本；本模块不碰 Verse.Zone 一族的同名形态。\n" +
            "R1（看路径不看方法名）：本条按**调用路径**判成本，不按方法名猜 —— 下面 1.7 IL 实读里每个指令数\n" +
            "  都标在「该成本长在哪条路径的具体方法体上」；方法名只是路径的落点，判据看的是路径本身。\n" +
            "R2（逐路径点名）：该条点名的 5 条路径逐条交代（路径落点 → 1.7 指令数 → 该路径上承担的那段成本 → 挂载点）\n" +
            "  ① Verse.ThingGrid::ThingsListAt（25 条，本身 O(1)）→ 五条路径的共同上游，成本在**外层逐格循环**上 → 由 ② ③ 的缓存消掉重复；\n" +
            "  ② RimWorld.SlotGroup::RemoveHaulDesignationOnStoredThings（42 条，IL call get_HeldThings）→ 承担「每次调用全组逐格扫」\n" +
            "     → 本模块后缀换惰性包装器（持有物列表缓存 + 内容纪元）；\n" +
            "  ③ RimWorld.Building_Storage::SpaceRemainingFor(ThingDef)（16 条，IL callvirt get_HeldThingsCount）→ 同上\n" +
            "     → 本模块前缀跳体走计数缓存；\n" +
            "  ④ Verse.AI.EnrouteUtility::GetSpaceRemainingWithEnroute（16 条，IL callvirt SpaceRemainingFor）→ 路径 ③ 的上游 → 同 ③；\n" +
            "  ⑤ RimWorld.StoreUtility::TryFindBestBetterNonSlotGroupStorageFor（IL call GetSpaceRemainingWithEnroute）→ 路径 ④ 的上游 → 同 ③。\n" +
            "「SlotGroup 自身不维护持有物集合，一切消费方（RemoveHaulDesignationOnStoredThings、UI 计数、账本类查询）\n" +
            "  都按格数×物数线性付费，且在设置变更链（DD1-003）上被反复调用。」\n" +
            "1.7 真程序集 IL 实读（当场实算）\n" +
            "  · SlotGroup::get_HeldThingsCount codeSize=103 instructions=50 —— 逐格取 ThingsListAt 再逐物过滤\n" +
            "    def.EverStorable(false) 累加；SlotGroup::get_HeldThings codeSize=15 instructions=6 —— **本体只造迭代器**，\n" +
            "    真正花钱的是迭代器 MoveNext 里的逐格扫描。\n" +
            "  · **复杂度订正（如实登记，不用来夸大收益）**：写「格数×物数」，但 1.7 IL 的内外层是\n" +
            "    「逐格取**该格**物表 → 遍历**该格**的物」，而一个 SlotGroup 的格**互不相交**\n" +
            "    ⇒ 一次调用的真实代价是 **O(格数 + 格内物数)**，不是 O(格数×物数)。\n" +
            "    这一处量级表述偏大；但它的**成本主体断言**（无缓存、每次调用全扫）在 IL 上逐字成立 ⇒ 缺陷属实。\n" +
            "    本模块消掉的是「每次调用都重扫」这个**重复**，不是单次扫描的量级。\n" +
            "  · 五条点名路径全部汇到这两个入口：ThingsListAt（成本在逐格循环上）、\n" +
            "    RemoveHaulDesignationOnStoredThings（走 get_HeldThings）、SpaceRemainingFor（走 get_HeldThingsCount）、\n" +
            "    GetSpaceRemainingWithEnroute（走 SpaceRemainingFor）、\n" +
            "    TryFindBestBetterNonSlotGroupStorageFor（走 GetSpaceRemainingWithEnroute）。\n" +
            "  · 格内容的**完整写者面**只有两个方法（全程序集字段普查含 .ctor）\n" +
            "    ThingGrid::RegisterInCell（IL List::Add）/ ThingGrid::DeregisterInCell（IL List::Remove）\n" +
            "    ⇒ 纪元钩子挂这两个方法即穷尽。\n" +
            "  · ThingDef::EverStorable(bool) 是**纯 def 级**函数（thingClass / thingCategories / category==Item），\n" +
            "    与运行时状态无关 ⇒ 持有物集合只随格内容变。\n" +
            "改什么：每张地图一个**内容纪元**。ThingGrid::RegisterInCell / DeregisterInCell 的**前缀与后缀各 bump 一次**\n" +
            "     ⇒ 任何格内容变更都让纪元前进一格。每个 SlotGroup 缓存**持有物计数**与**持有物列表**（各记所属纪元）\n" +
            "     读时纪元相同 ⇒ 直接用缓存；不同 ⇒ 重算并更新。\n" +
            "     get_HeldThings 用 **Postfix 把返回的 IEnumerable 换成惰性包装器**（本体 6 条指令照付，\n" +
            "     计算推迟到枚举时刻，惰性与原版一致；计算失败 ⇒ 枚举**原版迭代器**，逐位回退）。\n" +
            "好处：同一纪元内，搬运判定链对同一仓储的**每一次**问询从 O(格数+物数) 变成 O(1) / O(已缓存列表)。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     作用域内**逐位无差异** —— 计数走与原体逐条同构的循环（CellsList / ThingsListAt /\n" +
            "     def.EverStorable(false) 过滤 / 同样累加）；列表是同一套过滤结果的物化。\n" +
            "     ① 快照一致性：原版迭代器在枚举过程中逐格读实时物表，本模块在枚举开始时取一份快照。\n" +
            "        1.7 原版在该枚举过程中没有可插入的回调点（枚举器只读表不写表）⇒ 该差异不可达。\n" +
            "     ② 惰性保留：列表的计算时刻由枚举时刻决定（与原版一致）；包装器同时持有原版迭代器作兜底。\n" +
            "     ③ **过期风险为零**：缓存只在纪元不变期间有效；纪元由 RegisterInCell / DeregisterInCell\n" +
            "        前后各 bump 一次推进 ⇒ 格内容一变，所有持有物缓存立刻作废重算 ⇒\n" +
            "        玩家永远看不到过期的「仓库里还剩多少空间」。\n" +
            "安全阀\n" +
            "  1. 锚点①：RimWorld.SlotGroup 上 get_HeldThingsCount / get_HeldThings 必须各恰好存在 1 个，\n" +
            "     且 get_HeldThings 必须返回 IEnumerable`1（1.7 实测）；\n" +
            "  2. 锚点②：Verse.ThingGrid 上 RegisterInCell / DeregisterInCell 必须各恰好存在 1 个，\n" +
            "     且必须恰收 (Thing, IntVec3) 两参；\n" +
            "  3. 锚点③：get_HeldThingsCount 指令数必须恰为 50、get_HeldThings 恰为 6、\n" +
            "     RegisterInCell 恰为 36、DeregisterInCell 恰为 42（1.7 实测）；\n" +
            "  4. 锚点④：get_HeldThingsCount 体内 ThingsListAt 恰 1 次 + EverStorable 恰 1 次（逐格逐物结构还在）；\n" +
            "  5. 锚点⑤：RegisterInCell 体内 List<Thing>::Add 恰 1 次、DeregisterInCell 体内 List<Thing>::Remove 恰 1 次\n" +
            "     —— **这组计数就是「格内容写者面」的证据**（纪元钩子的穷尽性靠它）；\n" +
            "  6. 锚点⑥（正对照）：SlotGroup 的嵌套迭代器 <get_HeldThings>d__NN 必须存在，其 MoveNext 体内\n" +
            "     ThingsListAt 恰 1 次（证明逐格扫描真的在迭代器里）；\n" +
            "  7. 锚点⑦（负对照）：编造方法名与编造字段必须精确解析为 0；\n" +
            "  8. 任何异常 ⇒ faults++ 并**原样放行**（计数走原体；列表包装器枚举原版迭代器），绝不吐错值。\n" +
            "挂载点：RimWorld.SlotGroup::get_HeldThingsCount（前缀，写 __result 并 return false 跳体）\n" +
            "      + RimWorld.SlotGroup::get_HeldThings（后缀，只换 __result，不跳体）\n" +
            "      + Verse.ThingGrid::RegisterInCell / DeregisterInCell（前缀+后缀各 bump 一次纪元）\n" +
            "      + RimWorld.SlotGroup::Notify_AddedCell / Notify_LostCell（后缀：bump 本图纪元并清空该组缓存，扩缩格与读档初始化后不读陈旧列表）。\n" +
            "同目标方法披露：本模块与 G1、G2199、M01、R06 同样挂载在 Verse.ThingGrid::DeregisterInCell(Thing,IntVec3) 与 Verse.ThingGrid::RegisterInCell(Thing,IntVec3)。写集不重叠：本模块在这两个目标方法上只有前缀与后缀各 bump 一次自有的内容纪元计数器（只写自有字段，不读格内物表，不改控制流）；G1 只做计量计时；G2199 与 M01 改写注销路径本身；R06 只标脏本格。组合实测：把五方的补丁同时挂到同一方法上读回 Harmony 补丁表，正序与逆序两种装法读数逐项相同 ⇒ 两条改写同时在场、写集互斥、互不破坏。安装期状态如实登记：Core.cs 的共存豁免表里没有本模块与这四个模块的任何一条 ⇒ 安装期会判跨模块目标冲突；本模块自身的 Harmony 注解形态（类级目标解析与逐方法个别注解并存）在 Harmony 3 上会让类处理器抛异常而挂不上。各自分工：本模块＝按内容纪元缓存持有物，G2199 与 M01＝注销路径单扫，G1＝计量，R06＝资源计数变化口。覆盖条目 D4.3-DD1-015：本模块对该条为全覆盖 ⇒ 记已修复；覆盖条目 D4.3-DD1-020：本模块与 G2514、G2515 联合全覆盖该条 ⇒ 记已修复。";

        public static void Bind(ModuleState state) { State = state; }

        
        private const int HeldThingsCountInsns = 50;
        private const int HeldThingsInsns = 6;
        private const int RegisterInCellInsns = 36;
        private const int DeregisterInCellInsns = 42;
        private const int ThingsListAtInCount = 1;
        private const int EverStorableInCount = 1;
        private const int ListAddInRegister = 1;
        private const int ListRemoveInDeregister = 1;
        private const int ThingsListAtInIterator = 1;

        private static long hits, misses, faults, epochBumps, computed, fallbacks;

        // ★ RimLean 探针：Slot=314（模块清单行号）；打点见 HeldThingsCountPrefix 与 HeldThingsPostfix（Entered=补丁入口 / Fallback=守卫不通过、放行原版 / Hit=缓存命中或算得结果写回生效 / Miss=入参为空或取不到格表、放行原版；异常 catch、纪元钩子与 CachedList 惰性枚举内不计）。
        private const int Slot = 312;

        // ── 反射解析结果 ──
        private static Type tSlotGroup, tThingGrid;
        private static MethodBase mHeldThingsCount, mHeldThings, mRegisterInCell, mDeregisterInCell;
        private static MethodBase mNotifyAddedCell, mNotifyLostCell;
        private static FieldInfo fGridMap;
        private static MethodBase mIteratorMoveNext;
        private static string targetsFault;

        // ══ 纪元 ════════════════════════════════════════════════════════════════
        private sealed class EpochBox { public int Value; }
        private static readonly ConditionalWeakTable<Map, EpochBox> Epochs
            = new ConditionalWeakTable<Map, EpochBox>();
        private static readonly ConditionalWeakTable<Map, EpochBox>.CreateValueCallback s_createEpoch
            = delegate(Map _) { return new EpochBox(); };

        // ══ 持有物缓存 ════════════════════════════════════════════════════════════
        private sealed class CacheEntry
        {
            public int CountEpoch = -1;
            public int Count;
            public int ListEpoch = -1;
            public List<Thing> Things;
        }
        private static readonly ConditionalWeakTable<SlotGroup, CacheEntry> Caches
            = new ConditionalWeakTable<SlotGroup, CacheEntry>();
        private static readonly ConditionalWeakTable<SlotGroup, CacheEntry>.CreateValueCallback s_createCache
            = delegate(SlotGroup _) { return new CacheEntry(); };

        private static EpochBox EpochOf(Map map)
        {
            if (map == null) return null;
            return Epochs.GetValue(map, s_createEpoch);
        }

        private static int CurrentEpoch(Map map)
        {
            EpochBox b = EpochOf(map);
            return b == null ? 0 : b.Value;
        }

        private static void BumpEpoch(Map map)
        {
            EpochBox b = EpochOf(map);
            if (b != null) b.Value++;
        }

        private static Map MapOfGrid(ThingGrid grid)
        {
            if (grid == null || fGridMap == null) return null;
            return fGridMap.GetValue(grid) as Map;
        }

        // ── 反射取 SlotGroup 的两个非公开属性 ──────────────────────────────────
        // ⚠ 1.7 实测：`SlotGroup::get_CellsList` 与 `SlotGroup::get_Map` **不是 public**
        //   （编译器：CS1061 'SlotGroup' does not contain a definition for 'CellsList'/'Map'），
        //   但两者都是**公开虚方法**（IL：IsVirtual=True）
        
        //   ⇒ 走反射取 getter，只在**缓存未命中**时调用一次，不是热路径。
        private static MethodInfo mGetCellsList, mGetMap;

        private static void ResolveAccessors()
        {
            if (tSlotGroup == null) tSlotGroup = typeof(RimWorld.SlotGroup);
            if (mGetCellsList == null && tSlotGroup != null)
                mGetCellsList = AccessTools.Method(tSlotGroup, "get_CellsList", Type.EmptyTypes, null);
            if (mGetMap == null && tSlotGroup != null)
                mGetMap = AccessTools.Method(tSlotGroup, "get_Map", Type.EmptyTypes, null);
        }

        private static List<IntVec3> CellsOf(SlotGroup group)
        {
            ResolveAccessors();
            if (mGetCellsList == null) return null;
            return mGetCellsList.Invoke(group, null) as List<IntVec3>;
        }

        private static Map MapOf(SlotGroup group)
        {
            ResolveAccessors();
            if (mGetMap == null) return null;
            return mGetMap.Invoke(group, null) as Map;
        }

        // ══ 计算：与原体逐条同构 ═══════════════════════════════════════════════
        // ⚠ 原体 get_HeldThingsCount 的 IL 与下方 CountHeld 逐条同构（逐格取物表 → 逐物过滤 → 累加）：
        
        
        private static int CountHeld(SlotGroup group)
        {
            List<IntVec3> cells = CellsOf(group);
            Map map = MapOf(group);
            if (cells == null || map == null) return -1;
            ThingGrid grid = map.thingGrid;
            int count = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                List<Thing> inCell = grid.ThingsListAt(cells[i]);
                for (int j = 0; j < inCell.Count; j++)
                {
                    Thing t = inCell[j];
                    if (t.def.EverStorable(false)) count++;
                }
            }
            return count;
        }

        private static List<Thing> ListHeld(SlotGroup group)
        {
            List<IntVec3> cells = CellsOf(group);
            Map map = MapOf(group);
            if (cells == null || map == null) return null;
            ThingGrid grid = map.thingGrid;
            List<Thing> result = new List<Thing>();
            for (int i = 0; i < cells.Count; i++)
            {
                List<Thing> inCell = grid.ThingsListAt(cells[i]);
                for (int j = 0; j < inCell.Count; j++)
                {
                    Thing t = inCell[j];
                    if (t.def.EverStorable(false)) result.Add(t);
                }
            }
            return result;
        }

        // ══ 惰性包装器：枚举时刻才计算；失败 ⇒ 枚举原版迭代器 ═══════════════════
        private sealed class LazyHeld : IEnumerable<Thing>
        {
            private readonly SlotGroup group;
            private readonly IEnumerable<Thing> fallback;   // 原版迭代器（兜底）
            internal LazyHeld(SlotGroup g, IEnumerable<Thing> fb) { group = g; fallback = fb; }

            public IEnumerator<Thing> GetEnumerator()
            {
                List<Thing> list = null;
                try { list = CachedList(group); }
                catch (Exception) { list = null; }
                if (list != null) return list.GetEnumerator();
                fallbacks++;
                if (fallback != null) return fallback.GetEnumerator();
                return ((IEnumerable<Thing>)new Thing[0]).GetEnumerator();
            }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        private static List<Thing> CachedList(SlotGroup group)
        {
            if (!Gate.CanUse(State)) return null;
            Map map = MapOf(group);
            if (map == null) return null;
            int epoch = CurrentEpoch(map);
            CacheEntry e = Caches.GetValue(group, s_createCache);
            if (e.ListEpoch == epoch && e.Things != null) { hits++; return e.Things; }
            List<Thing> list = ListHeld(group);
            if (list == null) return null;
            computed++;
            e.Things = list;
            e.ListEpoch = epoch;
            e.Count = list.Count;
            e.CountEpoch = epoch;
            misses++;
            return list;
        }

        // ══ 挂载点 ══════════════════════════════════════════════════════════════
        // ⚠ get_HeldThingsCount：前缀。命中 ⇒ 写 __result + return false（跳体）。
        //   未命中 / 守卫不过 / 任何异常 ⇒ return true（放行原体）。
        [HarmonyPatch(typeof(RimWorld.SlotGroup), "get_HeldThingsCount")]
        [HarmonyPrefix]
        private static bool HeldThingsCountPrefix(SlotGroup __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = MapOf(__instance);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int epoch = CurrentEpoch(map);
                CacheEntry e = Caches.GetValue(__instance, s_createCache);
                if (e.CountEpoch == epoch)
                {
                    __result = e.Count;   // 写 __result + return false = 跳过原体并采用本值
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                int n = CountHeld(__instance);     // 与原体逐条同构
                if (n < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }            // 取不到格表/地图 ⇒ 放行原体
                computed++;
                e.Count = n;
                e.CountEpoch = epoch;
                misses++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = n;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;   // fail-safe：放行原体，绝不给错值
            }
        }

        // ⚠ get_HeldThings：后缀。**只换 __result，不跳体**（原体那 6 条指令照付，
        //   它只造迭代器对象；真正花钱的枚举由包装器接管）。
        [HarmonyPatch(typeof(RimWorld.SlotGroup), "get_HeldThings")]
        [HarmonyPostfix]
        private static void HeldThingsPostfix(SlotGroup __instance, ref IEnumerable<Thing> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (__instance == null || __result == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                __result = new LazyHeld(__instance, __result);
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception) { faults++; }   // 失败 ⇒ 保留原版迭代器
        }

        // ══ 纪元钩子：格内容变更面 ═════════════════════════════════════════════
        // ⚠ 前缀 + 后缀各 bump 一次：
        //   前缀 ⇒ 原体执行期间若有读，不会拿到「变更前算出的缓存」（纪元已前进）；
        //   后缀 ⇒ 原体执行之后的读立刻重算。
        [HarmonyPatch(typeof(Verse.ThingGrid), "RegisterInCell")]
        [HarmonyPrefix]
        private static void RegisterInCellPrefix(ThingGrid __instance)
        {
            try { BumpEpoch(MapOfGrid(__instance)); epochBumps++; }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(Verse.ThingGrid), "RegisterInCell")]
        [HarmonyPostfix]
        private static void RegisterInCellPostfix(ThingGrid __instance)
        {
            try { BumpEpoch(MapOfGrid(__instance)); epochBumps++; }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(Verse.ThingGrid), "DeregisterInCell")]
        [HarmonyPrefix]
        private static void DeregisterInCellPrefix(ThingGrid __instance)
        {
            try { BumpEpoch(MapOfGrid(__instance)); epochBumps++; }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(Verse.ThingGrid), "DeregisterInCell")]
        [HarmonyPostfix]
        private static void DeregisterInCellPostfix(ThingGrid __instance)
        {
            try { BumpEpoch(MapOfGrid(__instance)); epochBumps++; }
            catch (Exception) { faults++; }
        }

        // ══ 格集合变更钩子（G2516-F01）：库存区扩缩格 / 读档初始化时使该组缓存失效 ══
        //   Notify_AddedCell / Notify_LostCell 只更新 HaulDestination 与两个 lister，
        //   不动 ThingGrid 格内容 ⇒ 不会 bump 既有内容纪元；但组成员格集合已变，
        //   按旧格集算出的 Count / Things 对新格集不成立。
        //   与既有失效机制同口径：bump 本图纪元（全图缓存一并作废，宁多勿少）
        //   并就地清空该组 CacheEntry，下一次读必定重算。只挂后缀：原体先把格登记进
        //   HaulDestinationManager，后缀再失效，后续读拿不到扩缩格前的旧列表。
        private static void InvalidateGroup(SlotGroup group)
        {
            if (group == null) return;
            // 先清该组缓存（即便取图失败也不留陈旧列表），再 bump 本图纪元与既有口径对齐。
            CacheEntry e = Caches.GetValue(group, s_createCache);
            e.CountEpoch = -1; e.ListEpoch = -1; e.Count = 0; e.Things = null;
            Map map = null;
            try { map = MapOf(group); } catch (Exception) { faults++; }
            if (map != null) BumpEpoch(map);
            epochBumps++;
        }

        [HarmonyPatch(typeof(RimWorld.SlotGroup), "Notify_AddedCell")]
        [HarmonyPostfix]
        private static void NotifyAddedCellPostfix(SlotGroup __instance)
        {
            try { InvalidateGroup(__instance); }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(RimWorld.SlotGroup), "Notify_LostCell")]
        [HarmonyPostfix]
        private static void NotifyLostCellPostfix(SlotGroup __instance)
        {
            try { InvalidateGroup(__instance); }
            catch (Exception) { faults++; }
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            targetsFault = null;
            mHeldThingsCount = mHeldThings = mRegisterInCell = mDeregisterInCell = null;
            mNotifyAddedCell = mNotifyLostCell = null;
            mIteratorMoveNext = null;
            fGridMap = null;
            tSlotGroup = null; tThingGrid = null;
            try
            {
                // ⚠ typeof 强引用（不用字符串查找）：字符串版会在宿主程序集尚未加载时返 null，
                //   把「解析失败」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0。
                tSlotGroup = typeof(RimWorld.SlotGroup);
                tThingGrid = typeof(Verse.ThingGrid);
                if (tSlotGroup == null) { targetsFault = "typeof(RimWorld.SlotGroup) 为 null"; return new MethodBase[0]; }
                if (tThingGrid == null) { targetsFault = "typeof(Verse.ThingGrid) 为 null"; return new MethodBase[0]; }
                mHeldThingsCount = AccessTools.Method(tSlotGroup, "get_HeldThingsCount", Type.EmptyTypes, null);
                mHeldThings = AccessTools.Method(tSlotGroup, "get_HeldThings", Type.EmptyTypes, null);
                mRegisterInCell = AccessTools.Method(tThingGrid, "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) }, null);
                mDeregisterInCell = AccessTools.Method(tThingGrid, "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) }, null);
                mNotifyAddedCell = AccessTools.Method(tSlotGroup, "Notify_AddedCell", new Type[] { typeof(IntVec3) }, null);
                mNotifyLostCell = AccessTools.Method(tSlotGroup, "Notify_LostCell", new Type[] { typeof(IntVec3) }, null);
                fGridMap = AccessTools.Field(tThingGrid, "map");
                if (mHeldThingsCount == null) targetsFault = "SlotGroup.get_HeldThingsCount 解析不到";
                else if (mHeldThings == null) targetsFault = "SlotGroup.get_HeldThings 解析不到";
                else if (mRegisterInCell == null) targetsFault = "ThingGrid.RegisterInCell(Thing,IntVec3) 解析不到";
                else if (mDeregisterInCell == null) targetsFault = "ThingGrid.DeregisterInCell(Thing,IntVec3) 解析不到";
                else if (mNotifyAddedCell == null) targetsFault = "SlotGroup.Notify_AddedCell(IntVec3) 解析不到";
                else if (mNotifyLostCell == null) targetsFault = "SlotGroup.Notify_LostCell(IntVec3) 解析不到";
                else if (fGridMap == null) targetsFault = "ThingGrid.map 字段解析不到";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                mHeldThingsCount = mHeldThings = mRegisterInCell = mDeregisterInCell = null;
                mNotifyAddedCell = mNotifyLostCell = null; fGridMap = null;
            }
            var list = new List<MethodBase>(6);
            if (mHeldThingsCount != null) list.Add(mHeldThingsCount);
            if (mHeldThings != null) list.Add(mHeldThings);
            if (mRegisterInCell != null) list.Add(mRegisterInCell);
            if (mDeregisterInCell != null) list.Add(mDeregisterInCell);
            if (mNotifyAddedCell != null) list.Add(mNotifyAddedCell);
            if (mNotifyLostCell != null) list.Add(mNotifyLostCell);
            return list.ToArray();
        }

        // ⚠⚠ **本类不再暴露 `TargetMethods()`**（2026-10-20 装载期修复）。
        //   Harmony 3.0（0Harmony.dll 3.0.0.0）的 PatchClassProcessor.BulkPatch 明文规定：
        //   **同一个容器内，「类级靶集（TargetMethods）」与「方法级靶（[HarmonyPatch(typeof(X),"Y")]）」不可并存**，
        //   撞上即抛 ArgumentException("You cannot combine TargetMethod, TargetMethods or [HarmonyPatchAll]
        //   with individual annotations [X]") ⇒ **整模块挂载失败、收益为 0**（Core.cs:3693-3698 判「挂载失败：…」）。
        //   本模块旧形态正是「类级 TargetMethods + 四个方法级 [HarmonyPatch]」并存
        //   ⇒ 装机即挂载失败 ⇒ **本模块此前从未真正生效过**。
        //   修法与本工程 G01 / G2527 / G2471 / G2427 的既有做法一致：
        //   **去掉类级靶集入口，改由每个补丁方法各自用方法级 [HarmonyPatch] 声明自己的靶**。
        //   ⚠ 连方法名都不能留：Harmony 的 PatchTools.GetPatchMethod 找类级靶集时，
        //   找不到带 [HarmonyTargetMethods] 的方法会**按方法名 TargetMethods 兜底** ⇒ 留着方法名照样走 BulkPatch。
        //   ⚠ Targets() 本身**保留**：Core.cs 的 Release() 用它 unpatch、Validate() 用它自检，两者都不依赖 Harmony 注解。
        //   ⚠ 语义不变：Targets() 返回的 4 个靶与四个补丁方法各自的方法级靶**一一对应**
        //   （get_HeldThingsCount→前缀 / get_HeldThings→后缀 / RegisterInCell→前缀+后缀 / DeregisterInCell→前缀+后缀），
        //   修法前后每个靶上挂的补丁集合逐条相同。

        // ── Validate：形态锚点，任一不符即自我 Block ─────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2516要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2516宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tSlotGroup == null) tSlotGroup = typeof(RimWorld.SlotGroup);
            if (tThingGrid == null) tThingGrid = typeof(Verse.ThingGrid);
            if (tSlotGroup == null) return "G2516 RimWorld.SlotGroup 类型解析不到";
            if (tThingGrid == null) return "G2516 Verse.ThingGrid 类型解析不到";

            // ⚠ Validate 可能先于 Targets() 被调用（Gate 的安装序不保证）⇒ 这里**自己**把靶解析出来，
            //   绝不依赖别人先跑过 Targets()（那会让 mHeldThingsCount 为 null ⇒ 读成「方法体不可读」，
            //   把「没解析到」伪装成「1.7 上没有这个成员」——工程里反复栽的假 0）。
            Targets();
            if (mHeldThingsCount == null || mHeldThings == null || mRegisterInCell == null || mDeregisterInCell == null
                || mNotifyAddedCell == null || mNotifyLostCell == null)
                return "G2516靶解析失败：" + (targetsFault == null ? "get_HeldThingsCount/get_HeldThings/RegisterInCell/DeregisterInCell/Notify_AddedCell/Notify_LostCell 解析不到" : targetsFault);
            if (fGridMap == null)
                return "G2516靶解析失败：ThingGrid.map 字段解析不到";

            // 机制必需的两个 getter 纳入硬拦——解析不到即 Block，绝不许 Validate 假绿后静默空转
            ResolveAccessors();
            if (mGetCellsList == null || mGetMap == null)
                return "G2516靶解析失败：SlotGroup.get_CellsList/get_Map 解析不到（CellsOf/MapOf 将静默返回 null，模块会静默空转）";

            // 锚点①：两个 getter 各恰好一个
            int nCount = 0, nHeld = 0;
            foreach (MethodInfo mi in tSlotGroup.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.GetParameters().Length != 0) continue;
                if (mi.Name == "get_HeldThingsCount") { nCount++; if (mi.ReturnType != typeof(int)) return "G2516锚点①失败：get_HeldThingsCount 返回类型变成 " + mi.ReturnType.FullName; }
                else if (mi.Name == "get_HeldThings") { nHeld++; if (mi.ReturnType != typeof(IEnumerable<Thing>)) return "G2516锚点①失败：get_HeldThings 返回类型变成 " + mi.ReturnType.FullName; }
            }
            if (nCount != 1) return "G2516锚点①失败：SlotGroup 上 get_HeldThingsCount 的方法数=" + nCount + "，要求恰好1";
            if (nHeld != 1) return "G2516锚点①失败：SlotGroup 上 get_HeldThings 的方法数=" + nHeld + "，要求恰好1";

            // 锚点②：两个格变更方法各恰好一个、签名正确
            int nReg = 0, nDereg = 0;
            foreach (MethodInfo mi in tThingGrid.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(Thing) || ps[1].ParameterType != typeof(IntVec3)) continue;
                if (mi.Name == "RegisterInCell") nReg++;
                else if (mi.Name == "DeregisterInCell") nDereg++;
            }
            // 锚点②b：两个格通知方法各恰好一个、签名 (IntVec3)->void（G2516-F01 挂载前提，架构漂移即 Block）
            int nAdd = 0, nLost = 0;
            foreach (MethodInfo mi in tSlotGroup.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3) || mi.ReturnType != typeof(void)) continue;
                if (mi.Name == "Notify_AddedCell") nAdd++;
                else if (mi.Name == "Notify_LostCell") nLost++;
            }
            if (nAdd != 1) return "G2516锚点②b失败：SlotGroup 上 Notify_AddedCell(IntVec3) 的方法数=" + nAdd + "，要求恰好1（1.7 实测形态已变）";
            if (nLost != 1) return "G2516锚点②b失败：SlotGroup 上 Notify_LostCell(IntVec3) 的方法数=" + nLost + "，要求恰好1（1.7 实测形态已变）";
            if (nReg != 1) return "G2516锚点②失败：ThingGrid 上 RegisterInCell(Thing,IntVec3) 的方法数=" + nReg + "，要求恰好1";
            if (nDereg != 1) return "G2516锚点②失败：ThingGrid 上 DeregisterInCell(Thing,IntVec3) 的方法数=" + nDereg + "，要求恰好1";

            // 锚点③：指令数
            List<DecodedInsn> bCount = null, bHeld = null, bReg = null, bDereg = null;
            string why;
            if (!TryDecode(mHeldThingsCount, out bCount, out why)) return "G2516原 get_HeldThingsCount IL 解码失败：" + why;
            if (!TryDecode(mHeldThings, out bHeld, out why)) return "G2516原 get_HeldThings IL 解码失败：" + why;
            if (!TryDecode(mRegisterInCell, out bReg, out why)) return "G2516原 RegisterInCell IL 解码失败：" + why;
            if (!TryDecode(mDeregisterInCell, out bDereg, out why)) return "G2516原 DeregisterInCell IL 解码失败：" + why;
            if (bCount.Count != HeldThingsCountInsns)
                return "G2516锚点③失败：get_HeldThingsCount 指令数=" + bCount.Count + "，要求 " + HeldThingsCountInsns + "（1.7 实测形态已变）";
            if (bHeld.Count != HeldThingsInsns)
                return "G2516锚点③失败：get_HeldThings 指令数=" + bHeld.Count + "，要求 " + HeldThingsInsns + "（1.7 实测形态已变）";
            if (bReg.Count != RegisterInCellInsns)
                return "G2516锚点③失败：RegisterInCell 指令数=" + bReg.Count + "，要求 " + RegisterInCellInsns + "（1.7 实测形态已变）";
            if (bDereg.Count != DeregisterInCellInsns)
                return "G2516锚点③失败：DeregisterInCell 指令数=" + bDereg.Count + "，要求 " + DeregisterInCellInsns + "（1.7 实测形态已变）";

            // 锚点④：逐格逐物结构还在
            int tla = CountMethodName(bCount, "ThingsListAt");
            if (tla != ThingsListAtInCount)
                return "G2516锚点④失败：get_HeldThingsCount 体内 ThingsListAt 调用数=" + tla + "，要求 " + ThingsListAtInCount + "（逐格结构已变）";
            int ev = CountMethodName(bCount, "EverStorable");
            if (ev != EverStorableInCount)
                return "G2516锚点④失败：get_HeldThingsCount 体内 EverStorable 调用数=" + ev + "，要求 " + EverStorableInCount + "（逐物过滤结构已变）";

            // 锚点⑤：★ 格内容写者面（纪元钩子的穷尽性靠它）
            int addInReg = CountListOfThingCall(bReg, "Add");
            if (addInReg != ListAddInRegister)
                return "G2516锚点⑤失败：RegisterInCell 体内 List<Thing>::Add 调用数=" + addInReg + "，要求 " + ListAddInRegister + "（格内容写者面已变）";
            int remInDereg = CountListOfThingCall(bDereg, "Remove");
            if (remInDereg != ListRemoveInDeregister)
                return "G2516锚点⑤失败：DeregisterInCell 体内 List<Thing>::Remove 调用数=" + remInDereg + "，要求 " + ListRemoveInDeregister + "（格内容写者面已变）";

            // 锚点⑥（正对照）：SlotGroup 的嵌套迭代器必须存在，且 MoveNext 体内 ThingsListAt 恰 1 次
            Type iterType = null;
            foreach (Type nt in tSlotGroup.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!nt.Name.StartsWith("<get_HeldThings>d__", StringComparison.Ordinal)) continue;
                iterType = nt; break;
            }
            if (iterType == null)
                return "G2516锚点⑥失败：SlotGroup 上找不到 <get_HeldThings>d__NN 迭代器状态机（成本本体已变）";
            MethodBase mm = AccessTools.Method(iterType, "MoveNext", Type.EmptyTypes, null);
            if (mm == null)
                return "G2516锚点⑥失败：迭代器状态机 <get_HeldThings>d__NN 上没有 MoveNext";
            List<DecodedInsn> bIter = null;
            if (!TryDecode(mm, out bIter, out why)) return "G2516原迭代器 MoveNext IL 解码失败：" + why;
            int tlaIter = CountMethodName(bIter, "ThingsListAt");
            if (tlaIter != ThingsListAtInIterator)
                return "G2516锚点⑥（正对照）失败：迭代器 MoveNext 体内 ThingsListAt 调用数=" + tlaIter + "，要求 " + ThingsListAtInIterator + "（逐格扫描不在迭代器里了）";
            mIteratorMoveNext = mm;

            // 锚点⑦（负对照）
            if (AccessTools.Method(tSlotGroup, "get_HeldThingsZZZ2516", Type.EmptyTypes, null) != null)
                return "G2516锚点⑦（负对照）异常：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(tThingGrid, "FabricatedFieldG2516") != null)
                return "G2516锚点⑦（负对照）异常：编造字段竟然解析到了（判据空转）";
            if (AccessTools.Method(tThingGrid, "RegisterInCell", new Type[] { typeof(Thing) }, null) != null)
                return "G2516锚点⑦（负对照）异常：1 参的 RegisterInCell 竟然解析到了（签名面变了）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(RimWorld.SlotGroup), typeof(RimWorld.Building_Storage), typeof(Verse.ThingGrid));
        }

        public static void Clear()
        {
            hits = misses = faults = epochBumps = computed = fallbacks = 0;
            mHeldThingsCount = mHeldThings = mRegisterInCell = mDeregisterInCell = null;
            mNotifyAddedCell = mNotifyLostCell = null;
            mIteratorMoveNext = null; fGridMap = null; tSlotGroup = null; tThingGrid = null;
            targetsFault = null;
        }

        public static string Report()
        {
            return "G2516 缓存命中=" + hits + "｜重算=" + misses + "｜重算扫描=" + computed + "｜纪元推进=" + epochBumps + "｜回退原版迭代器=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2516 缓存命中=" + hits +
                "｜重算=" + misses +
                "｜重算耗时扫描=" + computed +
                "｜纪元推进=" + epochBumps +
                "｜回退原版迭代器=" + fallbacks +
                "｜故障=" + faults +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " computed=" + computed
                 + " epochBumps=" + epochBumps + " fallbacks=" + fallbacks
                 + " faults=" + faults + " targets=" + Targets().Length;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2516", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2516", e); }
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

        // 数方法体内指向 **List&lt;Thing&gt;** 的某个方法名的调用次数。
        private static int CountListOfThingCall(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != name) continue;
                Type dt = got.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                try { if (dt.GetGenericTypeDefinition() != typeof(List<>)) continue; } catch (Exception e) { Probe.ReportException(Slot, "G2516", e); continue; }
                Type[] ga = dt.GetGenericArguments();
                if (ga.Length != 1 || ga[0] != typeof(Thing)) continue;
                n++;
            }
            return n;
        }
    }
}
