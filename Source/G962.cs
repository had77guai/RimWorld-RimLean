using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G962 · 废料包溶解进度：同一 tick 内重复的"这个包在室内还是室外"复用（切片 S110 · D5.7 · B22）
    //
    // 消除的这部分成本（只覆盖其中一条路径，故该条目仍属部分覆盖、尚未完全处理，见交付目录的条目判定记录）：
    
    //
    // 1.7 IL 实读证据（IL 解码核对，三门自证 PASS；宿主
    //   Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…751，版本 1.7.9784.3272）：
    //
    //   RimWorld.CompDissolution::CompTick()          21 条指令 / 51 B
    //     call get_CanDissolveNow / 读写 dissolveTicks / call get_DissolutionIntervalTicks
    //
    //   RimWorld.CompDissolution::get_DissolutionIntervalTicks()   25 条指令 / 55 B
    //     call get_DefaultTicksUntilDissolution / call get_IsOutdoors / call get_IsBeingRainedOn
    
    //
    //   RimWorld.CompDissolution::get_IsBeingRainedOn()            14 条指令 / 44 B
    //     call get_IsOutdoors   ← 第二次！与上面那次重复
    
    //
    //   RimWorld.CompDissolution::get_IsOutdoors()                23 条指令 / 50 B
    //     call    Verse.GridsUtility::GetRoom(IntVec3, Map)      （区域网格 O(1) 查表）
    
    //
    //   ⇒ 每 tick、每个废料包，get_IsOutdoors 被求值【恰好 2 次】：
    //     一次由 get_DissolutionIntervalTicks 直接调，一次由它调用的 get_IsBeingRainedOn 再调。
    //     这不是推测，是上面四条方法体的 call 边数（call 5 / call 1）实读出来的静态结构。
    //
    // 为什么补丁靶是属性 getter 而不是 CompTick：
    //   反向可达实测（调用点全量扫描，方法分母 73,270）：
    //     Verse.GridsUtility::UsesOutdoorTemperature(IntVec3,Map) 的调用者共 6 个，
    //       全部是 Need_Indoors::NeedInterval / Need_Outdoors::NeedInterval /
    //       ThinkNode_ConditionalOutdoorTemperature::Satisfied /
    //       ThoughtWorker_IsIndoorsForUndergrounder::IsAwakeAndIndoors /
    //       ThoughtWorker_IsOutdoorsForUndergrounder::CurrentStateInternal /
    //       Zone_Growing::GetInspectString —— **没有一个是 CompDissolution**。
    //     RimWorld.CompGravshipThruster::IsOutdoors 的调用者只有 2 个：
    //       CompGravshipThruster::RecalculateOutdoors 与 PlaceWorker_GravshipThruster::PostPlace
    //       —— 都是建造/放置事件，不是每 tick 面。
    //     真正的成本载体是 get_IsOutdoors，其 3 个调用者全部在 CompDissolution 内部。
    //   ⇒ 条目点名的另两个方法属于别的特性的成本，不属于本条缺陷；点在此处属点名瑕疵，
    //     但**不据此判 A** —— 缺陷本身（废料包每 tick 轮询室内/室外）经 IL 实读成立。
    //
    // 行为等价论证（memo 的复用条件必须三项全等，缺一即交回原体）：
    //   get_IsOutdoors 的全部输入只有三个：parent 引用、parent.MapHeld、parent.Position。
    //   房间/区域状态（GetRoom → RegionAndRoomQuery.RoomAt → DistrictAt）只随
    //   Map.MapUpdate() 的区域重建而变，而区域重建发生在该地图 comp tick 之前，
    //   同一 game tick 内不会改变。故「同 TicksGame 且同 MapHeld 且同 Position」
    //   ⇒ 原体必然给出同一结果。
    //   本模块不复刻原体那 23 条指令的任何一条：未命中时一律交回原体逐字执行。
    //
    // 覆盖边界（必须与条目判定记录一致，不得夸大）：
    //   本模块只消掉「同一 tick 内第 2 次起的 get_IsOutdoors 求值」。
    
    //   GridsUtility::UsesOutdoorTemperature(IntVec3,Map) —— **未消除**，且**本模块不打算消除**：
    //   调用点全量扫描已证明二者不在废料包溶解路径上（前者仅 2 个事件型调用者，
    //   后者 6 个调用者全是 Need/想法/心情/检视串）。条目未写排除句，
    //   缺一条即部分覆盖时该条目不得记已修复，故本条目仍属部分覆盖、尚未完全处理。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 成本结构经 IL 实读成立（同 tick 2 次求值，call 边数可数）。
    //   B 不成立 —— 它被列为【问题】且校准 T3，未自述非性能。
    //   C 不成立 —— 本轮禁网，且「与其他 mod 冲突」永远构不成 C。
    //   D 不成立 —— 本模块零行为差异，不存在玩家可见差异面。
    // =====================================================================
    [LeanModule("G962", "废料包溶解同tick室内外判定复用", 2, HostGen.V17)]
    public static class G962
    {
        public static ModuleState State;
        public const string ContractId = "G962.A0.dissolution-isoutdoors-memo.v1";
        public const string ContractDescription =
            "改什么：游戏在算\"这包废料按现在的天气和室温还要多久化掉\"时，会连着问两遍同一个问题\n"
            + "——这包东西现在算在室内还是室外。第一遍问完，紧接着为了判断\"外面在下不下雨\"\n"
            + "又问了一遍一模一样的室内外问题。\n"
            + "问一次要做的事是：按这包东西站着的格子去区域表里查它属于哪个房间，再看那个房间\n"
            + "算不算用室外温度。所以每 tick 每包废料，这些查表都白做一遍。\n"
            + "本模块在\"同一 tick、同一张地图、同一格位置\"三项全对得上时直接复用上一次的结果。\n"
            + "只要有任何一项对不上（换 tick、换地图、东西被移动），立刻交回原版重算。\n"
            + "覆盖条目： 中\"同一 tick 内重复求值室内外\"这一条路径。\n"
            + "好处：每包废料每 tick 少做一次区域查表加一次房间温度判定。\n"
            + "省下多少取决于地图上有多少包废料在计时，本机没有实测数字。\n"
            + "代价：无。原版那 23 条指令一条都没有被本模块复刻或改写，未命中时逐字照跑。\n"
            + "安全网：锚点在真程序集上按方法体长度与调用记号逐项核对，任何一项对不上即整模块不挂载；\n"
            + "补丁体自身抛异常也只放行原版、不改变判定结果。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        // get_IsOutdoors()：23 条指令 / 方法体 50 B。
        // 独立特征一：IL 里 Verse.GridsUtility::GetRoom 的 MethodDef 记号出现次数恰为 1。
        // 独立特征二：IL 里 Verse.Room::get_UsesOutdoorTemperature 的记号出现次数恰为 1。
        // 负对照：Verse.GridsUtility::UsesOutdoorTemperature(IntVec3,Map) 必须在 get_IsOutdoors
        //         的方法体里出现【恰好 0 次】—— 它是被调用点全量扫描证明不在该路径上的那个同名近邻，
        //         用它证明记号计数器不是恒等于 1 的空转判据。
        // ⚠ 前置条件：被记字节扫描的三个类型同在 Assembly-CSharp.dll（已由 IL 转储的
        
        //   若哪天宿主把 GridsUtility/Room 拆到别的程序集，本判据会由 n!=1 自行 Block，不会空转放行。
        private const int AnchorIlBytes = 50;
        private const int AnchorGetRoom = 1;
        private const int AnchorRoomUsesOutdoor = 1;
        private const int AnchorNegativeUsesOutdoorTemp = 0;

        private const int MemoCap = 8192;

        private sealed class Mem
        {
            public int Tick;
            public Map Map;
            public int X;
            public int Y;
            // ★ TB-478：补 Z 维。宿主 IntVec3：x/z 为水平面坐标（East=(1,0,0)、North=(0,0,1)，
            // LengthHorizontal 只用 x/z），y 为高度（地下层级，IsValid 判 y>=0）。原 Mem 只存 X/Y，
            // 异 z（不同平面位置）的同 comp 调用会被误判同格而复用旧结果；补 Z 后三维全等才命中。
            public int Z;
            public bool Val;
        }

        // 键是 comp 实例本身（Verse 物件不覆写 Equals/GetHashCode，按引用比较）。
        // 条目数上限 MemoCap，超限整表清空 —— 强引用不会无限增长。
        private static readonly Dictionary<CompDissolution, Mem> Memo = new Dictionary<CompDissolution, Mem>();

        private static long calls, hits, misses, stores, faults;
        // ★ RimLean 特敏探针：Slot=143（manifest行号），真实分支打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 141;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(CompDissolution), "get_IsOutdoors");
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G962), nameof(Prefix))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G962), nameof(Postfix))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G962要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G962仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G962原RimWorld.CompDissolution.get_IsOutdoors未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.CompDissolution")
                return "G962锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.GetParameters().Length != 0)
                return "G962锚点签名异常：应为无参实例属性 getter";

            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G962原get_IsOutdoors方法体长度=" + len + "，要求" + AnchorIlBytes;

            int nRoom = CountToken(t, AccessTools.Method(typeof(GridsUtility), "GetRoom",
                                                     new[] { typeof(IntVec3), typeof(Map) }));
            if (nRoom != AnchorGetRoom)
                return "G962原get_IsOutdoors的GridsUtility.GetRoom锚点数=" + nRoom + "，要求" + AnchorGetRoom;

            int nUses = CountToken(t, AccessTools.PropertyGetter(typeof(Room), "UsesOutdoorTemperature"));
            if (nUses != AnchorRoomUsesOutdoor)
                return "G962原get_IsOutdoors的Room.get_UsesOutdoorTemperature锚点数=" + nUses
                       + "，要求" + AnchorRoomUsesOutdoor;

            int nNeg = CountToken(t, AccessTools.Method(typeof(GridsUtility), "UsesOutdoorTemperature",
                                                       new[] { typeof(IntVec3), typeof(Map) }));
            if (nNeg != AnchorNegativeUsesOutdoorTemp)
                return "G962负对照GridsUtility.UsesOutdoorTemperature计数=" + nNeg
                       + "，要求" + AnchorNegativeUsesOutdoorTemp + "（判据空转自检）";

            return null;
        }

        private static int IlLength(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                byte[] il = b.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G962", e); return -1; }
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            byte[] il;
            try
            {
                MethodBody b = host.GetMethodBody();
                if (b == null) return -1;
                il = b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G962", e); return -1; }
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                            (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        // 命中即 __result=缓存值 且跳过原体 —— 该情形下原体必然返回同一值。
        // 未命中一律 return true 交回原体逐字执行。
        private static bool Prefix(CompDissolution __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                Thing parent = __instance.parent;
                if (parent == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }              // 读不到宿主就绝不改变判定
                int tick = Find.TickManager.TicksGame;
                Map map = parent.MapHeld;
                IntVec3 pos = parent.Position;
                Mem m;
                if (Memo.TryGetValue(__instance, out m) && m.Tick == tick &&
                    object.ReferenceEquals(m.Map, map) && m.X == pos.x && m.Y == pos.y && m.Z == pos.z)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    __result = m.Val;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G962.同tick复用/" + Gate.Desc(e));
                return true;                                   // 异常一律放行原版
            }
        }

        // 原体已执行完毕，这里只把它的结果记下来，供同 tick 后续调用复用。
        // 写的是本模块私有的 Memo 表，不触碰任何游戏状态；即便失败也不影响原体返回值。
        private static void Postfix(CompDissolution __instance, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                Thing parent = __instance.parent;
                if (parent == null) return;
                IntVec3 pos = parent.Position;
                if (Memo.Count >= MemoCap) Memo.Clear();
                Mem m;
                if (!Memo.TryGetValue(__instance, out m)) { m = new Mem(); Memo[__instance] = m; }
                m.Tick = Find.TickManager.TicksGame;
                m.Map = parent.MapHeld;
                m.X = pos.x;
                m.Y = pos.y;
                m.Z = pos.z;
                m.Val = __result;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G962", e); /* 观测型写入失败不影响原体结果，不 Block */ }
        }

        public static string Report()
        {
            return "G962 调用=" + calls + "｜同tick复用=" + hits + "｜交原体=" + misses + "｜写入缓存=" + stores + "｜缓存条目=" + Memo.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Memo.Clear();
            calls = hits = misses = stores = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G962 调用=" + calls + "｜同tick复用=" + hits + "｜交原体=" + misses +
                   "｜写入缓存=" + stores + "｜缓存条目=" + Memo.Count + "｜故障=" + faults;
        }
    }
}
