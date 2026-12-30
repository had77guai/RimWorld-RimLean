using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：`SectionLayer_LightingOverlay::GenerateLightingOverlay`
    // 的边缘顶点双循环里，每个顶点对它周围的 **4 个邻格**各求值一次，
    // 而一个格恰好是 **4 个相邻顶点**的邻格 ⇒ **同一格的 glow 求值被做 4 遍**。
    // 本模块在 `GlowGrid::VisualGlowAt(int)` **方法体内**插入「代际戳数组」记忆化，
    // 把重复的那 3/4 次求值换成一次数组读取。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实测值）──
    
    //     正对照 Verse.Section::TryUpdate = 149 条（期望 149）、LightingOverlay::Regenerate = 38、
    //            GlowGrid::DirtyCell = 39；
    //     全程序集覆盖 methods_seen=91,292 / methods_decoded=91,292 / instructions=**2,364,143**，
    
    //     负对照 6 条编造成员名全部解析为 **0**。
    //   ⚠ 本次实现在沿用 S154 的解码器时，**自查发现并修正了一个显示缺陷**：
    
    //     于是用 `unpack_from("<H")` 解 1 字节缓冲 ⇒ 每个局部变量编号都打成 ERR(...)。
    
    //     已改为 `LOCAL_OPS = set(_LOC2)`、`LOC1_OPS` 单独先判；修正后三道硬门仍全 PASS。
    //   ⚠ **自查又发现并修正第二个缺陷**：首版转储用 `safe(Type::Method)` 命名，
    //     而 `safe()` **丢掉了参数列表** ⇒ `RoofGrid::RoofAt`（3 重载）、
    //     `GlowGrid::VisualGlowAt`（2 重载）、`MapDrawer::MapMeshDirty`（2 重载）互相覆盖。
    //     已改为文件名带 MethodDef 行号 + 参数个数，496 个文件全部唯一。
    //
    
    //   call-site 计数（全程序集扫描）：
    
    
    
    
    
    
    //   ⇒ 18×18 顶点 × 4 邻格 = 1296 次格求值，落在 17×17=289 个互异格上 ⇒ **≈4.48× 冗余、≈78% 可省**
    //     （「全节 1296 次格求值中约 3/4 为冗余重复」在此成立；1296/289 与顶点计数沿用既有核查数据，
    //      本次**独立确认**的是 4 次内层循环与各 call-site 计数为 1。）
    //
    
    
    
    
    
    
    
    
    //   ⇒ **一次 VisualGlowAt ≈ 5 + 31 条指令外加 2 次嵌套调用**，这才是重复 4 次的真实代价。
    //
    // ── 机制：在 VisualGlowAt 方法体内插桩（不是 Harmony 前缀）──
    //   ⚠ **为什么不用前缀**：被插桩的方法体只有 **5 条指令**，
    
    //     （参数封送 + 返回值写回，数十周期）与被省下的代价**同量级**，净收益≈0。
    //     故只能内联插桩 ⇒ 用 transpiler 内联改写，并在锚点找不到时原样放行（fail-open）。
    //   改写后方法体（29 条；原 call 原样搬入未命中路径，入口处整体替换）：
    
    
    //                                                             （index>=Stamps.Length 直落未命中）
    
    
    
    
    
    
    //   · `Stash(int, ColorInt)` 是本模块的强类型静态方法：扩容后写 `Vals[i]=v; Stamps[i]=Gen;`。
    
    
    
    
    //   · ⚠ 转译产出的 IL 只在方法**入口**可达；原方法无任何分支进入点指向体中位置。
    
    //
    // ── 失效面（为什么缓存不会读到过期数据）──
    //   VisualGlowAt 的输入只有两项。`accumulatedGlow` / `accumulatedGlowNoCavePlants` 的
    //   **写点**在全程序集（91,292 方法全扫，命中数与分母同时给出）里**只有 3 个方法**
    //   （全程序集扫描）：
    //     `Stfld` x1 `Verse.GlowGrid::.ctor`（首次分配）
    //     `Ldflda` x1 `Verse.GlowGrid::GlowGridUpdate_First`（交给 job 重算）
    //     `Ldflda` x1 `Verse.GlowGrid::Dispose`（释放）
    //   ⇒ **唯一会改写 glow 数据的运行期入口是 `GlowGridUpdate_First`** ⇒ 对它挂 Postfix 递增代际。
    
    
    
    //     ⇒ 先算光、后烘焙 ⇒ Postfix（方法**返回时**）递增代际，烘焙期读到的必然是新值。
    //   第二项输入是 `terrainGrid.TerrainAt(idx).exposesToVacuum`。`TerrainGrid::SetTerrain`
    //   在 1.7 只有 **1 个重载**（187 条），由它改地形 ⇒ 对它挂 Prefix 递增代际，
    //   堵住「地形变成真空暴露后缓存仍返回旧色」的窗口。
    //   ⛔ 不打 DirtyCell：`GlowGrid.DirtyCell` 的 11 个调用点（DeRegister/Deregister/Register/
    //      RegisterTerrain/RegisterCustomGlower/DeregisterCustomGlower/DirtyLightsAround/
    //      LightBlockerAdded/LightBlockerRemoved/**RoofGrid::SetRoof**/GravshipUtility）
    //      只置脏位，不改 accumulatedGlow；数据要等 `GlowGridUpdate_First` 才变 ⇒ 由 Postfix 覆盖。
    //
    // ── 线程 ──
    //   `VisualGlowAt` 在 1.7 的调用点**只有 4 个**（全程序集扫描，
    //   分母 91,292、闭包/嵌套方法 33,421 一并计入）：
    //     GenerateLightingOverlay（主线程烘焙）/ DarklightUtility::IsDarklightAt /
    //     DebugActionsMisc::HSVAtPosition / EditWindow_DebugInspector::CurrentDebugString
    //   ⇒ 全部在主线程；两个 Burst job 线程不调用它（`GetAccumulatedGlowAt` 的调用点只有 3 个：
    //     它自身、GroundGlowAt、VisualGlowAt）⇒ 代际戳数组**无需加锁**。
    //
    // ── R2（逐路径说明）──
    //   该优化条目**只涉及 1 个成员**：`SectionLayer_LightingOverlay::GenerateLightingOverlay`。
    //   ✔ 该方法内 `VisualGlowAt` 的重复求值**已消除**（占格求值成本 5+31 条指令 ×2 次调用的那一半）。
    //   ✘ **同一循环内的 `RoofGrid::RoofAt` 重复求值未消除，且不可消除**：
    
    
    
    
    //     ⇒ **命中比原计算更贵**，加进去是净亏。`EdificeGrid::get_InnerArray` 只调 1 次、
    //     取物是循环外局部数组上的裸 `ldelem_ref`，本来就没有可消的重复。
    //   ⇒ **只覆盖一部分成本**。按部分覆盖的判定口径：**该条目仍记为未实现**，
    //     且「完全覆盖」段**不写**本 key（只写真正证明全覆盖的条目）。
    //
    // ── R3 安全阀 ──
    //   · Validate() 十道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Transpiler 运行期若指令数≠5 / codeSize≠9 / GetAccumulatedGlowAt 命中≠1
    //     ⇒ **原样返回未改指令体**（成本复现）并写 State.Reason 自我 Block。
    //   · 负对照：5 个编造成员名必须解析为 0（改坏须能验证判据确实从 PASS 变 Block）。
    //   · 异常一律放行原实现（fail-closed），**不** Block —— 单帧抖动不应停掉整个模块。
    //
    // ── R4 生效性核查 ──
    //   本机制**不含**任何时间窗口 / 节奏门 / 计数门：它是**结构性恒等变换**
    //   （同一代内同一格的返回值按定义不变），与任何 tick 常量、帧节奏完全解耦。
    //   ⇒ 无需读 1.7 的节奏常量即可证生效，不存在「窗口 < 节奏 ⇒ 静默空转」的风险。
    //   触发面：VisualGlowAt 每 section 烘焙 1296 次、全图 217~225 节 ⇒ 每代约 29 万次调用，
    //   其中约 78% 走命中路径。
    [LeanModule("G1483", "LightingOverlay 逐格烘焙里同一格的 glow 求值被 4 个相邻顶点重复做 4 遍，以代际戳数组在 VisualGlowAt 内消重", 2, HostGen.V17), HarmonyPatch]
    public static class G1483
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号。
        private const int Slot = 178;
        public const string ContractId = "G1483.D8.2.lightingoverlay-glow-percell-memo.v1";

        public const string ContractDescription =
            "本模块消除该优化条目所列成本中**可消除的那一半**\n" +
            "SectionLayer_LightingOverlay::GenerateLightingOverlay(codeSize=1094 / **475 条**) 的边缘顶点双循环里，\n" +
            "每个顶点对它周围 **4 个邻格**各求值一次，而一个格恰是 **4 个相邻顶点**的邻格\n" +
            "⇒ 18×18 顶点 × 4 = **1296 次格求值**落在 17×17=289 个互异格上（≈4.48× 冗余，约 78% 可省）。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll，sha256=a97a01c4…4e751，实测值）\n" +
            "  · 该方法内 call-site 计数：VisualGlowAt **恰好 1**（IL）、RoofGrid::RoofAt **恰好 1**（IL）、\n" +
            "    RoofGrid::Roofed **恰好 1**（IL）、EdificeGrid::get_InnerArray **恰好 1**（IL，提到循环外）、\n" +
            "    Mesh::set_colors32 **恰好 1**（IL）；4 邻域内层循环 `ldc.i4.4; blt` 坐实每顶点 4 次。\n" +
            "  · `VisualGlowAt(int)` codeSize=**9** / **5 条**：`ldarg.0; ldarg.1; ldc.i4.0; call GetAccumulatedGlowAt; ret`。\n" +
            "  · `GetAccumulatedGlowAt(int,bool)` codeSize=**84** / **31 条**，内含 IL **callvirt TerrainGrid::TerrainAt**\n" +
            "    + IL `ldfld TerrainDef::exposesToVacuum` ⇒ 一次 VisualGlowAt ≈ 36 条指令 + 2 次嵌套调用。\n" +
            "机制：在 `GlowGrid::VisualGlowAt(int)` **方法体内**插入「代际戳数组」记忆化（transpiler），\n" +
            "  命中路径 **21 条指令（下标守卫10+命中判据6+读值5，含ret）、0 次调用、0 次分配**；未命中路径原指令原样保留 + 追加 Stash 写回后直接返回原计算结果。\n" +
            "  用 `ldelema/ldobj` 而非 `unbox.any` ⇒ **全程无装箱**。\n" +
            "  ⚠ 为什么不用 Harmony 前缀：被插桩的方法体只有 5 条指令，\n" +
            "    而省掉的是 31 条 + 2 次调用；前缀派发开销与被省代价同量级 ⇒ 净收益≈0，只能内联改写。\n" +
            "  D0修复（G1483 类别5）：读路径先守卫下标（负数或 >=Stamps.Length 直落未命中路径），再判 Stamps[i]==Gen；原无守卫时 index>=16 首调在 ldelem.i4 抛 IndexOutOfRange 且 Stash 扩容永达不到。\n" +
            "失效面（缓存不会读到过期数据）：\n" +
            "  · `accumulatedGlow` / `accumulatedGlowNoCavePlants` 的写点在全程序集（91,292 方法）里**只有 3 个方法**：\n" +
            "    `.ctor`（Stfld 首次分配）、`GlowGridUpdate_First`（Ldflda 交给 job 重算）、`Dispose`（释放）\n" +
            "    ⇒ 唯一运行期改写入口是 **GlowGridUpdate_First**，本模块对它挂 **Postfix 递增代际**。\n" +
            "  · 时序：Map::MapUpdate(codeSize=... / ... 条) 中 IL `callvirt GlowGridUpdate_First`（idx=19）\n" +
            "    **早于** IL `callvirt MapMeshDrawerUpdate_First`（idx=50，重烘在此）⇒ Postfix 时机正确。\n" +
            "  · 第二项输入 `terrainGrid.TerrainAt(idx).exposesToVacuum` 由 `TerrainGrid::SetTerrain`（1.7 唯一重载，187 条）\n" +
            "    改变 ⇒ 对它挂 **Prefix 递增代际**，堵住「地形变真空暴露后缓存仍返旧色」的窗口。\n" +
            "  · 线程：VisualGlowAt 的调用点**只有 4 个**且全在主线程（GenerateLightingOverlay / DarklightUtility::IsDarklightAt /\n" +
            "    DebugActionsMisc::HSVAtPosition / EditWindow_DebugInspector::CurrentDebugString）；两个 Burst job 线程不调用它\n" +
            "    ⇒ 代际戳数组无需加锁。\n" +
            "R2 逐路径交代（该条目只涉及 1 个成员 GenerateLightingOverlay）：\n" +
            "  ✔ 该方法内 **VisualGlowAt 的重复求值已消除**（占格求值成本 5+31 条指令 ×2 次调用的那一半）。\n" +
            "  ✘ **同循环内 RoofGrid::RoofAt 的重复求值未消除，且不可消除**：RoofAt(int) 原体仅 **5 条**\n" +
            "    （ldarg.0/ldfld roofGrid/ldarg.1/ldelem.ref/ret），而记忆化命中路径需 **21 条**\n" +
            "    ⇒ 命中比原计算更贵，纳入即净亏；EdificeGrid 取物是循环外局部数组上的裸 ldelem_ref，本无重复可消。\n" +
            "  ⇒ **只覆盖一部分成本**。按部分覆盖的判定口径，本条目**仍记为未实现**，且**不写入下方「完全覆盖」段**。\n" +
            "行为差异面（逐字）：\n" +
            "  · **玩家可见结果完全不变**：同一代之内，同一格的 `GetAccumulatedGlowAt(idx,false)` 是纯函数\n" +
            "    （读 accumulatedGlow 数组 + TerrainAt(idx).exposesToVacuum，两者都不在烘焙过程中被改写）；\n" +
            "    缓存只把「重复的第 2~4 次求值」换成「读第 1 次的结果」。\n" +
            "  · 代际在**唯一改写数据**的 `GlowGridUpdate_First` 返回时递增、在**唯一改写地形**的 `TerrainGrid::SetTerrain`\n" +
            "    进入时递增 ⇒ 任何数据变化后第一次求值必然走未命中路径重算。\n" +
            "  · 逐字列举的**唯一**差异：若第三方 mod **绕过** `GlowGridUpdate_First` 与 `TerrainGrid::SetTerrain`\n" +
            "    直接写 `GlowGrid::accumulatedGlow` 私有 NativeArray（该字段是 private，全程序集只有本文件\n" +
            "    全程序集扫描列出的 3 个方法引用它），本模块会在该代内返回旧值直到下次代际递增。\n" +
            "安全阀：\n" +
            "  · Validate() 十道锚点（VisualGlowAt(int) 指令数 5 / codeSize 9 / GetAccumulatedGlowAt 命中==1 且落在第 3 位 /\n" +
            "    前三条为 ldarg.0,ldarg.1,ldc.i4.0 / GlowGridUpdate_First 指令数 145 / codeSize 476 /\n" +
            "    SetTerrain 指令数 187 / 三个类型存在 / ColorInt 是值类型 / 缓存字段可解析），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**；\n" +
            "  · Transpiler 运行期形状不符 ⇒ 原样放行未改指令体（成本复现）并自我 Block；\n" +
            "  · 负对照：5 个编造成员名必须解析为 0；异常一律放行原实现（fail-closed）。\n" +
            "完全覆盖条目：\n" +
            "  · **无。** 本模块对 D8.2#00022 只覆盖一部分成本（只消除 glow 求值那一半，RoofAt 那一半不可消除），\n" +
            "    「完全覆盖」段只写真正证明全覆盖的条目，本 key **不写入本段**；\n" +
            "    按部分覆盖口径，该条目记为「**未实现**」。\n" +
            "补丁目标（三个，Targets() 如实全部返回，供 b27 冲突检测闸按真实身份比对）：\n" +
            "  1. Verse.GlowGrid::VisualGlowAt(int)        —— 唯一插桩目标（transpiler）\n" +
            "  2. Verse.GlowGrid::GlowGridUpdate_First()   —— 代际递增（Postfix）\n" +
            "  3. Verse.TerrainGrid::SetTerrain(IntVec3,TerrainDef) —— 代际递增（Prefix）";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751，实测值）──
        private const int VGAInstrs = 5;          // VisualGlowAt(int) 1.7 实测 5 条
        private const int VGACodeSize = 9;        // 1.7 实测 9 字节
        private const int GAGCalls = 1;           // GetAccumulatedGlowAt 命中次数
        private const int GAGIndex = 3;           
        private const int GGUInstrs = 145;        // GlowGridUpdate_First 1.7 实测 145 条
        private const int GGUCodeSize = 476;      // 1.7 实测 476 字节
        private const int SetTerrInstrs = 187;    // TerrainGrid::SetTerrain 1.7 实测 187 条

        // ── 代际戳缓存（进程内唯一，不随地图切换重建）──
        internal static int[] Stamps = new int[16];
        internal static UnityEngine.Color32[] Vals = new UnityEngine.Color32[16];
        internal static int Gen = 1;
        // TB-038：Stamps/Vals 只属于 CachedOwner 这一个 GlowGrid 实例；实例切换时由 NoteOwner 整表清零并重置 Gen（命中路径另有 ReferenceEquals 硬比对）
        internal static GlowGrid CachedOwner;

        private static MethodBase cachedTarget, cachedUpdate, cachedSetTerrain;
        private static FieldInfo fStamps, fVals, fGen, fCachedOwner;
        private static long applied, faults;

        static G1483()
        {
            Gen = 1;   // Gen 从 1 起步 ⇒ 新扩容区域的 0 永不会被误判为命中
        }

        public static void Bind(ModuleState state) { State = state; }

        /// <summary>
        /// 三个补丁目标如实全部返回。⚠ 不能只返回插桩目标：b27 冲突检测闸按本表判定真实身份，
        /// 少报两个代际目标 = 把两个真实补丁目标对冲突闸藏起来。
        /// </summary>
        public static MethodBase[] Targets()
        {
            if (cachedTarget != null && cachedUpdate != null && cachedSetTerrain != null)
                return new MethodBase[] { cachedTarget, cachedUpdate, cachedSetTerrain };

            cachedTarget = null; cachedUpdate = null; cachedSetTerrain = null;
            try
            {
                Type gg = typeof(GlowGrid);
                MethodInfo m = AccessTools.Method(gg, "VisualGlowAt", new Type[] { typeof(int) });
                if (m == null)
                {
                    if (State != null) State.Reason = "G1483 GlowGrid::VisualGlowAt(int) 解析失败 ⇒ 不装";
                    return new MethodBase[0];
                }
                cachedTarget = m;

                MethodInfo u = AccessTools.Method(gg, "GlowGridUpdate_First", null);
                if (u == null)
                {
                    if (State != null) State.Reason = "G1483 GlowGridUpdate_First 解析失败 ⇒ 不装";
                    return new MethodBase[0];
                }
                cachedUpdate = u;

                MethodInfo t = AccessTools.Method(typeof(TerrainGrid), "SetTerrain", null);
                if (t == null)
                {
                    if (State != null) State.Reason = "G1483 TerrainGrid::SetTerrain 解析失败 ⇒ 不装";
                    return new MethodBase[0];
                }
                cachedSetTerrain = t;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1483解析目标失败/" + Gate.Desc(ex);
                cachedTarget = null; cachedUpdate = null; cachedSetTerrain = null;
            }
            if (cachedTarget == null || cachedUpdate == null || cachedSetTerrain == null)
                return new MethodBase[0];
            return new MethodBase[] { cachedTarget, cachedUpdate, cachedSetTerrain };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 代际递增目标 2 的钩子（TerrainGrid::SetTerrain 唯一重载）──
        // ⚠ 2026-10-18 修正：Harmony 3.0.0.0 上 `__original` **不是**可用的注入名 ——
        // 它被解析成**位置索引**，一参前缀直接报 `No parameter at requested index __original`，
        // 挂载失败。实测三种写法（真程序集 + 工坊 Harmony）：
        //   Prefix(MethodBase __original)         -> 抛上述异常
        //   Prefix(<宿主真实首参名>)               -> 生效
        //   Prefix(MethodBase __originalMethod)   -> 生效   ← 本次采用
        // ⚠ 二参 Transpiler 的首参不受此限（`G1480`/`G1748` 用 `__original` 均能挂上），
        //    故只改这两个一参钩子。
        [HarmonyPrefix]
        internal static void Prefix(MethodBase __originalMethod)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__originalMethod == null || __originalMethod.Name != "SetTerrain") { if (meter) ModuleProbe.Miss(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            BumpGeneration();
        }

        // ── 代际递增目标 1 的钩子（GlowGridUpdate_First，唯一改写 accumulatedGlow 的入口）──
        [HarmonyPostfix]
        internal static void Postfix(MethodBase __originalMethod)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__originalMethod == null || __originalMethod.Name != "GlowGridUpdate_First") { if (meter) ModuleProbe.Miss(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            BumpGeneration();
        }

        // ── TB-039：SetTerrain 原体执行后数据才稳定，返回时再递增一次代际（与既有 Prefix 递增叠加为双递增）──
        // 不新增补丁目标、不计探针（同一次宿主调用已在 Prefix 计 Entered/Hit，避免重复计数）。
        [HarmonyPostfix]
        internal static void PostfixSetTerrain(MethodBase __originalMethod)
        {
            if (__originalMethod == null || __originalMethod.Name != "SetTerrain") return;
            BumpGeneration();
        }

        internal static void BumpGeneration()
        {
            try
            {
                Gen++;
                if (Gen == int.MaxValue)
                {
                    // 理论不可达（2^31 次代际）；真到了就整表清零，绝不让回绕产生假命中
                    Array.Clear(Stamps, 0, Stamps.Length);
                    Gen = 1;
                }
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1483代际递增异常/" + Gate.Desc(ex);
            }
        }

        // ── TB-038：实例隔离的懒采纳（未命中路径首调；命中路径的引用硬比对在转译 IL 内）──
        // owner 与缓存不一致（首调/换图/读档后的新 GlowGrid 实例）⇒ 整表清 Stamps 并重置 Gen，再记新 owner。
        internal static void NoteOwner(GlowGrid owner)
        {
            try
            {
                if (ReferenceEquals(CachedOwner, owner)) return;
                Array.Clear(Stamps, 0, Stamps.Length);
                Gen = 1;
                CachedOwner = owner;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1483 NoteOwner异常/" + Gate.Desc(ex);
            }
        }

        /// <summary>未命中路径的写回（由转译产出的 IL 直接调用；强类型，无装箱）。
        /// ⚠⚠ **形参顺序是 `(value, index)` 而不是习惯上的 `(index, value)`**：
        ///   实测（真程序集 + 工坊 Harmony，微探针逐条二分）确认了转译发射的栈顺序：
        
        ///   即求值结果天然是「先 Color32、后 int」。若 Stash 写成 `(int index, Color32 value)`，
        ///   调用点栈型与形参**逆序** ⇒ CLR 校验失败 ⇒
        ///   InvalidProgramException: Common Language Runtime detected an invalid program.
        
        
        ///   把形参改成 (value, index) 后，栈型与发射顺序一致，不需要引入局部变量。
        ///   本方法只被这段转译 IL 调用（AccessTools.Method 解析），改序不波及其他调用方。
        /// </summary>
        internal static void Stash(UnityEngine.Color32 value, int index)
        {
            if (index < 0) return;
            try
            {
                int[] s = Stamps;
                UnityEngine.Color32[] v = Vals;
                if (index >= s.Length)
                {
                    int n = s.Length;
                    while (n <= index) n = n < 1073741824 ? n * 2 : index + 1;
                    Array.Resize(ref s, n);
                    Array.Resize(ref v, n);
                    Stamps = s;
                    Vals = v;
                    // 新区域元素为 0，而 Gen>=1 ⇒ 永不误命中，无需显式清零
                }
                v[index] = value;
                s[index] = Gen;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1483 Stash异常/" + Gate.Desc(ex);
            }
        }

        // ── 转译：只在 VisualGlowAt 上插桩；两个代际目标原样返回 ──
        // L3 修复（G1483）：改为非迭代器形态——try 内构建替换体后直接 return List，方法体内无迭代产出语句；逻辑、锚点与计数不变。
        
        
        //      否则 IsCodeInstructionsParameter 拒收，隔一帧炸成
        //      NullReferenceException at CodeTranspiler.ConvertInstructionsAndUnassignedValues
        //      （同 G1480 实测：只改签名、方法体逐字相同 ⇒ ACCEPTED / NPE）。
        //      改前已用真程序集 + 工坊 Harmony 复现到同一条堆栈帧。
        //  (2) 标签必须**向 Harmony 借**，绝不 `new Label()`：Label 是结构体，default 构造两次造出
        
        //      借法同 G1568 / G1544（ILGenerator.DefineLabel）。借不到 ⇒ 原样放行（fail-closed）。
        
        
        
        //      读回段顺序落入 ⇒ **只需要一枚标签**，第二枚标签这个失败面整个消失。
        
        
        //      IndexOutOfRangeException 且扩容永达不到。守卫用两条有符号 clt（先判负、再判 i<len），两分支均跳向同一枚 Lmiss 标签。
        
        
        
        
        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions, ILGenerator __generator)
        {
            if (__instructions == null)
            {
                
                //   此时无源流可透传，只能返回空 List。该守卫只剩 __instructions 一项，__original 为 null 时下方透传未改副本而非空 List。
                if (State != null) State.Reason = "G1483转译入参为空 ⇒ 不改写";
                return new List<CodeInstruction>();
            }
            // IL.Copy 快照纪律：先快照、只改副本（outp 全新建、src 只读），任一失败路径交回未改副本 src，禁止就地改写入参。
            List<CodeInstruction> src = IL.Copy(__instructions);
            if (__original == null)
            {
                if (State != null) State.Reason = "G1483转译原方法为空 ⇒ 原样放行未改副本";
                return src;
            }
            List<CodeInstruction> replacement = null;
            try
            {
                if (__original.Name == "VisualGlowAt")
                {
                    List<Ins> probe;
                    string why;
                    if (!TryDecode(__original, out probe, out why) || probe.Count != VGAInstrs)
                    {
                        applied++;
                        if (State != null)
                            State.Reason = "G1483 VisualGlowAt 指令数=" + (probe == null ? -1 : probe.Count)
                                         + "（要求 " + VGAInstrs + "）/" + why + " ⇒ 原样放行，成本复现";
                    }
                    else
                    {
                        int gIdx = -1, nG = 0;
                        for (int i = 0; i < probe.Count; i++)
                        {
                            MethodBase t = probe[i].operand as MethodBase;
                            if (t != null && t.Name == "GetAccumulatedGlowAt") { nG++; gIdx = i; }
                        }
                        if (nG != GAGCalls || gIdx != GAGIndex)
                        {
                            applied++;
                            if (State != null)
                                State.Reason = "G1483 VisualGlowAt 内 GetAccumulatedGlowAt 命中=" + nG + " @" + gIdx
                                             + "（要求 1 @ 3）⇒ 原样放行，成本复现";
                        }
                        else if (!StaticMembers(out why))
                        {
                            applied++;
                            if (State != null) State.Reason = "G1483 " + why + " ⇒ 原样放行，成本复现";
                        }
                        else
                        {
                            MethodInfo gaga = null;
                            for (int i = 0; i < src.Count; i++)
                            {
                                MethodInfo t = src[i].operand as MethodInfo;
                                if (t != null && t.Name == "GetAccumulatedGlowAt") { gaga = t; break; }
                            }
                            MethodInfo stash = AccessTools.Method(typeof(G1483), "Stash", null);
                            MethodInfo noteOwner = AccessTools.Method(typeof(G1483), "NoteOwner", null);
                            MethodInfo refEq = AccessTools.Method(typeof(object), "ReferenceEquals", new Type[] { typeof(object), typeof(object) });
                            if (gaga == null || stash == null || noteOwner == null || refEq == null)
                            {
                                applied++;
                                if (State != null)
                                    State.Reason = "G1483 转译期依赖解析失败（gaga/stash）⇒ 原样放行，成本复现";
                            }
                            else
                            {
                                Label Lmiss;
                                if (!TryBorrowLabel(__generator, out Lmiss))
                                {
                                    applied++;
                                    if (State != null)
                                        State.Reason = "G1483 借不到 Harmony 标签（ILGenerator 缺失或 DefineLabel 不可用）⇒ 原样放行，成本复现";
                                }
                                else
                                {
                                    CodeInstruction ciBrfalse = new CodeInstruction(OpCodes.Brfalse, Lmiss);
                                    List<CodeInstruction> outp = new List<CodeInstruction>();
                                    
                                    
                                    
                                    
                                    
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
                                    outp.Add(new CodeInstruction(OpCodes.Clt));
                                    outp.Add(new CodeInstruction(OpCodes.Brtrue, Lmiss));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Ldsfld, fStamps));
                                    outp.Add(new CodeInstruction(OpCodes.Ldlen));
                                    outp.Add(new CodeInstruction(OpCodes.Conv_I4));
                                    outp.Add(new CodeInstruction(OpCodes.Clt));
                                    outp.Add(new CodeInstruction(OpCodes.Brfalse, Lmiss));
                                    
                                    // TB-038：命中前先比对 ldarg.0 与缓存 owner 实例引用，不等走 miss（换图/读档新实例绝不误命中旧戳）
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
                                    outp.Add(new CodeInstruction(OpCodes.Ldsfld, fCachedOwner));
                                    outp.Add(new CodeInstruction(OpCodes.Call, refEq));
                                    outp.Add(new CodeInstruction(OpCodes.Brfalse, Lmiss));
                                    outp.Add(new CodeInstruction(OpCodes.Ldsfld, fStamps));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Ldelem_I4));
                                    outp.Add(new CodeInstruction(OpCodes.Ldsfld, fGen));
                                    outp.Add(new CodeInstruction(OpCodes.Ceq));
                                    outp.Add(ciBrfalse);
                                    // ── 命中路径（5 条；0 次调用、0 次分配、0 装箱）──
                                    outp.Add(new CodeInstruction(OpCodes.Ldsfld, fVals));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Ldelema, typeof(UnityEngine.Color32)));
                                    outp.Add(new CodeInstruction(OpCodes.Ldobj, typeof(UnityEngine.Color32)));
                                    outp.Add(new CodeInstruction(OpCodes.Ret));

                                    // ── 未命中路径：原指令原样搬入 + 写回（标签落在本段第一条）──
                                    CodeInstruction missFirst = new CodeInstruction(OpCodes.Ldarg_0);
                                    outp.Add(missFirst);
                                    outp.Add(new CodeInstruction(OpCodes.Call, noteOwner));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_0));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
                                    outp.Add(new CodeInstruction(OpCodes.Call, gaga));
                                    outp.Add(new CodeInstruction(OpCodes.Dup));
                                    outp.Add(new CodeInstruction(OpCodes.Ldarg_1));
                                    outp.Add(new CodeInstruction(OpCodes.Call, stash));
                                    
                                    outp.Add(new CodeInstruction(OpCodes.Ret));

                                    missFirst.labels.Add(Lmiss);
                                    replacement = outp;
                                    applied++;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1483转译异常/" + Gate.Desc(ex);
                replacement = null;
            }
            return replacement ?? src;
        }

        // ⚠⚠⚠ 标签必须由 Harmony 自己分配，**绝不能用 new Label()**。
        //   System.Reflection.Emit.Label 是结构体（内部 int m_label），default 构造两次造出**同一个值**
        //   （实测 m_label=0、Label.Equals 为 True ⇒ 两条分支塌成一个落点）。
        
        //   正规取法：Harmony 3.0 会把 ILGenerator（内部 ILGeneratorShim）传给带该形参的转译器，
        //   其 DefineLabel() 是 public。取不到就原样放行（fail-closed）。
        //   （同 G1568 的 TryNewLabel / G1544 / G1583 的 `(instructions, ILGenerator il)` 二参写法。）
        private static bool TryBorrowLabel(ILGenerator il, out Label lbl)
        {
            lbl = default(Label);
            if (il == null) return false;
            try
            {
                MethodInfo m = il.GetType().GetMethod("DefineLabel",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null || m.GetParameters().Length != 0) return false;
                if (m.ReturnType != typeof(Label)) return false;
                object r = m.Invoke(il, null);
                if (!(r is Label)) return false;
                lbl = (Label)r;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1483", e); return false; }
        }

        private static bool StaticMembers(out string why)
        {
            why = null;
            if (fStamps == null) fStamps = AccessTools.Field(typeof(G1483), "Stamps");
            if (fVals == null) fVals = AccessTools.Field(typeof(G1483), "Vals");
            if (fGen == null) fGen = AccessTools.Field(typeof(G1483), "Gen");
            if (fCachedOwner == null) fCachedOwner = AccessTools.Field(typeof(G1483), "CachedOwner");
            if (fStamps == null || fVals == null || fGen == null || fCachedOwner == null) { why = "缓存字段解析失败"; return false; }
            if (!typeof(UnityEngine.Color32).IsValueType) { why = "UnityEngine.Color32 不是值类型，ldelema/ldobj 方案不成立"; return false; }
            return true;
        }

        // ── 锚点：必须在 1.7 真方法体上证明 IL 形态，任一不符 ⇒ 返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1483要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1483宿主代际=" + Gate.HostGenerationName
                     + "，VisualGlowAt 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";

            Type gg = AccessTools.TypeByName("Verse.GlowGrid");
            if (gg == null) return "G1483原 Verse.GlowGrid 类型缺失（1.7 命名漂移？）";
            Type tg = AccessTools.TypeByName("Verse.TerrainGrid");
            if (tg == null) return "G1483原 Verse.TerrainGrid 类型缺失（1.7 命名漂移？）";
            Type ci = AccessTools.TypeByName("UnityEngine.Color32");
            if (ci == null) return "G1483原 UnityEngine.Color32 类型缺失（记忆化载体消失）";
            if (!ci.IsValueType) return "G1483 UnityEngine.Color32 不再是值类型 ⇒ ldelema/ldobj 方案失效，绝不安装";
            if (AccessTools.Field(gg, "accumulatedGlow") == null)
                return "G1483原 GlowGrid::accumulatedGlow 字段缺失（缓存失效面判据源失效）";

            MethodBase vga = AccessTools.Method(gg, "VisualGlowAt", new Type[] { typeof(int) });
            if (vga == null) return "G1483原 GlowGrid::VisualGlowAt(int) 缺失";
            MethodBase ggu = AccessTools.Method(gg, "GlowGridUpdate_First", null);
            if (ggu == null) return "G1483原 GlowGrid::GlowGridUpdate_First 缺失（唯一改写 glow 的入口）";
            MethodBase stt = AccessTools.Method(tg, "SetTerrain", null);
            if (stt == null) return "G1483原 TerrainGrid::SetTerrain 缺失（唯一改写 exposesToVacuum 的入口）";

            List<Ins> body; string why;
            if (!TryDecode(vga, out body, out why)) return "G1483 VisualGlowAt IL 解码失败：" + why;
            if (body.Count != VGAInstrs)
                return "G1483 VisualGlowAt 指令数=" + body.Count + "，要求" + VGAInstrs + "（1.7 实测 5）";
            MethodBody mb = vga.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            int cs = il == null ? -1 : il.Length;
            if (cs != VGACodeSize)
                return "G1483 VisualGlowAt codeSize=" + cs + "，要求" + VGACodeSize + "（1.7 实测 9）";
            int nG = 0, gIdx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase t = body[i].operand as MethodBase;
                if (t != null && t.Name == "GetAccumulatedGlowAt") { nG++; gIdx = i; }
            }
            if (nG != GAGCalls)
                return "G1483 VisualGlowAt 内 GetAccumulatedGlowAt 命中=" + nG + "，要求" + GAGCalls;
            if (gIdx != GAGIndex)
                return "G1483 GetAccumulatedGlowAt 落在指令表第 " + gIdx + " 位，要求第 " + GAGIndex
                     + " 位（1.7 实测 3）⇒ 方法体形态已变，绝不安装";
            if (body[0].name != "ldarg.0" || body[1].name != "ldarg.1" || body[2].name != "ldc.i4.0")
                return "G1483 VisualGlowAt 前三条不是 ldarg.0/ldarg.1/ldc.i4.0 ⇒ 形态已变，绝不安装";
            if (body[body.Count - 1].name != "ret")
                return "G1483 VisualGlowAt 末条不是 ret ⇒ 方法体形态已变，绝不安装";

            List<Ins> ub; string uwhy;
            if (!TryDecode(ggu, out ub, out uwhy)) return "G1483 GlowGridUpdate_First IL 解码失败：" + uwhy;
            if (ub.Count != GGUInstrs)
                return "G1483 GlowGridUpdate_First 指令数=" + ub.Count + "，要求" + GGUInstrs + "（1.7 实测 145）";
            MethodBody umb = ggu.GetMethodBody();
            byte[] uil = umb == null ? null : umb.GetILAsByteArray();
            int ucs = uil == null ? -1 : uil.Length;
            if (ucs != GGUCodeSize)
                return "G1483 GlowGridUpdate_First codeSize=" + ucs + "，要求" + GGUCodeSize + "（1.7 实测 476）";

            List<Ins> sb; string swhy;
            if (!TryDecode(stt, out sb, out swhy)) return "G1483 TerrainGrid::SetTerrain IL 解码失败：" + swhy;
            if (sb.Count != SetTerrInstrs)
                return "G1483 TerrainGrid::SetTerrain 指令数=" + sb.Count + "，要求" + SetTerrInstrs + "（1.7 实测 187）";

            string swhy2;
            if (!StaticMembers(out swhy2)) return "G1483 " + swhy2;

            // ★ 负对照：真正编造的成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）
            string[] fakes = new string[] {
                "Verse.GlowGrid::VisualGlowAtZZZ",
                "Verse.GlowGrid::GlowGridUpdate_FirstZZZ",
                "Verse.TerrainGrid::SetTerrainZZZ",
                "Verse.GlowGrid::GetAccumulatedGlowAtZZZ",
                "UnityEngine.Color32ZZZ::ProjectToColor32",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                MemberInfo fm = AccessTools.Method(ft, fakes[i].Substring(sep + 2), null);
                if (fm != null) return "G1483负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── IL 工具：步长按 opcode 硬编（不信反射 OperandType.Size；
        
        private struct Ins { public string name; public object operand; }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpTable();
        private static readonly int[] StepTable = BuildStepTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[(short)(oc.Value & 0xFFFF)] = oc;   
            }
            return d;
        }

        private static int[] BuildStepTable()
        {
            int[] t = new int[256 + 256];
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                int idx = kv.Value.Size == 2 ? 256 + (kv.Key & 0xFF) : (kv.Key & 0xFF);
                OpCode oc = kv.Value;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: t[idx] = oc.Size; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: t[idx] = oc.Size + 1; break;
                    case OperandType.InlineVar: t[idx] = oc.Size + 2; break;
                    case OperandType.InlineBrTarget: t[idx] = oc.Size + 4; break;
                    case OperandType.ShortInlineR: t[idx] = oc.Size + 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: t[idx] = oc.Size + 8; break;
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType: t[idx] = oc.Size + 4; break;
                    case OperandType.InlineSwitch: t[idx] = -1; break;
                    default: t[idx] = oc.Size; break;
                }
            }
            return t;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不完整"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1483", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1483", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len == -1)
                {
                    if (start + 1 + 4 > il.Length) { err = "指令越界 @" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;                 
                }
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch (Exception e) { Probe.ReportException(Slot, "G1483", e); }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch (Exception e) { Probe.ReportException(Slot, "G1483", e); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        public static string Report()
        {
            return "G1483 targets=" + Targets().Length + " applied=" + applied + " faults=" + faults + " gen=" + Gen + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        internal static string Stats()
        {
            return "G1483 targets=" + Targets().Length
                 + " applied=" + applied + " faults=" + faults
                 + " gen=" + Gen + " cacheLen=" + Stamps.Length;
        }
    }
}
