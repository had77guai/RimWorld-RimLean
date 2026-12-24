using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    
    //       因 G2256 与本模块针对同一方法 CalculateTotalRequiredHeight、消除同一段行高双算、守卫重叠，
    //       按同一机制去重原则并入本模块；G2256 已转为退役壳。
    //       两项优化目标都仍是部分覆盖，合并不改变任何一项的最终状态。
    
    
    //
    
    //   （覆盖判据：缺一条即部分覆盖，不得记为已修复；已先行核对，
    
    //   ⇒ 两条子句都计入目标成本）。详见 ContractDescription「覆盖条目」段。
    //
    // 本模块消除的成本：RecacheIfDirty 的一个脏周期内，**同一行的高度被算两遍**：
    //   RecacheRowHeights() 先对每行调 CalculateRowHeight 并把结果存进 cachedRowHeights；
    //   紧接着 CalculateTotalRequiredHeight() 又对同一批 pawn 逐行调一次 CalculateRowHeight。
    //   而 CalculateRowHeight 内部每次都先 get_Columns() 做一次全量可见列重建 ⇒
    //   **第二遍不是「多算一遍高度」，而是把整条列重建成本再付一次**。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 解码器自证读数：全程序集 resolvableTypes=16221 scanned=73647 decodedOK=72665 与基线逐字相符）：
    //
    
    
    
    //     IL[ 8] call   RecacheColumns()
    
    
    
    
    
    
    
    //
    
    //     IL[ 1] cachedRowHeights.Clear()
    
    
    
    //
    
    //     IL[ 1] call CalculateHeaderHeight()                        ★ 头高在本周期已被算过一次，这里又算一遍
    
    
    
    //
    
    //     IL[ 3] call get_Columns()                                   ★ 每次调用一次全量列重建
    
    
    //
    //   ⚠ 全程序集静态 call 普查（分母 scanned=73647 / decodedOK=72665，负对照编造名精确 0）：
    //     CalculateRowHeight/1          callSites=**2** ⇒ RecacheRowHeights、CalculateTotalRequiredHeight
    
    
    
    //                                   get_PawnsListForReading / get_Size / PawnTableOnGUI）
    //   ⇒ 「第 1 遍」与「第 2 遍」之间**只隔着 CalculateHeaderHeight()**，
    //     而它只读列（get_Columns + GetMinHeaderHeight），不改列可见性、不改 pawn、不写任何字段
    //     ⇒ 第 2 遍的输入与第 1 遍逐位相同 ⇒ 第 2 遍是**纯冗余**，不是「重新求值」。
    //
    // 机制：**只短路第二遍的 CalculateRowHeight，让原体自己继续跑**。
    //   RecacheRowHeights 后缀   —— 记录本周期的行高快照（cachedPawns / cachedRowHeights 的**实例引用** + 行数）
    //   CalculateTotalRequiredHeight 前缀 —— 复核快照仍然新鲜（引用未换、行数未变）后**武装**第二遍短路
    //   CalculateTotalRequiredHeight 后缀 —— 解除武装
    //   CalculateRowHeight 前缀  —— 武装中且游标未越界 ⇒ 回填快照值 + return false（跳原体）
    //
    // ⚠ **刻意不重写 CalculateTotalRequiredHeight 的求和逻辑**：原体照跑，
    //   `CalculateHeaderHeight()` 仍由原体调用、求和仍由原体做。本模块**只**让
    //   「第二次调用同一个 pawn 的 CalculateRowHeight」返回它在本周期刚算出的那个值。
    //   这是本实现的最小干预原则：改判定，不改算法。
    //
    // 为什么与原版逐位一致：CalculateRowHeight 是 (列集合, pawn) 的**纯度量函数**（IL 只有
    //   get_Columns + GetMinCellHeight + Mathf.Max，无写、无随机数、无日志、无副作用）。
    //   同一周期内列集合与 pawn 都没变 ⇒ 快照值 ≡ 重算值。
    //
    // fail-closed 设计：游标一旦越界（行数对不上等），**立刻解除武装并让剩余调用跑原体**
    //   ⇒ 最坏情况退化成「第一遍真算 + 第二遍真算」＝ 原版行为，不会算错值。
    //
    
    //   ① CalculateRowHeight(Pawn)   —— **已消除第 2 遍的 N 次调用**（第 1 遍保留，它是数据来源）
    //   ② RecacheRowHeights()        —— 已消除（它促成的第 2 遍不再发生）
    //   ③ CalculateTotalRequiredHeight() —— 已消除其内部的逐行重算（求和与头高仍由原体算，逐位不变）
    //   ④ RecacheColumnWidths()       —— **未覆盖**：该条目的第二个子句「Gap/RemainingSpace 纯布局占位列
    //      照常参与 RecacheColumnWidths 三阶段分配与 Columns 可见性求值」不由本模块消除
    //      （把它们排除出分配会改变列宽结果 ⇒ 行为差异面明确 ⇒ 不做）。
    //   ⇒ 4 条路径中 3 条被消除、1 条（RecacheColumnWidths 的占位列子句）仍有真实成本
    
    //   （G2252 另外消掉了本条的一部分 Columns 重建成本，但那不构成对本条第 4 项的覆盖。）
    //
    // R3 安全阀：① Gate.CanUse(State) 不成立 ⇒ 一律回原版并计 bypassed；
    //   ② 任何异常 ⇒ faults++ + Gate.Block + **return true 回原版**
    //     （⛔ catch 里绝不 return false：一次异常不得把行高永久钉死成过期值）；
    //   ③ Validate 十项锚点任一不符 ⇒ Gate.Block，永不安装；
    //   ④ Targets() 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics()，绝不静默返回空数组。
    // R4 生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏一次都不触发」。
    //   触发条件与游戏节奏完全解耦：只要 RecacheIfDirty 走到脏周期，本模块每周期必然省下第二遍。
    
    [LeanModule("G2253", "PawnTable 行高双算：第二遍逐行 CalculateRowHeight 复用本周期行高快照", 2, HostGen.V17), HarmonyPatch]
    public static class G2253
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针四槽：Slot=264（对应模块清单行号），带门打点见 PrefixRowHeight。
        private const int Slot = 264;
        public const string ContractId = "G2253.D9.4.rowheight-second-pass.v1";

        /// 运行时降级门入口：绑定模块状态。
        public static void Bind(ModuleState state) { State = state; }

        // ── 运行期诊断计数 ────────────────────────────────────────────────
        private static long served;     // 第二遍中被快照短路掉的 CalculateRowHeight 调用数
        private static long fellBack;   // 游标越界 / 快照失效后回原体的调用数（fail-closed 计数）
        private static long armed_;     // CalculateTotalRequiredHeight 成功武装的次数
        private static long bypassed;   // Gate 降级放行次数
        private static long faults;     // 异常次数
        private static string targetsFault;

        // ── 周期与快照 ────────────────────────────────────────────────────
        private static int epochDepth;                 // RecacheIfDirty 调用深度
        private static PawnTable snapOwner;            // 快照归属的表实例
        private static List<Pawn> snapPawns;           // 第 1 遍当时的 cachedPawns **实例引用**
        private static List<float> snapHeights;        // 第 1 遍当时的 cachedRowHeights **实例引用**
        private static int snapCount;
        private static bool armed;                     // 当前是否处于「第 2 遍」
        private static int cursor;                     // 第 2 遍的游标

        private static FieldInfo fCachedPawns;
        private static FieldInfo fCachedRowHeights;

        public static MethodBase[] Resolved;

        public const string ContractDescription =
            "本模块消除该性能条目目标成本中的**一半**\n" +
            "  RecacheIfDirty 的一个脏周期内，同一行高度被算两遍 ——\n" +
            "  RecacheRowHeights 对每行调 CalculateRowHeight 并存入 cachedRowHeights，\n" +
            "  紧接着 CalculateTotalRequiredHeight 又对同一批 pawn 逐行调一次 CalculateRowHeight；\n" +
            "  而 CalculateRowHeight 每次都先 get_Columns 做一次**全量可见列重建**\n" +
            "  ⇒ 第二遍不是多算一遍高度，而是把整条列重建成本再付一次。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  RecacheIfDirty codeSize=77 insns=28\n" +
            "    IL[1] ldfld dirty / IL[3] ret / IL[6] dirty=false / IL[8] RecacheColumns /\n" +
            "    IL[10] RecachePawns / IL[12] RecacheRowHeights ★第1遍 / IL[15] CalculateHeaderHeight /\n" +
            "    IL[19] CalculateTotalRequiredHeight ★第2遍 / IL[22] RecacheSize / IL[24] RecacheColumnWidths\n" +
            "  RecacheRowHeights cs=63：IL[13] CalculateRowHeight → IL[14] cachedRowHeights.Add\n" +
            "  CalculateTotalRequiredHeight cs=52：IL[1] CalculateHeaderHeight（头高也已双算）\n" +
            "                                   IL[12] CalculateRowHeight / IL[13] add\n" +
            "  CalculateRowHeight(Pawn) cs=58：IL[3] get_Columns / IL[14] GetMinCellHeight / IL[16] Mathf.Max\n" +
            "                                   ⇒ **纯度量函数**，无写、无随机数、无日志、无副作用\n" +
            "  全程序集静态 call 普查（负对照编造名精确 0）\n" +
            "    CalculateRowHeight/1 callSites=**2**（RecacheRowHeights、CalculateTotalRequiredHeight）\n" +
            "    CalculateTotalRequiredHeight callSites=**1**（只有 RecacheIfDirty）\n" +
            "    RecacheRowHeights        callSites=**1**（只有 RecacheIfDirty）\n" +
            "  ⇒ 两遍之间只隔着 CalculateHeaderHeight，它只读列、不改可见性、不写字段\n" +
            "    ⇒ 第 2 遍输入与第 1 遍逐位相同 ⇒ 第 2 遍是**纯冗余**。\n" +
            "改什么：**只短路第二遍的 CalculateRowHeight**，原体照跑 ——\n" +
            "  · RecacheRowHeights 后缀记录行高快照（cachedPawns / cachedRowHeights 的实例引用 + 行数）\n" +
            "  · CalculateTotalRequiredHeight 前缀复核快照新鲜（引用未换、行数未变）后武装\n" +
            "  · CalculateRowHeight 前缀在武装中回填快照值并 return false\n" +
            "  · CalculateTotalRequiredHeight 后缀解除武装\n" +
            "  ⚠ 刻意**不重写求和逻辑**：CalculateHeaderHeight 仍由原体调用、求和仍由原体做。\n" +
            "     改判定不改算法，是最小干预原则。\n" +
            "fail-closed：游标一旦越界立刻解除武装、剩余调用跑原体\n" +
            "  ⇒ 最坏退化成「第1遍真算 + 第2遍真算」＝ 原版行为，**不会算错值**。\n" +
            "覆盖条目（逐路径交代 —— 点名 4 条 + 1 子句，本模块 **3/5，部分覆盖**）\n" +
            "  ① CalculateRowHeight(Pawn)      —— 已消除**第 2 遍**的 N 次调用（第 1 遍保留，它是数据来源）\n" +
            "  ② RecacheRowHeights           —— 已消除（其促成的第 2 遍不再发生）\n" +
            "  ③ CalculateTotalRequiredHeight—— 已消除其内部逐行重算（求和与头高仍由原体算，逐位不变）\n" +
            "  ④ RecacheColumnWidths          —— **未覆盖**：该条目第二子句「Gap/RemainingSpace 纯布局占位列\n" +
            "     照常参与三阶段列宽分配与 Columns 可见性求值」不由本模块消除。\n" +
            "     把占位列排除出分配会**改变列宽结果**（玩家可见的列宽布局变化）⇒ 行为差异面明确 ⇒ 不做。\n" +
            "  ⑤ 头高双算（CalculateHeaderHeight 在周期里被调 2 次）—— 本模块**顺带**观察到，\n" +
            "     但**未**消除（它在 RecacheIfDirty 与 CalculateTotalRequiredHeight 两处，\n" +
            "     前者必须算、后者必须用同一个值才等价，跨方法复用需要额外缓存与失效判据，故本模块不做）。\n" +
            "  ⇒ **部分覆盖 ⇒ 仍未完全消除，不得记为已修复**（模块已建 ≠ 条目已修复）。\n" +
            "  ⚠ G2252 另外消掉了本条的一部分 Columns 重建成本，但那不构成对本条 ④ 的覆盖。\n" +
            "  · 另一性能条目 —— **本模块同时承载**，**部分覆盖，仍未完全消除**。\n" +
            "    该条点名 13 个成员，其中「行高双算」这一段与上一条点名的是**同一段成本**\n" +
            "    （RecacheRowHeights 算第 1 遍、CalculateTotalRequiredHeight 再算第 2 遍）。\n" +
            "    原由 G2256 承载，因二者**针对同一方法 + 消除同一成本 + 守卫重叠**且并存会使本模块静默半失效，\n" +
            "    已按机制去重原则把该条目 **并入本模块**（2026-10-19 合并决定），\n" +
            "    G2256 已转退役壳（零挂载）。该条其余 10 条点名**未覆盖**，逐条清单见\n" +
            "    G2256.cs 顶部的历史原文存档。\n" +
            "覆盖边界（硬性要求：不许缩功能消冲突 ⇒ 同目标方法重叠必须逐对给出互斥保证）\n" +
            "  · 对 1、2（同一目标 RecacheIfDirty / SetDirty，由 G2252 + 本模块共同挂载）⇒ 判机制正交\n" +
            "      (1) 私有静态字段**零重叠** —— G2252 用 depth/stack 记忆，本模块用\n" +
            "          snapOwner/snapPawns/snapHeights/snapCount/armed/cursor；任一方都不读对方的字段；\n" +
            "      (2) 挂载点时序不同层 —— G2252 在 RecacheIfDirty 入口 depth++、出口 depth--；\n" +
            "          本模块在 RecacheRowHeights **后缀**记快照、在 CalculateTotalRequiredHeight **前缀**武装、\n" +
            "          **后缀**解除武装 ⇒ 同一次 RecacheIfDirty 里是「G2252 记列缓存 → 本模块记行高快照」，\n" +
            "          各自独立生效，互不读对方状态；\n" +
            "      (3) SetDirty 上 **G2252 在后缀清自己的列缓存**（更保守），**本模块不挂 SetDirty**\n" +
            "          （靠快照新鲜度校验自动失效）⇒ 无竞争；\n" +
            "      (4) 任一方 fail-closed（守卫不过 / 异常 / Validate Block）时都是 return true 放行原版\n" +
            "          ⇒ **最坏退化成「另一个仍生效 + 原始成本」，不会算错值**。\n" +
            "      这两处已逐对评估并登记。\n" +
            "  · 对 3（原 G2256 同一目标 CalculateTotalRequiredHeight）⇒ 判机制实质重复 ⇒ 已合并，\n" +
            "      G2256 退役；本条即保留下来的那个。因本模块只改 CalculateRowHeight 的返回值、\n" +
            "      **不重写求和逻辑**，故原体的 CalculateHeaderHeight 调用与逐位求和照跑 ⇒ 被合并掉的\n" +
            "      那一半成本（跳过整个求和体）由本模块的「第 2 遍短路」等价覆盖，不丢收益。\n" +
            "R3 安全阀：Gate.CanUse 不成立 ⇒ 回原版计 bypassed；任何异常 ⇒ faults++ + Gate.Block\n" +
            "  + **return true 回原版**（⛔ catch 里绝不 return false：一次异常不得把行高永久钉死）；\n" +
            "  Validate 十项锚点任一不符 ⇒ Gate.Block 永不安装；Targets 解析异常 ⇒ 记 faults 并暴露。\n" +
            "R4 生效性闸：本模块**不引入时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏一次都不触发」。\n" +
            "  触发条件与游戏节奏完全解耦：只要 RecacheIfDirty 进入脏周期，每周期必然省下第二遍。\n" +
            "  节奏由 RecacheIfDirty 的 dirty 布尔位驱动（1.7 实读 IL[1-3]），锚点⑥断言其仍在。\n" +
            "先查重（⚠ 2026-10-19 订正：本段原写「Source 下无任何模块挂在 RimWorld.PawnTable 上」，\n" +
            "  那句**当时为真、现在为假** —— G2252 与本模块挂在同一目标上，且原 G2256 也是）\n" +
            "  G2252 挂载点为 get_Columns / RecacheIfDirty / PawnTableOnGUI / SetDirty，消「列重建」；\n" +
            "  本模块消「行高第二遍」；二者在 RecacheIfDirty / SetDirty 上有交叠但**机制正交**\n" +
            "  （depth 计数与快照互不干扰），逐对互斥保证见上方「覆盖边界」段。\n" +
            "  原 G2256 同挂 CalculateTotalRequiredHeight 且机制实质重复，已合并并退役。\n" +
            "以上为静态说明，运行期收益未在实机验证。";

        // ── Targets ───────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolved = null;
            targetsFault = null;
            try
            {
                Type tPt = typeof(PawnTable);
                MethodInfo mDirtyIf = PickBySig(tPt, "RecacheIfDirty", 0, typeof(void));
                MethodInfo mRowH = PickBySig(tPt, "RecacheRowHeights", 0, typeof(void));
                MethodInfo mTotal = PickBySig(tPt, "CalculateTotalRequiredHeight", 0, typeof(float));
                MethodInfo mRowHeight = PickBySig(tPt, "CalculateRowHeight", 1, typeof(float));
                MethodInfo mSetDirty = PickBySig(tPt, "SetDirty", 0, typeof(void));
                List<MethodBase> got = new List<MethodBase>();
                if (mDirtyIf != null) got.Add(mDirtyIf);
                if (mRowH != null) got.Add(mRowH);
                if (mTotal != null) got.Add(mTotal);
                if (mRowHeight != null) got.Add(mRowHeight);
                if (mSetDirty != null) got.Add(mSetDirty);
                if (got.Count != 5)
                {
                    targetsFault = "PawnTable 上五个挂载点只解析到 " + got.Count + " 个（要求 5）：" +
                                  "RecacheIfDirty/RecacheRowHeights/CalculateTotalRequiredHeight/CalculateRowHeight/SetDirty";
                    Resolved = new MethodBase[0];
                    return Resolved;
                }
                Resolved = got.ToArray();
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Resolved = new MethodBase[0];
            }
            return Resolved;
        }

        private static void DropSnapshot()
        {
            snapOwner = null;
            snapPawns = null;
            snapHeights = null;
            snapCount = 0;
            armed = false;
            cursor = 0;
        }

        // ── 周期窗口 ──────────────────────────────────────────────────────
        [HarmonyPatch(typeof(PawnTable), "RecacheIfDirty")]
        [HarmonyPrefix]
        private static void PrefixEpoch() { epochDepth++; }

        // 关窗改挂 Finalizer（finally 语义）——原体抛异常时 Postfix 不跑，
        //   epochDepth 只能靠 Finalizer 配平（原 PostfixEpoch 递减在异常路径被跳过 ⇒ 深度泄漏不归零）。
        //   只在 Finalizer 关窗、Postfix 不再递减，避免成功路径双减。原样回传 __exception ⇒ 异常照原样抛出，不吞。
        [HarmonyPatch(typeof(PawnTable), "RecacheIfDirty")]
        [HarmonyFinalizer]
        private static Exception FinalizerEpoch(Exception __exception)
        {
            try
            {
                epochDepth--;
                if (epochDepth <= 0) { epochDepth = 0; DropSnapshot(); }
            }
            catch (Exception e) { faults++; try { Gate.Block(State, "G2253.epoch-close/" + Gate.Desc(e)); } catch { } }
            return __exception;
        }

        [HarmonyPatch(typeof(PawnTable), "SetDirty")]
        [HarmonyPostfix]
        private static void PostfixSetDirty() { DropSnapshot(); }

        // ── 第 1 遍结束：记录行高快照 ─────────────────────────────────────
        [HarmonyPatch(typeof(PawnTable), "RecacheRowHeights")]
        [HarmonyPostfix]
        private static void PostfixRecacheRowHeights(PawnTable __instance)
        {
            try
            {
                if (State == null || !Gate.CanUse(State)) { DropSnapshot(); return; }
                if (__instance == null || epochDepth <= 0) { DropSnapshot(); return; }
                if (fCachedPawns == null)
                {
                    fCachedPawns = AccessTools.Field(typeof(PawnTable), "cachedPawns");
                    if (fCachedPawns == null) { DropSnapshot(); return; }
                }
                if (fCachedRowHeights == null)
                {
                    fCachedRowHeights = AccessTools.Field(typeof(PawnTable), "cachedRowHeights");
                    if (fCachedRowHeights == null) { DropSnapshot(); return; }
                }
                List<Pawn> pawns = fCachedPawns.GetValue(__instance) as List<Pawn>;
                List<float> heights = fCachedRowHeights.GetValue(__instance) as List<float>;
                // 行数必须严丝合缝：对不上就不快照（fail-closed ⇒ 退化成原版行为）
                if (pawns == null || heights == null || heights.Count != pawns.Count)
                { DropSnapshot(); return; }
                snapOwner = __instance;
                snapPawns = pawns;
                snapHeights = heights;
                snapCount = pawns.Count;
            }
            catch (Exception e)
            {
                faults++;
                DropSnapshot();
                try { Gate.Block(State, "G2253.rowheight-snapshot/" + Gate.Desc(e)); } catch { }
            }
        }

        // ── 第 2 遍：武装 ─────────────────────────────────────────────────
        // ⚠ 前缀**返回 true 继续跑原体** —— 求和与 CalculateHeaderHeight 都仍由原体完成。
        [HarmonyPatch(typeof(PawnTable), "CalculateTotalRequiredHeight")]
        [HarmonyPrefix]
        private static void PrefixTotal(PawnTable __instance)
        {
            try
            {
                armed = false;
                cursor = 0;
                if (State == null || !Gate.CanUse(State)) { bypassed++; return; }
                if (__instance == null || epochDepth <= 0) return;          // 不在周期内 ⇒ 不短路
                if (snapOwner != __instance || snapPawns == null || snapHeights == null) return;

                // ★ 复核「快照仍然新鲜」：两个 List 的**实例引用**都必须还是当前字段值，
                
                //   ⇒ 引用一变就说明 pawn 集合被换过，快照作废。
                List<Pawn> livePawns = fCachedPawns.GetValue(__instance) as List<Pawn>;
                List<float> liveHeights = fCachedRowHeights.GetValue(__instance) as List<float>;
                if (!ReferenceEquals(livePawns, snapPawns)) return;
                if (!ReferenceEquals(liveHeights, snapHeights)) return;
                if (livePawns.Count != snapCount || liveHeights.Count != snapCount) return;

                armed = true;
                cursor = 0;
                armed_++;
            }
            catch (Exception e)
            {
                faults++;
                armed = false;
                try { Gate.Block(State, "G2253.arm/" + Gate.Desc(e)); } catch { }
            }
        }

        [HarmonyPatch(typeof(PawnTable), "CalculateTotalRequiredHeight")]
        [HarmonyPostfix]
        private static void PostfixTotal() { armed = false; cursor = 0; }

        // 原体抛异常时 Postfix 不跑：Finalizer 复位武装态，避免旧快照被下一周期误读。
        [HarmonyPatch(typeof(PawnTable), "CalculateTotalRequiredHeight")]
        [HarmonyFinalizer]
        private static Exception FinalizerTotal(Exception __exception)
        {
            if (__exception != null) DropSnapshot();
            return __exception;
        }

        // ── 本体：第二遍短路 ─────────────────────────────────────────────
        // ⚠ 极性：命中 = 写 __result + **return false**（跳原体）；
        //   守卫 / 未武装 / 游标越界 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把行高永久钉死成过期值（表格会画错高度）。
        [HarmonyPatch(typeof(PawnTable), "CalculateRowHeight")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool PrefixRowHeight(PawnTable __instance, ref float __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!armed) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 第 1 遍 / 周期外 ⇒ 原样
                if (snapOwner != __instance || snapHeights == null) { if (meter) ModuleProbe.Miss(Slot); armed = false; return true; }
                if (cursor < 0 || cursor >= snapCount)
                {
                    // 游标越界 ⇒ fail-closed：解除武装，剩余调用全部跑原体。
                    // 最坏情况 = 原版行为（第1遍真算 + 第2遍真算），绝不会算错值。
                    armed = false;
                    fellBack++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                __result = snapHeights[cursor];
                cursor++;
                served++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;      // 跳原体：同一个 pawn 在本周期刚算过的同一个值
            }
            catch (Exception e)
            {
                faults++;
                armed = false;
                try { Gate.Block(State, "G2253.rowheight-hit/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        // ── Validate：十项形状锚点 ────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2253要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2253宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tPt = typeof(PawnTable);
            if (tPt == null) return "G2253 RimWorld.PawnTable 类型解析不到";

            MethodInfo mDirtyIf = PickBySig(tPt, "RecacheIfDirty", 0, typeof(void));
            MethodInfo mRowH = PickBySig(tPt, "RecacheRowHeights", 0, typeof(void));
            MethodInfo mTotal = PickBySig(tPt, "CalculateTotalRequiredHeight", 0, typeof(float));
            MethodInfo mRowHeight = PickBySig(tPt, "CalculateRowHeight", 1, typeof(float));
            if (mDirtyIf == null) return "G2253锚点①失败：PawnTable::RecacheIfDirty() 取不到";
            if (mRowH == null) return "G2253锚点①失败：PawnTable::RecacheRowHeights() 取不到";
            if (mTotal == null) return "G2253锚点①失败：PawnTable::CalculateTotalRequiredHeight() 取不到";
            if (mRowHeight == null) return "G2253锚点①失败：PawnTable::CalculateRowHeight(Pawn) 取不到";
            if (PickBySig(tPt, "SetDirty", 0, typeof(void)) == null)
                return "G2253锚点①失败：PawnTable::SetDirty() 取不到";

            // 锚点②：两个缓存字段仍在且类型未变（快照机制完全建立在它们之上）
            FieldInfo fP = AccessTools.Field(tPt, "cachedPawns");
            if (fP == null) return "G2253锚点②a失败：PawnTable::cachedPawns 字段取不到";
            if (fP.FieldType != typeof(List<Pawn>))
                return "G2253锚点②a失败：cachedPawns 字段类型=" + fP.FieldType.FullName + "，要求 List<Pawn>";
            FieldInfo fH = AccessTools.Field(tPt, "cachedRowHeights");
            if (fH == null) return "G2253锚点②b失败：PawnTable::cachedRowHeights 字段取不到";
            if (fH.FieldType != typeof(List<float>))
                return "G2253锚点②b失败：cachedRowHeights 字段类型=" + fH.FieldType.FullName + "，要求 List<float>";

            List<DecodedInsn> dirtyBody, rowHeightsBody, totalBody, rowBody;
            string why;
            if (!TryDecode(mDirtyIf, out dirtyBody, out why)) return "G2253 RecacheIfDirty IL 解码失败：" + why;
            if (!TryDecode(mRowH, out rowHeightsBody, out why)) return "G2253 RecacheRowHeights IL 解码失败：" + why;
            if (!TryDecode(mTotal, out totalBody, out why)) return "G2253 CalculateTotalRequiredHeight IL 解码失败：" + why;
            if (!TryDecode(mRowHeight, out rowBody, out why)) return "G2253 CalculateRowHeight IL 解码失败：" + why;

            // 锚点③：★ 周期形状 —— RecacheRowHeights 与 CalculateTotalRequiredHeight 各恰好一次，
            //   且**前者必须在前**。顺序反了则「第一遍已填缓存」的前提不成立。
            int iRow = IndexOfMethod(dirtyBody, "RimWorld.PawnTable", "RecacheRowHeights");
            int iTot = IndexOfMethod(dirtyBody, "RimWorld.PawnTable", "CalculateTotalRequiredHeight");
            int iHdr = IndexOfMethod(dirtyBody, "RimWorld.PawnTable", "CalculateHeaderHeight");
            if (iRow < 0) return "G2253锚点③a失败：RecacheIfDirty 内找不到 RecacheRowHeights 调用";
            if (iTot < 0) return "G2253锚点③b失败：RecacheIfDirty 内找不到 CalculateTotalRequiredHeight 调用";
            if (!(iRow < iHdr && iHdr < iTot))
                return "G2253锚点③c失败：RecacheIfDirty 内指令序不符 RecacheRowHeights[" + iRow +
                       "] < CalculateHeaderHeight[" + iHdr + "] < CalculateTotalRequiredHeight[" + iTot +
                       "] —— 两遍的先后关系已变，本模块的「第1遍填缓存、第2遍复用」前提不成立，拒绝安装";

            // 锚点④：R4 节奏门 —— dirty 布尔门仍在
            if (CountFieldAccess(dirtyBody, "RimWorld.PawnTable", "dirty") < 2)
                return "G2253锚点④失败：RecacheIfDirty 内 dirty 字段访问数 < 2 —— " +
                       "「未脏直接返回 / 置脏位」的节奏门形态已变，拒绝安装";

            // 锚点⑤：★ 第 1 遍的产出确实落进 cachedRowHeights
            if (CountMethodFullName(rowHeightsBody, "RimWorld.PawnTable", "CalculateRowHeight") != 1)
                return "G2253锚点⑤a失败：RecacheRowHeights 内 CalculateRowHeight 调用数≠1";
            if (CountFieldAccess(rowHeightsBody, "RimWorld.PawnTable", "cachedRowHeights") < 2)
                return "G2253锚点⑤b失败：RecacheRowHeights 内 cachedRowHeights 字段访问数 < 2 —— " +
                       "第1遍的结果不再写入该列表，快照无来源，拒绝安装";

            // 锚点⑥：★ 第 2 遍内部形态 —— 恰好一次 CalculateRowHeight，且头高先算
            if (CountMethodFullName(totalBody, "RimWorld.PawnTable", "CalculateRowHeight") != 1)
                return "G2253锚点⑥a失败：CalculateTotalRequiredHeight 内 CalculateRowHeight 调用数≠1 —— " +
                       "「第二遍逐行重算」形态已变，无冗余可消，拒绝安装";
            int tHdr = IndexOfMethod(totalBody, "RimWorld.PawnTable", "CalculateHeaderHeight");
            int tRow = IndexOfMethod(totalBody, "RimWorld.PawnTable", "CalculateRowHeight");
            if (tHdr < 0 || !(tHdr < tRow))
                return "G2253锚点⑥b失败：CalculateTotalRequiredHeight 内 CalculateHeaderHeight[" + tHdr +
                       "] 未在 CalculateRowHeight[" + tRow + "] 之前 —— 头高/行高顺序已变，拒绝安装";

            // 锚点⑦：★ CalculateRowHeight 是**纯度量**（这是快照可复用的根本理由）
            if (CountMethodFullName(rowBody, "RimWorld.PawnTable", "get_Columns") != 1)
                return "G2253锚点⑦a失败：CalculateRowHeight 内 get_Columns 调用数≠1";
            if (CountMethodFullName(rowBody, "RimWorld.PawnColumnWorker", "GetMinCellHeight") != 1)
                return "G2253锚点⑦b失败：CalculateRowHeight 内 GetMinCellHeight 调用数≠1";
            
            int nNewObj = CountOpcode(rowBody, "newobj");
            int nStfld = CountOpcodeKind(rowBody, "stfld");
            int nStfldAny = CountOpcodePrefix(rowBody, "stfld");
            if (nNewObj > 0 || nStfldAny > 0)
                return "G2253锚点⑦c失败：CalculateRowHeight 内出现 newobj×" + nNewObj + " / stfld×" + nStfldAny +
                       " —— 该方法**不再是纯度量**，快照复用不再可证等价，拒绝安装";
            if (CountMethodFullName(rowBody, "Verse.Rand", "Chance") > 0)
                return "G2253锚点⑦d失败：CalculateRowHeight 内出现 Verse.Rand::Chance —— 含随机数，拒绝安装";

            // 锚点⑧：★ 正对照 —— 同一批方法体里已知非零的调用必须读得出来
            if (CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "RecacheColumns") < 1)
                return "G2253锚点⑧（正对照）失败：RecacheIfDirty 内读不到 RecacheColumns —— 判定为解码器缺陷";
            if (CountMethodFullName(rowBody, "RimWorld.PawnTable", "get_Columns") < 1)
                return "G2253锚点⑧（正对照）失败：CalculateRowHeight 内读不到 get_Columns —— 判定为解码器缺陷";

            // 锚点⑨：★ 负对照 —— 编造名必须精确为 0
            int neg1 = CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "FabricatedDirtyG2253");
            int neg2 = CountMethodFullName(rowBody, "RimWorld.PawnTable", "FabricatedRowG2253");
            if (neg1 != 0) return "G2253锚点⑨（负对照）异常：RecacheIfDirty 内编造名命中=" + neg1 + " ≠ 0";
            if (neg2 != 0) return "G2253锚点⑨（负对照）异常：CalculateRowHeight 内编造名命中=" + neg2 + " ≠ 0";

            // 锚点⑩：非虚 ⇒ 不可能有 override ⇒ 挂本体即覆盖全部调用面
            if (mRowHeight.IsVirtual)
                return "G2253锚点⑩失败：CalculateRowHeight 变成 virtual 了（1.7 实测 IsVirtual=False）";
            if (mTotal.IsVirtual)
                return "G2253锚点⑩失败：CalculateTotalRequiredHeight 变成 virtual 了（1.7 实测 IsVirtual=False）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(PawnTable));
        }

        public static void Clear()
        {
            served = fellBack = armed_ = bypassed = faults = 0;
            targetsFault = null;
            epochDepth = 0;
            fCachedPawns = null;
            fCachedRowHeights = null;
            DropSnapshot();
            Resolved = null;
        }

        public static string Diagnostics()
        {
            return "G2253 第二遍短路=" + served +
                "｜fail-closed回原体=" + fellBack +
                "｜武装次数=" + armed_ +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜周期深=" + epochDepth +
                "｜快照行数=" + snapCount +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2253 第二遍命中=" + served + "｜failClosed=" + fellBack + "｜武装=" + armed_
                + "｜降级=" + bypassed + "｜故障=" + faults
                + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 反射小工具 ────────────────────────────────────────────────────
        private static IEnumerable<MethodInfo> AllMethods(Type t)
        {
            return t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        }

        private static MethodInfo PickBySig(Type t, string name, int argc, Type ret)
        {
            if (t == null) return null;
            foreach (MethodInfo mi in AllMethods(t))
            {
                if (mi.Name != name) continue;
                if (mi.GetParameters().Length != argc) continue;
                if (mi.ReturnType != ret) continue;
                return mi;
            }
            return null;
        }

        // ── IL 走步器（与既有模块同形状：反射建表、ushort 掩码消符号扩展、未知即失败不作判负）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2253", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2253", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                    
                    //   取槽号必须走 LocalBuilder / ParameterInfo / byte / sbyte / int 的逐级回退，
                    //   ⛔ 不要写 `operand is int`（恒假 ⇒ 判据静默失效）。
                    case OperandType.ShortInlineVar: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); } catch (Exception e) { err = "string 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "field 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "method 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "type 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "tok 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineSig:
                        try { ci.operand = mod.ResolveSignature(BitConverter.ToInt32(ilb, opnd)); }
                        catch (Exception e) { err = "sig 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    default: err = "未处理的 OperandType " + ot + " @" + start; return false;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度（" + i + " vs " + ilb.Length + "）"; return false; }
            result = list;
            return true;
        }

        private static int CountMethodFullName(List<DecodedInsn> body, string typeFull, string name)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode.OperandType != OperandType.InlineMethod) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != name) continue;
                if (mb.DeclaringType == null) continue;
                if (mb.DeclaringType.FullName != typeFull) continue;
                n++;
            }
            return n;
        }

        private static int IndexOfMethod(List<DecodedInsn> body, string typeFull, string name)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode.OperandType != OperandType.InlineMethod) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != name) continue;
                if (mb.DeclaringType == null) continue;
                if (mb.DeclaringType.FullName != typeFull) continue;
                return i;
            }
            return -1;
        }

        private static int CountFieldAccess(List<DecodedInsn> body, string typeFull, string fieldName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode.OperandType != OperandType.InlineField) continue;
                FieldInfo fi = body[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.Name != fieldName) continue;
                if (fi.DeclaringType == null) continue;
                if (fi.DeclaringType.FullName != typeFull) continue;
                n++;
            }
            return n;
        }

        private static int CountOpcode(List<DecodedInsn> body, string name)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode.Name == name) n++;
            return n;
        }

        private static int CountOpcodeKind(List<DecodedInsn> body, string name) { return CountOpcode(body, name); }

        
        private static int CountOpcodePrefix(List<DecodedInsn> body, string prefix)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode.Name.StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }
    }
}
