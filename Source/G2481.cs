// G2481 · 切片 S249_3（D4.6 维 · 号段 G2478–G2481）
// ═════════════════════════════════════════════════════════════════════════

//
// 本模块消除什么 ──────────────────────────────────────────────────────────
//   ★ 消除：**角色 worker 在 def 级常量数据上的重复计算**中，本模块能按 thingDef 预计算的那两半：
//     ① RoomRoleWorker_RecRoom：房内每个 Building 都遍历 DefDatabase<JoyGiverDef>.AllDefsListForReading
//        并做 thingDefs.List.Contains(thing.def) —— O(物件 × joygiver × thingdefs)；
//     ② RoomRoleWorker_Kitchen：每个 Production 类建筑遍历 AllRecipes × products 判可食产物。
//     这两处的判定输入**全是加载后恒定的 def 数据**（条目原话：「可按 thingDef 预计算布尔表」）。
//   1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4

//   工坊 0Harmony.dll = 3.0.0.0 / 2,532,864 B / c8ef7856…8f77cb0）：
//     RimWorld.RoomRoleWorker_RecRoom::GetScore(Room)  public/virtual/override(Verse.RoomRoleWorker::GetScore)


//                 末尾只清 HashSet，**返回的 List 是完好的**）

















//     普查（分母 = 全程序集 **444,636** 条方法操作数，unresolved_method=0；
//           正对照 GridsUtility::GetRoom=181 / ListerThings::ThingsMatching=26 / Room::UpdateRoomStatsAndRole=3；
//           负对照 = 编造名 Verse.Room::FabricatedMethodS249_3 与 Verse.ListerThings::FabricatedMethodS249_3b，**均 0**）：
//       JoyGiverDef::countsForRecRoom 字段边 2 处、JoyGiverDef::thingDefs 字段边 90 处、
//       BuildingProperties::workTableRoomRole 字段边 14 处、GridsUtility::UsesOutdoorTemperature 调用点 6 处。
//
// ── 路径判定（看路径不看方法名）──
//   成本只发生在「UpdateRoomStatsAndRole → RoomRoleDef 全体 → RoomRoleWorker::GetScore」这条路径上；
//   本模块挂在**两个具体 worker 的求值本体**上 ⇒ 该路径上这两族的 def 表重复扫描被换掉，不依赖调用点枚举。
//
// ── 逐路径点名：D4.6-G14-004 条目点名的成员与本模块的覆盖关系（如实写全）──
//   ★ 本模块消除：RecRoom 的 joygiver 全表扫、Playroom 之外的 Kitchen 的 recipe×products 扫。
//   ⛔ 本模块**未消除**、因而**不得**据以声称该条目已修复的：


//     ② RoomRoleWorker_Laboratory / _Workshop：逐物读 `def.building?.workTableRoomRole`（42 / 38 条指令）——
//        循环本身不可消除（必须逐物计数），单次判定体已经只有「一次字段读 + 一次比较」⇒ **无可消除项**，预计算反而更慢；
//     ③ ThroneRoom 等角色的 OutdoorsForWork / UsesOutdoorTemperature 判定链：RoomRoleWorker_ThroneRoom::GetScore（34 条）

//        依赖房间/天气的**当前状态**（不是 def 常量）⇒ 无法按 def 预计算。
//   ⇒ 按部分覆盖禁令（逐路径点名，缺一条即部分覆盖），**本条目记为未完成**，`模块` 列照填 `G2481`。
//
// ── 安全阀 ──
//   ① 锚点形态不符 / 命中数 ≠ 实测 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//   ② 运行期 !Gate.CanUse(State) / room 为 null / def 表取不到 / 任何异常 ⇒ 前缀 **return true** 放行原版
//      （⛔ catch 分支绝不 return false，否则跳体又不写 __result ⇒ 调用方拿到 0f）。
//
// ── 生效性校验 ──
//   本机制**不含时间窗 / 节奏门 / 计数门**：判据是「这个 def 的判定结果算过没有」，与帧率、tick 节奏完全解耦
//   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
//
// ⚠ 行为差异面（如实写明，不藏）──
//   ① **数值零差异**：两族判定都被改写成「按 def 预计算的同一判定」，

//                ⇔ 「def ∈ ∪{jg.thingDefs | jg.countsForRecRoom && jg.thingDefs≠null}」；

//                && product.thingDef.ingestible.HumanEdible」。两者与原版**逐项等价**，返回值相同。
//   ② **失效面（唯一真实风险）**：判定输入被假定为「加载后恒定的 def 数据」。若某个 mod 在运行期**改写**
//      `JoyGiverDef.thingDefs` 或某 def 的配方表，本模块的预计算表会与之不一致
//      ⇒ 房间角色分可能与原版不同（RecRoom 分 / Kitchen 分）。这是本模块唯一的行为差异面。
//      缓解：① def 数量变化（DefDatabase 增长）⇒ 立即重建/清表；② 改写配方表而不改 def 数量的极端情形仍可能陈旧
//      —— 如实登记，不假装没有。
//   ③ 本模块**不读、不写任何宿主状态**，只在自己的静态表里缓存 def → 布尔的判定结果。
// ═════════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2481", "RecRoom/Kitchen 角色分按 thingDef 预计算（不再逐物扫 joygiver 全表 / 配方×产物）", 2, HostGen.V17)]
    public static class G2481
    {
        public static ModuleState State;

        public const string ContractId = "G2481.D4.6.roleworker-defcache-recroom-kitchen.v1";

        public const string ContractDescription =
            "本模块消除的成本（D4.6-G14-004）中**可按 thingDef 预计算的那两半**\n" +
            "① RoomRoleWorker_RecRoom：房内每个 Building 都遍历 DefDatabase<JoyGiverDef>.AllDefsListForReading 并做 thingDefs.List.Contains(def)；\n" +
            "② RoomRoleWorker_Kitchen：每个 Production 类建筑遍历 AllRecipes × products 判可食产物。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…940d4 / 15,...,... B = 1.7 ，现场实算）\n" +
            "  RoomRoleWorker_RecRoom::GetScore(Room) public/virtual/override、1 参(Room)、ret=Single、codeSize=154、66 条指令；\n" +
            "    IL callvirt get_ContainedAndAdjacentThings；IL ldfld ThingDef::category + IL ldc.i4.3（ThingCategory.Building）；\n" +
            "    IL call DefDatabase<JoyGiverDef>::get_AllDefsListForReading；IL ldfld countsForRecRoom；\n" +
            "    IL ldfld thingDefs；IL callvirt List::Contains；IL 跳出 joygiver 循环；IL ldc.r4 7 ⇒ count×7。\n" +
            "  RoomRoleWorker_Kitchen::GetScore(Room) codeSize=198、79 条指令；\n" +
            "    IL ldfld BuildableDef::designationCategory + IL ldsfld DesignationCategoryDefOf::Production；\n" +
            "    IL callvirt ThingDef::get_AllRecipes；IL ldfld RecipeDef::products；IL ldfld ThingDefCountClass::thingDef；\n" +
            "    IL callvirt get_IsNutritionGivingIngestible；IL ldfld ingestible + IL callvirt get_HumanEdible；\n" +
            "    IL 跳出两层循环；IL ldc.r4 28 ⇒ count×28。\n" +
            "  普查（分母 444,636 条方法操作数，unresolved=0；正对照 GetRoom=181 / ThingsMatching=26；负对照编造名=0）\n" +
            "    countsForRecRoom 字段边 2 处、thingDefs 字段边 90 处、workTableRoomRole 字段边 14 处、UsesOutdoorTemperature 调用点 6 处。\n" +
            "机制：RecRoom ⇒ 把「∃ joygiver 使 thingDefs.Contains(def)」折成一张 def 集合表（一次建表，之后每物一次 O(1) 查表）；\n" +
            "  Kitchen ⇒ 把「∃ recipe×product 可食且人可吃」折成每 def 一张布尔表（首次见到该 def 时算一次）。\n" +
            "  两族命中 ⇒ 写 __result 并 return false（跳掉原版的 def 表重复扫描）；任何守卫不过 / 任何异常 ⇒ return true 放行原版。\n" +
            "路径判定（看路径不看方法名）：成本只发生在「UpdateRoomStatsAndRole → RoomRoleWorker::GetScore」这条路径上；\n" +
            "  本模块挂在两个具体 worker 的求值本体 ⇒ 该路径上的 def 表重复扫描被换掉，不依赖调用点枚举。\n" +
            "逐路径点名：点名的成员里，本模块消除的是 RecRoom 的 joygiver 全表扫与 Kitchen 的 recipe×products 扫。\n" +
            "  未消除、因而本条目不得据以声称已修复的：① Playroom 逐物 GetStatValue(BabyPlayGainFactor)（取值依赖物件状态，非 def 常量）；\n" +
            "  ② Laboratory/Workshop 逐物读 def.building?.workTableRoomRole（循环不可消除、判定体已只有一次字段读 ⇒ 无可消除项）；\n" +
            "  ③ ThroneRoom 的 OutdoorsForWork/UsesOutdoorTemperature 判定链（在 Validate 里，依赖房间/天气当前状态，非 def 常量）。\n" +
            "  ⇒ 按部分覆盖禁令，本条目记「未完成」，模块列照填 G2481。\n" +
            "唯一偏差点 / 行为差异面（如实写明）\n" +
            "  ① 数值零差异：两族判定与原版逐项等价（RecRoom = def ∈ ∪{jg.thingDefs | countsForRecRoom 且 thingDefs≠null}；\n" +
            "     Kitchen = ∃ recipe ∈ def.AllRecipes, ∃ product ∈ recipe.products: IsNutritionGivingIngestible && ingestible.HumanEdible），返回值相同。\n" +
            "  ② 失效面（唯一真实风险）：判定输入被假定为「加载后恒定的 def 数据」。若 mod 在运行期改写 JoyGiverDef.thingDefs\n" +
            "     或某 def 的配方表，预计算表会与之不一致 ⇒ 房间角色分可能与原版不同（RecRoom 分 / Kitchen 分）。\n" +
            "     缓解：def 数量变化（DefDatabase 增长）⇒ 立即重建/清表；改写配方表而不改 def 数量的极端情形仍可能陈旧 —— 如实登记。\n" +
            "  ③ 本模块不读、不写任何宿主状态，只在自己的静态表里缓存 def → 布尔的判定结果。\n" +
            "安全阀：Gate 不可用 / room 为 null / def 表取不到 / 任何异常 ⇒ return true 放行原版，成本复现。\n" +
            "生效性校验：本机制不含时间窗 / 节奏门 / 计数门，与帧率、tick 节奏完全解耦 ⇒ 不存在静默空转。\n" +
            "锚点：两个目标方法都 public/virtual/override(Verse.RoomRoleWorker::GetScore)/1 参(Room)/ret=Single/声明在 Assembly-CSharp.dll；\n" +
            "  RecRoom codeSize=154/指令数=66，Kitchen codeSize=198/指令数=79；\n" +
            "  RecRoom 体内 callvirt get_ContainedAndAdjacentThings=1、ldfld ThingDef::category=1、ldc.i4.3=1、\n" +
            "  call get_AllDefsListForReading=1、ldfld countsForRecRoom=1、ldfld thingDefs=2、callvirt List::Contains=1、ldc.r4 7=1；\n" +
            "  Kitchen 体内 ldfld designationCategory=1、ldsfld DesignationCategoryDefOf::Production=1、callvirt get_AllRecipes=2、\n" +
            "  ldfld RecipeDef::products=2、ldfld ThingDefCountClass::thingDef=1、callvirt get_IsNutritionGivingIngestible=1、\n" +
            "  ldfld ThingDef::ingestible=1、callvirt get_HumanEdible=1、ldc.r4 28=1。\n" +
            "  负对照：① 编造名 GetScoreZZZ2481 / GetScoreZZZ2481b 必须解析不到；\n" +
            "  ② 同一套计数器在 RoomRoleWorker_Laboratory::GetScore 上必须对 joygiver 相关项返回 0（证明计数器能返 0，不是恒真）。\n" +
            "  任一不过即 Block，永不安装。\n" +
            "";

        /// <summary>⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2481.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号（324）；打点见 PrefixRecRoom/PrefixKitchen（Entered=入口 / Fallback=guard假放行原版 / Hit=生效(写__result跳体) / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 323;

        // ── 锚点常量（单一真源；改动这里必须同步改文件头的 IL 实测记录）──────────
        private const int RecCodeSize = 154;    // 1.7 实测：RecRoom::GetScore 的 IL 字节数
        private const int RecInsnCount = 66;     // 1.7 实测：RecRoom::GetScore 的指令条数
        private const int KitCodeSize = 198;    // 1.7 实测：Kitchen::GetScore 的 IL 字节数
        private const int KitInsnCount = 79;     // 1.7 实测：Kitchen::GetScore 的指令条数
        private const int NegLabInsnCount = 42;  // 1.7 实测：Laboratory::GetScore 的指令条数（负对照用）
        private const int ExpectedAllRecipesCalls = 2; 
        private const int ExpectedProductsReads = 2;    
        private const float RecMultiplier = 7f;  // 1.7 实测：RecRoom 返回 count × 7
        private const float KitMultiplier = 28f; // 1.7 实测：Kitchen 返回 count × 28

        // ── 目标方法解析 ──
        private static MethodBase mRecRoom, mKitchen;
        private static bool resolved;

        // ── 预计算表 ──
        private static HashSet<ThingDef> recCountingDefs;   // 「计入 RecRoom」的 def 集合
        private static int recDefsGen = -1;                 // joygiver 表的数量纪元
        private static Dictionary<ThingDef, bool> foodMemo;  // def ⇒ 该生产建筑能产出人可吃的营养品
        private static int foodDefsGen = -1;                // def 表的数量纪元

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mRecRoom != null)
                harmony.Patch(mRecRoom, prefix: new HarmonyMethod(
                    typeof(G2481).GetMethod(nameof(PrefixRecRoom), BindingFlags.Static | BindingFlags.NonPublic)));
            if (mKitchen != null)
                harmony.Patch(mKitchen, prefix: new HarmonyMethod(
                    typeof(G2481).GetMethod(nameof(PrefixKitchen), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mRecRoom = AccessTools.Method(typeof(RimWorld.RoomRoleWorker_RecRoom), "GetScore",
                    new Type[] { typeof(Room) }, null);
            }
            catch (Exception) { mRecRoom = null; }
            try
            {
                mKitchen = AccessTools.Method(typeof(RimWorld.RoomRoleWorker_Kitchen), "GetScore",
                    new Type[] { typeof(Room) }, null);
            }
            catch (Exception) { mKitchen = null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (mRecRoom != null) list.Add(mRecRoom);
            if (mKitchen != null) list.Add(mKitchen);
            return list.ToArray();
        }

        /// <summary>
        /// RecRoom：命中 ⇒ 写 __result（count × 7）并 **return false**（跳掉逐建筑扫 joygiver 全表）。
        /// 任何守卫不过 / 任何异常 ⇒ **return true**（原版照跑，分数完全不变）。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixRecRoom(RimWorld.RoomRoleWorker_RecRoom __instance, Room __0, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                HashSet<ThingDef> counting = RecCountingDefs();
                if (counting == null || counting.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Thing> things = __0.ContainedAndAdjacentThings;
                if (things == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = 0;
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null) continue;
                    ThingDef d = t.def;
                    if (d == null) continue;
                    if (d.category != ThingCategory.Building) continue;   
                    if (counting.Contains(d)) count++;
                }
                __result = count * RecMultiplier;   // ★ 命中 = 写 __result
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                        // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;                          // ★ 出错一律回原体
            }
        }

        /// <summary>
        /// Kitchen：命中 ⇒ 写 __result（count × 28）并 **return false**（跳掉逐建筑扫 AllRecipes × products）。
        /// 任何守卫不过 / 任何异常 ⇒ **return true**（原版照跑，分数完全不变）。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixKitchen(RimWorld.RoomRoleWorker_Kitchen __instance, Room __0, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Thing> things = __0.ContainedAndAdjacentThings;
                if (things == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = 0;
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null) continue;
                    ThingDef d = t.def;
                    if (d == null) continue;
                    if (d.designationCategory != RimWorld.DesignationCategoryDefOf.Production) continue;
                    if (!HasFoodProduct(d)) continue;
                    count++;
                }
                __result = count * KitMultiplier;   // ★ 命中 = 写 __result
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                        // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;                          // ★ 出错一律回原体
            }
        }

        /// <summary>
        /// 「计入 RecRoom」的 def 集合 = ∪{jg.thingDefs | jg.countsForRecRoom 且 jg.thingDefs ≠ null}。
        /// ⚠ 与原版逐项等价：原版是「∃ joygiver 使 thingDefs.Contains(def)」，这里就是那个并集。
        /// 失效：joygiver 表数量变化 ⇒ 重建。
        /// </summary>
        private static HashSet<ThingDef> RecCountingDefs()
        {
            List<RimWorld.JoyGiverDef> all;
            try { all = DefDatabase<RimWorld.JoyGiverDef>.AllDefsListForReading; }
            catch (Exception) { return null; }
            if (all == null) return null;
            int gen = all.Count;
            if (recCountingDefs != null && recDefsGen == gen) return recCountingDefs;
            HashSet<ThingDef> set = new HashSet<ThingDef>();
            for (int i = 0; i < all.Count; i++)
            {
                RimWorld.JoyGiverDef jg = all[i];
                if (jg == null) continue;
                if (!jg.countsForRecRoom) continue;
                List<ThingDef> tds = jg.thingDefs;
                if (tds == null) continue;
                for (int k = 0; k < tds.Count; k++)
                {
                    ThingDef d = tds[k];
                    if (d != null) set.Add(d);
                }
            }
            recCountingDefs = set;
            recDefsGen = gen;
            return set;
        }

        /// <summary>
        /// 「这个 def 的生产建筑能产出人可吃的营养品吗」——与原版的两层循环逐项等价。
        /// ⚠ 刻意**不**加原版没有的空值守卫：原版在 ingestible 为 null 时会抛 NullReferenceException，
        ///   本模块同样让它抛出去 ⇒ 前缀 catch ⇒ return true ⇒ 原体照跑并抛出同一个异常 ⇒ 行为逐字一致。
        /// 失效：def 表数量变化 ⇒ 清表。
        /// </summary>
        private static bool HasFoodProduct(ThingDef def)
        {
            if (foodMemo == null) { foodMemo = new Dictionary<ThingDef, bool>(); foodDefsGen = -1; }
            List<ThingDef> all;
            try { all = DefDatabase<ThingDef>.AllDefsListForReading; }
            catch (Exception) { return false; }
            if (all == null) return false;
            int gen = all.Count;
            if (foodDefsGen != gen) { foodMemo.Clear(); foodDefsGen = gen; }
            bool cached;
            if (foodMemo.TryGetValue(def, out cached)) return cached;
            bool r = false;
            List<RecipeDef> recipes = def.AllRecipes;
            for (int i = 0; i < recipes.Count && !r; i++)
            {
                RecipeDef rec = recipes[i];
                List<ThingDefCountClass> products = rec.products;
                for (int k = 0; k < products.Count; k++)
                {
                    ThingDef pd = products[k].thingDef;
                    if (!pd.IsNutritionGivingIngestible) continue;
                    if (!pd.ingestible.HumanEdible) continue;
                    r = true;
                    break;
                }
            }
            foodMemo[def] = r;
            return r;
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2481要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2481宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // ── 锚点①：RecRoom 目标方法本体 ───────────────────────────────────────
            MethodInfo rec = AccessTools.Method(typeof(RimWorld.RoomRoleWorker_RecRoom), "GetScore",
                new Type[] { typeof(Room) }, null);
            if (rec == null) return "G2481锚点①失败：RoomRoleWorker_RecRoom::GetScore(Room) 解析不到";
            string shape = ShapeCheck(rec, "RecRoom");
            if (shape != null) return "G2481锚点①失败：" + shape;
            int codeSize = -1;
            try { MethodBody body = rec.GetMethodBody(); if (body != null) codeSize = body.GetILAsByteArray().Length; }
            catch (Exception) { codeSize = -1; }
            if (codeSize != RecCodeSize)
                return "G2481锚点①失败：RecRoom::GetScore 的 codeSize=" + codeSize + "，要求 " + RecCodeSize + "（1.7 实测 154）";
            List<CodeInstruction> ilr = Insns(rec);
            if (ilr == null) return "G2481锚点①失败：RecRoom::GetScore 的 IL 解码失败";
            if (ilr.Count != RecInsnCount)
                return "G2481锚点①失败：RecRoom::GetScore 指令条数=" + ilr.Count + "，要求 " + RecInsnCount + "（1.7 实测 66）";
            if (CountMethod(ilr, "Verse.Room", "get_ContainedAndAdjacentThings", 0) != 1)
                return "G2481锚点①失败：RecRoom 体内 callvirt get_ContainedAndAdjacentThings ≠ 1（1.7 实测 1）";
            if (CountField(ilr, "Verse.ThingDef", "category") != 1)
                return "G2481锚点①失败：RecRoom 体内 ldfld ThingDef::category ≠ 1（1.7 实测 1）";
            if (CountLdcI4(ilr, 3) != 1)
                return "G2481锚点①失败：RecRoom 体内 ldc.i4.3 ≠ 1（1.7 实测 1，即 ThingCategory.Building）";
            if (CountMethod(ilr, "Verse.DefDatabase`1", "get_AllDefsListForReading", 0) != 1)
                return "G2481锚点①失败：RecRoom 体内 call get_AllDefsListForReading ≠ 1（1.7 实测 1）";
            if (CountField(ilr, "RimWorld.JoyGiverDef", "countsForRecRoom") != 1)
                return "G2481锚点①失败：RecRoom 体内 ldfld countsForRecRoom ≠ 1（1.7 实测 1）";
            if (CountField(ilr, "RimWorld.JoyGiverDef", "thingDefs") != 2)
                return "G2481锚点①失败：RecRoom 体内 ldfld thingDefs ≠ 2（1.7 实测 2：空判 + Contains 取用）";
            if (CountMethod(ilr, "System.Collections.Generic.List`1", "Contains", 1) != 1)
                return "G2481锚点①失败：RecRoom 体内 callvirt List::Contains ≠ 1（1.7 实测 1）";
            if (CountLdcR4(ilr, RecMultiplier) != 1)
                return "G2481锚点①失败：RecRoom 体内 ldc.r4 7 ≠ 1（1.7 实测 1）";

            // ── 锚点②：Kitchen 目标方法本体 ──────────────────────────────────────
            MethodInfo kit = AccessTools.Method(typeof(RimWorld.RoomRoleWorker_Kitchen), "GetScore",
                new Type[] { typeof(Room) }, null);
            if (kit == null) return "G2481锚点②失败：RoomRoleWorker_Kitchen::GetScore(Room) 解析不到";
            shape = ShapeCheck(kit, "Kitchen");
            if (shape != null) return "G2481锚点②失败：" + shape;
            codeSize = -1;
            try { MethodBody body2 = kit.GetMethodBody(); if (body2 != null) codeSize = body2.GetILAsByteArray().Length; }
            catch (Exception) { codeSize = -1; }
            if (codeSize != KitCodeSize)
                return "G2481锚点②失败：Kitchen::GetScore 的 codeSize=" + codeSize + "，要求 " + KitCodeSize + "（1.7 实测 198）";
            List<CodeInstruction> ilk = Insns(kit);
            if (ilk == null) return "G2481锚点②失败：Kitchen::GetScore 的 IL 解码失败";
            if (ilk.Count != KitInsnCount)
                return "G2481锚点②失败：Kitchen::GetScore 指令条数=" + ilk.Count + "，要求 " + KitInsnCount + "（1.7 实测 79）";
            if (CountMethod(ilk, "Verse.Room", "get_ContainedAndAdjacentThings", 0) != 1)
                return "G2481锚点②失败：Kitchen 体内 callvirt get_ContainedAndAdjacentThings ≠ 1（1.7 实测 1）";
            if (CountField(ilk, "Verse.BuildableDef", "designationCategory") != 1)
                return "G2481锚点②失败：Kitchen 体内 ldfld designationCategory ≠ 1（1.7 实测 1）";
            if (CountField(ilk, "RimWorld.DesignationCategoryDefOf", "Production") != 1)
                return "G2481锚点②失败：Kitchen 体内 ldsfld DesignationCategoryDefOf::Production ≠ 1（1.7 实测 1）";
            if (CountMethod(ilk, "Verse.ThingDef", "get_AllRecipes", 0) != ExpectedAllRecipesCalls)
                return "G2481锚点②失败：Kitchen 体内 callvirt get_AllRecipes=" + CountMethod(ilk, "Verse.ThingDef", "get_AllRecipes", 0) + "，要求 " + ExpectedAllRecipesCalls + "（1.7 实测 2：IL 取列表 + IL 再取一次取 Count）";
            if (CountField(ilk, "Verse.RecipeDef", "products") != ExpectedProductsReads)
                return "G2481锚点②失败：Kitchen 体内 ldfld RecipeDef::products=" + CountField(ilk, "Verse.RecipeDef", "products") + "，要求 " + ExpectedProductsReads + "（1.7 实测 2：IL 取列表 + IL 再取一次取 Count）";
            if (CountField(ilk, "Verse.ThingDefCountClass", "thingDef") != 1)
                return "G2481锚点②失败：Kitchen 体内 ldfld ThingDefCountClass::thingDef ≠ 1（1.7 实测 1）";
            if (CountMethod(ilk, "Verse.ThingDef", "get_IsNutritionGivingIngestible", 0) != 1)
                return "G2481锚点②失败：Kitchen 体内 callvirt get_IsNutritionGivingIngestible ≠ 1（1.7 实测 1）";
            if (CountField(ilk, "Verse.ThingDef", "ingestible") != 1)
                return "G2481锚点②失败：Kitchen 体内 ldfld ThingDef::ingestible ≠ 1（1.7 实测 1）";
            if (CountMethod(ilk, "RimWorld.IngestibleProperties", "get_HumanEdible", 0) != 1)
                return "G2481锚点②失败：Kitchen 体内 callvirt get_HumanEdible ≠ 1（1.7 实测 1）";
            if (CountLdcR4(ilk, KitMultiplier) != 1)
                return "G2481锚点②失败：Kitchen 体内 ldc.r4 28 ≠ 1（1.7 实测 1）";

            if (Targets().Length != 2) return "G2481锚点②失败：Targets() 必须恰好 2 个目标方法";

            // ── 锚点③：预计算要用的成员必须都在 + 枚举字面量必须对得上 ───────
            if (AccessTools.Field(typeof(RimWorld.JoyGiverDef), "countsForRecRoom") == null)
                return "G2481锚点③失败：RimWorld.JoyGiverDef::countsForRecRoom 解析不到";
            if (AccessTools.Field(typeof(RimWorld.JoyGiverDef), "thingDefs") == null)
                return "G2481锚点③失败：RimWorld.JoyGiverDef::thingDefs 解析不到";
            if (AccessTools.Field(typeof(RimWorld.DesignationCategoryDefOf), "Production") == null)
                return "G2481锚点③失败：RimWorld.DesignationCategoryDefOf::Production 解析不到";
            if (AccessTools.Field(typeof(Verse.ThingDef), "category") == null)
                return "G2481锚点③失败：Verse.ThingDef::category 解析不到";
            if (AccessTools.Method(typeof(Verse.ThingDef), "get_AllRecipes", new Type[0], null) == null)
                return "G2481锚点③失败：Verse.ThingDef::get_AllRecipes 解析不到";
            if (AccessTools.Field(typeof(Verse.RecipeDef), "products") == null)
                return "G2481锚点③失败：Verse.RecipeDef::products 解析不到";
            if (AccessTools.Field(typeof(Verse.ThingDefCountClass), "thingDef") == null)
                return "G2481锚点③失败：Verse.ThingDefCountClass::thingDef 解析不到";
            if (AccessTools.Method(typeof(Verse.ThingDef), "get_IsNutritionGivingIngestible", new Type[0], null) == null)
                return "G2481锚点③失败：Verse.ThingDef::get_IsNutritionGivingIngestible 解析不到";
            if (AccessTools.Field(typeof(Verse.ThingDef), "ingestible") == null)
                return "G2481锚点③失败：Verse.ThingDef::ingestible 解析不到";
            if (AccessTools.Method(typeof(RimWorld.IngestibleProperties), "get_HumanEdible", new Type[0], null) == null)
                return "G2481锚点③失败：RimWorld.IngestibleProperties::get_HumanEdible 解析不到";
            // ⚠ 用局部变量承载枚举值：直接写 (int)ThingCategory.Building != 3 会被编译器常量折叠
            //   ⇒ 判定恒假 ⇒ return 变不可达 ⇒ CS0162（/warnaserror+ 下即失败）。
            int buildingCategory = (int)ThingCategory.Building;
            if (buildingCategory != 3)
                return "G2481锚点③失败：ThingCategory.Building 的枚举值变成 " + buildingCategory + " 了（1.7 实测 3，与原版 IL 的 ldc.i4.3 对应）";

            // ── 负对照①：编造的成员名必须解析不到（不是「同名不同参」）─────────
            string[] fakes = new string[] {
                "RimWorld.RoomRoleWorker_RecRoom::GetScoreZZZ2481",
                "RimWorld.RoomRoleWorker_Kitchen::GetScoreZZZ2481b"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0], null) != null)
                    return "G2481负对照失败：编造方法 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            // ── 负对照②：同一套计数器在别的 worker 上必须返回 0 ─────────────
            MethodInfo neg = AccessTools.Method(typeof(RimWorld.RoomRoleWorker_Laboratory), "GetScore",
                new Type[] { typeof(Room) }, null);
            if (neg == null) return "G2481负对照失败：RoomRoleWorker_Laboratory::GetScore 解析不到";
            List<CodeInstruction> nil = Insns(neg);
            if (nil == null) return "G2481负对照失败：Laboratory::GetScore 的 IL 解码失败";
            if (nil.Count != NegLabInsnCount)
                return "G2481负对照失败：Laboratory::GetScore 指令条数=" + nil.Count + "，要求 " + NegLabInsnCount + "（1.7 实测 42）";
            if (CountField(nil, "RimWorld.JoyGiverDef", "countsForRecRoom") != 0)
                return "G2481负对照失败：Laboratory::GetScore 体内竟然读了 countsForRecRoom（计数器恒真）";
            if (CountMethod(nil, "Verse.DefDatabase`1", "get_AllDefsListForReading", 0) != 0)
                return "G2481负对照失败：Laboratory::GetScore 体内竟然调了 get_AllDefsListForReading（计数器恒真）";
            if (CountMethod(nil, "Verse.ThingDef", "get_AllRecipes", 0) != 0)
                return "G2481负对照失败：Laboratory::GetScore 体内竟然调了 get_AllRecipes（计数器恒真）";

            return null;
        }

        /// <summary>两个 worker 目标方法的共性形态检查。</summary>
        private static string ShapeCheck(MethodInfo mi, string tag)
        {
            if (mi.DeclaringType == null || !mi.DeclaringType.Name.StartsWith("RoomRoleWorker_", StringComparison.Ordinal))
                return tag + " 目标方法的 DeclaringType 是 " + (mi.DeclaringType == null ? "?" : mi.DeclaringType.FullName);
            if (!mi.IsPublic) return tag + "::GetScore 不再是 public";
            if (!mi.IsVirtual) return tag + "::GetScore 不再是 virtual，补丁可能挂错层";
            if (mi.IsStatic) return tag + "::GetScore 变成静态了";
            if (mi.ReturnType != typeof(float))
                return tag + "::GetScore 返回类型变成 " + mi.ReturnType.FullName + " 了（__result 类型会错）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Room))
                return tag + "::GetScore 的形参不再是单个 Room";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                return tag + " 目标方法所属模块是 " + (mi.Module == null ? "?" : mi.Module.Name);
            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsMethodOf(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (DeclTypeName(mb) != type) return false;
            return true;
        }

        /// <summary>
        /// 声明类型的**泛型定义**全名。
        /// ⚠ 泛型类型的 FullName **带类型实参**（Verse.DefDatabase`1[[RimWorld.JoyGiverDef, ...]]），
        ///   直接跟 "Verse.DefDatabase`1" 比字符串**恒不相等** ⇒ 计数器恒返 0（第一版实现曾栽在这里）。
        /// </summary>
        private static string DeclTypeName(MethodBase mb)
        {
            if (mb == null || mb.DeclaringType == null) return "?";
            Type d = mb.DeclaringType;
            if (d.IsGenericType)
            {
                try { d = d.GetGenericTypeDefinition(); }
                catch (Exception) { }
            }
            return d.FullName;
        }

        private static int CountMethod(List<CodeInstruction> il, string type, string name, int paramCount)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (!IsMethodOf(il[i], type, name)) continue;
                ParameterInfo[] ps;
                try { ps = (il[i].operand as MethodBase).GetParameters(); }
                catch (Exception) { continue; }
                if (ps == null) continue;
                if (ps.Length != paramCount) continue;
                n++;
            }
            return n;
        }

        private static int CountField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda && il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        /// <summary>
        
        
        
        
        /// </summary>
        private static int CountLdcI4(List<CodeInstruction> il, int value)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                OpCode oc = il[i].opcode;
                int v;
                if (oc == OpCodes.Ldc_I4)
                {
                    if (il[i].operand is int iv) v = iv;
                    else if (il[i].operand is sbyte sb) v = sb;
                    else continue;
                }
                else if (oc == OpCodes.Ldc_I4_S)
                {
                    if (il[i].operand is int iv2) v = iv2;
                    else if (il[i].operand is sbyte sb2) v = sb2;
                    else continue;
                }
                else if (oc == OpCodes.Ldc_I4_0) v = 0;
                else if (oc == OpCodes.Ldc_I4_1) v = 1;
                else if (oc == OpCodes.Ldc_I4_2) v = 2;
                else if (oc == OpCodes.Ldc_I4_3) v = 3;
                else if (oc == OpCodes.Ldc_I4_4) v = 4;
                else if (oc == OpCodes.Ldc_I4_5) v = 5;
                else if (oc == OpCodes.Ldc_I4_6) v = 6;
                else if (oc == OpCodes.Ldc_I4_7) v = 7;
                else if (oc == OpCodes.Ldc_I4_8) v = 8;
                else continue;
                if (v == value) n++;
            }
            return n;
        }

        
        private static int CountLdcR4(List<CodeInstruction> il, float value)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldc_R4) continue;
                if (il[i].operand is float && (float)il[i].operand == value) n++;
            }
            return n;
        }

        /// <summary>IL 读数（Harmony 3.0：AccessTools 没有 GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2481_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static void Clear()
        {
            hits = misses = faults = 0;
            recCountingDefs = null;
            recDefsGen = -1;
            foodMemo = null;
            foodDefsGen = -1;
        }

        public static string Report()
        {
            return "G2481 命中=" + hits + "｜未命中(自有)=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " recDefs=" + (recCountingDefs == null ? -1 : recCountingDefs.Count)
                 + " foodMemo=" + (foodMemo == null ? -1 : foodMemo.Count)
                 + " targets=" + Targets().Length;
        }
    }
}
