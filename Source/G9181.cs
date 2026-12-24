
// 合同：G9181.VC-RH-THINGSETMAKER_LINQ_ALLOC.marketvalue-tolist-pool.v1
//
// ── 这部分成本（ExactKey）──────────────────────────────────────────────────




//   实际成本结构（逐指令实读，方法体内唯一的一处 LINQ 物化）：



//     …三段数值早退（countRange.max<=0 / totalMarketValueRange.max<=0f / maxTotalMass 非 MaxValue
//       才走 PossibleToWeighNoMoreThan）…

//     call GeneratePossibleDefs(parms, ref float, int); call GenCollection::Any(List<ThingDef>)
//   ⇒ 该方法的成本不是「二次全枚举」（Any 取的是 List 的 O(1) 快路径），而是**每次调用都新分配
//     一个 List<ThingDef> 并把 AllowedThingDefs 的结果整份复制进去**。
//


//   实读后改为「窄锚点 Transpiler（只换 ToList 的操作数）+ 一个无参 Postfix 释放缓冲」，
//   理由（全部是实际实读事实，不是偏好）：
//     ① 要写整段 Prefix 必须在方法体内调用 GeneratePossibleDefs(parms, ref float, seed) 与读 nextSeed，
//        而这两个成员实际都是 **private**（AllowedThingDefs 更是 **protected**）⇒ Prefix 只能靠反射/
//        委托绕行，每调用一次的反射开销就超过它想省下的那一次 List 分配，等于赔本。
//     ② 方法体 76 条指令、8 个分支且含 out 参数，整段复现一旦有静默偏差就是物集生成行为错误
//        （违反「严格等价」红线）；而「把一次 ToList 换成同签名的复用缓冲物化」是栈中性、
//        控制流零改动的局部替换，可证伪面小得多。

//   Prefix 改为被调者替换。
//
// ── 本模块做什么 ────────────────────────────────────────────────────────────
//   把方法体内唯一那处 call Enumerable::ToList<ThingDef> 的操作数换成 G9181.PooledToList，
//   其余指令（AllowedThingDefs 调用点、数值早退、GeneratePossibleDefs 调用点、Any 短路、
//   全部分支与标签）一条不动。
//
// ── 行为等价性（6 维）──────────────────────────────────────────────────────
//   ① 返回值：PooledToList 产出的列表与 ToList 逐元素同序（同为 source 的一次完整枚举），
//      原方法后续只读该列表，故 bool 返回 100% 相同；② Rand 消费点：GeneratePossibleDefs 的
//      调用点与 .Any() 短路顺序不变（未插入/删除任何指令）；③ 只读过滤仍在主线程执行；
//      ④ 不返回池化引用给调用方（列表是方法内局部，方法返回后由 Postfix 清空）；
//      ⑤ 零 Scribe 写入；⑥ 源为 null 时与 ToList 一样抛 ArgumentNullException("source")。
//   嵌套调用（AllowedThingDefs 或下游再次进入本方法）时缓冲判为占用、退回 new List（= 原生行为）。
//
// ── 安全阀 / 降级门 ────────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一结构自校准不符 ⇒ Block；
//   转译器匹配数为 0 或任何异常 ⇒ 原样返回原指令列表；PooledToList 任何异常 ⇒ 复位缓冲并原样抛出。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9181", "市值物集校验的候选表改为线程内复用缓冲", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9181
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（753）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 752;

        public const string ContractId = "G9181.VC-RH-THINGSETMAKER_LINQ_ALLOC.marketvalue-tolist-pool.v1";

        public const string ContractDescription =
            "消除 ThingSetMaker_MarketValue.CanGenerateSub(ThingSetMakerParams) 每次调用对 "
            + "AllowedThingDefs(parms).ToList 的新 List 分配：用窄锚点转译器把该处 Enumerable.ToList "
            + "的操作数原地换成同签名的 G9181.PooledToList（[ThreadStatic] List<ThingDef> 复用缓冲，"
            + "Postfix 退出时清空、不跨方法持有），控制流与其余调用点一条不动。"
            + "严格等价依据：列表内容与 ToList 逐元素同序、方法后续只读该列表、Any 仍取同一列表的 O(1) 快路径、"
            + "GeneratePossibleDefs 调用点与 Rand 消费序不变、零 Scribe 写入、源为 null 时同抛 "
            + "ArgumentNullException(source)；嵌套调用判占用后退回原生 new List。"
            + "匹配数为 0 或任何异常即返回原指令列表；任一结构自校准不符即 Block。";

        private static MethodInfo targetMethod;
        private static MethodInfo pooledMethod;
        private static bool resolved;

        // [ThreadStatic]：主线程独占一份缓冲；嵌套调用靠深度计数区分归属，退出即清空。
        [ThreadStatic] private static List<ThingDef> scratchDefs;
        [ThreadStatic] private static int scratchDepth;

        // 运行期读数（Report 用）：走缓冲的次数、被判占用而退回原生分配的次数。
        private static long pooledCalls;
        private static long nestedFallbacks;
        private static long rewrites;
        private static long transpilerFallbacks;

        // 权威 opcode 表：只从运行时 OpCodes 反射建表，绝不手搓（手搓表 = 制造假数据）。
        private static OpCode[] oneByteOps;
        private static OpCode[] twoByteOps;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ThingSetMaker_MarketValue), "CanGenerateSub",
                    new[] { typeof(ThingSetMakerParams) });
                pooledMethod = typeof(G9181).GetMethod("PooledToList",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(IEnumerable<ThingDef>) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                pooledMethod = null;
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
                return "G9181 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9181 目标方法缺失：ThingSetMaker_MarketValue.CanGenerateSub(ThingSetMakerParams)";
            if (targetMethod.IsStatic)
                return "G9181 极性异常：目标方法应为实例方法（实测 mdStatic=False）";
            if (targetMethod.DeclaringType != typeof(ThingSetMaker_MarketValue))
                return "G9181 目标方法声明类型="
                    + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                    + "，要求 RimWorld.ThingSetMaker_MarketValue";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9181 目标方法返回值异常：要求 Boolean";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ThingSetMakerParams))
                return "G9181 目标方法形参异常：要求恰好一个 RimWorld.ThingSetMakerParams";
            // Harmony 对普通形参只按名字绑定 ⇒ 形参名是硬锚点，必须逐字核。
            if (ps[0].Name != "parms")
                return "G9181 形参名异常：" + (ps[0].Name == null ? "null" : ps[0].Name) + "，Harmony 按名绑定要求 parms";

            if (pooledMethod == null)
                return "G9181 替身缺失：PooledToList(IEnumerable<ThingDef>)";
            if (!pooledMethod.IsStatic)
                return "G9181 替身极性异常：PooledToList 必须为静态方法";
            if (pooledMethod.ReturnType != typeof(List<ThingDef>))
                return "G9181 替身返回值异常：" + pooledMethod.ReturnType.Name + "，要求 List<ThingDef>";
            ParameterInfo[] pp = pooledMethod.GetParameters();
            if (pp.Length != 1 || pp[0].ParameterType != typeof(IEnumerable<ThingDef>))
                return "G9181 替身签名异常：要求 (IEnumerable<ThingDef>)";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception) { body = null; }
            if (body == null) return "G9181 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9181 目标方法 IL 读取失败";

            int toListSites, allowedSites, anySites;
            string err = Scan(il, out toListSites, out allowedSites, out anySites);
            if (err != null) return "G9181 IL 解码自校准失败：" + err;
            // 关系式断言（不是历史指纹）：补丁锚点必须唯一，且它的入参来自 AllowedThingDefs。
            if (allowedSites != 1)
                return "G9181 结构漂移：方法体内 AllowedThingDefs 调用点=" + allowedSites + "，要求 1";
            if (toListSites != 1)
                return "G9181 结构漂移：方法体内 Enumerable.ToList 调用点=" + toListSites + "，要求 1（补丁锚点）";
            if (anySites < 1)
                return "G9181 结构漂移：方法体内已无 Any 调用点（列表消费点消失）";
            if (IsFollowedBy(il, "ToList", "AllowedThingDefs") == false)
                return "G9181 结构漂移：ToList 调用点前一条不再是 AllowedThingDefs";

            MethodInfo tp = typeof(G9181).GetMethod("Transpile", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return "G9181 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tp.ReturnType))
                return "G9181 Transpiler 返回值异常：要求 IEnumerable<CodeInstruction>";
            ParameterInfo[] tps = tp.GetParameters();
            if (tps.Length != 1 || tps[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9181 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";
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

        // 操作数宽度一律按权威 OperandType 定，不按助记符猜。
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

        
        // 只按解析后的 MemberInfo 的名字+声明类型认亲，绝不比裸 MetadataToken 数值。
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

        private static bool IsFollowedBy(byte[] il, string calleeName, string previousName)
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
                if (cur == calleeName && prev != previousName) return false;
                if (cur != null) prev = cur;
                pos += n;
            }
            return true;
        }

        // ── 补丁实现：只换被调者，不动控制流 ─────────────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            // 别名污染防护: list 与 original 都先 IL.Copy 深拷贝快照,
            // 改写只发生在 list 副本上; original 自始至终未被触碰, catch 交回它即 pristine 流.
            List<CodeInstruction> list = IL.Copy(instructions);
            List<CodeInstruction> original = IL.Copy(list);
            try
            {
                Resolve();
                if (pooledMethod == null) return original;

                int matches = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsToListCall(list[i])) matches++;
                }
                if (matches == 0) return original;

                for (int i = 0; i < list.Count; i++)
                {
                    if (!IsToListCall(list[i])) continue;
                    // 栈中性：ToList<ThingDef>(IEnumerable<ThingDef>) → List<ThingDef>
                    //           PooledToList(IEnumerable<ThingDef>) → List<ThingDef>，同参同返回。
                    list[i].operand = pooledMethod;
                }
                rewrites += matches;
                return list;
            }
            catch (Exception)
            {
                transpilerFallbacks++;
                return original;
            }
        }

        private static bool IsToListCall(CodeInstruction ins)
        {
            if (ins == null || ins.opcode != OpCodes.Call) return false;
            MethodInfo callee = ins.operand as MethodInfo;
            if (callee == null) return false;
            if (callee.Name != "ToList") return false;
            if (callee.DeclaringType != typeof(System.Linq.Enumerable)) return false;
            if (!callee.IsGenericMethod) return false;
            Type[] args = callee.GetGenericArguments();
            return args.Length == 1 && args[0] == typeof(ThingDef);
        }

        // ── 复用缓冲物化：与 Enumerable.ToList 逐元素同序，只在缓冲被占用时退回原生 ──
        private static List<ThingDef> PooledToList(IEnumerable<ThingDef> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException("source"); // 与 ToList 同
            if (scratchDepth > 0)
            {
                // 嵌套调用：缓冲属于外层，本次退回原生语义（新 List），不污染外层。
                scratchDepth++;
                nestedFallbacks++;
                if (meter) ModuleProbe.Miss(Slot); return new List<ThingDef>(source);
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
                // 枚举中途抛异常：复位缓冲归属后原样抛出（异常语义与 ToList 一致）。
                scratchDepth = 0;
                buf.Clear();
                throw;
            }
            pooledCalls++;
            if (meter) ModuleProbe.Hit(Slot); return buf;
        }

        // 方法退出即释放缓冲归属并清空（不跨方法持有引用）。
        [HarmonyPostfix]
        private static void Postfix()
        {
            if (scratchDepth <= 0) return;
            scratchDepth--;
            if (scratchDepth == 0 && scratchDefs != null) scratchDefs.Clear();
        }

        // 深度泄漏防护: 宿主抛异常时 Postfix 不执行, scratchDepth 泄漏使后续调用
        // 长期走嵌套退回新列表(正确性保持、仅性能与引用滞留). Finalizer 在异常路径照样执行:
        // 仅当 __exception != null 时按 Postfix 同款释放一层深度并在归零时清空缓冲,
        // 末尾原样回传同一异常实例(不吞、不改类型). 正常路径不动深度: Postfix 已释放本帧一层,
        // Finalizer 再减即重复释放.
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null && scratchDepth > 0)
            {
                scratchDepth--;
                if (scratchDepth == 0 && scratchDefs != null) scratchDefs.Clear();
            }
            return __exception;
        }

        public static string Report()
        {
            return "G9181 rewrites=" + rewrites + " pooled=" + pooledCalls
                   + " nested=" + nestedFallbacks + " transpilerFallbacks=" + transpilerFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
