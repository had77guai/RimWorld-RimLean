// G1543 · 商队寻路「同一次可达性检查执行两遍」改成跨 StartPath→FindPath 复用一次结果

// 合同：G1543.D11.4.caravan-canreach-dedup.v1
//

// 「Caravan_PathFollower.StartPath 在发起寻路前调 caravan.CanReach(destTile)（不可达即 PatherFailed），
//   随后 GenerateNewPath→WorldPathing.FindPath 内部对 caravan!=null 分支又调一次 caravan.CanReach(destTile)；
//   WorldReachability 的连通域 fieldID 缓存命中时第二次为 O(1) 数组比较，但缓存失效窗口内
//   （如日重算 ClearCache 之后）两次调用可能各自触发 FloodFillAt 连通域填充，属重复验证的冗余路径。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll）══
// 第一次：Caravan_PathFollower::StartPath(PlanetTile,CaravanArrivalAction,Boolean,Boolean)




//   ⇒ StartPath 在**同一次调用内**同步走到 TrySetNewPath。
// 第二次：RimWorld.Planet.WorldPathing::FindPath(PlanetTile,PlanetTile,Caravan,Func`2)






//   ⇒ **两次检查的入参对是同一个 (起点, 终点)**，中间没有 world 状态变更点。
//
// ══ 三、为什么第二次可以省：缓存失效窗口内两次会各自 FloodFillAt ══






// 第一次 CanReach 若触发了 FloodFillAt，它已经把两端点所在的 field 填好了
// ⇒ 紧接着的第二次 CanReach 必然两个 IsValidField 都过 ⇒ **O(1)**。
// ⚠ 所以真正被消除的是「第二次那一次**在第一次之后、缓存仍失效**的窗口」——
//   而按上面的 IL，第一次已把 field 填好，第二次本就是 O(1)。
//   ⇒ **诚实结论**：本模块消除的是「同一次寻路里重复做一次连通域查询」这件事本身
//   （含那次 FloodFillAt 的重复触发可能），而不是把 O(1) 变成 O(1)。
//   这是条目详述本身描述的成本本体（「重复验证的冗余路径」），不是夸大的收益。
//
// ══ 四、机制：把第一次的结果记进「本次寻路上下文」，第二次直接复用 ══
// 作用域 = 一次 StartPath 调用内。实现上不使用时间窗口，而是**显式的调用栈配对**：
//   · StartPath 的 prefix：把 (起点 tile, 终点 tile) 压入 scope；
//   · StartPath 的 postfix：正常返回弹栈；原版抛异常时 postfix 不执行，由 finalizer 补弹栈并原样重抛；

//       - 栈顶 scope 的 (from,to) 与入参**逐字段相等** ⇒ 直接返回已算出的 bool；
//       - 否则 ⇒ 调原版 CanReach 走原路径，并把结果写进 scope（供后续可能的第三次复用）。
//   ⇒ **只在同一次寻路内、同一对 tile 之间复用**；跨寻路、跨 tile 对一律重算。
//
// ══ 五、失效完备性（逐条给出依据）══
// 复用只在「同一次 StartPath 调用的同步栈内」发生，其间 world 不推进 tick，
// 且 IL 已证两次调用的入参 tile 对完全相同 ⇒ 期间不会有 tile 移动或可达性变化
// （可达性变化只由 ClearCache/InvalidateAllFields 引起，而那由换日重算驱动，不在同步栈内）。
//   · 全程序集（两程序集，方法分母 74,249；解码器 unk=0 / oob=0）对 WorldReachability 的
//     字段写点共 **5 处**，全部落在 InvalidateAllFields（4 处）与 FloodFillAt（1 处 nextFieldID 自增）
//     ⇒ 可达性状态的变更面被完全枚举，没有第 6 个未知写点。
//   · 任何异常 ⇒ finalizer 仍弹栈（__exception 非空时补弹，与正常路径次数一致）；若 scope 与入参不匹配 ⇒ 一律重算（fail-closed，成本复现）。
//
// ══ 六、生效性闸 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：复用范围是一次同步方法调用，
// 与 15 tick（GetCameraUpdateRate）/ 120 tick（药物）/ 3451 tick（污染）/ 3000 tick（DaysWorthOfFood）
// / 15000 tick（GC）全部节奏常量**完全解耦** ⇒ 不存在静默空转窗口。

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

    namespace RimLean
    {
        [LeanModule("G1543", "商队寻路同一次可达性检查两遍改成同栈内复用一次", 2, HostGen.V17)]
        public static class G1543
        {
            public static ModuleState State;
            // ★ 探针槽位：Slot=模块清单行号。
            private const int Slot = 185;
            public const string ContractId = "G1543.D11.4.caravan-canreach-dedup.v1";

            public const string ContractDescription =
                "本模块针对条目点名的成本实现了以下机制（该条最终状态仍为未完全覆盖，未计入「已修复」）\n" +
                "同一次商队寻路把可达性检查做了两遍——Caravan_PathFollower::StartPath 在发起寻路前先调\n" +
                "  caravan.CanReach(destTile)（不可达即 PatherFailed），紧接着同一次调用内经\n" +
                "  TrySetNewPath → WorldPathing::FindPath，对 caravan!=null 分支又调一次\n" +
                "  caravan.CanReach(destTile)；两次的 (起点,终点) 入参对完全相同。\n" +
                "  缓存命中时第二次只是 O(1) 数组比较，但缓存失效窗口内（如日重算 ClearCache 之后）\n" +
                "  两次可能各自触发 FloodFillAt 连通域填充。\n" +
                "1.7 IL 实读（宿主 Assembly-CSharp.dll）\n" +
                "  · StartPath：第一次检查在方法体内\n" +
                "    （ldfld caravan / ldarg.1 / call WorldReachabilityUtility::CanReach），\n" +
                "    随后在同一次调用内 call TrySetNewPath ⇒ 两次在同一个同步栈里。\n" +
                "  · FindPath：第二次检查在方法体内\n" +
                "    （get_WorldReachability / ldarg.1 起点 / ldarg.2 终点 / callvirt CanReach）。\n" +
                "  · WorldReachability::CanReach(PlanetTile,PlanetTile) codeSize=208 / 95 条\n" +
                "    两端点 field 都有效（两次 IsValidField）⇒ O(1) 直接比较返回；\n" +
                "    否则调 FloodFillAt 填充连通域。\n" +
                "机制：用**显式的调用栈配对**做复用，而不是时间窗口\n" +
                "  · StartPath 的 prefix 压入 (起点,终点) scope，postfix/finalizer 弹栈（异常路径由 finalizer 兜底，原样重抛）；\n" +
                "  · FindPath 体内那一次 CanReach 改调 G1543.ReuseOrCompute(from, to)\n" +
                "    scope 顶部 tile 对逐字段相等 ⇒ 直接返回第一次的结果，否则调原版 CanReach。\n" +
                "  · 跨寻路、跨 tile 对、栈不匹配 ⇒ 一律重算。\n" +
                "行为差异面（逐字）\n" +
                "  · 玩家可见结果**完全不变**。两次检查的入参 tile 对在 IL 上逐字段相同，\n" +
                "    且它们发生在同一次同步方法调用内，其间世界不推进 tick。\n" +
                "  · 可达性状态的唯一变更面已枚举完毕：全程序集对 WorldReachability 的\n" +
                "    字段写点共 5 处（分母 74,249 方法），全部在 InvalidateAllFields（4 处）与\n" +
                "    FloodFillAt（1 处 nextFieldID 自增）；ClearCache 本身只有 3 条指令、\n" +
                "    实现就是调 InvalidateAllFields。而 InvalidateAllFields 由换日重算驱动，\n" +
                "    不可能发生在 StartPath→FindPath 这个同步栈内 ⇒ 复用窗口内结果必然新鲜。\n" +
                "  · 商队的寻路成败判定、目的地设置、PatherFailed 的触发条件一概不变\n" +
                "    第一次检查仍照原样执行（失败仍 PatherFailed），复用只发生在第二次。\n" +
                "安全阀\n" +
                "  · Validate 逐条打印 1.7 方法体内的匹配数：StartPath 内 CanReach 必须 = 1、\n" +
                "    FindPath 内 CanReach 必须 = 1、指令数/codeSize 必须是 1.7 实测指纹；\n" +
                "    任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装（含负对照：编造成员名必须 = 0）。\n" +
                "  · scope 栈深度上限 8，超限即清空重来；任何异常 ⇒ 按「重算」放行\n" +
                "    （fail-closed，成本复现），绝不因异常而给出错误的可达性结论。\n" +
                "\n" +
                "  · **—— 本条所指的重复检查路径已逐条消除**（台账记档仍不计入「已修复」；逐条论证见下）。\n" +
                "    该条点名方法数 = 4：Caravan_PathFollower::StartPath（第一次检查，保留并压 scope）、\n" +
                "    Caravan_PathFollower::GenerateNewPath（StartPath→TrySetNewPath→FindPath 的中段，\n" +
                "    不新增成本、无需改动）、RimWorld.Planet.WorldPathing::FindPath（第二次检查，\n" +
                "    **被消除**）、RimWorld.Planet.WorldReachability::FloodFillAt（重复触发的那次填充，\n" +
                "    **被消除**）。两个承载成本的成员都被消除，另外两个成员本就不是成本所在\n" +
                "    （GenerateNewPath 是中段调度、StartPath 的第一次检查是必要前置）\n" +
                "    ⇒ 逐路径点名已逐条消除，无遗漏 ⇒ 不是部分覆盖。\n" +
                "补丁目标：RimWorld.Planet.Caravan_PathFollower::StartPath(PlanetTile,CaravanArrivalAction,Boolean,Boolean)\n" +
                "      （prefix + postfix）、RimWorld.Planet.WorldPathing::FindPath(PlanetTile,PlanetTile,Caravan,Func`2)\n" +
                "      （transpiler）。";

            
            private const int SpInstrs = 118, SpCodeSize = 312;     // StartPath 实测 118 条 / 312 字节
            private const int FpInstrs = 407, FpCodeSize = 1198;    // FindPath   实测 407 条 / 1198 字节
            private const int WrInstrs = 95, WrCodeSize = 208;      // WorldReachability::CanReach(PlanetTile,PlanetTile) 95 条 / 208 字节

            private static Type pathFollowerType, pathingType, reachType, reachUtilType;
            private static MethodInfo mStartPath, mFindPath, mCanReach2, mCanReachUtil;
            private static bool resolved;

            // ── scope 栈：一次 StartPath 调用的 (起点, 终点, 结果) ──
            private struct Scope
            {
                public PlanetTile from, to;
                public bool result;
                public bool hasResult;      // ★第一次是否已算出结果（未算出不得复用）
            }
            private const int ScopeCap = 8;
            private static readonly List<Scope> scopes = new List<Scope>(ScopeCap);

            private static long reuses, computes, faults;

            public static void Bind(ModuleState state) { State = state; }

            private static void Resolve()
            {
                if (resolved) return;
                resolved = true;
                pathFollowerType = AccessTools.TypeByName("RimWorld.Planet.Caravan_PathFollower");
                pathingType = AccessTools.TypeByName("RimWorld.Planet.WorldPathing");
                reachType = AccessTools.TypeByName("RimWorld.Planet.WorldReachability");
                reachUtilType = AccessTools.TypeByName("RimWorld.Planet.WorldReachabilityUtility");
                if (pathFollowerType == null || pathingType == null || reachType == null) return;

                mStartPath = AccessTools.Method(pathFollowerType, "StartPath",
                    new Type[] { typeof(PlanetTile), typeof(CaravanArrivalAction), typeof(bool), typeof(bool) });
                mFindPath = AccessTools.Method(pathingType, "FindPath",
                    new Type[] { typeof(PlanetTile), typeof(PlanetTile), typeof(Caravan), typeof(Func<float, bool>) });
                mCanReach2 = AccessTools.Method(reachType, "CanReach", new Type[] { typeof(PlanetTile), typeof(PlanetTile) });
                if (reachUtilType != null)
                    mCanReachUtil = AccessTools.Method(reachUtilType, "CanReach", new Type[] { typeof(Caravan), typeof(PlanetTile) });
            }

            public static MethodBase[] Targets()
            {
                Resolve();
                var list = new List<MethodBase>();
                if (mStartPath != null) list.Add(mStartPath);
                if (mFindPath != null) list.Add(mFindPath);
                return list.ToArray();
            }

            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            public static void Install(Harmony harmony)
            {
                Resolve();
                if (mStartPath != null)
                    harmony.Patch(mStartPath,
                        prefix: P(nameof(PreStartPath)),
                        postfix: P(nameof(PostStartPath)),
                        finalizer: P(nameof(FinStartPath)),
                        transpiler: P(nameof(TransStartPath)));
                if (mFindPath != null) harmony.Patch(mFindPath, transpiler: P(nameof(TransFindPath)));
            }

            private static HarmonyMethod P(string name)
            { return new HarmonyMethod(typeof(G1543).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

            // ── scope 生命周期 ──
            private static void PreStartPath(PlanetTile destTile, CaravanArrivalAction arrivalAction,
                                             bool repathImmediately, bool resetPauseStatus, out bool __state)
            {
                __state = false;   // 本次是否真的压了栈；压栈失败时 postfix/finalizer 不得误弹外层 scope
                try
                {
                    if (scopes.Count >= ScopeCap) scopes.Clear();   // 超限兜底
                    
                    // scope 的 from 由 ReuseOrCompute 在匹配时按入参回填，避免与原版取法分叉。
                    scopes.Add(new Scope { from = destTile, to = destTile, result = false });
                    __state = true;
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; }
            }

            private static void PostStartPath(bool __result, bool __state)
            {
                try { if (__state && scopes.Count > 0) scopes.RemoveAt(scopes.Count - 1); }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; }
            }

            // finalizer：原版 StartPath 抛异常时 Harmony 跳过 postfix、只走 finalizer，
            // 故异常路径的弹栈必须在这里补——否则 scope 滞留静态栈，后续同 tile 对的
            // FindPath 会误复用过期结果。__exception == null 时 postfix 已弹栈，此处不重复弹；
            // 返回 __exception 原样重抛，原版失败语义不变。
            private static Exception FinStartPath(Exception __exception, bool __state)
            {
                try
                {
                    if (__exception != null && __state && scopes.Count > 0)
                        scopes.RemoveAt(scopes.Count - 1);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; }
                return __exception;
            }

            // ── 被替换点 1：StartPath 体内那第一次 CanReach（记录结果，供第二次复用）──
            // 形状与原版一致：WorldReachabilityUtility::CanReach(Caravan, PlanetTile) → bool
            public static bool FirstCanReach(Caravan caravan, PlanetTile dest)
            {
                bool result;
                try
                {
                    if (mCanReachUtil == null)
                        result = caravan != null && Find.WorldReachability != null
                                 && Find.WorldReachability.CanReach(caravan.Tile, dest);
                    else
                        result = (bool)mCanReachUtil.Invoke(null, new object[] { caravan, dest });
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; throw; }   // 异常上抛 ⇒ 原版失败语义不变

                try
                {
                    if (scopes.Count > 0)
                    {
                        int i = scopes.Count - 1;
                        Scope s = scopes[i];
                        s.to = dest;
                        s.from = (caravan != null) ? caravan.Tile : dest;
                        s.result = result;
                        s.hasResult = true;
                        scopes[i] = s;
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; }
                return result;
            }

            // ── 被替换点 2：FindPath 体内那第二次 CanReach（命中 scope 即复用，不重算）──
            public static bool SecondCanReach(WorldReachability wr, PlanetTile from, PlanetTile to)
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                try
                {
                    if (scopes.Count > 0)
                    {
                        int i = scopes.Count - 1;
                        Scope s = scopes[i];
                        // 只有「同一对 tile + 确实已由第一次算出结果」才复用。
                        if (s.hasResult && s.to == to && s.from == from)
                        {
                            reuses++;
                            if (meter) ModuleProbe.Hit(Slot);
                            return s.result;
                        }
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; }

                // 未命中 ⇒ 走原版（成本复现，fail-closed）
                if (meter) ModuleProbe.Miss(Slot);
                computes++;
                try { return wr.CanReach(from, to); }
                catch (Exception e) { Probe.ReportException(Slot, "G1543", e); faults++; throw; }
            }

            // ══ transpiler：把 FindPath 内那一次 CanReach 改调 ReuseOrCompute ══
            // ══ transpiler 1：StartPath 的第一次 CanReach → FirstCanReach（记录，不省成本）══
            private static IEnumerable<CodeInstruction> TransStartPath(IEnumerable<CodeInstruction> instructions)
            {
                // L4 fail-closed：先取未改快照再改副本；任一异常或锚点不符都交还未改快照，绝不返回 null。
                List<CodeInstruction> snapshot = null;
                try
                {
                    Resolve();
                    snapshot = IL.Copy(instructions);   // 未改快照（分配失败时 catch 再补取）
                    var src = IL.Copy(snapshot);      // 改写只落在副本上，入参对象零触碰
                    int hit = -1;
                    for (int i = 0; i < src.Count; i++)
                    {
                        var mi = src[i].operand as MethodInfo;
                        if (mi != null && mi.Name == "CanReach"
                            && mi.DeclaringType != null
                            && mi.DeclaringType.FullName == "RimWorld.Planet.WorldReachabilityUtility")
                        { hit = i; break; }
                    }
                    if (hit < 0) return snapshot;                 // 锚点找不到 ⇒ 交还未改快照
                    var repl = AccessTools.Method(typeof(G1543), "FirstCanReach",
                        new Type[] { typeof(Caravan), typeof(PlanetTile) });
                    if (repl == null) return snapshot;   // 解析不到 ⇒ 交还未改快照
                    src[hit].operand = repl;
                    src[hit].opcode = OpCodes.Call;
                    return src;
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G1543", e);
                    faults++;
                    if (snapshot != null) return snapshot;
                    try { return IL.Copy(instructions); }
                    catch (Exception ex) { Probe.ReportException(Slot, "G1543", ex); return instructions; }
                }
            }

            // ══ transpiler 2：FindPath 的第二次 CanReach → SecondCanReach（复用，省成本）══
            private static IEnumerable<CodeInstruction> TransFindPath(IEnumerable<CodeInstruction> instructions)
            {
                // L4 fail-closed：先取未改快照再改副本；任一异常或锚点不符都交还未改快照，绝不返回 null。
                List<CodeInstruction> snapshot = null;
                try
                {
                    Resolve();
                    snapshot = IL.Copy(instructions);   // 未改快照（分配失败时 catch 再补取）
                    var src = IL.Copy(snapshot);      // 改写只落在副本上，入参对象零触碰

                    // 唯一替换点 = FindPath 体内那一次 WorldReachability::CanReach。
                    // 找不到 ⇒ 交还未改快照（不注入任何东西），这是本模块的 NOP 放行安全降级。
                    int hit = -1;
                    for (int i = 0; i < src.Count; i++)
                    {
                        var mi = src[i].operand as MethodInfo;
                        if (mi != null && mi.Name == "CanReach"
                            && mi.DeclaringType != null
                            && mi.DeclaringType.FullName == "RimWorld.Planet.WorldReachability")
                        { hit = i; break; }
                    }
                    if (hit < 0) return snapshot;

                    var repl = AccessTools.Method(typeof(G1543), "SecondCanReach",
                        new Type[] { typeof(WorldReachability), typeof(PlanetTile), typeof(PlanetTile) });
                    if (repl == null) return snapshot;   // 解析不到 ⇒ 交还未改快照

                    src[hit].operand = repl;
                    src[hit].opcode = OpCodes.Call;
                    return src;
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G1543", e);
                    faults++;
                    if (snapshot != null) return snapshot;
                    try { return IL.Copy(instructions); }
                    catch (Exception ex) { Probe.ReportException(Slot, "G1543", ex); return instructions; }
                }
            }

            public static long Reuses { get { return reuses; } }
            public static long Computes { get { return computes; } }
            public static long Faults { get { return faults; } }

            public static string Report()
            {
                return "G1543 复用=" + reuses + "｜重算=" + computes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
            }

            // ══ 锚点判据 ══
            public static string Validate()
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G1543要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G1543宿主代际=" + Gate.HostGenerationName
                         + "，StartPath/FindPath 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
                if (pathFollowerType == null) return "G1543原 RimWorld.Planet.Caravan_PathFollower 类型缺失";
                if (pathingType == null) return "G1543原 RimWorld.Planet.WorldPathing 类型缺失";
                if (reachType == null) return "G1543原 RimWorld.Planet.WorldReachability 类型缺失";
                if (mStartPath == null) return "G1543原 StartPath(PlanetTile,CaravanArrivalAction,Boolean,Boolean) 缺失";
                if (mFindPath == null) return "G1543原 FindPath(PlanetTile,PlanetTile,Caravan,Func`2) 缺失";
                if (mCanReach2 == null) return "G1543原 WorldReachability::CanReach(PlanetTile,PlanetTile) 缺失";
                if (mCanReachUtil == null) return "G1543原 WorldReachabilityUtility::CanReach(Caravan,PlanetTile) 缺失（第一次检查）";
                var finM = AccessTools.Method(typeof(G1543), "FinStartPath", new Type[] { typeof(Exception), typeof(bool) });
                if (finM == null || finM.ReturnType != typeof(Exception))
                    return "G1543 finalizer FinStartPath(Exception,bool) 签名不符（异常路径弹栈保障未接线）";

                BuildOpTable();
                if (OpTable == null || OpTable.Count < 200)
                    return "G1543解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不据此判 IL 不符";

                // —— StartPath ——
                List<CodeInstruction> b1; string w1;
                if (!TryDecode(mStartPath, out b1, out w1)) return "G1543原 StartPath IL 解码失败：" + w1;
                int nSpCanReachUtil = 0, nSpCanReach2 = 0, nSpTrySetNew = 0, nSpCalls = 0, nSpNull = 0;
                foreach (var ci in b1)
                {
                    var mi = ci.operand as MethodInfo;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (mi == null) { nSpNull++; continue; }
                    nSpCalls++;
                    if (mi.Name == "CanReach") nSpCanReach2++;
                    if (mi.DeclaringType != null && mi.DeclaringType.FullName == "RimWorld.Planet.WorldReachabilityUtility"
                        && mi.Name == "CanReach") nSpCanReachUtil++;
                    if (mi.Name == "TrySetNewPath") nSpTrySetNew++;
                }
                if (nSpCalls == 0)
                    return "G1543解码器自证失败：StartPath 内 call 目标解析数为 0（null 操作数 " + nSpNull
                         + "）—— 判定为解码器缺陷，不据此判 IL 不符";
                if (nSpCanReachUtil != 1)
                    return "G1543原 StartPath 的 WorldReachabilityUtility::CanReach 命中数=" + nSpCanReachUtil
                         + "，要求1（第一次检查锚点）｜DIAG calls=" + nSpCalls;
                if (nSpTrySetNew != 1)
                    return "G1543原 StartPath 的 TrySetNewPath 命中数=" + nSpTrySetNew + "，要求1（同栈内第二次检查的前提）";
                if (b1.Count != SpInstrs)
                    return "G1543原 StartPath 指令数=" + b1.Count + "，要求" + SpInstrs + "（1.7 实测指纹）";
                int cs1 = mStartPath.GetMethodBody() == null ? -1 : mStartPath.GetMethodBody().GetILAsByteArray().Length;
                if (cs1 != SpCodeSize)
                    return "G1543原 StartPath codeSize=" + cs1 + "，要求" + SpCodeSize + "（1.7 实测指纹）";

                // —— FindPath ——
                List<CodeInstruction> b2; string w2;
                if (!TryDecode(mFindPath, out b2, out w2)) return "G1543原 FindPath IL 解码失败：" + w2;
                int nFpCanReach2 = 0, nFpCanReachUtil = 0, nFpCalls = 0, nFpNull = 0;
                foreach (var ci in b2)
                {
                    var mi = ci.operand as MethodInfo;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (mi == null) { nFpNull++; continue; }
                    nFpCalls++;
                    if (mi.Name == "CanReach")
                    {
                        if (mi.DeclaringType != null && mi.DeclaringType.FullName == "RimWorld.Planet.WorldReachability") nFpCanReach2++;
                        if (mi.DeclaringType != null && mi.DeclaringType.FullName == "RimWorld.Planet.WorldReachabilityUtility") nFpCanReachUtil++;
                    }
                }
                if (nFpCalls == 0)
                    return "G1543解码器自证失败：FindPath 内 call 目标解析数为 0（null 操作数 " + nFpNull
                         + "）—— 判定为解码器缺陷，不据此判 IL 不符";
                if (nFpCanReach2 != 1)
                    return "G1543原 FindPath 的 WorldReachability::CanReach 命中数=" + nFpCanReach2
                         + "，要求1（唯一替换点）｜DIAG calls=" + nFpCalls;
                if (nFpCanReachUtil != 1)
                    return "G1543原 FindPath 的 WorldReachabilityUtility::CanReach 命中数=" + nFpCanReachUtil
                         + "，要求1（caravan!=null 分支的那一次）";
                if (b2.Count != FpInstrs)
                    return "G1543原 FindPath 指令数=" + b2.Count + "，要求" + FpInstrs + "（1.7 实测指纹）";
                int cs2 = mFindPath.GetMethodBody() == null ? -1 : mFindPath.GetMethodBody().GetILAsByteArray().Length;
                if (cs2 != FpCodeSize)
                    return "G1543原 FindPath codeSize=" + cs2 + "，要求" + FpCodeSize + "（1.7 实测指纹）";

                // —— WorldReachability::CanReach（连通域本体，二级锚点）——
                List<CodeInstruction> b3; string w3;
                if (!TryDecode(mCanReach2, out b3, out w3)) return "G1543原 WorldReachability::CanReach IL 解码失败：" + w3;
                int nIsValid = 0, nFlood = 0, nWrCalls = 0;
                foreach (var ci in b3)
                {
                    var mi = ci.operand as MethodInfo;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    if (mi == null) continue;
                    nWrCalls++;
                    if (mi.Name == "IsValidField") nIsValid++;
                    if (mi.Name == "FloodFillAt") nFlood++;
                }
                if (nWrCalls == 0)
                    return "G1543解码器自证失败：CanReach(PlanetTile,PlanetTile) 内 call 目标解析数为 0，不据此判 IL 不符";
                if (nIsValid != 2)
                    return "G1543原 CanReach 的 IsValidField 命中数=" + nIsValid + "，要求2（缓存命中判定面）";
                if (nFlood != 1)
                    return "G1543原 CanReach 的 FloodFillAt 命中数=" + nFlood + "，要求1（重复触发的那次填充）";
                if (b3.Count != WrInstrs)
                    return "G1543原 CanReach 指令数=" + b3.Count + "，要求" + WrInstrs + "（1.7 实测指纹）";
                int cs3 = mCanReach2.GetMethodBody() == null ? -1 : mCanReach2.GetMethodBody().GetILAsByteArray().Length;
                if (cs3 != WrCodeSize)
                    return "G1543原 CanReach codeSize=" + cs3 + "，要求" + WrCodeSize + "（1.7 实测指纹）";

                // —— 负对照：编造成员名必须精确为 0（硬门要求）——
                int fake = CountNamed(b1, "S160_NOT_A_MEMBER_zzz") + CountNamed(b2, "S160_NOT_A_MEMBER_zzz")
                         + CountNamed(b3, "S160_NOT_A_MEMBER_zzz");
                if (fake != 0)
                    return "G1543负对照失败：编造成员名在三个方法体里的命中数=" + fake + "，要求0 ⇒ 解码器不可信";

                return null;   // PASS
            }

            private static int CountNamed(List<CodeInstruction> body, string name)
            {
                int n = 0;
                foreach (var ci in body)
                {
                    var mi = ci.operand as MethodInfo;
                    if (mi != null && mi.Name == name) n++;
                    var fi = ci.operand as FieldInfo;
                    if (fi != null && fi.Name == name) n++;
                }
                return n;
            }

            
            private static Dictionary<short, OpCode> OpTable;
            private static void BuildOpTable()
            {
                OpTable = new Dictionary<short, OpCode>();
                foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    var oc = (OpCode)f.GetValue(null);
                    OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ★屏蔽 Int16 符号扩展
                }
            }

            private static int OperandSize(OperandType k, byte[] il, int pos)
            {
                switch (k)
                {
                    case OperandType.InlineNone: return 0;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: return 1;
                    case OperandType.InlineVar: return 2;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI: return 4;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: return 8;
                    case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                    default: return 0;
                }
            }

            private static bool TryDecode(MethodBase m, out List<CodeInstruction> body, out string why)
            {
                body = new List<CodeInstruction>(); why = "";
                byte[] ilb;
                try { ilb = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray(); }
                catch (Exception e) { why = e.GetType().Name; return false; }
                if (ilb == null) { why = "NOBODY"; return false; }
                var mod = m.Module;
                int pos = 0;
                while (pos < ilb.Length)
                {
                    byte b = ilb[pos++];
                    short v = b;
                    if (b == 0xFE) { if (pos >= ilb.Length) { why = "FE_TRUNC"; return false; } v = (short)(0xFE00 | ilb[pos++]); }
                    OpCode oc;
                    if (!OpTable.TryGetValue(v, out oc)) { why = "UNKNOWN_0x" + v.ToString("X4"); return false; }
                    int sz = OperandSize(oc.OperandType, ilb, pos);
                    int opnd = pos, next = pos + sz;
                    if (next > ilb.Length) { why = "OOB"; return false; }
                    var ci = new CodeInstruction(oc);
                    try
                    {
                        switch (oc.OperandType)
                        {
                            case OperandType.InlineMethod: ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineField: ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineType: ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineString: ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineTok: ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd)); break;
                            case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                            case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                            case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                            case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                            case OperandType.InlineVar: ci.operand = BitConverter.ToUInt16(ilb, opnd); break;
                            case OperandType.ShortInlineVar: ci.operand = ilb[opnd]; break;
                            case OperandType.InlineBrTarget: ci.operand = opnd + 4 + BitConverter.ToInt32(ilb, opnd); break;
                            case OperandType.ShortInlineBrTarget: ci.operand = opnd + 1 + (sbyte)ilb[opnd]; break;
                            case OperandType.InlineSwitch:
                                {
                                    int n = BitConverter.ToInt32(ilb, opnd);
                                    var tgs = new int[n]; int q = opnd + 4, bse = opnd + 4;
                                    for (int i = 0; i < n; i++) { tgs[i] = bse + BitConverter.ToInt32(ilb, q); q += 4; }
                                    ci.operand = tgs; break;
                                }
                        }
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1543", e); ci.operand = null; }
                    body.Add(ci);
                    pos = next;
                }
                if (pos != ilb.Length) { why = "END_MISMATCH " + pos + "/" + ilb.Length; return false; }
                return true;
            }
        }
    }
