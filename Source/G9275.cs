// ============================================================================
// G9275 · 充能剩余标签整串记忆


//   频率/簇   : ON_DEMAND / VC-RH-GIZMO_TOOLTIP_STRING_BUILD
//

//   类型 RimWorld.CompApparelVerbOwner_Charged 为 public 类，基类
//   RimWorld.CompApparelVerbOwner；唯一自有字段 remainingCharges 为
//   protected 实例 int 字段（签名 06 08）。






//     无异常处理段、无分支，共 18 条指令、7 处调用，逐条为：






//   即输出恰为「剩余充能数 / 最大充能数」的默认整数格式拼接，成本本体在
//   插值处理器构造、两次整数格式化与最终建串；两个输入都是廉价字段读。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 版本戳记忆 / Postfix 只读记账（两段都只读宿主、不写任何业务态）：
//     ① Prefix 原位读 (RemainingCharges, MaxCharges) 两值，查实例记忆；
//     ② 双值全等且记忆就绪 ⇒ 直接交出上次的整串并返回 false，跳过整个方法体；
//     ③ 未命中 ⇒ 记下待记账的 (实例, 双值) 并返回 true 让原版跑，
//        Postfix 复读双值仍与待记账值相等时才把 (双值 → 原版整串) 存入记忆。
//   待记账快照经 Harmony __state 按单次调用传递（PendingState），不使用跨调用的
//   静态暂存：嵌套/重入调用各持一份，State 中途启停也不留下可被下次调用误读的残留。
//   记忆容器 ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState>：
//   按实例绑定、随 GC 回收，不强持已卸载存档中的对象。
//


//   未命中时放行原版构建、Postfix 只存原版结果：输出串逐字节来自原版自身，
//   整数格式化的文化语义（负号等）零复刻风险；命中路径省去构造器、两次

//   影子比对用同一插值表达式复算（与原版编译产物同机制），不一致即作废。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 键为输出串的唯二决定量（两个 int 的当前值）：值同 ⇒ 原版每次构建的
//     拼接取值必然相同 ⇒ 输出串必然相同；任一值变化即未命中、重走原版。

//   · 无跨帧可变缓冲：三个调用方（检视串、 gizmo 标签、展示统计）均为即时读取。
//   · 异常一律 return true 交还原版；每 64 次命中真复算一次并逐字比对，
//     不一致即当场作废该条记忆并计数（该次返回原版结果重建）。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────

//   0 形参 / 双取值成员非空·实例极性·返回 int·0 形参 / 方法体长度·局部数·
//   最大栈深·异常块数 / 六类调用操作数计数与相互关系 / Prefix·Postfix 签名。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9275", "充能剩余标签整串记忆", 2, HostGen.V17)]
    public static class G9275
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（724）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=双值命中交串 / Miss=放行原版含影子复算不一致；异常 catch 路不计）。
        private const int Slot = 721;
        public const string ContractId = "G9275.CompApparelVerbOwner_Charged.labelremaining-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.CompApparelVerbOwner_Charged::get_LabelRemaining@0x06009A19（当前 codeSize=55 / 18 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：充能标签每次取串都要新建插值处理器，格式化剩余与最大两整数再建串；两整数都是廉价字段读，整串构建可省。\n"
            + "怎么走：前缀原位读双值查实例记忆，双值全等就交出上次的整串并跳过整个方法体；未命中则让原版跑、由后置补丁复读双值仍相等时才记账原版结果；待记账快照经 __state 按单次调用传递，不使用跨调用静态暂存；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：键为输出串的唯二决定量（剩余、最大两整数当前值），值同则原版拼接的输出串必然相同；任一变化即未命中重走原版；返回不可变的 string 实例。\n"
            + "安全阀：方法体长度、局部数、最大栈深、异常块数、六类调用计数与关系、成员极性、双取值签名任一条不符即不挂载；任何异常一律放行原版；每 64 次命中复算比对，不一致即作废该条记忆。";

        
        private const int AnchorIlBytes = 55;
        private const int AnchorLocals = 1;
        private const int AnchorEhClauses = 0;
        private const int AnchorMaxStack = 3;
        // 当前六类调用操作数（MemberRef/MethodSpec 令牌，逐条解码实算）；
        
        // 5041兼容（2026-12-19）：双取值 getter 的操作数令牌原硬编码为旧版程序集 MethodDef 值，随全库
        
        // 改在 Validate 内由已解析成员动态取令牌比对（成员身份已由声明类型/签名锁定）。
        private const int TokHandlerCtor = 0x0A000228;
        private const int TokAppendFormattedInt = 0x2B000005;
        private const int TokAppendLiteral = 0x0A000229;
        private const int TokToStringAndClear = 0x0A00022B;
        // 影子复算频率：每 N 次命中复算一次并比对（0 = 关闭）
        private const int ShadowEvery = 64;

        private static MethodInfo targetMethod;
        private static MethodInfo getRemainingMethod;
        private static MethodInfo getMaxMethod;
        private static bool resolved;

        private static long calls, hits, misses, stores, guardedFallbacks;
        private static long shadowChecks, shadowMismatches;

        // 未命中时把双值交给同一次调用的 Postfix：经 Harmony __state 以对象形式传递，
        // 调用结束即随栈帧丢弃，不写入任何静态字段。嵌套/重入调用各持一份、互不串扰；
        // 前缀提前返回或模块中途启停时也不存在可残留到下次调用的全局待记账状态。
        private sealed class PendingState
        {
            public CompApparelVerbOwner_Charged Instance;
            public int Charges;
            public int MaxCharges;
        }

        private static readonly ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState> Memo =
            new ConditionalWeakTable<CompApparelVerbOwner_Charged, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public int Charges;
            public int MaxCharges;
            public string Text;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompApparelVerbOwner_Charged), "get_LabelRemaining", Type.EmptyTypes);
                getRemainingMethod = AccessTools.Method(typeof(CompApparelVerbOwner_Charged), "get_RemainingCharges", Type.EmptyTypes);
                getMaxMethod = AccessTools.Method(typeof(CompApparelVerbOwner_Charged), "get_MaxCharges", Type.EmptyTypes);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9275", e);
                targetMethod = null;
                getRemainingMethod = null;
                getMaxMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写目标特性。Prefix 命中跳过方法体，Postfix 只读记账。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9275).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9275).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        private static int CountCallOperand(byte[] il, int token)
        {
            int n = 0;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] == 0x28 && il[i + 1] == b0 && il[i + 2] == b1 && il[i + 3] == b2 && il[i + 4] == b3) n++;
            }
            return n;
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9275 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9275 原 CompApparelVerbOwner_Charged::get_LabelRemaining() 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.CompApparelVerbOwner_Charged")
                return "G9275 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9275 锚点不是方法";
            if (mi.IsStatic)
                return "G9275 锚点应为实例方法（当前 mdStatic=False），须用 __instance 绑定，不得按静态靶绑序号参数";
            if (mi.ReturnType != typeof(string)) return "G9275 锚点返回类型异常（应为 string）";
            if (mi.GetParameters().Length != 0) return "G9275 锚点形参形态异常（应为 0 个形参）";

            // 双取值成员：输出串的唯二决定量，必须是实例 int 只读属性。
            MethodInfo[] getters = new MethodInfo[] { getRemainingMethod, getMaxMethod };
            string[] getterNames = new string[] { "get_RemainingCharges", "get_MaxCharges" };
            for (int gi = 0; gi < getters.Length; gi++)
            {
                MethodInfo gm = getters[gi];
                if (gm == null) return "G9275 双取值成员缺失：" + getterNames[gi];
                if (gm.IsStatic) return "G9275 双取值成员应为实例：" + getterNames[gi];
                if (gm.ReturnType != typeof(int)) return "G9275 双取值成员返回类型异常（应为 int）：" + getterNames[gi];
                if (gm.GetParameters().Length != 0) return "G9275 双取值成员形参形态异常（应为 0 个形参）：" + getterNames[gi];
                if (gm.DeclaringType == null || gm.DeclaringType.FullName != "RimWorld.CompApparelVerbOwner_Charged")
                    return "G9275 双取值成员声明类型异常：" + getterNames[gi];
            }

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9275 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9275 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses) return "G9275 锚点异常处理块数=" + eh + "，要求" + AnchorEhClauses;

            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals) return "G9275 锚点局部变量数=" + locals + "，要求" + AnchorLocals;
            if (body.MaxStackSize != AnchorMaxStack) return "G9275 锚点最大栈深=" + body.MaxStackSize + "，要求" + AnchorMaxStack;

            // 5041兼容（2026-12-19）：归一化指纹校验（Gate.TryComputeNormalizedIlSha16，token 重排免疫），
            // 常量为 5041 实测真值（cs=55）；与下方六类计数互为辅锚，任一不符即不挂载。
            if (!Gate.TryComputeNormalizedIlSha16(mi, out int normCs, out string normSha, out string normErr))
                return "G9275 锚点归一化指纹计算失败：" + normErr;
            if (normCs != AnchorIlBytes)
                return "G9275 锚点 codeSize=" + normCs + "，要求" + AnchorIlBytes + "（宿主 IL 已漂移）";
            if (normSha != "fd906607a4e1ca00")
                return "G9275 锚点归一化指纹=" + normSha + "，要求 fd906607a4e1ca00（宿主 IL 已漂移）";

            // 当前六类调用计数（逐条解码实算）+ 自校准关系：每次整数格式化恰配一次
            // 双值读取；构造器、字面追加、收尾各恰一次。关系先于绝对值判结构等价。
            int cCtor = CountCallOperand(il, TokHandlerCtor);
            int cRemain = CountCallOperand(il, getRemainingMethod.MetadataToken);
            int cAppend = CountCallOperand(il, TokAppendFormattedInt);
            int cLiteral = CountCallOperand(il, TokAppendLiteral);
            int cMax = CountCallOperand(il, getMaxMethod.MetadataToken);
            int cClear = CountCallOperand(il, TokToStringAndClear);
            if (cRemain != cMax || cAppend != 2 * cRemain || cCtor != cRemain || cLiteral != cRemain || cClear != cRemain)
                return "G9275 锚点调用关系异常：构造=" + cCtor + " 取剩余=" + cRemain + " 整数追加=" + cAppend + " 字面追加=" + cLiteral + " 取最大=" + cMax + " 收尾=" + cClear;
            if (cCtor != 1 || cRemain != 1 || cAppend != 2 || cLiteral != 1 || cMax != 1 || cClear != 1)
                return "G9275 锚点调用计数异常：构造=" + cCtor + " 取剩余=" + cRemain + " 整数追加=" + cAppend + " 字面追加=" + cLiteral + " 取最大=" + cMax + " 收尾=" + cClear;

            MethodInfo mPre = typeof(G9275).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null || mPre.ReturnType != typeof(bool)) return "G9275 Prefix 方法签名异常";
            ParameterInfo[] preParams = mPre.GetParameters();
            if (preParams.Length != 3 || preParams[0].ParameterType != typeof(CompApparelVerbOwner_Charged)
                || !preParams[1].ParameterType.IsByRef || preParams[1].ParameterType.GetElementType() != typeof(string)
                || !preParams[2].ParameterType.IsByRef || preParams[2].ParameterType.GetElementType() != typeof(object)
                || !preParams[2].IsOut || preParams[2].Name != "__state")
                return "G9275 Prefix 形参形态异常（应为实例 + ref string 结果 + out object __state）";
            MethodInfo mPost = typeof(G9275).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null || mPost.ReturnType != typeof(void)) return "G9275 Postfix 方法签名异常";
            ParameterInfo[] postParams = mPost.GetParameters();
            if (postParams.Length != 4 || postParams[0].ParameterType != typeof(CompApparelVerbOwner_Charged)
                || postParams[1].ParameterType != typeof(string)
                || postParams[2].ParameterType != typeof(object) || postParams[2].ParameterType.IsByRef
                || postParams[2].Name != "__state" || postParams[3].ParameterType != typeof(bool) || postParams[3].Name != "__runOriginal")
                return "G9275 Postfix 形参形态异常（应为实例 + string 结果 + object __state, bool __runOriginal）";
            return null;
        }

        // 命中：双值全等直接交出上次的整串。未命中：记账待记值并放行原版构建。
        private static bool Prefix(CompApparelVerbOwner_Charged __instance, ref string __result, out object __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                calls++;
                int charges = __instance.RemainingCharges;
                int maxCharges = __instance.MaxCharges;
                CachedState st;
                if (Memo.TryGetValue(__instance, out st) && st != null && st.Ready
                    && st.Charges == charges && st.MaxCharges == maxCharges && st.Text != null)
                {
                    hits++;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        shadowChecks++;
                        string expect = $"{charges} / {maxCharges}";
                        if (!string.Equals(expect, st.Text, StringComparison.Ordinal))
                        {
                            shadowMismatches++;
                            st.Ready = false;
                            st.Text = null;
                            __state = new PendingState { Instance = __instance, Charges = charges, MaxCharges = maxCharges };
                            if (meter) ModuleProbe.Miss(Slot);
                            return true;
                        }
                    }
                    __result = st.Text;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                __state = new PendingState { Instance = __instance, Charges = charges, MaxCharges = maxCharges };
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9275", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        // 只读记账：复读双值仍与待记账值相等才存；原版执行期间值被改动则不存。
        // 待记账值只来自本调用的 __state：命中跳过原版（__state 为 null）、实例不匹配、
        // State 中途启停等所有提前返回路径都只是丢弃该局部对象，天然无跨调用残留可清。
        private static void Postfix(CompApparelVerbOwner_Charged __instance, string __result, object __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                PendingState pending = __state as PendingState;
                if (pending == null || __instance == null) return;
                if (!object.ReferenceEquals(pending.Instance, __instance)) return;
                if (__result == null) return;
                int charges = __instance.RemainingCharges;
                int maxCharges = __instance.MaxCharges;
                if (charges != pending.Charges || maxCharges != pending.MaxCharges) return;
                CachedState st = Memo.GetOrCreateValue(__instance);
                st.Charges = charges;
                st.MaxCharges = maxCharges;
                st.Text = __result;
                st.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9275", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9275 calls=" + calls + " hits=" + hits + " misses=" + misses + " stores=" + stores
                + " shadowChecks=" + shadowChecks + " shadowMismatches=" + shadowMismatches + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
