// N4 · 最近物全局回退可达性去重（条目 D2.4-QC1-003 / 004 / 006）
// 合同：N4.A0.closest-global-reach.v1（等级与代价见模块合同）
//
// ── 源码依据（Assembly-CSharp 程序集，逐行实读） ──────────────

//   L289515  ClosestThingReachable 签名（14 参）


//   L289536  RegionwiseBFSWorker(... searchRegionsMin, num ...)

//   L289539  if (thing == null && flag && !flag2)          // 全局回退门槛


//   L289549  GlobalValidator(t) = CanReach(...) && validator(t)   // 先可达性、后业务判定
//   L289624  ClosestThing_Global 签名（6 参，priorityGetter 默认 null）
//   L289675  if (!(num > maxDistanceSquared) && (priorityGetter != null || num < closestDistSquared))
//            → priorityGetter 为空时「比当前最优更近才验证」的距离门生效
//   L289709  ClosestThing_Global_Reachable 签名（9 参）
//   L289757  同一距离门：priorityGetter != null || num < closestDistSquared
//   L289773  ValidateThing: CanReach(center, t.SpawnedParentOrMe, peMode, traverseParams) && validator(t)
//   L375020  JobGiver_Work 把 scanner.MaxRegionsToScanBeforeGlobalSearch 原样传给 searchRegionsMax

//   L168220  Reachability.CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseParms)
//   L168239  CanReach 内部依次为：CanReachImmediate → 同 district 直达 → district 对缓存 → 区域 BFS
//
// ── 拦截点（3 个方法，6 个补丁，全部经 Install 显式挂载） ──────────────────



//                                          前缀/后缀：窗口内同目标可达性去重 + 全程计数
//

// 全程序集静态复核把它登记为被 VehicleMapFramework 占用的方法；它在本模块里只服务于
// 「本轮是否来自区域扫空后的全局回退」这一个诊断计数，不参与去重判定。撤除后「是否回退」
// 改由同一入口自带的 validator 形态给出（见 GlobalPrefix 注释），诊断信息不丢。
//
// ── 去重的成立条件（四条同时成立才生效，缺一即走原版） ────────────────────
//   (1) 窗口打开，即当前处于 ClosestThing_Global / ClosestThing_Global_Reachable 调用内；
//   (2) 该窗口的 validator 为空引用。依据：L289691 / L289774，validator 为空时两次
//       CanReach 之间只发生距离平方计算与字段赋值（Process/ValidateThing 内无地图写入），
//       可达性输入（出发点、目标、落点模式、行进参数、地图状态）全等，返回值必然相等；
//   (3) 出发点、落点模式、行进参数与本窗口首次记录完全一致（TraverseParms 走 IEquatable 全字段比）；
//   (4) dest 是物件且该物件的编号已在表内。
//   窗口关闭即整表清空；表上限 256 条，达到上限不再登记。
//
// ── 本模块不做的三件事（各自另有所属，见模块合同） ──────────────────
//   · 不提高区域上限、不阻止回退（会改变被选中的目标，属 A2，本模块不做）；
//   · 不恢复 prioritized 分支的距离门（会改变被选中的目标，属 A2，本模块不做）；
//   · 不代际替换 ReachabilityCache（R05 已占可达性缓存失效普查面）。
//
// ── 四元组回退列 ──────────────────────────────────────────────────────────
//   Verse.GenClosest｜ClosestThing_Global｜N4.GlobalPrefix/GlobalFinalizer｜5cf1b5be…
//   Verse.GenClosest｜ClosestThing_Global_Reachable｜N4.GlobalReachablePrefix/GlobalReachableFinalizer｜5cf1b5be…
//   Verse.Reachability｜CanReach｜N4.CanReachPrefix/CanReachPostfix｜5cf1b5be…
//   宿主 = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单。
//   回退：Gate.Release(s) 对 Targets() 三个方法 Unpatch(All, owner) 并调 Clear()。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    [LeanModule("N4", "最近物全局回退可达性去重", 2, HostGen.V17), HarmonyPatch]
    public static class N4
    {
        public static ModuleState State;
        public const string ContractId = "N4.A0.closest-global-reach.v1";
        // 人话四段式：改什么 / 好处 / 代价 / 安全网（\n 必须是转义字符，禁止真实换行）
        public const string ContractDescription = "改什么：游戏给殖民者找最近的活儿时，先在身边三十个区域内找；找不着就退到全图扫描，全图扫描会对候选逐个问一次「走得到吗」。本模块把同一轮全图扫描里同一个物件、同一个出发点、同一套行进参数的「走得到吗」结果记在一张小表里，第二次问同一个物件就直接沿用上一次的结论；其余全部按原版逐个重算。同时记下这种全图扫描发生了多少次、每次里面问了多少次、沿用成功了多少次。\n好处：理论上减少同一轮扫描内对同一物件重复问「走得到吗」的次数。收益待测，本模块未做帧率实测，不对帧数与毫秒作任何数字承诺。\n代价：默认关闭，开启属于实验。这张表只在该轮扫描没有业务判定回调时才启用：有回调时，回调是否改动地图无法由本模块判定，此时只计量不去重。本机静态实测（见模块合同）显示当前游戏二进制里全部调用点都带回调，去重表在这份二进制上实际命中为零，本模块在这份二进制上等于一台计量器。\n安全：表只在一次全图扫描内部存在，扫描结束即清空，上限二百五十六条；出发点、行进参数、落点模式、目标物件有一项与表内记录不符就按原版重算；模块自身出错会立即停用并发信指名本模块；可达性返回值与原版逐次一致，本模块不给可达性下任何结论。";

        // 宿主程序集指纹：Assembly-CSharp.dll（与 Core.cs 中 Gate 的已知宿主哈希同源）
        private const int MaxTableEntries = 256;

        private static MethodInfo closestGlobal, closestGlobalReachable, canReach;

        // ── 窗口状态。Gate.CanUse 已保证主线程与未关停，故无需加锁 ──────────
        private static bool windowOpen;
        private static bool windowValidatorNull;
        private static bool parmsLearned;
        private static IntVec3 windowRoot;
        private static PathEndMode windowPeMode;
        private static TraverseParms windowParms;
        private static int windowCanReach;
        private static readonly Dictionary<int, bool> Table = new Dictionary<int, bool>();

        // ── 计量 ───────────────────────────────────────────────────────────
        private static long globalCalls, greachableCalls;
        private static long globalWithCallback, globalWithoutCallback;
        private static long nestedWindows, closedWindows;
        private static long canReachCalls, canReachInWindow;
        private static long dedupHits, dedupPuts, dedupDisabled;
        private static long windowMax;
        private static long windowSum;

        // 跨图可达性补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool CrossMapPresent = DetectCrossMap();

        private static bool DetectCrossMap()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "N4", e); asmName = null; }
                    if (asmName == "VehicleMapFramework" || asmName == "VEF") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "N4", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "CrossMapReachabilityUtility" || ty.Name == "StoreAcrossMapsUtility"
                            || ty.Name == "PhasingPatches") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        public static void Bind(ModuleState state) { State = state; }

        // ------------------------------------------------------------------
        // 目标解析：按「方法名 + 参数个数」定位，避免同名重载被 AccessTools.Method 取错
        // ------------------------------------------------------------------
        private static MethodInfo ByArity(Type type, string name, int arity)
        {
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(type))
                if (m.Name == name && m.GetParameters().Length == arity) return m;
            return null;
        }

        private static void Resolve()
        {
            if (canReach != null) return;
            closestGlobal = ByArity(typeof(GenClosest), "ClosestThing_Global", 6);
            closestGlobalReachable = ByArity(typeof(GenClosest), "ClosestThing_Global_Reachable", 9);
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Reachability)))
            {
                if (m.Name != "CanReach") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length == 4 && p[0].ParameterType == typeof(IntVec3) &&
                    p[1].ParameterType == typeof(LocalTargetInfo) &&
                    p[2].ParameterType == typeof(PathEndMode) &&
                    p[3].ParameterType == typeof(TraverseParms))
                { canReach = m; break; }
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> list = new List<MethodBase>(3);
            if (closestGlobal != null) list.Add(closestGlobal);
            if (closestGlobalReachable != null) list.Add(closestGlobalReachable);
            if (canReach != null) list.Add(canReach);
            return list.ToArray();
        }

        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        { return Gate.Methods(typeof(GenClosest), typeof(Reachability)); }

        // ★ S2-2·B3-B 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
        //   `harmony.Patch(m[i], prefix:, postfix:)` 手工挂 3 个目标共 6 个挂载点
        
        //   故 `CreateClassProcessor(...).Patch()` 永不执行，类级 `[HarmonyPatch]` 是**死特性**）。
        //   ⇒ 插桩点只能落在下面 6 个自有钩子体里。
        
        //   不触达 ModuleProbe 静态构造）；行号漂移由 ModuleProbe.SelfCheck 在**加载期**指名报错。
        
        //   S2SlotsReady 门：自检未过 ⇒ 计量轴整体静默停摆，补丁行为与 B3-B 之前逐字一致
        
        private const int Slot = 11;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N4要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N4宿主代际未认证";
            if (closestGlobal == null) return "N4 ClosestThing_Global签名缺失";
            if (closestGlobalReachable == null) return "N4 ClosestThing_Global_Reachable签名缺失";
            if (canReach == null) return "N4 Reachability.CanReach四参重载缺失";
            if (canReach.IsVirtual) return "N4 Reachability.CanReach变为虚方法，去重前提需重算";
            // D0修复（类别6）硬断言：关窗终结器必须存在且为 Exception(Exception) 签名，否则关窗无兜底即假绿
            MethodInfo gf = typeof(N4).GetMethod("GlobalFinalizer", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo grf = typeof(N4).GetMethod("GlobalReachableFinalizer", BindingFlags.Static | BindingFlags.NonPublic);
            if (gf == null || gf.ReturnType != typeof(Exception) || gf.GetParameters().Length != 1 || gf.GetParameters()[0].ParameterType != typeof(Exception))
                return "N4全局关窗终结器签名缺失";
            if (grf == null || grf.ReturnType != typeof(Exception) || grf.GetParameters().Length != 1 || grf.GetParameters()[0].ParameterType != typeof(Exception))
                return "N4可达全局关窗终结器签名缺失";
            // 去重键依赖 TraverseParms 的全字段等值比较，缺了它就无法证明两次查询输入全等
            if (!typeof(IEquatable<TraverseParms>).IsAssignableFrom(typeof(TraverseParms)))
                return "N4 TraverseParms全字段等值比较缺失";
            return null;
        }

        // ------------------------------------------------------------------
        // 补丁 2/3：开窗与关窗
        // ------------------------------------------------------------------
        private static void OpenWindow(bool validatorNull)
        {
            if (windowOpen) { nestedWindows++; CloseWindow(); }
            Table.Clear();
            windowOpen = true;
            windowValidatorNull = validatorNull;
            parmsLearned = false;
            windowCanReach = 0;
            if (State != null) State.Misses++;
        }

        private static void CloseWindow()
        {
            if (!windowOpen) return;
            windowOpen = false;
            Table.Clear();
            parmsLearned = false;
            closedWindows++;
            if (windowCanReach > windowMax) windowMax = windowCanReach;
            windowSum += windowCanReach;
            windowCanReach = 0;
        }

        private static void GlobalPrefix(IntVec3 center, Predicate<Thing> validator)
        {
            // ★ B3-B：四条出路各写恰好一个槽 —— 守卫假⇒Fallback；进入窗口⇒Hit。
            //   本钩子无「尝试未命中」分支（它只开窗不做查表），故 Miss 不在本条。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                globalCalls++;
                
                // 深度反推，改用同一入口自带的 validator 形态作判据——原版走回退时传
                // GlobalValidator（L289546/289549，非空），直接调用时传 null（L289675 距离门
                // 在 priorityGetter 为空时生效的那一支）。这只是计量方式，去重判定不依赖它。
                if (validator == null) globalWithoutCallback++; else globalWithCallback++;
                OpenWindow(validator == null);
                if (!parmsLearned)
                {
                    windowRoot = center;
                    windowParms = default(TraverseParms);
                    windowPeMode = PathEndMode.Touch;
                }
            }
            catch (Exception e) { Gate.Block(State, "N4.全局窗口/" + Gate.Desc(e)); }
        }

        // D0修复（类别6）：关窗改挂终结器——原方法抛异常时后缀不执行，windowOpen/Table 会残留，
        // 残留期间窗外 CanReach 被当作窗内。终结器在正常返回与异常穿出时都执行；关窗尝试不再被
        // CanUse 守卫短路（模块中途 Block 时也要关窗），原异常以 __exception 原样回抛、不吞。
        private static Exception GlobalFinalizer(Exception __exception)
        {
            // ★ B3-B：独立「每调用点」。守卫假⇒Fallback；关窗⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); }
            else if (meter) ModuleProbe.Hit(Slot);
            try { CloseWindow(); }
            catch (Exception e) { Gate.Block(State, "N4.全局窗口退出/" + Gate.Desc(e)); }
            return __exception;
        }

        private static void GlobalReachablePrefix(IntVec3 center, PathEndMode peMode,
            TraverseParms traverseParams, Predicate<Thing> validator)
        {
            // ★ B3-B：守卫假⇒Fallback；进入可达窗口⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                greachableCalls++;
                OpenWindow(validator == null);
                windowRoot = center;
                windowPeMode = peMode;
                windowParms = traverseParams;
                parmsLearned = true;
            }
            catch (Exception e) { Gate.Block(State, "N4.可达全局窗口/" + Gate.Desc(e)); }
        }

        // D0修复（类别6）：同 GlobalFinalizer，关窗改挂终结器必执行、原异常原样回抛。
        private static Exception GlobalReachableFinalizer(Exception __exception)
        {
            // ★ B3-B：独立「每调用点」。守卫假⇒Fallback；关窗⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); }
            else if (meter) ModuleProbe.Hit(Slot);
            try { CloseWindow(); }
            catch (Exception e) { Gate.Block(State, "N4.可达全局窗口退出/" + Gate.Desc(e)); }
            return __exception;
        }

        // ------------------------------------------------------------------
        // 补丁 4：可达性去重与计数
        // 前缀返回 false 表示跳过原方法并以 __result 作答；__state=true 供后缀识别
        //
        // ── 与 G334 同行挂载点（冲突合并实读裁定）──────────────
        // 冲突方 G334 同挂 Reachability::CanReach(IntVec3,LocalTargetInfo,PathEndMode,TraverseParms)，
        // 用「前缀 Depth++ / 终结器 Depth--」维护记忆作用域。本模块 CanReachPrefix 去重命中时
        
        // 作用域被提前关闭（Depth 有 0 钳制、不会为负）。后果只是 G334 的记忆失效（退回原方法重算，
        // 保守方向），**不产生错值**；且本模块四条件要求窗口 validator 为空，而本二进制上
        // 全部调用点都带 validator ⇒ 去重实际零命中，该交互当前根本不发生。
        // 处置：维持共存、不改任何一方逻辑（彻底根除须让 G334 的终结器只在自身前缀装填过 __state
        // 时递减，那属 G334 的文件，本模块无权改；反向让本模块不跳体则等于废掉去重本身）。
        // ------------------------------------------------------------------
        private static bool CanReachPrefix(Reachability __instance, IntVec3 start, LocalTargetInfo dest,
            PathEndMode peMode, TraverseParms traverseParams, ref bool __result, out bool __state)
        {
            // ★ B3-B：本条**有完整的四槽**——守卫假/窗口未开⇒Fallback；
            //   查表命中⇒Hit；查表未命中⇒Miss（交还原版，并给 CanReachPostfix 留下登记时机）。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (CrossMapPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                canReachCalls++;
                if (!windowOpen) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                canReachInWindow++;
                windowCanReach++;
                if (!DedupAllowed(start, peMode, traverseParams, dest, out Thing thing))
                { if (meter) ModuleProbe.Fallback(Slot); return true; }
                bool value;
                if (Table.TryGetValue(thing.thingIDNumber, out value))
                {
                    __result = value;
                    dedupHits++;
                    if (State != null) State.Hits++;
                    __state = true;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Gate.Block(State, "N4.可达性前缀/" + Gate.Desc(e)); }
            return true;
        }

        private static void CanReachPostfix(bool __result, IntVec3 start, LocalTargetInfo dest,
            PathEndMode peMode, TraverseParms traverseParams, bool __state, bool __runOriginal)
        {
            // ★ B3-B：独立「每调用点」。`__state == true` ⇔ 前缀已命中并已作答，
            //   本后缀不再登记（那不是回退，是同一次命中的收尾）⇒ Fallback。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!__runOriginal || __state) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (!Gate.CanUse(State) || !windowOpen) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (CrossMapPresent) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                Thing thing;
                if (!DedupAllowed(start, peMode, traverseParams, dest, out thing))
                { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (Table.ContainsKey(thing.thingIDNumber))
                { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (Table.Count >= MaxTableEntries) { if (meter) ModuleProbe.Miss(Slot); return; }
                Table[thing.thingIDNumber] = __result;
                dedupPuts++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Gate.Block(State, "N4.可达性后计/" + Gate.Desc(e)); }
        }

        // 四条成立条件全部满足才允许查表/登记
        private static bool DedupAllowed(IntVec3 start, PathEndMode peMode,
            TraverseParms traverseParams, LocalTargetInfo dest, out Thing thing)
        {
            thing = null;
            if (!windowValidatorNull) { dedupDisabled++; return false; }
            if (!parmsLearned)
            {
                // 窗口由 ClosestThing_Global 打开时，落点模式与行进参数在首个可达性查询处才可见，
                // 以首次观测值作为本窗口基准；首次观测不查表（表已清空）。
                windowRoot = start;
                windowPeMode = peMode;
                windowParms = traverseParams;
                parmsLearned = true;
                return false;
            }
            if (windowRoot != start || windowPeMode != peMode || !windowParms.Equals(traverseParams))
            { dedupDisabled++; return false; }
            if (!dest.HasThing) return false;
            thing = dest.Thing;
            return thing != null;
        }

        // ------------------------------------------------------------------
        // 合同成员
        // ------------------------------------------------------------------
        public static void Clear()
        {
            windowOpen = false;
            windowValidatorNull = false;
            parmsLearned = false;
            windowRoot = default(IntVec3);
            windowPeMode = PathEndMode.Touch;
            windowParms = default(TraverseParms);
            windowCanReach = 0;
            Table.Clear();
            globalCalls = 0; greachableCalls = 0;
            globalWithCallback = 0; globalWithoutCallback = 0;
            nestedWindows = 0; closedWindows = 0;
            canReachCalls = 0; canReachInWindow = 0;
            dedupHits = 0; dedupPuts = 0; dedupDisabled = 0;
            windowMax = 0; windowSum = 0;
        }

        public static string Report()
        {
            return "N4 全局窗口=" + globalCalls + "｜可达全局窗口=" + greachableCalls + "｜窗口关闭=" + closedWindows + "｜可达性判断=" + canReachCalls + "｜窗口内判断=" + canReachInWindow + "｜去重命中=" + dedupHits + "｜去重登记=" + dedupPuts + "｜去重停用=" + dedupDisabled + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "N4 " + status +
                "｜全局窗口=" + globalCalls +
                "｜可达全局窗口=" + greachableCalls +
                "｜全局窗口有业务回调=" + globalWithCallback +
                "｜全局窗口无业务回调=" + globalWithoutCallback +
                "｜嵌套=" + nestedWindows +
                "｜窗口关闭=" + closedWindows +
                "｜可达性判断=" + canReachCalls +
                "｜窗口内判断=" + canReachInWindow +
                "｜去重命中=" + dedupHits +
                "｜去重登记=" + dedupPuts +
                "｜去重停用=" + dedupDisabled +
                "｜单窗判断最大=" + windowMax +
                "｜单窗判断累计=" + windowSum;
        }

        // 三个目标、六个补丁：显式逐个挂载，不走类级 HarmonyPatch 的属性推断，
        // 避免 Harmony 对「多目标 + 多补丁」的属性配对规则出现歧义。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] m = Targets();
            if (m.Length < 3) return;
            harmony.Patch(m[0], prefix: Patch(nameof(GlobalPrefix)),
                finalizer: Patch(nameof(GlobalFinalizer)));
            harmony.Patch(m[1], prefix: Patch(nameof(GlobalReachablePrefix)),
                finalizer: Patch(nameof(GlobalReachableFinalizer)));
            harmony.Patch(m[2], prefix: Patch(nameof(CanReachPrefix)),
                postfix: Patch(nameof(CanReachPostfix)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(typeof(N4).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }
    }
}
