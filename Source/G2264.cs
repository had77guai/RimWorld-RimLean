// G2264 · 检视面板 PaneWidthFor / ITab.StillValid 每帧重复求值 CurTabs → 每次调用收敛为 1 次

//


//   PaneWidthFor 返回 72×max(6,visible)，该函数每帧至少被 GizmoGridDrawer.DrawGizmoGridFor、
//   InspectPaneUtility.PaneSizeFor（RequestedTabSize 每帧比较用）与 DoTabs 三处调用，
//   加上UpdateTabs（WindowUpdate每tick驱动）与ExtraOnGUI，合计每帧5次以上完整重建枚举+闭包分配；
//   ITab.StillValid 内部再调 CurTabs.Contains(this) 线性扫描。

//   再加上可见 tab 计数：尺寸无变化时依旧每帧完整计算 CurTabs 与 tab 计数。
//
// ══ 二、1.7 版 IL 逐条核对（宿主 Assembly-CSharp.dll，实测）══


//

//   ScreenshotMode.Active→NumSelected→SelThing→def.inspectorTabsResolved 快路径判空
//   →IStorageGroupMember.DrawStorageTab→Thing.GetInspectTabs / SelZone.GetInspectTabs
//   / 多选 Selected.Count>1 && Enumerable.All(...)→(First as Thing).GetInspectTabs；全落空返 null。
//   「快速路径」只是一次字段判空，**列表对象每次都是新枚举出来的**。
//
// ▓ 全程序集静态扫描：get_CurTabs 的调用点**全程序集只有 16 处 / 6 个方法**（分母 428,176 个调用操作数）：
//     InspectPaneUtility::DoTabs          x3
//     InspectPaneUtility::OpenTab         x3
//     InspectPaneUtility::PaneWidthFor    x3   ← 本模块
//     InspectPaneUtility::UpdateTabs      x3   （相邻模块 G2257 已覆盖）
//     RimWorld.ITab::get_StillValid       x2   ← 本模块
//     RimWorld.Planet.WITab::get_StillValid x2  （世界检视面，非本模块负责范围，本模块**不碰**）
//




//     ⇒ 3 次求值同一个 pane 的同一个 CurTabs，返回 72f * Mathf.Max(6, visible)。
//



//     ⇒ 2 次求值；DoTabs 每帧对每个 tab 调一次 ⇒ 每帧 2×tabCount 次。
//
// ══ 三、等价性证明（本模块敢做的唯一理由，逐条 IL 核对，非推测）══
//  ① pane / loc0 在方法体内**不被重新赋值**：


//  ② 两次/三次求值之间执行的代码**不触碰选择态**：
//     PaneWidthFor 的 [11] 与 [35] 之间跑的是闭包回调 InspectPaneUtility::<PaneWidthFor>g__Process|9_0
//     （15 条），逐条核对：只读 InspectTabBase::get_IsVisible / get_Hidden，

//     零次写游戏状态 ⇒ 不可能改变 CurTabs 的任何输入
//     （CurTabs 只依赖 ScreenshotMode.Active / Selector.NumSelected / SelThing / SelZone / 多选 All）。

//  ③ 三次求值返回的是**同一个对象引用**（第 2/3 次复用第 1 次的值，不是副本、不是重算）。
//     ⇒ 玩家可见结果完全不变，被省掉的只是重复的只读判定链与闭包分配。
//
// ══ 四、机制（transpiler，二参，向 Harmony 借 ILGenerator 声明局部）══




//   因此不存在「new Label() 两次创建相等导致多条分支塌成同一落点」那一类栈不合法风险。

// ⚠ 失败路径**绝不 yield break**（那是空序列，Harmony 会把整个方法体发射成空方法），
//   一律原样返回原指令列表（fail-closed，等价于不装）。
// ⚠ 为此写了**两个具名转译器**而不是共享的一个：Harmony 3.0 的 Transpiler 拿不到宿主方法身份
//   （只传 ILGenerator / instructions），靠「猜自己在哪个方法里」不可靠。
//
// ══ 五、部分覆盖 ⇒ 四条全部记为「未消除」══
//   本模块覆盖的是「同一个方法体内对同一数据源的重复枚举」这一段。


//   仍有 1(UpdateTabs) + 1(DoTabs) + 1(DoTabs→PaneWidthFor) + 1(PaneSizeFor→PaneWidthFor)
//   + 1(DrawGizmoGridFor→PaneWidthFor) + 1×tabCount(StillValid) ≈ 5 + tabCount 次。
//   要把它压到 1 次只能给 get_CurTabs **本身**加跨方法的帧内记忆化，

//   ⇒ 机制只消除目标成本的一部分 ⇒ **四条一律记为「未消除」，模块已实现但不记为已修复。**
//
// ══ 六、生效性确认 ══
//   本机制**不含任何时间窗口 / 节奏门 / 计数门**：作用于 UIRootUpdate→WindowsUpdate→WindowUpdate
//   每帧驱动的 PaneWidthFor，以及 DoTabs 每帧逐 tab 驱动的 ITab.get_StillValid 上，
//   与 1.7 任何节奏常量完全解耦 ⇒ 检视面板开着就每帧生效，不存在静默空转。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2264", "检视面板 PaneWidthFor/StillValid 每帧重复求值 CurTabs 收敛为每次 1 次", 2, HostGen.V17)]
    public static class G2264
    {
        public static ModuleState State;
        // 纯 Transpiler 安装期模块，无每调用补丁路径 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G2264.D9.4.inspect-panewidth-stillvalid-curtabs.v1";

        public const string ContractDescription =
            "本模块消除目标成本中，\n" +
            "属于「同一个方法体内对 pane.CurTabs 的重复枚举」这一段的那一部分。\n" +
            "1.7 版 IL 逐条核对（宿主 Assembly-CSharp.dll，实测）\n" +
            "  ▓ get_CurTabs 不是缓存属性：MainTabWindow_Inspect::get_CurTabs codeSize=192/68 条，每次访问\n" +
            "    都重跑 ScreenshotMode→NumSelected→SelThing→def.inspectorTabsResolved 快路径判空\n" +
            "    →IStorageGroupMember.DrawStorageTab→Thing.GetInspectTabs / SelZone.GetInspectTabs\n" +
            "    / 多选 Selected.Count>1 && Enumerable.All→(First as Thing).GetInspectTabs；全落空返 null。\n" +
            "    「快速路径」只是一次字段判空，列表对象每次都是新枚举出来的。\n" +
            "  ▓ 全程序集静态扫描：get_CurTabs 调用点全程序集只有 16 处 / 6 个方法（分母 428,176 调用操作数）\n" +
            "    DoTabs x3 · OpenTab x3 · PaneWidthFor x3(本模块) · UpdateTabs x3(相邻模块 G2257)\n" +
            "    · RimWorld.ITab::get_StillValid x2(本模块) · RimWorld.Planet.WITab::get_StillValid x2(本模块不碰)\n" +
            "  ▓ 目标一 InspectPaneUtility::PaneWidthFor(IInspectPane) static codeSize=.../60 条\n" +
            "    [7,8]ldarg.0+callvirt get_CurTabs→[9]brfalse 判空；[10,11]ldarg.0+callvirt→[12]isinst IList 快路径；\n" +
            "    [34,35]ldarg.0+callvirt→[36]GetEnumerator 枚举路径 ⇒ 3 次求值同一个 pane 的同一个 CurTabs。\n" +
            "  ▓ 目标二 RimWorld.ITab::get_StillValid instance codeSize=63/21 条\n" +
            "    [11,12]ldloc.0+callvirt→[13]brfalse；[14,15]ldloc.0+callvirt→[16,17]Enumerable.Contains(this)\n" +
            "    ⇒ 2 次求值；DoTabs 每帧逐 tab 调用 ⇒ 每帧 2×tabCount 次。\n" +
            "机制（transpiler，二参，向 Harmony 借 ILGenerator 声明局部）\n" +
            "  · 第 1 次 get_CurTabs 原样保留，紧随其后插入 stloc cache；\n" +
            "  · 第 2(/3) 次的「压 pane 的简单取数指令 + callvirt get_CurTabs」整段替换为 ldloc cache；\n" +
            "  · PaneWidthFor 3→1；ITab.get_StillValid 2→1。\n" +
            "  ⚠ 不引入任何 Label / 分支（只做「取数+调用」→「一条 ldloc」+ 插入一条 stloc），\n" +
            "    因此不存在 new Label 两次创建相等导致分支塌成同一落点的栈不合法风险。\n" +
            "  ⚠ 压栈的那条必须是简单取数（ldarg.N / ldloc.N），不匹配即整体放弃，绝不猜。\n" +
            "等价性证明（逐条 IL 核对，非推测）\n" +
            "  ① pane / loc0 在方法体内不被重新赋值：PaneWidthFor 60 条里无任何 starg.0；\n" +
            "    get_StillValid 21 条里 loc0 只在 [10] 被赋值一次，之后只有 ldloc.0。\n" +
            "  ② 求值之间执行的代码不触碰选择态：PaneWidthFor 的 [11] 与 [35] 之间跑的是闭包回调\n" +
            "    InspectPaneUtility::<PaneWidthFor>g__Process|9_0（15 条），逐条核对：只读\n" +
            "    InspectTabBase::get_IsVisible / get_Hidden，再对闭包捕获的 visible 计数器 stfld +1；\n" +
            "    零次访问 Find::get_Selector、零次写游戏状态 ⇒ 不可能改变 CurTabs 的任何输入。\n" +
            "    get_StillValid 的两次求值之间只有一条 brfalse，一条指令都不执行。\n" +
            "  ③ 复用的是第 1 次那个**同一个对象引用**，不是副本也不是重算值。\n" +
            "行为差异面（逐字）\n" +
            "  · 玩家可见结果**完全不变**：第 2/3 次原本拿到的就是第 1 次那次判定的同一个返回值对象。\n" +
            "  · 被省掉的只是重复的只读判定链（类型判断 / 字段判空 / 多选 All 谓词 / 闭包分配），\n" +
            "    这些链无写入、无事件订阅、无副作用（见等价性证明 ①②）。\n" +
            "  · **不跨帧缓存**：cache 是方法局部变量，每帧每次调用重新求值 ⇒ 切换选中物的那一帧\n" +
            "    仍走完整判定链，绝不会把上一帧的 tab 列表带过来。\n" +
            "  · 不改 IInspectPane.get_CurTabs 本身（那会让所有消费点共享同一份记忆化，风险面远大于收益面）。\n" +
            "  · 世界检视面 RimWorld.Planet.WITab::get_StillValid 不在本模块负责范围，本模块**不碰**。\n" +
            "安全阀（全部 fail-closed）\n" +
            "  · Validate 在真程序集上逐条统计方法体里 get_CurTabs 的调用数，必须**恰好 3 / 2**；\n" +
            "    任一不等 ⇒ 返回非 null ⇒ Gate Block，永不安装（前提：正好 3/2 次才谈得上收敛）。\n" +
            "  · 同时统计方法体总指令数（60 / 21）与 get_CurTabs 的指令索引集合，形态漂移即拦。\n" +
            "  · 解码器自证：操作码表条目数 < 200 或方法内 call 目标解析数为 0 ⇒ 判为解码器缺陷，\n" +
            "    不据此判定 IL 形态不符；END_MISMATCH / UNKNOWN / OOB 任一非空即判解码失败。\n" +
            "  · 负对照：4 条编造成员名必须解析为精确 0。\n" +
            "  · 运行期取不到 ILGenerator / DeclareLocal 任一 ⇒ Transpiler **原样返回原指令列表**\n" +
            "    （⚠ 不是 yield break——那是空序列，会把整个方法体发射成空方法），等价于不装。\n" +
            "  · 压栈指令不是简单取数 ⇒ 同样原样放行，不猜。\n" +
            "覆盖情况（部分覆盖 ⇒ 一律记为「未消除」，本模块不记为已修复）\n" +
            "  · 其一：覆盖 PaneWidthFor 内部 3→1；**未覆盖**跨方法的每帧重算\n" +
            "    （DoTabs/PaneSizeFor/DrawGizmoGridFor 各仍触发一次 PaneWidthFor），\n" +
            "    也**未覆盖** DoTabs 页签文本每帧 Translate。\n" +
            "  · 其二：覆盖 PaneSizeFor→PaneWidthFor 链内部的 3→1；\n" +
            "    **未覆盖** DoWindowContents 每帧重算 RequestedTabSize 以侦测尺寸变化这一段本身。\n" +
            "  · 其余：**本模块零覆盖**\n" +
            "    （逐条覆盖判定见本模块的覆盖说明）。\n" +
            "挂载目标：RimWorld.InspectPaneUtility::PaneWidthFor(IInspectPane) 与 RimWorld.ITab::get_StillValid（均为 transpiler）。";

        // ── 1.7 版 IL 指纹（按 IL 实测，不手数）──
        private const int PwfInstrs = 60;    // PaneWidthFor 实测 60 条
        private const int SvInstrs = 21;     // ITab.get_StillValid 实测 21 条
        private const int PwfCurTabsCalls = 3;
        private const int SvCurTabsCalls = 2;

        private static Type utilType;
        private static Type iInspectPaneType;
        private static Type iTabType;
        private static MethodInfo mPaneWidthFor;
        private static MethodInfo mStillValid;
        private static MethodInfo mGetCurTabs;
        private static bool resolved;

        private static bool pwfInstalled, svInstalled;
        private static string pwfWhy = "(未调用)", svWhy = "(未调用)";

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            utilType = AccessTools.TypeByName("RimWorld.InspectPaneUtility");
            iInspectPaneType = AccessTools.TypeByName("RimWorld.IInspectPane");
            iTabType = AccessTools.TypeByName("RimWorld.ITab");
            if (utilType == null || iInspectPaneType == null || iTabType == null) return;
            mPaneWidthFor = AccessTools.Method(utilType, "PaneWidthFor", new Type[] { iInspectPaneType }, null);
            mGetCurTabs = AccessTools.PropertyGetter(iInspectPaneType, "CurTabs");
            mStillValid = AccessTools.PropertyGetter(iTabType, "StillValid");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mPaneWidthFor != null) list.Add(mPaneWidthFor);
            if (mStillValid != null) list.Add(mStillValid);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mPaneWidthFor != null)
                harmony.Patch(mPaneWidthFor, transpiler: P(nameof(TranspilerPaneWidthFor)));
            if (mStillValid != null)
                harmony.Patch(mStillValid, transpiler: P(nameof(TranspilerStillValid)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2264).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ══ 两个具名转译器：各自锚定自己的目标方法 ══
        // ⚠ 第二参**必须**是 IEnumerable<CodeInstruction>（Harmony 3.0 实测）。
        //   写成 IList<CodeInstruction> ⇒ 挂得上、隔一帧炸 NullReferenceException，
        //   栈帧落在 ConvertInstructionsAndUnassignedValues，报错里没有任何「签名」字样。
        // ⚠ 失败路径**绝不 yield break**（空序列 ⇒ 整个方法体被发射成空方法）、**绝不返回 null**
        //   （Harmony 对 null 转译结果的处理与原样放行不等价），一律返回入参指令的物化快照副本（IL.Copy）。
        private static IEnumerable<CodeInstruction> TranspilerPaneWidthFor(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            try
            {
                bool applied;
                var outList = CollapseCurTabs(instructions, il, PwfCurTabsCalls, out applied);
                pwfInstalled = applied;
                pwfWhy = pwfInstalled ? "installed" : "fail-closed:原样放行";
                return outList;
            }
            catch (Exception)
            {
                pwfInstalled = false;
                pwfWhy = "fail-closed:原样放行";
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions ?? new List<CodeInstruction>(); }
            }
        }

        private static IEnumerable<CodeInstruction> TranspilerStillValid(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            try
            {
                bool applied;
                var outList = CollapseCurTabs(instructions, il, SvCurTabsCalls, out applied);
                svInstalled = applied;
                svWhy = svInstalled ? "installed" : "fail-closed:原样放行";
                return outList;
            }
            catch (Exception)
            {
                svInstalled = false;
                svWhy = "fail-closed:原样放行";
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions ?? new List<CodeInstruction>(); }
            }
        }

        
        // 失败一律返回入参指令的物化快照副本（IL.Copy 同款，Core.cs 的 IL.Copy），applied=false 表示放弃；
        // 绝不返回 null：Harmony 对 null 转译结果的处理与「原样放行原指令列表」不等价。
        private static List<CodeInstruction> CollapseCurTabs(
            IEnumerable<CodeInstruction> instructions, ILGenerator il, int expectCalls, out bool applied)
        {
            applied = false;
            Resolve();
            if (instructions == null) return new List<CodeInstruction>();
            if (il == null || mGetCurTabs == null) return IL.Copy(instructions);
            var src = IL.Copy(instructions); // 先 IL.Copy 快照再改副本，禁止就地改写入参指令对象
            if (src.Count == 0) return IL.Copy(src);

            // 找齐 get_CurTabs 的调用点；数量不对就放弃（这是本机制的前提）
            var hitIdx = new List<int>();
            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction ci = src[i];
                if (ci == null) continue;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name == mGetCurTabs.Name && mi.GetParameters().Length == 0) hitIdx.Add(i);
            }
            if (hitIdx.Count != expectCalls) return IL.Copy(src);

            // 向 Harmony 借 ILGenerator 声明局部，类型 = get_CurTabs 的返回类型
            LocalBuilder cache;
            try
            {
                MethodInfo dl = il.GetType().GetMethod("DeclareLocal",
                    new Type[] { typeof(Type), typeof(bool) });
                if (dl == null)
                    dl = il.GetType().GetMethod("DeclareLocal", new Type[] { typeof(Type) });
                if (dl == null) return IL.Copy(src);
                object r = (dl.GetParameters().Length == 2)
                    ? dl.Invoke(il, new object[] { mGetCurTabs.ReturnType, false })
                    : dl.Invoke(il, new object[] { mGetCurTabs.ReturnType });
                cache = r as LocalBuilder;
            }
            catch { return IL.Copy(src); }
            if (cache == null) return IL.Copy(src);

            // 校验每个「被替换的压栈指令」确实是简单取数；不是就整体放弃，绝不猜。
            // ⚠ OpCodes 里没有裸的 Ldarg / Ldloc（无操作数形态），只有 Ldarg_0..3 / Ldloc_0..3 / Ldloc_S。
            var skip = new HashSet<int>();
            var runStart = new HashSet<int>();
            var runLabels = new Dictionary<int, List<System.Reflection.Emit.Label>>();
            for (int k = 1; k < hitIdx.Count; k++)
            {
                int callAt = hitIdx[k];
                int start = callAt - 1;
                if (start < 0) return IL.Copy(src);
                CodeInstruction prev = src[start];
                if (prev == null) return IL.Copy(src);
                if (!(prev.opcode == OpCodes.Ldarg_0 || prev.opcode == OpCodes.Ldarg_1
                      || prev.opcode == OpCodes.Ldloc_0
                      || prev.opcode == OpCodes.Ldloc_1 || prev.opcode == OpCodes.Ldloc_2
                      || prev.opcode == OpCodes.Ldloc_3 || prev.opcode == OpCodes.Ldloc_S))
                    return IL.Copy(src);   // 不是简单的取 pane ⇒ 放弃
                skip.Add(start);
                skip.Add(callAt);
                runStart.Add(start);
                
                
                //   直接丢弃 ⇒ 「branches to a label that no instruction carries」。
                
                List<System.Reflection.Emit.Label> lb = new List<System.Reflection.Emit.Label>();
                if (prev.labels != null) lb.AddRange(prev.labels);
                CodeInstruction cur = src[callAt];
                if (cur != null && cur.labels != null) lb.AddRange(cur.labels);
                runLabels[start] = lb;
            }

            var result = new List<CodeInstruction>(src.Count + 3);
            int first = hitIdx[0];
            for (int i = 0; i < src.Count; i++)
            {
                if (skip.Contains(i))
                {
                    if (runStart.Contains(i))
                    {
                        CodeInstruction ld = new CodeInstruction(OpCodes.Ldloc, cache);
                        List<System.Reflection.Emit.Label> lb;
                        if (runLabels.TryGetValue(i, out lb) && lb != null && lb.Count > 0)
                            ld.labels.AddRange(lb);
                        result.Add(ld);
                    }
                    continue;   // 跳过被替换掉的指令
                }
                result.Add(src[i]);
                if (i == first)
                {
                    
                    
                    
                    
                    
                    
                    
                    //   与改写前逐路径栈合法一致，且与「第 1 次结果是否被立即消费」无关。
                    result.Add(new CodeInstruction(OpCodes.Dup));
                    result.Add(new CodeInstruction(OpCodes.Stloc, cache));
                }
            }
            applied = true;
            return result;
        }

        // ══ 锚点判据（必须能失败）══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2264要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2264宿主代际=" + Gate.HostGenerationName
                     + "，CurTabs 重复求值的 IL 形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (utilType == null) return "G2264原 RimWorld.InspectPaneUtility 类型缺失";
            if (iInspectPaneType == null) return "G2264原 RimWorld.IInspectPane 类型缺失";
            if (iTabType == null) return "G2264原 RimWorld.ITab 类型缺失";
            if (mPaneWidthFor == null) return "G2264原 InspectPaneUtility.PaneWidthFor(IInspectPane) 缺失";
            if (mStillValid == null) return "G2264原 ITab.StillValid getter 缺失";
            if (mGetCurTabs == null) return "G2264原 IInspectPane.CurTabs getter 缺失";
            if (!mPaneWidthFor.IsStatic)
                return "G2264原 PaneWidthFor 非静态（1.7 实测为 static），压栈形态前提不成立";
            if (mStillValid.IsStatic)
                return "G2264原 ITab.StillValid 为静态（1.7 实测为实例属性），压栈形态前提不成立";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2264解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不据此判定 IL 形态不符";

            string why;
            string r1 = CheckCurTabsCalls(mPaneWidthFor, PwfInstrs, PwfCurTabsCalls, "PaneWidthFor", out why);
            if (r1 != null) return r1;
            string r2 = CheckCurTabsCalls(mStillValid, SvInstrs, SvCurTabsCalls, "ITab.get_StillValid", out why);
            if (r2 != null) return r2;

            // —— 负对照：4 条编造成员名必须解析为精确 0 ——
            int fake = 0;
            fake += AccessTools.Method(utilType, "PaneWidthForZZZ_S206_1", new Type[] { iInspectPaneType }, null) == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(iInspectPaneType, "CurTabsZZZ_S206_1") == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(iTabType, "StillValidZZZ_S206_1") == null ? 0 : 1;
            fake += AccessTools.TypeByName("RimWorld.InspectPaneUtilityZZZ_S206_1") == null ? 0 : 1;
            if (fake != 0) return "G2264负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        // 逐条统计 get_CurTabs 命中数与指令索引，断言 =expectCalls 且总指令数 = expectInstrs
        private static string CheckCurTabsCalls(MethodInfo mi, int expectInstrs, int expectCalls,
                                                string tag, out string why)
        {
            why = null;
            List<CodeInstruction> body;
            if (!TryDecode(mi, out body, out why))
                return "G2264原 " + tag + " IL 解码失败：" + why;
            int n = 0, nCallTotal = 0, nNullOperand = 0;
            var idxs = new List<int>();
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var m = ci.operand as MethodInfo;
                if (m == null) { nNullOperand++; continue; }
                nCallTotal++;
                if (m.Name == mGetCurTabs.Name && m.GetParameters().Length == 0) { n++; idxs.Add(i); }
            }
            if (nCallTotal == 0)
                return "G2264解码器自证失败：" + tag + " 内 call 目标解析数为 0（null 操作数 "
                     + nNullOperand + "）—— 不据此判定 IL 形态不符";
            if (n != expectCalls)
                return "G2264原 " + tag + " 的 get_CurTabs 调用数=" + n + "，要求" + expectCalls
                     + "（1.7 实测 " + expectCalls + " 次；形态漂移）";
            if (body.Count != expectInstrs)
                return "G2264原 " + tag + " 指令数=" + body.Count + "，要求" + expectInstrs + "（1.7 指纹漂移）";
            why = "idx=[" + string.Join(",", idxs.ConvertAll(x => x.ToString()).ToArray()) + "]";
            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch { }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch { ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2264 CurTabs 收敛：PaneWidthFor 3->1=" + pwfInstalled + "(" + pwfWhy + ")"
                 + " ITab.get_StillValid 2->1=" + svInstalled + "(" + svWhy + ")";
        }
    }
}
