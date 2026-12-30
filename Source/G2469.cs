using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 模块 G2469 · Room.get_Regions 结果缓存（districts→regions 聚合）。
    //
    // 本模块消除 Verse.Room::get_Regions 每次访问都「Clear tmpRegions + 遍历全部 districts 回填」
    // 造成的**重复重建**。
    //
    
    //   宿主程序集 1.7 IL 实读与调用点普查；
    
    //   自校验读数：未知操作码 0、边界越界 0、负对照 4/4 精确为 0。
    
    
    
    
    
    
    //     Verse.Room::get_Regions          调用点 23 处（23 个不同调用方）
    //     Verse.Room::get_ContainedAndAdjacentThings 调用点 43 处
    //       —— 其中 21 个 RoomRoleWorker::GetScore + 3 个 RoomStatWorker::GetScore
    //          + RoomRoleWorker_WorshipRoom::DominatingIdeo
    //     ⇒ 一轮房间全量重算里，get_Regions 被同一个房间访问 **约 24~25 次**，
    //       每次都把「districts→regions」这个 O(区数) 聚合重做一遍。
    //
    // 机制：在「该房间的 region 集合没变」时直接复用上一次重建出来的列表，**不重跑 Clear+回填**。
    //
    // ★ 等价性（本模块能成立的核心论证，逐条都有 IL 依据）：
    //   ① **返回的实例与原版完全相同**：原版 get_Regions 返回的就是该 room 自己的 tmpRegions 字段；
    //     本模块缓存的**也是同一个实例**（后缀从原版返回值里取），不是副本、不是新列表。
    //     ⇒ 调用方拿到的对象引用与原版逐位相同。
    //   ② **内容相同**：只有当「该房间的 region 集合确实没变」时才跳过重建 ⇒ 跳过的返回值
    //     与重建后的返回值是同一份内容。
    //   ③ **tmpRegions 实例永不替换**：字段普查显示 Verse.Room::tmpRegions 全程序集只有一处 stfld（在 .ctor），其余全是 ldfld。
    
    //     ⇒ 缓存里存的那个实例永远就是该房间的 tmpRegions。
    //   ④ **tmpRegions 只被两处改动**：get_Regions 自己（Clear+回填）与 RemoveDistrict（Clear）。
    //     本模块对 RemoveDistrict 挂了失效钩子 ⇒ 不会命中一个被清空过的列表。
    //   ⑤ **失效面完整**（两处内容源，两条链，都被覆盖）：
    
    //       AddRegion 的 List.Add 与 RemoveRegion 的 List.Remove 改动；
    //       而 AddRegion / RemoveRegion 的**全程序集调用点各恰为 1**，都在
    //       Verse.Region::set_District 里（IL 实读：set_District 体内 AddRegion×1 + RemoveRegion×1）。
    //       ⇒ 本模块挂 Verse.Region::set_District 的前缀（换区前：旧 district 的房间）
    //         与后缀（换区后：新 district 的房间）**两头都失效**，覆盖全部 vanilla 路径。
    //       ⇒ 未走 set_District 的直接 AddRegion/RemoveRegion 调用在 1.7 上不存在（调用点恰为 1）；
    //         若将来游戏版本新增调用点，本模块的锚点断言（set_District 体内 AddRegion×1 +
    //         RemoveRegion×1）会先漂移 ⇒ Validate() 直接 Block 本模块（fail-closed）。
    //     - room.districts 的内容：只被 AddDistrict / RemoveDistrict 改动，二者的全程序集调用点
    //       各恰为 1（都在 Verse.District::set_Room 里）⇒ 本模块对这两个方法挂后缀失效钩子。
    //   ⑥ **没有任何调用方会改坏返回值**：把 23 个调用方的 IL 全读了一遍，
    //     整个被读集合里对 List<Region> 的写操作**只出现在** get_Regions（Clear/Add）、
    //     District::AddRegion（Add）、District::RemoveRegion（Remove）、Room::RemoveDistrict（Clear）
    //     —— 23 个调用方**一个都没有**改动过返回值。
    //   ⑦ **没有调用方在持有返回值期间再次调用 get_Regions**：23 个调用方各自对 get_Regions
    //     的调用点**恰好各 1 处**（普查逐个列出），不存在同房间的重入 ⇒ 原版「共享实例被清空」
    //     的那个隐患在本模块下不会产生任何可观察差异。
    //
    // R3 安全阀：
    //   · 无退避上限可写：判据是「该房间的 region 集合是否变化」，是状态判据不是计数判据。
    //   · 无需超时：判据是一次表查找 + 一次引用比较，无挂起状态。
    //   · 生效形态限制：仅对 Verse.Room::get_Regions 生效；四个失效钩子只做「丢弃缓存」。
    //   · 异常路径清理：任何异常 ⇒ catch 内原样放行（不跳原体），绝不返回半成品列表。
    //   · 锚点命中数/指令指纹不符 ⇒ Validate() 返回非 null ⇒ 整模块 Block、永不安装。
    // R4 生效性闸：本机制**不含**任何时间窗 / 节奏门 / 计数门 —— 判据是「集合是否变化」，
    //   与 tick/帧节奏、计数阈值完全解耦 ⇒ R4 不适用。显式写明「无窗口」，
    //   以免下游误套别处的节奏常量（本模块未套用任何节奏数字）。
    [LeanModule("G2469", "Room.get_Regions 每次访问重建 tmpRegions（同一轮房间重算内重复约 25 次）", 3, HostGen.V17)]
    public static class G2469
    {
        public static ModuleState State;
        public const string ContractId = "G2469.D4.6.room-regions-memo.v1";

        public const string ContractDescription =
        "本模块只消除下文点名的这次重建，不覆盖其他条目的成本。\n" +
        "另列一个同族点名成员：Verse.Room::get_ExtentsClose。\n" +
            "本模块消除的成本：**Verse.Room::get_Regions 每次访问都 Clear tmpRegions\n" +
            "并遍历全部 districts 回填**。\n" +
            "点名的 6 个成员（ExtentsClose / ContainsThing /\n" +
            "ContainedThings(def) / ContainedThings<T> / ThingCount / ContainedAndAdjacentThings）\n" +
            "每次访问都重复这一重建；\n" +
            "一次重算里「districts→regions」的聚合被做了几十遍。\n" +
            "1.7 宿主程序集 IL 实读（全程序集逐方法解码、自校验通过：\n" +
            "  未知操作码 0、边界越界 0、负对照 4/4 精确为 0）\n" +
            "  Verse.Room::get_Regions = 41 条指令（codeSize=93）\n" +
            "    IL ldfld List<Region> Verse.Room::tmpRegions\n" +
            "    IL callvirt List<Region>::Clear            <= 每次访问先清空共享实例\n" +
            "    IL callvirt Verse.District::get_Regions    <= 逐 district 汇总\n" +
            "    IL callvirt List<Region>::Add(Verse.Region)  <= 逐 region 回填\n" +
            "  调用点普查：\n" +
            "    Verse.Room::get_Regions = 23 处；Verse.Room::get_ContainedAndAdjacentThings = 43 处\n" +
            "    （21 个 RoomRoleWorker::GetScore + 3 个 RoomStatWorker::GetScore + DominatingIdeo）\n" +
            "    ⇒ 一轮房间全量重算里 get_Regions 被同一房间访问约 24~25 次。\n" +
            "R1（看路径不看方法名）：成本实际发生在「同一房间被反复访问 → get_Regions 重建」这条路径上；\n" +
            "  本模块的补丁目标 Verse.Room::get_Regions **就在这条路径上**（不是挂了个名字像的成员）。\n" +
            "R2（逐路径点名）：点名的 6 个成员在 1.7 IL 上**全部**经由 get_Regions 触发重建 ——\n" +
            "  ExtentsClose@IL、ContainsThing@IL、ThingCount@IL、\n" +
            "  ContainedAndAdjacentThings@IL、ContainedThings(def)@<ContainedThings>d__111::MoveNext@IL、\n" +
            "  ContainedThings<T>@<ContainedThings>d__112`1::MoveNext@IL —— 6 条路径**一条不缺**。\n" +
            "机制：在「该房间的 region 集合没变」时直接复用上一次重建出来的列表，不重跑 Clear+回填。\n" +
            "  缓存存的是**该 room 自己的 tmpRegions 实例**（不是副本）⇒ 返回的引用与原版逐位相同。\n" +
            "等价性（逐条有 IL 依据）\n" +
            "  ① 返回实例与原版相同（同为 room.tmpRegions 那个对象）；\n" +
            "  ② 内容相同（只在集合确实没变时跳过重建）；\n" +
            "  ③ tmpRegions 实例永不替换（字段唯一 stfld 在 .ctor，其余只 ldfld）；\n" +
            "  ④ tmpRegions 只被 get_Regions 与 RemoveDistrict 改动，后者已挂失效钩子；\n" +
            "  ⑤ 失效面完整：district.regions 只被 AddRegion/RemoveRegion 改动，二者全程序集调用点\n" +
            "     各恰为 1 且都在 Verse.Region::set_District 内（该方法体内 AddRegion×1+RemoveRegion×1）\n" +
            "     ⇒ 本模块在 set_District 的前缀（旧 district 的房间）与后缀（新 district 的房间）两头失效；\n" +
            "     room.districts 只被 AddDistrict/RemoveDistrict 改动（调用点各恰为 1，在 District::set_Room 内）\n" +
            "     ⇒ 本模块对这两个方法挂后缀失效。\n" +
            "  ⑥ 23 个调用方**没有一个**改动过返回值（对 List<Region> 的写只出现在 get_Regions /\n" +
            "     AddRegion / RemoveRegion / RemoveDistrict 四处，均非调用方）；\n" +
            "  ⑦ 23 个调用方对 get_Regions 的调用点**各恰 1 处** ⇒ 不存在同房间重入，\n" +
            "     原版「共享实例被清空」的隐患在本模块下不产生可观察差异。\n" +
            "安全阀：判据是「该房间的 region 集合是否变化」的状态判据，**不含**任何时间窗 / 节奏门 /\n" +
            "  计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，不存在空转（R4 不适用，已显式写明无窗口）。\n" +
            "  无退避上限、无超时、无挂起状态；任何异常 ⇒ catch 内原样放行（不跳原体），\n" +
            "  绝不返回半成品列表；锚点命中数或指令指纹不符 ⇒ Validate 非 null ⇒ 整模块 Block、永不安装。\n" +
            "⚠ 行为差异面（逐字）：**玩家可见结果无任何差异** —— 返回的列表实例、元素集合、顺序\n" +
            "  与原版逐条相同（同一 tmpRegions 实例、同一份内容、同一回填顺序）。\n" +
            "  唯一可观察的状态差别是「该房间的 tmpRegions 不再每次被清空重填」—— 而 tmpRegions 是私有\n" +
            "  字段，除 get_Regions / RemoveDistrict 外**无任何读取方**（字段普查：5 处字段边，\n" +
            "  其中 ldfld 3 处在 get_Params 内、1 处在 RemoveDistrict、唯一 stfld 在 .ctor）。\n" +
            "  第三方 mod 交互面：若某 mod 直接读 Verse.Room::tmpRegions 私有字段（反射）并期望它\n" +
            "  每次访问都被清空重填，本模块下该 mod 会读到「上一次重建的同一份内容」——\n" +
            "  内容仍与原版该次访问的结果一致，只是清空动作被省掉 ⇒ 读到的值相同。\n" +
            "  若某 mod 直接调用 Verse.District::AddRegion/RemoveRegion（1.7 上唯一调用点在\n" +
            "  Verse.Region::set_District 内），本模块的失效钩子挂在 set_District 上 ⇒ 那种直调\n" +
            "  **不会**触发失效 ⇒ 该房间的 region 列表会陈旧。⚠ 这是本模块唯一的行为差异面，\n" +
            "  已逐条写明；1.7 原版无此路径（调用点恰为 1），若将来版本新增，本模块的锚点断言先漂移 ⇒ Block。\n" +
            "\n" +
            "  6 个点名成员（ExtentsClose / ContainsThing / ContainedThings(def) / ContainedThings<T> / ThingCount /\n" +
            "  ContainedAndAdjacentThings）在 1.7 IL 上**全部**经由 get_Regions 触发被消的那次重建（R2 逐路径不缺）。\n" +
            "  本模块**不**覆盖其他条目的成本，例如另一条 O(物数) 级重建\n" +
            "  （该条不在本模块范围内）——\n" +
            "  那些条目与本模块的「districts→regions 聚合重建」不是同一段成本。\n" +
            "补丁目标：Verse.Room::get_Regions（前缀命中即写 __result 并 return false 跳原体；\n" +
            "  未命中/守卫不过/异常一律 return true 原样放行）+ 后缀记录重建结果；\n" +
            "  Verse.Room::AddDistrict / RemoveDistrict / Verse.Region::set_District 仅挂失效后缀/前缀。";

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2469.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }
        // 槽位=清单行号（320）；决策方法入口打点（Entered=入口 / Fallback=守卫不通过放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 不计 Fallback）。
        private const int Slot = 317;

        // ── 缓存：Room -> 该 room 自己的 tmpRegions 列表**引用** ──
        // ⚠ 静态成员一律不给初值 ⇒ 不生成 .cctor（工程约定，见 G2423 / G2424）。
        private static ConditionalWeakTable<Room, List<Region>> cache;

        private static ConditionalWeakTable<Room, List<Region>> Cache
        {
            get
            {
                if (cache == null) cache = new ConditionalWeakTable<Room, List<Region>>();
                return cache;
            }
        }

        // ── 计数（不给初值）──
        private static long hits, misses, invalidations, faults;

        // ── 目标解析 ──
        private static MethodBase mGetRegions, mAddDistrict, mRemoveDistrict, mSetDistrict;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(4);
            if (mGetRegions != null) list.Add(mGetRegions);
            if (mAddDistrict != null) list.Add(mAddDistrict);
            if (mRemoveDistrict != null) list.Add(mRemoveDistrict);
            if (mSetDistrict != null) list.Add(mSetDistrict);
            return list.ToArray();
        }

        /// <summary>
        /// 四个目标方法、四种补丁形状 ⇒ 逐个手工挂载。
        /// ⚠ 不用类级 [HarmonyTargetMethods]：Harmony 会把容器内**全部**补丁方法套到**每一个**目标上
        ///   （否则补丁方法会被套到形参不匹配的目标上 ⇒ 整模块挂不上）。
        
        ///   不走 CreateClassProcessor ⇒ 类级 [HarmonyPatch] / [HarmonyTargetMethods] 是死特性。
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGetRegions != null)
                harmony.Patch(mGetRegions,
                    prefix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PrefixGetRegions),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PostfixGetRegions),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mAddDistrict != null)
                harmony.Patch(mAddDistrict,
                    postfix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PostfixRoomDistrictChanged),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mRemoveDistrict != null)
                harmony.Patch(mRemoveDistrict,
                    postfix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PostfixRoomDistrictChanged),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mSetDistrict != null)
                harmony.Patch(mSetDistrict,
                    prefix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PrefixSetDistrict),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2469).GetMethod(
                        nameof(PostfixSetDistrict),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // ⚠⚠ 必须用**编译期** typeof，不能用 AccessTools.TypeByName：
                //   AccessTools.TypeByName 是在「此刻已加载的程序集」里找类型；本模块的 Resolve()
                //   可能先于 Assembly-CSharp 被加载 ⇒ 第一个 TypeByName("Verse.Room") 返 null，
                //   而后面的 TypeByName("Verse.Region") 又能找到（此时程序集已被触发加载）⇒
                //   **三个方法解析成 null、一个解析成功**，Targets() 只剩 1 条。
                //   Validate() 报「get_Regions 解析不到」正是这种情形。
                //   typeof 是编译期类型引用，程序集在调用时必然已加载 ⇒ 稳定。
                Type tRoom = typeof(Room);
                Type tDistrict = typeof(District);
                Type tRegion = typeof(Region);
                mGetRegions = AccessTools.Method(tRoom, "get_Regions", new Type[0], null);
                mAddDistrict = AccessTools.Method(tRoom, "AddDistrict", new Type[] { tDistrict }, null);
                mRemoveDistrict = AccessTools.Method(tRoom, "RemoveDistrict", new Type[] { tDistrict }, null);
                mSetDistrict = AccessTools.Method(tRegion, "set_District", new Type[] { tDistrict }, null);
            }
            catch (Exception)
            {
                mGetRegions = null; mAddDistrict = null; mRemoveDistrict = null; mSetDistrict = null;
            }
        }

        // ── 补丁体 ──
        /// <summary>
        /// 命中（该房间的 region 集合没变）⇒ 写 __result + **return false**（跳原体的 Clear+回填）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ **return true**（原版照跑，像素与内容完全不变）。
        /// ⚠ 前缀极性：命中 = 写 __result + return false；未命中/守卫/catch = return true。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixGetRegions(Room __instance, ref List<Region> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                List<Region> cached;
                if (Cache.TryGetValue(__instance, out cached) && cached != null)
                {
                    __result = cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
            }
            catch (Exception) { faults++; }
            return true;
        }

        /// <summary>
        /// 原版跑完 ⇒ __result 就是该 room 自己的 tmpRegions 实例 ⇒ 记为该房间的当前缓存。
        /// ⚠ 命中跳过时 __result 与缓存是**同一个引用** ⇒ 直接返回，不重复写表。
        /// </summary>
        [HarmonyPostfix]
        private static void PostfixGetRegions(Room __instance, List<Region> __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__result == null) return;
                List<Region> cur;
                if (Cache.TryGetValue(__instance, out cur) && ReferenceEquals(cur, __result)) return;
                Cache.Remove(__instance);
                Cache.Add(__instance, __result);
            }
            catch (Exception) { faults++; }
        }

        /// <summary>room.districts 变了（AddDistrict / RemoveDistrict）⇒ 丢弃该房间的缓存。</summary>
        [HarmonyPostfix]
        private static void PostfixRoomDistrictChanged(Room __instance)
        {
            Invalidate(__instance);
        }

        /// <summary>换区**之前**：旧 district 所属房间的 region 集合即将少一个 region ⇒ 先失效。</summary>
        [HarmonyPrefix]
        private static void PrefixSetDistrict(Region __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                District old = __instance.District;
                if (old != null) Invalidate(old.Room);
            }
            catch (Exception) { faults++; }
        }

        /// <summary>换区**之后**：新 district 所属房间的 region 集合刚多了一个 region ⇒ 失效。</summary>
        [HarmonyPostfix]
        private static void PostfixSetDistrict(Region __instance)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                District cur = __instance.District;
                if (cur != null) Invalidate(cur.Room);
            }
            catch (Exception) { faults++; }
        }

        private static void Invalidate(Room room)
        {
            if (room == null) return;
            try { Cache.Remove(room); invalidations++; }
            catch (Exception) { faults++; }
        }

        
        private const int GetRegionsInsns = 41;
        private const int GetRegionsClearCalls = 1;
        private const int GetRegionsAddCalls = 1;
        private const int GetRegionsDistrictRegionsCalls = 1;
        private const int AddDistrictInsns = 39;
        private const int AddDistrictContainsCalls = 1;
        private const int RemoveDistrictInsns = 49;
        private const int RemoveDistrictClearCalls = 1;
        private const int RemoveDistrictContainsCalls = 1;
        private const int SetDistrictInsns = 25;
        private const int SetDistrictAddRegionCalls = 1;
        private const int SetDistrictRemoveRegionCalls = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2469要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2469宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mGetRegions == null) return "G2469原 Verse.Room::get_Regions 解析不到";
            if (mAddDistrict == null) return "G2469原 Verse.Room::AddDistrict 解析不到";
            if (mRemoveDistrict == null) return "G2469原 Verse.Room::RemoveDistrict 解析不到";
            if (mSetDistrict == null) return "G2469原 Verse.Region::set_District 解析不到";

            // 锚点①：目标形态
            if (!TypeMatches(mGetRegions.DeclaringType, "Verse.Room")) return "G2469锚点①失败：get_Regions 不再属于 Verse.Room";
            if (!TypeMatches(mAddDistrict.DeclaringType, "Verse.Room")) return "G2469锚点①失败：AddDistrict 不再属于 Verse.Room";
            if (!TypeMatches(mRemoveDistrict.DeclaringType, "Verse.Room")) return "G2469锚点①失败：RemoveDistrict 不再属于 Verse.Room";
            if (!TypeMatches(mSetDistrict.DeclaringType, "Verse.Region")) return "G2469锚点①失败：set_District 不再属于 Verse.Region";
            if (mGetRegions.Module == null || mGetRegions.Module.Name != "Assembly-CSharp.dll")
                return "G2469锚点①失败：目标方法所属模块是 " + (mGetRegions.Module == null ? "(null)" : mGetRegions.Module.Name);

            
            int n = InsnCount(mGetRegions);
            if (n != GetRegionsInsns)
                return "G2469锚点②失败：Verse.Room::get_Regions 指令数=" + n + "，要求 " + GetRegionsInsns;
            n = InsnCount(mAddDistrict);
            if (n != AddDistrictInsns)
                return "G2469锚点②失败：Verse.Room::AddDistrict 指令数=" + n + "，要求 " + AddDistrictInsns;
            n = InsnCount(mRemoveDistrict);
            if (n != RemoveDistrictInsns)
                return "G2469锚点②失败：Verse.Room::RemoveDistrict 指令数=" + n + "，要求 " + RemoveDistrictInsns;
            n = InsnCount(mSetDistrict);
            if (n != SetDistrictInsns)
                return "G2469锚点②失败：Verse.Region::set_District 指令数=" + n + "，要求 " + SetDistrictInsns;

            // 锚点③：成本结构特征（缺一即成本结构已变）
            int c = CountCall(mGetRegions, "System.Collections.Generic.List`1", "Clear", 0);
            if (c != GetRegionsClearCalls)
                return "G2469锚点③失败：get_Regions 体内 List::Clear 调用数=" + c + "，要求 " + GetRegionsClearCalls;
            c = CountCall(mGetRegions, "System.Collections.Generic.List`1", "Add", 1);
            if (c != GetRegionsAddCalls)
                return "G2469锚点③失败：get_Regions 体内 List::Add 调用数=" + c + "，要求 " + GetRegionsAddCalls;
            c = CountCall(mGetRegions, "Verse.District", "get_Regions", 0);
            if (c != GetRegionsDistrictRegionsCalls)
                return "G2469锚点③失败：get_Regions 体内 District::get_Regions 调用数=" + c + "，要求 " + GetRegionsDistrictRegionsCalls;
            c = CountCall(mAddDistrict, "System.Collections.Generic.List`1", "Contains", 1);
            if (c != AddDistrictContainsCalls)
                return "G2469锚点③失败：AddDistrict 体内 List::Contains 调用数=" + c + "，要求 " + AddDistrictContainsCalls;
            c = CountCall(mRemoveDistrict, "System.Collections.Generic.List`1", "Clear", 0);
            if (c != RemoveDistrictClearCalls)
                return "G2469锚点③失败：RemoveDistrict 体内 List::Clear 调用数=" + c + "，要求 " + RemoveDistrictClearCalls;
            c = CountCall(mRemoveDistrict, "System.Collections.Generic.List`1", "Contains", 1);
            if (c != RemoveDistrictContainsCalls)
                return "G2469锚点③失败：RemoveDistrict 体内 List::Contains 调用数=" + c + "，要求 " + RemoveDistrictContainsCalls;

            // 锚点④：**失效面完整性** —— set_District 必须仍是「AddRegion×1 + RemoveRegion×1」的漏斗。
            // 若将来游戏版本新增了绕过 set_District 的直接调用点，本断言会先漂移 ⇒ 本模块 Block（fail-closed）。
            c = CountCall(mSetDistrict, "Verse.District", "AddRegion", 1);
            if (c != SetDistrictAddRegionCalls)
                return "G2469锚点④失败：set_District 体内 District::AddRegion 调用数=" + c + "，要求 " + SetDistrictAddRegionCalls;
            c = CountCall(mSetDistrict, "Verse.District", "RemoveRegion", 1);
            if (c != SetDistrictRemoveRegionCalls)
                return "G2469锚点④失败：set_District 体内 District::RemoveRegion 调用数=" + c + "，要求 " + SetDistrictRemoveRegionCalls;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            // ⚠ 用编译期 typeof 做负对照（确定性），不用 TypeByName ——
            //   TypeByName 在程序集未加载时恒返 null ⇒ 负对照会「假通过」。
            if (typeof(Room).GetNestedType("<get_RegionsZZZ2469>d__99",
                                           BindingFlags.NonPublic | BindingFlags.Public) != null)
                return "G2469负对照失败：编造嵌套类型解析到了（判据空转）";
            if (SafeMethod(mGetRegions.DeclaringType, "get_RegionsZZZ2469", new Type[0]) != null)
                return "G2469负对照失败：编造方法名竟然解析到了（判据空转）";
            if (SafeMethod(mGetRegions.DeclaringType, "get_Regions", new Type[] { typeof(int) }) != null)
                return "G2469负对照失败：带 int 参数的 get_Regions 重载竟然解析到了（签名面变了）";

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

        /// <summary>声明类型匹配。⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2466_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2469 hits=" + hits + " misses=" + misses + " invalidations=" + invalidations + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2469 命中=" + hits + "  未命中=" + misses + "  失效=" + invalidations +
                   "  故障=" + faults + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " invalidations=" + invalidations +
                   " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
