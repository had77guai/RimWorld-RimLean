// ============================================================================
// G9318 · 着色器元数据浮点字面量解析：栈上直读，免去 TrimEnd 的 char[] 与临时串
//   S1_P133（Tier_S1_Fast）· 原批 Batch_10 [159/170] · 频率 ON_DEMAND


//






//     ⇒ 原实现 =
//        float.Parse(value.TrimEnd(new[]{'f','F','u','U'}),
//                    (NumberStyles)167, CultureInfo.InvariantCulture)
//     · 4 个字符由该字段的 FieldRVA 初值字节实读：66 00 46 00 75 00 55 00 => f F u U
//     · 167 = AllowLeadingWhite|AllowTrailingWhite|AllowLeadingSign|AllowDecimalPoint|AllowThousands
//       （不含 AllowExponent：故 "1e3" 在原版必然解析失败，这正是本模块自校准的判别点）


//   ⚠ 程序集里另有同名重载，但不在此类型：Waylith.Graphics.Meshes.ObjMeshLoader::ParseFloat(

//     ⇒ 仍逐个核签名与 IL 结构，绝不按方法名假定单一重载。
//
// ---- 成本本体 --------------------------------------------------------------
//   每次调用都 new 一个 char[4]（newarr + InitializeArray）+ TrimEnd 再复制一份新串，
//   随后 Single::Parse 只读这份副本。两笔分配都是纯中间物，解析结果不依赖它们。
//
// ---- 做法（严格等价）--------------------------------------------------------
//   Prefix 直接在原文的 ReadOnlySpan<char> 上 TrimEnd(字符集)，再调


//       都是「剔除尾部连续出现的、属于该字符集合的字符」；Validate 里对多个样本逐字比较两者结果。

//
// ---- 安全阀 ----------------------------------------------------------------
//   · value 为 null：原版在 TrimEnd 处抛 NullReferenceException，本模块交还原版以保留同一异常。
//   · 去掉空白与后缀后为空串：原版随后 Parse 抛 FormatException，同样交还原版。
//   · 解析抛任何异常：交还原版（原版会抛同样的异常，不吞不掉）。
//   · State 不可用 / 目标解析失败：直接放行。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9318", "着色器元数据浮点字面量解析：栈上直读免去临时字符串", 1, HostGen.V17)]
    public static class G9318
    {
        public static ModuleState State;
        private const int Slot = 682;

        public const string ContractId =
            "G9318.VC-W4-SHADER_METADATA_REGEX_PARSING.parsefloat-span.v1";

        public const string ContractDescription =
            "承载  ExactKey: Waylith::Waylith.Rendering.ShaderMetadataParser::ParseFloat(string)@0x06000F22"
            + "（当前版本实读：静态 / 39 字节 / 11 条指令 / maxstack 8）。"
            + "消除的成本：每次调用 new char[]{'f','F','u','U'} 一次 + String::TrimEnd 复制一份新串，"
            + "随后 Single::Parse 只读这份副本，两笔都是纯中间物。"
            + "做法：Harmony Prefix 在原文 ReadOnlySpan<char> 上做 TrimEnd(字符集)，再调用"
            + " Single::Parse(ReadOnlySpan<char>, 同款 NumberStyles, 同款 CultureInfo)，零堆分配。"
            + "行为严格等价依据：TrimEnd 语义同为剔除尾部属于该集合的连续字符（Validate 逐样本比对两实现结果）；"
            + "同一 style(167) 同一 culture(InvariantCulture) 走同一底层解析器，数值逐位相同。"
            + "安全阀：value 为 null、去后缀后为空、解析抛异常、State 不可用 => 一律交还原版执行。"
            + "触发条件：ShaderMetadataParser 解析 @default 浮点字面量时（经由 TryParseDefaultLiteral）。";

        // ── 当前版本实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转阻断）──
        private const int TargetCodeSize = 39;
        private const int TargetInsns = 11;
        private const int TargetTrimEndCalls = 1;
        private const int TargetParseCalls = 1;
        private const int TargetInvariantCultureCalls = 1;
        private const int TargetInitializeArrayCalls = 1;
        private const int TargetNewarr = 1;
        private const int TargetOverloads = 1;

        // 当前版本实读：TrimEnd 的字符集来自 FieldRVA 初值 66 00 46 00 75 00 55 00。
        private const string FloatSuffixChars = "fFuU";

        
        private const NumberStyles ParseStyle =
            NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign
            | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands;

        private static Type parserType;
        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long passthru;
        private static long guardedFallbacks;
        private static long validateNegCtlExceptions; // Validate 预期负对照专用计数：与 Probe 运行期异常槽彻底隔离

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在调用路径上重试反射
            try
            {
                parserType = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
                if (parserType == null) return;
                targetMethod = FindTarget(parserType);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9318 解析失败/" + Gate.Desc(ex);
            }
        }

        
        // 逐个核 STATIC 极性、形参类型、返回类型与 IL 结构，歧义一律不认。
        private static MethodInfo FindTarget(Type t)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != "ParseFloat") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 1) continue;
                if (p[0].ParameterType != typeof(string)) continue;
                if (m.ReturnType != typeof(float)) continue;
                if (!m.IsStatic) continue;
                // 判别式：目标重载在方法体里 TrimEnd 一次；另一个重载没有 TrimEnd。
                if (S062IlScan.CountCall(m, "TrimEnd", "String") != 1) continue;
                if (found != null) return null; // 重载歧义：不猜
                found = m;
            }
            return found;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 本模块不带 [HarmonyPatch] 类级目标，必须自己给出安装入口（Core 安装序第一条）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9318), "Prefix",
                new Type[] { typeof(string), typeof(float).MakeByRefType() });
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        // 形参名必须与宿主逐字一致（value）：补丁框架对普通形参只按名字绑定。
        private static bool Prefix(string value, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (value == null) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; }      // 原版将在 TrimEnd 抛 NRE，交还它以保留同一异常
            if (!HasContent(value)) { passthru++; if (meter) ModuleProbe.Miss(Slot); return true; } // 去空白与后缀后为空：原版随后 Parse 抛 FormatException
            try
            {
                __result = ParseFast(value);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9318", e);
                guardedFallbacks++;
                return true; // 解析异常（Format/Overflow）交还原版：原版会抛同样的异常，不吞不掉
            }
        }

        private static bool HasContent(string value)
        {
            return value.AsSpan().TrimEnd(FloatSuffixChars.AsSpan()).Length != 0;
        }

        private static float ParseFast(string value)
        {
            ReadOnlySpan<char> trimmed = value.AsSpan().TrimEnd(FloatSuffixChars.AsSpan());
            return float.Parse(trimmed, ParseStyle, CultureInfo.InvariantCulture);
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9318 仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (parserType == null)
                return "G9318 目标类型缺失：Waylith.Rendering.ShaderMetadataParser";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9318 目标方法缺失或重载歧义：ParseFloat(string)";
            if (t.DeclaringType != parserType)
                return "G9318 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9318 目标极性错误：当前版本实读为静态方法（mdStatic=True）";
            if (t.ReturnType != typeof(float))
                return "G9318 目标返回类型异常：" + t.ReturnType.FullName + "，当前版本实读 Single";

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1)
                return "G9318 目标形参数=" + ps.Length + "，当前版本实读 1";
            if (ps[0].ParameterType != typeof(string))
                return "G9318 形参0 类型异常：" + ps[0].ParameterType + "，当前版本实读 System.String";
            if (ps[0].Name != "value")
                return "G9318 形参0 名字异常：" + ps[0].Name + "，当前版本实读 value（补丁按名字绑定，不符即静默不挂）";

            // ── 同名重载陷阱：程序集里另有同名 ParseFloat（在别的类型上），必须逐个核、不按方法名假定 ──
            MethodInfo[] all = parserType.GetMethods(BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            int named = 0;
            MethodInfo other = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "ParseFloat") continue;
                named++;
                if (!object.ReferenceEquals(all[i], t)) other = all[i];
            }
            
            // Waylith.Graphics.Meshes.ObjMeshLoader::ParseFloat(ReadOnlySpan<char>)，不属本类型。
            if (named != TargetOverloads)
                return "G9318 锚点：本类型同名 ParseFloat 重载数=" + named + "，当前版本实读 " + TargetOverloads;
            if (other != null)
                return "G9318 锚点：出现第二个 ParseFloat 重载（" + other + "），同名绑定可能被骗过，须重核";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9318 锚点：ParseFloat codeSize=" + cs + "，当前版本实读 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9318 锚点：ParseFloat 指令数=" + ins + "，当前版本实读 " + TargetInsns;
            int trim = S062IlScan.CountCall(t, "TrimEnd", "String");
            if (trim != TargetTrimEndCalls)
                return "G9318 锚点：String::TrimEnd=" + trim + "，当前版本实读 " + TargetTrimEndCalls;
            int parse = S062IlScan.CountCall(t, "Parse", "Single");
            if (parse != TargetParseCalls)
                return "G9318 锚点：Single::Parse=" + parse + "，当前版本实读 " + TargetParseCalls;
            int inv = S062IlScan.CountCall(t, "get_InvariantCulture", "CultureInfo");
            if (inv != TargetInvariantCultureCalls)
                return "G9318 锚点：CultureInfo::get_InvariantCulture=" + inv + "，当前版本实读 " + TargetInvariantCultureCalls
                     + "（若为 0，说明当前版本 culture 已不是 InvariantCulture，本模块的等价依据失效）";
            int init = S062IlScan.CountCall(t, "InitializeArray", "RuntimeHelpers");
            if (init != TargetInitializeArrayCalls)
                return "G9318 锚点：RuntimeHelpers::InitializeArray=" + init + "，当前版本实读 " + TargetInitializeArrayCalls;
            int na = S062IlScan.CountOp(t, "newarr");
            if (na != TargetNewarr)
                return "G9318 锚点：newarr=" + na + "，当前版本实读 " + TargetNewarr;

            MethodInfo pre = AccessTools.Method(typeof(G9318), "Prefix",
                new Type[] { typeof(string), typeof(float).MakeByRefType() });
            if (pre == null || !pre.IsStatic)
                return "G9318 Prefix 方法签名异常：要求 static bool Prefix(string, ref float)";
            // D0S45 类别4：Harmony 对普通形参按名字绑定，Prefix 形参名须逐字核（原仅按类型查收）。
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "value" || pp[1].Name != "__result")
                return "G9318 Prefix 形参名漂移（期望 value/__result，实得 "
                     + (pp.Length > 0 ? pp[0].Name : "(无)") + "/" + (pp.Length > 1 ? pp[1].Name : "(无)")
                     + "）：Harmony 按名绑定，不符即静默不挂";

            // ── 负对照：判据必须能 fail，否则是恒真闸 ─────────────────────────
            if (AccessTools.Method(parserType, "ParseFloatX", new Type[] { typeof(string) }) != null)
                return "G9318 负对照失守：编造方法 ParseFloatX 竟然存在（判据空转）";

            
            //    曾经这里有一条 `if ((int)ParseStyle != TargetStyleValue) return ...` 的常量对照，
            //    但两边都是编译期常量 ⇒ 条件恒假 ⇒ 编译器判 return 不可达（CS0162）。它是真死代码，已删；
            //    同一不变式改由下面的行为判别覆盖："1,000" 必须解析成功（AllowThousands 在场）、
            //    "1e3" 必须解析失败（不含 AllowExponent）、"  -3  " 必成功（含前导符号与两侧空白）。
            string[] samples = new string[] { "1.5f", "2F", "3u", "4U", "f", "", "  7.5  ", "1,000f", "-0.25F" };
            char[] suffixArray = new char[] { 'f', 'F', 'u', 'U' };
            for (int i = 0; i < samples.Length; i++)
            {
                string oldWay = samples[i].TrimEnd(suffixArray);
                string newWay = samples[i].AsSpan().TrimEnd(FloatSuffixChars.AsSpan()).ToString();
                if (oldWay != newWay)
                    return "G9318 自校准失败：TrimEnd 不等价于样本 \"" + samples[i] + "\"（原 \"" + oldWay + "\" 新 \"" + newWay + "\"）";
            }

            if (ParseFast("12.5f") != 12.5f)
                return "G9318 自校准失败：\"12.5f\" 解析值异常";
            if (ParseFast("  -3  ") != -3f)
                return "G9318 自校准失败：\"  -3  \" 解析值异常";
            if (ParseFast("1,000") != 1000f)
                return "G9318 自校准失败：\"1,000\" 未按 AllowThousands 解析";
            bool exponentThrows = false;
            try { ParseFast("1e3"); }
            catch (Exception) { validateNegCtlExceptions++; exponentThrows = true; } // ★预期负对照（"1e3" 必抛 FormatException）：只记本模块计数，绝不写 Probe 运行期异常槽，否则主行异常计数恒为 1
            if (!exponentThrows)
                return "G9318 自校准失败：当前版本 style 不含 AllowExponent，\"1e3\" 必须解析失败";
            return null;
        }

        public static string Report()
        {
            return "G9318 命中=" + hits + "｜放行=" + passthru + "｜故障回落=" + guardedFallbacks + "｜负对照异常=" + validateNegCtlExceptions;
        }
    }
}
