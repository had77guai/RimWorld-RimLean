// G2471 · 房间角色判定（Bedroom / Barracks）重复的「爱情簇」社交图遍历去重
//   —— 消掉同一轮房间角色重算里，IsBedroomHelper 被两个 role worker 各跑一遍、
//      每次都重跑一次 GetLoveCluster 社交图遍历的那一半。

// 合同：G2471.D4.6.bedroom-lovecluster-passtimeo.v1
//
// ══ 一、本模块消除的成本（条目 D4.6-G06-009 说明原文逐字）══
// 「RoomRoleWorker_Bedroom 与 Barracks 的 GetScore 在存在候选床后调 IsBedroom→IsBedroomHelper，
//   对每张床遍历 OwnersForReading，对成人调 GetLoveCluster（社交关系图遍历）并做 list.Contains 线性查找，
//   儿童再查 GetMother/GetFather 并对 adults 列表做 Any 线性匹配；床数通常少、成本有限，
//   但每次重算的 Barracks 与 Bedroom 两个 worker 都会重复整套关系查询
//   （Barracks 内部调 IsBedroom 后 Bedroom worker 再算一遍）。」
//

// ▓ 宿主指纹：**15,632,896 B / sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4**



//   （IL 解码自证：types_loaded=19131 / methods_visited=122,362 / instructions_decoded=2,903,082 /

//
// ▓【为什么一次重算里会跑两遍】1.7 IL 实读（宿主 Assembly-CSharp.dll）：




//   ⇒ **Barracks 与 Bedroom 两个 role worker 的 GetScore 必然在同一次 UpdateRoomStatsAndRole 调用内先后执行**。
//   而两个 worker 都会调 `RoomRoleWorker_Bedroom::IsBedroom`：


//   ⇒ **同一次重算内 IsBedroom 被调 2 次**。全程序集调用点普查：IsBedroom = 2、IsBedroomHelper = 1
//     （全程序集调用点普查）—— 全程序集**没有第三个**调用者。
//   ⚠⚠ **两次传进来的不是同一个 List**（这是「结果不可直接复用」的原因）：


//     ⇒ 两个 IsBedroom 的**返回值可能不同**，所以「记住结果再复用」是错的。
//
// ▓【真正可安全消掉的那一段：GetLoveCluster 的社交图遍历】






//       ⇒ 这就是条目说明所说的「社交关系图遍历」：带 200 次熔断的 BFS。
//   ⇒ **同一个 pawn 的爱情簇，在同一次重算内被算了两遍**（两个 worker 各一遍）。
//
// ▓【为什么这一次遍历可以安全地只算一次（不是猜测，是可自证的机械事实）】
//   ① GetLoveCluster 返回的是**游戏自己的静态缓冲** `SpouseRelationUtility.tmpLoveClusterPawns`

//      **不是新分配的对象** ⇒ 本模块命中时返回的是**同一个实例**，
//      调用方看到的对象标识、内容、以及「下一次 GetLoveCluster 会把这个缓冲覆盖掉」的别名语义
//      **与原版逐位一致**（这是本机制不产生任何可观察差异的关键）。
//   ② 该静态缓冲**只被 GetLoveCluster 自己写**：同类的 GetLoveRelations 用的是**另一个**静态字段

//   ③ GetLoveCluster 每次都**先 Add(pawn) 再 BFS** ⇒ 该缓冲的 **[0] 元素恒等于本次查询的 pawn**。
//      ⇒ 「缓冲[0] == 本次 pawn」就是「这个缓冲是为本次 pawn 建的」的自证判据。
//      若该缓冲被别的 pawn 重建过，[0] 就不是本次 pawn ⇒ 判据失败 ⇒ 放行原体。
//   ④ 作用域 = **一次 `Verse.Room::UpdateRoomStatsAndRole()` 调用**。该调用体内只有读取与统计，
//      不会改动任何 pawn 的关系图 ⇒ 同一次重算内两次查询的**输入完全相同** ⇒ 结果必然相同。
//      ⇒ 作用域一出（passDepth 归零）立即作废记忆 ⇒ **跨重算、跨帧零缓存**。
//
// ══ 三、机制（作用域记忆 + 自证命中）══
//   作用域开关：`Verse.Room::UpdateRoomStatsAndRole` 前缀/后缀各加减一次深度；
//                 深度由 1 回到 0 的那一刻，记忆立即作废（builtPawn/builtInPass 清空）。
//   记忆本体：`RimWorld.SpouseRelationUtility::GetLoveCluster` 前缀。
//     命中条件（四条全中才命中，缺一条即放行原体）：
//       ① 在作用域内（passDepth > 0）；
//       ② 上一次构建发生在**本作用域内**（builtInPass）；
//       ③ 上一次构建的对象就是本次的 pawn（builtPawn == pawn）；
//       ④ 缓冲自证：tmpLoveClusterPawns.Count > 0 且 [0] 与本次 pawn 同一引用。
//     命中 ⇒ 写 `__result`（= 那个静态缓冲实例）并 **return false** ⇒ 社交图 BFS 不再执行。
//     未命中 / 守卫不过 / 作用域外 / 任何异常 ⇒ **return true** 放行原体。
//   ⚠ 前缀极性：命中 = 写 __result + return false；其余一律 return true（绝不吐默认值）。
//   ⚠ 后缀（GetLoveCluster 的 postfix）只做**记账**（记 builtPawn / builtInPass），
//     原体抛异常时（__exception != null）**不记账** —— 半成品缓冲绝不被当成有效记忆。
//   ⚠ **运行时自证失败即退化为「永不快照」**：若哪天游戏改了「先 Add(pawn) 再 BFS」的顺序，
//     判据 ③/④ 会恒不成立 ⇒ 本模块只会永远放行原体（性能回到原版，**结果仍然正确**），
//     而不会给出错误答案。这是有意的 fail-safe 方向。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本实际发生的路径 =
//      Room.UpdateRoomStatsAndRole → MaxBy(AllDefs<RoomRoleDef>, b__119_0)
//        → RoomRoleWorker_Barracks.GetScore  → IsBedroom → IsBedroomHelper → GetLoveCluster（**第 1 遍 BFS**）
//        → RoomRoleWorker_Bedroom.GetScore   → IsBedroom → IsBedroomHelper → GetLoveCluster（**第 2 遍 BFS**）
//    本模块的两个补丁目标（UpdateRoomStatsAndRole = 作用域；GetLoveCluster = 记忆本体）
//    **都在这条路径上**，且第 2 遍 BFS 的调用点就是被记忆本体覆盖的那个调用点。

//      RimWorld.RoomRoleWorker_Bedroom::IsBedroomHelper / ::IsBedroom
//      RimWorld.SpouseRelationUtility::GetLoveCluster
//      RimWorld.ParentRelationUtility::GetMother / ::GetFather
//    本模块消掉的是其中 **GetLoveCluster 的社交图遍历被重复执行**这一段（第 2 遍不再跑）。
//    ⚠ **不消**的（点名项缺一条即只覆盖一部分 ⇒ 本条记为未消除）：
//      ① `IsBedroomHelper` 本体那圈「逐床遍历 OwnersForReading + 逐个床主 DevelopmentalStage 判定
//         + list.Contains 线性查找 + 逐儿童 GetMother/GetFather + adults 列表 Any 线性匹配」
//         —— **两遍都仍然逐床逐人跑一遍**（两个 worker 传的是**不同的**床列表：Barracks 传非囚犯床、
//            Bedroom 传非医疗床 ⇒ 结果可能不同 ⇒ 不可整体复用）；

//         （关系表的一次直查），**量级过低**，且全程序集各有 **68 个调用点** ⇒ 失效面无法单点覆盖，不做记忆化；
//      ③ `IsBedroom` / `IsBedroomHelper` 的方法体本身（两次调用各跑一遍）。
//    ⇒ 按逐路径点名口径（缺一条即只覆盖一部分），**本条目不得记为已修复**，应记为未消除，归属模块 G2471。
// ── R3（安全阀）：① 作用域外完全放行；② 记忆只在**一次** UpdateRoomStatsAndRole 调用内有效，
//    深度归零即作废 ⇒ 跨重算/跨帧零缓存；③ 命中判据四条全中才成立，缺一条即放行；
//    ④ 原体抛异常不记账；⑤ 任何异常一律 return true（fail-safe）。
// ── R4（生效性闸）：本机制**不含时间窗 / 节奏门 / 计数门** —— 它是**结构性**的：
//    「同一次重算内 IsBedroom 被调 2 次」这一点由 1.7 IL 实读**直接读出**，并在 Validate() 里
//    以 5 条调用点计数断言钉死（Barracks::GetScore→IsBedroom=1、Bedroom::GetScore→IsBedroom=1、
//    IsBedroom→IsBedroomHelper=1、IsBedroomHelper→GetLoveCluster=1、
//    UpdateRoomStatsAndRole→Enumerable::MaxBy=1 且 →RoomStatWorker::GetScore=1）。
//    ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面；
//    ⚠ 若哪天 IsBedroom 的调用点不再成对出现，Validate() 直接 Block（锚点③），而不是静默空转。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2471", "房间角色重算内 GetLoveCluster 社交图遍历去重（Bedroom/Barracks 两个 worker 跑同一遍关系查询）", 2, HostGen.V17)]
    public static class G2471
    {
        public static ModuleState State;
        public const string ContractId = "G2471.D4.6.bedroom-lovecluster-passtimeo.v1";

        public const string ContractDescription =
            "\n" +
            "  本模块只消掉该条目标成本中的**一段重复** —— 「同一次房间角色重算里，\n" +
            "  Barracks 与 Bedroom 两个 role worker 各跑一遍 IsBedroomHelper，于是\n" +
            "  `SpouseRelationUtility::GetLoveCluster` 的**社交关系图遍历（BFS）被算了两遍**」；\n" +
            "  本模块让**第二遍不再跑**（返回游戏自己的静态缓冲实例，行为逐位一致）。\n" +
            "  ⚠ **未消**的部分（点名项缺一条即只覆盖一部分）\n" +
            "  ① `IsBedroomHelper` 本体的「逐床遍历 OwnersForReading + 逐个床主 DevelopmentalStage 判定\n" +
            "     + list.Contains 线性查找 + 逐儿童 GetMother/GetFather + adults 列表 Any 线性匹配」\n" +
            "     —— **两遍都仍逐床逐人跑一遍**（两个 worker 传的是**不同的**床列表：Barracks 传非囚犯床、\n" +
            "     Bedroom 传非医疗床 ⇒ 返回值可能不同 ⇒ 不可整体复用）；\n" +
            "  ② `GetMother` / `GetFather` 的查询本身（1.7 IL 实读各只有 4 条指令 / codeSize=8，量级过低；\n" +
            "     且全程序集各有 68 个调用点 ⇒ 失效面无法单点覆盖）；\n" +
            "  ③ `IsBedroom` / `IsBedroomHelper` 的方法体本身（两次调用各跑一遍）。\n" +
            "R1（看路径不看方法名）：成本所在路径 = Room.UpdateRoomStatsAndRole\n" +
            "  → MaxBy(AllDefs<RoomRoleDef>, b__119_0)\n" +
            "    → RoomRoleWorker_Barracks.GetScore → IsBedroom → IsBedroomHelper → GetLoveCluster（第 1 遍 BFS）\n" +
            "    → RoomRoleWorker_Bedroom.GetScore  → IsBedroom → IsBedroomHelper → GetLoveCluster（第 2 遍 BFS）\n" +
            "  本模块两个补丁目标（UpdateRoomStatsAndRole = 作用域；GetLoveCluster = 记忆本体）都在这条路径上。\n" +
            "R2（逐路径点名）：见上面「未消」三条 ⇒ 缺条 ⇒ 只覆盖一部分 ⇒ 本条目记为未消除，归属模块 G2471。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll = 1.7 ，15,...,... B /\n" +
            "  sha256 69cf3559…b940d4，实测）\n" +
            "  · Room::UpdateRoomStatsAndRole（private instance void）codeSize=198 / **65 条指令**；\n" +
            "    IL `Enumerable::MaxBy(AllDefs<RoomRoleDef>, b__119_0)` 1 次 —— 两个 role worker 都在这一次调用内跑。\n" +
            "  · RoomRoleWorker_Barracks::GetScore codeSize=... / 64 条；IL 调 `RoomRoleWorker_Bedroom::IsBedroom` **1 次**。\n" +
            "  · RoomRoleWorker_Bedroom::GetScore  codeSize=... / 67 条；IL 调 `RoomRoleWorker_Bedroom::IsBedroom` **1 次**。\n" +
            "    ⇒ 同一次重算内 IsBedroom 被调 **2 次**（全程序集调用点普查：IsBedroom=2 / IsBedroomHelper=1，无第三个调用者）。\n" +
            "  · RoomRoleWorker_Bedroom::IsBedroom codeSize=47 / 11 条；IL 调 `IsBedroomHelper` **1 次**。\n" +
            "  · RoomRoleWorker_Bedroom::IsBedroomHelper codeSize=... / ... 条；IL 调 `GetLoveCluster` **1 次**。\n" +
            "  · SpouseRelationUtility::GetLoveCluster codeSize=203 / **66 条指令**（static）\n" +
            "    IL tmpLoveClusterPawns.Clear / IL tmpLoveClusterPawns.Add(pawn) / IL tmpStack.Clear /\n" +
            "    IL tmpStack.Push(pawn) / IL GetLoveRelations / IL tmpLoveClusterPawns.Contains(otherPawn)\n" +
            "    / IL `ldsfld tmpLoveClusterPawns` 返回 ⇒ 返回的是**静态缓冲实例**，不是新对象。\n" +
            "  · 字段实测：`SpouseRelationUtility.tmpLoveClusterPawns` = private static List<Pawn>；\n" +
            "    同类的 `tmpLoveRelations` 是**另一个**字段 ⇒ GetLoveRelations 不写爱情簇缓冲。\n" +
            "机制（作用域记忆 + 运行时自证）\n" +
            "  · 作用域 = 一次 `Verse.Room::UpdateRoomStatsAndRole` 调用（前缀/后缀各加减一次深度）；\n" +
            "    深度归零即作废记忆 ⇒ **跨重算、跨帧零缓存**。该调用体内只有读取与统计，不改任何关系图\n" +
            "    ⇒ 同一次重算内两次查询的输入完全相同 ⇒ 结果必然相同。\n" +
            "  · 命中需四条全中：① 在作用域内；② 上次构建发生在本作用域内；③ 上次构建的对象就是本次 pawn；\n" +
            "    ④ **缓冲自证**：tmpLoveClusterPawns.Count>0 且 [0] 与本次 pawn 同一引用\n" +
            "    （GetLoveCluster 恒先 Add(pawn) ⇒ [0] 恒为本次 pawn ⇒ 该判据同时证明「缓冲是为本次 pawn 建的」）。\n" +
            "  · 命中 ⇒ 写 `__result`（= 那个静态缓冲实例）并 **return false** ⇒ BFS 不再执行。\n" +
            "    未命中 / 守卫不过 / 作用域外 / 任何异常 ⇒ **return true** 放行原体。\n" +
            "  · 后缀只做记账；原体抛异常（__exception != null）**不记账** ⇒ 半成品缓冲不会被当成有效记忆。\n" +
            "  · **运行时自证失败 ⇒ 退化为「永不快照」**：若游戏改了「先 Add(pawn) 再 BFS」的顺序，\n" +
            "    判据 ③/④ 恒不成立 ⇒ 只会永远放行原体（性能回到原版，**结果仍然正确**）。\n" +
            "安全阀：作用域外完全放行；记忆只在一次 UpdateRoomStatsAndRole 调用内有效、深度归零即作废；\n" +
            "  命中判据四条全中才成立；原体抛异常不记账；任何异常一律 return true（fail-safe）；\n" +
            "  Validate 断言 5 条调用点计数（结构前提）+ 6 个方法体指令数指纹 + 5 条负对照，\n" +
            "  任一不符 ⇒ 返回非 null ⇒ Gate Block ⇒ 模块永不安装。\n" +
            "唯一偏差点 / 行为差异面：**无**。命中时返回的是游戏自己的静态缓冲实例（同一对象标识、\n" +
            "  同一内容、同一「下次调用会覆盖它」的别名语义），且作用域内关系图不变 ⇒ 逐位一致。\n" +
            "  ⚠ 唯一可观察的差别是**性能**（少跑一次 BFS），不是结果。\n" +
            "补丁目标：RimWorld.SpouseRelationUtility::GetLoveCluster（记忆本体，prefix 命中写 __result 并 return false）\n" +
            "      + Verse.Room::UpdateRoomStatsAndRole（作用域开关，prefix/postfix 各加减一次深度）。\n" +
            "作用域关闭方式（2026-10-20 修正；本行更正上文「前缀/后缀各加减一次深度」的表述）：作用域改由 Prefix 开、**Finalizer 关**（Postfix 不再承担关闭职责）——\n" +
            "  Harmony 3.0 生成的包装是 try { prefix; original; postfix } catch(e) { __exception = e } finally { finalizer(__exception) }，\n" +
            "  ⇒ 原体抛异常时 Postfix 不执行，而 Finalizer 在成功与失败两条路径上各恰好执行一次 ⇒ 异常路径下作用域同样闭合、\n" +
            "  记忆同样当场作废（跨重算、跨帧零缓存在异常路径上依然成立）；Prefix 以 out int __state 标记「前缀确实跑过」，\n" +
            "  Finalizer 仅在 __state != 0 时才关闭作用域 ⇒ 恰好关一次，不双减、不漏减；Finalizer 原样回传 __exception，异常照原样抛出。\n" +
            "  实测读数（离线探针，真 0Harmony.dll 3.0.0.0 驱动，未启动游戏）：抛异常路径上 Postfix 计数 = 0、Finalizer 计数 = 1；\n" +
            "  修后 passDepth 回到 0，修前停在 1 且记忆跨重算存活。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2471.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（322）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 321;

        // ── 记账 ────────────────────────────────────────────────
        private static long hits, misses, faults, passes, skipped;

        // ── 作用域深度（>0 = 正处于一次 Room.UpdateRoomStatsAndRole 调用内）──
        private static int passDepth;

        // ── 记忆：单条（只记「最近一次构建」）──────────────────
        //   ⚠ 单条足够：GetLoveCluster 的缓冲是**全局静态**，被别的 pawn 重建过的话
        //     「缓冲[0] == 本次 pawn」判据立刻失败 ⇒ 自动退化成放行。
        private static Pawn builtPawn;
        private static bool builtInPass;

        // ── 反射解析结果 ────────────────────────────────────────
        private static Type roomType, spouseType, bedroomWorkerType, barracksWorkerType;
        private static MethodBase mUpdate, mLoveCluster, mIsBedroom, mIsBedroomHelper,
                                       mBedroomGetScore, mBarracksGetScore;
        private static FieldInfo fLoveCluster;
        private static bool resolved;

        
        private const int UpdateInsns = 65;          // Room::UpdateRoomStatsAndRole
        private const int LoveClusterInsns = 66;     // SpouseRelationUtility::GetLoveCluster
        private const int IsBedroomInsns = 11;       // RoomRoleWorker_Bedroom::IsBedroom
        private const int IsBedroomHelperInsns = 159;// RoomRoleWorker_Bedroom::IsBedroomHelper
        private const int BedroomGetScoreInsns = 67; // RoomRoleWorker_Bedroom::GetScore
        private const int BarracksGetScoreInsns = 64;// RoomRoleWorker_Barracks::GetScore

        // ★ R4 结构前提：同一次重算内 IsBedroom 必须被调 2 次、GetLoveCluster 每次各 1 次。
        //   这 5 条计数任一漂移 ⇒ 「重复算两遍」结构已变 ⇒ 本模块会退化成静默空转 ⇒ Block。
        private const int BarracksIsBedroomCalls = 1;
        private const int BedroomIsBedroomCalls = 1;
        private const int IsBedroomHelperCalls = 1;
        private const int LoveClusterCalls = 1;
        private const int RoleMaxByCalls = 1;       // UpdateRoomStatsAndRole 内 Enumerable::MaxBy
        private const int StatWorkerGetScoreCalls = 1; // UpdateRoomStatsAndRole 内 RoomStatWorker::GetScore

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mUpdate != null) list.Add(mUpdate);
            if (mLoveCluster != null) list.Add(mLoveCluster);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                roomType = AccessTools.TypeByName("Verse.Room");
                spouseType = AccessTools.TypeByName("RimWorld.SpouseRelationUtility");
                bedroomWorkerType = AccessTools.TypeByName("RimWorld.RoomRoleWorker_Bedroom");
                barracksWorkerType = AccessTools.TypeByName("RimWorld.RoomRoleWorker_Barracks");

                if (roomType != null)
                    mUpdate = AccessTools.Method(roomType, "UpdateRoomStatsAndRole", Type.EmptyTypes, null);
                if (spouseType != null)
                {
                    mLoveCluster = AccessTools.Method(spouseType, "GetLoveCluster",
                        new Type[] { typeof(Pawn) }, null);
                    fLoveCluster = AccessTools.Field(spouseType, "tmpLoveClusterPawns");
                }
                if (bedroomWorkerType != null)
                {
                    mIsBedroom = AccessTools.Method(bedroomWorkerType, "IsBedroom",
                        new Type[] { typeof(List<RimWorld.Building_Bed>) }, null);
                    mIsBedroomHelper = AccessTools.Method(bedroomWorkerType, "IsBedroomHelper",
                        new Type[] { typeof(List<RimWorld.Building_Bed>) }, null);
                    mBedroomGetScore = AccessTools.Method(bedroomWorkerType, "GetScore",
                        new Type[] { typeof(Room) }, null);
                }
                if (barracksWorkerType != null)
                    mBarracksGetScore = AccessTools.Method(barracksWorkerType, "GetScore",
                        new Type[] { typeof(Room) }, null);
            }
            catch (Exception)
            {
                mUpdate = null; mLoveCluster = null; mIsBedroom = null; mIsBedroomHelper = null;
                mBedroomGetScore = null; mBarracksGetScore = null; fLoveCluster = null;
            }
        }

        // ══ 作用域开关：Verse.Room::UpdateRoomStatsAndRole ══════════════════════════
        // ⚠ 靶声明刻意用**方法级** [HarmonyPatch]（不用类级 [HarmonyTargetMethods]）：
        //   本容器里有 4 个补丁方法、2 个签名完全不同的靶，类级声明会让 Harmony 把
        //   全部补丁方法套到每一个靶上 → "No parameter at requested index" → 整模块挂不上。
        //   （与 G2427 同形。）

        [HarmonyPatch(typeof(Verse.Room), "UpdateRoomStatsAndRole")]
        [HarmonyPrefix]
        private static void ScopePrefix(out int __state)
        {
            __state = 0;                 // 默认「前缀没跑过」⇒ Finalizer 侧不关作用域（不漏减）
            try
            {
                passDepth++;
                __state = 1;             // ★ 守卫：前缀确实把作用域开起来了（关作用域时用）
                passes++;
                if (passDepth == 1) { builtInPass = false; builtPawn = null; }
            }
            catch (Exception) { faults++; }
        }

        /// <summary>
        /// ⚠ **只在 Finalizer 里关作用域（不用 Postfix）**：Harmony 3.0 生成的包装是
        
        ///   ⇒ **原体抛异常时 Postfix 不执行**，而 Finalizer 在成功/失败两条路径上**各恰好执行一次**。
        ///   若用 Postfix 关：原体一抛异常 passDepth 永久停在 1 ⇒ 作用域再也关不上、
        ///   记忆（builtInPass/builtPawn）永不作废 ⇒ 该 pawn 的 GetLoveCluster 结果被冻结在异常前的值。
        ///   （实测：真 0Harmony.dll 3.0.0.0 驱动，抛异常路径上 Postfix 计数 = 0、Finalizer 计数 = 1。）
        ///   ⛔ Finalizer 与 Postfix **不可同时关**（会双减）；__state 守卫保证「前缀跑过才关」。
        /// </summary>
        [HarmonyPatch(typeof(Verse.Room), "UpdateRoomStatsAndRole")]
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0)
                {
                    passDepth--;
                    if (passDepth <= 0)
                    {
                        passDepth = 0;
                        // ⚠ 作用域一结束立即作废记忆 ⇒ 跨重算、跨帧零缓存。
                        builtInPass = false;
                        builtPawn = null;
                    }
                }
            }
            catch (Exception) { faults++; }
            return __exception;          // ★ 原样回传，绝不吞异常
        }

        // ══ 记忆本体：SpouseRelationUtility::GetLoveCluster ═════════════════════════

        /// <summary>
        /// 命中 ⇒ 写 __result（= 游戏自己的静态缓冲实例）并 return false（社交图 BFS 不再执行）。
        /// 未命中 / 守卫不过 / 作用域外 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 绝不让调用方拿到 default(List)=null。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.SpouseRelationUtility), "GetLoveCluster")]
        [HarmonyPrefix]
        private static bool MemoPrefix(Pawn pawn, ref List<Pawn> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (passDepth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 作用域外 ⇒ 零影响，全放行
                if (!builtInPass) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 上次构建不在本作用域内 ⇒ 放行
                if (builtPawn == null || !ReferenceEquals(builtPawn, pawn)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (fLoveCluster == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object raw = fLoveCluster.GetValue(null);
                var cached = raw as List<Pawn>;
                if (cached == null || cached.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // ★ 缓冲自证：GetLoveCluster 恒先 Add(pawn) ⇒ [0] 恒为本次查询的 pawn。
                //   若该缓冲被别的 pawn 重建过 ⇒ [0] 不是本次 pawn ⇒ 判据失败 ⇒ 放行原体。
                if (!ReferenceEquals(cached[0], pawn)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                __result = cached;      // 写 __result + return false 才是「跳过原体并采用本值」
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                skipped++;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只记账。上一次构建发生在本作用域内才作数；原体抛异常 ⇒ 不记账。</summary>
        [HarmonyPatch(typeof(RimWorld.SpouseRelationUtility), "GetLoveCluster")]
        [HarmonyPostfix]
        private static void MemoPostfix(Pawn pawn, Exception __exception)
        {
            if (__exception != null) return;   // ⚠ 原体抛异常 ⇒ 缓冲可能是半成品 ⇒ 绝不记账
            try
            {
                if (!Gate.CanUse(State)) return;
                if (passDepth <= 0) return;
                builtPawn = pawn;
                builtInPass = true;
                misses++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            passDepth = 0;
            builtPawn = null;
            builtInPass = false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2471要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2471宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (roomType == null) return "G2471原 Verse.Room 类型解析不到";
            if (spouseType == null) return "G2471原 RimWorld.SpouseRelationUtility 类型解析不到";
            if (bedroomWorkerType == null) return "G2471原 RimWorld.RoomRoleWorker_Bedroom 类型解析不到";
            if (barracksWorkerType == null) return "G2471原 RimWorld.RoomRoleWorker_Barracks 类型解析不到";
            if (mUpdate == null) return "G2471锚点①失败：Verse.Room.UpdateRoomStatsAndRole() 解析不到";
            if (mLoveCluster == null) return "G2471锚点①失败：SpouseRelationUtility.GetLoveCluster(Pawn) 解析不到";
            if (fLoveCluster == null) return "G2471锚点①失败：SpouseRelationUtility.tmpLoveClusterPawns 字段缺失";
            if (!fLoveCluster.IsStatic)
                return "G2471锚点①失败：tmpLoveClusterPawns 不是静态字段（1.7 实测为 static）";
            if (fLoveCluster.FieldType != typeof(List<Pawn>))
                return "G2471锚点①失败：tmpLoveClusterPawns 类型是 " + fLoveCluster.FieldType.FullName
                     + "，要求 List<Pawn>";

            // 锚点①：靶方法形态
            MethodInfo up = mUpdate as MethodInfo;
            if (up == null) return "G2471锚点①失败：UpdateRoomStatsAndRole 不是 MethodInfo";
            if (up.IsStatic) return "G2471锚点①失败：UpdateRoomStatsAndRole 变成 static（1.7 实测为实例方法）";
            if (up.ReturnType != typeof(void))
                return "G2471锚点①失败：UpdateRoomStatsAndRole 返回值类型变成 " + up.ReturnType.FullName;
            if (up.GetParameters().Length != 0)
                return "G2471锚点①失败：UpdateRoomStatsAndRole 参数数=" + up.GetParameters().Length + "，要求 0";
            if (up.Module == null || up.Module.Name != "Assembly-CSharp.dll")
                return "G2471锚点①失败：UpdateRoomStatsAndRole 所属模块是 " + (up.Module == null ? "(null)" : up.Module.Name);

            MethodInfo lc = mLoveCluster as MethodInfo;
            if (lc == null) return "G2471锚点①失败：GetLoveCluster 不是 MethodInfo";
            if (!lc.IsStatic) return "G2471锚点①失败：GetLoveCluster 不再是 static";
            if (lc.ReturnType != typeof(List<Pawn>))
                return "G2471锚点①失败：GetLoveCluster 返回值类型变成 " + lc.ReturnType.FullName;
            ParameterInfo[] lp = lc.GetParameters();
            if (lp.Length != 1 || lp[0].ParameterType != typeof(Pawn))
                return "G2471锚点①失败：GetLoveCluster 参数序列变了（要求 1 个 Pawn）";
            if (lc.Module == null || lc.Module.Name != "Assembly-CSharp.dll")
                return "G2471锚点①失败：GetLoveCluster 所属模块是 " + (lc.Module == null ? "(null)" : lc.Module.Name);

            
            int n1 = InsnCount(mUpdate);
            if (n1 != UpdateInsns)
                return "G2471锚点②失败：Room.UpdateRoomStatsAndRole 指令数=" + n1 + "，要求 " + UpdateInsns;
            int n2 = InsnCount(mLoveCluster);
            if (n2 != LoveClusterInsns)
                return "G2471锚点②失败：SpouseRelationUtility.GetLoveCluster 指令数=" + n2 + "，要求 " + LoveClusterInsns;
            int n3 = InsnCount(mIsBedroom);
            if (n3 != IsBedroomInsns)
                return "G2471锚点②失败：RoomRoleWorker_Bedroom.IsBedroom 指令数=" + n3 + "，要求 " + IsBedroomInsns;
            int n4 = InsnCount(mIsBedroomHelper);
            if (n4 != IsBedroomHelperInsns)
                return "G2471锚点②失败：RoomRoleWorker_Bedroom.IsBedroomHelper 指令数=" + n4 + "，要求 " + IsBedroomHelperInsns;
            int n5 = InsnCount(mBedroomGetScore);
            if (n5 != BedroomGetScoreInsns)
                return "G2471锚点②失败：RoomRoleWorker_Bedroom.GetScore 指令数=" + n5 + "，要求 " + BedroomGetScoreInsns;
            int n6 = InsnCount(mBarracksGetScore);
            if (n6 != BarracksGetScoreInsns)
                return "G2471锚点②失败：RoomRoleWorker_Barracks.GetScore 指令数=" + n6 + "，要求 " + BarracksGetScoreInsns;

            // ★ 锚点③（R4 生效性前提 / 结构前提）：「同一次重算内 IsBedroom 被调 2 次」
            //   —— 这 6 条调用点计数任一漂移 ⇒ 重复结构已变 ⇒ 本模块会退化成静默空转 ⇒ Block。
            int c1 = CountCall(mBarracksGetScore, "RimWorld.RoomRoleWorker_Bedroom", "IsBedroom", 1);
            if (c1 != BarracksIsBedroomCalls)
                return "G2471锚点③失败：Barracks.GetScore 内 IsBedroom 调用数=" + c1 + "，要求 " + BarracksIsBedroomCalls
                     + "（重复结构已变，本模块会退化成静默空转）";
            int c2 = CountCall(mBedroomGetScore, "RimWorld.RoomRoleWorker_Bedroom", "IsBedroom", 1);
            if (c2 != BedroomIsBedroomCalls)
                return "G2471锚点③失败：Bedroom.GetScore 内 IsBedroom 调用数=" + c2 + "，要求 " + BedroomIsBedroomCalls
                     + "（重复结构已变，本模块会退化成静默空转）";
            int c3 = CountCall(mIsBedroom, "RimWorld.RoomRoleWorker_Bedroom", "IsBedroomHelper", 1);
            if (c3 != IsBedroomHelperCalls)
                return "G2471锚点③失败：IsBedroom 内 IsBedroomHelper 调用数=" + c3 + "，要求 " + IsBedroomHelperCalls;
            int c4 = CountCall(mIsBedroomHelper, "RimWorld.SpouseRelationUtility", "GetLoveCluster", 1);
            if (c4 != LoveClusterCalls)
                return "G2471锚点③失败：IsBedroomHelper 内 GetLoveCluster 调用数=" + c4 + "，要求 " + LoveClusterCalls
                     + "（记忆本体不在热路径上 ⇒ 本模块空转）";
            int c5 = CountCall(mUpdate, "System.Linq.Enumerable", "MaxBy", 2);
            if (c5 != RoleMaxByCalls)
                return "G2471锚点③失败：UpdateRoomStatsAndRole 内 Enumerable::MaxBy 调用数=" + c5 + "，要求 " + RoleMaxByCalls
                     + "（角色判定不再在本次调用内 ⇒ 作用域选错）";
            int c6 = CountCall(mUpdate, "Verse.RoomStatWorker", "GetScore", 1);
            if (c6 != StatWorkerGetScoreCalls)
                return "G2471锚点③失败：UpdateRoomStatsAndRole 内 RoomStatWorker::GetScore 调用数=" + c6 + "，要求 " + StatWorkerGetScoreCalls;

            // ★ 锚点④（运行时自证的静态对应面）：GetLoveCluster 必须仍是
            //   「先 Clear(tmpLoveClusterPawns) 再 Add(pawn) 再 BFS(Add(otherPawn)/Contains)，
            
            
            
            
            //   ⚠ 只数「泛型实参恰为 List<Pawn>」的 List 方法 ⇒ tmpStack（Stack<Pawn>）与
            //     tmpLoveRelations（List<DirectPawnRelation>）都不计入。
            int a1 = CountGenericListCall(mLoveCluster, "Clear");
            if (a1 != 1)
                return "G2471锚点④失败：GetLoveCluster 内 List<Pawn>.Clear 调用数=" + a1 + "，要求 1（缓冲复用形态漂移）";
            int a2 = CountGenericListCall(mLoveCluster, "Add");
            if (a2 != 2)
                return "G2471锚点④失败：GetLoveCluster 内 List<Pawn>.Add 调用数=" + a2 + "，要求 2（缓冲复用形态漂移）";
            int a3 = CountGenericListCall(mLoveCluster, "Contains");
            if (a3 != 1)
                return "G2471锚点④失败：GetLoveCluster 内 List<Pawn>.Contains 调用数=" + a3 + "，要求 1（缓冲复用形态漂移）";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.SpouseRelationUtilityZZZ2471") != null)
                return "G2471负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("Verse.RoomZZZ2471") != null)
                return "G2471负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(spouseType, "GetLoveClusterZZZ2471", new Type[] { typeof(Pawn) }, null) != null)
                return "G2471负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(roomType, "UpdateRoomStatsAndRoleZZZ2471", Type.EmptyTypes, null) != null)
                return "G2471负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Field(spouseType, "tmpLoveClusterPawnsZZZ2471") != null)
                return "G2471负对照失败：编造字段名竟然解析到了（判据空转）";
            if (AccessTools.Method(spouseType, "GetLoveCluster", new Type[] { typeof(Pawn), typeof(bool) }, null) != null)
                return "G2471负对照失败：2 参数的 GetLoveCluster 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        /// <summary>
        
        /// ⚠ 返回 -1 = IL 解码失败 ⇒ 调用方必须 Block 而不是判负。
        /// </summary>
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
            if (nCall == 0 || nNull != 0) return -1;   // 解码器自证：解析数为 0 ⇒ 仪器缺陷
            return n;
        }

        /// <summary>
        
        /// ⚠ 只数「泛型实参恰为 List&lt;Pawn&gt;」的 List 方法 ⇒ 不会把 tmpLoveRelations 的 List 也算进来。
        /// </summary>
        private static int CountGenericListCall(MethodBase m, string name)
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
                if (!IsListOfPawn(callee.DeclaringType)) continue;
                n++;
            }
            if (nCall == 0 || nNull != 0) return -1;
            return n;
        }

        /// <summary>声明类型是不是 List&lt;Pawn&gt;。⚠ 泛型实例的 FullName 带类型实参，必须看泛型定义 + 实参。</summary>
        private static bool IsListOfPawn(Type dt)
        {
            if (dt == null) return false;
            if (!dt.IsGenericType) return false;
            try
            {
                if (dt.GetGenericTypeDefinition() != typeof(List<>)) return false;
                Type[] args = dt.GetGenericArguments();
                return args.Length == 1 && args[0] == typeof(Pawn);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// 声明类型匹配。⚠⚠ **必须走 GetGenericTypeDefinition()**：泛型实例的 FullName 带类型实参，
        /// 与泛型定义做字符串全等比较永远为假 ⇒ 判据会静默读成 0。
        /// </summary>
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
                DynamicMethod dm = new DynamicMethod("g2471_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2471 hits=" + hits + " misses=" + misses + " faults=" + faults + " passes=" + passes + " skipped=" + skipped + " depth=" + passDepth + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2471 命中=" + hits + " 放行原体=" + misses + " 故障=" + faults
                 + " 重算次数=" + passes + " 作用域深度=" + passDepth
                 + " 记忆有效=" + builtInPass + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " passes=" + passes + " skipped=" + skipped
                 + " depth=" + passDepth + " builtInPass=" + builtInPass
                 + " targets=" + Targets().Length;
        }
    }
}
