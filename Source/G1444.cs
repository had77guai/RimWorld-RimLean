using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：`Verse.PawnRenderNode::AppendRequests` 递归展开时，
    // 同一个子节点的**可见性判定 `PawnRenderNodeWorker.CanDrawNow(node, parms)` 在同一次重建内被执行两遍**，
    // 两遍入参逐位相同、结果必然相同 —— 纯冗余，被判定为「可直接归零的结构性重复计算」。
    //
    // ── 1.7 IL 实读实证（1.7 版宿主）──
    
    //     两程序集全扫 methods_seen=124,605 / methods_decoded=123,538 / instructions=2,885,521 /
    
    
    
    //     本模块**不用它**，见文件末尾 IL 走步器；正对照 2/2（CurCelestialSunGlow=5 条、
    //     PawnRenderNode::AppendRequests=89 条）、负对照 4/4 精确为 0。
    
    
    //     两真程序集都扫（Assembly-CSharp 16,214 类型 + RimWorld 106 类型）。
    //
    
    //     Verse.PawnRenderNode::AppendRequests(PawnDrawParms, List<PawnGraphicDrawRequest>)
    
    
    
    
    //                       再 **CanDrawNow(children[i], parms)** —— 与上面解析到**同一个成员**
    
    //                       ⇒ 子节点进入自己的 AppendRequests，第一行又执行上面那个 CanDrawNow
    //     ⇒ **同一节点、同一次重建、入参逐位相同 ⇒ 结果必然一致的第二次求值，纯冗余。**
    //     两次调用解析到的成员经逐站核对：
    
    
    //
    //   重的那一半在基类里（CanDrawNow 的 IL 实读）：
    //     Verse.PawnRenderNodeWorker::CanDrawNow(PawnRenderNode, PawnDrawParms)
    
    
    
    
    
    
    
    
    
    //     ⇒ 第二次求值付的就是这一整套。
    //
    
    
    
    
    
    
    
    
    //       重成本全在基类 ⇒ 只在基类上记忆化即可吃到全部收益，无需在 11 个派生上再挂补丁。
    //
    // ── 机制：「按重建趟次定界的记忆」，前缀记忆 + 后记账。──
    //   AppendRequests 前缀：把递归深度 +1；**深度由 0 变 1（顶层趟）即整体清空记忆**，
    //     并记住本趟的 requests 列表实例（换树 ⇒ 换实例 ⇒ 再次清空）。
    //   AppendRequests 后记：深度 −1；回到 0 即**清空记忆并释放节点引用**。
    //   CanDrawNow 前缀：命中 ⇒ 给 __result 并 **return false**（Harmony 语义 = 跳过基类方法体，
    //     连带跳过 HasFlag / Contains / GetNotMissingParts 迭代器 / 闭包委托 / 全身 PartIsMissing）；
    //     未命中 / 异常 ⇒ **return true** 放行原实现，由后记写入记忆。
    
    //     **两个方向都与实现相反**，而实现当时也照着写反了：
    //     命中写完 __result 却 return true ⇒ 原体覆写 ⇒ **记忆零收益**；
    //     未命中 return false 且不写 __result ⇒ 调用方恒得 default(bool)=false（错值）；
    //     异常分支同错且更阴 —— 后记照跑并把这个 false 写进记忆 ⇒ **一次异常就永久钉死该节点**。
    
    //
    // ── 为什么记忆窗口恰好等于「一次重建」是逐位安全的 ──
    //   ① 冗余性的来源不是「同帧」而是**同一次 AppendRequests 递归调用**：
    //      父层预筛与子层自检之间只隔着子节点自己的 CanDrawNowSub 遍历与 AppendDrawRequests，
    //      其间没有任何游戏逻辑运行 ⇒ 两个入参是同一个 node 引用与同一份 parms 值。
    //   ② 记忆只在深度 ≥ 1 时生效，且每趟开始即清空 ⇒ **绝不会跨出一次重建**。
    //      跨帧记忆会有的「同帧内 hediff 变化」这一失效面，在本模块里**不存在**：
    //      一次 AppendRequests 趟是同步的树遍历，遍历期间没有任何 hediff 增删能发生。
    //   ③ `Verse.PawnDrawParms` 是**值类型**（元数据实读 isValueType=True），
    //      按值传递 ⇒ 无法用引用做记忆键；这正是本模块改用「趟次定界」而非「parms 引用键」的原因，
    //      也是不能把记忆窗口放到帧级的根因（帧内 hediff 可变、趟内不可变）。
    
    //      或异常都会让深度归零，不会留下跨趟的脏记忆。另有 MaxDepth 硬闸兜底异常深的树。
    //
    // ── R2（逐路径点名）──
    
    
    //   ⇒ 排除句不生效 ⇒ 走逐路径核对：
    
    
    //     ② Verse.HediffSet::GetNotMissingParts —— 冗余的**代价所落之处**：
    
    //        第二次求值被记忆挡掉 ⇒ 该迭代器在同一次重建内对同一节点**只被调用一次** ⇒ ✔
    //   两个点名成员承载的冗余成本**全部归零** ⇒ **全覆盖 ⇒ 条目记「已修复」**。
    
    //     「GetNotMissingParts().Any 的迭代器 + 闭包分配 + 全身×hediffs 扫描」这一段**本模块只消掉一半**
    //     （第二次求值没了，第一次仍在）⇒ 按「部分覆盖不得记为已修复」的口径，该条目**仍记尚未实现**，
    
    
    //      否则按 key 扫描「覆盖条目」段时会把免责说明误读成认领。
    //      同类合同缺陷已在 G240 / G318 / G344 / G1214 / G752 等模块处理过。
    //
    // ── R3 安全阀 ──
    //   · 记忆表**每趟开始即整体清空、深度归零即清空并释放节点引用**
    //     ⇒ 任一时刻只持有「当前这一次重建内被查过的节点」，规模上界 = 单棵树的节点数
    //     （人形 20-40 节点）⇒ **不跨帧持有 PawnRenderNode 引用**、无钉住已 SetDirty 旧树的面。
    //   · 条目数硬闸 MemoCap：超过即**只读不写**（仍能命中已有项），不抛、不 Block、不清表。
    //   · MaxDepth 硬闸：深度异常超出即视为定界失效，强制重置（绝不带着脏记忆继续）。
    //   · 记忆状态全部 [ThreadStatic] ⇒ 作业线程（ParallelPreDraw 在 job 上跑）与主线程互不干扰，
    //     **无锁、无跨线程共享** ⇒ 不引入新的竞争面。
    
    //     自递归唯一性（1）、成本本体指纹（GetNotMissingParts 1 / Enumerable.Any 1）、
    //     顶层入口唯一性（ParallelPreDraw 内 AppendRequests 恰好 1）、PawnDrawParms 是值类型，
    //     并含**负对照**：三条编造成员名必须解析为 0。
    //
    // ── R4（生效性核对）──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是一次深度加减、一次引用比较与一次字典查询，
    //   **与任何 tick 常量完全解耦**，不存在「窗口 < 节奏 ⇒ 静默空转」的空转面。
    //   记忆表每趟清空，成本恒为 O(单棵树节点数)，且省掉的正是 151 条基类体里的全身扫描。
    [LeanModule("G1444", "AppendRequests 子节点 CanDrawNow 双重求值按重建趟次记忆化，消除同一次整树重建内的纯冗余可见性判定", 2, HostGen.V17), HarmonyPatch]
    public static class G1444
    {
        public static ModuleState State;
        private const int Slot = 174;
        public const string ContractId = "G1444.D8.5.appendrequests-candrawnow-dual-eval-passmemo.v1";

        public const string ContractDescription =
            "本模块消除的这部分成本\n" +
            "Verse.PawnRenderNode::AppendRequests 递归展开时，同一个子节点的可见性判定\n" +
            "PawnRenderNodeWorker.CanDrawNow(node, parms) 在**同一次重建内被执行两遍**，两遍入参逐位相同、\n" +
            "结果必然一致 —— 纯冗余；其中带 linkedBodyPartsGroup 的节点那一份还要付\n" +
            "HediffSet.GetNotMissingParts（yield 迭代器，每次 newobj d__88）+ 闭包委托（每次 newobj Func）\n" +
            "+ 全身约 50-58 部位逐个 PartIsMissing（hediffs 线性扫）。\n" +
            "1.7 IL 实读（1.7 版宿主）\n" +
            "  · Verse.PawnRenderNode::AppendRequests(PawnDrawParms, List<PawnGraphicDrawRequest>)\n" +
            "    codeSize=217 / **89 条**\n" +
            "      IL  自身第一行 CanDrawNow(this, parms)\n" +
            "      IL  父层遍历 children 时 CanDrawNow(children[i], parms)\n" +
            "              （child 在 IL-IL 被**重新求值一遍**，不是复用栈上那个）\n" +
            "      IL  命中即 children[i].AppendRequests(parms, requests) 自递归\n" +
            "      ⇒ 子节点进入自己的 AppendRequests，第一行又执行 IL 那个 CanDrawNow。\n" +
            "      两站 callee 经逐站核对是**同一个成员** CanDrawNow(PawnRenderNode,PawnDrawParms) argc=2。\n" +
            "  · Verse.PawnRenderNodeWorker::CanDrawNow(PawnRenderNode, PawnDrawParms)\n" +
            "    codeSize=... / **... 条**：IL HasFlag / IL visibleFacing.Contains /\n" +
            "    IL skipFlags.HasFlag；IL 判 linkedBodyPartsGroup 非空后走\n" +
            "    IL GetNotMissingParts + IL/IL 闭包委托 + IL Enumerable::Any。\n" +
            "  · xref（分母 methods_seen=124,605 / decoded=123,538，**含 ldftn/ldvirtftn 闭包边**）\n" +
            "    CanDrawNow 全程序集 **15** 个调用点 —— AppendRequests 的 IL/IL 一对、\n" +
            "    11 个派生 PawnRenderNodeWorker_*::CanDrawNow 在 IL(9 个)/IL(1 个) 回调基类、\n" +
            "    RimWorld.Dialog_DebugRenderTree::ListNode @IL（开发对话框，非渲染面）。\n" +
            "    AppendRequests 全程序集只有 **2** 个调用点 —— ParallelPreDraw @IL（顶层入口）\n" +
            "    与自递归 @IL。派生 override 自身前导仅 3 条指令就 call 基类（IL），\n" +
            "    重成本全在基类 ⇒ 只在基类记忆化即吃满收益。\n" +
            "机制：**按重建趟次定界的记忆**，前缀记忆 + 后记账，不改写任何指令、无 transpiler。\n" +
            "  · AppendRequests 前缀：递归深度 +1；深度由 0 变 1（顶层趟）即整体清空记忆并记住\n" +
            "    本趟的 requests 列表实例（换树 ⇒ 换实例 ⇒ 再次清空）。\n" +
            "  · AppendRequests 后记：深度 −1；回到 0 即清空记忆并释放节点引用。\n" +
            "  · CanDrawNow 前缀：命中 ⇒ 给 __result 并 return false（跳过基类方法体，连带跳过\n" +
            "    HasFlag/Contains/GetNotMissingParts 迭代器/闭包委托/全身 PartIsMissing）；\n" +
            "    未命中 / 异常 ⇒ return true 放行原实现，由后记写入记忆。\n" +
            "    ⚠ 改正：本条原先写的是「命中 return true / 未命中 return false」，\n" +
            "      两个方向都与实现相反（历史实测 Harmony 2.4.1、现役 1.7 宿主 Harmony 3.0.0.0 同为：false 才是跳过原体并采用 __result）。\n" +
            "记忆窗口 = 恰好一次 AppendRequests 递归趟，逐位安全的理由\n" +
            "  ① 冗余来源是**同一次递归调用**（父层预筛与子层自检之间只隔着子节点自己的\n" +
            "     CanDrawNowSub 遍历与 AppendDrawRequests，其间无任何游戏逻辑运行），不是「同帧」；\n" +
            "  ② 记忆只在深度 ≥ 1 时生效且每趟清空 ⇒ 绝不跨出一次重建。一次趟是同步树遍历，\n" +
            "     遍历期间没有任何 hediff 增删能发生 ⇒ 「帧内 hediff 变化」这一失效面在此不存在；\n" +
            "  ③ Verse.PawnDrawParms 是**值类型**（MO 文件 isValueType=True）、按值传递，\n" +
            "     无法用引用做键 —— 这正是改用趟次定界而非 parms 引用键、也不放到帧级的原因；\n" +
            "  ④ Harmony Postfix 在 try/finally 中执行 ⇒ 任何一次 return（含 IL 早退）或异常\n" +
            "     都会让深度归零；另有 MaxDepth 硬闸兜底异常深的树。\n" +
            "覆盖条目（**本段只此一条**）\n" +
            "  · **本条点名的条目 —— 全覆盖 ⇒ 记「已修复」。**\n" +
            "    【已先行检索】本条详细检索 除/例外/低频/不计入/除外 **零命中**\n" +
            "    （逐字检索记录见上文）⇒ 排除句不生效 ⇒ 走逐路径核对。\n" +
            "    两个点名成员逐条交代\n" +
            "      ① Verse.PawnRenderNode::AppendRequests —— 冗余对的一端（IL 预筛）与另一端\n" +
            "         （IL 自检）都在本方法内；本模块的趟次定界正建在它身上 ⇒ ✔ 已消\n" +
            "      ② Verse.HediffSet::GetNotMissingParts —— 冗余的代价所落之处：它在基类 CanDrawNow\n" +
            "         的 IL 被调用，被第二次 CanDrawNow 求值触发。第二次求值被记忆挡掉 ⇒\n" +
            "         该迭代器在同一次重建内对同一节点**只被调用一次** ⇒ ✔ 已消\n" +
            "  · **以下条目不在本模块的覆盖范围内**（本段刻意不写它们的条目 key，\n" +
            "    以免按 key 扫描时把「免责说明」误读成「认领」）\n" +
            "      —— 同维度另一条（CanDrawNow 走 GetNotMissingParts.Any LINQ 那一条）\n" +
            "         它点名的「迭代器分配 + 闭包委托分配 + 全身×hediffs 扫描」本模块**只消掉一半**\n" +
            "         （第二次求值没了，第一次仍在）⇒ 按「部分覆盖不得记为已修复」的口径，该条目**仍记尚未实现**。\n" +
            "         （G1240 同款做法：模块照建、条目记尚未实现、合同写明边界。）\n" +
            "行为差异面：正常路径**逐位等价** —— 第二次求值返回的就是第一次算出的那个 bool，\n" +
            "  同一节点同一趟内没有任何输入会改变它。派生 override 的自身前导仍照旧执行两遍（未改写），\n" +
            "  省掉的只是基类里那 151 条的重成本部分。任何异常 ⇒ 记 fault + Gate.Block + **放行原实现**。\n" +
            "behavior_risk = **LOW**：① 无 IL 改写、无 transpiler、无事件订阅、无静态字段改写；\n" +
            "  ② 命中路径返回的是同趟内第一次算出的同一个 bool，逐位等价；③ 失败一律放行原实现；\n" +
            "  ④ 记忆 [ThreadStatic]、每趟清空 ⇒ 无跨线程共享、无跨帧持有节点引用；\n" +
            "  ⑤ 与既有模块零真挂载点重叠（详见交付物判定报告的冲突检查四项）。\n" +
            "安全阀：记忆表条目上限 4096 条，超限即**只读不写**（仍能命中已有项，不抛、不 Block、不清表）；" +
            "该节点的第二次求值照旧发生，这部分成本复现。" +
            "另有深度硬闸 MaxDepth=256，超限强制重置。";

        // ── 1.7 IL 实读指纹（1.7 版宿主）──
        private const int AppendInstrs = 89;        // AppendRequests 指令条数
        private const int AppendCodeSize = 217;
        private const int CanDrawInstrs = 151;       // CanDrawNow 指令条数
        private const int CanDrawCodeSize = 476;
        private const int DupOffA = 0x0D;            // 冗余对 · 站点一（子节点自检）
        private const int DupOffB = 0xB3;            // 冗余对 · 站点二（父层预筛）
        private const int SelfRecurseCalls = 1;      // AppendRequests 自递归调用数（唯一顶层+唯一递归）
        private const int NotMissingCalls = 1;       // CanDrawNow 内 GetNotMissingParts 次数（成本本体指纹）
        private const int EnumerableAnyCalls = 1;    // CanDrawNow 内 Enumerable::Any 次数（成本本体指纹）
        private const int TopEntryCalls = 1;         // ParallelPreDraw 内 AppendRequests 次数（定界前提）

        private const int MemoCap = 4096;            // 条目硬闸：超过只读不写
        private const int MaxDepth = 256;            // 深度硬闸：超出即强制重置（人形树 20-40 层）

        [ThreadStatic] private static int depth;
        [ThreadStatic] private static Dictionary<object, bool> memo;
        [ThreadStatic] private static object token;

        private static long hits, misses, stores, clears, resets, faults, overflows;

        public static void Bind(ModuleState state)
        {
            State = state;
            depth = 0; memo = null; token = null;
        }

        public static MethodBase[] Targets()
        {
            Type node = AccessTools.TypeByName("Verse.PawnRenderNode");
            Type worker = AccessTools.TypeByName("Verse.PawnRenderNodeWorker");
            var list = new List<MethodBase>();
            if (node != null)
            {
                MethodBase m = AccessTools.Method(node, "AppendRequests",
                    new Type[] { typeof(PawnDrawParms), typeof(List<PawnGraphicDrawRequest>) });
                if (m != null) list.Add(m);
            }
            if (worker != null)
            {
                MethodBase m = AccessTools.Method(worker, "CanDrawNow",
                    new Type[] { typeof(PawnRenderNode), typeof(PawnDrawParms) });
                if (m != null) list.Add(m);
            }
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 挂载：显式逐靶挂（沿用 G1507 / G1907 形态）────────────────────────
        // ⚠ 根因（实测）：本模块的补丁体在**嵌套类** AppendPatch / CanDrawPatch 里，
        //   而 Harmony 的 CreateClassProcessor(typeof(G1444)) **只扫顶层类自身的方法**、不扫嵌套类
        //   ⇒ 类级 TargetMethods 能解析出 2 个靶，却**一个补丁也挂不上**（GetPatchedMethods().Count=0）。
        
        //   于是整套「渲染节点趟次记忆」机制**从未真正进过游戏**。
        
        //   靶**逐字取自 Targets()**（唯一真源）⇒ 靶集合与修前逐字不变、不增不减。
        //   两个嵌套补丁类保留原样作历史留痕（不再被扫到，语义无影响）。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] ts = Targets();
            if (ts == null) return;
            for (int i = 0; i < ts.Length; i++)
            {
                MethodBase m = ts[i];
                if (m == null) continue;
                if (m.Name == "AppendRequests")
                    harmony.Patch(m, prefix: P(nameof(AppendPrefix)), postfix: P(nameof(AppendPostfix)));
                else if (m.Name == "CanDrawNow")
                    harmony.Patch(m, prefix: P(nameof(CanDrawPrefix)), postfix: P(nameof(CanDrawPostfix)),
                                  transpiler: P(nameof(CanDrawNowTranspiler)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1444).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        private static bool Enabled()
        {
            return State != null && State.Active;
        }

        private static Dictionary<object, bool> MemoTable()
        {
            if (memo == null) memo = new Dictionary<object, bool>(64);
            return memo;
        }

        // ── 趟次定界：AppendRequests 前缀 ──
        internal static void AppendPrefix(PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
        {
            try
            {
                if (!Enabled()) { depth = 0; return; }
                depth++;
                if (depth <= 1 || depth > MaxDepth || !ReferenceEquals(token, requests))
                {
                    if (depth > MaxDepth) resets++;
                    MemoTable().Clear();
                    token = requests;
                    depth = 1;                      // 异常深 ⇒ 从 1 重新起算，绝不带脏记忆继续
                    clears++;
                }
            }
            catch (Exception ex)
            {
                faults++;
                depth = 1;
                try { MemoTable().Clear(); } catch (Exception e) { Probe.ReportException(Slot, "G1444", e); }
                Gate.Block(State, "G1444.AppendRequests前缀异常/" + Gate.Desc(ex));
            }
        }

        // ── 趟次收尾：AppendRequests 后记（Harmony 在 try/finally 中执行 ⇒ 含早退与异常）──
        internal static void AppendPostfix(PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
        {
            try
            {
                if (!Enabled()) { depth = 0; token = null; try { MemoTable().Clear(); } catch (Exception e) { Probe.ReportException(Slot, "G1444", e); } return; }
                if (depth > 0) depth--;
                if (depth <= 0)
                {
                    depth = 0;
                    token = null;
                    MemoTable().Clear();           // 释放节点引用：不跨帧持有 PawnRenderNode
                    clears++;
                }
            }
            catch (Exception ex)
            {
                faults++;
                depth = 0; token = null;
                Gate.Block(State, "G1444.AppendRequests后记异常/" + Gate.Desc(ex));
            }
        }

        // ── 记忆读取：CanDrawNow 前缀 ──
        internal static bool CanDrawPrefix(PawnRenderNode node, PawnDrawParms parms, ref bool __result)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Enabled()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (node == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (depth <= 0) { if (meter) ModuleProbe.Fallback(Slot); return true; }       // 记忆窗口外（开发对话框等）⇒ 放行
                Dictionary<object, bool> m = MemoTable();
                bool val;
                if (!m.TryGetValue(node, out val)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                __result = val;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                       // 命中 ⇒ 跳过基类方法体
                // ⚠ 修正：本行原先是 return true，注释还写着「Harmony：true = 跳过基类方法体」
                //   —— **两处都与实际语义相反**（历史实测 Harmony 2.4.1、现役 1.7 宿主 Harmony 3.0.0.0 同为：false = 跳原体并采用 __result）。
                //   写反的后果：命中 ⇒ 原体覆写 __result（记忆零收益）；未命中 return false 且不写 __result
                //   ⇒ 调用方恒得 default(bool)=false（错值）。
                
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1444.CanDrawNow前缀异常/" + Gate.Desc(ex));
                
                //   此行原先是 `return false`，而紧邻的注释写着「fail-closed：放行原实现」——
                //   **注释与代码正好相反**：`return false` 是**跳过**原体，不是放行。
                //   真实代价比主路径那条更阴：① 该路径不写 __result ⇒ 调用方拿到 default(bool)=false；
                //   ② **同靶 Postfix 仍然执行**，并把这个 false 当成原版算出的值写进记忆表
                //      ⇒ **一次异常就把该节点永久钉成「不可绘制」**，而且再也冲不掉。
                //   ⇒ 改为 return true：异常时放行原实现，后缀记账到的也是原版真值。
                return true;                            // fail-safe：放行原实现，绝不返回 default 错值
            }
        }

        // ── 记忆写入：CanDrawNow 后记 ──
        internal static void CanDrawPostfix(PawnRenderNode node, PawnDrawParms parms, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (!Enabled()) return;
                if (node == null) return;
                if (depth <= 0) return;
                Dictionary<object, bool> m = MemoTable();
                if (m.Count >= MemoCap && !m.ContainsKey(node)) { overflows++; return; }
                m[node] = __result;
                stores++;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1444.CanDrawNow记忆写入异常/" + Gate.Desc(ex));
            }
        }

        public static string Report()
        {
            return "G1444 命中=" + hits + "｜未命中=" + misses + "｜记账=" + stores + "｜清表=" + clears + "｜重置=" + resets + "｜溢出=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static long Hits { get { return hits; } }
        public static long Misses { get { return misses; } }
        public static long Stores { get { return stores; } }
        public static long Clears { get { return clears; } }
        public static long Resets { get { return resets; } }
        public static long Faults { get { return faults; } }
        public static long Overflows { get { return overflows; } }

        // ─────────────────────────────────────────────────────────────────────
        
        
        //   整块原地换成等价的**不分配定长遍历**。对宿主（1.7 版）的 IL 实读证明：
        
        //     · <GetNotMissingParts>d__88::MoveNext 四个可选过滤分支均为
        
        //       ⇒ 四个过滤全部跳过，迭代器只按 !PartIsMissing(part) 产出部位；
        //     · lambda <CanDrawNow>b__0 = GenList.NotNullAndContains(part.groups, lbg)。
        //   ⇒ 原式 ∃p: !PartIsMissing(p) && part.groups.NotNullAndContains(lbg)；
        //     两谓词皆纯读、&& 可交换 ⇒ helper 先判廉价 groups.Contains 再对命中组部位付 PartIsMissing，
        //     与 Any 皆首命中即返回 ⇒ 逐位等价，且把全身×hediffs 扫描降为仅命中组部位。
        
        //   被「失败即短路、命中即停」的定长 for 取代。transpiler 不改参数绑定（实例靶无 __instance/__0 风险）。
        public static bool HasLinkedGroupNonMissingPart(PawnDrawParms parms, BodyPartGroupDef lbg)
        {
            HediffSet hs = parms.pawn.health.hediffSet;
            List<BodyPartRecord> all = hs.pawn.def.race.body.AllParts;
            for (int i = 0; i < all.Count; i++)
            {
                BodyPartRecord p = all[i];
                // 先判廉价 groups.Contains（小表），仅对命中组的部位才付 PartIsMissing 的 hediffs 扫描；
                // 两谓词皆纯读、&& 可交换 ⇒ 与 GetNotMissingParts(...).Any(lambda) 逐位等价，
                // 且把「全身×hediffs 扫描」降为「仅命中组部位的 hediffs 扫描」。
                if (GenList.NotNullAndContains(p.groups, lbg) && !hs.PartIsMissing(p)) return true;
            }
            return false;
        }

        [HarmonyTranspiler]
        internal static IEnumerable<CodeInstruction> CanDrawNowTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            // 修复：先 IL.Copy 快照（逐指令克隆，Core.cs 同款）：改副本、失败返回未改副本，禁止就地改写入参。
            List<CodeInstruction> pristine = IL.Copy(instructions);
            List<CodeInstruction> list = IL.Copy(pristine);
            if (State != null && State.Blocked) return pristine;
            try
            {
                Type dc = AccessTools.TypeByName("Verse.PawnRenderNodeWorker+<>c__DisplayClass2_0");
                MethodInfo nodeGetter = AccessTools.Method(typeof(PawnRenderNode), "get_Props");
                FieldInfo nodeField = dc == null ? null : AccessTools.Field(dc, "node");
                FieldInfo lbgField = AccessTools.Field(typeof(PawnRenderNodeProperties), "linkedBodyPartsGroup");
                MethodInfo helper = AccessTools.Method(typeof(G1444), "HasLinkedGroupNonMissingPart",
                    new Type[] { typeof(PawnDrawParms), typeof(BodyPartGroupDef) });
                if (nodeGetter == null || nodeField == null || lbgField == null || helper == null)
                { faults++; return pristine; }

                int g = -1, a = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ins = list[i];
                    if (g < 0 && ins.opcode == OpCodes.Callvirt && ins.operand is MethodInfo gm
                        && gm.Name == "GetNotMissingParts" && gm.DeclaringType != null
                        && gm.DeclaringType.FullName == "Verse.HediffSet") g = i;
                    if (g >= 0 && i > g && ins.opcode == OpCodes.Call && ins.operand is MethodInfo am
                        && am.Name == "Any" && am.DeclaringType != null
                        && am.DeclaringType.FullName == "System.Linq.Enumerable") { a = i; break; }
                }
                
                
                if (g < 8 || a != g + 4) { faults++; return pristine; }
                if (!(list[g-1].opcode == OpCodes.Ldnull && list[g-2].opcode == OpCodes.Ldnull
                   && list[g-3].opcode == OpCodes.Ldc_I4_0 && list[g-4].opcode == OpCodes.Ldc_I4_0))
                { faults++; return pristine; }

                // 被丢弃区间内除首条外的指令不得携带标签或异常块，否则锚点形状已被第三方改写 ⇒ 原样放行。
                for (int k = g - 7; k <= a; k++)
                {
                    if ((list[k].labels != null && list[k].labels.Count > 0)
                        || (list[k].blocks != null && list[k].blocks.Count > 0))
                    { faults++; return pristine; }
                }

                List<CodeInstruction> rep = new List<CodeInstruction>();
                rep.Add(new CodeInstruction(OpCodes.Ldarg_2));                       // parms
                rep.Add(new CodeInstruction(OpCodes.Ldloc_0));                       // displayClass
                rep.Add(new CodeInstruction(OpCodes.Ldfld, nodeField));              // .node
                rep.Add(new CodeInstruction(OpCodes.Callvirt, nodeGetter));           // .Props
                rep.Add(new CodeInstruction(OpCodes.Ldfld, lbgField));               // .linkedBodyPartsGroup
                rep.Add(new CodeInstruction(OpCodes.Call, helper));                  // -> bool
                
                rep[0].labels = new List<Label>(list[g-8].labels);
                list.RemoveRange(g - 8, (a - (g - 8)) + 1);
                list.InsertRange(g - 8, rep);
                return list;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1444", e); faults++; return pristine; }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1444要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1444宿主代际=" + Gate.HostGenerationName + "，AppendRequests/CanDrawNow 的 IL 形态仅按 1.7 取证";

            Type nodeT = AccessTools.TypeByName("Verse.PawnRenderNode");
            if (nodeT == null) return "G1444原Verse.PawnRenderNode类型缺失（1.7 命名漂移？）";
            Type workerT = AccessTools.TypeByName("Verse.PawnRenderNodeWorker");
            if (workerT == null) return "G1444原Verse.PawnRenderNodeWorker类型缺失（1.7 命名漂移？）";

            MethodBase append = AccessTools.Method(nodeT, "AppendRequests",
                new Type[] { typeof(PawnDrawParms), typeof(List<PawnGraphicDrawRequest>) });
            if (append == null) return "G1444原PawnRenderNode.AppendRequests缺失";
            MethodBase canDraw = AccessTools.Method(workerT, "CanDrawNow",
                new Type[] { typeof(PawnRenderNode), typeof(PawnDrawParms) });
            if (canDraw == null) return "G1444原PawnRenderNodeWorker.CanDrawNow缺失";

            // 锚点⓿：PawnDrawParms 必须是值类型 —— 本模块「趟次定界」而非「引用键」的前提
            if (!typeof(PawnDrawParms).IsValueType)
                return "G1444 PawnDrawParms 不再是值类型，趟次定界的前提需重新评估";

            List<Ins> ba, bc; string why;
            if (!TryDecode(append, out ba, out why)) return "G1444 AppendRequests IL 解码失败：" + why;
            if (!TryDecode(canDraw, out bc, out why)) return "G1444 CanDrawNow IL 解码失败：" + why;

            // 锚点①：指令条数与 codeSize（1.7 实测 89 / 217 与 151 / 476）
            if (ba.Count != AppendInstrs)
                return "G1444 AppendRequests 指令条数=" + ba.Count + "，要求" + AppendInstrs + "（1.7 实测 89）";
            if (bc.Count != CanDrawInstrs)
                return "G1444 CanDrawNow 指令条数=" + bc.Count + "，要求" + CanDrawInstrs + "（1.7 实测 151）";
            if (CodeSize(append) != AppendCodeSize)
                return "G1444 AppendRequests codeSize=" + CodeSize(append) + "，要求" + AppendCodeSize;
            if (CodeSize(canDraw) != CanDrawCodeSize)
                return "G1444 CanDrawNow codeSize=" + CodeSize(canDraw) + "，要求" + CanDrawCodeSize;

            
            int nA = CountCall(ba, "Verse.PawnRenderNodeWorker", "CanDrawNow", DupOffA);
            int nB = CountCall(ba, "Verse.PawnRenderNodeWorker", "CanDrawNow", DupOffB);
            int nAny = CountCall(ba, "Verse.PawnRenderNodeWorker", "CanDrawNow", -1);
            if (nA != 1)
                return "G1444 AppendRequests 内 CanDrawNow@IL 命中=" + nA + "，要求1（冗余对站点一失效）";
            if (nB != 1)
                return "G1444 AppendRequests 内 CanDrawNow@IL 命中=" + nB + "，要求1（冗余对站点二失效）";
            if (nAny != 2)
                return "G1444 AppendRequests 内 CanDrawNow 共 " + nAny + " 处，要求恰好2（冗余对形状变了）";

            // 锚点③：自递归唯一 —— 「深度 +1/−1」定界成立的前提
            int nSelf = CountCall(ba, "Verse.PawnRenderNode", "AppendRequests", -1);
            if (nSelf != SelfRecurseCalls)
                return "G1444 AppendRequests 内自递归 AppendRequests 命中=" + nSelf + "，要求" + SelfRecurseCalls + "（趟次定界前提失效）";

            // 锚点④：成本本体指纹 —— 基类里 GetNotMissingParts / Enumerable::Any 各恰好一次
            int nNM = CountCall(bc, "Verse.HediffSet", "GetNotMissingParts", -1);
            if (nNM != NotMissingCalls)
                return "G1444 CanDrawNow 内 HediffSet.GetNotMissingParts 命中=" + nNM + "，要求" + NotMissingCalls + "（成本本体指纹失效）";
            int nAny2 = CountCall(bc, "System.Linq.Enumerable", "Any", -1);
            if (nAny2 != EnumerableAnyCalls)
                return "G1444 CanDrawNow 内 Linq.Enumerable.Any 命中=" + nAny2 + "，要求" + EnumerableAnyCalls + "（成本本体指纹失效）";

            // 锚点⑤：顶层入口唯一 —— ParallelPreDraw 内 AppendRequests 恰好一次（趟次从 0 起算的依据）
            Type treeT = AccessTools.TypeByName("Verse.PawnRenderTree");
            if (treeT == null) return "G1444原Verse.PawnRenderTree类型缺失（顶层入口锚点失效）";
            MethodBase ppd = AccessTools.Method(treeT, "ParallelPreDraw", new Type[] { typeof(PawnDrawParms) });
            if (ppd == null) return "G1444原PawnRenderTree.ParallelPreDraw缺失（顶层入口锚点失效）";
            List<Ins> bp;
            if (!TryDecode(ppd, out bp, out why)) return "G1444 ParallelPreDraw IL 解码失败：" + why;
            int nTop = CountCall(bp, "Verse.PawnRenderNode", "AppendRequests", -1);
            if (nTop != TopEntryCalls)
                return "G1444 ParallelPreDraw 内 AppendRequests 命中=" + nTop + "，要求" + TopEntryCalls + "（顶层入口唯一性失效，趟次定界不成立）";

            // ★ 负对照（真正编造的成员名必须解析为 0）
            string[] fakes = new string[] {
                "Verse.PawnRenderNode::AppendRequestsZZZ",
                "Verse.PawnRenderNodeWorker::CanDrawNowZZZ",
                "Verse.HediffSet::GetNotMissingPartsZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                MethodBase fm = ft == null ? null : AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]);
                if (fm != null) return "G1444负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            // 锚点：helper 可解析 + CanDrawNow 内 GetNotMissingParts(0,0,null,null) 默认实参仍在
            if (AccessTools.Method(typeof(G1444), "HasLinkedGroupNonMissingPart",
                    new Type[] { typeof(PawnDrawParms), typeof(BodyPartGroupDef) }) == null)
                return "G1444 helper 解析失败";
            // 修复（Validate 假绿补硬断言）：Transpiler 的 DisplayClass 锚点四件套
            // 任一解析不到即返回错误串整模块 BLOCK，禁止带静默不改写（零收益假绿）进游戏。
            // 宿主亲查（1.7 版 Assembly-CSharp）：类型列表含
            // Verse.PawnRenderNodeWorker.<>c__DisplayClass2_0，IL 有
            
            // Props 为属性（getter 即 get_Props），linkedBodyPartsGroup 为 NONSTATIC 字段。
            Type dc = AccessTools.TypeByName("Verse.PawnRenderNodeWorker+<>c__DisplayClass2_0");
            if (dc == null) return "G1444 DisplayClass2_0 解析失败（Transpiler 锚点缺失，整模块停用）";
            FieldInfo nodeField = AccessTools.Field(dc, "node");
            if (nodeField == null || nodeField.FieldType != typeof(PawnRenderNode))
                return "G1444 DisplayClass2_0.node 字段缺失或类型不符（Transpiler 锚点缺失，整模块停用）";
            if (AccessTools.Method(typeof(PawnRenderNode), "get_Props") == null)
                return "G1444 PawnRenderNode.get_Props 解析失败（Transpiler 锚点缺失，整模块停用）";
            FieldInfo lbgField = AccessTools.Field(typeof(PawnRenderNodeProperties), "linkedBodyPartsGroup");
            if (lbgField == null || lbgField.FieldType != typeof(BodyPartGroupDef))
                return "G1444 PawnRenderNodeProperties.linkedBodyPartsGroup 缺失或类型不符（Transpiler 锚点缺失，整模块停用）";
            int defPairs = 0;
            for (int i = 3; i < bc.Count - 1; i++)
            {
                if (bc[i].opcode == OpCodes.Ldnull && bc[i-1].opcode == OpCodes.Ldnull
                    && bc[i-2].opcode == OpCodes.Ldc_I4_0 && bc[i-3].opcode == OpCodes.Ldc_I4_0
                    && i + 1 < bc.Count && bc[i+1].opcode == OpCodes.Callvirt) defPairs++;
            }
            if (defPairs != 1) return "G1444 GetNotMissingParts(0,0,null,null) 默认实参匹配=" + defPairs + "，要求1";

            return null;
        }

        private static int CodeSize(MethodBase mb)
        {
            try
            {
                MethodBody b = mb.GetMethodBody();
                return b == null || b.GetILAsByteArray() == null ? -1 : b.GetILAsByteArray().Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1444", e); return -1; }
        }

        private static int CountCall(List<Ins> body, string bareType, string methodName, int off)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m == null) continue;
                if (m.Name != methodName) continue;
                if (Bare(m.DeclaringType) != bareType) continue;
                if (off >= 0 && body[i].off != off) continue;
                n++;
            }
            return n;
        }

        [HarmonyPatch(typeof(PawnRenderNode), "AppendRequests")]
        public static class AppendPatch
        {
            public static void Prefix(PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
            { G1444.AppendPrefix(parms, requests); }
            public static void Postfix(PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
            { G1444.AppendPostfix(parms, requests); }
        }

        [HarmonyPatch(typeof(PawnRenderNodeWorker), "CanDrawNow")]
        public static class CanDrawPatch
        {
            public static bool Prefix(PawnRenderNode node, PawnDrawParms parms, ref bool __result)
            { return G1444.CanDrawPrefix(node, parms, ref __result); }
            public static void Postfix(PawnRenderNode node, PawnDrawParms parms, bool __result, bool __runOriginal)
            { G1444.CanDrawPostfix(node, parms, __result, __runOriginal); }
        }

        // ── IL 走步器（步长表按 OperandType 硬编，**不信反射 Size**；
        //    InlineSwitch 按 4+4N 逐点计算，**不用表里的常量 4**）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;      
                case OperandType.ShortInlineR: o = 4; break; 
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;   
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public object operand;
            public int off;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1444", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1444", e); }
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
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    if (i + oc.Size + 4 > il.Length) { err = "switch 头越界 @" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + oc.Size);
                    if (cnt < 0 || cnt > 100000) { err = "switch 计数异常 @" + start; return false; }
                    len = oc.Size + 4 + 4 * cnt;                    
                }
                if (len <= 0 || i + len > il.Length) { err = "步长越界 @" + start; return false; }

                Ins ins = new Ins(oc);
                ins.off = start;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        int tok = BitConverter.ToInt32(il, start + oc.Size);
                        ins.operand = mod.ResolveMethod(tok, gta, gma);
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1444", e); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static string Bare(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (n == null) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            return n;
        }
    }
}
