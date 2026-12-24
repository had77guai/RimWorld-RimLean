using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // =====================================================================
    // G1907 — 攻城袭击全队 duty 重建：把「每个 pawn 一次 LINQ 迭代器 + 一次
    //        ToList 拷贝 + 一次多余的 Any() 全量枚举」收敛为「每次重建只
    //        建一次池化候选表」，随机序列与原版逐位一致。
    //        模块号段 G1907-G1910（维度 D2.6）
    //
    // 本模块只承载一条优化条目：
    
    //   优化对象：「LordToil_AssaultThings 以 LINQ Where 分配目标，每 300 tick 周期与
    //         每有成员到达即全队重算 duty」
    //
    // ⚠⚠ 本模块的结论标注 = **部分覆盖**，不是「已修复」。理由见下方
    //    「部分覆盖理由」一节：该条目点名的是**两个**成本，本模块只消除了其中一个。
    //
    // ── 宿主与工具（当场实算，非抄文档）──────────────────────────────────
    //   Assembly-CSharp.dll（1.7 宿主）
    //     sha256 eff7d97949f919fb2b151ebfb906e9be749b63410b7dbda78eeebb7972b245c3
    //     = Core.cs 的 GameHash17c（**当场 Get-FileHash 实算比对通过**）
    //   Harmony 0Harmony.dll 2,532,864 B
    //     sha256 c8ef7856b2be3cf24b345c9b5c2f197f68fcf92649635064fce7b3ccc8f77cb0
    //     = HarmonyHash17b
    
    
    //            Alert_SlaveRebellionLikely::GetMostRebelliousPawn，独立复核）
    
    
    
    
    //
    // ── 1.7 IL 实证：本模块消除的那四笔分配，逐条可核 ───────────────────────
    //   RimWorld.LordToil_AssaultThings::UpdateAllDuties()
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ **该条目的一处断言须订正**：
    //     原条目写「每次调用分配**迭代器与闭包**」。1.7 实读：**闭包不是每次分配**，
    
    
    //     本模块据此实现，不声称消除了「每次分配闭包」（那本来就不存在）。
    //
    //   ★★ 真正的四笔每-pawn 开销（IL 实读 TryRandomElement 的方法体得到，见下）：
    //     GenCollection.TryRandomElement<T>(IEnumerable<T> source, out T result)
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 原版每个「缺 duty / 目标已毁」的 pawn 付出：
    //         ① Where 迭代器 1 个分配 ② ToList 1 个 List 分配 + 全量拷贝
    //         ③ 多余的一次全量 Any() 枚举 ④ 每元素一次委托调用
    //
    // ── ★ 等价性论证（逐条机械可核，不是「应该没事」）──────────────────────
    //   本模块把 `things.Where(Spawned).TryRandomElement(out t)` 换成
    //   「一次池化建表 → 对**同序同内容**的 List<Thing> 调同一个 TryRandomElement」。
    
    
    //      ⇒ 元素序列、长度、顺序**逐位相同**。
    //   ② **同一个重载**：`TryRandomElement` 有三个重载
    //      (IEnumerable,Predicate,out) / (HashSet,out) / (IEnumerable,out)。
    //      原版传的是 `Where` 的返回值 ⇒ 绑定到 **(IEnumerable<T>, out T)**；
    //      本模块传 `List<Thing>` ⇒ 仍是 **(IEnumerable<T>, out T)**（List 是 IEnumerable）。
    //      **没有换重载**，因此吃的是同一份方法体。
    
    //      **汇合到同一句 `RandomElement`**。慢路径多做的只是 ToList 拷贝 + Any()，
    //      都不触碰随机数序列。⇒ 传入同序同内容的 List 后，
    //      `RandomElement` 看到的序列与原版完全一致 ⇒ **抽到的元素与原版逐位相同**，
    //      随机数消耗次数与顺序也相同 ⇒ **RimWorld 联机不会因本模块而失同步**。
    //   ④ **控制流逐条对齐**（这是最容易写错的一处）：
    
    //      「抽不到目标」会**终止整个 UpdateAllDuties**，后面的 pawn 一律不再处理。
    //      本模块因此写成 `if (!found) return false;`（跳过原实现 = 立即结束），
    
    //   ⑤ **空表语义**：`things` 全灭时原版 `Where(...)` 返回空序列，
    //      `TryRandomElement` 在慢路径里 `ToList()` 得空表、`Any()` 假 ⇒ 返 false ⇒ 退出。
    //      本模块 `candidates.Count == 0` ⇒ 同样立即结束。逐位一致。
    //   ⑥ **建表时机（异常行为一致）**：原版是在**第一个需要新目标的 pawn 处**
    //      才惰性地构造 Where 并首次触发谓词；本模块也在同一处才惰性建表。
    //      ⇒ 若 `things` 里混入 null（`t.Spawned` 会 NullReferenceException），
    //      两版在**同一个 pawn** 上抛同一个 NRE，而不是本模块提前抛。
    //      已声明的残余假设：`things` 在本方法内不会被改写
    //      （循环体只写 `p.mindState.duty`；1.7 实读原版亦只读 `this.things`）。
    //
    // ── 为什么本模块只记**部分覆盖**而不是「已修复」（部分覆盖禁令）──
    //   该条目点名**两个**成本，本模块只消除其中一个：
    //     (a)「以 LINQ Where 分配目标」        → **已消除**（上面 ①②③④ 四笔）
    //     (b)「每 300 tick 周期与每有成员到达即全队重算 duty」→ **未动**
    //   (b) 要消除就得改两处节奏，二者都会改变 lord 的决策时序（玩家可见）：
    //     · `LordToil_AssaultThings::Notify_ReachedDutyLocation(Pawn)`
    
    //       —— 每个到达的 raider 触发一次**全队**重建。合并/节流它 = 某些 pawn 更晚拿到
    //         攻击目标 ⇒ **谁先打谁**会变 ⇒ 这是玩法差异，不是性能差异。
    //     · `lord.ticksInToil % 300` 的周期脉冲 —— 改周期同样改变目标分配的时机。
    //   覆盖判定规则：机制只消除一部分所列成本 ⇒ 不记「已修复」，只记「部分覆盖」，机制可先建出来。
    
    //
    // ── R3 安全阀（fail-closed，完整写入本段）──────────────────────────────
    //   目标解析失败 / 声明类型不符 / 非实例 / 参数数 ≠ 0 / 返回类型 ≠ void /
    
    //   或被调方法名漂移 / `Enclosing.Where` 命中数 ≠ 1 / `ToList` 命中数 ≠ 1 /
    //   `PawnDuty..ctor` 命中数 ≠ 1 / 负对照（编造成员）命中数 ≠ 0 /
    //   `LordToil.lord` 或 `LordToil_AssaultThings.things` 字段缺失
    //   ⇒ Validate() 返回非 null ⇒ Gate Block，**永不安装**。
    //   运行期：首次抽样前异常 ⇒ `return true` 放行原实现；首次抽样后异常 ⇒ 向外传播（已写 duty 不回滚、已耗随机数不重抽，与原版单独运行轨迹一致。D0 类别6 修复）。
    //
    // ── R4 生效性闸 ────────────────────────────────────────────────────────
    //   本机制**不含任何时间窗 / 节奏门 / 计数门**：它对 `UpdateAllDuties` 的
    //   **每一次**调用都生效，与 300 tick 脉冲、到达事件节奏完全解耦。
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的历史失败形态。
    //   本模块**不读也不改**任何节奏常量；30/300 之类数字只在本文件里作为
    //   「未消除项 (b)」的背景被记录，不参与任何判定。
    //
    // ── 设计优先序────────────────────────────────────────────
    //   ① postfix 观测：够不着体内那三笔分配 ⇒ 不可。
    //   ② 精确锚点：只挂 `LordToil_AssaultThings::UpdateAllDuties()` 一个方法。
    //   ③ 兼容挂载面：已核既有兼容清单
    //      只含 `LordManager::AddLord` / `LordManager::RemoveLord`，
    //      **与本模块目标不同** ⇒ 不碰其中任何一个。
    //   ④ transpiler：不需要。三级优先序已足够，用 prefix 跳过原体即可。
    //
    // ── 挂载冲突声明（开工前手工核对了两张表）──────────────────────────────
    //   本模块只碰 `RimWorld.LordToil_AssaultThings::UpdateAllDuties()` **一个方法**。
    
    //     `UpdateAllDuties` / `LordToil_AssaultThings` ⇒ **零命中**，无既有活模块认领。
    //   · 既有兼容补丁清单 ⇒ 零命中。
    //   ⚠ 相邻号段的其它模块键集与本模块互不相交，不涉及。
    // =====================================================================
    [LeanModule("G1907", "攻城袭击全队 duty 重建的 LINQ 迭代器与 ToList 拷贝收敛为每轮一次池化候选表", 2, HostGen.V17)]
    public static class G1907
    {
        public static ModuleState State;
        public const string ContractId = "G1907.D2.6.assaultthings-pooled-candidates.v1";

        public const string ContractDescription =
            "本模块处理一条性能问题：攻城袭击时全队 duty 的重复分配与重复枚举。\n" +
            "**本模块只覆盖该问题的部分成本（部分覆盖），并非全部消除。**\n" +
            "\n" +
            "改什么：玩家派兵攻城时，袭击队里每个兵走到目标就得让**全队**重新分配一次「打哪个东西」。\n" +
            "原版每次重算时，对每一个还没活着的兵，都要现搭一条筛选流水线、再把整张表**复制一份**、\n" +
            "再**多走一遍**确认非空，最后才随机抽一个目标 —— 一场几十人的攻城里这些分配和重复遍历\n" +
            "会持续产生垃圾。本模块把它改成：每次全队重算**只把「已生成的攻城目标」列一张表**（表本身\n" +
            "复用、不再新建），之后每个兵都从这同一张表里抽。\n" +
            "\n" +
            "消掉的（1.7 IL 实测，逐条可核）：每个兵一次的筛选迭代器对象、每个兵一次的整表复制、\n" +
            "每个兵一次多余的整表遍历、以及逐元素的委托调用。\n" +
            "\n" +
            "随机结果是否和原版一样：**一样**。原版抽签走的是\n" +
            "`Verse.GenCollection.TryRandomElement(IEnumerable<Thing>, out Thing)`，实测它的方法体\n" +
            "（codeSize=79 / 33 指令）在「慢路径」（原版：先把筛选结果 ToList 复制一份、再 Any 判空）\n" +
            "与「快路径」（传入已是 ICollection）两条分支上**汇合到同一句 RandomElement**。\n" +
            "本模块传入的候选表与原版筛选结果**同序同内容**，所以进 RandomElement 的序列一模一样，\n" +
            "抽到的目标同一个、消耗的随机数同一次同顺序 ⇒ **联机不会因此失同步**。\n" +
            "\n" +
            "为什么只算部分优化（点名两个成本，这里只消掉一个）\n" +
            "  · 「以 LINQ Where 分配目标」        → **已消除**（上面那段）。\n" +
            "  · 「每 300 tick 周期与每有成员到达即全队重算 duty」→ **没有动**。\n" +
            "    1.7 实读 `Notify_ReachedDutyLocation(Pawn)` 只有 3 条指令（整体就是调一次\n" +
            "    `UpdateAllDuties`）：每个走到目标的兵都触发一次全队重算。\n" +
            "    要消掉这一半，就得合并/延后这些触发，那样**谁先打哪个目标会变** ——\n" +
            "    那是玩法差异而不是性能差异，所以本模块不做，也不为此记任何收益。\n" +
            "\n" +
            "顺带订正一处旧断言（随本模块一并说明）\n" +
            "  写「每次调用分配**迭代器与闭包**」。1.7 实读**闭包不是每次分配**\n" +
            "  筛选谓词 `Func<Thing,bool>` 缓存在静态字段 `<>9__8_0`（IL/IL 的\n" +
            "  dup-brsingle-stsfld 惯用法），全进程只 newobj 一次。\n" +
            "  **每次真正分配的是筛选迭代器对象**；另在 `TryRandomElement` 慢路径里\n" +
            "  还有一次 `ToList` 整表复制（IL）与一次多余的 `Any`（IL）。\n" +
            "  ⇒ 本模块消掉的是这三笔，**不**声称消掉了「每次分配闭包」（那本来就不存在）。\n" +
            "\n" +
            "行为差异面（逐项写明）\n" +
            "  · **谁打哪个目标**：在同一次 `UpdateAllDuties` 里，每个兵被分到的目标与原版**逐位相同**\n" +
            "    （同序同内容的候选表 + 同一个 RandomElement）。玩家看到的攻城分配结果不变。\n" +
            "  · **抽不到目标就整体退出**：原版 `IL brfalse.s IL` 指向 ret，即\n" +
            "    「本轮一个可用目标都没有」会**终止整个方法**，后面的兵不再被处理。\n" +
            "    本模块同样立即结束（`if (!found) return false;`），**不是 continue**。\n" +
            "  · **判空时机**：原版在第一个需要新目标的兵处才惰性构造筛选，本模块在同一处才惰性建表；\n" +
            "    若 `things` 里混入 null，两版会在**同一个兵**上抛同一个 NullReferenceException。\n" +
            "  · **存档字段**：本模块一个存档字段都不写。\n" +
            "  · **内存**：新增 1 个静态候选表（`List<Thing>`），每次重建 `Clear()` 后复用、容量到峰值后不再增长；\n" +
            "    与 pawn 数、攻城目标数都无固定倍数关系，不累积。\n" +
            "  · **已声明的残余假设**：本方法执行期间 `this.things` 不被改写。\n" +
            "    1.7 实读原版循环体只写 `p.mindState.duty`，也只读 `this.things`，与此一致。\n" +
            "    若某个 mod 在 `PawnDuty` 构造或随机抽样过程中重写该列表，本模块读到的是重写后的内容，\n" +
            "    与原版在同一时刻重读的语义相同（不产生额外偏差）。\n" +
            "\n" +
            "安全阀：\n" +
            "  · Validate() 十三道判据（目标解析 / 声明类型 / 实例无参 / 返回 void /\n" +
            "    方法体恰 ... 字节 / 恰 59 条指令 / 六个锚点偏移的 opcode 与被调方法名逐个对上 /\n" +
            "    `Enclosing.Where` 命中数 = 1 / `ToList` 命中数 = 1 / `PawnDuty..ctor` 命中数 = 1 /\n" +
            "    `LordToil.lord` 与 `LordToil_AssaultThings.things` 字段存在且非静态 /\n" +
            "    负对照：6 个编造成员精确 0 命中），任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · Prefix 首次抽样前异常 ⇒ `return true` 放行原实现（无写入、无随机消耗，fail-closed）；首次抽样后异常 ⇒ 向外传播、绝不回退原体（已耗随机数不可重抽、已写 duty 不回滚）；\n" +
            "  · `things == null` / `lord == null` / `ownedPawns == null` ⇒ 一律 `return true` 交还原实现，\n" +
            "    **绝不**代劳原版会抛的 NullReferenceException。\n" +
            "\n" +
            "生效性（R4）：本机制**不含任何时间窗 / 节奏门 / 计数门**，对 `UpdateAllDuties` 的每一次调用\n" +
            "都生效，与 300 tick 脉冲和「成员到达」事件节奏完全解耦\n" +
            "⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。\n" +
            "本模块不读也不改任何节奏常量。\n" +
            "\n" +
            "补丁目标（一个，Targets() 如实返回，供 b27 冲突闸按真实身份比对）：\n" +
            "  1. RimWorld.LordToil_AssaultThings::UpdateAllDuties()\n" +
            "     —— Prefix：`return true` 放行原实现；正常路径 `return false` 跳过原体，\n" +
            "        由本模块以池化候选表复现同一段 duty 分配逻辑。\n" +
            "挂载冲突声明：只碰上述**一个方法**；不碰 `Notify_ReachedDutyLocation`、\n" +
            "  `Verse.AI.Group.LordToil::LordToilTick`、任何 `LordManager` 成员，\n" +
            "  也不碰 `ThoughtWorker_Pyrophobia::NearFire`（那是既有模块 G892 的目标）。";

        // ── 1.7 实测指纹（毒丸对照只改这里；改坏任一 ⇒ Validate 由 PASS 转 blocked）──
        /// <summary>UpdateAllDuties() 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 190;
        /// <summary>1.7 实测指令数。</summary>
        private const int ExpectInstrs = 59;
        
        private const int IlWhereCall = 0x65;
        
        private const int IlTryRandomCall = 0x6C;
        
        private const int IlBrfalseExit = 0x71;
        
        private const int IlPawnDutyCtor = 0x99;
        
        private const int IlAssaultThingLdsfld = 0x2C;
        /// <summary>1.7 实测 GenCollection.TryRandomElement(IEnumerable,out) 的指令数。</summary>
        private const int ExpectTryRandomInstrs = 33;

        private static MethodBase cachedTarget;
        private static FieldInfo lordField;
        private static FieldInfo thingsField;

        // ── 池化候选表：每次重建复用，绝不每次新建 ────────────────────────────
        private static readonly List<Thing> Candidates = new List<Thing>();
        private static bool candidatesBuilt;

        private static long hits, skips, faults;
        // ★ 探针：Slot=manifest 行号(230)，各分支计数见 Prefix。
        private const int Slot = 229;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            Candidates.Clear();
            candidatesBuilt = false;
            cachedTarget = null; lordField = null; thingsField = null;
            hits = 0; skips = 0; faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1907 改写=" + hits + "｜放行原实现=" + skips + "｜故障=" + faults +
                   "｜候选表容量=" + Candidates.Capacity;
        }

        public static string Report()
        {
            return "G1907 改写=" + hits + "｜异常放行=" + skips + "｜故障=" + faults + "｜候选表容量=" + Candidates.Capacity + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 目标 ──────────────────────────────────────────────────────────
        public static MethodBase Target()
        {
            if (cachedTarget != null) return cachedTarget;
            cachedTarget = null;
            try
            {
                Type t = AccessTools.TypeByName("RimWorld.LordToil_AssaultThings");
                if (t == null) return null;
                MethodInfo m = AccessTools.Method(t, "UpdateAllDuties", Type.EmptyTypes);
                if (m != null && !m.IsStatic && m.ReturnType == typeof(void) &&
                    m.DeclaringType == t)
                    cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1907 解析 UpdateAllDuties 失败/" + Gate.Desc(ex);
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
            harmony.Patch(m[0], prefix: new HarmonyMethod(AccessTools.Method(typeof(G1907), "Prefix")));
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate()：十三道锚点 + 负对照（判据必须能 fail→restore）
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1907要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1907宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1907原RimWorld.LordToil_AssaultThings.UpdateAllDuties未解析到";
            if (t.DeclaringType == null ||
                t.DeclaringType.FullName != "RimWorld.LordToil_AssaultThings")
                return "G1907锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G1907锚点：UpdateAllDuties 变成静态方法，1.7 实测为实例方法";
            if (t.GetParameters().Length != 0) return "G1907锚点：UpdateAllDuties 参数数漂移，1.7 实测为 0";

            MethodInfo m = t as MethodInfo;
            if (m == null) return "G1907锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(void))
                return "G1907锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 System.Void";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G1907锚点：UpdateAllDuties 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G1907锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G1907锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";

            // 指令数（用 S065IlScan —— 本工程共用、已自证的解码器）
            int nIns = S065IlScan.CountInstructions(m);
            if (nIns < 0) return "G1907锚点：方法体不可读（IL 解码失败）";
            if (nIns != ExpectInstrs)
                return "G1907锚点：指令数=" + nIns + "，1.7 实测 " + ExpectInstrs + "（★成本形态变了）";

            // ★ 「每 pawn 分配」的原版结构必须仍在原处，否则本模块的等价性前提不成立
            int nWhere = S065IlScan.CountCall(m, "Where", "System.Linq.Enumerable");
            if (nWhere != 1)
                return "G1907锚点：体内 Enumerable.Where 命中数=" + nWhere + "，1.7 实测 1";
            int nTryRand = S065IlScan.CountCall(m, "TryRandomElement", "Verse.GenCollection");
            if (nTryRand != 1)
                return "G1907锚点：体内 GenCollection.TryRandomElement 命中数=" + nTryRand + "，1.7 实测 1";
            int nCtor = S065IlScan.CountCall(m, ".ctor", "Verse.AI.PawnDuty");
            if (nCtor != 1)
                return "G1907锚点：体内 PawnDuty..ctor 命中数=" + nCtor + "，1.7 实测 1";

            // ★★ 反向负对照：UpdateAllDuties 体内**必须没有** ToList / RandomElement。
            //    1.7 实测这两句在 GenCollection.TryRandomElement 的方法体里，不在本方法里。
            //    本模块的等价性论证正是建立在「它们不在本方法内」这一事实上，
            //    故此处把「不存在」也做成可 fail 的判据（毒丸改这里 ⇒ 由 PASS 转 blocked）。
            int nToListHere = S065IlScan.CountCall(m, "ToList", "System.Linq.Enumerable");
            if (nToListHere != 0)
                return "G1907锚点：体内 Enumerable.ToList 命中数=" + nToListHere +
                       "，1.7 实测 0（ToList 在 TryRandomElement 体内；若宿主改版把它内联进来，"
                       + "本模块的等价性论证需重做）";
            int nRandElemHere = S065IlScan.CountCall(m, "RandomElement", "Verse.GenCollection");
            if (nRandElemHere != 0)
                return "G1907锚点：体内 GenCollection.RandomElement 命中数=" + nRandElemHere +
                       "，1.7 实测 0（同上）";

            
            string w = CallTargetName(m, IlWhereCall);
            if (w == null) return "G1907锚点：IL" + IlWhereCall.ToString("X2") + " 处不是 call 指令";
            if (w != "System.Linq.Enumerable:Where")
                return "G1907锚点：IL" + IlWhereCall.ToString("X2") + " 调用的是 " + w + "，1.7 实测 Where";
            string tr = CallTargetName(m, IlTryRandomCall);
            if (tr == null) return "G1907锚点：IL" + IlTryRandomCall.ToString("X2") + " 处不是 call 指令";
            if (tr != "Verse.GenCollection:TryRandomElement")
                return "G1907锚点：IL" + IlTryRandomCall.ToString("X2") + " 调用的是 " + tr +
                       "，1.7 实测 GenCollection.TryRandomElement";
            string ct = CallTargetName(m, IlPawnDutyCtor);
            if (ct == null) return "G1907锚点：IL" + IlPawnDutyCtor.ToString("X2") + " 处不是 call/newobj 指令";
            if (ct != "Verse.AI.PawnDuty:.ctor")
                return "G1907锚点：IL" + IlPawnDutyCtor.ToString("X2") + " 调用的是 " + ct +
                       "，1.7 实测 PawnDuty..ctor";
            if (!IsBranchShortAt(m, IlBrfalseExit))
                return "G1907锚点：IL" + IlBrfalseExit.ToString("X2") +
                       " 不是 brfalse.s（★「抽不到目标即整体退出」这条控制流变了）";
            string at = StaticFireOf(m, IlAssaultThingLdsfld);
            if (at == null) return "G1907锚点：IL" + IlAssaultThingLdsfld.ToString("X2") + " 处不是 ldsfld 指令";
            // ⚠ 1.7 实测：该静态字段的**声明类型是 RimWorld.DutyDefOf**，字段**类型**才是
            //   Verse.AI.DutyDef。两者必须分别断言 —— 只看名字会漏掉「换了个同名字段」。
            if (at != "RimWorld.DutyDefOf:AssaultThing:Verse.AI.DutyDef")
                return "G1907锚点：IL" + IlAssaultThingLdsfld.ToString("X2") + " 读取的是 " + at +
                       "，1.7 实测 RimWorld.DutyDefOf:AssaultThing:Verse.AI.DutyDef";

            // 本模块依赖的两个字段必须真的存在（否则改写体拿不到数据源）
            Type lordToil = AccessTools.TypeByName("Verse.AI.Group.LordToil");
            if (lordToil == null) return "G1907锚点：无法解析 Verse.AI.Group.LordToil";
            lordField = AccessTools.Field(lordToil, "lord");
            if (lordField == null)
                return "G1907锚点：LordToil.lord 字段缺失（★数据源不存在）";
            if (lordField.IsStatic)
                return "G1907锚点：LordToil.lord 变成静态字段，1.7 实测为实例字段";
            thingsField = AccessTools.Field(t.DeclaringType, "things");
            if (thingsField == null)
                return "G1907锚点：LordToil_AssaultThings.things 字段缺失（★数据源不存在）";
            if (thingsField.IsStatic)
                return "G1907锚点：LordToil_AssaultThings.things 变成静态字段，1.7 实测为实例字段";

            // ★★★ 本模块的**随机等价性**全部压在这一条上：
            //   GenCollection.TryRandomElement(IEnumerable<T>, out T) 必须仍是
            //   「慢路径 ToList + Any  →  与快路径汇合到同一句 RandomElement」。
            //   一旦宿主把它改写成（例如）两路各自 RandomElement，或去掉 ToList 快慢分流，
            //   「同序同内容的 List ⇒ 抽到同一个元素」这条论证就不再成立，必须 Block。
            Type gcType = AccessTools.TypeByName("Verse.GenCollection");
            if (gcType == null) return "G1907锚点：无法解析 Verse.GenCollection";
            MethodInfo tre = ResolveTryRandomElement(gcType);
            if (tre == null)
                return "G1907锚点：找不到唯一的 TryRandomElement(IEnumerable<Thing>, out Thing)（★随机路径解析不到）";
            if (!tre.IsStatic)
                return "G1907锚点：TryRandomElement 变成实例方法，1.7 实测为静态扩展方法";
            int treInstrs = S065IlScan.CountInstructions(tre);
            if (treInstrs != ExpectTryRandomInstrs)
                return "G1907锚点：TryRandomElement 指令数=" + treInstrs + "，1.7 实测 " +
                       ExpectTryRandomInstrs + "（★随机路径形态变了）";
            int treToList = S065IlScan.CountCall(tre, "ToList", "System.Linq.Enumerable");
            if (treToList != 1)
                return "G1907锚点：TryRandomElement 体内 ToList 命中数=" + treToList +
                       "，1.7 实测 1（★慢路径拷贝消失，随机等价性需重证）";
            int treAny = S065IlScan.CountCall(tre, "Any", "System.Linq.Enumerable");
            if (treAny != 1)
                return "G1907锚点：TryRandomElement 体内 Any 命中数=" + treAny + "，1.7 实测 1";
            int treRand = S065IlScan.CountCall(tre, "RandomElement", "Verse.GenCollection");
            if (treRand != 1)
                return "G1907锚点：TryRandomElement 体内 RandomElement 命中数=" + treRand +
                       "，1.7 实测 1（★快慢路径是否汇合已无法证明）";

            // 负对照：6 个刻意编造的成员必须精确 0 命中（证明判据不是恒真）
            Type tdf = AccessTools.TypeByName("RimWorld.ThingDefOf");
            if (tdf == null) return "G1907锚点：无法解析 RimWorld.ThingDefOf";
            if (AccessTools.Field(tdf, "AssaultThingX") != null)
                return "G1907负对照失守：编造字段 ThingDefOf.AssaultThingX 竟然存在（判据空转）";
            if (AccessTools.Method(t.DeclaringType, "UpdateAllDutieX", Type.EmptyTypes) != null)
                return "G1907负对照失守：编造方法 UpdateAllDutieX 竟然解析到了（判据空转）";
            if (AccessTools.Field(lordToil, "lordX") != null)
                return "G1907负对照失守：编造字段 LordToil.lordX 竟然存在（判据空转）";
            if (AccessTools.Method(AccessTools.TypeByName("Verse.GenCollection"),
                                   "TryRandomElementX", new Type[] { typeof(IEnumerable<Thing>) }) != null)
                return "G1907负对照失守：编造方法 GenCollection.TryRandomElementX 竟然解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.LordToil_AssaultThingX") != null)
                return "G1907负对照失守：编造类型 LordToil_AssaultThingX 竟然存在（判据空转）";
            if (S065IlScan.CountCall(m, "WhereX", "System.Linq.Enumerable") != 0)
                return "G1907负对照失守：编造被调成员 Enumerable.WhereX 的命中数不为 0（判据空转）";

            return null;
        }

        /// <summary>
        /// 精确取 TryRandomElement[T](IEnumerable[T], out T) 在 T=Verse.Thing 下的实例化。
        /// ⚠⚠ 实测两个坑（都会让本模块恒 Block，故写死在此处并注释）：
        ///   (a) GetMethods() 拿到的三个 TryRandomElement 全是**泛型定义**，
        ///       形参类型是 IEnumerable`1[T] / T&，**不是** IEnumerable&lt;Verse.Thing&gt; / Verse.Thing&；
        ///       直接比 typeof 会全部落空。
        ///   (b) 必须走「找定义 → MakeGenericMethod(typeof(Thing)) → 再比形参」两步。
        ///   (c) AccessTools.Method(..., Type[]{...MakeByRefType()}) 实测返回 null，用不得。
        /// 要求**恰好 1 个**匹配；0 个或 ≥2 个都判失败（fail-closed）。
        /// </summary>
        private static MethodInfo ResolveTryRandomElement(Type gcType)
        {
            const BindingFlags fl = BindingFlags.Public | BindingFlags.NonPublic |
                                    BindingFlags.Static | BindingFlags.Instance;
            Type want0 = typeof(IEnumerable<Thing>);
            Type want1 = typeof(Thing).MakeByRefType();
            MethodInfo found = null;
            int n = 0;
            foreach (MethodInfo def in gcType.GetMethods(fl))
            {
                if (def == null || def.Name != "TryRandomElement") continue;
                if (!def.IsGenericMethodDefinition) continue;
                if (def.GetGenericArguments().Length != 1) continue;
                ParameterInfo[] dps = def.GetParameters();
                if (dps.Length != 2) continue;
                MethodInfo inst;
                try { inst = def.MakeGenericMethod(typeof(Thing)); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); continue; }
                ParameterInfo[] ips = inst.GetParameters();
                if (ips.Length != 2) continue;
                if (ips[0].ParameterType != want0 || ips[1].ParameterType != want1) continue;
                n++;
                if (n == 1) found = inst;
            }
            return n == 1 ? found : null;
        }

        
        private static bool IsBranchShortAt(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); return false; }
            if (il == null || ilOffset < 0 || ilOffset >= il.Length) return false;
            byte op = il[ilOffset];
            return op >= 0x2C && op <= 0x37;
        }

        
        private static string CallTargetName(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x28 && il[ilOffset] != 0x6F && il[ilOffset] != 0x73) return null;
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            MethodBase called;
            try { called = owner.Module.ResolveMethod(token); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); return null; }
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        /// <summary>
        
        /// ⚠ 必须把**声明类型**与**字段类型**都带上：1.7 实测 AssaultThing 的声明类型是
        ///   RimWorld.DutyDefOf，而字段类型才是 Verse.AI.DutyDef。只比名字会漏掉同名字段。
        /// </summary>
        private static string StaticFireOf(MethodInfo owner, int ilOffset)
        {
            byte[] il;
            try { il = owner.GetMethodBody().GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); return null; }
            if (il == null || ilOffset < 0 || ilOffset + 4 >= il.Length) return null;
            if (il[ilOffset] != 0x7E) return null;                 
            int token = il[ilOffset + 1] | (il[ilOffset + 2] << 8) |
                        (il[ilOffset + 3] << 16) | (il[ilOffset + 4] << 24);
            FieldInfo f;
            try { f = owner.Module.ResolveField(token); } catch (Exception e) { Probe.ReportException(Slot, "G1907", e); return null; }
            if (f == null || f.DeclaringType == null || f.FieldType == null) return null;
            return f.DeclaringType.FullName + ":" + f.Name + ":" + f.FieldType.FullName;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 前缀：以池化候选表复现原体的 duty 分配
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**。
        
        //        「本轮抽不到目标」= 整个方法结束，**不是 continue 到下一个 pawn**。
        // ★ D0 类别6 修复（MEDIUM）：原 catch 无条件 return true。异常发生在已写若干
        //   duty / 已消耗随机抽样之后时，放行原体会从头重跑并偏离原版轨迹。现以
        //   irreversible 旗标区分：首次 TryRandomElement 之前异常 ⇒ return true 交还原
        
        //   （与原版单独运行的部分写入 + 同点异常一致），绝不 return true。交错的
        //   读/抽/写顺序保持不变，不做两阶段预抽（预抽会改变异常路径的写入可见性）。
        // ══════════════════════════════════════════════════════════════════════
        private static bool Prefix(LordToil __instance)
        {
            // ★ 不可逆点旗标：首次随机抽样（TryRandomElement）发起即置 true。此后已消耗
            //   的随机数与已写的 duty 都不可回滚，catch 不得再 return true 放行原体。
            bool irreversible = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                // 数据源取不到 ⇒ 一律交还原实现，绝不代劳原版会抛的 NRE
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (lordField == null || thingsField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Lord lord = lordField.GetValue(__instance) as Lord;
                List<Thing> things = thingsField.GetValue(__instance) as List<Thing>;
                if (lord == null || things == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<Pawn> owned = lord.ownedPawns;
                if (owned == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                candidatesBuilt = false;

                for (int i = 0; i < owned.Count; i++)            
                {
                    Pawn p = owned[i];
                    
                    //   p 或 mindState 为 null 时与原版同点抛 NRE。首次抽样前 ⇒ catch
                    
                    PawnDuty duty = p.mindState.duty;

                    
                    bool needNew = duty == null ||
                                   duty.def != DutyDefOf.AssaultThing ||
                                   duty.focus.ThingDestroyed;
                    if (!needNew) continue;

                    // ── 惰性建表：与原版「第一次需要新目标时才构造 Where」同一时刻 ──
                    if (!candidatesBuilt)
                    {
                        candidatesBuilt = true;
                        Candidates.Clear();
                        for (int j = 0; j < things.Count; j++)
                        {
                            Thing t = things[j];
                            // ⚠ 不加 null 守卫：原版谓词 t.Spawned 对 null 会抛 NRE，
                            //   这里同样抛，保持异常时机与原版一致。
                            if (t.Spawned) Candidates.Add(t);
                        }
                    }

                    if (Candidates.Count == 0) { if (meter) ModuleProbe.Hit(Slot); return false; }      

                    Thing picked;
                    // ★ 同一个重载 (IEnumerable<T>, out T)；候选表与原版 Where 结果同序同内容
                    //   ⇒ RandomElement 抽到的元素与消耗的随机数都与原版逐位相同。
                    irreversible = true;   // ★ 不可逆点：自此随机数已消耗，异常不得回退原体
                    if (GenCollection.TryRandomElement(Candidates, out picked))
                    {
                        p.mindState.duty = new PawnDuty(DutyDefOf.AssaultThing, picked, -1f);
                    }
                    else
                    {
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                            
                    }
                }

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Misses++;
                return false;                                     // 跳过原体
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1907", e);
                faults++;
                candidatesBuilt = false;
                if (irreversible)
                {
                    // ★ 已抽样 / 已写 duty：放行原体会重跑并重复消耗随机数、偏离原版
                    //   轨迹（类别6）。与原版单独运行一致地向外传播；只记 faults，
                    //   不记 skips（并未放行原实现）。
                    throw;
                }
                skips++;
                // 未达不可逆点（无写入、无随机消耗）：fail-closed 放行原实现。
                return true;
            }
        }
    }
}
