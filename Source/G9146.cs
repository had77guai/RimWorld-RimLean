// G9146 · S3_P021_G9146 · 原批 Batch_08 [156/185]

//      实例方法（mdStatic=False）、public、非虚、非泛型；参数 viewRect / curY(ref) / totalInfoHeight(ref)；返回 void。



//      故走 Transpiler 精确替换调用点；只缓存能证明等价的部分，证明不了的放行原生（见 ContractDescription）。
//   等价依据（逐处）：
//     1) Translate：键含 key 内容 + 语言对象身份哈希 + Prefs.DevMode；语言对象变更整体清空（与 G9109 同一判据）；
//     2) CalcHeight：键含 text 内容 + width 位 + Text.Font/WordWrap/Anchor 打包 + Prefs.UIScale 位 + 语言哈希，
//        即测高所依赖的文本与 GUI 状态全入键（与 G9123 同一失效面判据），不依赖文本的推导来源；
//     3) ToStringWithSign：纯格式化，键含 value 位模式 + format + 当前文化名；

//   部分覆盖：不改 SimpleCurve.Evaluate、两处 Widgets.Label、Rect 构造与 curY/totalInfoHeight 累加本体；
//      缓存为满即全清（非 LRU 真淘汰）；不做 Prefix 整段重绘。

//      不硬编码历史 codeSize/指纹常量（草稿方案的 Gate 指纹常数未经独立复算，故不用）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9146", "仪式结局奖励信息绘制缓存", 3, HostGen.V17)]
    public static class G9146
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（665）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 664;
        public const string ContractId = "G9146.Dialog_BeginRitual.DrawFinalOutcomeInfo.memo.v1";
        public const string ContractDescription =
            "挂 RimWorld.Dialog_BeginRitual::DrawFinalOutcomeInfo(Rect,ref float,ref float)：Transpiler 精确替换 4 处调用点" +
            "（RitualDevelopmentPointRewards 翻译、Text.CalcHeight、GenText.ToStringWithSign、String.Concat 4参）为有界内容键缓存；" +
            "只做能证明等价的部分：翻译键含语言与 DevMode 且换语言全清，测高键含文本/宽度/字体/换行/对齐/缩放/语言状态，" +
            "格式化与拼接为纯内容键；任一锚点计数不等于 1 或任何异常一律放行原生。" +
            "部分覆盖：不动 Evaluate、Widgets.Label、Rect 构造与 curY/totalInfoHeight 累加本体；缓存满即全清（非 LRU）；不覆盖其它每帧绘制成本。";

        private const int TranslateCap = 8;
        private const int HeightCap = 64;
        private const int NumberCap = 256;
        private const int LineCap = 256;
        private const BindingFlags BF = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static string resolveDiagnostic = "";
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static long transpilerRewrites;

        private static object lastLanguage;

        // 全部缓存仅主线程 GUI 路径读写；键均为内容/状态位，值仅不可变string/TaggedString/float，无可变引用外泄。
        private static readonly Dictionary<(string, int, bool), TaggedString> translateMemo = new Dictionary<(string, int, bool), TaggedString>();
        private static readonly Dictionary<(string, int, int, int, int), float> heightMemo = new Dictionary<(string, int, int, int, int), float>();
        private static readonly Dictionary<(int, string, string), string> numberMemo = new Dictionary<(int, string, string), string>();
        private static readonly Dictionary<(string, string, string, string), string> lineMemo = new Dictionary<(string, string, string, string), string>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(Dialog_BeginRitual),
                    "DrawFinalOutcomeInfo",
                    new Type[] { typeof(UnityEngine.Rect), typeof(float).MakeByRefType(), typeof(float).MakeByRefType() });
                if (targetMethod == null) resolveDiagnostic = "AccessTools 未解析到 Dialog_BeginRitual::DrawFinalOutcomeInfo(Rect,ref float,ref float)";
            }
            catch (Exception e)
            {
                resolveDiagnostic = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9146).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9146 仅支持 RimWorld 1.7，当前 " + Gate.HostGenerationName;
            if (targetMethod == null) return "G9146 目标方法缺失: " + resolveDiagnostic;
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9146 目标不是 MethodInfo";
            if (mi.IsStatic) return "G9146 目标应为实例方法（mdStatic=False），现为静态";
            if (mi.ReturnType != typeof(void)) return "G9146 目标返回类型漂移: " + mi.ReturnType;
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 3) return "G9146 目标参数数漂移: " + ps.Length;
            if (ps[0].ParameterType != typeof(UnityEngine.Rect)) return "G9146 第 1 参类型漂移: " + ps[0].ParameterType;
            if (!ps[1].ParameterType.IsByRef || ps[1].ParameterType.GetElementType() != typeof(float)) return "G9146 第 2 参应为 ref float";
            if (!ps[2].ParameterType.IsByRef || ps[2].ParameterType.GetElementType() != typeof(float)) return "G9146 第 3 参应为 ref float";
            if (ps[0].Name != "viewRect" || ps[1].Name != "curY" || ps[2].Name != "totalInfoHeight")
                return "G9146 宿主形参名漂移（位置绑定会静默挂 0 个）: " + ps[0].Name + "," + ps[1].Name + "," + ps[2].Name;

            int same = 0;
            foreach (MethodInfo cand in typeof(Dialog_BeginRitual).GetMethods(BF))
                if (cand.Name == "DrawFinalOutcomeInfo" && cand.GetParameters().Length == 3) same++;
            if (same != 1) return "G9146 anchor fail: 类内同名同参方法=" + same + "，要求 1";

            if (S062IlScan.CodeSize(mi) <= 0) return "G9146 anchor fail: codeSize 不可读";
            int nTranslate = S062IlScan.CountCall(mi, "Translate", "Translator");
            int nLdstr = S062IlScan.CountLdstr(mi, "RitualDevelopmentPointRewards");
            int nCalc = S062IlScan.CountCall(mi, "CalcHeight", "Text");
            int nSign = S062IlScan.CountCall(mi, "ToStringWithSign", "GenText");
            int nConcat = S062IlScan.CountCall(mi, "Concat", "String");
            int nLabel = S062IlScan.CountCall(mi, "Label", "Widgets");
            if (nTranslate < 0 || nLdstr < 0 || nCalc < 0 || nSign < 0 || nConcat < 0 || nLabel < 0)
                return "G9146 anchor fail: IL 解码失败（方法体不可读）";
            if (nTranslate != 1) return "G9146 anchor fail: Translator.Translate 调用点=" + nTranslate + "，要求 1";
            if (nLdstr != 1) return "G9146 anchor fail: ldstr RitualDevelopmentPointRewards=" + nLdstr + "，要求 1";
            if (nCalc != 1) return "G9146 anchor fail: Text.CalcHeight 调用点=" + nCalc + "，要求 1";
            if (nSign != 1) return "G9146 anchor fail: GenText.ToStringWithSign 调用点=" + nSign + "，要求 1";
            if (nConcat != 1) return "G9146 anchor fail: String.Concat 调用点=" + nConcat + "，要求 1";
            if (nLabel != 2) return "G9146 anchor fail: Widgets.Label 调用点=" + nLabel + "，要求 2（表头+逐项行结构漂移）";

            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(mi, out ins, out err)) return "G9146 anchor fail: IL 解码失败 " + err;
            bool adjacent = false;
            for (int i = 1; i < ins.Count; i++)
            {
                MethodBase callee = ins[i].Operand as MethodBase;
                if (callee == null || callee.Name != "Translate") continue;
                if (ins[i - 1].Op.Name == "ldstr" && (ins[i - 1].Operand as string) == "RitualDevelopmentPointRewards") adjacent = true;
            }
            if (!adjacent) return "G9146 anchor fail: Translate 调用点前一条不是 ldstr RitualDevelopmentPointRewards（窄锚失效）";

            if (AccessTools.Method(typeof(Dialog_BeginRitual), "DrawFinalOutcomeInfo_SYNTHETIC_G9146") != null)
                return "G9146 anchor fail: 编造成员名居然解析到了（判据空转）";
            MethodInfo tp = typeof(G9146).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tp == null) return "G9146 Transpiler 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9146 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks
                + " rewrites=" + transpilerRewrites
                + " tr=" + translateMemo.Count + " h=" + heightMemo.Count
                + " num=" + numberMemo.Count + " line=" + lineMemo.Count
                + " resolved=" + resolved;
        }

        private static bool Enabled { get { return State != null && State.Active; } }

        private static int LanguageId()
        {
            object lang = LanguageDatabase.activeLanguage;
            if (!ReferenceEquals(lang, lastLanguage))
            {
                lastLanguage = lang;
                translateMemo.Clear();
                heightMemo.Clear();
                numberMemo.Clear();
                lineMemo.Clear();
            }
            return lang == null ? 0 : RuntimeHelpers.GetHashCode(lang);
        }

        // 以下四个缓存助手为public：Transpiler改写的调用点位于宿主方法体内，
        // 以public静态成员作operand可避免跨程序集可见性拒绝（与 G9145 助手同一处理方式）。
        public static TaggedString CachedTranslate(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
            if (!Enabled) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(key); }
            try
            {
                int lang = LanguageId();
                (string, int, bool) k = (key, lang, Prefs.DevMode);
                TaggedString v;
                if (translateMemo.TryGetValue(k, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (translateMemo.Count >= TranslateCap) translateMemo.Clear();
                v = Translator.Translate(key);
                translateMemo[k] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9146", e);
                guardedFallbacks++;
            }
            return Translator.Translate(key);
        }

        public static float CachedCalcHeight(string text, float width)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled) { if (meter) ModuleProbe.Fallback(Slot); return Text.CalcHeight(text, width); }
            try
            {
                int lang = LanguageId();
                // 测高键全集：文本内容 + 宽度位 + GUI样式打包（字体/换行/对齐）+ 界面缩放位 + 语言哈希。
                // 语言对象变更已在LanguageId内全清，哈希入键仅作冗余保险；DevMode只经文本内容与语言翻译体现，不单列。
                int stylePack = ((int)Text.Font) | (Text.WordWrap ? 256 : 0) | (((int)Text.Anchor) << 16);
                (string, int, int, int, int) k = (text, BitConverter.SingleToInt32Bits(width), stylePack, BitConverter.SingleToInt32Bits(Prefs.UIScale), lang);
                float v;
                if (heightMemo.TryGetValue(k, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (heightMemo.Count >= HeightCap) heightMemo.Clear();
                v = Text.CalcHeight(text, width);
                heightMemo[k] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9146", e);
                guardedFallbacks++;
            }
            return Text.CalcHeight(text, width);
        }

        public static string CachedToStringWithSign(float value, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled) { if (meter) ModuleProbe.Fallback(Slot); return GenText.ToStringWithSign(value, format); }
            try
            {
                (int, string, string) k = (BitConverter.SingleToInt32Bits(value), format, CultureInfo.CurrentCulture.Name);
                string v;
                if (numberMemo.TryGetValue(k, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (numberMemo.Count >= NumberCap) numberMemo.Clear();
                v = GenText.ToStringWithSign(value, format);
                numberMemo[k] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9146", e);
                guardedFallbacks++;
            }
            return GenText.ToStringWithSign(value, format);
        }

        public static string CachedConcat(string a, string b, string c, string d)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Enabled) { if (meter) ModuleProbe.Fallback(Slot); return string.Concat(a, b, c, d); }
            try
            {
                (string, string, string, string) k = (a, b, c, d);
                string v;
                if (lineMemo.TryGetValue(k, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (lineMemo.Count >= LineCap) lineMemo.Clear();
                v = string.Concat(a, b, c, d);
                lineMemo[k] = v;
                return v;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9146", e);
                guardedFallbacks++;
            }
            return string.Concat(a, b, c, d);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            if (instructions == null) return instructions;
            try
            {
                Resolve();
                if (targetMethod == null) return instructions;
                if (__originalMethod != null && !SameMethod(__originalMethod, targetMethod)) return instructions;
                List<CodeInstruction> src = new List<CodeInstruction>(instructions);

                MethodInfo mTranslate = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                MethodInfo mCalcHeight = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) });
                MethodInfo mSign = AccessTools.Method(typeof(GenText), "ToStringWithSign", new Type[] { typeof(float), typeof(string) });
                MethodInfo mConcat = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string), typeof(string), typeof(string) });
                MethodInfo hTranslate = AccessTools.Method(typeof(G9146), "CachedTranslate", new Type[] { typeof(string) });
                MethodInfo hCalcHeight = AccessTools.Method(typeof(G9146), "CachedCalcHeight", new Type[] { typeof(string), typeof(float) });
                MethodInfo hSign = AccessTools.Method(typeof(G9146), "CachedToStringWithSign", new Type[] { typeof(float), typeof(string) });
                MethodInfo hConcat = AccessTools.Method(typeof(G9146), "CachedConcat", new Type[] { typeof(string), typeof(string), typeof(string), typeof(string) });
                if (mTranslate == null || mCalcHeight == null || mSign == null || mConcat == null) return instructions;
                if (hTranslate == null || hCalcHeight == null || hSign == null || hConcat == null) return instructions;

                // 两遍扫描：先计数（四处各恰 1 且翻译点前置窄锚成立）后改写，计数不符原样返回，绝不返回半成品。
                int nTranslate = 0, nCalc = 0, nSign = 0, nConcat = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (IsCall(ci, mTranslate) && i > 0 && IsStr(src[i - 1], "RitualDevelopmentPointRewards")) nTranslate++;
                    else if (IsCall(ci, mCalcHeight)) nCalc++;
                    else if (IsCall(ci, mSign)) nSign++;
                    else if (IsCall(ci, mConcat)) nConcat++;
                }
                if (nTranslate != 1 || nCalc != 1 || nSign != 1 || nConcat != 1) return instructions;

                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (IsCall(ci, mTranslate) && i > 0 && IsStr(src[i - 1], "RitualDevelopmentPointRewards")) { ci.opcode = OpCodes.Call; ci.operand = hTranslate; }
                    else if (IsCall(ci, mCalcHeight)) { ci.opcode = OpCodes.Call; ci.operand = hCalcHeight; }
                    else if (IsCall(ci, mSign)) { ci.opcode = OpCodes.Call; ci.operand = hSign; }
                    else if (IsCall(ci, mConcat)) { ci.opcode = OpCodes.Call; ci.operand = hConcat; }
                }
                transpilerRewrites++;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9146", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (Equals(a, b)) return true;
            if (a.Name != b.Name || a.DeclaringType != b.DeclaringType) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        private static bool IsCall(CodeInstruction ci, MethodInfo m)
        {
            if (ci == null || m == null || ci.opcode != OpCodes.Call) return false;
            MethodInfo operand = ci.operand as MethodInfo;
            return operand != null && SameMethod(operand, m);
        }

        private static bool IsStr(CodeInstruction ci, string s)
        {
            return ci != null && ci.opcode == OpCodes.Ldstr && ci.operand is string && (string)ci.operand == s;
        }
    }
}
