// ============================================================================
// G9083 · Verse.ProfilerUI.ProfilerSettingsDrawer::DrawTargets(ref float,float,bool)
//          目标筛选区绘制：匹配文本投影复用
//


//
// ── IL 实读（2026-12-14：逐条解码 719 字节 / 253 条指令）────────────────────────
//   形态：实例方法（mdStatic=False），形参 (ref float y, float w, bool enabled)，返回 System.Void。


//      值类型初始化（不是分配），另 5 次（1 个 Dialog_ProfilerAssemblies 构造、3 个 Func/Action
//      委托、1 个 <>c__DisplayClass41_0）全部在点击分支里，不是每帧执行。每帧真实发生的托管堆分配是：
//        · InstrumentationStats() 内部的多段 ToString/拼接（在被调方体内，本模块不可达）
//        · text3 = targetsMatchText + " / " + text2 的一次 String.Concat
//   结构（按原指令序归纳）：



















//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────
//   Prefix 按原指令序整体重放 DrawTargets，并：
//     ① text3 的三段拼接改为按值缓存（targetsMatchText / text2 两个键逐字符相等才命中）；
//     ② Apply 分支的闭包与 Action 改为一次性缓存：静态 pendingTargets + 静态 Action，
//        Change 是同步调用后即丢弃（实读 Change 体：change(); ProfilerPrefs.Apply(); ProfilerPrefs.Save();），
//        故复用同一委托无观测差异（原版每次点击分配 DisplayClass + Action 各一个）。
//


//     —— 私有非虚实例方法在同类内对 this 调用，编译器发 call。
//
// ── 为什么等价（逐条对 IL 核对）──────────────────────────────────────────────
//   · 每一次控件调用、每一个 Rect 分量、每一个颜色/字体/锚点实参与原指令逐条对应；
//   · ref y 的读点与写点次序照抄（原版把 ref y 的地址压栈贯穿全方法，本重放同样每次经 ref 读写）；
//   · 抽屉字段一律经 FieldRef 现读现写，不缓存在局部里冒充（targetsMatchText / targetsUnmatchedText
//     在原版里被读两次，本重放也读两次）；
//   · 缓存键是两个输入串的值：字符串拼接的结果只由这两个值决定，命中值与重算值逐字符相等。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 未做运行期影子校验：热路径上再跑一遍原版会让成本翻倍，与目的相反；改为在 Validate 里
//     对缓存函数做一次自检（命中值必须等于直接拼接值），不一致即 BLOCK。
//   · InstrumentationStats() 的内部多段分配仍每帧发生：成本在被调方方法体内，Prefix 无法消除

//   · ProfilerGui.Width 的测量结果未缓存：它依赖 Text.fontStyles 与 GuiBackend.Current 的当前状态，

//   · 异常回落：重放途中宿主自身抛异常时 catch 后 return true，原版会再执行一遍（fail-safe 方向）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Gate 关闭 / 成员缺失 / 未通过 Validate / 重入 / 任何异常 ⇒ 一律 return true 交还原生执行；
//   Validate 在锚点漂移时返回 BLOCK 字符串，模块自停用（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9083", "目标筛选区的匹配文本投影复用", 1, HostGen.V17)]
    public static class G9083
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（840）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 839;

        public const string ContractId = "G9083.VC-RH-PROFILER_SETTINGS_DRAWER.drawtargets-text-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::DrawTargets(ref float,float,bool)@0x06003E90"
            + "（1.7 实测 codeSize=719 / 253 条指令 / 实例方法 / 形参 y,w,enabled / 返回 System.Void）。\n"
            + "消除的成本：每帧一次的 targetsMatchText + \" / \" + InstrumentationStats 三段拼接分配，"
            + "以及 Apply 分支每次点击的闭包与 Action 分配。\n"
            + "做法：Prefix 按原指令序整体重放 DrawTargets；匹配文本按两个输入串的值缓存，Apply 的委托一次性缓存。\n"
            + "行为严格等价依据：控件调用次序与实参逐条照抄、ref y 读写点次序一致、抽屉字段现读现写、"
            + "缓存键为输入串的值（拼接结果只由它们决定）、Change 同步调用后丢弃委托。\n"
            + "安全阀：Gate 关闭、成员缺失、未通过 Validate、重入或任何异常 => return true 交还原生执行。\n"
            + "触发条件：性能分析器设置抽屉每帧重绘目标筛选区时（HOT_FRAME）。";

        // ── 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 719;
        private const int TargetChipCalls = 2;
        private const int TargetLabelCalls = 5;
        private const int TargetAreaCalls = 1;
        private const int TargetWidthCalls = 1;
        private const int TargetRefreshCalls = 2;
        private const int TargetStatsCalls = 1;
        private const int TargetSplitCalls = 1;
        private const int TargetChangeCalls = 1;
        private const int TargetTryRemoveCalls = 1;
        private const int TargetAddCalls = 1;
        private const int TargetFontSets = 2;

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo refreshMethod;
        private static MethodInfo splitMethod;
        private static MethodInfo changeMethod;
        private static MethodInfo statsMethod;

        private static AccessTools.FieldRef<ProfilerSettingsDrawer, string> targetsDraftRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, bool> targetsDirtyRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, string> targetsMatchTextRef;
        private static AccessTools.FieldRef<ProfilerSettingsDrawer, string> targetsUnmatchedTextRef;

        private static RefreshFn refreshFn;
        private static SplitFn splitFn;
        private static ChangeFn changeFn;
        private static StatsFn statsFn;
        private static Action applyAction;

        // 匹配文本缓存：两个键都按值比较，命中值与重算值逐字符相等。
        private static bool matchValid;
        private static string matchKeyText;
        private static string matchKeyStats;
        private static string matchResult;

        // Apply 分支的等价载体：Change 同步调用后即丢弃，故复用同一委托。
        private static List<string> pendingTargets;

        private static bool resolved;
        private static bool ready;
        private static bool inFlight;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不触碰运行态对象（存档中途启用安全）。
        private static long hits, passes, bypassed, fallbacks, textHits, textMisses;

        private delegate void RefreshFn(ProfilerSettingsDrawer inst);
        private delegate List<string> SplitFn(string text);
        private delegate void ChangeFn(Action change);
        private delegate string StatsFn();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                // 不按方法名假定单一重载：逐个按精确签名取，取不到即 null（Validate 报 BLOCK）。
                targetMethod = AccessTools.Method(drawerType, "DrawTargets", new[]
                {
                    typeof(float).MakeByRefType(), typeof(float), typeof(bool)
                });
                refreshMethod = AccessTools.Method(drawerType, "RefreshTargetMatches", Type.EmptyTypes);
                splitMethod = AccessTools.Method(drawerType, "SplitTargets", new[] { typeof(string) });
                changeMethod = AccessTools.Method(drawerType, "Change", new[] { typeof(Action) });
                statsMethod = AccessTools.Method(drawerType, "InstrumentationStats", Type.EmptyTypes);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9083 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁，不依赖类处理器（无 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9083), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9083 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9083 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9083 目标方法缺失：ProfilerSettingsDrawer::DrawTargets(ref float,float,bool)";
            if (t.DeclaringType != drawerType)
                return "G9083 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9083 目标极性错误：DrawTargets 实测为实例方法，Prefix 必须用 __instance";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3)
                return "G9083 目标形参数量异常：" + ps.Length + "，实测 3";
            if (ps[0].ParameterType != typeof(float).MakeByRefType()) return "G9083 形参0 类型异常：" + ps[0].ParameterType + "，实测 ref float";
            if (ps[1].ParameterType != typeof(float)) return "G9083 形参1 类型异常：" + ps[1].ParameterType + "，实测 float";
            if (ps[2].ParameterType != typeof(bool)) return "G9083 形参2 类型异常：" + ps[2].ParameterType + "，实测 bool";
            if (ps[0].Name != "y" || ps[1].Name != "w" || ps[2].Name != "enabled")
                return "G9083 目标形参名异常：" + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name + "，实测 y/w/enabled（Harmony 按名绑定）";
            if (t.ReturnType != typeof(void))
                return "G9083 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Void";

            if (refreshMethod == null) return "G9083 私有实例方法 RefreshTargetMatches() 缺失";
            if (refreshMethod.IsStatic) return "G9083 RefreshTargetMatches 极性不符：实测为实例方法";
            if (splitMethod == null) return "G9083 私有静态方法 SplitTargets(string) 缺失";
            if (!splitMethod.IsStatic) return "G9083 SplitTargets 极性不符：实测为静态方法";
            if (changeMethod == null) return "G9083 私有静态方法 Change(System.Action) 缺失";
            if (!changeMethod.IsStatic) return "G9083 Change 极性不符：实测为静态方法";
            if (statsMethod == null) return "G9083 私有静态方法 InstrumentationStats() 缺失";
            if (!statsMethod.IsStatic) return "G9083 InstrumentationStats 极性不符：实测为静态方法";

            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9083 无法读取目标方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9083 无法读取目标 IL";
            if (il.Length != TargetCodeSize)
                return "G9083 锚点：DrawTargets codeSize=" + il.Length + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";

            int cChip = CountToken(t, MethodToken(typeof(ProfilerGui), "Chip", new[]
            {
                typeof(Rect), typeof(string), typeof(bool), typeof(bool), typeof(Color?)
            }), 0x28);
            if (cChip != TargetChipCalls) return "G9083 锚点：call ProfilerGui.Chip=" + cChip + "，期望 " + TargetChipCalls;
            int cLabel = CountToken(t, MethodToken(typeof(ProfilerGui), "Label", new[]
            {
                typeof(Rect), typeof(string), typeof(Color), typeof(TextAnchor), typeof(GameFont)
            }), 0x28);
            if (cLabel != TargetLabelCalls) return "G9083 锚点：call ProfilerGui.Label=" + cLabel + "，期望 " + TargetLabelCalls;
            int cArea = CountToken(t, MethodToken(typeof(Widgets), "TextArea", new[] { typeof(Rect), typeof(string), typeof(bool) }), 0x28);
            if (cArea != TargetAreaCalls) return "G9083 锚点：call Widgets.TextArea=" + cArea + "，期望 " + TargetAreaCalls;
            int cWidth = CountToken(t, MethodToken(typeof(ProfilerGui), "Width", new[] { typeof(string), typeof(GameFont) }), 0x28);
            if (cWidth != TargetWidthCalls) return "G9083 锚点：call ProfilerGui.Width=" + cWidth + "，期望 " + TargetWidthCalls;
            
            
            int cRefresh = CountToken(t, refreshMethod.MetadataToken, 0x28);
            if (cRefresh != TargetRefreshCalls) return "G9083 锚点：call RefreshTargetMatches=" + cRefresh + "，期望 " + TargetRefreshCalls;
            int cStats = CountToken(t, statsMethod.MetadataToken, 0x28);
            if (cStats != TargetStatsCalls) return "G9083 锚点：call InstrumentationStats=" + cStats + "，期望 " + TargetStatsCalls;
            int cSplit = CountToken(t, splitMethod.MetadataToken, 0x28);
            if (cSplit != TargetSplitCalls) return "G9083 锚点：call SplitTargets=" + cSplit + "，期望 " + TargetSplitCalls;
            int cChange = CountToken(t, changeMethod.MetadataToken, 0x28);
            if (cChange != TargetChangeCalls) return "G9083 锚点：call Change=" + cChange + "，期望 " + TargetChangeCalls;
            int cFont = CountToken(t, MethodToken(typeof(Verse.Text), "set_Font", new[] { typeof(GameFont) }), 0x28);
            if (cFont != TargetFontSets) return "G9083 锚点：call Text.set_Font=" + cFont + "，期望 " + TargetFontSets;
            int cPrefix = CountLdstr(t, "FrameProfilerTargets");
            if (cPrefix != 1) return "G9083 锚点：ldstr \"FrameProfilerTargets\" =" + cPrefix + "，期望 1";

            // 负对照：判据必须能失败，否则是恒真闸。
            if (AccessTools.Method(drawerType, "DrawTargetsX", new[]
                {
                    typeof(float).MakeByRefType(), typeof(float), typeof(bool)
                }) != null)
                return "G9083 负对照失守：编造方法 DrawTargetsX 竟然存在（判据空转）";
            if (CountToken(t, refreshMethod.MetadataToken, 0x6F) != 0)
                return "G9083 负对照失守：callvirt RefreshTargetMatches 非零（调用形态判据空转）";

            MethodInfo pre = typeof(G9083).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9083 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool)) return "G9083 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4)
                return "G9083 Prefix 参数数量异常：" + pp.Length + "，需 __instance + 3 形参";
            if (pp[0].Name != "__instance" || pp[0].ParameterType != drawerType)
                return "G9083 Prefix 缺 __instance（或类型不符）";
            if (pp[1].ParameterType != typeof(float).MakeByRefType() || pp[2].ParameterType != typeof(float)
                || pp[3].ParameterType != typeof(bool))
                return "G9083 Prefix 签名与目标不匹配（需 ref float / float / bool）";

            // 全部解析与锚点通过后，才建立运行期快路径句柄。
            try
            {
                targetsDraftRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, string>("targetsDraft");
                targetsDirtyRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, bool>("targetsDirty");
                targetsMatchTextRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, string>("targetsMatchText");
                targetsUnmatchedTextRef = AccessTools.FieldRefAccess<ProfilerSettingsDrawer, string>("targetsUnmatchedText");
                refreshFn = (RefreshFn)Delegate.CreateDelegate(typeof(RefreshFn), refreshMethod);
                splitFn = (SplitFn)Delegate.CreateDelegate(typeof(SplitFn), splitMethod);
                changeFn = (ChangeFn)Delegate.CreateDelegate(typeof(ChangeFn), changeMethod);
                statsFn = (StatsFn)Delegate.CreateDelegate(typeof(StatsFn), statsMethod);
                applyAction = ApplyTargets;
            }
            catch (Exception ex)
            {
                return "G9083 运行期句柄建立失败：" + Gate.Desc(ex);
            }
            if (targetsDraftRef == null || targetsDirtyRef == null || targetsMatchTextRef == null
                || targetsUnmatchedTextRef == null || refreshFn == null || splitFn == null
                || changeFn == null || statsFn == null || applyAction == null)
                return "G9083 运行期句柄建立失败：存在 null 句柄";

            // 缓存自检（一次性影子校验点）：命中值必须与直接拼接逐字符一致。
            matchValid = false;
            string probe1 = MatchTextCached("a", "b");
            string probe2 = MatchTextCached("a", "b");
            bool ok = string.Equals(probe1, "a / b") && string.Equals(probe2, "a / b") && ReferenceEquals(probe1, probe2);
            matchValid = false;
            matchKeyText = null;
            matchKeyStats = null;
            matchResult = null;
            if (!ok) return "G9083 缓存自检失败：命中值与直接拼接不一致";

            ready = true;
            return null;
        }

        private static int MethodToken(Type type, string name, Type[] args)
        {
            if (type == null) return 0;
            MethodInfo m = args == null ? AccessTools.Method(type, name) : AccessTools.Method(type, name, args);
            return m == null ? 0 : m.MetadataToken;
        }

        // 记号锚点：只认「给定 opcode 后紧跟 4 字节 token」的指令，按 token 精确比对。
        // 跨程序集成员的 token 与本地 MethodDef 不是同一编号空间，故只用于同程序集成员。
        private static int CountToken(MethodBase host, int token, byte opcode)
        {
            if (host == null || token == 0) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int n = 0;
            for (int i = 1; i + 4 < il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == (byte)(token & 0xFF) && il[i + 1] == (byte)((token >> 8) & 0xFF)
                    && il[i + 2] == (byte)((token >> 16) & 0xFF) && il[i + 3] == (byte)((token >> 24) & 0xFF)) n++;
            }
            return n;
        }

        
        private static int CountLdstr(MethodBase host, string want)
        {
            if (host == null || want == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x72) continue;
                int tok = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                string s;
                try { s = host.Module.ResolveString(tok); }
                catch (Exception e) { Probe.ReportException(Slot, "G9083", e); continue; }
                if (string.Equals(s, want)) n++;
            }
            return n;
        }

        // 匹配文本：两个输入串逐字符相等即复用上次结果（拼接结果只由这两个值决定）。
        private static string MatchTextCached(string matchText, string stats)
        {
            if (matchValid && string.Equals(matchText, matchKeyText) && string.Equals(stats, matchKeyStats))
            {
                textHits++;
                return matchResult;
            }
            textMisses++;
            string text = matchText + " / " + stats;
            matchValid = true;
            matchKeyText = matchText;
            matchKeyStats = stats;
            matchResult = text;
            return text;
        }

        // Apply 分支的等价复刻：读的是同一个 Current、写的是同一个字段、同一个 List 引用。
        private static void ApplyTargets()
        {
            ProfilerPrefs.Current.instrumentationTargets = pendingTargets;
        }

        // 整体重放：与原版逐段对应，差异只在①匹配文本缓存②Apply 委托复用。
        [HarmonyPrefix]
        private static bool Prefix(ProfilerSettingsDrawer __instance, ref float y, float w, bool enabled)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || __instance == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
            if (inFlight) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 重入：不接管，交还原版
            inFlight = true;
            float savedY = y;   // 重放前存档：异常交还原版时从入口 y 重跑，避免布局下移
            try
            {
                ProfilerGui.Label(new Rect(14f, y + 4f, w - 28f, 18f), "Filters",
                    enabled ? ProfilerGui.TextMain : ProfilerGui.TextDisabled);
                if (ProfilerGui.Chip(new Rect(w - 14f - 82f, y + 2f, 82f, 20f), "Assemblies...", false, enabled))
                {
                    Find.WindowStack.TryRemove(typeof(Dialog_ProfilerAssemblies), true);
                    Find.WindowStack.Add(new Dialog_ProfilerAssemblies(
                        () => targetsDraftRef(__instance) ?? "",
                        delegate (string draftValue)
                        {
                            targetsDraftRef(__instance) = draftValue;
                            refreshFn(__instance);
                        }));
                }
                ProfilerGui.Label(new Rect(14f, y + 20f, w - 28f, 18f),
                    "Assembly!Type.Full.Name::Method. One per line. Supports * and ? wildcards.",
                    ProfilerGui.TextFaint);
                y += 40f;

                Rect rect = new Rect(14f, y, w - 28f, 96f);
                ProfilerGui.Bordered(rect, ProfilerGui.FieldBackground, ProfilerGui.Divider);
                Verse.Text.Font = GameFont.Tiny;
                UnityEngine.GUI.SetNextControlName("FrameProfilerTargets");
                string text = Widgets.TextArea(GenUI.ContractedBy(rect, 1f), targetsDraftRef(__instance) ?? "", !enabled);
                Verse.Text.Font = GameFont.Small;
                if (text != targetsDraftRef(__instance))
                {
                    targetsDraftRef(__instance) = text;
                    refreshFn(__instance);
                }
                y += 100f;

                bool flag = targetsDirtyRef(__instance) && enabled;
                float num = w - 28f - (flag ? 60f : 0f);
                string text2 = statsFn();
                string text3 = MatchTextCached(targetsMatchTextRef(__instance), text2);
                bool flag2 = ProfilerGui.Width(text3) > num;
                ProfilerGui.Label(new Rect(14f, y, num, 20f), flag2 ? targetsMatchTextRef(__instance) : text3,
                    ProfilerGui.TextFaint);
                if (flag && ProfilerGui.Chip(new Rect(w - 14f - 52f, y, 52f, 20f), "Apply"))
                {
                    pendingTargets = splitFn(targetsDraftRef(__instance));
                    changeFn(applyAction);
                    refreshFn(__instance);
                }
                y += 22f;

                if (flag2)
                {
                    ProfilerGui.Label(new Rect(14f, y - 4f, w - 28f, 20f), text2, ProfilerGui.TextFaint);
                    y += 18f;
                }
                string unmatched = targetsUnmatchedTextRef(__instance);
                if (unmatched.Length > 0)
                {
                    ProfilerGui.Label(new Rect(14f, y, w - 28f, 18f), targetsUnmatchedTextRef(__instance),
                        ProfilerGui.Regression);
                    y += 20f;
                }

                hits++;
                if (State != null) State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9083", e);
                fallbacks++;
                y = savedY;   // 恢复入口纵坐标，原版重跑不承接已推进的 y
                return true;   // fail-safe：交还原生执行
            }
            finally
            {
                inFlight = false;
            }
        }

        public static void Clear()
        {
            hits = 0;
            passes = 0;
            bypassed = 0;
            fallbacks = 0;
            textHits = 0;
            textMisses = 0;
            matchValid = false;
            matchKeyText = null;
            matchKeyStats = null;
            matchResult = null;
            pendingTargets = null;
        }

        public static string Report()
        {
            return "G9083 接管=" + hits + "｜放行=" + passes + "｜未启用=" + bypassed
                + "｜故障回落=" + fallbacks + "｜文本命中=" + textHits + "｜未命中=" + textMisses;
        }
    }
}
