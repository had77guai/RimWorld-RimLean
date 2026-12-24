// ============================================================================
// G9150 · 异形创建窗分区：译文与文本测量复用

//   簇 VC-RH-DIALOG_ONGUI_TRANSLATE_LAYOUT · 频率 HOT_FRAME
//   ExactKey : Assembly-CSharp::RimWorld.Dialog_CreateXenotype::DrawSection(


//



//     (4,'curY' ref float) (5,'sectionHeight' ref float) (6,'adding' bool)
//     (7,'containingRect' Rect) (8,'collapsed' ref Nullable<bool>)      返回 void







//

//     ⇒ adding 为真时跳过标签测量；方法内另有 1 条回边与多个分支（滚动区循环）。
//
// ── 成本本体（按当前 IL 记账）──────────────────────────────────────────────

//     defaultLanguage；Prefs.DevMode 为真还要 PseudoTranslated 重建）。同一方法里两次同键。


//     ⇒ 真成本 = 一次标签剥离 + 一次 GUIStyle 原生文本测量。
//   · Verse.Text::get_LineHeight() 当前 IL 仅 4 条（lineHeights[(int)Font]）= 一次数组读 ⇒ 不缓存。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Transpiler 只换被调者，不增删任何指令：


//   labels / blocks / 异常块 / 全部其余指令（含折叠早退、滚动区、slider、图标绘制）原样保留。
//   · CachedTranslate：键 = 实参原文；失效源 = (LanguageDatabase.activeLanguage, Prefs.DevMode)；上限 8。
//   · CachedCalcSize ：键 = 实参原文；失效源 = (activeLanguage, Text.Font, Text.Anchor,
//     Text.WordWrap, Prefs.UIScale)（当前 CalcSize 经 CurFontStyle 依赖这三项 + 字体资产/缩放）；上限 128。
//     ⚠ 已知残余风险（如实登记）：若有第三方代码就地改写 Text.fontStyles 里某个 GUIStyle 的
//       fontSize 等内部字段而不改上述五项，缓存可能返回旧测量值。本项目内无此写法；
//       一旦发生，最坏表现是该分区标签宽度旧到下一次字体/语言变化为止。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 方法体除被调者外逐条不变：ref 状态（curY / sectionHeight / collapsed）仍由原指令改写，
//     缓存绝不触碰；genes / label / adding / containingRect 原样传入。
//   · 只读宿主静态状态，不写任何宿主字段、不碰 Rand、不加锁；仅主线程（IMGUI）。
//   · Transpiler 任何异常 ⇒ 原样交回指令；缓存方法任何异常 ⇒ 回落直调原生。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为实例方法 / 8 个形参名与类型逐字 / 返回 void /

//   CalcSize 恰好炮制于 Translate 之后，且滚动区/基因行/折叠早退的关键成员仍在）。任一不符即不挂载。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9150", "异形创建窗分区译文与测量复用", 1, HostGen.V17)]
    public static class G9150
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（740）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 739;

        public const string ContractId = "G9150.Dialog_CreateXenotype.draw-section.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Dialog_CreateXenotype::DrawSection("
            + "UnityEngine.Rect,List<GeneDef>,string,ref float,ref float,bool,UnityEngine.Rect,ref Nullable<bool>)"
            + "@0x0600BBBE。\n"
            + "消除的成本路径：每帧 3 处 Verse.Translator::Translate(string) 语言表查表 + 1 处 Verse.Text::CalcSize "
            + "（标签剥离 + GUIStyle 原生测量）。\n"
            + "做法：Transpiler 只把这两类 call 指令的被调者换成有界缓存版；opcode、栈形状、labels、异常块与其余指令原样保留。\n"
            + "失效源：译文看 (activeLanguage, DevMode)；测量看 (activeLanguage, Text.Font, Text.Anchor, Text.WordWrap, "
            + "Prefs.UIScale)，任一变化即整表清空；两表上限 8 / 128，超限清空。\n"
            + "严格等价依据：除被调者外方法体逐条不变，ref 状态仍由原指令改写；缓存只在失效面未变时复用；"
            + "只读宿主状态、零 RNG、零存档写入。\n"
            + "安全阀：8 个形参名与类型逐字核、实例极性核、当前 IL 自校准、Transpiler 签名核；任一不符即不挂载；"
            + "任何异常回落原生。\n"
            + "触发生效条件：HOT_FRAME，创建异形基因对话框打开期间每帧对多个分区触发。";

        private const int TranslateLimit = 8;
        private const int SizeLimit = 128;

        private static MethodInfo targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo calcSizeMethod;
        private static MethodInfo cachedTranslateMethod;
        private static MethodInfo cachedCalcSizeMethod;
        private static FieldInfo languageField;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Dictionary<string, TaggedString> translateCache;
        private static object trLanguage;
        private static bool trDevMode;

        private static Dictionary<string, Vector2> sizeCache;
        private static object szLanguage;
        private static int szFont;
        private static int szAnchor;
        private static int szWrap;
        private static float szScale;

        private static long translateLookups;
        private static long translateHits;
        private static long translateMisses;
        private static long sizeLookups;
        private static long sizeHits;
        private static long sizeMisses;
        private static long bypassed;
        private static long fallbacks;
        private static int rewrittenTranslate;
        private static int rewrittenSize;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Dialog_CreateXenotype), "DrawSection", new Type[]
                {
                    typeof(Rect), typeof(List<GeneDef>), typeof(string), typeof(float).MakeByRefType(),
                    typeof(float).MakeByRefType(), typeof(bool), typeof(Rect), typeof(bool?).MakeByRefType()
                });
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                calcSizeMethod = AccessTools.Method(typeof(Text), "CalcSize", new Type[] { typeof(string) });
                cachedTranslateMethod = typeof(G9150).GetMethod("CachedTranslate",
                    BindingFlags.Static | BindingFlags.NonPublic);
                cachedCalcSizeMethod = typeof(G9150).GetMethod("CachedCalcSize",
                    BindingFlags.Static | BindingFlags.NonPublic);
                languageField = typeof(LanguageDatabase).GetField("activeLanguage",
                    BindingFlags.Static | BindingFlags.Public);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9150", e);
                targetMethod = null;
                translateMethod = null;
                calcSizeMethod = null;
                cachedTranslateMethod = null;
                cachedCalcSizeMethod = null;
                languageField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 的安装序：模块有 Install(Harmony) 就调用它 ⇒ 本模块不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9150).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9150 仅在宿主代际 1.7（HostGen.V17）上验证过，当前=" + Gate.HostGenerationName;

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9150 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(Dialog_CreateXenotype))
                return "G9150 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null)
                return "G9150 锚点不是方法";
            // 当前 mdStatic=False：实例靶，this 不占 __0，绝不能按静态靶绑定。
            if (mi.IsStatic)
                return "G9150 锚点应为实例方法（当前 mdStatic=False），不得按静态靶绑定 __0/__1";
            if (mi.ReturnType != typeof(void))
                return "G9150 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 8)
                return "G9150 锚点形参数=" + hostParams.Length + "，要求 8（重载或签名已变）";
            string[] wantNames = new string[]
            {
                "rect", "genes", "label", "curY", "sectionHeight", "adding", "containingRect", "collapsed"
            };
            Type[] wantTypes = new Type[]
            {
                typeof(Rect), typeof(List<GeneDef>), typeof(string), typeof(float).MakeByRefType(),
                typeof(float).MakeByRefType(), typeof(bool), typeof(Rect), typeof(bool?).MakeByRefType()
            };
            for (int i = 0; i < 8; i++)
            {
                if (hostParams[i].Name != wantNames[i])
                    return "G9150 锚点形参" + i + "名=" + hostParams[i].Name + "，期望 " + wantNames[i];
                if (hostParams[i].ParameterType != wantTypes[i])
                    return "G9150 锚点形参" + i + "类型=" + hostParams[i].ParameterType + "，期望 " + wantTypes[i];
            }

            if (translateMethod == null || calcSizeMethod == null)
                return "G9150 反射成员缺失：Verse.Translator::Translate(string) / Verse.Text::CalcSize(string)";
            if (!translateMethod.IsStatic || !calcSizeMethod.IsStatic)
                return "G9150 反射成员极性异常：Translate / CalcSize 均应为静态方法";
            if (calcSizeMethod.ReturnType != typeof(Vector2))
                return "G9150 反射成员返回类型异常：Text::CalcSize 应返回 Vector2，现=" + calcSizeMethod.ReturnType;
            if (cachedTranslateMethod == null || !cachedTranslateMethod.IsStatic)
                return "G9150 缓存替代方法缺失或非静态：CachedTranslate(string)";
            if (cachedCalcSizeMethod == null || !cachedCalcSizeMethod.IsStatic)
                return "G9150 缓存替代方法缺失或非静态：CachedCalcSize(string)";
            if (cachedTranslateMethod.ReturnType != typeof(TaggedString))
                return "G9150 CachedTranslate 返回类型异常：" + cachedTranslateMethod.ReturnType;
            if (cachedCalcSizeMethod.ReturnType != typeof(Vector2))
                return "G9150 CachedCalcSize 返回类型异常：" + cachedCalcSizeMethod.ReturnType;
            if (languageField == null)
                return "G9150 失效面成员缺失：Verse.LanguageDatabase.activeLanguage";
            if (!languageField.IsStatic)
                return "G9150 失效面成员极性异常：activeLanguage 应为静态字段";

            MethodInfo tp = typeof(G9150).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null)
                return "G9150 Transpiler 方法缺失";
            if (tp.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9150 Transpiler 返回类型异常：" + tp.ReturnType;
            ParameterInfo[] tpParams = tp.GetParameters();
            if (tpParams.Length != 1 || tpParams[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9150 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";

            // ── 当前 IL 结构自校准（不钉历史计数，判关系是否仍成立）──
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9150 锚点方法体解码失败：" + err;
            if (ins.Count < 2)
                return "G9150 锚点指令数=" + ins.Count + "，过短（方法形态已变）";

            int translate = S062IlScan.CountCall(t, "Translate", "Translator");
            int calcSize = S062IlScan.CountCall(t, "CalcSize", "Text");
            int drawGene = S062IlScan.CountCall(t, "DrawGene", "Dialog_CreateXenotype");
            int beginScroll = S062IlScan.CountCall(t, "BeginScrollView", "Widgets");
            int endScroll = S062IlScan.CountCall(t, "EndScrollView", "Widgets");
            int buttonInvisible = S062IlScan.CountCall(t, "ButtonInvisible", "Widgets");
            int drawTexture = S062IlScan.CountCall(t, "DrawTexture", "GUI");
            int hasValue = S062IlScan.CountCall(t, "get_HasValue", "Nullable`1");
            if (translate < 0 || calcSize < 0 || drawGene < 0 || beginScroll < 0 || endScroll < 0
                || buttonInvisible < 0 || drawTexture < 0 || hasValue < 0)
                return "G9150 锚点方法体部分指令解析失败（计数返回 -1）";

            if (translate < 1)
                return "G9150 锚点内 Translator::Translate 调用数=0（译文缓存零收益，靶已不成立）";
            if (calcSize < 1)
                return "G9150 锚点内 Text::CalcSize 调用数=0（测量缓存零收益，靶已不成立）";
            if (drawGene != 1 || beginScroll != 1 || endScroll != 1)
                return "G9150 锚点 DrawGene=" + drawGene + " BeginScrollView=" + beginScroll
                    + " EndScrollView=" + endScroll + "，要求各 1（滚动区/基因行本体已变）";
            if (buttonInvisible < 1 || drawTexture < 1)
                return "G9150 锚点 ButtonInvisible=" + buttonInvisible + " DrawTexture=" + drawTexture
                    + "，要求至少 1";
            // 折叠早退分支必须仍在：它读 collapsed.HasValue。
            if (hasValue < 1)
                return "G9150 锚点 Nullable<bool>::get_HasValue 调用数=0（折叠早退分支已变）";

            
            int translateAfterLdstr = 0;
            for (int i = 1; i < ins.Count; i++)
            {
                MethodBase callee = ins[i].Operand as MethodBase;
                if (callee == null || callee.Name != "Translate") continue;
                if (!S062IlScan.TypeIs(callee.DeclaringType, "Translator")) continue;
                if (ins[i - 1].Op.Name == "ldstr") translateAfterLdstr++;
            }
            if (translateAfterLdstr != translate)
                return "G9150 锚点 Translate=" + translate + " 其中前一条为 ldstr 的=" + translateAfterLdstr
                    + "（有调用点实参不再是常量，缓存键不再稳定）";

            // 负对照：编造的方法名必须精确 0 命中，否则匹配判据不可信。
            if (S062IlScan.CountCall(t, "DrawSectionFabricatedG9150", null) != 0)
                return "G9150 负对照异常：编造方法名命中数≠0";
            return null;
        }

        // ── 补丁本体：只换被调者，绝不增删指令、绝不动 labels / blocks ──────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            List<CodeInstruction> list;
            try
            {
                list = new List<CodeInstruction>(instructions);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9150", e);
                return instructions;
            }
            try
            {
                int tr = 0;
                int sz = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci == null) continue;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (callee == null) continue;
                    ParameterInfo[] cp = callee.GetParameters();
                    if (cp.Length != 1 || cp[0].ParameterType != typeof(string)) continue;
                    if (cachedTranslateMethod != null && callee.DeclaringType == typeof(Translator)
                        && callee.Name == "Translate")
                    {
                        
                        ci.operand = cachedTranslateMethod;
                        tr++;
                        continue;
                    }
                    if (cachedCalcSizeMethod != null && callee.DeclaringType == typeof(Text)
                        && callee.Name == "CalcSize")
                    {
                        
                        ci.operand = cachedCalcSizeMethod;
                        sz++;
                    }
                }
                rewrittenTranslate = tr;
                rewrittenSize = sz;
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9150", e);
                return list;
            }
        }

        private static TaggedString CachedTranslate(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 模块被运行时禁用（或尚未绑定）时不继续优化：直调原生，行为与未打补丁一致。
            if (State == null || !State.Active)
            {
                bypassed++; if (meter) ModuleProbe.Fallback(Slot);
                return Translator.Translate(key);
            }
            translateLookups++;
            if (key == null)
            {
                bypassed++; if (meter) ModuleProbe.Miss(Slot);
                return Translator.Translate(key);
            }
            try
            {
                if (!SyncTranslateCache())
                {
                    bypassed++; if (meter) ModuleProbe.Miss(Slot);
                    return Translator.Translate(key);
                }
                TaggedString value;
                if (translateCache.TryGetValue(key, out value))
                {
                    translateHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return value;
                }
                translateMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                value = Translator.Translate(key);
                if (translateCache.Count >= TranslateLimit) translateCache.Clear();
                translateCache[key] = value;
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9150", e);
                fallbacks++;
                return Translator.Translate(key);
            }
        }

        private static Vector2 CachedCalcSize(string text)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active)
            {
                bypassed++; if (meter) ModuleProbe.Fallback(Slot);
                return Text.CalcSize(text);
            }
            sizeLookups++;
            if (text == null)
            {
                bypassed++; if (meter) ModuleProbe.Miss(Slot);
                return Text.CalcSize(text);
            }
            try
            {
                if (!SyncSizeCache())
                {
                    bypassed++; if (meter) ModuleProbe.Miss(Slot);
                    return Text.CalcSize(text);
                }
                Vector2 value;
                if (sizeCache.TryGetValue(text, out value))
                {
                    sizeHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return value;
                }
                sizeMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                value = Text.CalcSize(text);
                if (sizeCache.Count >= SizeLimit) sizeCache.Clear();
                sizeCache[text] = value;
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9150", e);
                fallbacks++;
                return Text.CalcSize(text);
            }
        }

        // 译文失效源：当前 Translate 只依赖实参、语言数据本体与 DevMode。
        private static bool SyncTranslateCache()
        {
            object lang = LanguageDatabase.activeLanguage;
            if (lang == null) return false;
            bool dev = Prefs.DevMode;
            if (translateCache != null && object.ReferenceEquals(lang, trLanguage) && dev == trDevMode)
                return true;
            if (translateCache == null)
                translateCache = new Dictionary<string, TaggedString>();
            else
                translateCache.Clear();
            trLanguage = lang;
            trDevMode = dev;
            return true;
        }

        // 测量失效源：当前 CalcSize = StripTags + CurFontStyle.CalcSize，后者读 fontInt/anchorInt/wordWrapInt
        // 与字体样式数组；字体资产随语言、像素尺寸随 UI 缩放变化，故一并纳入。
        private static bool SyncSizeCache()
        {
            object lang = LanguageDatabase.activeLanguage;
            if (lang == null) return false;
            int font = (int)Text.Font;
            int anchor = (int)Text.Anchor;
            int wrap = Text.WordWrap ? 1 : 0;
            float scale = Prefs.UIScale;
            if (sizeCache != null && object.ReferenceEquals(lang, szLanguage) && font == szFont
                && anchor == szAnchor && wrap == szWrap && scale == szScale)
                return true;
            if (sizeCache == null)
                sizeCache = new Dictionary<string, Vector2>();
            else
                sizeCache.Clear();
            szLanguage = lang;
            szFont = font;
            szAnchor = anchor;
            szWrap = wrap;
            szScale = scale;
            return true;
        }

        public static void Clear()
        {
            translateCache = null;
            trLanguage = null;
            trDevMode = false;
            sizeCache = null;
            szLanguage = null;
            szFont = 0;
            szAnchor = 0;
            szWrap = 0;
            szScale = 0f;
            translateLookups = translateHits = translateMisses = 0;
            sizeLookups = sizeHits = sizeMisses = 0;
            bypassed = 0;
            fallbacks = 0;
            rewrittenTranslate = 0;
            rewrittenSize = 0;
        }

        public static string Report()
        {
            return "G9150 译文查表=" + translateLookups + "｜译文命中=" + translateHits
                 + "｜译文未命中=" + translateMisses
                 + "｜测量=" + sizeLookups + "｜测量命中=" + sizeHits + "｜测量未命中=" + sizeMisses
                 + "｜旁路=" + bypassed + "｜回落原生=" + fallbacks
                 + "｜译文条目=" + (translateCache == null ? 0 : translateCache.Count)
                 + "｜测量条目=" + (sizeCache == null ? 0 : sizeCache.Count)
                 + "｜已改写 Translate=" + rewrittenTranslate + " CalcSize=" + rewrittenSize;
        }
    }
}
