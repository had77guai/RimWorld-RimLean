// ============================================================================
// G9021 · 性能分析器树形行排序：比较器包装按实例复用 + 2 元素组内联 + 空集早退
//   原批 Batch_02 [127/165] · 簇 VC-RH-PROFILER_TREE_BUILD_EMIT · 频率 WARM_TICK
//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerTreeModel::

//   Tier: S2 · 本模块 ID: G9021
//

//   Verse.ProfilerUI.ProfilerTreeModel::EmitPathRows(List<Row>, ulong)


//     字段读写：siblingSortKeys 8 读 1 写 · siblingSortRows 6 读 1 写 ·
//               childRangesByParentKey 2 读 · rowComparison 1 读 · Row.parentKey 1 读
//     调用：List.get_Count×1 · Math.Max×1 · List.get_Item×2 · Array.Sort<ulong,Row>×1 ·
//           Dictionary.Clear×1 · MemoryExtensions.AsSpan×1 · MemoryExtensions.Sort<Row>×1 ·
//           Dictionary.Add×1 · EmitPathLevel×1 · Array.Clear×1 · ValueTuple..ctor×1

//     字段签名实读：siblingSortKeys=SZARRAY U8；siblingSortRows=SZARRAY Row；


//















































//

//   EmitPathLevel(Row[] rows, ulong parentKey, int level)  CodeSize=118 · 实例 · void














//   ⇒ 只读 childRangesByParentKey 与行字段；写 emitTarget、row.depth、row.expanded、expandedKeys。
//     MarkExpanded 的两种写入均幂等（bool 赋值 / HashSet.Add），故影子比对重跑原版不改变终态。

//     ⇒ 每帧重建只调一次；本方法内部有 3 个循环（填表 / 分组 / 每组排序）。
//
// ---- 四、成本本体 -----------------------------------------------------------

//     ① 填 keys/rows O(n)；
//     ② Array.Sort<ulong,Row> O(n log n)：键比较 + 成对交换（16 字节键值对搬运）；
//     ③ 字典 Clear + 每个父段 Add O(m)（m=不同父键数）；
//     ④ 每个多子段 MemoryExtensions.Sort<Row>(Span<Row>, Comparison<Row>)：
//        经 CoreLib IL 实读，该重载内部 new ComparisonComparer<Row>(comparison) 后转调
//        ArraySortHelper<Row>::Default.Sort ⇒ **每组一次堆分配**（n 大、组多时是每帧数十到数百个小对象）；
//     ⑤ EmitPathLevel 递归 O(n)；⑥ Array.Clear O(n)。
//
// ---- 五、改法（Prefix 接管方法体，返回 false 后原体不再执行）-----------------
//   逐句等价重放原流程，只在三处做「结果逐位相同、代价更低」的替换：
//   1. 每组排序的比较器包装按**模型实例**缓存（ConditionalWeakTable 绑实例，条目随实例回收）：
//      首次 Comparer<Row>.Create(rowComparison)，之后每组直接复用 ⇒ 消除 ④ 的每组分配。
//      若 rowComparison 字段被换成另一个委托（ReferenceEquals 不等），当场重建。
//   2. 组长度为 2 时不走 Span.Sort，直接内联「比较，必要时交换」：
//      经 CoreLib IL 实读，ArraySortHelper<Row>::IntroSort 对长度 2 正是
//      SwapIfGreater(span, comparer, 0, 1)，而 SwapIfGreater 的语义是

//   3. rows.Count==0 时原版唯一可观测动作是字典 Clear（随后的 EmitPathLevel 在空字典上
//      TryGetValue 必失败直接返回，Array.Clear 长度 0 无操作）⇒ 只做 Clear 后返回。
//   其余一切照抄：同样的容量判断与扩容公式、同样的填充、同一个 Array.Sort 重载、
//   同样的分组扫描、同样的字典条目与顺序、同一次 EmitPathLevel(rows, 父键, 0) 调用、同样的 Array.Clear。
//
// ---- 六、行为等价性论证 -----------------------------------------------------
//   · 容量/填充/键排序：与原版逐句相同（同一 Array.Sort<ulong,Row>(keys, rows, 0, count) 重载）。
//   · 组内排序：2 组元素内联与运行时 SwapIfGreater 逐位等价；>2 组用同一个 ArraySortHelper 算法，
//     只是把 ComparisonComparer 换成等价的 Comparer<Row> 包装（Compare 返回值逐次相同 ⇒ 算法走同一条分支）。
//   · 字典：键集合、每组区间、插入顺序与原版完全一致（按排序后的相邻段）。
//   · 递归与收尾：同一次 EmitPathLevel(siblingSortRows, 父键, 0)，之后 Array.Clear(rows,0,count)。
//   · 零 RNG、主线程、无存档写入；不新建任何跨帧容器；Row 引用只在当帧数组里，收尾即清。
//   · 异常语义：前置阶段任一步抛异常 ⇒ catch 返回 true，原版从干净状态重做；
//     EmitPathLevel 自身的异常不拦截，按原版语义向外传播。
//




//     ② 「childRangesByParentKey 字典 O(1) 定位父段」：当前实现本来就是 Dictionary 且 EmitPathLevel 用 TryGetValue；
//     ③ 「复用容量、末尾 Array.Clear 复位」：当前实现已有容量复用与 Array.Clear。


//   每组排序的比较器分配（④）、长度 2 段的排序调用开销，以及空集的整体早退。
//   未采用「分桶替代键排序」：比较器 CompareRows 先比排序列、再用标签串兜底，
//   同类行（同父、同值、同标签）存在并列，而不稳定排序的结果依赖入堆顺序，
//   分桶会改变并列元素的最终次序 ⇒ 不能保证逐位等价，故不做。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9021", "性能分析器树形行排序去分配与空集早退", 2, HostGen.V17)]
    public static class G9021
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（815）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 814;

        public const string ContractId = "G9021.VC-RH-PROFILER_TREE_BUILD_EMIT.emit-path-rows-comparer-cache.v1";

        public const string ContractDescription =
            "承载 Verse.ProfilerUI.ProfilerTreeModel::EmitPathRows(List<Row>, ulong)@0x06003EE8（实例、void、2 参）。"
            + "实测：CodeSize 273、127 条指令、3 处回边、newobj 仅 1（ValueTuple 构造）、newarr 2（扩容分支）。"
            + "原版每帧对整棵可见树做：填键/行 → Array.Sort<ulong,Row> 全排序 → 清空并按父段重建字典 → "
            + "每个多子段 MemoryExtensions.Sort<Row>(Span<Row>, Comparison<Row>) → EmitPathLevel 递归 → Array.Clear。"
            + "其中该排序重载在运行时内部每组 new 一个 ComparisonComparer<Row>（CoreLib IL 实读），是每帧的堆分配。"
            + "改什么：Prefix 接管方法体并逐句等价重放；把比较器包装按实例缓存复用（ConditionalWeakTable 绑实例）；"
            + "2 元素组内联「比较，必要时交换」（与运行时 IntroSort 对长度 2 的 SwapIfGreater 逐位等价）；"
            + "rows.Count==0 时只做原版唯一可观测动作（字典 Clear）。"
            + "行为严格等价：容量公式、填充、Array.Sort 重载、分组扫描、字典条目与顺序、EmitPathLevel 调用、"
            + "收尾 Array.Clear 全部与原版一致，比较结果与发射顺序逐位相同。"
            + "安全阀：门未放行、成员解析失败、形参不符、宿主 IL 指纹漂移、补丁异常时一律 return true 交还原版。"
            + "开发模式每 ... 次抽一次影子比对：原版在影子发射目标上重跑，与本模块发射的行逐条比对。";

        private const int ExpectedCodeSize = 273;
        private const int ExpectedInstructions = 127;
        private const long ShadowPeriod = 300;

        // 每实例的绑定缓存：比较器包装、已绑定委托、影子目标。
        // ⚠ 只缓存这些「无跨帧对象引用」的东西：不持有 Row，也不持有任何一帧的数组。
        private sealed class Scratch
        {
            public Comparison<ProfilerTreeModel.Row> BoundComparison;
            public Comparer<ProfilerTreeModel.Row> GroupComparer;
            public Action<ProfilerTreeModel, ProfilerTreeModel.Row[], ulong, int> EmitLevel;
            public List<ProfilerTreeModel.Row> ShadowTarget;
        }

        private static readonly ConditionalWeakTable<ProfilerTreeModel, Scratch> ScratchTable =
            new ConditionalWeakTable<ProfilerTreeModel, Scratch>();
        private static readonly ConditionalWeakTable<ProfilerTreeModel, Scratch>.CreateValueCallback CreateScratch =
            MakeScratch;

        private static MethodInfo targetMethod;
        private static MethodInfo emitPathLevelMethod;
        private static FieldInfo siblingSortKeysField;
        private static FieldInfo siblingSortRowsField;
        private static FieldInfo childRangesField;
        private static FieldInfo rowComparisonField;
        private static FieldInfo emitTargetField;
        private static FieldInfo parentKeyField;
        private static AccessTools.FieldRef<ProfilerTreeModel.Row, ulong> parentKeyRef;
        private static bool resolved;

        private static long hits;
        private static long fallbacks;
        private static long groupsSorted;
        private static long pairsInlined;
        private static long emptyHits;
        private static long comparerBuilds;
        private static long shadowChecks;
        private static long shadowMismatches;
        private static long shadowErrors;
        private static long shadowTick;
        [ThreadStatic] private static bool inShadow;

        private static Scratch MakeScratch(ProfilerTreeModel model) { return new Scratch(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type model = typeof(ProfilerTreeModel);
                targetMethod = AccessTools.Method(model, "EmitPathRows",
                    new Type[] { typeof(List<ProfilerTreeModel.Row>), typeof(ulong) });
                emitPathLevelMethod = AccessTools.Method(model, "EmitPathLevel",
                    new Type[] { typeof(ProfilerTreeModel.Row[]), typeof(ulong), typeof(int) });
                siblingSortKeysField = AccessTools.Field(model, "siblingSortKeys");
                siblingSortRowsField = AccessTools.Field(model, "siblingSortRows");
                childRangesField = AccessTools.Field(model, "childRangesByParentKey");
                rowComparisonField = AccessTools.Field(model, "rowComparison");
                emitTargetField = AccessTools.Field(model, "emitTarget");
                parentKeyField = AccessTools.Field(typeof(ProfilerTreeModel.Row), "parentKey");
                if (parentKeyField != null && !parentKeyField.IsStatic && parentKeyField.FieldType == typeof(ulong))
                    parentKeyRef = AccessTools.FieldRefAccess<ProfilerTreeModel.Row, ulong>(parentKeyField);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9021", e);
                targetMethod = null;
                emitPathLevelMethod = null;
                siblingSortKeysField = null;
                siblingSortRowsField = null;
                childRangesField = null;
                rowComparisonField = null;
                emitTargetField = null;
                parentKeyField = null;
                parentKeyRef = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：补丁目标是运行期按签名解析出的 MethodInfo，故显式挂补丁，
        // 不依赖 Harmony 类处理器（后者要求补丁类自带 HarmonyPatch 目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9021).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        private static string CheckField(FieldInfo f, string name, Type expect)
        {
            if (f == null) return "G9021 成员 " + name + " 未解析到";
            if (f.IsStatic) return "G9021 成员 " + name + " 应为实例成员（STATIC 极性不符）";
            if (expect != null && f.FieldType != expect)
                return "G9021 成员 " + name + " 类型异常：" + f.FieldType + "（要求 " + expect + "）";
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9021 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9021 目标方法 ProfilerTreeModel::EmitPathRows(List<Row>, ulong) 未解析到";
            if (targetMethod.DeclaringType != typeof(ProfilerTreeModel))
                return "G9021 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9021 目标方法应为实例方法（STATIC 极性不符）";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9021 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.ReturnType != typeof(void))
                return "G9021 目标方法返回类型不是 void（实测 " + targetMethod.ReturnType.Name + "）";
            ParameterInfo[] tp = targetMethod.GetParameters();
            if (tp.Length != 2)
                return "G9021 目标方法应为 2 参（实测 " + tp.Length + "）";
            if (tp[0].ParameterType != typeof(List<ProfilerTreeModel.Row>))
                return "G9021 目标方法第 1 参不是 List<Row>（实测 " + tp[0].ParameterType + "）";
            if (tp[1].ParameterType != typeof(ulong))
                return "G9021 目标方法第 2 参不是 ulong（实测 " + tp[1].ParameterType + "）";

            string bad;
            bad = CheckField(siblingSortKeysField, "siblingSortKeys", typeof(ulong[]));
            if (bad != null) return bad;
            bad = CheckField(siblingSortRowsField, "siblingSortRows", typeof(ProfilerTreeModel.Row[]));
            if (bad != null) return bad;
            bad = CheckField(childRangesField, "childRangesByParentKey", typeof(Dictionary<ulong, ValueTuple<int, int>>));
            if (bad != null) return bad;
            bad = CheckField(rowComparisonField, "rowComparison", typeof(Comparison<ProfilerTreeModel.Row>));
            if (bad != null) return bad;
            bad = CheckField(emitTargetField, "emitTarget", typeof(List<ProfilerTreeModel.Row>));
            if (bad != null) return bad;
            bad = CheckField(parentKeyField, "Row.parentKey", typeof(ulong));
            if (bad != null) return bad;
            if (parentKeyRef == null)
                return "G9021 Row.parentKey 强类型字段访问器构建失败";

            if (emitPathLevelMethod == null)
                return "G9021 被调方 EmitPathLevel(Row[], ulong, int) 未解析到";
            if (emitPathLevelMethod.IsStatic)
                return "G9021 EmitPathLevel 应为实例方法（STATIC 极性不符）";
            if (emitPathLevelMethod.ReturnType != typeof(void))
                return "G9021 EmitPathLevel 返回类型不是 void";
            ParameterInfo[] ep = emitPathLevelMethod.GetParameters();
            if (ep.Length != 3 || ep[0].ParameterType != typeof(ProfilerTreeModel.Row[])
                || ep[1].ParameterType != typeof(ulong) || ep[2].ParameterType != typeof(int))
                return "G9021 EmitPathLevel 形参形态不符（要求 (Row[], ulong, int)）";

            // 负对照：编造的成员必须不存在（防止解析器把名字搜宽了当成命中）。
            if (AccessTools.Method(typeof(ProfilerTreeModel), "EmitPathRowsFabricatedG9021") != null)
                return "G9021 负对照失败：编造成员竟然存在";

            MethodInfo prefix = typeof(G9021).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9021 Prefix 方法缺失";
            if (!prefix.IsStatic) return "G9021 Prefix 不是静态方法";
            if (prefix.ReturnType != typeof(bool)) return "G9021 Prefix 返回类型不是 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 3) return "G9021 Prefix 形参应为 3 个（__instance/__0/__1），实测 " + pp.Length;
            if (pp[0].Name != "__instance" || pp[0].ParameterType != typeof(ProfilerTreeModel))
                return "G9021 Prefix 第 1 形参须为 __instance:ProfilerTreeModel（按名字绑定，名字错即静默挂 0 个）";
            if (pp[1].Name != "__0" || pp[1].ParameterType != typeof(List<ProfilerTreeModel.Row>))
                return "G9021 Prefix 第 2 形参须为 __0:List<Row>";
            if (pp[2].Name != "__1" || pp[2].ParameterType != typeof(ulong))
                return "G9021 Prefix 第 3 形参须为 __1:ulong";

            // IL 结构锚点：每一项都是方法体里真实存在的语义调用点数（不是魔法数）。
            int cs = S062IlScan.CodeSize(targetMethod);
            if (cs != ExpectedCodeSize)
                return "G9021 目标方法 codeSize=" + cs + "，要求 " + ExpectedCodeSize + "（宿主 IL 已漂移）";
            int ni = S062IlScan.CountInstructions(targetMethod);
            if (ni != ExpectedInstructions)
                return "G9021 目标方法指令数=" + ni + "，要求 " + ExpectedInstructions + "（宿主 IL 已漂移）";
            int n;
            n = S062IlScan.CountField(targetMethod, "parentKey", null);
            if (n != 1) return "G9021 锚点失败：Row.parentKey 读取数=" + n + "，要求 1";
            n = S062IlScan.CountField(targetMethod, "siblingSortKeys", "ProfilerTreeModel");
            if (n != 8) return "G9021 锚点失败：siblingSortKeys 访问数=" + n + "，要求 8";
            n = S062IlScan.CountField(targetMethod, "siblingSortRows", "ProfilerTreeModel");
            if (n != 6) return "G9021 锚点失败：siblingSortRows 访问数=" + n + "，要求 6";
            n = S062IlScan.CountField(targetMethod, "childRangesByParentKey", "ProfilerTreeModel");
            if (n != 2) return "G9021 锚点失败：childRangesByParentKey 读取数=" + n + "，要求 2";
            n = S062IlScan.CountField(targetMethod, "rowComparison", "ProfilerTreeModel");
            if (n != 1) return "G9021 锚点失败：rowComparison 读取数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "EmitPathLevel", "ProfilerTreeModel");
            if (n != 1) return "G9021 锚点失败：EmitPathLevel 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "get_Count", null);
            if (n != 1) return "G9021 锚点失败：get_Count 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "Max", "Math");
            if (n != 1) return "G9021 锚点失败：Math.Max 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "get_Item", null);
            if (n != 2) return "G9021 锚点失败：get_Item 调用数=" + n + "，要求 2";
            n = S062IlScan.CountCall(targetMethod, "Sort", "Array");
            if (n != 1) return "G9021 锚点失败：Array.Sort 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "AsSpan", "MemoryExtensions");
            if (n != 1) return "G9021 锚点失败：AsSpan 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "Sort", "MemoryExtensions");
            if (n != 1) return "G9021 锚点失败：Span 排序调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "Clear", "Dictionary");
            if (n != 1) return "G9021 锚点失败：字典 Clear 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "Clear", "Array");
            if (n != 1) return "G9021 锚点失败：Array.Clear 调用数=" + n + "，要求 1";
            n = S062IlScan.CountCall(targetMethod, "Add", "Dictionary");
            if (n != 1) return "G9021 锚点失败：字典 Add 调用数=" + n + "，要求 1";
            n = S062IlScan.CountOp(targetMethod, "newobj");
            if (n != 1) return "G9021 锚点失败：newobj 数=" + n + "，要求 1（当前只剩 ValueTuple 构造）";
            n = S062IlScan.CountOp(targetMethod, "newarr");
            if (n != 2) return "G9021 锚点失败：newarr 数=" + n + "，要求 2（扩容分支的键/行数组）";
            n = S062IlScan.CountOp(targetMethod, "ret");
            if (n != 1) return "G9021 锚点失败：ret 数=" + n + "，要求 1";

            // 文件内独立 IL 解码锚（不经 S062IlScan）：现场从方法体解码计数 EmitPathLevel
            // 调用，与帮助类计数互比对；任一失配返回失败串，整模块不挂载（fail-closed）。
            string ilBad = CheckEmitPathLevelIlAnchor();
            if (ilBad != null) return ilBad;
            return null;
        }

        // 独立 IL 解码锚：用运行时 OpCodes 表逐指令走步（双字节前缀重查表、InlineSwitch
        // 按跳转数动态步长、ceq 双字节自证），统计对 EmitPathLevel 的调用数；消费字节
        // 须恰等于 IL 总长，且与 S062IlScan 同名计数互比对、与期望值 1 一致；任一失配
        // 返回失败串（fail-closed）。调用身份按 ResolveMethod 解析后的名字+声明类型比对，
        // 不拿裸 MetadataToken 当主键（跨表编号空间不同，数值永不相等）。
        private static string CheckEmitPathLevelIlAnchor()
        {
            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9021", e); return "G9021 目标方法 IL 不可读（GetMethodBody 异常）"; }
            if (body == null) return "G9021 目标方法 IL 不可读（无方法体）";
            byte[] il;
            try { il = body.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G9021", e); return "G9021 目标方法 IL 不可读（GetILAsByteArray 异常）"; }
            if (il == null || il.Length == 0) return "G9021 目标方法 IL 为空";

            Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                map[oc.Value] = oc;
            }
            OpCode probe;
            if (!map.TryGetValue(OpCodes.Nop.Value, out probe) || probe.OperandType != OperandType.InlineNone)
                return "G9021 运行时操作码表不可用（Nop 自证失败）";
            if (!map.TryGetValue(OpCodes.Call.Value, out probe) || probe.OperandType != OperandType.InlineMethod
                || !map.TryGetValue(OpCodes.Ceq.Value, out probe) || probe.Size != 2)
                return "G9021 运行时操作码表不可用（Call/Ceq 自证失败）";

            int emitCalls = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                bool twoByte = il[pos] == 0xFE;
                if (twoByte && pos + 1 >= il.Length) return "G9021 目标方法 IL 尾部截断（双字节前缀无第二字节）";
                short code = twoByte ? (short)(0xFE00 | il[pos + 1]) : (short)il[pos];
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9021 目标方法 IL 含未知操作码 0x" + code.ToString("X4");
                int operandStart = pos + (twoByte ? 2 : 1);
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        size = 0;
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        size = 1;
                        break;
                    case OperandType.InlineVar:
                        size = 2;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (operandStart + 4 > il.Length) return "G9021 目标方法 IL 跳转表越界";
                        int caseCount = BitConverter.ToInt32(il, operandStart);
                        if (caseCount < 0) return "G9021 目标方法 IL 跳转表计数为负";
                        size = 4 + 4 * caseCount;
                        break;
                    default:
                        size = 4;
                        break;
                }
                if (operandStart + size > il.Length) return "G9021 目标方法 IL 操作数越界";
                if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandStart);
                    MethodBase callee = null;
                    try { callee = targetMethod.Module.ResolveMethod(token); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9021", e); callee = null; }
                    if (callee != null && callee.Name == "EmitPathLevel"
                        && callee.DeclaringType == typeof(ProfilerTreeModel))
                        emitCalls++;
                }
                pos = operandStart + size;
            }
            if (pos != il.Length)
                return "G9021 目标方法 IL 解码未守恒（消费 " + pos + " / 总长 " + il.Length + "）";
            if (emitCalls != 1)
                return "G9021 目标方法 EmitPathLevel 调用数=" + emitCalls + "，要求 1（IL 实测）";
            int helperCalls = S062IlScan.CountCall(targetMethod, "EmitPathLevel", "ProfilerTreeModel");
            if (helperCalls != emitCalls)
                return "G9021 目标方法 IL 双解码计数不一致（文件内=" + emitCalls + "，IlScan=" + helperCalls + "）";
            return null;
        }
        // 返回 false = 原体不再执行（已按原语义完成全部动作）；任何前置异常一律 return true 交还原体。
        [HarmonyPrefix]
        private static bool Prefix(ProfilerTreeModel __instance, List<ProfilerTreeModel.Row> __0, ulong __1)
        {
            ModuleState state = State;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (inShadow) { if (meter) ModuleProbe.Miss(Slot); return true; }

            ProfilerTreeModel.Row[] sortRows = null;
            Dictionary<ulong, ValueTuple<int, int>> ranges = null;
            Comparison<ProfilerTreeModel.Row> comparison = null;
            Scratch scratch = null;
            int count = 0;

            try
            {
                if (__instance == null || __0 == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                ulong[] keys = siblingSortKeysField.GetValue(__instance) as ulong[];
                sortRows = siblingSortRowsField.GetValue(__instance) as ProfilerTreeModel.Row[];
                ranges = childRangesField.GetValue(__instance) as Dictionary<ulong, ValueTuple<int, int>>;
                comparison = rowComparisonField.GetValue(__instance) as Comparison<ProfilerTreeModel.Row>;
                AccessTools.FieldRef<ProfilerTreeModel.Row, ulong> parentKey = parentKeyRef;
                if (keys == null || sortRows == null || ranges == null || comparison == null || parentKey == null)
                {
                    fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                scratch = ScratchTable.GetValue(__instance, CreateScratch);
                if (scratch.EmitLevel == null)
                {
                    Action<ProfilerTreeModel, ProfilerTreeModel.Row[], ulong, int> emit =
                        AccessTools.MethodDelegate<Action<ProfilerTreeModel, ProfilerTreeModel.Row[], ulong, int>>(emitPathLevelMethod);
                    if (emit == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    scratch.EmitLevel = emit;
                }

                count = __0.Count;

                if (count == 0)
                {
                    // 原版 count==0 时：不扩容、不排序、字典 Clear 后 EmitPathLevel 在空字典上
                    // TryGetValue 必失败直接返回、Array.Clear 长度 0 无操作 ⇒ 唯一可观测动作就是字典 Clear。
                    ranges.Clear();
                    emptyHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 与宿主逐句等价：容量不足才扩容，扩到 max(count, 旧长度*2)，行数组长度跟随键数组。
                if (keys.Length < count)
                {
                    keys = new ulong[Math.Max(count, keys.Length * 2)];
                    sortRows = new ProfilerTreeModel.Row[keys.Length];
                    siblingSortKeysField.SetValue(__instance, keys);
                    siblingSortRowsField.SetValue(__instance, sortRows);
                }

                for (int i = 0; i < count; i++)
                {
                    ProfilerTreeModel.Row row = __0[i];
                    keys[i] = parentKey(row);
                    sortRows[i] = row;
                }

                Array.Sort<ulong, ProfilerTreeModel.Row>(keys, sortRows, 0, count);

                if (!ReferenceEquals(scratch.BoundComparison, comparison))
                {
                    scratch.BoundComparison = comparison;
                    scratch.GroupComparer = Comparer<ProfilerTreeModel.Row>.Create(comparison);
                    comparerBuilds++;
                }
                Comparer<ProfilerTreeModel.Row> groupComparer = scratch.GroupComparer;

                ranges.Clear();
                int start = 0;
                while (start < count)
                {
                    ulong key = keys[start];
                    int end = start + 1;
                    while (end < count && keys[end] == key) end++;
                    int len = end - start;
                    if (len == 2)
                    {
                        // CoreLib IL：ArraySortHelper<Row>::IntroSort 对长度 2 走
                        // SwapIfGreater(span, comparer, 0, 1)，其语义为
                        
                        if (comparison(sortRows[start], sortRows[start + 1]) > 0)
                        {
                            ProfilerTreeModel.Row tmp = sortRows[start];
                            sortRows[start] = sortRows[start + 1];
                            sortRows[start + 1] = tmp;
                        }
                        pairsInlined++;
                    }
                    else if (len > 2)
                    {
                        sortRows.AsSpan(start, len).Sort(groupComparer);
                        groupsSorted++;
                    }
                    ranges.Add(key, new ValueTuple<int, int>(start, end));
                    start = end;
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9021", e);
                fallbacks++;
                return true;
            }

            // 以下与宿主同序：先递归发射（其异常按原版语义向外传播，不拦截），再收尾清引用。
            int emittedBase = 0;
            List<ProfilerTreeModel.Row> display = emitTargetField.GetValue(__instance) as List<ProfilerTreeModel.Row>;
            if (display != null) emittedBase = display.Count;

            scratch.EmitLevel(__instance, sortRows, __1, 0);

            if (display != null)
            {
                shadowTick++;
                if (Prefs.DevMode && (shadowTick % ShadowPeriod) == 0L)
                    RunShadow(__instance, __0, __1, scratch, display, emittedBase);
            }

            Array.Clear(sortRows, 0, count);
            hits++; if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // 影子比对（仅开发模式、每 ShadowPeriod 次一次）：
        // 让原版在影子发射目标上完整重跑一遍，与本模块发射的行逐条比对。
        // MarkExpanded 的写入均幂等，故重跑不改终态；异常只计数不抛出。
        private static void RunShadow(ProfilerTreeModel model, List<ProfilerTreeModel.Row> rows, ulong key,
            Scratch scratch, List<ProfilerTreeModel.Row> display, int baseCount)
        {
            try
            {
                if (scratch.ShadowTarget == null) scratch.ShadowTarget = new List<ProfilerTreeModel.Row>();
                scratch.ShadowTarget.Clear();
                emitTargetField.SetValue(model, scratch.ShadowTarget);
                try
                {
                    inShadow = true;
                    try { targetMethod.Invoke(model, new object[] { rows, key }); }
                    finally { inShadow = false; }
                }
                finally
                {
                    emitTargetField.SetValue(model, display);
                }

                shadowChecks++;
                int n = scratch.ShadowTarget.Count;
                if (n != display.Count - baseCount) { shadowMismatches++; return; }
                for (int i = 0; i < n; i++)
                {
                    if (!ReferenceEquals(scratch.ShadowTarget[i], display[baseCount + i]))
                    {
                        shadowMismatches++;
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9021", e);
                shadowErrors++;
            }
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
            groupsSorted = 0;
            pairsInlined = 0;
            emptyHits = 0;
            comparerBuilds = 0;
            shadowChecks = 0;
            shadowMismatches = 0;
            shadowErrors = 0;
            shadowTick = 0;
        }

        public static string Report()
        {
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic;
            return "G9021 hits=" + hits
                 + " fallbacks=" + fallbacks
                 + " groups=" + groupsSorted
                 + " pairs=" + pairsInlined
                 + " empty=" + emptyHits
                 + " comparer-builds=" + comparerBuilds
                 + " shadow=" + shadowChecks
                 + " shadow-mismatch=" + shadowMismatches
                 + " shadow-error=" + shadowErrors
                 + " " + shape;
        }
    }
}
