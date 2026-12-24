
// 合同：G9183.VC-RH-THINGSETMAKER_LINQ_ALLOC.nutrition-possible-defs-once.v1
//
// ── 目标成本（ExactKey）──────────────────────────────────────────────────










//     countRange / nutritionRange 的 Nullable 兜底
//     totalNutrition = nutritionRange.RandomInRange            // ★ 唯一 Rand 消费点
//     displayClass.numMeats    = enumerable.Count(t => t.IsMeat)     // 第 2 次经过滤链
//     displayClass.numLeathers = enumerable.Count(t => t.IsLeather)  // 第 3 次
//     displayClass.numEggs     = enumerable.Count(t => t.IsEgg)      // 第 4 次
//     GenerateDefsWithPossibleTotalValue(countRange, totalNutrition, enumerable,
//                 techLevel, qualityGenerator, 3×Func(pair), WeightSelector, 100, maxValue, true, 0f)
//   三个 Count 的结果经 <>c__DisplayClass6_0 的字段喂给 WeightSelector：
//     WeightSelector(t) = ThingSetMakerUtility.AdjustedBigCategoriesSelectionWeight(t, numMeats, numLeathers, numEggs)
//
// ── 为什么重复枚举贵（AllowedThingDefs 本体实读）──────────────────────────





//   ⇒ 本方法对同一 parms 的同一序列枚举了 4 次（Any + 3×Count），每次都要重跑整条 Where 链、
//     重新分配迭代器并逐元素调过滤委托。这才是 linq=4 的实际代价主体。
//
// ── 本模块做什么（只插入一条栈中性桩，不动控制流、不删任何原指令）──────────

//     call G9183.Materialize(IEnumerable<ThingDef>) → IEnumerable<ThingDef>
//   它把该序列一次性物化成 List<ThingDef> 并原样交出；若拿到的已经是物化表（ICollection）
//   则原样返回、零拷贝。于是后续 Any 与 3 次 Count 都在同一张 List 上遍历：
//     过滤链由 4 遍降为 1 遍，Where 迭代器与闭包由 4 套降为 1 套。
//
// ── 已评估但未实现（如实登记，不假装做了）────────────────────────────────

//   物化之后每次 Count 只剩「对 List 逐元素调一次谓词委托」，三遍合计 3N 次委托调用；
//   合并成一遍仍是 3N 次谓词调用（每元素仍要分别判 IsMeat/IsLeather/IsEgg），
//   只省下 2 遍循环体内务。而合并必须在前两处 Count 时就知道另外两个谓词
//   （它们只在各自调用点入栈），只能靠反射去 <>c 取编译器生成的 b__6_N 或由转译器注入额外实参，
//   两者都把「numMeats/numLeathers/numEggs 直接决定 WeightSelector 权重」这一红线押在
//   编译器生成物命名/形参序位上。收益（约 2N 条 nop 级内务）与风险（权重语义静默错位）不成比例，
//   故本期只作物化，Count 合并不做；若日后要收，须先有能把权重语义钉死的对照验证手段。
//
// ── 行为等价性（6 维）──────────────────────────────────────────────────────
//   ① 返回值：物化序列与惰性过滤逐元素同序同内容（过滤为纯只读查询），
//      故 Any 的布尔值、3 个 Count 的计数、GenerateDefsWithPossibleTotalValue 的遍历结果全部相同，
//      numMeats/numLeathers/numEggs 数值不变 ⇒ WeightSelector 权重语义不变；
//   ② Rand 消费点：本模块不增删任何原指令，RandomInRange 的调用点与次数一字不动
//      （Validate 里对方法体断言 RandomInRange 调用点 >= 1 且本模块零 RNG 调用）；
//   ③ 只读过滤仍在主线程执行（不做跨线程投递）；
//   ④ 不返回池化引用：每次物化都是新 List（源已是 ICollection 时直接原样返回，不复制、不缓存），
//      不存在跨调用共享的可变缓冲；
//   ⑤ 零 Scribe 写入（本方法不含 Scribe 调用）；
//   ⑥ 源为 null 时 Materialize 原样返回 null，下游 Enumerable.Any/Count 与原来一样抛
//      ArgumentNullException("source")。
//   已知且有意的差别（性能非行为）：Any 由「短路到第一个元素」改为「先完整物化」；
//      但同一方法随后必然还要把该序列完整枚举 3 遍，故总工作量严格减少，不增加。
//      若枚举中途抛异常，原异常原样抛出（不 try/catch 吞掉），只是抛出点提前到物化处。
//
// ── 安全阀 / 降级门 ────────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一结构自校准不符 ⇒ Block；
//   转译器匹配数为 0 或任何异常 ⇒ 原样返回原指令列表。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9183", "营养候选物集只过滤一次后复用", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9183
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（755）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 754;

        public const string ContractId = "G9183.VC-RH-THINGSETMAKER_LINQ_ALLOC.nutrition-possible-defs-once.v1";

        public const string ContractDescription =
            "⚠ 部分承载：消除 ThingSetMaker_Nutrition.GeneratePossibleDefs(ThingSetMakerParams, ref float) 对同一 "
            + "AllowedThingDefs 结果的重复惰性过滤枚举。该方法把同一序列枚举 4 次（Any + 3 次 "
            + "Count(IsMeat/IsLeather/IsEgg)），而 AllowedThingDefs → ThingSetMakerUtility.GetAllowedThingDefs "
            + "每次调用都重建闭包与最多 3 层 Enumerable.Where 链。本模块在唯一一处 AllowedThingDefs 之后紧跟插入"
            + "栈中性的 Materialize 桩，把该序列一次性物化成 List 并交出（源已是 ICollection 时零拷贝原样返回），"
            + "使过滤链只跑一遍。原指令一条不删、标签不动。严格等价依据：过滤为纯只读、物化序列与惰性序列"
            + "逐元素同序、RandomInRange 调用点与次数不变、三个计数数值不变故 WeightSelector 权重语义不变、"
            + "零 Scribe 写入、源为 null 时下游仍抛同一 ArgumentNullException(source)。"
            + "★未覆盖：3 次 Count 本身仍各遍历一次已物化表（「合并为单次遍历」经权衡未实现，"
            + "理由见文件头「已评估但未实现」段）。匹配数为 0 或任何异常即返回原指令列表。";

        private static MethodInfo targetMethod;
        private static MethodInfo materializeMethod;
        private static bool resolved;

        private static long materializedCalls;
        private static long passthroughCalls;
        private static long elementsMaterialized;
        private static long rewrites;
        private static long transpilerFallbacks;

        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_Nutrition), "GeneratePossibleDefs",
                    new[] { typeof(ThingSetMakerParams), typeof(float).MakeByRefType() });
                materializeMethod = typeof(G9183).GetMethod("Materialize",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(IEnumerable<ThingDef>) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                materializeMethod = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9183 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9183 目标方法缺失：ThingSetMaker_Nutrition.GeneratePossibleDefs(ThingSetMakerParams, ref float)";
            if (targetMethod.IsStatic)
                return "G9183 极性异常：目标方法应为实例方法（实际 mdStatic=False）";
            if (targetMethod.DeclaringType != typeof(ThingSetMaker_Nutrition))
                return "G9183 目标方法声明类型="
                    + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                    + "，要求 RimWorld.ThingSetMaker_Nutrition";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(List<ThingStuffPairWithQuality>))
                return "G9183 目标方法返回值异常：要求 List<ThingStuffPairWithQuality>";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2
                || ps[0].ParameterType != typeof(ThingSetMakerParams)
                || !ps[1].ParameterType.IsByRef
                || ps[1].ParameterType.GetElementType() != typeof(float))
                return "G9183 目标方法形参异常：要求 (RimWorld.ThingSetMakerParams, ref float)";

            if (materializeMethod == null)
                return "G9183 替身缺失：Materialize";
            if (!materializeMethod.IsStatic)
                return "G9183 替身极性异常：Materialize 必须是静态方法";
            if (materializeMethod.ReturnType != typeof(IEnumerable<ThingDef>))
                return "G9183 替身返回值异常：Materialize 要求 IEnumerable<ThingDef>";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception) { body = null; }
            if (body == null) return "G9183 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9183 目标方法 IL 读取失败";

            IlStats st;
            string err;
            if (!ScanIl(targetMethod, il, out st, out err))
                return "G9183 IL 解码自校准失败：" + err;
            if (st.Allowed < 1)
                return "G9183 结构漂移：方法体内已无 AllowedThingDefs 调用点（补丁锚点缺失）";
            if (st.Any < 1)
                return "G9183 结构漂移：方法体内已无 Enumerable.Any 调用点（重复枚举前提已变）";
            if (st.Count < 1)
                return "G9183 结构漂移：方法体内已无 Enumerable.Count 调用点（重复枚举前提已变）";
            if (st.RandomInRange < 1)
                return "G9183 结构漂移：方法体内已无 FloatRange.get_RandomInRange（Rand 消费点消失，须重裁）";
            if (st.TotalValueGen < 1)
                return "G9183 结构漂移：方法体内已无 GenerateDefsWithPossibleTotalValue 调用点（成本结构已变）";
            if (st.ToList != 0)
                return "G9183 结构漂移：方法体内出现 Enumerable.ToList（成本结构已变，须重裁）";
            if (!HasAdjacentPair(targetMethod, il, "AllowedThingDefs", "Any"))
                return "G9183 结构漂移：AllowedThingDefs 不再紧跟 Enumerable.Any";

            MethodInfo tp = typeof(G9183).GetMethod("Transpile", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9183 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tp.ReturnType))
                return "G9183 Transpiler 返回值异常：要求 IEnumerable<CodeInstruction>";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9183 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";
            return null;
        }

        private static void EnsureOpcodeTable()
        {
            if (oneByteOps != null && twoByteOps != null) return;
            OpCode[] one = new OpCode[256];
            OpCode[] two = new OpCode[256];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                int v = op.Value;
                if (op.Size == 1) one[v & 0xFF] = op;
                else if (op.Size == 2 && ((v >> 8) & 0xFF) == 0xFE) two[v & 0xFF] = op;
            }
            oneByteOps = one;
            twoByteOps = two;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos, out bool ok)
        {
            ok = true;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineI:
                case OperandType.ShortInlineR:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineString:
                case OperandType.InlineSig: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) { ok = false; return 0; }
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) { ok = false; return 0; }
                    return 4 + n * 4;
                default: ok = false; return 0;
            }
        }

        private struct IlStats
        {
            public int Instructions;
            public int Decoded;
            public int Allowed;
            public int Any;
            public int Count;
            public int RandomInRange;
            public int TotalValueGen;
            public int ToList;
        }

        
        // 识别被调者只用解析后的 MemberInfo 的名字 + 声明类型，绝不比裸 MetadataToken 数值
        //（MemberRef / 跨程序集成员的 token 与 MethodDef token 不在同一编号空间）。
        private static bool ScanIl(MethodBase target, byte[] il, out IlStats st, out string err)
        {
            st = new IlStats();
            err = null;
            EnsureOpcodeTable();
            System.Reflection.Module mod = target.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) { err = "截断的 0xFE 前缀 @" + start.ToString("x4"); return false; }
                    op = twoByteOps[il[pos++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) { err = "未知操作码 0x" + b.ToString("x2") + " @" + start.ToString("x4"); return false; }
                bool ok;
                int n = OperandSize(op, il, pos, out ok);
                if (!ok || pos + n > il.Length) { err = "操作数越界 @" + start.ToString("x4"); return false; }
                st.Instructions++;
                if ((op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj) && n == 4)
                {
                    MethodBase callee = null;
                    try { callee = mod.ResolveMethod(BitConverter.ToInt32(il, pos)); }
                    catch (Exception) { callee = null; }
                    if (callee != null)
                    {
                        st.Decoded++;
                        string name = callee.Name;
                        Type dt = callee.DeclaringType;
                        if (name == "AllowedThingDefs") st.Allowed++;
                        else if (name == "Any" && dt == typeof(System.Linq.Enumerable)) st.Any++;
                        else if (name == "Count" && dt == typeof(System.Linq.Enumerable)) st.Count++;
                        else if (name == "ToList" && dt == typeof(System.Linq.Enumerable)) st.ToList++;
                        else if (name == "get_RandomInRange") st.RandomInRange++;
                        else if (name == "GenerateDefsWithPossibleTotalValue") st.TotalValueGen++;
                    }
                }
                pos += n;
            }
            if (pos != il.Length) { err = "解码未对齐 pos=" + pos + " len=" + il.Length; return false; }
            return true;
        }

        // 关系式锚点：两条被调者在指令流里必须相邻（先 firstName 后 secondName）。
        private static bool HasAdjacentPair(MethodBase target, byte[] il, string firstName, string secondName)
        {
            EnsureOpcodeTable();
            System.Reflection.Module mod = target.Module;
            string prev = null;
            int pos = 0;
            while (pos < il.Length)
            {
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE) { if (pos >= il.Length) return false; op = twoByteOps[il[pos++]]; }
                else op = oneByteOps[b];
                if (op.Size == 0) return false;
                bool ok;
                int n = OperandSize(op, il, pos, out ok);
                if (!ok || pos + n > il.Length) return false;
                string cur = null;
                if ((op == OpCodes.Call || op == OpCodes.Callvirt) && n == 4)
                {
                    try
                    {
                        MethodBase callee = mod.ResolveMethod(BitConverter.ToInt32(il, pos));
                        cur = callee == null ? null : callee.Name;
                    }
                    catch (Exception) { cur = null; }
                }
                if (prev == firstName && cur == secondName) return true;
                if (cur != null) prev = cur;
                pos += n;
            }
            return false;
        }

        // ── 补丁实现：只插入栈中性桩，不动控制流 ─────────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            List<CodeInstruction> original = new List<CodeInstruction>(list);
            try
            {
                Resolve();
                if (materializeMethod == null) return original;

                int allowedMatches = 0;
                for (int i = 0; i < list.Count; i++)
                    if (IsAllowedThingDefs(list[i])) allowedMatches++;
                if (allowedMatches == 0) return original;

                List<CodeInstruction> result = new List<CodeInstruction>(list.Count + allowedMatches);
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ins = list[i];
                    result.Add(ins);
                    if (IsAllowedThingDefs(ins))
                    {
                        // 紧跟一条 1 进 1 出的桩：原指令与其标签一律保留。
                        result.Add(new CodeInstruction(OpCodes.Call, materializeMethod));
                    }
                }
                rewrites += allowedMatches;
                return result;
            }
            catch (Exception)
            {
                transpilerFallbacks++;
                return original;
            }
        }

        // 识别被调者按名字 + 可赋值类型（AllowedThingDefs 可能声明在基类 ThingSetMaker 上，
        // 也可能被 Nutrition 覆写；两种形态都必须认，不能按裸名字一概而论）。
        private static bool IsAllowedThingDefs(CodeInstruction ins)
        {
            if (ins == null || ins.opcode != OpCodes.Callvirt) return false;
            MethodInfo callee = ins.operand as MethodInfo;
            if (callee == null) return false;
            if (callee.Name != "AllowedThingDefs") return false;
            Type dt = callee.DeclaringType;
            return dt != null && dt.IsAssignableFrom(typeof(ThingSetMaker_Nutrition));
        }

        // ── 物化：一次完整枚举换取后续 Any + 3 次 Count 不再重跑过滤链 ──────────
        private static IEnumerable<ThingDef> Materialize(IEnumerable<ThingDef> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) return null;                       // 下游 Any/Count 照旧抛 ArgumentNullException
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return source; }      // 未启用：原样放行
            if (source is ICollection<ThingDef>) { passthroughCalls++; if (meter) ModuleProbe.Miss(Slot); return source; } // 已是物化表：零拷贝
            List<ThingDef> list = new List<ThingDef>(source);       // 中途异常原样抛出，不吞
            materializedCalls++;
            if (meter) ModuleProbe.Hit(Slot); elementsMaterialized += list.Count;
            return list;
        }

        public static string Report()
        {
            return "G9183 rewrites=" + rewrites + " materialized=" + materializedCalls
                   + " elements=" + elementsMaterialized + " passthrough=" + passthroughCalls
                   + " transpilerFallbacks=" + transpilerFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
