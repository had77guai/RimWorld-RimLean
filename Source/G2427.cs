// G2427 · 浮菜单构建内「同参 CanReserveAndReach」去重
//   —— 消除 CaptureEntity 捕获实体选项对同一 LINQ 惰性序列的**二次枚举**

// 合同：G2427.D9.5.floatmenu-canreserveandreach-buildmemo.v1
//

// 「FloatMenuOptionProvider_CaptureEntity对AllBuildingsColonistOfClass<Building_HoldingPlatform>过滤空置后
//   逐个CanReserveAndReach再交给ClosestThing_Global_Reachable求最近（724026-724033），随后724050行
//   buildings.Count()对同一LINQ惰性序列二次枚举（CanReserveAndReach全部重跑一遍）仅为判断是否多于1个」
//
// ══ 二、1.7 真程序集 IL 实读（本地探针实测）══

//   宿主程序集 15,632,896 B；0Harmony.dll = c8ef7856… / 2,532,864 B / 3.0.0.0。
//
// ▓【二次枚举的机械结构】`RimWorld.FloatMenuOptionProvider_CaptureEntity+<GetOptionsFor>d__9::MoveNext`
//   （**298 条指令**，编译器生成的迭代器状态机）：
//     IL[ 99-112] `buildings = FirstSelectedPawn.Map.listerBuildings
//                       .AllBuildingsColonistOfClass<Building_HoldingPlatform>()
//                       .Where(<GetOptionsFor>b__0)`            ← **惰性序列**，存进字段 `<buildings>5__2`

//                       ← **第 1 次枚举**：ClosestThing 内部 foreach 整个 Where 序列

//   ⇒ 谓词 `<GetOptionsFor>b__0` 被**逐位相同**地调用两遍。
//
// ▓【谓词本体】`RimWorld.FloatMenuOptionProvider_CaptureEntity+<>c__DisplayClass9_0::<GetOptionsFor>b__0`
//   （**18 条指令**，实例方法，assembly 可见）：
//     IL[ 0- 2] `if (x.Occupied) return false;`                ← 过滤"空置"
//     IL[ 3-14] `return ReservationUtility::CanReserveAndReach(FirstSelectedPawn, (LocalTargetInfo)x,


//   ⇒ 两次枚举的实参**逐位相同**（同一个 pawn、同一座建筑、同一组 parms）。
//

//   = `ReachabilityUtility::CanReach/7`（region 级可达性判定，走 1.7 自带的 Reachability 缓存）
//   + `ReservationManager::CanReserve/6`（243 条指令：物理交互预留 / 已占用 / 已预留 / 层与占用上限判定）。
//
// ▓【可安全跳过的机械证明（全程序集字段普查，非推测）】
//   `ReservationManager::CanReserve` 全程序集**唯一**的可写状态是私有临时缓冲 `tmpReservers`
//   ——字段普查结果：写入 1 处（`.ctor`，构造时 new 一个空 List）、读取 3 处（**全部在 CanReserve 内部**

//   ⇒ 跳过一次 CanReserveAndReach **不可能**留下任何可观察状态。
//   ⇒ `CanReserveAndReach` 是**纯谓词**，同参重复求值必然同解 ⇒ 复用第一次的答案是逐位等价的。
//
// ══ 三、机制 ══
//   **构建作用域记忆**。作用域 = 一次 `RimWorld.FloatMenuMakerMap::GetProviderOptions` 调用
//   （浮菜单 provider 扇出，全部 provider 的选项构建都在这里面跑；1.7 IL 实读：


//    `foreach` 里被**完整枚举**，两次枚举都在本调用内）。
//   记忆键 = (pawn 实例, target 的 Thing 实例 / Cell, PathEndMode, Danger, maxPawns, stackCount,
//             layer 实例, ignoreOtherReservations)，值 = bool。
//   命中 ⇒ 写 `__result` 并 **return false**（整条 CanReach + CanReserve 链不再执行）。
//   未命中 / 守卫不过 / 表满 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ 作用域外（buildDepth<=0）本模块**完全放行**，对全游戏零影响。
//   ⚠ 作用域结束（GetProviderOptions 返回）即**清空整表** ⇒ 跨构建 / 跨帧零缓存。
//
// ══ 四、路径归属 / 点名覆盖 / 安全阀 ══
// ── 路径归属（看路径不看方法名）：成本只发生在「CaptureEntity 捕获选项构建 ⇒ 同一惰性序列被枚举两遍」这条路径上。
//    路径 = FloatMenuMakerMap.GetProviderOptions → provider.GetOptionsFor → 迭代器 MoveNext
//          → GenClosest.ClosestThing_Global_Reachable（第 1 遍） → 迭代器 MoveNext 续跑
//          → Enumerable.Count（第 2 遍） → 谓词 CanReserveAndReach（第 2 次）。
//    本模块的补丁目标（CanReserveAndReach + GetProviderOptions）**都在这条路径上**。
// ── 点名覆盖（逐路径点名）：该条点名 **7** 条路径，本模块**只覆盖其中「枚举双份」这一段重复**：
//    `Verse.AI.ReservationUtility::CanReserveAndReach` 的**重复求值**被消除；
//    而 ①`GenClosest::ClosestThing_Global_Reachable` 的**全图搜索本体**、
//      ②`GenClosest::ClosestThingReachable`（CarryDeathrestingToCasket / CarryToShuttle 族）、
//      ③`ListerBuildings::AllBuildingsColonistOfClass` 的**全图枚举本体**、
//      ④`ThingRequest::ForDef` 的**全图列表构造本体**、
//      ⑤⑥`FloatMenuOptionProvider_CarryingPawn::CaptureEntity` / `::CarryToCasket`

//            —— 1.7 IL 实读证实**全程序集** `ClosestThing_Global_Reachable` 在浮菜单侧的调用点是
//            `FloatMenuOptionProvider_CaptureEntity+<GetOptionsFor>d__9::MoveNext` 与
//            `FloatMenuOptionProvider_TransferEntity+<GetOptionsFor>d__9::MoveNext`；
//            CarryingPawn 一族的 CaptureEntity 走的是 `ReachabilityUtility::CanReach`，**不是** GenClosest
//            —— 此处如实记录为**点名清单瑕疵**，不据此改变条目判定）、
//      ⑦「一次点击内多 provider 串行执行各自独立搜索」—— 这 6 条**仍然每帧执行一次**，
//      本模块没有消除它们的**单次**成本（只是把双份枚举降成一份）。
//    ⇒ 点名清单缺一条即视为只覆盖了一部分，本模块只消掉其中一段，模块为 G2427。
// ── 安全阀：记忆表仅在**一次** `FloatMenuMakerMap::GetProviderOptions` 调用期间有效，该调用返回即清空；
//    表容量上限 1024 条，超限整表作废并计数；作用域外完全放行；任何异常一律放行原实现。
//    ⇒ 跨构建 / 跨帧**零缓存**，不存在过期答案。
//
// ══ 五、行为差异面（逐字，供对照）══
//   **在作用域内，逐位无差异。** 两次枚举之间只隔着一段"构造 FloatMenuOption + 翻译字符串"的纯计算

//   而 `CanReserveAndReach` 已由字段普查证明是**纯谓词**（唯一可写状态 tmpReservers 只在 CanReserve 内部被读写）。
//   ⇒ 第二次枚举复用第一次的答案，与原版重新求值的结果**逐位相同**。
//   ⚠ 唯一可观察差异（刻意接受、已量化）：**若第三方 mod 在同一次 GetProviderOptions 执行期间**
//     （即两次枚举之间）改变某座 HoldingPlatform 的占用/预留状态，则第二次枚举会沿用第一次的答案。
//     1.7 原版在该段没有任何 mod 可插入的回调点（纯计算），故该差异在本工程判定标准下不可达。
//   ⚠ 跨构建绝不缓存：下一次 GetProviderOptions 调用一律重新求值 ⇒ 浮菜单每 4 帧重验的语义不变。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2427", "浮菜单构建内同参 CanReserveAndReach 去重（消除 CaptureEntity 捕获选项对同一惰性序列的二次枚举）", 2, HostGen.V17)]
    public static class G2427
    {
        public static ModuleState State;
        private const int Slot = 334;
        public const string ContractId = "G2427.D9.5.floatmenu-canreserveandreach-buildmemo.v1";

        public const string ContractDescription =
        "\n" +
        "同靶说明（同靶共存判定 + 组合实测）：本模块与 G2431、G403 同挂 RimWorld.FloatMenuMakerMap::GetProviderOptions(FloatMenuContext,List`1)；写集——本模块只写自有的 buildDepth 与 Memo 记忆表，G2431 只写自有的 [ThreadStatic] skipDepth 与 skipped/passed/clicks 计数，G403 是打补丁期转译器、运行期不写任何宿主或自有状态 ⇒ 三块写集互不相交；组合实测——三者同装后该靶指令数 207 / bodyLen 615 前后不变，Harmony 生成 _Patch1/_Patch2/_Patch3 三个包装，三个模块的 Validate 全部 PASS ⇒ 两个改写同时在场、互不破坏，判「A 可共存」，该同靶对的共存判定已全覆盖；分工——本模块负责浮菜单构建作用域内的同参去重记忆，G2431 负责 provider 扇出的跳体短路，G403 负责把 Enumerable::Any<Pawn> 换成自有 AnyNonEmpty；本模块的条目终态与既有判定一致，本次说明只追加同靶证据与共存结论。\n" +
            "本模块消除的成本（类型：问题）\n" +
            "点名清单中「CaptureEntity 对同一 LINQ 惰性序列枚举双份」这一段重复成本\n" +
            "右键一个可被捕获的实体时，游戏要找出最近的空置捕获台。它先把全图的捕获台筛成一个**惰性**序列，\n" +
            "一边筛一边逐个问「这个殖民者能不能走到并预留它」；筛完只为了判断「是不是多于一个台子」，\n" +
            "又把这个惰性序列**重新数了一遍** —— 于是每个台子的「能不能走过去并预留」被**重算第二次**。\n" +
            "1.7 IL 实读钉死：那个筛选谓词体内就是一次完整的可达性 + 预留判定，且两次枚举的实参逐位相同。\n" +
            "机制：**构建作用域记忆**。记忆只在一次「浮菜单 provider 扇出」调用期间有效，\n" +
            "该调用一返回就整表清空（跨构建、跨帧零缓存）；作用域之外本模块完全放行，对全游戏零影响。\n" +
            "命中时直接作答并跳过原实现，未命中/守卫不过/表满/任何异常一律放行原实现，绝不吐默认值。\n" +
            "⚠ 覆盖边界（如实登记）：该条点名 7 条路径，本模块**只消掉其中「枚举双份」这一段重复**，\n" +
            "   全图最近物搜索本体（ClosestThing_Global_Reachable / ClosestThingReachable）、\n" +
            "   全图捕获台枚举本体（AllBuildingsColonistOfClass）、全图清单构造本体（ThingRequest::ForDef）、\n" +
            "   以及「一次点击内多 provider 各搜一遍」这 6 条**仍然每帧执行一次**，\n" +
            "   本模块没有消除它们的单次成本。\n" +
            "   ⇒ 点名清单缺一条即视为只覆盖了一部分，本模块只消掉其中一段，模块为 G2427。\n" +
            "⚠ 点名清单瑕疵（如实记录，不据此改变判定）：清单点名的是 FloatMenuOptionProvider_CarryingPawn 一族的\n" +
            "   CaptureEntity / CarryToCasket，而原文点的是 FloatMenuOptionProvider_CaptureEntity。\n" +
            "   1.7 IL 实读证实：全程序集 ClosestThing_Global_Reachable 在浮菜单侧的调用点是\n" +
            "   FloatMenuOptionProvider_CaptureEntity 与 FloatMenuOptionProvider_TransferEntity 两个迭代器；\n" +
            "   CarryingPawn 一族走的是 ReachabilityUtility::CanReach，不是 GenClosest。\n" +
            "安全阀：记忆表仅在一次 FloatMenuMakerMap::GetProviderOptions 调用期间有效，该调用返回即清空；\n" +
            "   表容量上限 1024 条，超限整表作废并计数；作用域外完全放行；任何异常一律放行原实现。\n" +
            "   ⇒ 跨构建 / 跨帧零缓存，不存在过期答案。\n" +
            "⚠ 行为差异面：作用域内**逐位无差异** —— 两次枚举之间只有构造选项与翻译字符串的纯计算，\n" +
            "   而 CanReserveAndReach 已由全程序集字段普查证明是纯谓词（唯一可写状态 tmpReservers 只在\n" +
            "   CanReserve 内部被读写）。唯一可观察差异：第三方 mod 若在同一次 provider 扇出内部改变某座\n" +
            "   HoldingPlatform 的占用/预留状态，第二次枚举会沿用第一次的答案（1.7 原版该段无可插入回调点）。\n" +
            "补丁目标：Verse.AI.ReservationUtility::CanReserveAndReach（记忆本体，prefix 命中写 __result 并 return false）\n" +
            "      + RimWorld.FloatMenuMakerMap::GetProviderOptions（作用域开关，prefix 开深度 / Finalizer 关深度，原体抛异常也关得上）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2427.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults, overflows, builds;

        // ── 作用域深度（>0 表示正处于一次浮菜单 provider 扇出内）──
        private static int buildDepth;

        // ── 记忆键 ────────────────────────────────────────────────
        private sealed class Key : IEquatable<Key>
        {
            public Pawn P;            // 申请人（pawn 实例）
            public Thing T;           // target 的 Thing（cell 型 target 为 null）
            public IntVec3 C;         // target 的 Cell
            public Verse.AI.PathEndMode M;
            public Danger D;
            public int MP;            // maxPawns
            public int SC;            // stackCount
            public ReservationLayerDef L;
            public bool IO;           // ignoreOtherReservations

            public bool Equals(Key o)
            {
                if (ReferenceEquals(o, null)) return false;
                if (ReferenceEquals(o, this)) return true;
                return ReferenceEquals(P, o.P) && ReferenceEquals(T, o.T) && C.Equals(o.C)
                    && M == o.M && D == o.D && MP == o.MP && SC == o.SC
                    && ReferenceEquals(L, o.L) && IO == o.IO;
            }
            public override bool Equals(object o) { return Equals(o as Key); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = RH(P);
                    h = h * 31 + RH(T);
                    h = h * 31 + C.GetHashCode();
                    h = h * 31 + (int)M;
                    h = h * 31 + (int)D;
                    h = h * 31 + MP;
                    h = h * 31 + SC;
                    h = h * 31 + RH(L);
                    h = h * 31 + (IO ? 1 : 0);
                    return h;
                }
            }
        }
        private static int RH(object o) { return o == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }

        private const int CapEntries = 1024;
        private static readonly Dictionary<Key, bool> Memo = new Dictionary<Key, bool>(64);

        // 前缀→后缀的键暂存（Harmony 3.0 后缀拿不到原始实参，只能由前缀交接）
        [ThreadStatic] private static bool pendingValid;
        [ThreadStatic] private static Key pendingKey;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type resType, makerType, providerType, iterType, closureType;
        private static MethodBase mCanReserveAndReach, mGetProviderOptions, mMoveNext, mPredicate;
        private static bool resolved;

        
        private const int CanReserveAndReachInsns = 27;
        private const int GetProviderOptionsInsns = 207;
        private const int CaptureMoveNextInsns = 298;
        private const int CapturePredicateInsns = 18;
        // ★ 结构前提：谓词被枚举两遍 ⇒ 这三个计数必须同时成立
        private const int IterCountCalls = 1;        // Enumerable::Count/1
        private const int IterClosestCalls = 1;      // GenClosest::ClosestThing_Global_Reachable
        private const int PredicateCanReserveCalls = 1; // ReservationUtility::CanReserveAndReach

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(2);
            if (mCanReserveAndReach != null) list.Add(mCanReserveAndReach);
            if (mGetProviderOptions != null) list.Add(mGetProviderOptions);
            return list.ToArray();
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                resType = AccessTools.TypeByName("Verse.AI.ReservationUtility");
                makerType = AccessTools.TypeByName("RimWorld.FloatMenuMakerMap");
                providerType = AccessTools.TypeByName("RimWorld.FloatMenuOptionProvider_CaptureEntity");
                if (resType != null)
                    mCanReserveAndReach = AccessTools.Method(resType, "CanReserveAndReach",
                        new Type[] { typeof(Pawn), typeof(LocalTargetInfo), typeof(Verse.AI.PathEndMode),
                                     typeof(Danger), typeof(int), typeof(int),
                                     typeof(ReservationLayerDef), typeof(bool) }, null);
                if (makerType != null)
                    mGetProviderOptions = AccessTools.Method(makerType, "GetProviderOptions",
                        new Type[] { typeof(RimWorld.FloatMenuContext), typeof(List<Verse.FloatMenuOption>) }, null);
                if (providerType != null)
                {
                    // 迭代器状态机 <GetOptionsFor>d__NN 与闭包类 <>c__DisplayClass9_0 都是嵌套类型，
                    // 编号随编译变化 ⇒ 按**名字前缀/签名**发现，不写死编号。
                    Type[] nested = providerType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                    foreach (Type nt in nested)
                    {
                        if (nt.Name.StartsWith("<GetOptionsFor>d__", StringComparison.Ordinal))
                        {
                            iterType = nt;
                            MethodBase mm = AccessTools.Method(nt, "MoveNext", Type.EmptyTypes, null);
                            if (mm != null) mMoveNext = mm;
                        }
                        if (nt.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal))
                        {
                            foreach (MethodBase cm in nt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                   BindingFlags.Instance | BindingFlags.DeclaredOnly))
                            {
                                ParameterInfo[] cps = cm.GetParameters();
                                if (cm.Name.StartsWith("<GetOptionsFor>b__", StringComparison.Ordinal)
                                    && cps.Length == 1 && cps[0].ParameterType == typeof(RimWorld.Building_HoldingPlatform))
                                {
                                    closureType = nt; mPredicate = cm; break;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                mCanReserveAndReach = null; mGetProviderOptions = null; mMoveNext = null; mPredicate = null;
            }
        }

        // ══ 作用域开关：FloatMenuMakerMap::GetProviderOptions ══════════════════════
        // ⚠ 靶声明刻意用**方法级** [HarmonyPatch]（不用类级 [HarmonyTargetMethods]）：
        //   本容器里有 4 个补丁方法、2 个签名完全不同的靶，类级声明会让 Harmony 把
        //   全部补丁方法套到每一个靶上 → "No parameter at requested index" → 整模块挂不上。
        //   （与 G01 在 2026-10-18 的同族修复同形。）

        [HarmonyPatch(typeof(RimWorld.FloatMenuMakerMap), "GetProviderOptions")]
        [HarmonyPrefix]
        private static void ScopePrefix(out int __state)
        {
            __state = 0;                 // 默认「前缀没跑过」⇒ Finalizer 侧不关作用域（不漏减）
            try
            {
                buildDepth++;
                __state = 1;             // ★ 守卫：前缀确实把作用域开起来了（关作用域时用）
                builds++;
            }
            catch (Exception) { faults++; }
        }

        /// <summary>
        /// ⚠ **只在 Finalizer 里关作用域（不用 Postfix）**：Harmony 3.0 生成的包装是
        
        ///   ⇒ **原体抛异常时 Postfix 不执行**，而 Finalizer 在成功/失败两条路径上**各恰好执行一次**。
        ///   若用 Postfix 关：GetProviderOptions 原体一抛异常（任一 provider 扇出抛错），
        ///   buildDepth 永久泄漏 +1 且不自愈，Memo 永不清空，作用域外的 CanReserveAndReach 会改用
        ///   跨时间陈旧记忆回答 ⇒ 浮菜单选项可用性静默错误（高严重度修复）。
        ///   ⛔ Finalizer 与 Postfix **不可同时关**（会双减）；__state 守卫保证「前缀跑过才关」。
        /// </summary>
        [HarmonyPatch(typeof(RimWorld.FloatMenuMakerMap), "GetProviderOptions")]
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0)
                {
                    buildDepth--;
                    if (buildDepth <= 0) { buildDepth = 0; Memo.Clear(); }
                }
            }
            catch (Exception) { faults++; }
            return __exception;          // ★ 原样回传，绝不吞异常
        }

        // ══ 记忆本体：ReservationUtility::CanReserveAndReach ═══════════════════════

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（整条 CanReach + CanReserve 链不执行）。
        /// 未命中 / 守卫不过 / 作用域外 / 任何异常 ⇒ return true，让原实现照跑。
        /// ⛔ catch 分支里绝不 return false —— 本方法是**真判定**，沿用旧答案会让选项可用性过期。
        /// </summary>
        [HarmonyPatch(typeof(Verse.AI.ReservationUtility), "CanReserveAndReach")]
        [HarmonyPrefix]
        private static bool Prefix(Pawn p, LocalTargetInfo target, Verse.AI.PathEndMode peMode, Danger maxDanger,
                                   int maxPawns, int stackCount, ReservationLayerDef layer,
                                   bool ignoreOtherReservations, ref bool __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (buildDepth <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 作用域外 ⇒ 零影响，全放行
                Key k = MakeKey(p, target, peMode, maxDanger, maxPawns, stackCount, layer, ignoreOtherReservations);
                if (k == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool cached;
                if (Memo.TryGetValue(k, out cached))
                {
                    __result = cached;   // 写 __result + return false 才是「跳过原体并采用本值」
                    __state = 1;         // 标记「本次是跳体」⇒ 后缀不再记账
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                pendingValid = true;
                pendingKey = k;
                return true;
            }
            catch (Exception)
            {
                faults++;
                pendingValid = false;
                return true;            // fail-safe：宁可多重算一次，绝不给过期判定
            }
        }

        /// <summary>只在原体真的跑完且未抛异常时记账。⚠ 原体抛异常时绝不用半成品结果覆盖记忆。</summary>
        [HarmonyPatch(typeof(Verse.AI.ReservationUtility), "CanReserveAndReach")]
        [HarmonyPostfix]
        private static void Postfix(ref bool __result, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (State == null || !State.Active) return;
                if (buildDepth <= 0) return;
                if (Memo.Count >= CapEntries) { Memo.Clear(); overflows++; }
                Memo[pendingKey] = __result;
            }
            catch (Exception) { faults++; }
        }

        private static Key MakeKey(Pawn p, LocalTargetInfo target, Verse.AI.PathEndMode peMode, Danger maxDanger,
                                   int maxPawns, int stackCount, ReservationLayerDef layer, bool ignoreOtherReservations)
        {
            Thing th = null;
            IntVec3 cell = IntVec3.Invalid;
            if (target.IsValid) cell = target.Cell;
            if (target.HasThing) th = target.Thing;
            return new Key
            {
                P = p, T = th, C = cell, M = peMode, D = maxDanger,
                MP = maxPawns, SC = stackCount, L = layer, IO = ignoreOtherReservations
            };
        }

        public static void Clear()
        {
            Memo.Clear();
            buildDepth = 0;
            pendingValid = false;
            pendingKey = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2427要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2427宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (resType == null) return "G2427原 Verse.AI.ReservationUtility 类型解析不到";
            if (makerType == null) return "G2427原 RimWorld.FloatMenuMakerMap 类型解析不到";
            if (providerType == null) return "G2427原 RimWorld.FloatMenuOptionProvider_CaptureEntity 类型解析不到";
            if (mCanReserveAndReach == null) return "G2427原 ReservationUtility.CanReserveAndReach(8参) 解析不到";
            if (mGetProviderOptions == null) return "G2427原 FloatMenuMakerMap.GetProviderOptions(2参) 解析不到";
            if (mMoveNext == null) return "G2427原 CaptureEntity 迭代器 MoveNext 解析不到（结构前提读出面失效）";
            if (mPredicate == null) return "G2427原 CaptureEntity Where 谓词 b__0 解析不到（结构前提读出面失效）";

            // 锚点①：靶方法形态
            MethodInfo cri = mCanReserveAndReach as MethodInfo;
            if (cri == null) return "G2427锚点①失败：CanReserveAndReach 不是 MethodInfo";
            if (!cri.IsStatic) return "G2427锚点①失败：CanReserveAndReach 不再是 static";
            if (cri.ReturnType != typeof(bool)) return "G2427锚点①失败：CanReserveAndReach 返回值类型变成 " + cri.ReturnType.FullName;
            ParameterInfo[] rp = cri.GetParameters();
            if (rp.Length != 8) return "G2427锚点①失败：CanReserveAndReach 参数数=" + rp.Length + "，要求 8";
            if (rp[0].ParameterType != typeof(Pawn) || rp[1].ParameterType != typeof(LocalTargetInfo)
                || rp[2].ParameterType != typeof(Verse.AI.PathEndMode) || rp[3].ParameterType != typeof(Danger)
                || rp[4].ParameterType != typeof(int) || rp[5].ParameterType != typeof(int)
                || rp[6].ParameterType != typeof(ReservationLayerDef) || rp[7].ParameterType != typeof(bool))
                return "G2427锚点①失败：CanReserveAndReach 参数类型序列变了";
            if (cri.Module == null || cri.Module.Name != "Assembly-CSharp.dll")
                return "G2427锚点①失败：CanReserveAndReach 所属模块是 " + (cri.Module == null ? "(null)" : cri.Module.Name);

            MethodInfo gpo = mGetProviderOptions as MethodInfo;
            if (gpo == null) return "G2427锚点①失败：GetProviderOptions 不是 MethodInfo";
            if (!gpo.IsStatic) return "G2427锚点①失败：GetProviderOptions 不再是 static";
            if (gpo.ReturnType != typeof(void)) return "G2427锚点①失败：GetProviderOptions 返回值类型变成 " + gpo.ReturnType.FullName;
            ParameterInfo[] gp = gpo.GetParameters();
            if (gp.Length != 2 || gp[0].ParameterType != typeof(RimWorld.FloatMenuContext)
                || gp[1].ParameterType != typeof(List<Verse.FloatMenuOption>))
                return "G2427锚点①失败：GetProviderOptions 参数序列变了";
            if (gpo.Module == null || gpo.Module.Name != "Assembly-CSharp.dll")
                return "G2427锚点①失败：GetProviderOptions 所属模块是 " + (gpo.Module == null ? "(null)" : gpo.Module.Name);

            
            int n1 = InsnCount(mCanReserveAndReach);
            if (n1 != CanReserveAndReachInsns)
                return "G2427锚点②失败：ReservationUtility.CanReserveAndReach 指令数=" + n1 + "，要求 " + CanReserveAndReachInsns;
            int n2 = InsnCount(mGetProviderOptions);
            if (n2 != GetProviderOptionsInsns)
                return "G2427锚点②失败：FloatMenuMakerMap.GetProviderOptions 指令数=" + n2 + "，要求 " + GetProviderOptionsInsns;
            int n3 = InsnCount(mMoveNext);
            if (n3 != CaptureMoveNextInsns)
                return "G2427锚点②失败：CaptureEntity 迭代器 MoveNext 指令数=" + n3 + "，要求 " + CaptureMoveNextInsns;
            int n4 = InsnCount(mPredicate);
            if (n4 != CapturePredicateInsns)
                return "G2427锚点②失败：CaptureEntity Where 谓词 b__0 指令数=" + n4 + "，要求 " + CapturePredicateInsns;

            // ★ 锚点③（生效性前提）：惰性序列必须仍被枚举两遍 —— Count() 一次 + ClosestThing 一次，
            //   且谓词体内仍恰好一次 CanReserveAndReach。三者任一漂移 ⇒ 「枚举双份」结构已变
            //   ⇒ 本模块会退化成静默空转 ⇒ Block。
            int c1 = CountCall(mMoveNext, "System.Linq.Enumerable", "Count", 1);
            if (c1 != IterCountCalls)
                return "G2427锚点③失败：CaptureEntity 迭代器内 Enumerable.Count 调用数=" + c1 + "，要求 " + IterCountCalls
                     + "（二次枚举结构已变，本模块会退化成静默空转）";
            int c2 = CountCall(mMoveNext, "Verse.GenClosest", "ClosestThing_Global_Reachable", 9);
            if (c2 != IterClosestCalls)
                return "G2427锚点③失败：CaptureEntity 迭代器内 ClosestThing_Global_Reachable 调用数=" + c2 + "，要求 " + IterClosestCalls;
            int c3 = CountCall(mPredicate, "Verse.AI.ReservationUtility", "CanReserveAndReach", 8);
            if (c3 != PredicateCanReserveCalls)
                return "G2427锚点③失败：CaptureEntity Where 谓词内 CanReserveAndReach 调用数=" + c3 + "，要求 " + PredicateCanReserveCalls;
            if (closureType == null || !closureType.IsNested || closureType.DeclaringType != providerType)
                return "G2427锚点③失败：Where 谓词宿主类型不是 CaptureEntity 的嵌套类型";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.FloatMenuOptionProvider_CaptureEntityZZZ2427") != null)
                return "G2427负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.FloatMenuMakerMapZZZ2427") != null)
                return "G2427负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(resType, "CanReserveAndReachZZZ2427", new Type[] { typeof(Pawn), typeof(LocalTargetInfo),
                    typeof(Verse.AI.PathEndMode), typeof(Danger), typeof(int), typeof(int),
                    typeof(ReservationLayerDef), typeof(bool) }, null) != null)
                return "G2427负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(makerType, "GetProviderOptionsZZZ2427", new Type[] { typeof(RimWorld.FloatMenuContext),
                    typeof(List<Verse.FloatMenuOption>) }, null) != null)
                return "G2427负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(resType, "CanReserveAndReach", new Type[] { typeof(Pawn), typeof(LocalTargetInfo),
                    typeof(Verse.AI.PathEndMode), typeof(Danger), typeof(int), typeof(int),
                    typeof(ReservationLayerDef) }, null) != null)
                return "G2427负对照失败：7 参数的 CanReserveAndReach 竟然解析到了（签名面变了）";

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
                DynamicMethod dm = new DynamicMethod("g2427_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2427 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults + " 表满作废=" + overflows + " 构建次数=" + builds + " 记忆条数=" + Memo.Count + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2427 命中=" + hits + " 放行原实现=" + misses + " 故障=" + faults
                 + " 表满作废=" + overflows + " 构建次数=" + builds + " 作用域深度=" + buildDepth
                 + " 记忆条数=" + Memo.Count + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " overflows=" + overflows + " builds=" + builds + " memoEntries=" + Memo.Count
                 + " targets=" + Targets().Length;
        }
    }
}
