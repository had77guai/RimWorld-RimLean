// ============================================================================
// G9093 · Verse.ProfilerUI.ProfilerRamTable::SyncRows()
//         内存表同步：展开区循环里对 Items / Count 的重复解析提到循环外，视图行列表只取一次
//


// ============================================================================



//   结构（按原指令序归纳，不是按源码猜）：



//     foreach (MemoryReportSection sec in snapshot.Sections)










//   被调者清单（逐个 token 解引用）：TotalBytes x1、List<Entry>::Clear x1、get_Sections x1、
//     List<MemoryReportSection>::GetEnumerator/MoveNext/get_Current/Dispose x1 各一、

//     MemoryReportSection::get_Items x1、List<MemoryReportItem>::get_Count x1、
//     List<Entry>::get_Count x2、ProfilerRowListView::Resize x1、List<Entry>::get_Item x1、
//     List<ProfilerRowData>::get_Item x1、Shape x1、ProfilerRowListView::Notify_RowsChanged x1。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）─────────────────────────────────
//   Prefix 按原指令序整体重放 SyncRows，差别只有三处、都是「同一值重复解析」：
//     ① 展开区内层循环条件：sec.Items 与 Items.Count 各取一次；
//     ② 形状循环：View 与 View.Rows 各取一次，entries.Count 取一次；

//   如实说明：Shape 本体（388 字节 / 134 指令 / 28 次调用）与 Resize 一字未动，

//
// ── 为什么等价（逐条对 IL 核对）────────────────────────────────────────────────
//   · Entry 是 private 嵌套结构（tdNestedPrivate=True），编译期不可命名 ⇒ 运行期反射取类型，
//     并用泛型 Worker<TEntry> 在 TEntry=Entry 下保持强类型，字段读写走 TypedReference（零装箱）。
//   · entries.Add 的顺序、section/item 的取值、Clear 的位置、snapshot 为空时早退的位置逐项照抄。

//     循环体只写 entries，与 Items（List<MemoryReportItem>）类型不同、不可能别名 ⇒ Count 提升等价。
//   · expandedSections / View / Rows 在方法体内没有被任何人改写（Shape 只拿到 Entry 的 ref 与 RowData，

//     （已逐指令核对），故按真 ref 传入列表底层数组元素，与原版 ref entries[i] 语义完全一致。
//   · 主线程独占；无 Rand、无枚举序改动、不触碰 Scribe 存档。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 写回 Entry.item 用预装箱小整数（-1..255）；超出该范围才真正装箱。

//     每 section 一次，不是每行一次。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 未就绪 / 未过 Validate / 任何异常 => return true 交还原生执行（原版开头就 entries.Clear()
//   并全量重建，重跑幂等，不会重复追加）；Validate 锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9093", "内存表同步消除展开区与形状循环的重复解析", 1, HostGen.V17)]
    public static class G9093
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(848)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 847;

        public const string ContractId = "G9093.VC-RH-RAM_TABLE_SYNC_FORMAT.syncrows-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerRamTable::SyncRows@0x06003DED"
            + "（1.7 实测 codeSize=288 / 101 条指令 / 实例方法 / 无形参 / 返回 System.Void / 回边 3 / newobj 0）。\n"
            + "消除的成本：展开区内层循环条件每轮重做 MemoryReportSection::get_Items 与 List<MemoryReportItem>::get_Count；"
            + "形状循环每行重取 View / View.Rows；外层 foreach 的结构枚举器调用。\n"
            + "做法：Prefix 按原指令序整体重放，Entry 经泛型 Worker<TEntry> 保持强类型（零装箱），Shape 走开放实例委托。\n"
            + "行为严格等价依据：Items 是自动属性恒返回同一引用、循环体只写 entries 不可能别名；expandedSections/View/Rows 方法内无改写；"
            + "Shape 当前版本对 Entry 只读不写，故按真 ref 传底层数组元素与原版 ref entries[i] 一致；Clear/Add 顺序逐项照抄。\n"
            + "安全阀：Gate 关闭、未就绪、未通过 Validate 或任何异常 => return true 交还原生执行（原版全量重建，重跑幂等）。\n"
            + "触发条件：性能分析器内存表周期同步（WARM_TICK），亦被 ExpandAll 调用。";

        // ── 当前版本实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 288;
        private const int TargetInstructions = 101;
        private const int TargetCalls = 19;
        private const int TargetNewObjs = 0;
        private const int TargetBackBranches = 3;

        private static Type tableType;
        private static Type entryType;
        private static MethodInfo targetMethod;
        private static MethodInfo shapeMethod;
        private static FieldInfo entriesField;
        private static FieldInfo snapshotField;
        private static FieldInfo expandedField;
        private static FieldInfo viewField;
        private static FieldInfo sectionField;
        private static FieldInfo itemField;
        private static bool resolved;
        private static bool ready;
        private static string resolveError;

        private delegate void SyncFn(ProfilerRamTable table);
        private static SyncFn replay;

        // 预装箱小整数：写回 Entry.item 时避免每行装箱。
        private static object[] intBoxes;

        private static long hits;
        private static long passes;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tableType = typeof(ProfilerRamTable);
                entryType = AccessTools.Inner(tableType, "Entry");
                if (entryType == null) return;
                targetMethod = AccessTools.Method(tableType, "SyncRows", new Type[0]);
                shapeMethod = AccessTools.Method(tableType, "Shape",
                    new Type[] { entryType.MakeByRefType(), typeof(ProfilerRowData) });
                entriesField = AccessTools.Field(tableType, "entries");
                snapshotField = AccessTools.Field(tableType, "snapshot");
                expandedField = AccessTools.Field(tableType, "expandedSections");
                viewField = AccessTools.Field(tableType, "View");
                sectionField = AccessTools.Field(entryType, "section");
                itemField = AccessTools.Field(entryType, "item");
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 框架安装序：有 Install(Harmony) 就只调它，不再走类处理器；本类不带 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9093).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        // ── 强类型 Worker：TEntry = Entry（私有嵌套结构），全程零装箱 ─────────────────
        private static class Worker<TEntry> where TEntry : struct
        {
            public delegate void ShapeInvoker(ProfilerRamTable table, ref TEntry entry, ProfilerRowData row);

            public static FieldInfo SectionField;
            public static FieldInfo ItemField;
            public static FieldInfo BackingArrayField;
            public static FieldInfo RowsField;
            public static MethodInfo SectionsGetter;
            public static MethodInfo NameGetter;
            public static MethodInfo ItemsGetter;
            public static MethodInfo ResizeMethod;
            public static MethodInfo NotifyMethod;
            public static ShapeInvoker ShapeCall;
            public static readonly object[] ResizeArgs = new object[1];

            public static string Prepare()
            {
                SectionField = sectionField;
                ItemField = itemField;
                if (SectionField == null) return "Entry.section 字段未解析";
                if (ItemField == null) return "Entry.item 字段未解析";
                if (snapshotField == null) return "snapshot 字段未解析";
                if (viewField == null) return "View 字段未解析";
                if (shapeMethod == null) return "Shape 方法未解析";
                Type snapshotType = snapshotField.FieldType;
                SectionsGetter = AccessTools.PropertyGetter(snapshotType, "Sections");
                if (SectionsGetter == null) return "ProcessMemorySnapshot::get_Sections 未解析";
                Type sectionType = SectionsGetter.ReturnType.GetGenericArguments()[0];
                NameGetter = AccessTools.PropertyGetter(sectionType, "Name");
                if (NameGetter == null) return "MemoryReportSection::get_Name 未解析";
                ItemsGetter = AccessTools.PropertyGetter(sectionType, "Items");
                if (ItemsGetter == null) return "MemoryReportSection::get_Items 未解析";
                Type viewType = viewField.FieldType;
                ResizeMethod = AccessTools.Method(viewType, "Resize", new Type[] { typeof(int) });
                if (ResizeMethod == null) return "ProfilerRowListView::Resize(int) 未解析";
                NotifyMethod = AccessTools.Method(viewType, "Notify_RowsChanged", new Type[0]);
                if (NotifyMethod == null) return "ProfilerRowListView::Notify_RowsChanged() 未解析";
                RowsField = AccessTools.Field(viewType, "Rows");
                if (RowsField == null) return "ProfilerRowListView.Rows 字段未解析";
                BackingArrayField = typeof(List<TEntry>).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
                if (BackingArrayField == null) return "List<T>._items 字段未解析（无法按真 ref 传入列表元素）";
                ShapeCall = (ShapeInvoker)Delegate.CreateDelegate(typeof(ShapeInvoker), shapeMethod);
                if (ShapeCall == null) return "Shape 开放实例委托创建失败";
                return null;
            }

            // 与原方法逐指令同序重放；差异只在重复解析已提前取值。
            public static void Run(ProfilerRamTable table)
            {
                List<TEntry> entries = (List<TEntry>)entriesField.GetValue(table);
                entries.Clear();
                object snapshot = snapshotField.GetValue(table);
                if (snapshot == null) return;
                IList sections = (IList)SectionsGetter.Invoke(snapshot, null);
                HashSet<string> expanded = (HashSet<string>)expandedField.GetValue(table);
                for (int si = 0; si < sections.Count; si++)
                {
                    object section = sections[si];
                    TEntry head = default(TEntry);
                    WriteSection(ref head, section);
                    WriteItem(ref head, -1);
                    entries.Add(head);
                    if (!expanded.Contains((string)NameGetter.Invoke(section, null))) continue;
                    IList items = (IList)ItemsGetter.Invoke(section, null);
                    int n = items.Count;
                    for (int i = 0; i < n; i++)
                    {
                        TEntry e = default(TEntry);
                        WriteSection(ref e, section);
                        WriteItem(ref e, i);
                        entries.Add(e);
                    }
                }
                object view = viewField.GetValue(table);
                int m = entries.Count;
                ResizeArgs[0] = PreboxedInt(m);
                ResizeMethod.Invoke(view, ResizeArgs);
                List<ProfilerRowData> rows = (List<ProfilerRowData>)RowsField.GetValue(view);
                TEntry[] slots = (TEntry[])BackingArrayField.GetValue(entries);
                for (int i = 0; i < m; i++)
                {
                    ShapeCall(table, ref slots[i], rows[i]);
                }
                NotifyMethod.Invoke(view, null);
            }

            private static void WriteSection(ref TEntry entry, object section)
            {
                SectionField.SetValueDirect(__makeref(entry), section);
            }

            private static void WriteItem(ref TEntry entry, int item)
            {
                ItemField.SetValueDirect(__makeref(entry), PreboxedInt(item));
            }
        }

        private static object PreboxedInt(int v)
        {
            object[] boxes = intBoxes;
            if (boxes != null && v >= -1 && v < boxes.Length - 1) return boxes[v + 1];
            return v;
        }

        private static bool Prefix(ProfilerRamTable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || replay == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            // View 为空时原版在 Resize 处抛空引用；本模块不做任何事，交还原版抛出真实异常。
            if (viewField == null || viewField.GetValue(__instance) == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                replay(__instance);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9093", e);
                // fail-safe：原版开头即 entries.Clear() 并全量重建，重跑幂等，直接交还原生执行。
                fallbacks++;
                return true;
            }
        }

        
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;
        private static string opcodeError;

        private static bool EnsureOpcodeTable()
        {
            if (oneByteOps != null) return opcodeError == null;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort value = (ushort)op.Value;
                if (op.Size == 1) one[value & 0xFF] = op;
                else two[value & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
            // 自校准：拿已知 opcode 逐个自证「名字 + 操作数类型」，不拿条目数当闸（规模随 .NET 版本变）。
            if (one[0x00].Name != "nop" || one[0x00].OperandType != OperandType.InlineNone)
                opcodeError = "0x00 应为 nop/InlineNone，现=" + Describe(one[0x00]);
            else if (one[0x2A].Name != "ret" || one[0x2A].OperandType != OperandType.InlineNone)
                opcodeError = "0x2A 应为 ret/InlineNone，现=" + Describe(one[0x2A]);
            else if (one[0x28].Name != "call" || one[0x28].OperandType != OperandType.InlineMethod)
                opcodeError = "0x28 应为 call/InlineMethod，现=" + Describe(one[0x28]);
            else if (one[0x72].Name != "ldstr" || one[0x72].OperandType != OperandType.InlineString)
                opcodeError = "0x72 应为 ldstr/InlineString，现=" + Describe(one[0x72]);
            else if (two[0x01].Name != "ceq" || (ushort)two[0x01].Value != 0xFE01)
                opcodeError = "0xFE01 应为 ceq，现=" + Describe(two[0x01]);
            else opcodeError = null;
            return opcodeError == null;
        }

        private static string Describe(OpCode op)
        {
            return (op.Name ?? "null") + "/" + op.OperandType + "/0x" + ((ushort)op.Value).ToString("X4");
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }

        private sealed class IlScan
        {
            public int Instructions;
            public int Calls;
            public int NewObjs;
            public int BackBranches;
            public readonly Dictionary<string, int> Named = new Dictionary<string, int>();

            public int Count(string key)
            {
                int c;
                return Named.TryGetValue(key, out c) ? c : 0;
            }
        }

        private static string ScanIl(byte[] il, Module module, IlScan scan)
        {
            if (il == null) return "IL 字节为空";
            if (module == null) return "模块为空";
            if (!EnsureOpcodeTable()) return "操作码表自校准未通过：" + opcodeError;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @" + start;
                    op = twoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = oneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0)
                    return "未知操作码 @IL_" + start.ToString("X4") + " 字节 0x" + first.ToString("X2");
                scan.Instructions++;
                int operandPos = pos;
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
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                        size = 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        size = 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @" + start;
                        int n = ReadInt32(il, pos);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @" + start;
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @" + start;
                }
                if (pos + size > count)
                    return "操作数越界 @IL_" + start.ToString("X4") + "（类型 " + op.OperandType + "，需 " + size
                        + " 字节，仅剩 " + (count - pos) + "）";
                pos += size;

                if (op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value || op.Value == OpCodes.Newobj.Value)
                {
                    if (op.Value == OpCodes.Newobj.Value) scan.NewObjs++;
                    else scan.Calls++;
                    int token = ReadInt32(il, operandPos);
                    string name;
                    try
                    {
                        MethodBase callee = module.ResolveMethod(token);
                        if (callee == null || callee.DeclaringType == null)
                            return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                        name = callee.DeclaringType.Name + "::" + callee.Name;
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + Gate.Desc(e);
                    }
                    int seen;
                    scan.Named.TryGetValue(name, out seen);
                    scan.Named[name] = seen + 1;
                }
                else if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch)
                {
                    int target = -1;
                    if (op.OperandType == OperandType.ShortInlineBrTarget) target = pos + (sbyte)il[operandPos];
                    else if (op.OperandType == OperandType.InlineBrTarget) target = pos + ReadInt32(il, operandPos);
                    if (target >= 0 && target <= start) scan.BackBranches++;
                }
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        private static bool HasParam(ParameterInfo[] ps, string name, Type type)
        {
            for (int i = 0; i < ps.Length; i++)
                if (ps[i].Name == name && ps[i].ParameterType == type) return true;
            return false;
        }

        // ── Validate：真实校验（代际 / 目标方法 / 极性 / 形参名型 / IL 结构 / 负对照）────────
        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9093 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17)
                return "G9093 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGeneration + "）";
            if (targetMethod == null)
                return "G9093 目标方法缺失：Verse.ProfilerUI.ProfilerRamTable::SyncRows()";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9093 目标不是 MethodInfo";
            if (targetMethod.IsStatic) return "G9093 目标必须是实例方法（当前版本 mdStatic=False）";
            if (mi.ReturnType != typeof(void)) return "G9093 目标返回类型必须为 System.Void，现=" + mi.ReturnType;
            if (targetMethod.GetParameters().Length != 0) return "G9093 目标必须无形参";

            if (entryType == null) return "G9093 嵌套类型缺失 ProfilerRamTable+Entry";
            if (!entryType.IsValueType) return "G9093 Entry 必须是值类型（现=" + entryType + "）";
            if (entriesField == null) return "G9093 反射字段缺失 entries";
            if (entriesField.IsStatic) return "G9093 entries 必须是实例字段";
            if (snapshotField == null) return "G9093 反射字段缺失 snapshot";
            if (snapshotField.IsStatic) return "G9093 snapshot 必须是实例字段";
            if (expandedField == null) return "G9093 反射字段缺失 expandedSections";
            if (expandedField.IsStatic) return "G9093 expandedSections 必须是实例字段";
            if (viewField == null) return "G9093 反射字段缺失 View";
            if (viewField.IsStatic) return "G9093 View 必须是实例字段";
            if (sectionField == null) return "G9093 反射字段缺失 Entry.section";
            if (sectionField.IsStatic) return "G9093 Entry.section 必须是实例字段";
            if (itemField == null) return "G9093 反射字段缺失 Entry.item";
            if (itemField.IsStatic) return "G9093 Entry.item 必须是实例字段";
            if (shapeMethod == null) return "G9093 反射方法缺失 Shape(ref Entry,ProfilerRowData)";
            if (shapeMethod.IsStatic) return "G9093 Shape 必须是实例方法";

            // 方法头交给运行时解析：GetILAsByteArray() 返回的是已按 tiny/fat 定界后的指令字节。
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9093 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9093 目标方法 IL 字节为空";
            if (il.Length != TargetCodeSize)
                return "G9093 锚点：codeSize=" + il.Length + "，期望 " + TargetCodeSize;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, targetMethod.Module, scan);
            if (scanErr != null) return "G9093 IL 解码失败：" + scanErr;
            if (scan.Instructions != TargetInstructions)
                return "G9093 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9093 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9093 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.BackBranches != TargetBackBranches)
                return "G9093 锚点：回边=" + scan.BackBranches + "，期望 " + TargetBackBranches;

            string[] required =
            {
                "List`1::Clear",
                "List`1::Add",
                "List`1::get_Count",
                "List`1::get_Item",
                "List`1::GetEnumerator",
                "HashSet`1::Contains",
                "MemoryReportSection::get_Name",
                "MemoryReportSection::get_Items",
                "ProcessMemorySnapshot::get_Sections",
                "ProfilerRamTable::Shape",
                "ProfilerRowListView::Resize",
                "ProfilerRowListView::Notify_RowsChanged",
            };
            int[] expected = { 1, 2, 3, 2, 1, 1, 1, 1, 1, 1, 1, 1 };
            for (int i = 0; i < required.Length; i++)
            {
                int actual = scan.Count(required[i]);
                if (actual != expected[i])
                    return "G9093 锚点：" + required[i] + "=" + actual + "，期望 " + expected[i];
            }

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(tableType, "SyncRowsX", new Type[0]) != null)
                return "G9093 负对照失守：编造方法 SyncRowsX 竟然存在（判据空转）";
            if (scan.Count("ProfilerRamTable::BuildFullSubtree") != 0)
                return "G9093 负对照失守：本方法不该出现 BuildFullSubtree";

            // Prefix 形参名型机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo prefix = typeof(G9093).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9093 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9093 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (!HasParam(pp, "__instance", typeof(ProfilerRamTable))) return "G9093 Prefix 缺少 __instance(ProfilerRamTable)";

            // 预装箱表 + 强类型 Worker（全部检查通过后才建立运行期快路径）。
            object[] boxes = new object[257];
            for (int i = 0; i < boxes.Length; i++) boxes[i] = i - 1;
            intBoxes = boxes;

            Type workerType = typeof(Worker<>).MakeGenericType(entryType);
            MethodInfo prepare = workerType.GetMethod("Prepare", BindingFlags.Public | BindingFlags.Static);
            if (prepare == null) return "G9093 Worker.Prepare 缺失";
            string perr = (string)prepare.Invoke(null, null);
            if (perr != null) return "G9093 " + perr;
            MethodInfo run = workerType.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            if (run == null) return "G9093 Worker.Run 缺失";
            replay = (SyncFn)Delegate.CreateDelegate(typeof(SyncFn), run);
            if (replay == null) return "G9093 Worker.Run 委托创建失败";

            ready = true;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            passes = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9093 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks;
        }
    }
}
