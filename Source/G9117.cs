// ============================================================================
// G9117 · 日期读数缓存串重建的翻译前缀提升

//   场景：日期读数缓存重建 · 频率：冷启动一次性

//






//     ② fastHourStrings24h：Clear 后 for i in 0..23 → Add(i.ToString() + Translate("LetterHour"))
//     ③ fastHourStrings12h：Clear 后 for i in 0..23 →

//          i == 0 → 插值 "12 {suffix}"；i > 12 → "{i-12} {suffix}"；其余 → "{i} {suffix}"
//     ④ seasonsCached：Clear 后 for i in 0..Enum.GetValues(typeof(Season)).Length-1 →

//

//     · Assembly-CSharp::RimWorld.DateReadout::.cctor()             （类型初始化时一次）
//     · Assembly-CSharp::Verse.PlayDataLoader::ResetStaticDataPre() （静态数据复位时一次）
//

//   · Translate 的实参全是循环不变量：24h 循环里恒为 "LetterHour"；12h 循环里只有
//     "AM"/"PM" 两个值（由 i<12 二分）。逐次执行 = 24 + 12 + 12 = 48 次；
//     每次 Translate 内部走 TryTranslate → LoadedLanguage::TryGetTextFromKey（字典查找）。
//   · 三张缓存列表每轮都是 Clear 后整表重建，元素串是 24 + 24 + 季节数 个新串。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 完整接管 Reset（返回 false 跳过原体）：五段内容逐项照原逻辑写出，

//   不引入任何跨方法留存缓冲：每次调用都重新 Clear + Add，与原体同生命周期。
//
// ── 严格等价性（6 维零差异）──────────────────────────────────────────────────

//   · 24h：Add 的元素 = i.ToString() + 同一次 Translate 的结果；Translate 对同一 key

//     TryGetTextFromKey / DevMode / PseudoTranslated 等读操作，无状态写入、无日志调用）。
//   · 12h：suffix 仍是 TaggedString，插值表达式形态与原体一致（同一组 handler 重载）。
//   · 季节：Enum.GetValues 的长度、(Season)i 的取值与零值分支逐项相同。
//   · 零 Verse.Rand、零 Scribe、纯主线程；无池化引用外泄（只写宿主自己的三张表）。
//   · 前缀内任何异常一律 return true 交还原体；原体先 Clear 再重建，不会叠加脏数据。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且声明类型 DateReadout / 静态极性 / void 零形参 /

//   成员引用计数（Clear = Add = 表数、表读取数 = Clear + Add、Translate = 3、LabelCap = 1、

//   任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9117", "日期读数缓存串重建的翻译前缀提升", 1, HostGen.V17)]
    public static class G9117
    {
        public static ModuleState State;
        private const int Slot = 704;
        // ★ RimLean 探针：Slot=manifest 行号 705（Entered 入口 / guard 不成立记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。
        public const string ContractId = "G9117.DateReadout.reset-translate-hoist.v1";
        public const string ContractDescription = @"承载 RimWorld.DateReadout::Reset@0x0600C20F（当前静态方法 / codeSize=381 / 135 条指令）。
改什么：Reset 每轮把三个缓存串列表 Clear 后整表重建，而其中 Translate 的实参全是循环不变量
（24h 恒为 LetterHour，12h 只有 AM/PM），同一次调用里被执行 48 次，每次都要走一遍语言表字典查找。
怎么走：Prefix 完整接管该静态方法，五段内容逐项照原逻辑写出，只把三次循环不变量式的 Translate
提到循环外各调一次（48 降到 3），其余取值、顺序与插值形态一字不改。
严格等价：标量复位顺序与取值逐条相同；24h 元素即 i.ToString 拼同一次翻译结果；12h 的 suffix
仍是 TaggedString 且插值形态与原体一致；季节按 Enum.GetValues 长度逐项 LabelCap、零值写空串；
零 Rand、零 Scribe、纯主线程，且不引入任何跨方法留存缓冲（每次仍先 Clear 再 Add）。
安全阀：代际、静态极性、零形参、八字段极性、三表类型、方法体长度、局部变量数、异常块数、
成员引用计数与字面量锚任一条不符即不挂载；前缀内任何异常一律交还原体执行。";

        
        private const string HourKey = "LetterHour";
        private const string AmKey = "AM";
        private const string PmKey = "PM";

        
        private const int AnchorIlBytes = 381;
        private const int AnchorLocals = 10;

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static FieldInfo fDateString, fDay, fSeason, fQuadrum, fYear;
        private static FieldInfo fFast24, fFast12, fSeasons;
        // 标量复位值：按字段真实类型预装箱（枚举字段必须装箱成枚举值，SetValue 才认）。
        private static object vDay, vSeason, vQuadrum, vYear;
        private static bool resolved;

        private static long calls, taken, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                hostType = AccessTools.TypeByName("RimWorld.DateReadout");
                if (hostType == null) return;
                targetMethod = AccessTools.Method(hostType, "Reset", Type.EmptyTypes);
                fDateString = AccessTools.Field(hostType, "dateString");
                fDay = AccessTools.Field(hostType, "dateStringDay");
                fSeason = AccessTools.Field(hostType, "dateStringSeason");
                fQuadrum = AccessTools.Field(hostType, "dateStringQuadrum");
                fYear = AccessTools.Field(hostType, "dateStringYear");
                fFast24 = AccessTools.Field(hostType, "fastHourStrings24h");
                fFast12 = AccessTools.Field(hostType, "fastHourStrings12h");
                fSeasons = AccessTools.Field(hostType, "seasonsCached");
                vDay = BoxFor(fDay, -1);
                vSeason = BoxFor(fSeason, 0);
                vQuadrum = BoxFor(fQuadrum, 4);
                vYear = BoxFor(fYear, -1);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9117", e);
                targetMethod = null;
            }
        }

        private static object BoxFor(FieldInfo f, int raw)
        {
            if (f == null) return null;
            Type t = f.FieldType;
            if (t == typeof(string)) return null;
            if (t.IsEnum) return Enum.ToObject(t, raw);
            return Convert.ChangeType(raw, t);
        }

        private static FieldInfo[] ListFields()
        {
            return new FieldInfo[] { fFast24, fFast12, fSeasons };
        }

        private static FieldInfo[] ScalarFields()
        {
            return new FieldInfo[] { fDateString, fDay, fSeason, fQuadrum, fYear };
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 因此不需要也不写 [HarmonyPatch] 目标特性（Install 已显式指定补丁目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9117).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9117 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9117 原 RimWorld.DateReadout::Reset 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.DateReadout")
                return "G9117 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9117 锚点不是方法";
            if (!mi.IsStatic)
                return "G9117 锚点应为静态方法（当前 mdStatic=True），不得按实例靶绑 __instance";
            if (mi.ReturnType != typeof(void)) return "G9117 锚点返回类型异常（应为 void）";
            if (mi.GetParameters().Length != 0) return "G9117 锚点形参形态异常（要求零形参）";

            string fieldErr = CheckFields();
            if (fieldErr != null) return fieldErr;

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9117 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9117 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;
            if (body.LocalVariables == null || body.LocalVariables.Count != AnchorLocals)
                return "G9117 锚点局部变量数=" + (body.LocalVariables == null ? -1 : body.LocalVariables.Count) + "，要求" + AnchorLocals;
            if (body.ExceptionHandlingClauses != null && body.ExceptionHandlingClauses.Count != 0)
                return "G9117 锚点异常处理块数=" + body.ExceptionHandlingClauses.Count + "，要求 0";

            string refErr = CheckIlRefs(t, mi.Module);
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9117).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9117 Prefix 方法签名异常";
            if (pre.GetParameters().Length != 0)
                return "G9117 Prefix 形参形态异常（静态零形参靶，要求无参、不带 __instance）";
            return null;
        }

        private static string CheckFields()
        {
            FieldInfo[] scalars = ScalarFields();
            for (int i = 0; i < scalars.Length; i++)
            {
                if (scalars[i] == null) return "G9117 反射成员缺失：DateReadout 的日期标量字段";
                if (!scalars[i].IsStatic) return "G9117 字段极性异常（应为静态）：" + scalars[i].Name;
            }
            FieldInfo[] lists = ListFields();
            for (int i = 0; i < lists.Length; i++)
            {
                if (lists[i] == null) return "G9117 反射成员缺失：DateReadout 的缓存列表字段";
                if (!lists[i].IsStatic) return "G9117 字段极性异常（应为静态）：" + lists[i].Name;
                if (lists[i].FieldType != typeof(List<string>))
                    return "G9117 字段类型异常：" + lists[i].Name + "=" + lists[i].FieldType.FullName + "，要求 List<string>";
            }
            return null;
        }

        // ── IL 判据：全部由方法体自己数出来，再与「重建时依赖的结构」比对 ──────────
        private static string CheckIlRefs(MethodBase host, System.Reflection.Module module)
        {
            FieldInfo[] lists = ListFields();
            int clears = CountRefs(host, typeof(List<string>), "Clear");
            int adds = CountRefs(host, typeof(List<string>), "Add");
            int translates = CountRefs(host, typeof(Translator), "Translate");
            int labelCaps = CountRefs(host, typeof(SeasonUtility), "LabelCap");
            int getValues = CountRefs(host, typeof(Enum), "GetValues");
            int concats = CountRefs(host, typeof(string), "Concat");
            int intToStrings = CountRefs(host, typeof(int), "ToString");

            // 表读取数必须等于「清空 + 重建」的总次数：每读一次表都服务于一次 Clear 或一次 Add。
            int listLoads = 0;
            for (int i = 0; i < lists.Length; i++) listLoads += CountFieldRefs(host, lists[i], 0x7E);
            int scalarStores = 0;
            FieldInfo[] scalars = ScalarFields();
            for (int i = 0; i < scalars.Length; i++) scalarStores += CountFieldRefs(host, scalars[i], 0x80);

            if (clears != lists.Length || adds != lists.Length)
                return "G9117 锚点缓存列表写入面漂移：Clear=" + clears + " Add=" + adds + "，要求各 " + lists.Length;
            if (listLoads != clears + adds)
                return "G9117 锚点缓存列表读取数漂移：" + listLoads + " ≠ Clear+Add=" + (clears + adds);
            if (translates != 3)
                return "G9117 锚点 Translate 调用点数漂移：" + translates + "，要求 3（LetterHour/AM/PM 各一处）";
            if (labelCaps != 1) return "G9117 锚点 SeasonUtility::LabelCap 调用数漂移：" + labelCaps + "，要求 1";
            if (getValues != 1) return "G9117 锚点 Enum::GetValues 调用数漂移：" + getValues + "，要求 1";
            if (concats != 1) return "G9117 锚点 String::Concat 调用数漂移：" + concats + "，要求 1（24h 循环内）";
            if (intToStrings != 1) return "G9117 锚点 Int32::ToString 调用数漂移：" + intToStrings + "，要求 1（24h 循环）";
            if (scalarStores != scalars.Length)
                return "G9117 锚点标量复位写点数漂移：" + scalarStores + "，要求 " + scalars.Length;

            return CheckLiterals(host, module);
        }

        // 字面量锚：三处 Translate 实参各现一次，另有 12h 两个插值片段与季节零值分支。
        private static string CheckLiterals(MethodBase host, System.Reflection.Module module)
        {
            IlBody decoded;
            if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return "G9117 锚点无 IL 方法体";
            Dictionary<string, int> seen = new Dictionary<string, int>();
            for (int i = 0; i < decoded.Instructions.Length; i++)
            {
                IlInstruction ins = decoded.Instructions[i];
                if (ins.Class != IlOperandClass.String) continue;
                if (ins.OpCode != 0x72) continue;
                string s;
                try { s = module.ResolveString(ins.Token); } catch (Exception e) { Probe.ReportException(Slot, "G9117", e); continue; }
                if (s == null) continue;
                int c;
                seen.TryGetValue(s, out c);
                seen[s] = c + 1;
            }
            string[] once = new string[] { HourKey, AmKey, PmKey, "12 " };
            for (int i = 0; i < once.Length; i++)
            {
                int c;
                seen.TryGetValue(once[i], out c);
                if (c != 1) return "G9117 锚点字面量出现次数漂移：期望 1 次，实得 " + c;
            }
            int space;
            seen.TryGetValue(" ", out space);
            if (space != 2) return "G9117 锚点字面量空格出现 " + space + " 次，要求 2（12h 两个插值分支）";
            return null;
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

        private static int CountFieldRefs(MethodBase host, FieldInfo field, byte opcode)
    {
        if (host == null || field == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != opcode) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
            FieldInfo f = m as FieldInfo;
            if (f == field) n++;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9117", e); return null; }
        }

        // 静态零形参靶：Prefix 不带 __instance / __0。
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (targetMethod == null || fDateString == null || fFast24 == null || fFast12 == null || fSeasons == null)
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                List<string> h24 = fFast24.GetValue(null) as List<string>;
                List<string> h12 = fFast12.GetValue(null) as List<string>;
                List<string> seasons = fSeasons.GetValue(null) as List<string>;
                if (h24 == null || h12 == null || seasons == null)
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                // ① 五个日期标量复位：顺序与取值与原体逐条一致。
                fDateString.SetValue(null, null);
                fDay.SetValue(null, vDay);
                fSeason.SetValue(null, vSeason);
                fQuadrum.SetValue(null, vQuadrum);
                fYear.SetValue(null, vYear);

                // ② 24 小时制：Translate(LetterHour) 是循环不变量，提到循环外只调一次。
                string hourSuffix = Translator.Translate(HourKey);
                h24.Clear();
                for (int i = 0; i < 24; i++) h24.Add(i.ToString() + hourSuffix);

                // ③ 12 小时制：AM/PM 各只调一次；插值形态与原体一致（同一组 handler 重载）。
                TaggedString am = Translator.Translate(AmKey);
                TaggedString pm = Translator.Translate(PmKey);
                h12.Clear();
                for (int i = 0; i < 24; i++)
                {
                    TaggedString suffix = i < 12 ? am : pm;
                    if (i == 0) h12.Add($"12 {suffix}");
                    else if (i > 12) h12.Add($"{i - 12} {suffix}");
                    else h12.Add($"{i} {suffix}");
                }

                // ④ 季节表：长度、逐项取值与零值分支与原体一致。
                Array seasonValues = Enum.GetValues(typeof(Season));
                int seasonCount = seasonValues.Length;
                seasons.Clear();
                for (int i = 0; i < seasonCount; i++)
                {
                    Season season = (Season)i;
                    seasons.Add(season == 0 ? "" : SeasonUtility.LabelCap(season));
                }

                // 影子校验：三张表必须按原体规模重建完成，否则交还原体（原体先 Clear 再重建，不叠加）。
                if (h24.Count != 24 || h12.Count != 24 || seasons.Count != seasonCount
                    || HasNull(h24) || HasNull(h12) || HasNull(seasons))
                {
                    fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                taken++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9117", e);
                fallbacks++;
                return true;
            }
        }

        private static bool HasNull(List<string> list)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == null) return true;
            return false;
        }

        public static void Clear()
        {
            calls = taken = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9117 进入=" + calls + "｜接管=" + taken + "｜异常回落=" + fallbacks;
        }
    }
}
