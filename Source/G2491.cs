using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 性能条目 D4.6-G06-004：房间 Beauty 统计逐格重复求值地形 def 常量的 stat。
    //
    
    //
    
    //   IL 实读（Assembly-CSharp.dll，1.7）：未知操作码 0、边界越界 0、解码错误 0、
    //   unresolved 全 0；Beauty 的逐格循环在收尾一步对每格查一次地形 stat。
    
    //   两次独立扫描结果相同，正/负对照均符合预期（同种地板时同一 def 常量被求值成百上千次）。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // 逐物 GetBeauty（内部 GetStatValue(thing, Beauty, ignoreCache=true, cacheOffset=-1)）
    //   **不在**本模块范围内：cacheOffset=-1 ⇒ StatWorker::GetValue 的临时缓存被旁路
    
    
    
    //   ⇒ 只属部分覆盖，该条目**不得记「已修复」**，其余部分尚未处理（模块归属仍为 G2491）。
    //
    // 机制：在**一次 RoomStatWorker_Beauty::GetScore 调用窗口内**，
    //   按 (StatDef, 地形 def) 记忆 GetStatValueAbstract 的结果；窗口内同一地形 def 的
    //   第 2 次及以后求值直接返回记忆值。
    //   ⚠ 窗口**只**覆盖房间统计这一条路径：Need_Beauty 侧的 BeautyUtility::AverageBeautyPerceptible
    //   （约 250 格采样，3 个调用点）与 Verse.BeautyDrawer::DrawBeautyAroundMouse
    //   都在窗口之外 ⇒ 原版照跑（需求侧 250 格采样路径不在本条成本主体上）。
    //
    // ★ 等价性论证：
    //   ① 求值对象是 **def 常量**：CellBeauty 里两处 GetStatValueAbstract 的第三参都传 null
    
    //   ② 窗口内世界状态不可能变化：窗口 = 一次 GetScore 调用（同步、无 tick 推进），
    //      且本模块在窗口内只读、不写任何宿主状态；
    //   ③ 返回值逐位相同：命中时写 __result 的值就是原版在同一窗口内算出的同一个值；
    
    
    //   ⑤ 不写宿主状态：只写本模块自己的字典。
    //
    // 安全阀（全部写进 ContractDescription）：
    //   · 生效形态限制：仅在 Verse.RoomStatWorker_Beauty::GetScore 调用窗口内生效。
    //   · 无退避上限 / 无超时 / 无计数门 ⇒ 每次重算都生效。
    //   · 异常路径：窗口用 [HarmonyFinalizer] 收口 ⇒ 窗口不会泄漏；finalizer 原样回传
    //     __exception ⇒ 异常照原样抛出。
    //   · 包裹失败 ⇒ catch 内原样放行（return true）。
    //   · 锚点命中数或指令指纹不符 ⇒ Validate() 返回非 null ⇒ 整模块 Block、永不安装。
    // 生效性判据：本机制**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 不适用（显式写明无窗口）。
    [LeanModule("G2491", "房间 Beauty 逐格重复求值地形 def 常量的 stat ⇒ GetScore 窗口内按 (stat,地形def) 记忆化", 1, HostGen.V17)]
    public static class G2491
    {
        public static ModuleState State;

        public const string ContractId = "G2491.D4.6.beauty-terrain-def-stat-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（D4.6-G06-004）中的一段：\n" +
            "**Beauty 逐格扫描的收尾一步是「查地形 stat」，\n" +
            "而地形是 def 常量 ⇒ 同一房间成百上千格同种地板时，同一个 def 常量被完整求值成百上千次**\n" +
            "（原文：「每格执行 c.GetRoom(map)（regionGrid 查询）、roofGrid.Roofed、\n" +
            "map.thingGrid.ThingsListAt 全列表遍历（逐件判 BeautyRelevant/去重集/GetSlotGroup/\n" +
            "IgnoreStoredThingsBeauty）、对相关物调 Thing.GetBeauty（内部 GetStatValue 全量计算）\n" +
            "最后再查地形 stat」）。\n" +
            "1.7 IL 实读（Assembly-CSharp.dll；逐方法反汇编核对：未知操作码 0、边界越界 0、\n" +
            "  解码错误 0、unresolved 全 0，两次独立扫描结果相同）\n" +
            "  RimWorld.RoomStatWorker_Beauty::GetScore（codeSize=242 / 92 条指令）\n" +
            "    IL callvirt Verse.Room::get_Cells   IL callvirt Verse.Room::get_Map\n" +
            "    IL call RimWorld.BeautyUtility::CellBeauty   IL callvirt Room::get_ContainedAndAdjacentThings\n" +
            "    IL call Verse.RegionAndRoomQuery::GetRoom    IL call RimWorld.BeautyUtility::CellBeauty\n" +
            "  RimWorld.BeautyUtility::CellBeauty（codeSize=377 / 150 条指令）\n" +
            "    IL call Verse.GridsUtility::GetRoom    IL callvirt Verse.RoofGrid::Roofed\n" +
            "    IL callvirt Verse.ThingGrid::ThingsListAt     IL call BeautyUtility::BeautyRelevant\n" +
            "    IL callvirt HashSet`1<Verse.Thing>::Add      IL call StoreUtility::GetSlotGroup\n" +
            "    IL callvirt Verse.Thing::GetBeauty   IL callvirt Verse.TerrainGrid::TerrainAt\n" +
            "    IL call StatExtension::GetStatValueAbstract   IL call StatExtension::GetStatValueAbstract\n" +
            "  RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef)（codeSize=14 / 6 条）\n" +
            "    IL callvirt RimWorld.StatDef::get_Worker    IL callvirt RimWorld.StatWorker::GetValueAbstract\n" +
            "  GetStatValueAbstract 全程序集调用点 = 293；本模块只命中 stuff==null 且 def is Verse.TerrainDef\n" +
            "  且 stat.defName ∈ {Beauty, BeautyOutdoors} 的那部分 ⇒ 其它调用点零影响。\n" +
            "路径核对（看路径不看方法名）：成本实际发生在「一次房间重算 → Beauty worker 逐格扫 →\n" +
            "  CellBeauty 收尾查地形 def 的 stat」这条路径上；本模块的补丁目标\n" +
            "  **RimWorld.StatExtension::GetStatValueAbstract 就在这条路径上**。\n" +
            "逐路径点名：原始条目点名的 5 个 1.7 身份逐条交代 ——\n" +
            "  ① RimWorld.RoomStatWorker_Beauty::GetScore(Room)：其**逐格地形 stat 段**\n" +
            "     （经 CellBeauty 的 IL 实读）**被本模块消除**；其**逐格 GetRoom 查询**\n" +
            "     （CellBeauty 内 IL 实读）、**thingGrid 全列表遍历**（IL 实读）、**邻房可见物二次扫描**\n" +
            "     （GetScore 内 IL 实读）**未被本模块消除**；\n" +
            "  ② RimWorld.BeautyUtility::CellBeauty(IntVec3,Map,HashSet<Thing>)\n" +
            "     其**地形 stat 段**（IL 实读）**被本模块消除**；其余段均\n" +
            "     **未被本模块消除**；\n" +
            "  ③ RimWorld.BeautyUtility::BeautyRelevant(ThingCategory)：**未被本模块消除**\n" +
            "     （它只是一个 15 条指令的类别判定，IL 实读 codeSize=19 / 15 条，**无 stat 求值**\n" +
            "     ⇒ 它承载的是「逐件判类别」这一段，不是 stat 求值那一段）；\n" +
            "  ④ Verse.Thing::GetBeauty(Boolean)：**未被本模块消除** —— 其内部是\n" +
            "     GetStatValue(thing, Beauty/BeautyOutdoors, ignoreCache=true, cacheOffset=-1)\n" +
            "     （IL 实读 ldc.i4.1 / ldc.i4.m1）⇒ cacheOffset=-1 ⇒ StatWorker::GetValue 的\n" +
            "     临时缓存被该参数旁路 ⇒ 逐物全量求值真实存在，且一轮里每件物只被扫一次\n" +
            "     ⇒ 无重复可去重（跨轮缓存会改变原版语义）；\n" +
            "  ⑤ RimWorld.BeautyUtility::AverageBeautyPerceptible(IntVec3,Map)：**未被本模块消除** ——\n" +
            "     它是**需求侧 250 格采样**路径（3 个调用点：CellInspectorDrawer / EnvironmentStatsDrawer /\n" +
            "     Need_Beauty::CurrentInstantBeauty），与房间统计成本路径无关，\n" +
            "     本模块的窗口也**不覆盖**它（窗口 = 房间统计的 GetScore）。\n" +
            "  ⇒ 五条点名路径中**只消除了「逐格地形 def 常量 stat」这一段**，其余各段原样保留\n" +
            "    ⇒ 属**部分覆盖** ⇒ 本条目**不得记「已修复」**，其余部分尚未处理\n" +
            "    （模块列照填 G2491）。\n" +
            "机制：在**一次 RoomStatWorker_Beauty::GetScore 调用窗口内**，\n" +
            "  按 (stat.defName, 地形 def) 记忆 GetStatValueAbstract 的结果；\n" +
            "  窗口内同一 (stat, 地形def) 的第 2 次及以后求值直接返回记忆值。\n" +
            "等价性（逐条有 IL 依据）\n" +
            "  ① 求值对象是 **def 常量**：CellBeauty 两处调用的第三参都传 `ldnull`\n" +
            "     （IL 实读）⇒ 值只由 (def, statDef) 决定，与格子坐标、房间、tick 无关；\n" +
            "  ② 窗口内世界状态不可能变化：窗口 = 一次 GetScore 调用（同步、无 tick 推进），\n" +
            "     且本模块在窗口内只读、不写任何宿主状态；\n" +
            "  ③ 返回值逐位相同：命中时写 __result 的值就是原版在同一窗口内算出的同一个值；\n" +
            "  ④ 作用域严格：只处理 stuff==null 且 def is Verse.TerrainDef 且\n" +
            "     defName ∈ {Beauty, BeautyOutdoors} 的调用 ⇒ 其它调用点零影响；\n" +
            "  ⑤ 不写宿主状态：只写本模块自己的字典。\n" +
            "安全阀：生效形态限制 = 仅在 RoomStatWorker_Beauty::GetScore 调用窗口内生效；\n" +
            "  无退避上限、无超时、无计数门 ⇒ 每次重算都生效；窗口用 [HarmonyFinalizer] 收口\n" +
            "  （原体抛异常时 finalizer 照样执行 ⇒ 窗口不会泄漏；finalizer 原样回传 __exception\n" +
            "  ⇒ 异常照原样抛出，不吞异常）；包裹失败 ⇒ catch 内原样放行（不跳原体）；\n" +
            "  锚点命中数或指令指纹不符 ⇒ Validate 非 null ⇒ 整模块 Block、永不安装。\n" +
            "  ⚠ 本机制**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，\n" +
            "  不存在空转（已显式写明无窗口，不设任何节奏门）。\n" +
            "⚠ 行为差异面（逐字）：**玩家可见结果无任何差异** —— 房间的 Beauty 分数与原版逐位相同\n" +
            "  （同一 (地形def, stat) 在同一窗口内的值是 def 常量，见等价性 ①③）。\n" +
            "  唯一可观察的状态差别是「同一次 GetScore 调用内，同一地形的 stat 不再被重复求值」——\n" +
            "  在 1.7 上不可观察（求值对象是 def 常量）。\n" +
            "  第三方 mod 交互面：若某 mod 在同一次 GetScore 调用窗口内改写了某个地形 def 的 stat 基值\n" +
            "  ⇒ 本模块下窗口内后续同 def 的求值会拿到改写前的值 —— 这是本模块唯一对外差异面，\n" +
            "  已逐条写明；1.7 原版无此路径，若将来版本新增，本模块的锚点断言会先漂移 ⇒ Block。\n" +
            "  ⚠ 需求侧 AverageBeautyPerceptible（约 250 格采样）与 BeautyDrawer 都在窗口之外\n" +
            "  ⇒ 行为与原版完全一致，未被本模块触碰。\n" +
            "补丁目标：RimWorld.StatExtension::GetStatValueAbstract（前缀命中即写 __result 并 return false；\n" +
            "  未命中/守卫不过/异常一律 return true 原样放行）+ 后缀记录结果；\n" +
            "  RimWorld.RoomStatWorker_Beauty::GetScore（前缀开窗口 + finalizer 关窗口，前缀恒 return true）。\n" +
            "\n" +
            "  点名路径里的「逐格地形 def 常量 stat 重复求值」这一段（同种地板 N 格的求值次数 N → 1），\n" +
            "  但**逐格 GetRoom(regionGrid) 查询、thingGrid 全列表遍历、逐物 Thing::GetBeauty 全量 stat 管线、\n" +
            "  以及邻房可见物二次扫描**均未被消除（其中 GetBeauty 的全量求值因 cacheOffset=-1 旁路原版缓存\n" +
            "同靶披露（自查补齐）：本模块承载的条目仅部分覆盖，其余部分尚未处理；同靶伙伴 G2490。\n" +
            "  共享目标 = RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) —— 本次核对发现\n" +
            "    这一对既不在共存豁免清单的锚点靶清单内，也不在 Core.cs 的 CoexistExemptions 登记行内。\n" +
            "  各自分工：本模块 = 房间 Beauty 的 GetScore 窗口内，按 (stat,地形def) 记忆地形 def 常量 stat 的求值结果；\n" +
            "    G2490 = 房间 Wealth / Cleanliness 的 GetScore 窗口内，按 (stat,地形def) 记忆同一族求值结果。\n" +
            "  写集互不重叠：两者的记忆表、深度计数器、命中计数器分属各自的类（各自一份静态字段），\n" +
            "    且记忆键的 stat 名空间互斥（本模块只认 Beauty / BeautyOutdoors，G2490 只认 MarketValue / Cleanliness），\n" +
            "    两者各自的后缀在写自己的记忆表之前都会重新核对同一判别式 ⇒ 一方被跳过的前缀不会污染另一方的记忆表。\n" +
            "  组合实测（在 1.7 真程序集上实测）：两模块同装后各自 Validate 全 PASS；\n" +
            "    但 RimLean.Gate.CrossModuleConflict 逐对比对时两个方向都判 CONFLICT（豁免命中计数不增）\n" +
            "    ⇒ 装载器会拦下后装的那个模块 ⇒ 需补一条共存豁免登记行\n" +
            "    （登记行写入共存豁免清单）。\n" +
            "  而真实存在）⇒ 只属部分覆盖，**不得记「已修复」**，其余部分尚未处理，模块归属仍为 G2491。";

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2491.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ── 计数（不给初值 ⇒ 不生成 .cctor）──
        private static long hits, misses, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号（327）；打点见 PrefixGetStatValueAbstract（Entered=入口 / Fallback=guard假放行原版 / Hit=窗口内记忆命中跳原体 / Miss=窗口外或匹配条件不成立或记忆未命中放行原版；异常catch与Postfix/开窗钩子不计）。
        private const int Slot = 324;
        private static int depth;

        
        private static Dictionary<string, Dictionary<BuildableDef, float>> memo;

        // ── 靶解析 ──
        private static MethodBase mAbstract, mBeauty, mCellBeauty;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (mAbstract != null) list.Add(mAbstract);
            if (mBeauty != null) list.Add(mBeauty);
            return list.ToArray();
        }

        
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mAbstract != null)
                harmony.Patch(mAbstract,
                    prefix: new HarmonyMethod(typeof(G2491).GetMethod(
                        nameof(PrefixGetStatValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2491).GetMethod(
                        nameof(PostfixGetStatValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mBeauty != null)
                harmony.Patch(mBeauty,
                    prefix: new HarmonyMethod(typeof(G2491).GetMethod(
                        nameof(PrefixGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2491).GetMethod(
                        nameof(FinalizeGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // ⚠⚠ 必须用**编译期** typeof（2026-10-19 实测踩到）：AccessTools.TypeByName
                //   在「此刻已加载的程序集」里找类型；Resolve() 可能先于 Assembly-CSharp 被加载。
                Type tExt = typeof(StatExtension);
                Type tBeauty = typeof(RoomStatWorker_Beauty);
                Type tUtil = typeof(BeautyUtility);
                mAbstract = AccessTools.Method(tExt, "GetStatValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(StatDef), typeof(ThingDef) }, null);
                mBeauty = AccessTools.Method(tBeauty, "GetScore", new Type[] { typeof(Room) }, null);
                // 只用于锚点断言（不 patch）：CellBeauty 的形态必须仍然成立。
                mCellBeauty = AccessTools.Method(tUtil, "CellBeauty",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(HashSet<Thing>) }, null);
            }
            catch (Exception)
            {
                mAbstract = null; mBeauty = null; mCellBeauty = null;
            }
        }

        // ── 补丁体 ──
        /// <summary>
        
        /// 未命中 / 窗口外 / 守卫不过 / 任何异常 ⇒ **return true**。
        /// ⚠ 前缀极性约定：命中 = 写 __result + return false；未命中/守卫/catch = return true。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixGetStatValueAbstract(BuildableDef def, StatDef stat, ThingDef stuff, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (depth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 窗口之外 ⇒ 原版照跑
                if (stuff != null) { if (meter) ModuleProbe.Miss(Slot); return true; }            // 只处理 def 常量求值（第三参为 null）
                if (!(def is TerrainDef)) { if (meter) ModuleProbe.Miss(Slot); return true; }        // 只处理地形 def
                if (!IsTargetStat(stat)) { if (meter) ModuleProbe.Miss(Slot); return true; }      
                float v;
                if (TryGet(stat, def, out v))
                {
                    __result = v;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                          // 命中 ⇒ 跳原体的 def 常量求值
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception) { faults++; }
            return true;
        }

        
        [HarmonyPostfix]
        private static void PostfixGetStatValueAbstract(BuildableDef def, StatDef stat, ThingDef stuff, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (depth <= 0) return;
                if (stuff != null) return;
                if (!(def is TerrainDef)) return;
                if (!IsTargetStat(stat)) return;
                Put(stat, def, __result);
            }
            catch (Exception) { faults++; }
        }

        /// <summary>开窗：一次 GetScore = 一个窗口。窗口内记忆表清空。</summary>
        [HarmonyPrefix]
        private static bool PrefixGetScore(Room room, out bool __state)
        {
            __state = false;
            if (!Gate.CanUse(State)) return true;
            try
            {
                depth++;
                Clear();
                __state = true;
            }
            catch (Exception) { faults++; }
            return true;
        }

        /// <summary>
        /// 关窗。用 finalizer：原体抛异常时 finalizer **照样执行** ⇒ 窗口不会泄漏。
        /// ⚠ 原样回传 __exception ⇒ 异常照原样抛出，绝不吞异常。
        /// </summary>
        [HarmonyFinalizer]
        private static Exception FinalizeGetScore(Room room, bool __state, Exception __exception)
        {
            try { if (__state) { if (depth > 0) depth--; Clear(); } }
            catch (Exception) { faults++; }
            return __exception;
        }

        // ── 记忆表小工具 ──
        private static bool IsTargetStat(StatDef stat)
        {
            if (stat == null || stat.defName == null) return false;
            return stat.defName == "Beauty" || stat.defName == "BeautyOutdoors";
        }

        private static void Clear()
        {
            if (memo == null) return;
            foreach (KeyValuePair<string, Dictionary<BuildableDef, float>> kv in memo)
                if (kv.Value != null) kv.Value.Clear();
        }

        private static bool TryGet(StatDef stat, BuildableDef def, out float value)
        {
            value = 0f;
            if (memo == null) return false;
            Dictionary<BuildableDef, float> inner;
            if (!memo.TryGetValue(stat.defName, out inner)) return false;
            if (inner == null) return false;
            return inner.TryGetValue(def, out value);
        }

        private static void Put(StatDef stat, BuildableDef def, float value)
        {
            if (memo == null) memo = new Dictionary<string, Dictionary<BuildableDef, float>>(4);
            Dictionary<BuildableDef, float> inner;
            if (!memo.TryGetValue(stat.defName, out inner) || inner == null)
            {
                inner = new Dictionary<BuildableDef, float>(8);
                memo[stat.defName] = inner;
            }
            inner[def] = value;
        }

        
        private const int AbstractInsns = 6;
        private const int AbstractCodeSize = 14;
        private const int AbstractWorkerGetterCalls = 1;
        private const int AbstractGetValueAbstractCalls = 1;
        private const int BeautyInsns = 92;
        private const int BeautyCodeSize = 242;
        private const int BeautyCellBeautyCalls = 2;
        private const int BeautyContainedCalls = 1;
        private const int BeautyGetMapCalls = 2;
        private const int BeautyGetCellsCalls = 1;
        private const int BeautyGetRoomCalls = 1;
        private const int CellBeautyInsns = 150;
        private const int CellBeautyCodeSize = 377;
        private const int CellBeautyGetStatValueAbstractCalls = 2;
        private const int CellBeautyTerrainAtCalls = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2491要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2491宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mAbstract == null) return "G2491原 RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) 解析不到";
            if (mBeauty == null) return "G2491原 RimWorld.RoomStatWorker_Beauty::GetScore 解析不到";
            if (mCellBeauty == null) return "G2491原 RimWorld.BeautyUtility::CellBeauty(IntVec3,Map,HashSet<Thing>) 解析不到";

            // 锚点①：靶形态
            if (!TypeMatches(mAbstract.DeclaringType, "RimWorld.StatExtension"))
                return "G2491锚点①失败：GetStatValueAbstract 不再属于 RimWorld.StatExtension";
            if (!TypeMatches(mBeauty.DeclaringType, "RimWorld.RoomStatWorker_Beauty"))
                return "G2491锚点①失败：GetScore 不再属于 RimWorld.RoomStatWorker_Beauty";
            if (!TypeMatches(mCellBeauty.DeclaringType, "RimWorld.BeautyUtility"))
                return "G2491锚点①失败：CellBeauty 不再属于 RimWorld.BeautyUtility";
            if (mAbstract.Module == null || mAbstract.Module.Name != "Assembly-CSharp.dll")
                return "G2491锚点①失败：靶方法所属模块是 " + (mAbstract.Module == null ? "(null)" : mAbstract.Module.Name);
            // ★ 靶参数面必须逐位对上（Harmony 3.0 的 AccessTools.Method 参数类型不符时仍会返回同名方法）
            ParameterInfo[] aps = mAbstract.GetParameters();
            if (aps.Length != 3 || aps[0].ParameterType != typeof(BuildableDef) ||
                aps[1].ParameterType != typeof(StatDef) || aps[2].ParameterType != typeof(ThingDef))
                return "G2491锚点①失败：GetStatValueAbstract 的参数面不再是 (BuildableDef,StatDef,ThingDef)";
            ParameterInfo[] bps = mCellBeauty.GetParameters();
            if (bps.Length != 3 || bps[0].ParameterType != typeof(IntVec3) ||
                bps[1].ParameterType != typeof(Map) || bps[2].ParameterType != typeof(HashSet<Thing>))
                return "G2491锚点①失败：CellBeauty 的参数面不再是 (IntVec3,Map,HashSet<Thing>)";

            
            int n = InsnCount(mAbstract);
            if (n != AbstractInsns)
                return "G2491锚点②失败：GetStatValueAbstract 指令数=" + n + "，要求 " + AbstractInsns;
            int cs = CodeSize(mAbstract);
            if (cs != AbstractCodeSize)
                return "G2491锚点②失败：GetStatValueAbstract codeSize=" + cs + "，要求 " + AbstractCodeSize;
            n = InsnCount(mBeauty);
            if (n != BeautyInsns)
                return "G2491锚点②失败：RoomStatWorker_Beauty::GetScore 指令数=" + n + "，要求 " + BeautyInsns;
            cs = CodeSize(mBeauty);
            if (cs != BeautyCodeSize)
                return "G2491锚点②失败：RoomStatWorker_Beauty::GetScore codeSize=" + cs + "，要求 " + BeautyCodeSize;
            n = InsnCount(mCellBeauty);
            if (n != CellBeautyInsns)
                return "G2491锚点②失败：BeautyUtility::CellBeauty 指令数=" + n + "，要求 " + CellBeautyInsns;
            cs = CodeSize(mCellBeauty);
            if (cs != CellBeautyCodeSize)
                return "G2491锚点②失败：BeautyUtility::CellBeauty codeSize=" + cs + "，要求 " + CellBeautyCodeSize;

            // 锚点③：成本结构特征（缺一即成本结构已变）
            int c = CountCall(mAbstract, "RimWorld.StatDef", "get_Worker", 0);
            if (c != AbstractWorkerGetterCalls)
                return "G2491锚点③失败：GetStatValueAbstract 体内 StatDef::get_Worker 调用数=" + c + "，要求 " + AbstractWorkerGetterCalls;
            c = CountCall(mAbstract, "RimWorld.StatWorker", "GetValueAbstract", 2);
            if (c != AbstractGetValueAbstractCalls)
                return "G2491锚点③失败：GetStatValueAbstract 体内 StatWorker::GetValueAbstract 调用数=" + c + "，要求 " + AbstractGetValueAbstractCalls;
            c = CountCall(mBeauty, "RimWorld.BeautyUtility", "CellBeauty", 3);
            if (c != BeautyCellBeautyCalls)
                return "G2491锚点③失败：Beauty::GetScore 体内 CellBeauty 调用数=" + c + "，要求 " + BeautyCellBeautyCalls;
            c = CountCall(mBeauty, "Verse.Room", "get_ContainedAndAdjacentThings", 0);
            if (c != BeautyContainedCalls)
                return "G2491锚点③失败：Beauty::GetScore 体内 get_ContainedAndAdjacentThings 调用数=" + c + "，要求 " + BeautyContainedCalls;
            c = CountCall(mBeauty, "Verse.Room", "get_Map", 0);
            if (c != BeautyGetMapCalls)
                return "G2491锚点③失败：Beauty::GetScore 体内 Room::get_Map 调用数=" + c + "，要求 " + BeautyGetMapCalls;
            c = CountCall(mBeauty, "Verse.Room", "get_Cells", 0);
            if (c != BeautyGetCellsCalls)
                return "G2491锚点③失败：Beauty::GetScore 体内 Room::get_Cells 调用数=" + c + "，要求 " + BeautyGetCellsCalls;
            c = CountCall(mBeauty, "Verse.RegionAndRoomQuery", "GetRoom", 2);
            if (c != BeautyGetRoomCalls)
                return "G2491锚点③失败：Beauty::GetScore 体内 RegionAndRoomQuery::GetRoom 调用数=" + c + "，要求 " + BeautyGetRoomCalls;
            c = CountCall(mCellBeauty, "RimWorld.StatExtension", "GetStatValueAbstract", 3);
            if (c != CellBeautyGetStatValueAbstractCalls)
                return "G2491锚点③失败：CellBeauty 体内 GetStatValueAbstract 调用数=" + c + "，要求 " + CellBeautyGetStatValueAbstractCalls;
            c = CountCall(mCellBeauty, "Verse.TerrainGrid", "TerrainAt", 1);
            if (c != CellBeautyTerrainAtCalls)
                return "G2491锚点③失败：CellBeauty 体内 TerrainGrid::TerrainAt 调用数=" + c + "，要求 " + CellBeautyTerrainAtCalls;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (typeof(BeautyUtility).GetNestedType("<CellBeautyZZZ2491>d__99",
                                           BindingFlags.NonPublic | BindingFlags.Public) != null)
                return "G2491负对照失败：编造嵌套类型解析到了（判据空转）";
            if (SafeMethod(mAbstract.DeclaringType, "GetStatValueAbstractZZZ2491", new Type[0]) != null)
                return "G2491负对照失败：编造方法名竟然解析到了（判据空转）";
            if (SafeMethod(mAbstract.DeclaringType, "GetStatValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(StatDef), typeof(AbilityDef) }) != null)
                return "G2491负对照失败：第三参换成 AbilityDef 的重载竟然解析到了（签名面变了）";
            if (SafeMethod(mCellBeauty.DeclaringType, "CellBeautyZZZ2491", new Type[0]) != null)
                return "G2491负对照失败：编造的 CellBeauty 名竟然解析到了（判据空转）";

            return null;
        }

        /// <summary>负对照用的安全解析：解析不到或抛异常都算「没解析到」（判据不许空转 ⇒ 抛异常即不合格）。</summary>
        private static MethodBase SafeMethod(Type t, string name, Type[] ps)
        {
            try { return AccessTools.Method(t, name, ps, null); }
            catch (Exception) { return null; }
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        private static int CodeSize(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return -1;
                byte[] bytes = b.GetILAsByteArray();
                return bytes == null ? -1 : bytes.Length;
            }
            catch (Exception) { return -1; }
        }

        private static int CountCall(MethodBase m, string typeName, string name, int paramCount)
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
            if (nCall == 0 || nNull != 0) return -1;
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
                DynamicMethod dm = new DynamicMethod("g2491_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2491 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜窗口深=" + depth + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2491 命中=" + hits + "  未命中=" + misses + "  故障=" + faults +
                   "  窗口深=" + depth + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults +
                   " depth=" + depth + " targets=" + Targets().Length;
        }
    }
}
