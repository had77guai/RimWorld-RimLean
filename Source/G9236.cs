// ============================================================================
// G9236 · 危险活动警报说明的整串记忆


//   触发频率   : ON_DEMAND / VC-RH-ALERT_LABEL_EXPLANATION_BUILD
//




//   方法体实读（逐指令）：
//     new StringBuilder → 遍历私有字段 highActivity(List<Thing>) → 逐 Thing：
//     TryGetComp<CompActivity> 取活动值、LabelNoParenthesisCap 取标签、
//     GenText::ToStringPercent(ActivityLevel,"0") 格式化、String.Concat 拼行、
//     StringBuilder.AppendLine append；最后经默认插值处理器拼
//     Translator::Translate("ActivityDangerousDesc") + 说明体 +
//     Translator::Translate("ActivityDangerousDescAppended") 返回。
//   成员引用计数（解析后去重计数）：

//     CompActivity::get_ActivityLevel ×1 · GenText::ToStringPercent ×1

//     List<Thing>::GetEnumerator ×1 · Enumerator::MoveNext ×1 · Enumerator::get_Current ×1
//     highActivity 字段读 ×1
//   可访问性实读：Alert_DangerousActivity 为 public 类；highActivity 为
//     private 实例字段 List<Thing>（本模块走反射 FieldInfo）；
//     Thing.thingIDNumber 为 public 实例 int 字段；

//     CompActivity.get_ActivityLevel 为 public 实例属性（纯字段读）；


//
// ── 成本构成（按当前 IL 记账）──────────────────────────────────────────────────
//   每次悬停刷新都新建一个 StringBuilder，逐 Thing 做 TryGetComp、标签取值、
//   百分比格式化、String.Concat 拼行与 AppendLine，外加两次翻译查表与一组插值
//   处理器。重复请求同一警报且状态未变时整段可省。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 版本戳记忆 / Postfix 只读记账（两段都只读宿主、不写任何业务态）：
//     ① Prefix 用索引循环（不走枚举器）原位重读方法体真正读过的可变态，
//        算一个 64 位指纹；
//     ② 指纹命中 (实例, 指纹) 记忆 ⇒ 直接交出上次的整串并返回 false，跳过整个方法体；
//     ③ 未命中 ⇒ 返回 true 让原版跑，Postfix 把 (指纹 → 整串) 记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<Alert_DangerousActivity, CachedState>：
//   按实例绑定、随 GC 回收，不强持已卸载存档中的对象。
//



//   Thing 基类取 LabelNoParenthesis 再大写首字母，各子类（Pawn 的名字等）


//   指纹。输出的每一行恰由该标签串与活动值格式化结果决定，故键完备。

//   哈希：更细于输出（只会多一次未命中、绝不误命中），且免于复刻
//   ToStringPercent 的取整边界。语言项折 activeLanguage 对象身份（同一
//   LoadedLanguage 实例的键值文本运行期不变）与 Prefs.DevMode（Translate
//   在 DevMode 下走伪翻译分支，IL 已证它读该属性）。
//   代价（只记账不掩盖）：命中路径仍逐 Thing 读一次标签属性（虚分发内部
//   分配不在本模块控制内），但跳过方法体的 StringBuilder.Concat、两次
//   Translate 与插值拼装；未命中路径标签多读一次。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 指纹是把方法体读过的可变态逐个原位重读后折进哈希：同一个读取点用同一
//     成员同一实参，读到的值必然相同 ⇒ 指纹相同 ⇒ 每行拼装取值相同 ⇒ 输出
//     串必然相同。列表顺序即枚举顺序（索引循环与枚举器同序）。
//   · 无法证明键完备的情形一律不记忆（见下「门」）：宁可少省，不给错串。
//   · 异常一律 return true 交还原版；影子校验每 32 次命中真跑一次原版并逐字
//     比对，不一致即当场作废该条记忆并计数（影子那次返回的是原版结果）。

//
// ── 门（不可证明键完备的情形一律不记忆，行为与不装模块逐字相同）────────────────
//   ① 列表里出现 null 元素：原版对其 LabelNoParenthesisCap 虚调用必抛错，
//      放行原版保持同一行为；
//   ② 某 Thing 取不到 CompActivity：原版对其活动值虚调用必抛错，同样放行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一·声明类型·实例极性·返回 TaggedString·
//   0 形参 / highActivity 字段非空·实例极性·类型为 List<Thing> / 方法体
//   长度·异常块数·局部数 / 关键成员引用计数 / 枚举三元组与字段读取的成对
//   关系 / 方法体首尾字节形态 / Prefix·Postfix 签名。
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
    [LeanModule("G9236", "危险活动警报说明的整串记忆", 2, HostGen.V17)]
    public static class G9236
    {
        public static ModuleState State;
        // 探针槽位：Slot=717（manifest 行号），仅在 Prefix 打点（Postfix 仅存档/影子比对不打点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 715;
        public const string ContractId = "G9236.Alert_DangerousActivity.explanation-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.Alert_DangerousActivity::GetExplanation@0x0600B5CC（codeSize=192 / 58 条指令 / 实例方法 / 0 形参 / 返回 Verse.TaggedString（尾部经 op_Implicit 由 string 转入））。\n"
            + "改什么：危险活动警报每次刷新说明都要新建 StringBuilder，逐个高危活动源拼标签、活动百分比与说明尾文，含两次翻译查表与一组插值处理器。\n"
            + "怎么走：前缀用索引循环原位重读列表元素、标签、活动值、当前语言与 DevMode 算 64 位指纹；指纹命中就交出上次的整串并跳过整个方法体，未命中则让原版跑、由后置补丁只读记账；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：指纹折入的正是每行输出的决定量（标签整串与活动值浮点），键相同则每行拼装取值相同；元素为 null 或取不到活动组件时一律不记忆，放行原版保持逐字相同行为。\n"
            + "安全阀：方法体长度、异常块数、局部数、关键成员引用计数、枚举与字段读取成对关系、首尾字节形态、字段极性与类型任一条不符即不挂载；任何异常一律放行原版；每 32 次命中做一次影子校验，不一致即作废该条记忆。";

        
        private const int AnchorIlBytes = 192;
        private const int AnchorEhClauses = 1;
        private const int AnchorLocals = 5;
        private const int AnchorTranslateCalls = 2;
        private const int AnchorLabelCapCalls = 1;
        private const int AnchorActivityLevelCalls = 1;
        private const int AnchorToStringPercentCalls = 1;
        private const int AnchorAppendLineCalls = 1;
        private const int AnchorSbCtorCalls = 1;
        private const int AnchorHighActivityFieldRefs = 1;
        private const int AnchorGetEnumeratorCalls = 1;
        private const int AnchorMoveNextCalls = 1;
        private const int AnchorGetCurrentCalls = 1;
        // 影子校验频率：每 N 次命中真跑一次原版并比对（0 = 关闭）
        private const int ShadowEvery = 32;

        private static MethodInfo targetMethod;
        private static FieldInfo highActivityField;
        private static bool resolved;

        private static long calls, hits, misses, stores, fallbacks;
        private static long gatedNullThing, gatedNullComp, shadowChecks, shadowMismatches;
        private static int memoEpoch;

        // 并发安全修复: 原pending单槽静态字段(hasPending/pendingInstance/pendingKey)无锁,且Prefix在Gate通过后才清槽、
        // 原方法抛异常时Postfix不运行,陈旧pending可被同实例下一次Postfix误消费(仅错存永不命中的键)。
        // 现改走Harmony __state由框架逐调用帧传递(实例,指纹,是否影子校验),删静态单槽,无残留可误消费。
        private sealed class PendingState
        {
            public Alert_DangerousActivity Instance;
            public ulong Key;
            public bool Shadow;
        }

        private static readonly ConditionalWeakTable<Alert_DangerousActivity, CachedState> Memo =
            new ConditionalWeakTable<Alert_DangerousActivity, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public ulong Key;
            public TaggedString Result;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Alert_DangerousActivity), "GetExplanation", Type.EmptyTypes);
                highActivityField = AccessTools.Field(typeof(Alert_DangerousActivity), "highActivity");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9236", e);
                targetMethod = null;
                highActivityField = null;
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
            MethodInfo pre = typeof(G9236).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9236).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9236 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9236 原 Alert_DangerousActivity::GetExplanation() 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Alert_DangerousActivity")
                return "G9236 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9236 锚点不是方法";
            if (mi.IsStatic)
                return "G9236 锚点应为实例方法（mdStatic=False），须用 __instance 绑定，不得按静态方法绑 __0";
            if (mi.ReturnType != typeof(TaggedString)) return "G9236 锚点返回类型异常（应为 Verse.TaggedString，实为 " + mi.ReturnType.FullName + "）";
            if (mi.GetParameters().Length != 0) return "G9236 锚点形参形态异常（应为 0 个形参）";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9236 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9236 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses) return "G9236 锚点异常处理块数=" + eh + "，要求" + AnchorEhClauses;

            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals) return "G9236 锚点局部变量数=" + locals + "，要求" + AnchorLocals;

            // 私有实例字段 highActivity：极性与类型必须仍是实例 List<Thing>，否则键的来源变了。
            if (highActivityField == null) return "G9236 反射成员 Alert_DangerousActivity.highActivity 缺失";
            if (highActivityField.IsStatic) return "G9236 highActivity 极性异常（应为实例字段）";
            if (highActivityField.FieldType != typeof(List<Thing>))
                return "G9236 highActivity 类型异常：应为 List<Thing>，实为 "
                     + (highActivityField.FieldType == null ? "(null)" : highActivityField.FieldType.FullName);

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            // 关键成员引用计数（解析后计数锚）。
            int nTranslate = CountRefs(t, typeof(Translator), "Translate", null);
            if (nTranslate != AnchorTranslateCalls)
                return "G9236 锚点成员引用数漂移：Translator.Translate=" + nTranslate + "，要求" + AnchorTranslateCalls;
            int nLabelCap = CountRefs(t, typeof(Thing), "get_LabelNoParenthesisCap", null);
            if (nLabelCap != AnchorLabelCapCalls)
                return "G9236 锚点成员引用数漂移：get_LabelNoParenthesisCap=" + nLabelCap + "，要求" + AnchorLabelCapCalls;
            int nLevel = CountRefs(t, typeof(CompActivity), "get_ActivityLevel", null);
            if (nLevel != AnchorActivityLevelCalls)
                return "G9236 锚点成员引用数漂移：get_ActivityLevel=" + nLevel + "，要求" + AnchorActivityLevelCalls;
            int nPercent = CountRefs(t, typeof(GenText), "ToStringPercent", null);
            if (nPercent != AnchorToStringPercentCalls)
                return "G9236 锚点成员引用数漂移：ToStringPercent=" + nPercent + "，要求" + AnchorToStringPercentCalls;
            int nAppendLine = CountRefs(t, typeof(System.Text.StringBuilder), "AppendLine", null);
            if (nAppendLine != AnchorAppendLineCalls)
                return "G9236 锚点成员引用数漂移：StringBuilder.AppendLine=" + nAppendLine + "，要求" + AnchorAppendLineCalls;
            int nSbCtor = CountRefs(t, typeof(System.Text.StringBuilder), ".ctor", null);
            if (nSbCtor != AnchorSbCtorCalls)
                return "G9236 锚点成员引用数漂移：StringBuilder..ctor=" + nSbCtor + "，要求" + AnchorSbCtorCalls;

            // 自校准关系（可从方法体本身推导，不写死历史计数）：
            // 同一枚举循环的 GetEnumerator / get_Current / MoveNext 必同现同数；
            // highActivity 字段只读一次且紧接着就是 GetEnumerator。
            int nField = CountRefs(t, typeof(Alert_DangerousActivity), "highActivity", null);
            int nEnum = CountRefs(t, null, "GetEnumerator", null);
            int nCurr = CountRefs(t, null, "get_Current", null);
            int nMove = CountRefs(t, null, "MoveNext", null);
            if (nField != AnchorHighActivityFieldRefs)
                return "G9236 锚点成员引用数漂移：highActivity 字段读=" + nField + "，要求" + AnchorHighActivityFieldRefs;
            if (nEnum != AnchorGetEnumeratorCalls || nCurr != AnchorGetCurrentCalls || nMove != AnchorMoveNextCalls)
                return "G9236 枚举三元组漂移：GetEnumerator=" + nEnum + " get_Current=" + nCurr
                     + " MoveNext=" + nMove + "，要求各 1";
            if (nEnum != nField)
                return "G9236 结构漂移：字段读取与枚举创建不成对（字段=" + nField + " 枚举=" + nEnum + "）";

            MethodInfo pre = typeof(G9236).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9236 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 3 || pp[0].ParameterType != typeof(Alert_DangerousActivity) || pp[1].ParameterType != typeof(TaggedString).MakeByRefType()
                || pp[2].ParameterType != typeof(PendingState).MakeByRefType() || !pp[2].IsOut)
                return "G9236 Prefix 形参形态异常（要求 Alert_DangerousActivity __instance, ref TaggedString __result, out PendingState __state）";

            MethodInfo post = typeof(G9236).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9236 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 4 || qq[0].ParameterType != typeof(Alert_DangerousActivity) || qq[1].ParameterType != typeof(TaggedString).MakeByRefType()
                || qq[2].ParameterType != typeof(PendingState) || qq[3].ParameterType != typeof(bool) || qq[3].Name != "__runOriginal")
                return "G9236 Postfix 形参形态异常（要求 Alert_DangerousActivity __instance, ref TaggedString __result, PendingState __state, bool __runOriginal）";
            return null;
        }

        // 当前字节形态锚：只钉「结构位」，不钉具体 token。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9236 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x73) return "G9236 形态漂移：开头不是 newobj（StringBuilder 构造）";
            if (il[5] != 0x0A) return "G9236 形态漂移：构造结果不是 stloc.0";
            if (il[6] != 0x02) return "G9236 形态漂移：不是 ldarg.0";
            if (il[7] != 0x7B) return "G9236 形态漂移：随后不是 ldfld（highActivity）";
            if (il[12] != 0x6F) return "G9236 形态漂移：字段后不是 callvirt（GetEnumerator）";
            if (il[17] != 0x0B) return "G9236 形态漂移：枚举器结果不是 stloc.1";
            if (il[18] != 0x2B) return "G9236 形态漂移：随后不是 br.s（循环入口）";
            if (il[186] != 0x28) return "G9236 形态漂移：结尾段不是 call（TaggedString 隐式转换）";
            if (il[AnchorIlBytes - 1] != 0x2A) return "G9236 形态漂移：结尾不是 ret";
            return null;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数；owner 与 ownerFullName 都为 null 时只按成员名计数。
        
        private static int CountRefs(MethodBase host, Type owner, string member, string ownerFullName)
        {
            if (host == null) return -1;
            byte[] il = IlBytes(host);
            if (il == null) return -1;
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = host.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (host.IsGenericMethod) _methodArgs = host.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(host, null, out _body) || _body == null || _body.Instructions == null) return -1;
            int n = 0;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F && _ins.OpCode != 0x73 && _ins.OpCode != 0x7B && _ins.OpCode != 0x7C
                    && _ins.OpCode != 0x7D && _ins.OpCode != 0x7E && _ins.OpCode != 0x7F && _ins.OpCode != 0x80) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MemberInfo m = _member;
                if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (owner != null)
                {
                    if (dt == owner) { n++; continue; }
                    if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
                    continue;
                }
                if (ownerFullName == null) { n++; continue; }
                string full = dt.IsGenericType ? dt.GetGenericTypeDefinition().FullName : dt.FullName;
                if (full == ownerFullName) n++;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9236", e); return null; }
        }

        // mdStatic=False ⇒ 实例方法，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(Alert_DangerousActivity __instance, ref TaggedString __result, out PendingState __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = null;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (highActivityField == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                List<Thing> list = highActivityField.GetValue(__instance) as List<Thing>;
                if (list == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                ulong key;
                int gate = TryFingerprint(list, out key);
                if (gate == 1) { gatedNullThing++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (gate == 2) { gatedNullComp++; if (meter) ModuleProbe.Miss(Slot); return true; }

                CachedState st;
                if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == key)
                {
                    hits++;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        // 影子校验：真跑一次原版，Postfix 逐字比对；本次返回的仍是原版结果。
                        __state = new PendingState { Instance = __instance, Key = key, Shadow = true };
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    if (meter) ModuleProbe.Hit(Slot);
                    __result = st.Result;
                    return false;
                }

                __state = new PendingState { Instance = __instance, Key = key, Shadow = false };
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9236", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写 __result、不写宿主状态。
        private static void Postfix(Alert_DangerousActivity __instance, ref TaggedString __result, PendingState __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == null) return;
            try
            {
                if (__instance == null || !ReferenceEquals(__state.Instance, __instance)) return;

                if (__state.Shadow)
                {
                    shadowChecks++;
                    CachedState st;
                    if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == __state.Key
                        && !string.Equals(st.Result.RawText, __result.RawText, StringComparison.Ordinal))
                    {
                        // 键相同却串不同 ⇒ 键不完备，当场作废该条记忆（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result.RawText == null) return; // 默认 TaggedString 整串为空，不得记账
                CachedState entry = Memo.GetOrCreateValue(__instance);
                entry.Key = __state.Key;
                entry.Result = __result;
                entry.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9236", e);
                fallbacks++;
            }
        }

        /// <summary>64 位指纹：把方法体读过的可变态逐个原位重读后折进来（FNV-1a）。
        /// 返回 0 = 键可算；1 = 列表含 null 元素；2 = 某元素取不到 CompActivity。
        /// 后两种情形原版都会抛错，交回 Prefix 放行原版。</summary>
        private static int TryFingerprint(List<Thing> list, out ulong key)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, memoEpoch);
            h = Mix(h, list.Count);
            object lang = LanguageDatabase.activeLanguage;
            h = Mix(h, lang == null ? 0 : RuntimeHelpers.GetHashCode(lang));
            h = Mix(h, Prefs.DevMode ? 1 : 0);
            for (int i = 0; i < list.Count; i++)
            {
                Thing thing = list[i];
                if (thing == null) { key = h; return 1; }
                h = Mix(h, thing.thingIDNumber);
                // 标签整串：输出每行的第一个决定量（虚属性按子类实际 override 取值）。
                h = Mix(h, thing.LabelNoParenthesisCap);
                CompActivity comp = ThingCompUtility.TryGetComp<CompActivity>(thing);
                if (comp == null) { key = h; return 2; }
                // 活动值浮点本身：细于百分比取整串，只可能多未命中、绝不误命中。
                h = Mix(h, comp.ActivityLevel.GetHashCode());
            }
            key = h;
            return 0;
        }

        private static ulong Mix(ulong h, int v)
        {
            h ^= (ulong)(uint)v;
            return h * 1099511628211UL;
        }

        private static ulong Mix(ulong h, string s)
        {
            if (s == null) return Mix(h, -1);
            h = Mix(h, s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                h ^= s[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        public static void Clear()
        {
            calls = hits = misses = stores = fallbacks = 0;
            gatedNullThing = gatedNullComp = shadowChecks = shadowMismatches = 0;
            memoEpoch++;   // 旧记忆整体作废（键含 epoch）；pending已改__state逐调用传递,无静态槽可清
        }

        public static string Report()
        {
            return "G9236 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜空元素跳过=" + gatedNullThing + "｜无活动组件跳过=" + gatedNullComp
                 + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                 + "｜异常回落=" + fallbacks;
        }
    }
}
