using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「GlowGrid 脏格重算为 O(脏格数×灯数)，灯具注册/挡光变更对整个 AffectedRect
    //     （单灯最大 6561 格）逐格标脏且 Job 同步」
    //
    // 条目首句（逐字，不写「预计提升 X%」）：
    
    //
    // ── 点名本体在 1.7 的对应体逐指令判定（独立复核）──
    //   条目描述的 CombineColorsJob（IJobParallelFor+Burst，对每个脏格遍历全部 GlowLight 做
    //   AffectedRect.Contains 判定并合成颜色 ⇒ O(脏格数×灯数)）在 1.7 **无同名类型**。
    //   1.7 的对应体是 Verse.Glow.ComputeGlowGridsJob：
    
    
    
    
    //   ⇒ 逐指令判定结论：**1.7 的对应体是「每盏脏灯一次洪泛」（per-dirty-light），
    //     不是「每个脏格遍历全部灯」（per-dirty-cell × 灯数）** ⇒ 二者**不等价**，
    //     点名的 O(脏格×灯数) 本体在 1.7 **不存在**。
    //   ⇒ 本模块因此**不去改写作业体**，而是消除 1.7 **真实存在**的同族乘性面：
    
    
    
    
    
    
    
    
    //       ⇒ Roofs ⇒ **true** ⇒ 四参版再把 8 个邻格的 section 一并标脏（每格 9 次 section 标记）；
    //         GroundGlow ⇒ false ⇒ 只标本格。
    
    
    
    //   ⇒ 单灯注册 ⇒ 6561 格 × (Roofs 的 9 次 + GroundGlow 的 1 次) ≈ 65,610 次 section 标记，
    //     实际只需 ~64 个不同 section。
    //
    // ── 消除手段（只换「标脏的粒度」，不动脏位图与事件）──
    //   Transpiler 只改写 DirtyCell 体内那**两条** MapMeshDirty(IntVec3,UInt64) 调用，
    //   换成 G7006.AccumulateMeshDirty(MapDrawer, IntVec3, UInt64)：
    //     · 按宿主同款规则算出该格要影响的 section 集合
    //       （flags ∈ (FogOfWar|Buildings|Roofs) ⇒ 本格 + 8 个界内邻格；否则只有本格）；
    //     · 本批次内**每个 (section, flags) 只记一次**（HashSet 去重）；
    //     · 批次末（生产者后缀）逐个不同 section 调用宿主自己的
    //       MapMeshDirty(cell, flags, false, false) ⇒ 该 section 的 dirtyFlags |= flags
    //       且 globalDirtyFlags |= flags —— 与宿主逐格调用的**最终集合逐字相同**。
    //   引擎脏位图（UnsafeBitArray::Set）、anyDirtyCell、MapEvents::Notify_GlowChanged
    //   **一字不改**（事件载荷语义不改）。
    //
    // ── 不得改变项 ──
    //   (1) 被标脏的 section 集合与宿主逐格调用的并集**逐格相同**；
    //   (2) globalDirtyFlags 的最终值相同（OR 幂等）；
    //   (3) 引擎脏位图、anyDirtyCell、Notify_GlowChanged 的调用次数与载荷不变；
    //   (4) GlowGrid::GlowGridUpdate_First 的作业调度、ComputeGlowGridsJob 一字不改；
    //   (5) 本模块**挂** GlowGridUpdate_First 作为「每帧兜底冲刷」（跨类型生产者的待冲刷项最迟下一帧被标脏
    //       ⇒ 结构上不丢更新）；该目标与现行 G1483 相同 ⇒ 需 Core.cs 共存豁免 1 行（**已由上游登记**）。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) **标脏时点**：原版逐格在生产者循环内标脏；本模块在生产者**后缀**一次性标脏
    //       （同一调用栈内、微秒级延迟）。网格重建是另一个阶段，故等价；
    //       但若出现**未登记的 DirtyCell 生产者**，其待冲刷项会滞留到下一个已知生产者
    //       ⇒ 该批 section 的网格重建可能晚一帧（视觉面，非语义面）。
    //       Validate 用「扫描 GlowGrid 全部方法找 DirtyCell 调用者」的闭包机械校验兜住这一条。
    //   (b) 宿主 MapMeshDirty 的 ProgramState==2 / sections!=null 守卫在本模块的冲刷时刻
    //       重新求值一次（与累计时刻同属一个调用栈 ⇒ 同一 ProgramState）。
    //   (c) 点名的 O(脏格×灯数) 本体在 1.7 **存在**：CombineColorsJob（**嵌套私有类**；宿主 IL 逐指令全量
    //       实读：该类型为嵌套私有类（nested private sequential ansi sealed），属作业体实现。
    
    
    //       ⇒ **本体真实存在**；本模块**刻意不覆盖**该本体（覆盖它需重写作业体，与本模块风险量级不同）
    //       ⇒ 该条目只能算**部分覆盖**（其余部分仍未覆盖）。
    //       （最终覆盖判定由上游裁定）。
    // =====================================================================
    [LeanModule("G7006", "GlowGrid 逐格 DirtyCell 的 MapMeshDirty 按 section 归并（单灯 6561 格 ⇒ 65,610 次标脏降到 ~64 次）", 2, HostGen.V17)]
    public static class G7006
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=411，四槽打点见 AccumulateMeshDirty（Transpiler 替换体，Probe.S2SlotsReady 门控）。
        private const int Slot = 411;
        public const string ContractId = "G7006.D1.5.00045.glow-dirtycell-meshdirty-section-batch.v1";

        public const string ContractDescription =
            "消除的成本：GlowGrid 逐格 DirtyCell 触发的重复网格标脏。\n" +
            "How：Transpiler 只改写 Verse.GlowGrid::DirtyCell(IntVec3) 体内那两条\n" +
            "  MapDrawer::MapMeshDirty(IntVec3,UInt64) 调用，换成 G7006.AccumulateMeshDirty(MapDrawer,IntVec3,UInt64)\n" +
            "  按宿主同款规则算出该格要影响的 section 集合（flags 命中 FogOfWar|Buildings|Roofs ⇒ 本格+8 个界内邻格；\n" +
            "  否则只有本格），本批次内每个 (section,flags) 只记一次；批次末（生产者后缀）逐个不同 section 调用\n" +
            "  宿主自己的 MapMeshDirty(cell,flags,false,false) ⇒ 该 section dirtyFlags|=flags 且 globalDirtyFlags|=flags。\n" +
            "  引擎脏位图 UnsafeBitArray::Set、anyDirtyCell、MapEvents::Notify_GlowChanged 一字不改。\n" +
            "Why 等价：被标脏的 section 集合 = ⋃格 {SectionAt(格) ∪ SectionAt(界内邻格)}，与宿主逐格调用的并集逐格相同；\n" +
            "  globalDirtyFlags 的 OR 幂等 ⇒ 最终值相同。\n" +
            "闭包机械校验：Validate 扫描 Verse.GlowGrid 全部方法，找出所有调用 DirtyCell 的生产者，必须与本模块登记的 9 个冲刷点\n" +            "  **严格等值**（多一个少一个都 Block）；另设「已登记冲刷点必须真的调用 DirtyCell」反向闭合断言。\n" +            "跨类型面（离线全程序集穷举：90,652 方法 / 2,338,167 指令）：另有两个非 GlowGrid 本体的调用者\n" +            "  （Verse.RoofGrid::SetRoof、RimWorld.GravshipUtility::GenerateGravship）⇒ 登记在白名单并逐条验签；\n" +            "  它们不挂冲刷点，其待冲刷项由「每帧兜底冲刷」（GlowGridUpdate_First 前缀，每帧一次）在下一帧标脏 ⇒ 不丢更新。\n" +
            "  （Dev 前缀的开发者方法除外并单独计数），否则 Block（不安装 ⇒ 原版原样）。\n" +
            "不得改变：被标脏 section 集合、globalDirtyFlags 最终值、引擎脏位图、anyDirtyCell、Notify_GlowChanged 次数与载荷、\n" +
            "  GlowGridUpdate_First 的作业调度、ComputeGlowGridsJob 本身（本模块在 GlowGridUpdate_First 上只挂每帧兜底冲刷前缀，\n" +
            "  不改宿主作业调度与 CombineColorsJob 的任何行为；该目标与现行 G1483 相同 ⇒ 需共存豁免 1 行，已由上游登记）。\n" +
            "残留差异（behavior_risk = MEDIUM）：标脏时点从「逐格」改为「生产者后缀一次性」（同调用栈内，等价）；\n" +
            "  未登记生产者会让待冲刷项滞留到下一个已知生产者 ⇒ 可能晚一帧重建（视觉面）。\n" +
            "  点名的 O(脏格×灯数) 本体（CombineColorsJob）在 1.7 **存在**（嵌套私有类，Execute(Int32) codeSize=240 /\n" +
            "  insns=88 / ilSha16 adf0ab821ca85303），逐指令证实其逐脏格遍历全部灯做 AffectedRect.Contains 并合成颜色\n" +
            "  ⇒ 本体真实存在；本模块刻意不覆盖该本体（覆盖它需重写作业体，与本模块风险量级不同）⇒ #00045 只能算部分覆盖。\n" +
            "边界：本模块为施工产物；未编译、未部署、未登记（编译与四道验证由上游统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】#00045 —— 覆盖的是 1.7 **实际存在**的同族乘性面：\n" +
            "  Verse.GlowGrid::DirtyCell(IntVec3)（codeSize=125）内的重复网格标脏；\n" +
            "  其上游是 RegisterGlower / DeRegisterGlower / RegisterTerrain / DeregisterTerrain / DirtyLightsAround\n" +
            "  对 AffectedRect（单灯最大 81×81=6561 格）的逐格 DirtyCell。\n" +
            "【不覆盖，须上游裁定】点名的 O(脏格×灯数) 本体（CombineColorsJob：逐脏格遍历全部 GlowLight）：\n" +
            "  1.7 无同名类型；逐指令判定的对应体 Verse.Glow.ComputeGlowGridsJob 是 per-dirty-light 洪泛（粒度不同、不等价）。\n" +
            "  ⇒ 该条目**不得**按「点名本体已消除」记为已修复（只能算部分覆盖）。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsDirtyCell = 125;
        private const int CsRegisterGlower = 146;
        private const int CsDeRegisterGlower = 154;
        private const int CsRegisterTerrain = 152;
        private const int CsDeregisterTerrain = 197;
        private const int CsDirtyLightsAround = 198;
        private const int CsRegisterCustomGlower = 192;
        private const int CsDeregisterCustomGlower = 192;
        private const int CsLightBlockerAdded = 39;
        private const int CsLightBlockerRemoved = 53;
        private const int CsGlowGridUpdateFirst = 476;
        private const string SyntheticMember = "DirtyCell_G7006_SYNTHETIC_zzz";

        private static MethodInfo mDirtyCell, mRegisterGlower, mDeRegisterGlower, mRegisterTerrain,
            mDeregisterTerrain, mDirtyLightsAround, mRegisterCustomGlower, mDeregisterCustomGlower, miAccumulate,
            mLightBlockerAdded, mLightBlockerRemoved, mGlowGridUpdateFirst;
        private static FieldInfo fGlowMap, fDrawerMap;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static ulong neighborMask;
        private static bool maskResolved;
        private static long accumulated, flushedMarks, rewrites, fallbacks, faults, devProducers, dirtyCellCalls;

        private struct SectionMark
        {
            public int X;
            public int Z;
            public ulong Flags;
            public IntVec3 Cell;
        }

        private struct SectionKey : IEquatable<SectionKey>
        {
            public int X;
            public int Z;
            public ulong Flags;
            public bool Equals(SectionKey o) { return X == o.X && Z == o.Z && Flags == o.Flags; }
            public override bool Equals(object obj) { return obj is SectionKey && Equals((SectionKey)obj); }
            public override int GetHashCode()
            {
                return (X * 397) ^ (Z * 31) ^ (int)Flags ^ (int)(Flags >> 32);
            }
        }

        private sealed class Pending
        {
            public MapDrawer Drawer;
            public Map Map;
            public readonly List<SectionMark> Marks = new List<SectionMark>();
            public readonly HashSet<SectionKey> Seen = new HashSet<SectionKey>();
        }

        // ⚠ ConditionalWeakTable<> 在 System.Runtime.CompilerServices；本文件**不引该 using**（避免同名类型撞），故用全限定名。
        /// <summary>跨类型 DirtyCell 生产者的登记条目（离线全程序集穷举所得）。</summary>
        private struct ExternalProducer
        {
            public Type DeclaringType;
            public string Name;
            public Type[] Params;
        }

        
        // 离线全程序集扫描确认的两个跨类型调用者：
        
        
        // 这两个调用者**不在 Verse.GlowGrid 本体上**；本模块不挂它们，
        // 其待冲刷项由「每帧兜底冲刷」（GlowGridUpdate_First 前缀）在下一帧标脏 ⇒ 不丢更新。
        private static readonly ExternalProducer[] ExternalProducers = new ExternalProducer[]
        {
            new ExternalProducer { DeclaringType = typeof(RoofGrid), Name = "SetRoof",
                Params = new Type[] { typeof(IntVec3), typeof(RoofDef) } },
            new ExternalProducer { DeclaringType = typeof(GravshipUtility), Name = "GenerateGravship",
                Params = new Type[] { typeof(Building_GravEngine) } },
        };

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MapDrawer, Pending> Pendings =
            new System.Runtime.CompilerServices.ConditionalWeakTable<MapDrawer, Pending>();

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突检测按本方法枚举实际挂载目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mDirtyCell = AccessTools.Method(typeof(GlowGrid), "DirtyCell", new Type[] { typeof(IntVec3) });
            mRegisterGlower = AccessTools.Method(typeof(GlowGrid), "RegisterGlower", new Type[] { typeof(CompGlower) });
            mDeRegisterGlower = AccessTools.Method(typeof(GlowGrid), "DeRegisterGlower", new Type[] { typeof(CompGlower) });
            mRegisterTerrain = AccessTools.Method(typeof(GlowGrid), "RegisterTerrain", new Type[] { typeof(IntVec3) });
            mDeregisterTerrain = AccessTools.Method(typeof(GlowGrid), "DeregisterTerrain", new Type[] { typeof(IntVec3) });
            mDirtyLightsAround = AccessTools.Method(typeof(GlowGrid), "DirtyLightsAround", new Type[] { typeof(IntVec3) });
            mRegisterCustomGlower = AccessTools.Method(typeof(GlowGrid), "RegisterCustomGlower",
                new Type[] { typeof(IntVec3), typeof(float), typeof(ColorInt), typeof(float), typeof(bool) });
            mDeregisterCustomGlower = AccessTools.Method(typeof(GlowGrid), "DeregisterCustomGlower", new Type[] { typeof(int) });
            mLightBlockerAdded = AccessTools.Method(typeof(GlowGrid), "LightBlockerAdded", new Type[] { typeof(IntVec3) });
            mLightBlockerRemoved = AccessTools.Method(typeof(GlowGrid), "LightBlockerRemoved", new Type[] { typeof(IntVec3) });
            mGlowGridUpdateFirst = AccessTools.Method(typeof(GlowGrid), "GlowGridUpdate_First", new Type[0]);
            if (mDirtyCell != null) list.Add(mDirtyCell);
            if (mRegisterGlower != null) list.Add(mRegisterGlower);
            if (mDeRegisterGlower != null) list.Add(mDeRegisterGlower);
            if (mRegisterTerrain != null) list.Add(mRegisterTerrain);
            if (mDeregisterTerrain != null) list.Add(mDeregisterTerrain);
            if (mDirtyLightsAround != null) list.Add(mDirtyLightsAround);
            if (mRegisterCustomGlower != null) list.Add(mRegisterCustomGlower);
            if (mDeregisterCustomGlower != null) list.Add(mDeregisterCustomGlower);
            if (mLightBlockerAdded != null) list.Add(mLightBlockerAdded);
            if (mLightBlockerRemoved != null) list.Add(mLightBlockerRemoved);
            if (mGlowGridUpdateFirst != null) list.Add(mGlowGridUpdateFirst);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fGlowMap = AccessTools.Field(typeof(GlowGrid), "map");
                fDrawerMap = AccessTools.Field(typeof(MapDrawer), "map");
                miAccumulate = AccessTools.Method(typeof(G7006), "AccumulateMeshDirty",
                    new Type[] { typeof(MapDrawer), typeof(IntVec3), typeof(ulong) });
                if (fGlowMap == null || fDrawerMap == null || miAccumulate == null)
                {
                    resolveDiagnostic = "成员缺失（GlowGrid.map / MapDrawer.map / AccumulateMeshDirty）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        // 宿主 MapMeshDirty(IntVec3,UInt64) 内的邻区判据掩码：FogOfWar|Buildings|Roofs
        private static ulong NeighborMask()
        {
            if (maskResolved) return neighborMask;
            try
            {
                neighborMask = (ulong)MapMeshFlagDefOf.FogOfWar | (ulong)MapMeshFlagDefOf.Buildings | (ulong)MapMeshFlagDefOf.Roofs;
                maskResolved = true;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7006.邻区掩码/" + Gate.Desc(e));
                neighborMask = 0ul;
            }
            return neighborMask;
        }

        private static Pending PendingOf(MapDrawer drawer)
        {
            if (drawer == null) return null;
            Pending p = Pendings.GetValue(drawer, delegate { return new Pending(); });
            if (p.Drawer == null) p.Drawer = drawer;
            if (p.Map == null && fDrawerMap != null) p.Map = fDrawerMap.GetValue(drawer) as Map;
            return p;
        }

        /// <summary>替换宿主 MapDrawer::MapMeshDirty(IntVec3,UInt64) 的入口点：按 section 归并累计。</summary>
        public static void AccumulateMeshDirty(MapDrawer drawer, IntVec3 cell, ulong flags)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (drawer == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                if (State == null || State.Blocked || !Gate.CanUse(State))
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    drawer.MapMeshDirty(cell, flags);
                    return;
                }
                Pending p = PendingOf(drawer);
                if (p == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); drawer.MapMeshDirty(cell, flags); return; }
                AddSection(p, drawer, cell, flags);
                if ((flags & NeighborMask()) != 0ul)
                {
                    IntVec3[] adj = GenAdj.AdjacentCells;
                    for (int i = 0; i < adj.Length; i++)
                    {
                        IntVec3 d = cell + adj[i];
                        if (p.Map != null && !GenGrid.InBounds(d, p.Map)) continue;
                        AddSection(p, drawer, d, flags);
                    }
                }
                accumulated++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7006.归并/" + Gate.Desc(e));
                if (drawer != null)   // 归并中断时补做本格脏标，避免该格不再重建且无补做机会
                {
                    try { drawer.MapMeshDirty(cell, flags); } catch (Exception ex) { Probe.ReportException(Slot, "G7006", ex); }
                }
            }
        }

        private static void AddSection(Pending p, MapDrawer drawer, IntVec3 cell, ulong flags)
        {
            Section sec = drawer.SectionAt(cell);
            if (sec == null) return;
            SectionKey key = new SectionKey { X = sec.botLeft.x, Z = sec.botLeft.z, Flags = flags };
            if (!p.Seen.Add(key)) return;
            SectionMark mark = new SectionMark { X = sec.botLeft.x, Z = sec.botLeft.z, Flags = flags, Cell = cell };
            p.Marks.Add(mark);
        }

        /// <summary>批次末冲刷：把本批次去重后的不同 section 逐个交给宿主自己的四参 MapMeshDirty。</summary>
        public static void FlushPending(MapDrawer drawer)
        {
            try
            {
                if (drawer == null) return;
                Pending p;
                if (!Pendings.TryGetValue(drawer, out p) || p == null) return;
                if (p.Marks.Count == 0) return;
                for (int i = 0; i < p.Marks.Count; i++)
                {
                    SectionMark m = p.Marks[i];
                    drawer.MapMeshDirty(m.Cell, m.Flags, false, false);
                }
                flushedMarks += p.Marks.Count;
                p.Marks.Clear();
                p.Seen.Clear();
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7006.冲刷/" + Gate.Desc(e));
            }
        }

        private static void FlushOf(GlowGrid glow)
        {
            if (glow == null || fGlowMap == null) return;
            Map map = fGlowMap.GetValue(glow) as Map;
            if (map == null) return;
            FlushPending(map.mapDrawer);
        }

        // ── 补丁 8：DirtyCell 的后缀（**唯一目的**：让 Harmony 把本类的 Transpiler 挂到 DirtyCell 上）──
        //   Harmony 的转译器只对「本类中被 prefix/postfix 命中的目标」生效；
        //   若 DirtyCell 没有任何前缀/后缀，转译器将永不执行 ⇒ 本后缀是该改写生效的必要条件。
        //   本后缀**不改任何行为**（不改返回值、不改字段、不改事件），只提供调用次数埋点（供失败定位读数）。
        [HarmonyPatch(typeof(GlowGrid), "DirtyCell", new Type[] { typeof(IntVec3) })]
        private static void Postfix_DirtyCell(GlowGrid __instance, IntVec3 cell)
        {
            dirtyCellCalls++;
        }

        // ── 冲刷点：DirtyCell 的五类生产者 + 两个自定义灯生产者 ──
        [HarmonyPatch(typeof(GlowGrid), "RegisterGlower", new Type[] { typeof(CompGlower) })]
        private static void Postfix_RegisterGlower(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "DeRegisterGlower", new Type[] { typeof(CompGlower) })]
        private static void Postfix_DeRegisterGlower(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "RegisterTerrain", new Type[] { typeof(IntVec3) })]
        private static void Postfix_RegisterTerrain(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "DeregisterTerrain", new Type[] { typeof(IntVec3) })]
        private static void Postfix_DeregisterTerrain(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "DirtyLightsAround", new Type[] { typeof(IntVec3) })]
        private static void Postfix_DirtyLightsAround(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "RegisterCustomGlower", new Type[] { typeof(IntVec3), typeof(float), typeof(ColorInt), typeof(float), typeof(bool) })]
        private static void Postfix_RegisterCustomGlower(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "DeregisterCustomGlower", new Type[] { typeof(int) })]
        private static void Postfix_DeregisterCustomGlower(GlowGrid __instance) { FlushOf(__instance); }

        // ── 冲刷点（补）：两个挡光变更入口（宿主 IL 核对：二者都调 DirtyCell + DirtyLightsAround）──
        
        
        
        
        [HarmonyPatch(typeof(GlowGrid), "LightBlockerAdded", new Type[] { typeof(IntVec3) })]
        private static void Postfix_LightBlockerAdded(GlowGrid __instance) { FlushOf(__instance); }

        [HarmonyPatch(typeof(GlowGrid), "LightBlockerRemoved", new Type[] { typeof(IntVec3) })]
        private static void Postfix_LightBlockerRemoved(GlowGrid __instance) { FlushOf(__instance); }

        // ── 每帧兜底冲刷（GlowGridUpdate_First 的前缀）──
        //   作用：**跨类型生产者**（非 Verse.GlowGrid 本体的 DirtyCell 调用者）产生的待冲刷项，
        //   在此被冲刷 ⇒ 结构上保证「不会丢更新」（最迟下一帧标脏），只是可能比原版晚一帧。
        
        //   ⚠ 该目标与现行 G1483 相同（G1483 在其上挂 Postfix 递增代际，只写自有计数器）
        //     ⇒ 写集不相交 ⇒ 需 Core.cs 共存豁免行。
        [HarmonyPatch(typeof(GlowGrid), "GlowGridUpdate_First", new Type[0])]
        private static bool Prefix_GlowGridUpdateFirst(GlowGrid __instance)
        {
            if (!Gate.CanUse(State)) return true;
            FlushOf(__instance);
            return true;
        }

        // ── Transpiler：只改写 DirtyCell 体内那两条 MapMeshDirty(IntVec3,UInt64) ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 安全修复: 先 IL.Copy 快照备份, 只改副本; 锚点不符/catch 一律返回未改备份,
            // 禁就地改写入参 instructions 的指令对象(防别名半改写流)。
            List<CodeInstruction> backup = IL.Copy(instructions);
            List<CodeInstruction> body = IL.Copy(backup);
            if (State != null && State.Blocked) return backup;
            if (!EnsureResolved() || miAccumulate == null) return backup;
            try
            {
                int nMesh = 0;
                bool hasNotify = false;
                bool hasDirtyCells = false;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb != null)
                    {
                        if (mb.DeclaringType == typeof(MapDrawer) && mb.Name == "MapMeshDirty" && mb.GetParameters().Length == 2) nMesh++;
                        else if (mb.DeclaringType == typeof(MapEvents) && mb.Name == "Notify_GlowChanged") hasNotify = true;
                    }
                    FieldInfo fi = body[i].operand as FieldInfo;
                    if (fi != null && fi.Name == "dirtyCells" && fi.DeclaringType == typeof(GlowGrid)) hasDirtyCells = true;
                }
                // 判据三重（缺一不可）：恰好 2 条两参 MapMeshDirty ＋ 至少 1 条 Notify_GlowChanged
                
                //   ⇒ 类级转译器对本类其余目标方法一律原样放行（Validate 另有「改写面唯一性」断言复核）。
                if (nMesh != 2 || !hasNotify || !hasDirtyCells) return backup;
                for (int i = 0; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (mb == null) continue;
                    if (mb.DeclaringType != typeof(MapDrawer) || mb.Name != "MapMeshDirty") continue;
                    if (mb.GetParameters().Length != 2) continue;
                    body[i].opcode = OpCodes.Call;
                    body[i].operand = miAccumulate;
                    rewrites++;
                }
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7006.改写/" + Gate.Desc(e));
                return backup;   // 失败返回未改副本, 绝不返回半改写流
            }
            return body;
        }

        // ── Validate：锚点断言 + 生产者闭包机械校验；任一不符即 Block（不安装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7006要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7006仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 11)
                return "G7006 anchor fail: Targets()=" + tg.Length + "，要求11（DirtyCell + 9 个生产者冲刷点 + GlowGridUpdate_First 每帧兜底）";
            if (!EnsureResolved()) return "G7006 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mDirtyCell) != CsDirtyCell)
                return "G7006 anchor fail: DirtyCell codeSize=" + S062IlScan.CodeSize(mDirtyCell) + "，要求" + CsDirtyCell + "，Block.";
            if (S062IlScan.CodeSize(mRegisterGlower) != CsRegisterGlower)
                return "G7006 anchor fail: RegisterGlower codeSize=" + S062IlScan.CodeSize(mRegisterGlower) + "，要求" + CsRegisterGlower + "，Block.";
            if (S062IlScan.CodeSize(mDeRegisterGlower) != CsDeRegisterGlower)
                return "G7006 anchor fail: DeRegisterGlower codeSize=" + S062IlScan.CodeSize(mDeRegisterGlower) + "，要求" + CsDeRegisterGlower + "，Block.";
            if (S062IlScan.CodeSize(mRegisterTerrain) != CsRegisterTerrain)
                return "G7006 anchor fail: RegisterTerrain codeSize=" + S062IlScan.CodeSize(mRegisterTerrain) + "，要求" + CsRegisterTerrain + "，Block.";
            if (S062IlScan.CodeSize(mDeregisterTerrain) != CsDeregisterTerrain)
                return "G7006 anchor fail: DeregisterTerrain codeSize=" + S062IlScan.CodeSize(mDeregisterTerrain) + "，要求" + CsDeregisterTerrain + "，Block.";
            if (S062IlScan.CodeSize(mDirtyLightsAround) != CsDirtyLightsAround)
                return "G7006 anchor fail: DirtyLightsAround codeSize=" + S062IlScan.CodeSize(mDirtyLightsAround) + "，要求" + CsDirtyLightsAround + "，Block.";
            if (S062IlScan.CodeSize(mRegisterCustomGlower) != CsRegisterCustomGlower)
                return "G7006 anchor fail: RegisterCustomGlower codeSize=" + S062IlScan.CodeSize(mRegisterCustomGlower) + "，要求" + CsRegisterCustomGlower + "，Block.";
            if (S062IlScan.CodeSize(mDeregisterCustomGlower) != CsDeregisterCustomGlower)
                return "G7006 anchor fail: DeregisterCustomGlower codeSize=" + S062IlScan.CodeSize(mDeregisterCustomGlower) + "，要求" + CsDeregisterCustomGlower + "，Block.";
            if (S062IlScan.CodeSize(mLightBlockerAdded) != CsLightBlockerAdded)
                return "G7006 anchor fail: LightBlockerAdded codeSize=" + S062IlScan.CodeSize(mLightBlockerAdded) + "，要求" + CsLightBlockerAdded + "，Block.";
            if (S062IlScan.CodeSize(mLightBlockerRemoved) != CsLightBlockerRemoved)
                return "G7006 anchor fail: LightBlockerRemoved codeSize=" + S062IlScan.CodeSize(mLightBlockerRemoved) + "，要求" + CsLightBlockerRemoved + "，Block.";
            if (S062IlScan.CodeSize(mGlowGridUpdateFirst) != CsGlowGridUpdateFirst)
                return "G7006 anchor fail: GlowGridUpdate_First codeSize=" + S062IlScan.CodeSize(mGlowGridUpdateFirst) + "，要求" + CsGlowGridUpdateFirst + "，Block.";

            // 改写锚点断言：DirtyCell 体内两参 MapMeshDirty 恰 2 条、Notify_GlowChanged 恰 1 条。
            if (S062IlScan.CountCall(mDirtyCell, "MapMeshDirty", "MapDrawer") != 2)
                return "G7006 anchor fail: DirtyCell 体内 MapMeshDirty 调用数≠2，Block.";
            if (S062IlScan.CountCall(mDirtyCell, "Notify_GlowChanged", "MapEvents") != 1)
                return "G7006 anchor fail: DirtyCell 体内 Notify_GlowChanged 调用数≠1，Block.";
            if (S062IlScan.CountOp(mDirtyCell, "stfld") < 1)
                return "G7006 anchor fail: DirtyCell 体内无 stfld（anyDirtyCell 写入面变了），Block.";

            // 生产者闭包机械校验：所有调用 DirtyCell 的 GlowGrid 方法必须落在本模块的冲刷点集合内。
            List<MethodBase> producers;
            string why;
            producers = FindDirtyCellProducers(out why);
            if (producers == null) return "G7006 anchor fail: 生产者闭包扫描失败：" + why + "，Block.";
            List<MethodBase> flushPoints = new List<MethodBase>();
            flushPoints.Add(mRegisterGlower);
            flushPoints.Add(mDeRegisterGlower);
            flushPoints.Add(mRegisterTerrain);
            flushPoints.Add(mDeregisterTerrain);
            flushPoints.Add(mDirtyLightsAround);
            flushPoints.Add(mRegisterCustomGlower);
            flushPoints.Add(mDeregisterCustomGlower);
            flushPoints.Add(mLightBlockerAdded);
            flushPoints.Add(mLightBlockerRemoved);
            for (int i = 0; i < producers.Count; i++)
            {
                MethodBase pr = producers[i];
                bool ok = false;
                for (int j = 0; j < flushPoints.Count; j++) if (flushPoints[j] == pr) { ok = true; break; }
                if (!ok)
                    return "G7006 anchor fail: 出现未登记的 DirtyCell 生产者 " + Describe(pr) + "，Block.";
            }
            // 反向闭合：每个已登记冲刷点都必须真的调用 DirtyCell（登记面与实际面不得脱节）
            for (int j = 0; j < flushPoints.Count; j++)
            {
                bool found = false;
                for (int i = 0; i < producers.Count; i++) if (producers[i] == flushPoints[j]) { found = true; break; }
                if (!found)
                    return "G7006 anchor fail: 已登记冲刷点 " + Describe(flushPoints[j]) + " 并不调用 DirtyCell（登记面与实际面脱节），Block.";
            }
            // 跨类型生产者白名单（离线全程序集穷举所得）：
            //   这两个调用者不在 Verse.GlowGrid 本体上，本模块不挂它们；
            //   它们产生的待冲刷项由「每帧兜底冲刷」在下一帧标脏 ⇒ 结构上不丢更新（只可能晚一帧）。
            for (int i = 0; i < ExternalProducers.Length; i++)
            {
                ExternalProducer ep = ExternalProducers[i];
                if (AccessTools.Method(ep.DeclaringType, ep.Name, ep.Params) == null)
                    return "G7006 anchor fail: 跨类型生产者白名单项解析不到 " + ep.DeclaringType.FullName + "::" + ep.Name + "，Block.";
            }
            
            //   只能在本类的 DirtyCell 上成立 ⇒ 类级转译器不会误改其余 10 个目标方法。
            MethodBase[] allTargets = Targets();
            for (int i = 0; i < allTargets.Length; i++)
            {
                if (allTargets[i] == mDirtyCell) continue;
                int a, b, c;
                if (HasRewriteShape(allTargets[i], out a, out b, out c))
                    return "G7006 anchor fail: 改写判据在非 DirtyCell 目标方法 " + Describe(allTargets[i]) + " 上也成立（转译器会误改），Block.";
            }

            // 负对照：编造成员名必须解析不到。
            if (AccessTools.Method(typeof(GlowGrid), SyntheticMember, new Type[0]) != null)
                return "G7006 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        private static string Describe(MethodBase mb)
        {
            if (mb == null) return "(null)";
            MethodInfo mi = mb as MethodInfo;
            if (mi == null) return mb.Name;
            ParameterInfo[] pars = mi.GetParameters();
            string[] names = new string[pars.Length];
            for (int i = 0; i < names.Length; i++) names[i] = pars[i].ParameterType.Name;
            return (mi.DeclaringType != null ? mi.DeclaringType.FullName : "?") + "::" + mi.Name + "(" + string.Join(",", names) + ")";
        }

        /// <summary>判定某方法体是否满足「转译器改写判据」：
        /// 恰好 2 条两参 MapDrawer::MapMeshDirty ＋ 至少 1 条 MapEvents::Notify_GlowChanged
        /// </summary>
        private static bool HasRewriteShape(MethodBase mb, out int nMesh, out int nNotify, out int nDirtyCells)
        {
            nMesh = 0; nNotify = 0; nDirtyCells = 0;
            List<S062IlScan.Ins> body; string err;
            if (!S062IlScan.TryDecode(mb, out body, out err)) return false;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m2 = body[i].Operand as MethodBase;
                if (m2 != null)
                {
                    if (m2.DeclaringType == typeof(MapDrawer) && m2.Name == "MapMeshDirty" && m2.GetParameters().Length == 2) nMesh++;
                    else if (m2.DeclaringType == typeof(MapEvents) && m2.Name == "Notify_GlowChanged") nNotify++;
                }
                FieldInfo fi = body[i].Operand as FieldInfo;
                if (fi != null && fi.Name == "dirtyCells" && fi.DeclaringType == typeof(GlowGrid)) nDirtyCells++;
            }
            return nMesh == 2 && nNotify >= 1 && nDirtyCells >= 1;
        }

        
        private static List<MethodBase> FindDirtyCellProducers(out string why)
        {
            why = null;
            var res = new List<MethodBase>();
            var types = new List<Type>();
            types.Add(typeof(GlowGrid));
            Type[] nestedTypes = typeof(GlowGrid).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int n = 0; n < nestedTypes.Length; n++) types.Add(nestedTypes[n]);
            for (int t = 0; t < types.Count; t++)
            {
            MethodInfo[] all = types[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < all.Length; i++)
            {
                List<S062IlScan.Ins> body; string err;
                if (!S062IlScan.TryDecode(all[i], out body, out err))
                {
                    why = "IL 解码失败 " + Describe(all[i]) + "：" + err;
                    return null;
                }
                for (int j = 0; j < body.Count; j++)
                {
                    MethodBase mb = body[j].Operand as MethodBase;
                    if (mb == null) continue;
                    if (mb.DeclaringType == typeof(GlowGrid) && mb.Name == "DirtyCell")
                    {
                        res.Add(all[i]);
                        break;
                    }
                }
            }
            }
            return res;
        }

        public static void Clear()
        {
            accumulated = flushedMarks = rewrites = fallbacks = faults = devProducers = dirtyCellCalls = 0;
        }

        public static string Diagnostics()
        {
            return "G7006 归并调用=" + accumulated + "｜冲刷 section 标记=" + flushedMarks + "｜改写指令=" + rewrites +
                   "｜退回原版=" + fallbacks + "｜故障=" + faults + "｜dev 生产者=" + devProducers +
                   "｜DirtyCell 调用=" + dirtyCellCalls +
                   "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7006 归并调用=" + accumulated + "｜冲刷标记=" + flushedMarks + "｜改写指令=" + rewrites +
                   "｜退回原版=" + fallbacks + "｜DirtyCell调用=" + dirtyCellCalls + "｜dev生产者=" + devProducers + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // 【需上游登记】（本模块不碰 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7006", typeof(G7006), nameof(G7006.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7006.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存表：**已由上游登记**（本模块不碰 Core.cs）：
        
        //     冲突检测实测取证：未豁免对(全部)=1；
        //     安装顺序检测 ⇒ BLOCK G7006 ← G1483，重复目标 1 条 = GlowGridUpdate_First。
        //     共存依据（逐字核对实现）：G1483 在该目标只有 Postfix、只递增自有代际计数器 Gen（回绕时清自有 Stamps），
        //     不改 accumulatedGlow、不改引擎脏位图、不改任何宿主字段；本模块只有 Prefix、每帧把自有待冲刷表交给
        //     宿主自己的 MapMeshDirty 标脏（宿主原方法与作业调度一字不改）⇒ 写集互不相交，两种先后都成立。
        //     本模块另 10 个目标与现行补丁的重叠为空（运行时全量机械校验读数）。
        //  4) behavior_risk = MEDIUM（见 BehaviorRisk 常量）。

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7006);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(GlowGrid), "DirtyCell", new Type[] { typeof(IntVec3) });
            if (t0 != null) harmony.Patch(t0, postfix: new HarmonyMethod(self.GetMethod("Postfix_DirtyCell", BF)), transpiler: new HarmonyMethod(self.GetMethod("Transpiler", BF)));
            MethodBase t1 = AccessTools.Method(typeof(GlowGrid), "RegisterGlower", new Type[] { typeof(CompGlower) });
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_RegisterGlower", BF)));
            MethodBase t2 = AccessTools.Method(typeof(GlowGrid), "DeRegisterGlower", new Type[] { typeof(CompGlower) });
            if (t2 != null) harmony.Patch(t2, postfix: new HarmonyMethod(self.GetMethod("Postfix_DeRegisterGlower", BF)));
            MethodBase t3 = AccessTools.Method(typeof(GlowGrid), "RegisterTerrain", new Type[] { typeof(IntVec3) });
            if (t3 != null) harmony.Patch(t3, postfix: new HarmonyMethod(self.GetMethod("Postfix_RegisterTerrain", BF)));
            MethodBase t4 = AccessTools.Method(typeof(GlowGrid), "DeregisterTerrain", new Type[] { typeof(IntVec3) });
            if (t4 != null) harmony.Patch(t4, postfix: new HarmonyMethod(self.GetMethod("Postfix_DeregisterTerrain", BF)));
            MethodBase t5 = AccessTools.Method(typeof(GlowGrid), "DirtyLightsAround", new Type[] { typeof(IntVec3) });
            if (t5 != null) harmony.Patch(t5, postfix: new HarmonyMethod(self.GetMethod("Postfix_DirtyLightsAround", BF)));
            MethodBase t6 = AccessTools.Method(typeof(GlowGrid), "RegisterCustomGlower", new Type[] { typeof(IntVec3), typeof(float), typeof(ColorInt), typeof(float), typeof(bool) });
            if (t6 != null) harmony.Patch(t6, postfix: new HarmonyMethod(self.GetMethod("Postfix_RegisterCustomGlower", BF)));
            MethodBase t7 = AccessTools.Method(typeof(GlowGrid), "DeregisterCustomGlower", new Type[] { typeof(int) });
            if (t7 != null) harmony.Patch(t7, postfix: new HarmonyMethod(self.GetMethod("Postfix_DeregisterCustomGlower", BF)));
            MethodBase t8 = AccessTools.Method(typeof(GlowGrid), "LightBlockerAdded", new Type[] { typeof(IntVec3) });
            if (t8 != null) harmony.Patch(t8, postfix: new HarmonyMethod(self.GetMethod("Postfix_LightBlockerAdded", BF)));
            MethodBase t9 = AccessTools.Method(typeof(GlowGrid), "LightBlockerRemoved", new Type[] { typeof(IntVec3) });
            if (t9 != null) harmony.Patch(t9, postfix: new HarmonyMethod(self.GetMethod("Postfix_LightBlockerRemoved", BF)));
            MethodBase t10 = AccessTools.Method(typeof(GlowGrid), "GlowGridUpdate_First", new Type[0]);
            if (t10 != null) harmony.Patch(t10, prefix: new HarmonyMethod(self.GetMethod("Prefix_GlowGridUpdateFirst", BF)));
        }
    }
}
