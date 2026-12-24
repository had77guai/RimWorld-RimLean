using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // 补丁目标：Verse.Pawn::Tick() —— 「取消选中隐身单位」那一段 && 链。
    
    [LeanModule("G110", "Pawn.Tick 隐身/选中判定短路重排", 2, HostGen.V17), HarmonyPatch]
    public static class G110
    {
        public static ModuleState State;
        public const string ContractId = "G110.D2.5.pawn-tick-hidden-selected-reorder.v1";
        public const string ContractDescription =
            "本模块消除的性能成本：Verse.Pawn.Tick 的取消选中分支写成 " +
            "if (Spawned && InvisibilityUtility.IsHiddenFromPlayer(this) && Find.Selector.IsSelected(this))，" +
            "而 && 链把贵的那个排在前面。1.7 IL 实读：InvisibilityUtility.IsHiddenFromPlayer（IL 99 字节）对非玩家阵营 pawn " +
            "先 ldfld health→hediffSet→hediffs，再逐个 List<Hediff>.get_Item 并对每个 hediff 调 " +
            "HediffUtility.TryGetComp<HediffComp_Invisibility>（每次还要再遍历该 hediff 自己的 comps 列表）；" +
            "RimWorld.Selector.IsSelected（IL 13 字节）却只是一次 List<object>.Contains。" +
            "本模块把这两个纯只读谓词在 IL 层对调，让便宜的 Contains 先短路。\n" +
            "改什么：只对调 Pawn.Tick 里这两段（各以一条 brfalse.s 结尾）。" +
            "Spawned 门、Deselect 调用、三条分支本身逐条原样保留；不新增也不删除任何 call，不改动任何分支的跳转目标。\n" +
            "行为等价：三条 brfalse.s 的跳转目标由原始 IL 字节实测全部相等" +
            "（IL=2C 20、IL=2C 18、IL=2C 0B），因此「未 Spawned」「不隐藏」「未选中」三条早退路径" +
            "改写前后落到同一处；对调只改变两个纯只读谓词的求值顺序，最终布尔值与 Deselect 的触发条件逐字相同。" +
            "被跳过的 IsHiddenFromPlayer 是纯读：其方法体 49 条指令内无 stfld/stsfld/stind/stelem，" +
            "只读 DebugSettings、Faction、health.hediffSet.hediffs 并调 TryGetComp/get_Props。\n" +
            "安全阀：这 10 条指令的形状必须唯一命中，且三条 brfalse.s 的跳转目标必须相等；" +
            "任一不成立即本模块自我 Block 并把原方法原样放行（fail-closed）。" +
            "模块未启用 / 非主线程时 Transpiler 直接返回未改写的指令序列。" +
            "本模块不含任何时间窗口，故无退避上限或超时可写；达形状门上限（唯一命中失败）后不再介入，成本复现。";

        private const string PawnTypeName = "Verse.Pawn";
        private const string ThingTypeName = "Verse.Thing";
        private const string InvisTypeName = "RimWorld.InvisibilityUtility";
        private const string SelectorTypeName = "RimWorld.Selector";
        private const string FindTypeName = "Verse.Find";

        private static MethodBase Target;
        private static MethodInfo GetSpawned, IsHiddenFromPlayer, GetSelector, IsSelected;
        private static object[] shapeOperands;
        private static readonly object AnyBranch = new object();

        /// <summary>锚点：取消选中分支首部 10 条指令的逐指令形状。</summary>
        private static readonly OpCode[] ShapeOps =
        {
            OpCodes.Ldarg_0, OpCodes.Call, OpCodes.Brfalse_S,                       // Spawned 门
            OpCodes.Ldarg_0, OpCodes.Call, OpCodes.Brfalse_S,                       // IsHiddenFromPlayer（贵）
            OpCodes.Call, OpCodes.Ldarg_0, OpCodes.Callvirt, OpCodes.Brfalse_S     // Selector.IsSelected（便宜）
        };

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ Core.Passive() 的 TypeInitializer 判据不受污染。
        private static long calls;
        private static long swapped;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯 Transpiler 安装期改写，无每调用点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static MethodBase[] Targets()
        {
            Type pawn = AccessTools.TypeByName(PawnTypeName);
            if (pawn == null) return new MethodBase[0];
            Target = AccessTools.Method(pawn, "Tick", Type.EmptyTypes);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        // ── 2026-10-18 修复记录：本模块原先没有任何目标方法声明 ──────────
        // 根因同 G10：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值，
        // Harmony 不把 Targets() 方法名当约定 ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G110要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G110宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            if (Target == null) Target = AccessTools.Method(AccessTools.TypeByName(PawnTypeName),
                "Tick", Type.EmptyTypes);
            if (Target == null) return "G110原Verse.Pawn.Tick()签名缺失";

            Type thing = AccessTools.TypeByName(ThingTypeName);
            Type invis = AccessTools.TypeByName(InvisTypeName);
            Type selector = AccessTools.TypeByName(SelectorTypeName);
            Type find = AccessTools.TypeByName(FindTypeName);
            if (thing == null || invis == null || selector == null || find == null)
                return "G110原宿主类型缺失（Thing/InvisibilityUtility/Selector/Find 之一）";

            GetSpawned = AccessTools.Method(thing, "get_Spawned", Type.EmptyTypes);
            IsHiddenFromPlayer = AccessTools.Method(invis, "IsHiddenFromPlayer", new[] { typeof(Pawn) });
            GetSelector = AccessTools.Method(find, "get_Selector", Type.EmptyTypes);
            IsSelected = AccessTools.Method(selector, "IsSelected", new[] { typeof(object) });
            if (GetSpawned == null) return "G110原Verse.Thing.get_Spawned缺失";
            if (IsHiddenFromPlayer == null) return "G110原InvisibilityUtility.IsHiddenFromPlayer(Pawn)缺失";
            if (GetSelector == null) return "G110原Verse.Find.get_Selector缺失";
            if (IsSelected == null) return "G110原Selector.IsSelected(object)缺失";

            shapeOperands = new object[]
            {
                null, GetSpawned, AnyBranch,
                null, IsHiddenFromPlayer, AnyBranch,
                GetSelector, null, IsSelected, AnyBranch
            };

            // ★ 加载期粗筛与转译期判定**必须用同一把尺子**（G10 已踩过：跨程序集成员用 token 相等去数 ⇒ 恒 0 ⇒ 永不安装）。
            //   这里按指令边界解码、成员操作数一律 Resolve 成真实对象再比，**不比较 token**。
            List<CodeInstruction> decoded;
            List<int> branchTargets;
            string why;
            if (!TryDecode(Target, out decoded, out branchTargets, out why))
                return "G110原Pawn.Tick IL 解码失败：" + why;

            int hits, firstAt;
            CountShape(decoded, out hits, out firstAt);
            if (hits != 1) return "G110原取消选中分支形状命中数=" + hits + "，要求1（逐指令形状唯一命中）";

            
            //   若它们跳向不同处，对调两个谓词就会改变「隐藏但不选中」这条早退路径的落点（语义改变）。
            int tSpawned = branchTargets[firstAt + 2];
            int tHidden = branchTargets[firstAt + 5];
            int tSelected = branchTargets[firstAt + 9];
            if (tHidden != tSpawned || tSelected != tSpawned)
                return "G110原三条brfalse.s跳转目标不等（" + tSpawned + "/" + tHidden + "/" + tSelected +
                       "），对调不保等价，拒绝改写";
            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            calls++;
            if (shapeOperands == null || (State != null && State.Blocked)) return body;   // 运行时降级门：原样放行
            int span = ShapeOps.Length;
            int hits = 0, at = -1;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (at < 0) at = i;
            }
            if (!IL.One(State, hits)) return body;    // 命中数≠1 ⇒ Block 自己 + 原样放行
            if (at < 0) return body;

            // 对调两段：[at+3..at+5] = 贵的 IsHiddenFromPlayer 块；[at+6..at+9] = 便宜的 IsSelected 块。
            
            List<CodeInstruction> expensive = new List<CodeInstruction>(body.GetRange(at + 3, 3));
            List<CodeInstruction> cheap = new List<CodeInstruction>(body.GetRange(at + 6, 4));
            body.RemoveRange(at + 3, 7);
            body.InsertRange(at + 3, cheap);
            body.InsertRange(at + 3 + cheap.Count, expensive);
            swapped++;
            State.Hits++;
            return body;
        }

        public static void Clear() { calls = 0; swapped = 0; }

        public static string Diagnostics()
        {
            return "G110 Pawn.Tick调用=" + calls + "｜已对调=" + swapped;
        }

        public static string Report()
        {
            return "G110 纯转译(无每调用点)｜转译调用=" + calls + "｜已对调=" + swapped;
        }

        // ── IL 走步器（沿用 G10 的约定，禁止滑窗盲扫字节）────────────────────────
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
            t[256 + 0x18] = 14;  // initblk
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

        /// <summary>按指令边界解码；成员类操作数 Resolve 成真实对象，**不比较 token**。</summary>
        
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result,
                                     out List<int> branchTargets, out string err)
        {
            result = null; branchTargets = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<CodeInstruction> list = new List<CodeInstruction>();
            List<int> targets = new List<int>();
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
                int brTarget = -1;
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
                    case OperandType.ShortInlineBrTarget:
                        brTarget = start + len + (sbyte)il[opnd];
                        break;
                    case OperandType.InlineBrTarget:
                        brTarget = start + len + BitConverter.ToInt32(il, opnd);
                        break;
                    // 其余操作数（常量、局部变量号）一律留 null：形状判定对非成员类只比 opcode。
                }
                list.Add(ci);
                targets.Add(brTarget);
                i = start + len;
            }
            result = list;
            branchTargets = targets;
            return true;
        }

        /// <summary>形状唯一性计数：与 Transpiler 用同一份 ShapeOps / shapeOperands / ShapeMatches。</summary>
        private static void CountShape(List<CodeInstruction> body, out int hits, out int firstAt)
        {
            hits = 0; firstAt = -1;
            int span = ShapeOps.Length;
            if (body == null) return;
            for (int i = 0; i + span <= body.Count; i++)
            {
                bool all = true;
                for (int j = 0; j < span; j++) if (!ShapeMatches(body, i, j)) { all = false; break; }
                if (!all) continue;
                hits++;
                if (firstAt < 0) firstAt = i;
            }
        }

        
        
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
            if (!isMember && !isBranch) return true;
            return Equals(c.operand, want);
        }
    }
}
