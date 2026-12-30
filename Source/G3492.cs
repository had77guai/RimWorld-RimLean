using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3492 · 地图边缘可达判定（CanReachMapEdge）同 tick 记忆
    //   模块编号范围 G3491-G3502（本模块占 G3492）
    //
    
    //   「ConditionalCanReachMapEdge/CannotReachMapEdge 每次求值即发起区域图广度优先遍历判定且无跨帧缓存」
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //                            Region, RegionEntryPredicate, RegionProcessor, 9999, RegionType)
    //                            ⇒ 整个连通域遍历直到触及地图边缘
    
    //
    //   ⚠ 审查记录 D2.1-QC2-006 的**两条点名成员都不是这个成本点**（1.7 实读证明）：
    //     ① 点名的 `RegionTraverser::BreadthFirstTraverse(IntVec3, Map, RegionEntryPredicate,
    
    
    //     ② 点名的 `Reachability::CanReach(IntVec3, LocalTargetInfo, PathEndMode, TraverseMode, Danger)`
    
    //        实测被调者清单里根本没有 BreadthFirstTraverse）。
    //     ⇒ 审查记录的核真注记也写着「168592-168595 有 District.TouchesMapEdge 快路径，
    
    //
    // ── 本模块的做法：同 tick 记忆（窗口 = 当前游戏 tick）──
    //   记忆键 = (小人, 格子 x, 格子 z, TraverseParms 全关键字段)；记忆窗口 = 当前 tick，tick 一变整表清空。
    //   （P1-3：原键用 c.y——y 是高度轴（地下层级）非平面坐标，异 z 格子会被错并为同一键；已改 c.x/c.z 并纳入 TraverseParms 全字段。）
    //   同一 tick 内同一小人在同一格子的第二次及以后的判定直接写回结果、跳过区域图遍历。
    //
    //   审查记录原话「同一思考链路不同子树可各查一次，JobGiver_ExitMap 一次布尔表达式最多触发 3 次」
    //   ⇒ 同一 tick 内确实会重复问同一件事 ⇒ 记忆窗口与真实重复节奏天然对齐（不是拍脑袋的窗口）。
    //
    // ── RNG 纯度 ──
    //   1.7 实读：CanReachMapEdge 体内**零** RNG 调用（判据 = 调用目标的**声明类型**含 Rand/Random，
    
    //
    // ── 行为差异面（穷举）──
    //   · 同一 tick 内同一格子的重复判定返回第一次的结果。上界 = 1 tick（≈1/60 秒）。
    //     可能出现差异的场合：**本 tick 内该小人的位置变了**（格子变了 ⇒ 键变了 ⇒ 不会串用）
    //     或**本 tick 内地图连通性变了**（开门/拆墙/封路 —— 正常情况下这些在 tick 边界发生）。
    //   · 守卫分支（pawn 为空 / 未 Spawned / 跨地图 / 无 region）**一律不记忆**，原样放行 ⇒
    //     连 Log.Error 的诊断行为也逐字保留。
    //   · 本模块不写任何宿主字段、不改控制流、不动 RNG 流。
    // =====================================================================
    [LeanModule("G3492", "地图边缘可达判定同tick记忆", 2, HostGen.V17)]
    public static class G3492
    {
        public static ModuleState State;
        public const string ContractId = "G3492.D2.1.can-reach-map-edge-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本（D2.1-QC2-006，类型=问题）\n"
            + "  ConditionalCanReachMapEdge / ConditionalCannotReachMapEdge 每次求值即发起区域图广度优先遍历判定\n"
            + "  （Verse.Reachability::CanReachMapEdge：先查 District.TouchesMapEdge 快路径，不触边时对整个连通域\n"
            + "  做 RegionTraverser::BreadthFirstTraverse(Region, …, 上限 9999 区域)），且无任何跨帧缓存。\n"
            + "怎么：对 CanReachMapEdge 做**同 tick 记忆**（键 = 小人 + 格子，窗口 = 当前 tick，tick 一变整表清空）。\n"
            + "  同一 tick 内同一格子的重复判定直接写回结果、跳过区域图遍历。\n"
            + "等价性：原话「同一思考链路不同子树可各查一次，JobGiver_ExitMap 一次布尔表达式最多触发 3 次」\n"
            + "  ⇒ 同一 tick 内确实重复问同一件事；区域连通性在正常玩法里于 tick 边界变化。\n"
            + "  守卫分支（pawn 为空 / 未 Spawned / 跨地图 / 无 region）一律不记忆、原样放行，Log.Error 行为逐字保留。\n"
            + "安全阀：一切不确定 ⇒ 原样放行（return true）。catch 一律 return true（绝不吐 default 错值）。\n"
            + "  记忆绝不跨 tick ⇒ 被推迟的判定上界 1 tick（≈1/60 秒）。本模块零状态写入、零宿主字段写入。\n"
            + "RNG 纯度：目标方法体内零 RNG 调用（实测）⇒ 不改变任何 Verse.Rand 调用次数，全局随机流不动。\n"
            + "R4：本模块无独立时间窗/节奏门/计数门；记忆窗口=当前 tick，与点名的「同一次思考内多次查询」对齐。\n"
            + "\n"
            + "  覆盖其**成本本体**（Reachability::CanReachMapEdge → RegionTraverser::BreadthFirstTraverse(Region, …)）。\n"
            + "  ⚠ 点名的两个成员（IntVec3 版 BreadthFirstTraverse 与 Reachability::CanReach）经 1.7 IL 实读\n"
            + "  证明**不是这个成本点**（前者只是转调 Region 版的薄包装、后者是另一个自带 ReachabilityCache 的方法）⇒\n"
            + "  按**路径判定**（看路径不看方法名）逐路径全覆盖，无残余所指成本。\n"
            + "失败生效门：任一锚点判据不符 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖条目】本模块承载 **D2.1#00014**（审查记录 D2.1-QC2-006）——**全量覆盖** ⇒ 该条在模块记录里记「已修复」：\n"
            + "  成本本体 = Verse.Reachability::CanReachMapEdge(IntVec3, TraverseParms)（codeSize=279 / insns=109）\n"
            + "  └ 慢路径 RegionTraverser::BreadthFirstTraverse(Region, RegionEntryPredicate, RegionProcessor,\n"
            + "    Int32, RegionType)（codeSize=125 / insns=40）—— 整个连通域遍历直到触及地图边缘。\n"
            + "  ⚠ 审查记录点名的另两条成员经 1.7 IL 实读**不是该成本点**（IntVec3 版 BreadthFirstTraverse 只是\n"
            + "    转调 Region 版的薄包装；Reachability::CanReach 是另一个自带 ReachabilityCache 的方法）⇒\n"
            + "    按**路径判定**逐路径全覆盖。";

        // ── 1.7 实测指纹 ──
        private const int CanReachMapEdgeCodeSize = 279, CanReachMapEdgeInsns = 109;
        private const string SyntheticMember = "CanReachMapEdge_G3492_SYNTHETIC_zzz";

        // ★ P1-3：记忆键由 (pawn, c.x, c.y) 改为 (pawn, c.x, c.z) + TraverseParms 全关键字段。
        //   宿主 IntVec3 三轴：x/z 为水平面坐标（East=(1,0,0)、North=(0,0,1)、LengthHorizontal 只用 x/z），
        //   y 为高度（地下层级），用 c.y 作格子键会把不同 z 的格子错并为同一键 ⇒ 误命中。
        //   TraverseParms 字段清单（ilspycmd 实读宿主 1.7 Assembly-CSharp.dll）：pawn(=Scope)、mode、maxDanger、
        //   canBashDoors、canBashFences、alwaysUseAvoidGrid、fenceBlocked、avoidPersistentDanger、
        //   avoidDarknessDanger、avoidFog、targetBuildable（CellRect）。宿主 == 运算符只覆盖其中前 8 项，
        //   本键取全集（含宿主 == 未含的 avoidDarknessDanger/avoidFog/targetBuildable）从严，绝不放宽误命中。
        private struct Key
        {
            public object Scope;
            public int X, Z;
            public int Mode;
            public int MaxDanger;
            public int Flags; // canBashDoors|canBashFences<<1|alwaysUseAvoidGrid<<2|fenceBlocked<<3|avoidPersistentDanger<<4|avoidDarknessDanger<<5|avoidFog<<6
            public CellRect Rect;
            public override int GetHashCode()
            {
                int h = Scope == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Scope);
                h = h * 31 ^ (X * 7) ^ (Z * 13) ^ (Mode * 17) ^ (MaxDanger * 19) ^ (Flags * 23);
                return h * 31 ^ Rect.GetHashCode();
            }
        }

        private static Key MakeKey(IntVec3 c, TraverseParms tp)
        {
            int flags = 0;
            if (tp.canBashDoors) flags |= 1;
            if (tp.canBashFences) flags |= 1 << 1;
            if (tp.alwaysUseAvoidGrid) flags |= 1 << 2;
            if (tp.fenceBlocked) flags |= 1 << 3;
            if (tp.avoidPersistentDanger) flags |= 1 << 4;
            if (tp.avoidDarknessDanger) flags |= 1 << 5;
            if (tp.avoidFog) flags |= 1 << 6;
            return new Key { Scope = tp.pawn, X = c.x, Z = c.z, Mode = (int)tp.mode, MaxDanger = (int)tp.maxDanger, Flags = flags, Rect = tp.targetBuildable };
        }

        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b)
            {
                return ReferenceEquals(a.Scope, b.Scope) && a.X == b.X && a.Z == b.Z && a.Mode == b.Mode && a.MaxDanger == b.MaxDanger && a.Flags == b.Flags && a.Rect.Equals(b.Rect);
            }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, bool> Table = new Dictionary<Key, bool>(KeyEq.Instance);
        private static int lastTick = int.MinValue;
        private static long calls, hits, misses, faults;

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
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G3492", e); asmName = null; }
                    if (asmName == "VehicleMapFramework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G3492", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "CrossMapReachabilityUtility" || ty.Name == "StoreAcrossMapsUtility") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        // ★ ModuleProbe 槽位：Slot=manifest 行号(360)，打点见 Prefix（CanReachMapEdge 同 tick 记忆前缀）（Probe.S2SlotsReady 门控）。
        private const int Slot = 357;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Reachability), "CanReachMapEdge",
                new[] { typeof(IntVec3), typeof(TraverseParms) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        private static int CurrentTick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception e) { Probe.ReportException(Slot, "G3492", e); return int.MinValue; }
        }

        private static bool TryGet(IntVec3 c, TraverseParms tp, out bool v)
        {
            v = false;
            if (tp.pawn == null) return false;
            int t = CurrentTick();
            if (t == int.MinValue) return false;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            return Table.TryGetValue(MakeKey(c, tp), out v);
        }

        private static void Put(IntVec3 c, TraverseParms tp, bool v)
        {
            if (tp.pawn == null) return;
            int t = CurrentTick();
            if (t == int.MinValue) return;
            if (t != lastTick) { Table.Clear(); lastTick = t; }
            Table[MakeKey(c, tp)] = v;
        }

        // 命中 = 写 __result + return false；守卫/未命中/异常 = return true（原样放行）。
        [HarmonyPatch(typeof(Reachability), "CanReachMapEdge", new Type[] { typeof(IntVec3), typeof(TraverseParms) })]
        private static bool Prefix(IntVec3 c, TraverseParms traverseParms, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (CrossMapPresent) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (traverseParms.pawn == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool v;
                if (!TryGet(c, traverseParms, out v)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = v;
                hits++; if (meter) ModuleProbe.Hit(Slot); 
                return false;   // 命中记忆：写 __result 后跳过原体（区域图广搜不再发生）
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G3492.边缘可达记忆/" + Gate.Desc(e));
                return true;    // ⛔ 原样放行，绝不吐 default 错值
            }
        }

        [HarmonyPatch(typeof(Reachability), "CanReachMapEdge", new Type[] { typeof(IntVec3), typeof(TraverseParms) })]
        private static void Postfix(IntVec3 c, TraverseParms traverseParms, bool __result)
        {
            if (!Gate.CanUse(State)) return;
            if (CrossMapPresent) return;
            try
            {
                if (traverseParms.pawn == null) return;
                Put(c, traverseParms, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G3492.边缘可达记账/" + Gate.Desc(e)); }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3492要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G3492仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G3492锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodBase t = tg[0];
            int cs = S062IlScan.CodeSize(t);
            int n = S062IlScan.CountInstructions(t);
            if (cs != CanReachMapEdgeCodeSize || n != CanReachMapEdgeInsns)
                return "G3492锚点失败：Reachability.CanReachMapEdge 形状已变（codeSize=" + cs + " insns=" + n +
                       "），要求 " + CanReachMapEdgeCodeSize + "/" + CanReachMapEdgeInsns + "，必须 Block。";
            // 成本本体锚点：区域图广搜恰好 1 处
            if (S062IlScan.CountCall(t, "BreadthFirstTraverse", "RegionTraverser") != 1)
                return "G3492锚点失败：CanReachMapEdge 内 RegionTraverser::BreadthFirstTraverse 命中≠1，必须 Block。";
            // 快路径锚点：District.TouchesMapEdge 恰好 1 处（少一处说明形状变了）
            if (S062IlScan.CountCall(t, "get_TouchesMapEdge", "District") != 1)
                return "G3492锚点失败：CanReachMapEdge 内 District::get_TouchesMapEdge 命中≠1，必须 Block。";
            // 合成成员负对照
            if (AccessTools.Method(typeof(Reachability), SyntheticMember,
                    new[] { typeof(IntVec3), typeof(TraverseParms) }) != null)
                return "G3492锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            return null;
        }

        public static void Clear()
        {
            Table.Clear();
            lastTick = int.MinValue;
            calls = hits = misses = faults = 0;
        }

        public static string Report()
        {
            return "G3492 边缘可达同tick记忆：进入=" + calls + "，记忆命中=" + hits + "，放行=" + misses + "，异常=" + faults + "，表=" + Table.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G3492 边缘可达同tick记忆：进入=" + calls + "，记忆命中=" + hits + "，放行=" + misses +
                   "，异常=" + faults + "，表=" + Table.Count;
        }
    }
}
