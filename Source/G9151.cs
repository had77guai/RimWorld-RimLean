// ============================================================================
// G9151 · 场景信息面板：信息文本与高度测量复用

//   簇 VC-RH-DIALOG_ONGUI_TRANSLATE_LAYOUT · 频率 HOT_FRAME
//   ExactKey : Assembly-CSharp::RimWorld.ScenarioUI::DrawScenarioInfo(

//


//   形参（当前 Param 表逐字）：(1,'rect' Rect) (2,'scen' Scenario) (3,'infoScrollPosition' ref Vector2)

//   关键序列（逐条读回）：








//   ⇒ 每次调用恰好一次 GetFullInformationText、一次 CalcHeight，且 CalcHeight 的实参

//
//   Scenario::GetFullInformationText（实例、非虚、296B / 101 条）：StringBuilder
//     + 两遍 AllParts 迭代 + OrderByDescending/ThenBy/Where（三个缓存委托）
//     + 每部件 ScenPart::Summary(scen) + TrimEndNewlines；
//     开头 foreach part in AllParts: part.summarized = false（有副作用，命中时必须照做）。
//   Scenario::AllParts（迭代器 d__23）产出 = playerFaction、surfaceLayer、parts 逐项（无 visible 过滤）。
//   Verse.Text::CalcHeight（静态、33B / 9 条）：StripTags(text) → tmpTextGUIContent.text
//     → CurFontStyle.CalcHeight(tmpTextGUIContent, width)。
//   同轮自校准：Verse.Text::CalcSize 当前 32B / 8 条、get_LineHeight 12B / 4 条，与本轮读法逐条吻合。
//
// ── 成本本体（按当前 IL 记账）──────────────────────────────────────────────
//   · GetFullInformationText：每帧重建整段信息文本（AllParts 迭代器两次、LINQ 排序与过滤、
//     每部件 Summary 内的 Translate 与字符串拼接、StringBuilder、TrimEndNewlines）。
//   · CalcHeight：每帧对整段文本做一次 StripTags（新串分配）加一次 GUIStyle 原生文本测量。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Transpiler 只换被调者、不增删任何指令：



//   InlineMethod，指令长度不变）。labels、exception blocks 与其余全部指令原样保留。
//   · CachedFullInformationText：ConditionalWeakTable<Scenario, TextEntry> 弱键缓存，

//   · CachedCalcHeight：有界环形表（32 条），键 = (文本, 宽度, Text.Font, Text.Anchor,
//     Text.WordWrap, Prefs.UIScale)。
//
// ── 完备失效源与写入面清单（文本缓存）────────────────────────────────────────
//   ① Scenario.description（原体逐字 AppendLine 的字段）
//   ② Scenario.parts（列表引用 + 条数 + 逐项身份折叠）
//   ③ Scenario.playerFaction / surfaceLayer（AllParts 的前两项）
//   ④ LanguageDatabase.activeLanguage、Prefs.DevMode（Summary 内 Translate 的外部输入）
//   ⑤ 用户输入静默期：任一输入事件（按键、鼠标键、滚轮）之后至少隔一帧才允许命中。
//     理由：ScenPart 子类自身字段（chance、count 等）可被编辑界面就地改写，而当前没有任何
//     版本戳能廉价观测它们；但一切用户编辑都必须先有输入事件、且编辑发生在输入之后，
//     因此「输入后强制重建一帧」保证缓存里的文本一定是编辑之后重建的。
//   残余风险（如实登记）：不经输入事件、由模组代码在本帧内直接改 ScenPart 字段时，
//     文本缓存可能返回上一帧的文本，直到下一次输入或结构变化。本项目内无此写法。

//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 方法体除两处被调者外逐条不变；ref infoScrollPosition 仍由原 BeginScrollView 改写，


//     并补做原体的 summarized 复位副作用；高度命中返回同一 (文本, 宽度, 字体状态) 下的原生读数。
//   · 零 RNG、零存档写入；唯一宿主写入是与原体一致的 summarized 复位；仅主线程（IMGUI）。
//   · 任何异常：Transpiler 交回原指令；缓存方法回落直调原生。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且为静态方法 / 3 个形参名与类型逐字 / 返回 void /
//   反射成员非空且极性正确 / 替换方法与 Transpiler 签名 / 当前 IL 自校准（两处调用各 1、

//   负对照 0 命中）。任一不符即不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9151", "场景信息面板文本与测量复用", 2, HostGen.V17)]
    public static class G9151
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（590）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 589;

        public const string ContractId = "G9151.ScenarioUI.DrawScenarioInfo.Memo.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.ScenarioUI::DrawScenarioInfo("
            + "UnityEngine.Rect,RimWorld.Scenario,ref UnityEngine.Vector2)@0x0600C02C。\n"
            + "消除的成本路径：每帧一次 Scenario::GetFullInformationText（AllParts 迭代器两次、LINQ 排序过滤、"
            + "每部件 Summary 的 Translate 与拼接、StringBuilder、TrimEndNewlines）与一次 Verse.Text::CalcHeight"
            + "（StripTags 加 GUIStyle 原生测量）。\n"
            + "做法：Transpiler 只把这两处 call 的被调者换成缓存版；opcode、栈形状、labels、异常块与其余指令原样保留。\n"
            + "失效源：文本看（description、parts 列表引用与条数及逐项身份、playerFaction、surfaceLayer、"
            + "activeLanguage、DevMode），并在任一输入事件后强制重建一帧；高度看（文本、宽度、Text.Font、"
            + "Text.Anchor、Text.WordWrap、Prefs.UIScale）。\n"
            + "严格等价依据：除被调者外方法体逐条不变，ref 状态仍由原指令改写；文本命中返回原生同一 string 实例"
            + "并补做原体的 summarized 复位；只读宿主状态、零 RNG、零存档写入。\n"
            + "安全阀：形参名与类型逐字核、静态极性核、当前 IL 自校准、Transpiler 签名核；任一不符即不挂载；"
            + "任何异常回落原生。\n"
            + "触发生效条件：HOT_FRAME，场景编辑页与场景选择页打开期间每帧触发。";

        private const int HeightLimit = 32;

        private static MethodInfo targetMethod;
        private static MethodInfo getFullInfoMethod;
        private static MethodInfo calcHeightMethod;
        private static MethodInfo cachedFullInfoMethod;
        private static MethodInfo cachedCalcHeightMethod;
        private static FieldInfo descriptionField;
        private static FieldInfo partsField;
        private static FieldInfo playerFactionField;
        private static FieldInfo surfaceLayerField;
        private static FieldInfo languageField;
        private static MethodInfo languageGetter;
        private static bool resolved;

        // 弱键：随 Scenario 实例存亡，值里不持有可序列化宿主状态。
        private static ConditionalWeakTable<Scenario, TextEntry> textCache;

        private static readonly HeightEntry[] heightEntries = new HeightEntry[HeightLimit];
        private static int heightCount;
        private static int heightNext;
        private static int lastInputFrame = -1000;

        private static long textHits;
        private static long textMisses;
        private static long heightHits;
        private static long heightMisses;
        private static long bypassed;
        private static long fallbacks;
        private static int rewrittenText;
        private static int rewrittenHeight;

        private sealed class TextEntry
        {
            public string Text;
            public string Description;
            public object Language;
            public object PlayerFaction;
            public object SurfaceLayer;
            public object PartsList;
            public int PartsCount;
            public int PartsFold;
            public bool DevMode;
            public bool Valid;
        }

        private sealed class HeightEntry
        {
            public string Text;
            public float Width;
            public float Height;
            public int Font;
            public int Anchor;
            public int Wrap;
            public float Scale;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ScenarioUI), "DrawScenarioInfo",
                    new Type[] { typeof(Rect), typeof(Scenario), typeof(Vector2).MakeByRefType() });
                getFullInfoMethod = AccessTools.Method(typeof(Scenario), "GetFullInformationText", Type.EmptyTypes);
                calcHeightMethod = AccessTools.Method(typeof(Text), "CalcHeight",
                    new Type[] { typeof(string), typeof(float) });
                cachedFullInfoMethod = typeof(G9151).GetMethod("CachedFullInformationText",
                    BindingFlags.Static | BindingFlags.NonPublic);
                cachedCalcHeightMethod = typeof(G9151).GetMethod("CachedCalcHeight",
                    BindingFlags.Static | BindingFlags.NonPublic);
                descriptionField = AccessTools.Field(typeof(Scenario), "description");
                partsField = AccessTools.Field(typeof(Scenario), "parts");
                playerFactionField = AccessTools.Field(typeof(Scenario), "playerFaction");
                surfaceLayerField = AccessTools.Field(typeof(Scenario), "surfaceLayer");
                Type languageDatabase = AccessTools.TypeByName("Verse.LanguageDatabase")
                    ?? AccessTools.TypeByName("RimWorld.LanguageDatabase");
                if (languageDatabase != null)
                {
                    languageField = AccessTools.Field(languageDatabase, "activeLanguage");
                    PropertyInfo lp = AccessTools.Property(languageDatabase, "activeLanguage");
                    languageGetter = lp != null ? lp.GetGetMethod(true) : null;
                }
                textCache = new ConditionalWeakTable<Scenario, TextEntry>();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                targetMethod = null;
                getFullInfoMethod = null;
                calcHeightMethod = null;
                cachedFullInfoMethod = null;
                cachedCalcHeightMethod = null;
                descriptionField = null;
                partsField = null;
                playerFactionField = null;
                surfaceLayerField = null;
                languageField = null;
                languageGetter = null;
                textCache = null;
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
            MethodInfo tp = typeof(G9151).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9151 仅在宿主代际 1.7（HostGen.V17）上验证过，当前=" + Gate.HostGenerationName;

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9151 靶未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(ScenarioUI))
                return "G9151 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null)
                return "G9151 锚点不是方法";
            // 当前 mdStatic=True：静态靶，没有 this，不得按实例靶绑 __instance。
            if (!mi.IsStatic)
                return "G9151 锚点应为静态方法（当前 mdStatic=True）";
            if (mi.ReturnType != typeof(void))
                return "G9151 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 3)
                return "G9151 锚点形参数=" + hostParams.Length + "，要求 3（重载或签名已变）";
            string[] wantNames = new string[] { "rect", "scen", "infoScrollPosition" };
            Type[] wantTypes = new Type[] { typeof(Rect), typeof(Scenario), typeof(Vector2).MakeByRefType() };
            for (int i = 0; i < 3; i++)
            {
                if (hostParams[i].Name != wantNames[i])
                    return "G9151 锚点形参" + i + "名=" + hostParams[i].Name + "，期望 " + wantNames[i];
                if (hostParams[i].ParameterType != wantTypes[i])
                    return "G9151 锚点形参" + i + "类型=" + hostParams[i].ParameterType + "，期望 " + wantTypes[i];
            }

            if (getFullInfoMethod == null)
                return "G9151 反射成员缺失：RimWorld.Scenario::GetFullInformationText()";
            if (getFullInfoMethod.IsStatic || getFullInfoMethod.DeclaringType != typeof(Scenario))
                return "G9151 反射成员极性或声明类型异常：GetFullInformationText 应为 Scenario 的实例方法";
            if (getFullInfoMethod.ReturnType != typeof(string) || getFullInfoMethod.GetParameters().Length != 0)
                return "G9151 反射成员签名异常：GetFullInformationText 应无参返回 string";

            if (calcHeightMethod == null)
                return "G9151 反射成员缺失：Verse.Text::CalcHeight(string,float)";
            if (!calcHeightMethod.IsStatic || calcHeightMethod.DeclaringType != typeof(Text))
                return "G9151 反射成员极性或声明类型异常：CalcHeight 应为 Text 的静态方法";
            if (calcHeightMethod.ReturnType != typeof(float))
                return "G9151 反射成员返回类型异常：CalcHeight 应返回 float，现=" + calcHeightMethod.ReturnType;
            ParameterInfo[] chParams = calcHeightMethod.GetParameters();
            if (chParams.Length != 2 || chParams[0].ParameterType != typeof(string)
                || chParams[1].ParameterType != typeof(float))
                return "G9151 反射成员签名异常：CalcHeight 应为 (string,float)";

            if (cachedFullInfoMethod == null || !cachedFullInfoMethod.IsStatic)
                return "G9151 替换方法缺失或非静态：CachedFullInformationText(Scenario)";
            if (cachedFullInfoMethod.ReturnType != typeof(string))
                return "G9151 替换方法返回类型异常：" + cachedFullInfoMethod.ReturnType;
            ParameterInfo[] cfParams = cachedFullInfoMethod.GetParameters();
            if (cfParams.Length != 1 || cfParams[0].ParameterType != typeof(Scenario))
                return "G9151 替换方法签名异常：CachedFullInformationText 要求 (Scenario)";

            if (cachedCalcHeightMethod == null || !cachedCalcHeightMethod.IsStatic)
                return "G9151 替换方法缺失或非静态：CachedCalcHeight(string,float)";
            if (cachedCalcHeightMethod.ReturnType != typeof(float))
                return "G9151 替换方法返回类型异常：" + cachedCalcHeightMethod.ReturnType;
            ParameterInfo[] chcParams = cachedCalcHeightMethod.GetParameters();
            if (chcParams.Length != 2 || chcParams[0].ParameterType != typeof(string)
                || chcParams[1].ParameterType != typeof(float))
                return "G9151 替换方法签名异常：CachedCalcHeight 要求 (string,float)";

            if (descriptionField == null || descriptionField.IsStatic || descriptionField.FieldType != typeof(string))
                return "G9151 失效面成员异常：Scenario.description 缺失、为静态或非 string";
            if (partsField == null || partsField.IsStatic)
                return "G9151 失效面成员异常：Scenario.parts 缺失或为静态";
            if (playerFactionField == null || playerFactionField.IsStatic)
                return "G9151 失效面成员异常：Scenario.playerFaction 缺失或为静态";
            if (surfaceLayerField == null || surfaceLayerField.IsStatic)
                return "G9151 失效面成员异常：Scenario.surfaceLayer 缺失或为静态";
            if (languageField == null && languageGetter == null)
                return "G9151 失效面成员缺失：LanguageDatabase.activeLanguage";
            if (languageField != null && !languageField.IsStatic)
                return "G9151 失效面成员极性异常：activeLanguage 字段应为静态";
            if (languageGetter != null && !languageGetter.IsStatic)
                return "G9151 失效面成员极性异常：activeLanguage 取值器应为静态";
            if (textCache == null)
                return "G9151 弱键缓存未就绪";

            MethodInfo tp = typeof(G9151).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null)
                return "G9151 Transpiler 方法缺失";
            if (tp.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9151 Transpiler 返回类型异常：" + tp.ReturnType;
            ParameterInfo[] tpParams = tp.GetParameters();
            if (tpParams.Length != 1 || tpParams[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9151 Transpiler 签名异常：要求 (IEnumerable<CodeInstruction>)";

            return CheckTargetShape();
        }

        
        private static string CheckTargetShape()
        {
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(targetMethod, out ins, out err))
                return "G9151 锚点方法体解码失败：" + err;
            if (ins.Count < 8)
                return "G9151 锚点指令数=" + ins.Count + "，过短（方法形态已变）";

            int fullInfo = S062IlScan.CountCall(targetMethod, "GetFullInformationText", "Scenario");
            int calcHeight = S062IlScan.CountCall(targetMethod, "CalcHeight", "Text");
            int label = S062IlScan.CountCall(targetMethod, "Label", null);
            int setFont = S062IlScan.CountCall(targetMethod, "set_Font", "Text");
            int beginScroll = S062IlScan.CountCall(targetMethod, "BeginScrollView", null);
            int endScroll = S062IlScan.CountCall(targetMethod, "EndScrollView", null);
            if (fullInfo < 0 || calcHeight < 0 || label < 0 || setFont < 0 || beginScroll < 0 || endScroll < 0)
                return "G9151 锚点方法体部分指令解析失败（计数返回 -1）";
            if (fullInfo != 1)
                return "G9151 锚点 GetFullInformationText 调用数=" + fullInfo + "，要求 1";
            if (calcHeight != 1)
                return "G9151 锚点 CalcHeight 调用数=" + calcHeight + "，要求 1";
            if (label != 2)
                return "G9151 锚点 Widgets::Label 调用数=" + label + "，要求 2（标题行与信息文本）";
            if (setFont != 3)
                return "G9151 锚点 Text::set_Font 调用数=" + setFont + "，要求 3";
            if (beginScroll != 1 || endScroll != 1)
                return "G9151 锚点 BeginScrollView=" + beginScroll + " EndScrollView=" + endScroll + "，要求各 1";

            int retAt = -1;
            int fullAt = -1;
            int calcAt = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                if (retAt < 0 && ins[i].Op.Name == "ret") retAt = i;
                MethodBase callee = ins[i].Operand as MethodBase;
                if (callee == null) continue;
                if (fullAt < 0 && callee.Name == "GetFullInformationText"
                    && S062IlScan.TypeIs(callee.DeclaringType, "Scenario")) fullAt = i;
                if (calcAt < 0 && callee.Name == "CalcHeight"
                    && S062IlScan.TypeIs(callee.DeclaringType, "Text")) calcAt = i;
            }
            if (retAt < 2)
                return "G9151 锚点 ret 位置异常（ret=" + retAt + "）";
            if (ins[retAt - 1].Op.Name != "brtrue.s" || ins[retAt - 2].Op.Name != "ldarg.1")
                return "G9151 空场景早退门控形态已变（期望 ldarg.1 / brtrue.s / ret）";
            if (fullAt < 0 || fullAt + 1 >= ins.Count || ins[fullAt + 1].Op.Name != "stloc.0")
                return "G9151 信息文本未落到局部 0（缓存与被测文本不再同源）";
            if (calcAt < 2 || ins[calcAt - 1].Op.Name != "ldloc.1" || ins[calcAt - 2].Op.Name != "ldloc.0")
                return "G9151 CalcHeight 实参形态已变（期望 ldloc.0 文本、ldloc.1 宽度）";

            // 负对照：编造的方法名必须精确 0 命中，否则匹配判据不可信。
            if (S062IlScan.CountCall(targetMethod, "DrawScenarioInfoFabricatedG9151", null) != 0)
                return "G9151 负对照异常：编造方法名命中数不等于 0";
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
                Probe.ReportException(Slot, "G9151", e);
                return instructions;
            }
            try
            {
                int text = 0;
                int height = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci == null) continue;
                    if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (callee == null) continue;
                    ParameterInfo[] cp = callee.GetParameters();
                    if (cachedFullInfoMethod != null && callee.DeclaringType == typeof(Scenario)
                        && callee.Name == "GetFullInformationText" && cp.Length == 0)
                    {
                        // 静态替换方法必须用 call；同长度 InlineMethod，指令大小不变。
                        ci.opcode = OpCodes.Call;
                        ci.operand = cachedFullInfoMethod;
                        text++;
                        continue;
                    }
                    if (cachedCalcHeightMethod != null && callee.DeclaringType == typeof(Text)
                        && callee.Name == "CalcHeight" && cp.Length == 2
                        && cp[0].ParameterType == typeof(string) && cp[1].ParameterType == typeof(float))
                    {
                        
                        ci.operand = cachedCalcHeightMethod;
                        height++;
                    }
                }
                rewrittenText = text;
                rewrittenHeight = height;
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                return list;
            }
        }

        // ── 文本缓存 ────────────────────────────────────────────────────────────
        private static object GetLanguage()
        {
            try
            {
                if (languageField != null && languageField.IsStatic) return languageField.GetValue(null);
                if (languageGetter != null && languageGetter.IsStatic) return languageGetter.Invoke(null, null);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
            }
            return null;
        }

        private static string CachedFullInformationText(Scenario scen)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (scen == null)
            {
                // 与原体一致：null 上同样抛 NullReferenceException（宿主已先做 null 早退，不可达）。
                return scen.GetFullInformationText();
            }
            if (State == null || !State.Active || textCache == null)
            {
                bypassed++; if (meter) ModuleProbe.Fallback(Slot);
                return scen.GetFullInformationText();
            }
            try
            {
                if (InputQuiet())
                {
                    TextEntry entry;
                    if (textCache.TryGetValue(scen, out entry) && StampMatches(scen, entry))
                    {
                        ResetSummarized(scen);
                        textHits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return entry.Text;
                    }
                }
                string text = scen.GetFullInformationText();
                textMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                Remember(scen, text);
                return text;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                fallbacks++;
                return scen.GetFullInformationText();
            }
        }

        private static bool StampMatches(Scenario scen, TextEntry entry)
        {
            if (entry == null || !entry.Valid || entry.Text == null) return false;
            if (!object.ReferenceEquals(entry.Language, GetLanguage())) return false;
            if (entry.DevMode != Prefs.DevMode) return false;
            if (!string.Equals(entry.Description, scen.description, StringComparison.Ordinal)) return false;
            if (playerFactionField != null
                && !object.ReferenceEquals(entry.PlayerFaction, playerFactionField.GetValue(scen))) return false;
            if (surfaceLayerField != null
                && !object.ReferenceEquals(entry.SurfaceLayer, surfaceLayerField.GetValue(scen))) return false;
            IList<ScenPart> parts = partsField != null ? partsField.GetValue(scen) as IList<ScenPart> : null;
            if (!object.ReferenceEquals(entry.PartsList, parts)) return false;
            int count = parts != null ? parts.Count : 0;
            if (entry.PartsCount != count) return false;
            return entry.PartsFold == FoldParts(parts);
        }

        private static int FoldParts(IList<ScenPart> parts)
        {
            if (parts == null) return 0;
            int fold = parts.Count * 17 + 31;
            for (int i = 0; i < parts.Count; i++)
            {
                ScenPart part = parts[i];
                int h = part == null ? 0 : RuntimeHelpers.GetHashCode(part);
                fold = unchecked(fold * 31 + h);
            }
            return fold;
        }

        private static void Remember(Scenario scen, string text)
        {
            try
            {
                TextEntry entry;
                if (!textCache.TryGetValue(scen, out entry) || entry == null)
                {
                    entry = new TextEntry();
                    textCache.Add(scen, entry);
                }
                IList<ScenPart> parts = partsField != null ? partsField.GetValue(scen) as IList<ScenPart> : null;
                entry.Text = text;
                entry.Description = scen.description;
                entry.Language = GetLanguage();
                entry.PlayerFaction = playerFactionField != null ? playerFactionField.GetValue(scen) : null;
                entry.SurfaceLayer = surfaceLayerField != null ? surfaceLayerField.GetValue(scen) : null;
                entry.PartsList = parts;
                entry.PartsCount = parts != null ? parts.Count : 0;
                entry.PartsFold = FoldParts(parts);
                entry.DevMode = Prefs.DevMode;
                entry.Valid = true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                fallbacks++;
            }
        }

        // 原体第一步副作用：把所有 AllParts 的 summarized 复位。命中路径逐字照做。
        private static void ResetSummarized(Scenario scen)
        {
            foreach (ScenPart part in scen.AllParts)
            {
                part.summarized = false;
            }
        }

        // 输入静默期：任何输入事件后至少隔一帧才允许命中，确保编辑页的就地改写先被重建。
        private static bool InputQuiet()
        {
            int frame = Time.frameCount;
            bool active;
            try
            {
                Vector2 scroll = Input.mouseScrollDelta;
                active = Input.anyKey || Input.GetMouseButton(0) || Input.GetMouseButton(1)
                    || scroll.x != 0f || scroll.y != 0f;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                return true;
            }
            if (active)
            {
                lastInputFrame = frame;
                return false;
            }
            return frame - lastInputFrame > 1;
        }

        // ── 高度缓存 ────────────────────────────────────────────────────────────
        private static float CachedCalcHeight(string text, float width)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (text == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                return Text.CalcHeight(text, width);
            }
            if (State == null || !State.Active)
            {
                bypassed++; if (meter) ModuleProbe.Fallback(Slot);
                return Text.CalcHeight(text, width);
            }
            try
            {
                int font = (int)Text.Font;
                int anchor = (int)Text.Anchor;
                int wrap = Text.WordWrap ? 1 : 0;
                float scale = Prefs.UIScale;
                for (int i = 0; i < heightCount; i++)
                {
                    HeightEntry e = heightEntries[i];
                    if (e == null || e.Text == null) continue;
                    if (!string.Equals(e.Text, text, StringComparison.Ordinal)) continue;
                    if (e.Width != width || e.Font != font || e.Anchor != anchor
                        || e.Wrap != wrap || e.Scale != scale) continue;
                    heightHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return e.Height;
                }
                heightMisses++;
                if (meter) ModuleProbe.Miss(Slot);
                float height = Text.CalcHeight(text, width);
                HeightEntry slot = heightEntries[heightNext];
                if (slot == null)
                {
                    slot = new HeightEntry();
                    heightEntries[heightNext] = slot;
                    if (heightCount < HeightLimit) heightCount++;
                }
                slot.Text = text;
                slot.Width = width;
                slot.Height = height;
                slot.Font = font;
                slot.Anchor = anchor;
                slot.Wrap = wrap;
                slot.Scale = scale;
                heightNext = (heightNext + 1) % HeightLimit;
                return height;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9151", e);
                fallbacks++;
                return Text.CalcHeight(text, width);
            }
        }

        public static string Report()
        {
            return "G9151 文本命中=" + textHits + "｜文本重建=" + textMisses
                + "｜测量命中=" + heightHits + "｜测量未命中=" + heightMisses
                + "｜旁路=" + bypassed + "｜回落原生=" + fallbacks
                + "｜已改写 文本=" + rewrittenText + " 测量=" + rewrittenHeight
                + "｜高度条目=" + heightCount;
        }
    }
}
