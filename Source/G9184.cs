

//
// ── 目标成本（ExactKey）──────────────────────────────────────────────────









//     0010..0033  countRange.HasValue / countRange.Value.max <= 0       // 数值早退
//     0034..0040  maxTotalMarketValue.HasValue 且 != float.MaxValue

//     005C..0074  techLevel.GetValueOrDefault / maxTotalMarketValue.get_Value / countRange 的 max 兜底


//   ⇒ 真成本是 ①②两处对同一 parms 的重复过滤枚举，外加 ① 处 Enumerable.Any 的迭代器分配。
//
// ── AllowedThingDefs 本体实读（为什么重复枚举贵）────────────────────────────





//   ⇒ 每调用一次 AllowedThingDefs 就重建一次闭包 + 委托 + Where 链；本方法调了两次，
//     而每次经该链的枚举都要重新逐元素跑一遍过滤委托。这就是重复枚举的真成本。
//
// ── 本模块做什么（只换被调者 / 插入栈中性桩，不动控制流）────────────────────
//   1) ① 处 call Enumerable::Any<ThingDef> 的操作数 → G9184.AnyAndCache：
//      把 AllowedThingDefs 的结果一次物化进 [ThreadStatic] 缓冲并返回 Count>0，
//      同时把该缓冲登记为本帧的候选表。

//      call G9184.TakeCached(IEnumerable<ThingDef>) → IEnumerable<ThingDef>：
//      本帧已有物化结果就直接交出缓冲，否则原样返回刚取到的序列。

//   3) 其余指令（数值早退、PossibleToWeighNoMoreThan、全部分支与标签）一条不动。
//
// ── 行为等价性（6 维）──────────────────────────────────────────────────────
//   ① 返回值：一次物化得到的序列与惰性过滤逐元素同序同内容（过滤为纯只读查询），
//      故 Any 的布尔值与 PossibleToWeighNoMoreThan 的遍历结果相同；
//   ② Rand 消费点：本方法当前版本零 Rand 调用（Validate 里对方法体做了零 RNG 调用点断言），
//      本模块不增删任何原指令 ⇒ Rand 消费序不可能改变；
//   ③ 只读过滤仍在主线程执行（不做任何跨线程投递）；
//   ④ 不返回池化引用给调用方：缓冲是 [ThreadStatic] 私有字段，方法退出（Postfix）即清空登记并 Clear；
//   ⑤ 零 Scribe 写入（本方法不含任何 Scribe 调用）；
//   ⑥ 源为 null 时与 Enumerable.Any 一样抛 ArgumentNullException("source")。
//   已知且有意的差别（性能非行为）：Any 由「短路到第一个元素」改为「一次完整枚举」，
//      这是复用到 ② 的前提；过滤为纯函数时结果不变。若枚举中途抛异常，本帧不登记，

//   嵌套调用（下游再次进入本方法）时缓冲判为占用，退回原生短路语义。
//
// ── 安全阀 / 降级门 ────────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一结构自校准不符 ⇒ Block；
//   转译器匹配数为 0 或任何异常 ⇒ 原样返回未改动的 pristine 快照（IL.Copy）。
//
// ── 健壮性加固（副本安全 + 异常兜底）──────────────────────────────────────────────
//   副本安全：Transpile 改用 IL.Copy 双拷贝——original 为 pristine 快照永不改写，
//     operand 改写只发生在独立的 list 副本上；命中数不符与 catch 一律交回
//     pristine，入参指令对象零就地修改。
//   异常兜底：深度清理补 [HarmonyFinalizer] 兜底——宿主抛异常时 Postfix
//     不执行，仅靠 Finalizer 配平 scratchDepth 并清空登记；正常路径
//     Finalizer 见 __exception 为 null 直接回传，不与 Postfix 重复扣减。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9184", "堆叠物集校验只过滤一次并复用候选表", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9184
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（756）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 755;

        public const string ContractId = "G9184.VC-RH-THINGSETMAKER_LINQ_ALLOC.stackcount-allowed-once.v1";

        public const string ContractDescription =
            "消除 ThingSetMaker_StackCount.CanGenerateSub(ThingSetMakerParams) 对同一 parms 的重复过滤枚举："
            + "该方法当前版本把 AllowedThingDefs(parms) 调了两次（首处喂 Enumerable.Any，maxTotalMarketValue 分支内再取一次"
            + "喂 PossibleToWeighNoMoreThan）。本模块用窄锚点转译器把首处 Any 换成一次物化进 [ThreadStatic] 缓冲的 "
            + "AnyAndCache，并在每处 AllowedThingDefs 之后紧跟插入栈中性的 TakeCached 桩交出该缓冲；"
            + "原指令一条不删、标签不动。严格等价依据：过滤为纯只读、物化序列与惰性序列逐元素同序、"
            + "本方法零 Rand 调用故 Rand 消费序不可能改变、零 Scribe 写入、源为 null 时同抛 "
            + "ArgumentNullException(source)；嵌套调用判占用后退回原生短路语义。"
            + "匹配数为 0 或任何异常即返回原指令列表；任一结构自校准不符即 Block。";

        private static MethodInfo targetMethod;
        private static MethodInfo anyAndCacheMethod;
        private static MethodInfo takeCachedMethod;
        private static bool resolved;

        // [ThreadStatic]：本帧物化的候选表；Postfix 退出即清空，不跨方法持有。
        [ThreadStatic] private static List<ThingDef> scratchDefs;
        [ThreadStatic] private static List<ThingDef> cachedDefs;
        [ThreadStatic] private static int scratchDepth;

        private static long pooledCalls;
        private static long cacheHits;
        private static long nestedFallbacks;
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
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_StackCount), "CanGenerateSub",
                    new[] { typeof(ThingSetMakerParams) });
                anyAndCacheMethod = typeof(G9184).GetMethod("AnyAndCache",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(IEnumerable<ThingDef>) }, null);
                takeCachedMethod = typeof(G9184).GetMethod("TakeCached",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(IEnumerable<ThingDef>) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                anyAndCacheMethod = null;
                takeCachedMethod = null;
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
                return "G9184 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9184 目标方法缺失：ThingSetMaker_StackCount.CanGenerateSub(ThingSetMakerParams)";
            if (targetMethod.IsStatic)
                return "G9184 极性异常：目标方法应为实例方法（实测 mdStatic=False）";
            if (targetMethod.DeclaringType != typeof(ThingSetMaker_StackCount))
                return "G9184 目标方法声明类型="
                    + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                    + "，要求 RimWorld.ThingSetMaker_StackCount";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9184 目标方法返回值异常：要求 Boolean";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ThingSetMakerParams))
                return "G9184 目标方法形参异常：要求恰好一个 RimWorld.ThingSetMakerParams";
            if (ps[0].Name != "parms")
                return "G9184 形参名异常：" + (ps[0].Name == null ? "null" : ps[0].Name) + "，Harmony 按名绑定要求 parms";

            if (anyAndCacheMethod == null || takeCachedMethod == null)
                return "G9184 替身缺失：AnyAndCache / TakeCached";
            if (!anyAndCacheMethod.IsStatic || !takeCachedMethod.IsStatic)
                return "G9184 替身极性异常：两个替身都必须是静态方法";
            if (anyAndCacheMethod.ReturnType != typeof(bool))
                return "G9184 替身返回值异常：AnyAndCache 要求 Boolean";
            if (takeCachedMethod.ReturnType != typeof(IEnumerable<ThingDef>))
                return "G9184 替身返回值异常：TakeCached 要求 IEnumerable<ThingDef>";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception) { body = null; }
            if (body == null) return "G9184 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9184 目标方法 IL 读取失败";

            IlStats st;
            string err;
            if (!ScanIl(targetMethod, il, out st, out err))
                return "G9184 IL 解码自校准失败：" + err;
            if (st.Allowed < 2)
                return "G9184 结构漂移：AllowedThingDefs 调用点=" + st.Allowed
                    + "，少于 2（重复枚举这一成本前提已变，须重裁）";
            if (st.Any < 1)
                return "G9184 结构漂移：方法体内已无 Enumerable.Any 调用点（补丁锚点缺失）";
            if (st.ToList != 0)
                return "G9184 结构漂移：方法体内出现 Enumerable.ToList（成本结构已变，须重裁）";
            if (st.Rand != 0 || st.RandomInRange != 0)
                return "G9184 结构漂移：方法体内出现 Rand 消费点（rand=" + st.Rand
                    + "，randomInRange=" + st.RandomInRange + "），物化会改变随机消费序，拒绝安装";
            if (!HasAdjacentPair(targetMethod, il, "AllowedThingDefs", "Any"))
                return "G9184 结构漂移：首处 AllowedThingDefs 不再紧跟 Enumerable.Any";

            MethodInfo tp = typeof(G9184).GetMethod("Transpile", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9184 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tp.ReturnType))
                return "G9184 Transpiler 返回值异常：要求 IEnumerable<CodeInstruction>";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9184 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";
            // 异常兜底的机械校验：Finalizer 必须存在且签名为 Exception(Exception)
            MethodInfo fin = typeof(G9184).GetMethod("Finalizer", BindingFlags.Static | BindingFlags.NonPublic);
            if (fin == null || fin.ReturnType != typeof(Exception)
                || fin.GetParameters().Length != 1
                || fin.GetParameters()[0].ParameterType != typeof(Exception))
                return "G9184 Finalizer 缺失或签名异常：要求 static Exception Finalizer(Exception)";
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
            public int Rand;
            public int ToList;
            public int PossibleWeigh;
        }

        
        // 匹配只用解析后的 MemberInfo 的名字 + 声明类型，绝不比裸 MetadataToken 数值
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
                        else if (dt != null && dt.FullName == "Verse.Rand") st.Rand++;
                        else if (name == "PossibleToWeighNoMoreThan") st.PossibleWeigh++;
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

        // ── 补丁实现：只换被调者 / 插入栈中性桩，不动控制流 ─────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            // 副本安全：IL.Copy 深拷贝双快照。original 永不改写（全部回退路径交回它），
            // operand 改写只落在独立的 list 副本上；入参对象零就地修改。
            List<CodeInstruction> original = IL.Copy(instructions);
            List<CodeInstruction> list = IL.Copy(instructions);
            try
            {
                Resolve();
                if (anyAndCacheMethod == null || takeCachedMethod == null) return original;

                int anyMatches = 0;
                int allowedMatches = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsEnumerableAny(list[i])) anyMatches++;
                    else if (IsAllowedThingDefs(list[i])) allowedMatches++;
                }
                if (anyMatches == 0 || allowedMatches == 0) return original;

                List<CodeInstruction> result = new List<CodeInstruction>(list.Count + allowedMatches);
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ins = list[i];
                    if (IsEnumerableAny(ins))
                    {
                        // 栈中性：Any<ThingDef>(IEnumerable<ThingDef>) → Boolean
                        //           AnyAndCache(IEnumerable<ThingDef>) → Boolean
                        ins.operand = anyAndCacheMethod;
                        result.Add(ins);
                        continue;
                    }
                    result.Add(ins);
                    if (IsAllowedThingDefs(ins))
                    {
                        // 紧跟一条 1 进 1 出的桩：原指令与其标签一律保留。
                        result.Add(new CodeInstruction(OpCodes.Call, takeCachedMethod));
                    }
                }
                rewrites += anyMatches + allowedMatches;
                return result;
            }
            catch (Exception)
            {
                transpilerFallbacks++;
                return original;
            }
        }

        private static bool IsEnumerableAny(CodeInstruction ins)
        {
            if (ins == null || ins.opcode != OpCodes.Call) return false;
            MethodInfo callee = ins.operand as MethodInfo;
            if (callee == null) return false;
            if (callee.Name != "Any") return false;
            if (callee.DeclaringType != typeof(System.Linq.Enumerable)) return false;
            if (!callee.IsGenericMethod) return false;
            Type[] args = callee.GetGenericArguments();
            return args.Length == 1 && args[0] == typeof(ThingDef);
        }

        // 匹配按名字 + 可赋值类型（AllowedThingDefs 可能声明在基类 ThingSetMaker 上，
        // 也可能被 StackCount 覆写；两种形态都必须认，不能按裸名字一概而论）。
        private static bool IsAllowedThingDefs(CodeInstruction ins)
        {
            if (ins == null || ins.opcode != OpCodes.Callvirt) return false;
            MethodInfo callee = ins.operand as MethodInfo;
            if (callee == null) return false;
            if (callee.Name != "AllowedThingDefs") return false;
            Type dt = callee.DeclaringType;
            return dt != null && dt.IsAssignableFrom(typeof(ThingSetMaker_StackCount));
        }

        // ── 物化并登记：一次完整枚举换取 ② 处零重复过滤 ──────────────────────
        private static bool AnyAndCache(IEnumerable<ThingDef> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException("source"); // 与 Enumerable.Any 同
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return AnyNative(source); }
            if (scratchDepth > 0)
            {
                // 嵌套调用：缓冲属于外层，本次退回原生短路语义。
                // 深度必须照样加一，好让本次的 Postfix 只减自己那一层、不清掉外层仍在用的缓冲。
                scratchDepth++;
                nestedFallbacks++;
                if (meter) ModuleProbe.Miss(Slot); return AnyNative(source);
            }
            List<ThingDef> buf = scratchDefs;
            if (buf == null)
            {
                buf = new List<ThingDef>();
                scratchDefs = buf;
            }
            scratchDepth = 1;
            buf.Clear();
            try
            {
                buf.AddRange(source);
            }
            catch (Exception)
            {
                scratchDepth = 0;
                cachedDefs = null;
                buf.Clear();
                throw;
            }
            cachedDefs = buf;
            pooledCalls++;
            if (meter) ModuleProbe.Hit(Slot); return buf.Count > 0;
        }

        // 原生短路语义（嵌套 / 模块未启用时用），与 Enumerable.Any 逐句对应。
        private static bool AnyNative(IEnumerable<ThingDef> source)
        {
            IEnumerator<ThingDef> e = source.GetEnumerator();
            try { return e.MoveNext(); }
            finally { if (e != null) e.Dispose(); }
        }

        // 栈中性桩：本帧若已物化，就交出物化表；否则原样返回刚取到的序列。
        private static IEnumerable<ThingDef> TakeCached(IEnumerable<ThingDef> fresh)
        {
            if (State == null || !State.Active) return fresh;
            List<ThingDef> cached = cachedDefs;
            if (cached == null) return fresh;
            cacheHits++;
            return cached;
        }

        // 入口先清登记：上一次调用若异常退出（Postfix 未执行）也不会把陈旧候选表交给 TakeCached。
        // 只清登记、不动深度——深度由各帧的 Postfix 配平，乱动会让嵌套帧清掉外层缓冲。
        [HarmonyPrefix]
        private static void Prefix()
        {
            cachedDefs = null;
        }

        // 方法退出即释放缓冲与登记（不跨方法持有引用）。Postfix 与 Finalizer 共用本助手。
        private static void ReleaseScratch()
        {
            if (scratchDepth <= 0) return;
            scratchDepth--;
            if (scratchDepth == 0)
            {
                cachedDefs = null;
                if (scratchDefs != null) scratchDefs.Clear();
            }
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            ReleaseScratch();
        }

        // 异常兜底：宿主抛异常时 Postfix 不执行，此处兜底配平深度并清空登记。
        // Finalizer 在成功与失败路径都执行恰一次，故仅 __exception 非空时扣减，
        // 避免与正常路径的 Postfix 重复扣减；原异常原样回传，绝不吞。
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null) ReleaseScratch();
            return __exception;
        }

        public static string Report()
        {
            return "G9184 rewrites=" + rewrites + " pooled=" + pooledCalls + " cacheHits=" + cacheHits
                   + " nested=" + nestedFallbacks + " transpilerFallbacks=" + transpilerFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
