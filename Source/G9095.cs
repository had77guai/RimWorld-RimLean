// ============================================================================


//   簇 VC-RH-RAND_COMBINE_MTB_STRING · 频率 WARM_TICK

//



//   IL（调用点已解析）：









//        "Unexpected MTB value found while combining MTBs: " + AppendFormatted<float>













//

//   第二次遍历走 LINQ Aggregate：source 是 IEnumerable<float>，List<float> 的接口枚举器
//   （List<T>.IEnumerable<T>.GetEnumerator 返回 boxed Enumerator）每调用装箱一次，
//   之后每元素两次接口调用 + 一次 Func<double,float,double> 委托调用。


//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────

//   累加式与 lambda 逐位同序（acc = acc + 1.0 / (double)mtb），收尾同样 1.0 / acc 再 conv.r4。
//   于是 Aggregate 那条路的接口枚举（含装箱）与逐元素委托调用被整体消掉，
//   第一趟 foreach 的枚举器开销也一并消掉。
//
// ── 为什么不重写守卫 ─────────────────────────────────────────────────────────
//   守卫一旦不成立，原版会打一条带元素值的错误日志并返回 0f；报文必须逐字保留。
//   故前缀只在「所有元素严格为正且有限」时接管：这类输入在原版守卫（mtb<0 或 NaN）下必不触发，
//   任何更严的将来守卫也不会触发 => 接管集合恒是原版正常路径的子集。
//   只要有一个元素不满足，立即 return true 交还原版：报文、计数、返回值全部由原版产生。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 返回值：同一累加次序、同一 IEEE double 运算（只有 + 与 /，不存在 FMA 收缩），收尾同一 conv.r4；
//   · Count==0 / Count==1 两个早退分支逐字保留（0f / mtbs[0]）；
//   · 不碰 RNG：不读不写 Verse.Rand 的种子、不调 Next/NextFloat，慢快路与枚举顺序不变；
//   · 不写宿主字段、不写存档、不加锁、不跨线程；
//   · 前缀内任何异常一律 return true，交还原版执行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 静态极性（当前版本 mdStatic=True，故用 __0 而不是 __instance）/



//   Prefix 签名。任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9095", "随机数合并改单趟下标循环", 1, HostGen.V17)]
    public static class G9095
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(870)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 869;
        public const string ContractId = "G9095.Rand.combine-mtbs-single-pass.v1";
        public const string ContractDescription =
            "承载 Verse.Rand::CombineMTBs(List<float>)@0x06000729（当前版本 codeSize=198 / 68 条指令）。\n"
            + "改什么：把一堆平均间隔合并成一个值时，原版先遍历校验每个元素，再用 LINQ Aggregate 重新遍历一遍，"
            + "每个元素都付一次接口调用与一次委托调用，接口取枚举器还会装箱。\n"
            + "怎么走：用一条下标循环算完同一个值，Count 只读一次，累加次序与原来那个 lambda 逐位相同"
            + "（acc 加上 1.0 除以元素值），收尾同样是 1.0 除以累加值再转 float；"
            + "空表与单元素两个早退分支逐字保留。\n"
            + "严格等价：只在所有元素严格为正且有限时接管（这类输入在原版守卫下必不触发），"
            + "只要有一个元素不满足就交还原版，错误报文与返回值全部由原版产生；"
            + "不碰随机种子、不改枚举顺序、不写存档与宿主字段。\n"
            + "安全阀：锚点方法体长度、局部变量、异常处理块、成员引用计数、守卫与收尾的指令形态任一条不符即不挂载；"
            + "前缀内任何异常一律放行原版。";

        // ── 现行锚点常数（2026-12-14 在 Assembly-CSharp.dll 上只读实算）──────────────
        private const int AnchorIlBytes = 198;
        private const int AnchorLocalCount = 4;
        private const int AnchorHandlerCount = 1;
        private const int AnchorTryOffset = 38;
        private const int AnchorTryLength = 86;
        private const int AnchorHandlerOffset = 124;
        private const int AnchorHandlerLength = 14;

        
        private const int AnchorGetCountRefs = 2;
        private const int AnchorGetItemRefs = 1;
        private const int AnchorGetEnumeratorRefs = 1;
        private const int AnchorMoveNextRefs = 1;
        private const int AnchorGetCurrentRefs = 1;
        private const int AnchorIsNaNCalls = 1;
        private const int AnchorAggregateCalls = 1;
        private const int AnchorLogErrorCalls = 1;
        private const int AnchorHandlerCtorCalls = 1;
        private const int AnchorFuncCtorCalls = 1;
        private const int AnchorDisposeCalls = 1;

        
        private static readonly byte[] GuardSeq = new byte[] { 0x07, 0x22, 0x00, 0x00, 0x00, 0x00, 0x32 };
        
        private static readonly byte[] TailSeq = new byte[] { 0x5B, 0x6B, 0x2A };
        
        private static readonly byte[] OneDoubleSeq = new byte[] { 0x23, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xF0, 0x3F };

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long calls, hits, guardPasses, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Verse.Rand), "CombineMTBs",
                    new Type[] { typeof(List<float>) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9095", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9095).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9095 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9095 原 Verse.Rand::CombineMTBs(List<float>) 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.Rand")
                return "G9095 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9095 锚点不是方法";
            if (!mi.IsStatic)
                return "G9095 锚点应为静态方法（当前版本 mdStatic=True），不得按实例方法绑定 __instance";
            if (mi.ReturnType != typeof(float)) return "G9095 锚点返回类型异常（应为 float）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(List<float>))
                return "G9095 锚点形参形态异常：要求 (List<float>)，实际 " + ps.Length + " 个";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9095 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9095 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != AnchorLocalCount)
                return "G9095 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求" + AnchorLocalCount;
            if (locals[0].LocalType != typeof(List<float>.Enumerator))
                return "G9095 局部变量0应为 List<float>.Enumerator";
            if (locals[1].LocalType != typeof(float)) return "G9095 局部变量1应为 float";
            if (locals[2].LocalType != typeof(DefaultInterpolatedStringHandler))
                return "G9095 局部变量2应为 DefaultInterpolatedStringHandler";
            if (locals[3].LocalType != typeof(float)) return "G9095 局部变量3应为 float";

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs == null || ehs.Count != AnchorHandlerCount)
                return "G9095 锚点异常处理块数=" + (ehs == null ? -1 : ehs.Count) + "，要求" + AnchorHandlerCount;
            ExceptionHandlingClause eh = ehs[0];
            if (eh.Flags != ExceptionHandlingClauseOptions.Finally)
                return "G9095 异常处理块类型异常（应为 finally）";
            if (eh.TryOffset != AnchorTryOffset || eh.TryLength != AnchorTryLength
                || eh.HandlerOffset != AnchorHandlerOffset || eh.HandlerLength != AnchorHandlerLength)
                return "G9095 异常处理块边界漂移：try=" + eh.TryOffset + "+" + eh.TryLength
                     + " handler=" + eh.HandlerOffset + "+" + eh.HandlerLength;

            string refErr =
                CheckRefs(t, typeof(System.Linq.Enumerable), "Aggregate", AnchorAggregateCalls, "Enumerable.Aggregate")
                ?? CheckRefs(t, typeof(List<float>), "get_Count", AnchorGetCountRefs, "List.get_Count")
                ?? CheckRefs(t, typeof(List<float>), "get_Item", AnchorGetItemRefs, "List.get_Item")
                ?? CheckRefs(t, typeof(List<float>), "GetEnumerator", AnchorGetEnumeratorRefs, "List.GetEnumerator")
                ?? CheckRefs(t, typeof(List<float>.Enumerator), "MoveNext", AnchorMoveNextRefs, "Enumerator.MoveNext")
                ?? CheckRefs(t, typeof(List<float>.Enumerator), "get_Current", AnchorGetCurrentRefs, "Enumerator.get_Current")
                ?? CheckRefs(t, typeof(float), "IsNaN", AnchorIsNaNCalls, "Single.IsNaN")
                ?? CheckRefs(t, typeof(Log), "Error", AnchorLogErrorCalls, "Log.Error")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), ".ctor", AnchorHandlerCtorCalls, "Handler..ctor")
                ?? CheckRefs(t, typeof(Func<,,>), ".ctor", AnchorFuncCtorCalls, "Func3..ctor")
                ?? CheckRefs(t, typeof(IDisposable), "Dispose", AnchorDisposeCalls, "IDisposable.Dispose");
            if (refErr != null) return refErr;

            IlBody seqBody;
            bool seqOk = SafeIlReader.TryDecode(t, new IlWorkBudget(), out seqBody) && seqBody != null && seqBody.Instructions != null;
            int guard = CountSequence(seqOk ? seqBody : null, il, GuardSeq);
            if (guard != 1)
                return "G9095 守卫形态漂移：ldloc.1+ldc.r4 0+blt.s 序列出现 " + guard + " 次，要求1";
            int gi = IndexOfSequence(seqOk ? seqBody : null, il, GuardSeq);
            if (gi < 0 || gi + 14 >= il.Length || il[gi + 8] != 0x07 || il[gi + 9] != 0x28 || il[gi + 14] != 0x2C)
                return "G9095 守卫形态漂移：blt.s 之后不是 ldloc.1+call IsNaN+brfalse.s";
            int tail = CountSequence(seqOk ? seqBody : null, il, TailSeq);
            if (tail != 1)
                return "G9095 收尾形态漂移：div+conv.r4+ret 序列出现 " + tail + " 次，要求1";
            int one = CountSequence(seqOk ? seqBody : null, il, OneDoubleSeq);
            if (one != 1)
                return "G9095 收尾形态漂移：ldc.r8 1.0 出现 " + one + " 次，要求1";

            MethodInfo pre = typeof(G9095).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9095 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(List<float>)
                || pp[1].ParameterType != typeof(float).MakeByRefType())
                return "G9095 Prefix 形参形态异常（要求 List<float> __0, ref float __result）";
            return null;
        }

        // 当前版本 mdStatic=True => 静态方法，用按位置的 __0 绑定唯一形参（不依赖形参名），
        // 绝不用 __instance。__result 由本前缀在接管时写入。
        private static bool Prefix(List<float> __0, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                List<float> mtbs = __0;
                int count = mtbs.Count;
                if (count == 0) { __result = 0f; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (count == 1) { __result = mtbs[0]; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                double acc = 0.0;
                for (int i = 0; i < count; i++)
                {
                    float mtb = mtbs[i];
                    // 只在严格为正且有限时接管：原版守卫（小于 0 或 NaN）对这类值必不触发，
                    // 更严的将来守卫也不会触发。!(mtb > 0f) 同时覆盖 NaN 与小于等于 0。
                    if (!(mtb > 0f) || float.IsInfinity(mtb)) { guardPasses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    
                    acc = acc + 1.0 / (double)mtb;
                }
                
                __result = (float)(1.0 / acc);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9095", e);
                // 不 Block：宿主对 null 入参等本身也会抛异常，那是原版行为，不该记到本模块账上。
                fallbacks++;
                return true;
            }
        }

        public static void Clear() { calls = hits = guardPasses = fallbacks = 0; }

        public static string Report()
        {
            return "G9095 进入=" + calls + "｜接管=" + hits + "｜守卫放行=" + guardPasses + "｜异常回落=" + fallbacks;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9095 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        // 方法规格 token 的具体实例化已编码在签名内；宿主无泛型上下文时用占位实参满足安全解析守卫，按名/声明类型计数与旧 ResolveMember(null) 口径一致。
        if ((typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0))
        {
            typeArgs = new Type[] { typeof(object) };
            methodArgs = new Type[] { typeof(object) };
        }
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9095", e); return null; }
        }

        private static int CountSequence(IlBody decoded, byte[] il, byte[] seq)
    {
        if (decoded == null || decoded.Instructions == null || il == null || seq == null || seq.Length == 0) return 0;
        int n = 0;
        for (int k = 0; k < decoded.Instructions.Length; k++)
        {
            int i = decoded.Instructions[k].Offset;
            if (i < 0 || i + seq.Length > il.Length) continue;
            int j = 0;
            while (j < seq.Length && il[i + j] == seq[j]) j++;
            if (j == seq.Length) n++;
        }
        return n;
    }

        private static int IndexOfSequence(IlBody decoded, byte[] il, byte[] seq)
    {
        if (decoded == null || decoded.Instructions == null || il == null || seq == null || seq.Length == 0) return -1;
        for (int k = 0; k < decoded.Instructions.Length; k++)
        {
            int i = decoded.Instructions[k].Offset;
            if (i < 0 || i + seq.Length > il.Length) continue;
            int j = 0;
            while (j < seq.Length && il[i + j] == seq[j]) j++;
            if (j == seq.Length) return i;
        }
        return -1;
    }
    }
}
