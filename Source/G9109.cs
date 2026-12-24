// ============================================================================
// G9109 · 颜色控件字段名翻译记忆（Verse.Widgets::ColorTextfields）

//   簇 VC-RH-WIDGETS_COLOR_CONTROL_GUI · 频率 HOT_FRAME
//   ExactKey : Assembly-CSharp::Verse.Widgets::ColorTextfields(ref Verse.RectAggregator,



//


//   返回 bool · 8 形参（形参名逐个实读）：
//     [0] ref RectAggregator aggregator        [1] ref Color color


//     [6] Widgets+ColorComponents editable    [7] Widgets+ColorComponents visible



//
//   逐调用点核对（解码原文的实读计数）：
//     Translator::Translate 1（在 6 行循环内，每帧执行 6 次）
//     TaggedString::CapitalizeFirst 1 · TaggedString::op_Implicit 1
//     RectAggregator::get_Rect 2（同一分支内取同一个 Rect 两次）
//     GenUI::GetHeightCached 1 · GenUI::GetWidthCached 1 · Mathf::Max 2
//     Color::RGBToHSV 1 · Color::HSVToRGB 1
//     Widgets::ToIntegerRange 6 · Widgets::Label 2 · Widgets::DelayedTextField 1
//     RectAggregator::NewRow 1 · RectDivider::NewCol 1 · RectDivider::op_Implicit 3
//     String::StartsWith 2 · GUI::GetNameOfFocusedControl 1 · Int32::ToString 2
//
// ── 成本本体（按当前 IL 记账）────────────────────────────────────────────
//   循环 6 行，每行都要 Translate 一次标签文本：语言字典查找 + TaggedString 构造，
//   而同一行标签在同一语言下是常量，每帧重算完全冗余。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────
//   转译器把循环内唯一那处 Translator::Translate 调用原地换成 G9109.TranslateMemo：
//   以「语言对象引用 + 标签串引用」为键做 16 槽直接映射记忆；命中即返回同一个
//   TaggedString 结构体值（不再进字典、不再构造）；换语言即整表作废。
//   状态只写静态字段：不写宿主、不调随机数、不加锁、不跨线程（GUI 主线程）。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────
//   Translate 在给定语言与键下是纯函数：记忆命中交回的正是上一次由同一个
//   Translator::Translate 算出的同一个结构体值 ⇒ 逐字段相同，不重排字段、不做二次加工。
//   键含语言对象引用，切语言即作废（与工程内既有语言失效惯例同款）。
//   ⚠ 已知残差（如实声明）：若语言在同一 LoadedLanguage 实例上原地重载（不经
//   activeLanguage 变更），记忆不会自动失效，此时仍返回上一语言的文本；
//   RimWorld 正常切语言会换实例。同 G9054 的已知残差。
//


//   实读 IL：该插值分支只在 controlName 为空时执行，插值处理器是栈上结构体（无堆分配），
//   真正落到堆上的只有 ToStringAndClear 返回的那个串；要消掉它只能整体接管这 875 字节
//   （含 Label/DelayedTextField/RectDivider/TextBlock 生命周期与 ref buffers 写回），
//   逐条重放的等价风险远大于收益，违反严格等价红线。故改做循环内 Translate 记忆，
//   不动色值换算、不动布局、不动 ref 参数写回。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9109", "颜色控件字段名翻译记忆", 1, HostGen.V17)]
    public static class G9109
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（660）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 659;

        public const string ContractId = "G9109.VC-RH-WIDGETS_COLOR_CONTROL_GUI.color-textfields-translate-memo.v1";

        public const string ContractDescription =
            "承载 Verse.Widgets::ColorTextfields(ref RectAggregator,ref Color,ref string[],ref Color,string,string,ColorComponents,ColorComponents)@0x06003396"
            + "（codeSize=875 / 328 条指令 / 静态 / 返回 bool / 22 个局部变量 / 1 个 finally 块）。\n"
            + "消除的成本：颜色控件 6 行标签每帧都重新查语言字典取翻译文本并构造 TaggedString。\n"
            + "做法：转译器把循环内唯一那处 Translator::Translate 原地换成带记忆的等价实现，按「语言对象 + 标签串」直接映射命中，换语言即作废。\n"
            + "行为严格等价依据：Translate 在给定语言与键下是纯函数，命中交回的就是同一个 TaggedString 结构体值；色值换算、布局、ref 参数写回一字未动。\n"
            + "安全阀：目标方法/成员/IL 锚点任一漂移即不挂载；转译器锚点不符或抛异常一律交还原指令列表。\n"
            + "触发条件：打开颜色选择控件时每帧 OnGUI 绘制。";

        // ── 锚点（2026-12-14 在 1.7 当前 Assembly-CSharp.dll 上只读实算）──
        private const int TargetCodeSize = 875;
        private const int TargetInsns = 328;
        private const int TargetLocals = 22;
        private const int TargetEhClauses = 1;
        private const int TargetCall = 48;
        private const int TargetCallvirt = 3;
        private const int TargetNewobj = 3;
        private const int TargetRet = 3;
        private const int TargetLdstr = 4;
        private const int TargetLdsfld = 27;
        private const int TargetTranslateCalls = 1;
        private const int TargetCapitalizeFirstCalls = 1;
        private const int TargetGetRectCalls = 2;
        private const int TargetLabelCalls = 2;
        private const int TargetDelayedTextFieldCalls = 1;
        private const int TargetToIntegerRangeCalls = 6;
        private const int TargetGetHeightCachedCalls = 1;
        private const int TargetGetWidthCachedCalls = 1;
        private const int TargetRgbToHsvCalls = 1;
        private const int TargetStartsWithCalls = 2;
        private const int TargetFocusedControlCalls = 1;

        private const int SlotCount = 16;

        private static MethodInfo targetMethod;
        private static MethodInfo memoMethod;
        private static Type widgetsType;
        private static Type rectAggregatorType;
        private static Type colorComponentsType;
        private static bool resolved;

        private static long calls;
        private static long hits;
        private static long misses;
        private static long languageRebuilds;
        private static long transpiled;
        private static long transpileFallbacks;

        // 直接映射记忆：键为标签串引用，值即原 Translate 的结构体返回值。
        // 只在语言对象变更时整表作废；不持有宿主引用、不跨存档。
        private static readonly string[] MemoKeys = new string[SlotCount];
        private static readonly TaggedString[] MemoValues = new TaggedString[SlotCount];
        private static object memoLanguage;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                widgetsType = typeof(Widgets);
                // 嵌套类型可能是 protected/internal：走 AccessTools.Inner 反射取，不写 typeof(Widgets.ColorComponents)
                colorComponentsType = AccessTools.Inner(widgetsType, "ColorComponents");
                rectAggregatorType = AccessTools.TypeByName("Verse.RectAggregator");
                if (rectAggregatorType == null || colorComponentsType == null) return;

                // 不按方法名假定单一重载：逐个核 8 形参的类型与 STATIC 极性
                MethodInfo[] cands = widgetsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < cands.Length; i++)
                {
                    MethodInfo m = cands[i];
                    if (m.Name != "ColorTextfields") continue;
                    if (!m.IsStatic) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 8) continue;
                    if (ps[0].ParameterType != rectAggregatorType.MakeByRefType()) continue;
                    if (ps[1].ParameterType != typeof(Color).MakeByRefType()) continue;
                    if (ps[2].ParameterType != typeof(string[]).MakeByRefType()) continue;
                    if (ps[3].ParameterType != typeof(Color).MakeByRefType()) continue;
                    if (ps[4].ParameterType != typeof(string)) continue;
                    if (ps[5].ParameterType != typeof(string)) continue;
                    if (ps[6].ParameterType != colorComponentsType) continue;
                    if (ps[7].ParameterType != colorComponentsType) continue;
                    targetMethod = m;
                    break;
                }
                memoMethod = AccessTools.Method(typeof(G9109), "TranslateMemo", new[] { typeof(string) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                memoMethod = null;
                if (State != null) State.Reason = "G9109 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：目标方法在运行期解析，故显式挂补丁（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo trans = AccessTools.Method(typeof(G9109), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        // =================================================================
        // 记忆本体：命中即返回同一个结构体值；未命中照原样调 Translator.Translate。
        // 直接映射（不建字典、不哈希整串内容），最坏情况只是不命中、绝不会给错值。
        // =================================================================
        private static TaggedString TranslateMemo(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (key == null) { if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(key); }
            // 模块未启用（运行时被关掉）即完全退回原生，不留半生效状态。
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(key); }

            object lang = LanguageDatabase.activeLanguage;
            if (!ReferenceEquals(lang, memoLanguage))
            {
                memoLanguage = lang;
                for (int i = 0; i < SlotCount; i++)
                {
                    MemoKeys[i] = null;
                    MemoValues[i] = default(TaggedString);
                }
                languageRebuilds++;
            }

            int slot = key.GetHashCode() & (SlotCount - 1);
            if (ReferenceEquals(MemoKeys[slot], key))
            {
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return MemoValues[slot];
            }

            TaggedString value = Translator.Translate(key);
            MemoKeys[slot] = key;
            MemoValues[slot] = value;
            if (meter) ModuleProbe.Miss(Slot);
            misses++;
            return value;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9109 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (widgetsType == null)
                return "G9109 目标类型缺失：Verse.Widgets";
            if (rectAggregatorType == null)
                return "G9109 依赖类型缺失：Verse.RectAggregator";
            if (colorComponentsType == null)
                return "G9109 依赖类型缺失：Verse.Widgets+ColorComponents（嵌套类型反射未取到）";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9109 目标方法缺失：Widgets::ColorTextfields(8 形参)";
            if (t.DeclaringType != widgetsType)
                return "G9109 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 当前版本 mdStatic=True：静态目标方法，不注入 __instance / __0。
            if (!t.IsStatic)
                return "G9109 目标极性错误：实测 ColorTextfields 为静态方法（mdStatic=True）";
            if (t.ReturnType != typeof(bool))
                return "G9109 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Boolean";

            ParameterInfo[] tp = t.GetParameters();
            if (tp.Length != 8)
                return "G9109 目标形参个数异常：" + tp.Length + "，实测 8";
            if (tp[0].ParameterType != rectAggregatorType.MakeByRefType() || tp[0].Name != "aggregator")
                return "G9109 形参0异常：要求 ref Verse.RectAggregator aggregator，现为 " + tp[0].ParameterType.Name + " " + tp[0].Name;
            if (tp[1].ParameterType != typeof(Color).MakeByRefType() || tp[1].Name != "color")
                return "G9109 形参1异常：要求 ref UnityEngine.Color color，现为 " + tp[1].ParameterType.Name + " " + tp[1].Name;
            if (tp[2].ParameterType != typeof(string[]).MakeByRefType() || tp[2].Name != "buffers")
                return "G9109 形参2异常：要求 ref string[] buffers，现为 " + tp[2].ParameterType.Name + " " + tp[2].Name;
            if (tp[3].ParameterType != typeof(Color).MakeByRefType() || tp[3].Name != "colorBuffer")
                return "G9109 形参3异常：要求 ref UnityEngine.Color colorBuffer，现为 " + tp[3].ParameterType.Name + " " + tp[3].Name;
            if (tp[4].ParameterType != typeof(string) || tp[4].Name != "previousFocusedControlName")
                return "G9109 形参4异常：要求 string previousFocusedControlName，现为 " + tp[4].ParameterType.Name + " " + tp[4].Name;
            if (tp[5].ParameterType != typeof(string) || tp[5].Name != "controlName")
                return "G9109 形参5异常：要求 string controlName，现为 " + tp[5].ParameterType.Name + " " + tp[5].Name;
            if (tp[6].ParameterType != colorComponentsType || tp[6].Name != "editable")
                return "G9109 形参6异常：要求 Widgets+ColorComponents editable，现为 " + tp[6].ParameterType.Name + " " + tp[6].Name;
            if (tp[7].ParameterType != colorComponentsType || tp[7].Name != "visible")
                return "G9109 形参7异常：要求 Widgets+ColorComponents visible，现为 " + tp[7].ParameterType.Name + " " + tp[7].Name;

            if (memoMethod == null)
                return "G9109 辅助方法缺失：TranslateMemo(string)";
            if (!memoMethod.IsStatic || memoMethod.ReturnType != typeof(TaggedString))
                return "G9109 TranslateMemo 形态异常：要求 static TaggedString TranslateMemo(string)";
            ParameterInfo[] mp = memoMethod.GetParameters();
            if (mp.Length != 1 || mp[0].ParameterType != typeof(string))
                return "G9109 TranslateMemo 形参形态异常：要求单个 string";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9109 锚点：ColorTextfields codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9109 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int nCall = S062IlScan.CountOp(t, "call");
            if (nCall != TargetCall)
                return "G9109 锚点：call=" + nCall + "，1.7 实测 " + TargetCall;
            int nCallvirt = S062IlScan.CountOp(t, "callvirt");
            if (nCallvirt != TargetCallvirt)
                return "G9109 锚点：callvirt=" + nCallvirt + "，1.7 实测 " + TargetCallvirt;
            int nNewobj = S062IlScan.CountOp(t, "newobj");
            if (nNewobj != TargetNewobj)
                return "G9109 锚点：newobj=" + nNewobj + "，1.7 实测 " + TargetNewobj;
            int nRet = S062IlScan.CountOp(t, "ret");
            if (nRet != TargetRet)
                return "G9109 锚点：ret=" + nRet + "，1.7 实测 " + TargetRet;
            int nLdstr = S062IlScan.CountOp(t, "ldstr");
            if (nLdstr != TargetLdstr)
                return "G9109 锚点：ldstr=" + nLdstr + "，1.7 实测 " + TargetLdstr;
            int nLdsfld = S062IlScan.CountOp(t, "ldsfld");
            if (nLdsfld != TargetLdsfld)
                return "G9109 锚点：ldsfld=" + nLdsfld + "，1.7 实测 " + TargetLdsfld;

            int nTr = S062IlScan.CountCall(t, "Translate", "Translator");
            if (nTr != TargetTranslateCalls)
                return "G9109 锚点：Translator::Translate=" + nTr + "，1.7 实测 " + TargetTranslateCalls + "（本模块只认这一处）";
            int nCap = S062IlScan.CountCall(t, "CapitalizeFirst", "TaggedString");
            if (nCap != TargetCapitalizeFirstCalls)
                return "G9109 锚点：TaggedString::CapitalizeFirst=" + nCap + "，1.7 实测 " + TargetCapitalizeFirstCalls;
            int nRect = S062IlScan.CountCall(t, "get_Rect", "RectAggregator");
            if (nRect != TargetGetRectCalls)
                return "G9109 锚点：RectAggregator::get_Rect=" + nRect + "，1.7 实测 " + TargetGetRectCalls;
            int nLabel = S062IlScan.CountCall(t, "Label", "Widgets");
            if (nLabel != TargetLabelCalls)
                return "G9109 锚点：Widgets::Label=" + nLabel + "，1.7 实测 " + TargetLabelCalls;
            int nDtf = S062IlScan.CountCall(t, "DelayedTextField", "Widgets");
            if (nDtf != TargetDelayedTextFieldCalls)
                return "G9109 锚点：Widgets::DelayedTextField=" + nDtf + "，1.7 实测 " + TargetDelayedTextFieldCalls;
            int nTir = S062IlScan.CountCall(t, "ToIntegerRange", "Widgets");
            if (nTir != TargetToIntegerRangeCalls)
                return "G9109 锚点：Widgets::ToIntegerRange=" + nTir + "，1.7 实测 " + TargetToIntegerRangeCalls;
            int nHc = S062IlScan.CountCall(t, "GetHeightCached", "GenUI");
            if (nHc != TargetGetHeightCachedCalls)
                return "G9109 锚点：GenUI::GetHeightCached=" + nHc + "，1.7 实测 " + TargetGetHeightCachedCalls;
            int nWc = S062IlScan.CountCall(t, "GetWidthCached", "GenUI");
            if (nWc != TargetGetWidthCachedCalls)
                return "G9109 锚点：GenUI::GetWidthCached=" + nWc + "，1.7 实测 " + TargetGetWidthCachedCalls;
            int nHsv = S062IlScan.CountCall(t, "RGBToHSV", "Color");
            if (nHsv != TargetRgbToHsvCalls)
                return "G9109 锚点：Color::RGBToHSV=" + nHsv + "，1.7 实测 " + TargetRgbToHsvCalls;
            int nSw = S062IlScan.CountCall(t, "StartsWith", "String");
            if (nSw != TargetStartsWithCalls)
                return "G9109 锚点：String::StartsWith=" + nSw + "，1.7 实测 " + TargetStartsWithCalls;
            int nFocus = S062IlScan.CountCall(t, "GetNameOfFocusedControl", "GUI");
            if (nFocus != TargetFocusedControlCalls)
                return "G9109 锚点：GUI::GetNameOfFocusedControl=" + nFocus + "，1.7 实测 " + TargetFocusedControlCalls;

            MethodBody body = t.GetMethodBody();
            if (body == null)
                return "G9109 锚点：目标方法无 IL 方法体";
            if (body.LocalVariables == null || body.LocalVariables.Count != TargetLocals)
                return "G9109 锚点：局部变量数=" + (body.LocalVariables == null ? -1 : body.LocalVariables.Count) + "，1.7 实测 " + TargetLocals;
            if (body.ExceptionHandlingClauses == null || body.ExceptionHandlingClauses.Count != TargetEhClauses)
                return "G9109 锚点：异常处理块数=" + (body.ExceptionHandlingClauses == null ? -1 : body.ExceptionHandlingClauses.Count) + "，1.7 实测 " + TargetEhClauses;

            // ── 结构锚点：Translate 调用点必须紧跟在 labels[i] 取元素之后，且全方法唯一 ──
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9109 锚点：IL 解码失败（" + derr + "）";
            int trAt = -1;
            int trSeen = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase callee = decoded[i].Operand as MethodBase;
                if (callee == null || !decoded[i].Op.Equals(OpCodes.Call)) continue;
                if (callee.Name == "Translate" && S062IlScan.TypeIs(callee.DeclaringType, "Translator"))
                {
                    trSeen++;
                    trAt = i;
                }
            }
            if (trSeen != TargetTranslateCalls || trAt < 3)
                return "G9109 锚点：Translate 调用点计数=" + trSeen + "（要求 " + TargetTranslateCalls + "），或位置过前";
            if (!decoded[trAt - 1].Op.Equals(OpCodes.Ldelem_Ref))
                return "G9109 锚点：Translate 前一指令不是 ldelem.ref（标签数组取元素形态已变）";
            if (!decoded[trAt - 2].Op.Equals(OpCodes.Ldloc_S))
                return "G9109 锚点：Translate 前二指令不是 ldloc.s（循环下标形态已变）";
            if (!decoded[trAt - 3].Op.Equals(OpCodes.Ldsfld))
                return "G9109 锚点：Translate 前三指令不是 ldsfld（标签表形态已变）";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (AccessTools.Method(widgetsType, "ColorTextfieldsX") != null)
                return "G9109 负对照失守：编造方法 ColorTextfieldsX 竟然存在（判据空转）";
            if (AccessTools.Method(typeof(G9109), "TranslateMemoX", new[] { typeof(string) }) != null)
                return "G9109 负对照失守：编造辅助方法 TranslateMemoX 竟然存在（判据空转）";

            // ── Transpiler 签名 ──
            MethodInfo tr = AccessTools.Method(typeof(G9109), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic)
                return "G9109 Transpiler 方法缺失或非静态";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9109 Transpiler 返回类型必须为 IEnumerable<CodeInstruction>";
            ParameterInfo[] trp = tr.GetParameters();
            if (trp.Length != 1 || trp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9109 Transpiler 必须接收单个 IEnumerable<CodeInstruction> 参数";
            return null;
        }

        public static void Clear()
        {
            calls = 0;
            hits = 0;
            misses = 0;
            languageRebuilds = 0;
            transpiled = 0;
            transpileFallbacks = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                MemoKeys[i] = null;
                MemoValues[i] = default(TaggedString);
            }
            memoLanguage = null;
        }

        public static string Report()
        {
            return "G9109 翻译调用=" + calls + "｜记忆命中=" + hits + "｜未命中=" + misses
                 + "｜换语言作废=" + languageRebuilds + "｜已转译=" + transpiled + "｜转译放行=" + transpileFallbacks;
        }

        // =================================================================
        // 转译器：一处原地替换，锚点不符则整段放行（绝不半改）。
        // =================================================================
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                MethodInfo memo = memoMethod;
                if (memo == null)
                {
                    transpileFallbacks++;
                    return original;
                }
                List<CodeInstruction> result = new List<CodeInstruction>(original.Count);
                int swaps = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    MethodBase callee = ci.operand as MethodBase;
                    if (callee != null && ci.opcode == OpCodes.Call && IsTranslatorTranslate(callee))
                    {
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, memo);
                        rep.labels.AddRange(ci.labels);
                        rep.blocks.AddRange(ci.blocks);
                        result.Add(rep);
                        swaps++;
                        continue;
                    }
                    result.Add(ci);
                }
                if (swaps != TargetTranslateCalls)
                {
                    transpileFallbacks++;
                    return original; // 锚点不符：整段放行
                }
                transpiled++;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9109", e);
                transpileFallbacks++;
                return original;
            }
        }

        private static bool IsTranslatorTranslate(MethodBase m)
        {
            if (m == null) return false;
            if (m.Name != "Translate") return false;
            if (m.DeclaringType != typeof(Translator)) return false;
            MethodInfo mi = m as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(TaggedString)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(string);
        }
    }
}
