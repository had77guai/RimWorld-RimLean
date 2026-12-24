using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // 挂载点：Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage(Verse.Pawn,Verse.AI.JobIssueParams)
    // 锚点：方法首部那段 29 条指令的随机插入洗牌（逐条形状比对，必须唯一命中）
    [LeanModule("G10", "思考树优先级洗牌降阶", 2, HostGen.V17), HarmonyPatch]
    public static class G10
    {
        public static ModuleState State;
        public const string ContractId = "G10.D2.2.thinknode-prioritysorter-shuffle.v1";
        public const string ContractDescription =
            "本模块消除的成本：Verse.AI.ThinkNode_PrioritySorter::TryIssueJobPackage 用 workingNodes.Insert(Rand.Range(0, workingNodes.Count - 1), subNodes[i]) 逐个随机插入来打乱子节点次序，List 中部插入为 O(n)，n 个子节点合计 O(n^2)；本模块把这一段换成「先摊平再交换」的一趟 O(n) 洗牌，合计 O(n)。\n" +
            "改什么：只替换 TryIssueJobPackage 开头的随机插入洗牌，其余指令逐字保留——两处 try/catch 的 Log.Error 原文、优先级择优循环、RemoveAt 回退路径一行不改。\n" +
            "等价性：本模块洗出的**分布**与 1.7 原版完全相同——元素 0 恒定落在末尾、元素 1 恒定落在 n-2、元素 2..n-1 在位置 0..n-3 上均匀置换；两侧的可达置换集都是 (n-2)! 个、逐点概率相同。⚠ 原版**不是** n! 上的均匀随机排列（子节点 0 与 1 被钉在尾部两槽）——旧版合同文本把它写成「均匀随机排列」是错的。\n" +
            "随机流：两侧消耗的 Rand.Int 次数完全相同（max(0, n-2) 次），每次取模的模数与顺序也相同（1,2,...,n-2），因此洗牌结束后全局随机流的位置不受影响。唯一差异是同一个随机数落到哪个下标：原版是「插入」、本模块是「交换」，所以 n≥5 时同一串随机数可能洗出不同的排列（分布相同；n≤4 时逐次结果也完全相同）。\n" +
            "安全网：首部 29 条指令的形状必须唯一命中，否则本模块自我 Block 并把原方法原样放行；模块未启用/非主线程时替换体走与原版逐字等价的回退循环。\n" +
            "本模块同时覆盖另一处点名的「随机洗牌插入 O(n²) 搬移」一半：两者点名的是**同一段 29 条指令的同一份成本**（List 中部插入的 O(n²) 元素搬移），本模块一次消除、两处分别登记；另一半「GetPriority 重算」由 G3491 承载。";

        public const string CoveredEntries =
            "【覆盖范围】本模块覆盖两处点名的**洗牌搬移半**，两处均记「已修复」。\n"
            + "  两条点名的是**同一段 29 条指令的同一份成本**（List 中部插入的 O(n²) 元素搬移）。\n"
            + "  ① 第一处即是这一段成本。\n"
            + "  ② 另一处的另一半「每淘汰一个候选即对全部剩余子节点重算 GetPriority」由 **G3491** 承载。\n"
            + "  ⚠ 双向绑定：洗牌搬移 = G10、GetPriority 重算 = G3491。\n";

        private const string SorterTypeName = "Verse.AI.ThinkNode_PrioritySorter";
        private const string NodeTypeName = "Verse.AI.ThinkNode";
        private const string HostFieldName = "workingNodes";
        private const string SubNodesFieldName = "subNodes";

        private static MethodBase Target;
        private static FieldInfo HostField, SubNodesField;
        private static MethodInfo ClearMethod, GetCountMethod, GetItemMethod, InsertMethod, RangeMethod;
        private static readonly MethodInfo ShuffleBody = AccessTools.Method(typeof(G10), nameof(ShuffleInPlace));

        // 首部随机插入洗牌的逐指令形状（29 条）。这是本模块唯一的改写锚点。
        private static readonly OpCode[] ShapeOps =
        {
            OpCodes.Ldsfld, OpCodes.Callvirt, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Callvirt,
            OpCodes.Stloc_0, OpCodes.Ldc_I4_0, OpCodes.Stloc_1, OpCodes.Br_S,
            OpCodes.Ldsfld, OpCodes.Ldc_I4_0, OpCodes.Ldsfld, OpCodes.Callvirt, OpCodes.Ldc_I4_1,
            OpCodes.Sub, OpCodes.Call, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldloc_1,
            OpCodes.Callvirt, OpCodes.Callvirt, OpCodes.Ldloc_1, OpCodes.Ldc_I4_1, OpCodes.Add,
            OpCodes.Stloc_1, OpCodes.Ldloc_1, OpCodes.Ldloc_0, OpCodes.Blt_S, OpCodes.Br
        };
        private static object[] shapeOperands;
        private static readonly object AnyBranch = new object();

        private static long calls, fastPath, vanillaPath, rebuilds;
        // ★ RimLean 特敏探针：Slot=manifest行号（69）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 68;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type sorter = AccessTools.TypeByName(SorterTypeName);
            if (sorter == null) return new MethodBase[0];
            Target = AccessTools.Method(sorter, "TryIssueJobPackage",
                new[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        // ── 修订（缺陷已由合成对照确认）：本模块原先没有任何目标方法声明 ──────────
        // 根因：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（不是 [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定**，推不出目标方法 ⇒ 挂载时抛
        // "Undefined target method for patch method"。合成对照已逐字复现该错因。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G10要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G10宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";
            if (Target == null) Target = AccessTools.Method(AccessTools.TypeByName(SorterTypeName),
                "TryIssueJobPackage", new[] { typeof(Pawn), typeof(Verse.AI.JobIssueParams) });
            if (Target == null) return "G10原TryIssueJobPackage签名缺失";

            Type sorter = AccessTools.TypeByName(SorterTypeName);
            if (sorter == null) return "G10原" + SorterTypeName + "类型缺失";
            HostField = AccessTools.Field(sorter, HostFieldName);
            if (HostField == null || !HostField.IsStatic) return "G10原" + HostFieldName + "静态字段缺失";
            Type node = AccessTools.TypeByName(NodeTypeName);
            if (node == null) return "G10原" + NodeTypeName + "类型缺失";
            SubNodesField = AccessTools.Field(node, SubNodesFieldName);
            if (SubNodesField == null) return "G10原" + SubNodesFieldName + "字段缺失";

            Type listOfNode = typeof(List<>).MakeGenericType(node);
            ClearMethod = AccessTools.Method(listOfNode, "Clear");
            GetCountMethod = AccessTools.Method(listOfNode, "get_Count");
            GetItemMethod = AccessTools.Method(listOfNode, "get_Item");
            InsertMethod = AccessTools.Method(listOfNode, "Insert");
            if (ClearMethod == null || GetCountMethod == null || GetItemMethod == null || InsertMethod == null)
                return "G10原List<ThinkNode> 洗牌依赖方法缺失";
            RangeMethod = AccessTools.Method(typeof(Rand), "Range", new[] { typeof(int), typeof(int) });
            if (RangeMethod == null) return "G10原Verse.Rand.Range(int,int)缺失";
            if (ShuffleBody == null) return "G10替换体缺失";

            shapeOperands = new object[]
            {
                HostField, ClearMethod, null, SubNodesField, GetCountMethod,
                null, null, null, AnyBranch,
                HostField, null, HostField, GetCountMethod, null,
                null, RangeMethod, null, SubNodesField, null,
                GetItemMethod, InsertMethod, null, null, null,
                null, null, null, AnyBranch, AnyBranch
            };

            // ★ 加载期粗筛与转译期判定**必须用同一把尺子**（35 代锚点返工）。
            // 旧实现在这里用 CountToken(il, InsertMethod.MetadataToken) 之类的**token 相等**去数：
            // List<ThinkNode>.Insert 定义在 System.Private.CoreLib，是那里的 MethodDef；
            // 而 TryIssueJobPackage 引用它时用的是 **MemberRef**，标记永远不相等 ⇒ 恒 0。
            // 同一个方法里的 Verse.Rand.Range 是同程序集成员（MethodDef）⇒ 恰好命中 1，
            // 于是总数恒为 1 ≠ 2，本模块在 1.7 上**永不安装**（Block 文案：命中数=1）。
            // ⇒ 现改为：按指令边界解码出指令序列，用与 Transpiler 相同的 ShapeOps /
            //   shapeOperands 跑同一套形状唯一性判定。
            List<CodeInstruction> decoded;
            string why;
            if (!TryDecode(Target, out decoded, out why)) return "G10原TryIssueJobPackage IL 解码失败：" + why;
            int hits, firstStart;
            CountShape(decoded, out hits, out firstStart);
            if (hits != 1) return "G10原洗牌段形状命中数=" + hits + "，要求1（逐指令形状唯一命中）";
            if (firstStart != 0) return "G10原洗牌段起点=" + firstStart + "，要求0（必须紧贴方法首部）";
            return null;
        }

        // ── IL 走步器 ────────────────────────────────────────────────────────
        // 逐条指令按 opcode 的操作数长度步进，**不滑窗盲扫字节**；未知 opcode / 越界一律
        // 返回失败（fail-closed），绝不停留在「看起来扫过了」。走步表沿用本工程既有约定
        // （Core.BuildIlStep）：由 System.Reflection.Emit.OpCodes 反射生成 + 钉死 4 条反射误报项。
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
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            // 本机反射对这 4 条误报 InlineNone，ECMA-335 规定它们各带真实操作数（同 Core.BuildIlStep）。
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk：3×int32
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

        // 解码成与 Harmony 转译器语义一致的指令序列：成员类操作数一律 Resolve 成真实
        // MethodBase/FieldInfo 对象再比，**不比较 token**（跨程序集引用恒为 MemberRef）。
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G10", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G10", e); }
            List<CodeInstruction> list = new List<CodeInstruction>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int b = il[i];
                OpCode oc;
                if (b == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)b, out one)) { err = "未知单字节操作码 0x" + b.ToString("X2") + " @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : b];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                CodeInstruction ci = new CodeInstruction(oc);
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    
                    
                    // 这样本解码器与 Harmony 各自的 operand 约定差异不会造成假失配。
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        // 形状唯一性计数：与 Transpiler 用的是同一份 ShapeOps / shapeOperands / ShapeMatches。
        private static void CountShape(List<CodeInstruction> body, out int hits, out int firstStart)
        {
            hits = 0; firstStart = -1;
            int span = ShapeOps.Length;
            if (body == null) return;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (firstStart < 0) firstStart = i;
            }
        }

        // 逐指令形状比对。**不依赖 Harmony 的 operand 约定**：
        
        //   跳转类只要求 opcode 正确（AnyBranch）；
        
        // ⚠ 这样 Validate（自解码）与 Transpiler（Harmony 解码）即使对常量 operand 的
        //   约定不同也不会分叉，两处判的是同一把尺子。
        private static bool ShapeMatches(List<CodeInstruction> body, int at, int shapeIndex)
        {
            CodeInstruction c = body[at + shapeIndex];
            if (c.opcode != ShapeOps[shapeIndex]) return false;
            object want = shapeOperands[shapeIndex];
            if (ReferenceEquals(want, AnyBranch)) return true;
            OperandType t = ShapeOps[shapeIndex].OperandType;
            bool isMember = t == OperandType.InlineMethod || t == OperandType.InlineField ||
                            t == OperandType.InlineType;
            bool isBranch = t == OperandType.InlineBrTarget || t == OperandType.ShortInlineBrTarget ||
                            t == OperandType.InlineSwitch;
            if (!isMember && !isBranch) return true;          // 常量/变量号类：只看 opcode
            return Equals(c.operand, want);
        }

        
        // 它取代的 29 条指令在 1.7 上逐条核对为：Clear → 取 subNodes.Count → for 循环逐个随机 Insert。
        // ⚠ 原版语义（1.7 逐条核对，勿再凭印象改写）：
        //   插入位 = Rand.Range(0, workingNodes.Count - 1)；而 1.7 的 Verse.Rand.Range(min,max)
        //   值域是 [min, max-1]（上界开），且 max<=min 时直接返回 min、**不抽随机数**。
        //   ⇒ 原版可达集 = 「元素 0 恒在末尾、元素 1 恒在 n-2、元素 2..n-1 在 0..n-3 上均匀置换」的
        //     (n-2)! 族；原版**不是** n! 上的均匀随机排列（旧注释「均匀随机排列」是错的）。
        // ⚠ 旧实现（错，已修）：j = Rand.Range(i, n-1) 的「后缀内前移型交换」——元素 0 恒在首位、
        //   元素 n-1 恒在末尾，与原版的端点行为完全颠倒，可达集与原版恒不相交。
        // 本实现（与原版同分布、O(n)）：
        //   把 src[2..n-1] 摊进前 n-2 槽，再用 inside-out Fisher-Yates 洗这一段
        //   （第 k 个元素落到 [0,k] 上的均匀位置），最后把 src[1]、src[0] 钉回尾部两槽。
        //   ⇒ 可达集与逐点概率与原版完全相同；
        //   ⇒ Rand.Int 抽取次数 = max(0, n-2)，与原版逐轮相同（模数同为 1,2,...,n-2，顺序也相同）
        //     ⇒ 洗牌结束后全局随机流位置不受影响；
        //   ⇒ O(n)：n 次 Add + (n-2) 次交换，取代原版 n 次 List.Insert 的 O(n²) 搬移。
        public static void ShuffleInPlace(object sorter)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); vanillaPath++; VanillaShuffle(sorter); return; }
            IList src = SubNodesField == null ? null : SubNodesField.GetValue(sorter) as IList;
            IList dst = HostField == null ? null : HostField.GetValue(null) as IList;
            if (src == null || dst == null) { if (meter) ModuleProbe.Miss(Slot); vanillaPath++; VanillaShuffle(sorter); return; }
            int n = src.Count;
            dst.Clear();
            int m = n - 2;                                     // 前段槽数 = 要均匀置换的元素个数（元素 2..n-1）
            if (m > 0)
            {
                for (int i = 2; i < n; i++) dst.Add(src[i]);    // 前 n-2 槽：元素 2..n-1
                for (int k = 0; k < m; k++)
                {
                    int j = Rand.Range(0, k + 1);              // ∈ [0,k]；抽 1 次 Rand.Int（模数 k+1）
                    object swap = dst[k]; dst[k] = dst[j]; dst[j] = swap;
                }
                dst.Add(src[1]);                              // 元素 1 钉在 n-2
                dst.Add(src[0]);                              // 元素 0 钉在末尾 n-1
            }
            else
            {
                if (n >= 2) dst.Add(src[1]);                  // n==2：原版结果 [1,0]
                if (n >= 1) dst.Add(src[0]);                  
            }
            if (n > 2) { fastPath++; rebuilds += n; }
            if (meter) ModuleProbe.Hit(Slot);
            State.Hits++;
        }

        // 与 1.7 原指令序列逐字等价的回退：Clear 后逐个 Insert(Rand.Range(0, Count-1), src[i])。
        private static void VanillaShuffle(object sorter)
        {
            IList src = SubNodesField == null ? null : SubNodesField.GetValue(sorter) as IList;
            IList dst = HostField == null ? null : HostField.GetValue(null) as IList;
            if (src == null || dst == null) return;
            int n = src.Count;
            dst.Clear();
            for (int i = 0; i < n; i++) dst.Insert(Rand.Range(0, dst.Count - 1), src[i]);
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            int span = ShapeOps.Length;
            int hits = 0, start = -1;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (start < 0) start = i;
            }
            if (!IL.One(State, hits)) return body;              // 命中数≠1：Block 自己 + 原样放行
            if (shapeOperands == null) return body;
            if (start != 0) return body;                        // 防御：入口段必须紧贴方法首部
            body.RemoveRange(0, span);
            body.Insert(0, new CodeInstruction(OpCodes.Ldarg_0));
            body.Insert(1, new CodeInstruction(OpCodes.Call, ShuffleBody));
            return body;
        }

        public static void Clear()
        {
            calls = 0; fastPath = 0; vanillaPath = 0; rebuilds = 0;
        }

        public static string Report()
        {
            return "G10 洗牌调用=" + calls + "｜O(n) 路径=" + fastPath + "｜等价的原版回退=" + vanillaPath + "｜参与洗牌的子节点累计=" + rebuilds + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G10 洗牌调用=" + calls + "｜O(n) 路径=" + fastPath + "｜等价的原版回退=" + vanillaPath +
                "｜参与洗牌的子节点累计=" + rebuilds;
        }
    }
}