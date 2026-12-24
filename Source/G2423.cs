// G2423 · 拖拽高亮逐格 Graphics.DrawMesh 改实例化合批（DrawMeshInstanced）

// 合同：G2423.D9.5.drag-highlight-instanced.v1
//
// ══ 一、覆盖条目段 ══

//   「DesignatorUtility.RenderHighlightOverSelectableCells 对 dragCells 中每格单独调用
//     Graphics.DrawMesh（plane10+DragHighlightCellMat），无 DrawMeshInstanced 合批
//     —— GenDraw.DrawFieldEdges 已示范 instancingMatrices+DrawMeshInstanced 单次提交路径
//     但高亮未用，MeshPool.plane10 复用避免网格分配但提交侧仍逐格」
//   ⚠ 同一段成本**没有**被别的维度条目点名 ⇒ 本模块只有这一条 key 写进覆盖条目段。
//
// ══ 二、R1（看路径，不看方法名）══
//   该成本**只**发生在「拖拽/放置高亮把已选格提交给 GPU」这一条路径上。
//   1.7 IL 实读证明该路径的**唯一**承载方法体是
//   `Verse.DesignatorUtility::RenderHighlightOverSelectableCells(Designator, List<IntVec3>)`：


//     —— 方法体里**再无别的提交点**；`Verse.DrawBatch::DrawMesh` **不在**这条路径上（见第五节第③项）。

//     ⇒ 逐格提交发生在「每帧重建 tmpHighlightCells 之后」的那一次 RenderHighlight 上。
//   出口侧（全程序集静态边普查，5 处，全部经 DesignatorUtility 这一具名方法体）：
//     Verse.Designator_Cells::RenderHighlight / RimWorld.Designator_PaintFloor::RenderHighlight /
//     RimWorld.Designator_RemoveFloorPaint::RenderHighlight / RimWorld.Designator_RemovePaint::RenderHighlight /
//     RimWorld.Designator_Build::RenderHighlight
//   ⇒ 挂这一个方法体 = 覆盖这条路径的**全部**提交点（逐格 ⇒ 合批），无遗漏入口。
//

//   ① Verse.DesignationDragger::DraggerOnGUI()
//      —— 条目原文用它承载「每帧 2~3 次 DrawNumberOnMap 测量」。**本模块不覆盖**（见第六节）。
//   ② Verse.DesignatorUtility::RenderHighlightOverSelectableCells(...)
//      —— **已消**：本模块的唯一靶；逐格 Graphics.DrawMesh ⇒ 1 次 DrawMeshInstanced（每 1023 格一批）。
//   ③ Verse.GenDraw::DrawFieldEdges(...)
//      —— 条目原文写明「DrawFieldEdges 用 DrawMeshInstanced 的**对照实现**」
//        ⇒ 它是**对照/示范实现**，条目原文未对它主张任何可消除成本 ⇒ 不计入本条目标成本。
//   ④ Verse.DesignationDragger::DraggerUpdate()
//      —— **已消**（它调 RenderHighlight 的那条路径）：该帧的 N 次逐格提交变成 ⌈N/1023⌉ 次合批提交。
//   ⑤ Verse.Widgets::DrawNumberOnMap(Vector2, Int32, Color)
//      —— 条目原文对它主张的成本是「内部每次构建 GUIStyle 与 GenText.LabelSettings 及字符串装箱绘制」。
//        **1.7 IL 实读：该主张在 1.7 上不成立**（见第六节第②项）⇒ 1.7 上该路径**没有可消除的浪费**
//        （残余成本 = Text.CalcSize 文本测量 + GUI 绘制 = 「把数字画到地图上」这个功能本体）。
//   ⑥ Verse.DrawBatch::DrawMesh()
//      —— **点名清单瑕疵**：该路径提交用的是 `UnityEngine.Graphics::DrawMesh/5`，
//        全程序集 `Verse.DrawBatch::DrawMesh` 的 7 个调用方是 Graphic_Fleck::DrawFleck 与
//        OverlayDrawer::Render* 系列，**与拖拽高亮无关**（见第五节第③项）。
//        ⚠ 不拿点名清单的瑕疵去否定真实成本：本模块**不据此否定该缺陷**，
//          真实的逐格提交成本照消（它在 ② 里被消掉了）。
//   ⇒ 结论：1.7 上**真实存在**的、可消除的目标成本 = ②④（逐格提交风暴）⇒ 本模块全部覆盖。
//     ①⑤ 的残余是功能本体/不可消除部分（第六节逐条写明），③⑥ 不是成本点。
//     ⚠ 按 **部分覆盖禁令**：R2 是「点名 N 条路径逐条消除」，
//       本条 6 条里 ①⑤ 两条**没有**被本机制消除 ⇒ **本条目记为尚未完全覆盖**（模块列照填 G2423），
//       不得记「已修复」。原因与 1.7 IL 证据见第六节。
//

//   `Verse.DesignatorUtility::RenderHighlightOverSelectableCells(Designator designator, List<IntVec3> dragCells)`














//   ⇒ 提交参数逐字确定：mesh = MeshPool.plane10，position = cell.ToVector3Shifted() 且 y 改为
//     Altitudes.AltitudeFor(AltitudeLayer.MetaOverlays)，rotation = Quaternion.identity，

//   ⚠ 原版用的是 `Graphics.DrawMesh/5` = **(Mesh, Vector3, Quaternion, Material, Int32)** 那个重载
//     （不是 Matrix4x4 那个）⇒ 其内部矩阵等价于 Matrix4x4.TRS(pos, rot, Vector3.one)，
//     本模块用同一条公式构造实例矩阵 ⇒ **逐格矩阵逐位相同**。
//
// ══ 五、唯一偏差点 / 行为差异面（逐字，供对照）══
//   ① **像素无差异**：同一 mesh、同一 material、同一逐格矩阵、同一 layer 0、同一 submesh 0；
//      DrawMeshInstanced 与 DrawMesh 的其余默认参数一致（castShadows=On / receiveShadows=true /


//      Material）的 `enableInstancing` 标志被置为 true。Unity 要求 instanced 提交必须开该标志；
//      该标志只**允许**instanced 提交，**不改变**该材质在其它 Graphics.DrawMesh 路径上的渲染结果。
//      ⚠ 若该材质的着色器不支持 instancing：`Material.enableInstancing` 写回读数仍为 false
//        （Unity 不接受该值）⇒ 本模块**自动回落到原版逐格提交**（像素完全不变），
//        并且**在写之前**先用反射读 `UnityEngine.Shader::supportsInstancing`（真实 UnityEngine 有、
//        UnityStubs 没有 ⇒ 必须反射）预判，避免 Unity 打出一条 error 日志。
//   ③ **第三方 mod 交互面**：若某 mod hook 了 `UnityEngine.Graphics::DrawMesh` 以统计/后处理拖拽高亮，
//      合批后它**不再被逐格触发**（只会被 DrawMeshInstanced 取代）⇒ 该 mod 的计数会变。
//      这是**唯一**一处对第三方可见的差异面，已在此逐字登记。
//
// ══ 六、为什么本条目记为尚未完全覆盖而不是「已修复」（部分覆盖禁令）══
//   ① 路径 ①⑤（DraggerOnGUI → Widgets::DrawNumberOnMap）**没有被本机制消除**，且**不能**被消除：







//        ⇒ **条目原文主张的「每次构建 GUIStyle 与 GenText.LabelSettings 及字符串装箱绘制」在 1.7 上不存在**

//        残余成本 = CalcSize 测量 + GUI 绘制 = 「把拖拽长宽/面积数字画到地图上」这个**功能本体**；
//        删掉它 = 删掉玩家可见功能（属高严重度的行为差异，不在本模块范围）。
//        ⇒ 该路径在 1.7 上**没有可消除的浪费**，不构成需要机制去消除的目标成本；
//          但按部分覆盖判据的字面表述（「机制必须逐条消除」），本模块确实**没有**对它做任何事。
//   ② 因此按部分覆盖判据：**不得记「已修复」**，记为**尚未完全覆盖**，**模块列照填 G2423**。
//   ③ 本模块自身是**真机制、真收益**（N 次 draw call ⇒ ⌈N/1023⌉ 次），不是占位。
//
// ══ 七、R3 安全阀（必须写进合同首句 —— 部分覆盖规则 R3）══
//   安全阀：① 拖拽格数 < 8 时**不**走实例化（8 次以下逐格提交本就更便宜）⇒ 原样放行；
//            ② 材质/网格为空 ⇒ 原样放行；③ 材质着色器不支持 instancing（supportsInstancing=false
//              或 enableInstancing 写回读数=false）⇒ **自动回落**原版逐格提交；
//            ④ 任何异常 ⇒ catch 内 **return true** 原样放行（原版逐格提交照跑，像素不变）。
//            ⑤ 本模块**不含**任何时间窗/节奏门/计数门 ⇒ 与 1.7 的 tick/帧节奏常量完全解耦，
//               不存在「窗口 < 节奏导致一次都不触发」的空转。
//   R4 生效性闸：机制不含时间窗口；触发条件「拖拽高亮提交了一批格」由

//   与 1.7 的 tick 节奏常量解耦，不需要「窗口 > 节奏」的证明。
//
// ══ 八、补丁形态分类 ══
//   本模块的前缀在命中时**写 __result 并 return false**（跳原体、自己提交）⇒ 是**主动改写型**，
//   ⇒ `Core.Passive()` 对本模块应判 **False**（这正是期望分类）。
//   ⚠ 实测（coreclr 反射读**产物 dll**）：`Gate.Passive(prefixes) = False`，
//     与按 Core.cs:954 判据**本地逐字复算**的结果一致 ⇒ 分类符合设计。
//   ⚠ 但**归因要写准**（第一版判词曾写错，已按实测订正）：本类**有** .cctor

//     ⇒ `Passive` 的第一道判据 `DeclaringType.TypeInitializer != null ⇒ return false` **直接短路**。
//     ⇒ 分类结论（False）**正确**，但**不是**来自「无 .cctor 后由方法体判据得出」。
//     除 ContractDescription 外，本类其余静态成员一律**不给初值**（惰性构建），
//     刻意不引入**额外**的静态写入面（缓存 / 计数 / pending 全部惰性建）。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G2423", "拖拽高亮逐格 Graphics.DrawMesh 改实例化合批（DrawMeshInstanced）", 2, HostGen.V17)]
    public static class G2423
    {
        public static ModuleState State;
        private const int Slot = 332;
        public const string ContractId = "G2423.D9.5.drag-highlight-instanced.v1";

        public static string ContractDescription =
            "本模块消除的成本\n" +
            "点名清单中「拖拽高亮逐格 Graphics.DrawMesh、无实例化合批、大拖拽每帧数千 draw call」这一段成本。\n" +
            "1.7 IL 实读钉死：Verse.DesignatorUtility::RenderHighlightOverSelectableCells（codeSize=87 / insns=29，\n" +
            "  public static）的整个方法体就是 foreach(dragCells){ ToVector3Shifted → Altitudes.AltitudeFor(MetaOverlays)\n" +
            "  → Graphics.DrawMesh(MeshPool.plane10, pos, Quaternion.identity, DragHighlightCellMat, 0) }，\n" +
            "  其中 DrawMesh 调用**恰好 1 处**、plane10 字段读**恰好 1 处**、DragHighlightCellMat 字段读**恰好 1 处**。\n" +
            "  ⇒ 逐格提交风暴的承载方法体唯一且已知；全程序集 5 个调用方（Designator_Cells / Designator_PaintFloor /\n" +
            "    Designator_RemoveFloorPaint / Designator_RemovePaint / Designator_Build 的 RenderHighlight）全部经它。\n" +
            "机制：把这批格子的矩阵装进 Matrix4x4[]，用 Graphics.DrawMeshInstanced 每 1023 格一批一次提交。\n" +
            "  逐格矩阵 = Matrix4x4.TRS(ToVector3Shifted() 且 y=AltitudeFor(MetaOverlays), Quaternion.identity, Vector3.one)，\n" +
            "  与原版 DrawMesh(Mesh,Vector3,Quaternion,Material,Int32) 内部所用矩阵**逐位相同** ⇒ 像素无差异。\n" +
            "安全阀：格数 < 8 不走实例化（原样放行）；材质/网格为空原样放行；材质着色器不支持 instancing\n" +
            "  （反射读 Shader::supportsInstancing，或 Material.enableInstancing 写回读数为 false）⇒ 自动回落原版逐格提交；\n" +
            "  任何异常 ⇒ catch 内 return true 原样放行。\n" +
            "  ⚠ 本机制不含任何时间窗/节奏门/计数门 ⇒ 与 1.7 的 tick/帧节奏常量解耦，不存在空转。\n" +
            "覆盖条目：这一段成本没有被别的维度条目涉及，本模块只此一条。\n" +
            "⚠ 覆盖边界（部分覆盖 ⇒ 本条目记为尚未完全覆盖，模块列照填 G2423）：\n" +
            "  ① 路径 Verse.DesignationDragger::DraggerOnGUI → Verse.Widgets::DrawNumberOnMap 未被本机制消除，\n" +
            "     且 1.7 IL 实读证明其**残余成本是功能本体**（Text.CalcSize 文本测量 + GUI 绘制），\n" +
            "     而条目原文主张的「每次构建 GUIStyle 与 GenText.LabelSettings 及字符串装箱绘制」在 1.7 上**不存在**\n" +
            "     （DrawNumberOnMap 全 40 条指令里没有任何 GUIStyle/LabelSettings 的 newobj，字符串走 ToStringCached，\n" +
            "       唯一 newobj 是 UnityEngine.Rect（值类型，无堆分配））⇒ 删掉它等于删掉玩家可见的拖拽尺寸数字 ⇒ 属高严重度的行为差异，不做。\n" +
            "  ② 路径 Verse.GenDraw::DrawFieldEdges 是条目原文【证据】写明的「对照实现」，条目原文未对它主张成本 ⇒ 不是成本点。\n" +
            "  ③ 路径 Verse.DrawBatch::DrawMesh 是**点名清单瑕疵**：该路径提交用的是 UnityEngine.Graphics::DrawMesh/5，\n" +
            "     全程序集 Verse.DrawBatch::DrawMesh 的 7 个调用方是 Graphic_Fleck::DrawFleck 与 OverlayDrawer::Render* 系列，\n" +
            "     与拖拽高亮无关。⚠ 不据此否定该缺陷 —— 真实的逐格提交成本照消（见「覆盖条目」段）。\n" +
            "  ⇒ 真实可消除的目标成本（逐格提交风暴）已被本模块全部消除，但 6 条里 ① 未被机制消除\n" +
            "    ⇒ 按部分覆盖判据不得记「已修复」，记为尚未完全覆盖。\n" +
            "⚠ 行为差异面（逐字）：① 像素无差异（同 mesh/同 material/同逐格矩阵/同 layer 0/同 submesh 0，\n" +
            "   其余默认参数 castShadows=On / receiveShadows=true / lightProbeUsage=BlendProbes 也一致）；\n" +
            "   ② 唯一可观察状态改动 = Verse.DesignatorUtility.DragHighlightCellMat 的 enableInstancing 被置 true\n" +
            "      （Unity 要求 instanced 提交必须开该标志；该标志只**允许**instanced 提交，不改变该材质其它路径的渲染）；\n" +
            "      若着色器不支持 instancing，写回读数为 false ⇒ 自动回落原版逐格提交，像素完全不变；\n" +
            "   ③ 第三方 mod 交互面：若某 mod hook 了 UnityEngine.Graphics::DrawMesh 来统计/后处理拖拽高亮，\n" +
            "      合批后它不再被逐格触发（该 mod 的计数会变）—— 这是唯一一处对第三方可见的差异。\n" +
            "补丁目标：Verse.DesignatorUtility::RenderHighlightOverSelectableCells（prefix 命中自己提交并 return false；\n" +
            "      未命中/守卫不过/异常一律 return true 原样放行）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2423.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        // ── 反射解析（静态成员一律不给初值 ⇒ 不生成 .cctor）──
        private static Type tDesignatorUtility, tShader;
        private static MethodBase mRenderCells;
        private static PropertyInfo pSupportsInstancing;
        private static bool resolved;

        // ── 计数（静态成员不给初值）──
        private static long batched, drawCalls, cellsDrawn, skipped, faults;

        // ── 1023 长的分块窗口（惰性建 ⇒ 无 .cctor）──
        private static Matrix4x4[] chunk;

        // ── 安全阀常量（const 是编译期字面量，不产生 .cctor）──
        private const int MinCells = 8;      // 少于这么多格，逐格提交本就更便宜 ⇒ 不走实例化
        private const int MaxBatch = 1023;    // Unity DrawMeshInstanced 单次提交上限

        public static MethodBase[] Targets()
        {
            Resolve();
            return mRenderCells != null ? new MethodBase[] { mRenderCells } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tDesignatorUtility = AccessTools.TypeByName("Verse.DesignatorUtility");
                if (tDesignatorUtility != null)
                {
                    mRenderCells = AccessTools.Method(tDesignatorUtility, "RenderHighlightOverSelectableCells",
                                                     new Type[] { typeof(Designator), typeof(List<IntVec3>) }, null);
                }
                tShader = AccessTools.TypeByName("UnityEngine.Shader");
                if (tShader != null)
                {
                    // ⚠ UnityStubs 里**没有** Shader::supportsInstancing（只有 isSupported/passCount/…），
                    //   真实 UnityEngine 才有 ⇒ 必须反射取，不能写编译期引用。
                    try { pSupportsInstancing = tShader.GetProperty("supportsInstancing", BindingFlags.Public | BindingFlags.Instance); }
                    catch (Exception) { pSupportsInstancing = null; }
                }
            }
            catch (Exception)
            {
                mRenderCells = null;
            }
        }

        /// <summary>
        /// 命中 ⇒ 自己用 DrawMeshInstanced 提交并 **return false**（跳原体的逐格 DrawMesh）。
        /// 未命中 / 守卫不过 / 任何异常 ⇒ **return true**（原版逐格提交照跑，像素完全不变）。
        /// ⚠ 前缀极性：命中 = 自己干活 + return false；未命中/守卫/catch = return true。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // ⚠ 用 __args 取实参，不按参数名注入：1.7 一旦改名，按名注入会静默拿到 null。
                if (__args == null || __args.Length != 2) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<IntVec3> cells = __args[1] as List<IntVec3>;
                if (cells == null || cells.Count < MinCells) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Material mat = DesignatorUtility.DragHighlightCellMat;
                if (mat == null) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Mesh mesh = MeshPool.plane10;
                if (mesh == null) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!EnsureInstancing(mat)) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int n = cells.Count;
                Matrix4x4[] mats = new Matrix4x4[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = cells[i].ToVector3Shifted();
                    p.y = Altitudes.AltitudeFor(AltitudeLayer.MetaOverlays);
                    mats[i] = Matrix4x4.TRS(p, Quaternion.identity, Vector3.one);
                }
                if (chunk == null) chunk = new Matrix4x4[MaxBatch];

                int off = 0;
                while (off < n)
                {
                    int c = n - off;
                    if (c > MaxBatch) c = MaxBatch;
                    if (off == 0 && c == n)
                    {
                        Graphics.DrawMeshInstanced(mesh, 0, mat, mats, c);
                    }
                    else
                    {
                        Array.Copy(mats, off, chunk, 0, c);
                        Graphics.DrawMeshInstanced(mesh, 0, mat, chunk, c);
                    }
                    off += c;
                    drawCalls++;
                }
                batched++;
                cellsDrawn += n;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;          // fail-safe：原版逐格提交照跑，像素不变
            }
        }

        /// <summary>
        /// 材质能不能走 instanced 提交。
        /// ⚠ 判据链：① 反射读 Shader::supportsInstancing（真实 UnityEngine 有，UnityStubs 没有）
        ///   —— false ⇒ 着色器根本没有 instancing 变体，**不写** enableInstancing（避免 Unity 打 error 日志）；
        ///   ② 写 Material.enableInstancing = true 后**读回**：false ⇒ Unity 没接受（着色器不支持）⇒ 不可用。
        /// </summary>
        private static bool EnsureInstancing(Material mat)
        {
            if (pSupportsInstancing != null)
            {
                try
                {
                    object sup = pSupportsInstancing.GetValue(mat.shader, null);
                    if (sup is bool && !(bool)sup) return false;
                }
                catch (Exception) { /* 读不到就退回读回判据 */ }
            }
            bool already;
            try { already = mat.enableInstancing; }
            catch (Exception) { return false; }
            if (already) return true;
            try { mat.enableInstancing = true; }
            catch (Exception) { return false; }
            try { return mat.enableInstancing; }
            catch (Exception) { return false; }
        }

        // ── 锚点断言 ────────────────────────────────────────────────
        
        private const int RenderCellsInsns = 29;
        private const int RenderCellsDrawMeshCalls = 1;
        private const int RenderCellsPlane10Loads = 1;
        private const int RenderCellsMatLoads = 1;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2423要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2423宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tDesignatorUtility == null) return "G2423原 Verse.DesignatorUtility 类型解析不到";
            if (mRenderCells == null) return "G2423原 Verse.DesignatorUtility::RenderHighlightOverSelectableCells 解析不到";

            // 锚点①：靶方法形态
            if (!mRenderCells.IsStatic) return "G2423锚点①失败：RenderHighlightOverSelectableCells 不再是 static";
            ParameterInfo[] ps = mRenderCells.GetParameters();
            if (ps.Length != 2) return "G2423锚点①失败：参数数=" + ps.Length + "，要求 2";
            if (ps[0].ParameterType != typeof(Designator)) return "G2423锚点①失败：参数0类型=" + ps[0].ParameterType.FullName;
            if (ps[1].ParameterType != typeof(List<IntVec3>)) return "G2423锚点①失败：参数1类型=" + ps[1].ParameterType.FullName;
            MethodInfo mi = mRenderCells as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G2423锚点①失败：返回值类型变了";
            if (mRenderCells.Module == null || mRenderCells.Module.Name != "Assembly-CSharp.dll")
                return "G2423锚点①失败：靶方法所属模块是 " + (mRenderCells.Module == null ? "(null)" : mRenderCells.Module.Name);

            // 锚点②：方法体指令数指纹
            int n = InsnCount(mRenderCells);
            if (n != RenderCellsInsns)
                return "G2423锚点②失败：RenderHighlightOverSelectableCells 指令数=" + n + "，要求 " + RenderCellsInsns;

            // 锚点③：**恰好 1 处**逐格 DrawMesh / plane10 读 / 材质读（缺一即成本结构已变）
            int nDraw = CountCall(mRenderCells, "UnityEngine.Graphics", "DrawMesh", 5);
            if (nDraw != RenderCellsDrawMeshCalls)
                return "G2423锚点③失败：方法体内 Graphics::DrawMesh/5 调用数=" + nDraw + "，要求 " + RenderCellsDrawMeshCalls;
            int nPlane = CountFieldLoad(mRenderCells, "Verse.MeshPool", "plane10");
            if (nPlane != RenderCellsPlane10Loads)
                return "G2423锚点③失败：plane10 字段读数=" + nPlane + "，要求 " + RenderCellsPlane10Loads;
            int nMat = CountFieldLoad(mRenderCells, "Verse.DesignatorUtility", "DragHighlightCellMat");
            if (nMat != RenderCellsMatLoads)
                return "G2423锚点③失败：DragHighlightCellMat 字段读数=" + nMat + "，要求 " + RenderCellsMatLoads;

            // 锚点④：必须**没有**任何 DrawMeshInstanced（若原版自己已合批 ⇒ 本模块无意义且会重复提交）
            int nInst = CountCall(mRenderCells, "UnityEngine.Graphics", "DrawMeshInstanced", 5);
            if (nInst != 0)
                return "G2423锚点④失败：原版方法体内已出现 DrawMeshInstanced 调用（=" + nInst + "），本模块会重复提交";

            // 负对照：编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("Verse.DesignatorUtilityZZZ2423") != null)
                return "G2423负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(tDesignatorUtility, "RenderHighlightOverSelectableCellsZZZ2423",
                                  new Type[] { typeof(Designator), typeof(List<IntVec3>) }, null) != null)
                return "G2423负对照失败：编造方法名竟然解析到了（判据空转）";
            if (AccessTools.Method(tDesignatorUtility, "RenderHighlightOverSelectableCells",
                                  new Type[] { typeof(Designator), typeof(List<Thing>) }, null) != null)
                return "G2423负对照失败：List<Thing> 参数的重载竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        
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
            if (nCall == 0 || nNull != 0) return -1;
            return n;
        }

        
        private static int CountFieldLoad(MethodBase m, string typeName, string fieldName)
        {
            List<CodeInstruction> il = Insns(m);
            if (il == null) return -1;
            int n = 0, nAny = 0, nNull = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldsfld) continue;
                nAny++;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null) { nNull++; continue; }
                if (fi.Name != fieldName) continue;
                if (!TypeMatches(fi.DeclaringType, typeName)) continue;
                n++;
            }
            if (nAny == 0 || nNull != 0) return -1;
            return n;
        }

        /// <summary>声明类型匹配。⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2423_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2423 合批批次=" + batched + " 提交调用=" + drawCalls + " 覆盖格数=" + cellsDrawn + " 放行原版=" + skipped + " 故障=" + faults + " targets=" + Targets().Length + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2423 合批批次=" + batched + "  提交调用=" + drawCalls + "  覆盖格数=" + cellsDrawn +
                   "  放行原版=" + skipped + "  故障=" + faults + "  targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "batched=" + batched + " drawCalls=" + drawCalls + " cells=" + cellsDrawn +
                   " skipped=" + skipped + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
