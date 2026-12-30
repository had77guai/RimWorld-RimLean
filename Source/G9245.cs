// ============================================================================
// G9245 · 生物铁收割机检视文本的整串记忆


//   频率/簇   : ON_DEMAND / VC-RH-BUILDING_ZONE_INSPECT_STRING
//



//   签名 blob 20 00 0E ⇒ HASTHIS · 0 参数 · ELEMENT_TYPE_STRING


//   成员引用计数（当前程序集实读，按解析后的名字去重计数）：
//     ThingWithComps::GetInspectString ×1 · StringBuilder::Append ×4 · StringBuilder::get_Length ×1
//     StringBuilder::AppendLine ×1 · StringBuilder::ToString ×1 · Translator::Translate ×2
//     TaggedString::op_Implicit ×1 · DefaultInterpolatedStringHandler::.ctor ×2 · AppendLiteral ×5
//     AppendFormatted<float> ×1 · ToStringAndClear ×2 · FIELD containedBioferrite ×1
//     Building_BioferriteHarvester::get_BioferritePerDay ×1 · Single::ToString ×1
//   可访问性实读：containedBioferrite = public 字段；get_BioferritePerDay = private 属性
//     （本模块走反射解析）。
//
// ── 成本本体（按当前 IL 记账）──────────────────────────────────────────────────
//   每次调用都新建 StringBuilder、拼父类文本，再跑两组插值处理器（含 "F2" 数字格式化）、
//   两次翻译查表、四次 Append、一次 AppendLine 与最终 ToString。重复请求同一台收割机
//   且状态未变时，这一整段都可省。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 记忆 / Postfix 只读记录：
//     ① Prefix 先取父类文本，再用 (父类文本, 含量, 每日产量, 语言) 算 64 位指纹；
//     ② 命中 ⇒ 交出上次的整串并返回 false，跳过整个方法体；
//     ③ 未命中 ⇒ 返回 true 让原版跑，Postfix 只读记账，不碰 __result。
//   记忆容器 ConditionalWeakTable<Building_BioferriteHarvester, CachedState>，随 GC 回收。
//

//   当前实读 base 链：ThingWithComps::GetInspectString（65B/27 条）里调
//   Thing::GetInspectString（18B/6 条）与 ThingWithComps::InspectStringPartsFromComps（185B/70 条），
//   后者遍历 comps 并逐组件调各自的 GetInspectString（开放多态集合）。要安全记忆 base 段，
//   键必须覆盖 comps 列表与每个组件的检视文本状态，而那正是成本来源本身（鸡生蛋）。
//   故 base 文本并入整串指纹：命中路径仍调用 base 一次（与原版同量），收益统计只计非 base 段。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 当前方法体除父类文本外只读四个可变态：StringBuilder 长度（由父类文本长度决定）、
//     containedBioferrite、BioferritePerDay、两条翻译（依赖当前语言）。四类全部进键，
//     且都是「原位重读同一成员」⇒ 键相同则取值相同 ⇒ 输出串必然相同。

//   · 异常一律 return true 交还原版；每 32 次命中做一次影子校验，不一致即作废该条记忆。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────

//   base 方法存在且为实例方法 / 私有 getter 存在且为实例属性 / codeSize / 异常块数 /
//   局部变量数 / 关键成员引用计数 / 方法体首尾字节形态 / Prefix·Postfix 签名。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9245", "生物铁收割机检视文本的整串记忆", 1, HostGen.V17)]
    public static class G9245
    {
        public static ModuleState State;
        private const int Slot = 765;
        public const string ContractId = "G9245.Building_BioferriteHarvester.inspect-string-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.Building_BioferriteHarvester::GetInspectString@0x0600AC28（当前 codeSize=243 / 75 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：收割机的检视面板每次刷新都重拼整串文本——新建 StringBuilder、拼父类文本、两组插值处理器（含 F2 数字格式化）、"
            + "两次翻译查表、四次 Append、一次 AppendLine、最终 ToString。\n"
            + "怎么走：前缀先取父类文本，再用 (父类文本, 含量, 每日产量, 语言) 算 64 位指纹；命中就交出上次的整串并跳过整个方法体，"
            + "未命中则让原版跑、由后置补丁只读记账；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：方法体除父类文本外只读四个可变态（StringBuilder 长度、含量、每日产量、两条翻译），全部进键且都是原位重读，"
            + "键相同则输出必然相同；方法体内无随机数、无存档写、无静态可变状态写入。\n"
            + "安全阀：方法体长度、异常块数、局部变量数、关键成员引用计数、首尾字节形态、私有成员极性、"
            + "base 方法形态任一条不符即不挂载；任何异常一律放行原版；每 32 次命中做一次影子校验，不一致即作废该条记忆。";

        
        private const int AnchorIlBytes = 243;
        private const int AnchorEhClauses = 0;
        private const int AnchorLocals = 4;
        private const int AnchorBaseCalls = 1;
        private const int AnchorSbAppendCalls = 4;
        private const int AnchorSbLengthCalls = 1;
        private const int AnchorSbAppendLineCalls = 1;
        private const int AnchorTranslateCalls = 2;
        private const int AnchorPerDayCalls = 1;
        private const int AnchorContainedReads = 1;
        private const int AnchorToStringAndClearCalls = 2;
        private const int AnchorHandlerCtorCalls = 2;
        private const int AnchorBaseIlBytes = 65;
        private const int ShadowEvery = 32;

        private static MethodInfo targetMethod;
        private static MethodInfo baseMethod;
        private static Func<ThingWithComps, string> baseInvoker;
        private static MethodInfo perDayGetter;
        private static bool resolved;

        private static long calls, hits, misses, stores, fallbacks, shadowChecks, shadowMismatches;
        private static int memoEpoch;

        // 防递归：即使 base 委托意外解析成虚调用，也不会再次进入本前缀。
        private static bool inBaseCall;

        private static bool hasPending;
        private static bool pendingShadow;
        private static Building_BioferriteHarvester pendingInstance;
        private static ulong pendingKey;

        private static readonly ConditionalWeakTable<Building_BioferriteHarvester, CachedState> Memo =
            new ConditionalWeakTable<Building_BioferriteHarvester, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public ulong Key;
            public string Result;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Building_BioferriteHarvester), "GetInspectString", Type.EmptyTypes);
                baseMethod = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes);
                perDayGetter = AccessTools.PropertyGetter(typeof(Building_BioferriteHarvester), "BioferritePerDay");
                if (baseMethod != null)
                    baseInvoker = (Func<ThingWithComps, string>)baseMethod.CreateDelegate(typeof(Func<ThingWithComps, string>));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9245", e);
                targetMethod = null;
                baseMethod = null;
                baseInvoker = null;
                perDayGetter = null;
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
            MethodInfo pre = typeof(G9245).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9245).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9245 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9245 原 Building_BioferriteHarvester::GetInspectString() 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Building_BioferriteHarvester")
                return "G9245 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9245 锚点不是方法";
            if (mi.IsStatic)
                return "G9245 锚点应为实例方法（当前 mdStatic=False），须用 __instance 绑定，不得按静态方法绑 __0";
            if (mi.ReturnType != typeof(string)) return "G9245 锚点返回类型异常（应为 string）";
            if (mi.GetParameters().Length != 0) return "G9245 锚点形参形态异常（应为 0 个形参）";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9245 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9245 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses) return "G9245 锚点异常处理块数=" + eh + "，要求" + AnchorEhClauses;

            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals) return "G9245 锚点局部变量数=" + locals + "，要求" + AnchorLocals;

            if (baseMethod == null) return "G9245 反射成员 ThingWithComps::GetInspectString 缺失";
            if (baseMethod.IsStatic) return "G9245 base 方法极性异常（应为实例方法）";
            if (baseMethod.ReturnType != typeof(string)) return "G9245 base 方法返回类型异常（应为 string）";
            if (baseInvoker == null) return "G9245 base 方法委托未建立";
            MethodBody baseBody = baseMethod.GetMethodBody();
            byte[] baseIl = baseBody == null ? null : baseBody.GetILAsByteArray();
            if (baseIl == null || baseIl.Length != AnchorBaseIlBytes)
                return "G9245 base 方法体长度=" + (baseIl == null ? -1 : baseIl.Length) + "，要求" + AnchorBaseIlBytes;

            if (perDayGetter == null) return "G9245 反射成员 Building_BioferriteHarvester::get_BioferritePerDay 缺失";
            if (perDayGetter.IsStatic) return "G9245 BioferritePerDay 极性异常（应为实例属性）";
            if (perDayGetter.ReturnType != typeof(float))
                return "G9245 BioferritePerDay 返回类型异常：" + perDayGetter.ReturnType.FullName;

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(ThingWithComps), "GetInspectString", AnchorBaseCalls, "ThingWithComps.GetInspectString")
                ?? CheckRefs(t, typeof(System.Text.StringBuilder), "Append", AnchorSbAppendCalls, "StringBuilder.Append")
                ?? CheckRefs(t, typeof(System.Text.StringBuilder), "get_Length", AnchorSbLengthCalls, "StringBuilder.get_Length")
                ?? CheckRefs(t, typeof(System.Text.StringBuilder), "AppendLine", AnchorSbAppendLineCalls, "StringBuilder.AppendLine")
                ?? CheckRefs(t, typeof(Translator), "Translate", AnchorTranslateCalls, "Translator.Translate")
                ?? CheckRefs(t, typeof(Building_BioferriteHarvester), "get_BioferritePerDay", AnchorPerDayCalls, "Building_BioferriteHarvester.get_BioferritePerDay")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "ToStringAndClear", AnchorToStringAndClearCalls, "Handler.ToStringAndClear")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), ".ctor", AnchorHandlerCtorCalls, "Handler..ctor");
            if (refErr != null) return refErr;

            int contained = CountFields(t, "containedBioferrite");
            if (contained != AnchorContainedReads)
                return "G9245 含量字段读取数漂移：containedBioferrite=" + contained + "，要求" + AnchorContainedReads;

            MethodInfo pre = typeof(G9245).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9245 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Building_BioferriteHarvester) || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9245 Prefix 形参形态异常（要求 Building_BioferriteHarvester __instance, ref string __result）";

            MethodInfo post = typeof(G9245).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9245 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 3 || qq[0].ParameterType != typeof(Building_BioferriteHarvester) || qq[1].ParameterType != typeof(string).MakeByRefType()
                || qq[2].Name != "__runOriginal" || qq[2].ParameterType != typeof(bool))
                return "G9245 Postfix 形参形态异常（要求 Building_BioferriteHarvester __instance, ref string __result, bool __runOriginal）";
            return null;
        }

        // 当前字节形态锚：只钉「结构位」，不钉具体 token。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9245 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x73) return "G9245 形态漂移：开头不是 newobj（StringBuilder 构造）";
            if (il[5] != 0x0A) return "G9245 形态漂移：构造结果不是 stloc.0";
            if (il[6] != 0x06 || il[7] != 0x02) return "G9245 形态漂移：不是 ldloc.0 + ldarg.0";
            if (il[8] != 0x28) return "G9245 形态漂移：父类文本不是 call（非虚）";
            if (il[13] != 0x6F) return "G9245 形态漂移：父类文本不是 callvirt Append";
            if (il[18] != 0x26) return "G9245 形态漂移：Append 结果未 pop";
            if (il[AnchorIlBytes - 1] != 0x2A) return "G9245 形态漂移：结尾不是 ret";
            if (il[AnchorIlBytes - 6] != 0x6F) return "G9245 形态漂移：结尾不是 callvirt（ToString）";
            if (il[AnchorIlBytes - 7] != 0x06) return "G9245 形态漂移：ToString 前不是 ldloc.0";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9245 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。</summary>
        
        private static int CountRefs(MethodBase host, Type owner, string member)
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
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
            }
            return n;
        }

        private static int CountFields(MethodBase host, string fieldName)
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
                if (_ins.OpCode != 0x7B && _ins.OpCode != 0x7C && _ins.OpCode != 0x7D && _ins.OpCode != 0x7E && _ins.OpCode != 0x7F && _ins.OpCode != 0x80) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                if (_member != null && _member.Name == fieldName) n++;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9245", e); return null; }
        }

        // 当前 mdStatic=False ⇒ 实例方法，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(Building_BioferriteHarvester __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            hasPending = false;
            pendingShadow = false;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                string baseText = BaseInspect(__instance);
                float contained = __instance.containedBioferrite;
                float perDay = PerDay(__instance);
                ulong key = Fingerprint(baseText, contained, perDay);

                CachedState st;
                if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == key)
                {
                    hits++;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        // 影子校验：真跑一次原版，Postfix 逐字比对；本次返回的仍是原版结果。
                        pendingInstance = __instance;
                        pendingKey = key;
                        pendingShadow = true;
                        hasPending = true;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = st.Result;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingInstance = __instance;
                pendingKey = key;
                hasPending = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9245", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写 __result、不写宿主状态。
        private static void Postfix(Building_BioferriteHarvester __instance, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!hasPending) return;
            hasPending = false;
            try
            {
                if (__instance == null || !ReferenceEquals(pendingInstance, __instance)) return;

                if (pendingShadow)
                {
                    pendingShadow = false;
                    shadowChecks++;
                    CachedState st;
                    if (Memo.TryGetValue(__instance, out st) && st.Ready && st.Key == pendingKey
                        && !string.Equals(st.Result, __result, StringComparison.Ordinal))
                    {
                        // 键相同却串不同 ⇒ 键不完备，当场作废该条记忆（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                CachedState entry = Memo.GetOrCreateValue(__instance);
                entry.Key = pendingKey;
                entry.Result = __result;
                entry.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9245", e);
                fallbacks++;
            }
        }

        private static string BaseInspect(Building_BioferriteHarvester b)
        {
            if (inBaseCall) return string.Empty;
            inBaseCall = true;
            try { return baseInvoker((ThingWithComps)b) ?? string.Empty; }
            finally { inBaseCall = false; }
        }

        private static float PerDay(Building_BioferriteHarvester b)
        {
            object v = perDayGetter.Invoke(b, null);
            return v is float ? (float)v : 0f;
        }

        /// <summary>64 位指纹：把方法体读过的可变态逐个原位重读后折进来（FNV-1a）。</summary>
        private static ulong Fingerprint(string baseText, float contained, float perDay)
        {
            ulong h = 14695981039346656037UL;
            h = Mix(h, memoEpoch);
            h = Mix(h, baseText);
            h = Mix(h, contained.GetHashCode());
            h = Mix(h, perDay.GetHashCode());
            object lang = LanguageDatabase.activeLanguage;
            h = Mix(h, lang == null ? 0 : RuntimeHelpers.GetHashCode(lang));
            return h;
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
            calls = hits = misses = stores = fallbacks = shadowChecks = shadowMismatches = 0;
            hasPending = false;
            pendingShadow = false;
            pendingInstance = null;
            pendingKey = 0UL;
            inBaseCall = false;
            memoEpoch++;   // 旧记忆整体作废（键含 epoch）
        }

        public static string Report()
        {
            return "G9245 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                 + "｜异常回落=" + fallbacks;
        }
    }
}
