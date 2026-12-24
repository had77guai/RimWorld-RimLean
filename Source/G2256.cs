// G2256 · PawnTable 行高双算消除：CalculateTotalRequiredHeight 复用 cachedRowHeights

// 合同：G2256.D9.4.pawntable-rowheight-reuse.v1
//
// ══════════════════════════════════════════════════════════════════════

//   本模块**已退役，零挂载，不提供任何优化**。
//
//   退役理由（机制实质重复 ⇒ 合并）：
//     本模块与 G2253 挂在**同一个方法** RimWorld.PawnTable::CalculateTotalRequiredHeight 上，

//     CalculateTotalRequiredHeight 再算第 2 遍」这一段行高双算）；二者的守卫也高度重叠
//     （本模块核 cachedRowHeights.Count == cachedPawns.Count，G2253 核快照新鲜度，同一份判断）。
//     二者同时装上时，本模块的前缀会先 `return false` 跳掉整个方法体
//     ⇒ G2253 的前缀/后缀**一次都不执行** ⇒ G2253 静默半失效而仪表仍显示「已挂载」。
//     保留 G2253：它只改 `CalculateRowHeight` 的返回值、**不改求和算法**（符合
//     「改判定，不改算法」的最小干预原则），fail-closed 面更小（游标越界即解除武装）。

//


//
//   停用方式（沿用既有退役壳写法）：`Targets()` 返 `new MethodBase[0]`（空数组
//     空数组 ⇒ 不装）⇒ 运行期零挂载；`Validate()` 返退役原因 ⇒ 运行期表里可见
//     `BLOCK: …已退役…`，**不静默**。⛔ 文件未删、未移、未改名（禁删/禁移/禁改名），

//     删行会让其后所有行整体前移 ⇒ 掩码静默错位）。
//

//     仅作历史机制说明 —— 它描述的机制**现在不成立**，不构成运行期行为。原实现的可执行形态见

// ══════════════════════════════════════════════════════════════════════
//
// ── 以下为退役前的历史原文（逐字保留，机制已不成立）──
//

// 「PawnTable仅在SetDirty后RecacheIfDirty执行RecachePawns（pawnsGetter全量拉取→LabelSortFunction
//   LINQ OrderBy→SortStable列排序→PrimarySortFunction二次LINQ）、RecacheRowHeights（每行每列
//   GetMinCellHeight）、CalculateTotalRequiredHeight（**每行重调CalculateRowHeight即重复列循环，
//   与RecacheRowHeights完全重复计算每行高度两遍，不复用cachedRowHeights**）」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll，当场实算）══







//     cachedRowHeights.Clear(); 循环 cachedRowHeights.Add(CalculateRowHeight(cachedPawns[i]))   ← 第 1 遍



//     对每个 Columns[i]： Mathf.Max(acc, Columns[i].Worker.GetMinCellHeight(pawn))
//
// ⇒ 同一次 RecacheIfDirty 内，CalculateRowHeight 对同一批 cachedPawns 被**完整执行两遍**。
//   两遍的列循环完全相同；第 2 遍的逐行高度在 add 进 cachedHeightNoScrollbar 后**被丢弃**
//   （绘制层逐行读的是 cachedRowHeights，见 PawnTableOnGUI 的行循环）。
//   实测断言「完全重复计算每行高度两遍，不复用cachedRowHeights」在 1.7 上**逐条成立**。
//
// ══ 三、机制 ══
// 在 CalculateTotalRequiredHeight 的**入口**插一段前缀：当
//   cachedRowHeights != null 且 cachedRowHeights.Count == cachedPawns.Count
// 时，直接把 cachedRowHeights 求和 + CalculateHeaderHeight() 返回，
// **不再逐行重调 CalculateRowHeight**。
// ⚠ 守卫为什么必须核对 Count 相等：RecacheRowHeights 是在 RecacheIfDirty 里**先于**
//   CalculateTotalRequiredHeight 执行的，正常路径下两者恒等；但本方法是 public 非 virtual，
//   别的调用方可能在表未初始化（cachedRowHeights 为空）或行数不匹配的时点调用它。
//   Count 不相等 ⇒ 一条不改地跑原版方法体（fail-closed，绝不返回错值）。
// ⇒ 消除的是**纯冗余计算**：返回值逐值相同（见「行为差异面」），零副作用。
//
// ══ 四、R2 逐路径点名 ══

//     · RecacheRowHeights 的第 1 遍逐行 CalculateRowHeight：**保留**（它是 cachedRowHeights 的唯一生产者）
//     · CalculateTotalRequiredHeight 的第 2 遍：**消除**（改为求和 cachedRowHeights）
//     · CalculateRowHeight 本身：**不改**（第 1 遍仍在调）
//   ⇒ **未覆盖 10 条**，逐条列于合同「覆盖条目」段。

// ⚠ 已机械核过：该条详述中搜 `除/例外/低频/不计入/除外` 命中 1 处
//   （「成本延迟**而非消除**」的子串误命中）⇒ 不是排除句 ⇒ 按全路径覆盖规则判定。
//
// ══ 五、R4 生效性闸 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它挂在「每次 RecacheIfDirty 走完行高计算之后」
// 这一同步调用面上，与 1.7 的任何节奏常量（15/30/100 tick 等）**完全解耦**
// ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。
//
// ══ 六、退役前的实现要点（已删，仅存档）══
//   · 私有字段（现已随实现一并删除）：
//     tableType / mCalculateTotal / mRecacheRowHeights / mRecacheIfDirty / mRecachePawns
//     / mCalculateRowHeight / mCalculateHeaderHeight / fCachedRowHeights / fCachedPawns
//     / resolved / hitCount / fallbackCount / why / OpTable


//   · 挂载点：CalculateTotalRequiredHeight 的 Harmony Prefix（**非** transpiler）
//   · 极性：命中 = 写 __result + return false；守卫不过 / 取字段失败 / 异常 = 一律 return true
//   · Validate() 四段锚点判据（全部在真程序集上解码，≠期望即返非 null ⇒ Gate Block，永不安装）：
//       ① CalculateTotalRequiredHeight 内 CalculateRowHeight 调用数==1 且 CalculateHeaderHeight==1
//          且指令数==26；
//       ② RecacheRowHeights 内 CalculateRowHeight==1 且 List.Add==1 且 List.Clear==1 且指令数==25；

//          （这是「复用缓存安全」的唯一前提），且指令数==28；
//       ④ CalculateRowHeight 指令数==28；

//     与 3 条负对照（编造成员名必须解析为精确 0）。
//   · ⚠ 形状闸（首编即撞，记录在此以免重建时重踩）：cachedRowHeights 与 cachedPawns
//     **不能**直接比 FieldType —— List<Pawn> 与 List<float> 的 FieldType 永远不等，
//     那样写会让本模块在任何 1.7 上都 Block（判据恒假 = 静默永不安装）。
//     正解：各自取 IsGenericType 且 GetGenericTypeDefinition()==typeof(List<>)，元素类型另核。
//   · ⚠ Harmony 3.0.0.0 的 AccessTools.Method **只有**

//     无参方法传 (type, name, null, null)。
//   · ⚠ 若日后要重建本机制，⛔ 先读 G2253 的合同「覆盖边界」段：两者针对同一方法，
//     重建前必须先证明与 G2253 机制正交，否则应继续合并而不是并存。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G2256", "PawnTable 行高双算消除：总高复用 cachedRowHeights（已退役 2026-10-19）", 2, HostGen.V17)]
    public static class G2256
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针:已退役零挂载,无每调用补丁路径 ⇒ ProbeNoCallPoint,不声明Slot。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G2256.D9.4.pawntable-rowheight-reuse.v1";

        /// <summary>退役原因（单一真源，供 Validate / Diagnostics / Report 共用）。</summary>
        public const string RetirementReason =
            "G2256 已退役 2026-10-19：与 G2253 机制实质重复（同一目标 CalculateTotalRequiredHeight、"
            + "同消行高双算、守卫重叠；并存会使 G2253 静默半失效），已合并进 G2253。"
            + "零挂载、不提供任何优化；相关性能条目已迁往 G2253（仍未完全消除）。"
            + "逐对判读见 G2253 的合同说明";

        public const string ContractDescription =
            "⚠ 退役声明（2026-10-19）：本模块**已退役，零挂载，不提供任何优化**。\n"
            + RetirementReason + "\n"
            + "停用方式：`Targets` 返回空数组（空数组 ⇒ 不装），\n"
            + "`Validate` 返回本退役原因 ⇒ 运行期表可见 `BLOCK: …已退役…`，不静默。\n"
            + "⛔ 文件未删未移未改名，⛔ 模块清单行保留不删（slot 下标 = 清单行号，删行会静默错位）。\n"
            + "本文件顶部的历史原文与 ContractHistory 常量是退役前机制论证的**逐字存档**，\n"
            + "描述的机制**现在不成立**；它们仅作说明，不构成运行期行为。"
            ;

        /// <summary>
        /// 退役前的合同原文，逐字存档。⚠ 它描述的机制**已不成立**，仅作历史机制说明。
        /// （保留为 public ⇒ 不触发 /warnaserror+ 的 CS0414/CS0169 死字段告警。）
        /// </summary>
        public const string ContractHistory =
            "【以下为 2026-10-19 退役前的合同原文，逐字存档，机制已不成立】\n"
            + "本模块消除某性能条目点名的成本中，属于「行高双算」这一段的那一部分：\n"
            + "原报告原文逐字：「CalculateTotalRequiredHeight（每行重调CalculateRowHeight即重复列循环，\n"
            + "与RecacheRowHeights完全重复计算每行高度两遍，不复用cachedRowHeights）」。\n"
            + "机制：CalculateTotalRequiredHeight 入口插一段前缀（Harmony Prefix，不用 transpiler）：\n"
            + "  · 守卫 cachedRowHeights != null 且 cachedRowHeights.Count == cachedPawns.Count；\n"
            + "  · 命中 ⇒ __result = CalculateHeaderHeight() + Σ cachedRowHeights[i]，return false（跳原体）；\n"
            + "  · 不命中（null / 行数不匹配 / 取字段失败 / 异常）⇒ return true，原版方法体一条不改地跑完。\n"
            + "覆盖条目：\n"
            + "  · 该性能条目 —— **部分覆盖，不记为已修复，仍未完全消除**。\n"
            + "    该条点名 13 个成员，本模块只覆盖行高双算这一段（RecacheRowHeights /\n"
            + "    CalculateTotalRequiredHeight / CalculateRowHeight 三个成员的重复列循环），其余 10 条**未覆盖**：\n"
            + "      - pawnsGetter 全量拉取（RecachePawns 里的 AddRange(pawnsGetter.Invoke())）：**未覆盖**；\n"
            + "      - LabelSortFunction 的 LINQ OrderBy 键包装（Pawn.Label 走 LabelNoCount 拼串）：**未覆盖**；\n"
            + "      - SortStable 列排序（sortByColumn.Worker.Compare 逐对 GetValueToCompare）：**未覆盖**；\n"
            + "      - PrimarySortFunction 二次 LINQ（1.7 实测基类实现为恒等 ldarg.1;ret，2 条指令）：**未覆盖**；\n"
            + "      - RecacheColumnWidths 的 DistributeUntilOptimal 多轮迭代（上限 10000 次）：**未覆盖**；\n"
            + "      - MapPawns.RegisterPawn/DeRegisterPawn 的名单变动源：**未覆盖**；\n"
            + "      - MapPawns.DoListChangedNotifications → NotifyAllPawnTables_PawnsChanged 窗口栈广播：**未覆盖**；\n"
            + "      - MainTabWindow_PawnTable.SetDirty 的广播粒度（1.7 实读仅 table.SetDirty() 一条，\n"
            + "        原报告所述 SetInitialSizeAndPosition 重定位在 1.7 上不成立）：**未覆盖**；\n"
            + "      - MainTabWindowUtility.NotifyAllPawnTables_PawnsChanged 遍历含未打开表实例：**未覆盖**；\n"
            + "      - MainTabWindow_PawnTable.CreateTable 的 Activator.CreateInstance 反射构造：**未覆盖**。\n"
            + "    缺十条 ⇒ 部分覆盖。\n"
            + "挂载点：RimWorld.PawnTable::CalculateTotalRequiredHeight()（Harmony Prefix，非 transpiler）。"
            ;

        public static void Bind(ModuleState state) { State = state; }

        // ⚠ 已退役（2026-10-19）。零挂载 ⇒ 运行期零补丁。
        //   ⛔ 这里**不能**留任何带 Harmony 属性的补丁方法：那样容器里仍声明着补丁，
        //     而 Targets() 为空 ⇒ Harmony 推不出目标方法 ⇒ 挂载抛
        //     `Undefined target method for patch method` ⇒ Core.cs 判 Block，
        //     那是「真·挂载失败」而不是「无害零挂载」，两者不可混为一谈。
        public static MethodBase[] Targets()
        {
            return new MethodBase[0];   // 已退役：零挂载
        }

        public static void Install(Harmony harmony)
        {
            // 已退役：绝不挂任何补丁。
        }

        public static string Validate()
        {
            return RetirementReason;
        }

        public static void Clear() { }

        public static string Diagnostics()
        {
            return "G2256 退役：零挂载，机制未生效；D9.4#00090 已迁往 G2253";
        }

        public static string Report()
        {
            return RetirementReason;
        }
    }
}
