// ============================================================================
// G9016 · 帧剖析窗口「复制当前视图」文本缓存

//   簇 VC-RH-FRAME_PROFILER_WINDOW · 频率 ON_DEMAND


//   ⚠️订正（2026-12-14）：按 Gate.TryComputeNormalizedIlSha16 的算法复算，当前宿主上的真值 = d0d55772ae3ff03b（cs=188 不变）。
//      旧值 30dcdd57f297f32c → 新值 d0d55772ae3ff03b；依据：按 Gate 源码同一算法在当前 Assembly-CSharp.dll 上复算。

//

//   public sealed class Window_FrameProfiler : Window





//     private void CopyView()                  ← 实例方法 / 0 参 / 返回 void


//         stringBuilder.Append(summaryHead).Append(summaryTotalLabel).Append(summaryTotal)

//         stringBuilder.Append(statusText).Append(" / median ").Append(medianText)





//   ProfilerClipboard 在当前宿主版本是 internal 类型 ⇒ 只用反射取，不在编译期引用。
//
// ── 本模块做什么 ────────────────────────────────────────────────────────────
//   Prefix 拦截 CopyView：按「视图态键」取缓存文本，命中即复用同一 StringBuilder；
//   未命中则按原方法逐段顺序完整重建一次并回填缓存。两条路径都只调用一次
//   ProfilerClipboard.Put，并 return false 跳过原方法体（原方法唯一可观测效果就是
//   这一次 Put，已由本模块原样完成）。
//
// ── 为什么严格等价 ──────────────────────────────────────────────────────────
//   · 返回 void，无返回值语义；
//   · 缓存串＝上一次同一键下按原顺序（同一字面量、同一 AppendLine、同一 AppendCopyText）
//     格式化出的串，命中只是复用它；

//     （列/升降/反向/折叠/展开版本）、过滤串、活动分栏身份、窗口身份、culture；
//   · 键里任何字段读不到 ⇒ Validate 拒绝挂载，或运行时直接放行原版；
//   · 不触碰 RNG、不改 ProfilerClipboard 单例身份、不写任何存档。
//


//   并 return false：「前缀跳过原体后后缀是否仍执行」属框架语义，把剪贴板副作用押在
//   它上面一旦不成立就是**静默不复制**（最坏的一类失败）。放 Prefix 里恰好一次、
//   与原方法同序，且异常仍可 return true 交还原生。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   Validate 硬校验锚点 IL 指纹（cs=188 / norm=d0d55772ae3ff03b），宿主方法漂移即
//   整模块不挂载；反射成员逐个校验非空与 IsStatic 极性；任何异常 return true。
// ============================================================================
using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9016", "帧剖析窗口复制视图文本缓存", 1, HostGen.V17)]
    public static class G9016
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（811）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 810;
        public const string ContractId = "G9016.ProfilerUI.CopyView.text-cache.v1";
        public const string ContractDescription =
            "承载 Verse.ProfilerUI.Window_FrameProfiler::CopyView@0x06003F43（cs=188；Gate 归一化指纹 d0d55772ae3ff03b）\n"
            + "复制动作把窗口摘要两行 + 当前分栏逐行拼成文本再写剪贴板，每次复制都新建 StringBuilder 并重做全部拼接。\n"
            + "本模块按视图态键（session 版本戳/选中帧号/跨度/数据源/排序态/过滤串/分栏身份/窗口身份/culture）缓存整段文本，\n"
            + "命中时复用同一 StringBuilder 并且只写一次剪贴板；未命中时按原顺序完整重建一次并回填。\n"
            + "严格等价：返回 void、文本逐字节一致、行序一致、不碰 RNG、不改剪贴板单例身份、无存档路径。\n"
            + "安全阀：锚点 IL 指纹不符即不挂载；反射成员缺失或极性不符即不挂载；任何异常放行原版。";

        // 1.7 实测常量（Validate 现场按 Gate.TryComputeNormalizedIlSha16 复算比对）
        
        
        
        private const int AnchorIlBytes = 188;
        private const string AnchorNormSha16 = "d0d55772ae3ff03b";

        // CopyView 依次 Append 的 9 个实例字段，顺序即原方法顺序（逐字不得改序）
        private static readonly string[] TextFieldNames = new string[]
        {
            "summaryHead", "summaryTotalLabel", "summaryTotal", "summaryDelta", "summaryTail",
            "statusText", "medianText", "p99Text", "budgetText"
        };

        private static MethodInfo targetMethod;
        private static FieldInfo sessionField;
        private static FieldInfo activeSectionField;
        private static FieldInfo searchQueryField;
        private static FieldInfo[] textFields;
        private static PropertyInfo treeProperty;
        private static FieldInfo treeField;
        private static MethodInfo appendCopyTextMethod;
        private static MethodInfo clipboardPutMethod;
        private static bool resolved;

        // 全部运行时缓存按需使用，静态构造里不读 Find.*/DefDatabase（存档中途可启用）
        private static readonly StringBuilder scratch = new StringBuilder(512);
        private static readonly object[] appendArgs = new object[1];
        private static readonly object[] putArgs = new object[1];
        private static readonly string[] liveTexts = new string[TextFieldNames.Length];
        private static readonly string[] cachedTexts = new string[TextFieldNames.Length];

        private static bool hasCache;
        private static string cachedText;
        private static object cachedWindow;
        private static object cachedSection;
        private static int cachedVersion;
        private static int cachedOrdinal;
        private static int cachedSpan;
        private static int cachedSource;
        private static int cachedCulture;
        private static int cachedSortColumn;
        private static int cachedExpansion;
        private static bool cachedSortAscending;
        private static bool cachedInverted;
        private static bool cachedFold;
        private static string cachedQuery;

        private static long calls;
        private static long hits;
        private static long rebuilds;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type host = typeof(Window_FrameProfiler);
                targetMethod = AccessTools.Method(host, "CopyView", Type.EmptyTypes);
                const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                sessionField = host.GetField("session", F);
                activeSectionField = host.GetField("activeSection", F);
                searchQueryField = host.GetField("searchQuery", F);
                textFields = new FieldInfo[TextFieldNames.Length];
                for (int i = 0; i < TextFieldNames.Length; i++) textFields[i] = host.GetField(TextFieldNames[i], F);

                appendCopyTextMethod = AccessTools.Method(typeof(ProfilerRowSection), "AppendCopyText",
                    new Type[] { typeof(StringBuilder) });
                Type clipboard = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerClipboard");
                clipboardPutMethod = clipboard == null ? null : AccessTools.Method(clipboard, "Put",
                    new Type[] { typeof(StringBuilder) });

                Type sessionType = typeof(ProfilerSession);
                treeProperty = sessionType.GetProperty("Tree", F);
                if (treeProperty == null) treeField = sessionType.GetField("Tree", F);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9016", e);
                // 解析失败保持 null，由 Validate 报出具体缺项
            }
        }

        private static MethodBase Target()
        {
            Resolve();
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (harmony == null || t == null) return;
            MethodInfo pre = typeof(G9016).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17) return "G9016 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase t = Target();
            if (t == null) return "G9016 原 Verse.ProfilerUI.Window_FrameProfiler.CopyView() 未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ProfilerUI.Window_FrameProfiler")
                return "G9016 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G9016 锚点返回类型异常（应为 void）";
            if (mi.IsStatic) return "G9016 锚点应为实例方法（CopyView 非静态），不得按静态靶绑定";
            if (mi.GetParameters().Length != 0) return "G9016 锚点参数个数=" + mi.GetParameters().Length + "，要求 0";

            if (sessionField == null || sessionField.IsStatic) return "G9016 读不到实例字段 Window_FrameProfiler.session";
            if (activeSectionField == null || activeSectionField.IsStatic) return "G9016 读不到实例字段 Window_FrameProfiler.activeSection";
            if (searchQueryField == null || searchQueryField.IsStatic) return "G9016 读不到实例字段 Window_FrameProfiler.searchQuery";
            if (textFields == null) return "G9016 文本字段表未建立";
            for (int i = 0; i < textFields.Length; i++)
            {
                if (textFields[i] == null) return "G9016 读不到实例字段 Window_FrameProfiler." + TextFieldNames[i];
                if (textFields[i].IsStatic) return "G9016 字段 " + TextFieldNames[i] + " 为静态，与实例靶不符";
            }
            if (appendCopyTextMethod == null) return "G9016 读不到 ProfilerRowSection.AppendCopyText(StringBuilder)";
            if (appendCopyTextMethod.IsStatic) return "G9016 AppendCopyText 应为实例方法";
            if (clipboardPutMethod == null) return "G9016 读不到 ProfilerClipboard.Put(StringBuilder)";
            if (!clipboardPutMethod.IsStatic) return "G9016 ProfilerClipboard.Put 应为静态方法";
            if (treeProperty == null && treeField == null) return "G9016 读不到 ProfilerSession.Tree（排序态无法入键）";

            int codeSize;
            string normSha16;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(t, out codeSize, out normSha16, out err))
                return "G9016 锚点 IL 指纹无法计算：" + (err == null ? "(unknown)" : err);
            if (codeSize != AnchorIlBytes || !string.Equals(normSha16, AnchorNormSha16, StringComparison.Ordinal))
                return "G9016 锚点 IL 指纹漂移：cs=" + codeSize + " norm=" + normSha16 +
                       "，要求 cs=" + AnchorIlBytes + " norm=" + AnchorNormSha16;

            MethodInfo pre = typeof(G9016).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9016 Prefix 方法签名异常";
            return null;
        }

        private static ProfilerTreeModel GetTree(ProfilerSession session)
        {
            try
            {
                if (treeProperty != null) return treeProperty.GetValue(session, null) as ProfilerTreeModel;
                if (treeField != null) return treeField.GetValue(session) as ProfilerTreeModel;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9016", e);
                return null;
            }
            return null;
        }

        private static bool TextsMatch()
        {
            for (int i = 0; i < cachedTexts.Length; i++)
                if (!string.Equals(liveTexts[i], cachedTexts[i], StringComparison.Ordinal)) return false;
            return true;
        }

        private static bool Prefix(Window_FrameProfiler __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || sessionField == null || activeSectionField == null ||
                    searchQueryField == null || textFields == null || appendCopyTextMethod == null ||
                    clipboardPutMethod == null)
                {
                    guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                ProfilerSession session = sessionField.GetValue(__instance) as ProfilerSession;
                object section = activeSectionField.GetValue(__instance);
                string query = searchQueryField.GetValue(__instance) as string;
                if (session == null || section == null)
                {
                    guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                ProfilerTreeModel tree = GetTree(session);
                if (tree == null)
                {
                    guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }

                int culture = CultureInfo.CurrentCulture.LCID;
                int version = session.Version;
                int ordinal = session.Ordinal;
                int span = session.Span;
                int source = (int)session.Source;
                int sortColumn = (int)tree.ActiveSortColumn;
                bool sortAscending = tree.SortAscending;
                bool inverted = tree.Inverted;
                bool fold = tree.FoldRecursion;
                int expansion = tree.ExpansionVersion;

                for (int i = 0; i < textFields.Length; i++)
                    liveTexts[i] = textFields[i].GetValue(__instance) as string;

                bool hit = hasCache
                    && ReferenceEquals(__instance, cachedWindow)
                    && ReferenceEquals(section, cachedSection)
                    && version == cachedVersion
                    && ordinal == cachedOrdinal
                    && span == cachedSpan
                    && source == cachedSource
                    && culture == cachedCulture
                    && sortColumn == cachedSortColumn
                    && sortAscending == cachedSortAscending
                    && inverted == cachedInverted
                    && fold == cachedFold
                    && expansion == cachedExpansion
                    && string.Equals(query, cachedQuery, StringComparison.Ordinal)
                    && TextsMatch();

                if (hit)
                {
                    scratch.Clear();
                    scratch.Append(cachedText);
                    hits++;
                }
                else
                {
                    // 重建：与 CopyView 原体逐段同序、同字面量
                    scratch.Clear();
                    scratch.Append(liveTexts[0]).Append(liveTexts[1]).Append(liveTexts[2])
                        .Append("    ")
                        .Append("Δ vs median ")
                        .Append(liveTexts[3])
                        .Append(liveTexts[4])
                        .AppendLine();
                    scratch.Append(liveTexts[5]).Append(" / median ").Append(liveTexts[6])
                        .Append(" / p99 ")
                        .Append(liveTexts[7])
                        .Append(" / budget ")
                        .Append(liveTexts[8])
                        .AppendLine();
                    appendArgs[0] = scratch;
                    appendCopyTextMethod.Invoke(section, appendArgs);

                    cachedText = scratch.ToString();
                    cachedWindow = __instance;
                    cachedSection = section;
                    cachedVersion = version;
                    cachedOrdinal = ordinal;
                    cachedSpan = span;
                    cachedSource = source;
                    cachedCulture = culture;
                    cachedSortColumn = sortColumn;
                    cachedSortAscending = sortAscending;
                    cachedInverted = inverted;
                    cachedFold = fold;
                    cachedExpansion = expansion;
                    cachedQuery = query;
                    for (int i = 0; i < cachedTexts.Length; i++) cachedTexts[i] = liveTexts[i];
                    hasCache = true;
                    rebuilds++;
                }
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9016.复制视图缓存/" + Gate.Desc(e));
                return true;
            }

            // 剪贴板写入恰好一次（命中与重建同径）；失败则交还原生路径。
            try
            {
                putArgs[0] = scratch;
                clipboardPutMethod.Invoke(null, putArgs);
            }
            catch (Exception e)
            {
                guardedFallbacks++;
                Gate.Block(State, "G9016.剪贴板写入/" + Gate.Desc(e));
                return true;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static void Clear()
        {
            calls = hits = rebuilds = guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9016 调用=" + calls + " 命中=" + hits + " 重建=" + rebuilds +
                   " 放行原版=" + guardedFallbacks + " 缓存=" + (hasCache ? "有" : "无");
        }
    }
}
