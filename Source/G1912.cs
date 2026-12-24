using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // =====================================================================
    // G1912 — 仪式 LordToil_Ritual.UpdateAllDuties 每次重建都对
    //        `lord.ownedPawns` 做**两次** Enumerable.ToList（全表分配 + 全表拷贝）。
    //        本模块把这两处换成「清空后复用同一张池表」，
    //        **内容与顺序逐位不变**，只是不再每次新建 List。
    //        模块号段 G1911-G1914 · 本文件是其中一员的 IL 取证说明
    //
    // 对应优化条目（**仅此一条**）：
    
    //   标题：「LordToil_Ritual.UpdateAllDuties 全量重建：重复 ToList 分配、
    //         嵌套 pawnsDeathIgnored/reservedThings List.Contains、逐人 CheckForJobOverride 强制重规划」
    //
    // ⚠⚠ 本模块的终态说明 = **部分覆盖（不记已修复）**，不是「已修复」。
    //    条目描述列出三笔成本，本模块只消掉第一笔：
    //      (a) 重复 ToList 分配                    → **已消除**（本模块）
    //      (b) 嵌套 pawnsDeathIgnored/reservedThings List.Contains → **未消除**
    //      (c) 逐人 CheckForJobOverride 强制重规划  → **未消除，且不可消除（见下）**
    //    部分覆盖规则：只消除一部分条目所列成本 ⇒ 条目不记「已修复」，按部分覆盖处理。
    //
    // ── 宿主与工具（本次实测，非抄文档）──────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3
    //     = Core.cs 的 GameHash17c（**当场 Get-FileHash 实算比对通过**）
    //   Harmony 0Harmony.dll 2,532,864 B
    //     sha256 c8ef7856b2be3cf24b345c9b5c2f197f68fcf92649635064fce7b3ccc8f77cb0
    
    //     阳性对照 Alert_SlaveRebellionLikely::GetMostRebelliousPawn = 81 B / 25 指令
    
    
    
    
    //
    // ── 1.7 IL 实证（逐条可核）────────────────────────────────────────────
    //   RimWorld.LordToil_Ritual::UpdateAllDuties()
    
    //
    //     第一处：
    
    
    
    
    
    
    
    //
    //     第二处（第一个循环**之后**、SortByDuty 之前）：
    
    
    
    
    
    
    
    //
    //     ⇒ 条目所述「重复 ToList 分配」在 1.7 实读成立：**同一次调用里 2 次全表分配 + 2 次全表拷贝**，
    //       两次的数据源是**同一个字段** `Lord.ownedPawns`。
    //
    //   tmpPawns 的全部读写点（跨两个真程序集全量检索）：
    
    
    
    //     ⇒ `tmpPawns` 是**方法内工作缓冲**，没有任何调用方跨调用持有它的引用
    //       ⇒ 换成复用同一实例不产生别名问题（等价性第 ③ 条）。
    //
    // ── ★ 等价性论证（逐条机械可核）────────────────────────────────────────
    //   ① **返回内容逐位相同**：`Enumerable.ToList(IEnumerable<T>)` 在源是
    //      `ICollection<T>`（List<Pawn> 是）时走快路径：新建 List 并 `CopyTo`，
    //      产出**同序同内容**的 List。本模块的 `PooledToList` 做
    
    //   ② **不吞异常**：`Clear()`/`Add` 与 `CopyTo` 一样，源含 null 元素也不抛
    //      （List<Pawn> 可含 null 元素）；源为 null 时原版 `Enumerable.ToList(null)`
    //      抛 ArgumentNullException，本模块在 null 时同样**直接抛 ArgumentNullException**
    //      （见 PooledToList 的显式判空），异常类型与时机一致。
    //   ③ **无别名外泄**：`tmpPawns` 没有任何跨调用持有者（上面的全量检索为证），
    //      两处赋值之间第一个 pawn 循环已经跑完 ⇒ 把第二处的 Clear+Add 作用在
    //      同一个池实例上，读到的仍是本次调用的正确内容。
    //   ④ **不引入随机数**：本模块只换分配来源，循环体内的排序/抽样代码一字未动
    //      ⇒ `SortByDuty` 的比较序列、后续任何随机消耗的次数与顺序都不变
    //      ⇒ **联机不会因此失同步**。
    //   ⑤ **控制流零变化**：transpiler 只把一条 5 字节 `call` 换成另一条 5 字节
    //      `call`，**不新增/删除任何指令、不新增任何分支目标**
    //      ⇒ 指令流长度、方法体结构、异常处理子句全部保持原样。
    //
    // ── 为什么本模块**只记部分覆盖**（不记已修复）────────────────────
    //   条目描述列出三笔，本模块只消掉 (a)：
    
    //     (b) 嵌套 `foreach (ritual.pawnsDeathIgnored)` + `reservedThings.Contains`
    
    
    
    //           第一遍外层就把全部 corpse 塞进去了，后面每遍都只是重复 Contains 命中），
    //           提到外层循环只跑一次即可把 O(N×D×R) 降成 O(D×R)，
    //           **但那需要在 try 区内插入带分支的一次性守卫**；
    //           本方法的 1 个异常处理子句与插入点的保护区域边界未在本次取证中钉死，
    //           而本工程 transpiler 在 coreclr JIT 下「没人验证过」
    
    //     (c) 逐人 `mindState.priorityWork.ClearPrioritizedWorkAndJobQueue`
    
    //         这正是「仪式成员强制换 job 并重走 think 树」的机制本身。
    //         省掉它 ⇒ 仪式成员保留旧 job、不去站位/围观 ⇒ **玩家可见的玩法差异**。
    //
    // ── 安全阀（fail-closed，完整写入本段）──────────────────────────────
    //   目标解析失败 / 声明类型不符 / 非实例 / 参数数 ≠ 0 / 返回类型 ≠ void /
    //   方法体长度漂移（非 1302 B）/ 指令数漂移（非 425）/ 异常处理子句数 ≠ 1 /
    //   体内 `Enumerable.ToList` 命中数 ≠ 2 / 两处锚点形状（前后各一条指令）不符 /
    //   `LordToil_Ritual::tmpPawns` 字段缺失或类型不符 / `Lord::ownedPawns` 字段缺失 /
    //   负对照命中数 ≠ 0 ⇒ Validate() 返回非 null ⇒ Gate Block，**永不安装**。
    //   运行期降级门：Transpiler 内任何异常 ⇒ **原样返回未改写的指令流**
    //   （fail-closed 返回未改写快照），绝不做「改一半」的改写；命中数不等于 2 ⇒ 同样原样放行。
    //
    // ── 生效性检查 ────────────────────────────────────────────────────────
    //   本机制**不含任何时间窗 / 节奏门 / 计数门**：`UpdateAllDuties` 每被调用一次
    //   就少一次全表分配，**对每一次调用都生效**
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
    //   本模块**不读也不改**任何节奏常量（205/300/500 tick 之类只作背景，不参与判定）。
    //
    // ── 设计优先序────────────────────────────────────────────
    //   ① postfix 观测：分配发生在原体内部 ⇒ postfix 只能事后计数，消不掉。
    //   ② 精确锚点：锚点精确到「ToList 调用点的前后各一条指令」，且要求**恰好 2 处**。
    //   ③ 兼容挂载点：该清单只含 LordManager::AddLord / RemoveLord
    //      ⇒ 与本模块目标不同，不碰清单中的任何一个挂载点。
    //   ④ transpiler：**本模块已到第三级仍做不到** —— prefix 若要接管就必须复现
    //      425 条指令（spectateRect / IntRange / Rot4 / SpectatorCellFinder 等），
    //      风险远大于「一条 5 字节 call 换成另一条 5 字节 call」。
    //      故此处 transpiler 是**风险最低**的形态，不是最激进的形态。
    //
    // ── 目标声明 ───────────────────────────────────────────────────────────
    //   本模块只碰 `RimWorld.LordToil_Ritual::UpdateAllDuties()` **一个方法**，
    //   且只改其中 2 条 `call Enumerable.ToList`。
    //   不碰 `LordToil_Ritual::SortByDuty`（虽然它读 tmpPawns，但本模块不改它）、
    //   不碰 `LordJob_Ritual::PawnPositionForStage`、不碰 `Lord::GotoToil`、
    //   不碰 `LordToil_Party::LordToilTick`（那是 G1911 的目标方法）。
    // =====================================================================
    [LeanModule("G1912", "仪式 UpdateAllDuties 的两次 Enumerable.ToList 全表分配改为复用池表", 2, HostGen.V17)]
    public static class G1912
    {
        public static ModuleState State;
        public const string ContractId = "G1912.D2.6.ritual-updateallduties-pooled-topawns.v1";

        public const string ContractDescription =
            "本模块优化仪式中的队伍名单重建：同一份名单不再重复新建，改为清空后复用。\n" +
            "**本条终态 = 部分覆盖（不记已修复）。**\n" +
            "\n" +
            "改什么：举行仪式时，只要有人换阶段、有人进场或有人离场，游戏就要给全队**重排一次位置**。\n" +
            "1.7 实读 `LordToil_Ritual.UpdateAllDuties` 发现：这一次重排里，游戏会把「队伍名单」\n" +
            "**从头到尾复制两遍**（`Enumerable.ToList`，每遍都新开一张名单并把所有成员抄过去），\n" +
            "而两遍的数据源是**同一份成员表**。本模块改成：名单只留一张，用之前先清空再重抄，\n" +
            "**不再每次新建这张名单**。\n" +
            "\n" +
            "消掉的（1.7 IL 实测，逐条可核）：每次重排少 2 次 `List<Pawn>` 分配 + 2 次全表拷贝\n" +
            "（原版 IL 与 IL 两处 `call System.Linq.Enumerable::ToList`）。\n" +
            "名单内容与顺序与原版**逐位相同**（原版的 ToList 在源是 List 时走的是快路径，\n" +
            "本来就是按同序全表拷贝）。\n" +
            "\n" +
            "为什么结果和原版一样（逐条可核）\n" +
            "  · `tmpPawns` 这张名单**只在本方法和 SortByDuty 里用**。1.7 全量检索两个真程序集，\n" +
            "    写入点只有 UpdateAllDuties 的两处 `stfld tmpPawns`，读取点全在本方法与 SortByDuty 内，\n" +
            "    **没有任何调用方跨调用持有它的引用** ⇒ 复用同一实例不产生别名问题。\n" +
            "  · 两次赋值之间，第一个 pawn 循环已经跑完 ⇒ 第二处「清空重抄」作用在同一张池表上，\n" +
            "    读到的仍是本次调用的正确内容。\n" +
            "  · 只把一条 5 字节 `call` 换成另一条 5 字节 `call`，**不增删任何指令、不新增任何分支**\n" +
            "    ⇒ 指令流结构、方法体长度、异常处理子句全部保持原样。\n" +
            "  · 随机流：循环体内的排序/抽样代码一字未动 ⇒ 随机消耗次数与顺序不变\n" +
            "    ⇒ **联机不会因此失同步**。\n" +
            "\n" +
            "为什么只记部分覆盖（标题列出三笔，这里只消掉一笔）\n" +
            "  · 「重复 ToList 分配」→ **已消除**（上面那段）。\n" +
            "  · 「嵌套 pawnsDeathIgnored/reservedThings List.Contains」→ **未消除**。\n" +
            "    1.7 实读它在 IL–IL，**嵌在第二个 pawn 循环体内**，\n" +
            "    所以整段是 O(pawns × deathIgnored × reservedThings)。已分析出它其实**幂等**\n" +
            "    `reservedThings` 在方法开头被 Clear 后只增不减，第一遍外层就把全部 corpse 塞进去了，\n" +
            "    后面每遍只是重复 Contains 命中。提到外层只跑一次可降成 O(deathIgnored × reservedThings) ——\n" +
            "    **但那需要在 try 区内插入带分支的一次性守卫**，本方法的异常处理子句边界本次没钉死，\n" +
            "    而本工程的 transpiler 在 coreclr JIT 下没人验证过 ⇒ **本模块不做这个改写**，\n" +
            "    只登记确切 IL 偏移留给后续取证。\n" +
            "  · 「逐人 CheckForJobOverride 强制重规划」→ **不可消除**。\n" +
            "    IL 的 `ClearPrioritizedWorkAndJobQueue` 与 IL 的 `CheckForJobOverride`\n" +
            "    就是「仪式成员立刻换 job 并重走 think 树」的机制本身。省掉它 ⇒ 成员保留旧 job、\n" +
            "    不去站位也不围观 ⇒ **玩家可见的玩法差异**。\n" +
            "\n" +
            "行为差异面（逐字写明，不写「改行为」三个字）\n" +
            "  · **玩家看到的**：谁站哪个位置、谁围观、谁被分配什么 duty —— 与原版**完全相同**，\n" +
            "    因为名单内容/顺序相同、其后的排序与抽样代码一字未动。\n" +
            "  · **存档字段**：本模块一个存档字段都不写。`tmpPawns` 是 `LordToil` 的私有工作缓冲，\n" +
            "    1.7 全量检索证明它不进任何 ExposeData。\n" +
            "  · **内存**：新增 1 个静态 `List<Pawn>` 池表，长度涨到最大仪式人数后不再增长；\n" +
            "    与仪式人数无固定倍数关系，不累积。\n" +
            "  · **异常时机**：源为 null 时本模块抛 `ArgumentNullException`，与原版\n" +
            "    `Enumerable.ToList(null)` 的异常类型一致；源含 null 元素时原版不抛、本模块也不抛。\n" +
            "  · **降级**：Transpiler 内任何异常、或锚点命中数不等于 2 ⇒ **原样返回未改写的指令流**，\n" +
            "    绝不会出现「只改了一处」的半改写状态。\n" +
            "\n" +
            "安全阀\n" +
            "  · Validate 十一道判据（目标解析 / 声明类型 / 实例无参 / 返回 void /\n" +
            "    方法体恰 1302 字节 / 恰 425 条指令 / 异常处理子句恰 1 个 /\n" +
            "    体内 Enumerable.ToList 命中数 = 2 / 两处锚点前后各一条指令形状对上 /\n" +
            "    `LordToil_Ritual::tmpPawns` 与 `Lord::ownedPawns` 字段存在、类型相符且非静态 /\n" +
            "    负对照 4 项精确 0 命中），任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 运行期：Transpiler 内异常或命中数 ≠ 2 ⇒ 原样放行原指令流（fail-closed）。\n" +
            "\n" +
            "生效性：本机制**不含任何时间窗 / 节奏门 / 计数门**，`UpdateAllDuties`\n" +
            "每被调用一次就少一次全表分配 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。\n" +
            "本模块不读也不改任何节奏常量。\n" +
            "\n" +
            "挂载点（一个，Targets 如实返回，供冲突检查按真实身份比对）\n" +
            "  1. RimWorld.LordToil_Ritual::UpdateAllDuties\n" +
            "     —— Transpiler：把 2 处 `call Enumerable.ToList` 换成\n" +
            "        `call G1912.PooledToList`；不改任何其他指令。\n" +
            "目标声明：只碰上述**一个方法**；不碰 `SortByDuty`、`PawnPositionForStage`、\n" +
            "  `Lord::GotoToil`、`LordToil_Party::LordToilTick`（G1911 的目标方法）。";

        // ── 1.7 实测指纹（变异对照只改这里；改坏任一 ⇒ Validate 由 PASS 转 blocked）──
        /// <summary>UpdateAllDuties() 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 1302;
        /// <summary>1.7 实测指令数。</summary>
        private const int ExpectInstrs = 425;
        
        private const int ExpectEhClauses = 1;
        /// <summary>1.7 实测：方法体内 Enumerable.ToList 的调用点数。</summary>
        private const int ExpectToListHits = 2;

        private static MethodBase cachedTarget;
        private static MethodInfo poolMethod;

        // ── 池表：每次重建复用，绝不每次新建 ──────────────────────────────────
        private static readonly List<Pawn> Pool = new List<Pawn>();

        private static long rewrites, passthru, faults;
        // ★ 探针说明：本模块只在安装期做 Transpiler 改写，PooledToList 是改写后调用点的替身、不是每次调用的钩子 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            Pool.Clear();
            cachedTarget = null; poolMethod = null;
            rewrites = 0; passthru = 0; faults = 0;
        }

        public static string Report()
        {
            return "G1912 纯转译(无每调用点)｜池化改写安装=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults + "｜池容量=" + Pool.Capacity;
        }

        public static string Diagnostics()
        {
            return "G1912 池化改写=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults +
                   "｜池容量=" + Pool.Capacity;
        }

        // ── 目标方法 ────────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                Type t = AccessTools.TypeByName("RimWorld.LordToil_Ritual");
                if (t == null) return null;
                MethodInfo m = AccessTools.Method(t, "UpdateAllDuties", Type.EmptyTypes);
                if (m != null && !m.IsStatic && m.ReturnType == typeof(void) &&
                    m.DeclaringType == t)
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1912 解析 UpdateAllDuties 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            return cachedTarget;
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (m.Length != 1) return;
            MethodInfo tr = AccessTools.Method(typeof(G1912), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            harmony.Patch(m[0], transpiler: new HarmonyMethod(tr));
        }

        /// <summary>
        /// 池化替身：语义与 <c>Enumerable.ToList(List&lt;Pawn&gt;)</c> 的快路径一致
        /// （同序同内容），只是不再每次新建 List。
        /// ⚠ 源为 null 时**显式**抛 ArgumentNullException，与原版 ToList(null) 的异常类型一致。
        /// </summary>
        public static List<Pawn> PooledToList(List<Pawn> src)
        {
            if (src == null) throw new ArgumentNullException("source");
            Pool.Clear();
            int n = src.Count;
            for (int i = 0; i < n; i++) Pool.Add(src[i]);
            return Pool;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate()：锚点 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1912要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1912宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1912原RimWorld.LordToil_Ritual.UpdateAllDuties未解析到";
            if (t.DeclaringType == null ||
                t.DeclaringType.FullName != "RimWorld.LordToil_Ritual")
                return "G1912锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G1912锚点：UpdateAllDuties 变成静态方法，1.7 实测为实例方法";
            if (t.GetParameters().Length != 0) return "G1912锚点：UpdateAllDuties 参数数漂移，1.7 实测为 0";

            MethodInfo m = t as MethodInfo;
            if (m == null) return "G1912锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(void))
                return "G1912锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 System.Void";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G1912锚点：UpdateAllDuties 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1912锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G1912锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            int ehc = 0;
            try { ehc = body.ExceptionHandlingClauses.Count; } catch { ehc = -1; }
            if (ehc != ExpectEhClauses)
                return "G1912锚点：异常处理子句数=" + ehc + "，1.7 实测 " + ExpectEhClauses;

            int nIns = S065IlScan.CountInstructions(m);
            if (nIns < 0) return "G1912锚点：方法体不可读（IL 解码失败）";
            if (nIns != ExpectInstrs)
                return "G1912锚点：指令数=" + nIns + "，1.7 实测 " + ExpectInstrs + "（★成本形态变了）";

            // ★ 本模块改写的正是这两处 —— 命中数必须**恰好 2**
            int nToList = S065IlScan.CountCall(m, "ToList", "System.Linq.Enumerable");
            if (nToList != ExpectToListHits)
                return "G1912锚点：体内 Enumerable.ToList 命中数=" + nToList + "，1.7 实测 " +
                       ExpectToListHits + "（★「重复 ToList」这个前提变了）";

            
            
            if (!AnchorsMatch(m, il)) return LastAnchorError;

            // 池化替身必须能解析到，且签名是 (List<Pawn>) -> List<Pawn>
            poolMethod = AccessTools.Method(typeof(G1912), "PooledToList", new Type[] { typeof(List<Pawn>) });
            if (poolMethod == null)
                return "G1912锚点：找不到 G1912.PooledToList(List<Pawn>)（★改写目标解析不到）";
            if (poolMethod.ReturnType != typeof(List<Pawn>))
                return "G1912锚点：PooledToList 返回类型=" + poolMethod.ReturnType.FullName + "，应为 List`1[Verse.Pawn]";

            // 数据源与写入目标字段必须真的在（且类型不变）
            FieldInfo tmp = AccessTools.Field(m.DeclaringType, "tmpPawns");
            if (tmp == null)
                return "G1912锚点：LordToil_Ritual.tmpPawns 字段缺失（★写入目标不存在）";
            if (tmp.IsStatic)
                return "G1912锚点：tmpPawns 变成静态字段，1.7 实测为实例字段";
            if (tmp.FieldType != typeof(List<Pawn>))
                return "G1912锚点：tmpPawns 类型=" + tmp.FieldType.FullName + "，1.7 实测 List`1[Verse.Pawn]";

            Type lordType = AccessTools.TypeByName("Verse.AI.Group.Lord");
            if (lordType == null) return "G1912锚点：无法解析 Verse.AI.Group.Lord";
            FieldInfo owned = AccessTools.Field(lordType, "ownedPawns");
            if (owned == null)
                return "G1912锚点：Lord.ownedPawns 字段缺失（★数据源不存在）";
            if (owned.IsStatic)
                return "G1912锚点：ownedPawns 变成静态字段，1.7 实测为实例字段";
            if (owned.FieldType != typeof(List<Pawn>))
                return "G1912锚点：ownedPawns 类型=" + owned.FieldType.FullName + "，1.7 实测 List`1[Verse.Pawn]";

            // 负对照：4 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）
            if (AccessTools.Field(m.DeclaringType, "tmpPawnsx") != null)
                return "G1912负对照失守：编造字段 tmpPawnsx 竟然存在（判据空转）";
            if (AccessTools.Field(lordType, "ownedPawnsx") != null)
                return "G1912负对照失守：编造字段 ownedPawnsx 竟然存在（判据空转）";
            if (AccessTools.Method(m.DeclaringType, "UpdateAllDutieX", Type.EmptyTypes) != null)
                return "G1912负对照失守：编造方法 UpdateAllDutieX 竟然解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.LordToil_Ritualx") != null)
                return "G1912负对照失守：编造类型 LordToil_Ritualx 竟然存在（判据空转）";

            return null;
        }

        private static string LastAnchorError;

        /// <summary>
        /// 校验两处 `call Enumerable.ToList` 的**前后指令形状**：
        
        /// </summary>
        private static bool AnchorsMatch(MethodInfo owner, byte[] il)
        {
            int hits = 0;
            string err = null;
            string errS = ReadAll(owner);
            if (errS == null)
            {
                LastAnchorError = "G1912锚点：读不到指令流";
                return false;
            }
            string[] lines = errS.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (ln.IndexOf("call System.Linq.Enumerable::ToList", StringComparison.Ordinal) < 0) continue;
                hits++;
                string prev = i > 0 ? lines[i - 1] : "";
                string next = i + 1 < lines.Length ? lines[i + 1] : "";
                if (prev.IndexOf("ldfld Verse.AI.Group.Lord::ownedPawns", StringComparison.Ordinal) < 0)
                {
                    err = "G1912锚点：第 " + hits + " 处 ToList 的**前一条**不是 ldfld Lord::ownedPawns，实际是：" +
                          prev.Trim();
                    break;
                }
                if (next.IndexOf("stfld RimWorld.LordToil_Ritual::tmpPawns", StringComparison.Ordinal) < 0)
                {
                    err = "G1912锚点：第 " + hits + " 处 ToList 的**后一条**不是 stfld tmpPawns，实际是：" +
                          next.Trim();
                    break;
                }
            }
            if (err != null) { LastAnchorError = err; return false; }
            if (hits != ExpectToListHits)
            {
                LastAnchorError = "G1912锚点：指令流里 ToList 调用点=" + hits + "，1.7 实测 " + ExpectToListHits;
                return false;
            }
            return true;
        }

        private static string ReadAll(MethodInfo owner)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            string e; int end;
            List<S065IlScan.Ins> ins = S065IlScan.Decode(owner, out e, out end);
            if (ins == null) return null;
            for (int k = 0; k < ins.Count; k++) sb.Append(ins[k].ToString()).Append('\n');
            return sb.ToString();
        }

        // ══════════════════════════════════════════════════════════════════════
        // Transpiler：只把 call Enumerable.ToList（恰 2 处）换成 call G1912.PooledToList。
        // 防半改写：原实现第二处命中即 break 并交回已含一处替换的
        //   半改写流。现两阶段执行——先 IL.Copy 未改快照 pristine，再在工作副本 body
        
        //   命中数不符 / 池方法未解析到 / 任何异常 ⇒ 返回 pristine 并 Gate.Block 留痕，
        //   绝不交回已动过的 body（与文件头「绝不做改一半的改写」宣称一致）。
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> pristine = IL.Copy(instructions);
            List<CodeInstruction> body = IL.Copy(pristine);
            if (State != null && State.Blocked) { passthru++; return pristine; }

            try
            {
                poolMethod = AccessTools.Method(typeof(G1912), "PooledToList", new Type[] { typeof(List<Pawn>) });
                if (poolMethod == null)
                {
                    passthru++;
                    if (State != null) Gate.Block(State, "G1912 Transpiler池方法未解析到，返回未改写流");
                    return pristine;
                }

                
                List<int> hitIdx = new List<int>();
                for (int i = 1; i + 1 < body.Count; i++)
                {
                    if (!CallsNamed(body[i], "System.Linq.Enumerable", "ToList")) continue;
                    // ⚠ 锚点必须**前后各再钉一条**，否则可能是另一个语义的 ToList。
                    if (!ReadsOwnedPawns(body[i - 1])) continue;
                    if (!StoresTmpPawns(body[i + 1])) continue;
                    hitIdx.Add(i);
                }

                if (hitIdx.Count != ExpectToListHits)
                {
                    passthru++;
                    if (State != null) Gate.Block(State, "G1912 Transpiler锚点命中数=" + hitIdx.Count + "，要求" + ExpectToListHits + "，返回未改写流防半改写");
                    return pristine;
                }

                // 阶段 B：计数确认后统一替换两处（改的是 IL.Copy 副本，Redirect 原地改副本、保留 labels/blocks）
                for (int k = 0; k < hitIdx.Count; k++)
                    IL.Redirect(body[hitIdx[k]], poolMethod);

                rewrites++;
                if (State != null) State.Misses++;
                return body;
            }
            catch (Exception ex)
            {
                faults++;
                passthru++;
                if (State != null) Gate.Block(State, "G1912 Transpiler异常/" + Gate.Desc(ex));
                return pristine;                              // fail-closed：返回未改写快照，绝不交回半改写 body
            }
        }

        private static bool CallsNamed(CodeInstruction ci, string typeFullName, string name)
        {
            if (ci == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            return mb.DeclaringType != null && mb.DeclaringType.FullName == typeFullName;
        }

        
        private static bool ReadsOwnedPawns(CodeInstruction ci)
        {
            if (ci == null) return false;
            if (ci.opcode != OpCodes.Ldfld && ci.opcode != OpCodes.Ldflda) return false;
            FieldInfo f = ci.operand as FieldInfo;
            if (f == null) return false;
            return f.Name == "ownedPawns" &&
                   f.DeclaringType != null &&
                   f.DeclaringType.FullName == "Verse.AI.Group.Lord";
        }

        
        private static bool StoresTmpPawns(CodeInstruction ci)
        {
            if (ci == null) return false;
            
            if (ci.opcode != OpCodes.Stfld) return false;
            FieldInfo f = ci.operand as FieldInfo;
            if (f == null) return false;
            return f.Name == "tmpPawns" &&
                   f.DeclaringType != null &&
                   f.DeclaringType.FullName == "RimWorld.LordToil_Ritual";
        }
    }
}
