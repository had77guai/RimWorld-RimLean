// ============================================================================
// G9092 · Verse.ProfilerUI.ProfilerRamTable::BuildFullSubtree(int, List<ProfilerRowData>)
//         内存表子树展开：循环条件里对 section / Items / Count 的重复解析提到循环外一次
//


// ============================================================================

//   形态：实例方法（mdStatic=False，mdVirtual=True，family），形参 index(int)、into(List<ProfilerRowData>)，


//   结构（按原指令序归纳，不是按源码猜）：














//   被调者清单（逐个 token 解引用）：entries::get_Count x1、entries::get_Item x1、Shape x2、
//     List<ProfilerRowData>::Add x1、MemoryReportSection::get_Items x1、

//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）─────────────────────────────────
//   Prefix 按原指令序整体重放 BuildFullSubtree，唯一差别：进循环前把
//   entry.section、sec.Items、Items.Count 各取一次存进局部变量，循环体不再每轮重解析。
//   如实说明：Shape 本体（388 字节 / 134 指令 / 28 次调用）与 new ProfilerRowData() 一字未动，

//
// ── 为什么等价（逐条对 IL 核对）────────────────────────────────────────────────
//   · Entry 是 private 嵌套结构（tdNestedPrivate=True），编译期不可命名 ⇒ 运行期反射取类型，
//     并用泛型 Worker<TEntry> 在 TEntry=Entry 下保持强类型，全程零装箱；字段读写走
//     FieldInfo.GetValueDirect/SetValueDirect（TypedReference），不生成 Entry 的装箱副本。
//   · 原版 Shape(ref entry, row) 传的是局部副本（不是 entries 的元素），本模块同样用局部副本 ⇒ 无差别。
//   · 循环条件里的 entry.section 是局部副本的字段；循环内 Shape 只对 e2 调用，没有任何指令写 entry
//     ⇒ 每轮重读必然同值，提升到循环外等价。

//     循环体只写 into（List<ProfilerRowData>），与 Items（List<MemoryReportItem>）类型不同、不可能别名
//     ⇒ 循环内 Items.Count 不可能变，提升等价。
//   · into.Add 追加顺序、Shape 调用点、两次 new ProfilerRowData() 的位置逐项照抄。
//   · 主线程独占（Profiler UI 只在主线程跑）；无 Rand、无枚举序改动、不触碰 Scribe 存档。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · ReadItem 走 FieldInfo.GetValueDirect，返回 object 时会把 int 装箱一次：每次调用一次，
//     不随行数增长。
//   · 写回 e2.item 用预装箱小整数（-1..255）；超出该范围才真正装箱。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 未就绪 / 未过 Validate / 任何异常 => 先把 into 裁回进入时的长度再 return true 交还原生执行；
//   Validate 锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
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
    [LeanModule("G9092", "内存表子树展开消除循环内属性重复解析", 1, HostGen.V17)]
    public static class G9092
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(847)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 846;

        public const string ContractId = "G9092.VC-RH-RAM_TABLE_SYNC_FORMAT.buildfullsubtree-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerRamTable::BuildFullSubtree(int,System.Collections.Generic.List`1<Verse.ProfilerUI.ProfilerRowData>)@0x06003DEE"
            + "（1.7 实测 codeSize=142 / 60 条指令 / 实例方法 / 形参 index,into / 返回 System.Boolean / 回边 1 / newobj 2）。\n"
            + "消除的成本：子树展开循环的条件里，每行重复解析 entry.section、MemoryReportSection::get_Items 与 List<MemoryReportItem>::get_Count；"
            + "改为进循环前各取一次。\n"
            + "做法：Prefix 按原指令序整体重放，Entry 经泛型 Worker<TEntry> 保持强类型（零装箱），Shape 走开放实例委托。\n"
            + "行为严格等价依据：entry 是局部副本且循环内无人写它；Items 是自动属性恒返回同一引用；循环体只写 into，与 Items 不可能别名；"
            + "追加顺序、Shape 调用点、两次 new ProfilerRowData 位置逐项照抄。\n"
            + "安全阀：Gate 关闭、未就绪、未通过 Validate 或任何异常 => 把 into 裁回原长度后 return true 交还原生执行。\n"
            + "触发条件：性能分析器内存表展开某棵子树时（ON_DEMAND）。";

        // ── 当前版本实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 142;
        private const int TargetInstructions = 60;
        private const int TargetCalls = 8;
        private const int TargetNewObjs = 2;
        private const int TargetBackBranches = 1;

        private static Type tableType;
        private static Type entryType;
        private static MethodInfo targetMethod;
        private static MethodInfo shapeMethod;
        private static MethodInfo itemsGetter;
        private static FieldInfo entriesField;
        private static FieldInfo sectionField;
        private static FieldInfo itemField;
        private static bool resolved;
        private static bool ready;
        private static string resolveError;

        private delegate bool BuildSubtreeFn(ProfilerRamTable table, int index, List<ProfilerRowData> into);
        private static BuildSubtreeFn replay;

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
                targetMethod = AccessTools.Method(tableType, "BuildFullSubtree",
                    new Type[] { typeof(int), typeof(List<ProfilerRowData>) });
                shapeMethod = AccessTools.Method(tableType, "Shape",
                    new Type[] { entryType.MakeByRefType(), typeof(ProfilerRowData) });
                entriesField = AccessTools.Field(tableType, "entries");
                sectionField = AccessTools.Field(entryType, "section");
                itemField = AccessTools.Field(entryType, "item");
                // Items 的声明类型由 Entry.section 的真实字段类型派生，不写死类型名字符串。
                if (sectionField != null) itemsGetter = AccessTools.PropertyGetter(sectionField.FieldType, "Items");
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
            MethodInfo prefix = typeof(G9092).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        // ── 强类型 Worker：TEntry = Entry（私有嵌套结构），全程零装箱 ─────────────────
        private static class Worker<TEntry> where TEntry : struct
        {
            public delegate void ShapeInvoker(ProfilerRamTable table, ref TEntry entry, ProfilerRowData row);

            public static FieldInfo SectionField;
            public static FieldInfo ItemField;
            public static ShapeInvoker ShapeCall;

            public static string Prepare()
            {
                SectionField = sectionField;
                ItemField = itemField;
                if (SectionField == null) return "Entry.section 字段未解析";
                if (ItemField == null) return "Entry.item 字段未解析";
                if (shapeMethod == null) return "Shape 方法未解析";
                ShapeCall = (ShapeInvoker)Delegate.CreateDelegate(typeof(ShapeInvoker), shapeMethod);
                if (ShapeCall == null) return "Shape 开放实例委托创建失败";
                return null;
            }

            // 与原方法逐指令同序重放；差异只在循环条件的三次重复解析已提到循环外。
            public static bool Run(ProfilerRamTable table, int index, List<ProfilerRowData> into)
            {
                List<TEntry> entries = (List<TEntry>)entriesField.GetValue(table);
                if (index >= entries.Count) return false;
                TEntry entry = entries[index];
                ProfilerRowData row = new ProfilerRowData();
                ShapeCall(table, ref entry, row);
                into.Add(row);
                if (ReadItem(ref entry) >= 0) return true;
                object section = ReadSection(ref entry);
                IList items = (IList)itemsGetter.Invoke(section, null);
                int n = items.Count;
                for (int i = 0; i < n; i++)
                {
                    ProfilerRowData child = new ProfilerRowData();
                    TEntry childEntry = default(TEntry);
                    WriteSection(ref childEntry, section);
                    WriteItem(ref childEntry, i);
                    ShapeCall(table, ref childEntry, child);
                    into.Add(child);
                }
                return true;
            }

            private static int ReadItem(ref TEntry entry)
            {
                return (int)ItemField.GetValueDirect(__makeref(entry));
            }

            private static object ReadSection(ref TEntry entry)
            {
                return SectionField.GetValueDirect(__makeref(entry));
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

        private static bool Prefix(ProfilerRamTable __instance, int index, List<ProfilerRowData> into, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || replay == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            int saved = into != null ? into.Count : 0;
            try
            {
                __result = replay(__instance, index, into);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9092", e);
                // fail-safe：本方法只向 into 追加，裁回原长度后交还原生执行即可完全复原。
                try { if (into != null && into.Count > saved) into.RemoveRange(saved, into.Count - saved); }
                catch (Exception ex) { Probe.ReportException(Slot, "G9092", ex); }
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
            if (resolveError != null) return "G9092 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17)
                return "G9092 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGeneration + "）";
            if (targetMethod == null)
                return "G9092 目标方法缺失：Verse.ProfilerUI.ProfilerRamTable::BuildFullSubtree(int,List<ProfilerRowData>)";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9092 目标不是 MethodInfo";
            if (targetMethod.IsStatic) return "G9092 目标必须是实例方法（当前版本 mdStatic=False）";
            if (mi.ReturnType != typeof(bool)) return "G9092 目标返回类型必须为 bool，现=" + mi.ReturnType;

            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 2) return "G9092 目标形参数量=" + hp.Length + "，期望 2";
            if (hp[0].ParameterType != typeof(int) || hp[0].Name != "index")
                return "G9092 形参0 必须为 int index（现=" + hp[0].ParameterType.Name + " " + hp[0].Name + "）";
            if (hp[1].ParameterType != typeof(List<ProfilerRowData>) || hp[1].Name != "into")
                return "G9092 形参1 必须为 List<ProfilerRowData> into（现=" + hp[1].ParameterType.Name + " " + hp[1].Name + "）";

            if (entryType == null) return "G9092 嵌套类型缺失 ProfilerRamTable+Entry";
            if (!entryType.IsValueType) return "G9092 Entry 必须是值类型（现=" + entryType + "）";
            if (entriesField == null) return "G9092 反射字段缺失 entries";
            if (entriesField.IsStatic) return "G9092 entries 必须是实例字段";
            if (sectionField == null) return "G9092 反射字段缺失 Entry.section";
            if (sectionField.IsStatic) return "G9092 Entry.section 必须是实例字段";
            if (itemField == null) return "G9092 反射字段缺失 Entry.item";
            if (itemField.IsStatic) return "G9092 Entry.item 必须是实例字段";
            if (shapeMethod == null) return "G9092 反射方法缺失 Shape(ref Entry,ProfilerRowData)";
            if (shapeMethod.IsStatic) return "G9092 Shape 必须是实例方法";
            if (itemsGetter == null) return "G9092 反射方法缺失 Waylith.Diagnostics.MemoryReportSection::get_Items";
            if (itemsGetter.IsStatic) return "G9092 MemoryReportSection::get_Items 必须是实例方法";

            // 方法头交给运行时解析：GetILAsByteArray() 返回的是已按 tiny/fat 定界后的指令字节。
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9092 目标方法无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9092 目标方法 IL 字节为空";
            if (il.Length != TargetCodeSize)
                return "G9092 锚点：codeSize=" + il.Length + "，期望 " + TargetCodeSize;

            IlScan scan = new IlScan();
            string scanErr = ScanIl(il, targetMethod.Module, scan);
            if (scanErr != null) return "G9092 IL 解码失败：" + scanErr;
            if (scan.Instructions != TargetInstructions)
                return "G9092 锚点：指令数=" + scan.Instructions + "，期望 " + TargetInstructions;
            if (scan.Calls != TargetCalls)
                return "G9092 锚点：call+callvirt=" + scan.Calls + "，期望 " + TargetCalls;
            if (scan.NewObjs != TargetNewObjs)
                return "G9092 锚点：newobj=" + scan.NewObjs + "，期望 " + TargetNewObjs;
            if (scan.BackBranches != TargetBackBranches)
                return "G9092 锚点：回边=" + scan.BackBranches + "，期望 " + TargetBackBranches;

            string[] required =
            {
                "ProfilerRamTable::Shape",
                "List`1::get_Count",
                "List`1::get_Item",
                "List`1::Add",
                "MemoryReportSection::get_Items",
                "ProfilerRowData::.ctor",
            };
            int[] expected = { 2, 2, 1, 2, 1, 2 };
            for (int i = 0; i < required.Length; i++)
            {
                int actual = scan.Count(required[i]);
                if (actual != expected[i])
                    return "G9092 锚点：" + required[i] + "=" + actual + "，期望 " + expected[i];
            }

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(tableType, "BuildFullSubtreeX", new Type[] { typeof(int), typeof(List<ProfilerRowData>) }) != null)
                return "G9092 负对照失守：编造方法 BuildFullSubtreeX 竟然存在（判据空转）";
            if (scan.Count("ProfilerRowListView::Resize") != 0)
                return "G9092 负对照失守：本方法不该出现 ProfilerRowListView::Resize";

            // Prefix 形参名型机械闸：名字与宿主不一致会让补丁静默挂 0 个。
            MethodInfo prefix = typeof(G9092).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9092 Prefix 方法缺失";
            if (prefix.ReturnType != typeof(bool)) return "G9092 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = prefix.GetParameters();
            if (!HasParam(pp, "__instance", typeof(ProfilerRamTable))) return "G9092 Prefix 缺少 __instance(ProfilerRamTable)";
            if (!HasParam(pp, "index", typeof(int))) return "G9092 Prefix 缺少 int index";
            if (!HasParam(pp, "into", typeof(List<ProfilerRowData>))) return "G9092 Prefix 缺少 List<ProfilerRowData> into";
            if (!HasParam(pp, "__result", typeof(bool).MakeByRefType())) return "G9092 Prefix 缺少 ref bool __result";

            // 预装箱表 + 强类型 Worker（全部检查通过后才建立运行期快路径）。
            object[] boxes = new object[257];
            for (int i = 0; i < boxes.Length; i++) boxes[i] = i - 1;
            intBoxes = boxes;

            Type workerType = typeof(Worker<>).MakeGenericType(entryType);
            MethodInfo prepare = workerType.GetMethod("Prepare", BindingFlags.Public | BindingFlags.Static);
            if (prepare == null) return "G9092 Worker.Prepare 缺失";
            string perr = (string)prepare.Invoke(null, null);
            if (perr != null) return "G9092 " + perr;
            MethodInfo run = workerType.GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
            if (run == null) return "G9092 Worker.Run 缺失";
            replay = (BuildSubtreeFn)Delegate.CreateDelegate(typeof(BuildSubtreeFn), run);
            if (replay == null) return "G9092 Worker.Run 委托创建失败";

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
            return "G9092 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks;
        }
    }
}
