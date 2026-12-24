
// 合同：G9182.VC-RH-THINGSETMAKER_LINQ_ALLOC.nutrition-allowed-once.v1
//
// ── 目标成本（ExactKey）──────────────────────────────────────────────────




//   当前成本结构（逐指令实读）：

//     call Enumerable::Any<ThingDef>(IEnumerable<ThingDef>)        // ① 惰性过滤 + 迭代器分配
//     …三段数值早退（countRange.max<=0 / totalNutritionRange.max<=0f / maxTotalMass）…

//     …; call PossibleToWeighNoMoreThan(candidates, stuffTechLevel, maxMass, count)

//     call GeneratePossibleDefs(parms, ref float, int); call GenCollection::Any(List<ThingDef>)
//   ⇒ 真成本是 ①②两处对同一 parms 的重复过滤枚举（②在 maxTotalMass 分支内必达），
//     外加 ① 处 Enumerable.Any 的迭代器分配。
//


//   本实现为「窄锚点 Transpiler + 无参 Postfix 释放缓冲」，依据是方法元数据事实：
//     ① 目标方法内的 AllowedThingDefs 当前为 **protected**（mdFamily=True），
//        GeneratePossibleDefs 与 nextSeed 为 **private** ⇒ 整段 Prefix 既不能在方法体内合法调用它们，
//        只能靠反射/委托绕行，其开销超过要省下的枚举。
//     ② 75 条指令、8 个分支、含 out 参数，整段复现的静默偏差风险高于「只替换被调者」。

//
// ── 本模块做什么（只换被调者/插入栈中性桩，不动控制流）────────────────────
//   1) ① 处 call Enumerable::Any<ThingDef> 的操作数 → G9182.AnyAndCache：
//      把 AllowedThingDefs 的结果一次物化进 [ThreadStatic] 缓冲并返回 Count>0，
//      同时把该缓冲登记为本帧的候选表。

//   2) 每处 AllowedThingDefs 之后紧跟 call G9182.TakeCached(IEnumerable<ThingDef>) → IEnumerable<ThingDef>：
//      本帧已有物化结果就直接交出缓冲，否则原样返回刚取到的序列。

//   3) 其余指令（数值早退、PossibleToWeighNoMoreThan、GeneratePossibleDefs、Any 短路、
//      全部分支与标签）一条不动。
//
// ── 行为等价性（6 维）──────────────────────────────────────────────────────
//   ① 返回值：一次物化得到的序列与惰性过滤逐元素同序同内容（AllowedThingDefs 为纯只读过滤，

//      ② Rand 消费点：GeneratePossibleDefs 的调用点与 .Any() 短路顺序不变（未增删任何原指令）；
//      ③ 只读过滤仍在主线程执行；④ 不返回池化引用给调用方（缓冲是方法内局部，Postfix 退出即清空）；
//      ⑤ 零 Scribe 写入；⑥ 源为 null 时与 Enumerable.Any 一样抛 ArgumentNullException("source")。
//   已知且有意的差别（性能非行为）：Any 由「短路到第一个元素」改为「一次完整枚举」，
//      这是复用到 ② 的前提；来源为纯函数时结果不变，若枚举中途抛异常则本帧不登记、

//   嵌套调用（下游再次进入本方法）时缓冲判为占用，退回原生短路语义。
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
    [LeanModule("G9182", "营养物集校验只过滤一次并复用候选表", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9182
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（754）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 753;

        public const string ContractId = "G9182.VC-RH-THINGSETMAKER_LINQ_ALLOC.nutrition-allowed-once.v1";

        public const string ContractDescription =
            "消除 ThingSetMaker_Nutrition.CanGenerateSub(ThingSetMakerParams) 对同一 parms 的重复过滤枚举："
            + "该方法把 AllowedThingDefs(parms) 调了两次（首处喂 Enumerable.Any，maxTotalMass 分支内再取一次"
            + "喂 PossibleToWeighNoMoreThan）。本模块用窄锚点转译器把首处 Any 换成一次物化进 [ThreadStatic] 缓冲的 "
            + "AnyAndCache，并在每处 AllowedThingDefs 之后紧跟插入栈中性的 TakeCached 桩交出该缓冲；"
            + "原指令一条不删、标签不动。严格等价依据：过滤为纯只读、物化序列与惰性序列逐元素同序、"
            + "GeneratePossibleDefs 调用点与 Any 短路序不变、零 Scribe 写入、源为 null 时同抛 "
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
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_Nutrition), "CanGenerateSub",
                    new[] { typeof(ThingSetMakerParams) });
                anyAndCacheMethod = typeof(G9182).GetMethod("AnyAndCache",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(IEnumerable<ThingDef>) }, null);
                takeCachedMethod = typeof(G9182).GetMethod("TakeCached",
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
                return "G9182 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9182 目标方法缺失：ThingSetMaker_Nutrition.CanGenerateSub(ThingSetMakerParams)";
            if (targetMethod.IsStatic)
                return "G9182 极性异常：目标方法应为实例方法（实际 mdStatic=False）";
            if (targetMethod.DeclaringType != typeof(ThingSetMaker_Nutrition))
                return "G9182 目标方法声明类型="
                    + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                    + "，要求 RimWorld.ThingSetMaker_Nutrition";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9182 目标方法返回值异常：要求 Boolean";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ThingSetMakerParams))
                return "G9182 目标方法形参异常：要求恰好一个 RimWorld.ThingSetMakerParams";
            if (ps[0].Name != "parms")
                return "G9182 形参名异常：" + (ps[0].Name == null ? "null" : ps[0].Name) + "，Harmony 按名绑定要求 parms";

            if (anyAndCacheMethod == null || takeCachedMethod == null)
                return "G9182 替身缺失：AnyAndCache / TakeCached";
            if (!anyAndCacheMethod.IsStatic || !takeCachedMethod.IsStatic)
                return "G9182 替身极性异常：两个替身都必须是静态方法";
            if (anyAndCacheMethod.ReturnType != typeof(bool))
                return "G9182 替身返回值异常：AnyAndCache 要求 Boolean";
            if (takeCachedMethod.ReturnType != typeof(IEnumerable<ThingDef>))
                return "G9182 替身返回值异常：TakeCached 要求 IEnumerable<ThingDef>";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception) { body = null; }
            if (body == null) return "G9182 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9182 目标方法 IL 读取失败";

            int toListSites, allowedSites, anySites;
            string err = Scan(il, out toListSites, out allowedSites, out anySites);
            if (err != null) return "G9182 IL 解码自校准失败：" + err;
            if (allowedSites < 1)
                return "G9182 结构漂移：方法体内已无 AllowedThingDefs 调用点";
            if (anySites < 1)
                return "G9182 结构漂移：方法体内已无 Enumerable.Any 调用点（补丁锚点）";
            if (toListSites != 0)
                return "G9182 结构漂移：方法体内出现 Enumerable.ToList（成本结构已变，须重裁）";
            if (!HasAdjacentPair(il, "AllowedThingDefs", "Any"))
                return "G9182 结构漂移：首处 AllowedThingDefs 不再紧跟 Enumerable.Any";

            MethodInfo tp = typeof(G9182).GetMethod("Transpile", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9182 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tp.ReturnType))
                return "G9182 Transpiler 返回值异常：要求 IEnumerable<CodeInstruction>";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9182 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";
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

        
        // 识别被调者只用解析后的 MemberInfo 的名字+声明类型，绝不比裸 MetadataToken 数值。
        private static string Scan(byte[] il, out int toListSites, out int allowedSites, out int anySites)
        {
            toListSites = 0; allowedSites = 0; anySites = 0;
            EnsureOpcodeTable();
            System.Reflection.Module mod = targetMethod.Module;
            int pos = 0;
            while (pos < il.Length)
            {
                int start = pos;
                byte b = il[pos++];
                OpCode op;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return "截断的 0xFE 前缀 @" + start.ToString("x4");
                    op = twoByteOps[il[pos++]];
                }
                else op = oneByteOps[b];
                if (op.Size == 0) return "未知操作码 0x" + b.ToString("x2") + " @" + start.ToString("x4");
                bool ok;
                int n = OperandSize(op, il, pos, out ok);
                if (!ok || pos + n > il.Length) return "操作数越界 @" + start.ToString("x4");
                if ((op == OpCodes.Call || op == OpCodes.Callvirt) && n == 4)
                {
                    MethodBase callee = null;
                    try { callee = mod.ResolveMethod(BitConverter.ToInt32(il, pos)); }
                    catch (Exception) { callee = null; }
                    if (callee != null)
                    {
                        string dt = callee.DeclaringType == null ? "" : callee.DeclaringType.FullName;
                        if (callee.Name == "ToList" && dt == "System.Linq.Enumerable") toListSites++;
                        else if (callee.Name == "AllowedThingDefs") allowedSites++;
                        else if (callee.Name == "Any") anySites++;
                    }
                }
                pos += n;
            }
            if (pos != il.Length) return "解码未对齐 pos=" + pos + " len=" + il.Length;
            return null;
        }

        // 关系式锚点：两条被调者在指令流里必须相邻（先 previousName 后 nextName）。
        private static bool HasAdjacentPair(byte[] il, string firstName, string secondName)
        {
            EnsureOpcodeTable();
            System.Reflection.Module mod = targetMethod.Module;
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
            // 防别名污染：list 与 original 都先 IL.Copy 深拷贝快照,
            // 改写(ins.operand)只发生在 list 副本上; original 未被触碰, catch 交回它即 pristine 流.
            List<CodeInstruction> list = IL.Copy(instructions);
            List<CodeInstruction> original = IL.Copy(list);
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

        private static bool IsAllowedThingDefs(CodeInstruction ins)
        {
            if (ins == null || ins.opcode != OpCodes.Callvirt) return false;
            MethodInfo callee = ins.operand as MethodInfo;
            if (callee == null) return false;
            return callee.Name == "AllowedThingDefs" && callee.DeclaringType == typeof(ThingSetMaker_Nutrition);
        }

        // ── 物化并登记：一次完整枚举换取 ② 处零重复过滤 ──────────────────────
        private static bool AnyAndCache(IEnumerable<ThingDef> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException("source"); // 与 Enumerable.Any 同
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

        // 原生短路语义（嵌套时用），与 Enumerable.Any 逐句对应。
        private static bool AnyNative(IEnumerable<ThingDef> source)
        {
            IEnumerator<ThingDef> e = source.GetEnumerator();
            try { return e.MoveNext(); }
            finally { if (e != null) e.Dispose(); }
        }

        // 栈中性桩：本帧若已物化，就交出物化表；否则原样返回刚取到的序列。
        private static IEnumerable<ThingDef> TakeCached(IEnumerable<ThingDef> fresh)
        {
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

        // 方法退出即释放缓冲与登记（不跨方法持有引用）。
        [HarmonyPostfix]
        private static void Postfix()
        {
            if (scratchDepth <= 0) return;
            scratchDepth--;
            if (scratchDepth == 0)
            {
                cachedDefs = null;
                if (scratchDefs != null) scratchDefs.Clear();
            }
        }

        // 深度泄漏防护：宿主抛异常时 Postfix 不执行, scratchDepth 泄漏后后续调用
        // 长期走嵌套 AnyNative 退回, 且入口 Prefix 只清登记不清深度, 泄漏无法自愈. Finalizer
        // 在异常路径照样执行: 仅 __exception != null 时按 Postfix 同款释放一层深度, 归零时清
        // 登记并清空缓冲, 末尾原样回传同一异常实例(不吞、不改类型). 正常路径不动深度:
        // Postfix 已释放本帧一层, Finalizer 再减即重复释放.
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null && scratchDepth > 0)
            {
                scratchDepth--;
                if (scratchDepth == 0)
                {
                    cachedDefs = null;
                    if (scratchDefs != null) scratchDefs.Clear();
                }
            }
            return __exception;
        }

        public static string Report()
        {
            return "G9182 rewrites=" + rewrites + " pooled=" + pooledCalls + " cacheHits=" + cacheHits
                   + " nested=" + nestedFallbacks + " transpilerFallbacks=" + transpilerFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
