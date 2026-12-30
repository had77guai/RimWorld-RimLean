using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 性能条目 D4.6-G06-006：房间统计 worker 逐格重复求值地形 def 常量的 stat。
    //
    
    //   RoomStatWorker_Wealth 的逐格循环对每格调 GridsUtility::GetTerrain(cell, room.Map)
    //   再调 StatExtension::GetStatValueAbstract(MarketValue, null)；
    //   RoomStatWorker_Cleanliness 的逐格循环对每格调 GetStatValueAbstract(Cleanliness, null)。
    
    //   同种地板时，同一个 def 常量被完整求值成百上千次。
    //
    
    //   IL 实读（Assembly-CSharp.dll，1.7）：未知操作码 0、边界越界 0、解码错误 0、
    //   unresolved 全 0；Wealth / Cleanliness 两个 worker 的逐格循环都对每格查一次地形 stat。
    
    //   两次独立扫描结果相同，正/负对照均符合预期（同种地板时同一 def 常量被求值成百上千次）。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    //     （同一轮重算里每件 thing 只被访问一次 ⇒ 无重复可去重；跨轮缓存则改变原版语义）。
    
    //     仍**未被消除** ⇒ 只属部分覆盖，该条目**不得记「已修复」**，其余部分尚未处理
    //     （模块列照填 G2490）。
    //
    // 机制：在**一次 RoomStatWorker_Wealth/Cleanliness::GetScore 调用窗口内**，
    //   按 (StatDef, 地形 def) 记忆 GetStatValueAbstract 的结果；窗口内同一地形 def 的
    //   第 2 次及以后求值直接返回记忆值。窗口外（Beauty 路径、Need_Beauty 采样路径、
    //   其它 293 个 GetStatValueAbstract 调用点）一律原版照跑。
    //
    // ★ 等价性论证：
    //   ① 求值对象是 **def 常量**：GetStatValueAbstract(BuildableDef, StatDef, null) 的第三参为 null
    
    //      ⇒ 值只由 (def, statDef) 决定，与格子坐标、房间、tick 无关；
    //   ② 窗口内世界状态不可能变化：窗口 = 一次 GetScore 调用（同步、无 tick 推进），
    //      且本模块在窗口内**只读**（不写任何宿主状态）；
    //   ③ 返回值逐位相同：命中时写 __result 的值就是原版在同一窗口内算出的同一个值
    
    
    
    //   ⑤ 不写宿主状态：只写本模块自己的字典。
    //
    // 安全阀（全部写进 ContractDescription）：
    //   · 生效形态限制：仅在 Verse.RoomStatWorker_Wealth/Cleanliness::GetScore 调用窗口内生效。
    //   · 无退避上限 / 无超时 / 无计数门 ⇒ 每次重算都生效。
    //   · 异常路径：窗口用 [HarmonyFinalizer] 收口（原体抛异常时 finalizer 照样执行）
    //     ⇒ 窗口不会泄漏到窗口之外；finalizer 原样回传 __exception ⇒ 异常照原样抛出。
    //   · 包裹失败 ⇒ catch 内原样放行（return true），保留原版求值。
    //   · 锚点命中数或指令指纹不符 ⇒ Validate() 返回非 null ⇒ 整模块 Block、永不安装。
    // 生效性判据：本机制**不含**任何时间窗 / 节奏门 / 计数门 —— 判据与运行节奏
    
    //   完全解耦 ⇒ 不适用。显式写明「无窗口」。
    [LeanModule("G2490", "房间 Wealth/Cleanliness 逐格重复求值地形 def 常量的 stat ⇒ GetScore 窗口内按 (stat,地形def) 记忆化", 2, HostGen.V17)]
    public static class G2490
    {
        public static ModuleState State;

        public const string ContractId = "G2490.D4.6.terrain-def-stat-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（D4.6-G06-006）中的一段：\n" +
            "**地形是 def 常量，却被 Wealth / Cleanliness\n" +
            "两个 stat worker 在逐格循环里对每一格各完整求值一遍**（原文：「且地形 stat 为 def 常量\n" +
            "却无按 def 的记忆化——同一格地形在单次重算内被 Wealth 与 Cleanliness 两个 worker 各完整\n" +
            "求值一遍，数千格同种地板时重复率接近 100%」）。\n" +
            "1.7 IL 实读（Assembly-CSharp.dll；逐方法反汇编核对：未知操作码 0、边界越界 0、\n" +
            "  解码错误 0、unresolved 全 0，两次独立扫描结果相同）\n" +
            "  RimWorld.RoomStatWorker_Wealth::GetScore（codeSize=159 / 68 条指令）\n" +
            "    IL callvirt Verse.Thing::get_MarketValue   IL callvirt Verse.Room::get_Map\n" +
            "    IL call Verse.GridsUtility::GetTerrain      IL ldsfld StatDefOf::MarketValue\n" +
            "    IL ldnull                                   IL call StatExtension::GetStatValueAbstract\n" +
            "  RimWorld.RoomStatWorker_Cleanliness::GetScore（codeSize=202 / 85 条指令）\n" +
            "    IL call StatExtension::GetStatValue          IL callvirt Verse.Room::get_Map\n" +
            "    IL call Verse.GridsUtility::GetTerrain       IL ldsfld StatDefOf::Cleanliness\n" +
            "    IL call StatExtension::GetStatValueAbstract\n" +
            "  RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef)（codeSize=14 / 6 条）\n" +
            "    IL callvirt RimWorld.StatDef::get_Worker    IL callvirt RimWorld.StatWorker::GetValueAbstract\n" +
            "  GetStatValueAbstract 全程序集调用点 = 293；其中本模块只命中 stuff==null 且 def is Verse.TerrainDef\n" +
            "  且 stat.defName ∈ {MarketValue, Cleanliness} 的那部分 ⇒ 其它调用点零影响。\n" +
            "路径核对（看路径不看方法名）：成本实际发生在「一次房间重算 → Wealth/Cleanliness 的逐格循环 →\n" +
            "  每格一次 GetStatValueAbstract(地形def, stat)」这条路径上；本模块的补丁目标\n" +
            "  **RimWorld.StatExtension::GetStatValueAbstract 就在这条路径上**（不是挂了个名字像的成员）。\n" +
            "逐路径点名：原始条目点名的 6 个 1.7 身份是 RoomStatWorker_Wealth 全成员(2) /\n" +
            "  RoomStatWorker_Cleanliness 全成员(2) / StatExtension::GetStatValue(Thing,StatDef,bool,int32) /\n" +
            "  Verse.Thing::get_MarketValue。逐条交代\n" +
            "  ① RoomStatWorker_Wealth 全成员(2)：GetScore 的**逐格地形 stat 段**（IL 实读）\n" +
            "     **被本模块消除**（同种地板 N 格 ⇒ N 次求值变 1 次）；其**逐件 MarketValue 段**\n" +
            "     **未被本模块消除**；\n" +
            "  ② RoomStatWorker_Cleanliness 全成员(2)：GetScore 的**逐格地形 stat 段**（IL 实读）\n" +
            "     **被本模块消除**；其**逐件 Cleanliness 段**未被本模块消除；\n" +
            "  ③ StatExtension::GetStatValue(Thing,StatDef,bool,int32)：**未被本模块消除** ——\n" +
            "     Verse.Thing::get_MarketValue 传 cacheOffset=-1（IL ldc.i4.m1）⇒\n" +
            "     StatWorker::GetValue 的临时缓存查表被该参数的 `cacheOffset==-1` 旁路跳过\n" +
            "     ⇒ 逐件全量求值真实存在且不可安全消除（同一轮每件 thing 只访问一次 ⇒ 无重复可去重；\n" +
            "     跨轮缓存会改变原版语义）；\n" +
            "  ④ Verse.Thing::get_MarketValue：**未被本模块消除**（同 ③）。\n" +
            "  ⇒ 四条点名路径中**只消除了「逐格地形 def 常量 stat」这一段**，其余三段（逐件全量 stat\n" +
            "    管线）原样保留 ⇒ 属**部分覆盖** ⇒ 本条目**不得记「已修复」**，\n" +
            "    其余部分尚未处理（模块归属仍为 G2490）。\n" +
            "机制：在**一次 RoomStatWorker_Wealth/Cleanliness::GetScore 调用窗口内**，\n" +
            "  按 (stat.defName, 地形 def) 记忆 GetStatValueAbstract 的结果；\n" +
            "  窗口内同一 (stat, 地形def) 的第 2 次及以后求值直接返回记忆值。\n" +
            "等价性（逐条有 IL 依据）\n" +
            "  ① 求值对象是 **def 常量**：两个 worker 的第三参都传 `ldnull`（IL 实读）\n" +
            "     ⇒ 值只由 (def, statDef) 决定，与格子坐标、房间、tick 无关；\n" +
            "  ② 窗口内世界状态不可能变化：窗口 = 一次 GetScore 调用（同步、无 tick 推进），\n" +
            "     且本模块在窗口内只读、不写任何宿主状态；\n" +
            "  ③ 返回值逐位相同：命中时写 __result 的值就是原版在同一窗口内对同一 (def,stat)\n" +
            "     多次求值必然相同的那个值；\n" +
            "  ④ 作用域严格：只处理 stuff==null 且 def is Verse.TerrainDef 且 defName ∈ {MarketValue, Cleanliness}\n" +
            "     的调用 ⇒ GetStatValueAbstract 的另 293 个调用点零影响；\n" +
            "  ⑤ 不写宿主状态：只写本模块自己的两个字典。\n" +
            "安全阀：生效形态限制 = 仅在 Wealth/Cleanliness 的 GetScore 调用窗口内生效；\n" +
            "  无退避上限、无超时、无计数门 ⇒ 每次重算都生效；窗口用 [HarmonyFinalizer] 收口\n" +
            "  （原体抛异常时 finalizer 照样执行 ⇒ 窗口不会泄漏；finalizer 原样回传 __exception\n" +
            "  ⇒ 异常照原样抛出，不吞异常）；包裹失败 ⇒ catch 内原样放行（不跳原体）；\n" +
            "  锚点命中数或指令指纹不符 ⇒ Validate 非 null ⇒ 整模块 Block、永不安装。\n" +
            "  ⚠ 本机制**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，\n" +
            "  不存在空转（已显式写明无窗口，不设任何节奏门）。\n" +
            "⚠ 行为差异面（逐字）：**玩家可见结果无任何差异** —— 房间的 Wealth / Cleanliness 分数\n" +
            "  与原版逐位相同（同一 (地形def, stat) 在同一窗口内的值是 def 常量，见等价性 ①③）。\n" +
            "  唯一可观察的状态差别是「同一次 GetScore 调用内，同一地形的 stat 不再被重复求值」——\n" +
            "  在 1.7 上不可观察（求值对象是 def 常量）。\n" +
            "  第三方 mod 交互面：若某 mod 改写了某个地形 def 的 stat 基值（StatDef.baseValue /\n" +
            "  statBases）**并且**在同一次 GetScore 调用窗口内改写 ⇒ 本模块下窗口内后续同 def 的求值\n" +
            "  会拿到改写前的值 —— 这是本模块唯一对外差异面，已逐条写明；1.7 原版无此路径\n" +
            "  （GetStatValueAbstract 的入参是 def 且第三参为 null ⇒ 其取值路径不读可变宿主状态），\n" +
            "  若将来版本新增，本模块的锚点断言会先漂移 ⇒ Block。\n" +
            "补丁目标：RimWorld.StatExtension::GetStatValueAbstract（前缀命中即写 __result 并 return false；\n" +
            "  未命中/守卫不过/异常一律 return true 原样放行）+ 后缀记录结果；\n" +
            "  RimWorld.RoomStatWorker_Wealth::GetScore / RoomStatWorker_Cleanliness::GetScore\n" +
            "  （前缀开窗口 + finalizer 关窗口，前缀恒 return true）。\n" +
            "\n" +
            "  点名路径里的「逐格地形 def 常量 stat 重复求值」这一段（同种地板 N 格的求值次数 N → 1），\n" +
            "  但**逐件 thing 的 MarketValue / GetStatValue 全量 stat 管线未被消除**\n" +
            "  （Verse.Thing::get_MarketValue 传 cacheOffset=-1 ⇒ 原版缓存被旁路，且同一轮内每件 thing\n" +
            "  只被访问一次 ⇒ 无重复可去重）⇒ 只属部分覆盖，**不得记「已修复」**，其余部分尚未处理，\n" +
            "同靶披露（自查补齐）：本模块承载的条目仅部分覆盖，其余部分尚未处理；同靶伙伴 G2491。\n" +
            "  共享目标 = RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) —— 本次核对发现\n" +
            "    这一对既不在共存豁免清单的锚点靶清单内，也不在 Core.cs 的 CoexistExemptions 登记行内。\n" +
            "  各自分工：本模块 = 房间 Wealth / Cleanliness 的 GetScore 窗口内，按 (stat,地形def) 记忆地形 def 常量 stat 的求值结果；\n" +
            "    G2491 = 房间 Beauty 的 GetScore 窗口内，按 (stat,地形def) 记忆同一族求值结果。\n" +
            "  写集互不重叠：两者的记忆表、深度计数器、命中计数器分属各自的类（各自一份静态字段），\n" +
            "    且记忆键的 stat 名空间互斥（本模块只认 MarketValue / Cleanliness，G2491 只认 Beauty / BeautyOutdoors），\n" +
            "    两者各自的后缀在写自己的记忆表之前都会重新核对同一判别式 ⇒ 一方被跳过的前缀不会污染另一方的记忆表。\n" +
            "  组合实测（在 1.7 真程序集上实测）：两模块同装后各自 Validate 全 PASS；\n" +
            "    但 RimLean.Gate.CrossModuleConflict 逐对比对时两个方向都判 CONFLICT（豁免命中计数不增）\n" +
            "    ⇒ 装载器会拦下后装的那个模块 ⇒ 需补一条共存豁免登记行\n" +
            "    （登记行写入共存豁免清单）。\n" +
            "  模块列照填 G2490。";

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2490.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ── 计数（不给初值 ⇒ 不生成 .cctor）──
        private static long hits, misses, faults;

        // ★ RimLean 特敏探针：Slot=manifest行号（326）；打点见 PrefixGetStatValueAbstract（Entered=入口 / Fallback=guard假放行原版 / Hit=窗口内记忆命中跳原体 / Miss=窗口外或匹配条件不成立或记忆未命中放行原版；异常catch与Postfix/开窗钩子不计）。
        private const int Slot = 323;
        private static int depth;

        
        private static Dictionary<string, Dictionary<BuildableDef, float>> memo;

        // ── 靶解析 ──
        private static MethodBase mAbstract, mWealth, mCleanliness;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(3);
            if (mAbstract != null) list.Add(mAbstract);
            if (mWealth != null) list.Add(mWealth);
            if (mCleanliness != null) list.Add(mCleanliness);
            return list.ToArray();
        }

        
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mAbstract != null)
                harmony.Patch(mAbstract,
                    prefix: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(PrefixGetStatValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(PostfixGetStatValueAbstract),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mWealth != null)
                harmony.Patch(mWealth,
                    prefix: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(PrefixGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(FinalizeGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mCleanliness != null)
                harmony.Patch(mCleanliness,
                    prefix: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(PrefixGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2490).GetMethod(
                        nameof(FinalizeGetScore),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // ⚠⚠ 必须用**编译期** typeof（2026-10-19 实测踩到）：
                //   AccessTools.TypeByName 在「此刻已加载的程序集」里找类型；
                //   本模块的 Resolve() 可能先于 Assembly-CSharp 被加载 ⇒ 第一个 TypeByName 返 null。
                Type tExt = typeof(StatExtension);
                Type tWealth = typeof(RoomStatWorker_Wealth);
                Type tClean = typeof(RoomStatWorker_Cleanliness);
                mAbstract = AccessTools.Method(tExt, "GetStatValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(StatDef), typeof(ThingDef) }, null);
                mWealth = AccessTools.Method(tWealth, "GetScore", new Type[] { typeof(Room) }, null);
                mCleanliness = AccessTools.Method(tClean, "GetScore", new Type[] { typeof(Room) }, null);
            }
            catch (Exception)
            {
                mAbstract = null; mWealth = null; mCleanliness = null;
            }
        }

        // ── 补丁体 ──
        /// <summary>
        
        /// 未命中 / 窗口外 / 守卫不过 / 任何异常 ⇒ **return true**（原版照跑）。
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
            try
            {
                if (__state) { if (depth > 0) depth--; Clear(); }
            }
            catch (Exception) { faults++; }
            return __exception;
        }

        // ── 记忆表小工具 ──
        private static bool IsTargetStat(StatDef stat)
        {
            if (stat == null || stat.defName == null) return false;
            return stat.defName == "MarketValue" || stat.defName == "Cleanliness";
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
        private const int WealthInsns = 68;
        private const int WealthCodeSize = 159;
        private const int WealthGetTerrainCalls = 1;
        private const int WealthGetStatValueAbstractCalls = 1;
        private const int WealthMarketValueCalls = 1;
        private const int CleanInsns = 85;
        private const int CleanCodeSize = 202;
        private const int CleanGetTerrainCalls = 1;
        private const int CleanGetStatValueAbstractCalls = 1;
        private const int CleanGetStatValueCalls = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2490要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2490宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mAbstract == null) return "G2490原 RimWorld.StatExtension::GetStatValueAbstract(BuildableDef,StatDef,ThingDef) 解析不到";
            if (mWealth == null) return "G2490原 RimWorld.RoomStatWorker_Wealth::GetScore 解析不到";
            if (mCleanliness == null) return "G2490原 RimWorld.RoomStatWorker_Cleanliness::GetScore 解析不到";

            // 锚点①：靶形态
            if (!TypeMatches(mAbstract.DeclaringType, "RimWorld.StatExtension"))
                return "G2490锚点①失败：GetStatValueAbstract 不再属于 RimWorld.StatExtension";
            if (!TypeMatches(mWealth.DeclaringType, "RimWorld.RoomStatWorker_Wealth"))
                return "G2490锚点①失败：GetScore 不再属于 RimWorld.RoomStatWorker_Wealth";
            if (!TypeMatches(mCleanliness.DeclaringType, "RimWorld.RoomStatWorker_Cleanliness"))
                return "G2490锚点①失败：GetScore 不再属于 RimWorld.RoomStatWorker_Cleanliness";
            if (mAbstract.Module == null || mAbstract.Module.Name != "Assembly-CSharp.dll")
                return "G2490锚点①失败：靶方法所属模块是 " + (mAbstract.Module == null ? "(null)" : mAbstract.Module.Name);
            // ★ 靶参数面必须逐位对上（Harmony 3.0 的 AccessTools.Method 参数类型不符时仍会返回同名方法）
            ParameterInfo[] aps = mAbstract.GetParameters();
            if (aps.Length != 3 || aps[0].ParameterType != typeof(BuildableDef) ||
                aps[1].ParameterType != typeof(StatDef) || aps[2].ParameterType != typeof(ThingDef))
                return "G2490锚点①失败：GetStatValueAbstract 的参数面不再是 (BuildableDef,StatDef,ThingDef)";

            
            int n = InsnCount(mAbstract);
            if (n != AbstractInsns)
                return "G2490锚点②失败：GetStatValueAbstract 指令数=" + n + "，要求 " + AbstractInsns;
            int cs = CodeSize(mAbstract);
            if (cs != AbstractCodeSize)
                return "G2490锚点②失败：GetStatValueAbstract codeSize=" + cs + "，要求 " + AbstractCodeSize;
            n = InsnCount(mWealth);
            if (n != WealthInsns)
                return "G2490锚点②失败：RoomStatWorker_Wealth::GetScore 指令数=" + n + "，要求 " + WealthInsns;
            cs = CodeSize(mWealth);
            if (cs != WealthCodeSize)
                return "G2490锚点②失败：RoomStatWorker_Wealth::GetScore codeSize=" + cs + "，要求 " + WealthCodeSize;
            n = InsnCount(mCleanliness);
            if (n != CleanInsns)
                return "G2490锚点②失败：RoomStatWorker_Cleanliness::GetScore 指令数=" + n + "，要求 " + CleanInsns;
            cs = CodeSize(mCleanliness);
            if (cs != CleanCodeSize)
                return "G2490锚点②失败：RoomStatWorker_Cleanliness::GetScore codeSize=" + cs + "，要求 " + CleanCodeSize;

            // 锚点③：成本结构特征（缺一即成本结构已变）
            int c = CountCall(mAbstract, "RimWorld.StatDef", "get_Worker", 0);
            if (c != AbstractWorkerGetterCalls)
                return "G2490锚点③失败：GetStatValueAbstract 体内 StatDef::get_Worker 调用数=" + c + "，要求 " + AbstractWorkerGetterCalls;
            c = CountCall(mAbstract, "RimWorld.StatWorker", "GetValueAbstract", 2);
            if (c != AbstractGetValueAbstractCalls)
                return "G2490锚点③失败：GetStatValueAbstract 体内 StatWorker::GetValueAbstract 调用数=" + c + "，要求 " + AbstractGetValueAbstractCalls;
            c = CountCall(mWealth, "Verse.GridsUtility", "GetTerrain", 2);
            if (c != WealthGetTerrainCalls)
                return "G2490锚点③失败：Wealth::GetScore 体内 GridsUtility::GetTerrain 调用数=" + c + "，要求 " + WealthGetTerrainCalls;
            c = CountCall(mWealth, "RimWorld.StatExtension", "GetStatValueAbstract", 3);
            if (c != WealthGetStatValueAbstractCalls)
                return "G2490锚点③失败：Wealth::GetScore 体内 GetStatValueAbstract 调用数=" + c + "，要求 " + WealthGetStatValueAbstractCalls;
            c = CountCall(mWealth, "Verse.Thing", "get_MarketValue", 0);
            if (c != WealthMarketValueCalls)
                return "G2490锚点③失败：Wealth::GetScore 体内 Thing::get_MarketValue 调用数=" + c + "，要求 " + WealthMarketValueCalls;
            c = CountCall(mCleanliness, "Verse.GridsUtility", "GetTerrain", 2);
            if (c != CleanGetTerrainCalls)
                return "G2490锚点③失败：Cleanliness::GetScore 体内 GridsUtility::GetTerrain 调用数=" + c + "，要求 " + CleanGetTerrainCalls;
            c = CountCall(mCleanliness, "RimWorld.StatExtension", "GetStatValueAbstract", 3);
            if (c != CleanGetStatValueAbstractCalls)
                return "G2490锚点③失败：Cleanliness::GetScore 体内 GetStatValueAbstract 调用数=" + c + "，要求 " + CleanGetStatValueAbstractCalls;
            c = CountCall(mCleanliness, "RimWorld.StatExtension", "GetStatValue", 4);
            if (c != CleanGetStatValueCalls)
                return "G2490锚点③失败：Cleanliness::GetScore 体内 GetStatValue 调用数=" + c + "，要求 " + CleanGetStatValueCalls;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (typeof(StatExtension).GetNestedType("<GetStatValueAbstractZZZ2490>d__99",
                                           BindingFlags.NonPublic | BindingFlags.Public) != null)
                return "G2490负对照失败：编造嵌套类型解析到了（判据空转）";
            if (SafeMethod(mAbstract.DeclaringType, "GetStatValueAbstractZZZ2490", new Type[0]) != null)
                return "G2490负对照失败：编造方法名竟然解析到了（判据空转）";
            if (SafeMethod(mAbstract.DeclaringType, "GetStatValueAbstract",
                    new Type[] { typeof(BuildableDef), typeof(StatDef), typeof(AbilityDef) }) != null)
                return "G2490负对照失败：第三参换成 AbilityDef 的重载竟然解析到了（签名面变了）";
            if (SafeMethod(mWealth.DeclaringType, "GetScoreZZZ2490", new Type[] { typeof(Room) }) != null)
                return "G2490负对照失败：编造的 GetScore 名竟然解析到了（判据空转）";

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
                DynamicMethod dm = new DynamicMethod("g2490_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2490 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜窗口深=" + depth + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2490 命中=" + hits + "  未命中=" + misses + "  故障=" + faults +
                   "  窗口深=" + depth + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults +
                   " depth=" + depth + " targets=" + Targets().Length;
        }
    }
}
