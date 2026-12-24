using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // N1 · 思考树优先级排序去重（31 代 · 条目 D2.1-QC2-003）
    //
    // 目标方法：Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage
    //
    // (a) 洗牌插入：不做。Rand.Range 的调用次数与顺序一字未改，
    //     理由见本文件末尾注。
    // (b) 淘汰循环重算：做成。同一次求职调用内，同一子节点的
    //     GetPriority 结果复用；只有经逐条指令核验为无写入、无随机数的求值方法才参与复用。
    //
    // 实测依据：IL 转储显示 TryIssueJobPackage 方法体内 Rand.Range 调用点 1 处、
    
    [LeanModule("N1", "思考树优先级排序去重", 2, HostGen.V17), HarmonyPatch]
    public static class N1
    {
        public static ModuleState State;
        public const string ContractId = "N1.A2.thinktree-priority-reuse.v1";
        public const string ContractDescription = "改什么：思考树优先级排序器淘汰一个候选后，不再对全部剩余子节点重新求值，而是复用同一次求职调用内已经算过的子节点优先级；只有经本机逐条指令核验（无字段写入、无数组写入、无随机数调用）的求值方法才参与复用。\n好处：淘汰候选阶段的重复求值次数下降，子节点越多下降越多。\n代价：若某个子节点的优先级求值会改变状态，复用结果会使选中的工作与原版不同；本机核验只看到被调方法自身的指令，看不到它再往下调用的方法。本机没有实测收益数字，开启属于实验，没效果属正常。\n安全：核验不通过的节点一律走原版求值；洗牌部分的随机数调用次数与顺序一字不改；任何环节异常都会停用本模块并发信指名。";

        private const int MaxSlots = 64;
        private const byte Stfld = 0x7D, Stsfld = 0x80, Stobj = 0x81, Cpobj = 0x70;
        private const byte Call = 0x28, Callvirt = 0x6F, Newobj = 0x73;
        private const byte Cpblk = 0x17, Initblk = 0x18, Initobj = 0x15, Starg = 0x0B;

        private static readonly int[] One = new int[256];
        private static readonly int[] Two = new int[256];
        private static readonly Dictionary<Type, bool> Purity = new Dictionary<Type, bool>();
        private static readonly NodeTable Table = new NodeTable();
        private static readonly Stack<long> Marks = new Stack<long>();
        private static long stamp;
        private static long invocations, reuseHits, freshCalls, rejectedCalls, pureTypes, impureTypes, nestedClears;

        // ★ 原名 `Slot` 与槽位计量的 `const int Slot` 撞名（CS0102），
        //   且同名会让普查的 `GetField("Slot")` 取到**嵌套类型外的歧义** ⇒ 改名。
        //   纯机械重命名，编译器保证全部引用点同步，无行为变化。
        private struct CacheEntry
        {
            public long Stamp;
            public float Value;
        }

        // 排序器用引用同一性做键；子节点实例在思考树里是长命对象，引用同一即同一节点。
        private sealed class NodeTable
        {
            private readonly Dictionary<ThinkNode, CacheEntry> map =
                new Dictionary<ThinkNode, CacheEntry>(Comparer.Instance);
            public int Count { get { return map.Count; } }
            public void Clear() { map.Clear(); }
            public bool TryGet(ThinkNode node, long stamp, out float value)
            {
                CacheEntry slot;
                if (map.TryGetValue(node, out slot) && slot.Stamp == stamp) { value = slot.Value; return true; }
                value = 0f;
                return false;
            }
            public void Put(ThinkNode node, long stamp, float value)
            { if (map.Count < MaxSlots || map.ContainsKey(node)) map[node] = new CacheEntry { Stamp = stamp, Value = value }; }
            private sealed class Comparer : IEqualityComparer<ThinkNode>
            {
                public static readonly Comparer Instance = new Comparer();
                public bool Equals(ThinkNode a, ThinkNode b) { return ReferenceEquals(a, b); }
                public int GetHashCode(ThinkNode n) { return RuntimeHelpers.GetHashCode(n); }
            }
        }

        static N1()
        {
            for (int i = 0; i < 256; i++) { One[i] = -1; Two[i] = -1; }
            
            
            
            // → One[-512] 越界 → IndexOutOfRangeException → 类型初始化失败
            // → Gate.Initialize 捕获 → Block(N1) → 弹「能力自动降级」信（应避免的降级）。
            // 正确判据是 **op.Size**（1 = 单字节 opcode，2 = 双字节 opcode，后者低 8 位即第二字节）。
            // 依据：独立核验的实测读数 —— op.Size==1 共 199 个、op.Size==2 共 27 个，
            
            foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)field.GetValue(null);
                if (op.Size == 1) One[op.Value & 0xFF] = Size(op.OperandType);
                else if (op.Size == 2) Two[op.Value & 0xFF] = Size(op.OperandType);
            }
        }

        private static int Size(OperandType type)
        {
            switch (type)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return -1;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] { AccessTools.Method(typeof(ThinkNode_PrioritySorter), "TryIssueJobPackage",
                new[] { typeof(Pawn), typeof(JobIssueParams) }) };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            var methods = new List<MethodBase>();
            methods.AddRange(Gate.Methods(typeof(ThinkNode_PrioritySorter)));
            methods.Add(AccessTools.Method(typeof(ThinkNode), "GetPriority", new[] { typeof(Pawn) }));
            if (methods.Exists(m => m == null)) throw new MissingMethodException("N1依赖面缺失");
            return methods.ToArray();
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "N1要求G0合同政策v4";
            if (Targets()[0] == null) return "N1原ThinkNode_PrioritySorter.TryIssueJobPackage签名缺失";
            if (AccessTools.Method(typeof(ThinkNode), "GetPriority", new[] { typeof(Pawn) }) == null)
                return "N1原ThinkNode.GetPriority签名缺失";
            if (AccessTools.Method(typeof(Rand), "Range", new[] { typeof(int), typeof(int) }) == null)
                return "N1原Rand.Range签名缺失";
            if (One[Stfld] != 4 || One[Stsfld] != 4 || One[Stobj] != 4 || One[Call] != 4)
                return "N1指令长度表未建成";
            // ★ 修复：转译器要求原 TryIssueJobPackage 内 GetPriority 调用点恰好 1 处，Validate 原先不数 ⇒ 门放行、贴补丁时才爆（假绿）。
            //   与转译器同一把尺子（IL.Calls 比对同一锚点）；取不到指令视图（-1）或计数不为 1 ⇒ 硬拦返回 ⇒ 整模块停用。
            int priorityCalls = CountCalls(Targets()[0], AccessTools.Method(typeof(ThinkNode), "GetPriority", new[] { typeof(Pawn) }));
            if (priorityCalls != 1)
                return "N1原TryIssueJobPackage内GetPriority调用数=" + priorityCalls + "，要求1";
            return null;
        }

        // Validate 专用只读计数：取 Harmony 自己的原始指令视图（与转译器同一解码路径），数 IL.Calls 命中数。
        // 取不到视图返回 -1 ⇒ Validate 判负停用（宁可停用，不许假绿）。
        private static int CountCalls(MethodBase target, MethodBase callee)
        {
            try
            {
                if (target == null || callee == null) return -1;
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return -1;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return -1;
                DynamicMethod dm = new DynamicMethod("n1_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = target;
                a[1] = (ILGenerator)dm.GetILGenerator();
                List<CodeInstruction> raw = ov.Invoke(null, a) as List<CodeInstruction>;
                if (raw == null) return -1;
                int n = 0;
                foreach (CodeInstruction code in raw) if (IL.Calls(code, callee)) n++;
                return n;
            }
            catch (Exception e) { Probe.ReportException(Slot, "N1", e); return -1; }
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // ★ 槽位计量。Slot = manifest 行号 8（N1），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   本模块两个执行路径：Begin（[HarmonyPrefix] 注解挂载体）与 Priority（转译替换体）。
        private const int Slot = 8;

        // 每一次进入排序器都换一轮编号。上一轮的结果因此全部作废，
        // 跨次求职调用之间不留任何复用，也不会泄漏到下一次。
        [HarmonyPrefix]
        public static void Begin(out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);   // 活性见证：置于 guard 判断**之前**
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                invocations++;
                if (Table.Count != 0) { Table.Clear(); nestedClears++; }
                stamp++;
                Marks.Push(stamp);
                __state = 1;   // 本次确实压了栈 ⇒ Finalizer 必须弹栈与之配对
            }
            catch (Exception e) { Gate.Block(State, "N1.求职起点/" + Gate.Desc(e)); }
        }

        // ★ 修复：Marks 原先只 Push 不 Pop ⇒ 栈单调增长，内层标记残留致外层 Priority 的 Peek 拿到内层标记、用错键命中缓存。
        
        //   ⇒ 成功与原体抛异常两路都恰好执行一次；Postfix 与 Finalizer 若都弹会双弹，故不用 Postfix。
        //   __state 守卫：Begin 未真正 Push（模块不可用 / Push 前异常）时不许误弹外层标记。
        [HarmonyFinalizer]
        private static Exception ScopeFinalizer(Exception __exception, int __state)
        {
            try
            {
                if (__state != 0 && Marks.Count > 0) Marks.Pop();
            }
            catch (Exception e) { Gate.Block(State, "N1.求职收尾/" + Gate.Desc(e)); }
            return __exception;   // 原样回传，绝不吞原体异常
        }

        // 替换原版 workingNodes[j].GetPriority(pawn)。
        public static float Priority(ThinkNode node, Pawn pawn)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // ★ 附带修复：node==null 时对空引用取 GetPriority 必抛 NRE 且该分支原在 try 外。
            //   空节点本无从求值 ⇒ 返回 0f 安全出口；非空但模块不可用 ⇒ 仍直调原版求值，语义不变。
            if (node == null)
            { if (meter) ModuleProbe.Fallback(Slot); return 0f; }
            if (!Gate.CanUse(State))
            { if (meter) ModuleProbe.Fallback(Slot); return node.GetPriority(pawn); }
            int revision = Gate.ContractRevision;
            try
            {
                if (Cacheable(node))
                {
                    long mark = Marks.Count == 0 ? 0 : Marks.Peek();
                    float value;
                    if (Table.TryGet(node, mark, out value) && Current(revision))
                    { if (meter) ModuleProbe.Hit(Slot); reuseHits++; State.Hits++; return value; }
                    value = node.GetPriority(pawn);
                    freshCalls++;
                    if (Current(revision))
                    {
                        Table.Put(node, mark, value);
                        State.Misses++;
                        if (meter) ModuleProbe.Miss(Slot);
                    }
                    else if (meter) ModuleProbe.Fallback(Slot);   // 求了值但不得缓存 ⇒ 与复用/写入缓存都不同
                    return value;
                }
            }
            catch (Exception e)
            {
                Gate.Block(State, "N1.优先级复用/" + Gate.Desc(e));
                throw;   // 求值已抛异常：原样上抛，不再二次求值（避免副作用重复或换抛不同异常）
            }
            if (meter) ModuleProbe.Fallback(Slot);   // 不可缓存 ⇒ 退回原版求值
            rejectedCalls++;
            return node.GetPriority(pawn);
        }

        private static bool Cacheable(ThinkNode node)
        {
            Type type = node.GetType();
            bool ok;
            if (Purity.TryGetValue(type, out ok)) return ok;
            try { ok = WriteFree(type); }
            catch (Exception e) { Gate.Block(State, "N1.求值方法核验/" + Gate.Desc(e)); ok = false; }
            Purity[type] = ok;
            if (ok) pureTypes++; else impureTypes++;
            return ok;
        }

        // 单方法体的保守核验：不得出现字段写入、静态字段写入、间接写入、数组元素写入、
        // 参数槽写入、内存块写入，不得调用 Verse.Rand，不得出现长度无法判定的指令。
        // 任一条不满足即判为不可核验，该类型的节点永远走原版求值。
        // 未覆盖：被调方法内部的间接写入。故本模块合同等级为 A2，不是 A0。
        private static bool WriteFree(Type type)
        {
            MethodInfo method = type.GetMethod("GetPriority",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Pawn) }, null);
            if (method == null) return false;
            if (method.DeclaringType == typeof(ThinkNode)) return true;
            if (method.IsAbstract || method.ContainsGenericParameters) return false;
            MethodBody body = method.GetMethodBody();
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return false;
            int i = 0;
            while (i < il.Length)
            {
                int op = il[i++];
                if (op == 0xFE)
                {
                    if (i >= il.Length) return false;
                    int ext = il[i++];
                    if (ext == Cpblk || ext == Initblk || ext == Initobj || ext == Starg) return false;
                    int size2 = Two[ext];
                    if (size2 < 0) return false;
                    i += size2;
                    continue;
                }
                int size = One[op];
                if (size < 0) return false;
                if (op == Stfld || op == Stsfld || op == Stobj || op == Cpobj) return false;
                if (op >= 0x51 && op <= 0x57) return false;
                if (op >= 0x9C && op <= 0xA4) return false;
                if (op == Call || op == Callvirt || op == Newobj)
                {
                    if (i + 4 > il.Length) return false;
                    int token = il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24);
                    MethodBase target;
                    try { target = method.Module.ResolveMember(token) as MethodBase; }
                    catch (Exception e) { Probe.ReportException(Slot, "N1", e); return false; }
                    if (target != null && target.DeclaringType == typeof(Rand)) return false;
                }
                i += size;
            }
            return true;
        }

        public static void Clear()
        {
            Table.Clear();
            Purity.Clear();
            Marks.Clear();
            stamp++;
            pureTypes = 0; impureTypes = 0;
        }

        public static string Report()
        {
            return "N1 进入=" + invocations + "｜复用命中=" + reuseHits + "｜原路求值=" + freshCalls + "｜不可核验原路=" + rejectedCalls + "｜可核验类型=" + pureTypes + "｜不可核验类型=" + impureTypes + "｜嵌套清表=" + nestedClears + "｜复用表=" + Table.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N1 求职进入=" + invocations + "｜复用命中=" + reuseHits + "｜原路求值=" + freshCalls +
                "｜不可核验原路求值=" + rejectedCalls + "｜可核验类型=" + pureTypes + "｜不可核验类型=" + impureTypes +
                "｜嵌套清表=" + nestedClears + "｜复用表=" + Table.Count;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // ★ 修复：先 IL.Copy 快照（与 Core.cs 的 IL.Copy 同款），只改副本；任何失败都 Block 自己
            //   并返回未改写的新鲜副本（IL.Copy(snapshot)），绝不抛异常穿透贴补丁层、绝不就地改写入参。
            List<CodeInstruction> snapshot = null;
            try
            {
                snapshot = new List<CodeInstruction>(instructions);
                var body = IL.Copy(snapshot);
                MethodInfo original = AccessTools.Method(typeof(ThinkNode), "GetPriority", new[] { typeof(Pawn) });
                if (original == null) { Gate.Block(State, "N1.转译/原GetPriority签名缺失"); return IL.Copy(snapshot); }
                var found = new List<CodeInstruction>();
                foreach (CodeInstruction code in body) if (IL.Calls(code, original)) found.Add(code);
                if (!IL.One(State, found.Count)) return IL.Copy(snapshot);   // IL.One 已 Block 自己；计数不符返回未改写流，不抛异常
                MethodInfo replacement = AccessTools.Method(typeof(N1), nameof(Priority));
                if (replacement == null) { Gate.Block(State, "N1.转译/替换体Priority签名缺失"); return IL.Copy(snapshot); }
                IL.Redirect(found[0], replacement);
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "N1.转译/" + Gate.Desc(e));
                return snapshot != null ? IL.Copy(snapshot) : IL.Copy(instructions);
            }
        }
    }
}

// (a) 洗牌插入为什么不做（原版洗牌段原文）：
//




//
//   1. Rand.Range(0, k)（原版）在 k <= 0 时直接返回 0 且不取全局随机数，
//      在 k > 0 时取一次。插入第 i 个时 workingNodes.Count == i，故第 i 次上界为 i-1：

//   2. 上界是 i-2 而不是 i-1，该洗牌从不是均匀洗牌。得到的排列决定同优先级时谁排在前，
//      进而决定原版严格大于比较选中谁，因此排列必须逐位一致，不能换算法。
//   3. 要在「同样的取值次数与顺序」且「同样的最终排列」两条限制下把搬移降下来，
//      需要另建等价构造，本次施工内未给出可证明等价的构造。
//   结论：按保守优先，(a) 放弃，洗牌部分原指令一字不动。转译器只替换 GetPriority 那一条
//   调用（IL 实测该调用点唯一），Rand.Range 与 List.Insert 均不触碰。
