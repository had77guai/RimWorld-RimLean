using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：PawnTable.Columns 属性能**清空并重建** List、且对全部 def.columns
    // 逐列求值 PawnColumnWorker.VisibleCurrently；而它在一个重算+绘制周期内被反复访问
    // （早先评估：6~十余处；1.7 实读：静态调用点 8 处 + CalculateRowHeight 每行 1 处 ⇒ 2R 次/周期）。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 本地验证解码器，全程序集 resolvableTypes=16221 scanned=73647 decodedOK=72665 与基线逐字相符）：
    //
    
    
    
    
    
    
    
    
    
    //
    
    
    //     **PawnTable::get_Columns()** ⇒ 可见性判定的**唯一**消费者就是本属性本身。
    //     ⇒ 把本属性的重复求值收敛掉 = 把整条链上重复的可见性判定一并消掉，无旁路。
    //
    //   ⚠ 全程序集静态 call 普查（get_Columns callSites=**8**，全部在 RimWorld.PawnTable 内）：
    //     CalculateHeaderHeight / CalculateRowHeight / DistributeRemainingWidthProportionallyAboveMax
    //     / PawnTableOnGUI / RecacheColumnWidths_DistributeAboveOptimal
    //     / RecacheColumnWidths_DistributeUntilOptimal / RecacheColumnWidths_StartWithMinWidths
    //     / RecacheSize
    //     其中前 7 个的**唯一**上游是 RecacheColumnWidths / RecacheSize / CalculateRowHeight，
    //     而 RecacheColumnWidths 的 callSites=1（RecacheIfDirty）、RecacheIfDirty 的 callSites=5
    //     （get_HeaderHeight / get_HeightNoScrollbar / get_PawnsListForReading / get_Size / PawnTableOnGUI）
    //     ⇒ **本属性的每一个调用点都落在 RecacheIfDirty 或 PawnTableOnGUI 的调用栈内**，无一例外。
    //     这正是本模块「窗口」边界的合法性来源（不是拍脑袋选的窗口）。
    //
    // 机制：**窗口内记忆化**（prefix 命中跳原体 + postfix 捕获 + 深度计数窗口）。
    //   窗口开：RecacheIfDirty 前缀、PawnTableOnGUI 前缀（depth++）
    //   窗口关：二者 Finalizer（finally 语义，depth--，原体抛异常时也必执行）；**depth 归零时立刻丢弃缓存**
    //   ⇒ 缓存**结构上**不可能跨帧存活 ⇒ 跨帧陈旧风险为零，而不是「靠判断躲开的」。
    //   窗口内：首次 get_Columns 跑原体并把返回的 List 存下；此后同实例的访问直接回填 __result 并跳原体。
    //   SetDirty 后缀额外清缓存（比原版更保守：宁可多重算一次，不可回陈旧值）。
    //
    // 为什么这样与原版逐位一致：
    
    //      ① 原版每次返回同一个 List 实例，本模块回填的也是**同一个对象** ⇒ 别名语义、后续 Clear/Add 的可见性完全一致。
    //   ② 窗口内两次访问之间不存在任何会改变可见性判定的用户输入：RecacheIfDirty 是一次
    //      同步调用，中间的 RecacheColumns()（Worker.Recache）已在**首次** Columns 访问之前跑完；
    //      其余步骤只做度量（GetMinCellHeight / GetMinHeaderHeight / 列宽迭代）与排序。
    //   ③ 窗口随最外层调用返回而关闭 ⇒ 不存在「上一帧的可见性集合被这一帧复用」。
    //
    // 为什么不是 transpiler / 不是改原体：设计优先序要求能用 postfix/prefix 精确表达就不用
    // transpiler；本机制一个字节的原版 IL 都不改，只在重复求值处短路。
    //
    
    //   ① PawnTableOnGUI                                  —— 已消除：窗口内 1 次重建（原版亦 1 次，但不再与周期那次重复）
    //   ② RecacheColumnWidths_StartWithMinWidths           —— 已消除（窗口内复用）
    //   ③ RecacheColumnWidths_DistributeUntilOptimal       —— 已消除（其 do-while 内每次迭代都调 Columns）
    //   ④ RecacheColumnWidths_DistributeAboveOptimal       —— 已消除（同上）
    //   ⑤ DistributeRemainingWidthProportionallyAboveMax  —— 已消除（窗口内复用）
    //   ⑥ RecacheSize                                      —— 已消除（窗口内复用）
    //   ⑦ CalculateRowHeight                               —— **本条是乘数**：每行 1 次 × 2R 次/周期 ⇒ 全部消除
    //   ⑧ RecacheRowHeights                                —— 经 ⑦ 消除
    //   ⑨ CalculateTotalRequiredHeight                     —— 经 ⑦ 与 CalculateHeaderHeight 消除
    //   ⇒ 9/9 全覆盖。残留的是「每个窗口仍要算 1 次」——那是不可再省的常量成本，不是被漏掉的路径。
    
    //     但 047 的「第二遍逐行重算」与「Gap/RemainingSpace 占位列参与列宽分配」两条**不由本模块消除**
    //     ⇒ 047 的终态由 G2253 单独交代，本模块不替它宣称覆盖。
    //
    // 安全阀：① Gate.CanUse(State) 不成立 ⇒ 全部回原版并计 bypassed；
    //   ② 任何异常 ⇒ faults++ + Gate.Block + **return true 回原版**
    //     （⛔ catch 里绝不 return false：一次异常不得把列集合永久钉死成过期可见性）；
    //   ③ Validate 十一项锚点任一不符 ⇒ Gate.Block，永不安装；
    //   ④ Targets() 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics()，绝不静默返回空数组。
    // 生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏一次都不触发」。
    //   「窗口」是**调用栈**窗口（depth 计数），不是时间窗口，与游戏节奏完全解耦。
    
    //   Validate 锚点⑥会断言该 dirty 门仍在；锚点形态一变即自我 Block。
    [LeanModule("G2252", "PawnTable.Columns：窗口内记忆化可见列集合，消除每次访问的 Clear+全列求值", 2, HostGen.V17), HarmonyPatch]
    public static class G2252
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针槽：Slot=263，带门打点见 PrefixColumns。
        private const int Slot = 263;
        public const string ContractId = "G2252.D9.4.columns-epoch-memo.v1";

        /// 运行时降级门入口。缺它 ⇒ ModuleProbe 登记行 nameof(G2252.Bind) 编译不过（CS0117）。
        public static void Bind(ModuleState state) { State = state; }

        // ── 运行期诊断计数 ────────────────────────────────────────────────
        private static long served;      // 命中缓存、跳过原体重建的次数
        private static long captured;    // 窗口内真正跑了一次原体重建（即「不可再省」的那 1 次）
        private static long bypassed;    // Gate 降级放行次数
        private static long faults;      // 异常次数
        private static long skippedOutOfWindow;   // 窗口外访问（按设计原样放行）
        private static string targetsFault;

        // ── 窗口与缓存 ────────────────────────────────────────────────────
        /// 调用栈深度计数。depth>0 ⇒ 缓存可读可写；**depth 归零即丢弃缓存**。
        private static int depth;
        private static PawnTable cachedOwner;
        private static List<PawnColumnDef> cachedList;

        /// 解析出来的挂载点，保留成字段供 Validate / 冲突检查看到到底是什么。
        public static MethodBase[] Resolved;

        public const string ContractDescription =
            "本模块消除性能条目点名的成本\n" +
            "  PawnTable.Columns 属性**每次访问**都先 List.Clear 再遍历 def.columns 逐列求值\n" +
            "  PawnColumnWorker.VisibleCurrently 后 Add 回去（1.7 实读 codeSize=95 / 31 条指令），\n" +
            "  而它在同一个「重算 + 绘制」周期内被反复访问。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  get_Columns  codeSize=95 instructions=31\n" +
            "    IL[ 2] List::Clear   IL[14] PawnColumnWorker::get_VisibleCurrently   IL[19] List::Add\n" +
            "    IL[28-30] ldfld columns + ret   ⇒ **返回同一个 List 实例**，不是 newobj\n" +
            "  全程序集 callvirt 普查（分母 call=237,964 / callvirt=152,102）\n" +
            "    PawnColumnWorker::get_VisibleCurrently 的 callvirt 调用点 = **1**，唯一调用者就是 get_Columns\n" +
            "    ⇒ 可见性判定的唯一消费者就是本属性，收敛本属性即收敛全部重复可见性求值。\n" +
            "  全程序集静态 call 普查：get_Columns callSites=**8**，全部在 RimWorld.PawnTable 内；\n" +
            "    其上游 RecacheColumnWidths callSites=1、RecacheIfDirty callSites=5（4 个 getter + PawnTableOnGUI）\n" +
            "    ⇒ **每一个 get_Columns 调用点都落在 RecacheIfDirty 或 PawnTableOnGUI 的栈内**（窗口边界的依据）。\n" +
            "改什么：窗口内首次访问跑原体并缓存其返回的 List；此后同实例访问直接回填 __result 跳过原体。\n" +
            "     窗口 = RecacheIfDirty / PawnTableOnGUI 的调用栈（depth 计数），**depth 归零立即丢弃缓存**\n" +
            "     ⇒ 缓存结构上不可能跨帧存活。SetDirty 后缀额外清缓存（比原版更保守）。\n" +
            "覆盖条目（逐路径交代 ——  点名 9 条，本模块 **9/9 全覆盖**）\n" +
            "  ① PawnTableOnGUI                                 —— 已消除（窗口内复用周期那次的结果）\n" +
            "  ② RecacheColumnWidths_StartWithMinWidths          —— 已消除\n" +
            "  ③ RecacheColumnWidths_DistributeUntilOptimal      —— 已消除（其 do-while 内每轮都调 Columns）\n" +
            "  ④ RecacheColumnWidths_DistributeAboveOptimal      —— 已消除\n" +
            "  ⑤ DistributeRemainingWidthProportionallyAboveMax —— 已消除\n" +
            "  ⑥ RecacheSize                                     —— 已消除\n" +
            "  ⑦ CalculateRowHeight                              —— **已消除（乘数项：每行 1 次 × 2R 次/周期）**\n" +
            "  ⑧ RecacheRowHeights                               —— 经 ⑦ 消除\n" +
            "  ⑨ CalculateTotalRequiredHeight                    —— 经 ⑦ 与 CalculateHeaderHeight 消除\n" +
            "  残留：每个窗口仍算 1 次（不可再省的常量成本，非漏掉的路径）。\n" +
            "  ⚠ 不替 （#00098）宣称覆盖：047 的「第二遍逐行重算」与「Gap/RemainingSpace\n" +
            "    占位列参与列宽分配」不由本模块消除，那两条由 G2253 与其自身判定交代。\n" +
            "与原版逐位一致的理由：① 原版每次返回**同一个 List 实例**，本模块回填的也是同一个对象\n" +
            "  ⇒ 别名语义完全一致；② 窗口内两次访问之间不存在改变可见性判定的用户输入\n" +
            "  （RecacheColumns 的 Worker.Recache 已在首次 Columns 访问**之前**跑完）；\n" +
            "  ③ 窗口随最外层调用返回而关闭 ⇒ 不存在跨帧复用上一帧可见性集合。\n" +
            "安全阀：Gate.CanUse 不成立 ⇒ 回原版计 bypassed；任何异常 ⇒ faults++ + Gate.Block\n" +
            "  + **return true 回原版**（⛔ catch 里绝不 return false：一次异常不得把列集合永久钉死）；\n" +
            "  Validate 十一项锚点任一不符 ⇒ Gate.Block 永不安装；Targets 解析异常 ⇒ 记 faults 并暴露。\n" +
            "生效性闸：本模块**不引入时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏一次都不触发」。\n" +
            "  「窗口」是调用栈窗口（depth 计数），与游戏节奏完全解耦。节奏由 RecacheIfDirty 的\n" +
            "  `dirty` 布尔位驱动（1.7 实读 IL[1-3]），Validate 锚点⑥断言该门仍在。\n" +
            "先查重：Source 下 203 个 G*.cs 中无任何模块挂在 RimWorld.PawnTable / PawnColumnWorker 上\n" +
            "  （PawnTable 仅在 N15.cs:28 的注释里被提到一次，且明写「本模块不做」）⇒ 1.7 上仍是真空。\n" +
            "收益评估：未验证。";

        // ── Targets：typeof 强引用，绝不写 AccessTools.TypeByName ─────────
        //   ⚠ 实测（本工程真踩过）：TypeByName 在宿主程序集尚未加载时返回 null，
        
        //   ⇒ 必须 typeof 强引用；catch 必须把原因记下来暴露出去。
        public static MethodBase[] Targets()
        {
            Resolved = null;
            targetsFault = null;
            try
            {
                Type tPt = typeof(PawnTable);
                MethodInfo mColumns = PickBySig(tPt, "get_Columns", 0, typeof(List<PawnColumnDef>));
                MethodInfo mDirtyIf = PickBySig(tPt, "RecacheIfDirty", 0, typeof(void));
                MethodInfo mOnGui = PickBySig(tPt, "PawnTableOnGUI", 1, typeof(void));
                MethodInfo mSetDirty = PickBySig(tPt, "SetDirty", 0, typeof(void));
                List<MethodBase> got = new List<MethodBase>();
                if (mColumns != null) got.Add(mColumns);
                if (mDirtyIf != null) got.Add(mDirtyIf);
                if (mOnGui != null) got.Add(mOnGui);
                if (mSetDirty != null) got.Add(mSetDirty);
                if (got.Count != 4)
                {
                    targetsFault = "PawnTable 上四个挂载点只解析到 " + got.Count + " 个（要求 4）：" +
                                  "get_Columns/RecacheIfDirty/PawnTableOnGUI/SetDirty";
                    Resolved = new MethodBase[0];
                    return Resolved;
                }
                Resolved = got.ToArray();
            }
            catch (Exception ex)
            {
                // ⛔ 不用 `catch { return new MethodBase[0]; }`：那会吞掉原因、制造假零靶。
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Resolved = new MethodBase[0];
            }
            return Resolved;
        }

        // ── 窗口：RecacheIfDirty ─────────────────────────────────────────
        [HarmonyPatch(typeof(PawnTable), "RecacheIfDirty")]
        [HarmonyPrefix]
        private static void PrefixOpenRecache() { depth++; }

        
        //   Harmony 无 Finalizer 时 Postfix 只在原体正常返回路径执行；RecacheIfDirty 原体
        //   抛异常则 depth 泄漏恒大于 0、cachedList 永不在关窗时清，随后跨窗口命中过期列集合。
        //   Finalizer 为 finally 语义，成功与异常路径各恰好执行一次；return __exception
        //   原样回传，异常照原样抛出、绝不吞。与 Postfix 不可同时挂（会双减 depth）。
        [HarmonyPatch(typeof(PawnTable), "RecacheIfDirty")]
        [HarmonyFinalizer]
        private static Exception FinalizerCloseRecache(Exception __exception)
        {
            try { CloseWindow(); }
            catch (Exception) { faults++; }
            return __exception;          // 原样回传，绝不吞异常
        }

        // ── 窗口：PawnTableOnGUI ─────────────────────────────────────────
        [HarmonyPatch(typeof(PawnTable), "PawnTableOnGUI")]
        [HarmonyPrefix]
        private static void PrefixOpenGui() { depth++; }

        // 关窗同样改挂 Finalizer（理由同上 FinalizerCloseRecache）：PawnTableOnGUI 原体
        //   抛异常时 Postfix 不执行，此处保证深度必配平，归零时清缓存。
        [HarmonyPatch(typeof(PawnTable), "PawnTableOnGUI")]
        [HarmonyFinalizer]
        private static Exception FinalizerCloseGui(Exception __exception)
        {
            try { CloseWindow(); }
            catch (Exception) { faults++; }
            return __exception;          // 原样回传，绝不吞异常
        }

        // ── SetDirty：额外清缓存（比原版更保守）───────────────────────────
        [HarmonyPatch(typeof(PawnTable), "SetDirty")]
        [HarmonyPostfix]
        private static void PostfixSetDirty()
        {
            cachedOwner = null;
            cachedList = null;
        }

        /// 深度计数归零 ⇒ **立刻**丢弃缓存。这是「缓存不可能跨帧存活」的结构性保证，
        /// 而不是靠某个 if 判断去猜「现在应该失效了」。
        private static void CloseWindow()
        {
            depth--;
            if (depth <= 0)
            {
                depth = 0;
                cachedOwner = null;
                cachedList = null;
            }
        }

        // ── 本体：Columns 记忆化 ─────────────────────────────────────────
        // ⚠ 极性：本属性返回 List<PawnColumnDef>。
        //   **命中（要跳过）= 写 __result + return false**；
        //   守卫 / 未命中 / 窗口外 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把列集合永久钉死成过期可见性
        //     （那会让玩家看不到刚加上的列，且不会自愈）。
        [HarmonyPatch(typeof(PawnTable), "get_Columns")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool PrefixColumns(PawnTable __instance, ref List<PawnColumnDef> __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
                if (depth <= 0) { if (meter) ModuleProbe.Miss(Slot); skippedOutOfWindow++; return true; }   // 窗口外按设计原样放行
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                if (cachedOwner != __instance || cachedList == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = cachedList;
                served++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 跳原体：窗口内重复访问 ⇒ 不必再 Clear + 全列求值可见性
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2252.columns-memo/" + Gate.Desc(e)); } catch { }
                cachedOwner = null;
                cachedList = null;
                return true;
            }
        }

        [HarmonyPatch(typeof(PawnTable), "get_Columns")]
        [HarmonyPostfix]
        private static void PostfixColumns(PawnTable __instance, List<PawnColumnDef> __result)
        {
            try
            {
                if (State == null || !Gate.CanUse(State)) return;
                if (depth <= 0) return;                                  // 窗口外不捕获
                if (__instance == null || __result == null) return;
                
                // 原版每次返回同一个 List 实例 ⇒ 命中时回填的对象与原版逐字同一个，别名语义完全一致。
                cachedOwner = __instance;
                cachedList = __result;
                captured++;
            }
            catch (Exception e)
            {
                faults++;
                cachedOwner = null;
                cachedList = null;
                try { Gate.Block(State, "G2252.columns-capture/" + Gate.Desc(e)); } catch { }
            }
        }

        // ── Validate：十一项形状锚点，任一不符即自我 Block ───────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2252要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2252宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tPt = typeof(PawnTable);
            if (tPt == null) return "G2252 RimWorld.PawnTable 类型解析不到";

            // 锚点①：get_Columns 唯一且签名精确（属性访问器按名解析，靠 Validate 消歧）
            MethodInfo mColumns = PickBySig(tPt, "get_Columns", 0, typeof(List<PawnColumnDef>));
            int sameName = 0;
            foreach (MethodInfo mi in AllMethods(tPt))
                if (mi.Name == "get_Columns") sameName++;
            if (sameName != 1)
                return "G2252锚点①失败：PawnTable 上名为 get_Columns 的方法数=" + sameName + "，要求恰好1";
            if (mColumns == null) return "G2252锚点①失败：get_Columns() -> List<PawnColumnDef> 签名缺失";

            // 锚点②：其余三个挂载点存在（否则窗口永远开不起来，机制静默空转）
            if (PickBySig(tPt, "RecacheIfDirty", 0, typeof(void)) == null)
                return "G2252锚点②失败：PawnTable::RecacheIfDirty() 取不到";
            if (PickBySig(tPt, "PawnTableOnGUI", 1, typeof(void)) == null)
                return "G2252锚点②失败：PawnTable::PawnTableOnGUI(Vector2) 取不到";
            if (PickBySig(tPt, "SetDirty", 0, typeof(void)) == null)
                return "G2252锚点②失败：PawnTable::SetDirty() 取不到";

            // 锚点③：columns 字段仍在且类型未变（getter 返回的就是它）
            FieldInfo fCol = AccessTools.Field(tPt, "columns");
            if (fCol == null) return "G2252锚点③失败：PawnTable::columns 字段取不到（私有字段已消失）";
            if (fCol.FieldType != typeof(List<PawnColumnDef>))
                return "G2252锚点③失败：PawnTable::columns 字段类型=" + fCol.FieldType.FullName + "，要求 List<PawnColumnDef>";

            List<DecodedInsn> colBody; string why;
            if (!TryDecode(mColumns, out colBody, out why)) return "G2252 get_Columns IL 解码失败：" + why;

            // 锚点④：指令数与字节数（1.7 实测 31 / 95）
            if (colBody.Count != 31)
                return "G2252锚点④失败：get_Columns 指令数=" + colBody.Count + "，要求 31（1.7 实测形态已变）";
            if (CodeSizeOf(mColumns) != 95)
                return "G2252锚点④失败：get_Columns codeSize=" + CodeSizeOf(mColumns) + "，要求 95（1.7 实测形态已变）";

            // 锚点⑤：★ 缺陷本体 —— Clear + 全列 VisibleCurrently + Add，三者各恰好一次
            int nClear = CountGenericMethod(colBody, "System.Collections.Generic.List`1", "Clear", 0);
            int nVis = CountMethodFullName(colBody, "RimWorld.PawnColumnWorker", "get_VisibleCurrently");
            int nAdd = CountGenericMethod(colBody, "System.Collections.Generic.List`1", "Add", 1);
            if (nClear != 1)
                return "G2252锚点⑤a失败：get_Columns 内 List::Clear 调用数=" + nClear + "，要求 1（重建形态已变）";
            if (nVis != 1)
                return "G2252锚点⑤b失败：get_Columns 内 get_VisibleCurrently 调用数=" + nVis +
                       "，要求 1（可见性求值形态已变，无重复成本可消）";
            if (nAdd != 1)
                return "G2252锚点⑤c失败：get_Columns 内 List::Add 调用数=" + nAdd + "，要求 1";

            // 锚点⑥：★ 节奏门 —— RecacheIfDirty 的 dirty 布尔门仍在
            MethodInfo mDirtyIf = PickBySig(tPt, "RecacheIfDirty", 0, typeof(void));
            List<DecodedInsn> dirtyBody;
            if (!TryDecode(mDirtyIf, out dirtyBody, out why)) return "G2252 RecacheIfDirty IL 解码失败：" + why;
            if (CountFieldAccess(dirtyBody, "RimWorld.PawnTable", "dirty") < 2)
                return "G2252锚点⑥失败：RecacheIfDirty 内 dirty 字段访问数 < 2 —— " +
                       "「未脏直接返回 / 置脏位」的节奏门形态已变，本模块的窗口时机失去依据，拒绝安装";

            // 锚点⑦：★ 周期形状 —— RecacheRowHeights 与 CalculateTotalRequiredHeight 各恰好一次
            
            if (CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "RecacheRowHeights") != 1)
                return "G2252锚点⑦a失败：RecacheIfDirty 内 RecacheRowHeights 调用数≠1";
            if (CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "CalculateTotalRequiredHeight") != 1)
                return "G2252锚点⑦b失败：RecacheIfDirty 内 CalculateTotalRequiredHeight 调用数≠1";
            if (CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "RecacheColumns") != 1)
                return "G2252锚点⑦c失败：RecacheIfDirty 内 RecacheColumns 调用数≠1 —— " +
                       "Worker.Recache 不再在本周期首段执行，窗口内可见性稳定性失去依据，拒绝安装";

            // 锚点⑧：★ 正对照 —— 同一方法体里另一个**已知非零**的调用必须读得出来
            if (CountMethodFullName(colBody, "RimWorld.PawnColumnDef", "get_Worker") < 1)
                return "G2252锚点⑧（正对照）失败：get_Columns 内读不到 PawnColumnDef::get_Worker 调用 —— " +
                       "判定为解码器缺陷，不作 IL 判负";
            if (CountMethodFullName(colBody, "RimWorld.PawnTableDef", "get_columns") < 1
                && CountFieldAccess(colBody, "RimWorld.PawnTableDef", "columns") < 1)
                return "G2252锚点⑧（正对照）失败：get_Columns 内读不到 PawnTableDef::columns —— " +
                       "判定为解码器缺陷，不作 IL 判负";

            // 锚点⑨：★ 负对照 —— 编造名必须精确为 0
            int neg1 = CountMethodFullName(colBody, "RimWorld.PawnTable", "FabricatedColumnsG2252");
            if (neg1 != 0)
                return "G2252锚点⑨（负对照）异常：get_Columns 内编造名命中=" + neg1 + " ≠ 0，匹配判据不可信";
            int neg2 = CountMethodFullName(dirtyBody, "RimWorld.PawnTable", "FabricatedDirtyG2252");
            if (neg2 != 0)
                return "G2252锚点⑨（负对照）异常：RecacheIfDirty 内编造名命中=" + neg2 + " ≠ 0，匹配判据不可信";

            // 锚点⑩：CalculateRowHeight 里必须有且仅有一次 get_Columns（乘数项的依据）
            MethodInfo mRowH = PickBySig(tPt, "CalculateRowHeight", 1, typeof(float));
            if (mRowH == null) return "G2252锚点⑩失败：PawnTable::CalculateRowHeight(Pawn) 取不到";
            List<DecodedInsn> rowBody;
            if (!TryDecode(mRowH, out rowBody, out why)) return "G2252 CalculateRowHeight IL 解码失败：" + why;
            if (CountMethodFullName(rowBody, "RimWorld.PawnTable", "get_Columns") != 1)
                return "G2252锚点⑩失败：CalculateRowHeight 内 get_Columns 调用数≠1 —— " +
                       "「每行一次全量列重建」的乘数形态已变，本模块收益来源消失，拒绝安装";

            // 锚点⑪：★ 非虚 ⇒ 不可能有 override ⇒ 四个挂载点本体即全部调用面
            if (mColumns.IsVirtual)
                return "G2252锚点⑪失败：get_Columns 变成 virtual 了，可能存在派生 getter（1.7 实测 IsVirtual=False）";
            if (mDirtyIf.IsVirtual)
                return "G2252锚点⑪失败：RecacheIfDirty 变成 virtual 了（1.7 实测 IsVirtual=False）";

            // 锚点⑫：★ 硬断言 —— 两窗关窗必须挂 Finalizer 且旧 Postfix 关闭点必须已不存在，
            //   否则原体抛异常时 depth 泄漏、过期列集合跨窗命中；本断言防修复被改回后 Validate 假绿放行。
            string[] finNames = { "FinalizerCloseRecache", "FinalizerCloseGui" };
            string[] oldPostNames = { "PostfixCloseRecache", "PostfixCloseGui" };
            for (int i = 0; i < finNames.Length; i++)
            {
                MethodInfo fin = typeof(G2252).GetMethod(finNames[i], BindingFlags.NonPublic | BindingFlags.Static);
                if (fin == null)
                    return "G2252锚点⑫失败：" + finNames[i] + " 解析不到（窗口无 Finalizer 关闭点，原体抛异常时 depth 泄漏）";
                if (fin.GetCustomAttributes(typeof(HarmonyFinalizer), false).Length != 1)
                    return "G2252锚点⑫失败：" + finNames[i] + " 未恰挂一个 [HarmonyFinalizer]";
                if (fin.ReturnType != typeof(Exception))
                    return "G2252锚点⑫失败：" + finNames[i] + " 返回值类型=" + fin.ReturnType.FullName + "，要求 System.Exception（须原样回传 __exception）";
                ParameterInfo[] fps = fin.GetParameters();
                if (fps.Length != 1 || fps[0].ParameterType != typeof(Exception))
                    return "G2252锚点⑫失败：" + finNames[i] + " 参数形状不符，要求恰一个 System.Exception 形参";
                if (typeof(G2252).GetMethod(oldPostNames[i], BindingFlags.NonPublic | BindingFlags.Static) != null)
                    return "G2252锚点⑫失败：旧关闭点 " + oldPostNames[i] + " 仍在（与 Finalizer 并挂会双减 depth）";
            }

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(PawnTable));
        }

        public static void Clear()
        {
            served = captured = bypassed = faults = skippedOutOfWindow = 0;
            targetsFault = null;
            depth = 0;
            cachedOwner = null;
            cachedList = null;
            Resolved = null;
        }

        public static string Diagnostics()
        {
            return "G2252 窗口内命中=" + served +
                "｜窗口内重建=" + captured +
                "｜窗口外放行=" + skippedOutOfWindow +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜窗口深=" + depth +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2252 窗口命中=" + served + "｜重建=" + captured + "｜窗口外=" + skippedOutOfWindow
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

        private static int CodeSizeOf(MethodBase mb)
        {
            try
            {
                MethodBody b = mb == null ? null : mb.GetMethodBody();
                if (b == null) return -1;
                byte[] ilb = b.GetILAsByteArray();
                return ilb == null ? -1 : ilb.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2252", e); return -1; }
        }

        
        
        // 解码纪律：未知 OperandType 直接抛，绝不静默走默认值；未映射即 return false，不作 IL 判负。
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

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛。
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2252", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2252", e); }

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
                    // ⚠ 判定要求⑤：短格式变量指令的 operand **不是 int**。这里原样存字节/符号字节，
                    //   取槽号请走 LocalBuilder / ParameterInfo / byte / sbyte / int 的逐级回退，
                    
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

        /// 泛型 List<T> 的成员按「声明类型名 + 方法名 + 参数个数」统计（List`1 的 T 各列不同，
        /// 只比 DeclaringType.FullName 的 ``List`1`` 前缀 + 名字 + 元数即可，不必拼全名）。
        private static int CountGenericMethod(List<DecodedInsn> body, string declaringTypePrefix, string name, int argc)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode.OperandType != OperandType.InlineMethod) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != name) continue;
                if (mb.GetParameters().Length != argc) continue;
                if (mb.DeclaringType == null) continue;
                if (mb.DeclaringType.FullName == null) continue;
                if (!mb.DeclaringType.FullName.StartsWith(declaringTypePrefix, StringComparison.Ordinal)) continue;
                n++;
            }
            return n;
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
    }
}
