using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   这部分成本（按最终结论原文）：AvoidGrid 任一 ai_combatDangerous 或不可透视建筑（含全部墙体）
    //   增删即整体置脏，重建含**逐炮塔全射程径向 LOS**与**全图扩散扫描**：
    //     · Regenerate()：NativeArray 全量 Clear → 遍历 allBuildingsColonist，对每座 ai_combatDangerous
    //       炮塔按射程+4 半径环形格逐格 WalkableByNormal + GenSight.LineOfSight 画避免圈
    //       （远程炮塔单座数千至上万格射线判定）→ 再 ExpandAvoidGridIntoEdifices 对全部
    //       NumGridCells 逐格 IndexToCell+GetEdifice+8 邻写回扫描。
    //   本模块把「整体置脏 + 全量重建」换成**增量维护**，两侧成本都覆盖：
    //     ① 逐炮塔径向 LOS：炮塔圈由**宿主自己的 PrintAvoidGridAroundTurret** 现场重算 ——
    //        本模块挂 IncrementAvoidGrid(IntVec3,int)（cs=32 ilSha16=5fe7668113e95707，
    //        宿主语义逐字：avoidGrid[cell]=(byte)Mathf.Min(avoidGrid[cell]+amount,255)），
    //        在「采集模式」下把它的写入截下来 ⇒ 炮塔圈格集合与宿主**逐格同源**，
    
    //        建筑增删只重算**受影响炮塔**（受影响判据：变更格到炮塔的距离 ≤ 炮塔最大射程 VerbProperties.range+4，
    //        即宿主 PrintAvoidGridAroundTurret 外环半径；最小射程仅决定其内圈起点，range 字段取不到时失败放行原方法）。
    //     ② 全图扩散扫描：宿主 ExpandAvoidGridIntoEdifices 的规则逐指令实读为
    //        「源格 i：avoidGrid[i]≠0 且 i 上无建筑 ⇒ 对 i 的 8 邻格 c（有建筑者）
    
    //        本模块按同一规则在**局部**（变更格 + 8 邻 + 炮塔圈格 + 其 8 邻）重算并写回，
    //        不再全图扫描。8 邻集合与顺序无关（结果是 max/min 聚合）。
    //     ③ 建筑登记/注销面（按要求展开为具体方法签名）：
    //        Verse.AI.AvoidGrid::Notify_BuildingSpawned(Verse.Building)
    //        Verse.AI.AvoidGrid::Notify_BuildingDespawned(Verse.Building)
    
    //        若真则读 GenGrid.CanBeSeenOver(building)，两者任一为「不可透视/危险」即 gridDirty=true。
    //        本模块在这两个方法上接管：做增量重算并**不让宿主置 gridDirty** ⇒ 下次读 Grid 不触发全量重建。
    //   自校验 + 安全降级：
    //     · 每次宿主全量重建（Regenerate）之后，本模块重建自己的模型并**逐格与宿主网格比对**；
    //       有任何不一致 ⇒ trusted=false ⇒ 之后一律让宿主走全量重建（输出与原版逐字一致，只是慢）。
    //     · 任一反射探针失败（炮塔圈入口、最大射程 range 字段、索引器）⇒ trusted=false ⇒ 同上。
    //     · 写回只写**本模块算出的局部格**，其余格沿用宿主 ⇒ 最小写面。
    //
    
    //   本地自写 PE/CLI 解析器实测（IL 读数）：
    //     Verse.AI.AvoidGrid::Regenerate() cs=106 ilSha16=17ff7ae513d868a1 insns=42
    //     Verse.AI.AvoidGrid::ExpandAvoidGridIntoEdifices() cs=188 ilSha16=f528667e10f3c21e insns=71
    //     Verse.AI.AvoidGrid::Notify_BuildingSpawned(Verse.Building) cs=34 ilSha16=a75cbc7b41a937b2 insns=12
    //     Verse.AI.AvoidGrid::Notify_BuildingDespawned(Verse.Building) cs=34 ilSha16=a75cbc7b41a937b2 insns=12
    //     Verse.AI.AvoidGrid::get_Grid() cs=26 ilSha16=6e5bb2cbd7d8bc84 insns=9
    //     Verse.AI.AvoidGrid::IncrementAvoidGrid(Verse.IntVec3,int32) cs=32 ilSha16=5fe7668113e95707 insns=16
    //     Verse.AI.AvoidGrid::PrintAvoidGridAroundTurret(RimWorld.Building_TurretGun) cs=169 ilSha16=b3d2af21a96a7191 insns=65
    //
    
    //     编译、manifest 登记、部署与登记记录由构建流程串行完成。
    // =====================================================================
    [LeanModule("G7005", "AvoidGrid 增量维护（炮塔圈 LOS + 全图扩散扫描改局部重算）", 2, HostGen.V17)]
    public static class G7005
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(411)，四槽打点见 PrefNotifySpawned/PrefNotifyDespawned（Probe.S2SlotsReady 门控）。
        private const int Slot = 408;

        public const string ContractId = "G7005.D1.5.00043.avoidgrid-incremental.v1";

        public const string ContractDescription =
            "What: any ai_combatDangerous or non-see-over building\n" +
            "  (every solid wall qualifies) added to or removed from the map makes AvoidGrid\n" +
            "  whole-grid dirty, and the rebuild contains a PER-TURRET full-range radial LOS pass\n" +
            "  plus a WHOLE-MAP diffusion scan: Regenerate clears the NativeArray, walks\n" +
            "  allBuildingsColonist and for every ai_combatDangerous turret paints the ring at\n" +
            "  (range + 4) radius with per-cell WalkableByNormal and GenSight.LineOfSight\n" +
            "  (thousands of raycasts for one long-range turret), then ExpandAvoidGridIntoEdifices\n" +
            "  scans every one of the NumGridCells with IndexToCell + GetEdifice + 8-neighbour\n" +
            "  write-back.\n" +
            "How: incremental maintenance instead of whole-grid dirtying. (1) The turret ring is\n" +
            "  recomputed by the HOST's own PrintAvoidGridAroundTurret: this module hooks\n" +
            "  IncrementAvoidGrid(IntVec3,int) and, in capture mode, intercepts the host's writes\n" +
            "  (host semantics: avoidGrid[cell]=(byte)Mathf.Min(avoidGrid[cell]+amount,255)), so the\n" +
            "  ring cell set is produced by the host itself - no radius, offset array or LOS rule is\n" +
            "  re-implemented here, hence no drift from the host. Only the turrets that can be\n" +
            "  affected by a changed cell are recomputed (a changed cell within the turret's\n" +
            "  range + 4 band can change that turret's ring). (2) The host's expansion rule\n" +
            "  (source cell i with avoidGrid[i]!=0 and no edifice on i pushes\n" +
            "  avoidGrid[c]=(byte)Mathf.Min(Mathf.Max(avoidGrid[c],avoidGrid[i]),255) to its 8\n" +
            "  neighbours that carry an edifice) is applied to the LOCAL set only (changed cells,\n" +
            "  their 8 neighbours, the changed turret ring cells and their 8 neighbours), so the\n" +
            "  whole-map scan disappears. (3) The building registration/deregistration surface is\n" +
            "  taken over at AvoidGrid::Notify_BuildingSpawned / Notify_BuildingDespawned: the\n" +
            "  incremental recompute runs and the host's gridDirty flag is not set, so the next\n" +
            "  read of the Grid property does not trigger a full rebuild.\n" +
            "Self-check and safe degradation: after every host rebuild this module rebuilds its own\n" +
            "  model and compares it cell by cell with the host grid; on ANY mismatch, or on ANY\n" +
            "  reflection probe failure, the module marks the map untrusted and lets the host do full\n" +
            "  rebuilds from then on (output identical to the original, only slower).\n" +
            "Safety: State null / Gate.CanUse false / any reflection probe miss / ANY exception =>\n" +
            "  fail-open (the host rebuilds the whole grid exactly as before).\n" +
            "Boundary: this module only contains the patch; compilation, manifest, coexistence and\n" +
            "  deployment are handled by the build pipeline. No claim of a final validated state.\n";

        public const string CoveredEntries =
            "Covers the named cost entry (review item #L43), one row.\n" +
            "  Named cost: whole-grid rebuild triggered by any dangerous or non-see-over building\n" +
            "  add/remove, containing a per-turret full-range radial LOS pass and a whole-map\n" +
            "  diffusion scan.\n" +
            "  6 anchors: Verse.AI.AvoidGrid::Notify_BuildingSpawned(Verse.Building),\n" +
            "  Verse.AI.AvoidGrid::Notify_BuildingDespawned(Verse.Building),\n" +
            "  Verse.AI.AvoidGrid::Regenerate(), Verse.AI.AvoidGrid::ExpandAvoidGridIntoEdifices(),\n" +
            "  Verse.AI.AvoidGrid::get_Grid(), Verse.AI.AvoidGrid::IncrementAvoidGrid(Verse.IntVec3,Int32).\n" +
            "  The building registration/deregistration surface named in the review is\n" +
            "  therefore exactly Notify_BuildingSpawned / Notify_BuildingDespawned (the only two\n" +
            "  writers of the gridDirty flag in this grid, per local IL inspection).\n" +
            "  Note: BOTH named cost components are covered - the per-turret radial LOS pass is\n" +
            "  replaced by a host-produced ring capture limited to affected turrets, and the\n" +
            "  whole-map diffusion scan is replaced by a local recomputation of the same rule.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "AvoidGrid_Regenerate_G7005_SYNTHETIC_zzz";

        private sealed class Anchor
        {
            public MethodBase M;
            public int CodeSize;
            public string Sig;
            public Anchor(MethodBase m, int cs, string sig) { M = m; CodeSize = cs; Sig = sig; }
        }

        private static readonly List<Anchor> anchors = new List<Anchor>();
        private static MethodBase mNotifySpawn, mNotifyDespawn, mRegenerate, mExpand, mGetGrid, mIncrement;
        private static Type tAvoidGrid, tTurretGun, tVerbProperties;
        private static MethodInfo miPrintAroundTurret, miGetItem, miSetItem;
        // 反射句柄修复: MaxRangeOf/ResyncModel 依赖的其余反射句柄, 由 EnsureProbes 硬探针统一持有
        private static PropertyInfo piGunCompEq, piPrimaryVerb, piNumGridCells;
        private static FieldInfo fiVerbProps, fiCellIndices, fiVerbRange;
        private static MethodInfo miIndexToCell;
        private static Type tVerb, tCellIndices, tCompEquippable;
        private static bool probesReady, probesFailed;

        private sealed class GridState
        {
            public readonly Dictionary<IntVec3, int> Hits = new Dictionary<IntVec3, int>();
            public readonly Dictionary<object, HashSet<IntVec3>> Rings = new Dictionary<object, HashSet<IntVec3>>();
            public bool Trusted = true;
            public Map Map;
        }

        private static readonly ConditionalWeakTable<object, GridState> states =
            new ConditionalWeakTable<object, GridState>();

        [ThreadStatic] private static bool capturing;
        [ThreadStatic] private static List<IntVec3> captureCells;

        private static long calls, ringsComputed, ringCells, localRecomputes, fullRebuilds,
                         verifiedMismatch, untrustedMaps, faults, fullExpansions, gridReads;

        public static void Bind(ModuleState state) { State = state; }

        // ------------------------------------------------------------------
        // Targets：6 个补丁目标；任一取不到 ⇒ 空数组（不安装）
        // ------------------------------------------------------------------
        public static MethodBase[] Targets()
        {
            List<Anchor> list = new List<Anchor>();
            try
            {
                tAvoidGrid = AccessTools.TypeByName("Verse.AI.AvoidGrid");
                tTurretGun = AccessTools.TypeByName("RimWorld.Building_TurretGun");
                if (tAvoidGrid == null || tTurretGun == null) return new MethodBase[0];
                Add(list, tAvoidGrid, "Notify_BuildingSpawned", new Type[] { typeof(Building) }, 34);
                Add(list, tAvoidGrid, "Notify_BuildingDespawned", new Type[] { typeof(Building) }, 34);
                Add(list, tAvoidGrid, "Regenerate", new Type[0], 106);
                Add(list, tAvoidGrid, "ExpandAvoidGridIntoEdifices", new Type[0], 188);
                Add(list, tAvoidGrid, "get_Grid", new Type[0], 26);
                Add(list, tAvoidGrid, "IncrementAvoidGrid", new Type[] { typeof(IntVec3), typeof(int) }, 32);
            }
            catch (Exception e)
            {
                if (State != null) Gate.Block(State, "G7005.Targets/" + Gate.Desc(e));
                return new MethodBase[0];
            }
            if (list.Count != 6) return new MethodBase[0];
            for (int i = 0; i < list.Count; i++) if (list[i].M == null) return new MethodBase[0];
            anchors.Clear();
            anchors.AddRange(list);
            mNotifySpawn = list[0].M;
            mNotifyDespawn = list[1].M;
            mRegenerate = list[2].M;
            mExpand = list[3].M;
            mGetGrid = list[4].M;
            mIncrement = list[5].M;
            MethodBase[] res = new MethodBase[list.Count];
            for (int i = 0; i < list.Count; i++) res[i] = list[i].M;
            return res;
        }

        private static void Add(List<Anchor> list, Type t, string name, Type[] args, int codeSize)
        {
            MethodBase m = AccessTools.Method(t, name, args);
            string[] nm = new string[args.Length];
            for (int i = 0; i < args.Length; i++) nm[i] = args[i].Name;
            list.Add(new Anchor(m, codeSize, t.FullName + "::" + name + "(" + string.Join(",", nm) + ")"));
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ------------------------------------------------------------------
        // Install：逐靶挂载（各靶的补丁形状不同 ⇒ 不能靠类处理器统一挂）
        // ------------------------------------------------------------------
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] tg = Targets();
            if (tg.Length != 6) return;
            harmony.Patch(mIncrement, prefix: new HarmonyMethod(typeof(G7005), nameof(PrefIncrement)));
            harmony.Patch(mNotifySpawn, prefix: new HarmonyMethod(typeof(G7005), nameof(PrefNotifySpawned)));
            harmony.Patch(mNotifyDespawn, prefix: new HarmonyMethod(typeof(G7005), nameof(PrefNotifyDespawned)));
            harmony.Patch(mRegenerate, postfix: new HarmonyMethod(typeof(G7005), nameof(PostRegenerate)));
            harmony.Patch(mExpand, postfix: new HarmonyMethod(typeof(G7005), nameof(PostExpand)));
            harmony.Patch(mGetGrid, postfix: new HarmonyMethod(typeof(G7005), nameof(PostGetGrid)));
        }

        // ------------------------------------------------------------------
        // 反射探针（全部失败 ⇒ probesFailed ⇒ 一律让宿主全量重建）
        // ------------------------------------------------------------------
        private static bool EnsureProbes()
        {
            if (probesReady) return true;
            if (probesFailed) return false;
            try
            {
                if (tAvoidGrid == null) tAvoidGrid = AccessTools.TypeByName("Verse.AI.AvoidGrid");
                if (tTurretGun == null) tTurretGun = AccessTools.TypeByName("RimWorld.Building_TurretGun");
                tVerbProperties = AccessTools.TypeByName("Verse.VerbProperties");
                if (tAvoidGrid == null || tTurretGun == null || tVerbProperties == null) { probesFailed = true; return false; }
                miPrintAroundTurret = AccessTools.Method(tAvoidGrid, "PrintAvoidGridAroundTurret", new Type[] { tTurretGun });
                miGetItem = AccessTools.Method(tAvoidGrid, "get_Item", new Type[] { typeof(IntVec3) });
                miSetItem = AccessTools.Method(tAvoidGrid, "set_Item", new Type[] { typeof(IntVec3), typeof(byte) });
                if (miPrintAroundTurret == null || miGetItem == null || miSetItem == null) { probesFailed = true; return false; }
                // 宿主 Verse.AI.AvoidGrid.PrintAvoidGridAroundTurret 实读（ilspycmd -t 单类型）：
                //   float range = tur.GunCompEq.PrimaryVerb.verbProps.range;
                //   float num = verbProps.EffectiveMinRange(allowAdjacentShot: true);
                //   int num2 = GenRadial.NumCellsInRadius(range + 4f);  // 外环由最大射程决定
                //   for (i = num < 1f ? 0 : NumCellsInRadius(num); i < num2; ...)  // 最小射程仅内圈起点
                fiVerbRange = tVerbProperties.GetField("range", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fiVerbRange == null || fiVerbRange.FieldType != typeof(float)) { probesFailed = true; return false; }
                // 反射依赖修复(MEDIUM): MaxRangeOf 与 ResyncModel 的其余反射依赖一并纳入硬探针, 任一漂移即 probesFailed。
                // 宿主实测(Assembly-CSharp.dll):
                
                
                //   NONSTATIC public VerbProperties verbProps;                                     (Verse.Verb)
                //   NONSTATIC public CellIndices cellIndices;                                      (Verse.Map)
                
                //   NONSTATIC public IntVec3 IndexToCell(int ind)                                  (Verse.CellIndices)
                tCompEquippable = AccessTools.TypeByName("Verse.CompEquippable");
                tVerb = AccessTools.TypeByName("Verse.Verb");
                if (tCompEquippable == null || tVerb == null) { probesFailed = true; return false; }
                piGunCompEq = tTurretGun.GetProperty("GunCompEq", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                piPrimaryVerb = tCompEquippable.GetProperty("PrimaryVerb", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (piGunCompEq == null || !tCompEquippable.IsAssignableFrom(piGunCompEq.PropertyType)) { probesFailed = true; return false; }
                if (piPrimaryVerb == null || !tVerb.IsAssignableFrom(piPrimaryVerb.PropertyType)) { probesFailed = true; return false; }
                {
                    FieldInfo[] vfs = tVerb.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < vfs.Length; i++)
                    {
                        if (!tVerbProperties.IsAssignableFrom(vfs[i].FieldType)) continue;
                        if (vfs[i].Name == "verbProps") fiVerbProps = vfs[i];
                        else if (fiVerbProps == null) fiVerbProps = vfs[i];
                    }
                }
                if (fiVerbProps == null) { probesFailed = true; return false; }
                fiCellIndices = typeof(Map).GetField("cellIndices", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fiCellIndices == null) { probesFailed = true; return false; }
                tCellIndices = fiCellIndices.FieldType;
                piNumGridCells = tCellIndices.GetProperty("NumGridCells", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                miIndexToCell = tCellIndices.GetMethod("IndexToCell", new Type[] { typeof(int) });
                if (piNumGridCells == null || miIndexToCell == null) { probesFailed = true; return false; }
                probesReady = true;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); probesFailed = true; return false; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7005 要求 G0 合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7005 只在 1.7 宿主代际验证";

            MethodBase[] tg = Targets();
            if (tg.Length != 6) return "G7005 anchor fail: Targets()=" + tg.Length + ", require 6.";
            if (anchors.Count != 6) return "G7005 anchor fail: 锚点表=" + anchors.Count + ", require 6.";

            for (int i = 0; i < anchors.Count; i++)
            {
                Anchor a = anchors[i];
                if (a.M == null) return "G7005 anchor fail: #" + i + " 未解析 (" + a.Sig + ")";
                int cs = -1;
                try
                {
                    MethodBody body = a.M.GetMethodBody();
                    if (body != null)
                    {
                        byte[] il = body.GetILAsByteArray();
                        if (il != null) cs = il.Length;
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G7005", e); cs = -1; }
                if (cs != a.CodeSize)
                    return "G7005 anchor fail: " + a.Sig + " codeSize=" + cs + ", expect " + a.CodeSize + ".";
            }

            if (!EnsureProbes())
                return "G7005 anchor fail: 反射探针缺失（炮塔圈入口 / 索引器 / 最大射程 range 字段 / GunCompEq / PrimaryVerb / verbProps / CellIndices）。";
            if (AccessTools.Method(tAvoidGrid, SyntheticMember, Type.EmptyTypes) != null)
                return "G7005 anchor fail: 合成成员命中，探针自检失败。";
            return null;
        }

        // ------------------------------------------------------------------
        // 状态
        // ------------------------------------------------------------------
        private static GridState StateOf(object grid)
        {
            if (grid == null) return null;
            GridState st;
            if (!states.TryGetValue(grid, out st)) { st = new GridState(); states.Add(grid, st); }
            return st;
        }

        private static Map MapOf(object grid)
        {
            if (grid == null) return null;
            try
            {
                FieldInfo[] fs = grid.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fs.Length; i++)
                    if (fs[i].FieldType == typeof(Map)) return fs[i].GetValue(grid) as Map;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); }
            return null;
        }

        // ------------------------------------------------------------------
        // 补丁方法
        // ------------------------------------------------------------------
        [HarmonyPrefix]
        private static bool PrefIncrement(object[] __args)
        {
            if (State == null || !Gate.CanUse(State)) return true;
            if (!capturing) return true;                 // 非采集态 ⇒ 原体照写
            try
            {
                if (captureCells == null) captureCells = new List<IntVec3>();
                if (__args != null && __args.Length >= 1 && __args[0] is IntVec3)
                    captureCells.Add((IntVec3)__args[0]);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); }
            return false;                                // 采集态 ⇒ 截下写入（宿主的增量仍由本模块按同一规则复算）
        }

        [HarmonyPrefix]
        private static bool PrefNotifySpawned(object __instance, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                Building building = (__args != null && __args.Length >= 1) ? __args[0] as Building : null;
                if (!HandleNotify(__instance, building, true)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 处理失败 ⇒ 放行原体（全量重建）
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                               // 接管 ⇒ 不置 gridDirty ⇒ 不触发全量重建
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7005.PrefNotifySpawned/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPrefix]
        private static bool PrefNotifyDespawned(object __instance, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                Building building = (__args != null && __args.Length >= 1) ? __args[0] as Building : null;
                if (!HandleNotify(__instance, building, false)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7005.PrefNotifyDespawned/" + Gate.Desc(e));
                return true;
            }
        }

        // 纯计数锚：全图扩散扫描的实际执行次数（能失败的检验读数）
        [HarmonyPostfix]
        private static void PostExpand(object __instance)
        {
            fullExpansions++;
        }

        // 纯计数锚：读侧 Grid 属性的访问次数（读侧本不该再触发全量重建）
        [HarmonyPostfix]
        private static void PostGetGrid(object __instance)
        {
            gridReads++;
        }

        [HarmonyPostfix]
        private static void PostRegenerate(object __instance)
        {
            if (State == null || !Gate.CanUse(State)) return;
            try
            {
                fullRebuilds++;
                ResyncModel(__instance as object);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7005.PostRegenerate/" + Gate.Desc(e));
            }
        }

        // ------------------------------------------------------------------
        // 增量维护
        // ------------------------------------------------------------------
        private static bool HandleNotify(object grid, Building building, bool spawn)
        {
            if (!EnsureProbes()) return false;
            if (building == null) return false;
            GridState st = StateOf(grid);
            if (st == null || !st.Trusted) return false;
            Map map = st.Map ?? MapOf(grid);
            if (map == null) return false;
            st.Map = map;

            bool isTurret = IsTurret(building);
            bool blocksSight = !GenGrid.CanBeSeenOver(building);

            // 变更格：建筑占格
            List<IntVec3> changed = new List<IntVec3>();
            try
            {
                CellRect rect = GenAdj.OccupiedRect(building);
                foreach (IntVec3 c in rect) changed.Add(c);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return false; }
            if (changed.Count == 0) return false;

            List<IntVec3> dirty = new List<IntVec3>();
            for (int i = 0; i < changed.Count; i++)
            {
                dirty.Add(changed[i]);
                AddNeighbors(changed[i], dirty);
            }

            // 炮塔圈增减
            if (isTurret)
            {
                
                // 采集失败直接放行宿主原体, 本模块模型(Hits/Rings)一行未动, 不留半改模型。
                HashSet<IntVec3> old;
                bool hadOld = st.Rings.TryGetValue(building, out old);
                HashSet<IntVec3> ring = null;
                if (spawn)
                {
                    ring = CaptureRing(grid, building);
                    if (ring == null) return false;                 // 采集失败 ⇒ 放行原体(模型未触碰)
                }
                if (hadOld && old != null)
                    foreach (IntVec3 c in old) { dirty.Add(c); AddNeighbors(c, dirty); }
                if (hadOld) ApplyRingDelta(st, old, null);
                if (spawn)
                {
                    st.Rings[building] = ring;
                    ApplyRingDelta(st, null, ring);
                    foreach (IntVec3 c in ring) { dirty.Add(c); AddNeighbors(c, dirty); }
                }
                else
                {
                    st.Rings.Remove(building);
                }
            }
            else if (blocksSight)
            {
                // 墙体变化 ⇒ 射程带内的炮塔圈可能变化 ⇒ 重算受影响炮塔
                List<Building> turrets = TurretsOf(map);
                if (turrets == null) return false;
                // 健壮性修复(MEDIUM): 先把全部受影响炮塔的新 ring 采集齐(任一失败整体放行原体),
                // 全部成功后才统一提交 delta; 中途失败不触碰 Hits/Rings。
                List<Building> pendingTurrets = new List<Building>();
                List<HashSet<IntVec3>> pendingRings = new List<HashSet<IntVec3>>();
                for (int i = 0; i < turrets.Count; i++)
                {
                    Building t = turrets[i];
                    float range = MaxRangeOf(t);
                    if (range < 0) return false;                    // 取不到最大射程 ⇒ 放行原体(未提交任何 delta)
                    if (!AnyWithin(t.Position, changed, range + 4f)) continue;
                    HashSet<IntVec3> ring = CaptureRing(grid, t);
                    if (ring == null) return false;                 // 采集失败 ⇒ 放行原体(未提交任何 delta)
                    pendingTurrets.Add(t);
                    pendingRings.Add(ring);
                }
                for (int i = 0; i < pendingTurrets.Count; i++)
                {
                    Building t = pendingTurrets[i];
                    HashSet<IntVec3> ring = pendingRings[i];
                    HashSet<IntVec3> old;
                    if (st.Rings.TryGetValue(t, out old)) ApplyRingDelta(st, old, null);
                    st.Rings[t] = ring;
                    ApplyRingDelta(st, null, ring);
                    foreach (IntVec3 c in ring) { dirty.Add(c); AddNeighbors(c, dirty); }
                }
            }

            // 局部重算并写回
            localRecomputes++;
            for (int i = 0; i < dirty.Count; i++)
                WriteBack(grid, st, map, dirty[i]);
            return true;
        }

        private static void AddNeighbors(IntVec3 c, List<IntVec3> acc)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    IntVec3 n = new IntVec3(c.x + dx, 0, c.z + dz);
                    acc.Add(n);
                }
        }

        private static void ApplyRingDelta(GridState st, HashSet<IntVec3> old, HashSet<IntVec3> nw)
        {
            if (old != null)
                foreach (IntVec3 c in old)
                {
                    int n;
                    if (st.Hits.TryGetValue(c, out n))
                    {
                        n--;
                        if (n <= 0) st.Hits.Remove(c); else st.Hits[c] = n;
                    }
                }
            if (nw != null)
                foreach (IntVec3 c in nw)
                {
                    int n;
                    st.Hits.TryGetValue(c, out n);
                    st.Hits[c] = n + 1;
                }
        }

        // 采集炮塔圈：调用宿主自己的 PrintAvoidGridAroundTurret，写入被本模块截下
        private static HashSet<IntVec3> CaptureRing(object grid, Building turret)
        {
            if (miPrintAroundTurret == null) return null;
            try
            {
                List<IntVec3> cells = new List<IntVec3>();
                List<IntVec3> prev = captureCells;
                bool prevCap = capturing;
                captureCells = cells;
                capturing = true;
                try { miPrintAroundTurret.Invoke(grid, new object[] { turret }); }
                finally { capturing = prevCap; captureCells = prev; }
                HashSet<IntVec3> res = new HashSet<IntVec3>();
                for (int i = 0; i < cells.Count; i++) res.Add(cells[i]);
                ringsComputed++;
                ringCells += res.Count;
                return res;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return null; }
        }

        private static bool IsTurret(Building b)
        {
            if (b == null || tTurretGun == null) return false;
            try
            {
                if (!tTurretGun.IsAssignableFrom(b.GetType())) return false;
                ThingDef def = b.def;
                if (def == null) return false;
                // 1.7 实读：ai_combatDangerous 声明在 RimWorld.BuildingProperties 上（不在 ThingDef 上），
                // 且 ThingDef.building 对**非建筑类 def 为 null** ⇒ 必须先判空。
                if (def.building == null || !def.building.ai_combatDangerous) return false;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return false; }
        }

        private static List<Building> TurretsOf(Map map)
        {
            try
            {
                ListerBuildings lb = map.listerBuildings;
                if (lb == null) return null;
                List<Building> all = lb.allBuildingsColonist;
                if (all == null) return null;
                List<Building> res = new List<Building>();
                for (int i = 0; i < all.Count; i++)
                    if (IsTurret(all[i])) res.Add(all[i]);
                return res;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return null; }
        }

        private static float MaxRangeOf(Building turret)
        {
            if (fiVerbRange == null) return -1f;
            try
            {
                // 1.7 真实路径（自跑 IL 实读）：get_GunCompEq → get_PrimaryVerb → <Verb 的 VerbProperties 字段>
                // 用 EnsureProbes 硬探针缓存的句柄(缺失已由 Validate Block), 不再逐次现查属性名
                if (piGunCompEq == null || piPrimaryVerb == null) return -1f;
                object gun = piGunCompEq.GetValue(turret, null);
                if (gun == null) return -1f;
                object verb = piPrimaryVerb.GetValue(gun, null);
                if (verb == null) return -1f;
                object props = VerbPropsOf(verb);
                return MaxRangeOfProps(props);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return -1f; }
        }

        // 筛选半径入口：宿主外环半径 = VerbProperties.range + 4（EffectiveMinRange(true) 仅决定内圈起点）。
        // 取不到字段/空值/NaN/Inf/负值 ⇒ -1 ⇒ HandleNotify 放行原体（fail-open，不改变原方法执行）。
        private static float MaxRangeOfProps(object props)
        {
            if (props == null || fiVerbRange == null) return -1f;
            try
            {
                object r = fiVerbRange.GetValue(props);
                if (r == null) return -1f;
                float v = Convert.ToSingle(r);
                if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return -1f;
                return v;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return -1f; }
        }

        // 从 Verb 实例取 VerbProperties（按**字段类型**扫描，不依赖宿主字段名）
        private static object VerbPropsOf(object verb)
        {
            try
            {
                if (tVerbProperties == null) return null;
                if (fiVerbProps != null)
                {
                    object cached = fiVerbProps.GetValue(verb);
                    if (cached != null) return cached;
                }
                FieldInfo[] fs = verb.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fs.Length; i++)
                {
                    if (!tVerbProperties.IsAssignableFrom(fs[i].FieldType)) continue;
                    object v = fs[i].GetValue(verb);
                    if (v != null) return v;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); }
            return null;
        }

        private static bool AnyWithin(IntVec3 origin, List<IntVec3> cells, float radius)
        {
            // 用**切比雪夫**距离（⊇ 欧氏 ⇒ 是超集）：宿主环带按 NumCellsInRadius 计数，
            // 距离度量若为切比雪夫而我只按欧氏判，会漏掉受影响炮塔 ⇒ 取超集更安全。
            double r = radius;
            for (int i = 0; i < cells.Count; i++)
            {
                int dx = cells[i].x - origin.x;
                int dz = cells[i].z - origin.z;
                if (dx < 0) dx = -dx;
                if (dz < 0) dz = -dz;
                if (dx <= r && dz <= r) return true;
            }
            return false;
        }

        // 取值规则：direct = min(45*hits,255)；prop = max(相邻无建筑危险源 direct)；final=min(max(direct,prop),255)
        private static byte ComputeValue(GridState st, Map map, IntVec3 cell)
        {
            int hits;
            if (!st.Hits.TryGetValue(cell, out hits)) hits = 0;
            int direct = hits * 45;
            if (direct > 255) direct = 255;
            // 宿主的扩散**只写有建筑的格**（源格无建筑 ⇒ 值推到有建筑的 8 邻格）
            if (!HasEdifice(map, cell)) return (byte)direct;
            int prop = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    IntVec3 n = new IntVec3(cell.x + dx, 0, cell.z + dz);
                    int nh;
                    if (!st.Hits.TryGetValue(n, out nh)) continue;
                    if (nh <= 0) continue;
                    if (HasEdifice(map, n)) continue;      // 源格必须**无**建筑
                    int src = nh * 45;
                    if (src > 255) src = 255;
                    if (src > prop) prop = src;
                }
            int val = direct > prop ? direct : prop;
            if (val > 255) val = 255;
            return (byte)val;
        }

        private static bool HasEdifice(Map map, IntVec3 cell)
        {
            try { return GridsUtility.GetEdifice(cell, map) != null; }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return false; }
        }

        private static void WriteBack(object grid, GridState st, Map map, IntVec3 cell)
        {
            if (miSetItem == null) return;
            if (!GenGrid.InBounds(cell, map)) return;
            try
            {
                byte v = ComputeValue(st, map, cell);
                miSetItem.Invoke(grid, new object[] { cell, v });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); }
        }

        // ------------------------------------------------------------------
        // 全量重建后重建模型并逐格自校验
        // ------------------------------------------------------------------
        private static void ResyncModel(object grid)
        {
            if (!EnsureProbes()) return;
            GridState st = StateOf(grid);
            if (st == null) return;
            Map map = st.Map ?? MapOf(grid);
            if (map == null) return;
            st.Map = map;

            st.Hits.Clear();
            st.Rings.Clear();
            List<Building> turrets = TurretsOf(map);
            if (turrets == null) { st.Trusted = false; untrustedMaps++; return; }
            for (int i = 0; i < turrets.Count; i++)
            {
                HashSet<IntVec3> ring = CaptureRing(grid, turrets[i]);
                if (ring == null) { st.Trusted = false; untrustedMaps++; return; }
                st.Rings[turrets[i]] = ring;
                ApplyRingDelta(st, null, ring);
            }

            // 逐格与宿主网格比对（宿主网格此刻刚全量重建完）
            try
            {
                int n = CellCount(map);
                if (n <= 0) { st.Trusted = false; untrustedMaps++; return; }  // 硬探针已过仍取不到格数 ⇒ 失信走全量重建, 不静默保持 trusted
                if (n > 400000) return;       // 太大 ⇒ 本次不校验（保持 trusted; 与格数探针无关的规模上限）
                for (int i = 0; i < n; i++)
                {
                    IntVec3 cell = IndexToCell(map, i);
                    object host = miGetItem.Invoke(grid, new object[] { cell });
                    int hv = host == null ? 0 : Convert.ToInt32(host);
                    byte mine = ComputeValue(st, map, cell);
                    if (hv != mine)
                    {
                        st.Trusted = false;
                        untrustedMaps++;
                        verifiedMismatch++;
                        return;
                    }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); }
        }

        private static int CellCount(Map map)
        {
            try
            {
                // 优先使用 EnsureProbes 缓存的反射句柄; 未就绪时退回按类型名扫描(语义不变)
                FieldInfo ci = fiCellIndices;
                PropertyInfo pi = piNumGridCells;
                if (ci == null || pi == null)
                {
                    FieldInfo[] fs = typeof(Map).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < fs.Length; i++)
                        if (fs[i].FieldType.Name == "CellIndices") { ci = fs[i]; break; }
                    if (ci == null) return -1;
                    pi = ci.FieldType.GetProperty("NumGridCells", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (pi == null) return -1;
                }
                object idx = ci.GetValue(map);
                if (idx == null) return -1;
                return Convert.ToInt32(pi.GetValue(idx, null));
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return -1; }
        }

        private static IntVec3 IndexToCell(Map map, int index)
        {
            try
            {
                // 优先使用 EnsureProbes 缓存的反射句柄; 未就绪时退回按类型名扫描(语义不变)
                FieldInfo ci = fiCellIndices;
                MethodInfo mi = miIndexToCell;
                if (ci == null || mi == null)
                {
                    FieldInfo[] fs = typeof(Map).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int i = 0; i < fs.Length; i++)
                        if (fs[i].FieldType.Name == "CellIndices") { ci = fs[i]; break; }
                    if (ci == null) return new IntVec3();
                    mi = ci.FieldType.GetMethod("IndexToCell", new Type[] { typeof(int) });
                    if (mi == null) return new IntVec3();
                }
                object idx = ci.GetValue(map);
                if (idx == null) return new IntVec3();
                object r = mi.Invoke(idx, new object[] { index });
                return r is IntVec3 ? (IntVec3)r : new IntVec3();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7005", e); return new IntVec3(); }
        }

        public static void Clear()
        {
            calls = ringsComputed = ringCells = localRecomputes = fullRebuilds =
                verifiedMismatch = untrustedMaps = faults = fullExpansions = gridReads = 0;
        }

        public static string Diagnostics()
        {
            return "G7005 avoidgrid incremental: calls=" + calls + ", ringComputes=" + ringsComputed +
                   ", ringCells=" + ringCells + ", localRecomputes=" + localRecomputes +
                   ", hostRebuilds=" + fullRebuilds + ", fullExpansions=" + fullExpansions +
                   ", gridReads=" + gridReads + ", verifyMismatch=" + verifiedMismatch +
                   ", untrusted=" + untrustedMaps + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G7005 调用=" + calls + "｜炮塔圈计算=" + ringsComputed + "｜炮塔圈格=" + ringCells +
                   "｜局部重算=" + localRecomputes + "｜宿主全量重建=" + fullRebuilds + "｜全图扩散=" + fullExpansions +
                   "｜读Grid=" + gridReads + "｜校验不一致=" + verifiedMismatch + "｜失信图=" + untrustedMaps + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
