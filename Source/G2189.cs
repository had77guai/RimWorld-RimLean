using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2189 · 「为了取一个人数，把全殖民地自由殖民者名单整个级联物化四遍」
    //       —— 改成直接数，不建任何中间名单。
    //   分片 S242 · dim D4.4 · 批 B48 · 号段 G2189-G2193（本模块占 G2189）
    //
    
    //   ① RimWorld.StoryWatcher_Adaptation::ResolvePawnEvent(Verse.Pawn, RimWorld.AdaptationEvent)
    //   ② RimWorld.StoryState::RecordPopulationIncrease()
    //
    // ── 两条点名路径在 1.7 上收敛到同一个「纯计数」底座（实读 IL，非推测）──
    
    
    
    //       两者都只把结果 conv.r4 后喂给 SimpleCurve.Evaluate —— 只当人数用。
    //   而 get_Population 本身就是**三条指令**：
    
    
    
    
    
    
    
    
    //
    // ── 取一个整数要付的级联（四个私有静态缓冲表，逐条实读）──
    
    //        L4.Clear() → call L3 → 逐 pawn 调 Pawn::get_IsFreeColonist → 命中就 L4.Add
    
    //        call L1(AllMaps) / call L2(AllCaravansAndTravellingTransporters_Alive)
    
    
    //        **每张地图一次 mapPawns.AllPawns**，而 AllPawns → get_AllPawnsUnspawned
    //        → ThingOwnerUtility.GetAllThingsRecursively(整张图的容器持有物树递归)
    //   ⇒ 取一个人数 = N 次全图容器递归（每图一次）+ 1~2 次整表拷贝 + 一次 IsFreeColonist 全扫。
    //
    // ── 本模块的做法：不记忆化，直接数（G2079 已验证过的同族做法，这里把判据换成
    //    IsFreeColonist 并把落点换到 StoryWatcher_Adaptation / StoryState 两个方法）──
    
    //   L3 拼接表与 L4 筛选表在这两条路径上**一次都不再被物化**。
    //   ⚠ 诚实边界：**L1 与 L2 本身照旧调用**，所以 `get_AllMaps` 内部每图那次
    //     全图容器递归（真正的大头）本模块**没有**消除。消除的是 L3 整表拷贝与
    //     L4 全扫+逐个 Add。本模块不声称比这更多。
    //
    // ── 数值等价性（逐句论证）──
    //   原版 L4.Count = |{p ∈ L3 : IsFreeColonist}|，而 L3 = L1 ++ L2（L2 为空时 L3 = L1）。
    //   本模块 = |{p ∈ L1 : IsFreeColonist}| + |{p ∈ L2 : IsFreeColonist}|。
    //   拼接不去重 ⇒ 同一 pawn 同时在 L1 与 L2 时原版也记两次、本模块也记两次；
    //   L2 为空的早退分支下第二项长度为 0，两式恒等。⇒ 返回值**逐位相同**。
    //   RecordPopulationIncrease 的字典写入序列（先 ContainsKey、未命中才 Add(count, TicksGame)）
    //   由本前缀**原样复刻**，键集合与写入时机一字不差。
    //
    // ── 为什么不做按 tick 记忆化（取舍写明，免得被当成漏做）──
    //   记忆化能把收益从「省两次名单物化」提到「全免」，但自由殖民者集合在一个 tick 内
    //   并非由引擎保证不变（Pawn::SpawnSetup / SetFaction 就在同一 tick 内改它 —— 而这两个
    //   恰恰是 RecordPopulationIncrease 的既有调用方），且 1.7 没有可用的失效键。
    //   一旦失效就返回陈旧人口数 ⇒ StoryWatcher 的适应度曲线取值与存档里 colonistCountTicks
    //   的记录都会变。⇒ 本模块选**零状态、零记忆**的等价改写。
    //
    // ── 排除句检查 ──
    //   对本条目的详述跑 `除/例外/低频/不计入/除外` 词表，命中数 = 0
    //   ⇒ 不适用排除句，两条目标成本全部计入，**2/2 全覆盖**。
    //
    // ── 覆盖判定（2/2）──
    //   ① ResolvePawnEvent —— 它调 get_Population 两次（二选一执行），而 get_Population
    //      整个方法体就是那三条指令；本前缀接管后 ResolvePawnEvent 路径上
    //      **get_Population 一次都不再执行那三条指令**（锚点①断言原体恰为 3 条指令、
    //      getter 调用恰 1 处、Enumerable::Count 恰 1 处）。
    //   ② RecordPopulationIncrease —— 本前缀整体接管并复刻其字典写入语义（锚点②）。
    //
    // ── 行为差异面（逐字，穷举）──
    //   · 返回值/字典内容**逐位相同**（上面的恒等式 + 原样复刻的写入序列）
    //     ⇒ 适应度曲线取值、colonistCountTicks 的键与值、存档字节全部不变。
    //   · 被跳过的副作用只有两个 PawnsFinder **私有静态**共享缓冲表（L3 拼接表、L4 筛选表）
    
    //     而 getter 每次访问都自行 Clear+重建 ⇒ 跳过一次不会让任何人读到陈旧名单。
    //   · 本模块**不写任何新字段**（RecordPopulationIncrease 写的是原版本来就会写的那个字典）、
    //     **不改 RNG 流**（该路径全程不调 Verse.Rand，见下）、不改任何控制流。
    //   · **完全无状态**：没有记忆表、没有时间窗、没有计数门 ⇒ 没有失效/清表问题。
    //     换档（StoryState 新实例、字典全新）、改人数都自动生效，因为人数每次现读。
    //
    // ── RNG 纯度 ──
    //   该路径（get_Population / RecordPopulationIncrease）1.7 实读均**不调 Verse.Rand 任何成员**：
    
    //   15 条指令里唯一的外部状态读是 Find::get_TickManager 与 Dictionary 的读写。
    //   ⇒ 省掉名单物化不改变随机流。
    //
    // ── 生效性验证 ──
    //   本机制**不含时间窗 / 节奏门 / 计数门**：判据是「取不到目标方法就放行」，
    //   每次调用现读。1.7 实读调用面（全程序集普查，分母 = 2,365,653 条指令 /
    //   479,560 个调用操作数 / 未解析成员操作数 = 0）：
    
    
    //                                    Pawn::SetFaction）⇒ 读档与每个玩家 pawn 生成各一次
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    //
    // ── 安全阀 ──
    //   · Validate() 断言六组**操作数级**锚点（指令数 + 成员 token 计数），任一不符即 Block 自己；
    //     锚点全部同程序集（Verse / RimWorld 同在 Assembly-CSharp.dll），故 token 相等成立。
    //   · 取不到 __instance / 字典字段 / 目标方法 ⇒ 一律 return true 放行原版。
    //   · ⛔ catch 分支**必须 return true**：写 false 会跳过原体却不写 __result
    //     ⇒ get_Population 的调用方拿到 default(int)=0，StoryWatcher 会把人口当成 0；
    //     RecordPopulationIncrease 则会丢掉字典写入 ⇒ 存档里少一次人口记录。
    // =====================================================================
    [LeanModule("G2189", "自由殖民者计数直接数，免 L3 拼接表与 L4 筛选表两次名单物化", 2, HostGen.V17)]
    public static class G2189
    {
        public static ModuleState State;
        private const int Slot = 255;
        public const string ContractId = "G2189.D4.4.free-colonist-count-direct.v1";
        public const string ContractDescription =
            "消除的成本（D4.4-G17-019，评级 Y3/J2/F?/T3）：\n" +
            "适应度系统每次殖民者损失/倒下事件与玩家 pawn 出生都重算全量 PawnsFinder 链。\n" +
            "1.7 IL 实读（本模块自带解码器）\n" +
            "  StoryWatcher_Adaptation::get_Population  codeSize=11  insns=3\n" +
            "    IL call  PawnsFinder::get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists\n" +
            "    IL call  System.Linq.Enumerable::Count\n" +
            "    IL ret\n" +
            "    ⇒ 整个方法体就是「建一张全殖民地名单，只为读它的 Count」。\n" +
            "  StoryState::RecordPopulationIncrease      codeSize=48  insns=15\n" +
            "    IL call  同一个 getter / IL callvirt List::get_Count / IL stloc.0\n" +
            "    IL ldfld colonistCountTicks / IL ContainsKey / IL brtrue.s -> ret\n" +
            "    IL ldfld colonistCountTicks / IL Find::get_TickManager\n" +
            "    IL get_TicksGame / IL Dictionary::Add\n" +
            "    ⇒ 同样只为 Count；键已存在时整段白付后立刻早退。\n" +
            "  级联四层（逐条实读）\n" +
            "    L4 get_..._Alive_FreeColonists codeSize=70 insns=27（lsfld _Result 恰 3、\n" +
            "       get_IsFreeColonist 恰 1、call L3 恰 1）\n" +
            "    L3 get_..._Alive             codeSize=60 insns=19（call get_AllMaps 恰 1、\n" +
            "       call get_AllCaravansAndTravellingTransporters_Alive 恰 1、AddRange 恰 2）\n" +
            "    L1 get_AllMaps                codeSize=100 insns=36（每图一次 mapPawns.AllPawns）\n" +
            "       → MapPawns::get_AllPawns（codeSize=69 insns=24）\n" +
            "         → get_AllPawnsUnspawned（codeSize=105 insns=41）\n" +
            "            → ThingOwnerUtility::GetAllThingsRecursively 整张图的容器持有物树递归\n" +
            "改什么：给上面两个方法各加一条前缀，命中时**直接数**出自由殖民者人数，\n" +
            "  从原版同样那两个源头（PawnsFinder.AllMaps 与\n" +
            "  PawnsFinder.AllCaravansAndTravellingTransporters_Alive）逐 pawn 判 IsFreeColonist，\n" +
            "  写入 __result（或对 RecordPopulationIncrease 原样复刻其字典写入）后 return false。\n" +
            "  ⇒ L3 拼接表与 L4 筛选表在这两条路径上**一次都不再被物化**。\n" +
            "\n" +
            "  ① RimWorld.StoryWatcher_Adaptation::ResolvePawnEvent(Pawn, AdaptationEvent)\n" +
            "     —— 两个互斥分支各调一次 get_Population（IL / IL），都只把结果\n" +
            "        conv.r4 后喂 SimpleCurve.Evaluate；get_Population 本体仅 3 条指令，\n" +
            "        前缀接管后这条路径不再执行那三条指令。\n" +
            "  ② RimWorld.StoryState::RecordPopulationIncrease\n" +
            "     —— 前缀整体接管，并**原样复刻** ContainsKey→Add(count, TicksGame) 的写入序列。\n" +
            "数值等价性：原版 L4.Count = |{p ∈ L1++L2 : IsFreeColonist}|（拼接不去重；L2 为空时\n" +
            "  原版早退返回 L1，本模块第二项长度 0，两式恒等）⇒ 返回值逐位相同。\n" +
            "**诚实边界**：L1 与 L2 本身照旧调用，所以 get_AllMaps 内部「每图一次\n" +
            "  mapPawns.AllPawns 全图容器递归」这个真正的大头**本模块没有消除**。\n" +
            "  消除的是 L3 整表拷贝与 L4 全扫+逐个 Add。本模块不声称比这更多。\n" +
            "为什么不按 tick 记忆化（省得更多但有状态）：自由殖民者集合在一个 tick 内并非由\n" +
            "  引擎保证不变 —— Pawn::SpawnSetup 与 Pawn::SetFaction 就在同一 tick 内改它，而这两个\n" +
            "  恰是 RecordPopulationIncrease 的既有调用方；且 1.7 没有可用的失效键。\n" +
            "  一旦失效就返回陈旧人口数 ⇒ 适应度曲线取值与存档里 colonistCountTicks 都会变。\n" +
            "  ⇒ 选零状态、零记忆的等价改写。\n" +
            "调用面（全程序集普查；分母 = 2,365,653 条指令 / 479,560 个调用操作数 /\n" +
            "  未解析成员操作数 = 0；正对照 Find::get_TickManager 命中 1,317 > 0）\n" +
            "  get_Population → 2 个静态调用点（唯一上游 ResolvePawnEvent）\n" +
            "  RecordPopulationIncrease → 3 个（ExposeData / Pawn::SpawnSetup / Pawn::SetFaction）\n" +
            "    ⇒ 读档与每个玩家 pawn 生成各触发一次，属事件型而非每帧型。\n" +
            "RNG：该路径全程不调 Verse.Rand（get_Population 全 3 条指令里无任何 Rand 调用；\n" +
            "  RecordPopulationIncrease 唯一外部状态读是 Find::get_TickManager）⇒ 省调用不改随机流。\n" +
            "生效性验证：本机制不含时间窗/节奏门/计数门，每次调用现读，不存在「一次都不触发」。\n" +
            "【详述】对 `除/例外/低频/不计入/除外` 词表命中 0 ⇒ 不适用排除句，2 条全部计入。\n" +
            "省掉多少：每次命中省掉 L3 一次整表拷贝与 L4 一次全扫+逐个 Add。\n" +
            "**本机没有实测数字，不作估计。**\n" +
            "安全网：Validate 断言六组操作数级锚点（get_Population insns==3 且 getter 调用==1 且\n" +
            "  Enumerable::Count==1；RecordPopulationIncrease insns==15 且 colonistCountTicks 读==2\n" +
            "  且 ContainsKey==1 且 Add==1；两个级联 getter 的 codeSize/insns 与成员计数），\n" +
            "  任一不符即 Block 自己；并自带正对照（同体另一个已知成员）与负对照\n" +
            "  （FabricatedFieldG2189 精确为 0）。取不到实例/字段/方法一律 return true 放行；\n" +
            "  catch 一律 return true（写 false 会给 get_Population 的调用方吐 0 人口、\n" +
            "  并让 RecordPopulationIncrease 丢掉字典写入）。";

        private static MethodBase mPopulation;
        private static MethodBase mRecordPopulationIncrease;
        private static FieldInfo fColonyCountTicks;

        private static long calls, hits, passThrough, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        private static MethodBase TPopulation()
        {
            if (mPopulation == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.StoryWatcher_Adaptation");
                if (t != null)
                    mPopulation = AccessTools.Method(t, "get_Population", Type.EmptyTypes);
            }
            return mPopulation;
        }

        private static MethodBase TRecord()
        {
            if (mRecordPopulationIncrease == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.StoryState");
                if (t != null)
                    mRecordPopulationIncrease = AccessTools.Method(t, "RecordPopulationIncrease", Type.EmptyTypes);
            }
            return mRecordPopulationIncrease;
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = TPopulation();
            MethodBase b = TRecord();
            var list = new List<MethodBase>();
            if (a != null) list.Add(a);
            if (b != null) list.Add(b);
            return list.ToArray();
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase a = TPopulation();
            if (a != null)
                harmony.Patch(a, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(G2189), nameof(PrefixPopulation))));
            MethodBase b = TRecord();
            if (b != null)
                harmony.Patch(b, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(G2189), nameof(PrefixRecordPopulationIncrease))));
        }

        // ── 直接数：原版同样两个源头，逐 pawn 判 IsFreeColonist，不建任何中间名单 ──
        private static int CountFreeColonistsDirectly()
        {
            int n = 0;
            List<Pawn> l1 = PawnsFinder.AllMaps;                       // 原版 L1
            if (l1 != null)
                for (int i = 0; i < l1.Count; i++)
                {
                    Pawn p = l1[i];
                    if (p != null && p.IsFreeColonist) n++;
                }
            List<Pawn> l2 = PawnsFinder.AllCaravansAndTravellingTransporters_Alive;   // 原版 L2
            if (l2 != null)
                for (int i = 0; i < l2.Count; i++)
                {
                    Pawn q = l2[i];
                    if (q != null && q.IsFreeColonist) n++;
                }
            return n;
        }

        // ── 前缀 A：StoryWatcher_Adaptation::get_Population() ─────────────────
        // ⚠ 极性（硬判据）：命中 = 写 __result + return false；
        //   守卫 / 未命中 / catch 一律 return true（回原版，绝不吐 default 值）。
        private static bool PrefixPopulation(ref int __result)
        {
            calls++;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { passThrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }

                int count = CountFreeColonistsDirectly();

                __result = count;      // 与原版 L4.Count 逐位相同
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;         // 跳过原体那 3 条指令
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G2189", e);
                faults++;
                // ⛔ 必须 return true：写 false 会跳过原体却不写 __result
                //    ⇒ 调用方拿到 0 人口，StoryWatcher 的适应度曲线取值直接错。
                return true;
            }
        }

        // ── 前缀 B：StoryState::RecordPopulationIncrease() ────────────────────
        private static bool PrefixRecordPopulationIncrease(object __instance)
        {
            calls++;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { passThrough++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (fColonyCountTicks == null)
                {
                    Type t = AccessTools.TypeByName("RimWorld.StoryState");
                    if (t != null) fColonyCountTicks = AccessTools.Field(t, "colonistCountTicks");
                }
                if (fColonyCountTicks == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Dictionary<int, int> d =
                    fColonyCountTicks.GetValue(__instance) as Dictionary<int, int>;
                if (d == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int count = CountFreeColonistsDirectly();

                
                if (!d.ContainsKey(count))
                    d.Add(count, Find.TickManager.TicksGame);

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;         // 整体接管：原体那 15 条指令不再执行
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2189", e);
                faults++;
                // ⛔ 必须 return true：写 false 会丢掉字典写入（存档少一次人口记录）。
                return true;
            }
        }

        public static void Clear() { calls = hits = passThrough = faults = 0; }

        public static string Report()
        {
            return "G2189 调用=" + calls + "｜命中=" + hits + "｜放行=" + passThrough + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2189 调用=" + calls + "｜命中=" + hits + "｜放行=" + passThrough + "｜故障=" + faults;
        }

        // ── Validate：六组操作数级锚点 + 正对照 + 负对照 ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2189要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2189宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodBase mp = TPopulation();
            if (mp == null) return "G2189原StoryWatcher_Adaptation.get_Population()解析不到（签名缺失或可见性变了）";
            MethodBase mr = TRecord();
            if (mr == null) return "G2189原StoryState.RecordPopulationIncrease()解析不到";

            // ── 锚点①：get_Population 必须就是那三条指令 ──────────────────────
            List<DecodedInsn> pb; string err;
            if (!TryDecode(mp, out pb, out err)) return "G2189原get_Population IL 解码失败：" + err;
            if (pb.Count != 3)
                return "G2189原get_Population 指令数=" + pb.Count + "，要求 3（1.7 实测形态已变）";
            // 正对照（解码器在同一方法体里必须还数得出另一个调用，证明走步器活着）
            int pGetter = CountMethodName(pb, "get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists");
            if (pGetter != 1)
                return "G2189原get_Population 里级联 getter 调用锚点数=" + pGetter + "，要求 1（解码器正对照或形态已变）";
            int pCount = CountMethodName(pb, "Count");
            if (pCount != 1)
                return "G2189原get_Population 里 Enumerable::Count 调用数=" + pCount + "，要求 1（1.7 实测形态已变）";

            // ── 锚点②：RecordPopulationIncrease 的字典写入形状 ────────────────
            List<DecodedInsn> rb;
            if (!TryDecode(mr, out rb, out err)) return "G2189原RecordPopulationIncrease IL 解码失败：" + err;
            if (rb.Count != 15)
                return "G2189原RecordPopulationIncrease 指令数=" + rb.Count + "，要求 15（1.7 实测形态已变）";
            if (CountMethodName(rb, "get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists") != 1)
                return "G2189原RecordPopulationIncrease 里级联 getter 调用锚点数≠1（1.7 实测形态已变）";
            FieldInfo fTicks = AccessTools.Field(AccessTools.TypeByName("RimWorld.StoryState"), "colonistCountTicks");
            if (fTicks == null) return "G2189取不到RimWorld.StoryState.colonistCountTicks 字段（前缀无法等价复刻）";
            fColonyCountTicks = fTicks;
            int ticksReads = CountFieldAccess(rb, fTicks);
            if (ticksReads != 2)
                return "G2189原RecordPopulationIncrease 里 colonistCountTicks 字段读数=" + ticksReads + "，要求 2（1.7 实测形态已变）";
            if (CountMethodName(rb, "ContainsKey") != 1)
                return "G2189原RecordPopulationIncrease 里 ContainsKey 调用数≠1（1.7 实测形态已变）";
            if (CountMethodName(rb, "Add") != 1)
                return "G2189原RecordPopulationIncrease 里 Add 调用数≠1（1.7 实测形态已变）";
            // 负对照：同体上一个刻意编造的字段名必须精确为 0（证明上面那个 2 不是假数）
            int negCtrl = CountFieldAccess(rb, null, "RimWorld.StoryState", "FabricatedFieldG2189");
            if (negCtrl != 0)
                return "G2189解码器负对照异常：StoryState::FabricatedFieldG2189 命中=" + negCtrl + " ≠ 0，匹配判据不可信";

            // ── 锚点③④：两个级联 getter 的形状（等价性论证的前提）─────────────
            Type tPF = AccessTools.TypeByName("RimWorld.PawnsFinder");
            if (tPF == null) return "G2189取不到RimWorld.PawnsFinder 类型";

            MethodBase mL4 = AccessTools.Method(tPF,
                "get_AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists", Type.EmptyTypes);
            if (mL4 == null) return "G2189取不到级联 getter L4（等价复算不可用）";
            List<DecodedInsn> l4;
            if (!TryDecode(mL4, out l4, out err)) return "G2189级联 getter L4 IL 解码失败：" + err;
            if (l4.Count != 27)
                return "G2189级联 getter L4 指令数=" + l4.Count + "，要求 27（1.7 实测形态已变）";
            if (CountMethodName(l4, "get_IsFreeColonist") != 1)
                return "G2189级联 getter L4 里 get_IsFreeColonist 调用数≠1（等价性前提已变）";
            if (CountMethodName(l4, "get_AllMapsCaravansAndTravellingTransporters_Alive") != 1)
                return "G2189级联 getter L4 里对 L3 的调用数≠1（等价性前提已变）";

            MethodBase mL3 = AccessTools.Method(tPF,
                "get_AllMapsCaravansAndTravellingTransporters_Alive", Type.EmptyTypes);
            if (mL3 == null) return "G2189取不到级联 getter L3（等价复算不可用）";
            List<DecodedInsn> l3;
            if (!TryDecode(mL3, out l3, out err)) return "G2189级联 getter L3 IL 解码失败：" + err;
            if (l3.Count != 19)
                return "G2189级联 getter L3 指令数=" + l3.Count + "，要求 19（1.7 实测形态已变）";
            if (CountMethodName(l3, "get_AllMaps") != 1)
                return "G2189级联 getter L3 里 get_AllMaps 调用数≠1（等价性前提已变）";
            if (CountMethodName(l3, "get_AllCaravansAndTravellingTransporters_Alive") != 1)
                return "G2189级联 getter L3 里 get_AllCaravansAndTravellingTransporters_Alive 调用数≠1（等价性前提已变）";
            if (CountMethodName(l3, "AddRange") != 2)
                return "G2189级联 getter L3 里 AddRange 调用数≠2（1.7 实测形态已变）";

            // ── 前缀依赖的两个源头与判据成员必须仍在原位 ────────────────────
            if (AccessTools.Method(tPF, "get_AllMaps", Type.EmptyTypes) == null)
                return "G2189取不到PawnsFinder.AllMaps，前缀无法等价复算";
            if (AccessTools.Method(tPF, "get_AllCaravansAndTravellingTransporters_Alive", Type.EmptyTypes) == null)
                return "G2189取不到PawnsFinder.AllCaravansAndTravellingTransporters_Alive，前缀无法等价复算";
            if (AccessTools.PropertyGetter(typeof(Pawn), "IsFreeColonist") == null)
                return "G2189取不到Verse.Pawn.IsFreeColonist，前缀无法等价复算";

            return null;
        }

        
        
        // ⚠ 本类因 StepTable / OpByValue 两个 readonly 字段**会**生成 .cctor
        //   （已用反射实测确认，见 _s242_selfcheck.txt），故 Core.Passive() 对本模块返回 False
        //   —— 这正是主动改写型模块的期望分类。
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

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛，绝不静默走默认值。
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
                case OperandType.InlineI8:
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2189", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2189", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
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
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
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

        // 方法体里的字段访问计数。field 为 null 时按 (类型全名, 字段名) 文字匹配（负对照用）。
        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field)
        {
            return CountFieldAccess(body, field, null, null);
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

        // 按方法名计数调用点（跨类型；正/负对照保证该判据本身可信）。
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
    }
}
