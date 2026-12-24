



//
// ══ 一、本模块消除的成本（条目 G17-008 原文逐字）══
// 「StatExtension.GetStatValue 默认 cacheStaleAfterTicks=-1，StatWorker.GetValue 在该值下直接跳过 temporaryStatCache 读取
//   （只在显式传入正数时才读缓存），无条件走 GetValueUnfinalized+FinalizeValue 完整管线（statBases、offsets、quality、
//   postProcess、StatPart 链）；Wealth 的 thing.MarketValue、Cleanliness 的 thing.GetStatValue(Cleanliness)、Beauty 的 GetBeauty
//   全部走此无缓存路径，房间每次重算对每件物品重复整段管线计算。」
//



//   解码器自证：types=16329 methods_total=74302 decoded=73323 instructions_total=2,220,658

//                方法操作数分母=444,636；正对照 get_Room=181 / RegenerateVacuumOverlay=2 均非零；
//                负对照两个编造名精确返 0；两次全程序集扫描字节完全一致。
//
// ▓【成本本体 · 房间统计面上的「物级全管线求值」三处入口，逐条 IL 实读】──
//   ① `RimWorld.StatExtension::GetStatValue(Verse.Thing, RimWorld.StatDef, bool, int)` = **7 条指令**



//   ② `Verse.Thing::get_MarketValue()` = **6 条指令**


//      ⇒ **Wealth worker**（`RoomStatWorker_Wealth::GetScore` 68 条）逐个 Building/Plant 调它。
//   ③ `RimWorld.RoomStatWorker_Cleanliness::GetScore(Room)` = **85 条指令**



//   ④ `RimWorld.BeautyUtility::CellBeauty(IntVec3, Map, HashSet<Thing>)` = **150 条指令**



//
// ▓【被跳过的管线本体（命中时不执行）】──
//   `RimWorld.StatWorker::GetValue(Thing, bool, int)` = **89 条指令**：



//   `RimWorld.StatWorker::GetValueUnfinalized(StatRequest, bool)` = **1083 条指令**（statBases/offsets/quality/StatPart 全链）
//   `RimWorld.StatWorker::FinalizeValue(StatRequest, float&, bool)` = **128 条指令**（postProcess 曲线 + 因子 + 取整 + 夹取）

//
// ▓【★ 前提订正（IL + XML + 反射三方取证）——「缓存写入永不读回」在房间统计面上不成立】──
//   `RimWorld.StatWorker::SetCacheability(bool immutable)` = **15 条指令**：


//   ⇒ **temporaryStatCache 只在 `StatDef.cacheable == true` 时才被创建**；否则该字段恒为 null，

//   而 `StatDef.cacheable` 的**默认值是 false**（反射实测 `new RimWorld.StatDef().cacheable == False`），

//     （MaxHitPoints / Mass / Comfort / Nutrition / Insulation_Cold / PsychicSensitivity(+Offset) /
//       BedRestEffectiveness / MentalBreakThreshold / ComfyTemperatureMin / ComfyTemperatureMax /
//       MaxNutrition / MaxFlightTime）——


//     房间统计面上真实存在的、可被消除的成本**只有一项**：物级全管线求值的**重复**。
//   ⇒ 因此本模块**自带**同 tick 记忆（而不是去「打开」游戏自带的缓存 —— 那个缓存压根不存在）。
//
// ▓【重复从哪来 —— 区级面 ⇒ 跨房间重复】──

//   把 **每个 district 的全部 region** 都塞进共享 `tmpRegions`（**没有** `region.Room == this` 的过滤）。

//      `ListerThings.AllThings`）拿到的因此是**整个区（district）里所有房间的物件**，不只是本房间的。


//      这正是条目原文说的「房间每次重算对每件物品重复整段管线计算」。
//
// ══ 三、机制 ══

//   作用域：`Verse.Room::UpdateRoomStatsAndRole()` 进入时开、退出时关（用 **Finalizer** 关，
//           原体抛异常也恰好关一次 ⇒ 作用域永不泄漏）。

//   命中 ⇒ 写 `__result` 并 **return false** ⇒ `GetValueUnfinalized`(1083) + `FinalizeValue`(128) **整段不执行**。
//   未命中 / 守卫不过 / 任何异常 ⇒ **return true** 放行原实现（绝不吐默认值）。
//   ⚠ **作用域之外本模块完全透明**：记忆只在「正在做房间统计重算」时被查与被写，

//   ⚠ **记忆窗口 = 1 个游戏 tick**（用 `Find.TickManager.TicksGame` 判定，tick 一变整表清空）。


//     `StatExtension::GetStatValue` 全部 534 个调用点里 MINUS1=508 / POSITIVE=12 / DYNAMIC=14），
//     本模块对房间统计面只用 **1 tick**。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在
//    「房间脏 → Room.GetStat → Room.UpdateRoomStatsAndRole → RoomStatWorker_*.GetScore
//      → （thing.MarketValue / thing.GetStatValue(Cleanliness) / CellBeauty→thing.GetBeauty）

//    这条路径上。本模块的挂载目标 `StatExtension.GetStatValue` **就在这条路径上**（三处入口全部汇到它），

// ── R2（逐路径点名）：该条点名 **4** 个成员，逐条核对：
//    ① `RimWorld.StatWorker::GetValue(StatRequest, bool)`（35 条）—— 它由 `GetValue(Thing,bool,int)` 在

//    ② `RimWorld.StatExtension::GetStatValue(Thing, StatDef, bool, int)`（7 条）—— **本模块的挂载目标本体**；
//       命中时它只做一次字典查表并返回记忆值 ⇒ 成本从「进管线」变成「查表」。
//    ③ `RimWorld.StatWorker::FinalizeValue(StatRequest, float&, bool)`（128 条）—— 命中时**整段不执行** ⇒ 被消除。


//       —— 命中时它调用的那条 GetStatValue 变成查表 ⇒ 其**主导成本**被消除。
//    ⇒ 4 个点名成员**全部**落在被消除的路径上 ⇒ **全覆盖**。


//       **没有 Thing 实参、不经本模块的挂载目标**；但条目原文把本条点名面写的是
//       「**物级**全管线求值」（原文：「与 005 同源成本（物级全管线求值）」），
//       逐格地形常量那一半属 D4.6-G06-006 / G05-006 的点名面，**不在本条** ⇒ 本条全覆盖判定不受影响。
// ── R3（安全阀）：① 记忆表容量上限 4096 条，超限整表清空并计数；② 作用域未开 / 模块未 Active /

//      ⇒ 一律放行原实现；③ 任何异常 ⇒ catch 内 return true 放行原实现；④ 原体抛异常 ⇒ 后缀**不**记账
//      （绝不用半成品结果覆盖记忆）；⑤ 作用域用 Finalizer 关 ⇒ 原体抛异常时作用域也关得上，绝不泄漏。
// ── R4（生效性闸）：本机制的窗口是**「同 tick」**，不是「等 N tick 后再看」那种窗口；
//      生效性另有**结构证明**：`Room::get_Regions`（41 条）把**整个 district 的全部 region** 装进

//      ⇒ **同一 tick 内第二个房间重算时，记忆必然命中**（Validate 锚点④钉住这个前提仍在）。
//      ⇒ 窗口（1 tick）与 1.7 的节奏常量解耦：命中与否取决于「同 tick 内是否有第二个房间重算」，
//         **不取决于**任何固定的 tick/帧间隔 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」形态。
//
// ══ 五、行为差异面（逐字，供核对）══
//   **作用域之外逐位无差异** —— 记忆只在「正在做房间统计重算」时被查与被写；

//   **作用域之内**：同一个 (StatDef, 物件) 在**同一游戏 tick 内**的第二次及以后的求值，直接沿用第一次的结果。


//     ① `MarketValue` —— `StatWorker_MarketValue::GetValueUnfinalized`（138 条）的输入是
//        `IFixedBaseMarketValue::get_BaseMarketValue`、`Thing::get_StyleSourcePrecept`、
//        `CalculatedBaseMarketValue` 与 `ThingComp::GetStatOffset/GetStatFactor`；
//        **IL 内没有任何 `HitPoints` / `get_HP` 引用** ⇒ 建筑被打伤**不改变** MarketValue。
//     ② `Beauty` —— 输入是 `BeautyRelevant`、`EverHaulable`、`IgnoreStoredThingsBeauty`、品质/材料 ⇒ 同一 tick 内不变。
//     ③ `Cleanliness` —— def 级常量 + 物件自身状态 ⇒ 同一 tick 内不变。

//        **10~300 tick** 的复用窗口（见上文实读），本模块只用 **1 tick** ⇒ 比游戏自身的容忍度**更保守**。
//     真正会改变这些值的事件（建造/拆除/品质变化/换材料）都会**生成或销毁物件**，
//     而物件的生成/销毁会**置脏房间**（`Room::Notify_ContainedThingSpawnedOrDespawned`）⇒ 下一次重算在**下一个 tick**。
//   ⚠ 跨 tick 一律重算（tick 变即整表清空）⇒ **不存在跨 tick 的过期答案**。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2462", "房间统计重算内同一 (stat, 物件) 的全管线求值同 tick 记忆（消除跨房间重复的物级 stat 全管线求值）", 2, HostGen.V17)]
    public static class G2462
    {
        public static ModuleState State;
        public const string ContractId = "G2462.D4.6.roomstat-stat-memo.v1";

        public static string ContractDescription =
            "覆盖条目：G17-008（类型=问题）\n" +
            "   —— 该条**全覆盖**：成本整段被本模块消除，记「已修复」。\n" +
            "   该条点名的「房间统计内每物每格全管线重算且缓存写入永不读回」这一段成本\n" +
            "   房间每次重算都要把**区内每件物件**的 Beauty / Cleanliness / MarketValue 三个 stat\n" +
            "   走一遍完整管线（statBases + offsets + quality + postProcess + StatPart 链）；\n" +
            "   同一 tick 内若有 N 个房间重算，同一批物件的这条管线就被跑 N 遍。\n" +
            "机制：**房间统计重算作用域内的「同 tick 同 (stat, 物件) 记忆」**。\n" +
            "   作用域 = 一次 Verse.Room::UpdateRoomStatsAndRole（用 Finalizer 关，原体抛异常也关得上）；\n" +
            "   记忆键 = (StatDef 实例, 物件 实例)，值 = 该 stat 的求值结果；tick 一变整表清空（窗口 = 1 tick）。\n" +
            "   命中 ⇒ 写 __result 并 return false ⇒ StatWorker.GetValueUnfinalized(1083 条) +\n" +
            "   FinalizeValue(128 条) 整段不执行；未命中/守卫不过/任何异常一律放行原实现。\n" +
            "   作用域之外本模块完全透明 ⇒ 房间统计面之外的 stat 求值逐位不变。\n" +
            "1.7 IL 实读读数（宿主 Assembly-CSharp.dll = 1.7  sha256=69cf3559…940d4，当场实算）\n" +
            "   成本入口三处逐字相同：(thing, stat, applyPostProcess=true, cacheStaleAfterTicks=-1)\n" +
            "     · Verse.Thing::get_MarketValue = 6 条（IL true / IL -1 / IL 调 GetStatValue）\n" +
            "     · RoomStatWorker_Cleanliness::GetScore = 85 条（IL Cleanliness / IL true / IL -1）\n" +
            "     · BeautyUtility::CellBeauty = ... 条 → Verse.Thing::GetBeauty = 19 条（IL true / IL -1）\n" +
            "   被跳过的管线本体：StatWorker::GetValue(Thing,bool,int) = 89 条、GetValueUnfinalized = 1083 条、FinalizeValue = 128 条。\n" +
            "   重复面来源：Room::get_Regions = 41 条，把**整个 district 的全部 region** 装进 tmpRegions（无 room 过滤）\n" +
            "   ⇒ ContainedAndAdjacentThings = 区级面 ⇒ 每个房间重算都重算全区物件 ⇒ 同 tick 内 N 个房间 = N 遍。\n" +
            "★ 前提订正（IL + XML + 反射三方取证）：temporaryStatCache **只在 StatDef.cacheable==true 时才被创建**\n" +
            "   （SetCacheability 15 条：IL ldfld cacheable / IL brfalse / IL stfld temporaryStatCache），\n" +
            "   而 StatDef.cacheable **默认 false**（反射实测 new StatDef.cacheable == False），\n" +
            "   游戏 XML 里只有 13 个 stat 显式 <cacheable>true</cacheable>，**Beauty / BeautyOutdoors / Cleanliness /\n" +
            "   MarketValue 一个都不在其中** ⇒ 房间统计面上**连游戏自带的缓存都不存在**（不是「写了不读」，是「没有缓存」）。\n" +
            "   ⇒ 「缓存写入永不读回」这半句在房间统计面上无对应物；本条真实存在且可消除的成本**只有物级全管线求值的重复**\n" +
            "   ⇒ 本模块自带同 tick 记忆来消除它 ⇒ 点名的 4 个成员全部落在被消除的路径上 ⇒ 全覆盖。\n" +
            "R1：成本只发生在「房间脏 → Room.GetStat → Room.UpdateRoomStatsAndRole → RoomStatWorker::GetScore →\n" +
            "   StatExtension.GetStatValue(thing, stat, true, -1) → StatWorker.GetValue → GetValueUnfinalized + FinalizeValue」\n" +
            "   这条路径上；本模块的挂载目标 StatExtension.GetStatValue 就在这条路径上（三个 stat worker 入口全部汇到它）。\n" +
            "R2：逐路径点名 4 个成员 —— ① StatWorker::GetValue(StatRequest,bool)（35 条）命中时不执行；\n" +
            "   ② StatExtension::GetStatValue(Thing,StatDef,bool,int)（7 条）= 挂载目标本体，命中时退化为一次查表；\n" +
            "   ③ StatWorker::FinalizeValue（128 条）命中时不执行；④ Verse.Thing::GetBeauty（19 条）其主导成本被消除。\n" +
            "   逐格的地形抽象 stat（StatExtension::GetStatValueAbstract）不在本条点名面（属 D4.6-G06-006 / G05-006）。\n" +
            "R3：安全阀 —— 记忆表上限 4096 条超限整表清空；作用域未开 / 模块未 Active / applyPostProcess==false /\n" +
            "   cacheStaleAfterTicks!=-1 / stat 或 thing 为 null / 取不到 TickManager ⇒ 一律放行原实现；\n" +
            "   任何异常 ⇒ catch 内 return true 放行；原体抛异常 ⇒ 后缀不记账；作用域用 Finalizer 关 ⇒ 永不泄漏。\n" +
            "R4：本机制窗口是「同 tick」而非「等 N tick」，生效性有结构证明（get_Regions 的区级面 ⇒ 同 tick 第二个房间必然命中）；\n" +
            "   命中与否不取决于任何固定 tick/帧间隔 ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的形态。\n" +
            "⚠ 唯一偏差点/行为差异面：作用域之外**逐位无差异**（记忆只在房间统计重算中被查与被写）。\n" +
            "   作用域之内：同一 (StatDef, 物件) 在**同一 tick 内**的第二次及以后求值沿用第一次的结果。\n" +
            "   逐条查过三个 stat 的输入：MarketValue（StatWorker_MarketValue 138 条）只读 BaseMarketValue /\n" +
            "   StyleSourcePrecept / CalculatedBaseMarketValue / ThingComp 的 offset+factor，**IL 内无任何 HitPoints/get_HP 引用**\n" +
            "   ⇒ 建筑被打伤不改变 MarketValue；Beauty 只读 BeautyRelevant/品质/材料；Cleanliness 是 def 级常量 + 物件自身状态。\n" +
            "   ⇒ 三者在一个 tick 内实质不变；且**游戏自己**对 13 个 cacheable stat 用的是 **10~... tick** 复用窗口\n" +
            "   （534 个 GetStatValue 调用点实测分类：MINUS1=508 / POSITIVE=12 / DYNAMIC=14），本模块只用 **1 tick** ⇒ 更保守。\n" +
            "   跨 tick 一律重算（tick 变即整表清空）⇒ 不存在跨 tick 的过期答案。\n" +
            "挂载目标：RimWorld.StatExtension::GetStatValue(Thing,StatDef,bool,int)（prefix 命中写 __result 并 return false +\n" +
            "      同靶 postfix 仅在原体真跑完且未抛异常时记账）\n" +
            "同靶说明（2026-10-20）：本模块承载条目 G17-008 的终态为已修复；同靶伙伴 G2471 / G2482 / G2493。\n" +
            "  共享目标 = Verse.Room::UpdateRoomStatsAndRole（宿主 Verse.Room、0 参、实例、void）—— 四个模块挂在同一个 MethodBase 上。\n" +
            "  各自分工：本模块 = 运行期前缀开「同 tick 同 (StatDef,物件) 记忆」作用域 + Finalizer 关作用域；\n" +
            "    G2471 = 运行期前缀 + Finalizer 的 passDepth 作用域（__state 守卫）与社交图记忆；G2482 = 打补丁期把 LINQ 分配换成同宽自有方法的转译；\n" +
            "    G2493 = 运行期前缀 + Finalizer 的「单次重算只重建一次物件清单」窗口。\n" +
            "  写集互不重叠：四者各有各的静态计数器与各自的记忆表；本模块的写集 = 自己的 scopeDepth + 自己的 (StatDef,Thing) 记忆表，\n" +
            "    与伙伴的 passDepth / epoch / LINQ 转译面完全分离。\n" +
            "  组合实测（2026-10-20 在 1.7 真程序集上实测）：四模块同装后各自 Validate 全 PASS，\n" +
            "    该靶指令数 65 / codeSize 198 前后不变；RimLean.Gate.CrossModuleConflict 逐对比对时本模块与三个伙伴的 6 个配对\n" +
            "    全部命中 Core.cs 的共存豁免登记行（豁免命中计数逐次 +1）⇒ 同装互不阻断。\n" +
            "      + Verse.Room::UpdateRoomStatsAndRole（prefix 开作用域 / Finalizer 关作用域）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2462.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（319）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 318;

        private static long hits, misses, faults, overflows, scopeOpens;

        // ── 作用域（一次房间统计重算）──────────────────────────────
        [ThreadStatic] private static int depth;

        // ── 同 tick 记忆 ───────────────────────────────────────────
        private const int CapEntries = 4096;
        private static readonly Dictionary<RimWorld.StatDef, Dictionary<Thing, float>> Memo
            = new Dictionary<RimWorld.StatDef, Dictionary<Thing, float>>(8);
        private static int memoTick = int.MinValue;
        private static int memoEntries;

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static Thing pendingThing;
        [ThreadStatic] private static RimWorld.StatDef pendingStat;
        [ThreadStatic] private static int pendingTick;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type statExtType, roomType;
        private static MethodBase mGetStatValue, mUpdateRoomStatsAndRole;
        private static bool resolved;

        
        private const int GetStatValueInsns = 7;
        private const int UpdateRoomStatsAndRoleInsns = 65;
        private const int StatWorkerGetValueInsns = 89;
        private const int GetValueUnfinalizedInsns = 1083;
        private const int FinalizeValueInsns = 128;
        private const int RoomGetRegionsInsns = 41;
        private const int ContainedAndAdjacentThingsInsns = 58;
        private const int ThingGetMarketValueInsns = 6;
        private const int CleanlinessWorkerInsns = 85;
        private const int BeautyWorkerInsns = 92;
        private const int WealthWorkerInsns = 68;
        private const int CellBeautyInsns = 150;

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mGetStatValue != null) list.Add(mGetStatValue);
            if (mUpdateRoomStatsAndRole != null) list.Add(mUpdateRoomStatsAndRole);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                statExtType = AccessTools.TypeByName("RimWorld.StatExtension");
                roomType = AccessTools.TypeByName("Verse.Room");
                if (statExtType != null)
                {
                    MethodBase mb = AccessTools.Method(statExtType, "GetStatValue",
                        new Type[] { typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int) }, null);
                    // ⚠⚠ Harmony 3.0 的 AccessTools.Method 在**参数类型不符**时仍可能返回同名方法
                    //   ⇒ 必须自己核对签名，对不上就当作「没解析到」。
                    if (mb != null && SigMatches(mb, typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int)))
                        mGetStatValue = mb;
                }
                if (roomType != null)
                {
                    MethodBase mb = AccessTools.Method(roomType, "UpdateRoomStatsAndRole", Type.EmptyTypes, null);
                    if (mb != null && SigMatches(mb))
                        mUpdateRoomStatsAndRole = mb;
                }
            }
            catch (Exception)
            {
                mGetStatValue = null;
                mUpdateRoomStatsAndRole = null;
            }
        }

        /// <summary>参数类型**逐个**核对（不靠名字、不靠 Harmony 的匹配结果）。</summary>
        private static bool SigMatches(MethodBase m, params Type[] args)
        {
            if (m == null) return false;
            ParameterInfo[] ps;
            try { ps = m.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G2462", e); return false; }
            if (ps.Length != args.Length) return false;
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].ParameterType != args[i]) return false;
            return true;
        }

        // ══ 记忆本体：StatExtension::GetStatValue ══════════════════════════════

        /// <summary>
        
        /// 未命中 / 守卫不过 / 任何异常 ⇒ return true，让原实现照跑。
        
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.StatExtension), "GetStatValue",
            new Type[] { typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int) })]
        [HarmonyPrefix]
        private static bool Prefix(Thing thing, RimWorld.StatDef stat, bool applyPostProcess,
                                   int cacheStaleAfterTicks, ref float __result, out int __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = 0;
            pendingValid = false;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (depth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 只在「正在做房间统计重算」时接管
            if (!applyPostProcess) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 只接管走完整后处理的那一档
            if (cacheStaleAfterTicks != -1) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 只接管「完全旁路缓存」的那一档
            if (thing == null || stat == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                int tick = CurrentTick();
                if (tick < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 取不到新鲜度凭据 ⇒ 放行
                EnsureTick(tick);
                Dictionary<Thing, float> inner;
                float v;
                if (Memo.TryGetValue(stat, out inner) && inner.TryGetValue(thing, out v))
                {
                    __result = v;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;     // 标记「本次是跳体」⇒ 后缀不再记账
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                pendingValid = true;
                pendingThing = thing;
                pendingStat = stat;
                pendingTick = tick;
                return true;
            }
            catch (Exception)
            {
                faults++;
                pendingValid = false;
                return true;            // fail-safe：宁可多重算一次，绝不给过期值
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPatch(typeof(RimWorld.StatExtension), "GetStatValue",
            new Type[] { typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int) })]
        [HarmonyPostfix]
        private static void Postfix(float __result, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (depth <= 0) return;
                EnsureTick(pendingTick);
                if (memoEntries >= CapEntries) { Memo.Clear(); memoEntries = 0; overflows++; }
                Dictionary<Thing, float> inner;
                if (!Memo.TryGetValue(pendingStat, out inner))
                {
                    inner = new Dictionary<Thing, float>(64);
                    Memo[pendingStat] = inner;
                }
                if (inner.ContainsKey(pendingThing)) { inner[pendingThing] = __result; return; }
                inner[pendingThing] = __result;
                memoEntries++;
            }
            catch (Exception) { faults++; }
        }

        // ══ 作用域：Room::UpdateRoomStatsAndRole ═════════════════════════════

        [HarmonyPatch(typeof(Room), "UpdateRoomStatsAndRole", new Type[0])]
        [HarmonyPrefix]
        private static void ScopePrefix(out int __state)
        {
            __state = 1;
            depth++;
            scopeOpens++;
        }

        /// ⚠ 只在 Finalizer 里关作用域：Harmony 生成的包装是
        
        ///   ⇒ Finalizer **成功与失败路径都恰好执行一次**。若 Postfix 与 Finalizer 都关，会双减。
        [HarmonyPatch(typeof(Room), "UpdateRoomStatsAndRole", new Type[0])]
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            if (__state != 0)
            {
                depth--;
                if (depth < 0) depth = 0;
            }
            return __exception;   // ★ 原样回传，绝不吞异常
        }

        // ── 小工具 ──────────────────────────────────────────────────
        private static int CurrentTick()
        {
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) return -1;
                return tm.TicksGame;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>tick 一变 ⇒ 整表清空（记忆窗口 = 1 tick）。</summary>
        private static void EnsureTick(int tick)
        {
            if (tick == memoTick) return;
            Memo.Clear();
            memoEntries = 0;
            memoTick = tick;
        }

        public static void Clear()
        {
            Memo.Clear();
            memoEntries = 0;
            memoTick = int.MinValue;
            pendingValid = false;
            pendingThing = null;
            pendingStat = null;
        }

        // ── 锚点断言 ────────────────────────────────────────────────
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2462要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2462宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (statExtType == null) return "G2462原 RimWorld.StatExtension 类型解析不到";
            if (roomType == null) return "G2462原 Verse.Room 类型解析不到";
            if (mGetStatValue == null) return "G2462原 StatExtension.GetStatValue(Thing,StatDef,bool,int) 解析不到";
            if (mUpdateRoomStatsAndRole == null) return "G2462原 Room.UpdateRoomStatsAndRole() 解析不到";

            // 锚点①：GetStatValue 命中数必须**恰为 1**（同名的别的重载不算命中）
            int hit1 = CountOverload(statExtType, "GetStatValue",
                typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int));
            if (hit1 != 1)
                return "G2462锚点①失败：StatExtension.GetStatValue(Thing,StatDef,bool,int) 命中数=" + hit1 + "，要求恰为 1";
            MethodInfo gsv = mGetStatValue as MethodInfo;
            if (gsv == null) return "G2462锚点①失败：GetStatValue 不是 MethodInfo";
            if (!gsv.IsStatic) return "G2462锚点①失败：GetStatValue 不再是静态方法";
            if (gsv.ReturnType != typeof(float))
                return "G2462锚点①失败：GetStatValue 返回值类型变成 " + gsv.ReturnType.FullName;
            string[] wantNames = new string[] { "thing", "stat", "applyPostProcess", "cacheStaleAfterTicks" };
            ParameterInfo[] gp = gsv.GetParameters();
            for (int i = 0; i < wantNames.Length; i++)
                if (gp[i].Name != wantNames[i])
                    return "G2462锚点①失败：GetStatValue 参数[" + i + "] 名变成 '" + gp[i].Name + "'，要求 " + wantNames[i];
            if (gsv.Module == null || gsv.Module.Name != "Assembly-CSharp.dll")
                return "G2462锚点①失败：GetStatValue 所属模块是 " + (gsv.Module == null ? "(null)" : gsv.Module.Name);

            // 锚点②：UpdateRoomStatsAndRole 命中数必须恰为 1
            int hit2 = CountOverload(roomType, "UpdateRoomStatsAndRole");
            if (hit2 != 1)
                return "G2462锚点②失败：Room.UpdateRoomStatsAndRole() 命中数=" + hit2 + "，要求恰为 1";
            MethodInfo urs = mUpdateRoomStatsAndRole as MethodInfo;
            if (urs == null) return "G2462锚点②失败：UpdateRoomStatsAndRole 不是 MethodInfo";
            if (urs.IsStatic) return "G2462锚点②失败：UpdateRoomStatsAndRole 不再是实例方法";
            if (urs.ReturnType != typeof(void))
                return "G2462锚点②失败：UpdateRoomStatsAndRole 返回值类型变成 " + urs.ReturnType.FullName;

            
            int n1 = InsnCount(mGetStatValue);
            if (n1 != GetStatValueInsns)
                return "G2462锚点③失败：StatExtension.GetStatValue 指令数=" + n1 + "，要求 " + GetStatValueInsns;
            int n2 = InsnCount(mUpdateRoomStatsAndRole);
            if (n2 != UpdateRoomStatsAndRoleInsns)
                return "G2462锚点③失败：Room.UpdateRoomStatsAndRole 指令数=" + n2 + "，要求 " + UpdateRoomStatsAndRoleInsns;
            MethodBase swGetValue = AccessTools.Method(AccessTools.TypeByName("RimWorld.StatWorker"), "GetValue",
                new Type[] { typeof(Thing), typeof(bool), typeof(int) }, null);
            if (swGetValue == null || !SigMatches(swGetValue, typeof(Thing), typeof(bool), typeof(int)))
                return "G2462锚点③失败：StatWorker.GetValue(Thing,bool,int) 解析不到";
            int n3 = InsnCount(swGetValue);
            if (n3 != StatWorkerGetValueInsns)
                return "G2462锚点③失败：StatWorker.GetValue(Thing,bool,int) 指令数=" + n3 + "，要求 " + StatWorkerGetValueInsns;

            // 锚点④：★ 成本本体与「重复面来源」仍在（否则本模块会退化成静默空转 ⇒ Block）
            //   ④-a 三处房间统计入口仍汇到 StatExtension::GetStatValue
            int c1 = CountCallOn(mGetStatValue, "RimWorld.StatWorker", "GetValue", 3);
            if (c1 != 1)
                return "G2462锚点④失败：GetStatValue 内 StatWorker.GetValue 调用数=" + c1 + "，要求 1（成本本体已变）";
            MethodBase mkt = AccessTools.Method(AccessTools.TypeByName("Verse.Thing"), "get_MarketValue", Type.EmptyTypes, null);
            if (mkt == null) return "G2462锚点④失败：Verse.Thing.get_MarketValue 解析不到";
            int n4 = InsnCount(mkt);
            if (n4 != ThingGetMarketValueInsns)
                return "G2462锚点④失败：Thing.get_MarketValue 指令数=" + n4 + "，要求 " + ThingGetMarketValueInsns;
            int c2 = CountCallOn(mkt, "RimWorld.StatExtension", "GetStatValue", 4);
            if (c2 != 1)
                return "G2462锚点④失败：Thing.get_MarketValue 内 GetStatValue 调用数=" + c2 + "，要求 1（Wealth 入口已变）";
            MethodBase clw = AccessTools.Method(AccessTools.TypeByName("RimWorld.RoomStatWorker_Cleanliness"),
                "GetScore", new Type[] { typeof(Room) }, null);
            if (clw == null) return "G2462锚点④失败：RoomStatWorker_Cleanliness.GetScore 解析不到";
            int n5 = InsnCount(clw);
            if (n5 != CleanlinessWorkerInsns)
                return "G2462锚点④失败：RoomStatWorker_Cleanliness.GetScore 指令数=" + n5 + "，要求 " + CleanlinessWorkerInsns;
            int c3 = CountCallOn(clw, "RimWorld.StatExtension", "GetStatValue", 4);
            if (c3 != 1)
                return "G2462锚点④失败：RoomStatWorker_Cleanliness.GetScore 内 GetStatValue 调用数=" + c3 + "，要求 1（Cleanliness 入口已变）";
            MethodBase blw = AccessTools.Method(AccessTools.TypeByName("RimWorld.RoomStatWorker_Beauty"),
                "GetScore", new Type[] { typeof(Room) }, null);
            if (blw == null) return "G2462锚点④失败：RoomStatWorker_Beauty.GetScore 解析不到";
            int n6 = InsnCount(blw);
            if (n6 != BeautyWorkerInsns)
                return "G2462锚点④失败：RoomStatWorker_Beauty.GetScore 指令数=" + n6 + "，要求 " + BeautyWorkerInsns;
            int c4 = CountCallOn(blw, "RimWorld.BeautyUtility", "CellBeauty", 3);
            
            if (c4 != 2)
                return "G2462锚点④失败：RoomStatWorker_Beauty.GetScore 内 CellBeauty 调用数=" + c4 + "，要求 2（Beauty 入口已变）";
            MethodBase wlw = AccessTools.Method(AccessTools.TypeByName("RimWorld.RoomStatWorker_Wealth"),
                "GetScore", new Type[] { typeof(Room) }, null);
            if (wlw == null) return "G2462锚点④失败：RoomStatWorker_Wealth.GetScore 解析不到";
            int n7 = InsnCount(wlw);
            if (n7 != WealthWorkerInsns)
                return "G2462锚点④失败：RoomStatWorker_Wealth.GetScore 指令数=" + n7 + "，要求 " + WealthWorkerInsns;
            //   ④-b 「区级面」前提仍在：Room.get_Regions 必须仍把整个 district 的 region 装进 tmpRegions
            MethodBase gr = AccessTools.Method(roomType, "get_Regions", Type.EmptyTypes, null);
            if (gr == null) return "G2462锚点④失败：Room.get_Regions 解析不到";
            int n8 = InsnCount(gr);
            if (n8 != RoomGetRegionsInsns)
                return "G2462锚点④失败：Room.get_Regions 指令数=" + n8 + "，要求 " + RoomGetRegionsInsns +
                       "（区级面前提已变 ⇒ 同 tick 跨房间命中面消失，本模块会退化成静默空转）";
            MethodBase caat = AccessTools.Method(roomType, "get_ContainedAndAdjacentThings", Type.EmptyTypes, null);
            if (caat == null) return "G2462锚点④失败：Room.get_ContainedAndAdjacentThings 解析不到";
            int n9 = InsnCount(caat);
            if (n9 != ContainedAndAdjacentThingsInsns)
                return "G2462锚点④失败：Room.get_ContainedAndAdjacentThings 指令数=" + n9 + "，要求 " + ContainedAndAdjacentThingsInsns;
            int c5 = CountCallOn(caat, "Verse.Room", "get_Regions", 0);
            if (c5 != 1)
                return "G2462锚点④失败：Room.get_ContainedAndAdjacentThings 内 get_Regions 调用数=" + c5 + "，要求 1";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）。
            // ⚠ 不拿「同名不同参 ⇒ 解析不到」当负对照（Harmony 3.0 仍会返回同名方法）⇒ 只用**编造的名字**。
            if (AccessTools.TypeByName("RimWorld.StatExtensionZZZ2462") != null)
                return "G2462负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(statExtType, "GetStatValueZZZ2462",
                    new Type[] { typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int) }, null) != null)
                return "G2462负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(roomType, "UpdateRoomStatsAndRoleZZZ2462", Type.EmptyTypes, null) != null)
                return "G2462负对照失败：编造方法名竟然解析到了（判据空转）";
            if (CountOverload(statExtType, "GetStatValueZZZ2462",
                    typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int)) != 0)
                return "G2462负对照失败：编造方法名的命中数不是 0（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        /// <summary>数「同名 + 参数类型逐个相同」的重载个数（= 锚点命中数）。</summary>
        private static int CountOverload(Type t, string name, params Type[] args)
        {
            if (t == null) return 0;
            MethodBase[] ms;
            try { ms = t.GetMethods(AllFlags); } catch (Exception e) { Probe.ReportException(Slot, "G2462", e); return 0; }
            int n = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != name) continue;
                if (!SigMatches(ms[i], args)) continue;
                n++;
            }
            return n;
        }

        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
        private static int CountCallOn(MethodBase m, string typeName, string name, int paramCount)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nCall = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) { nNull++; continue; }
                if (callee.Name != name) continue;
                if (callee.GetParameters().Length != paramCount) continue;
                if (!TypeMatches(callee.DeclaringType, typeName)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        private const BindingFlags AllFlags = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2462_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2462 hits=" + hits + " misses=" + misses + " faults=" + faults + " overflows=" + overflows + " scopeOpens=" + scopeOpens + " memoEntries=" + memoEntries + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2462 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 表满作废=" + overflows + " 作用域开启=" + scopeOpens
                 + " 记忆条数=" + memoEntries + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " scopeOpens=" + scopeOpens
                 + " memoEntries=" + memoEntries + " targets=" + Targets().Length;
        }
    }
}
