// G2300 · WindowStack.UpdateImmediateWindowsList 的 O(windows×requests) 双层匹配降为 O(windows+requests)

// 合同：G2300.D9.6.windowstack-immediatewindow-match.v1
//

// 「…immediateWindowsRequests 与窗口复用查询每帧叠加；这些伪窗口在 WindowStack 正式窗口列表中与常规窗口混排，
//   绘制排序成本计入全栈 windowStackOnGUITmpList 两轮复制遍历；
//   UpdateImmediateWindowsList 每帧全窗口复制+双层循环 O(windows×requests) 匹配核销，随消息数与活跃 tip 数增长占用 WindowStack 更新循环。」
// 证据：UpdateImmediateWindowsList 全窗口复制 + 双层循环；
//   ImmediateWindow 线性查 ID。
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll，版本 1.7，实测）══

//   [ 0- 4] if (UnityEngine.Event.current.type != EventType.Layout /*7*/) return;   ← 只在 Layout 趟跑

//   [ 8-12] updateImmediateWindowsListTmpList.AddRange(windows);                   ← ★ 全窗口复制（O(windows)）
//   外层：for (i = 0; i < tmpList.Count; i++)                                     （[13-15] 初始化，[16-22] 条件）


//   内层：                                                          ← ★★ O(windows×requests) 本模块的核心目标
//   [28-31]   requests[j]（immediateWindowsRequests.get_Item(j)）






//   内层尾：
//   [50-51]   if (found) continue;                                                ← 命中即**不**移除
//   [52-59]   else TryRemove(tmpList[i]) 并从 tmpList 删除；                       ← 未命中即移除
//   [60-68]   i++

//   [72]      return
// ⚠ 极性判据（改写时最容易搞反）：**found=true ⇒ 跳过移除；found=false ⇒ 移除。**
//
// ══ 三、机制（prefix 建集合 + transpiler 把内层线性扫换成集合查询）══
// · Prefix：在原体进入时，用 immediateWindowsRequests 的全部 ID 建一个 HashSet<int>，存进静态字段。
//   代价 O(requests)，**每次只付一次**，替掉原来每个窗口各付一次的 O(requests) 全扫。


//     （这 5 条**直接复用原指令对象**，不重新解析任何成员）
//     + call bool G2300.IsRequested(int32)   ← 查 HashSet

//   ⇒ 原体的 `if (found) continue;` 之后一字未动。
//
// ⚠⚠ 为什么**一个标签都不新建**（这是本模块最重要的设计约束）


//   原版两条分支的**共同后继就是 [50]**，所以「算一次 found → 落流到 [50]」与原语义逐条等价。
//   ⇒ 因此本模块**不触碰任何 Label**：不 new Label()、不借 ILGenerator 的标签、
//     也就完全绕开了「两次 new Label() 相等 ⇒ 多分支塌成同一落点 ⇒ Stack underflow」这个坑。
//   ⇒ 转译器第二参签名严格为 `IEnumerable<CodeInstruction>`（不是 IList<>）。
//   ⇒ 失败路径**绝不 yield break**：任何一处形状对不上就交还原指令列表，原体一字未改。
//


//            这一串的起点（1.7 实测为 [32]）；




//
// ══ 四、⚠ 本条目是**部分承载**，缺哪条路径（缺一条即属部分覆盖）══

//   ① Letter 悬停窗固定 ID 2768333、全部信件共用一个 ImmediateWindow ID —— **未消**
//      （ID 分配策略属行为面，改它会改变悬停窗语义，⛔ 不做）；


//   ③ 每个活跃 tip 的 153*uniqueId+62346、uniqueId 混算碰撞面 —— **未消**（同上，且碰撞属行为面）；
//   ④ 伪窗口与常规窗口混排、windowStackOnGUITmpList 两轮复制遍历 —— **未消**（属绘制排序链）；

//      快照；改成直接遍历 windows 需要重写移除语义，风险高于收益，本次不做）；

// ⇒ 6 条里只覆盖 1 条，且该条自身还剩「全窗口复制」这半个 O(windows) ⇒ 该条仍记 **尚未完全覆盖**（部分覆盖），
//   模块列填 G2300（模块归属与条目状态正交）。
//
// ══ 五、行为差异面（逐字；行为差异不能一句带过，这里点名到具体差异）══
//   · **完全可观察行为逐条等价**：found 的取值与原版同一条比较式（requests[j]==tmpList[i].ID 任一命中）
//     在集合上的存在性查询**判定结果完全相同** ⇒ 移除集合完全相同 ⇒ 窗口栈结果逐条相同。

//     由于该比较**没有副作用**（读 int、读 ID，不写任何字段），顺序不影响结果，只影响耗时。
//   · Prefix 只建集合、不改任何字段、不跳原体 ⇒ 极性风险为零。
//   · 未激活时 s_ids 保持 null，IsRequested 回退直扫原请求列表（原版线性查找语义）；仅实例/字段/列表本身不可用时返回 **true**（＝跳过移除），
//     这是**保守侧**退化：窗口可能多留一个 Layout 事件，但绝不会把「正在请求中」的悬停/消息/tip 窗口误删。
//   · 不影响任何存档字段、不影响窗口 ID 分配、不影响绘制顺序。
//
// ══ 六、安全阀（全部 fail-safe）══
//   · Transpiler：形状任一处对不上 ⇒ **返回原 instructions 原样交还**（不 yield break）；
//     转换过程中抛异常 ⇒ catch 后同样交还原列表 ⇒ 模块退化为「什么都没做」；



//
// ══ 七、R4 生效性判定 ══
// 门槛是**集合规模**（requests 条数 × windows 条数 > 0 时即生效），不是时间窗口、不是节奏常量：

//     immediateWindowsRequests 由信件(2768333)/消息(HashCombineInt)/tip(153*uniqueId+62346) 三链每帧填充；
//   · 只要 windows ≥ 2，本模块就一定比原版少扫一整轮 ⇒ 长局里 windows 越多收益越大；
//   · 与 1.7 任何节奏常量无关；requests 为空时集合为空、IsRequested 全 false，
//     与原版「空列表 ⇒ found 恒 false ⇒ 全部移除」**判定一致**，不是新行为。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2300", "WindowStack.UpdateImmediateWindowsList 的 O(windows×requests) 双层匹配降为 O(windows+requests)（哈希集合核销）", 2, HostGen.V17)]
    public static class G2300
    {
        public static ModuleState State;
        public const string ContractId = "G2300.D9.6.windowstack-immediatewindow-match.v1";

        // ── 1.7 IL 实读指纹（IL 探针实测，不手数）──
        private const int UiInstrs = 73;      // UpdateImmediateWindowsList 实测 73 条
        private const int UiCodeSize = 178;  
        private const int TmpListRefs = 6;     
        private const int ClearCalls = 2;      // 实读：Clear 调用 2 次（[7] tmpList.Clear、[71] immediateWindowsRequests.Clear）
        private const int AnchorIdx = 33;     
        private const int StartOffset = 5;    
        private const int EndOffset = 16;     

        public const string ContractDescription =
            "本模块**部分承载**该条目：只消「UpdateImmediateWindowsList 每帧对\n" +
            "immediateWindowsRequests 做 O(windows×requests) 双层线性匹配核销」这一条路径。\n" +
            "1.7 IL 实读（宿主程序集 sha256=eb0826b8…c761c9f23，实测）\n" +
            "  ▓ Verse.WindowStack::UpdateImmediateWindowsList codeSize=178 / 73 条\n" +
            "    [0-4] Event.current.type != Layout ⇒ return（只在 Layout 趟跑）；\n" +
            "    [5-12] updateImmediateWindowsListTmpList.Clear + AddRange(windows) ← 每帧全窗口复制；\n" +
            "    [13-22] 外层 for：IsImmediateWindow(tmpList[i])；\n" +
            "    [23-27] found=false; j=0; goto 内层头；\n" +
            "    [28-49] 内层：requests[j] vs tmpList[i].ID，命中则 found=true，否则 j++ 直到末尾 ← **核心目标**；\n" +
            "    [50-51] if (found) continue;\n" +
            "    [52-59] else TryRemove(tmpList[i]);\n" +
            "    [69-71] immediateWindowsRequests.Clear()。\n" +
            "  ⚠ 极性：found=true ⇒ **跳过**移除；found=false ⇒ 移除。\n" +
            "机制：Prefix 用 immediateWindowsRequests 建 HashSet<int>（每次 O(requests) 一次）；\n" +
            "  Transpiler 把 [28..49] 这 22 条换成「读 tmpList[i].ID → 查 HashSet → 写 found」7 条。\n" +
            "⚠⚠ 本模块**一个标签都不新建**：取出 [28..49] 后原 [40] br.s 与原 [49] blt.s 一并消失，\n" +
            "  执行流从替换块**自然落流**到原 [50] ldloc.1 —— 而那正是原两条分支的共同后继 ⇒ 逐条等价。\n" +
            "  ⇒ 完全绕开「两次 new Label() 相等 ⇒ 多分支塌成同一落点 ⇒ Stack underflow」这个坑。\n" +
            "  ⇒ 转译器第二参严格为 IEnumerable<CodeInstruction>；失败路径交还原指令列表，**绝不 yield break**。\n" +
            "  ⇒ 替换块里那 5 条取键指令**直接复用原指令对象**，不重新解析任何成员。\n" +
            "行为差异面：可观察行为逐条等价 —— 存在性查询与线性全扫的判定结果完全相同 ⇒ 移除集合相同。\n" +
            "  差异只在比较顺序，而该比较无副作用（只读 int 与 ID），故顺序不影响结果。\n" +
            "  Prefix 只建集合、不改字段、不跳原体；未激活时 s_ids 保持 null，IsRequested 回退直扫原请求列表（原版语义）；\n" +
            "  仅实例/字段/列表本身不可用时才返回 true（当作已请求 ⇒ 跳过移除）—— 保守侧退化，不会误删正在请求中的窗口。\n" +
            "⚠ 覆盖条目：即时窗口匹配相关条目 —— ⚠ **部分承载，条目记「尚未完全覆盖」**。\n" +
            "  该条目的详细说明点名 6 条路径，本模块只消第 ⑥ 条的**双层匹配那一半**：\n" +
            "   ① Letter 悬停窗固定 ID 2768333 全信件共用 —— **未消**（ID 策略属行为面）；\n" +
            "   ② 消息侧 Gen::HashCombineInt 独立 ID —— **未消**（实测 20 条 / 4 参 58 条，纯整数运算无可消成本）；\n" +
            "   ③ tip 侧 153*uniqueId+62346 与 uniqueId 碰撞面 —— **未消**（同上，且碰撞属行为面）；\n" +
            "   ④ 伪窗口与常规窗口混排、windowStackOnGUITmpList 两轮复制遍历 —— **未消**（属绘制排序链）；\n" +
            "   ⑤ 每帧**全窗口复制** IL[5-12] Clear+AddRange —— **未消**（tmpList 是为边遍历边 TryRemove 而存在的快照）；\n" +
            "   ⑥ O(windows×requests) 双层匹配核销 IL[28-49] —— **已消**（本模块全部作用面）。\n" +
"  多条路径须逐条覆盖，缺一条即属部分覆盖 ⇒ 不得记已修复。\n" +
            "  · **即时窗口更新相关条目** —— 本模块**部分承载**该条（同一机制、同一核心目标）：\n" +
            "    该条目点名的 8 个成员里，`Verse.WindowStack::UpdateImmediateWindowsList` 的\n" +
            "    「每 Repaint O(即时窗×请求) 嵌套对账」**已消**（即上方 IL[28-49] 核心目标）；\n" +
            "    其余成员（`ImmediateWindow` 每调用 O(w) ID 扫描与 8 字段重写、请求表登记、\n" +
            "    `AddNewImmediateWindow`/`InsertAtCorrectPositionInList`、`Message::Draw`/\n" +
            "    `FeedbackItem::DrawFloatingText`/`InspectTabBase::DoTabGUI` 的调用点闭包、\n" +
            "    `Text::CalcSize` 记忆化）**均未消** ⇒ 按部分覆盖不得记已修复的口径，该条目记「**尚未完全覆盖**」。\n" +
            "安全阀：形状任一处不符 ⇒ 交还原指令列表；转换抛异常 ⇒ 交还原列表（退化为什么都不做）；\n" +
            "  Validate 断言 73 条 / codeSize 178 / Clear=2 / tmpList 字段引用=6 / IsImmediateWindow=1 / TryRemove=1；\n" +
            "  负对照 3 条编造成员名必须解析为 0；解码器表条目过少时不作 IL 判负。\n" +
            "R4 生效性判定：门槛是集合规模（requests×windows > 0 即生效），与节奏常量无关；\n" +
            "  IL[69-71] 证实 requests 由信件/消息/tip 三链每帧填充；windows ≥ 2 时必省一整轮扫描。\n" +
            "  requests 为空时全 false，与原版「空列表 ⇒ found 恒 false ⇒ 全部移除」判定一致，不是新行为。\n" +
            "补丁目标：Verse.WindowStack::UpdateImmediateWindowsList()（prefix + transpiler + finalizer）。";

        private static Type wsType;
        private static MethodInfo mUi;
        private static FieldInfo fTmpList;
        private static FieldInfo fRequests;
        private static MethodInfo miIsRequested;
        private static bool resolved;

        /// <summary>当帧 immediateWindowsRequests 的 ID 集合；null = 未激活/建不起来 ⇒ IsRequested 回退直扫原列表。</summary>
        [ThreadStatic] private static HashSet<int> s_ids;
        /// <summary>当前帧的 WindowStack 实例；供 IsRequested 在 s_ids 为 null 时回退直扫原请求列表。</summary>
        [ThreadStatic] private static object s_curInstance;

        private struct ScopeState
        {
            public HashSet<int> PrevIds;
            public object PrevInstance;
            public bool Entered;
        }
        /// <summary>主线程复用的整型集合缓冲，避免每帧分配新 HashSet。</summary>
        private static readonly HashSet<int> s_poolSet = new HashSet<int>();
        /// <summary>重入深度：非主线程或嵌套调用一律走局部集合，避免清空外层正在使用的共享缓冲。</summary>
        [ThreadStatic] private static int reentryDepth;
        private static long built, calls, guarded;
        // ★ RimLean 特敏探针：Slot=manifest行号(281)，打点见 Prefix（Probe.S2SlotsReady 门控；Transpiler 安装期改写经既有 Report 计数，IsRequested 在转译体內逐窗调用不计槽防扇出重复计）。
        private const int Slot = 278;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            wsType = AccessTools.TypeByName("Verse.WindowStack");
            if (wsType == null) return;
            mUi = AccessTools.Method(wsType, "UpdateImmediateWindowsList", Type.EmptyTypes);
            fTmpList = AccessTools.Field(wsType, "updateImmediateWindowsListTmpList");
            fRequests = AccessTools.Field(wsType, "immediateWindowsRequests");
            var own = typeof(G2300).GetMethod("IsRequested",
                BindingFlags.Static | BindingFlags.NonPublic);
            miIsRequested = own;
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mUi != null) list.Add(mUi);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mUi == null || miIsRequested == null) return;
            harmony.Patch(mUi, prefix: P(nameof(Prefix)), transpiler: P(nameof(Transpiler)), finalizer: P(nameof(Finalizer)));
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G2300).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        /// <summary>转译后的代码调用它：判断该窗口 ID 是否出现在本帧的 immediateWindowsRequests 里。</summary>
        private static bool IsRequested(int id)
        {
            var set = s_ids;
            if (set != null) return set.Contains(id);
            // 未激活（软旁路）回退：s_ids 为 null 时直扫原请求列表（原版线性查找语义）。
            object inst = s_curInstance;
            if (inst == null || fRequests == null) return true;
            object raw;
            try { raw = fRequests.GetValue(inst); }
            catch (Exception) { return true; }
            var typed = raw as List<int>;
            if (typed != null) return typed.Contains(id);
            var list = raw as System.Collections.IList;
            if (list == null) return true;
            for (int i = 0; i < list.Count; i++)
            {
                if (Convert.ToInt32(list[i]) == id) return true;
            }
            return false;
        }

        /// <summary>每次原体进入时把实例的请求 ID 收成哈希集合（O(requests) 一次，替掉 O(windows×requests)）；状态经 __state 交 Finalizer 在原体后还原。</summary>
        private static void Prefix(object __instance, out ScopeState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = new ScopeState { PrevIds = s_ids, PrevInstance = s_curInstance, Entered = true };
            bool pooled = Gate.MainThread && reentryDepth == 0;
            reentryDepth++;
            s_curInstance = __instance;
            s_ids = null;
            try
            {
                if (State != null && !State.Active) return;
                if (__instance == null || fRequests == null) { guarded++; if (meter) ModuleProbe.Miss(Slot); return; }
                object raw = fRequests.GetValue(__instance);
                var typed = raw as List<int>;
                if (typed != null)
                {
                    HashSet<int> set = pooled ? s_poolSet : new HashSet<int>(typed.Count);
                    set.Clear();
                    for (int i = 0; i < typed.Count; i++) set.Add(typed[i]);
                    s_ids = set;
                    built++; if (meter) ModuleProbe.Hit(Slot);
                    return;
                }
                var list = raw as System.Collections.IList;
                if (list == null) { guarded++; if (meter) ModuleProbe.Miss(Slot); return; }
                HashSet<int> fallbackSet = pooled ? s_poolSet : new HashSet<int>(list.Count);
                fallbackSet.Clear();
                for (int i = 0; i < list.Count; i++) fallbackSet.Add(Convert.ToInt32(list[i]));
                s_ids = fallbackSet;
                built++; if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2300", e); s_ids = null; guarded++; }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, ScopeState __state)
        {
            if (__state.Entered)
            {
                reentryDepth--;
                s_ids = __state.PrevIds;
                s_curInstance = __state.PrevInstance;
                if (Gate.MainThread && reentryDepth == 0) s_poolSet.Clear();
            }
            return __exception;
        }

        /// <summary>
        
        /// ⚠ 第二参必须是 IEnumerable&lt;CodeInstruction&gt;（IList&lt;&gt; 会在隔一帧抛 NullReferenceException）。
        /// ⚠ 失败路径**绝不 yield break** —— 一律把原 instructions 原样交还。
        /// </summary>
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            try
            {
                if (fTmpList == null || fRequests == null) return list;
                if (miIsRequested == null) return list;
                if (list.Count != UiInstrs) return list;      // 形态漂移 ⇒ 原样交还

                
                int anchor = -1;
                for (int i = 0; i + 4 < list.Count; i++)
                {
                    if (list[i].opcode != OpCodes.Ldfld) continue;
                    if (!(list[i].operand as FieldInfo == fTmpList)) continue;
                    if (list[i + 1].opcode != OpCodes.Ldloc_0) continue;
                    if (list[i + 2].opcode != OpCodes.Callvirt) continue;
                    if (list[i + 3].opcode != OpCodes.Ldfld) continue;
                    if (list[i + 4].opcode != OpCodes.Bne_Un_S) continue;
                    anchor = i;
                    break;
                }
                if (anchor < 0) return list;
                if (anchor != AnchorIdx) return list;         // 位置与 1.7 实测不符 ⇒ 放弃

                int start = anchor - StartOffset;
                int end = anchor + EndOffset;
                if (start < 0 || end >= list.Count) return list;

                
                if (list[start].opcode != OpCodes.Ldarg_0) return list;
                if (list[start + 1].opcode != OpCodes.Ldfld) return list;
                if (!(list[start + 1].operand as FieldInfo == fRequests)) return list;
                if (list[start + 2].opcode != OpCodes.Ldloc_2) return list;
                if (list[start + 3].opcode != OpCodes.Callvirt) return list;
                if (list[start + 4].opcode != OpCodes.Ldarg_0) return list;
                if (list[start + 5].opcode != OpCodes.Ldfld) return list;
                if (!(list[start + 5].operand as FieldInfo == fTmpList)) return list;
                if (list[start + 6].opcode != OpCodes.Ldloc_0) return list;
                if (list[start + 7].opcode != OpCodes.Callvirt) return list;
                if (list[start + 8].opcode != OpCodes.Ldfld) return list;
                if (list[start + 9].opcode != OpCodes.Bne_Un_S) return list;

                
                if (list[anchor + 5].opcode != OpCodes.Ldc_I4_1) return list;
                if (list[anchor + 6].opcode != OpCodes.Stloc_1) return list;
                if (list[anchor + 7].opcode != OpCodes.Br_S) return list;
                if (list[anchor + 8].opcode != OpCodes.Ldloc_2) return list;
                if (list[anchor + 9].opcode != OpCodes.Ldc_I4_1) return list;
                if (list[anchor + 10].opcode != OpCodes.Add) return list;
                if (list[anchor + 11].opcode != OpCodes.Stloc_2) return list;
                if (list[anchor + 12].opcode != OpCodes.Ldloc_2) return list;
                if (list[anchor + 13].opcode != OpCodes.Ldarg_0) return list;
                if (list[anchor + 14].opcode != OpCodes.Ldfld) return list;
                if (!(list[anchor + 14].operand as FieldInfo == fRequests)) return list;
                if (list[anchor + 15].opcode != OpCodes.Callvirt) return list;
                if (list[anchor + 16].opcode != OpCodes.Blt_S && list[anchor + 16].opcode != OpCodes.Blt) return list;

                
                if (list[end + 1].opcode != OpCodes.Ldloc_1) return list;
                if (list[end + 2].opcode != OpCodes.Brtrue_S && list[end + 2].opcode != OpCodes.Brtrue) return list;

                // ── 构造替换块 ──
                var block = new List<CodeInstruction>(7);
                block.Add(new CodeInstruction(OpCodes.Ldarg_0));
                block.Add(new CodeInstruction(OpCodes.Ldfld, fTmpList));
                block.Add(new CodeInstruction(OpCodes.Ldloc_0));
                
            
            //   Mono.Cecil 重写方法体时抛 ArgumentException("opcode") ⇒ 整模块挂不上。
            block.Add(new CodeInstruction(OpCodes.Callvirt, list[start + 7].operand));
                block.Add(new CodeInstruction(OpCodes.Ldfld, list[anchor + 3].operand));
                block.Add(new CodeInstruction(OpCodes.Call, miIsRequested));
                block.Add(new CodeInstruction(OpCodes.Stloc_1));

                
                // 1.7 实测（IL 逐条读出）这 22 条里有 3 个 label：
                
                
                
                // 原写法把这 22 条整体换成 7 条全新指令，标签一个都没带过去 ⇒
                
                // Harmony 3 直接拒绝发射整个补丁：
                
                // ⇒ 把这三个 label 全部搬到替身首条 rep[0]（替换块正好占据原 [28] 的位置）：
                //   · L3 是**承重**的那个：原 [27] 跳进内层循环的条件头，新代码里这一整段
                //     由「算一次 found」的替换块代表 ⇒ 落点搬到 rep[0] 才是等价的位置。
                //   · L4 / L6 的引用方（原 [37] / 原 [49]）都在被取走的范围之内，替换后已无引用方，
                //     一并搬过去只为保证「万一某个 1.7 补丁版本把分支打进这块」也不会产出悬空标签
                //     （与 G432 / G752 同纪律）。
                List<Label> moved = new List<Label>();
                for (int k = start; k <= end; k++)
                {
                    if (list[k].labels == null || list[k].labels.Count == 0) continue;
                    for (int m = 0; m < list[k].labels.Count; m++)
                    {
                        Label l = list[k].labels[m];
                        if (!moved.Contains(l)) moved.Add(l);
                    }
                    list[k].labels.Clear();
                }
                for (int m = 0; m < moved.Count; m++)
                    if (!block[0].labels.Contains(moved[m])) block[0].labels.Add(moved[m]);

                var result = new List<CodeInstruction>(list.Count - (end - start + 1) + block.Count);
                for (int i = 0; i < start; i++) result.Add(list[i]);
                for (int i = 0; i < block.Count; i++) result.Add(block[i]);
                for (int i = end + 1; i < list.Count; i++) result.Add(list[i]);
                calls++;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2300", e);
                guarded++;
                return list;      // ⚠ 失败 ⇒ 交还原指令列表，绝不 yield break
            }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2300要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2300宿主代际=" + Gate.HostGenerationName
                     + "，窗口栈形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (wsType == null) return "G2300原 Verse.WindowStack 类型缺失";
            if (mUi == null) return "G2300原 WindowStack.UpdateImmediateWindowsList() 缺失";
            if (mUi.IsStatic) return "G2300原 UpdateImmediateWindowsList 是静态（1.7 实测为实例方法）";
            if (fTmpList == null) return "G2300原 WindowStack.updateImmediateWindowsListTmpList 字段缺失";
            if (fTmpList.IsStatic) return "G2300原 WindowStack.updateImmediateWindowsListTmpList 是静态（1.7 实测为实例字段）";
            if (fRequests == null) return "G2300原 WindowStack.immediateWindowsRequests 字段缺失";
            if (fRequests.IsStatic) return "G2300原 WindowStack.immediateWindowsRequests 是静态（1.7 实测为实例字段）";
            MethodInfo mPre = typeof(G2300).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null || mPre.GetParameters().Length != 2 || mPre.GetParameters()[0].Name != "__instance"
                || mPre.GetParameters()[1].Name != "__state" || !mPre.GetParameters()[1].ParameterType.IsByRef)
                return "G2300前缀签名自检失败：必须接收 __instance 与 out __state 参数";
            MethodInfo mFin = typeof(G2300).GetMethod("Finalizer", BindingFlags.Static | BindingFlags.NonPublic);
            if (mFin == null || mFin.ReturnType != typeof(Exception) || mFin.GetParameters().Length != 2
                || mFin.GetParameters()[0].Name != "__exception" || mFin.GetParameters()[0].ParameterType != typeof(Exception)
                || mFin.GetParameters()[1].Name != "__state" || mFin.GetParameters()[1].ParameterType != typeof(ScopeState))
                return "G2300最终器签名自检失败：必须返回 Exception 并接收 __exception/__state 参数";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2300解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body; string why;
            if (!TryDecode(mUi, out body, out why))
                return "G2300原 UpdateImmediateWindowsList IL 解码失败：" + why;
            if (body.Count != UiInstrs)
                return "G2300原 UpdateImmediateWindowsList 指令数=" + body.Count + "，要求" + UiInstrs + "（1.7 指纹漂移）";
            if (mUi.GetMethodBody() == null
                || mUi.GetMethodBody().GetILAsByteArray().Length != UiCodeSize)
                return "G2300原 UpdateImmediateWindowsList codeSize 漂移（1.7 实测 " + UiCodeSize + "）";

            int nClear = 0, nTmpRef = 0, nIsImm = 0, nTryRemove = 0, nCallTotal = 0, nNullOp = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if ((ci.opcode == OpCodes.Ldfld || ci.opcode == OpCodes.Ldsfld)
                    && ci.operand as FieldInfo == fTmpList) nTmpRef++;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNullOp++; continue; }
                nCallTotal++;
                if (mi.Name == "Clear") nClear++;
                else if (mi.Name == "IsImmediateWindow") nIsImm++;
                else if (mi.Name == "TryRemove") nTryRemove++;
            }
            if (nCallTotal == 0)
                return "G2300解码器自证失败：方法内 call 目标解析数为 0（null 操作数 " + nNullOp + "）—— 不作 IL 判负";
            if (nTmpRef != TmpListRefs)
                return "G2300原 tmpList 字段引用数=" + nTmpRef + "，要求 " + TmpListRefs + "（形态漂移）";
            if (nClear != ClearCalls)
                return "G2300原 Clear 调用次数=" + nClear + "，要求 " + ClearCalls + "（形态漂移）";
            if (nIsImm != 1)
                return "G2300原 IsImmediateWindow 调用次数=" + nIsImm + "，要求 1（形态漂移）";
            if (nTryRemove != 1)
                return "G2300原 TryRemove 调用次数=" + nTryRemove + "，要求 1（形态漂移）";

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(wsType, "UpdateImmediateWindowsListZZZ_S216_1", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(wsType, "immediateWindowsRequestsZZZ_S216_1") == null ? 0 : 1;
            fake += AccessTools.Field(wsType, "updateImmediateWindowsListTmpListZZZ_S216_1") == null ? 0 : 1;
            if (fake != 0) return "G2300负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody mbody = null;
            try { mbody = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (mbody == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = mbody.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2300", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2300", e); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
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
                catch (Exception e) { Probe.ReportException(Slot, "G2300", e); ci.operand = null; }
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
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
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
            return "G2300 集合已建=" + built + " 转译成功=" + calls
                 + " 当帧ID数=" + (s_ids == null ? -1 : s_ids.Count) + " guarded=" + guarded;
        }
    }
}
