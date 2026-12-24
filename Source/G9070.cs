// G9070 · Profiler 程序集对话框 DoWindowContents 每次 OnGUI 都 new 一个过滤结果 List<Row>，改为按元素类型复用同一实例（Clear 不 new）
// 优化项 S1_P039（Tier 1 快速路径；主题 VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI）

// 合同：G9070.VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI.filter-buffer-reuse.v1
//

//    宿主版本 1.7.9833.26819；section-walk 把 RVA 换算为文件偏移。



//     ——Rect 是值类型，其 .ctor 不产生堆分配；本方法唯一的堆分配就是 @60 的 List<Row>。
//   结构：SyncLines() → Text.set_Font → search = Widgets.TextField(...) → 过滤 rows 进 local0（唯一 List）
//     → 累加行高 local1 → Widgets.BeginScrollView → 逐行绘制（视口外跳过 DrawRow，原逻辑）→ EndScrollView。
//   List<Row> 只作局部变量：方法内被枚举三次（过滤后累加行高、过滤后绘制、以及自身过滤循环），
//     绝不写入字段、不返回、不跨帧持有。


//


//   但那样就必须把 198 条指令的 UI 绘制（GUI.color、BeginScrollView、Label、DrawRow 调用序）整段重写，
//   行为风险远高于这点分配收益。故取最小等价改动：Transpiler 只做 1:1 指令替换

//   全部分支与 EH 结构一字不动。
//   Row 是 Dialog_ProfilerAssemblies 的 private 嵌套类型，C# 源码无法直接书写 List<Row>；
//   元素类型在补丁安装时从被替换指令的操作数（List<T> 的泛型实参）现读，再 MakeGenericMethod 实例化，
//   不按名字猜类型。
//   等价性：该列表实例只在方法内部被枚举/读取，方法返回后无任何引用留存；复用实例每次进入先 Clear()，
//   内容与顺序与原版逐位相同；容量保留正是被消除的成本（每次重绘的 List 对象与其扩容数组）。
//   主线程：OnGUI 只在主线程执行，缓冲按线程隔离（[ThreadStatic]）。
//   未激活 / 取缓冲异常 ⇒ 退回每次新建，与原版完全一致（fail-safe）。
//
// ── 未做的设计项（如实登记，不做即不写进合同）──
//   ① 行高累加投影：该循环处在 try/finally（EH 196-252）内，删除会留下悬空 EH 子句，
//      合并需向 try 区插入指令，风险远大于一次 O(n) 累加的收益，不做。
//   ② 搜索 IndexOf 结果按行缓存：字典键取整串时 GetHashCode 本身 O(len)，与一次 IndexOf 同阶，
//      不保证更快，且引入陈旧面，不做。

//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9070", "性能分析器程序集对话框每次重绘复用同一过滤列表，消除临时列表及其扩容数组分配", 1, HostGen.V17), HarmonyPatch]
    public static class G9070
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（829）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 828;

        public const string ContractId = "G9070.VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI.filter-buffer-reuse.v1";

        // 安全阀：只在当前宿主形态逐字成立时安装；任一漂移 / 解码失败 ⇒ Validate 返回非 null，模块不装。
        public const string ContractDescription =
            "安全阀：仅当 Verse.ProfilerUI.Dialog_ProfilerAssemblies::DoWindowContents(UnityEngine.Rect) " +
            "在当前宿主上仍是 实例方法/单参数 UnityEngine.Rect/返回 void/codeSize=611，且体内恰有 1 处 List<T> 构造、" +
            "3 次 List 枚举、1 次 DrawRow、1 次 SyncLines 时才安装；任一不符或解码失败 ⇒ Validate 返回非 null，模块不装。" +
            "机制：转写器把唯一的 List 构造替换为按元素类型复用的缓冲（每次进入先 Clear），其余指令与异常处理结构不动。" +
            "等价性：缓冲只作方法内局部列表使用、方法内被枚举、不写字段不返回不跨帧持有，故过滤结果的内容与顺序逐位等价；" +
            "转写器整体 try/catch，异常即原样返回原指令列表；缓冲按线程隔离，模块未激活或取缓冲异常时退回每次新建（与原版完全一致）。";

        private const string TargetTypeName = "Verse.ProfilerUI.Dialog_ProfilerAssemblies";
        private const string TargetMethodName = "DoWindowContents";
        private const int TargetCodeSize = 611;

        private static MethodInfo mTarget;
        private static bool resolved;

        private static long bufferReuses;
        private static long freshAllocations;
        private static long faults;

        public static void Bind(ModuleState s) { State = s; }

        private static bool Active() { return State != null && State.Active; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type t = AccessTools.TypeByName(TargetTypeName);
                if (t == null) return;
                mTarget = AccessTools.Method(t, TargetMethodName, new[] { typeof(Rect) }, null);
            }
            catch (Exception)
            {
                mTarget = null;
            }
        }

        // 每个元素类型一份缓冲；[ThreadStatic] 保证只在当前线程复用（OnGUI 恒在主线程）。
        private static class Buffer<T>
        {
            [ThreadStatic]
            public static List<T> Shared;
        }

        // 转写器把 List<T> 构造换成本方法：返回清空后的复用缓冲；未激活/异常则退回新建，行为与原版一致。
        // 必须 public：本方法被以 call 注入宿主 Assembly-CSharp 方法体，private 跨程序集不可见会抛 MethodAccessException（跨程序集可见性限制）。
        public static List<T> GetFilterBuffer<T>()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Active()) { freshAllocations++; if (meter) ModuleProbe.Fallback(Slot); return new List<T>(); }
                List<T> shared = Buffer<T>.Shared;
                if (shared == null) { shared = new List<T>(); Buffer<T>.Shared = shared; }
                shared.Clear();
                bufferReuses++;
                if (meter) ModuleProbe.Hit(Slot);
                return shared;
            }
            catch (Exception)
            {
                faults++;
                return new List<T>();
            }
        }

        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) { faults++; return new CodeInstruction[0]; }
            List<CodeInstruction> original = IL.Copy(instructions); // 快照在先：入参永不就地改写，失败分支返回本未改快照
            try
            {
                MethodInfo open = typeof(G9070).GetMethod("GetFilterBuffer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (open == null || !open.IsStatic || !open.IsPublic || !open.IsGenericMethodDefinition) { faults++; return original; }
                List<CodeInstruction> working = IL.Copy(original); // 改副本：original 快照保持未改，catch 返回它
                int replaced = 0;
                for (int i = 0; i < working.Count; i++)
                {
                    CodeInstruction ci = working[i];
                    if (ci == null || ci.opcode != OpCodes.Newobj) continue;
                    MethodBase ctor = ci.operand as MethodBase;
                    if (ctor == null || ctor.DeclaringType == null) continue;
                    Type dt = ctor.DeclaringType;
                    if (!dt.IsGenericType || dt.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    Type[] args = dt.GetGenericArguments();
                    if (args.Length != 1 || args[0] == null) continue;
                    MethodInfo closed = open.MakeGenericMethod(args[0]);
                    CodeInstruction rep = new CodeInstruction(OpCodes.Call, closed);
                    if (ci.labels != null) rep.labels.AddRange(ci.labels);
                    if (ci.blocks != null) rep.blocks.AddRange(ci.blocks);
                    working[i] = rep;
                    replaced++;
                }
                if (replaced != 1) { faults++; return original; }
                return working;
            }
            catch (Exception)
            {
                faults++;
                return original;
            }
        }

        public static string Report()
        {
            return "G9070 复用=" + bufferReuses + " 新分配=" + freshAllocations + " 故障=" + faults;
        }

        public static void Clear()
        {
            bufferReuses = 0;
            freshAllocations = 0;
            faults = 0;
        }

        // ── Validate：按当前宿主形态设锚（codeSize + 结构计数），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9070 仅支持 RimWorld 1.7";
            MethodInfo tgt = mTarget;
            if (tgt == null) return "G9070 目标方法缺失：Verse.ProfilerUI.Dialog_ProfilerAssemblies::DoWindowContents(UnityEngine.Rect)";
            Type decl = tgt.DeclaringType;
            if (decl == null || decl.FullName != TargetTypeName) return "G9070 锚点①失败：DeclaringType=" + (decl == null ? "null" : decl.FullName);
            if (tgt.IsStatic) return "G9070 锚点①失败：目标方法变成 static（实例方法须用 __instance 语义）";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Rect)) return "G9070 锚点①失败：参数不再是单个 UnityEngine.Rect";
            if (tgt.ReturnType != typeof(void)) return "G9070 锚点①失败：返回类型不是 void";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll") return "G9070 锚点①失败：目标方法不在 Assembly-CSharp.dll";
            int cs;
            try
            {
                MethodBody mb = tgt.GetMethodBody();
                byte[] ilb = mb == null ? null : mb.GetILAsByteArray();
                cs = ilb == null ? -1 : ilb.Length;
            }
            catch (Exception) { return "G9070 锚点②失败：读方法体异常"; }
            if (cs != TargetCodeSize) return "G9070 锚点②失败：codeSize=" + cs + "，要求 " + TargetCodeSize + "（指纹漂移）";
            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G9070 原方法 IL 解码失败：" + why;
            int listCtors = CountListCtors(body, decl);
            if (listCtors != 1) return "G9070 锚点③失败：List<Row> 构造数=" + listCtors + "，要求1";
            int enums = CountMethodCalls(body, "GetEnumerator", OpCodes.Callvirt);
            if (enums != 3) return "G9070 锚点③失败：List.GetEnumerator 数=" + enums + "，要求3";
            int draws = CountMethodCalls(body, "DrawRow", OpCodes.Call);
            if (draws != 1) return "G9070 锚点③失败：DrawRow 调用数=" + draws + "，要求1";
            int syncs = CountMethodCalls(body, "SyncLines", OpCodes.Call);
            if (syncs != 1) return "G9070 锚点③失败：SyncLines 调用数=" + syncs + "，要求1";
            MethodInfo tr = typeof(G9070).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return "G9070 补丁方法签名异常：Transpiler 缺失";
            MethodInfo gb = typeof(G9070).GetMethod("GetFilterBuffer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (gb == null || !gb.IsGenericMethodDefinition) return "G9070 补丁方法签名异常：GetFilterBuffer<T> 缺失";
            if (!gb.IsPublic) return "G9070 补丁方法签名异常：GetFilterBuffer<T> 必须为 public：注入宿主方法体的调用会撞可见性检查";
            if (AccessTools.Method(decl, "DoWindowContents_G9070_Fabricated", new[] { typeof(Rect) }, null) != null)
                return "G9070 负对照失败：合成方法名竟解析到";
            return null;
        }

        private static int CountMethodCalls(List<DecodedInsn> body, string name, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != op) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == name) n++;
            }
            return n;
        }

        private static int CountListCtors(List<DecodedInsn> body, Type targetDeclaring)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Newobj) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null || mb.DeclaringType == null) continue;
                Type dt = mb.DeclaringType;
                if (!dt.IsGenericType || dt.GetGenericTypeDefinition() != typeof(List<>)) continue;
                Type[] args = dt.GetGenericArguments();
                if (args.Length != 1 || args[0] == null) continue;
                if (targetDeclaring != null && args[0].DeclaringType != targetDeclaring) continue;
                n++;
            }
            return n;
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表；操作数宽度按 OperandType 定 ──
        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public object operand;
        }

        private static readonly int[] StepTable = BuildStepTable();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStepTable()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = (oc.Size == 2 ? 2 : 1) + operand;
            }
            return t;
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

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null;
            err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < il.Length)
            {
                int st = i;
                OpCode oc;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out oc)) { err = "未知双字节操作码 @" + st; return false; }
                }
                else
                {
                    if (!OpByValue.TryGetValue((short)il[i], out oc)) { err = "未知单字节操作码 @" + st; return false; }
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[st + 1] : il[st]];
                if (len <= 0 || st + len > il.Length) { err = "长度越界 @" + st; return false; }
                DecodedInsn di = new DecodedInsn();
                di.opcode = oc;
                int opnd = st + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.InlineMethod:
                        try { di.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "方法标记解析失败 @" + st; return false; }
                        break;
                    case OperandType.InlineField:
                        try { di.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "字段标记解析失败 @" + st; return false; }
                        break;
                    case OperandType.InlineType:
                        try { di.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "类型标记解析失败 @" + st; return false; }
                        break;
                }
                list.Add(di);
                i = st + len;
            }
            result = list;
            return true;
        }
    }
}

// Id: G9070（模块编号）
// ContractId: G9070.VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI.filter-buffer-reuse.v1
// Bind: RimLean.G9070.Bind(ModuleState)
// Targets: RimLean.G9070.Targets() / [HarmonyTargetMethods]


// Helper: RimLean.G9070.GetFilterBuffer<T>() / Buffer<T>.Shared（[ThreadStatic]，每次 Clear 后交出）
// Validate: RimLean.G9070.Validate() —— 实例/单参 Rect/返回 void/Assembly-CSharp.dll/codeSize611/
//   List<Row> 构造恰1（且元素类型是目标类型的嵌套类型）/GetEnumerator 恰3/DrawRow 恰1/SyncLines 恰1/
//   Transpiler 与 GetFilterBuffer 签名在位/负对照；漂移返回非 null => Gate Block

// Clear: RimLean.G9070.Clear()
