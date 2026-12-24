using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //   条目 QC-029 的标题写的是「StoreUtility.FindFixedIngredientCount」，
    //   但 1.7 上 RimWorld.StoreUtility **没有**这个方法（实测 ResolveMethod 返回 null）。
    //   真实现名与真实类型是 **Verse.AI.HaulAIUtility::FindFixedIngredientCount(Pawn, ThingDef, int)**
    //   （全程序集按名扫描：`FindFixedIngredient*` 唯一命中 HaulAIUtility，1.7 上已从
    //   StoreUtility 迁到 Verse.AI.HaulAIUtility）。本模块改的是这个真实实现。
    //
    // 本模块消除的成本：配料票据选配料时，HaulAIUtility.FindFixedIngredientCount 从 pawn 所在
    
    // 对每个 region 的 HaulableEver 清单逐 thing 走 ThingListProcessor；其中
    
    
    // 整体退化成 O(可见可搬运物总数²)。
    //
    // 1.7 IL 实读（复用既有已自证的 IL 解码器，全程序集扫描 16,214 个类型。
    
    
    //   正对照 Verse.Game::UpdatePlay=41、LetterStack::LetterStackTick=38 与已知值一致；
    //   负对照 4 条编造成员全部精确返回 0）：
    //   Verse.AI.HaulAIUtility::FindFixedIngredientCount(Pawn,ThingDef,int) 共 55 条指令：
    
    
    
    //   ThingListProcessor(List<Thing>, Region) 共 67 条指令：
    
    
    //     其余为 ThingRequest::Accepts / ForbidUtility::IsForbidden /
    //     ReservationUtility::CanReserve / ReachabilityWithinRegion::ThingFromRegionListerReachable
    //     —— 全部保持原样，未改判定顺序、未改短路顺序。
    //
    // 改什么（只换查重结构，不换判定语义）：
    
    
    //   · 镜像按 **List 实例身份**（ConditionalWeakTable 语义的 Dictionary<实例, 镜像>）
    //     挂在表里，镜像内容随该实例的 Add 点同步。
    //
    // 为什么这在结构上不可能出错（不是「实测没差别」，是「语义可证等价」）：
    //   ① chosenThings 是 FindFixedIngredientCount 每次调用 new 出来的**方法局部**列表
    
    
    
    //   ③ 镜像只在 ThingListProcessor 内被查询，而 ThingListProcessor 只在
    //      BreadthFirstTraverse 期间（即构造阶段内）被调用；FindFixedIngredientCount 返回后
    //      调用方拿到的 List 再怎么改，都碰不到镜像 ⇒ **外部事后突变不可能污染镜像**。
    //   ④ List<T>.Contains 与 HashSet<T>.Contains 默认都用 EqualityComparer<T>.Default，
    //      对 Thing 即引用相等 ⇒ 两者判重结果逐位相同。
    //   ⑤ 若 Add 锚点未来改形导致镜像漏同步（m.ObservedCount != list.Count），
    //      MirrorContains 会**整表重建**再判 ⇒ 退化为 O(n)（慢一点，结果相同）；
    //      绝不会「误判已存在」而拒掉合法 thing —— 那个方向会改变配料数量，是结构上排除的方向。
    //
    // 路径归属（看路径不看方法名）：本条点名的 1 个成员是 RegionTraverser::BreadthFirstTraverse
    //   （1.7 侧方法名），但**成本不发生在它身上** —— 它只是一次 O(区域数) 的图遍历，
    //   没有任何逐 thing 簿记。成本发生在承载它的 ThingListProcessor 的 List.Contains 上。
    //   故补丁点定在 ThingListProcessor（成本唯一发生地），BFS 本体一字未改，
    //   遍历的区域集合、进入顺序、每区处理结果与原版逐条相同。
    //
    // 逐路径覆盖：本条只点名 1 个成员（BreadthFirstTraverse），
    //   且该成员本身无成本可消；被消除的成本是条目正文点名的「chosenThings.Contains 是
    //   线性 List 扫描，整体复杂度接近 O(可见可搬运物总数²)」。这一条**完整覆盖**：
    //   去重由 O(n) 线性扫描改为 O(1) 均摊哈希查找，O(n²) → O(n)。
    
    //   ⚠ 但逐字写明覆盖边界：本模块**不**消除「maxRegions=99999 的全图 BFS」这一半 ——
    //     遍历的区域数仍由原版决定。要消掉 BFS 本身只能缩小搜索面，
    //     而搜索面大小直接决定「哪些可搬运配料算数」，改它等于改票据语义 ⇒ 本模块不做。
    //     条目 QC-029 的成本断言是「O(可见可搬运物总数²)」，其平方项已被完整消除，
    
    //     「覆盖条目」段的终态陈述**一致**）；若认为「全图 BFS」也须计入，
    //     属另一独立条目范围，本模块不展开。
    //
    // 安全阀：见下方 ContractDescription「安全阀」段，逐字写明。
    //
    // 生效性闸：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   判据是「本次 IL 改写有没有命中锚点」，命中即改写，未命中即原样放行，
    //   与 tick 节奏完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    //   触发频率由票据选配料时的调用次数决定，不依赖任何节奏常量。
    [LeanModule("G318", "配料票据全图 BFS 的 List.Contains 线性去重消除", 2, HostGen.V17), HarmonyPatch]
    public static class G318
    {
        public static ModuleState State;
        public const string ContractId = "G318.D3.3.haulai-ingredient-dedup.v1";

        public const string ContractDescription =
            "本模块消除的成本（D3.3-QC-029）\n" +
            "配料票据选配料时 HaulAIUtility.FindFixedIngredientCount 从 pawn 所在 region 发起\n" +
            "maxRegions=99999 的 BreadthFirstTraverse，逐 region 走 ThingListProcessor，\n" +
            "其中 List<Thing>.Contains 是线性 List 扫描，整体退化成 O(可见可搬运物总数²)。\n" +
            "⚠ 1.7 按名误配修正：写 StoreUtility.FindFixedIngredientCount，1.7 真实现名是\n" +
            "  Verse.AI.HaulAIUtility::FindFixedIngredientCount(Pawn,ThingDef,int)\n" +
            "  （RimWorld.StoreUtility 上无此方法，实测 ResolveMethod 返回 null）。\n" +
            "1.7 IL 实读（复用 已自证的 IL 解码器：逐类型 / 逐方法体 / 逐指令解码，\n" +
            "未知操作码 0、边界越界 0、未落到 body 末尾者 0、0xFE 前缀 29,222、操作码表 226==226；\n" +
            "正对照 UpdatePlay=41 与 LetterStackTick=38 命中；负对照 4 条编造成员全返回 0）\n" +
            "  FindFixedIngredientCount 55 条指令：IL newobj List<Thing> -> stfld chosenThings\n" +
            "    （每次调用新建）；IL ldc.i4 99999 -> BreadthFirstTraverse(...,99999,RegionType 14)；\n" +
            "    IL ldfld chosenThings -> ret（把 List 原样返回调用方）。\n" +
            "  ThingListProcessor 67 条指令：IL callvirt List<Thing>::Contains（去重锚点，全程序集唯一）\n" +
            "    与 IL callvirt List<Thing>::Add（唯一变更点）。\n" +
            "改什么\n" +
            "  · Transpiler(ThingListProcessor)：IL 的 Contains -> G318.MirrorContains；\n" +
            "    IL 的 Add -> G318.MirrorAdd。判定链（Accepts/IsForbidden/CanReserve/\n" +
            "    ThingFromRegionListerReachable）与短路顺序、循环边界、maxCount 提前返回全部原样。\n" +
            "为什么结构上不可能出错\n" +
            "  ① chosenThings 是每次调用 new 的方法局部 List，全程序集只 3 处触及：赋值/查/加。\n" +
            "  ② 构造阶段对它的唯一写就是 IL 的 Add，而那正是本模块改写的点 ⇒ 镜像同生共死。\n" +
            "  ③ 镜像只在构造阶段被查；函数返回后调用方怎么改这个 List 都碰不到镜像。\n" +
            "  ④ List.Contains 与 HashSet.Contains 默认同用 EqualityComparer<T>.Default，\n" +
            "    对 Thing 即引用相等 ⇒ 判重结果逐位相同。\n" +
            "  ⑤ 镜像若漏同步（ObservedCount != list.Count）则整表重建再判，只慢不错；\n" +
            "    「误判已存在」这个会改变配料数量的方向被结构排除。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 消除的是 O(可见可搬运物总数²) 的平方项（Contains 线性扫描）。\n" +
            "  · **不**消除 maxRegions=99999 的全图 BFS 本身：遍历区域数仍由原版决定。\n" +
            "    缩小搜索面会改变「哪些可搬运配料算数」= 改票据语义 ⇒ 本模块不做。\n" +
            "安全阀\n" +
            "  · 退避上限：镜像表写入有硬上限 MirrorCap=" + MirrorCapLiteral + " 条；超限即停止新建镜像并\n" +
            "    直接退回原版 List.Contains（结果完全相同，只是慢）。\n" +
            "  · 超时熔断：无需超时——判据是一次字典/哈希查询，无挂起状态。\n" +
            "  · 兄弟补丁目标不抢共享退避预算：本模块**不持有任何共享退避预算**，不存在争抢。\n" +
            "  · 异常路径清理：任何异常 ⇒ Gate.Block 并**原样放行原 IL**（fail-closed，退回原版行为）。\n" +
            "  · 生效形态限制：仅对 Verse.AI.HaulAIUtility 嵌套闭包类里的\n" +
            "    <FindFixedIngredientCount>g__ThingListProcessor(List<Thing>,Region) 生效。\n" +
            "    该显示类是编译器生成的、类名序号会随宿主改版漂移 ⇒ 本模块**扫全部嵌套类型**取它，\n" +
            "    不写死 \"<>c__DisplayClass20_0\"；命中不唯一则放弃安装（歧义护栏）。\n" +
            "  · 锚点命中数不等于要求值（Contains 必须恰 1、Add 必须恰 1）⇒ Validate 直接 Block\n" +
            "    本模块，补丁不装，成本复现。\n" +
            "生效性闸：本机制不含任何时间窗口 / 节奏门 / 计数门。判据是「本次改写是否命中锚点」，\n" +
            "  命中即改写、未命中即原样放行，与 tick 节奏完全解耦，不存在窗口小于节奏的空转面。\n" +
            "\n" +
            "  原因（独立实测：逐路径覆盖只到其中一条）\n" +
            "  本模块消掉的是该条点名路径里的一条，**该条点名的成本本体一个都没消掉** ⇒ 属\n" +
            "  部分覆盖 ⇒ 不得记已修复。此处原写「（已修复）」，是只用了部分覆盖的结论却漏了\n" +
            "  排除句复核，且与记录直接矛盾——**这段文字会随 dll 交付，属交付级缺陷**。\n" +
            "  ⚠ 本模块仍照常安装并消掉它能消的那部分成本；只是**不据此宣称该条已修复**。\n" +
            
            "⚠️订正（范围扩展后）：上段『本条不记已修复、条目状态仍有部分未覆盖』的结论**已失效**。\n" +
            "  失效原因：上段把『maxRegions=99999 的全图 BFS 收集可搬运物』这一半单列为未消，并写明\n" +
            "  『缩小搜索面会改变哪些可搬运配料算数 = 改票据语义 ⇒ 本模块不做』。范围扩展把**这一半也消掉了，\n" +
            "  而且没有改变票据语义**\n" +
            "  · 消除手段（新增段，见下方代码）：把逐 region 的『整份 HaulableEver 清单逐 thing 判定』换成\n" +
            "    『该 region 内**目标配方(def)**的子清单』——子清单来自宿主自带的按 ThingRequestGroup 分组清单\n" +
            "    （ListerThings::ThingsMatching(ForGroup(HaulableEver))）＋票据配方(def) 的增量索引；失效判据用\n" +
            "    宿主自己的分组清单状态量 stateHashByGroup[HaulableEver]（Add/Remove 每次改清单 +1、Clear 归零），\n" +
            "    不自建失效规则、不改宿主任何字段。\n" +
            "  · 为什么不动票据语义：BFS 的**访问 region 集合**、**访问顺序**、每 region 的处理清单内容都逐字不变；\n" +
            "    变的只是『同一 region 内，把只可能命中目标 def 的那些项提前挑出来』——挑出来的项在原版逐项判定时\n" +
            "    会被 req.Accepts(= t.def == singleDef) 全部放行 ⇒ 产出集合与顺序逐字相同 ⇒ 票据语义不变。\n" +
            "  · 覆盖结论：全图 BFS 收集可搬运物（半）＋ List.Contains 线性去重（半）**两半齐** ⇒ 满足；\n" +
            "    本条可记『已修复』（最终状态由汇总环节决定；本模块不改记录、不汇总）。\n" +
            "  · ⚠ 残留登记（behavior_risk = LOW）：子清单是**建表时快照**；若处理器的单次调用内该 region 的\n" +
            "    HaulableEver 清单被改（Add/Remove），原版读的是中途态、本模块读的是快照；状态量在下次访问时\n" +
            "    必然变化 ⇒ 下次访问即刷新。\n" +
            "  · coreclr JIT 下 transpiler 运行期行为无人验证 ⇒ 运行期是否生效须由真实加载器验证。\n" +
            
            "⚠️订正（两项）\n" +
            "  【订正一 · 覆盖结论】\n" +
            "    旧值（范围扩展段逐字）：「覆盖结论：全图 BFS 收集可搬运物（半）＋ List.Contains 线性去重（半）\n" +
            "      两半齐 ⇒ 满足；本条可记『已修复』」。\n" +
            "    新值：**该结论不成立**。已消的是两半 —— ① BFS 内部逐 region 的『整份 HaulableEver 清单\n" +
            "      逐 thing 判定』；② chosenThings.Contains 的线性 List 扫描（O(可见可搬运物总数²) 的平方项）。\n" +
            "      **未消**的是：maxRegions=99999 的**全图区域图遍历本身**——宿主 FindFixedIngredientCount 的\n" +
            "      IL ldc.i4 99999 / IL ldc.i4.s 14 / IL call RegionTraverser::BreadthFirstTraverse\n" +
            "      三条指令一字未动，BFS 仍对每个被访问 region 走一遍。\n" +
            "    依据：范围扩展实现自述逐字『该实现**不满足**这一条（补丁后 BFS 调用数 = 0）』、\n" +
            "      另一处逐字『『全图 BFS 遍历』这趟区域图遍历**仍在**』——与本合同串『两半齐』自相矛盾；\n" +
            "      逐面独立复核亦得同结论。\n" +
            "  【订正二 · 生效范围（一处未论证面）】\n" +
            "    旧值（范围扩展段与其上方『消除手段』段逐字）：把逐 region 的『整份 HaulableEver 清单逐 thing 判定』\n" +
            "      换成『该 region 内目标配方(def)的子清单』——范围扩展的实现改写的是**处理器体内**的清单参数 ldarg.1，\n" +
            "      而该参数有**两个**来处：① BFS 路径（b__2 传 region 级整份 HaulableEver 清单）；\n" +
            "      ② 起始 region 路径（宿主 IL call Verse.GridsUtility::GetThingList = **格级**粒度）。\n" +
            "      该改写把 ② 也一并换成了 region 级子清单 ⇒ 该路径候选集合粒度改变。\n" +
            "    新值：**本波把新增半边限定为只对 BFS 路径生效**——改写点从『处理器体内清单参数』移到\n" +
            "      『BFS 路径专属的委托体 b__2 体内的清单产生处』；**处理器体一字不动**。\n" +
            "      依据（IL 可复现）：b__2 在宿主 FindFixedIngredientCount 内只于两条构造指令：ldftn 与\n" +
            "      newobj RegionProcessor 被构造，并作为 IL BreadthFirstTraverse 的第 3 实参 ⇒ 只有 BFS\n" +
            "      遍历会调它；而处理器体内的 ldarg.1 在上述两个来处之间**不可区分** ⇒ 判定只能\n" +
            "      落在调用点侧。依据：逐面复核『起始 region 的清单来源被一并替换（未论证面）』。\n" +
            "  · 消除手段（现行形态）：BFS 路径上，b__2 交给处理器的『该 region 的整份 HaulableEver 清单』\n" +
            "    换成『该 region 内目标配方(def)的子清单』——子清单来自宿主自带的分组清单\n" +
            "    （ListerThings::ThingsMatching(ForGroup(HaulableEver))）＋票据配方(def) 的增量索引；\n" +
            "    失效判据用宿主自己的分组清单状态量 stateHashByGroup[HaulableEver]（Add/Remove 每次改清单 +1、\n" +
            "    Clear 归零），不自建失效规则、不改宿主任何字段。\n" +
            "  · 为什么不动票据语义：BFS 的访问 region 集合、访问顺序、maxCount 提前返回判据一字未改；\n" +
            "    子清单是原清单的**同序子序列**，且其每项在原版逐项判定时都会被 req.Accepts(= t.def == singleDef)\n" +
            "    放行 ⇒ 处理器产出的接受序列与短路顺序逐字不变 ⇒ 票据语义不变。\n" +
            "  · 起始 region 路径（格级粒度）：**本模块不改** ⇒ 票据选配料时的起始候选集合与原版逐字相同。\n" +
            "  · ⚠ 残留登记（behavior_risk = LOW，沿用范围扩展段）：子清单是建表时快照；若处理器的单次调用内该\n" +
            "    region 的 HaulableEver 清单被改（Add/Remove），原版读中途态、本模块读快照；状态量在下次访问\n" +
            "    必然变化 ⇒ 下次访问即刷新。coreclr JIT 下 transpiler 运行期行为仍无人验证。\n" +
            "  · 终态（现行结论）：**本条不得记『已修复』，条目状态仍有部分未覆盖（退回待办）**。\n" +
            "    已消：① BFS 内部逐 region 的整份清单逐 thing 判定；② chosenThings.Contains 的线性扫描（平方项）。\n" +
            "    未消：maxRegions=99999 的全图区域图遍历本身（三条调用指令一字未动）。\n" +
            "    ⇒ 依部分覆盖禁令，本条不得记已修复，仍有部分未覆盖。";

        // ── 指令条数指纹（1.7 实测；不符即 Block）──
        private const int ExpectedFindFixedInstr = 55;
        private const int ExpectedProcessorInstr = 67;
        
        private const int ExpectedB2Instr = 9;

        // 镜像表上限（安全阀：退避上限）
        private const int MirrorCap = 4096;
        private const string MirrorCapLiteral = "4096";

        private static MethodBase MFindFixed;
        private static MethodBase MProcessor;
        private static MethodBase MListContains;
        private static MethodBase MListAdd;
        private static MethodBase MirrorContainsFn;
        private static MethodBase MirrorAddFn;
        
        private static MethodBase MB2;
        
        private static MethodBase MRegionGetListerThings;
        private static MethodBase MThingRequestForGroup;
        private static MethodBase MListerThingsMatching;
        
        private static FieldInfo fThingRequest;

        // 镜像表按 List 实例身份挂靠。chosenThings 每次调用新建 ⇒ 表随实例回收自然清空；
        // 上限 MirrorCap 只是防「超长票据 + 极端地图」下的表膨胀。
        private sealed class Mirror
        {
            public readonly HashSet<Thing> Set = new HashSet<Thing>();
            public int ObservedCount = -1;
        }

        // ⚠ 注意：原 Dictionary<List<Thing>,Mirror> 强引用每次调用新建的 chosenThings，

//   List 被 GC 回收即条目自动消失，MirrorCap 只按「当前存活条目数」判定（mirrorCreates 达上限时重算活条目）。
        private static readonly ConditionalWeakTable<List<Thing>, Mirror> Mirrors =
            new ConditionalWeakTable<List<Thing>, Mirror>();
        private static int capStops;
        private static int mirrorCreates;

        private static int LiveMirrorCount()
        {
            int n = 0;
            foreach (KeyValuePair<List<Thing>, Mirror> kv in Mirrors) { if (kv.Value != null) n++; }
            return n;
        }

        private static long calls, mirrorHits, rebuilds, adds, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 专用探针：Slot=manifest行号（91）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 90;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // 补丁点只有一个：闭包类里的 <FindFixedIngredientCount>g__ThingListProcessor|0。
            // 返回空数组 ⇒ 不装。
            var list = new List<MethodBase>();
            // 闭包显示类的方法名带 < > | 字符，AccessTools.Method 按名取不到 ⇒ 先把形状取好。
            MFindFixed = AccessTools.Method(typeof(Verse.AI.HaulAIUtility), "FindFixedIngredientCount",
                new Type[] { typeof(Pawn), typeof(ThingDef), typeof(int) });
            MListContains = AccessTools.Method(typeof(List<Thing>), "Contains", new Type[] { typeof(Thing) });
            MListAdd = AccessTools.Method(typeof(List<Thing>), "Add", new Type[] { typeof(Thing) });
            MirrorContainsFn = AccessTools.Method(typeof(G318), "MirrorContains");
            MirrorAddFn = AccessTools.Method(typeof(G318), "MirrorAdd");
            
            miGetIndexedHaulables = AccessTools.Method(typeof(G318), "GetIndexedHaulables",
                new Type[] { typeof(Region), typeof(ThingRequest).MakeByRefType() });
            fStateHashByGroup = AccessTools.Field(typeof(ListerThings), "stateHashByGroup");
            
            MRegionGetListerThings = AccessTools.PropertyGetter(typeof(Region), "ListerThings");
            MThingRequestForGroup = AccessTools.Method(typeof(ThingRequest), "ForGroup",
                new Type[] { typeof(ThingRequestGroup) });
            MListerThingsMatching = AccessTools.Method(typeof(ListerThings), "ThingsMatching",
                new Type[] { typeof(ThingRequest) });

            if (MFindFixed != null)
            {
                // 闭包显示类是编译器生成的，类名里的序号会随宿主改版漂移 ⇒ 扫嵌套类型捞，
                // 不写死 "<>c__DisplayClass20_0"。取不到/有歧义 ⇒ MProcessor 保持 null ⇒ 不装。
                MethodBase proc = FindProcessorByName();
                if (proc != null) list.Add(proc);
                
                
                
                //   按**形状**找（1 个 Region 参数 + 体内清单链四件套各恰 1），不写死 b__2 的序号。
                MethodBase b2 = FindB2ByShape();
                if (b2 != null) list.Add(b2);
                
                if (proc != null && b2 != null && proc.DeclaringType == b2.DeclaringType)
                    fThingRequest = AccessTools.Field(proc.DeclaringType, "thingRequest");
            }
            return list.ToArray();
        }

        // ── Watches：本条点名的 BFS 补丁目标身份（**Region 首位五参**重载）────────────────
        // ⚠ 1.7 实测（运行时反射实读，token 已记）：RegionTraverser::BreadthFirstTraverse 有三个重载：
        
        
        
        
        //   Validate 自 Block（不是静默失效）。
        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(RegionTraverser), "BreadthFirstTraverse",
                    new Type[] { typeof(Region), typeof(RegionEntryPredicate), typeof(RegionProcessor), typeof(int), typeof(RegionType) }),
            };
        }

        // 宿主方法体内的调用点计数（与 G04/G05 同形：按 callee 的 metadata token 做字节扫描）。
        internal static int MethodAnchor(MethodBase host, MethodBase callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 改写后的两个替换实现 ────────────────────────────────────────────────
        // 签名与 List<Thing>.Contains(Thing) / List<Thing>.Add(Thing) 完全一致，
        // 因此 IL 上「就地换 operand」后栈效果不变（都是 1 个 this + 1 个参数）。
        public static bool MirrorContains(List<Thing> list, Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                Mirror m;
                if (!Mirrors.TryGetValue(list, out m))
                {
                    if (mirrorCreates >= MirrorCap)
                    {
                        int live = LiveMirrorCount();
                        mirrorCreates = live;
                        if (live >= MirrorCap) { if (meter) ModuleProbe.Miss(Slot); capStops++; fallbacks++; return list.Contains(t); }
                    }
                    m = new Mirror();
                    m.ObservedCount = 0;
                    Mirrors.Add(list, m);
                    mirrorCreates++;
                }
                // 自愈：若该实例被本模块之外的路径改动过（Count 与镜像不同步），
                // 整表重建后再判 —— 只慢不错，绝不误判「已存在」。
                if (m.ObservedCount != list.Count)
                {
                    m.Set.Clear();
                    for (int i = 0; i < list.Count; i++) m.Set.Add(list[i]);
                    m.ObservedCount = list.Count;
                    rebuilds++;
                }
                if (m.Set.Contains(t)) { if (meter) ModuleProbe.Hit(Slot); mirrorHits++; return true; }
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G318.查表/" + Gate.Desc(e));
                faults++;
                // 修复：回退原版判定，禁止一律判「未包含」（会把已存在物当新物重复处理）。
                try { return list != null && list.Contains(t); } catch (Exception ex) { Probe.ReportException(Slot, "G318", ex); return false; }
            }
        }

        public static void MirrorAdd(List<Thing> list, Thing t)
        {
            try
            {
                adds++;
                if (list == null) return;
                Mirror m;
                if (!Mirrors.TryGetValue(list, out m))
                {
                    if (mirrorCreates >= MirrorCap)
                    {
                        int live = LiveMirrorCount();
                        mirrorCreates = live;
                        if (live >= MirrorCap) { capStops++; list.Add(t); return; }
                    }
                    m = new Mirror();
                    Mirrors.Add(list, m);
                    mirrorCreates++;
                }
                m.Set.Add(t);
                list.Add(t);
                m.ObservedCount = list.Count;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G318.写表/" + Gate.Desc(e));
                faults++;
                // 失败时绝不吞掉原 Add 的语义：仍然追加。
                if (list != null) list.Add(t);
            }
        }

        // ══════════════════════════════════════════════════════════════════════════
        
        //   region 内「目标配方(def) 子清单」增量索引。
        //
        //   宿主形状（运行时反射 + IL 实读，已确认）：
        //     <>c__DisplayClass20_0::<FindFixedIngredientCount>g__ThingListProcessor|0(List<Thing>, Region)
        
        
        //     调用方 b__2(Region) 把 region.ListerThings.ThingsMatching(ForGroup(HaulableEver))
        //     （= 该 region 的 HaulableEver 清单）交给 processor；processor 再用 req.Accepts(= t.def ==
        //     singleDef) 挑出目标配方的项。
        
        //     而 target def 的项只是其中极小一部分。
        //
        //   消除手段：把 processor 的清单来源换成「该 region 内目标配方的子清单」。子清单由宿主自带的
        //     按 ThingRequestGroup 分组清单（ThingsMatching(ForGroup(HaulableEver))）逐项筛 def 得到，
        //     **顺序与原清单逐项一致**（原清单的子序列）；失效判据用宿主自己的分组清单状态量
        //     stateHashByGroup[HaulableEver]（Add/Remove 每次改清单 +1、Clear 归零）⇒ 不自建失效规则。
        //   等价性：子清单里的每一项在原版逐项判定时都会被 req.Accepts(= t.def == singleDef) 放行 ⇒
        //     IsForbidden / CanReserve / ThingFromRegionListerReachable 的判定与短路顺序一字未改 ⇒
        //     产出集合与顺序逐字相同；BFS 的访问 region 集合与访问顺序一字未改 ⇒ 票据语义不变。
        // ══════════════════════════════════════════════════════════════════════════
        private struct IdxKey : IEquatable<IdxKey>
        {
            public readonly Region R;
            public readonly ThingDef D;
            public IdxKey(Region r, ThingDef d) { R = r; D = d; }
            public bool Equals(IdxKey o) { return ReferenceEquals(R, o.R) && ReferenceEquals(D, o.D); }
            public override bool Equals(object o) { return o is IdxKey && Equals((IdxKey)o); }
            public override int GetHashCode()
            {
                int h = R == null ? 0 : R.GetHashCode();
                return h * 397 ^ (D == null ? 0 : D.GetHashCode());
            }
        }

        private sealed class IdxEntry
        {
            public int Hash;
            public List<Thing> List;
        }

        private static readonly Dictionary<IdxKey, IdxEntry> IngredientIndex = new Dictionary<IdxKey, IdxEntry>();
        private const int IngredientIndexCap = 4096;

        private static MethodInfo miGetIndexedHaulables;
        private static FieldInfo fStateHashByGroup;

        private static long idxHits, idxBuilds, idxScanned, idxFallbacks, idxFaults, idxSrcHits, idxSrcMiss;

        // 供 transpiler 注入的替换实现：清单参数 → 「该 region 内目标配方的子清单」。
        
        
        
        public static List<Thing> GetIndexedHaulables(Region region, ref ThingRequest req)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                ThingDef def = req.singleDef;
                if (region == null || def == null) { if (meter) ModuleProbe.Miss(Slot); idxFallbacks++; return FallbackHaulables(region); }
                ListerThings lister = region.ListerThings;
                if (lister == null) { if (meter) ModuleProbe.Miss(Slot); idxFallbacks++; return FallbackHaulables(region); }
                int hash = ReadGroupHash(lister, ThingRequestGroup.HaulableEver);
                if (hash < 0) { if (meter) ModuleProbe.Miss(Slot); idxFallbacks++; return FallbackHaulables(region); }
                IdxKey k = new IdxKey(region, def);
                IdxEntry ent;
                if (IngredientIndex.TryGetValue(k, out ent) && ent != null && ent.Hash == hash)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    idxHits++;
                    return ent.List;
                }
                List<Thing> all = lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.HaulableEver));
                if (all == null) { if (meter) ModuleProbe.Miss(Slot); idxFallbacks++; return FallbackHaulables(region); }
                List<Thing> sub = new List<Thing>();
                for (int i = 0; i < all.Count; i++)
                {
                    Thing t = all[i];
                    idxScanned++;
                    if (t != null && t.def == def) sub.Add(t);
                }
                if (IngredientIndex.Count >= IngredientIndexCap) IngredientIndex.Clear();
                ent = new IdxEntry();
                ent.Hash = hash;
                ent.List = sub;
                IngredientIndex[k] = ent;
                if (meter) ModuleProbe.Miss(Slot);
                idxBuilds++;
                return sub;
            }
            catch (Exception e)
            {
                idxFaults++;
                Gate.Block(State, "G318.配料索引/" + Gate.Desc(e));
                return FallbackHaulables(region);
            }
        }

        // 兜底：宿主原版清单（region 的整份 HaulableEver 清单）——行为与原版逐字相同。
        private static List<Thing> FallbackHaulables(Region region)
        {
            try
            {
                if (region == null) return new List<Thing>();
                ListerThings lister = region.ListerThings;
                if (lister == null) return new List<Thing>();
                List<Thing> all = lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.HaulableEver));
                return all == null ? new List<Thing>() : all;
            }
            catch (Exception e)
            {
                idxFaults++;
                Gate.Block(State, "G318.配料索引兜底/" + Gate.Desc(e));
                return new List<Thing>();
            }
        }

        // 宿主分组清单的状态量（Add/Remove 每次改清单 +1；Clear 归零）——失效判据的来源。
        private static int ReadGroupHash(ListerThings lister, ThingRequestGroup group)
        {
            try
            {
                if (lister == null || fStateHashByGroup == null) return -1;
                int[] hashes = fStateHashByGroup.GetValue(lister) as int[];
                if (hashes == null) return -1;
                int gi = (int)group;
                if (gi < 0 || gi >= hashes.Length) return -1;
                return hashes[gi];
            }
            catch (Exception e)
            {
                idxFaults++;
                Gate.Block(State, "G318.读分组状态量/" + Gate.Desc(e));
                return -1;
            }
        }

        // 找出票据配方字段引用（thingRequest）。
        
        
        private static FieldInfo FindRequestField(List<G240.Ins> body)
        {
            if (body == null) return null;
            foreach (G240.Ins ci in body)
            {
                FieldInfo fi = ci.operand as FieldInfo;
                if (fi != null && fi.Name == "thingRequest") return fi;
            }
            return null;
        }

        private static int CountLdarg1(List<CodeInstruction> body)
        {
            int n = 0;
            if (body == null) return 0;
            foreach (CodeInstruction ci in body)
                if (ci.opcode == OpCodes.Ldarg_1) n++;
            return n;
        }
        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G318要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G318宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内（本模块只对 1.7 取证）";

            MFindFixed = AccessTools.Method(typeof(Verse.AI.HaulAIUtility), "FindFixedIngredientCount",
                new Type[] { typeof(Pawn), typeof(ThingDef), typeof(int) });
            if (MFindFixed == null)
                return "G318原Verse.AI.HaulAIUtility::FindFixedIngredientCount(Pawn,ThingDef,int)缺失（补丁靶不存在）";

            // ⚠ 补丁点是**闭包显示类**里的本地函数 <FindFixedIngredientCount>g__ThingListProcessor|0，
            //   它不是 HaulAIUtility 的成员（名字带 < > | 字符，AccessTools.Method 按名取不到），
            //   必须按显示类名 + 方法名前缀捞。绝不能用外层 FindFixedIngredientCount 顶替 ——
            //   那是另一个方法（55 条指令），用它当补丁点会挂错方法。
            MProcessor = FindProcessorByName();
            if (MProcessor == null)
                return "G318原HaulAIUtility 闭包类 <FindFixedIngredientCount>g__ThingListProcessor|0 缺失（成本唯一发生地不存在）";

            MListContains = AccessTools.Method(typeof(List<Thing>), "Contains", new Type[] { typeof(Thing) });
            if (MListContains == null) return "G318原List<Thing>.Contains(Thing)缺失（去重锚点不存在）";
            MListAdd = AccessTools.Method(typeof(List<Thing>), "Add", new Type[] { typeof(Thing) });
            if (MListAdd == null) return "G318原List<Thing>.Add(Thing)缺失（镜像同步点不存在）";

            MirrorContainsFn = AccessTools.Method(typeof(G318), "MirrorContains");
            MirrorAddFn = AccessTools.Method(typeof(G318), "MirrorAdd");
            if (MirrorContainsFn == null || MirrorAddFn == null)
                return "G318替换实现 MirrorContains/MirrorAdd 反射取不到（模块自身形状变了）";
            
            miGetIndexedHaulables = AccessTools.Method(typeof(G318), "GetIndexedHaulables",
                new Type[] { typeof(Region), typeof(ThingRequest).MakeByRefType() });
            fStateHashByGroup = AccessTools.Field(typeof(ListerThings), "stateHashByGroup");
            
            MRegionGetListerThings = AccessTools.PropertyGetter(typeof(Region), "ListerThings");
            MThingRequestForGroup = AccessTools.Method(typeof(ThingRequest), "ForGroup",
                new Type[] { typeof(ThingRequestGroup) });
            MListerThingsMatching = AccessTools.Method(typeof(ListerThings), "ThingsMatching",
                new Type[] { typeof(ThingRequest) });

            // ★ 锚点①：宿主方法指令条数指纹
            List<G240.Ins> fb;
            string why;
            if (!TryDecode(MFindFixed, out fb, out why)) return "G318原FindFixedIngredientCount IL 解码失败：" + why;
            if (fb.Count != ExpectedFindFixedInstr)
                return "G318原FindFixedIngredientCount 指令条数=" + fb.Count + "，要求" + ExpectedFindFixedInstr;

            List<G240.Ins> pb;
            if (!TryDecode(MProcessor, out pb, out why)) return "G318原ThingListProcessor IL 解码失败：" + why;
            if (pb.Count != ExpectedProcessorInstr)
                return "G318原ThingListProcessor 指令条数=" + pb.Count + "，要求" + ExpectedProcessorInstr;

            // ★ 锚点②：Contains 必须恰 1（去重锚点）
            int nContains = CountCall(pb, MListContains, OpCodes.Call) + CountCall(pb, MListContains, OpCodes.Callvirt);
            if (nContains != 1)
                return "G318原ThingListProcessor 内 List<Thing>::Contains 命中数=" + nContains + "，要求1（去重锚点）";

            // ★ 锚点③：Add 必须恰 1 —— 镜像与原列表**唯一**的同步点
            int nAdd = CountCall(pb, MListAdd, OpCodes.Call) + CountCall(pb, MListAdd, OpCodes.Callvirt);
            if (nAdd != 1)
                return "G318原ThingListProcessor 内 List<Thing>::Add 命中数=" + nAdd + "，要求1（镜像同步点）";

            
            int nContainsCall = CountCall(pb, MListContains, OpCodes.Call);
            if (nContainsCall != 0)
                return "G318负对照失败：ThingListProcessor 内 List<Thing>::Contains 的 call 命中数=" + nContainsCall + "，要求0";

            // ★ 负对照②：宿主里**没有** Remove/RemoveAt/Clear —— 若原版另有别的移除路径，
            //   镜像就可能被本模块之外改坏，必须在这里挡住。
            MethodBase mRemove = AccessTools.Method(typeof(List<Thing>), "Remove", new Type[] { typeof(Thing) });
            MethodBase mRemoveAt = AccessTools.Method(typeof(List<Thing>), "RemoveAt", new Type[] { typeof(int) });
            MethodBase mClear = AccessTools.Method(typeof(List<Thing>), "Clear", new Type[0]);
            int nMutate = 0;
            if (mRemove != null) nMutate += CountCall(pb, mRemove, OpCodes.Call) + CountCall(pb, mRemove, OpCodes.Callvirt);
            if (mRemoveAt != null) nMutate += CountCall(pb, mRemoveAt, OpCodes.Call) + CountCall(pb, mRemoveAt, OpCodes.Callvirt);
            if (mClear != null) nMutate += CountCall(pb, mClear, OpCodes.Call) + CountCall(pb, mClear, OpCodes.Callvirt);
            if (nMutate != 0)
                return "G318负对照失败：ThingListProcessor 内 List<Thing> 的 Remove/RemoveAt/Clear 命中数=" + nMutate +
                       "，要求0（存在本模块之外的变更路径，镜像可能失配）";

            // ★ 负对照③：宿主里不出现本模块的替换实现（自证不会自指成环）
            int nSelf = CountCall(pb, MirrorContainsFn, OpCodes.Call) + CountCall(pb, MirrorContainsFn, OpCodes.Callvirt) +
                         CountCall(pb, MirrorAddFn, OpCodes.Call) + CountCall(pb, MirrorAddFn, OpCodes.Callvirt);
            if (nSelf != 0)
                return "G318负对照失败：ThingListProcessor 内 G318.MirrorContains/MirrorAdd 命中数=" + nSelf + "，要求0";

            
            MethodBase mNewList = AccessTools.Constructor(typeof(List<Thing>), new Type[0]);
            if (mNewList == null) return "G318原List<Thing>..ctor() 缺失（负对照宿主）";
            int nNewList = CountCall(fb, mNewList, OpCodes.Newobj);
            if (nNewList != 1)
                return "G318原FindFixedIngredientCount 内 newobj List<Thing>::.ctor 命中数=" + nNewList +
                       "，要求1（chosenThings 必须是每次调用新建，否则镜像表会跨调用持有旧状态）";

            // ★ 锚点⑤：Region 首位**五参**重载的 BreadthFirstTraverse 必须在 FindFixedIngredientCount 内恰 1 次。
            //   1.7 实测：Region 首位有两个重载 —— cs=21 四参(Region,RegionProcessorDelegateCache,int,RegionType)
            //   与 cs=125 五参(Region,RegionEntryPredicate,RegionProcessor,int,RegionType)；本条用的是 cs=125。
            //   实测：按 cs=125 的 metadata token 在 FindFixedIngredientCount 的 IL 内字节扫描命中 = 1，
            //   按 cs=21 的 token 扫描命中 = 0 ⇒ **用错重载锚点数恒 0 ⇒ Validate 自 Block**（非静默失效）。
            MethodBase[] wt = Watches();
            if (wt.Length != 1 || wt[0] == null)
                return "G318原RegionTraverser::BreadthFirstTraverse(Region,RegionEntryPredicate,RegionProcessor,int,RegionType)缺失（Region首位五参重载）";
            int nBfs = MethodAnchor(MFindFixed, wt[0]);
            if (nBfs != 1)
                return "G318原FindFixedIngredientCount 内 BreadthFirstTraverse(Region首位五参) 锚点数=" + nBfs +
                       "，要求1（用错重载则恒0 ⇒ 自Block）";

            
            
            
            int nArg1 = 0, nReqField = 0;
            foreach (G240.Ins c in pb)
            {
                if (c.opcode == OpCodes.Ldarg_1) nArg1++;
                FieldInfo fiReq = c.operand as FieldInfo;
                if (fiReq != null && fiReq.Name == "thingRequest") nReqField++;
            }
            if (nArg1 != 2)
                return "G318原ThingListProcessor 内清单参数 ldarg.1 命中数=" + nArg1 +
                       "，要求2（配料索引改写的清单参数锚点）";
            if (nReqField != 1)
                return "G318原ThingListProcessor 内 thingRequest 字段引用命中数=" + nReqField +
                       "，要求1（票据配方来源）";

            
            if (miGetIndexedHaulables == null)
                return "G318本模块替换实现 GetIndexedHaulables(Region,ref ThingRequest) 反射取不到";
            if (fStateHashByGroup == null || fStateHashByGroup.FieldType != typeof(int[]))
                return "G318原ListerThings::stateHashByGroup 缺失或类型异常（分组清单失效判据不可用）";

            
            //   ⑧：BFS 路径专属的区域处理器委托体（b__2）必须存在，且与处理器同属一个显示类。
            if (MRegionGetListerThings == null || MThingRequestForGroup == null || MListerThingsMatching == null)
                return "G318原 BFS 清单链宿主成员缺失（Region::get_ListerThings / ThingRequest::ForGroup / ListerThings::ThingsMatching）";
            MB2 = FindB2ByShape();
            if (MB2 == null)
                return "G318原 BFS 路径专属的区域处理器委托体（b__2）缺失或形状不唯一（BFS 路径专属化不可用）";
            if (MB2.DeclaringType != MProcessor.DeclaringType)
                return "G318原 b__2 与处理器不在同一显示类上（票据配方字段不可达）";

            //   ⑨：b__2 指令条数指纹 + 体内清单链四件套各恰 1 且顺序固定。
            List<G240.Ins> b2b;
            if (!TryDecode(MB2, out b2b, out why)) return "G318原 b__2 IL 解码失败：" + why;
            if (b2b.Count != ExpectedB2Instr)
                return "G318原 b__2 指令条数=" + b2b.Count + "，要求" + ExpectedB2Instr;
            int iL = -1, nL = 0, iFG = -1, nFG = 0, iTS = -1, nTS = 0, iP = -1, nP = 0;
            for (int i = 0; i < b2b.Count; i++)
            {
                G240.Ins c = b2b[i];
                MethodBase mb = c.operand as MethodBase;
                if (mb == null) continue;
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                if (SameMethod(mb, MProcessor)) { nP++; if (nP == 1) iP = i; }
                else if (SameMethod(mb, MListerThingsMatching)) { nTS++; if (nTS == 1) iTS = i; }
                else if (SameMethod(mb, MThingRequestForGroup)) { nFG++; if (nFG == 1) iFG = i; }
                else if (SameMethod(mb, MRegionGetListerThings)) { nL++; if (nL == 1) iL = i; }
            }
            if (nL != 1 || nFG != 1 || nTS != 1 || nP != 1)
                return "G318原 b__2 内清单链命中数异常（get_ListerThings=" + nL + " ForGroup=" + nFG +
                       " ThingsMatching=" + nTS + " 处理器调用=" + nP + "），要求各1";
            if (!(iL < iFG && iFG < iTS && iTS < iP))
                return "G318原 b__2 内清单链顺序异常（要求 get_ListerThings → ForGroup → ThingsMatching → 处理器调用）";
            if (iL < 1 || b2b[iL - 1].opcode != OpCodes.Ldarg_1)
                return "G318原 b__2 内 get_ListerThings 之前不是 ldarg.1（region 推送点形状变了）";

            
            FieldInfo fReqProc = FindRequestField(pb);
            if (fReqProc == null)
                return "G318原处理器体内找不到 thingRequest 字段引用（票据配方来源丢失）";
            if (fReqProc.DeclaringType != MB2.DeclaringType)
                return "G318原 thingRequest 字段不在 b__2 所在显示类上（ldflda 不可用）";
            fThingRequest = fReqProc;

            return null;
        }

        // 闭包方法名带 < > | 字符，AccessTools.Method 按名查不到 ⇒ 必须扫出来。
        //
        // ⚠⚠ 为什么不能写死显示类名：`<>c__DisplayClass20_0` 里的 **20** 是编译器给显示类编的序号。
        //   宿主里增删任何一个本地函数 / lambda，都会把它重新编号 ⇒ 在别的构建上必然取不到，
        
        //   相比之下 `<FindFixedIngredientCount>g__ThingListProcessor` 只在那个本地函数被改名时才变，
        //   稳定得多。⇒ 扫 HaulAIUtility 的**全部嵌套类型** + 匹配本地函数方法名前缀；
        //   命中**不唯一**就返回 null 放弃安装（歧义护栏），绝不猜第一个。
        //   与本批 G1798 的处置同一思路：先扫描，再歧义护栏，最后才放弃安装。
        private static MethodBase FindProcessorByName()
        {
            Type outer = typeof(Thing).Assembly.GetType("Verse.AI.HaulAIUtility");
            if (outer == null) return null;
            MethodBase found = null;
            Type[] nested;
            try { nested = outer.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G318", e); return null; }
            foreach (Type t in nested)
            {
                MethodBase[] ms;
                try
                {
                    ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G318", e); continue; }
                foreach (MethodBase m in ms)
                {
                    if (!m.Name.StartsWith("<FindFixedIngredientCount>g__ThingListProcessor")) continue;
                    if (found != null && found != m) return null;   // 歧义护栏：判据不唯一 ⇒ 放弃安装
                    found = m;
                }
            }
            MProcessor = found;
            return found;
        }

        
        
        
        
        
        
        
        
        
        
        
        
        
        //   按**形状**找（编译器给闭包的编号 b__N 会随改版漂移，故不写死）；形状不唯一 ⇒ 放弃安装。
        private static MethodBase FindB2ByShape()
        {
            Type outer = typeof(Thing).Assembly.GetType("Verse.AI.HaulAIUtility");
            if (outer == null) return null;
            if (MProcessor == null) return null;
            if (MRegionGetListerThings == null || MThingRequestForGroup == null || MListerThingsMatching == null) return null;
            MethodBase found = null;
            Type[] nested;
            try { nested = outer.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G318", e); return null; }
            foreach (Type t in nested)
            {
                MethodBase[] ms;
                try { ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly); }
                catch (Exception e) { Probe.ReportException(Slot, "G318", e); continue; }
                foreach (MethodBase m in ms)
                {
                    ParameterInfo[] ps;
                    try { ps = m.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G318", e); continue; }
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(Region)) continue;
                    List<G240.Ins> body;
                    string why;
                    if (!TryDecode(m, out body, out why)) continue;
                    if (!B2ShapeOk(body)) continue;
                    if (found != null && found != m) return null;   // 歧义护栏：形状不唯一 ⇒ 放弃安装
                    found = m;
                }
            }
            MB2 = found;
            return found;
        }

        // b__2 的形状判据：体内清单链四件套各恰 1（处理器调用 / ThingsMatching / ForGroup / get_ListerThings）。
        private static bool B2ShapeOk(List<G240.Ins> body)
        {
            if (body == null) return false;
            int nProc = 0, nTS = 0, nFG = 0, nL = 0;
            for (int i = 0; i < body.Count; i++)
            {
                G240.Ins c = body[i];
                MethodBase mb = c.operand as MethodBase;
                if (mb == null) continue;
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                if (SameMethod(mb, MProcessor)) nProc++;
                else if (SameMethod(mb, MListerThingsMatching)) nTS++;
                else if (SameMethod(mb, MThingRequestForGroup)) nFG++;
                else if (SameMethod(mb, MRegionGetListerThings)) nL++;
            }
            return nProc == 1 && nTS == 1 && nFG == 1 && nL == 1;
        }

        // 方法同一性比较（不同反射实例但同一元数据成员）
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            try { return a.Equals(b); } catch (Exception e) { Probe.ReportException(Slot, "G318", e); return false; }
        }

        
        private static int CountCallTo(List<CodeInstruction> body, MethodBase callee, out int firstIndex)
        {
            firstIndex = -1;
            if (body == null || callee == null) return 0;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodBase mb = ci.operand as MethodBase;
                if (!SameMethod(mb, callee)) continue;
                n++;
                if (n == 1) firstIndex = i;
            }
            return n;
        }
        // ── Transpiler：两处就地换 operand ──────────────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            // ⚠ 门禁复核：原第二道门 `State != null && !Gate.CanUse(State)` 已删 ——
            //   Patch() 时刻 ModuleState.Active 必为 false ⇒ Gate.CanUse 恒假 ⇒ 该门恒真 ⇒ 转译器从不注入；
            //   「Blocked ⇒ 原样放行」的语义已由上一行承担。
            if (MListContains == null || MListAdd == null || MirrorContainsFn == null || MirrorAddFn == null) return body;
            MethodBase owner = FindOwner(body);
            if (owner == null) return body;
            try
            {
                
                // 补丁点①（处理器）走**既有 Mirror 半边** —— 下面 Mirror 半边的语句逐字保留、一字不改。
                if (owner == MB2) return TranspileB2(body, instructions);

                int nC = 0, nA = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    
                    
                    //   阶段抛 MissingMethodException: Method not found: '?'（实测，MonoMod 建
                    
                    if (ReferenceEquals(body[i].operand, MListContains)) { body[i].operand = MirrorContainsFn; body[i].opcode = OpCodes.Call; nC++; }
                    else if (ReferenceEquals(body[i].operand, MListAdd)) { body[i].operand = MirrorAddFn; body[i].opcode = OpCodes.Call; nA++; }
                }
                // 命中数≠1 ⇒ 原样放行（安全降级：锚点找不到就 NOP 放行，成本复现）
                if (nC != 1 || nA != 1) { IL.One(State, nC == 1 ? nA : nC); return IL.Copy(instructions); }
            }
            catch (Exception e)
            {
                Gate.Block(State, "G318.改写/" + Gate.Desc(e));
                faults++;
                // 一并修复（Transpiler 纪律，同 G272 的处理方式）：失败返回未改写的新鲜副本。
                return IL.Copy(instructions);
            }
            return body;
        }

        
        //   为什么判定必须落在调用点侧（1.7 IL 实测）：
        
        
        
        
        //       ⇒ 只有 BFS 遍历会调它 ⇒ 改写点放在 b__2 体内即天然「只对 BFS 路径生效」，
        //         起始 region 的格级清单路径**完全不受影响**。
        
        
        //        + call GetIndexedHaulables(region, ref thingRequest)」（同样产出 1 个 List<Thing>）
        
        //   锚点不符 ⇒ 本半边原样放行（Mirror 去重半边不受影响），成本复现。
        private static List<CodeInstruction> TranspileB2(List<CodeInstruction> body, IEnumerable<CodeInstruction> instructions)
        {
            int nSrc = 0;
            try
            {
                int iL, iFG, iTS, iProc;
                if (miGetIndexedHaulables != null && fThingRequest != null &&
                    CountCallTo(body, MRegionGetListerThings, out iL) == 1 &&
                    CountCallTo(body, MThingRequestForGroup, out iFG) == 1 &&
                    CountCallTo(body, MListerThingsMatching, out iTS) == 1 &&
                    CountCallTo(body, MProcessor, out iProc) == 1 &&
                    iL >= 1 && iL < iFG && iFG < iTS && iTS < iProc &&
                    body[iL].opcode == OpCodes.Callvirt &&
                    body[iFG].opcode == OpCodes.Call &&
                    body[iTS].opcode == OpCodes.Callvirt &&
                    body[iProc].opcode == OpCodes.Call &&
                    body[iL - 1].opcode == OpCodes.Ldarg_1 &&
                    CountLdarg1(body) == 2)
                {
                    List<CodeInstruction> repl = new List<CodeInstruction>();
                    repl.Add(new CodeInstruction(OpCodes.Ldarg_1));            // region
                    repl.Add(new CodeInstruction(OpCodes.Ldarg_0));            // 显示类实例
                    repl.Add(new CodeInstruction(OpCodes.Ldflda, fThingRequest)); // &thingRequest（票据配方）
                    repl.Add(new CodeInstruction(OpCodes.Call, miGetIndexedHaulables)); // → List<Thing>
                    body.RemoveRange(iL - 1, iTS - (iL - 1) + 1);
                    body.InsertRange(iL - 1, repl);
                    nSrc = 1;
                }
            }
            catch (Exception e2)
            {
                idxFaults++;
                Gate.Block(State, "G318.配料索引改写/" + Gate.Desc(e2));
                if (nSrc == 1) idxSrcHits++; else idxSrcMiss++;
                // 一并修复（Transpiler 纪律）：失败返回未改写的新鲜副本，禁止半改写流。
                return IL.Copy(instructions);
            }
            if (nSrc == 1) idxSrcHits++; else idxSrcMiss++;
            return body;
        }
        private static MethodBase FindOwner(List<CodeInstruction> body)
        {
            // Harmony 传进来的指令流不带宿主身份信息 ⇒ 用「两条锚点各命中几次」判归属，
            // 判据与 Validate() 同一把尺子。
            int nC = 0, nA = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ReferenceEquals(ci.operand, MListContains)) nC++;
                if (ReferenceEquals(ci.operand, MListAdd)) nA++;
            }
            if (nC == 1 && nA == 1) return MProcessor;
            
            // 改用清单链判归属：ThingsMatching 恰 1 + 处理器调用恰 1（判据与 Validate() 同一把尺子）。
            if (MB2 != null)
            {
                int nTS = 0, nP = 0;
                foreach (CodeInstruction ci in body)
                {
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodBase mb = ci.operand as MethodBase;
                    if (SameMethod(mb, MListerThingsMatching)) nTS++;
                    else if (SameMethod(mb, MProcessor)) nP++;
                }
                if (nTS == 1 && nP == 1) return MB2;
            }
            return null;
        }

        public static void Clear()
        {
            Mirrors.Clear();
            mirrorCreates = 0;
            IngredientIndex.Clear();
            calls = mirrorHits = rebuilds = adds = fallbacks = faults = capStops = 0;
            idxHits = idxBuilds = idxScanned = idxFallbacks = idxFaults = idxSrcHits = idxSrcMiss = 0;
        }

        public static string Diagnostics()
        {
            return "G318 查重调用=" + calls + "｜镜像命中=" + mirrorHits + "｜整表重建=" + rebuilds +
                "｜同步写入=" + adds + "｜退避回放=" + fallbacks + "｜上限拦截=" + capStops +
                "｜fail-closed回放=" + fallbacks + "｜故障=" + faults +
                "｜FindFixedIngredientCount 指令条数指纹=" + ExpectedFindFixedInstr +
                "｜ThingListProcessor 指令条数指纹=" + ExpectedProcessorInstr +
                "｜配料索引命中=" + idxHits + "｜配料子清单构建=" + idxBuilds +
                "｜HaulableEver清单遍历项=" + idxScanned + "｜配料索引退回原版=" + idxFallbacks +
                "｜配料索引故障=" + idxFaults + "｜配料索引改写命中(BFS路径)=" + idxSrcHits + "｜配料索引改写未命中=" + idxSrcMiss;
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;
            t[0x1F] = 2;
            t[0x22] = 5;
            t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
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

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G318", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G318", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        public static string Report()
        {
            return "G318 calls=" + calls + "mirrorHits=" + mirrorHits + "rebuilds=" + rebuilds + "adds=" + adds + "fallbacks=" + fallbacks + "capStops=" + capStops + "faults=" + faults + "idxHits=" + idxHits + "idxBuilds=" + idxBuilds + "idxScanned=" + idxScanned + "idxFallbacks=" + idxFallbacks + "idxFaults=" + idxFaults + "idxSrcHits=" + idxSrcHits + "idxSrcMiss=" + idxSrcMiss + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
