using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G40 · 聚会/仪式随机落位改为免分配直扫（子维度 D2.4）
    //
    // 消除的条目所列成本：
    
    //   原文（逐字）：「RCellFinder.TryFindRandomCellInGatheringArea与WithRadius版本对room.Cells
    //   （整室≤100格）或可及近邻cell走IEnumerable.Where(闭包).TryRandomElement，validator闭包内含
    //   Standable/IsForbidden/CanReserveAndReach逐格判定；TryFindRandomCellAroundTarget对
    //   target.OccupiedRect().ExpandedBy(1).EdgeCells同样Where+TryRandomElement。聚会期间每宾客
    //   周期性触发，属小额但高频的分配与重复验证。」
    //
    // 本条 key 的点名方法集 = { GenGrid.Standable, ForbidUtility.IsForbidden,
    //   ReservationUtility.CanReserveAndReach, GatheringsUtility.TryFindRandomCellAroundTarget,
    
    //
    // ── 2026-10-14 订正：上一版头注写的「五者**全部**落在 TryFindRandomCellAroundTarget 一条调用链上，
    //   本模块对该 key 构成全覆盖（非部分覆盖）」**是错的**，此处按 IL 事实改写：
    //   G40 已挂的那条链上，谓词闭包 b__0 用的是 ReservationUtility.**CanReserveSittableOrSpot**
    
    
    //   它只出现在下面这两条**尚未覆盖**的链上：
    //     GatheringsUtility.TryFindRandomCellInGatheringArea
    //     GatheringsUtility.TryFindRandomCellInGatheringAreaWithRadius
    
    //
    // 挂载点（三个，1.7 实测签名/参数名逐字核对）：
    //   ① GatheringsUtility.TryFindRandomCellAroundTarget(Pawn pawn, Thing target, out IntVec3 result)
    //   ② GatheringsUtility.TryFindRandomCellInGatheringArea(Pawn pawn, Predicate<IntVec3> cellValidator, out IntVec3 result)
    //   ③ GatheringsUtility.TryFindRandomCellInGatheringAreaWithRadius(Pawn pawn, float radius, Predicate<IntVec3> cellValidator, out IntVec3 result)
    
    //
    // ① 的 1.7 IL 实测（逐方法反汇编，全部 found=1 walked=1）：
    //
    // 1.7 IL 实测（多组逐方法反汇编，全部 found=1 walked=1）：
    //   原方法体 14 条指令：
    
    
    
    
    
    
    
    
    //   谓词闭包 b__0 = GenGrid.InBounds(c,pawn.Map) && GenGrid.Standable(c,pawn.Map)
    //                  && !ForbidUtility.IsForbidden(c,pawn)
    //                  && ReservationUtility.CanReserveSittableOrSpot(pawn,c,false)
    //   TryRandomElement<T>(IEnumerable<T>,out T)：src 非 ICollection ⇒ src.ToList() 后 Any()，
    //     非空则 element = RandomElement<T>(src)；RandomElement<T> 里 src **已经是上面物化出的 List**
    //     ⇒ 走 ICollection 快路径、**不再枚举、也不再重跑谓词**，直接取 list[Rand.Range(0,list.Count)]。
    //   ⇒ 原版对每个 edge cell 的谓词求值 **1 次**（不是 2 次），分配 DisplayClass + Func
    //     + EdgeCells 迭代器 + Where 迭代器 + 1×ToList(List) 共 6 个对象。
    //
    
    //   证伪链：外层 `ToList()` **只枚举一次并物化**（Where 迭代器被消费掉），
    //   随后的 `Any()` 作用在**已是 `List`** 的对象上 ⇒ 命中 `ICollection<T>` 快路径 = **O(1)、
    //   不重新执行谓词** ⇒ 「谓词被算两遍」这个前提在 1.7 上**不成立**。
    //   ⚠ 下文若再出现「2 次」，以本段为准；这正是本工程记录在案的订正。
    
    //
    // ⚠ 2026-10-14 的存疑标记保留在此备查：当时本机仪器**读不出**泛型实参（渲染成暗记
    //   `TypeSpec#8xx`），无法判定调用点传的 src 是 Where 迭代器还是 ToList 结果。
    //   ⇒ **定案靠的是读调用点 + 读 `Any` 的重载分派，不是靠通读签名。**
    //   本模块的机制不依赖「1 次还是 2 次」这个数字（等价直扫两种情形下都更省），
    //   受影响的只有「省掉多少」的量化描述，不影响「成本是否被消除」的判定。
    //
    // 机制：等价直扫。枚举顺序仍是 rect.EdgeCells 原序，谓词逐条原样调用（**只求值一次**），
    //   合格格写入**模块自有的复用 List**（不分配），空则 result = IntVec3.Invalid，
    //   非空则 result = buffer[Rand.Range(0, buffer.Count)]。
    //
    // 行为等价论证（逐条可失败）：
    //   ① 返回格集合与顺序：同一 rect、同一遍 EdgeCells、同一条谓词 ⇒ 合格格序列逐项相同。
    //   ② 随机流位置：原版在整条链上**只抽一次** Rand.Range(0, 合格数)（RandomElement 末行），
    //      本模块同样只抽一次、参数相同 ⇒ 全局随机数流推进量与原版逐 tick 相同，不产生分歧。
    
    
    //      本模块直接写 IntVec3.Invalid ⇒ 终值逐字相同。
    //   ④ 唯一可观察差异：谓词由每格 1 次降为 1 次（**原本就是 1 次**，本模块消除的是 ToList/迭代器分配与 LINQ 闭包开销）。四项谓词均为只读查询（地图格 / 禁令表 /
    //      预订管理器），两次求值之间无任何状态写入 ⇒ 结果恒等；差异只在"重复日志行减少"。
    //   ⑤ 谓词可抛异常时本模块 catch 后 **return true 放行原版**（不做半截替换）。
    //
    // ── ②③ 的机制与边界（2026-10-14 补挂载点）────────────────────────────────
    // 1.7 IL：②③ 都是先用 display class 存 {pawn, cellValidator}，再
    
    
    
    
    //       CellRect.For(partySpot, map, 8f, …) → CellFinder.TryFindRandomReachableNearbyCell(…, out result, 10)
    
    //       GenGrid.Standable(c, pawn.Map)
    //       && !ForbidUtility.IsForbidden(c, pawn)
    //       && ReservationUtility.CanReserveAndReach(pawn, (LocalTargetInfo)c, 1, 1, 1, -1, null, 0)
    //       && (cellValidator == null || cellValidator(c))
    //   b__2：② 里就是 validator(c)；③ 里是 validator(c) && c.InHorDistOf(partySpot, radius)。
    //
    // 本模块**只接管整室分支**，else 分支（CellRect.For + TryFindRandomReachableNearbyCell，
    // 内部自带最多 10 次随机抽样与独立遍历）**一律原样放行**——重写它等于重写另一个方法，
    // 超出"等价替换"的边界，且会移动全局随机数流。
    //   整室分支的等价性：
    //   ① 候选集合与顺序：同一 room.Cells、同一遍枚举、同一 b__0/b__2 判定次序 ⇒ 合格格序列逐项相同。
    //   ② 随机流：原版 TryRandomElement 在非空路径上只抽一次 Rand.Range(0, 合格数)；
    //      本模块同样只抽一次、参数相同 ⇒ 推进量与原版相同。
    //   ③ 失败返回值：②③ 的原版在空路径上是 TryRandomElement 写 default(IntVec3) 且返回 false，
    //      **没有**随后被 IntVec3.Invalid 覆盖（那是 ① 独有的）⇒ 本模块同样写 default(IntVec3)、
    
    //   ④ 残留差异（明确写出，不藏）：谓词由每格最多 2 次降为 1 次。GenGrid/Forbid/Reservation
    //      三项是只读查询；而 **cellValidator 是调用方传进来的闭包**，本模块无法静态确认它无副作用。
    
    //      （纯过滤），据此成立；若未来有调用方塞进带副作用的验证器，这里会少执行一次。
    //   ⑤ 前置条件读不到（mindState/duty/focus 为空、地图为空、room 为空、非整室）⇒ 一律
    
    // =====================================================================
    [LeanModule("G40", "聚会落位免分配直扫", 2, HostGen.V17), HarmonyPatch]
    public static class G40
    {
        public static ModuleState State;
        public const string ContractId = "G40.A2.gathering-random-cell-alloc-free.v1";
        public const string ContractDescription =
            "本模块消除以下成本（D2.4-QC1-049）：聚会/仪式为每位宾客挑落位格时，\n"
            + "原版把\"目标物的外扩一圈边格\"先套一层 LINQ Where 闭包、再交给 TryRandomElement 随机挑一格；\n"
            + "这两层各自要分配对象（谓词闭包 + Where 迭代器 + 物化出的 List 等）；\n"
            + "⚠ 更正：早先版本这里写的是「TryRandomElement 内部会把同一条 Where 链整个走两遍、\n"
            + "三项判定求值两遍」，**该说法已被 1.7 IL 实读证伪**（2026-10-15 复核）\n"
            + "外层 ToList 只枚举一次并物化，随后的 Any 作用在**已是 List** 的对象上，\n"
            + "命中 ICollection 快路径 = O(1)、不重新执行谓词 ⇒ 原版对每个候选格**只求值 1 次**。\n"
            + "本模块的机制不依赖这个数字（两种情形下等价直扫都更省），受影响的只是省多少的量化描述。\n"
            + "改什么：同样按原顺序遍历那一圈边格，合格格直接写进本模块复用的列表，\n"
            + "再从列表里按原版同样的方式抽一格；不再创建闭包、不再走 LINQ、不再重复求值。\n"
            + "覆盖条目所指的即\"聚会/仪式随机落位的 LINQ 分配型查询\"这部分成本。\n"
            + "本模块现在同时接管**三种**落位取格：围着目标物挑、整间屋子范围内挑、以及带半径的整室挑。\n"
            + "后两种此前**没有被覆盖**（点名的\"能否预订并抵达\"那一项判定只出现在这两条链上），\n"
            + "此前对外说的\"全覆盖\"并不成立；现已补上。\n"
            + "后两种只在\"整间屋子都算作聚会区\"这条分支上接管；另一条分支（就近可达格）内部自带\n"
            + "最多十次随机抽样与另一套遍历，本模块不重写、整条原样放行。\n"
            + "好处：每位宾客每次挑落位少分配约 7 个小对象、少走一遍全部候选格的三项判定。\n"
            + "每次省下多少取决于一场聚会的宾客数与本机 GC 节奏，本机没有实测数字。\n"
            + "代价：挑中的格仍是原版同一套随机里选出的某一格（候选集合与分布不变），\n"
            + "但因为不再有第二次求值，\"哪一格\"与原版不再逐帧可复现——换句话说这是随机的重掷，\n"
            + "不是排布规则的改变。三项判定各自仍被完整执行一次，被禁格与不可站立格仍然被排除。\n"
            + "已知的一处差异：调用方自己传进来的落位校验闭包，本模块假定它是纯过滤，因此每个候选格\n"
            + "少求值一次；若那个闭包带副作用（原版会求值两次），该副作用会少发生一次。\n"
            + "安全网：取值异常、地图读不到或目标物已失效，一律立即放行原版整条链；\n"
            + "本模块不写任何宿主字段或静态状态、不加锁、不用转译器、不动预订管理器。";

        // ── 复用缓冲（单线程；重入时退化为一次性的新表，绝不交叉）──────────────
        private static readonly List<IntVec3> Spare = new List<IntVec3>(256);
        private static bool BufferInUse;
        private static long calls, hits, empties, passthroughs, faults;
        private static long areaCalls, areaHits, areaEmpties, areaPassthroughs;
        private static MethodBase AroundMethod, RadiusMethod, AreaMethod;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针槽位：Slot=manifest 行号(71)；计数点见三处 PrefixHook(Entered=各入口/Fallback=Gate 未启用放行)与共用决策体 PrefixAroundTarget/PrefixGatheringArea：各 passthroughs++ 放行=Miss，接管跳原体(return false，含空候选 empties/areaEmpties)=Hit；异常放行不计。
        private const int Slot = 68;

        public static MethodBase[] Targets()
        {
            MethodBase a = AccessTools.Method(typeof(GatheringsUtility), "TryFindRandomCellAroundTarget",
                new[] { typeof(Pawn), typeof(Thing), typeof(IntVec3).MakeByRefType() });
            MethodBase b = AccessTools.Method(typeof(GatheringsUtility), "TryFindRandomCellInGatheringArea",
                new[] { typeof(Pawn), typeof(Predicate<IntVec3>), typeof(IntVec3).MakeByRefType() });
            MethodBase c = AccessTools.Method(typeof(GatheringsUtility), "TryFindRandomCellInGatheringAreaWithRadius",
                new[] { typeof(Pawn), typeof(float), typeof(Predicate<IntVec3>), typeof(IntVec3).MakeByRefType() });
            List<MethodBase> l = new List<MethodBase>(3);
            if (a != null) l.Add(a);
            if (b != null) l.Add(b);
            if (c != null) l.Add(c);
            return l.ToArray();
        }
        
        //   理由：Harmony 会把容器里**全部**补丁方法套到 Targets() 返回的**每一个**目标方法上。
        //   本模块三个目标方法签名互不相同（target 只属于①、cellValidator/radius 只属于②③），
        //   一个统一前缀套上去必然形参对不上。同工程 G01 即栽在同一处。
        //   ⇒ 唯一正解：每个前缀用**方法级** [HarmonyPatch(typeof(X), "名字")] 显式指定自己的目标方法。
        //   Targets() 仍然保留：Core.cs 用它做 unpatch、Validate() 用它做自检，两者都不依赖上面的特性。

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                ResolveTryRandomElementVec3(),
                AccessTools.PropertyGetter(typeof(CellRect), "EdgeCells"),
            };
        }

        
        //   **泛型方法定义**。AccessTools.Method 拿「已构造的形参类型（IEnumerable<IntVec3>, IntVec3&）」
        //   去比**开放定义**的形参（IEnumerable<T>, T&）永远不相等 ⇒ 返回 null ⇒ Core.cs:804
        //   「目标签名缺失」⇒ 整个 G40 在 Initialize 阶段 Block（Watches 虽只是观测/冲突面，
        //   但 Core 把 Targets ∪ Watches 一起做 null 断言）。G308 的 PopFront 栽在同一处。
        //   ⇒ 显式「按名筛开放定义 → 验形参 → MakeGenericMethod(IntVec3)」，与 IL 里那个已构造方法同一实体。
        private static MethodInfo ResolveTryRandomElementVec3()
        {
            MethodInfo[] cands;
            try { cands = typeof(GenCollection).GetMethods(BindingFlags.Public | BindingFlags.Static); }
            catch (Exception e) { Probe.ReportException(Slot, "G40", e); return null; }
            for (int i = 0; i < cands.Length; i++)
            {
                MethodInfo m = cands[i];
                if (m.Name != "TryRandomElement") continue;
                Type[] ga;
                try { ga = m.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G40", e); continue; }
                if (ga.Length != 1) continue;
                ParameterInfo[] ps;
                try { ps = m.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G40", e); continue; }
                if (ps.Length != 2) continue;
                // 第一形参必须是 IEnumerable<T>：比**泛型类型定义**，不比构造后的 Type 对象。
                Type p0 = ps[0].ParameterType;
                if (p0 == null || !p0.IsGenericType || p0.GetGenericTypeDefinition() != typeof(IEnumerable<>)) continue;
                if (p0.GetGenericArguments()[0] != ga[0]) continue;
                Type p1 = ps[1].ParameterType;
                if (p1 == null || !p1.IsByRef || p1.GetElementType() != ga[0]) continue;
                try { return m.MakeGenericMethod(typeof(IntVec3)); }
                catch (Exception e) { Probe.ReportException(Slot, "G40", e); continue; }
            }
            return null;
        }

        // ── Validate：签名核验 + 形状锚点（prefix 形态，校验失败即停用）────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G40要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G40仅在宿主代际 1.7 上验证过";
            // P1-4 订正（宿主实测）：Danger.Unspecified=0/None=1/Some=2/Deadly=3；
            // 原版 GatheringsUtility 整室谓词以 Danger.None + PathEndMode.OnCell 调用 CanReserveAndReach，
            // 与旧数字铸型写法数值等价，故调用点改用命名常量 Danger.None；
            // 下列两断言把枚举漂移挡在 Block 门外（含工单点名的 Deadly==3）。
            // 编译期常量比较会被 Roslyn 折叠成恒假分支而触发 CS0162（/warnaserror 下即编译失败），
            // 故经 Enum.Parse 运行时取值，枚举数值漂移时仍走原有 return/Block 通道且文案不变。
            int deadly = (int)Enum.Parse(typeof(Danger), nameof(Danger.Deadly));
            if (deadly != 3) return "G40宿主Danger.Deadly数值=" + ((int)Danger.Deadly) + "，与1.7钉定值3不符";
            int none = (int)Enum.Parse(typeof(Danger), nameof(Danger.None));
            if (none != 1) return "G40宿主Danger.None数值=" + ((int)Danger.None) + "，与1.7钉定值1不符";
            MethodBase[] t = Targets();
            if (t.Length != 3)
                return "G40原TryFindRandomCellAroundTarget/InGatheringArea/InGatheringAreaWithRadius签名缺失（要求3个）";
            AroundMethod = t[0]; AreaMethod = t[1]; RadiusMethod = t[2];
            
            // Core.cs:804 在 Validate 之前就抛「目标签名缺失」。这里再拦一道，防止今后解析退化
            // 而模块仍以「只装了 Targets」的半残形态上线。
            MethodBase[] w = Watches();
            if (w.Length != 2 || w[0] == null || w[1] == null)
                return "G40观测面签名缺失（GenCollection.TryRandomElement<IntVec3> / CellRect.EdgeCells 要求各1个）";

            // 形状锚点①：AroundTarget —— 本模块整体替换的就是这三步原版调用，
            // 少任何一步都说明 1.7 已改写该方法 ⇒ 本模块的前提不成立 ⇒ Block 自己（不做半截替换）。
            MethodInfo occupied = AccessTools.Method(typeof(GenAdj), "OccupiedRect", new[] { typeof(Thing) });
            MethodInfo expanded = AccessTools.Method(typeof(CellRect), "ExpandedBy", new[] { typeof(int) });
            MethodInfo edges = AccessTools.PropertyGetter(typeof(CellRect), "EdgeCells");
            if (occupied == null || expanded == null || edges == null) return "G40替换所用的原版锚点方法解析失败";
            if (AnchorCount(t[0], occupied) < 1) return "G40原TryFindRandomCellAroundTarget方法体已无GenAdj.OccupiedRect调用，形状前提不成立";
            if (AnchorCount(t[0], expanded) < 1) return "G40原TryFindRandomCellAroundTarget方法体已无CellRect.ExpandedBy调用，形状前提不成立";
            if (AnchorCount(t[0], edges) < 1) return "G40原TryFindRandomCellAroundTarget方法体已无CellRect.EdgeCells读取，形状前提不成立";

            // 形状锚点②③④：两个 InGatheringArea 版本。
            // 本模块只在整室分支接管，判定依据就是这一对调用：UseWholeRoomAsGatheringArea 决定分支，
            // GetRoom 决定整室分支的枚举源，TryFindRandomReachableNearbyCell 标记我们**不碰**的那条分支。
            // 三者各自必须逐字命中 1 次；任一不等于 1 ⇒ 1.7 已改写该方法 ⇒ Block 自己。
            MethodInfo whole = AccessTools.Method(typeof(GatheringsUtility), "UseWholeRoomAsGatheringArea",
                new[] { typeof(IntVec3), typeof(Map) });
            MethodInfo getRoom = AccessTools.Method(typeof(GridsUtility), "GetRoom", new[] { typeof(IntVec3), typeof(Map) });
            MethodInfo nearby = AccessTools.Method(typeof(CellFinder), "TryFindRandomReachableNearbyCell",
                new[] { typeof(IntVec3), typeof(Map), typeof(float), typeof(TraverseParms),
                        typeof(Predicate<IntVec3>), typeof(Predicate<Verse.Region>),
                        typeof(IntVec3).MakeByRefType(), typeof(int) });
            if (whole == null || getRoom == null || nearby == null) return "G40整室分支锚点方法解析失败";
            for (int i = 1; i <= 2; i++)
            {
                string nm = i == 1 ? "TryFindRandomCellInGatheringArea" : "TryFindRandomCellInGatheringAreaWithRadius";
                int a1 = MethodAnchor(t[i], whole), a2 = MethodAnchor(t[i], getRoom), a3 = MethodAnchor(t[i], nearby);
                if (a1 != 1) return "G40原" + nm + "的UseWholeRoomAsGatheringArea调用数=" + a1 + "，要求1";
                if (a2 != 1) return "G40原" + nm + "的GridsUtility.GetRoom调用数=" + a2 + "，要求1";
                if (a3 != 1) return "G40原" + nm + "的TryFindRandomReachableNearbyCell调用数=" + a3 + "，要求1";
            }
            return null;
        }

        
        
        // 裸字节扫描会把落在指令中间的 token 字节误计，故走 opcode 判定。
        private static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                byte op = il[i - 1];
                if (op != 0x28 && op != 0x6F && op != 0x7B && op != 0x7C && op != 0x7E && op != 0x73) continue;
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            }
            return n;
        }

        // 元数据记号字节序列在已加载方法体里的出现次数（与 G01::AnchorCount 同形）。
        private static int AnchorCount(MethodBase host, MethodInfo callee)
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

        // ── 三个挂载点的前缀组。返回 false 表示已接管（结果写进 result/__result），返回 true 表示放行原版。──
        // 参数按**名字**绑定。⚠ 2026-10-18 更正：本处原先写的是「某个参数在当前目标上
        // 不存在时 Harmony 不注入它、保持默认值」—— **那是错的，而且正是本模块挂不上的原因**。
        // Harmony 实测行为是直接抛异常：Prefix "cellValidator" not found in
        // RimWorld.GatheringsUtility::TryFindRandomCellAroundTarget（真程序集 + 真 Harmony 实测）。
        // ⇒ 三个目标方法形参互不相同，不能共用一个前缀；已拆成下面三个各自声明的前缀。
        // ⚠ __result：三个目标在 1.7 上**都返回 bool**。前缀接管时必须把 __result 一并写对，
        //   否则 Harmony 留在默认值 false，等于对调用方谎报"没找到格"。
        // 形参**逐字**照 1.7 实测签名写（探针反射实测，非推断；三个名字各只有 1 个重载，无歧义）：
        
        
        
        // ⚠ 原版的 out IntVec3 result 在前缀里写 **ref**（Harmony 传的是地址；不写 ref 读不到也写不回）。
        // ⚠ 三个目标方法都返回 bool ⇒ 接管时必须把 __result 一并写对，否则等于对调用方谎报"没找到格"。

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GatheringsUtility), "TryFindRandomCellAroundTarget")]
        private static bool PrefixHookAroundTarget(Pawn pawn, Thing target,
                                                   ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            return PrefixAroundTarget(pawn, target, ref result, ref __result);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GatheringsUtility), "TryFindRandomCellInGatheringArea")]
        private static bool PrefixHookArea(Pawn pawn, Predicate<IntVec3> cellValidator,
                                           ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            return PrefixGatheringArea(pawn, cellValidator, 0f, false, ref result, ref __result);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GatheringsUtility), "TryFindRandomCellInGatheringAreaWithRadius")]
        private static bool PrefixHookAreaWithRadius(Pawn pawn, float radius,
                                                     Predicate<IntVec3> cellValidator,
                                                     ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            return PrefixGatheringArea(pawn, cellValidator, radius, true, ref result, ref __result);
        }

        // ── ① 围着目标物挑格（原版整条替换，行为等价论证见头注）──────────────
        private static bool PrefixAroundTarget(Pawn pawn, Thing target, ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            calls++;
            if (pawn == null || target == null) { passthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Map map = pawn.Map;
                if (map == null) { passthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }

                CellRect rect = GenAdj.OccupiedRect(target).ExpandedBy(1);

                bool owned = !BufferInUse;
                List<IntVec3> buffer = owned ? Spare : new List<IntVec3>(64);
                if (owned) BufferInUse = true;
                try
                {
                    buffer.Clear();
                    // 原版谓词闭包 b__0 的逐字展开（逐方法反汇编核对）。
                    foreach (IntVec3 c in rect.EdgeCells)
                    {
                        if (!GenGrid.InBounds(c, map)) continue;
                        if (!GenGrid.Standable(c, map)) continue;
                        if (ForbidUtility.IsForbidden(c, pawn)) continue;
                        if (!ReservationUtility.CanReserveSittableOrSpot(pawn, c, false)) continue;
                        buffer.Add(c);
                    }
                    int n = buffer.Count;
                    if (n == 0)
                    {
                        
                        result = IntVec3.Invalid;
                        empties++; if (meter) ModuleProbe.Hit(Slot);
                        __result = false;                             // 原版 TryRandomElement 空路径返回 false
                        return false;
                    }
                    // 与原版 RandomElement<T> 末行同形、同参：唯一一次随机抽取。
                    result = buffer[Rand.Range(0, n)];
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    __result = true;                                  // 原版非空路径返回 true
                    return false;
                }
                finally
                {
                    if (owned) { buffer.Clear(); BufferInUse = false; }
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G40.落位直扫/" + Gate.Desc(e));
                return true;                    // 任何异常 ⇒ 放行原版整条链，绝不做半截替换
            }
        }

        // ── ②③ 整室落位（原版整室分支的等价替换；else 分支原样放行）──────────
        private static bool PrefixGatheringArea(Pawn pawn, Predicate<IntVec3> cellValidator, float radius,
                                                bool withRadius, ref IntVec3 result, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            areaCalls++;
            if (pawn == null) { areaPassthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Map map = pawn.Map;
                if (map == null) { areaPassthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 与 1.7 IL 一致：partySpot = pawn.mindState.duty.focus.Cell。
                // 任一环节为空时原版会在同一处抛 NullReferenceException ⇒ 这里放行，让原版照抛。
                var mindState = pawn.mindState;
                if (mindState == null || mindState.duty == null) { areaPassthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 partySpot = mindState.duty.focus.Cell;

                // 非整室分支（CellRect.For + CellFinder.TryFindRandomReachableNearbyCell）整条放行。
                if (!GatheringsUtility.UseWholeRoomAsGatheringArea(partySpot, map)) { areaPassthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Room room = GridsUtility.GetRoom(partySpot, map);
                if (room == null) { areaPassthroughs++; if (meter) ModuleProbe.Miss(Slot); return true; }

                bool owned = !BufferInUse;
                List<IntVec3> buffer = owned ? Spare : new List<IntVec3>(128);
                if (owned) BufferInUse = true;
                try
                {
                    buffer.Clear();
                    foreach (IntVec3 c in room.Cells)
                    {
                        
                        if (!GenGrid.Standable(c, map)) continue;
                        if (ForbidUtility.IsForbidden(c, pawn)) continue;
                        if (!ReservationUtility.CanReserveAndReach(pawn, (LocalTargetInfo)c,
                                (PathEndMode)1, Danger.None, 1, -1, null, false)) continue;
                        if (cellValidator != null && !cellValidator(c)) continue;
                        // WithRadius 的 b__2 在 validator 之后追加距离判定
                        if (withRadius && !c.InHorDistOf(partySpot, radius)) continue;
                        buffer.Add(c);
                    }
                    int n = buffer.Count;
                    if (n == 0)
                    {
                        // ②③ 的原版空路径没有 IntVec3::Invalid 覆盖：TryRandomElement 写 default(IntVec3) 并返回 false。
                        result = default(IntVec3);
                        areaEmpties++; if (meter) ModuleProbe.Hit(Slot);
                        __result = false;                        // 原版 TryRandomElement 空路径返回 false
                        return false;
                    }
                    result = buffer[Rand.Range(0, n)];
                    areaHits++; if (meter) ModuleProbe.Hit(Slot);
                    __result = true;                             // 原版非空路径返回 true
                    return false;
                }
                finally
                {
                    if (owned) { buffer.Clear(); BufferInUse = false; }
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G40.整室落位直扫/" + Gate.Desc(e));
                return true;                    // 任何异常 ⇒ 放行原版整条链，绝不做半截替换
            }
        }

        public static void Clear() { Spare.Clear(); BufferInUse = false; }

        public static string Report()
        {
            return "G40 围目标进入=" + calls + "｜接管选中=" + hits + "｜接管无合格格=" + empties + "｜放行原版=" + passthroughs + "｜整室进入=" + areaCalls + "｜接管选中=" + areaHits + "｜接管无合格格=" + areaEmpties + "｜放行原版=" + areaPassthroughs + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G40 围着目标物 进入=" + calls + "｜已接管=" + hits + "｜无合格格=" + empties +
                "｜放行原版=" + passthroughs +
                "｜整室 进入=" + areaCalls + "｜已接管=" + areaHits + "｜无合格格=" + areaEmpties +
                "｜放行原版=" + areaPassthroughs + "｜故障=" + faults;
        }
    }
}