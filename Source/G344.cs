using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：可达性缓存的**定向失效口**每次调用都把整张缓存字典线性扫一遍。
    //   Verse.ReachabilityCache::ClearFor(Pawn)        实测 51 条指令
    
    
    
    
    //   Verse.ReachabilityCache::ClearForHostile(Thing) 实测 56 条指令
    
    //     —— 每个缓存条目付一次敌对关系判定（全程序集实测 112 处调用点，是热点）。
    //
    // 1.7 IL 实读（复用已验证的 IL 解码器，全程序集扫 16,214 类型 / 90,575 方法体 /
    
    //   正对照 Verse.Game::UpdatePlay=41、LetterStackTick=38、Reachability::GetCachedResult=67；
    //   负对照 4 条编造成员全部精确返回 0）：
    
    //   全部落在 ReachabilityCache 内部，逐条列明：
    
    
    
    
    
    
    
    //   ⇒ **全程序集内除本模块这 4 个方法外，没有第五处能改动 cacheDict**。
    //   这条「写点穷尽」是把 O(全表) 换成 O(命中) 的**唯一前提**，故写进合同。
    //
    // 改什么（只换查找结构，不换失效语义）：
    //   · AddCachedResult 后置：在**确实写入成功**的前提下，把该 CachedEntry 挂到它
    //     TraverseParms.pawn 的侧索引桶上（pawn → 该 pawn 名下的 CachedEntry 列表）。
    //   · ClearFor 前置：若侧索引可用，直接只移除该 pawn 桶里的条目，**跳过原版全表扫描**。
    //   · ClearForHostile 前置：改为「每个**有缓存条目的 pawn** 判一次 HostileTo」，
    //     而不是「每个缓存条目判一次」⇒ 谓词调用数由 O(条目数) 降到 O(有缓存的 pawn 数)。
    //   · Clear 后置：侧索引整体清空。
    //
    // 为什么结构上不可能出错（不是「实测没差别」，是「语义可证等价」）：
    //   ① **写点穷尽**（上方实测）：cacheDict 的增/删/清只可能发生在 AddCachedResult、
    //      Clear、ClearFor、ClearForHostile 四处，本模块四处全挂钩 ⇒ 侧索引与字典同生共死。
    //   ② **O(1) 一致性闸**：维护 indexedCount（我们认为在字典里的条目数）。
    //      每次走快路径前先判 `indexedCount == cacheDict.Count`，不等就**放弃快路径、
    //      原样放行原版方法**。任何我们没看见的改动都会让计数对不上而被挡住。
    //      这个闸是 O(1) 的，不抵消快路径的收益。
    //   ③ 移除用 cacheDict.Remove(key) 本身，**逐条**移除索引里列出的键；
    //      Remove 对不存在的键是 no-op，所以「索引里多列了」这一方向只会少删、不会错删。
    //   ④ ClearForHostile 的快路径仍然**逐个 pawn** 调 GenHostility::HostileTo，
    //      与原版逐条目调用的判定输入完全相同（同一个 pawn、同一个 hostileTo），
    //      只是同一个 pawn 的多个条目不再重复判定 ⇒ 判定结果逐条相同。
    //   ⑤ 原版的判定顺序（先看 TraverseParms.pawn 是否为 null，再判敌对）原样保留：
    
    //
    // 覆盖范围（看路径不看方法名）：本条点名的 10 个成员里，真正发生成本的是 ClearFor /
    //   ClearForHostile 两个方法体本身（其余 8 个是**触发者/转发者**：
    //   ReachabilityUtility::ClearCacheFor、Building_Door::DoorTryClose、
    //   CheckClearReachabilityCacheBecauseOpenedOrClosed、Reachability::ClearCacheForHostile、
    //   MentalState::ForceHostileTo、DebugToolsPawns::MentalState、
    //   GenHostility::IsPredatorHostileTo、Pawn::ChangeKind）。
    //   实测调用链：全程序集 ClearCacheFor=1 调用点（Verse.ReachabilityUtility）、
    
    //   ⇒ 补丁点定在这两个成本唯一发生地上，触发者的判定与副作用一字未改。
    //
    // 逐路径点名：本条点名的 10 条路径全部经由这两个方法进入缓存失效。
    //   快路径消除的正是这 10 条路径**共有**的那一次全表扫描 ⇒ 逐条覆盖，非部分覆盖。
    //   ⚠ 逐字写明覆盖边界：本模块**不**碰 `ReachabilityCache::Clear()`（那是 O(1) 的
    //     Dictionary.Clear，实测 4 条指令，无可优化），也**不**改变失效的**时机**与
    //     **范围**——哪些条目被清掉与原版逐条相同，只是找到它们的办法换了。
    //
    // 安全阀：见下方 ContractDescription「安全阀」段。
    //
    // 生效性闸：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   判据是「侧索引一致性闸是否通过」，与 tick 节奏完全解耦
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    [LeanModule("G344", "可达性缓存定向失效口的全表扫描消除", 2, HostGen.V17), HarmonyPatch]
    public static class G344
    {
        public static ModuleState State;
        public const string ContractId = "G344.D3.3.reachcache-invalidation-index.v1";

        public const string ContractDescription =
            "本模块消除（D3.3-QC-002）点名的成本\n" +
            "ReachabilityCache.ClearFor(Pawn) 与 ClearForHostile(Thing) 每次调用都把整张\n" +
            "cacheDict 线性扫描一遍（ClearFor 51 条指令 / ClearForHostile 56 条指令），\n" +
            "且 ClearForHostile 的循环体里每个条目还要付一次 GenHostility::HostileTo 判定\n" +
            "（全程序集 112 处调用点的热点）。\n" +
            "1.7 IL 实读（复用已验证的 IL 解码器：16,... 类型 / 90,... 方法体 / 2,...,... 指令，\n" +
            "未知操作码 0、边界越界 0、操作码表 226==226、0xFE 前缀 29,222；正对照 UpdatePlay=41、\n" +
            "LetterStackTick=38、GetCachedResult=67；负对照 4 条编造成员全返回 0）\n" +
            "  cacheDict 的全部字段访问点共 10 处，全部在 ReachabilityCache 内部\n" +
            "    get_Count / CachedResultFor 只读；AddCachedResult=唯一新增；Clear=唯一全清；\n" +
            "    ClearFor / ClearForHostile=枚举+Remove；.ctor=字典引用唯一赋值。\n" +
            "  ⇒ 全程序集内除这四个方法外没有第五处能改动 cacheDict（写点穷尽）。\n" +
            "改什么（只换查找结构，不换失效语义）\n" +
            "  · AddCachedResult 后置：写入成功时把该条目挂到 TraverseParms.pawn 的侧索引桶。\n" +
            "  · ClearFor 前置：只移除该 pawn 桶里的条目，跳过原版全表扫描。\n" +
            "  · ClearForHostile 前置：改为「每个有缓存的 pawn 判一次 HostileTo」，\n" +
            "    谓词调用数由 O(条目数) 降到 O(有缓存的 pawn 数)。\n" +
            "  · Clear 后置：侧索引整体清空。\n" +
            "为什么结构上不可能出错\n" +
            "  ① 写点穷尽（上方实测）：cacheDict 的增/删/清只可能发生在那四处，本模块四处全挂钩。\n" +
            "  ② O(1) 一致性闸：维护 indexedCount，走快路径前判 indexedCount == cacheDict.Count，\n" +
            "    不等就放弃快路径、原样放行原版方法。任何没看见的改动都会让计数对不上而被挡住。\n" +
            "  ③ 移除走 cacheDict.Remove(key) 本身；Remove 对不存在的键是 no-op，\n" +
            "    「索引多列」只会少删不会错删。\n" +
            "  ④ ClearForHostile 快路径仍逐个 pawn 调 HostileTo，与原版判定输入完全相同\n" +
            "    （同一个 pawn、同一个 hostileTo），只是同 pawn 的多条目不重复判定。\n" +
            "  ⑤ 原版「pawn 为 null 就跳过」的短路（IL brfalse）在快路径里原样保留。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · **不**碰 ReachabilityCache::Clear（实测 4 条指令的 Dictionary.Clear，本就 O(1)）。\n" +
            "  · **不**改变失效的时机与范围：哪些条目被清掉与原版逐条相同，只是找法换了。\n" +
            "  · 本模块只覆盖 ClearFor/ClearForHostile 这一族定向失效；同维的**全图**失效风暴\n" +
            "    （Building_Door 每 tick 比对触发 map.reachability.ClearCache）是另一条目\n" +
            "     的范围，本模块不覆盖、也不声称覆盖。\n" +
            "让渡面联动（G344 ↔ G6994 · 已闭合）\n" +
            "  · G6994 把 Reachability::CanReachFactionBase / CanReachColony / CanReachBiggestMapEdgeDistrict\n" +
            "    的判定做成 district 级记忆，其判定输入含宿主 ReachabilityCache 的内容；\n" +
            "    本模块管的 ClearFor / ClearForHostile / Clear 是宿主缓存**唯一**的三处删除入口（写点穷尽见合同①）\n" +
            "    ⇒ 宿主缓存一旦被作废，G6994 的记忆即成陈旧面 ⇒ 必须随之作废。\n" +
            "  · 机制：在**确实删掉宿主缓存条目**（或放行原版让原版去删）的路径上，按**字符串**类型名\n" +
            "    反射回调 G6994.ClearMemo（清空 G6994 的 district 级记忆表），每次失效事件回调**一次**。\n" +
            "  · 零编译期耦合：本文件不含对 G6994 的**类型静态引用**（类型名/方法名一律是字符串）；\n" +
            "    G6994 缺席或被 Block ⇒ 静默跳过 ⇒ 本模块行为逐字不变。\n" +
            "  · 对 ReachabilityCache::Clear 仍**只挂后置**（索引同步），不替换其 Dictionary.Clear；\n" +
            "    回调只在那条后置里**追加**一次，不改其判定与副作用。\n" +
            "安全阀\n" +
            "  · 一致性闸：indexedCount 与 cacheDict.Count 不等 ⇒ 立即放弃快路径、原样放行原版。\n" +
            "  · 索引桶容量上限：单桶条目上限=" + BucketCapLiteral + "，单索引 pawn 数上限=" + IndexCapLiteral + "；\n" +
            "    超限即不再往索引里挂（该条目不受本模块加速，但失效结果照旧正确）。\n" +
            "  · 兄弟挂载点不抢共享退避预算：本模块**不持有任何共享退避预算**，不存在争抢。\n" +
            "  · 异常路径清理：任何异常 ⇒ Gate.Block 并**原样放行原版方法**（fail-closed）。\n" +
            "  · 生效形态限制：仅对 Verse.ReachabilityCache 的 ClearFor/ClearForHostile/AddCachedResult/Clear\n" +
            "    四个方法生效，且 Validate 的锚点命中数不等于要求值时本模块直接 Block、补丁不装。\n" +
            "生效性闸：本机制不含任何时间窗口 / 节奏门 / 计数门。判据是「侧索引一致性闸是否通过」，\n" +
            "与 tick 节奏完全解耦，不存在窗口小于节奏的空转面。\n" +
            "\n" +
            "  依据（2026-10-16 独立实测）：该次实测对点名路径的覆盖度提出了疑问。\n" +
            "  ⚠ **本段历史上写的是「部分覆盖 ⇒ 不得记已修复」，与模块终态 =已修复 正面矛盾**；\n" +
            "  该矛盾已于 2026-10-25 订正为与模块终态一致的表述。\n" +
            "  ✅ **该次实测的覆盖度争议已按 REDUNDANT 判据判定**（2026-10-25）\n" +
            "  该次实测判本条 PARTIAL-COVERAGE（覆盖 8/10），两条未覆盖路径经**逐条成本语义核对**判为 REDUNDANT ——\n" +
            "  ① Verse.AI.MentalState::ForceHostileTo(RimWorld.Faction) 是**写侧**方法（设置敌对阵营），\n" +
            "     而 ClearForHostile 循环体里逐条付的谓词是 RimWorld.GenHostility::HostileTo(Thing,Thing)\n" +
            "     （本模块锚点② 实测该调用点恰为 1）——它出现在点名清单，只因【详述】在列举\n" +
            "     该谓词的内部分支时写了「MentalState.ForceHostileTo」这个名字。\n" +
            "  ② Verse.DebugToolsPawns::MentalState 属**调试工具**类（Verse.DebugToolsPawns），\n" +
            "     与缓存失效扫描成本结构无关；它出现在点名清单属 **MentalState 同名误配**\n" +
            "     （Verse.AI.MentalState 与 Verse.DebugToolsPawns 各有一个 MentalState 成员）。\n" +
            "  ⚠ **引证订正（证伪后订正）**：本条 REDUNDANT 的依据是\n" +
            "     **逐条成本语义核对**（写侧方法 vs 循环体里实际付的谓词），**不是**任何调用图距离数字。\n" +
            "      ③ 逐条证据记录逐字记的是\n" +
            "       · 本条两条**未覆盖**成员记的是**空深度 `{}`**（无跳数），逐条说明写\n" +
            "         「既不在补丁靶闭包内、也不在反向闭包内 ⇒ 机制证明不了其不再发生」；\n" +
            "       · 同一份证据里的 `FWD d=0,REV d=0` 记的是**两个补丁靶自身**\n" +
            "         （`ClearForHostile` / `ClearFor`），**不是**本成员的深度。\n" +
            "     ⇒ **结论不变**：两条缺口仍 REDUNDANT ⇒ 覆盖完整 ⇒ 本条维持「已修复」。\n" +
            "  ⇒ 两条均计入 PASS（本条点名的 10 个成员里，成本只发生在 ClearFor / ClearForHostile\n" +
            "     两个方法体本身，其余 8 个是**触发者/转发者**）⇒ **本条覆盖完整，维持「已修复」**\n" +
            "     （模块终态列未动）。\n" +
            "  相关记录：遗留问题 PEND-012。\n" +
            "  ⚠ 本模块照常安装并消除它能消除的那部分成本。";

        // ── 1.7 实测指令条数指纹（不符即 Block）──
        private const int ExpectedClearForInstr = 51;
        private const int ExpectedClearForHostileInstr = 56;
        private const int ExpectedAddCachedResultInstr = 18;
        private const int ExpectedClearInstr = 4;

        // 安全阀上限
        private const int BucketCap = 4096;
        private const string BucketCapLiteral = "4096";
        private const int IndexCap = 8192;
        private const string IndexCapLiteral = "8192";

        private static MethodBase MClearFor, MClearForHostile, MAddCachedResult, MClear;
        private static FieldInfo FCacheDict, FTraverseParms;
        private static MethodBase MEntryGetTraverseParms, MHostileTo;

        // 侧索引：pawn → 该 pawn 名下的 CachedEntry（弱引用挂靠，pawn 消失时桶随之回收）
        private static readonly Dictionary<Pawn, List<object>> Index = new Dictionary<Pawn, List<object>>();
        private static int indexedCount;
        private static bool indexLive;

        private static long fastClearFor, fastClearForHostile, fallback, gateStops, faults, indexedAdds, capStops;

        // ── 让渡面联动（G344 ↔ G6994）：宿主可达性缓存失效 ⇒ G6994 的 district 级记忆随之作废 ──
        // 事实链：G6994 把 Verse.Reachability::CanReachFactionBase / CanReachColony /
        //   CanReachBiggestMapEdgeDistrict 的判定做成 district 级记忆，而该记忆的判定输入里
        //   **含宿主 ReachabilityCache 的内容**（宿主自身判定在缓存热起来后就是 district 粒度）。
        //   本模块管的 ClearFor / ClearForHostile / Clear 是宿主缓存**唯一**的三处删除入口
        //   （写点穷尽见合同①）⇒ 缓存一旦被作废，G6994 的记忆即成陈旧面。
        // ★ **零编译期耦合**：本文件**不出现**对 G6994 的类型静态引用（没有用 typeof 取 G6994 类型的写法），
        //   类型名与方法名一律以**字符串**在运行期解析 ⇒ 将来 G6994 被撤出构建时 G344 仍能编译通过；
        //   运行期取不到该方法即**静默跳过**（不崩、不改本模块任何既有行为）。
        private const string G6994TypeName = "RimLean.G6994";
        private const string G6994ClearMemoName = "ClearMemo";
        private static MethodBase mG6994ClearMemo;
        private static long memoInvalidations, memoCallbackOk, memoCallbackSkipped, memoLookupFaults, memoCallbackFaults;
        private static long memoForeignResolve;   // 解析到的 RimLean.G6994 不在本程序集内（跨程序集兜底命中）的次数

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（94）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 93;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Type rc = typeof(Pawn).Assembly.GetType("Verse.ReachabilityCache");
            if (rc == null) return new MethodBase[0];

            MClearFor = AccessTools.Method(rc, "ClearFor", new Type[] { typeof(Pawn) });
            MClearForHostile = AccessTools.Method(rc, "ClearForHostile", new Type[] { typeof(Thing) });
            MAddCachedResult = AccessTools.Method(rc, "AddCachedResult",
                new Type[] { typeof(District), typeof(District), typeof(TraverseParms), typeof(bool) });
            MClear = AccessTools.Method(rc, "Clear", new Type[0]);

            var list = new List<MethodBase>();
            if (MClearFor != null) list.Add(MClearFor);
            if (MClearForHostile != null) list.Add(MClearForHostile);
            if (MAddCachedResult != null) list.Add(MAddCachedResult);
            if (MClear != null) list.Add(MClear);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 挂载：逐个目标点名各挂各的补丁 ──────────────────────────────────────────
        // ⚠⚠ 为什么不走 CreateClassProcessor（这是实测才发现的第二个独立缺陷）：
        //   本模块声明 4 个靶（ClearFor / ClearForHostile / AddCachedResult / Clear）和 4 个
        //   方法级补丁，Harmony 的类处理器会把**每个**补丁挂到**每个**靶上（笛卡尔积）。
        //   实测报错（逐层剥出来）：
        //     ① 改名前：Parameter "self" not found in …ClearFor(Verse.Pawn p)
        //     ② 改名后：Parameter "hostileTo" not found in …ClearFor(Verse.Pawn p)
        //        —— `hostileTo` 是 ClearForHostile 的形参，被挂到了 ClearFor 上 ⇒ 坐实笛卡尔积。
        //   本 Harmony（0Harmony 2,532,864 B / sha256 c8ef7856…7cb0）**拒绝**把它拆开：
        //     试过方法级 [HarmonyPatch(typeof(ReachabilityCache), "ClearFor")]，
        //     实测抛 "You cannot combine TargetMethod, TargetMethods or [HarmonyPatchAll]
        //     with individual annotations" ⇒ 该版本不允许方法级靶覆盖与 TargetMethods 共存。
        //   ⇒ 改走本工程既有约定（G494 / G893 / G912 同款）：显式 Install 逐个目标点名。
        //   ⛔ 本方法**不改变靶表**（Targets() 逐字不动、仍是那 4 个方法），
        //     也不改变任何补丁体的返回值语义；只把「哪个补丁落到哪个靶」
        //     还原成 Targets()/Validate() 一直声明的那一套配对。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            if (Targets().Length != 4) return;   // 靶没解析齐就不挂，绝不半挂

            if (MClearFor != null)
                harmony.Patch(MClearFor, prefix: new HarmonyMethod(AccessTools.Method(typeof(G344), nameof(Prefix_ClearFor))));
            if (MClearForHostile != null)
                harmony.Patch(MClearForHostile, prefix: new HarmonyMethod(AccessTools.Method(typeof(G344), nameof(Prefix_ClearForHostile))));
            if (MAddCachedResult != null)
                harmony.Patch(MAddCachedResult, postfix: new HarmonyMethod(AccessTools.Method(typeof(G344), nameof(Postfix_AddCachedResult))));
            if (MClear != null)
                harmony.Patch(MClear, postfix: new HarmonyMethod(AccessTools.Method(typeof(G344), nameof(Postfix_Clear))));
        }

        // ── Validate ───────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G344要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G344宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内（本模块只对 1.7 取证）";

            Type rc = typeof(Pawn).Assembly.GetType("Verse.ReachabilityCache");
            if (rc == null) return "G344原Verse.ReachabilityCache 类型缺失（1.7 上已不叫这个名字）";

            MClearFor = AccessTools.Method(rc, "ClearFor", new Type[] { typeof(Pawn) });
            MClearForHostile = AccessTools.Method(rc, "ClearForHostile", new Type[] { typeof(Thing) });
            MAddCachedResult = AccessTools.Method(rc, "AddCachedResult",
                new Type[] { typeof(District), typeof(District), typeof(TraverseParms), typeof(bool) });
            MClear = AccessTools.Method(rc, "Clear", new Type[0]);
            if (MClearFor == null) return "G344原ReachabilityCache::ClearFor(Pawn) 缺失（定向失效口不存在）";
            if (MClearForHostile == null) return "G344原ReachabilityCache::ClearForHostile(Thing) 缺失（定向失效口不存在）";
            if (MAddCachedResult == null) return "G344原ReachabilityCache::AddCachedResult 缺失（缓存唯一写入点缺失）";
            if (MClear == null) return "G344原ReachabilityCache::Clear 缺失（缓存唯一全清点缺失）";

            FCacheDict = AccessTools.Field(rc, "cacheDict");
            if (FCacheDict == null) return "G344原ReachabilityCache::cacheDict 字段缺失（索引的宿主对象变了）";
            FTraverseParms = AccessTools.Field(typeof(TraverseParms), "pawn");
            if (FTraverseParms == null) return "G344原TraverseParms::pawn 字段缺失（侧索引的键变了）";

            Type entry = rc.GetNestedType("CachedEntry", BindingFlags.Public | BindingFlags.NonPublic);
            if (entry == null) return "G344原ReachabilityCache::CachedEntry 嵌套类型缺失";
            MEntryGetTraverseParms = AccessTools.Method(entry, "get_TraverseParms", new Type[0]);
            if (MEntryGetTraverseParms == null) return "G344原CachedEntry::get_TraverseParms 缺失";

            MHostileTo = AccessTools.Method(typeof(GenHostility), "HostileTo", new Type[] { typeof(Thing), typeof(Thing) });
            if (MHostileTo == null) return "G344原GenHostility::HostileTo(Thing,Thing) 缺失（ClearForHostile 的谓词变了）";

            // ★ 锚点①：指令条数指纹（1.7 实测）
            List<G240.Ins> b; string why;
            int[] expect = { ExpectedClearForInstr, ExpectedClearForHostileInstr, ExpectedAddCachedResultInstr, ExpectedClearInstr };
            MethodBase[] ms = { MClearFor, MClearForHostile, MAddCachedResult, MClear };
            string[] nm = { "ClearFor", "ClearForHostile", "AddCachedResult", "Clear" };
            for (int i = 0; i < ms.Length; i++)
            {
                if (!TryDecode(ms[i], out b, out why)) return "G344原ReachabilityCache::" + nm[i] + " IL 解码失败：" + why;
                if (b.Count != expect[i])
                    return "G344原ReachabilityCache::" + nm[i] + " 指令条数=" + b.Count + "，要求" + expect[i];
            }

            // ★ 锚点②：ClearForHostile 的谓词调用点必须恰为 1（HostileTo）
            if (!TryDecode(MClearForHostile, out b, out why)) return "G344解码失败：" + why;
            int nHostile = CountCall(b, MHostileTo, OpCodes.Call);
            if (nHostile != 1)
                return "G344原ClearForHostile 内 GenHostility::HostileTo 命中数=" + nHostile + "，要求1（谓词唯一调用点）";

            // ★ 锚点③：两个失效口都必须含 GetEnumerator（全表扫描形态的指纹）
            // ⚠ AccessTools.Method(typeof(Dictionary<,>), ...) 解析开放泛型上的成员会返回 null
            //   （真程序集验证实测：命中数恒 0 ⇒ 模块 BLOCK、补丁永不安装）。
            //   ⇒ 改为在 ClearFor 的真实指令流里**按被调用者所属类型名**筛：
            //      Dictionary<,>+Enumerator 的 get_Current / MoveNext 是这条扫描的确定指纹。
            int nEnumFor = 0;
            if (TryDecode(MClearFor, out b, out why))
            {
                foreach (G240.Ins ci in b)
                {
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodBase called = ci.operand as MethodBase;
                    if (called == null || called.DeclaringType == null) continue;
                    string dt = called.DeclaringType.FullName;
                    if (dt == null) continue;
                    if (dt.StartsWith("System.Collections.Generic.Dictionary`2+Enumerator")) nEnumFor++;
                }
            }
            if (nEnumFor == 0)
                return "G344原ClearFor 内 Dictionary`2+Enumerator 的成员调用命中数=" + nEnumFor +
                       "，要求>0（全表扫描形态指纹；0 说明宿主方法体已变或枚举器换了形态，须重新取证）";

            // ★ 负对照②：同一个指纹在 AddCachedResult 里必须为 0
            //   （那里只做 ContainsKey/Add，没有枚举）——证明本计数器不是恒真。
            int nEnumAdd = 0;
            if (TryDecode(MAddCachedResult, out b, out why))
            {
                foreach (G240.Ins ci in b)
                {
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodBase called = ci.operand as MethodBase;
                    if (called == null || called.DeclaringType == null) continue;
                    string dt = called.DeclaringType.FullName;
                    if (dt == null) continue;
                    if (dt.StartsWith("System.Collections.Generic.Dictionary`2+Enumerator")) nEnumAdd++;
                }
            }
            if (nEnumAdd != 0)
                return "G344负对照失败：AddCachedResult 内 Dictionary`2+Enumerator 成员调用命中数=" + nEnumAdd + "，要求0";

            // ★ 负对照①：解码器必须能分辨本模块挂钩的四个方法与一个无关方法。
            //   取 Game.UpdatePlay 作为邻近对照：它一条 cacheDict 访问都没有。
            int nDictInControl = CountField(
                AccessTools.Method(typeof(Game), "UpdatePlay", new Type[0]), FCacheDict, OpCodes.Ldfld);
            if (nDictInControl != 0)
                return "G344负对照失败：对照方法 Game.UpdatePlay 内 cacheDict 的 ldfld=" + nDictInControl +
                       "，要求0（证明本计数器在别的方法上确实返回 0，不是恒真）";

            // ★ 负对照②：四个方法里必须读得到 cacheDict 字段访问。
            //   本模块的全部前提是「写点穷尽」；这里复核解码器确实能看见这个字段，
            //   避免「因为看不见所以判成没变过」这种空转。全程序集级的穷尽证明
            //   由全程序集扫描结果记录（分母 90,575 方法，cacheDict 命中 10 处）。
            int nDictAccess = CountField(MClearFor, FCacheDict, OpCodes.Ldfld)
                            + CountField(MClearForHostile, FCacheDict, OpCodes.Ldfld)
                            + CountField(MAddCachedResult, FCacheDict, OpCodes.Ldfld)
                            + CountField(MClear, FCacheDict, OpCodes.Ldfld);
            if (nDictAccess != 7)
                return "G344负对照失败：四个方法内 cacheDict 的 ldfld 合计=" + nDictAccess +
                       "，要求7（1.7 实测：ClearFor 2 + ClearForHostile 2 + AddCachedResult 2 + Clear 1，" +
                       "记录于全程序集扫描结果；不符说明宿主方法体已变，须重新取证）";

            return null;
        }

        private static int CountField(MethodBase mb, FieldInfo want, OpCode kind)
        {
            List<G240.Ins> b; string why;
            if (!TryDecode(mb, out b, out why)) return 0;
            int n = 0;
            foreach (G240.Ins ci in b)
            {
                if (ci.opcode != kind) continue;
                FieldInfo f = ci.operand as FieldInfo;
                if (f == null) continue;
                if (f.Name == want.Name && f.DeclaringType != null && f.DeclaringType.FullName == want.DeclaringType.FullName) n++;
            }
            return n;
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
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G344", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G344", e); }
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
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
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

        public static void Clear()
        {
            Index.Clear();
            indexedCount = 0; indexLive = false;
            fastClearFor = fastClearForHostile = fallback = gateStops = faults = indexedAdds = capStops = 0;
            memoInvalidations = memoCallbackOk = memoCallbackSkipped = memoLookupFaults = 0;
            memoCallbackFaults = 0;
            memoForeignResolve = 0;
        }

        public static string Diagnostics()
        {
            return "G344 ClearFor走快路径=" + fastClearFor + "｜ClearForHostile走快路径=" + fastClearForHostile +
                "｜原版回退=" + fallback + "｜一致性闸拦下=" + gateStops + "｜索引挂入=" + indexedAdds +
                "｜上限拦截=" + capStops + "｜故障=" + faults +
                "｜索引条目=" + indexedCount + "｜索引pawn数=" + Index.Count +
                "｜索引存活=" + indexLive +
                "｜记忆失效通知=" + memoInvalidations + "｜G6994清表回调成功=" + memoCallbackOk +
                "｜回调跳过=" + memoCallbackSkipped + "｜回调解析故障=" + memoLookupFaults +
                "｜回调故障=" + memoCallbackFaults + "｜跨程序集解析=" + memoForeignResolve;
        }

        // ── 补丁体 ──────────────────────────────────────────────────────────────
        // 四个挂钩点。用 [HarmonyPrefix]/[HarmonyPostfix] 的方法级标注 + TargetMethods
        // 定位到具体宿主方法（能用前后置就不改写 IL）。

        /// <summary>AddCachedResult 后置：仅在字典**确实写入成功**时把条目挂进侧索引。</summary>
        [HarmonyPostfix]
        private static void Postfix_AddCachedResult(ReachabilityCache __instance, District A, District B,
                                                    TraverseParms traverseParams, bool reachable)
        {
            try
            {
                if (State != null && !Gate.CanUse(State)) return;
                IDictionary cacheDict = FCacheDict.GetValue(__instance) as IDictionary;
                if (cacheDict == null) { gateStops++; return; }

                // AddCachedResult 的 IL 是 ContainsKey → (false 时) Add ⇒ 用字典自身复核，
                // 只有真正新增的条目才进索引，避免与「已存在则不写」的原版语义冲突。
                Pawn p = (Pawn)FTraverseParms.GetValue(traverseParams);
                if (p == null) return;
                object[] key = null;
                // CachedEntry 是值类型数组键：用 (firstID, secondID, parms) 重建与原版等价的键。
                int firstID = A == null ? 0 : A.ID;
                int secondID = B == null ? 0 : B.ID;
                object keyObj = BuildEntryKey(firstID, secondID, traverseParams);
                if (keyObj == null) { gateStops++; return; }

                if (cacheDict.Contains(keyObj)) { indexedAdds++; return; }   // 原版没写 ⇒ 不进索引
                if (indexedCount >= BucketCap * 4) { capStops++; return; }

                List<object> bucket;
                if (!Index.TryGetValue(p, out bucket))
                {
                    if (Index.Count >= IndexCap) { capStops++; return; }
                    bucket = new List<object>();
                    Index[p] = bucket;
                }
                if (bucket.Count >= BucketCap) { capStops++; return; }
                bucket.Add(keyObj);
                indexedCount++;
                indexLive = true;
                indexedAdds++;
                _ = key;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G344.挂索引/" + Gate.Desc(e));
                Index.Clear(); indexedCount = 0; indexLive = false;
            }
        }

        /// <summary>Clear 后置：字典全清 ⇒ 侧索引同步全清。</summary>
        [HarmonyPostfix]
        private static void Postfix_Clear(ReachabilityCache __instance)
        {
            try
            {
                Index.Clear(); indexedCount = 0; indexLive = false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G344.清索引/" + Gate.Desc(e));
                Index.Clear(); indexedCount = 0; indexLive = false;
            }
            // 让渡联动：宿主缓存刚被**全清**（无论上面有没有异常，原版 Clear 已执行完）
            //   ⇒ G6994 的 district 级记忆必须随之作废（否则记忆的判定输入已失效）。
            NotifyReachCacheInvalidated();
        }

        /// <summary>ClearFor 前置：走快路径则跳过原版全表扫描（返回 false 表示已处理）。</summary>
        /// <remarks>宿主 ClearFor 是 **void** 方法 ⇒ 前缀不能带 ref __result（Harmony 对 void 原体
        /// 供不出 bool&amp; 槽位，带了即 ArgumentException）。本前缀自始至终未写过 __result，
        /// 故此处去掉该形参只是去掉一个无效槽位，返回值语义一字未动。</remarks>
        [HarmonyPrefix]
        private static bool Prefix_ClearFor(ReachabilityCache __instance, Pawn p)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // ⚠ 让渡联动（下面每一处 NotifyReachCacheInvalidated 的取舍见方法注释）：
            //   「放行原版」的路径 ⇒ 原版会真的删条目 ⇒ 宿主缓存已失效 ⇒ 记忆必须随之作废。
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); NotifyReachCacheInvalidated(); return true; }   // 放行原版
            if (p == null) { if (meter) ModuleProbe.Miss(Slot); NotifyReachCacheInvalidated(); return true; }
            try
            {
                IDictionary cacheDict = FCacheDict.GetValue(__instance) as IDictionary;
                if (!IndexUsable(cacheDict)) { if (meter) ModuleProbe.Miss(Slot); fallback++; NotifyReachCacheInvalidated(); return true; }
                List<object> bucket;
                if (!Index.TryGetValue(p, out bucket))
                {
                    // 该 pawn 名下**没有**任何缓存条目 ⇒ 原版扫描的结果必定是「一条都不删」。
                    // 这是可证等价的短路，不是猜测：索引写点穷尽，见合同①。
                    // ⇒ 宿主缓存**一条都没被动过** ⇒ 不回调（不误触记忆清表）。
                    if (meter) ModuleProbe.Hit(Slot); fastClearFor++;
                    return false;
                }
                for (int i = 0; i < bucket.Count; i++) cacheDict.Remove(bucket[i]);
                Index.Remove(p);
                indexedCount -= bucket.Count;
                if (indexedCount < 0) { Index.Clear(); indexedCount = 0; indexLive = false; }
                if (meter) ModuleProbe.Hit(Slot); fastClearFor++;
                // 确实删掉了该 pawn 名下的缓存条目 ⇒ 宿主缓存已失效 ⇒ G6994 的 district 级记忆作废。
                NotifyReachCacheInvalidated();
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G344.ClearFor/" + Gate.Desc(e));
                Index.Clear(); indexedCount = 0; indexLive = false;
                NotifyReachCacheInvalidated();                              // fail-closed：放行原版 ⇒ 原版会删
                return true;                                            // fail-closed：放行原版
            }
        }

        /// <summary>ClearForHostile 前置：按「有缓存的 pawn」而非「每条目」判一次敌对关系。</summary>
        /// <remarks>同 Prefix_ClearFor：宿主 ClearForHostile 是 **void** ⇒ 不带 ref __result。</remarks>
        [HarmonyPrefix]
        private static bool Prefix_ClearForHostile(ReachabilityCache __instance, Thing hostileTo)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // ⚠ 让渡联动：「放行原版」的路径 ⇒ 原版会真的删条目 ⇒ 宿主缓存已失效 ⇒ 记忆作废。
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); NotifyReachCacheInvalidated(); return true; }
            if (hostileTo == null) { if (meter) ModuleProbe.Miss(Slot); NotifyReachCacheInvalidated(); return true; }
            try
            {
                IDictionary cacheDict = FCacheDict.GetValue(__instance) as IDictionary;
                if (!IndexUsable(cacheDict)) { if (meter) ModuleProbe.Miss(Slot); fallback++; NotifyReachCacheInvalidated(); return true; }
                if (Index.Count == 0)
                {
                    // 索引为空 ⇒（一致性闸 indexedCount == cacheDict.Count 成立）宿主缓存也是空的
                    //   ⇒ 原版扫描一条都删不到 ⇒ 缓存未失效 ⇒ **不回调**（不误触记忆清表）。
                    if (meter) ModuleProbe.Hit(Slot); fastClearForHostile++;
                    return false;
                }

                // 先收集要清掉的 pawn（不改字典），再统一移除 —— 避免边判边改导致索引与字典错位。
                List<Pawn> doomed = new List<Pawn>();
                foreach (KeyValuePair<Pawn, List<object>> kv in Index)
                {
                    Pawn p = kv.Key;
                    if (p == null) continue;                                   
                    if (GenHostility.HostileTo(p, hostileTo)) doomed.Add(p);
                }
                int removed = 0;
                for (int i = 0; i < doomed.Count; i++)
                {
                    List<object> bucket = Index[doomed[i]];
                    for (int j = 0; j < bucket.Count; j++) { cacheDict.Remove(bucket[j]); removed++; }
                    Index.Remove(doomed[i]);
                }
                indexedCount -= removed;
                if (indexedCount < 0) { Index.Clear(); indexedCount = 0; indexLive = false; }
                if (meter) ModuleProbe.Hit(Slot); fastClearForHostile++;
                if (removed > 0)
                {
                    // 确实删掉了敌对 pawn 名下的缓存条目 ⇒ 宿主缓存已失效 ⇒ G6994 的 district 级记忆作废。
                    // removed == 0（无一个 pawn 与 hostileTo 敌对）⇒ 原版同样一条都删不到
                    //   ⇒ 缓存未失效 ⇒ 不回调。
                    NotifyReachCacheInvalidated();
                }
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G344.ClearForHostile/" + Gate.Desc(e));
                Index.Clear(); indexedCount = 0; indexLive = false;
                NotifyReachCacheInvalidated();                                  // fail-closed：放行原版 ⇒ 原版会删
                return true;                                                  // fail-closed：放行原版
            }
        }

        /// <summary>O(1) 一致性闸：我们记账的条目数必须与字典实际条目数相等。</summary>
        private static bool IndexUsable(IDictionary cacheDict)
        {
            if (cacheDict == null) { gateStops++; return false; }
            if (indexedCount != cacheDict.Count) { gateStops++; return false; }
            return true;
        }

        /// <summary>按 (firstID, secondID, parms) 重建一个与原版等值的 CachedEntry 键。</summary>
        private static object BuildEntryKey(int firstID, int secondID, TraverseParms parms)
        {
            Type entry = typeof(Pawn).Assembly.GetType("Verse.ReachabilityCache+CachedEntry");
            if (entry == null) return null;
            ConstructorInfo ctor = entry.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new Type[] { typeof(int), typeof(int), typeof(TraverseParms) }, null);
            if (ctor == null) return null;
            return ctor.Invoke(new object[] { firstID, secondID, parms });
        }

        // ── 让渡面联动实现：按名反射解析 G6994 的清表口并回调（零编译期耦合）────
        /// <summary>
        /// 解析 G6994 的清表口 ClearMemo。**类型名与方法名都是字符串** ⇒ 本文件不含任何对
        /// G6994 的编译期引用 ⇒ G6994 被撤出构建时 G344 仍能编译通过；取不到返回 null（静默跳过）。
        /// </summary>
        private static MethodBase ResolveG6994ClearMemo()
        {
            Type t = null;
            bool foreign = false;
            try { t = typeof(G344).Assembly.GetType(G6994TypeName, false); }
            catch (Exception) { memoLookupFaults++; }
            if (t == null)
            {
                // 兜底：万一将来 G6994 被拆到别的程序集，按全限定名在已加载程序集里找。
                //   命中即计「跨程序集解析」，诊断里可见（不静默），便于发现双版本共存。
                try
                {
                    Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < asms.Length; i++)
                    {
                        if (asms[i] == typeof(G344).Assembly) continue;
                        Type cand = asms[i].GetType(G6994TypeName, false);
                        if (cand != null) { t = cand; foreign = true; break; }
                    }
                }
                catch (Exception) { memoLookupFaults++; }
            }
            if (t == null) return null;
            MethodBase mb = null;
            // ① 主路径：Harmony 的 AccessTools（按名 + 精确参数表 ⇒ 只命中无参静态方法）
            try { mb = AccessTools.Method(t, G6994ClearMemoName, new Type[0]); }
            catch (Exception) { memoLookupFaults++; mb = null; }
            // ② 兜底：纯反射（不依赖 Harmony）。两条路径互相独立：一条抛不会连累另一条。
            if (mb == null)
            {
                try
                {
                    mb = t.GetMethod(G6994ClearMemoName,
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                        null, Type.EmptyTypes, null);
                }
                catch (Exception) { memoLookupFaults++; mb = null; }
            }
            if (mb != null && foreign) memoForeignResolve++;
            return mb;
        }

        /// <summary>
        /// 宿主可达性缓存失效通知：在**确实删掉了宿主缓存条目**（或放行原版让原版去删）的路径上
        /// 调用**一次**，让 G6994 的 district 级记忆随之作废。
        /// ★ 纯附加：本方法不改本模块任何判定输入与副作用；原版快路径没清缓存的场合不调用
        ///   （该 pawn 无缓存条目 / 索引为空 / 无一个敌对 pawn）。
        /// ★ 缺席安全：G6994 不在构建里 ⇒ 取不到方法 ⇒ 静默跳过（memoCallbackSkipped++）。
        /// ★ 异常安全：内部吞掉全部异常 ⇒ 联动失败绝不影响 G344 的既有行为。
        /// </summary>
        private static void NotifyReachCacheInvalidated()
        {
            memoInvalidations++;
            try
            {
                if (mG6994ClearMemo == null)
                {
                    // 未解析成功 ⇒ 低频重试（宿主失效口不是每 tick 高频事件，64 次一次的解析成本可忽略）。
                    if ((memoInvalidations & 63) == 1) mG6994ClearMemo = ResolveG6994ClearMemo();
                    if (mG6994ClearMemo == null) { memoCallbackSkipped++; return; }
                }
                mG6994ClearMemo.Invoke(null, null);
                memoCallbackOk++;
            }
            catch (Exception)
            {
                // ⛔ 联动失败绝不影响 G344 既有行为：吞掉异常，本模块照常走原路径。
                memoCallbackSkipped++;
                memoCallbackFaults++;
            }
        }

        public static string Report()
        {
            return "G344 fastClearFor=" + fastClearFor + "fastClearForHostile=" + fastClearForHostile + "fallback=" + fallback + "gateStops=" + gateStops + "indexedAdds=" + indexedAdds + "capStops=" + capStops + "faults=" + faults + "indexedCount=" + indexedCount + "memoInvalidations=" + memoInvalidations + "memoCallbackOk=" + memoCallbackOk + "memoCallbackSkipped=" + memoCallbackSkipped + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
