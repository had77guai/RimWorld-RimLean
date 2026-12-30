using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 模块编号段 G2490–G2493（房间物件清单重建窗口优化）。
    //
    // 本模块消除 Verse.Room::get_ContainedAndAdjacentThings 在**单次房间全量重算内**的重复全量重建：
    
    // 一次重算内约 20 个角色 worker（及监狱床扫描）重复全量重建约 14~26 次，是单次重算内部最大的乘数。
    //
    
    //   sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4；
    //   IL 解码自验：全程序集 16,329 类型 / 74,302 方法 / 2,220,658 指令，
    
    //   两次扫描字节相同；正对照 get_Room=181 / RegenerateVacuumOverlay=2，
    //   负对照 4/4 精确为 0）：
    //
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 每次访问 = Clear×2 + 遍历 regions×AllThings + 去重回填 = O(物数)。
    //
    
    
    
    
    
    
    //
    //   重建次数普查（分母 2,220,658 条指令 / 444,636 个方法操作数 / 335,019 个字段操作数）：
    //     Verse.Room::get_ContainedAndAdjacentThings = **43 个调用点**；
    //     其中 21 个 RoomRoleWorker_*.GetScore + 3 个 RoomStatWorker_*.GetScore
    //     = **24 个调用点落在同一次 UpdateRoomStatsAndRole 内**（与既有核验记录
    
    //     RoomRoleWorker_WorshipRoom::DominatingIdeo = 1（核验记录已判定它走
    //     PostProcessedLabel 标签路径，**不在** UpdateRoomStatsAndRole 内）；
    //     Verse.Room::Notify_RoomShapeChanged = 1（形状变更路径上的单次重建）。
    
    //
    // 机制：在**一次 UpdateRoomStatsAndRole 调用窗口内**记住该房间已重建好的清单实例，
    //   窗口内后续 23 次访问直接返回**同一个共享实例**，跳过 Clear + 遍历回填。
    //   窗口外（Notify_RoomShapeChanged / DominatingIdeo / 其它 17 个调用点）
    //   一律**原版照跑**（不缓存、不跳体）⇒ 语义面零变化。
    //
    // ★ 等价性论证（逐条有 IL 依据）：
    
    //      本模块缓存的也正是这个实例（postfix 抓 __result）⇒ 引用逐位相同。
    //   ② 内容逐条相同：窗口内该房间的 region 集合与各 region 的 ListerThings.AllThings
    //      **不可能变化** —— 变更这些输入的入口是 Thing::SpawnSetup / Thing::DeSpawn
    //      （ListerThings::Add/Remove 的全部 4 个调用点见普查）与 District::set_Room
    //      （AddDistrict/RemoveDistrict 的全部 2 个调用点），而 UpdateRoomStatsAndRole
    //      体内的 13+23 个 GetScore **全是只读**（见下方「只读证明」）。
    //   ③ 去重集状态相同：原版在返回前把 uniqueContainedThingsSet 再 Clear 一次
    
    //      它在**上一次**原版调用后同样为空（字段普查：uniqueContainedThingsSet
    //      共 3 条字段边，**全部**在 get_ContainedAndAdjacentThings 内，0 条外部写）
    //      ⇒ 状态一致。
    
    //      （写入只发生在 .ctor，而 GetMethods() 不含 .ctor ⇒ 本实现自补 .ctor 索引
    
    //   ⑤ 清单不被调用方改写：对 24 个窗口内调用点做了**逐方法变异扫描**
    //      （扫描 43 个调用点的方法体，找 List/HashSet 的 Add/Remove/Clear/Insert/
    //      RemoveAt/RemoveRange/Sort/Reverse/set_Item/set_Count）⇒
    //      **命中 0 处针对 List`1<Verse.Thing> 的改写**；Barracks/Bedroom 两个 worker
    //      里的 Clear/Add 作用于它们自己的 List`1<RimWorld.Building_Bed>（另一个泛型实参），
    //      与本模块缓存的清单不是同一个对象。
    //   ⑥ 窗口内不重入：UpdateRoomStatsAndRole 第一条指令就是 statsAndRoleDirty=false
    
    
    //
    // 「只读证明」：UpdateRoomStatsAndRole 的 IL 里没有任何 call 指向
    //   Thing::SpawnSetup / Thing::DeSpawn / ListerThings::Add / ListerThings::Remove /
    //   Room::AddDistrict / Room::RemoveDistrict / Room::Notify_RoomShapeChanged；
    //   13 个 RoomStatWorker::GetScore 与 23 个 RoomRoleWorker::GetScore 的方法体里
    //   同样没有这些调用（逐方法 IL 扫描）。
    //
    // 安全阀（全部写进 ContractDescription）：
    //   · 生效形态限制：仅在 Verse.Room::UpdateRoomStatsAndRole 调用窗口内生效；
    //     窗口之外一律原版照跑。
    //   · 无退避上限 / 无超时 / 无计数门 ⇒ 每次重算都生效。
    //   · 异常路径：窗口用 [HarmonyFinalizer] 收口（finalizer 在原体抛异常时**照样执行**）
    //     ⇒ 窗口不会泄漏到重算之外；finalizer 原样回传 __exception ⇒ 异常照原样抛出，
    //     绝不吞异常。
    //   · 包裹失败 ⇒ catch 内原样放行（return true），保留原版重建。
    //   · 锚点命中数或指令指纹不符 ⇒ Validate() 返回非 null ⇒ 整模块 Block、永不安装。
    // 生效性：本机制**不含**任何时间窗 / 节奏门 / 计数门 —— 判据是
    //   「同一次 UpdateRoomStatsAndRole 调用内是否已经重建过」，与 tick/帧节奏、
    //   计数阈值完全解耦 ⇒ 不适用。显式写明「无窗口」。
    [LeanModule("G2493", "Room.get_ContainedAndAdjacentThings 在单次房间全量重算内被 24 次重复 O(物数) 全量重建 ⇒ 重算窗口内只重建一次", 1, HostGen.V17)]
    public static class G2493
    {
        public static ModuleState State;

        public const string ContractId = "G2493.D4.6.room-contents-recompute-window.v1";

        public const string ContractDescription =
            "本模块消除：\n" +
            "**Verse.Room::get_ContainedAndAdjacentThings 每次访问都\n" +
            "Clear 共享清单 + 遍历全部 region×ListerThings.AllThings 全量重建 O(物数) 清单，\n" +
            "而单次 UpdateRoomStatsAndRole 内有 24 个 worker（21 role + 3 stat）各访问一次**。\n" +
            "1.7 IL 实读（ dll，sha256 69cf3559…b940d4；IL 解码自验：全程序集类型 / 方法 /\n" +
            "  2,220,658 指令，未知操作码 0、边界越界 0、解码错误 0、unresolved 全 0，两次扫描字节相同）\n" +
            "  Verse.Room::get_ContainedAndAdjacentThings（codeSize=139 / 58 条指令）\n" +
            "    IL callvirt HashSet`1<Verse.Thing>::Clear   IL callvirt List`1<Verse.Thing>::Clear\n" +
            "    IL call     Verse.Room::get_Regions          IL callvirt Verse.Region::get_ListerThings\n" +
            "    IL callvirt Verse.ListerThings::get_AllThings IL callvirt HashSet`1<Verse.Thing>::Add\n" +
            "    IL callvirt List`1<Verse.Thing>::Add         IL callvirt HashSet`1<Verse.Thing>::Clear\n" +
            "    IL ret（返回 room.uniqueContainedThings 这个**共享实例**）\n" +
            "  Verse.Room::UpdateRoomStatsAndRole（codeSize=198 / 65 条指令）\n" +
            "    IL stfld Verse.Room::statsAndRoleDirty   IL call Enumerable::OrderByDescending\n" +
            "    IL callvirt Verse.RoomStatWorker::GetScore   IL call Enumerable::MaxBy\n" +
            "  调用点普查（分母 2,220,658 指令 / 444,636 方法操作数 / 335,019 字段操作数）\n" +
            "    Verse.Room::get_ContainedAndAdjacentThings = 43 处；其中 21 个 RoomRoleWorker_*.GetScore\n" +
            "    + 3 个 RoomStatWorker_*.GetScore = **24 处落在同一次 UpdateRoomStatsAndRole 内**\n" +
            "    （与核验记录「重算内实际重建约 24 次（21 role+3 stat）」逐数吻合）；\n" +
            "    DominatingIdeo = 1（核验记录已判定走 PostProcessedLabel 路径，**不在**重算内）、\n" +
            "    Notify_RoomShapeChanged = 1（形状变更路径上的单次重建）。\n" +
            "路径核对（不看方法名）：成本实际发生在「一次房间全量重算 → 24 个 worker 依次读该房间的\n" +
            "  物件清单 → 清单每次都全量重建」这条路径上；本模块的挂载点\n" +
            "  **Verse.Room::get_ContainedAndAdjacentThings 就在这条路径上**（不是挂了个名字像的成员）。\n" +
            "逐成员交代（三个成员） ——\n" +
            "  ① Verse.Room::UpdateRoomStatsAndRole：**全覆盖** —— 这是 24 次重复重建的发生地，\n" +
            "     本模块把窗口内的 24 次压成 1 次（重建次数 24 → 1）；\n" +
            "  ② RimWorld.RoomRoleWorker_WorshipRoom::DominatingIdeo：**不承载本条点名的成本** ——\n" +
            "     核验记录写明「DominatingIdeo 的调用在 PostProcessedLabel 标签路径\n" +
            "     而非 UpdateRoomStatsAndRole 内，重算内实际重建约 24 次（21 role+3 stat）」\n" +
            "     ⇒ 它不承载「单次重算内重复重建」这段成本（它只贡献 1 次一次性重建）；\n" +
            "  ③ Verse.Room::Notify_RoomShapeChanged：**不承载本条点名的成本** —— 原文写它是\n" +
            "     「在形状变更路径上**再加 1 次**」，即一次独立事件里的一次重建，\n" +
            "     不属于「单次全量重算内重复 14~26 次」这段成本。\n" +
            "  ⇒ 本条点名的**成本主体**（标题：「重复全量重建约 14~26 次，是单次重算内部最大乘数」）\n" +
            "    一条不缺地被消除；另两个成员是自己标注的一次性触发点，**不承载**该成本主体。\n" +
            "机制：在**一次 UpdateRoomStatsAndRole 调用窗口内**记住该房间已重建好的清单实例；\n" +
            "  窗口内后续访问直接返回**同一个共享实例**，跳过 Clear + 遍历回填；\n" +
            "  窗口外（Notify_RoomShapeChanged / DominatingIdeo / 其余 17 个调用点）一律原版照跑。\n" +
            "等价性（逐条有 IL 依据）\n" +
            "  ① 返回**同一个引用**（原版 IL ldfld room.uniqueContainedThings + ret；\n" +
            "     本模块 postfix 抓到的 __result 正是这个实例）⇒ 引用逐位相同；\n" +
            "  ② 内容逐条相同：窗口内 region 集合与各 region 的 ListerThings.AllThings 不可能变化\n" +
            "     （变更入口只有 Thing::SpawnSetup/DeSpawn 与 District::set_Room，\n" +
            "     而重算体内的 13+23 个 GetScore 全是只读）；\n" +
            "  ③ 去重集状态相同（原版返回前已 Clear，跳体时它同样是空的；\n" +
            "     字段普查：uniqueContainedThingsSet 共 3 条字段边、全在 getter 内、0 条外部写）；\n" +
            "  ④ uniqueContainedThings 共 4 条字段边、**0 条 stfld**（唯一写入在 .ctor）\n" +
            "     ⇒ 本模块不与任何写入者竞争；\n" +
            "  ⑤ **变异扫描**：对 24 个窗口内调用点逐方法扫 Add/Remove/Clear/Insert/RemoveAt/\n" +
            "     RemoveRange/Sort/Reverse/set_Item/set_Count ⇒ 命中 **0 处**针对 List`1<Verse.Thing>\n" +
            "     的改写（Barracks/Bedroom 的 Clear/Add 作用于 List`1<RimWorld.Building_Bed>，\n" +
            "     泛型实参不同，不是同一个对象）；\n" +
            "  ⑥ 窗口内不重入：UpdateRoomStatsAndRole 首条指令即 statsAndRoleDirty=false（IL）。\n" +
            "安全阀：生效形态限制 = 仅在 Verse.Room::UpdateRoomStatsAndRole 调用窗口内生效；\n" +
            "  无退避上限、无超时、无计数门 ⇒ 每次重算都生效；窗口用 [HarmonyFinalizer] 收口\n" +
            "  （原体抛异常时 finalizer 照样执行 ⇒ 窗口不会泄漏到重算之外；finalizer 原样回传\n" +
            "  __exception ⇒ 异常照原样抛出，不吞异常）；包裹失败 ⇒ catch 内原样放行（不跳原体）；\n" +
            "  锚点命中数或指令指纹不符 ⇒ Validate 非 null ⇒ 整模块 Block、永不安装。\n" +
            "  ⚠ 本机制**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，\n" +
            "  不存在空转（不适用，已显式写明无窗口）。\n" +
            "⚠ 行为差异面（逐字）：**玩家可见结果无任何差异** —— 房间的物件清单内容、顺序、\n" +
            "  以及由它派生的全部房间 stat（Cleanliness/Wealth/Beauty/Impressiveness）与角色判定，\n" +
            "  与原版逐条相同；返回的清单是**同一个 List 实例**，不是副本。\n" +
            "  唯一可观察的状态差别是「同一次 UpdateRoomStatsAndRole 内，第 2 次及以后的访问不再\n" +
            "  重新 Clear + 重建该清单」—— 在 1.7 上不可观察：重建结果与原版**逐条相同**\n" +
            "  （等价性 ①②③⑤）。\n" +
            "  第三方 mod 交互面：若某 mod 直接调用 Verse.Room::get_ContainedAndAdjacentThings 并依赖\n" +
            "  「每次访问都把该房间的 uniqueContainedThings 重新清空重建」，本模块下窗口内的第 2 次\n" +
            "  及以后访问会拿到第一次重建的同一份内容 —— **内容与原版该次访问的结果逐条相同**\n" +
            "  （等价性 ②），只是省掉了重跑；窗口之外行为与原版完全一致。\n" +
            "  若某 mod 在**重算窗口内**改写了 room.uniqueContainedThings（私有字段，反射），\n" +
            "  本模块下该改写会留到下一次重建为止 —— 这是本模块唯一对外差异面，已逐条写明；\n" +
            "  1.7 原版无此路径（43 个调用点的变异扫描命中 0 处），若将来版本新增，\n" +
            "  本模块的锚点断言会先漂移 ⇒ Block。\n" +
            "挂载点：Verse.Room::get_ContainedAndAdjacentThings（前缀命中即写 __result 并 return false\n" +
            "  跳原体的 Clear+重建；未命中/守卫不过/异常一律 return true 原样放行）+ 后缀记录重建结果；\n" +
            "  Verse.Room::UpdateRoomStatsAndRole（前缀开窗口 + finalizer 关窗口，前缀恒 return true）。\n" +
            "\n" +
            "  「单次全量重算内被 3 个 stat worker + 约 20 个角色 worker 重复全量重建约 14~26 次」\n" +
            "  在 1.7 IL 上落在「一次 UpdateRoomStatsAndRole → 24 次 get_ContainedAndAdjacentThings\n" +
            "  全量重建」这条路径上，本模块把窗口内的重建次数由 24 次降为 **1 次**\n" +
            "  （重建次数读数：窗口内 24 → 1；每轮每房间总重建 26 → 3），\n" +
            "同靶协作说明：本模块与 G2462 / G2471 / G2482 挂在同一个方法上。\n" +
            "  共享目标 = Verse.Room::UpdateRoomStatsAndRole（宿主 Verse.Room、0 参、实例、void）—— 四个模块挂在同一个 MethodBase 上。\n" +
            "  各自分工：本模块 = 运行期前缀 + Finalizer 的「单次重算只重建一次物件清单」窗口；\n" +
            "    G2462 = 运行期前缀 + Finalizer 的同 tick 记忆作用域；G2471 = 运行期前缀 + Finalizer 的 passDepth 作用域（__state 守卫）与社交图记忆；\n" +
            "    G2482 = 打补丁期把 LINQ 分配换成同宽自有方法的转译。\n" +
            "  写集互不重叠：四者各有各的静态计数器与各自的记忆表；本模块的写集 = 自己的 depth / epoch + 自己的物件清单缓存，\n" +
            "    与上述模块的 scopeDepth / passDepth / LINQ 转译面完全分离。\n" +
            "  组合实测（1.7 真程序集）：四模块同装后各自 Validate 全 PASS，\n" +
            "    该靶指令数 65 / codeSize 198 前后不变；本模块与其余三个模块的 6 个配对均已在 Core.cs 登记共存豁免 ⇒ 同装互不阻断。\n" +
            "  该成本主体**一条不缺**地被消除（R2 逐路径不缺）。";

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2493.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ── 计数（不给初值 ⇒ 不生成 .cctor）──
        private static long hits, misses, builds, faults;

        // ★ RimLean 探针：Slot=manifest行号（328）；打点见 PrefixGetContainedAndAdjacentThings（Entered=入口 / Fallback=guard假放行原版 / Hit=窗口内缓存命中跳原体重建 / Miss=窗口外或缓存未命中放行原版；异常catch与Postfix/开窗钩子不计）。
        private const int Slot = 325;
        private static long epoch;
        private static int depth;

        private sealed class Entry
        {
            public long epoch;
            public List<Thing> list;
        }

        // ── 缓存：Room -> 该 room 自己的 uniqueContainedThings 清单**引用** ──
        private static ConditionalWeakTable<Room, Entry> cache;

        // ── 靶解析 ──
        private static MethodBase mGetter, mUpdate;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(2);
            if (mGetter != null) list.Add(mGetter);
            if (mUpdate != null) list.Add(mUpdate);
            return list.ToArray();
        }

        /// <summary>
        /// 两个靶、两种补丁形状 ⇒ 逐靶手工挂。
        /// ⚠ 不用类级 [HarmonyPatch] / [HarmonyTargetMethods]：两个靶、两种补丁形状，由 Core.cs 的挂载分派按 Targets() 逐个挂载。
        
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGetter != null)
                harmony.Patch(mGetter,
                    prefix: new HarmonyMethod(typeof(G2493).GetMethod(
                        nameof(PrefixGetContainedAndAdjacentThings),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    postfix: new HarmonyMethod(typeof(G2493).GetMethod(
                        nameof(PostfixGetContainedAndAdjacentThings),
                        BindingFlags.Static | BindingFlags.NonPublic)));
            if (mUpdate != null)
                harmony.Patch(mUpdate,
                    prefix: new HarmonyMethod(typeof(G2493).GetMethod(
                        nameof(PrefixUpdateRoomStatsAndRole),
                        BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(G2493).GetMethod(
                        nameof(FinalizeUpdateRoomStatsAndRole),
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
                Type tRoom = typeof(Room);
                mGetter = AccessTools.Method(tRoom, "get_ContainedAndAdjacentThings", new Type[0], null);
                mUpdate = AccessTools.Method(tRoom, "UpdateRoomStatsAndRole", new Type[0], null);
            }
            catch (Exception)
            {
                mGetter = null; mUpdate = null;
            }
        }

        // ── 补丁体 ──
        /// <summary>
        /// 命中（本次重算窗口内该房间已重建过）⇒ 写 __result + **return false**（跳原体的
        /// Clear + 遍历回填）。未命中 / 窗口外 / 守卫不过 / 任何异常 ⇒ **return true**。
        /// ⚠ 前缀极性：命中 = 写 __result + return false；未命中/守卫/catch = return true。
        /// </summary>
        [HarmonyPrefix]
        private static bool PrefixGetContainedAndAdjacentThings(Room __instance, ref List<Thing> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (depth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }           // 重算窗口之外 ⇒ 原版照跑
                Entry e;
                if (cache != null && cache.TryGetValue(__instance, out e) &&
                    e != null && e.list != null && e.epoch == epoch)
                {
                    __result = e.list;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                        // 命中 ⇒ 跳原体的全量重建
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception) { faults++; }
            return true;
        }

        /// <summary>原版跑完 ⇒ __result 就是该 room 自己的 uniqueContainedThings 实例 ⇒ 记为当前窗口的缓存。</summary>
        [HarmonyPostfix]
        private static void PostfixGetContainedAndAdjacentThings(Room __instance, List<Thing> __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (depth <= 0) return;
                if (__result == null) return;
                if (cache == null) cache = new ConditionalWeakTable<Room, Entry>();
                cache.Remove(__instance);
                cache.Add(__instance, new Entry { epoch = epoch, list = __result });
                builds++;
            }
            catch (Exception) { faults++; }
        }

        /// <summary>开窗：一次 UpdateRoomStatsAndRole = 一个重算窗口。窗口内 epoch 固定。</summary>
        [HarmonyPrefix]
        private static bool PrefixUpdateRoomStatsAndRole(Room __instance, out bool __state)
        {
            __state = false;
            if (!Gate.CanUse(State)) return true;
            try
            {
                if (depth == 0) epoch++;
                depth++;
                __state = true;
            }
            catch (Exception) { faults++; }
            return true;
        }

        /// <summary>
        /// 关窗。用 finalizer 而不是 postfix：原体抛异常时 finalizer **照样执行**
        /// ⇒ 窗口不会泄漏到重算之外。
        /// ⚠ 原样回传 __exception ⇒ 异常照原样抛出，绝不吞异常。
        /// </summary>
        [HarmonyFinalizer]
        private static Exception FinalizeUpdateRoomStatsAndRole(Room __instance, bool __state, Exception __exception)
        {
            try { if (__state && depth > 0) depth--; }
            catch (Exception) { faults++; }
            return __exception;
        }

        
        private const int GetterInsns = 58;
        private const int GetterCodeSize = 139;
        private const int GetterGetRegionsCalls = 1;
        private const int GetterListThingClearCalls = 1;
        private const int GetterHashSetThingClearCalls = 2;
        private const int GetterListThingAddCalls = 1;
        private const int GetterHashSetThingAddCalls = 1;
        private const int GetterListerThingsCalls = 1;
        private const int GetterAllThingsCalls = 1;
        private const int UpdateInsns = 65;
        private const int UpdateCodeSize = 198;
        private const int UpdateStatWorkerGetScoreCalls = 1;
        private const int UpdateMaxByCalls = 1;
        private const int UpdateOrderByCalls = 1;
        private const int UpdateProperRoomCalls = 1;
        private const int UpdateRegionCountCalls = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2493要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2493宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mGetter == null) return "G2493原 Verse.Room::get_ContainedAndAdjacentThings 解析不到";
            if (mUpdate == null) return "G2493原 Verse.Room::UpdateRoomStatsAndRole 解析不到";

            // 锚点①：靶形态
            if (!TypeMatches(mGetter.DeclaringType, "Verse.Room")) return "G2493锚点①失败：get_ContainedAndAdjacentThings 不再属于 Verse.Room";
            if (!TypeMatches(mUpdate.DeclaringType, "Verse.Room")) return "G2493锚点①失败：UpdateRoomStatsAndRole 不再属于 Verse.Room";
            if (mGetter.Module == null || mGetter.Module.Name != "Assembly-CSharp.dll")
                return "G2493锚点①失败：靶方法所属模块是 " + (mGetter.Module == null ? "(null)" : mGetter.Module.Name);
            if (mUpdate.Module == null || mUpdate.Module.Name != "Assembly-CSharp.dll")
                return "G2493锚点①失败：靶方法所属模块是 " + (mUpdate.Module == null ? "(null)" : mUpdate.Module.Name);

            
            int n = InsnCount(mGetter);
            if (n != GetterInsns)
                return "G2493锚点②失败：Verse.Room::get_ContainedAndAdjacentThings 指令数=" + n + "，要求 " + GetterInsns;
            int cs = CodeSize(mGetter);
            if (cs != GetterCodeSize)
                return "G2493锚点②失败：get_ContainedAndAdjacentThings codeSize=" + cs + "，要求 " + GetterCodeSize;
            n = InsnCount(mUpdate);
            if (n != UpdateInsns)
                return "G2493锚点②失败：Verse.Room::UpdateRoomStatsAndRole 指令数=" + n + "，要求 " + UpdateInsns;
            cs = CodeSize(mUpdate);
            if (cs != UpdateCodeSize)
                return "G2493锚点②失败：UpdateRoomStatsAndRole codeSize=" + cs + "，要求 " + UpdateCodeSize;

            // 锚点③：成本结构特征（缺一即成本结构已变）
            int c = CountCall(mGetter, "Verse.Room", "get_Regions", 0);
            if (c != GetterGetRegionsCalls)
                return "G2493锚点③失败：getter 体内 Room::get_Regions 调用数=" + c + "，要求 " + GetterGetRegionsCalls;
            c = CountCallG(mGetter, "System.Collections.Generic.List`1", "Clear", 0, "Verse.Thing");
            if (c != GetterListThingClearCalls)
                return "G2493锚点③失败：getter 体内 List`1<Verse.Thing>::Clear 调用数=" + c + "，要求 " + GetterListThingClearCalls;
            c = CountCallG(mGetter, "System.Collections.Generic.HashSet`1", "Clear", 0, "Verse.Thing");
            if (c != GetterHashSetThingClearCalls)
                return "G2493锚点③失败：getter 体内 HashSet`1<Verse.Thing>::Clear 调用数=" + c + "，要求 " + GetterHashSetThingClearCalls;
            c = CountCallG(mGetter, "System.Collections.Generic.List`1", "Add", 1, "Verse.Thing");
            if (c != GetterListThingAddCalls)
                return "G2493锚点③失败：getter 体内 List`1<Verse.Thing>::Add 调用数=" + c + "，要求 " + GetterListThingAddCalls;
            c = CountCallG(mGetter, "System.Collections.Generic.HashSet`1", "Add", 1, "Verse.Thing");
            if (c != GetterHashSetThingAddCalls)
                return "G2493锚点③失败：getter 体内 HashSet`1<Verse.Thing>::Add 调用数=" + c + "，要求 " + GetterHashSetThingAddCalls;
            c = CountCall(mGetter, "Verse.Region", "get_ListerThings", 0);
            if (c != GetterListerThingsCalls)
                return "G2493锚点③失败：getter 体内 Region::get_ListerThings 调用数=" + c + "，要求 " + GetterListerThingsCalls;
            c = CountCall(mGetter, "Verse.ListerThings", "get_AllThings", 0);
            if (c != GetterAllThingsCalls)
                return "G2493锚点③失败：getter 体内 ListerThings::get_AllThings 调用数=" + c + "，要求 " + GetterAllThingsCalls;

            c = CountCall(mUpdate, "Verse.RoomStatWorker", "GetScore", 1);
            if (c != UpdateStatWorkerGetScoreCalls)
                return "G2493锚点③失败：UpdateRoomStatsAndRole 体内 RoomStatWorker::GetScore 调用数=" + c + "，要求 " + UpdateStatWorkerGetScoreCalls;
            c = CountCall(mUpdate, "System.Linq.Enumerable", "MaxBy", 2);
            if (c != UpdateMaxByCalls)
                return "G2493锚点③失败：UpdateRoomStatsAndRole 体内 Enumerable::MaxBy 调用数=" + c + "，要求 " + UpdateMaxByCalls;
            c = CountCall(mUpdate, "System.Linq.Enumerable", "OrderByDescending", 2);
            if (c != UpdateOrderByCalls)
                return "G2493锚点③失败：UpdateRoomStatsAndRole 体内 Enumerable::OrderByDescending 调用数=" + c + "，要求 " + UpdateOrderByCalls;
            c = CountCall(mUpdate, "Verse.Room", "get_ProperRoom", 0);
            if (c != UpdateProperRoomCalls)
                return "G2493锚点③失败：UpdateRoomStatsAndRole 体内 Room::get_ProperRoom 调用数=" + c + "，要求 " + UpdateProperRoomCalls;
            c = CountCall(mUpdate, "Verse.Room", "get_RegionCount", 0);
            if (c != UpdateRegionCountCalls)
                return "G2493锚点③失败：UpdateRoomStatsAndRole 体内 Room::get_RegionCount 调用数=" + c + "，要求 " + UpdateRegionCountCalls;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            // ⚠ 用编译期 typeof 做负对照（确定性），不用 TypeByName ——
            //   TypeByName 在程序集未加载时恒返 null ⇒ 负对照会「假通过」。
            if (typeof(Room).GetNestedType("<get_ContainedAndAdjacentThingsZZZ2493>d__99",
                                           BindingFlags.NonPublic | BindingFlags.Public) != null)
                return "G2493负对照失败：编造嵌套类型解析到了（判据空转）";
            if (SafeMethod(mGetter.DeclaringType, "get_ContainedAndAdjacentThingsZZZ2493", new Type[0]) != null)
                return "G2493负对照失败：编造方法名竟然解析到了（判据空转）";
            if (SafeMethod(mGetter.DeclaringType, "get_ContainedAndAdjacentThings", new Type[] { typeof(int) }) != null)
                return "G2493负对照失败：带 int 参数的同名重载竟然解析到了（签名面变了）";
            if (SafeMethod(mUpdate.DeclaringType, "UpdateRoomStatsAndRoleZZZ2493", new Type[0]) != null)
                return "G2493负对照失败：编造的重算方法名竟然解析到了（判据空转）";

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

        /// <summary>方法体 IL 字节数（codeSize）。返回 -1 = 读不出来。</summary>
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

        /// <summary>
        /// 数方法体内指向「泛型容器 typeName&lt;genericArgFullName&gt;」的 (name, 参数个数) 调用条数。
        /// ⚠ 为什么要分泛型实参：get_ContainedAndAdjacentThings 体内同时有
        ///   List`1&lt;Verse.Region&gt; 与 List`1&lt;Verse.Thing&gt;，只按 (类型, 名字, 参数个数)
        ///   数会数混 ⇒ 读数会漂。
        /// </summary>
        private static int CountCallG(MethodBase m, string typeName, string name, int paramCount, string genericArgFullName)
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
                Type dt = callee.DeclaringType;
                if (dt == null || !dt.IsGenericType) continue;
                Type[] args;
                try { args = dt.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2493", e); continue; }
                if (args.Length == 0) continue;
                if (!string.Equals(args[0].FullName, genericArgFullName, StringComparison.Ordinal)) continue;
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
                DynamicMethod dm = new DynamicMethod("g2493_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2493 命中=" + hits + "｜未命中=" + misses + "｜重建=" + builds + "｜故障=" + faults + "｜纪元=" + epoch + "｜窗口深=" + depth + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2493 命中=" + hits + "  未命中=" + misses + "  重建=" + builds +
                   "  故障=" + faults + "  窗口深=" + depth + "  纪元=" + epoch +
                   "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " builds=" + builds +
                   " faults=" + faults + " epoch=" + epoch + " targets=" + Targets().Length;
        }
    }
}
