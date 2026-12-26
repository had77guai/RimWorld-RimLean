// ============================================================================
// G9106 · 区域检视文本的标签缓存与整串记忆

//   簇 VC-RH-VERSE_STRING_FORMAT_TOSTRING · 频率 HOT_FRAME

//














//   等价源码： 返回「翻译 Size 后首字母大写」+ ": " + 单元格数
//

//   · 每次调用都重做一次 Translate（语言字典查找）与 CapitalizeFirst，
//     再跑一遍插值处理器：AppendFormatted<int> 格式化计数、ToStringAndClear 分配最终串。
//   · get_CellCount 本身便宜（List<IntVec3>.Count），但它决定结果串的内容。

//     它只读 __instance 的 CellCount ⇒ 结果串是 (当前语言, CellCount) 的纯函数，缓存键按此设计。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 接管方法体（写 __result 并返回 false）：
//     ① 标签缓存：Translate("Size") + CapitalizeFirst 的结果按「当前语言对象引用」缓存，
//        语言一变即重算并作废整串记忆（与工程内既有语言失效惯例同款）。
//     ② 整串记忆：单条记忆 (标签引用, CellCount) → 结果串；命中即把同一个串交出去，
//        零翻译、零格式化、零分配。
//   状态只写在静态字段里：不写宿主、不碰 Rand、不加锁、不跨线程（Gate.CanUse 已含主线程判定）。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 标签取 CapitalizeFirst().ToString()：当前版本的 ToString() 就是 get_RawText（保留富文本标签）。

//     会剥掉标签、改变可见文本，与原版不同。
//   · 计数用 __instance.CellCount：当前版本的 get_CellCount 非虚（mdVirtual=False），原版也是非虚 call，
//     故 C# 成员访问复现的是同一个调用；Validate 另硬校验它仍非虚。
//   · 计数格式化与原版一致：AppendFormatted<int> 走 IFormattable.ToString(null, null)，
//     等价于 int.ToString()（同一 CurrentCulture 数字格式）。
//   · 记忆键完备性来自上面的 IL 实读：方法体除 CellCount 外不读 __instance 任何状态，
//     故同一 (语言, 计数) 必然产出同一串；键不全时最多退化成不命中重算，不会给出错串。
//   · 前缀内任何异常一律 return true，交还原版执行（__result 由原版覆盖）。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────

//   虚方法 / CellCount 存在·实例·非虚 / activeLanguage 字段静态且类型为 Verse.LoadedLanguage /


// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9106", "区域检视文本的标签缓存与整串记忆", 1, HostGen.V17)]
    public static class G9106
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（581）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 580;
        public const string ContractId = "G9106.Zone.inspect-string-memo.v1";
        public const string ContractDescription =
            "承载 Verse.Zone::GetInspectString@0x060018F4（当前版本 codeSize=67 / 21 条指令 / 实例虚方法）。\n"
            + "改什么：区域检视面板每次刷新都在重算这条文本——每次都要查一遍语言字典取标签、做首字母大写，"
            + "再跑一遍插值处理器把单元格数格式化成新串；而方法体其实只用到区域的单元格数。\n"
            + "怎么走：前缀接管方法体，把标签按当前语言对象引用缓存，把整串按(标签, 单元格数)做单条记忆；"
            + "命中即交回同一个串，零翻译、零格式化、零分配；语言一变即重算并作废旧记忆。\n"
            + "严格等价：标签取 ToString（保留富文本标签，不用会剥标签的隐式转换）；"
            + "计数走非虚的 CellCount（与原版同一条非虚调用）；计数格式化与原版同 CurrentCulture 数字格式；"
            + "记忆键由 IL 实读证明完备，键不全时最多退化成重算，不会给出错串。\n"
            + "安全阀：方法体长度、局部变量类型、异常处理块数、指令字节形态、成员引用计数、"
            + "CellCount 非虚性、语言字段形态任一条不符即不挂载；前缀内任何异常一律放行原版。";

        
        private const int AnchorIlBytes = 67;
        private const int AnchorHandlerCtorCalls = 1;
        private const int AnchorTranslateCalls = 1;
        private const int AnchorCapitalizeFirstCalls = 1;
        private const int AnchorAppendFormattedCalls = 2;
        private const int AnchorAppendLiteralCalls = 1;
        private const int AnchorCellCountCalls = 1;
        private const int AnchorToStringAndClearCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo activeLanguageField;
        private static bool resolved;

        private static long calls, hits, memoMisses, labelRebuilds, fallbacks;

        // 标签缓存：键 = 当前语言对象引用（语言切换即失效）
        private static object cachedLanguage;
        private static string cachedLabel;
        private static bool labelReady;
        // 整串记忆：键 = (标签引用, 单元格数)
        private static string memoLabel;
        private static int memoCount = int.MinValue;
        private static string memoResult;
        private static bool memoReady;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Zone), "GetInspectString", Type.EmptyTypes);
                activeLanguageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9106", e);
                targetMethod = null;
                activeLanguageField = null;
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
            MethodInfo pre = typeof(G9106).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9106 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9106 原 Verse.Zone::GetInspectString() 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.Zone")
                return "G9106 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9106 锚点不是方法";
            if (mi.IsStatic)
                return "G9106 锚点应为实例方法（当前版本 mdStatic=False），须用 __instance 绑定，不得按静态方法绑 __0";
            if (mi.ReturnType != typeof(string)) return "G9106 锚点返回类型异常（应为 string）";
            if (mi.GetParameters().Length != 0) return "G9106 锚点形参形态异常（应为 0 个形参）";
            if (!mi.IsVirtual) return "G9106 锚点应为虚方法（当前版本 mdVirtual=True）";

            // CellCount 必须仍是非虚属性：原版对它是非虚 call，C# 只有属性非虚时才复现同一条调用。
            PropertyInfo pCount = typeof(Zone).GetProperty("CellCount", BindingFlags.Public | BindingFlags.Instance);
            if (pCount == null) return "G9106 Verse.Zone::CellCount 属性缺失";
            MethodInfo mCount = pCount.GetGetMethod();
            if (mCount == null) return "G9106 Verse.Zone::CellCount 取值器缺失";
            if (mCount.IsStatic) return "G9106 CellCount 极性异常（应为实例属性）";
            if (mCount.IsVirtual)
                return "G9106 CellCount 已变为虚方法：原版的非虚 call 无法用 C# 成员访问复现，须改非虚委托";

            // 语言失效源：整串记忆的键依赖它，形态一变即不挂载。
            if (activeLanguageField == null) return "G9106 反射成员 Verse.LanguageDatabase::activeLanguage 缺失";
            if (!activeLanguageField.IsStatic) return "G9106 activeLanguage 极性异常（应为静态字段）";
            if (activeLanguageField.FieldType.FullName != "Verse.LoadedLanguage")
                return "G9106 activeLanguage 类型异常：" + activeLanguageField.FieldType.FullName;

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9106 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9106 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != 2)
                return "G9106 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求2";
            if (locals[0].LocalType != typeof(DefaultInterpolatedStringHandler))
                return "G9106 局部变量0应为 DefaultInterpolatedStringHandler";
            if (locals[1].LocalType != typeof(TaggedString))
                return "G9106 局部变量1应为 TaggedString";

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs != null && ehs.Count != 0)
                return "G9106 锚点异常处理块数=" + ehs.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(DefaultInterpolatedStringHandler), ".ctor", AnchorHandlerCtorCalls, "Handler..ctor")
                ?? CheckRefs(t, typeof(Translator), "Translate", AnchorTranslateCalls, "Translator.Translate")
                ?? CheckRefs(t, typeof(TaggedString), "CapitalizeFirst", AnchorCapitalizeFirstCalls, "TaggedString.CapitalizeFirst")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "AppendFormatted", AnchorAppendFormattedCalls, "Handler.AppendFormatted")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "AppendLiteral", AnchorAppendLiteralCalls, "Handler.AppendLiteral")
                ?? CheckRefs(t, typeof(Zone), "get_CellCount", AnchorCellCountCalls, "Zone.get_CellCount")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "ToStringAndClear", AnchorToStringAndClearCalls, "Handler.ToStringAndClear");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9106).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9106 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Zone) || pp[1].ParameterType != typeof(string).MakeByRefType())
                return "G9106 Prefix 形参形态异常（要求 Zone __instance, ref string __result）";
            return null;
        }

        // 当前版本 mdStatic=False => 实例方法，用 __instance 绑定（绝不用 __0）；__result 由本前缀在接管时写入。
        private static bool Prefix(Zone __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                object lang = LanguageDatabase.activeLanguage;
                if (!labelReady || !ReferenceEquals(lang, cachedLanguage))
                {
                    cachedLabel = Translator.Translate("Size").CapitalizeFirst().ToString();
                    cachedLanguage = lang;
                    labelReady = true;
                    memoReady = false;               // 语言变了，旧整串作废
                    labelRebuilds++;
                }

                int count = __instance.CellCount;     // 非虚属性（当前版本 mdVirtual=False）
                if (memoReady && count == memoCount && ReferenceEquals(cachedLabel, memoLabel))
                {
                    __result = memoResult;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }

                string s = string.Concat(cachedLabel, ": ", count.ToString());
                memoLabel = cachedLabel;
                memoCount = count;
                memoResult = s;
                memoReady = true;
                __result = s;
                if (meter) ModuleProbe.Hit(Slot);
                memoMisses++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9106", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static void Clear()
        {
            calls = hits = memoMisses = labelRebuilds = fallbacks = 0;
            cachedLanguage = null;
            cachedLabel = null;
            labelReady = false;
            memoLabel = null;
            memoCount = int.MinValue;
            memoResult = null;
            memoReady = false;
        }

        public static string Report()
        {
            return "G9106 进入=" + calls + "｜记忆命中=" + hits + "｜重算=" + memoMisses
                 + "｜标签重建=" + labelRebuilds + "｜异常回落=" + fallbacks;
        }

        // 当前版本结构锚：把 21 条指令的关键字节逐位钉死（索引全部来自当前版本 dump）。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9106 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x12 || il[1] != 0x00) return "G9106 形态漂移：开头不是 ldloca.s 0";
            if (il[2] != 0x18 || il[3] != 0x18) return "G9106 形态漂移：不是 ldc.i4.2 + ldc.i4.2";
            if (il[4] != 0x28) return "G9106 形态漂移：插值处理器构造不是 call";
            if (il[9] != 0x12 || il[10] != 0x00) return "G9106 形态漂移：第二段不是 ldloca.s 0";
            if (il[11] != 0x72) return "G9106 形态漂移：标签键不是 ldstr";
            if (il[16] != 0x28) return "G9106 形态漂移：翻译不是 call";
            if (il[21] != 0x0B) return "G9106 形态漂移：翻译结果不是 stloc.1";
            if (il[22] != 0x12 || il[23] != 0x01) return "G9106 形态漂移：首字母大写不是 ldloca.s 1";
            if (il[24] != 0x28) return "G9106 形态漂移：首字母大写不是 call";
            if (il[29] != 0x28) return "G9106 形态漂移：标签不是 AppendFormatted";
            if (il[34] != 0x12 || il[35] != 0x00) return "G9106 形态漂移：分隔符前不是 ldloca.s 0";
            if (il[36] != 0x72) return "G9106 形态漂移：分隔符不是 ldstr";
            if (il[41] != 0x28) return "G9106 形态漂移：分隔符不是 AppendLiteral";
            if (il[46] != 0x12 || il[47] != 0x00) return "G9106 形态漂移：计数前不是 ldloca.s 0";
            if (il[48] != 0x02) return "G9106 形态漂移：计数不是 ldarg.0";
            if (il[49] != 0x28) return "G9106 形态漂移：单元格数不是 call";
            if (il[54] != 0x28) return "G9106 形态漂移：计数不是 AppendFormatted";
            if (il[59] != 0x12 || il[60] != 0x00) return "G9106 形态漂移：收尾前不是 ldloca.s 0";
            if (il[61] != 0x28) return "G9106 形态漂移：收尾不是 ToStringAndClear";
            if (il[66] != 0x2A) return "G9106 形态漂移：结尾不是 ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9106 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9106", e); return null; }
        }
    }
}
