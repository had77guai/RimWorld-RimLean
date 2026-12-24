using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    //   「RoofGrid.SetRoof 每格触发 District 均热重建、双 mesh 标脏、glowGrid.DirtyCell 与事件广播的多路级联」
    //
    // 成本描述首句（逐字，禁写「预计提升 X%」）：
    
    //   本模块消除『RoofGrid.SetRoof 每格触发 District 均热重建（Room→RoomTempTracker→RegenerateEqualizationData 遍历全房间格重算）』成本面。
    //
    // ── 1.7 宿主现场（IL 实读；证据：IL 四网格全量 + IL 级联下游）──
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ ①路每格成本 = O(房间格数) ⇒ N 格屋顶塌房 = O(N × 房间格数)（条目逐字点名）。
    //
    // ── 消除手段（只改①路的重算时机，不改重算内容）──
    //   Verse.RoomTempTracker::RegenerateEqualizationData 是**纯函数**：输出只取决于
    //   (room, map 当前屋顶/区域状态)，与「哪一格屋顶变了」无关。
    //   宿主在每次 RoofChanged 后立刻重算 ⇒ 批次内 N 格屋顶变更 = N 次全房间重算。
    //   本模块改为：**RoofChanged 只置脏标记（跳过原体）；任何读者在读之前先惰性重算一次**。
    //   ⇒ 批次内只重算 1 次 ⇒ O(N × 房间格数) → O(房间格数)。
    //   Why 等价：宿主在两次重算之间的可观测值恒为 f(当前状态)；本模块保证**每个读者之前**
    //   必有一次按当前状态的重算 ⇒ 任一读取点看到的值与原版逐字相同。
    //   读前重算由**读面闭包机检**兜住：RoomTempTracker 及其嵌套类中凡读 thickRoofCoverage /
    //   noRoofCoverage / equalizeCells 的方法必须与本模块登记的 7 个读者**严格等值**，
    //   少一个多一个都 Block（不装 ⇒ 原版原样）。
    //
    // ── 四路级联的核清结论（先决补证项）──
    //   ① District 均热重建：**在这部分成本范围内，本模块已消除**（每格 O(房间格数) → 每批 O(房间格数)）。
    
    //      体内仅『dirty = 1』（幂等 O(1)）；N 次调用与 1 次调用代价相同，整层重建发生在绘制期与格数无关。
    //   ③ MapMeshDirty(Roofs)：**在这部分成本范围内**（每格 9 次 section 标记），且与 ④ 内部
    //      DirtyCell 的 Roofs 标记逐字重复；但消除它需挂 Verse.MapDrawer::MapMeshDirty(IntVec3,UInt64)
    //      —— 该目标**已被已装的 G7004 占用**（实测 G7004.cs 的 Targets() 含该方法）⇒ 本模块不挂；
    //      另一条路是对 SetRoof 做转译器（跨程序集 token 替换，无编译/运行验证 ⇒ 风险不可控）⇒ 不做。
    //      **该事实另行裁定**。
    //   ④ glowGrid.DirtyCell：**在这部分成本范围内**，但按挂载边界**不得挂**（该目标归已装的 G7006，
    //      其内部 Roofs+GroundGlow 双标脏已按 section 归并）。
    //   ⑤ events.Notify_RoofChanged：载荷含格坐标（逐格不同），合并即改事件语义 ⇒ 不合并、不改。
    //
    // ── 不得改变项 ──
    //   (1) RegenerateEqualizationData 的**计算内容**一字不改（仍调用宿主原方法）；
    //   (2) thickRoofCoverage / noRoofCoverage / equalizeCells 三个字段的取值语义一字不改；
    //   (3) District.Notify_RoofChanged 与 Room.Notify_RoofChanged 的缓存清零行为一字不改
    //       （本模块只跳 RoomTempTracker.RoofChanged 体内的重算调用）；
    //   (4) SetRoof 的 ②③④⑤ 四路**一字不改**（本模块不挂 SetRoof、不挂 DirtyCell、不挂 MapMeshDirty）；
    //   (5) RoomTempTracker.RoomChanged() 的即时重算路径一字不改（仍走宿主原调用）。
    //
    // ── 残留差异面（behavior_risk = MEDIUM，如实登记）──
    //   (a) **重算时点**由『屋顶变更瞬间』改为『该房间均热数据的下一个读者之前』；
    //       两者之间若有人读，读到的仍是**按当前状态**算出的值 ⇒ 数值等价；
    //   (b) 若宿主新增一个读 equalizeCells/thickRoofCoverage/noRoofCoverage 的方法而闭包机检未捕获
    //       （机检覆盖 RoomTempTracker 本体 + 其嵌套类，跨类直读私有字段在 C# 不可行 ⇒ 残余风险极低），
    //       则该读者可能读到滞后一版的值；
    //   (c) 未使用转译器；coreclr JIT 下 prefix/postfix 的运行期行为无人验证。
    // =====================================================================
    [LeanModule("G7012", "RoofGrid.SetRoof 级联①的 District 均热重建改为脏标记+读前惰性重算（每批 O(房间格数×N) → O(房间格数)）", 2, HostGen.V17)]
    public static class G7012
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=manifest行号(419)，四槽打点见 Prefix_RoofChanged（Probe.S2SlotsReady 门控）。
        private const int Slot = 418;
        public const string ContractId = "G7012.D1.5.00063.roof-district-equalization-lazy.v1";

        public const string ContractDescription =
            "本模块消除『RoofGrid.SetRoof 每格触发 District 均热重建（Room→RoomTempTracker→RegenerateEqualizationData 遍历全房间格重算）』成本面。\n" +
            "How：RoomTempTracker::RoofChanged 前缀只置脏标记并跳原体（不再逐格重算）；\n" +
            "  7 个读面（get_ThinRoofCoverage / get_EqualizeCellsForReading / WallEqualizationTempChangePerInterval /\n" +
            "  NoRoofEqualizationTempChangePerInterval / DeepEqualizationTempChangePerInterval / DebugDraw / DebugString）\n" +
            "  前缀在读之前惰性调用宿主原 RegenerateEqualizationData 一次；RegenerateEqualizationData 后缀清脏标记。\n" +
            "Why 等价：RegenerateEqualizationData 是纯函数，输出只取决于 (room, map 当前屋顶/区域状态)；\n" +
            "  宿主在每次 RoofChanged 后立刻重算，批次内 N 格屋顶变更 = N 次全房间重算；\n" +
            "  本模块保证每个读者之前必有一次按当前状态的重算 ⇒ 任一读取点的值与原版逐字相同，\n" +
            "  而重算次数由每格 N 次降为每批 1 次 ⇒ O(N × 房间格数) → O(房间格数)。\n" +
            "闭包机检：RoomTempTracker 本体 + 其嵌套类中读 thickRoofCoverage / noRoofCoverage / equalizeCells 的方法\n" +
            "  必须与登记的 7 个读者严格等值（多一个少一个都 Block ⇒ 不装 ⇒ 原版原样）。\n" +
            "四路级联核清（先决补证项）：① 已治；② CellBoolDrawer::SetDirty 实测 codeSize=8（仅 dirty=1，O(1) 幂等）不在成本面；\n" +
            "  ③ MapMeshDirty(Roofs) 在成本面但其目标 Verse.MapDrawer::MapMeshDirty(IntVec3,UInt64) 已被已装 G7004 占用 ⇒ 本模块不挂；\n" +
            "  ④ glowGrid.DirtyCell 按挂载边界不得挂（归 G7006）；⑤ events.Notify_RoofChanged 载荷含格坐标，合并即改语义 ⇒ 不合并。\n" +
            "不得改变：RegenerateEqualizationData 的计算内容；三个均热字段的取值语义；District/Room 的缓存清零行为；\n" +
            "  SetRoof 的 ②③④⑤ 四路；RoomTempTracker.RoomChanged 的即时重算路径。\n" +
            "残留差异（behavior_risk = MEDIUM）：重算时点由『屋顶变更瞬间』改为『下一个读者之前』（数值等价）；\n" +
            "  闭包机检只覆盖 RoomTempTracker 本体与其嵌套类（跨类直读私有字段在 C# 不可行 ⇒ 残余风险极低）；\n" +
            "  未用转译器；JIT 运行期行为无人验证。\n" +
            "边界：未编译、未部署、未验证。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00063 —— 覆盖成本本体单面：\n" +
            "  四路级联的 ①路（District 均热重建）：SetRoof 每格 → District.Notify_RoofChanged → Room.Notify_RoofChanged\n" +
            "  → RoomTempTracker.RoofChanged(codeSize=7) → RegenerateEqualizationData(codeSize=83)\n" +
            "  → CalculateRoofCovereage(138) + RegenerateEqualizeCells(402)（各遍历一遍 room.Cells）\n" +
            "  ⇒ 消除『每格一次全房间格重算』这一段（N 格批次由 N 次降为 1 次）。\n" +
            "【点名清单里本模块不挂的部分及理由】\n" +
            "  Verse.Room::Notify_RoofChanged()（codeSize=33）：缓存清零 + 下传，仍走宿主原体（其下传的 RoofChanged 已被本模块改为惰性）。\n" +
            "  Verse.RoomTempTracker::RegenerateEqualizationData()（codeSize=83）：**计算内容一字不改**（读前惰性调用宿主原方法本体）。\n" +
            "  Verse.MapDrawer::MapMeshDirty()：**已被已装的 G7004 占用该目标** ⇒ 本模块不挂。\n" +
            "  Verse.MapEvents::Notify_GlowChanged() / Verse.GlowGrid::DirtyCell()：**按挂载边界不得挂**（归已装的 G7006）。\n" +
            "  ⑤ events.Notify_RoofChanged：逐格载荷不同，合并即改事件语义 ⇒ 不合并、不改。";

        public const string BehaviorRisk = "MEDIUM";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsRoofChanged = 7;
        private const int CsRegenerateEqualizationData = 83;
        private const string SyntheticMember = "RoofChanged_G7012_SYNTHETIC_zzz";

        // ── 锚点句柄 ──
        private static MethodInfo mRoofChanged, mRegenerateEqualizationData, mGetThinRoofCoverage,
            mGetEqualizeCellsForReading, mWallEqualization, mNoRoofEqualization, mDeepEqualization,
            mDebugDraw, mDebugString;
        private static FieldInfo fThickRoofCoverage, fNoRoofCoverage, fEqualizeCells;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long flushes, marks, fallbacks, faults;

        private sealed class TrackerState
        {
            public bool Stale;
            /// <summary>重入守卫：同一 tracker 正在惰性重算中（避免 RoofChanged 在重算期间再次置脏导致递归）。</summary>
            public bool InFlush;
        }

        private static readonly ConditionalWeakTable<RoomTempTracker, TrackerState> States =
            new ConditionalWeakTable<RoomTempTracker, TrackerState>();

        private static TrackerState StateOf(RoomTempTracker t)
        {
            if (t == null) return null;
            return States.GetValue(t, delegate { return new TrackerState(); });
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突探针按本方法枚举真实挂载目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mRoofChanged = AccessTools.Method(typeof(RoomTempTracker), "RoofChanged", new Type[0]);
            mRegenerateEqualizationData = AccessTools.Method(typeof(RoomTempTracker), "RegenerateEqualizationData", new Type[0]);
            mGetThinRoofCoverage = AccessTools.Method(typeof(RoomTempTracker), "get_ThinRoofCoverage", new Type[0]);
            mGetEqualizeCellsForReading = AccessTools.Method(typeof(RoomTempTracker), "get_EqualizeCellsForReading", new Type[0]);
            mWallEqualization = AccessTools.Method(typeof(RoomTempTracker), "WallEqualizationTempChangePerInterval", new Type[0]);
            mNoRoofEqualization = AccessTools.Method(typeof(RoomTempTracker), "NoRoofEqualizationTempChangePerInterval", new Type[0]);
            mDeepEqualization = AccessTools.Method(typeof(RoomTempTracker), "DeepEqualizationTempChangePerInterval", new Type[0]);
            mDebugDraw = AccessTools.Method(typeof(RoomTempTracker), "DebugDraw", new Type[0]);
            mDebugString = AccessTools.Method(typeof(RoomTempTracker), "DebugString", new Type[0]);
            if (mRoofChanged != null) list.Add(mRoofChanged);
            if (mRegenerateEqualizationData != null) list.Add(mRegenerateEqualizationData);
            if (mGetThinRoofCoverage != null) list.Add(mGetThinRoofCoverage);
            if (mGetEqualizeCellsForReading != null) list.Add(mGetEqualizeCellsForReading);
            if (mWallEqualization != null) list.Add(mWallEqualization);
            if (mNoRoofEqualization != null) list.Add(mNoRoofEqualization);
            if (mDeepEqualization != null) list.Add(mDeepEqualization);
            if (mDebugDraw != null) list.Add(mDebugDraw);
            if (mDebugString != null) list.Add(mDebugString);
            return list.ToArray();
        }

        // ── 反射句柄 ──
        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fThickRoofCoverage = AccessTools.Field(typeof(RoomTempTracker), "thickRoofCoverage");
                fNoRoofCoverage = AccessTools.Field(typeof(RoomTempTracker), "noRoofCoverage");
                fEqualizeCells = AccessTools.Field(typeof(RoomTempTracker), "equalizeCells");
                if (fThickRoofCoverage == null || fNoRoofCoverage == null || fEqualizeCells == null)
                {
                    resolveDiagnostic = "RoomTempTracker 三个均热字段缺失（thickRoofCoverage/noRoofCoverage/equalizeCells）";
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

        // ── 读前惰性重算 ──
        private static void FlushIfStale(RoomTempTracker tracker)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                TrackerState st = StateOf(tracker);
                if (st == null || !st.Stale) return;
                if (!EnsureResolved()) return;
                if (st.InFlush) return;   // 重入守卫：同一 tracker 正在重算中
                st.InFlush = true;
                try
                {
                    mRegenerateEqualizationData.Invoke(tracker, null);
                    st.Stale = false;   // ★ 只在**重算成功后**才清待重算标志
                    flushes++;
                }
                finally { st.InFlush = false; }
            }
            catch (Exception)
            {
                faults++;
                // ★ 失败时**不**清 Stale（保持「待重算」）且**不**吞异常：原异常重新上抛，
                //   与宿主「RoofChanged → RegenerateEqualizationData 响亮上抛」一致，
                //   杜绝「静默返回过期均热数据」。
                //   此处**刻意不调 Gate.Block**：Block 会令 Active=false ⇒ 读面前缀此后不再冲刷，
                //   而宿主字段因 RoofChanged 被本模块跳过而仍是旧值 ⇒ 反而制造静默错值。
                throw;
            }
        }

        // ── 补丁 1：RoofChanged（只置脏，跳过逐格全房间重算）──
        [HarmonyPatch(typeof(RoomTempTracker), "RoofChanged", new Type[0])]
        private static bool Prefix_RoofChanged(RoomTempTracker __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                TrackerState st = StateOf(__instance);
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                st.Stale = true;
                marks++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳过宿主原 RoofChanged（其唯一作用是调用 RegenerateEqualizationData）
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7012.RoofChanged 前置/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 补丁 2：RegenerateEqualizationData 后缀（清脏标记；RoomChanged 的即时重算也走这里）──
        [HarmonyPatch(typeof(RoomTempTracker), "RegenerateEqualizationData", new Type[0])]
        private static void Postfix_RegenerateEqualizationData(RoomTempTracker __instance)
        {
            try
            {
                TrackerState st = StateOf(__instance);
                if (st != null) st.Stale = false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G7012.RegenerateEqualizationData 后置/" + Gate.Desc(e));
            }
        }

        // ── 补丁 3~9：读面（读之前必重算一次）──
        [HarmonyPatch(typeof(RoomTempTracker), "get_ThinRoofCoverage", new Type[0])]
        private static void Prefix_get_ThinRoofCoverage(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "get_EqualizeCellsForReading", new Type[0])]
        private static void Prefix_get_EqualizeCellsForReading(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "WallEqualizationTempChangePerInterval", new Type[0])]
        private static void Prefix_WallEqualization(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "NoRoofEqualizationTempChangePerInterval", new Type[0])]
        private static void Prefix_NoRoofEqualization(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "DeepEqualizationTempChangePerInterval", new Type[0])]
        private static void Prefix_DeepEqualization(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "DebugDraw", new Type[0])]
        private static void Prefix_DebugDraw(RoomTempTracker __instance) { FlushIfStale(__instance); }

        [HarmonyPatch(typeof(RoomTempTracker), "DebugString", new Type[0])]
        private static void Prefix_DebugString(RoomTempTracker __instance) { FlushIfStale(__instance); }

        // ── Validate：锚点断言 + 读面闭包机检；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7012要求 ContractPolicyVersion v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7012仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 9)
                return "G7012 anchor fail: Targets()=" + tg.Length + "，要求9（RoofChanged / RegenerateEqualizationData / 7 个读面）";
            if (!EnsureResolved()) return "G7012 anchor fail: " + resolveDiagnostic + "，Block.";

            if (S062IlScan.CodeSize(mRoofChanged) != CsRoofChanged)
                return "G7012 anchor fail: RoomTempTracker::RoofChanged codeSize=" + S062IlScan.CodeSize(mRoofChanged) + "，要求" + CsRoofChanged + "，Block.";
            if (S062IlScan.CodeSize(mRegenerateEqualizationData) != CsRegenerateEqualizationData)
                return "G7012 anchor fail: RegenerateEqualizationData codeSize=" + S062IlScan.CodeSize(mRegenerateEqualizationData) + "，要求" + CsRegenerateEqualizationData + "，Block.";

            // 成员归属实读：九个锚点必须真声明在 RoomTempTracker 上。
            if (mRoofChanged.DeclaringType != typeof(RoomTempTracker) ||
                mRegenerateEqualizationData.DeclaringType != typeof(RoomTempTracker) ||
                mGetThinRoofCoverage.DeclaringType != typeof(RoomTempTracker) ||
                mGetEqualizeCellsForReading.DeclaringType != typeof(RoomTempTracker) ||
                mWallEqualization.DeclaringType != typeof(RoomTempTracker) ||
                mNoRoofEqualization.DeclaringType != typeof(RoomTempTracker) ||
                mDeepEqualization.DeclaringType != typeof(RoomTempTracker) ||
                mDebugDraw.DeclaringType != typeof(RoomTempTracker) ||
                mDebugString.DeclaringType != typeof(RoomTempTracker))
                return "G7012 anchor fail: 九个锚点的归属声明类型不符（必须真声明在 Verse.RoomTempTracker 上），Block.";

            // 读面闭包机检：RoomTempTracker 本体 + 其嵌套类中读三个均热字段的方法集合必须严格等值。
            List<MethodBase> touchers;
            string why;
            touchers = FindEqualizationFieldTouchers(out why);
            if (touchers == null) return "G7012 anchor fail: 读面闭包扫描失败：" + why + "，Block.";
            string[] expected = new string[]
            {
                "get_ThinRoofCoverage", "get_EqualizeCellsForReading", "RegenerateEqualizationData",
                "CalculateRoofCovereage", "RegenerateEqualizeCells",
                "WallEqualizationTempChangePerInterval", "NoRoofEqualizationTempChangePerInterval",
                "DeepEqualizationTempChangePerInterval", "DebugDraw", "DebugString"
            };
            List<string> foundNames = new List<string>();
            for (int i = 0; i < touchers.Count; i++) foundNames.Add(touchers[i].Name);
            for (int i = 0; i < expected.Length; i++)
            {
                if (!foundNames.Contains(expected[i]))
                    return "G7012 anchor fail: 读面闭包缺 " + expected[i] + "（宿主形状变了，或出现未登记的均热数据读者），Block.";
            }
            for (int i = 0; i < foundNames.Count; i++)
            {
                if (Array.IndexOf(expected, foundNames[i]) < 0)
                    return "G7012 anchor fail: 出现未登记的均热数据读者 " + foundNames[i] + "（可能读到滞后值），Block.";
            }

            // 负对照：编造成员名必须解析不到（判据空转检测）。
            if (AccessTools.Method(typeof(RoomTempTracker), SyntheticMember, new Type[0]) != null)
                return "G7012 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        /// <summary>扫描 RoomTempTracker 本体及其嵌套类，找出会读写三个均热字段的所有方法。</summary>
        private static List<MethodBase> FindEqualizationFieldTouchers(out string why)
        {
            why = null;
            var res = new List<MethodBase>();
            var types = new List<Type>();
            types.Add(typeof(RoomTempTracker));
            Type[] nested = typeof(RoomTempTracker).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < nested.Length; i++) types.Add(nested[i]);
            for (int t = 0; t < types.Count; t++)
            {
                MethodInfo[] all = types[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    List<S062IlScan.Ins> body; string err;
                    if (!S062IlScan.TryDecode(all[i], out body, out err))
                    {
                        why = "IL 解码失败 " + all[i].Name + "：" + err;
                        return null;
                    }
                    if (TouchesEqualizationFields(body)) res.Add(all[i]);
                }
            }
            return res;
        }

        /// <summary>判定一个方法体内是否出现对 thickRoofCoverage / noRoofCoverage / equalizeCells 的字段访问。</summary>
        private static bool TouchesEqualizationFields(List<S062IlScan.Ins> body)
        {
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo fi = body[i].Operand as FieldInfo;
                if (fi == null) continue;
                if (fi.DeclaringType != typeof(RoomTempTracker)) continue;
                if (fi.Name == "thickRoofCoverage" || fi.Name == "noRoofCoverage" || fi.Name == "equalizeCells")
                    return true;
            }
            return false;
        }

        public static void Clear()
        {
            flushes = marks = fallbacks = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7012 置脏=" + marks + "｜惰性重算=" + flushes + "｜退回原体=" + fallbacks +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        public static string Report()
        {
            return "G7012 置脏=" + marks + "｜惰性重算=" + flushes + "｜退回原体=" + fallbacks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 能失败的检验用读数（交给测试验证工程师）──
        /// <summary>该房间的均热数据当前是否处于「待重算」状态。</summary>
        public static bool IsStale(RoomTempTracker tracker)
        {
            if (tracker == null) return false;
            TrackerState st = null;
            if (!States.TryGetValue(tracker, out st) || st == null) return false;
            return st.Stale;
        }

        /// <summary>本模块累计触发的惰性重算次数（检验 O(N×房间格数) → O(房间格数) 的关键读数）。</summary>
        public static long FlushCount { get { return flushes; } }

        // 【集成登记项】（不修改 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7012", typeof(G7012), nameof(G7012.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7012.Bind"),
        //  2) build-17.rsp 追加行（带双引号绝对路径）：
        
        //  3) Core.cs 共存表：本模块的 9 个目标方法均为 Verse.RoomTempTracker 内部方法，
        //     与已装模块实测零重叠；但**不挂** Verse.MapDrawer::MapMeshDirty(IntVec3,UInt64)（已装 G7004 占用）
        //     与 Verse.GlowGrid::DirtyCell(IntVec3)（已装 G7006 占用）⇒ 无需新增豁免行。
        

        public static void Install(Harmony harmony)
        {
            Type self = typeof(G7012);
            const BindingFlags BF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            MethodBase t0 = AccessTools.Method(typeof(RoomTempTracker), "RoofChanged", new Type[0]);
            if (t0 != null) harmony.Patch(t0, prefix: new HarmonyMethod(self.GetMethod("Prefix_RoofChanged", BF)));
            MethodBase t1 = AccessTools.Method(typeof(RoomTempTracker), "RegenerateEqualizationData", new Type[0]);
            if (t1 != null) harmony.Patch(t1, postfix: new HarmonyMethod(self.GetMethod("Postfix_RegenerateEqualizationData", BF)));
            MethodBase t2 = AccessTools.Method(typeof(RoomTempTracker), "get_ThinRoofCoverage", new Type[0]);
            if (t2 != null) harmony.Patch(t2, prefix: new HarmonyMethod(self.GetMethod("Prefix_get_ThinRoofCoverage", BF)));
            MethodBase t3 = AccessTools.Method(typeof(RoomTempTracker), "get_EqualizeCellsForReading", new Type[0]);
            if (t3 != null) harmony.Patch(t3, prefix: new HarmonyMethod(self.GetMethod("Prefix_get_EqualizeCellsForReading", BF)));
            MethodBase t4 = AccessTools.Method(typeof(RoomTempTracker), "WallEqualizationTempChangePerInterval", new Type[0]);
            if (t4 != null) harmony.Patch(t4, prefix: new HarmonyMethod(self.GetMethod("Prefix_WallEqualization", BF)));
            MethodBase t5 = AccessTools.Method(typeof(RoomTempTracker), "NoRoofEqualizationTempChangePerInterval", new Type[0]);
            if (t5 != null) harmony.Patch(t5, prefix: new HarmonyMethod(self.GetMethod("Prefix_NoRoofEqualization", BF)));
            MethodBase t6 = AccessTools.Method(typeof(RoomTempTracker), "DeepEqualizationTempChangePerInterval", new Type[0]);
            if (t6 != null) harmony.Patch(t6, prefix: new HarmonyMethod(self.GetMethod("Prefix_DeepEqualization", BF)));
            MethodBase t7 = AccessTools.Method(typeof(RoomTempTracker), "DebugDraw", new Type[0]);
            if (t7 != null) harmony.Patch(t7, prefix: new HarmonyMethod(self.GetMethod("Prefix_DebugDraw", BF)));
            MethodBase t8 = AccessTools.Method(typeof(RoomTempTracker), "DebugString", new Type[0]);
            if (t8 != null) harmony.Patch(t8, prefix: new HarmonyMethod(self.GetMethod("Prefix_DebugString", BF)));
        }
    }
}
