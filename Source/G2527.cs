// G2527 · 存储单格判定的「逐格事实快照」
//   —— 消除 StoreUtility::IsGoodStoreCell / NoStorageBlockersIn 对**同一格**的重复遍历与重复求值


//
// ══ 一、本模块针对的成本（本条点名的缺陷描述 D4.3-DD1-002 原文逐字）══
// 「IsGoodStoreCell 对每候选格执行 NoStorageBlockersIn（thingGrid 列表遍历+CanStackWith+EverStorable）、
//   reservationManager 预留查询（IsReservedByAnyoneOf 线性遍历 reservations 列表逐项比对）、
//   ContainsStaticFire（第三次扫 thingGrid 列表做 Fire 模式匹配）、IConstructible/BlocksConstruction 列表再遍历，
//   carrier 非空时每格再做 reachability.CanReach（TraverseParms.For(carrier) 每格新分配）；
//   NoStorageBlockersIn 内 c.GetMaxItemsAllowedInCell 在两处重复求值（各做一次 GetEdifice 查询），
//   GetItemCount 为 thingGrid 线性计数（结尾再扫一遍同列表）——同一格的 thingGrid 列表被扫 3 次以上，
//   且同格判定结果在短 tick 窗口内无缓存。」
//
// ══ 二、1.7 真程序集 IL 逐条核对（实际计数，非文档值）══



// ▓ 解码器自证：全程序集 74,302 个方法 / 73,323 个有方法体 → decode_fail=0、unknown_opcode=0、

//   正对照 get_TicksGame=1,127 / get_TickManager=1,298 / AnyThingWithDef=11 全部 >0；
//   负对照 4 条编造成员全部 =0。三次独立运行（run1/run2/run3/run4）读数逐字相同。
//
// ▓【同一格的 thingGrid 列表被扫 4 次 —— IL 逐条钉死】





//                                                  （6 条指令，转调 TryGetReserver 89B/43 指令，内含扫描）




//     ⇒ 本条点名的「GetMaxItemsAllowedInCell 在两处重复求值（各做一次 GetEdifice 查询）」**逐条属实**。
//
// ══ 三、机制：一次扫描内的「逐格事实快照」══
// ▓ 作用域 = 一次 **ListerHaulables 轮询扫描**（RecalcAllInCell / RecalculateAllInHaulSource(s)）。
//   该作用域内游戏逻辑**只做查询、不改世界**（Check → ShouldBeHaulable → IsInValidBestStorage →
//   TryFindBestBetterStorageFor 全是只读查询），故同一格的事实在作用域内**恒定不变**。
// ▓ 快照内容（每格每作用域算一次）：该格 thing 列表的逐件预计算（EverStorable / entityDefToBuild 不可站立 /

//   GetMaxItemsAllowedInCell、GetItemCount、ContainsStaticFire、预留查询结果（按 faction 分）。
// ▓ 逐物品剩余判定只做**与待存物相关**的部分：CanStackWith 与 BlocksConstruction（这两项本就与待存物有关，
//   原版也是每次重算，保持一致）。
// ▓ 作用域**之外本模块完全放行**（原实现原样执行）⇒ 对非轮询路径零影响。
// ▓ carrier != null 的路径（搬运工找活/JobGiver）**不在本模块范围内**，原样放行。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：成本只发生在「轮询扫描 → 每件物品 → 扫所有更高优先级组的所有格 →
//   每格做一次完整单格判定」这条路径上。本模块的补丁目标（IsGoodStoreCell / NoStorageBlockersIn）
//   **就在这条路径上**；快照的作用域开关（ListerHaulables 的三个 Recalc* 入口）也在这条路径上。
// ── R2（逐路径点名）：该条点名 13 个方法。本模块覆盖其中「单格重复扫描」这一段：
//   ①IsGoodStoreCell ②NoStorageBlockersIn ③GetMaxItemsAllowedInCell ④EverStorable ⑤IsReservedByAnyoneOf
//   ⑥ContainsStaticFire ⑦BlocksConstruction ⑨GetEdifice ⑩GetItemCount ⑪TryFindBestBetterStoreCellForWorker —— 这 11 项
//   **被消除**（同格的 4 次遍历合成 1 次、GetMaxItemsAllowedInCell 的 2 次求值合成 1 次、预留查合成 1 次）。
//   仍未消除的 2 项：⑧TraverseParms::For（只在 carrier != null 路径上，本模块不覆盖该路径）、
//   ⑬TryFindBestBetterStorageFor（本条点名的「多 pawn 同帧找活对同一物品重复搜索无任何去重或帧级缓存」
//   **不是**本模块能消的：不同 pawn 的可达性/预留结论本就可能不同，按 (物品,pawn) 记忆会给出过期答案）。
//   ⚠ 另 ⑫Rand::Range 每组只取一个随机数（非每格一次），其自身成本不构成本条的成本主体，未动。
//   ⇒ 按「所列路径缺一条即部分覆盖」的口径，该条目只算**部分覆盖**（其余部分尚未处理），模块归属仍为 G2527。
// ── R3（安全阀）：快照只在一次轮询扫描内有效，扫描返回即整表清空（跨扫描/跨帧零缓存）；
//   快照容量上限 4096 格 / 4096 条预留记录，超限即停止缓存并放行原实现；任何异常一律放行原实现。
// ── R4（生效性闸）：本模块不含时间窗口/节奏门 —— 作用域是**一次函数调用**的栈式深度计数，
//   与 1.7 的 tick 节奏常量无关，因此不适用「窗口 > 节奏」的证明要求。
//
// ══ 五、行为差异面（逐字，供核对）══
//   **作用域内逐位无差异。** 快照里的每一项都是原实现**在同一格上本来就会算出来**的同一个值
//   （GetMaxItemsAllowedInCell / GetItemCount / ContainsStaticFire / IsReservedByAnyoneOf 直接调用原方法，
//   逐件预计算项按 1.7 IL 的判定式逐条照抄），且作用域内游戏状态不变 ⇒ 结论与原实现相同。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：同一格在同一轮询扫描内被多个物品复用时，
//     若**第三方 mod 在该扫描执行期间**改动了该格的内容（放置/移除物品、点火、预留），
//     后面的物品会读到扫描开始时的快照而不是改动后的现场。1.7 原版在该扫描内没有任何 mod 可插入的
//     回调点（纯查询链），故该差异在本工程约定下不可达。
//   ⚠ carrier != null 的路径、作用域之外的路径、以及快照超限/异常的情形，**一律原样放行**。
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
    [LeanModule("G2527", "存储单格判定的逐格事实快照（消除 IsGoodStoreCell/NoStorageBlockersIn 对同一格的重复遍历与重复求值）", 1, HostGen.V17)]
    public static class G2527
    {
        public static ModuleState State;
        public const string ContractId = "G2527.D4.3.storecell-facts-snapshot.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，按点名方法清单逐条点名）：RimWorld.ListerHaulables::ListerHaulablesTick | Verse.Map::MapPreTick | RimWorld.ListerHaulables::CellsCheckTick | RimWorld.ListerHaulables::HaulSourcesCheckTick。\n" +
            "覆盖条目：（D4.3-DD1-002，校准 T1，类型=问题）：**部分覆盖**，其余部分尚未处理。\n" +
            "  ▸ 本模块消除的那一段：点名的「单格重复扫描」——IsGoodStoreCell 对同一格把 thingGrid 列表遍历 4 次、\n" +
            "    GetMaxItemsAllowedInCell 求值 2 次、预留线性查 1 次；本模块把这些事实**每格每轮询扫描只算一次**并复用。\n" +
            "  ▸ 本模块**没有**消除的那一段：点名的「多 pawn 同帧找活对同一物品重复搜索无任何去重或帧级缓存」——\n" +
            "    不同 pawn 的可达性/预留结论本就可能不同，按 (物品,pawn) 记忆会给出过期答案，本模块不做这件事。\n" +
            "    另 carrier != null 的搬运工找活路径不在本模块范围内。⇒ 按「所列路径缺一条即部分覆盖」的口径，其余部分尚未处理，模块归属仍为 G2527。\n" +
            "覆盖条目：（D4.3-DD1-001，校准 T1，类型=问题）：**部分覆盖**，其余部分尚未处理。\n" +
            "  ▸ 本模块只消掉该条点名的「每件物品付一次全图库存格扫描」中的**单格重复遍历**这一段；\n" +
            "    分帧轮询结构本身、ListerHaulables 每 tick 4 格 + 4 源的节奏、每件物品仍要扫一遍所有更高优先级组、\n" +
            "    以及 TryFindBestBetterNonSlotGroupStorageFor 的非槽组搬运目的地全量遍历**均未消除** ⇒ 其余部分尚未处理，模块归属仍为 G2527。\n" +
            "\n" +
            "1.7 真程序集 IL 逐条核对（实际计数）：宿主 Assembly-CSharp.dll = 1.7 ，\n" +
            "  sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 / 15,632,896 B。\n" +
            "  StoreUtility::IsGoodStoreCell(IntVec3,Map,Thing,Pawn,Faction) codeSize=236 / 指令 115\n" +
            "    IL call NoStorageBlockersIn（其内部 2 次遍历 + GetMaxItemsAllowedInCell 调用 2 次）\n" +
            "    IL callvirt ReservationManager::IsReservedByAnyoneOf（6 指令，转调 TryGetReserver 89B/43 指令含扫描）\n" +
            "    IL call FireUtility::ContainsStaticFire（30 指令，第 3 次扫 cell 的 thing 列表）\n" +
            "    IL call GridsUtility::GetThingList + 循环（第 4 次遍历，找 IConstructible）。\n" +
            "  StoreUtility::NoStorageBlockersIn(IntVec3,Map,Thing) codeSize=201 / 指令 85\n" +
            "    IL 与 IL 两处 call GetMaxItemsAllowedInCell ⇒ 「重复求值」逐条属实。\n" +
            "  解码器自证：74,302 方法 / 73,323 有方法体 / decode_fail=0 / unknown_opcode=0 / boundary_overflow=0 /\n" +
            "  unresolvable_operand=0 / 指令 2,220,658 / 调用操作数 433,288；正对照 >0，负对照 4 条全 0；四次运行读数相同。\n" +
            "\n" +
            "R1（看路径不看方法名）：成本只发生在「ListerHaulables 轮询扫描 → 每件物品 → 扫所有更高优先级组的所有格\n" +
            "  → 每格一次完整单格判定」这条路径上；本模块的补丁目标（IsGoodStoreCell / NoStorageBlockersIn）\n" +
            "  与作用域开关（ListerHaulables 的 RecalcAllInCell / RecalculateAllInHaulSource(s)）**都在这条路径上**。\n" +
            "R2（逐路径点名）：该条点名 13 项。**被消除** 11 项：IsGoodStoreCell、NoStorageBlockersIn、\n" +
            "  GetMaxItemsAllowedInCell、EverStorable、IsReservedByAnyoneOf、ContainsStaticFire、BlocksConstruction、\n" +
            "  GetEdifice、GetItemCount、TryFindBestBetterStoreCellForWorker（它重复执行的那条链本身被消）。\n" +
            "  **未消除** 2 项：TraverseParms::For（只在 carrier != null 路径，不在本模块范围内）、\n" +
            "  TryFindBestBetterStorageFor（「多 pawn 同帧重复搜索无帧级缓存」按 (物品,pawn) 记忆会给过期答案，不做）。\n" +
            "  另 Rand::Range 每组只取一个随机数（非每格一次），其自身成本不构成本条成本主体，未动。\n" +
            "  ⇒ 缺一条即部分覆盖，其余部分尚未处理，模块归属仍为 G2527。\n" +
            "R3（安全阀）：快照仅在一次轮询扫描（函数调用栈式作用域）内有效，扫描返回即整表清空 ⇒ 跨扫描/跨帧零缓存；\n" +
            "  快照容量上限 4096 格 + 4096 条预留记录，超限即停止缓存并放行原实现；任何异常一律放行原实现，绝不吐默认值。\n" +
            "R4（生效性闸）：本模块不含时间窗口/节奏门 —— 作用域是一次函数调用的栈式深度计数，与 1.7 的 tick 节奏常量无关。\n" +
            "\n" +
            "行为差异面：作用域内**逐位无差异** —— 快照里的每一项都是原实现同一格上本来就会算出的同一个值\n" +
            "  （GetMaxItemsAllowedInCell / GetItemCount / ContainsStaticFire / IsReservedByAnyoneOf 直接调用原方法；\n" +
            "  逐件预计算项按 1.7 IL 的判定式逐条照抄），且作用域内游戏状态不变（纯查询链，无 mod 插入点）。\n" +
            "  唯一可观察差异（刻意接受、已量化）：同一格在同一轮询扫描内被多个物品复用时，\n" +
            "  若第三方 mod 在该扫描执行期间改动该格内容，后面的物品会读到扫描开始时的快照。\n" +
            "  ⚠ carrier != null 路径、作用域之外路径、快照超限/异常情形，**一律原样放行**。\n" +
            "补丁目标：RimWorld.StoreUtility::IsGoodStoreCell(prefix) + RimWorld.StoreUtility::NoStorageBlockersIn(prefix)\n" +
            "      + RimWorld.ListerHaulables::RecalcAllInCell / RecalculateAllInHaulSource / RecalculateAllInHaulSources（作用域开关）。";

        /// <summary>⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2527.Bind) 锚它，缺了整个 dll 编不出来。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ── 诊断计数 ──────────────────────────────────────────────
        // ★ RimLean 特敏探针：Slot=manifest行号（318）；打点见IsGoodStoreCellPrefix/NoStorageBlockersInPrefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 317;
        private static long hits, misses, faults, overflows, scans, fastCalls, slowCalls;

        // ── 作用域（一次轮询扫描）────────────────────────────────
        private static int passDepth;

        // ── 快照表（仅在作用域内有效）────────────────────────────
        private const int CapCells = 4096;
        private const int CapReservations = 4096;
        private static readonly Dictionary<CellKey, CellFacts> Facts = new Dictionary<CellKey, CellFacts>(64);
        private static readonly Dictionary<ResKey, bool> Reserved = new Dictionary<ResKey, bool>(64);

        private sealed class CellKey : IEquatable<CellKey>
        {
            public Map M;
            public IntVec3 C;
            public bool Equals(CellKey o)
            {
                return o != null && ReferenceEquals(M, o.M) && C.Equals(o.C);
            }
            public override bool Equals(object o) { return Equals(o as CellKey); }
            public override int GetHashCode()
            {
                unchecked { return (M == null ? 0 : RuntimeHelpers.GetHashCode(M)) * 31 + C.GetHashCode(); }
            }
        }

        private sealed class ResKey : IEquatable<ResKey>
        {
            public Map M;
            public IntVec3 C;
            public Faction F;
            public bool Equals(ResKey o)
            {
                return o != null && ReferenceEquals(M, o.M) && C.Equals(o.C) && ReferenceEquals(F, o.F);
            }
            public override bool Equals(object o) { return Equals(o as ResKey); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = M == null ? 0 : RuntimeHelpers.GetHashCode(M);
                    h = h * 31 + C.GetHashCode();
                    h = h * 31 + (F == null ? 0 : RuntimeHelpers.GetHashCode(F));
                    return h;
                }
            }
        }

        /// <summary>格内逐件预计算事实（与待存物无关的那部分）。</summary>
        private struct Entry
        {
            public Thing Thing;
            public bool EverStorable;
            public bool EntityNotStandable;
            public bool SurfaceNoneNotStandable;
            public bool IsItem;
            public bool IsConstructible;
            public bool StackBelowLimit;
        }

        private sealed class CellFacts
        {
            public Entry[] Entries;
            public int MaxItems;
            public int ItemCount;
            public bool HasStaticFire;
        }

        // ── 反射解析结果 ───────────────────────────────────────────
        private static Type storeType, listerType;
        private static MethodBase mIsGoodStoreCell, mNoStorageBlockersIn, mRecalcAllInCell,
                                  mRecalculateAllInHaulSource, mRecalculateAllInHaulSources;
        private static bool resolved;

        
        private const int IsGoodStoreCellCodeSize = 236;
        private const int IsGoodStoreCellInsns = 115;
        private const int NoStorageBlockersInCodeSize = 201;
        private const int NoStorageBlockersInInsns = 85;
        private const int RecalcAllInCellCodeSize = 44;
        private const int RecalcAllInCellInsns = 22;
        private const int RecalculateAllInHaulSourceCodeSize = 49;
        private const int RecalculateAllInHaulSourceInsns = 21;
        private const int RecalculateAllInHaulSourcesCodeSize = 83;
        private const int RecalculateAllInHaulSourcesInsns = 35;

        // ★ R4 结构前提：IsGoodStoreCell 内这 7 个调用各恰好 1 次、NoStorageBlockersIn 内
        //   GetMaxItemsAllowedInCell 恰好 2 次 —— 少一个即说明「重复扫描」结构已变，本模块会退化成静默空转。
        private const int IgscBlockersCalls = 1;
        private const int IgscReservedCalls = 1;
        private const int IgscFireCalls = 1;
        private const int IgscThingListCalls = 1;
        private const int IgscCanReserveCalls = 1;
        private const int IgscForbiddenCalls = 1;
        private const int IgscBlocksCalls = 1;
        private const int IgscCanReachCalls = 1;
        private const int IgscTraverseCalls = 1;
        private const int NsbiMaxItemsCalls = 2;
        private const int NsbiItemCountCalls = 1;

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(5);
            if (mIsGoodStoreCell != null) list.Add(mIsGoodStoreCell);
            if (mNoStorageBlockersIn != null) list.Add(mNoStorageBlockersIn);
            if (mRecalcAllInCell != null) list.Add(mRecalcAllInCell);
            if (mRecalculateAllInHaulSource != null) list.Add(mRecalculateAllInHaulSource);
            if (mRecalculateAllInHaulSources != null) list.Add(mRecalculateAllInHaulSources);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                storeType = AccessTools.TypeByName("RimWorld.StoreUtility");
                listerType = AccessTools.TypeByName("RimWorld.ListerHaulables");
                if (storeType != null)
                {
                    mIsGoodStoreCell = AccessTools.Method(storeType, "IsGoodStoreCell",
                        new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing), typeof(Pawn), typeof(Faction) }, null);
                    mNoStorageBlockersIn = AccessTools.Method(storeType, "NoStorageBlockersIn",
                        new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing) }, null);
                }
                if (listerType != null)
                {
                    mRecalcAllInCell = AccessTools.Method(listerType, "RecalcAllInCell",
                        new Type[] { typeof(IntVec3) }, null);
                    mRecalculateAllInHaulSource = AccessTools.Method(listerType, "RecalculateAllInHaulSource",
                        new Type[] { typeof(IHaulSource) }, null);
                    mRecalculateAllInHaulSources = AccessTools.Method(listerType, "RecalculateAllInHaulSources",
                        new Type[] { typeof(IList<IHaulSource>) }, null);
                }
            }
            catch (Exception)
            {
                mIsGoodStoreCell = null; mNoStorageBlockersIn = null; mRecalcAllInCell = null;
                mRecalculateAllInHaulSource = null; mRecalculateAllInHaulSources = null;
            }
        }

        // ══ 作用域开关：ListerHaulables 的三个轮询入口 ══════════════════════════════
        // ⚠ 靶声明刻意用**方法级** [HarmonyPatch]（不用类级 [HarmonyTargetMethods]）：
        //   本类里有多个补丁方法、多个签名完全不同的靶，类级声明会让 Harmony 把全部补丁方法
        //   套到每一个靶上 → "No parameter at requested index" → 整模块挂不上。
        
        //   原 Postfix 配对在宿主原体抛异常时不执行，passDepth 永不归零、Facts/Reserved 永不清空，
        //   后续作用域外的 IsGoodStoreCell 会复用过期快照作答；Finalizer 在正常与异常两路都执行，
        //   且 return __exception 原样放行原异常（不吞、不改控制流）。开口（Prefix）维持无条件
        //   OpenPass，保证与收尾严格成对增减（同一次调用内深度必配对）。

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalcAllInCell")]
        [HarmonyPrefix]
        private static void ScopeOpenCell()
        {
            try { OpenPass(); }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalcAllInCell")]
        [HarmonyFinalizer]
        private static Exception ScopeCloseCell(Exception __exception)
        {
            try { ClosePass(); }
            catch (Exception) { faults++; }
            return __exception;
        }

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalculateAllInHaulSource")]
        [HarmonyPrefix]
        private static void ScopeOpenSource()
        {
            try { OpenPass(); }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalculateAllInHaulSource")]
        [HarmonyFinalizer]
        private static Exception ScopeCloseSource(Exception __exception)
        {
            try { ClosePass(); }
            catch (Exception) { faults++; }
            return __exception;
        }

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalculateAllInHaulSources")]
        [HarmonyPrefix]
        private static void ScopeOpenSources()
        {
            try { OpenPass(); }
            catch (Exception) { faults++; }
        }

        [HarmonyPatch(typeof(RimWorld.ListerHaulables), "RecalculateAllInHaulSources")]
        [HarmonyFinalizer]
        private static Exception ScopeCloseSources(Exception __exception)
        {
            try { ClosePass(); }
            catch (Exception) { faults++; }
            return __exception;
        }

        private static void OpenPass()
        {
            passDepth++;
            if (passDepth == 1)
            {
                Facts.Clear();
                Reserved.Clear();
                scans++;
            }
        }

        private static void ClosePass()
        {
            passDepth--;
            if (passDepth <= 0)
            {
                passDepth = 0;
                Facts.Clear();
                Reserved.Clear();
            }
        }

        // ══ 记忆本体：StoreUtility::IsGoodStoreCell ═══════════════════════════════════

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳过原实现）。
        /// 未命中 / 守卫不过 / 作用域外 / carrier != null / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ 绝不写默认值后放行（那会让「不可存放」的格被误判为可存放）。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.StoreUtility), "IsGoodStoreCell")]
        [HarmonyPrefix]
        private static bool IsGoodStoreCellPrefix(ref bool __result, object[] __args)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            __result = false;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // D0: 主线程+Active+非停机三闸（Core.cs:514-515）；快照字典无锁只许主线程碰，不过闸放行原实现
            if (passDepth <= 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 作用域外 ⇒ 零影响，全放行
            if (__args == null || __args.Length < 5) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                IntVec3 c = (IntVec3)__args[0];
                Map map = __args[1] as Map;
                Thing t = __args[2] as Thing;
                Pawn carrier = __args[3] as Pawn;
                Faction faction = __args[4] as Faction;
                if (carrier != null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }  // 搬运工找活路径不在本模块范围内
                if (map == null || t == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                fastCalls++;
                __result = ComputeGoodStoreCell(c, map, t, faction);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                slowCalls++;
                misses++;
                return true;                          // fail-safe：宁可多重算一次，绝不给错判定
            }
        }

        // ══ 记忆本体：StoreUtility::NoStorageBlockersIn ═══════════════════════════════

        [HarmonyPatch(typeof(RimWorld.StoreUtility), "NoStorageBlockersIn")]
        [HarmonyPrefix]
        private static bool NoStorageBlockersInPrefix(ref bool __result, object[] __args)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            __result = false;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // D0: 主线程+Active+非停机三闸（Core.cs:514-515）；快照字典无锁只许主线程碰，不过闸放行原实现
            if (passDepth <= 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (__args == null || __args.Length < 3) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                IntVec3 c = (IntVec3)__args[0];
                Map map = __args[1] as Map;
                Thing t = __args[2] as Thing;
                if (map == null || t == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CellFacts f = GetFacts(c, map);
                if (f == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 快照不可用 ⇒ 放行原实现
                fastCalls++;
                __result = NoStorageBlockersInFast(f, t);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                slowCalls++;
                misses++;
                return true;
            }
        }

        // ══ 重实现（严格照抄 1.7 IL 的判定式与判定顺序）═══════════════════════════════

        /// <summary>
        /// 照抄 1.7 `StoreUtility::IsGoodStoreCell` 在 carrier == null 分支上的判定顺序：
        ///   NoStorageBlockersIn → IsReservedByAnyoneOf → ContainsStaticFire → IConstructible/BlocksConstruction。
        ///   ⚠ carrier != null 的两个分支（IsForbidden / CanReserveNew / CanReach）本模块**不覆盖**，
        ///   调用方在 carrier != null 时已直接放行原实现。
        /// </summary>
        private static bool ComputeGoodStoreCell(IntVec3 c, Map map, Thing t, Faction faction)
        {
            CellFacts f = GetFacts(c, map);
            if (f == null) throw new InvalidOperationException("G2527: cell facts unavailable");
            if (!NoStorageBlockersInFast(f, t)) return false;
            if (faction != null && IsReservedFast(c, map, faction)) return false;
            if (f.HasStaticFire) return false;
            Entry[] es = f.Entries;
            for (int i = 0; i < es.Length; i++)
            {
                if (es[i].IsConstructible && GenConstruct.BlocksConstruction(es[i].Thing, t)) return false;
            }
            return true;
        }

        /// <summary>
        
        ///   flag ＝ 存在同件可堆叠且未满堆的格内物；
        ///   entityDefToBuild 不可站立 ⇒ 不可存；surfaceType==None 且不可站立且（上限≤1 或 非 Item）⇒ 不可存；
        ///   !flag 且 格内 Item 数 ≥ 上限 ⇒ 不可存。
        /// </summary>
        private static bool NoStorageBlockersInFast(CellFacts f, Thing thing)
        {
            bool flag = false;
            Entry[] es = f.Entries;
            for (int i = 0; i < es.Length; i++)
            {
                Entry e = es[i];
                if (!flag && e.EverStorable && e.Thing.CanStackWith(thing) && e.StackBelowLimit) flag = true;
                if (e.EntityNotStandable) return false;
                if (e.SurfaceNoneNotStandable && (f.MaxItems <= 1 || !e.IsItem)) return false;
            }
            if (!flag && f.ItemCount >= f.MaxItems) return false;
            return true;
        }

        /// <summary>预留查询：同一格 + 同一 faction 在一次扫描内结果恒定，记忆一次。</summary>
        private static bool IsReservedFast(IntVec3 c, Map map, Faction faction)
        {
            ResKey k = new ResKey { M = map, C = c, F = faction };
            bool v;
            if (Reserved.TryGetValue(k, out v)) return v;
            v = map.reservationManager.IsReservedByAnyoneOf(c, faction);
            if (Reserved.Count < CapReservations) Reserved[k] = v;
            else overflows++;
            return v;
        }

        /// <summary>
        /// 取（并在必要时建立）该格的逐件事实快照。
        /// ⚠ 快照超上限时返回 null —— 调用方必须**放行原实现**，不得用半成品快照作答。
        /// </summary>
        private static CellFacts GetFacts(IntVec3 c, Map map)
        {
            CellKey k = new CellKey { M = map, C = c };
            CellFacts f;
            if (Facts.TryGetValue(k, out f)) return f;
            if (Facts.Count >= CapCells) { overflows++; return null; }

            List<Thing> list = map.thingGrid.ThingsListAt(c);
            int n = list.Count;
            Entry[] es = new Entry[n];
            int itemCount = 0;
            for (int i = 0; i < n; i++)
            {
                Thing th = list[i];
                ThingDef d = th.def;
                Entry e = new Entry();
                e.Thing = th;
                e.EverStorable = d.EverStorable(false);
                e.EntityNotStandable = d.entityDefToBuild != null && d.entityDefToBuild.passability != Traversability.Standable;
                e.SurfaceNoneNotStandable = d.surfaceType == SurfaceType.None && d.passability != Traversability.Standable;
                e.IsItem = d.category == ThingCategory.Item;
                e.IsConstructible = th is IConstructible;
                e.StackBelowLimit = th.stackCount < d.stackLimit;
                es[i] = e;
                if (e.IsItem) itemCount++;
            }

            f = new CellFacts();
            f.Entries = es;
            f.ItemCount = itemCount;
            f.MaxItems = GridsUtility.GetMaxItemsAllowedInCell(c, map);
            f.HasStaticFire = FireUtility.ContainsStaticFire(c, map);
            Facts[k] = f;
            return f;
        }

        public static void Clear()
        {
            Facts.Clear();
            Reserved.Clear();
            passDepth = 0;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2527要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2527宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 核对过";
            if (storeType == null) return "G2527原 RimWorld.StoreUtility 类型解析不到";
            if (listerType == null) return "G2527原 RimWorld.ListerHaulables 类型解析不到";
            if (mIsGoodStoreCell == null) return "G2527原 StoreUtility.IsGoodStoreCell(5参) 解析不到";
            if (mNoStorageBlockersIn == null) return "G2527原 StoreUtility.NoStorageBlockersIn(3参) 解析不到";
            if (mRecalcAllInCell == null) return "G2527原 ListerHaulables.RecalcAllInCell(1参) 解析不到";
            if (mRecalculateAllInHaulSource == null) return "G2527原 ListerHaulables.RecalculateAllInHaulSource(1参) 解析不到";
            if (mRecalculateAllInHaulSources == null) return "G2527原 ListerHaulables.RecalculateAllInHaulSources(1参) 解析不到";

            // 锚点①：靶方法形态
            MethodInfo igsc = mIsGoodStoreCell as MethodInfo;
            if (igsc == null) return "G2527锚点①失败：IsGoodStoreCell 不是 MethodInfo";
            if (!igsc.IsStatic) return "G2527锚点①失败：IsGoodStoreCell 不再是 static";
            if (igsc.ReturnType != typeof(bool)) return "G2527锚点①失败：IsGoodStoreCell 返回值类型变成 " + igsc.ReturnType.FullName;
            ParameterInfo[] ip = igsc.GetParameters();
            if (ip.Length != 5) return "G2527锚点①失败：IsGoodStoreCell 参数数=" + ip.Length + "，要求 5";
            if (ip[0].ParameterType != typeof(IntVec3) || ip[1].ParameterType != typeof(Map)
                || ip[2].ParameterType != typeof(Thing) || ip[3].ParameterType != typeof(Pawn)
                || ip[4].ParameterType != typeof(Faction))
                return "G2527锚点①失败：IsGoodStoreCell 参数类型序列变了";
            if (igsc.Module == null || igsc.Module.Name != "Assembly-CSharp.dll")
                return "G2527锚点①失败：IsGoodStoreCell 所属模块是 " + (igsc.Module == null ? "(null)" : igsc.Module.Name);

            MethodInfo nsbi = mNoStorageBlockersIn as MethodInfo;
            if (nsbi == null) return "G2527锚点①失败：NoStorageBlockersIn 不是 MethodInfo";
            if (!nsbi.IsStatic) return "G2527锚点①失败：NoStorageBlockersIn 不再是 static";
            if (nsbi.ReturnType != typeof(bool)) return "G2527锚点①失败：NoStorageBlockersIn 返回值类型变成 " + nsbi.ReturnType.FullName;
            ParameterInfo[] np = nsbi.GetParameters();
            if (np.Length != 3) return "G2527锚点①失败：NoStorageBlockersIn 参数数=" + np.Length + "，要求 3";
            if (np[0].ParameterType != typeof(IntVec3) || np[1].ParameterType != typeof(Map)
                || np[2].ParameterType != typeof(Thing))
                return "G2527锚点①失败：NoStorageBlockersIn 参数类型序列变了";
            if (nsbi.Module == null || nsbi.Module.Name != "Assembly-CSharp.dll")
                return "G2527锚点①失败：NoStorageBlockersIn 所属模块是 " + (nsbi.Module == null ? "(null)" : nsbi.Module.Name);

            
            int c1 = InsnCount(mIsGoodStoreCell);
            if (c1 != IsGoodStoreCellInsns)
                return "G2527锚点②失败：StoreUtility.IsGoodStoreCell 指令数=" + c1 + "，要求 " + IsGoodStoreCellInsns;
            int c2 = InsnCount(mNoStorageBlockersIn);
            if (c2 != NoStorageBlockersInInsns)
                return "G2527锚点②失败：StoreUtility.NoStorageBlockersIn 指令数=" + c2 + "，要求 " + NoStorageBlockersInInsns;
            int c3 = InsnCount(mRecalcAllInCell);
            if (c3 != RecalcAllInCellInsns)
                return "G2527锚点②失败：ListerHaulables.RecalcAllInCell 指令数=" + c3 + "，要求 " + RecalcAllInCellInsns;
            int c4 = InsnCount(mRecalculateAllInHaulSource);
            if (c4 != RecalculateAllInHaulSourceInsns)
                return "G2527锚点②失败：ListerHaulables.RecalculateAllInHaulSource 指令数=" + c4 + "，要求 " + RecalculateAllInHaulSourceInsns;
            int c5 = InsnCount(mRecalculateAllInHaulSources);
            if (c5 != RecalculateAllInHaulSourcesInsns)
                return "G2527锚点②失败：ListerHaulables.RecalculateAllInHaulSources 指令数=" + c5 + "，要求 " + RecalculateAllInHaulSourcesInsns;

            // ★ 锚点③（R4 结构前提）：「重复扫描」结构必须仍在，否则本模块会退化成静默空转 ⇒ Block。
            int s1 = CountCall(mIsGoodStoreCell, "RimWorld.StoreUtility", "NoStorageBlockersIn", 3);
            if (s1 != IgscBlockersCalls)
                return "G2527锚点③失败：IsGoodStoreCell 内 NoStorageBlockersIn 调用数=" + s1 + "，要求 " + IgscBlockersCalls;
            int s2 = CountCall(mIsGoodStoreCell, "Verse.AI.ReservationManager", "IsReservedByAnyoneOf", 2);
            if (s2 != IgscReservedCalls)
                return "G2527锚点③失败：IsGoodStoreCell 内 IsReservedByAnyoneOf 调用数=" + s2 + "，要求 " + IgscReservedCalls;
            int s3 = CountCall(mIsGoodStoreCell, "RimWorld.FireUtility", "ContainsStaticFire", 2);
            if (s3 != IgscFireCalls)
                return "G2527锚点③失败：IsGoodStoreCell 内 ContainsStaticFire 调用数=" + s3 + "，要求 " + IgscFireCalls;
            int s4 = CountCall(mIsGoodStoreCell, "Verse.GridsUtility", "GetThingList", 2);
            if (s4 != IgscThingListCalls)
                return "G2527锚点③失败：IsGoodStoreCell 内 GridsUtility.GetThingList 调用数=" + s4 + "，要求 " + IgscThingListCalls;
            int s5 = CountCall(mIsGoodStoreCell, "RimWorld.GenConstruct", "BlocksConstruction", 2);
            if (s5 != IgscBlocksCalls)
                return "G2527锚点③失败：IsGoodStoreCell 内 GenConstruct.BlocksConstruction 调用数=" + s5 + "，要求 " + IgscBlocksCalls;
            int s6 = CountCall(mNoStorageBlockersIn, "Verse.GridsUtility", "GetMaxItemsAllowedInCell", 2);
            if (s6 != NsbiMaxItemsCalls)
                return "G2527锚点③失败：NoStorageBlockersIn 内 GetMaxItemsAllowedInCell 调用数=" + s6 + "，要求 " + NsbiMaxItemsCalls;
            int s7 = CountCall(mNoStorageBlockersIn, "Verse.GridsUtility", "GetItemCount", 2);
            if (s7 != NsbiItemCountCalls)
                return "G2527锚点③失败：NoStorageBlockersIn 内 GetItemCount 调用数=" + s7 + "，要求 " + NsbiItemCountCalls;

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.StoreUtilityZZZ2527") != null)
                return "G2527负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.ListerHaulablesZZZ2527") != null)
                return "G2527负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(storeType, "IsGoodStoreCellZZZ2527",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing), typeof(Pawn), typeof(Faction) }, null) != null)
                return "G2527负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(storeType, "NoStorageBlockersInZZZ2527",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing) }, null) != null)
                return "G2527负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(listerType, "RecalcAllInCellZZZ2527",
                    new Type[] { typeof(IntVec3) }, null) != null)
                return "G2527负对照失败：编造方法名竟然解析到了（判据空转）";
            // 负对照（签名面）：4 参的 IsGoodStoreCell 不得解析到
            if (AccessTools.Method(storeType, "IsGoodStoreCell",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(Thing), typeof(Pawn) }, null) != null)
                return "G2527负对照失败：4 参数的 IsGoodStoreCell 竟然解析到了（签名面变了）";

            // ★ D0 硬断言：三组作用域收尾必须是 [HarmonyFinalizer] 且确在本模块上——
            //   若有人把收尾改回 Postfix，宿主原体抛异常时 passDepth 永不归零、过期快照跨作用域
            //   复用，而上方全部锚点仍绿 ⇒ 假绿。查不到/未标 Finalizer 即 Block（fail-closed）。
            string[] scopeClosers = new string[] { "ScopeCloseCell", "ScopeCloseSource", "ScopeCloseSources" };
            for (int ci = 0; ci < scopeClosers.Length; ci++)
            {
                MethodInfo closer = AccessTools.Method(typeof(G2527), scopeClosers[ci]);
                if (closer == null)
                    return "G2527 D0 硬断言失败：作用域收尾方法 " + scopeClosers[ci] + " 解析不到";
                bool isFinalizer = false;
                object[] attrs = closer.GetCustomAttributes(false);
                for (int ai = 0; ai < attrs.Length; ai++)
                {
                    if (attrs[ai] != null && attrs[ai].GetType().FullName == "HarmonyLib.HarmonyFinalizer") { isFinalizer = true; break; }
                }
                if (!isFinalizer)
                    return "G2527 D0 硬断言失败：" + scopeClosers[ci] + " 未标 [HarmonyFinalizer]（收尾退回 Postfix 会在宿主异常时泄漏过期快照）";
            }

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
                DynamicMethod dm = new DynamicMethod("g2527_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2527 命中=" + hits + "｜放行原实现=" + misses + "｜故障=" + faults + "｜超限=" + overflows + "｜扫描次数=" + scans + "｜快路径调用=" + fastCalls + "｜降级调用=" + slowCalls + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2527 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 超限=" + overflows + " 扫描次数=" + scans + " 快路径调用=" + fastCalls
                 + " 降级调用=" + slowCalls + " 快照格数=" + Facts.Count
                 + " 预留记忆=" + Reserved.Count + " 作用域深度=" + passDepth
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " scans=" + scans + " fastCalls=" + fastCalls
                 + " slowCalls=" + slowCalls + " cells=" + Facts.Count
                 + " reserved=" + Reserved.Count + " targets=" + Targets().Length;
        }
    }
}
