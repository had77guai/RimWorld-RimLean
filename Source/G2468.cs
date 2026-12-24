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
    
    // 条目 D4.6-G04-015（类型=问题）。
    //
    // 本模块消除 Verse.Room::get_Owners 的 LINQ 链把**同一个惰性 IEnumerable 枚举多次**、
    // 从而把 Verse.Room::get_ContainedAndAdjacentThings **重复重建 2~3 次**的成本。
    //
    
    //   sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4；
    
    //   分支目标未落在指令起点 0、负对照 4/4 精确为 0）：
    //
    //   ⚠ 迭代器状态机必须下探：Verse.Room::get_Owners 的外层本体只有 **6 条指令**
    //     （迭代器工厂），真实成本在编译器生成的
    
    
    
    
    
    
    
    //     ⇒ 同一个 Where 链被枚举 **2~3 次**。
    //     ⇒ 而 Where 的源是 get_ContainedBeds() 返回的惰性迭代器；每枚举一次它，
    
    
    
    //       ⇒ **一次 get_Owners() 访问 ⇒ 2~3 次 ContainedAndAdjacentThings 全量重建**。
    //
    //   消费侧实测（调用点普查，分母 2,365,675 条指令 / 839,274 个调用+字段操作点）：
    //     Verse.Room::get_Owners            = 5 处（GetRoomRoleLabel / MeditationUtility::CanUseRoomToMeditate ×2 /
    //                                            SocialProperness::BloodfeedingPrisonerInRoom / Pawn_Ownership::get_OwnedRoom）
    //     RimWorld.Pawn_Ownership::get_OwnedRoom = 14 处（10 个不同调用方），其中
    //                                            ThoughtWorker_WantToSleepWithSpouseOrLover::CurrentStateInternal **3 处**
    //                                            （原文写「连做两次」，1.7 实测是 3 次，比原文更密）
    //     Verse.Room::get_ContainedBeds     = 5 处（Notify_RoomShapeChanged / Toils_LayDown::ApplyBedRelatedEffects /
    //                                            Pawn_RoyaltyTracker::HasPersonalBedroom /
    //                                            Building_Bed::SetBedOwnerTypeByInterface / <get_Owners>d__80::MoveNext）
    //
    // 机制：把 get_ContainedBeds 返回的惰性可枚举包一层 —— **第一次枚举时取一次快照，
    //       之后每次枚举重放这份快照**。于是 Where/Count/Contains 这条链仍然照跑，
    
    //
    // ★ 等价性论证（逐条有 IL 依据）：
    //   ① **元素集合与顺序完全相同**：快照 = 把源完整枚举一遍放进 List，元素与顺序与源逐条一致。
    //   ② **惰性语义保留**：快照是在**第一次枚举时**才取的（不是属性访问时）⇒
    //      「不枚举就不付代价」这一点与原版完全一样。
    //   ③ **第 2 次以后的枚举看到的是同一份快照，而不是重新求值** —— 这是本模块唯一的行为差别。
    //      它在 1.7 上不产生可观察差异，理由：
    //      - 5 个消费方中，只有 Verse.Room+<get_Owners>d__80::MoveNext 会把同一个实例枚举多次；
    //        它的 2~3 次枚举之间**只有 LINQ 的 Count 调用，没有任何写操作**
    
    //      - 其余 4 个消费方各自只枚举一次（IL 实读：各自只有一处 GetEnumerator + 一处 MoveNext）。
    //      - 房间内「有哪些床」这个集合只随床的生成/销毁改变，而那会走
    //        Notify_ContainedThingSpawnedOrDespawned / Notify_RoomShapeChanged；
    //        上述任何一个枚举窗口内都不会发生 ⇒ 重放的快照与重新求值的结果**逐条相同**。
    //   ④ **不新增 GC 压力**：原版每次枚举要 new 一个 Where 迭代器 + 一个谓词闭包；
    //      本模块多一个 List<Building_Bed>（长度 = 床数，房间内通常个位数），
    //      但**省掉** 1~2 次 ContainedAndAdjacentThings 的全量重建（那是 O(房间物件数) 的）。
    //
    // R3 安全阀（全部写进 ContractDescription）：
    //   · 生效形态限制：仅对 Verse.Room::get_ContainedBeds 生效。
    //   · 无退避上限 / 无超时 / 无计数门 ⇒ 每次访问都生效。
    //   · 异常路径清理：包裹失败 ⇒ catch 内原样放行（保留原版惰性迭代器，行为与原版完全一致）。
    //   · 锚点命中数或指令指纹不符 ⇒ Validate() 返回非 null ⇒ 整模块 Block、永不安装。
    // R4 生效性闸：本机制**不含**任何时间窗 / 节奏门 / 计数门 —— 判据是「同一个惰性源被枚举几次」，
    //   与 tick/帧节奏、计数阈值完全解耦 ⇒ R4 不适用。显式写明「无窗口」。
    [LeanModule("G2468", "Room.get_Owners 的 LINQ 链重复枚举同一个惰性源 ⇒ ContainedAndAdjacentThings 重复重建 2~3 次", 3, HostGen.V17)]
    public static class G2468
    {
        public static ModuleState State;
        public const string ContractId = "G2468.D4.6.room-owners-single-enumeration.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，逐条点名）：RimWorld.ThoughtWorker_WantToSleepWithSpouseOrLover::ThoughtWorker_PreAdd。\n" +
            "本模块消除的成本（D4.6-G04-015，\n" +
            "类型=问题）：**Room.Owners 每次访问经由 ContainedBeds 属性（内部重建\n" +
            "ContainedAndAdjacentThings），LINQ 链使同一个 IEnumerable 被枚举多次即重建多次**。\n" +
            "1.7 IL 实读（ dll，sha256 69cf3559…b940d4；自证解码器：全程序集 92,... 方法 /\n" +
            "  2,365,675 指令，未知操作码 0、边界越界 0、负对照 4/4 精确为 0）\n" +
            "  ⚠ 已下探迭代器状态机：get_Owners 外层本体只有 6 条指令（迭代器工厂），\n" +
            "  真实成本在 Verse.Room+<get_Owners>d__80::MoveNext（codeSize=442 / 160 条指令）\n" +
            "    IL call  Verse.Room::get_ContainedBeds             <= 惰性源\n" +
            "    IL call  generic Enumerable::Where(...)  ← 枚举 1\n" +
            "    IL call  generic Enumerable::Count(...)  ← 枚举 2\n" +
            "    IL call  generic Enumerable::Where(...)  ← 枚举 3（叠在第 1 次的 Where 上）\n" +
            "    IL call  generic Enumerable::Count(...)  ← 枚举 4\n" +
            "    IL callvirt IEnumerable`1<Building_Bed>::GetEnumerator ← 枚举 5（foreach）\n" +
            "  源的 MoveNext（Verse.Room+<get_ContainedBeds>d__82::MoveNext，codeSize=137 / 60 条指令）\n" +
            "  IL 每次都 call Verse.Room::get_ContainedAndAdjacentThings（codeSize=... / 58 条指令，\n" +
            "  每次 Clear + 遍历 regions×AllThings 全量重建）⇒ **一次 get_Owners 访问 = 2~3 次全量重建**。\n" +
            "  消费侧调用点普查（分母 2,365,675 条指令 / 839,274 个调用+字段操作点）\n" +
            "    Verse.Room::get_Owners = 5 处；RimWorld.Pawn_Ownership::get_OwnedRoom = 14 处（10 个调用方），\n" +
            "    其中 ThoughtWorker_WantToSleepWithSpouseOrLover::CurrentStateInternal **3 处**\n" +
            "    （原文写「连做两次 p.ownership.OwnedRoom」，1.7 实测是 3 次，比原文更密）；\n" +
            "    Verse.Room::get_ContainedBeds = 5 处（Notify_RoomShapeChanged /\n" +
            "      Toils_LayDown::ApplyBedRelatedEffects / Pawn_RoyaltyTracker::HasPersonalBedroom /\n" +
            "      Building_Bed::SetBedOwnerTypeByInterface / <get_Owners>d__80::MoveNext）。\n" +
            "R1（看路径不看方法名）：成本实际发生在「get_Owners → get_ContainedBeds（惰性）→\n" +
            "  get_ContainedAndAdjacentThings 重建」这条路径上；本模块的挂载目标 Verse.Room::get_ContainedBeds\n" +
            "  **就在这条路径上**（不是挂了个名字像的成员）。\n" +
            "R2（逐路径点名）：点名的三段成本全部落在本机制上\n" +
            "  ① 「Room.Owners 每次访问经由 ContainedBeds 属性（内部重建 ContainedAndAdjacentThings）」\n" +
            "     —— 重建次数由 2~3 次降为 **1 次**（重复的那 1~2 次被消除）；\n" +
            "  ② 「LINQ EnumerableNullOrEmpty、Contains、Count、Where.Count 使同一 IEnumerable 被枚举\n" +
            "     多次即重建多次」—— 这些 LINQ 算子**照旧全部执行**（Where×2 / Count×2 / GetEnumerator×1，\n" +
            "     锚点断言钉死），但它们第 2 次以后枚举的是**快照** ⇒ 不再产生重建成本；\n" +
            "  ③ 「Pawn_Ownership.OwnedRoom 每次访问又调 room.Owners.Contains(pawn)」与\n" +
            "     「ThoughtWorker 一条判定里连做两次 p.ownership.OwnedRoom」—— 这是**触发频次**的陈述，\n" +
            "     不是独立成本本体；每次 OwnedRoom 访问所付的重建次数同样由 2~3 次降为 1 次。\n" +
            "机制：把 get_ContainedBeds 返回的惰性可枚举包一层 —— 第一次枚举时取一次快照，\n" +
            "  之后每次枚举重放这份快照 ⇒ 只有第 1 次枚举真正触发 ContainedAndAdjacentThings 重建。\n" +
            "等价性\n" +
            "  ① 元素集合与顺序与原版逐条相同（快照 = 完整枚举一遍源）；\n" +
            "  ② 惰性语义保留（快照在**第一次枚举时**才取，不枚举不付代价）；\n" +
            "  ③ 第 2 次以后枚举看到同一份快照而非重新求值 —— 这是唯一的行为差别，在 1.7 上不可观察\n" +
            "     - 唯一会多次枚举同一实例的消费者是 <get_Owners>d__80::MoveNext，其 2~3 次枚举之间\n" +
            "       **只有 LINQ 的 Count 调用，没有任何写操作**（IL 实读：该区间无 stfld/stelem/set_/Add/Remove）；\n" +
            "     - 其余 4 个消费者各自只枚举一次（各自只有一处 GetEnumerator + 一处 MoveNext）；\n" +
            "     - 房间内「有哪些床」只随床的生成/销毁改变，那会走 Notify_ContainedThingSpawnedOrDespawned /\n" +
            "       Notify_RoomShapeChanged；上述任何枚举窗口内都不发生 ⇒ 重放与重新求值结果逐条相同。\n" +
            "安全阀：生效形态限制 = 仅对 Verse.Room::get_ContainedBeds 生效；无退避上限、无超时、\n" +
            "  无计数门 ⇒ 每次访问都生效；包裹失败 ⇒ catch 内原样放行（保留原版惰性迭代器，行为完全一致）；\n" +
            "  锚点命中数或指令指纹不符 ⇒ Validate 非 null ⇒ 整模块 Block、永不安装。\n" +
            "  ⚠ 本机制**不含**任何时间窗 / 节奏门 / 计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，不存在空转\n" +
            "  （R4 不适用，已显式写明无窗口；本模块未套用任何别的模块的节奏数字）。\n" +
            "⚠ 行为差异面（逐字）：**玩家可见结果无任何差异** —— 床的集合、顺序、OwnedRoom 判定、\n" +
            "  思想链（WantToSleepWithSpouseOrLover / Greedy / BedroomJealous / Ascetic）读到的 OwnedRoom\n" +
            "  与原版逐条相同。唯一可观察的状态差别是「同一个 get_ContainedBeds 实例的第 2 次以后的枚举\n" +
            "  重放快照而不是重新求值」—— 该差别只在「两次枚举之间房间的床集合发生变化」时才可见，\n" +
            "  而 1.7 上不存在这种窗口（见等价性 ③）。\n" +
            "  第三方 mod 交互面：若某 mod 直接枚举 Verse.Room::get_ContainedBeds 并依赖「每次枚举都拿到\n" +
            "  最新快照」，本模块下第 2 次以后的枚举会拿到第一次的快照 —— 这是本模块唯一的对外差异面。\n" +
            "  本模块**不**改动 Verse.Room::get_ContainedAndAdjacentThings 本身（那是 G18-002 的成本，\n" +
            "  属别的条目、别的模块），本模块只消除「同一个惰性源被重复求值」这一层重复。\n" +
            "\n" +
            "  （Room.Owners 经 ContainedBeds 内部重建 / LINQ 链把同一 IEnumerable 枚举多次即重建多次 /\n" +
            "  Pawn_Ownership.OwnedRoom 与 ThoughtWorker 反复踩此路径）全部落在「同一惰性源被重复求值」\n" +
            "  这一层重复上，本机制把重建次数由 2~3 次降为 1 次 ⇒ 重复部分**一条不缺**（R2 逐路径不缺）。\n" +
            "  本模块**不**覆盖：（G18-002，即 ContainedAndAdjacentThings 本身的 O(物数) 级\n" +
            "  重建，终态=**已修复**（承载模块 G2493，非本模块）—— 那是「本体」不是「重复」，属别的条目、别的模块。\n" +
            "挂载目标：Verse.Room::get_ContainedBeds（仅后缀，把返回值换成快照包装；不改原体任何指令）。";

        /// <summary>与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2468.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（321）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 320;

        // ── 计数（不给初值 ⇒ 不生成 .cctor）──
        private static long wrapped, faults;

        // ── 靶解析 ──
        private static MethodBase mContainedBeds, mBedsMoveNext, mOwnersMoveNext;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            return mContainedBeds != null ? new MethodBase[] { mContainedBeds } : new MethodBase[0];
        }

        /// <summary>
        /// 走 installer 分支安装补丁；
        /// 类级 [HarmonyPatch] 在该框架版本下是死特性。
        /// </summary>
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mContainedBeds != null)
                harmony.Patch(mContainedBeds,
                    postfix: new HarmonyMethod(typeof(G2468).GetMethod(
                        nameof(PostfixContainedBeds),
                        BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // ⚠⚠ 必须用**编译期** typeof / GetNestedType，不能用 AccessTools.TypeByName
                //   （2026-10-19 实测踩到）：TypeByName 是在「此刻已加载的程序集」里找类型，
                //   Resolve() 可能先于 Assembly-CSharp 被加载 ⇒ 返 null（同一个 dll 里
                //   G2469 就因此只剩 1 个靶）。typeof 是编译期类型引用 ⇒ 稳定。
                Type tRoom = typeof(Room);
                mContainedBeds = AccessTools.Method(tRoom, "get_ContainedBeds", new Type[0], null);

                // ⚠ 迭代器状态机：编译器生成的**嵌套**类型，名字形如 "<get_ContainedBeds>d__82"，
                //   是 private 嵌套类 ⇒ 必须带 BindingFlags.NonPublic 查。
                Type tBeds = tRoom.GetNestedType("<get_ContainedBeds>d__82",
                                                BindingFlags.NonPublic | BindingFlags.Public);
                if (tBeds != null)
                    mBedsMoveNext = tBeds.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                Type tOwners = tRoom.GetNestedType("<get_Owners>d__80",
                                                   BindingFlags.NonPublic | BindingFlags.Public);
                if (tOwners != null)
                    mOwnersMoveNext = tOwners.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            }
            catch (Exception)
            {
                mContainedBeds = null; mBedsMoveNext = null; mOwnersMoveNext = null;
            }
        }

        /// <summary>
        /// 原体照跑（不改任何指令），只在后缀把返回值换成「快照包装」。
        /// 任何异常 ⇒ catch 内原样放行（保留原版惰性迭代器，行为与原版完全一致）。
        /// </summary>
        [HarmonyPostfix]
        private static void PostfixContainedBeds(Room __instance, ref IEnumerable<Building_Bed> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                IEnumerable<Building_Bed> src = __result;
                if (src == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (src is SnapshotBeds) { if (meter) ModuleProbe.Miss(Slot); return; }   // 防重复包裹
                __result = new SnapshotBeds(src);
                if (meter) ModuleProbe.Hit(Slot);
                wrapped++;
            }
            catch (Exception) { faults++; }
        }

        /// <summary>
        /// 把「每次枚举都要重跑一次源」的惰性枚举，换成「第一次枚举时取一次快照、之后重放快照」。
        /// 元素集合与顺序与源逐条相同；差别只在于第 2 次以后的枚举看到同一份快照。
        /// </summary>
        private sealed class SnapshotBeds : IEnumerable<Building_Bed>
        {
            private readonly IEnumerable<Building_Bed> src;
            private List<Building_Bed> snapshot;
            private bool materialized;

            public SnapshotBeds(IEnumerable<Building_Bed> source) { src = source; }

            public IEnumerator<Building_Bed> GetEnumerator()
            {
                if (!materialized)
                {
                    List<Building_Bed> list = new List<Building_Bed>();
                    foreach (Building_Bed b in src) list.Add(b);
                    snapshot = list;
                    materialized = true;
                }
                return snapshot.GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        
        private const int ContainedBedsInsns = 6;
        private const int BedsMoveNextInsns = 60;
        private const int BedsMoveNextContainedThingsCalls = 1;
        private const int OwnersMoveNextInsns = 160;
        private const int OwnersMoveNextContainedBedsCalls = 1;
        private const int OwnersMoveNextWhereCalls = 2;
        private const int OwnersMoveNextCountCalls = 2;
        private const int OwnersMoveNextGetEnumeratorCalls = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2468要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2468宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (mContainedBeds == null) return "G2468原 Verse.Room::get_ContainedBeds 解析不到";
            if (mBedsMoveNext == null) return "G2468原 Verse.Room+<get_ContainedBeds>d__82::MoveNext 解析不到（迭代器状态机改名了）";
            if (mOwnersMoveNext == null) return "G2468原 Verse.Room+<get_Owners>d__80::MoveNext 解析不到（迭代器状态机改名了）";

            // 锚点①：靶形态
            if (!TypeMatches(mContainedBeds.DeclaringType, "Verse.Room")) return "G2468锚点①失败：get_ContainedBeds 不再属于 Verse.Room";
            if (mContainedBeds.Module == null || mContainedBeds.Module.Name != "Assembly-CSharp.dll")
                return "G2468锚点①失败：靶方法所属模块是 " + (mContainedBeds.Module == null ? "(null)" : mContainedBeds.Module.Name);
            MethodInfo mi = mContainedBeds as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(IEnumerable<Building_Bed>))
                return "G2468锚点①失败：get_ContainedBeds 返回值类型变了";

            
            int n = InsnCount(mContainedBeds);
            if (n != ContainedBedsInsns)
                return "G2468锚点②失败：get_ContainedBeds 指令数=" + n + "，要求 " + ContainedBedsInsns;
            n = InsnCount(mBedsMoveNext);
            if (n != BedsMoveNextInsns)
                return "G2468锚点②失败：<get_ContainedBeds>d__82::MoveNext 指令数=" + n + "，要求 " + BedsMoveNextInsns;
            n = InsnCount(mOwnersMoveNext);
            if (n != OwnersMoveNextInsns)
                return "G2468锚点②失败：<get_Owners>d__80::MoveNext 指令数=" + n + "，要求 " + OwnersMoveNextInsns;

            // 锚点③：成本结构特征（缺一即「同一惰性源被多次枚举」这个结构已变）
            int c = CountCall(mBedsMoveNext, "Verse.Room", "get_ContainedAndAdjacentThings", 0);
            if (c != BedsMoveNextContainedThingsCalls)
                return "G2468锚点③失败：<get_ContainedBeds>d__82::MoveNext 体内 get_ContainedAndAdjacentThings 调用数=" + c + "，要求 " + BedsMoveNextContainedThingsCalls;
            c = CountCall(mOwnersMoveNext, "Verse.Room", "get_ContainedBeds", 0);
            if (c != OwnersMoveNextContainedBedsCalls)
                return "G2468锚点③失败：<get_Owners>d__80::MoveNext 体内 get_ContainedBeds 调用数=" + c + "，要求 " + OwnersMoveNextContainedBedsCalls;
            c = CountCall(mOwnersMoveNext, "System.Linq.Enumerable", "Where", 2);
            if (c != OwnersMoveNextWhereCalls)
                return "G2468锚点③失败：<get_Owners>d__80::MoveNext 体内 Enumerable::Where 调用数=" + c + "，要求 " + OwnersMoveNextWhereCalls;
            c = CountCall(mOwnersMoveNext, "System.Linq.Enumerable", "Count", 1);
            if (c != OwnersMoveNextCountCalls)
                return "G2468锚点③失败：<get_Owners>d__80::MoveNext 体内 Enumerable::Count 调用数=" + c + "，要求 " + OwnersMoveNextCountCalls;
            c = CountCall(mOwnersMoveNext, "System.Collections.Generic.IEnumerable`1", "GetEnumerator", 0);
            if (c != OwnersMoveNextGetEnumeratorCalls)
                return "G2468锚点③失败：<get_Owners>d__80::MoveNext 体内 IEnumerable::GetEnumerator 调用数=" + c + "，要求 " + OwnersMoveNextGetEnumeratorCalls;

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            // ⚠ 用编译期 typeof + GetNestedType 做负对照（确定性），不用 TypeByName ——
            //   TypeByName 在程序集未加载时恒返 null ⇒ 负对照会「假通过」。
            if (typeof(Room).GetNestedType("<get_Owners>d__99",
                                           BindingFlags.NonPublic | BindingFlags.Public) != null)
                return "G2468负对照失败：编造状态机类型解析到了（判据空转）";
            if (SafeMethod(typeof(Room), "get_ContainedBedsZZZ2468", new Type[0]) != null)
                return "G2468负对照失败：编造方法名竟然解析到了（判据空转）";

            return null;
        }

        /// <summary>负对照用的安全解析：解析不到或抛异常都算「没解析到」。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2467_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2468 wrapped=" + wrapped + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2468 已包裹=" + wrapped + "  故障=" + faults + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "wrapped=" + wrapped + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
