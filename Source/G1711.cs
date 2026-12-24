// G1711 — IncidentQueue.Add 的「入队后整表 List.Sort」→ 按 FireTick 二分有序插入

//

//   RimWorld.IncidentQueue::Add(QueuedIncident) 里的
//   「先 List.Add 追加到尾部，再对整表 List.Sort((a,b)=>a.FireTick.CompareTo(b.FireTick))」
//   —— 每次入队一条就把整队列重排一遍，本应为 O(log n) 的有序插入用 O(n log n) 全排序实现。
//


//








//

//     所以每入队一次的**真实成本**不是「委托分配」，而是 **List.Sort 的 O(n log n) 次比较
//     + 每次比较一次 Comparison<T> 委托间接调用 + 比较体内两次 QueuedIncident::get_FireTick 调用virt**。
//     本模块消除的正是这整段。
//




//     ⇒ 比较器逐字等价于 `a.FireTick.CompareTo(b.FireTick)`，**升序、只比 FireTick**。
//        本模块的二分插入谓词正是照这一条建立，并在 Validate() 里把它当**等价性命门**锁死。
//
// 不变式取证（为什么「有序」这个前提在 1.7 上恒成立 —— 全程序集字段访问点实扫）：
//   queuedIncidents 是 **private** 字段，1.7 全程序集只有 8 个方法碰它：
//     get_Count / get_DebugQueueReadout / Clear / ExposeData / Add / IncidentQueueTick
//     / Notify_MapRemoved / <GetEnumerator>d__5::MoveNext
//   其中
//     · **Add 是唯一的插入点**（只有它调 List.Add）⇒ 没有第二条旁路能塞进未排序元素；
//     · Clear()      = List.Clear()                      —— 保序（清空）；
//     · Notify_MapRemoved(Map) = List.RemoveAll(Predicate)—— **保序**（RemoveAll 保持幸存元素相对次序）；
//     · IncidentQueueTick = List.Remove(item)            —— **保序**（删第一条匹配，只左移其后元素的引用腾出槽位，其余元素相对次序不变）；
//     · ExposeData() = Scribe_Collections::Look(ref, …)  —— 按存档顺序恢复，存档写出时列表已是有序；
//     · 其余三个只读。
//   ⇒ 「入队时列表已按 FireTick 升序」是 1.7 的**结构性不变式**。
//   ⚠ 即便如此，Prefix 仍**每次都先做一次 O(n) 有序性自检**，任何一条不满足即**放行原版**
//     （让原版 Sort 自己修），把前提从「不变式」降级为「有验证的假设」。
//
// 等价性证明（为什么逐条等价）：
//   1. 后置条件相同：原版 = Add 后整表 Sort ⇒ 结果是「原元素 + 新元素」按 FireTick 升序；
//      本模块 = 二分定位后 List.Insert ⇒ 结果同样是「原元素 + 新元素」按 FireTick 升序。
//   2. 元素多重集相同：只做一次插入，**不删任何既有元素、不改任何既有元素的字段**。

//   4. **相等键的次序**：原版 `List.Sort(Comparison<T>)` 在 .NET 上是**非稳定**排序，
//      相等键之间的相对次序本就是**未指定**的（实现细节），不构成任何可依赖契约；
//      本模块取「上界」语义（第一个 FireTick > key 的位置），把新元素放在**所有相等键之后**
//      —— 这是满足同一比较器的**合法输出之一**，不违反任何原版契约。
//      ⚠ 唯一可观测差异：同 tick 命中的多条事件，其**触发先后**可能与原版不同
//        （IncidentQueueTick 是**倒序**遍历，等 FireTick 时后入队者先触发）。
//        原版该次序本就不稳定 ⇒ 无契约被破坏。此点已计入 behavior_risk。
//   5. 消费方不变：IncidentQueueTick / GetEnumerator / DebugQueueReadout / Count 都只读列表，
//      拿到的仍是同一批元素、同一个升序。

//      **本来就丢弃** Add(QueuedIncident) 的返回值 ⇒ 本模块改返回值对它零影响。
//
// 设计优先序：① 能 postfix 就不 prefix ② 精确锚点 ③ 避第三方挂载点 ④ 少用 transpiler。
//   本模块用 **Prefix + 完全短路**（①的主动形态）：
//   · 为什么不用 postfix：postfix 只能在原版**已经把整表排完**之后做事，那时成本已经付掉了，
//     没有任何可省的部分 —— 必须是 prefix 在 Sort 发生**之前**接管。

//     栈形状复杂；而 Prefix 完全跳过原方法体，语义面更小、可证性更强。
//   · 精确锚点：Targets 唯一命中 `Add(QueuedIncident)`（单方法精确签名），不用宽泛 Target。
//   · 不碰第三方挂载面：本靶无其他模块认领。
//
// 生效性闸：本模块**不含**时间窗口 / 节奏门 / 计数门 —— 每次 Add 调用即消除当次 O(n log n) 全排序。
//   无「窗口 < 节奏 ⇒ 静默空转」的可能。
//   ⚠ 唯一的长度门 MaxOrderedScan 是**正确性兜底**（超限则放行原版），不是节流器，
//     且它只会在「队列异常大」时**退化为不优化**，永不导致静默空转。
//
// 失败安全：一切不确定 ⇒ **原样放行**（return true，让原版 Sort 自己跑）。
//   · Gate.CanUse 未开 ⇒ 放行；incident 为 null ⇒ 放行；字段取不到 ⇒ 放行；
//   · 队列未通过有序性自检 ⇒ 放行；Count > MaxOrderedScan ⇒ 放行；任一异常 ⇒ faults++ 且 Gate.Block 后放行。
//
// ❌ 显式不覆盖（按部分覆盖原则记账）：


//     · 第 2 个成员只是 `GenCollection::SortBy(list, displayOrderGetter)` 的一层薄包装（委托本身是静态缓存字段），

//   且条目详述自始至终**只描述 IncidentQueue.Add 这一条路径**，从未提及该成员。
//   ⚠ 按「点名清单的瑕疵 ≠ 缺陷不存在」的原则，**不判 A/B/C/D**，只按未覆盖记账。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G1711", "IncidentQueue.Add 入队后整表 List.Sort → 按 FireTick 二分有序插入", 1, HostGen.V17)]
    public static class G1711
    {
        public static ModuleState State;
        public const string ContractId = "G1711.D11.1.incidentqueue-add-ordered-insert.v1";

        public const string ContractDescription =
            "本模块消除优化条目点名的成本段中确实存在的部分：\n" +
            "  RimWorld.IncidentQueue::Add(QueuedIncident) 内的\n" +
            "  「queuedIncidents.Add(x) 之后立刻 queuedIncidents.Sort((a,b)=>a.FireTick.CompareTo(b.FireTick))」\n" +
            "  —— 每入队一条就把整队列做一次 O(n log n) 全排序，而这里本应是有序插入 O(log n)。\n" +
            "什么：1.7 IL 实读（codeSize=56 / 18 指令）证明该路径是「Add 追加到尾部（IL callvirt List`1::Add）\n" +
            "  → 委托静态缓存（<>9__8_0）→ IL callvirt List`1::Sort → IL ldc.i4.1 恒返回 true」。\n" +
            "  比较器本体 <>c::<Add>b__8_0（codeSize=21 / 8 指令）逐字是 a.FireTick.CompareTo(b.FireTick)，只比 FireTick、升序。\n" +
            "  ⚠ 按 IL 实况修正原措辞：比较器**已被静态缓存**，不是每次分配委托；\n" +
            "    每入队一次的真实成本是 Sort 的 O(n log n) 次比较 + 每次比较一次 Comparison<T> 委托间接调用\n" +
            "    + 比较体内两次 get_FireTick 的 callvirt。本模块消除的正是这整段。\n" +
            "怎么：Prefix 命中即「O(n) 有序性自检 → 二分找上界 → List.Insert」并 return false 完全短路，**不使用 transpiler**。\n" +
            "  ⚠ 入队前先自检有序：任何一条不满足、Count 超过 MaxOrderedScan、或任何异常 ⇒ **放行原版**\n" +
            "    （让原版 Sort 自己去修），把「列表已有序」从不变式降级为**有验证的假设**。\n" +
            "  ⚠ 之所以能假设有序：全程序集实扫 queuedIncidents 的字段访问点共 8 处，\n" +
            "    Add 是**唯一插入点**；Clear=List.Clear（保序）、Notify_MapRemoved=List.RemoveAll（保序）、\n" +
            "    IncidentQueueTick=List.Remove（保序）、ExposeData 按存档顺序恢复，其余三个只读。\n" +
            "为什么等价（五条，逐条可证）：\n" +
            "  ① 后置条件相同：两边都是「原元素 + 新元素」按 FireTick 升序。\n" +
            "  ② 元素多重集相同：只插入一次，不删既有元素、不改既有元素字段。\n" +
            "  ③ 返回值相同：原版 IL ldc.i4.1 恒 true ⇒ 本模块 __result = true 逐位一致；\n" +
            "     四参重载 IL 本就 pop 掉该 bool 再 ldc.i4.1 ⇒ 对它零影响。\n" +
            "  ④ 相等键次序：原版 List.Sort 在 .NET 上**非稳定**，相等键相对次序本就未指定、不构成契约；\n" +
            "     本模块取上界（置于所有相等键之后），是同一比较器的合法输出之一。\n" +
            "  ⑤ 消费方只读：IncidentQueueTick / GetEnumerator / DebugQueueReadout / Count 拿到的仍是同一批元素、同一升序。\n" +
            "安全阀：Gate 未开 / incident 为 null / 字段取不到 / 未过有序性自检 / 超 MaxOrderedScan / 任一异常 ⇒ 一律原样放行。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 每次 Add 调用即消除当次全排序，无静默空转可能；\n" +
            "  MaxOrderedScan 是**正确性兜底**（超限退化为不优化），不是节流器。\n" +
            "程序集边界：RimWorld.IncidentQueue / QueuedIncident / Verse.* 同在 Assembly-CSharp.dll。\n" +
            "失败生效门：下面 Validate() 的 10 组判据任一不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "本模块覆盖条目：**部分覆盖 ⇒ 不记已修复**。\n" +
            "  该条目点名方法数 = 2；本模块**只**消除第 1 个成员\n" +
            "  `RimWorld.IncidentQueue::Add(IncidentDef,int32,IncidentParms,int32)` 所经由的\n" +
            "  `RimWorld.IncidentQueue::Add(RimWorld.QueuedIncident)` 体内那条全排序成本段。\n" +
            "  ⚠ **未覆盖**第 2 个成员 `RimWorld.PlayerPawnsDisplayOrderUtility::Sort` ——\n" +
            "    1.7 IL 实读（codeSize=12 / 4 指令）它只是 `GenCollection::SortBy(list, displayOrderGetter)` 的薄包装，\n" +
            "    **不含** D11.1-004 描述的「入队后整队列重排」成本结构；\n" +
            "    2. D11.1-004 的详述自始至终只描述 IncidentQueue.Add 一条路径，从未提及该成员。\n" +
            "    按「点名清单的瑕疵 ≠ 缺陷不存在」的原则，**不判 A/B/C/D**，只按未覆盖记账。\n" +
            "  ⚠ 显式不覆盖涉及 6 个成员、含本模块目标的另一条路径：本模块不改 StorytellerTick\n" +
            "    的 %1000 节奏门、不改 MakeIncidentsForInterval 的求值相位；两 key 不得互相借用覆盖声明。\n" +
            "  ⚠ 显式不覆盖涉及 4 个成员、含 IncidentQueueTick 的计时埋点相关路径：本模块不插任何计时埋点。";

        // ---- 1.7 实测指纹（全部来自实读 IL，不是抄任何相邻分片）----
        private const int AddCodeSize = 56;
        private const int AddInsns = 18;
        private const int CmpCodeSize = 21;
        private const int CmpInsns = 8;
        private const int SortCallCount = 1;
        private const int ListAddCount = 1;
        private const int MaxOrderedScan = 256;

        private const string ExpectedSequence =
            "ldarg.0;ldfld:IncidentQueue.queuedIncidents;ldarg.1;callvirt:List`1.Add;" +
            "ldarg.0;ldfld:IncidentQueue.queuedIncidents;ldsfld:<>c.<>9__8_0;dup;brtrue.s;pop;" +
            "ldsfld:<>c.<>9;ldftn:<>c.<Add>b__8_0;newobj:Comparison`1..ctor;dup;stsfld:<>c.<>9__8_0;" +
            "callvirt:List`1.Sort;ldc.i4.1;ret";

        private const string ExpectedCmpSequence =
            "ldarg.1;callvirt:QueuedIncident.get_FireTick;stloc.0;ldloca.s;ldarg.2;" +
            "callvirt:QueuedIncident.get_FireTick;call:Int32.CompareTo;ret";

        private const string QueueFieldName = "queuedIncidents";
        private const string CmpLambdaName = "<Add>b__8_0";
        private const string SyntheticMember = "G1711_SYNTHETIC_MEMBER_zzz";
        private const string SyntheticCall = "G1711_SYNTHETIC_CALL_zzz";
        private const string SyntheticField = "g1711_synthetic_field_zzz";
        private const string SyntheticOp = "g1711_synthetic_opcode_zzz";
        private const string PositiveProbe = "Sort";

        // ⚠ 静态字段一律**不给初值**（惰性构建）⇒ 不生成 .cctor
        //   ⇒ Core.Passive() 的 `DeclaringType.TypeInitializer != null` 判据不被污染
        //   （与 G60 / G90 / G672 / G180 同一做法）。
        private static long served, hits, bypassed, faults, blockedPath;
        private static FieldInfo fList;
        private static bool listResolved;
        private static long badTieOrder;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(209)，四槽真实分支见 Prefix。
        private const int Slot = 208;

        private static bool ResolveField()
        {
            if (listResolved) return fList != null;
            listResolved = true;
            try
            {
                fList = AccessTools.Field(typeof(RimWorld.IncidentQueue), QueueFieldName);
                if (fList != null && fList.FieldType != typeof(List<RimWorld.QueuedIncident>)) fList = null;
            }
            catch (Exception e)
            {
                fList = null;
                faults++;
                Gate.Block(State, "G1711.字段解析/" + Gate.Desc(e));
            }
            return fList != null;
        }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.IncidentQueue), "Add",
                                             new Type[] { typeof(RimWorld.QueuedIncident) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.IncidentQueue)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(bool)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.QueuedIncident)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Prefix：有序插入并完全短路 ──────────────────────────────────────────
        [HarmonyPatch(typeof(RimWorld.IncidentQueue), "Add", new Type[] { typeof(RimWorld.QueuedIncident) })]
        private static bool Prefix(RimWorld.IncidentQueue __instance, RimWorld.QueuedIncident qi,
                                   ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            served++;
            try
            {
                if (qi == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版会 NRE，交原版抛
                if (!ResolveField()) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }     // 字段取不到 ⇒ 永久放行

                List<RimWorld.QueuedIncident> list = (List<RimWorld.QueuedIncident>)fList.GetValue(__instance);
                if (list == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                int n = list.Count;
                // 超长队列 ⇒ 交回原版全排序（本模块只做「确定正确」的短/中队列优化）
                if (n > MaxOrderedScan) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 有序性自检：升序且非严格递减。任一违反 ⇒ 原版 Sort 能自愈，本模块放行。
                for (int i = 1; i < n; i++)
                {
                    if (list[i - 1].FireTick > list[i].FireTick) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                int key = qi.FireTick;

                // 二分找**上界**：第一个 FireTick > key 的位置 ⇒ 新元素排在所有相等键之后。
                int lo = 0, hi = n;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (list[mid].FireTick <= key) lo = mid + 1;
                    else hi = mid;
                }

                // 修复（G1711）：Insert 之前先取齐全部可能抛错的取值，再执行插入；本块为唯一改动，其余逻辑不变。
                // 守卫与等价理由：补 lo > 0 后，头插（lo == 0）不再访问 list[-1]，该位置本无前驱、
                // tieBad 恒 false，与原意一致；末尾追加（lo == n）时 list 尚未 Insert，
                // list[lo-1] 仍是插入点前驱，可直接与 key（待插入元素的 FireTick）比较，
                // 不设 lo < n 守卫，否则该情形会漏计与前驱同 FireTick 的相邻插入；Insert
                
                // list[lo] 即 qi（FireTick == key），故插入前以 list[lo-1].FireTick 与 key
                // 比较，与原插入后比较 list[lo-1].FireTick == list[lo].FireTick 逐位等价
                // （key 即 qi.FireTick 的既有取值，与上方二分谓词同源）。Insert 之后仅剩 bool 赋值
                // 与计数自增等不抛错操作，故 catch 不再可能截获「已插入未登记」的异常并 return true
                // 交原版重复 Add 同一 qi；Insert 本身若抛错则尚未写入列表，return true 仍安全。
                bool tieBad = (n > 0 && lo > 0 && list[lo - 1].FireTick == key);
                list.Insert(lo, qi);
                if (tieBad) badTieOrder++;

                __result = true;        
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;           // 完全跳过 List.Add + List.Sort
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G1711.Add/" + Gate.Desc(e));
                return true;            // 原样放行，绝不改变原版行为
            }
        }

        // ── Validate ───────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1711要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1711宿主代=" + Gate.HostGenerationName + "，锚点只在 1.7 取证过";

            MethodInfo add = AccessTools.Method(typeof(RimWorld.IncidentQueue), "Add",
                                                new Type[] { typeof(RimWorld.QueuedIncident) });

            // 判据①：目标形态 + 重载计数（1.7 上 Add 恰好两个重载）
            MethodInfo[] ms = typeof(RimWorld.IncidentQueue).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "Add") overloads++;
            if (overloads != 2)
                return "G1711锚点失败：IncidentQueue 上名为 Add 的成员=" + overloads +
                       "，要求恰好 2（Add(QueuedIncident) 与 Add(IncidentDef,int,IncidentParms,int)）。" +
                       "若宿主换代或方法变形，请修模块，不要放宽判据。";
            if (add == null) return "G1711锚点失败：Add(QueuedIncident) 缺失或签名不匹配。";
            if (add.IsStatic || add.ReturnType != typeof(bool))
                return "G1711锚点失败：Add(QueuedIncident) 形态不符 ⇒ 前缀签名将失效，必须 Block。";
            ParameterInfo[] ps = add.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(RimWorld.QueuedIncident))
                return "G1711锚点失败：Add(QueuedIncident) 参数签名不符 ⇒ 前缀签名将失效，必须 Block。";

            // 判据②【判据自证 A】：正对照 + 负对照
            int nPos = S062IlScan.CountCall(add, PositiveProbe, "List`1");
            if (nPos <= 0)
                return "G1711锚点失败：【正对照】已知非零锚点 List`1::Sort 命中数=" + nPos +
                       "，解码器/计数器可能已失效 ⇒ 本模块全部 IL 结论作废，必须 Block。";
            int nNegCall = S062IlScan.CountCall(add, SyntheticCall, "List`1");
            int nNegField = S062IlScan.CountField(add, SyntheticField, "IncidentQueue");
            int nNegOp = S062IlScan.CountOp(add, SyntheticOp);
            if (nNegCall != 0 || nNegField != 0 || nNegOp != 0)
                return "G1711锚点失败：【负对照】编造成员计数不为 0（call=" + nNegCall +
                       " field=" + nNegField + " op=" + nNegOp +
                       "）⇒ 正对照 nPos=" + nPos + " 不足以采信，计数器可能恒真，必须 Block。";

            // 判据③：形状指纹
            int sz = S062IlScan.CodeSize(add);
            if (sz != AddCodeSize)
                return "G1711锚点失败：Add(QueuedIncident) 的 codeSize=" + sz + "，要求 " +
                       AddCodeSize + "。宿主换代或方法变形，必须 Block。";
            int nIns = S062IlScan.CountInstructions(add);
            if (nIns != AddInsns)
                return "G1711锚点失败：Add(QueuedIncident) 的指令数=" + nIns + "，要求 " +
                       AddInsns + "。正对照 nPos=" + nPos + " 但形状已变，必须 Block。";

            // 判据④【等价性命门 A】：18 条指令逐条重新解码比对
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(add, out ins, out derr))
                return "G1711锚点失败：Add(QueuedIncident) 解码失败：" + derr;
            string sig = Render(ins);
            if (sig != ExpectedSequence)
                return "G1711锚点失败：Add(QueuedIncident) 的 opcode 序列不符。\n  要求=" + ExpectedSequence +
                       "\n  实际=" + sig;

            // 判据⑤：成本结构门 —— List::Sort 恰好 1 次、List::Add 恰好 1 次
            int nSort = S062IlScan.CountCall(add, "Sort", "List`1");
            int nLadd = S062IlScan.CountCall(add, "Add", "List`1");
            if (nSort != SortCallCount || nLadd != ListAddCount)
                return "G1711锚点失败：成本结构不符（List`1::Sort=" + nSort + " List`1::Add=" + nLadd +
                       "），要求各 1 —— 「Add 追加 + Sort 全排」这一形态已变，必须 Block。";

            // 判据⑥【等价性命门 B·最关键】：比较器本体必须是 a.FireTick.CompareTo(b.FireTick)
            //   本模块的二分插入谓词完全建立在这条比较器上；比较器一变，插入位置就会算错 ⇒ 必须锁死。
            Type closure = typeof(RimWorld.IncidentQueue).GetNestedType("<>c", BindingFlags.NonPublic);
            if (closure == null)
                return "G1711锚点失败：找不到 IncidentQueue+<>c 闭包类型 ⇒ 比较器判据无法建立，必须 Block。";
            MethodInfo cmp = AccessTools.Method(closure, CmpLambdaName,
                                                new Type[] { typeof(RimWorld.QueuedIncident), typeof(RimWorld.QueuedIncident) });
            if (cmp == null)
                return "G1711锚点失败：找不到比较器 lambda " + CmpLambdaName + " ⇒ 必须 Block。";
            int csz = S062IlScan.CodeSize(cmp);
            if (csz != CmpCodeSize)
                return "G1711锚点失败：比较器 " + CmpLambdaName + " 的 codeSize=" + csz + "，要求 " +
                       CmpCodeSize + "。比较器变形 ⇒ 本模块的插入谓词需重证，必须 Block。";
            int cins = S062IlScan.CountInstructions(cmp);
            if (cins != CmpInsns)
                return "G1711锚点失败：比较器 " + CmpLambdaName + " 的指令数=" + cins + "，要求 " +
                       CmpInsns + "，必须 Block。";
            List<S062IlScan.Ins> cseq;
            if (!S062IlScan.TryDecode(cmp, out cseq, out derr))
                return "G1711锚点失败：比较器解码失败：" + derr;
            string csig = Render(cseq);
            if (csig != ExpectedCmpSequence)
                return "G1711锚点失败：比较器 opcode 序列不符。\n  要求=" + ExpectedCmpSequence +
                       "\n  实际=" + csig;
            int nCmpTo = S062IlScan.CountCall(cmp, "CompareTo", "Int32");
            if (nCmpTo != 1)
                return "G1711锚点失败：比较器内 Int32::CompareTo 命中=" + nCmpTo + "，要求 1，必须 Block。";

            // 判据⑦：字段门 —— queuedIncidents 必须是 List<QueuedIncident>
            if (fList == null)
            {
                FieldInfo probe = AccessTools.Field(typeof(RimWorld.IncidentQueue), QueueFieldName);
                if (probe == null || probe.FieldType != typeof(List<RimWorld.QueuedIncident>))
                    return "G1711锚点失败：IncidentQueue::" + QueueFieldName +
                           " 缺失或类型不符 ⇒ 本模块无字段可读，必须 Block。";
            }

            // 判据⑧：保序性门的依赖 —— Clear / Notify_MapRemoved 必须是保序移除形态
            //   （若宿主把它们改成会打乱次序的形态，有序性自检会长期失败 ⇒ 本模块静默空转）
            MethodInfo notify = AccessTools.Method(typeof(RimWorld.IncidentQueue), "Notify_MapRemoved",
                                                   new Type[] { typeof(Map) });
            MethodInfo clear = AccessTools.Method(typeof(RimWorld.IncidentQueue), "Clear", new Type[0]);
            if (notify == null || clear == null)
                return "G1711锚点失败：Notify_MapRemoved / Clear 缺失 ⇒ 保序性前提无法核实，必须 Block。";
            int nRemoveAll = S062IlScan.CountCall(notify, "RemoveAll", "List`1");
            int nClear = S062IlScan.CountCall(clear, "Clear", "List`1");
            if (nRemoveAll != 1 || nClear != 1)
                return "G1711锚点失败：保序移除形态不符（Notify_MapRemoved 内 List`1::RemoveAll=" + nRemoveAll +
                       "，Clear 内 List`1::Clear=" + nClear + "），要求各 1。移除路径若不再保序，" +
                       "有序性自检会长期失败导致本模块静默空转，必须 Block。";

            // 判据⑨：只读消费方门 —— 本模块不写任何 QueuedIncident 字段，只做一次 List::Insert
            int nInsertHere = 0;   // 原版体内不得已有 Insert（否则 Insert 次数不再受控）
            nInsertHere = S062IlScan.CountCall(add, "Insert", "List`1");
            if (nInsertHere != 0)
                return "G1711锚点失败：原版 Add 体内已存在 List`1::Insert（=" + nInsertHere +
                       "）⇒ 本模块的「只插入一次」前提需重证，必须 Block。";

            // 判据⑩：归属与合成成员负对照
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1711锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            if (tg[0].DeclaringType != typeof(RimWorld.IncidentQueue))
                return "G1711锚点失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.IncidentQueue。";
            if (AccessTools.Method(typeof(RimWorld.IncidentQueue), SyntheticMember, new Type[0]) != null)
                return "G1711锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";
            if (AccessTools.Method(closure, SyntheticMember, new Type[0]) != null)
                return "G1711锚点失败：闭包上的编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        private static string Render(List<S062IlScan.Ins> ins)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ins.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(ins[i].Op.Name);
                MethodBase g = ins[i].Operand as MethodBase;
                if (g != null) sb.Append(':').Append(g.DeclaringType.Name).Append('.').Append(g.Name);
                else
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null) sb.Append(':').Append(f.DeclaringType.Name).Append('.').Append(f.Name);
                }
            }
            return sb.ToString();
        }

        public static void Clear()
        {
            served = hits = bypassed = faults = blockedPath = badTieOrder = 0;
        }

        public static string Report()
        {
            return "G1711 受理=" + served + "｜命中=" + hits + "｜放行=" + bypassed + "｜故障=" + faults + "｜阻断=" + blockedPath + "｜同tick相邻插入=" + badTieOrder + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1711 IncidentQueue.Add 有序插入：受理=" + served + "，命中=" + hits +
                   "，放行=" + bypassed + "，异常=" + blockedPath + "，异常总数=" + faults +
                   "，相邻同tick插入=" + badTieOrder;
        }
    }
}
