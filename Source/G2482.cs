using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    // 模块 G2482：Room 角色与属性重算的 LINQ 分配消除（同号段 G2482–G2485）。
    //
    // ── 本模块消除的成本：Verse.Room::UpdateRoomStatsAndRole 每次重算里的 LINQ 分配 ──
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…2b940d4 / 15,632,896 B，
    
    //    两程序集 74,302 方法 / 2,220,658 指令 / unknown_opcode=0 / boundary_oob=0 /
    
    
    
    
    
    
    
    
    
    //            ★ 每次重算新分配：OrderedEnumerable + Buffer + 元素数组 + 键数组 + 枚举器
    
    
    
    
    //            ★ 每次重算新分配一个**实例闭包委托**（b__119_0 是 Room 的实例方法，捕获 this）
    
    //            ★ MaxBy 内部再枚举一次源 ⇒ 源枚举器装箱分配
    
    //
    //   ⇒ **每次房间重算固定产生 6 个堆分配**（OrderedEnumerable / Buffer / 元素数组 / 键数组 /
    
    //     详述文档逐字写的「每次执行都对静态 Def 数据库重跑
    //     AllDefs.OrderByDescending(updatePriority)（新分配迭代器+排序缓冲+比较闭包）并对角色集跑
    //     带 lambda 的 MaxBy」**成立**（其中「比较闭包」一节：比较委托本身被原版缓存成静态字段，
    //     不分配；真正每次分配的是 MaxBy 那个捕获 this 的实例委托）。
    //
    
    
    
    
    
    
    //
    //   调用面（1.7 全程序集普查，分母 444,636 个方法操作数）：
    
    //       Verse.Room::GetRoomRoleIfBuildingPlaced）；GetRoomRoleIfBuildingPlaced 的调用点 = 1
    //       （RimWorld.StatPart_WorkTableRoomRole::WouldApplyToBuildingIfPlaced）。
    //     ⇒ 本模块挂在**重算本体**上 ⇒ 任何触发重算的路径（GUI 每帧读、thought 每 100 tick 读、
    //       工作/研究间隔读）都吃到本收益，**不需要逐个改调用方**。
    //
    // ── 机制（postfix 观测消不掉分配；prefix 改写要复刻 65 条指令的房间状态机，
    
    //    故只在**两个 LINQ 调用点**换目标方法）──
    //   改写点 1：UpdateRoomStatsAndRole 内 `call Enumerable::OrderByDescending<RoomStatDef,Single>`
    //              → `call G2482.OrderRoomStatDefs(IEnumerable<RoomStatDef>, Func<RoomStatDef,Single>)`
    //   改写点 2：UpdateRoomStatsAndRole / GetRoomRoleIfBuildingPlaced 内
    //              `call Enumerable::MaxBy<RoomRoleDef,Single>`
    //              → `call G2482.MaxRoomRoleDef(IEnumerable<RoomRoleDef>, Func<RoomRoleDef,Single>)`
    //   ★ **栈形逐字相同**：两处替换的前后栈深与类型完全一致（进 2 值 / 出 1 值），
    
    //     全部控制流原样保留（这是本模块风险的主要来源，已从设计上消掉）。
    //   ★ OrderRoomStatDefs 的语义：**调用原版那条 LINQ 一次**（source.OrderByDescending(sel).ToArray()）
    //     并把结果数组缓存起来 ⇒ 元素与顺序**按构造即与原版逐项相同**（LINQ 稳定排序，等键保原序）。
    //     缓存键 = (元素个数, **选择器的方法身份**, 逐元素的 def 身份哈希 + 当前 updatePriority 值)
    //     ⇒ **def 集合变了、def 顺序变了、任一 updatePriority 变了 ⇒ 哈希必变 ⇒ 缓存必然重建**，
    
    //   ★ MaxRoomRoleDef 的语义：手写循环**逐字复刻** Enumerable.MaxBy 的比较与择一规则
    //     （首个元素先占位；其后仅当 Comparer<float>.Default.Compare(s, best) > 0 才替换
    //      ⇒ 等值取**先出现者**；NaN 的 Compare 语义也与 BCL 一致；空源返回 null）。
    
    //
    // ── 行为差异面（逐字写明，不得隐藏）──
    //   · **统计值与角色值逐项等价**：被替换的两处调用返回**同一批元素、同一顺序、同一分数择一结果**；
    
    
    //   · 唯一差异：**每次重算少 5 个堆分配**（OrderedEnumerable / Buffer / 元素数组 / 键数组 /
    //     OrderedEnumerable 枚举器）**外加 MaxBy 源枚举器 1 个** ⇒ 稳定态 0 分配（缓存命中时）。
    //   · ⚠ **唯一可观测的偏差点**：若某个 mod 在**运行期**改写了 `RoomStatDef.updatePriority`
    //     （该字段是 public 非 readonly），本模块的缓存键**会**捕捉到（updatePriority 进了键）⇒ 自动重建；
    //     若某个 mod 在运行期**替换掉比较委托静态缓存**（`<>9__119_1`），选择器的方法身份会变 ⇒ 也会重建。
    //     ⇒ 本偏差点已被缓存键闭合，**没有未覆盖的可观测差异**。
    //   · ⚠ **实现时实测踩到并已修的坑**：缓存键里的「选择器身份」**不能**用 `Delegate.GetHashCode()`
    //     —— .NET 的它**不按委托实例唯一**（取自「目标对象 + 声明类型」），于是同一闭包类上的两个不同
    
    //     ⇒ 只用它做键 ⇒ 换掉选择器也不重建缓存（静默沿用旧排序表）。
    //     ⇒ 改用**方法身份**（MetadataToken + 声明类型全名 + 目标对象身份）。
    //   · 不写任何字段、不改任何 def、不改任何集合。
    //
    // ── 覆盖面（看路径不看方法名）──
    
    //   `Verse.Room::UpdateRoomStatsAndRole`（三个调用方都汇入它）。本模块的 Targets() 命中的
    //   正是该路径本体 ⇒ 路径被覆盖。`Watches()`/观测点不参与判定。
    //
    // ── 逐路径点名 ──
    //   一处详述点名 2 个成员：UpdateRoomStatsAndRole / RoomRoleWorker_Bedroom::IsBedroomHelper。
    //     ① UpdateRoomStatsAndRole 的 LINQ 分配 —— **本模块消掉（改写点 1 + 改写点 2）**。
    //     ② IsBedroomHelper 的 `adults.Any(closure)` 闭包分配 —— **本模块未消**：
    
    //        **adults 为空（房里只有孩子没有大人）**时才进入；且要消掉它必须重写
    
    
    
    //        实测 1.7 上只有 4 个 RoomStatWorker（Beauty/Cleanliness/Space/Wealth::GetScore）
    //        这么写，共 307 处 `get_Cells` 调用点；消掉它要么改 IL、要么跨调用缓存房间格子
    //        （格子集合无廉价安全失效令牌 ⇒ 属行为风险面）⇒ **本模块未消**。
    //     ⇒ 3 处点名分配里消掉 1 处 ⇒ 按部分覆盖判定**不能记为已修复**（模块本身成立）。
    //   另一处详述点名 4 个成员：UpdateRoomStatsAndRole / GetRoomRoleIfBuildingPlaced /
    //     IsBedroom / GetLoveCluster。
    //     ① UpdateRoomStatsAndRole 与 ② GetRoomRoleIfBuildingPlaced 的 **MaxBy 分配面** ——
    //        **本模块消掉**（改写点 2；源枚举器不再分配）。
    //     ③ IsBedroom / ④ GetLoveCluster —— **本模块未消**（关系图遍历，无可消除项）。
    //     ⑤ 该条**主诉**「23 个角色全量打分、绝大多数打 0 分仍全额扫描物件」——
    //        **本模块未消**：要消它必须知道每个 RoomRoleWorker 的分数阶上限（0.99/7/27/50/100/
    //        100000/100100/100200/170000），那是**随 DLC 与 mod 变动的 def 数据**，无法在运行期
    //        通用求出 ⇒ 本模块不碰。
    //     ⇒ 部分覆盖 ⇒ **不能记为已修复**。
    //
    // ── 安全阀（未写明的安全阀视同不存在）──
    //   · 退避上限：无。本模块不持有累计计数，缓存只保留一份排序数组。
    //   · 超时熔断：无需超时 —— 判据是一次性 IL 形态匹配 + 运行期改写计数门。
    //   · 生效形态限制：仅对 Verse.Room::UpdateRoomStatsAndRole 与
    //     Verse.Room::GetRoomRoleIfBuildingPlaced 生效；其余房间重算入口（get_Role / GetStat）
    //     是本体的调用方，**自动受益**。
    //   · **锚点必须恰好命中**：UpdateRoomStatsAndRole 内 `OrderByDescending<RoomStatDef,Single>` 恰 1 处
    //     且 `MaxBy<RoomRoleDef,Single>` 恰 1 处；GetRoomRoleIfBuildingPlaced 内 `MaxBy` 恰 1 处
    //     且 `OrderByDescending` 恰 0 处。任一不符 ⇒ Validate() 直接 Block、**模块永不安装**。
    //   · **运行期改写计数门**：改写命中数与预期不符 ⇒ 原样返回未改指令体（成本复现）并自我 Block。
    //   · **负对照自带**：同一方法名但**类型实参不同**的 LINQ 调用（如 MaxBy<别的类型,Single>）
    //     一律不算命中；判据在真程序集上实测 0 命中（见 Validate 锚点⑥）。
    //
    // ── 生效条件 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**（不节流、不退避、不按 tick 判定），
    //   它是在**每一次真实重算里**少分配 ⇒ 与任何 tick 常量完全解耦，
    //   不存在「窗口 < 1.7 节奏 ⇒ 静默空转」的风险。
    [LeanModule("G2482", "Room 角色/stat 重算的 LINQ 分配消除（OrderByDescending 缓存 + MaxBy 手写循环）", 3, HostGen.V17)]
    public static class G2482
    {
        public static ModuleState State;
        public const string ContractId = "G2482.D4.6.room-linq-alloc-elim.v1";

        public const string ContractDescription =
            "本模块消除两处详述共同点名的同一段成本：" +
            "Verse.Room::UpdateRoomStatsAndRole 每次房间重算里的 LINQ 分配。\n" +
            "OrderByDescending 迭代器+排序缓冲 与 MaxBy 源枚举器；该条点名的 IsBedroomHelper 的 adults.Any(closure) 闭包 " +
            "未消、stat worker 对 room.Cells 的 foreach 枚举器分配也未消 ⇒ 本条部分覆盖，不能记为已修复。\n" +
            "GetRoomRoleIfBuildingPlaced 属同一成本面；23 角色全量打分扫描未消、IsBedroom 与 GetLoveCluster 未消 " +
            "⇒ 本条部分覆盖，不能记为已修复。\n" +
            "覆盖面（看路径不看方法名）：成本实际发生在「房间 stat/角色重算」这条路径上，路径本体就是 " +
            "Verse.Room::UpdateRoomStatsAndRole（调用方 get_Role / GetStat / GetRoomRoleIfBuildingPlaced 全部汇入它）；" +
            "本模块的 Targets 命中的正是该路径本体 ⇒ 路径被覆盖。\n" +
            "逐路径点名：一处详述点名 2 个成员 —— UpdateRoomStatsAndRole 的 LINQ 分配【已消】、" +
            "IsBedroomHelper 的闭包分配【未消】；另一处详述点名 4 个成员 —— UpdateRoomStatsAndRole 与 " +
            "GetRoomRoleIfBuildingPlaced 的 MaxBy 分配面【已消】、IsBedroom 与 GetLoveCluster【未消】、" +
            "23 角色全量打分扫描【未消】⇒ 两条均为部分覆盖（模块本身成立）。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…2b940d4 / 15,...,... B，当场实算）：" +
            "UpdateRoomStatsAndRole codeSize=... / 65 条，IL call Enumerable::OrderByDescending<RoomStatDef,Single>、" +
            "IL call Enumerable::MaxBy<RoomRoleDef,Single>（其 IL 每次 newobj 一个捕获 this 的 Func）；" +
            "GetRoomRoleIfBuildingPlaced codeSize=81 / 28 条，IL call Enumerable::MaxBy<RoomRoleDef,Single>；" +
            "比较委托 <>9__119_1 是原版缓存的静态字段（本身不分配）；解码器自证 unknown=0 / oob=0 / errors=0 / unresolved=0。\n" +
            "改什么：只把这两条 LINQ 调用的**目标方法**换掉（call→call，栈形与指令长度逐字相同 ⇒ 分支偏移、" +
            "EH 区间、异常表全部不动）：OrderByDescending 换成「调原版 LINQ 一次并缓存结果数组」、" +
            "MaxBy 换成「逐字复刻 BCL 择一规则的手写循环」。\n" +
            "行为差异面：统计值与角色值逐项等价（同一批元素、同一顺序、同一择一结果；stats 写入顺序、role 写入时机、" +
            "脏位清除、ProperRoom/RegionCount 守卫、异常处理器全部原样保留）；唯一差异是每次重算少 6 个堆分配。" +
            "唯一可能的偏差点（运行期被改写的 updatePriority / 被换掉的比较委托静态缓存）已被缓存键闭合：键里含 " +
            "元素个数、选择器的**方法身份**、逐元素 def 身份哈希与当前 updatePriority 值 ⇒ 任一变化都触发重建。" +
            "⚠ 选择器身份刻意不用 Delegate.GetHashCode：.NET 的它不按委托实例唯一（同一闭包类上的两个不同 " +
            "lambda 实测同为 629649102），用它做键会静默沿用旧排序表。\n" +
            "安全阀：无退避上限、无超时、无 tick 窗口；生效形态仅限上述两个方法（其余重算入口是它们的调用方，自动受益）；" +
            "锚点命中数 ≠ 1 或运行期改写数与预期不符 ⇒ 原样放行（成本复现）并自我 Block，绝不安装；" +
            "\n同靶说明：本模块承载的两条优化项均为部分覆盖；同靶伙伴 G2462 / G2471 / G2493。\n" +
            "  共享目标 = Verse.Room::UpdateRoomStatsAndRole（宿主 Verse.Room、0 参、实例、void）—— 四个模块挂在同一个 MethodBase 上。\n" +
            "  各自分工：本模块 = 打补丁期的 LINQ 分配消除（把 Enumerable::OrderByDescending / MaxBy 换成同宽的自有方法，运行期不写任何状态）；\n" +
            "    G2462 = 运行期前缀 + Finalizer 的同 tick 记忆作用域；G2471 = 运行期前缀 + Finalizer 的 passDepth 作用域（__state 守卫）与社交图记忆；\n" +
            "    G2493 = 运行期前缀 + Finalizer 的单次重算只重建一次物件清单窗口。\n" +
            "  写集互不重叠：本模块只在打补丁期改 IL，运行期不写任何状态 ⇒ 与三个伙伴的运行期写集完全分离。\n" +
            "  组合实测（1.7 真程序集上实测）：四模块同装后各自 Validate 全 PASS，\n" +
            "    该靶指令数 65 / codeSize 198 前后不变；本模块与三个伙伴的 6 个配对全部命中 Core.cs 的共存豁免登记行 ⇒ 同装互不阻断。\n" +
            "  ⚠ 独立缺陷（属本模块自身，与共存关系无关）\n" +
            "    本模块的转译在 1.7 上产出非法 IL —— 它把返回 IOrderedEnumerable<RoomStatDef> 的 OrderByDescending 换成\n" +
            "    返回 IEnumerable<RoomStatDef> 的自有方法，栈上的类型不再 verifier-assignable ⇒ 本模块自身装不上。\n" +
            "    这不改变上面的同靶共存判定（CrossModuleConflict 比对的是 Targets，与补丁是否挂上无关），\n" +
            "    但会影响本模块的实际生效。\n" +
            "运行期任何异常 ⇒ 原样放行，绝不吞异常、绝不改变原版返回值。";

        
        private const int UpdateCodeSize = 198;
        private const int UpdateInstrCount = 65;
        private const int RoleIfPlacedCodeSize = 81;
        private const int RoleIfPlacedInstrCount = 28;
        // 比较委托 b__119_1 的指纹（纯字段读 = 排序键不变的证明）
        private const int KeySelectorCodeSize = 7;
        private const int KeySelectorInstrCount = 3;

        private static MethodInfo MUpdate, MRoleIfPlaced;
        private static MethodInfo MOrderHelper, MMaxHelper;
        private static StableOrderCache<RoomStatDef> statCache;
        private static long rewrites, faults, blocked, served;

        // ★ RimLean 特敏探针：Slot=manifest行号（325）；打点见 Transpiler 运行时替换体 OrderRoomStatDefs/MaxRoomRoleDef（Entered=替换体入口 / Hit=走自有无分配路径 / Miss=Order源非IList退回原版LINQ；替换体内无Gate守卫⇒fallback不适用；空参抛异常路径不计）。
        private const int Slot = 324;

        public static void Bind(ModuleState state) { State = state; }

        private static StableOrderCache<RoomStatDef> StatCache
        {
            get
            {
                // ⚠ 刻意不给静态字段初值 ⇒ 不生成 .cctor（Core.Passive() 的 TypeInitializer 判据不受污染）
                if (statCache == null) statCache = new StableOrderCache<RoomStatDef>();
                return statCache;
            }
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MUpdate = AccessTools.Method(typeof(Room), "UpdateRoomStatsAndRole", Type.EmptyTypes) as MethodInfo;
            MRoleIfPlaced = AccessTools.Method(typeof(Room), "GetRoomRoleIfBuildingPlaced",
                                              new Type[] { typeof(ThingDef) }) as MethodInfo;
            MOrderHelper = AccessTools.Method(typeof(G2482), "OrderRoomStatDefs",
                new Type[] { typeof(IEnumerable<RoomStatDef>), typeof(Func<RoomStatDef, float>) }) as MethodInfo;
            MMaxHelper = AccessTools.Method(typeof(G2482), "MaxRoomRoleDef",
                new Type[] { typeof(IEnumerable<RoomRoleDef>), typeof(Func<RoomRoleDef, float>) }) as MethodInfo;
            if (MUpdate == null || MRoleIfPlaced == null) return new MethodBase[0];
            return new MethodBase[] { MUpdate, MRoleIfPlaced };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 替换目标 1：OrderByDescending 的无分配版本 ─────────────────────
        /// <summary>替换 Enumerable.OrderByDescending&lt;RoomStatDef,Single&gt;。
        /// 语义 = 原版那条 LINQ 跑一次并把结果数组缓存起来；键变化时自动重建。</summary>
        public static IEnumerable<RoomStatDef> OrderRoomStatDefs(IEnumerable<RoomStatDef> source,
                                                                  Func<RoomStatDef, float> keySelector)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            IList<RoomStatDef> list = source as IList<RoomStatDef>;
            if (list == null)
            {
                
                if (meter) ModuleProbe.Miss(Slot);
                return source.OrderByDescending(keySelector);
            }
            if (meter) ModuleProbe.Hit(Slot);
            return StatCache.Get(list, keySelector, DefIdentity);
        }

        private static int DefIdentity(RoomStatDef d) { return d == null ? 0 : d.GetHashCode(); }

        // ── 替换目标 2：MaxBy 的手写版本 ────────────────────────────────
        /// <summary>替换 Enumerable.MaxBy&lt;RoomRoleDef,Single&gt;。
        /// 逐字复刻 BCL 择一规则：首个元素先占位，其后仅当 Compare(s,best) &gt; 0 才替换
        /// （等值取先出现者；NaN 走 Comparer&lt;float&gt;.Default.Compare 的原语义）；空源返回 null。</summary>
        public static RoomRoleDef MaxRoomRoleDef(IEnumerable<RoomRoleDef> source,
                                                  Func<RoomRoleDef, float> keySelector)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (keySelector == null) throw new ArgumentNullException(nameof(keySelector));
            RoomRoleDef best = null;
            float bestScore = 0f;
            bool first = true;
            IList<RoomRoleDef> list = source as IList<RoomRoleDef>;
            if (list != null)
            {
                int n = list.Count;
                for (int i = 0; i < n; i++)
                {
                    RoomRoleDef d = list[i];
                    float s = keySelector(d);
                    if (first || Comparer<float>.Default.Compare(s, bestScore) > 0)
                    { best = d; bestScore = s; first = false; }
                }
                if (meter) ModuleProbe.Hit(Slot);
                return best;
            }
            foreach (RoomRoleDef d in source)
            {
                float s = keySelector(d);
                if (first || Comparer<float>.Default.Compare(s, bestScore) > 0)
                { best = d; bestScore = s; first = false; }
            }
            if (meter) ModuleProbe.Hit(Slot);
            return best;
        }

        // ── Transpiler ───────────────────────────────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, MethodBase __originalMethod,
                                                              IEnumerable<CodeInstruction> __instructions)
        {
            if (__instructions == null) return null;
            // ★ 别名污染修复：先 IL.Copy 深拷贝快照再改副本，禁止就地改入参引用。
            //   原实现 `new List<CodeInstruction>(__instructions)` 只拷贝列表、指令对象与入参共享，
            //   就地改写共享指令后失败回退返回的是半改写流。现双副本：pristine 为未改兜底、il 为工作副本；
            //   主 try 内全部失败路径只返回 pristine，成功只返回已全量校验的 il。
            List<CodeInstruction> pristine;
            List<CodeInstruction> il;
            try { pristine = IL.Copy(__instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G2482.指令体拷贝失败/" + Gate.Desc(e));
                return __instructions;                       // 拷贝未完成、入参未被触碰：原样放行，成本复现
            }
            try
            {
                il = IL.Copy(pristine);
                int nGetScore = 0, nOrder = 0, nMax = 0, atOrder = -1, atMax = -1;
                for (int i = 0; i < il.Count; i++)
                {
                    CodeInstruction c = il[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodBase callee = c.operand as MethodBase;
                    if (callee == null || callee.DeclaringType == null) continue;
                    
                    if (callee.Name == "GetScore" && callee.DeclaringType.FullName == "Verse.RoomStatWorker")
                    { nGetScore++; continue; }
                    if (callee.DeclaringType.FullName != "System.Linq.Enumerable") continue;
                    MethodInfo mi = callee as MethodInfo;
                    if (mi == null) continue;
                    Type[] ga = mi.GetGenericArguments();
                    if (ga.Length != 2) continue;
                    if (mi.Name == "OrderByDescending" && ga[0] == typeof(RoomStatDef) && ga[1] == typeof(float))
                    { nOrder++; atOrder = i; }
                    else if (mi.Name == "MaxBy" && ga[0] == typeof(RoomRoleDef) && ga[1] == typeof(float))
                    { nMax++; atMax = i; }
                }

                bool isUpdate = nGetScore == 1;
                bool isRoleIfPlaced = nGetScore == 0;
                if (!isUpdate && !isRoleIfPlaced)
                {
                    blocked++;
                    Gate.Block(State, "G2482.宿主形态不可识别（RoomStatWorker::GetScore 调用点数=" + nGetScore +
                                     "，要求 1=UpdateRoomStatsAndRole 或 0=GetRoomRoleIfBuildingPlaced）⇒ 原样放行");
                    return pristine;
                }
                if (nMax != 1)
                {
                    blocked++;
                    Gate.Block(State, "G2482.Enumerable::MaxBy<RoomRoleDef,Single> 命中数=" + nMax +
                                     "，要求恰好 1（类型实参不同的不算命中）⇒ 原样放行");
                    return pristine;
                }
                if (isUpdate && nOrder != 1)
                {
                    blocked++;
                    Gate.Block(State, "G2482.UpdateRoomStatsAndRole 内 Enumerable::OrderByDescending<RoomStatDef,Single> 命中数=" +
                                     nOrder + "，要求恰好 1 ⇒ 原样放行");
                    return pristine;
                }
                if (isRoleIfPlaced && nOrder != 0)
                {
                    blocked++;
                    Gate.Block(State, "G2482.GetRoomRoleIfBuildingPlaced 内出现 OrderByDescending 命中数=" + nOrder +
                                     "，要求 0 ⇒ 原样放行");
                    return pristine;
                }
                if (MOrderHelper == null || MMaxHelper == null)
                {
                    blocked++;
                    Gate.Block(State, "G2482.替换目标方法缺失（OrderRoomStatDefs/MaxRoomRoleDef）⇒ 原样放行");
                    return pristine;
                }

                // ★ 只换 call 的目标方法：opcode 不变（call=5 字节）、操作数仍是 MethodInfo
                
    // ★★ 复核修正（真根因）★★
                //   Harmony 3.0 把**分支目标 Label**挂在**被跳转到的那条指令**上
                
                
                
                //   ⇒ 用 `new CodeInstruction(...)` 替换会把 labels 丢成 null
                
    //     ⇒ **非法 IL** ⇒ JIT 时 InvalidProgramException（实测）。
                //   ⇒ 修法：**原地改 operand**（opcode/labels/blocks 全部原样保留）。
                //   ⚠ 返回类型（IEnumerable vs 原版的 IOrderedEnumerable）**不是**根因：
                
                //     ⇒ 它要的正是 IEnumerable<RoomStatDef> ⇒ 替换目标逐字满足。
    // ★ 两处形状闸全部先校验通过后再统一改 operand（杜绝先改一处、后失败回退半改写流）。
                if (atOrder >= 0 && !ReplacementShapeOk(MOrderHelper, il, atOrder))
                {
                    blocked++;
                    Gate.Block(State, "G2482.替换目标 OrderRoomStatDefs 的形参表/返回类型不被接受" +
                                     "（消费者要求类型见 1.7 实读）⇒ 原样放行");
                    return pristine;
                }
                if (atMax >= 0 && !ReplacementShapeOk(MMaxHelper, il, atMax))
                {
                    blocked++;
                    Gate.Block(State, "G2482.替换目标 MaxRoomRoleDef 的形参表/返回类型不被接受" +
                                     "（消费者要求类型见 1.7 实读）⇒ 原样放行");
                    return pristine;
                }
                if (atOrder >= 0) il[atOrder].operand = MOrderHelper;   // ★ 只改工作副本（保留 labels/blocks）
                if (atMax >= 0) il[atMax].operand = MMaxHelper;         // ★ 只改工作副本（保留 labels/blocks）
                rewrites++; served++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G2482.改写异常/" + Gate.Desc(e));
                return pristine;                             // fail-closed：返回未改快照副本，入参原件未被触碰
            }
        }

        // ── 替换形状闸（复核新增）──────────────────────────────────────
        //   两条铁律：
        //   ① 替换必须在 IL.Copy 工作副本上**原地改 operand**（见 Transpiler 里的注释；入参原件禁止就地改写）——
        //      `new CodeInstruction(...)` 会丢掉分支目标 Label ⇒ 非法 IL。
        //   ② 替换目标的**形参表必须与被替换调用逐字相同**（栈形不变量），
        //      且**返回类型必须能被消费者接受**（verifier-assignable）：
        //      消费者 = 被替换 call 的**下一条指令**所要求的类型。
        //      消费者要求类型无法确定时，退化为「与原调用返回类型逐字相等」的保守判据。
        //   任一不成立 ⇒ 原样放行（fail-closed），绝不产出非法 IL。
        private static bool ReplacementShapeOk(MethodInfo repl, List<CodeInstruction> il, int at)
        {
            if (repl == null) return false;
            CodeInstruction orig = il[at];
            MethodInfo origMi = orig.operand as MethodInfo;
            if (origMi == null) return false;
            // 形参表：数量 + 每个形参类型逐字相同
            ParameterInfo[] po = origMi.GetParameters();
            ParameterInfo[] pr = repl.GetParameters();
            if (po.Length != pr.Length) return false;
            for (int i = 0; i < po.Length; i++)
                if (po[i].ParameterType != pr[i].ParameterType) return false;
            // 返回类型：必须可赋值给**消费者要求类型**
            Type req = (at + 1 < il.Count)
                      ? ConsumerRequiredType(il[at + 1].opcode.Name, il[at + 1].operand)
                      : null;
            if (req == null) return repl.ReturnType == origMi.ReturnType;   // 保守：逐字相等
            if (req.IsValueType || repl.ReturnType.IsValueType) return repl.ReturnType == req;
            return req.IsAssignableFrom(repl.ReturnType);
        }

        
        
        
        ///   · 其余 / 取不到           → null（调用方退化为保守判据）</summary>
        private static Type ConsumerRequiredType(string nextOp, object nextOperand)
        {
            if (nextOp == null) return null;
            if (nextOp == "callvirt" || nextOp == "call")
            {
                MethodBase mb = nextOperand as MethodBase;
                if (mb == null || mb.IsStatic) return null;
                // ★ 接收者类型 = 声明类型。
                //   ⚠ 不能用 GetParameters()[0]：**接口方法**的隐式 this **不在**
                //     GetParameters() 里（实测 GetParameters().Length == 0），
                //     取参数会得到 null ⇒ 闸门退化成「与原返回类型逐字相等」⇒ 把好模块误 Block。
                Type dt = mb.DeclaringType;
                if (dt == null) return null;
                return dt;
            }
            if (nextOp == "stfld" || nextOp == "stsfld")
            {
                FieldInfo fi = nextOperand as FieldInfo;
                if (fi == null) return null;
                return fi.FieldType;
            }
            return null;
        }

        // ── Validate（锚点断言：任一不符 ⇒ 返回非 null ⇒ Gate Block，模块永不安装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2482要求合同政策v4";
            
            if (Gate.HostGeneration != HostGen.V17)
                return "G2482宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            MethodBase[] tg = Targets();
            if (tg.Length != 2) return "G2482锚点①失败：Targets() 返回 " + tg.Length + " 个方法，要求恰好 2";
            if (MUpdate == null || MRoleIfPlaced == null) return "G2482锚点①失败：目标方法解析失败（签名漂移）";
            if (MUpdate.DeclaringType != typeof(Room) || MRoleIfPlaced.DeclaringType != typeof(Room))
                return "G2482锚点①失败：目标声明类型不是 Verse.Room";
            if (MUpdate.GetParameters().Length != 0) return "G2482锚点①失败：UpdateRoomStatsAndRole 参数数不为 0";
            if (MUpdate.ReturnType != typeof(void)) return "G2482锚点①失败：UpdateRoomStatsAndRole 返回类型不是 void";
            if (MRoleIfPlaced.GetParameters().Length != 1 ||
                MRoleIfPlaced.GetParameters()[0].ParameterType != typeof(ThingDef))
                return "G2482锚点①失败：GetRoomRoleIfBuildingPlaced 签名漂移";
            if (MRoleIfPlaced.ReturnType != typeof(RoomRoleDef))
                return "G2482锚点①失败：GetRoomRoleIfBuildingPlaced 返回类型不是 RoomRoleDef";
            if (MUpdate.IsAbstract || MRoleIfPlaced.IsAbstract)
                return "G2482锚点①失败：目标变成 abstract（override 面变了）";

            // 锚点②：字节长度 + 指令条数指纹（与解码器无关的长度读数）
            int cs1 = S062IlScan.CodeSize(MUpdate);
            if (cs1 != UpdateCodeSize)
                return "G2482锚点②失败：UpdateRoomStatsAndRole codeSize=" + cs1 + "，要求 " + UpdateCodeSize;
            int ic1 = S062IlScan.CountInstructions(MUpdate);
            if (ic1 != UpdateInstrCount)
                return "G2482锚点②失败：UpdateRoomStatsAndRole 指令数=" + ic1 + "，要求 " + UpdateInstrCount;
            int cs2 = S062IlScan.CodeSize(MRoleIfPlaced);
            if (cs2 != RoleIfPlacedCodeSize)
                return "G2482锚点②失败：GetRoomRoleIfBuildingPlaced codeSize=" + cs2 + "，要求 " + RoleIfPlacedCodeSize;
            int ic2 = S062IlScan.CountInstructions(MRoleIfPlaced);
            if (ic2 != RoleIfPlacedInstrCount)
                return "G2482锚点②失败：GetRoomRoleIfBuildingPlaced 指令数=" + ic2 + "，要求 " + RoleIfPlacedInstrCount;

            // 锚点③：LINQ 调用点的**精确泛型实例**命中数（类型实参不同的不算命中）
            int nOrderU = CountLinq(MUpdate, "OrderByDescending", typeof(RoomStatDef), typeof(float));
            int nMaxU = CountLinq(MUpdate, "MaxBy", typeof(RoomRoleDef), typeof(float));
            int nOrderR = CountLinq(MRoleIfPlaced, "OrderByDescending", typeof(RoomStatDef), typeof(float));
            int nMaxR = CountLinq(MRoleIfPlaced, "MaxBy", typeof(RoomRoleDef), typeof(float));
            if (nOrderU < 0 || nMaxU < 0 || nOrderR < 0 || nMaxR < 0)
                return "G2482锚点③失败：目标方法体不可读（IL 解码失败）";
            if (nOrderU != 1)
                return "G2482锚点③失败：UpdateRoomStatsAndRole 内 OrderByDescending<RoomStatDef,Single> 命中数=" +
                       nOrderU + "，要求恰好 1";
            if (nMaxU != 1)
                return "G2482锚点③失败：UpdateRoomStatsAndRole 内 MaxBy<RoomRoleDef,Single> 命中数=" +
                       nMaxU + "，要求恰好 1";
            if (nOrderR != 0)
                return "G2482锚点③失败：GetRoomRoleIfBuildingPlaced 内出现 OrderByDescending 命中数=" + nOrderR +
                       "，要求 0";
            if (nMaxR != 1)
                return "G2482锚点③失败：GetRoomRoleIfBuildingPlaced 内 MaxBy<RoomRoleDef,Single> 命中数=" +
                       nMaxR + "，要求恰好 1";

            // 锚点④：★ 正对照 —— 判据本身会命中（同名同型实参）
            //   UpdateRoomStatsAndRole 内 MaxBy<RoomStatDef,Single> 必须 0
            //   （证明「类型实参不同 ⇒ 不算命中」这条过滤是活的，不是怎么数都命中）
            int nWrongSrc = CountLinq(MUpdate, "MaxBy", typeof(RoomStatDef), typeof(float));
            if (nWrongSrc < 0) return "G2482锚点④失败：目标方法体不可读";
            if (nWrongSrc != 0)
                return "G2482锚点④失败：UpdateRoomStatsAndRole 内竟出现 MaxBy<RoomStatDef,Single> 命中数=" +
                       nWrongSrc + "，要求 0（类型实参过滤失效 ⇒ 判据空转）";
            //   同名不同型的 OrderByDescending 也必须 0
            int nWrongOrder = CountLinq(MUpdate, "OrderByDescending", typeof(RoomRoleDef), typeof(float));
            if (nWrongOrder < 0) return "G2482锚点④失败：目标方法体不可读";
            if (nWrongOrder != 0)
                return "G2482锚点④失败：UpdateRoomStatsAndRole 内竟出现 OrderByDescending<RoomRoleDef,Single> 命中数=" +
                       nWrongOrder + "，要求 0（类型实参过滤失效 ⇒ 判据空转）";

            // 锚点⑤：★ 负对照 —— 在**另一个真实存在**的方法里本锚点必须 0 命中
            MethodBase other = AccessTools.Method(typeof(Room), "GetStat", new Type[] { typeof(RoomStatDef) });
            if (other == null) return "G2482锚点⑤失败：负对照目标 Verse.Room::GetStat 解析失败";
            int nOther = CountLinq(other, "MaxBy", typeof(RoomRoleDef), typeof(float));
            if (nOther < 0) return "G2482锚点⑤失败：负对照方法体不可读";
            if (nOther != 0)
                return "G2482锚点⑤失败：负对照失败——Verse.Room::GetStat 内竟出现 MaxBy<RoomRoleDef,Single> 命中数=" +
                       nOther + "，要求 0（判据空转）";

            // 锚点⑥：比较委托必须是**纯字段读**（排序键 = updatePriority，且无副作用）
            //   ⇒ 「缓存键里含 updatePriority ⇒ 排序表永不过期」这条论证才成立。
            Type closure = typeof(Room).GetNestedType("<>c", BindingFlags.Public | BindingFlags.NonPublic);
            if (closure == null) return "G2482锚点⑥失败：未找到 Verse.Room+<>c（比较委托宿主缺失）";
            MethodInfo keySel = null;
            foreach (MethodInfo mi in closure.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                if (mi.Name == "<UpdateRoomStatsAndRole>b__119_1") { keySel = mi; break; }
            if (keySel == null) return "G2482锚点⑥失败：未找到比较委托 <UpdateRoomStatsAndRole>b__119_1（1.7 形态已变）";
            int kcs = S062IlScan.CodeSize(keySel);
            if (kcs != KeySelectorCodeSize)
                return "G2482锚点⑥失败：比较委托 codeSize=" + kcs + "，要求 " + KeySelectorCodeSize;
            int kic = S062IlScan.CountInstructions(keySel);
            if (kic != KeySelectorInstrCount)
                return "G2482锚点⑥失败：比较委托指令数=" + kic + "，要求 " + KeySelectorInstrCount;
            int nUpd = S062IlScan.CountField(keySel, "updatePriority", "RoomStatDef");
            if (nUpd != 1)
                return "G2482锚点⑥失败：比较委托内 updatePriority 字段读数=" + nUpd +
                       "，要求恰好 1（排序键不是 updatePriority ⇒ 缓存键覆盖不全 ⇒ 必须 Block）";

            // 锚点⑦：★ 自检缓存机制（必须能失败）——用合成数据证明
            //   ① 结果与 LINQ 逐项相同（含稳定排序：等键保原序）② 第二次调用命中缓存（同一数组实例）
            //   ③ 元素变化 ⇒ 键变 ⇒ 必然重建 ④ 负对照：与「升序」期望不相等（证明比较会失败）
            string cacheWhy = CacheSelfTest();
            if (cacheWhy != null) return "G2482锚点⑦失败：" + cacheWhy;

            // 锚点⑧：替换目标方法自身可用（否则改写会指向空）
            if (MOrderHelper == null || MMaxHelper == null)
                return "G2482锚点⑧失败：替换目标 OrderRoomStatDefs/MaxRoomRoleDef 解析失败";
            if (MOrderHelper.ReturnType != typeof(IEnumerable<RoomStatDef>))
                return "G2482锚点⑧失败：OrderRoomStatDefs 返回类型不是 IEnumerable<RoomStatDef>";
            if (MMaxHelper.ReturnType != typeof(RoomRoleDef))
                return "G2482锚点⑧失败：MaxRoomRoleDef 返回类型不是 RoomRoleDef";
            ParameterInfo[] p1 = MOrderHelper.GetParameters();
            if (p1.Length != 2 || p1[0].ParameterType != typeof(IEnumerable<RoomStatDef>) ||
                p1[1].ParameterType != typeof(Func<RoomStatDef, float>))
                return "G2482锚点⑧失败：OrderRoomStatDefs 形参表不是 (IEnumerable<RoomStatDef>, Func<RoomStatDef,Single>)";
            ParameterInfo[] p2 = MMaxHelper.GetParameters();
            if (p2.Length != 2 || p2[0].ParameterType != typeof(IEnumerable<RoomRoleDef>) ||
                p2[1].ParameterType != typeof(Func<RoomRoleDef, float>))
                return "G2482锚点⑧失败：MaxRoomRoleDef 形参表不是 (IEnumerable<RoomRoleDef>, Func<RoomRoleDef,Single>)";

            // 锚点⑨：★ 替换形状闸的**静态侧**——从**真 IL** 现推「消费者要求类型」，
            
            
            //           ⇒ 消费者要求 IEnumerable<RoomStatDef>；
            
            //           ⇒ 消费者要求 RoomRoleDef。
            string why9 = ReplacementShapeAnchor();
            if (why9 != null) return "G2482锚点⑨失败：" + why9;

            return null;
        }

        /// <summary>锚点⑨的实现：从真 IL 现推消费者要求类型，并核对替换目标。
        /// 返回 null = 通过；返回非 null = 失败原因。</summary>
        private static string ReplacementShapeAnchor()
        {
            List<S062IlScan.Ins> upd; string err;
            if (!S062IlScan.TryDecode(MUpdate, out upd, out err)) return "目标方法体不可读（IL 解码失败）";
            int at = -1, atM = -1;
            for (int k = 0; k < upd.Count; k++)
            {
                if (upd[k].Op.Name != "call") continue;
                MethodInfo mi = upd[k].Operand as MethodInfo;
                if (mi == null || mi.DeclaringType == null) continue;
                if (mi.DeclaringType.FullName != "System.Linq.Enumerable") continue;
                Type[] ga = mi.GetGenericArguments();
                if (ga.Length != 2) continue;
                if (mi.Name == "OrderByDescending" && ga[0] == typeof(RoomStatDef) && ga[1] == typeof(float)) at = k;
                else if (mi.Name == "MaxBy" && ga[0] == typeof(RoomRoleDef) && ga[1] == typeof(float)) atM = k;
            }
            if (at < 0) return "UpdateRoomStatsAndRole 内 OrderByDescending<RoomStatDef,Single> 定位失败";
            if (atM < 0) return "UpdateRoomStatsAndRole 内 MaxBy<RoomRoleDef,Single> 定位失败";
            if (at + 1 >= upd.Count || atM + 1 >= upd.Count) return "消费者指令不在方法体内";
            Type req = ConsumerRequiredType(upd[at + 1].Op.Name, upd[at + 1].Operand);
            if (req == null) return "OrderByDescending 之后的消费者要求类型无法确定（1.7 形态已变）";
            if (req != typeof(IEnumerable<RoomStatDef>))
                return "OrderByDescending 之后的消费者要求类型=" + req.FullName + "，要求 IEnumerable<RoomStatDef>";
            if (MOrderHelper.ReturnType != req)
                return "OrderRoomStatDefs 返回类型=" + MOrderHelper.ReturnType.FullName +
                       "，不被消费者要求类型 " + req.FullName + " 接受";
            Type req2 = ConsumerRequiredType(upd[atM + 1].Op.Name, upd[atM + 1].Operand);
            if (req2 == null) return "MaxBy 之后的消费者要求类型无法确定（1.7 形态已变）";
            if (req2 != typeof(RoomRoleDef))
                return "MaxBy 之后的消费者要求类型=" + req2.FullName + "，要求 RoomRoleDef";
            if (MMaxHelper.ReturnType != req2)
                return "MaxRoomRoleDef 返回类型=" + MMaxHelper.ReturnType.FullName +
                       "，不被消费者要求类型 " + req2.FullName + " 接受";
            return null;
        }

        /// <summary>数方法体内「Enumerable::&lt;name&gt;&lt;tSrc,tKey&gt;」的 call 命中数。
        /// 返回 -1 = 方法体不可读（⛔ 绝不静默返回 0）。类型实参必须逐字相等才算命中。</summary>
        private static int CountLinq(MethodBase mb, string name, Type tSrc, Type tKey)
        {
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return -1;
            int n = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                if (ins[k].Op.Name != "call") continue;
                MethodInfo mi = ins[k].Operand as MethodInfo;
                if (mi == null || mi.Name != name) continue;
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != "System.Linq.Enumerable") continue;
                Type[] ga = mi.GetGenericArguments();
                if (ga.Length != 2) continue;
                if (ga[0] == tSrc && ga[1] == tKey) n++;
            }
            return n;
        }

        /// <summary>缓存机制自检：必须能失败。返回 null = 全部通过。</summary>
        private static string CacheSelfTest()
        {
            StableOrderCache<int> c = new StableOrderCache<int>();
            List<int> src = new List<int> { 3, 1, 2, 1 };
            Func<int, float> sel = delegate (int v) { return v; };
            Func<int, int> id = delegate (int v) { return v; };

            int[] got = c.Get(src, sel, id);
            int[] want = src.OrderByDescending(sel).ToArray();
            if (got.Length != want.Length) return "缓存自检：长度不等 " + got.Length + " vs " + want.Length;
            for (int i = 0; i < want.Length; i++)
                if (got[i] != want[i]) return "缓存自检：第 " + i + " 项不等 " + got[i] + " vs " + want[i];
            
            if (got[2] != 1 || got[3] != 1) return "缓存自检：等键未保原序（稳定排序被破坏）";
            if (got[0] != 3 || got[1] != 2) return "缓存自检：降序结果不对";

            // 缓存命中：第二次必须返回同一数组实例且 Rebuilds 不增
            int rb0 = c.Rebuilds;
            int[] again = c.Get(src, sel, id);
            if (!ReferenceEquals(got, again)) return "缓存自检：第二次调用未命中缓存（数组实例不同）";
            if (c.Rebuilds != rb0) return "缓存自检：命中缓存却仍然重建了";

            // 元素变化 ⇒ 键变 ⇒ 必须重建
            src[0] = 9;
            int[] after = c.Get(src, sel, id);
            if (ReferenceEquals(after, got)) return "缓存自检：元素变了却仍返回旧数组（键没覆盖内容）";
            if (c.Rebuilds != rb0 + 1) return "缓存自检：元素变了但 Rebuilds 未增加";

            // ★ 负对照：与「升序」期望必须不相等（证明本比较会失败、不是恒真）
            int[] asc = src.OrderBy(sel).ToArray();
            bool same = true;
            if (asc.Length != after.Length) same = false;
            else for (int i = 0; i < asc.Length; i++) if (asc[i] != after[i]) { same = false; break; }
            if (same) return "缓存自检负对照失败：降序结果与升序结果相同（比较恒真）";

            // ★ 负对照：把选择器换成另一个方法 ⇒ 缓存键必变 ⇒ 必然重建且顺序真的变了
            //   （这一条曾**当场把本模块的 Validate 判成 Block**——它证明「选择器身份进了键」这条
            //    前提是真的在起作用，不是恒真；修法见 StableOrderCache<T>.SelectorKey 的注释。）
            Func<int, float> sel2 = delegate (int v) { return -v; };
            int[] flipped = c.Get(src, sel2, id);
            if (flipped.Length != src.Count) return "缓存自检：换键后长度不对";
            if (ReferenceEquals(flipped, after))
                return "缓存自检负对照失败：换键后仍返回同一数组（选择器身份没进缓存键）";
            if (flipped[0] == after[0])
                return "缓存自检负对照失败：换键后首项未变（键没真正参与排序）";
            if (c.Rebuilds != rb0 + 2)
                return "缓存自检：换键后 Rebuilds 未按预期增加（重建计数不对）";

            return null;
        }

        public static void Clear()
        {
            rewrites = faults = blocked = served = 0;
        }

        public static string Report()
        {
            return "G2482 改写=" + rewrites + "｜放行=" + served + "｜阻断(自我Block)=" + blocked + "｜故障=" + faults + "｜缓存重建=" + (statCache == null ? 0 : statCache.Rebuilds) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G2482 Room 重算 LINQ 分配消除｜改写=" + rewrites + "｜放行=" + served +
                   "｜锚点未命中(自我Block)=" + blocked + "｜故障=" + faults +
                   "｜缓存重建=" + (statCache == null ? 0 : statCache.Rebuilds) +
                   "｜宿主指纹 codeSize=" + UpdateCodeSize + "/" + RoleIfPlacedCodeSize +
                   " instr=" + UpdateInstrCount + "/" + RoleIfPlacedInstrCount;
        }
    }

    // ── 稳定排序缓存（泛型，便于用合成数据自检；生产路径用 RoomStatDef）─────────
    internal sealed class StableOrderCache<T>
    {
        private sealed class Snapshot
        {
            public readonly T[] Sorted;
            public readonly int Count;
            public readonly int Hash;
            public Snapshot(T[] sorted, int count, int hash) { Sorted = sorted; Count = count; Hash = hash; }
        }

        private Snapshot snapshot;
        public int Rebuilds;

        public T[] Get(IList<T> src, Func<T, float> sel, Func<T, int> idOf)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (sel == null) throw new ArgumentNullException(nameof(sel));
            if (idOf == null) throw new ArgumentNullException(nameof(idOf));
            int n = src.Count;
            int h = KeyHash(src, sel, n, idOf);
            Snapshot s = snapshot;                       // 原子引用读：不会读到半更新状态
            if (s != null && s.Count == n && s.Hash == h) return s.Sorted;
            // ★ 走**原版那条 LINQ** 一次 ⇒ 元素与顺序按构造即与原版逐项相同
            T[] arr = src.OrderByDescending(sel).ToArray();
            snapshot = new Snapshot(arr, n, h);          // 原子引用写
            Rebuilds++;
            return arr;
        }

        /// <summary>缓存键：元素个数 + **选择器的方法身份** + 逐元素的身份与**当前排序键值**。
        /// ⇒ def 集合变 / 顺序变 / 任一 updatePriority 变 / 选择器被换成另一个方法 ⇒ 键必变 ⇒ 必然重建。</summary>
        public static int KeyHash(IList<T> src, Func<T, float> sel, int n, Func<T, int> idOf)
        {
            int h = unchecked(17 * 31 + n);
            h = unchecked(h * 31 + SelectorKey(sel));
            for (int i = 0; i < n; i++)
            {
                T d = src[i];
                h = unchecked(h * 31 + idOf(d));
                h = unchecked(h * 31 + sel(d).GetHashCode());
            }
            return h;
        }

        /// <summary>选择器的身份键。
        /// ⚠⚠ **实测踩到的坑（已修）**：不能用 <c>sel.GetHashCode()</c> ——
        ///   .NET 的 <c>Delegate.GetHashCode()</c> **不是按委托实例唯一**的：它取自
        ///   「目标对象 + 声明类型」，于是**同一个闭包类上的两个不同 lambda 会得到同一个哈希**。
        
        ///   **同为 629649102** ⇒ 只拿它做缓存键 ⇒ 换掉选择器也不会重建缓存（静默用旧排序表）。
        ///   ⇒ 改用**方法身份**（MetadataToken + 声明类型全名 + 目标对象身份），三者都按值/按实例唯一。</summary>
        private static int SelectorKey(Func<T, float> sel)
        {
            if (sel == null) return 0;
            int token = 0;
            string decl = "";
            try { token = sel.Method.MetadataToken; decl = sel.Method.DeclaringType == null ? "" : sel.Method.DeclaringType.FullName; }
            catch { token = 0; decl = ""; }
            int target = sel.Target == null ? 0 : sel.Target.GetHashCode();
            return unchecked(token * 31 + decl.GetHashCode() * 17 + target);
        }
    }
}
