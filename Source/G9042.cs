using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9042 · Building_Door::get_WillCloseSoon 的占用格与阻塞判定缓存
    //
    // 条目：VC-RH-BUILDING_DOOR_WILL_CLOSE_TICK
    //
    // 目标：RimWorld.Building_Door::get_WillCloseSoon（实例零参属性 getter，返回 bool）。
    // 调用方：SnapshotWillCloseSoonForJobs 与 get_FreePassage。
    //   get_BlockedOpenMomentary 在体内被调用 2 次、GenAdj::OccupiedRect(Thing) 1 次、
    //   WillCloseSoonThreshold 1 次、CanTryCloseAutomatically 1 次、PawnCanOpen 1 次、
    //   StuckOpen 0 次（它在 BlockedOpenMomentary 体内）。⇒ 两个 codeSize 不同，
    //   Validate 不写死 codeSize，只断言「这些成员真的被调用」。
    //
    //   （两者都不是转译真挂载点，故本模块只挂 get_WillCloseSoon 本体。）
    //
    //
    // ── 这部分成本（1.7 方法体逐行实读）────────────
    // getter 本体是一个「先查门状态、再逐格扫 pawn」的线性扫描：
    //   ① 未 Spawned、门未开、常开三种早退；
    //   ② 关闭倒计时窗口内先求 BlockedOpenMomentary；
    //   ③ 可自动关闭时再判一次（可能复用上一次结果）；
    //   ④ 最后逐格扫占用矩形内的 pawn。
    //
    // 1.7 实读：351 字节 / 137 条指令，LINEAR_SCAN（线性扫描）。
    //
    // 同一次调用里的重复求值面（本模块消除的正是这几处）：
    //   ① BlockedOpenMomentary 最多被求值两次（第 4、5 两分支各一次），而它内部还要再做
    //      一次 StuckOpen（1x1 门便宜；非 1x1 门走 DoorUtility.WallRequirementCells）
    //      + 一次 OccupiedRect() + 一次逐格 GetThingList 扫描；
    //   ② OccupiedRect() 在同一次调用里最多被算三次（阻塞判定两次 + 末尾扫描一次），
    //      而它只是 GenAdj.OccupiedRect(Position, Rotation, def.size) 的纯投影；
    //   ③ WillCloseSoonThreshold（= CloseDelayAdjusted + 1）是只读投影。
    //   ⇒ 这些都是同一次调用内的纯函数重复求值：门的位置、旋转、尺寸、占用物、供电状态
    //      在 getter 执行期间不会被任何被调者改写（getter 全程只读，写 openInt/ticksUntilClose
    //      的只有 Tick/DoorOpen/DoorTryClose），故缓存严格等价。
    //
    // ── 机制 ─────────────────────────────────────────────────────────────
    // Prefix 完整复刻原版判定树（全部分支与短路顺序逐条保留），只做三件事：
    //   ① OccupiedRect() 每次调用只算一次，供阻塞判定与 pawn 扫描共用；
    //   ② BlockedOpenMomentary 的结果在本次调用内记忆化（最多算一次）；
    //   ③ 逐格扫描与阻塞判定改用 rect.min/max 定长循环（两处都是「存在即真」的搜索，
    //      结果与遍历顺序无关，故格序不可能影响返回值）。
    //   私有成员：openInt/holdOpenInt/ticksUntilClose 走 Harmony 的 ___ 字段注入；
    //   外部不可调用的属性（StuckOpen / CanTryCloseAutomatically / WillCloseSoonThreshold）
    //   走反射委托，**调用的是宿主自己的实现**，不重写阈值公式、不复制常量。
    //
    // ── 严格等价性（六维零差异）──────────────────────────────────────────
    //   返回值：逐分支同序同短路；唯一被合并的是两次相同的纯属性求值；
    //   副作用：getter 不写任何字段，跳过原体不丢副作用；
    //   随机数：无 Rand 调用；存档：不碰 Scribe；
    //   枚举顺序：不依赖（见 ③）；线程：仍只在主线程（Gate.CanUse 要求 MainThread）。
    //
    // ── 安全阀 ───────────────────────────────────────────────────────────
    //   Prefix 全程 try/catch，任何异常 ⇒ 计故障并 return true 交还原版执行；
    //   另有低频影子校验（每 512 次调用一次）：把本次缓存的占用格矩形与阻塞判定结果，
    //   与宿主自己重新算出的 OccupiedRect()/BlockedOpenMomentary 逐项对比，
    //   不一致即计影子不符并放行原版。
    // =====================================================================
    [LeanModule("G9042", "门关闭预判的占用格与阻塞判定缓存", 1, HostGen.V17), HarmonyPatch]
    public static class G9042
    {
        public static ModuleState State;
        private const int Slot = 549;

        public const string ContractId = "G9042.VC-RH-BUILDING_DOOR_WILL_CLOSE_TICK.v1";

        public const string ContractDescription =
            "消除 VC-RH-BUILDING_DOOR_WILL_CLOSE_TICK 点名的成本：RimWorld.Building_Door::get_WillCloseSoon\n"
            + "（ExactKey Assembly-CSharp::RimWorld.Building_Door::get_WillCloseSoon@0x0600AC89，\n"
            + "351 B / 137 条指令，LINEAR_SCAN；调用方 SnapshotWillCloseSoonForJobs 与 get_FreePassage）。\n"
            + "该 getter 每 tick 被调用，并在同一次调用里把几样只读投影重复求值\n"
            + "① BlockedOpenMomentary 在第 4、5 两分支各求一次（内部含 StuckOpen + OccupiedRect + 逐格扫物）；\n"
            + "② OccupiedRect 最多算三次（阻塞判定两次 + 末尾 pawn 扫描一次）；\n"
            + "③ WillCloseSoonThreshold（CloseDelayAdjusted + 1）。\n\n"
            + "改什么：用 Prefix 完整复刻判定树，占用格矩形每次调用只算一次并与阻塞判定、pawn 扫描共用；\n"
            + "阻塞判定在本次调用内记忆化（最多一次）；私有字段经 ___ 注入，\n"
            + "外部不可调用的属性经反射委托调用宿主自己的实现（不复制阈值公式、不写死常量）。\n\n"
            + "为什么等价：这些投影都是只读纯函数，getter 执行期间门的位置/旋转/尺寸/占用物/供电状态\n"
            + "不会被任何被调者改写（getter 全程无 stfld/stsfld），故同一次调用内重复求值必得同值；\n"
            + "两处逐格循环都是「存在即真」的搜索，结果与遍历顺序无关；getter 无 Rand、不碰 Scribe。\n\n"
            + "安全阀：Prefix 全程 try/catch，异常一律 return true 交还原版；\n"
            + "另有每 512 次一次的影子校验，把缓存的矩形与阻塞判定结果与宿主自己重算的值逐项对比，\n"
            + "不一致即计数并放行原版。\n\n"
            + "生效条件：门已 Spawned、已打开且未常开时才可能走到被优化的分支；\n"
            + "判据是「本次调用内是否省下了重复求值」，与帧率、tick 数、任何节奏常量无关。";

        private static MethodInfo targetMethod;
        private static Func<Building_Door, bool> stuckOpen;
        private static Func<Building_Door, bool> canTryCloseAutomatically;
        private static Func<Building_Door, int> willCloseSoonThreshold;
        private static bool resolved;

        // 计数器一律不给初值 ⇒ 不生成 .cctor（Lazy 铁律：存档中途启用也安全）。
        private static long entries, fastPath, blockedComputed, blockedReused;
        private static long rectComputes, shadowChecks, shadowMismatches, faults;

        private const int ShadowCheckMask = 511;

        private static void Resolve()
        {
            if (resolved) return;

            targetMethod = AccessTools.PropertyGetter(typeof(Building_Door), "WillCloseSoon");

            MethodInfo so = AccessTools.PropertyGetter(typeof(Building_Door), "StuckOpen");
            if (so != null)
                stuckOpen = (Func<Building_Door, bool>)so.CreateDelegate(typeof(Func<Building_Door, bool>));

            MethodInfo ct = AccessTools.PropertyGetter(typeof(Building_Door), "CanTryCloseAutomatically");
            if (ct != null)
                canTryCloseAutomatically = (Func<Building_Door, bool>)ct.CreateDelegate(typeof(Func<Building_Door, bool>));

            MethodInfo th = AccessTools.PropertyGetter(typeof(Building_Door), "WillCloseSoonThreshold");
            if (th != null)
                willCloseSoonThreshold = (Func<Building_Door, int>)th.CreateDelegate(typeof(Func<Building_Door, int>));

            resolved = true;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9042要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9042仅在宿主代际 1.7 上验证过";

            Resolve();
            if (targetMethod == null) return "G9042目标 Building_Door::get_WillCloseSoon 缺失";
            if (targetMethod.IsStatic) return "G9042目标是静态方法，但它是实例属性 getter（不得按静态靶绑 __0/__1）";
            if (targetMethod.ReturnType != typeof(bool)) return "G9042目标返回类型不是 bool";
            if (targetMethod.GetParameters().Length != 0) return "G9042目标不是零参 getter";

            if (stuckOpen == null) return "G9042宿主属性 Building_Door::StuckOpen 不可访问";
            if (canTryCloseAutomatically == null) return "G9042宿主属性 Building_Door::CanTryCloseAutomatically 不可访问";
            if (willCloseSoonThreshold == null) return "G9042宿主属性 Building_Door::WillCloseSoonThreshold 不可访问";

            FieldInfo fi = typeof(Building_Door).GetField("openInt", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null || fi.IsStatic || fi.FieldType != typeof(bool)) return "G9042原字段 Building_Door.openInt 缺失或极性/类型不符";
            fi = typeof(Building_Door).GetField("holdOpenInt", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null || fi.IsStatic || fi.FieldType != typeof(bool)) return "G9042原字段 Building_Door.holdOpenInt 缺失或极性/类型不符";
            fi = typeof(Building_Door).GetField("ticksUntilClose", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null || fi.IsStatic || fi.FieldType != typeof(int)) return "G9042原字段 Building_Door.ticksUntilClose 缺失或极性/类型不符";

            MethodInfo mPre = typeof(G9042).GetMethod("WillCloseSoon_Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9042 Prefix 方法缺失";

            bool hasInstance = false, hasResult = false;
            foreach (ParameterInfo p in mPre.GetParameters())
            {
                string n = p.Name;
                if (n == "__instance")
                {
                    if (p.ParameterType != typeof(Building_Door)) return "G9042 __instance 形参类型不是 Building_Door";
                    hasInstance = true;
                }
                else if (n == "__result")
                {
                    if (!p.ParameterType.IsByRef || p.ParameterType.GetElementType() != typeof(bool)) return "G9042 __result 形参不是 ref bool";
                    hasResult = true;
                }
                else if (n != null && n.StartsWith("___", StringComparison.Ordinal))
                {
                    // 形参名机械闸：___X 必须能在宿主上找到非静态同名字段，否则补丁静默零挂载。
                    FieldInfo pf = typeof(Building_Door).GetField(n.Substring(3), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (pf == null) return "G9042 Prefix 形参 " + n + " 在宿主上无同名字段（会静默零挂载）";
                    if (pf.IsStatic) return "G9042 Prefix 形参 " + n + " 对应静态字段，不得按实例字段注入";
                    if (!p.ParameterType.IsAssignableFrom(pf.FieldType)) return "G9042 Prefix 形参 " + n + " 类型与宿主字段不符";
                }
            }
            if (!hasInstance || !hasResult) return "G9042 Prefix 缺少 __instance 或 ref bool __result";

            // IL 锚点：目标方法体必须真的调用这些成员。
            // ⚠ 实读（Assembly-CSharp 元数据）：OccupiedRect 不是 Thing 的实例方法，
            //   而是 Verse.GenAdj 的扩展重载（1/3/4 参），get_WillCloseSoon 只调 1 参那个；
            //   StuckOpen 也不在本方法体内（它在 BlockedOpenMomentary 里）⇒ 不作本方法的 IL 锚点，
            //   只由上面的委托非空校验负责。
            //   故锚点按「语义组」判定：同组任一候选被调用即通过，既容忍重载改名，也仍会因宿主漂移而失败。
            if (!AnyCalled(targetMethod, typeof(Building_Door), "get_BlockedOpenMomentary", 0))
                return "G9042目标 IL 未调用 BlockedOpenMomentary（宿主已漂移？）";
            if (!AnyCalled(targetMethod, typeof(Building_Door), "get_WillCloseSoonThreshold", 0))
                return "G9042目标 IL 未调用 WillCloseSoonThreshold（宿主已漂移？）";
            if (!AnyCalled(targetMethod, typeof(Building_Door), "get_CanTryCloseAutomatically", 0))
                return "G9042目标 IL 未调用 CanTryCloseAutomatically（宿主已漂移？）";
            if (!AnyCalled(targetMethod, typeof(Building_Door), "PawnCanOpen", 1))
                return "G9042目标 IL 未调用 PawnCanOpen(Pawn)（宿主已漂移？）";
            if (!AnyCalled(targetMethod, typeof(GenAdj), "OccupiedRect", 1)
                && !AnyCalled(targetMethod, typeof(Thing), "OccupiedRect", 0))
                return "G9042目标 IL 未调用占用格投影 OccupiedRect（宿主已漂移？）";

            return null;
        }

        public static string Report()
        {
            return "G9042 进入=" + entries + "｜快路径返回=" + fastPath
                + "｜阻塞判定求值=" + blockedComputed + "｜阻塞判定复用=" + blockedReused
                + "｜占用格计算=" + rectComputes
                + "｜影子校验=" + shadowChecks + "｜影子不符=" + shadowMismatches
                + "｜故障=" + faults;
        }

        public static void Clear()
        {
            entries = 0; fastPath = 0; blockedComputed = 0; blockedReused = 0;
            rectComputes = 0; shadowChecks = 0; shadowMismatches = 0; faults = 0;
        }

        // ── 补丁体：实例属性 getter ⇒ 必须用 __instance，不得绑 __0/__1 ──────────
        [HarmonyPatch(typeof(Building_Door), "get_WillCloseSoon")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool WillCloseSoon_Prefix(Building_Door __instance, ref bool __result,
            bool ___openInt, bool ___holdOpenInt, int ___ticksUntilClose)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            entries++;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                // 分支 1：未 Spawned ⇒ true
                if (!__instance.Spawned) { __result = true; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }
                // 分支 2：门没开 ⇒ true
                if (!___openInt) { __result = true; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }
                // 分支 3：常开 ⇒ false
                if (___holdOpenInt) { __result = false; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }

                Map map = __instance.Map;
                CellRect rect = __instance.OccupiedRect();   // 每次调用只算一次，后面共用
                rectComputes++;

                bool blocked = false;
                bool blockedDone = false;

                // 分支 4：关闭倒计时窗口
                if (___ticksUntilClose > 0 && ___ticksUntilClose <= willCloseSoonThreshold(__instance))
                {
                    blocked = ComputeBlocked(__instance, map, rect);
                    blockedDone = true;
                    blockedComputed++;
                    if (!ShadowOk(__instance, rect, blocked)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    if (!blocked) { __result = true; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }
                }

                // 分支 5：自动关闭
                if (canTryCloseAutomatically(__instance))
                {
                    if (blockedDone) blockedReused++;
                    else
                    {
                        blocked = ComputeBlocked(__instance, map, rect);
                        blockedDone = true;
                        blockedComputed++;
                        if (!ShadowOk(__instance, rect, blocked)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    }
                    if (!blocked) { __result = true; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }
                }

                // 分支 6：逐格扫描（存在即真 ⇒ 结果与格序无关）
                for (int z = rect.minZ; z <= rect.maxZ; z++)
                {
                    for (int x = rect.minX; x <= rect.maxX; x++)
                    {
                        IntVec3 cell = new IntVec3(x, 0, z);
                        for (int i = 0; i < 5; i++)
                        {
                            IntVec3 c = cell + GenAdj.CardinalDirectionsAndInside[i];
                            if (!c.InBounds(map)) continue;

                            List<Thing> things = c.GetThingList(map);
                            for (int j = 0; j < things.Count; j++)
                            {
                                Pawn p = things[j] as Pawn;
                                if (p == null || p.HostileTo(__instance) || p.Downed || !__instance.PawnCanOpen(p)) continue;
                                if (p.Position == cell || (p.pather.Moving && p.pather.nextCell == cell))
                                { __result = true; if (meter) ModuleProbe.Hit(Slot); CountFast(); return false; }
                            }
                        }
                    }
                }

                __result = false;
                if (meter) ModuleProbe.Hit(Slot);
                CountFast();
                return false;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G9042.WillCloseSoon缓存门/" + Gate.Desc(e));
                return true;   // Fail-safe：任何异常必回落原生执行
            }
        }

        // 复刻 BlockedOpenMomentary 的判定树，唯一差别是复用已算好的占用格矩形。
        private static bool ComputeBlocked(Building_Door door, Map map, CellRect rect)
        {
            if (stuckOpen(door)) return true;

            for (int z = rect.minZ; z <= rect.maxZ; z++)
            {
                for (int x = rect.minX; x <= rect.maxX; x++)
                {
                    List<Thing> thingList = new IntVec3(x, 0, z).GetThingList(map);
                    for (int i = 0; i < thingList.Count; i++)
                    {
                        Thing t = thingList[i];
                        ThingCategory cat = t.def.category;
                        if (cat == ThingCategory.Item || cat == ThingCategory.Pawn || t is Corpse) return true;
                    }
                }
            }
            return false;
        }

        // 低频影子校验：与宿主自己的实现对读，不一致即放行原版。
        private static bool ShadowOk(Building_Door door, CellRect rect, bool blocked)
        {
            if ((entries & ShadowCheckMask) != 0) return true;
            shadowChecks++;

            CellRect fresh = door.OccupiedRect();
            if (fresh.minX != rect.minX || fresh.maxX != rect.maxX
                || fresh.minZ != rect.minZ || fresh.maxZ != rect.maxZ)
            {
                shadowMismatches++;
                return false;
            }
            if (door.BlockedOpenMomentary == blocked) return true;
            shadowMismatches++;
            return false;
        }

        private static void CountFast()
        {
            fastPath++;
            if (State != null) State.Hits++;
        }

        // 在 owner 上按「名字 + 参数个数」找候选方法，只要有一个真被 host 的 IL 调用即通过。
        // ⚠ 只对同模块成员判定：跨程序集成员在 IL 里是 MemberRef token，与 MethodDef token
        //   不在同一编号空间，数值比对必假阴性。
        private static bool AnyCalled(MethodBase host, Type owner, string name, int paramCount)
        {
            if (host == null || owner == null) return false;
            MethodInfo[] ms = owner.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo mi = ms[i];
                if (mi.Name != name) continue;
                if (mi.GetParameters().Length != paramCount) continue;
                if (mi.Module != host.Module) continue;
                if (IlCalls(host, mi)) return true;
            }
            return false;
        }

        // 目标方法体的 IL 是否出现对 callee 的调用操作数（同程序集内 token 同编号空间）。
        private static bool IlCalls(MethodBase host, MethodBase callee)
        {
            byte[] il;
            try
            {
                MethodBody body = host.GetMethodBody();
                if (body == null) return false;
                il = body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9042", e); return false; }
            if (il == null) return false;

            int tok = callee.MetadataToken;
            byte b0 = (byte)(tok & 0xFF), b1 = (byte)((tok >> 8) & 0xFF);
            byte b2 = (byte)((tok >> 16) & 0xFF), b3 = (byte)((tok >> 24) & 0xFF);
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) return true;
            }
            return false;
        }
    }
}
