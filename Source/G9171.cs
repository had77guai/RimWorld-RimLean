

//
// ── 本模块针对的重复成本──────────────────────────────────────────────────




//
// ── 现行方法的真实代码形态（按当前版本 IL 指令逐条核对，只读）─────────────────────────────────
//   private void DrawLetters(Rect rect)

















//   ⇒ 每帧固定 3 次 Translator.Translate + 1 次插值字符串（DefaultInterpolatedStringHandler
//     + ToStringAndClear）＋ 每枚信件一行 DoLetterRow。译文与进度串只随
//     （当前语言、开发模式、StudyCompleted）变化，却每帧重算一次。
//
// ── 本模块做什么（Prefix 接管方法体，语义逐条照抄）──────────────────────────
//   1) 三条译文按（语言目录名, 开发模式, StudyCompleted）单槽记忆化；键变即重取。
//   2) 进度标签串 $"{进度}: {状态}" 随译文一起缓存，命中时零插值、零 handler 分配。
//   3) Letters 在一次调用内只取一次并复用（原版同一帧内调 3 次 get_Letters）；
//      其余全部照抄原 IL：rect2 高度、分隔线、count 计算、viewRect、
//      BeginScrollView/EndScrollView、逆序 for 与 DoLetterRow 的实参顺序与取值。
//   4) leftScroll 是私有实例字段：BeginScrollView 前置入、返回后立刻回写（等价于原版 ref，
//      之后不再写，避免覆盖循环内可能的改动）。
//
// ── 行为等价性 ───────────────────────────────────────────────────────────
//   ① 控件序列/像素顺序逐条相同：Label → using Dispose → DrawLineHorizontal → ScrollView → 逐行；
//   ② 所有数值实参逐字相同（rect2.height=Text.LineHeight、+4f、+10f、30f*count、0f）；
//   ③ 译文取值与语言/开发模式/StudyCompleted 一一对应，标签串用同一插值表达式构造 ⇒ 逐字相等；

//   ⑥ 绘制开始前的异常一律 return true 交还原生执行（此时未写 leftScroll，原生照常）；
//      绘制开始后（TextBlock 构造起）的异常原样抛出不再回落，且 EndScrollView 在 finally
//      关闭滚动组配平（已修复：原 catch 一律 return true 会在滚动组未关闭时重跑原方法）。
//
// ── 安全阀 / 降级门 ──────────────────────────────────────────────────────
//   Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一锚点不符 ⇒ 阻止挂载；
//   反射成员或委托建不出来 ⇒ Prefix 直接 return true（原版照跑）。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9171", "学习札记页签译文与进度标签按语言状态记忆化", 1, HostGen.V17)]
    [HarmonyPatch]
    public static class G9171
    {
        public static ModuleState State;

        private const int Slot = 672;

        public const string ContractId = "G9171.VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ.studynotes-memo.v1";

        public const string ContractDescription =
            "消除 ITab_StudyNotes.DrawLetters(Rect) 每帧重复的译文查表与进度标签插值："
            + "该方法每帧调 3 次 Translator.Translate 并用 DefaultInterpolatedStringHandler 拼一次标签串，"
            + "而译文只随（当前语言、开发模式、StudyCompleted）变化。本模块用 Prefix 接管方法体、"
            + "按该三元状态单槽记忆化三条译文与标签串，其余绘制步骤（TextBlock 生命周期、分隔线、"
            + "滚动视图、逆序逐行 DoLetterRow）逐条照抄当前版本 IL。严格等价依据：控件序列与全部数值实参相同、"
            + "标签串用同一插值表达式构造、不增删随机数、不写存档、不跨帧持有对象引用；"
            + "leftScroll 私有字段以「前置入、返回即回写一次」等价原版 ref 语义。"
            + "任一锚点不符即阻止挂载；绘制开始前的异常回落原生执行，绘制开始后原样抛出并在 finally 关闭滚动组。";

        private const string KeyProgress = "StudyNotesTab_StudyProgress";
        private const string KeyCompleted = "StudyNotesTab_StudyProgressCompleted";
        private const string KeyOngoing = "StudyNotesTab_StudyProgressOngoing";

        private static MethodInfo targetMethod;
        private static MethodInfo lettersGetter;
        private static MethodInfo studyCompletedGetter;
        private static MethodInfo doLetterRowMethod;
        private static FieldInfo leftScrollField;
        private static bool resolved;

        private static Func<ITab_StudyNotes, IReadOnlyList<ChoiceLetter>> lettersFn;
        private static Func<ITab_StudyNotes, bool> studyCompletedFn;
        private static DoLetterRowFn doLetterRowFn;

        private delegate void DoLetterRowFn(ITab_StudyNotes instance, Rect rect, ref float y, ChoiceLetter letter, int index);

        private static long hits;
        private static long guardedFallbacks;

        private static bool hasCache;
        private static string cachedLang;
        private static bool cachedDevMode;
        private static bool cachedCompleted;
        private static TaggedString cachedProgress;
        private static TaggedString cachedStatus;
        private static string cachedLabel;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ITab_StudyNotes), "DrawLetters", new[] { typeof(Rect) });
                lettersGetter = AccessTools.Method(typeof(ITab_StudyNotes), "get_Letters", Type.EmptyTypes);
                studyCompletedGetter = AccessTools.Method(typeof(ITab_StudyNotes), "get_StudyCompleted", Type.EmptyTypes);
                doLetterRowMethod = AccessTools.Method(typeof(ITab_StudyNotes), "DoLetterRow",
                    new[] { typeof(Rect), typeof(float).MakeByRefType(), typeof(ChoiceLetter), typeof(int) });
                leftScrollField = AccessTools.Field(typeof(ITab_StudyNotes), "leftScroll");
            }
            catch (Exception)
            {
                targetMethod = null;
                lettersGetter = null;
                studyCompletedGetter = null;
                doLetterRowMethod = null;
                leftScrollField = null;
            }
            try
            {
                if (lettersGetter != null)
                    lettersFn = (Func<ITab_StudyNotes, IReadOnlyList<ChoiceLetter>>)Delegate.CreateDelegate(
                        typeof(Func<ITab_StudyNotes, IReadOnlyList<ChoiceLetter>>), lettersGetter);
                if (studyCompletedGetter != null)
                    studyCompletedFn = (Func<ITab_StudyNotes, bool>)Delegate.CreateDelegate(
                        typeof(Func<ITab_StudyNotes, bool>), studyCompletedGetter);
                if (doLetterRowMethod != null)
                    doLetterRowFn = (DoLetterRowFn)Delegate.CreateDelegate(typeof(DoLetterRowFn), doLetterRowMethod);
            }
            catch (Exception)
            {
                lettersFn = null;
                studyCompletedFn = null;
                doLetterRowFn = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return Targets();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9171 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9171 目标方法缺失：ITab_StudyNotes.DrawLetters(Rect)";
            if (targetMethod.IsStatic)
                return "G9171 极性异常：目标方法应为实例方法（当前 IsStatic=True）";
            if (targetMethod.DeclaringType != typeof(ITab_StudyNotes))
                return "G9171 目标方法声明类型=" + (targetMethod.DeclaringType == null ? "null" : targetMethod.DeclaringType.FullName)
                     + "，要求 RimWorld.ITab_StudyNotes";
            if (targetMethod.ReturnType != typeof(void))
                return "G9171 目标方法返回值=" + targetMethod.ReturnType.Name + "，要求 Void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Rect))
                return "G9171 目标方法形参异常：要求恰好一个 UnityEngine.Rect";
            if (ps[0].Name != "rect")
                return "G9171 目标方法首参名=" + ps[0].Name + "，要求 rect（补丁按形参名绑定）";

            MethodBody body = null;
            try { body = targetMethod.GetMethodBody(); } catch (Exception) { body = null; }
            if (body == null) return "G9171 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9171 目标方法 IL 读取失败";
            if (il.Length != 322)
                return "G9171 目标方法 codeSize=" + il.Length + "，要求 322（当前版本实测基线，方法体已漂移）";
            if (body.LocalVariables.Count != 10)
                return "G9171 目标方法局部变量数=" + body.LocalVariables.Count + "，要求 10（当前版本实测基线）";

            if (lettersGetter == null || lettersGetter.IsStatic)
                return "G9171 成员异常：ITab_StudyNotes.get_Letters 缺失或极性错误";
            if (studyCompletedGetter == null || studyCompletedGetter.IsStatic)
                return "G9171 成员异常：ITab_StudyNotes.get_StudyCompleted 缺失或极性错误";
            if (doLetterRowMethod == null || doLetterRowMethod.IsStatic)
                return "G9171 成员异常：ITab_StudyNotes.DoLetterRow 缺失或极性错误";
            if (leftScrollField == null || leftScrollField.IsStatic)
                return "G9171 成员异常：ITab_StudyNotes.leftScroll 缺失或极性错误";
            if (lettersFn == null)
                return "G9171 委托构建失败：get_Letters（其声明返回类型须为 IReadOnlyList<ChoiceLetter>）";
            if (studyCompletedFn == null)
                return "G9171 委托构建失败：get_StudyCompleted（须返回 Boolean）";
            if (doLetterRowFn == null)
                return "G9171 委托构建失败：DoLetterRow(Rect, ref float, ChoiceLetter, int)";

            MethodInfo pre = typeof(G9171).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9171 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9171 Prefix 返回值=" + pre.ReturnType.Name + "，要求 Boolean";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(ITab_StudyNotes) || pps[1].ParameterType != typeof(Rect))
                return "G9171 Prefix 签名异常：要求 (ITab_StudyNotes __instance, UnityEngine.Rect rect)";
            if (pps[0].Name != "__instance" || pps[1].Name != "rect")
                return "G9171 Prefix 形参名异常：要求 __instance / rect（补丁按形参名绑定）";
            return null;
        }

        private static void EnsureStrings(bool completed)
        {
            string lang = Prefs.LangFolderName;
            bool dev = Prefs.DevMode;
            if (hasCache && cachedCompleted == completed && cachedDevMode == dev && string.Equals(cachedLang, lang))
                return;
            cachedLang = lang;
            cachedDevMode = dev;
            cachedCompleted = completed;
            cachedProgress = Translator.Translate(KeyProgress);
            cachedStatus = Translator.Translate(completed ? KeyCompleted : KeyOngoing);
            cachedLabel = $"{cachedProgress}: {cachedStatus}";
            hasCache = true;
        }

        // ⚠ 极性：自己把原方法体该做的事全做完了才 return false；绘制开始前的异常才可 return true 回落原生执行，
        // 绘制开始后（TextBlock 构造起）的异常原样抛出，EndScrollView 由 finally 配平。
        [HarmonyPrefix]
        private static bool Prefix(ITab_StudyNotes __instance, Rect rect)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool drawingBegun = false;
            bool scrollBegun = false;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (lettersFn == null || studyCompletedFn == null || doLetterRowFn == null || leftScrollField == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }

                bool completed = studyCompletedFn(__instance);
                EnsureStrings(completed);

                Rect rect2 = rect;
                rect2.height = Text.LineHeight;
                drawingBegun = true;
                using (TextBlock textBlock = new TextBlock((TextAnchor)3))
                {
                    Widgets.Label(rect2, cachedLabel);
                }
                Widgets.DrawLineHorizontal(rect.x, rect2.yMax + 4f, rect.width, Color.gray);

                IReadOnlyList<ChoiceLetter> letters = lettersFn(__instance);
                int count = GenCollection.EnumerableNullOrEmpty<ChoiceLetter>(letters) ? 0 : letters.Count;

                Rect rect3 = rect;
                rect3.yMin = rect2.yMax + 10f;
                Rect viewRect = new Rect(0f, 0f, rect.width, 30f * count);
                float num = 0f;

                Vector2 scroll = (Vector2)leftScrollField.GetValue(__instance);
                Widgets.BeginScrollView(rect3, ref scroll, viewRect, true);
                scrollBegun = true;
                leftScrollField.SetValue(__instance, scroll);

                for (int i = count - 1; i >= 0; i--)
                {
                    doLetterRowFn(__instance, viewRect, ref num, letters[i], i);
                }

                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception)
            {
                if (drawingBegun) throw;
                guardedFallbacks++;
                return true;
            }
            finally
            {
                if (scrollBegun) Widgets.EndScrollView();
            }
        }

        public static string Report()
        {
            return "G9171 hits=" + hits + " fallbacks=" + guardedFallbacks + " cached=" + (hasCache ? 1 : 0);
        }
    }
}
