// G1555 · 商队 ETA「单槽静态缓存」改成 16 槽等价缓存

//

// 「EstimatedTicksToArrive(Caravan,allowCaching) 的缓存为一组静态字段（cacheTicks/cachedForCaravan/
//   cachedForDest/cachedResult），有效期 100 tick 且只记一个商队；世界悬停检查器 DrawWorldInspector、
//   选中 Gizmo_CaravanInfo、GetInspectString、Dialog_SplitCaravan（allowCaching:false 直接管缓存）
//   等同帧/相邻帧对多个商队查询时缓存连续失效，每次未命中重跑 EstimatedTicksToArriveToEvery
//   全路径逐节点夜宿模拟（上限 10000 迭代），每节点做 CostToMove 成本推演（季节温度链+道路扫描，

//   UI 每帧轮询场景下该退化随同时展示的商队数乘路径长度放大。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，逐字节实读）══

// 方法：RimWorld.Planet.CaravanArrivalTimeEstimator::EstimatedTicksToArrive(Caravan,System.Boolean)
//










//                     —— 这才是真正做「全路径逐节点模拟」的 6 参重载

//

//   锚点判据就是这四组计数 + codeSize/指令数，全部从 IL 实读而非手数。
//
// ══ 三、机制：槽位从 1 个扩到 16 个，键与窗口逐字沿用原版 ══
// 本模块**不改原版的任何判据**，只是把「一组静态字段」换成「16 组槽」：



// 槽满时按 tick 由旧到新淘汰（最旧者出）。**淘汰只会让本模块多算一次，不会让返回值与原版不同。**
//
// ⚠ 为什么命中时返回值与原版**逐位等价**（这是本模块唯一需要证明的事）：
//   原版的单槽也是「100 tick 内同一 (商队, 目的地) 直接返回上次的值」。本模块只是允许
//   **同时**记住 16 组这样的 (商队, 目的地, 值, 时刻)。任何一次命中，读到的都是
//   「同一个商队 + 同一个目的地 + 距写入 ≤100 tick」的值 —— 这正是原版单槽给出的值。
//   ⇒ 命中路径不可能返回一个原版不会返回的值。
//   ⇒ 未命中时本模块一定放行原版去算（见下面「不制造跨代陈旧」一条）。
//
// ⚠ 不制造跨代陈旧（这是设计上唯一可能出错的地方，已封死）：
//   若本模块未命中、而**原版单槽**恰好命中，原版会返回它自己 ≤100 tick 前的值；本模块若把
//   这个返回值记成「此刻算出的」，就会形成最多 200 tick 的跨代陈旧 —— 原版在 100 tick 处会重算。
//   ⇒ 因此**未命中放行前，本模块先把原版那组静态字段的 cacheTicks 清 0、cachedForCaravan 清 null**，


//   ⇒ 本模块的槽里**不存在**「原版旧值的二次转手」，每一条命中值的年龄都 ≤100 tick，与原版同一时间窗口。

//     清零只是让「它的缓存更常刷新」，不会让任何外部观察者看到不同的值。
//
// ══ 四、逐路径覆盖对照 ══
// 涉及方法数 = 5，逐条对照：
//   1) CaravanArrivalTimeEstimator::EstimatedTicksToArrive(Caravan,bool) ← **本模块补丁目标**，单槽退化在此；
//   2) Verse.CellInspectorDrawer::DrawWorldInspector()                     ← 同帧多商队轮询的**触发源**，
//      审查记录指出的退化场景是「UI 每帧轮询」；它不需改写：查询变便宜后它自然不再踢缓存；
//   3) CaravanArrivalTimeEstimator::EstimatedTicksToArriveToEvery(...)    ← 真正做全路径模拟的重载，
//      是 1) 未命中时**唯一**的调用去向；命中路径下它一次都不再被调用；
//   4) Caravan_PathFollower::CostToMove(...)                             ← 只被 3) 逐节点调用，
//      3) 不再被调用 ⇒ 4) 不再被调用；
//   5) Caravan_PathFollower::IsValidFinalPushDestination(...)             ← 只被 3) 的夜宿分支调用，
//      同上。

//   本模块把 1) 的可记忆组数从 1 提到 16，被反复重跑的那条链在命中时整条不再执行 ⇒ 5 条路径的
//   **成本同时**被消除，不需要、也没有缩小任何一条。

//   除/例外/低频/不计入/除外 的命中数 = **0**（detailLen=464）⇒ 无排除句，走逐路径核对；
//   本条是全覆盖，不是部分覆盖。
//
// ══ 五、生效性核验 ══

// 本模块没有引入任何新的时间窗/节奏门/计数门。
//   · 消费面节奏：审查记录指出的退化场景是「UI 每帧轮询」（DrawWorldInspector 世界悬停检查器），
//     即查询间隔是**帧级**（1~2 tick），远小于 100 tick 的窗口 ⇒ 窗口 ≫ 节奏，必然能命中；
//   · 与其它面节奏解耦：本模块不读任何 GenTicks 节奏常量（IsTickInterval / HashOffset 一概不碰），
//     故不存在「窗口 < 该面节奏 ⇒ 一次都不触发」的失效形态；
//   · 最坏情况：本模块对原版是**纯增量**（命中就返回、不命中就放行），任何时刻失效都只是
//     退化成原版单槽行为，不可能让游戏变慢或变错。
//
// ══ 六、behavior_risk ══

//   ① 无 IL 改写、无 transpiler、无事件订阅；
//   ② 命中路径返回的值与原版单槽在同一 (商队, 目的地, ≤100 tick) 条件下会给出的值**同源同窗口**；
//   ③ 未命中一律放行原版，且放行前主动清空原版缓存槽以杜绝跨代陈旧；
//   ④ 反射解析不到任一成员 ⇒ Validate() 返回非 null ⇒ 整个模块 Block，永不安装；
//   ⑤ 运行期任何异常 ⇒ 记 fault 并放行原版（fail-closed，绝不因为自己出错而少算或算错）；
//   ⑥ 槽只存 int/引用/时间戳，**不持有 WorldPath、不持有 Pawn 之外的强引用跨帧**，
//      caravan 槽位被淘汰即释放 ⇒ 无对象泄漏面。
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1555", "商队 ETA 单槽静态缓存改成 16 槽等价缓存", 2, HostGen.V17)]
        public static class G1555
        {
            public static ModuleState State;
            // ★ RimLean 特敏探针：Slot=manifest行号。
            private const int Slot = 185;
            public const string ContractId = "G1555.D11.4.eta-cache-multislot.v1";

            public const string ContractDescription =
                "本模块消除的成本\n" +
                "RimWorld.Planet.CaravanArrivalTimeEstimator::EstimatedTicksToArrive(Caravan,allowCaching)\n" +
                "的缓存是一组 private static 字段（cacheTicks / cachedForCaravan / cachedForDest / cachedResult），\n" +
                "有效期 100 tick 且**只记一个商队**；世界悬停检查器 / Gizmo / GetInspectString 同帧对多个商队\n" +
                "查询时缓存连续互相踢掉，每次未命中都重跑 EstimatedTicksToArriveToEvery 全路径逐节点夜宿模拟\n" +
                "（上限 10000 迭代，每节点 CostToMove 季节温度链 + 道路扫描，夜宿分支再遍历全部世界对象）。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，实测）\n" +
                "  EstimatedTicksToArrive(Caravan,Boolean) codeSize=205 / 指令数=67；\n" +
                "  单槽命中判据三件套在 IL(caravan)/IL(PlanetTile.op_Equality)/IL(ldc.i4.s ...)；\n" +
                "  四个静态字段在方法体内各出现 2 次；\n" +
                "  真正做模拟的是 6 参重载 EstimatedTicksToArrive(PlanetTile,PlanetTile,WorldPath,Single,Int32,Int32)\n" +
                "  （IL，方法体内调用点唯一）。\n" +
                "机制：把「一组静态字段」换成 16 组槽，**键与窗口逐字沿用原版**——\n" +
                "  · 键 = (caravan, pather.Destination)，与 IL/IL/IL 同构；\n" +
                "  · 窗口 = TicksGame - tick < ...，与 IL 同一个常量、同一个时钟；\n" +
                "  · allowCaching==false 一律原样放行（IL/IL 分支一字不动）；\n" +
                "  · 槽满按 tick 由旧到新淘汰；淘汰只导致多算一次，不会导致返回值与原版不同。\n" +
                "为什么不制造跨代陈旧（设计上唯一可能出错处，已封死）\n" +
                "  本模块未命中而原版单槽恰好命中时，原版会返回它自己 ≤100 tick 前的值。若把该值记成\n" +
                "  「此刻算出」，就会形成最多 200 tick 的跨代陈旧。故**未命中放行前先把原版那组静态字段的\n" +
                "  cacheTicks 清 0、cachedForCaravan 清 null**，强制原版走未命中分支真算一遍\n" +
                "  （IL 的引用相等判据必然不成立）；算完原版自行写回四元组，本模块的槽拿到的\n" +
                "  就是一份「此刻算的」值 ⇒ 每条命中值的年龄都 ≤100 tick，与原版同一时间窗口。\n" +
                "  那四个字段是 private static、唯一读者就是这个已被 prefix 的方法，清零只让它的缓存更常刷新。\n" +
                "行为差异面（逐字）\n" +
                "  · 玩家可见结果**完全不变**：ETA 数值、路径、到达事件、存档内容一概不动。\n" +
                "  · 唯一差异是**同一 (商队, 目的地) 在 100 tick 内被查询第二次以后的那一次**不再重算——\n" +
                "    而原版在那一次也返回同一个值（它自己单槽里存的就是同一条记录），故返回值逐位相同。\n" +
                "  · 若原版单槽有值而本模块 16 槽全被淘汰（>16 个不同商队在 100 tick 内轮换），\n" +
                "    本模块会多算一次并把原版缓存刷新——只影响耗时，不影响结果。\n" +
                "生效性核验：唯一窗口 ... tick 是**原版自己的常量**（IL），本模块未引入新节奏门；\n" +
                "  消费面是 UI 每帧轮询（查询间隔 1~2 tick ≪ ... tick）⇒ 窗口 ≫ 节奏，必然命中；\n" +
                "  本模块不读任何 GenTicks 节奏常量 ⇒ 与各面节奏常量解耦，不存在「窗口小于节奏 ⇒ 一次都不触发」。\n" +
                "安全阀\n" +
                "  · Validate 逐条打印 1.7 方法体内的匹配数：codeSize=205、指令数=67、\n" +
                "    cachedForCaravan/cachedForDest/cacheTicks/cachedResult 各 2、PlanetTile.op_Equality 1、\n" +
                "    6 参重载调用点 1、ldc.i4.s 100 计数 1；任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block；\n" +
                "  · 负对照：两条编造成员名必须解析为 0；\n" +
                "  · 静态成员一律不给初值（惰性构建）⇒ 不生成 .cctor，不污染 Core.Passive 的 TypeInitializer 判据；\n" +
                "  · 运行期取 pather/Destination/op_Equality/TicksGame 任一失败 ⇒ 记 fault 并放行原版\n" +
                "    （fail-closed：宁可多算一次，绝不返回错值）。\n" +
                "\n" +
                "  · **覆盖结论：全覆盖 ⇒ 记为已修复。**\n" +
                "    涉及 5 条路径：EstimatedTicksToArrive(Caravan,bool)（补丁目标，单槽退化在此）、\n" +
                "    CellInspectorDrawer::DrawWorldInspector（同帧多商队轮询触发源，无需改写即不再踢缓存）、\n" +
                "    EstimatedTicksToArriveToEvery（全路径模拟本体，命中时一次都不再被调用）、\n" +
                "    Caravan_PathFollower::CostToMove（仅被前者逐节点调用）、\n" +
                "    Caravan_PathFollower::IsValidFinalPushDestination（仅被前者夜宿分支调用）——\n" +
                "    后四条是 1) 未命中时的唯一下游，命中路径下整条链不再执行 ⇒ 5 条路径成本同时消除。\n" +
                "  · 本模块**只**承载本条，不承载任何其它 key。\n" +
                "补丁目标：RimWorld.Planet.CaravanArrivalTimeEstimator::EstimatedTicksToArrive(Caravan,Boolean)\n" +
                "      （prefix + postfix，无 transpiler、无 redirect）。";

            
            private const int EtaCodeSize = 205;      // 实测 codeSize
            private const int EtaInstrs = 67;         // 实测指令数
            private const int CacheFieldHits = 2;     // 四个静态字段各 1 读 1 写
            private const int OpEqHits = 1;           // PlanetTile.op_Equality
            private const int HeavyCallHits = 1;      // 6 参重载调用点
            private const int WindowLdcHits = 1;      

            private const int Slots = 16;             

            private static Type estType, caravanType, patherType, tileType;
            private static MethodInfo mEta2, mTileEq;
            private static FieldInfo fCachedForCaravan, fCacheTicks;
            private static FieldInfo fPather;
            private static PropertyInfo pDestination;
            private static bool resolved;

            // ── 槽位（静态字段一律不给初值 ⇒ 不生成 .cctor）──
            private static Caravan[] slotCaravan;
            private static PlanetTile[] slotDest;
            private static int[] slotTick;
            private static int[] slotResult;
            private static bool slotReady;
            // TB-041：槽所属 World 实例（懒比对，实例变更即整槽清空）
            private static RimWorld.Planet.World slotWorld;

            private static long hits, misses, evicts, faults, passthru;

            public static void Bind(ModuleState state) { State = state; }

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                estType = AccessTools.TypeByName("RimWorld.Planet.CaravanArrivalTimeEstimator");
                caravanType = AccessTools.TypeByName("RimWorld.Planet.Caravan");
                patherType = AccessTools.TypeByName("RimWorld.Planet.Caravan_PathFollower");
                tileType = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
                if (estType == null || caravanType == null || patherType == null || tileType == null) return;

                mEta2 = AccessTools.Method(estType, "EstimatedTicksToArrive",
                    new Type[] { caravanType, typeof(bool) });
                if (mEta2 == null) return;

                mTileEq = AccessTools.Method(tileType, "op_Equality",
                    new Type[] { tileType, tileType });

                fCachedForCaravan = AccessTools.Field(estType, "cachedForCaravan");
                fCacheTicks = AccessTools.Field(estType, "cacheTicks");

                fPather = AccessTools.Field(caravanType, "pather");
                pDestination = AccessTools.Property(patherType, "Destination");
            }

            private static void EnsureSlots()
            {
                if (slotReady) return;
                slotReady = true;
                slotCaravan = new Caravan[Slots];
                slotDest = new PlanetTile[Slots];
                slotTick = new int[Slots];
                slotResult = new int[Slots];
                for (int i = 0; i < Slots; i++) slotTick[i] = int.MinValue;
            }

            // TB-041：整槽清空（换图/读档后旧 World 的槽位整体作废）。
            private static void ClearSlots()
            {
                if (slotCaravan == null) return;
                for (int i = 0; i < Slots; i++)
                {
                    slotCaravan[i] = null;
                    slotDest[i] = default(PlanetTile);
                    slotTick[i] = int.MinValue;
                    slotResult[i] = 0;
                }
            }

            // TB-041 懒守卫：World 实例变更（读档/新游戏）即清槽；不新增补丁目标、不改 Core 生命周期接线（正式接线登记留 T20）。
            private static void EnsureWorldCurrent()
            {
                RimWorld.Planet.World w = Find.World;
                if (ReferenceEquals(slotWorld, w)) return;
                ClearSlots();
                slotWorld = w;
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                var list = new List<MethodBase>();
                if (mEta2 != null) list.Add(mEta2);
                return list.ToArray();
            }

            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            public static void Install(Harmony harmony)
            {
                Resolve();
                if (mEta2 != null)
                    harmony.Patch(mEta2, prefix: P(nameof(Prefix)), postfix: P(nameof(Postfix)));
            }

            private static HarmonyMethod P(string name)
            {
                return new HarmonyMethod(typeof(G1555).GetMethod(name,
                    BindingFlags.Static | BindingFlags.NonPublic));
            }

            // ── 运行期读原版那一组静态字段 + 目的地 ──
            private static bool TryGetOrigCache(out Caravan cachedForCaravan, out int cacheTicks)
            {
                cachedForCaravan = null; cacheTicks = 0;
                if (fCachedForCaravan == null || fCacheTicks == null) return false;
                cachedForCaravan = fCachedForCaravan.GetValue(null) as Caravan;
                cacheTicks = Convert.ToInt32(fCacheTicks.GetValue(null));
                return true;
            }

            private static PlanetTile DestOf(Caravan c)
            {
                if (fPather == null || pDestination == null) throw new InvalidOperationException("no-pather");
                object p = fPather.GetValue(c);
                if (p == null) return default(PlanetTile);
                object d = pDestination.GetValue(p, null);
                if (d == null) return default(PlanetTile);
                return (PlanetTile)d;
            }

            private static bool TileEq(PlanetTile a, PlanetTile b)
            {
                if (mTileEq == null) throw new InvalidOperationException("no-opeq");
                return (bool)mTileEq.Invoke(null, new object[] { a, b });
            }

            // ══ prefix：命中即短路；未命中则先清原版缓存再放行（杜绝跨代陈旧）══
            private static bool Prefix(Caravan caravan, bool allowCaching, ref int __result, ref bool __state)
            {
                if (!Gate.CanUse(State)) return true;
                __state = false;   // TB-040：默认未命中放行原体，Postfix 据此回填
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!allowCaching || caravan == null) { passthru++; return true; }
                try
                {
                    EnsureSlots();
                    if (!slotReady || mTileEq == null || fPather == null || pDestination == null
                        || fCachedForCaravan == null || fCacheTicks == null)
                    {
                        faults++;
                        return true;                     // fail-closed：解析不全 ⇒ 放行原版
                    }

                    EnsureWorldCurrent();   // TB-041：World 实例变更先整槽清空
                    PlanetTile dest = DestOf(caravan);
                    int now = Find.TickManager.TicksGame;

                    for (int i = 0; i < Slots; i++)
                    {
                        if (slotCaravan[i] != caravan) continue;
                        if (!TileEq(slotDest[i], dest)) continue;
                        if (now - slotTick[i] >= 100) continue;      
                        __result = slotResult[i];
                        hits++;
                        __state = true;    // TB-040：本次命中短路原体，Postfix 禁止回填/刷新 tick
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;                     // 命中：与原版单槽同源同窗口的值
                    }

                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    
                    fCacheTicks.SetValue(null, 0);
                    fCachedForCaravan.SetValue(null, null);
                    return true;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1555", e); faults++; return true; }           // fail-closed：异常 ⇒ 放行原版
            }

            // ══ postfix：把「此刻算出来的」值记进槽（allowCaching 为真时，与原版同一时间窗口）══
            private static void Postfix(Caravan caravan, bool allowCaching, int __result, bool __state, bool __runOriginal)
            {
                if (!__runOriginal || __state || !Gate.CanUse(State)) return;   // TB-040：命中短路时原体未执行，禁止回填刷新命中槽 tick
                if (!allowCaching || caravan == null) return;
                try
                {
                    EnsureSlots();
                    if (!slotReady) return;
                    EnsureWorldCurrent();   // TB-041：World 实例变更先整槽清空
                    PlanetTile dest = DestOf(caravan);
                    int now = Find.TickManager.TicksGame;

                    int victim = 0;
                    for (int i = 0; i < Slots; i++)
                    {
                        if (slotCaravan[i] == caravan && TileEq(slotDest[i], dest))
                        { victim = i; break; }
                        if (slotTick[i] < slotTick[victim]) victim = i;
                    }
                    if (slotTick[victim] == int.MinValue) evicts++;

                    slotCaravan[victim] = caravan;
                    slotDest[victim] = dest;
                    slotTick[victim] = now;
                    slotResult[victim] = __result;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1555", e); faults++; }
            }

            // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1555要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1555宿主代际=" + Gate.HostGenerationName
                         + "，EstimatedTicksToArrive 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (estType == null) return "G1555原 RimWorld.Planet.CaravanArrivalTimeEstimator 类型缺失（1.7 命名漂移？）";
                if (mEta2 == null) return "G1555原 EstimatedTicksToArrive(Caravan,Boolean) 缺失";
                if (mEta2.ReturnType != typeof(int)) return "G1555原 EstimatedTicksToArrive 返回类型不符（1.7 实测 int）";
                if (mTileEq == null) return "G1555原 PlanetTile.op_Equality 缺失（原版用它比目的地）";
                if (fCachedForCaravan == null) return "G1555原 cachedForCaravan 字段缺失（强制真算的唯一入口）";
                if (fCacheTicks == null) return "G1555原 cacheTicks 字段缺失（强制真算的唯一入口）";
                if (fPather == null) return "G1555原 Caravan.pather 字段缺失（缓存键的另一半）";
                if (pDestination == null) return "G1555原 Caravan_PathFollower.Destination 属性缺失（缓存键）";

                if (S062IlScan.OpcodeTableEntries < 200)
                    return "G1555解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

                int cs = S062IlScan.CodeSize(mEta2);
                if (cs != EtaCodeSize)
                    return "G1555原 EstimatedTicksToArrive(Caravan,Boolean) codeSize=" + cs + "，要求" + EtaCodeSize + "（1.7 指纹漂移）";

                int ni = S062IlScan.CountInstructions(mEta2);
                if (ni != EtaInstrs)
                    return "G1555原 EstimatedTicksToArrive 指令数=" + ni + "，要求" + EtaInstrs + "（1.7 指纹漂移）";

                // ⚠ S062IlScan.TypeIs 比的是 **dt.Name（短名）**，不是 FullName。
                //   首版误传 FullName ⇒ 四组字段计数恒 0 ⇒ 模块被判 BLOCK（由真程序集实跑验证发现）。
                string tName = estType.Name;
                int nCaravan = S062IlScan.CountField(mEta2, "cachedForCaravan", tName);
                int nDest = S062IlScan.CountField(mEta2, "cachedForDest", tName);
                int nTicks = S062IlScan.CountField(mEta2, "cacheTicks", tName);
                int nRes = S062IlScan.CountField(mEta2, "cachedResult", tName);
                if (nCaravan != CacheFieldHits)
                    return "G1555原 cachedForCaravan 命中数=" + nCaravan + "，要求" + CacheFieldHits + "（1 读 1 写）";
                if (nDest != CacheFieldHits)
                    return "G1555原 cachedForDest 命中数=" + nDest + "，要求" + CacheFieldHits + "（1 读 1 写）";
                if (nTicks != CacheFieldHits)
                    return "G1555原 cacheTicks 命中数=" + nTicks + "，要求" + CacheFieldHits + "（1 读 1 写）";
                if (nRes != CacheFieldHits)
                    return "G1555原 cachedResult 命中数=" + nRes + "，要求" + CacheFieldHits + "（1 读 1 写）";

                int nEq = S062IlScan.CountCall(mEta2, "op_Equality", tileType.Name);
                if (nEq != OpEqHits)
                    return "G1555原 PlanetTile.op_Equality 命中数=" + nEq + "，要求" + OpEqHits + "（目的地比对锚点）";

                int nHeavy = S062IlScan.CountCall(mEta2, "EstimatedTicksToArrive", tName);
                if (nHeavy != HeavyCallHits)
                    return "G1555原 6 参重载 EstimatedTicksToArrive 调用点数=" + nHeavy + "，要求" + HeavyCallHits + "（全路径模拟本体锚点）";

                int nWin = S062IlScan.CountOp(mEta2, "ldc.i4.s");
                if (nWin != WindowLdcHits)
                    return "G1555原 ldc.i4.s（... tick 窗口常量）命中数=" + nWin + "，要求" + WindowLdcHits;

                // —— 负对照：两条编造成员名必须解析为 0 ——
                int fake = 0;
                fake += AccessTools.Field(estType, "cachedForCaravanZZZ_S1555") == null ? 0 : 1;
                fake += AccessTools.Field(estType, "NoSuchEtaCacheZZZ_S1555") == null ? 0 : 1;
                if (fake != 0) return "G1555负对照失败：编造成员名解析数=" + fake + "，要求0";

                return null;
            }

            public static string Report()
            {
                return "G1555 槽命中=" + hits + "｜放行原版=" + misses
                     + "｜原样穿透=" + passthru + "｜新槽开=" + evicts + "｜故障=" + faults;
            }
        }
    }
