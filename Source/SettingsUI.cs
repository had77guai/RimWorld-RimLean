extern alias XmlCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using XmlDocument = XmlCore::System.Xml.XmlDocument;
using XmlNode = XmlCore::System.Xml.XmlNode;
using XmlWriter = XmlCore::System.Xml.XmlWriter;
using XmlWriterSettings = XmlCore::System.Xml.XmlWriterSettings;
using XmlReader = XmlCore::System.Xml.XmlReader;
using XmlReaderSettings = XmlCore::System.Xml.XmlReaderSettings;
using XmlResolver = XmlCore::System.Xml.XmlResolver;
using DtdProcessing = XmlCore::System.Xml.DtdProcessing;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimLean
{
    [StaticConstructorOnStartup]
    public static class SettingsInstaller
    {
        static SettingsInstaller()
        { Gate.UiUpdate += RimLeanMod.ProcessUi; Gate.DrawOverlay += RimLeanMod.DrawHud; }
    }

    public sealed partial class RimLeanMod
    {
        private enum Request { None, Conservative, Balanced, Aggressive, AllRequest, Export, Import, Diagnostic, AllOff, ReleaseKill, ToggleDebugForce, ExitDebugForce, OpenLogDir, ClearLogs, ApplyLogDir, PureReset, BenchmarkAB, BenchmarkCategories, BenchmarkStop }
        private static readonly Listing_Standard Listing = new Listing_Standard();
        private static readonly string[] Events = new string[32];
        private static int eventCursor, eventCount;
        private static bool[] changedFlags = new bool[0];
        private static bool[] desired = new bool[0], seenBlocked = new bool[0];
        private static string[] tips = new string[0];
        private static bool desiredHud, hudChanged, ready;
        private static bool desiredProbeCollect, probeChanged;
        private static bool desiredCoexist, coexistChanged;
        private static Request request;
        private static string logDirDraft = "";
        private static string logDirStatus = "";
        private static bool logDirUiInit;
        private static Vector2 scrollPosition;
        private static Rect viewRect;
        private static string notice = null;
        // 延迟求值：字段初始化期（RimLeanMod cctor）语言可能尚未激活，Translate() 会抛
        // "No active language!" ERROR；首次渲染时再取文案，命中后缓存。
        private static string Notice
        {
            get
            {
                if (notice == null) notice = Ui("RimLean.UI.Notice.Initial", "预设只改变业务开关；自动阻断始终优先。");
                return notice;
            }
        }
        private static string ExportPath { get { return Path.Combine(GenFilePaths.ConfigFolderPath, "RimLean.export.xml"); } }
        // ── 玩家可见文案统一经 RimWorld 原生 Keyed 翻译（.Translate()）；缺键/空值回退中文默认串；逻辑判定与探针诊断串不经过这里 ──
        private static string Ui(string key, string zhFallback)
        {
            string s = key.Translate();
            return string.IsNullOrEmpty(s) || string.Equals(s, key, StringComparison.Ordinal) ? zhFallback : s;
        }

        private static string UiF(string key, string zhFallbackFormat, params object[] args)
        {
            string s = key.Translate();
            string fmt = string.IsNullOrEmpty(s) || string.Equals(s, key, StringComparison.Ordinal) ? zhFallbackFormat : s;
            return string.Format(CultureInfo.InvariantCulture, fmt, args);
        }

        // 搜索、9 分类多选、状态筛选与折叠技术详情（全部不改变稳定排序）
        private static string searchQuery = "";
        private static readonly bool[] catSelected = { true, true, true, true, true, true, true, true, true };
        private static bool filterActive = true, filterBlocked = true, filterCaution = true, filterDisabled = true, filterRetired = false;
        private static readonly HashSet<string> expandedTech = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> textHeightCache = new Dictionary<string, float>(StringComparer.Ordinal);
        // ── 虚拟滚动缓存（T23 §2.2.1）：可见行布局只在筛选/状态/展开/语言/宽度/尾部输入变化时重算；每帧仅绘制视口±80px相交行 ──
        private const int KindCategory = 0, KindModule = 1, KindHud = 2, KindProbe = 3, KindCoexist = 4, KindPureResetBtn = 5, KindBenchRow = 6, KindLogsHeader = 7, KindLogStatus = 8, KindFallbackNote = 9, KindCustomLabel = 10, KindLogDraft = 11, KindLogBtns = 12, KindDigestHeader = 13, KindDigestLine = 14, KindDigestMore = 15, KindPerfNotice = 16, KindHighPatchNote = 17, KindManualCleanup = 18;
        private sealed class VisibleRow
        {
            public int Kind, Index, Aux;
            public float YTop, Height, HeaderHeight, SubHeight, DetailHeight;
            public string Text;
        }
        private static readonly List<VisibleRow> visibleRows = new List<VisibleRow>();
        private static float cachedContentHeight;
        private static bool cachedValid;
        private static float cachedViewWidth = -1f;
        private static int cachedStateHash, cachedExpandedHash, cachedExpandedCount, cachedCatMask, cachedFilterBits, cachedDigestHash;
        private static string cachedSearchQuery, cachedLogDirStatus, cachedFallbackReason, cachedPerformanceNotice, cachedHighPatchNote, cachedManualCleanup;
        private static object cachedLanguage;
        private static bool cachedBenchRunning;
        private static bool pureResetPendingProbeOff;
        private static PresetOutcome pendingPresetOutcome;

        
        private const float TitleReserveHeight = 40f;
        private const float FilterBarHeight = 84f;
        private const float BottomBarHeight = 168f;
        private static int[] order = new int[0];

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;
            // 原版 Dialog_ModSettings 会在区域左上角 y=0..35 绘制 Mod 标题，预留顶部高度避免搜索栏压字
            float topY = Mathf.Max(inRect.y, TitleReserveHeight);
            Rect filterRect = new Rect(inRect.x, topY, inRect.width, FilterBarHeight);
            float listTop = filterRect.yMax + 4f;
            float listH = Mathf.Max(80f, inRect.yMax - listTop - BottomBarHeight - 8f);
            Rect listRect = new Rect(inRect.x, listTop, inRect.width, listH);
            Rect barRect = new Rect(inRect.x, listRect.yMax + 4f, inRect.width, BottomBarHeight);

            bool inScroll = false;
            try
            {
                DrawFilterBar(filterRect);
                float listWidth = listRect.width - 20f;
                EnsureVisibleCache(listWidth);
                float content = ready ? cachedContentHeight : 40f;
                viewRect.x = 0f; viewRect.y = 0f; viewRect.width = listWidth;
                viewRect.height = Mathf.Max(listRect.height, content);
                Widgets.BeginScrollView(listRect, ref scrollPosition, viewRect);
                inScroll = true;
                if (!ready)
                {
                    string initText = Ui("RimLean.UI.List.Initializing", "设置正在初始化，下一帧就绪。");
                    Widgets.Label(new Rect(viewRect.x, viewRect.y, viewRect.width, MeasureTextHeight(initText, viewRect.width)), initText);
                }
                else DrawVirtualList(viewRect.width, listRect.height);
            }
            catch (Exception e)
            {
                notice = UiF("RimLean.UI.Notice.ListRenderError", "模块列表渲染异常：{0}", Gate.Desc(e));
            }
            finally
            {
                if (inScroll) try { Widgets.EndScrollView(); } catch { }
                // 底栏与「退出调试强制」永远独立绘制于 ScrollView 之外，不受列表异常阻断
                DrawBottomBar(barRect);
            }
        }

        private static void DrawFilterBar(Rect r)
        {
            // 行 1：搜索框 + 状态筛选快捷按钮
            Rect searchRect = new Rect(r.x, r.y, Mathf.Min(260f, r.width * 0.34f), 24f);
            searchQuery = Widgets.TextField(searchRect, searchQuery ?? "");
            if (string.IsNullOrEmpty(searchQuery))
            {
                Color oldPh = GUI.color;
                TextAnchor oldAnc = Text.Anchor;
                GUI.color = new Color(0.65f, 0.65f, 0.65f, 0.85f);
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(searchRect.x + 6f, searchRect.y, searchRect.width - 10f, searchRect.height), Ui("RimLean.UI.Filter.SearchPlaceholder", "搜索编号 / 名称 / 效果..."));
                Text.Anchor = oldAnc;
                GUI.color = oldPh;
            }
            TooltipHandler.TipRegion(searchRect, Ui("RimLean.UI.Filter.SearchTooltip", "按分类编号（如 01-G01）、ID、大白话标题或效果关键词过滤（只过滤、不重排）"));

            float fx = searchRect.xMax + 8f;
            float fw = Mathf.Max(52f, (r.xMax - fx - 16f) / 5f);
            DrawFilterToggle(new Rect(fx, r.y, fw, 24f), ref filterActive, Ui("RimLean.UI.Filter.Status.Active", "生效"));
            DrawFilterToggle(new Rect(fx + (fw + 4f), r.y, fw, 24f), ref filterBlocked, Ui("RimLean.UI.Filter.Status.Blocked", "已拦截"));
            DrawFilterToggle(new Rect(fx + 2f * (fw + 4f), r.y, fw, 24f), ref filterCaution, Ui("RimLean.UI.Filter.Status.Caution", "需谨慎"));
            DrawFilterToggle(new Rect(fx + 3f * (fw + 4f), r.y, fw, 24f), ref filterDisabled, Ui("RimLean.UI.Filter.Status.Disabled", "未启用"));
            DrawFilterToggle(new Rect(fx + 4f * (fw + 4f), r.y, fw, 24f), ref filterRetired, Ui("RimLean.UI.Filter.Status.Retired", "已退役"));

            // 行 2：九大分类多选按钮（01..09 + 全选）
            float cy = r.y + 28f;
            float cw = (r.width - 9f * 4f) / 10f;
            if (Widgets.ButtonText(new Rect(r.x, cy, cw, 24f), Ui("RimLean.UI.Filter.AllCategories", "全分类")))
            {
                bool allOn = true;
                for (int k = 0; k < 9; k++) if (!catSelected[k]) { allOn = false; break; }
                for (int k = 0; k < 9; k++) catSelected[k] = !allOn;
            }
            for (int k = 0; k < 9; k++)
            {
                string code = ModuleCatalog.CategoryCodes[k];
                Rect cr = new Rect(r.x + (k + 1) * (cw + 4f), cy, cw, 24f);
                DrawFilterToggle(cr, ref catSelected[k], code);
                TooltipHandler.TipRegion(cr, code + " " + CategoryDisplayName(code));
            }
            // 行 3：摘要信息行
            int shown = CountFilteredModules();
            GUI.Label(new Rect(r.x, r.y + 56f, r.width, 22f),
                UiF("RimLean.UI.Filter.Summary", "当前显示 {0} / {1} 个模块（固定排序：分类码升序 → ID 自然升序，勾选不跳行）", shown, Gate.Modules.Count));
        }

        private static void DrawFilterToggle(Rect rect, ref bool val, string label)
        {
            Color old = GUI.color;
            if (val) GUI.color = new Color(0.65f, 0.95f, 0.72f);
            else GUI.color = new Color(0.75f, 0.75f, 0.75f);
            if (Widgets.ButtonText(rect, (val ? "✓ " : "  ") + label)) val = !val;
            GUI.color = old;
        }

        // P2-1: desired[] 已在 ProcessUi 每帧末尾由 Config.Wants 同步一次；Count/Measure/Draw 三遍统一读该快照，不再每遍每模块重算 Wants()（同一帧内与 Config.Wants 同值，夹具矩阵验证）。未就绪时回落 Config.Wants 本身。
        private static bool WantedAt(int index, ModuleState s)
        {
            if (ready && desired != null && index >= 0 && index < desired.Length) return desired[index];
            return Config != null && s != null && Config.Wants(s.Id);
        }

        // 分类名走 ModCatalog 既有 Cat 键（8 语已齐），缺键/未知码回落目录中文名。
        private static string CategoryDisplayName(string code)
        {
            string key;
            switch (code)
            {
                case "01": case "02": case "03": case "04": case "05": case "06": case "07": case "08": case "09": key = "RimLean.Mod.Cat." + code; break;
                default: key = "RimLean.Mod.Cat.Default"; break;
            }
            return Ui(key, ModuleCatalog.CategoryName(code));
        }

        // RiskTag 前缀（低/中/注意/实验）走 Ui 键；后缀是模块目录数据串，原样透传。
        private static string RiskTagDisplay(string riskTag)
        {
            if (string.IsNullOrEmpty(riskTag)) return riskTag ?? "";
            int cut = riskTag.IndexOf('·');
            if (cut <= 0) return riskTag;
            string prefix = riskTag.Substring(0, cut);
            string key = null;
            if (prefix == "低") key = "RimLean.UI.Risk.Low";
            else if (prefix == "中") key = "RimLean.UI.Risk.Mid";
            else if (prefix == "注意") key = "RimLean.UI.Risk.Caution";
            else if (prefix == "实验") key = "RimLean.UI.Risk.Experiment";
            if (key == null) return riskTag;
            return Ui(key, prefix) + riskTag.Substring(cut);
        }

        private static bool MatchesFilters(ModuleState s, ModuleMeta m, bool isWanted)
        {
            if (s == null || m == null) return false;
            // isWanted 为调用方帧快照（WantedAt），与 Config.Wants(s.Id) 同值；下方状态桶按 s.Active/s.Blocked 划分，与改前逐字等价。
            if (m.IsRetired) { if (!filterRetired) return false; }
            else
            {
                bool isCaution = m.IsWeakEquiv || m.NotEffective ||
                    (m.RiskTag != null && (m.RiskTag.StartsWith("中", StringComparison.Ordinal) ||
                    m.RiskTag.StartsWith("实验", StringComparison.Ordinal) ||
                    m.RiskTag.StartsWith("注意", StringComparison.Ordinal)));
                bool isActive = s.Active && !s.Blocked;
                bool isBlk = s.Blocked;
                bool isDis = !isActive && !isBlk;
                bool statusOk = (isActive && filterActive) || (isBlk && filterBlocked) || (isDis && filterDisabled);
                if (!filterActive && !filterBlocked && !filterDisabled && filterCaution) statusOk = isCaution;
                else if (isCaution && !filterCaution) statusOk = false;
                if (!statusOk) return false;
            }

            int ci = 8;
            int parsed;
            if (int.TryParse(m.CatCode, out parsed) && parsed >= 1 && parsed <= 9) ci = parsed - 1;
            if (!catSelected[ci]) return false;

            if (!string.IsNullOrEmpty(searchQuery))
            {
                string q = searchQuery.Trim();
                if (q.Length > 0)
                {
                    bool hit = (m.DisplayNo != null && m.DisplayNo.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (s.Id != null && s.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (m.PlainTitle != null && m.PlainTitle.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (m.PlainEffect != null && m.PlainEffect.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (m.RiskTag != null && m.RiskTag.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) return false;
                }
            }
            return true;
        }

        private static int CountFilteredModules()
        {
            int c = 0;
            for (int n = 0; n < order.Length; n++)
            {
                int i = order[n];
                ModuleState s = Gate.Modules[i];
                ModuleMeta m = ModuleCatalog.Get(s);
                bool w = WantedAt(i, s);
                if (MatchesFilters(s, m, w)) c++;
            }
            return c;
        }

        private static float MeasureTextHeight(string text, float width)
        {
            string key = width.ToString("F0", CultureInfo.InvariantCulture) + "|" + (text ?? "");
            float h;
            if (textHeightCache.TryGetValue(key, out h)) return h;
            if (textHeightCache.Count > 2048) textHeightCache.Clear();
            try { h = Text.CalcHeight(text ?? "", width); }
            catch { h = 24f; }
            textHeightCache[key] = h;
            return h;
        }

        private static string BuildHeaderText(ModuleState s, ModuleMeta m)
        {
            string st;
            if (s.Blocked)
            {
                if (s.BlockCode == PresetEngine.CodeCoexistBlock) st = Ui("RimLean.UI.Status.CoexistBlock", "【共存拦截】");
                else if (s.BlockCode == PresetEngine.CodeCoexistYield) st = Ui("RimLean.UI.Status.CoexistYield", "【共存让渡】");
                else if (s.WaitingConsent) st = Ui("RimLean.UI.Status.WaitingConsent", "【等待授权】");
                else st = Ui("RimLean.UI.Status.Blocked", "【已拦截】");
            }
            else if (s.WaitingConsent) st = Ui("RimLean.UI.Status.WaitingConsent", "【等待授权】");
            else if (s.Active) st = Ui("RimLean.UI.Status.Active", "【生效】");
            else st = Ui("RimLean.UI.Status.Disabled", "【未启用】");
            return "[" + m.DisplayNo + "] " + s.Id + "  " + m.PlainTitle + "  " + st;
        }

        private static string BuildDetailText(ModuleState s, ModuleMeta m)
        {
            var sb = new StringBuilder(256);
            sb.Append(UiF("RimLean.UI.Detail.RawTitle", "原始名称：{0}", m.RawTitle));
            sb.Append(UiF("RimLean.UI.Detail.TechnicalSummary", "\n技术明细：{0}", m.TechSummary));
            sb.Append(UiF("RimLean.UI.Detail.TerminalState", "\n登记终态：{0}", m.TerminalState));
            if (!string.IsNullOrEmpty(s.Reason)) sb.Append(UiF("RimLean.UI.Detail.Reason", "\n拦截/降级原因：{0}", s.Reason));
            if (!string.IsNullOrEmpty(s.ContractId)) sb.Append(UiF("RimLean.UI.Detail.ConsentKey", "\n同意键：{0}", s.ContractId));
            if (!string.IsNullOrEmpty(s.BlockCode))
            {
                string codeLabel = s.BlockCode == PresetEngine.CodeCoexistBlock ? Ui("RimLean.UI.Detail.CoexistBlock", "共存拦截")
                    : s.BlockCode == PresetEngine.CodeCoexistYield ? Ui("RimLean.UI.Detail.CoexistYield", "共存让渡")
                    : s.BlockCode == PresetEngine.CodeWaitingConsent ? Ui("RimLean.UI.Detail.WaitingConsent", "等待启用确认")
                    : null;
                if (codeLabel != null) sb.Append(UiF("RimLean.UI.Detail.CodeLabel", "\n判定类别：{0}", codeLabel));
            }
            return sb.ToString();
        }

        // 虚拟滚动绘制（T23 §2.2.1）：只绘制与 [scrollY-80, scrollY+listHeight+80] 相交的缓存行；
        // 每行控件与原 Listing 版本逐项同参（复选框/风险色标/一句话效果/详情按钮/详情框/尾部功能区），仅绝对定位替代顺序游标。
        private static void DrawVirtualList(float width, float listHeight)
        {
            float spacing = Listing.verticalSpacing;
            float visTop = scrollPosition.y - 80f;
            float visBottom = scrollPosition.y + listHeight + 80f;
            for (int r = 0; r < visibleRows.Count; r++)
            {
                VisibleRow row = visibleRows[r];
                if (row.YTop + row.Height < visTop || row.YTop > visBottom) continue;
                try { DrawVisibleRow(row, width, spacing); }
                catch (Exception e)
                {
                    string errText;
                    if (row.Index >= 0 && row.Index < Gate.Modules.Count)
                        errText = UiF("RimLean.UI.List.RowRenderError", "{0} 行渲染异常：{1}", Gate.Modules[row.Index].Id, Gate.Desc(e));
                    else
                        errText = UiF("RimLean.UI.List.FooterRenderError", "尾部信息渲染异常：{0}", Gate.Desc(e));
                    Widgets.Label(new Rect(0f, row.YTop, width, MeasureTextHeight(errText, width)), errText);
                }
            }
        }

        private static void DrawFooterCheckbox(Rect rect, string label, string tip, ref bool val, ref bool changed)
        {
            bool old = val;
            Widgets.CheckboxLabeled(rect, label, ref val);
            if (old != val) changed = true;
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(rect, tip);
        }

        private static void DrawVisibleRow(VisibleRow row, float width, float spacing)
        {
            Rect rect = new Rect(0f, row.YTop, width, row.Height);
            switch (row.Kind)
            {
                case KindCategory:
                    Widgets.Label(rect, row.Text ?? "");
                    break;
                case KindModule:
                {
                    int i = row.Index;
                    if (i < 0 || i >= desired.Length || i >= Gate.Modules.Count) break;
                    ModuleState s = Gate.Modules[i];
                    ModuleMeta m = ModuleCatalog.Get(s);
                    string header = BuildHeaderText(s, m);
                    Rect headerRect = new Rect(rect.x, rect.y, width, row.HeaderHeight);
                    bool old = desired[i];
                    Widgets.CheckboxLabeled(headerRect, header, ref desired[i]);
                    if (old != desired[i] && i < changedFlags.Length) changedFlags[i] = true;
                    TooltipHandler.TipRegion(headerRect, m.PlainEffect);
                    Rect subRect = new Rect(rect.x, rect.y + row.HeaderHeight + spacing, width, row.SubHeight);
                    Rect tagRect = new Rect(subRect.x, subRect.y, 132f, 20f);
                    Color oldC = GUI.color;
                    GUI.color = ModuleCatalog.RiskColor(m.RiskTag);
                    Widgets.Label(tagRect, "[" + RiskTagDisplay(m.RiskTag) + "]");
                    GUI.color = oldC;
                    Rect effRect = new Rect(tagRect.xMax + 4f, subRect.y, Mathf.Max(80f, subRect.width - 216f), row.SubHeight);
                    Widgets.Label(effRect, m.PlainEffect);
                    bool exp = expandedTech.Contains(s.Id);
                    Rect btnRect = new Rect(subRect.xMax - 76f, subRect.y, 74f, 20f);
                    if (Widgets.ButtonText(btnRect, exp ? Ui("RimLean.UI.Button.DetailsExpanded", "详情 ▴") : Ui("RimLean.UI.Button.DetailsCollapsed", "详情 ▾")))
                    {
                        if (exp) expandedTech.Remove(s.Id);
                        else expandedTech.Add(s.Id);
                    }
                    if (exp)
                    {
                        string det = BuildDetailText(s, m);
                        Rect detRect = new Rect(rect.x, subRect.yMax + spacing, width, row.DetailHeight);
                        Widgets.DrawBoxSolid(detRect, new Color(0.12f, 0.13f, 0.15f, 0.65f));
                        GUI.Label(new Rect(detRect.x + 8f, detRect.y + 4f, detRect.width - 16f, row.DetailHeight - 4f), det);
                    }
                    break;
                }
                case KindHud:
                    DrawFooterCheckbox(rect, Ui("RimLean.UI.Hud.ToggleLabel", "性能HUD（默认关）"), Ui("RimLean.UI.Hud.ToggleTooltip", "屏幕左上角看板：大字TPS（按速度着色）、每tick毫秒、模块健康摘要；点「详情」才显示技术明细。\nTPS 由 HUD 自测（每秒用游戏tick增量重算），不依赖 G1；关闭HUD不改变业务模块。"), ref desiredHud, ref hudChanged);
                    break;
                case KindProbe:
                    DrawFooterCheckbox(rect, Ui("RimLean.UI.Probe.ToggleLabel", "特敏探针采集（默认关）"), Ui("RimLean.UI.Probe.ToggleTooltip", "全模块实机数据采集开关（不属于任何单个模块，不受模块启用表管辖）。\n开启后把全局必采项逐帧写进日志目录（默认 Config\\RimLeanLogs，JSONL）：TicksThisFrame、倍率（代码内读 TickRateMultiplier，不从 HUD 速档名反推）、帧毫秒、逐帧 tick 完成判别式、探针自身开销（元探针）。\n首行固定含 schema 版本、游戏版本、本 dll 构建 sha16、模块清单；无构建哈希的文件不可与其它版本数据 join。\n关闭时逐帧只有一次静态 bool 分支，无任何文件写入与字符串分配；开启时写缓冲、至多每秒写盘一次、按局轮换、容量上限自动截断。\n[!] 数据带「可信度受限」标记，只用于排查线索，不作为性能结论。"), ref desiredProbeCollect, ref probeChanged);
                    break;
                case KindCoexist:
                    DrawFooterCheckbox(rect, Ui("RimLean.UI.Coexist.ToggleLabel", "智能共存判定（默认开）"), Ui("RimLean.UI.Coexist.ToggleTooltip", "开启后会自动评估第三方补丁与本模组优化模块的兼容性，按需放行、拦截或让路；关闭后回退到既有行为。"), ref desiredCoexist, ref coexistChanged);
                    break;
                case KindPureResetBtn:
                    if (Widgets.ButtonText(new Rect(rect.x, rect.y, Mathf.Min(360f, rect.width), rect.height), Ui("RimLean.UI.PureReset", "纯净重置（严格等价推荐，关探针）"))) request = Request.PureReset;
                    break;
                case KindBenchRow:
                    if (Gate.SoftBypassBenchmark.Running)
                    {
                        string stText = UiF("RimLean.UI.BenchmarkRunning", "测速运行中：{0}", Gate.SoftBypassBenchmark.StatusText ?? "");
                        float stopW = 120f;
                        Widgets.Label(new Rect(rect.x, rect.y, Mathf.Max(80f, rect.width - stopW - 8f), rect.height), stText);
                        if (Widgets.ButtonText(new Rect(rect.xMax - stopW, rect.y, stopW, rect.height), Ui("RimLean.UI.BenchmarkStop", "停止测速"))) request = Request.BenchmarkStop;
                    }
                    else
                    {
                        float bw = (rect.width - 8f) / 2f;
                        if (Widgets.ButtonText(new Rect(rect.x, rect.y, bw, rect.height), Ui("RimLean.UI.BenchmarkAB", "A/B 测速（约 85 秒）"))) request = Request.BenchmarkAB;
                        if (Widgets.ButtonText(new Rect(rect.x + bw + 8f, rect.y, bw, rect.height), Ui("RimLean.UI.BenchmarkCategories", "分类测速（约 115 秒）"))) request = Request.BenchmarkCategories;
                    }
                    break;
                case KindLogsHeader:
                    Widgets.Label(rect, Ui("RimLean.UI.Logs.Header", "日志目录"));
                    break;
                case KindLogStatus:
                    Widgets.Label(rect, logDirStatus ?? "");
                    break;
                case KindFallbackNote:
                    Widgets.Label(rect, UiF("RimLean.UI.Logs.FallbackNote", "自定义目录不可用，已回退默认：{0}", Probe.LogDirFallbackReason ?? ""));
                    break;
                case KindCustomLabel:
                    Widgets.Label(rect, Ui("RimLean.UI.Logs.CustomLabel", "自定义日志目录（留空=默认）"));
                    break;
                case KindLogDraft:
                    logDirDraft = Widgets.TextField(rect, logDirDraft ?? "");
                    TooltipHandler.TipRegion(rect, Ui("RimLean.UI.Logs.CustomTip", "输入绝对路径后点「应用自定义目录」；留空并应用即恢复默认（Config\\RimLeanLogs）。非法或不可写路径会自动回退默认目录。"));
                    break;
                case KindLogBtns:
                {
                    const float logBtnGap = 6f;
                    float logBtnW = (rect.width - 2f * logBtnGap) / 3f;
                    Rect openRect = new Rect(rect.x, rect.y, logBtnW, 24f);
                    Rect clearRect = new Rect(rect.x + logBtnW + logBtnGap, rect.y, logBtnW, 24f);
                    Rect applyRect = new Rect(rect.x + 2f * (logBtnW + logBtnGap), rect.y, logBtnW, 24f);
                    if (Widgets.ButtonText(openRect, Ui("RimLean.UI.Logs.OpenLabel", "打开日志目录"))) request = Request.OpenLogDir;
                    TooltipHandler.TipRegion(openRect, Ui("RimLean.UI.Logs.OpenTip", "在系统文件管理器中打开当前日志目录。"));
                    if (Widgets.ButtonText(clearRect, Ui("RimLean.UI.Logs.ClearLabel", "一键清空日志"))) request = Request.ClearLogs;
                    TooltipHandler.TipRegion(clearRect, Ui("RimLean.UI.Logs.ClearTip", "只删除本模组自己生成的日志文件（探针/采集/异常日志）；目录中其它文件绝不触碰。"));
                    if (Widgets.ButtonText(applyRect, Ui("RimLean.UI.Logs.ApplyLabel", "应用自定义目录"))) request = Request.ApplyLogDir;
                    TooltipHandler.TipRegion(applyRect, Ui("RimLean.UI.Logs.ApplyTip", "校验并应用上方目录；留空=恢复默认。"));
                    break;
                }
                case KindDigestHeader:
                    Widgets.Label(rect, UiF("RimLean.UI.List.SessionDigestHeader", "── 本次会话降级/让渡摘要（共 {0} 条） ──", DowngradeDigest.SessionSummaryLines.Count));
                    break;
                case KindDigestLine:
                    if (row.Aux >= 0 && row.Aux < DowngradeDigest.SessionSummaryLines.Count)
                        Widgets.Label(rect, "  • " + DowngradeDigest.SessionSummaryLines[row.Aux]);
                    break;
                case KindDigestMore:
                    Widgets.Label(rect, UiF("RimLean.UI.List.SessionDigestMore", "  …另有 {0} 条，点底栏「导出诊断」看全。", Math.Max(0, DowngradeDigest.SessionSummaryLines.Count - Math.Min(6, DowngradeDigest.SessionSummaryLines.Count))));
                    break;
                case KindPerfNotice:
                    Widgets.Label(rect, Gate.PerformanceNotice);
                    break;
                case KindHighPatchNote:
                    Widgets.Label(rect, Gate.DiagnosticHighPatchModsNote);
                    break;
                case KindManualCleanup:
                    Widgets.Label(rect, ManualCleanupNote() ?? "");
                    break;
            }
        }


        private static void RefreshLogDirStatus()
        {
            double mb = Probe.LogDirUsageBytes() / 1048576.0;
            logDirStatus = UiF("RimLean.UI.Logs.StatusLine", "当前目录：{0}（占用 {1} MB，{2} 个文件）",
                Probe.CurrentLogDir(), mb.ToString("F2", CultureInfo.InvariantCulture), Probe.CountOwnLogFiles());
        }

        // 手动清理类 Mod（RuntimeGC fork）中性提示：仅已安装时显示；不做自动排斥、不与其叠加判定。
        private static string ManualCleanupNote()
        {
            try
            {
                var running = LoadedModManager.RunningModsListForReading;
                if (running == null) return null;
                foreach (var mod in running)
                {
                    if (mod != null && string.Equals(mod.PackageId, "louize.runtimegc.fork", StringComparison.OrdinalIgnoreCase))
                        return UiF("RimLean.UI.ManualCleanup.Present", "检测到手动清理类 Mod（{0}）：它与本 Mod 不做自动叠加清理；如需其清理功能，请手动操作后重启。", mod.Name);
                }
            }
            catch { }
            return null;
        }

        // 虚拟滚动缓存（T23 §2.2.1）：替代原每帧 MeasureList 全量测量。行高算术与原 MeasureList 逐项一致
        // （每项 +verticalSpacing、模块行尾 +2 Gap、总高补原首 16 + 尾 16 与旧 viewRect.height 一致，行 YTop 自 0 起同 Listing 游标）。
        // 失效签名廉价比对：模块状态整数哈希（Active/Blocked/WaitingConsent/desired/BlockCode/Reason/ContractId，不建长串）
        // + 筛选字段 + 展开集哈希 + 语言对象引用 + 宽度 + 尾部输入串/摘要哈希 + 测速运行布尔。任一变化才整表重建一次。
        private static void EnsureVisibleCache(float width)
        {
            if (!ready) { cachedContentHeight = 40f; return; }
            if (order.Length != Gate.Modules.Count) RebuildOrder();
            int stateHash = ComputeModuleStateHash();
            int expandedHash = 0;
            foreach (string id in expandedTech) expandedHash += (id != null ? id.GetHashCode() : 0) * 397;
            int catMask = 0;
            for (int k = 0; k < 9; k++) if (catSelected[k]) catMask |= 1 << k;
            int filterBits = (filterActive ? 1 : 0) | (filterBlocked ? 2 : 0) | (filterCaution ? 4 : 0) | (filterDisabled ? 8 : 0) | (filterRetired ? 16 : 0);
            object lang = LanguageDatabase.activeLanguage;
            string fallback = Probe.LogDirFallbackReason ?? "";
            string manual = ManualCleanupNote();
            int digestHash = ComputeDigestHash();
            bool benchRunning = Gate.SoftBypassBenchmark.Running;
            if (cachedValid
                && width == cachedViewWidth
                && stateHash == cachedStateHash
                && expandedHash == cachedExpandedHash && expandedTech.Count == cachedExpandedCount
                && catMask == cachedCatMask && filterBits == cachedFilterBits
                && string.Equals(searchQuery, cachedSearchQuery, StringComparison.Ordinal)
                && object.ReferenceEquals(lang, cachedLanguage)
                && string.Equals(logDirStatus, cachedLogDirStatus, StringComparison.Ordinal)
                && string.Equals(fallback, cachedFallbackReason, StringComparison.Ordinal)
                && string.Equals(Gate.PerformanceNotice, cachedPerformanceNotice, StringComparison.Ordinal)
                && string.Equals(Gate.DiagnosticHighPatchModsNote, cachedHighPatchNote, StringComparison.Ordinal)
                && string.Equals(manual, cachedManualCleanup, StringComparison.Ordinal)
                && digestHash == cachedDigestHash
                && benchRunning == cachedBenchRunning)
                return;
            cachedViewWidth = width;
            cachedStateHash = stateHash;
            cachedExpandedHash = expandedHash;
            cachedExpandedCount = expandedTech.Count;
            cachedCatMask = catMask;
            cachedFilterBits = filterBits;
            cachedSearchQuery = searchQuery;
            cachedLanguage = lang;
            cachedLogDirStatus = logDirStatus;
            cachedFallbackReason = fallback;
            cachedPerformanceNotice = Gate.PerformanceNotice;
            cachedHighPatchNote = Gate.DiagnosticHighPatchModsNote;
            cachedManualCleanup = manual;
            cachedDigestHash = digestHash;
            cachedBenchRunning = benchRunning;
            RebuildVisibleCache(width);
            cachedValid = true;
        }

        private static int ComputeModuleStateHash()
        {
            unchecked
            {
                int h = 17;
                for (int n = 0; n < order.Length; n++)
                {
                    int i = order[n];
                    ModuleState s = Gate.Modules[i];
                    if (s == null) { h = h * 31 - 1; continue; }
                    int bits = (s.Active ? 1 : 0) | (s.Blocked ? 2 : 0) | (s.WaitingConsent ? 4 : 0);
                    if (ready && desired != null && i >= 0 && i < desired.Length && desired[i]) bits |= 8;
                    h = h * 31 + bits;
                    h = h * 31 + (s.BlockCode != null ? s.BlockCode.GetHashCode() : 0);
                    h = h * 31 + (s.Reason != null ? s.Reason.GetHashCode() : 0);
                    h = h * 31 + (s.ContractId != null ? s.ContractId.GetHashCode() : 0);
                }
                return h;
            }
        }

        private static int ComputeDigestHash()
        {
            unchecked
            {
                int h = 17;
                var lines = DowngradeDigest.SessionSummaryLines;
                h = h * 31 + lines.Count;
                for (int d = 0; d < lines.Count; d++) h = h * 31 + (lines[d] != null ? lines[d].GetHashCode() : 0);
                return h;
            }
        }

        private static VisibleRow AddVisibleRow(int kind, int index, int aux, float yTop, float height, string text)
        {
            VisibleRow row = new VisibleRow();
            row.Kind = kind; row.Index = index; row.Aux = aux; row.YTop = yTop; row.Height = height; row.Text = text;
            visibleRows.Add(row);
            return row;
        }

        private static float AddFooterRow(int kind, int aux, float y, float height, string text, float spacing)
        {
            AddVisibleRow(kind, -1, aux, y, height, text);
            return y + height + spacing;
        }

        private static void RebuildVisibleCache(float width)
        {
            visibleRows.Clear();
            float spacing = Listing.verticalSpacing;
            float y = 0f;
            string catShown = null;
            for (int n = 0; n < order.Length; n++)
            {
                int i = order[n];
                ModuleState s = Gate.Modules[i];
                ModuleMeta m = ModuleCatalog.Get(s);
                bool w = WantedAt(i, s);
                if (!MatchesFilters(s, m, w)) continue;
                if (m.CatCode != catShown)
                {
                    catShown = m.CatCode;
                    string catText = "── " + catShown + " " + CategoryDisplayName(catShown) + " ──";
                    float catH = MeasureTextHeight(catText, width);
                    AddVisibleRow(KindCategory, -1, 0, y, catH, catText);
                    y += catH + spacing;
                }
                float headerH = MeasureTextHeight(BuildHeaderText(s, m), width);
                float subH = Mathf.Max(22f, MeasureTextHeight(m.PlainEffect, Mathf.Max(80f, width - 216f)) + 2f);
                bool exp = expandedTech.Contains(s.Id);
                float detailH = exp ? MeasureTextHeight(BuildDetailText(s, m), width - 24f) + 8f : 0f;
                float rowH = headerH + spacing + subH + spacing + (exp ? detailH + spacing : 0f) + 2f;
                VisibleRow row = AddVisibleRow(KindModule, i, 0, y, rowH, null);
                row.HeaderHeight = headerH; row.SubHeight = subH; row.DetailHeight = detailH;
                y += rowH;
            }
            y = AddFooterRow(KindHud, 0, y, MeasureTextHeight(Ui("RimLean.UI.Hud.ToggleLabel", "性能HUD（默认关）"), width), null, spacing);
            y = AddFooterRow(KindProbe, 0, y, MeasureTextHeight(Ui("RimLean.UI.Probe.ToggleLabel", "特敏探针采集（默认关）"), width), null, spacing);
            y = AddFooterRow(KindCoexist, 0, y, MeasureTextHeight(Ui("RimLean.UI.Coexist.ToggleLabel", "智能共存判定（默认开）"), width), null, spacing);
            y = AddFooterRow(KindPureResetBtn, 0, y, 24f, null, spacing);
            y = AddFooterRow(KindBenchRow, 0, y, 24f, null, spacing);
            y = AddFooterRow(KindLogsHeader, 0, y, MeasureTextHeight(Ui("RimLean.UI.Logs.Header", "日志目录"), width), null, spacing);
            y = AddFooterRow(KindLogStatus, 0, y, MeasureTextHeight(logDirStatus, width), null, spacing);
            string logFallbackReason = Probe.LogDirFallbackReason ?? "";
            if (logFallbackReason.Length > 0)
                y = AddFooterRow(KindFallbackNote, 0, y, MeasureTextHeight(UiF("RimLean.UI.Logs.FallbackNote", "自定义目录不可用，已回退默认：{0}", logFallbackReason), width), null, spacing);
            y = AddFooterRow(KindCustomLabel, 0, y, MeasureTextHeight(Ui("RimLean.UI.Logs.CustomLabel", "自定义日志目录（留空=默认）"), width), null, spacing);
            y = AddFooterRow(KindLogDraft, 0, y, 24f, null, spacing);
            y = AddFooterRow(KindLogBtns, 0, y, 24f, null, spacing);
            if (DowngradeDigest.SessionSummaryLines.Count > 0)
            {
                y = AddFooterRow(KindDigestHeader, 0, y, MeasureTextHeight(Ui("RimLean.UI.List.SessionDigestHeaderShort", "── 本次会话降级/让渡摘要 ──"), width), null, spacing);
                int maxShow = Math.Min(6, DowngradeDigest.SessionSummaryLines.Count);
                for (int d = 0; d < maxShow; d++)
                    y = AddFooterRow(KindDigestLine, d, y, MeasureTextHeight("  • " + DowngradeDigest.SessionSummaryLines[d], width), null, spacing);
                if (DowngradeDigest.SessionSummaryLines.Count > maxShow)
                    y = AddFooterRow(KindDigestMore, 0, y, MeasureTextHeight("…", width), null, spacing);
            }
            if (Gate.PerformanceNotice.Length != 0) y = AddFooterRow(KindPerfNotice, 0, y, MeasureTextHeight(Gate.PerformanceNotice, width), null, spacing);
            if (Gate.DiagnosticHighPatchModsNote.Length != 0) y = AddFooterRow(KindHighPatchNote, 0, y, MeasureTextHeight(Gate.DiagnosticHighPatchModsNote, width), null, spacing);
            if (cachedManualCleanup != null) y = AddFooterRow(KindManualCleanup, 0, y, MeasureTextHeight(cachedManualCleanup, width), null, spacing);
            cachedContentHeight = y + 32f;
        }

        private static void RebuildOrder()
        {
            order = new int[Gate.Modules.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            // 稳定排序：分类码升序 → 原始 ID 自然升序（不随运行状态/勾选重排）
            Array.Sort(order, (a, b) =>
            {
                ModuleState x = Gate.Modules[a], y = Gate.Modules[b];
                ModuleMeta mx = ModuleCatalog.Get(x), my = ModuleCatalog.Get(y);
                int cx = string.CompareOrdinal(mx.CatCode, my.CatCode);
                if (cx != 0) return cx;
                int px, py, nx, ny;
                SplitId(x.Id, out px, out nx); SplitId(y.Id, out py, out ny);
                if (px != py) return px.CompareTo(py);
                if (nx != ny) return nx.CompareTo(ny);
                return string.CompareOrdinal(x.Id, y.Id);
            });
        }

        private static void SplitId(string id, out int prefix, out int number)
        {
            prefix = 0; number = 0;
            if (string.IsNullOrEmpty(id)) return;
            int p = 0;
            while (p < id.Length && (id[p] < '0' || id[p] > '9')) p++;
            for (int k = 0; k < p; k++) prefix = prefix * 128 + id[k];
            int k2 = p;
            while (k2 < id.Length && id[k2] >= '0' && id[k2] <= '9')
            {
                number = number * 10 + (id[k2] - '0');
                k2++;
            }
        }

        private static string DebugForceStateText()
        {
            if (Config != null && Config.DebugForce)
                return UiF("RimLean.UI.DebugForce.ActiveBanner", "[!] 调试强制已生效（跳过保护，勿久玩！）｜绕过={0}", Config.DebugBypassCount);
            return Ui("RimLean.UI.DebugForce.InactiveHint", "未开启强制（绕过全部自检回退，仅限开发测试）");
        }

        private static void DrawBottomBar(Rect bar)
        {
            if (BarButton4(bar, 0, 0, Ui("RimLean.UI.Preset.Conservative.Label", "智能保守"), Ui("RimLean.UI.Preset.Conservative.Tip", "当场筛选：仅低风险强等价、无已知冲突且校验通过的模块。"))) request = Request.Conservative;
            if (BarButton4(bar, 0, 1, Ui("RimLean.UI.Preset.Balanced.Label", "智能均衡（推荐）"), Ui("RimLean.UI.Preset.Balanced.Tip", "当场筛选：在保守基础上加入自带兜底与Tier1安全项，并自动处理依赖与同靶让渡。"))) request = Request.Balanced;
            if (BarButton4(bar, 0, 2, Ui("RimLean.UI.Preset.Aggressive.Label", "智能激进"), Ui("RimLean.UI.Preset.Aggressive.Tip", "当场筛选：纳入全部带安全兜底的模块；仍严格受急停/宿主/签名硬门限制。"))) request = Request.Aggressive;
            Color oldC = GUI.color;
            // 全量启用仍完整保留冲突仲裁、IL锚点自检与运行回退保护，使用温和浅蓝区分于高危调试入口
            GUI.color = new Color(0.84f, 0.91f, 1f);
            if (BarButton4(bar, 0, 3, Ui("RimLean.UI.Preset.All.Label", "全部启用(带护栏)"), Ui("RimLean.UI.Preset.All.Tip", "申请启用全部可用模块（含高代价与实验项）；仍完整保留冲突拦截、原版校验及异常自动回退，可正常游玩。"))) request = Request.AllRequest;
            GUI.color = oldC;

            if (BarButton4(bar, 1, 0, Ui("RimLean.UI.Action.ExportConfig.Label", "导出配置"), Ui("RimLean.UI.Action.ExportConfig.Tip", "保存Config/RimLean.export.xml，保留上次版本的bak文件。"))) request = Request.Export;
            if (BarButton4(bar, 1, 1, Ui("RimLean.UI.Action.ImportConfig.Label", "导入配置"), Ui("RimLean.UI.Action.ImportConfig.Tip", "读取同一路径的版本1配置；任何非法输入都保持当前设置。"))) request = Request.Import;
            if (BarButton4(bar, 1, 2, Ui("RimLean.UI.Action.ExportDiagnostic.Label", "导出诊断"), Ui("RimLean.UI.Action.ExportDiagnostic.Tip", "导出mod列表、模块状态、预设结果、降级摘要及Debug绕过核查记录；不含对话或凭据。"))) request = Request.Diagnostic;
            if (BarButton4(bar, 1, 3, Ui("RimLean.UI.Action.AllOff.Label", "全部关闭"), Ui("RimLean.UI.Action.AllOff.Tip", "把全部模块的启用表清空（不动急停 bit）；所有模块立即卸载并恢复原版计算。"))) request = Request.AllOff;

            if (BarButton4(bar, 2, 0, Ui("RimLean.UI.Action.ReleaseKill.Label", "解除急停"), Ui("RimLean.UI.Action.ReleaseKill.Tip", "清除急停标记并写盘（仅限无哨兵文件时）；哨兵存在时请手动删除哨兵文件。重启游戏后生效；不承诺运行期热卸载已挂载模块。仅在急停生效时可点。"))) request = Request.ReleaseKill;
            float colW = (bar.width - 24f) / 4f;
            GUI.Label(new Rect(bar.x + (colW + 8f), bar.y + 2 * 36f, colW, 28f), KillStateText());
            if (Gate.BootFailed) GUI.Label(new Rect(bar.x + (colW + 8f), bar.y + 3 * 36f, 2f * colW + 8f, 28f), Ui("RimLean.UI.Notice.BootFailed", "启动初始化失败：部分模块未挂载。请查看日志中的 RimLean 错误，修复后重启游戏。"));
            GUI.Label(new Rect(bar.x + 3 * (colW + 8f), bar.y + 3 * 36f, colW, 28f), ConsentWriteStateText());

            bool dfOn = Config != null && Config.DebugForce;
            // Debug 强制关闭全部回退防线：平时使用低调灰暗色置于角落避免误点，仅真实激活时才亮鲜红警告
            GUI.color = dfOn ? new Color(1f, 0.25f, 0.25f) : new Color(0.62f, 0.62f, 0.66f);
            if (BarButton4(bar, 2, 2, dfOn ? Ui("RimLean.UI.DebugForce.Exit.Label", "退出调试强制") : Ui("RimLean.UI.DebugForce.Enter.Label", "开发者强制模式(无保护)"),
                dfOn ? Ui("RimLean.UI.DebugForce.Exit.Tip", "立即退出Debug强制模式并按原冲突/锚点规则恢复降级与卸载。") : Ui("RimLean.UI.DebugForce.Enter.Tip", "仅限开发调试：跳过软冲突与IL校验回退保护，不具备长期游玩稳定性，开启后重启游戏自动关闭。")))
                request = dfOn ? Request.ExitDebugForce : Request.ToggleDebugForce;
            GUI.color = dfOn ? new Color(1f, 0.25f, 0.25f) : new Color(0.68f, 0.68f, 0.72f);
            GUI.Label(new Rect(bar.x + 3 * (colW + 8f), bar.y + 2 * 36f - 2f, colW, 34f), DebugForceStateText());
            GUI.color = oldC;

            {
                float reauditW = (bar.width - 24f) / 4f;
                Rect reauditRect = new Rect(bar.x, bar.y + 3 * 36f, reauditW, 28f);
                if (Widgets.ButtonText(reauditRect, Ui("RimLean.UI.Button.ReauditButton", "重新校验"))) RevalidateNow();
            }
            GUI.Label(new Rect(bar.x + 2f, bar.yMax - 22f, bar.width - 4f, 22f), Notice);
        }

        private static bool BarButton4(Rect bar, int row, int col, string label, string tip)
        {
            const float gap = 8f, height = 28f;
            float w = (bar.width - gap * 3f) / 4f;
            Rect rect = new Rect(bar.x + col * (w + gap), bar.y + row * (height + 8f), w, height);
            bool result = Widgets.ButtonText(rect, label);
            TooltipHandler.TipRegion(rect, tip);
            return result;
        }
        
        private static bool hudExpanded;
        private static float hudTps, hudMsPerTick, hudLastSampleTime = -1f;
        private static int hudLastTicks;
        private static GUIStyle hudTitleStyle, hudLineStyle, hudSubStyle, hudTechStyle;
        private static readonly List<string> hudProblems = new List<string>();

        private static void HudStyles()
        {
            if (hudTitleStyle != null) return;
            hudTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            hudLineStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            hudSubStyle = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            hudTechStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false };
        }

        
        // 而 HUD 降级行是 12px 字 + 固定高度矩形（见下方 GUI.Label），装不下这么多字——
        // 改前理由约 22 字（「挂载失败：HarmonyException」），改后可达 226 字，
        // 玩家在 HUD 上只看得见前半句。处理：**只在 HUD 这一层截断**，
        // 完整理由仍原样进 diagnostic.txt、探针日志与让渡信。
        //
        // ① 截断点必须落在代理对边界上——与 Core.cs 的 Gate.Desc 同一族缺陷，Desc 已加
        //    IsLowSurrogate 守卫，本层曾漏跟；emoji 的高代理恰落在 cut 位时 Substring 会切出
        //    未配对代理项，HUD 出一格 U+FFFD。**此项已实测复现**：把本方法逐字抽出编 .dll，
        //    反射扫 11 个 emoji 落点，未配对数全为 0（加固前的 48 字版在 k=47 处为 1，可作对照）。
        //    这是纯 .NET 字符串语义，与字体无关。
        //
        // ② 字数上限只是上界，**不等于一行装得下**——**这一条是算术估计，不是像素实测**，
        
        //    可从源码读出的部分：折叠态该行可用宽 = 544-16 = 528px，展开态 = 660-16 = 644px；
        //    样式 fontSize=12（见 HudStyles）。**不可离线取得的部分**：全角汉字在 12px 下的
        //    真实 advance，以及 hudSubStyle 的 wordWrap——后者继承 GUI.skin.label，本文件从未
        //    显式设置（只有 hudTechStyle 设了 wordWrap=false），Unity 内置 skin 在 native 侧。
        //    若 wordWrap 为 false 则长文本是右侧裁切而非换行，「被 18px 高度裁掉」的说法不成立。
        //    故按「12px 全角字 ≈ 1em = 12px」的字形设计惯例估算：48 字 ≈ 576px > 528px 必溢出，
        //    收窄到 36 字 ≈ 432px，前缀（约 73px）后仍余约 23px。取保守值：宁可少显示几个字。
        //    **待实机定案**：进游戏展开一条真实降级理由截图量像素，或读
        //    hudSubStyle.CalcSize(new GUIContent(s)).x 与 GUI.skin.label.wordWrap。
        private const int HudReasonMax = 36;
        private static string HudBrief(string reason)
        {
            if (string.IsNullOrEmpty(reason)) return reason;
            if (reason.Length <= HudReasonMax) return reason;
            int cut = HudReasonMax;
            // 与 Gate.Desc 同一条守卫：第 cut 位若是低代理，说明前一位高代理被切走 ⇒ 回退一格。
            if (cut > 0 && cut < reason.Length && char.IsLowSurrogate(reason[cut])) cut--;
            return reason.Substring(0, cut) + "…";
        }

        private static string HudSpeedName(int speed)
        {
            switch (speed) { case 0: return Ui("RimLean.UI.Hud.Speed.Paused", "已暂停"); case 1: return "×1"; case 2: return "×2"; case 3: return "×3"; case 4: return Ui("RimLean.UI.Hud.Speed.Fast4", "×4 超速"); default: return "×" + speed.ToString(CultureInfo.InvariantCulture); }
        }

        public static void DrawHud()
        {
            if (!ready || Config == null || !Config.Hud || Current.ProgramState != ProgramState.Playing) return;
            HudStyles();

            // --- 自测 TPS（不依赖 G1：每满 1 秒用游戏 tick 增量重算一次）---
            Verse.TickManager tm = Find.TickManager;
            float now = Time.realtimeSinceStartup;
            if (tm != null)
            {
                int ticks = tm.TicksGame;
                if (hudLastSampleTime < 0f || ticks < hudLastTicks) { hudLastSampleTime = now; hudLastTicks = ticks; }
                else if (now - hudLastSampleTime >= 1f)
                {
                    float window = now - hudLastSampleTime;
                    int delta = ticks - hudLastTicks;
                    if (delta > 0 && window > 0f)
                    {
                        hudTps = delta / window;
                        hudMsPerTick = 1000f / hudTps;
                    }
                    else { hudTps = 0f; hudMsPerTick = 0f; }
                    hudLastSampleTime = now; hudLastTicks = ticks;
                }
            }

            // --- 模块健康统计 ---
            int active = 0, blocked = 0, waiting = 0;
            hudProblems.Clear();
            for (int i = 0; i < Gate.Modules.Count; i++)
            {
                ModuleState s = Gate.Modules[i];
                if (s.Blocked) { blocked++; if (hudProblems.Count < 6) hudProblems.Add(UiF("RimLean.UI.Hud.Problem.Degraded", "{0} 已降级：{1}", s.Id, HudBrief(s.Reason))); }
                else if (s.WaitingConsent) { waiting++; if (hudProblems.Count < 6) hudProblems.Add(UiF("RimLean.UI.Hud.Problem.WaitingConsent", "{0} 等待确认（设置页开启）", s.Id)); }
                else if (s.Active) active++;
            }

            int speed = tm == null ? 0 : (int)tm.CurTimeSpeed;
            bool paused = speed == 0;
            Color tpsColor = paused ? new Color(0.75f, 0.75f, 0.75f) :
                hudTps >= 100f ? new Color(0.45f, 1f, 0.45f) :
                hudTps >= 60f ? new Color(1f, 0.85f, 0.35f) : new Color(1f, 0.4f, 0.4f);

            float height = hudExpanded ? 560f : 108f + (hudProblems.Count > 0 ? 20f * Math.Min(hudProblems.Count, 3) : 0f) + (Gate.PerformanceNotice.Length != 0 ? 18f : 0f);
            Rect box = new Rect(10f, 38f, hudExpanded ? 660f : 544f, height);
            GUI.Box(box, "");
            Rect inner = new Rect(box.x + 8f, box.y + 6f, box.width - 16f, box.height - 12f);

            // 第一行：TPS 大字 + 速档 + 展开按钮
            Rect titleRect = new Rect(inner.x, inner.y, inner.width - 74f, 26f);
            Color old = GUI.color; GUI.color = tpsColor;
            GUI.Label(titleRect, (paused ? "‖ " : "") + hudTps.ToString("F0", CultureInfo.InvariantCulture) + " TPS", hudTitleStyle);
            GUI.color = old;
            Rect speedRect = new Rect(inner.x + 118f, inner.y + 6f, 90f, 20f);
            GUI.Label(speedRect, HudSpeedName(speed), hudLineStyle);
            Rect toggleRect = new Rect(inner.xMax - 66f, inner.y + 2f, 66f, 22f);
            if (Widgets.ButtonText(toggleRect, hudExpanded ? Ui("RimLean.UI.Hud.Button.Collapse", "收起 ▴") : Ui("RimLean.UI.Button.DetailsCollapsed", "详情 ▾")))
                hudExpanded = !hudExpanded;
            TooltipHandler.TipRegion(toggleRect, Ui("RimLean.UI.Hud.ExpandButton.Tooltip", "展开技术明细（G1 原始计量与降级模块清单）。\n收起时只显示健康摘要。"));

            // 第二行：帧耗时 / 每 tick 耗时 / 模块健康
            // 逐帧 tick 占用：分子取引擎 TicksThisFrame，分母取同帧 TickRateMultiplier×2
            //（引擎自己那条 while 判据用的同一个量）。
            
            // 日志里的行号可能指向游戏程序集，不是本仓任何 .cs 的行号——看着像越界是正常的。
            
            // 先确认它指的是哪个文件再下结论。
            // 不取 HudSpeedName：SmartSpeed 对该 getter 加了 prefix 改写返回值，速档名在它接管时不是读数来源。
            string perFrame = "-";
            if (tm != null)
            {
                try
                {
                    float mult = tm.TickRateMultiplier;
                    int cap = (int)(mult * 2f);
                    if (mult > 0f && cap > 0)
                        perFrame = tm.TicksThisFrame.ToString(CultureInfo.InvariantCulture) + "/" + cap.ToString(CultureInfo.InvariantCulture);
                    
                    //   三个读数都打出来：倍率 mult、分子 TicksThisFrame、分母 cap。
                    //   若 TicksThisFrame 恒 0 ⇒「每帧 tick」读数失效。
                    R34Probe.Count("P1.HUD读数", "倍率=" + mult.ToString("F2")
                        + " 每帧tick=" + tm.TicksThisFrame + "/" + cap
                        + " 面板第二行=[" + perFrame + "]", firstN: 3, everyN: 600);
                    R34Probe.Gate("P1.读数非零", mult > 0f && cap > 0,
                        "倍率=" + mult.ToString("F2") + " 分母cap=" + cap + "（任一为 0 即读数失效）");
                }
                catch (Exception) { perFrame = "-"; }
            }
            float y = inner.y + 30f;
            GUI.Label(new Rect(inner.x, y, inner.width, 18f),
                UiF("RimLean.UI.Hud.MetricsLine", "每游戏tick {0}  ｜  帧均值 {1}  ｜  官方tick计时 {2}  ｜  每帧tick {3}", 
                    hudTps > 0f ? hudMsPerTick.ToString("F1", CultureInfo.InvariantCulture) + " ms" : "-",
                    G1.FrameMeanMs > 0f ? G1.FrameMeanMs.ToString("F1", CultureInfo.InvariantCulture) + " ms" : "-",
                    tm != null && tm.MeanTickTime > 0f ? (tm.MeanTickTime * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " ms" : "-",
                    perFrame),
                hudLineStyle);
            y += 22f;
            string health = UiF("RimLean.UI.Hud.Health.Running", "模块：{0} 运行中", active);
            if (waiting > 0) health += UiF("RimLean.UI.Hud.Health.Waiting", " · {0} 等确认", waiting);
            if (blocked > 0) health += UiF("RimLean.UI.Hud.Health.Blocked", " · {0} 已降级", blocked);
            GUI.color = blocked > 0 ? new Color(1f, 0.5f, 0.4f) : old;
            GUI.Label(new Rect(inner.x, y, inner.width, 18f), health, hudLineStyle);
            GUI.color = old;
            y += 22f;

            if (Gate.PerformanceNotice.Length != 0)
            {
                GUI.color = new Color(1f, 0.7f, 0.3f);
                GUI.Label(new Rect(inner.x, y, inner.width, 18f), Ui("RimLean.UI.Hud.ConflictNotice", "[!] 检测到可能重叠的性能优化Mod，详见设置页"), hudSubStyle);
                GUI.color = old; y += 20f;
            }
            if (!hudExpanded && hudProblems.Count > 0)
            {
                GUI.Label(new Rect(inner.x, y, inner.width, 18f), hudProblems[0], hudSubStyle);
                if (hudProblems.Count > 1)
                    GUI.Label(new Rect(inner.x, y + 16f, inner.width, 18f), UiF("RimLean.UI.Hud.MoreProblems", "…另有 {0} 条，点「详情」看全", hudProblems.Count - 1), hudSubStyle);
            }

            if (hudExpanded)
            {
                y += 6f;
                GUI.Label(new Rect(inner.x, y, inner.width, 16f), Ui("RimLean.UI.Hud.TechHeader", "──── 技术明细（调试用，可不读）────"), hudSubStyle);
                y += 18f;
                if (hudProblems.Count > 0)
                {
                    for (int i = 0; i < hudProblems.Count; i++)
                    { GUI.Label(new Rect(inner.x, y, inner.width, 16f), hudProblems[i], hudSubStyle); y += 16f; }
                    y += 4f;
                }
                Rect techRect = new Rect(inner.x, y, inner.width, box.yMax - y - 6f);
                GUI.BeginGroup(techRect);
                GUI.Label(new Rect(0f, 0f, techRect.width, techRect.height), Gate.Summary, hudTechStyle);
                GUI.EndGroup();
            }
        }
        private static string Tip(string id)
        {
            switch (id)
            {
                case "M01": return Ui("RimLean.UI.Tip.M01", "保原注销语义，命中时少一次扫描。比较接口或依赖变更自动禁用。");
                case "M02": return Ui("RimLean.UI.Tip.M02", "仅复用同步CompleteAll的句柄实参；不回收作业输出。上限4096。");
                case "M03": return Ui("RimLean.UI.Tip.M03", "17种纯类型分类。当前Type参与键，最多4096项。");
                case "M04": return Ui("RimLean.UI.Tip.M04", "只删除首循环重复的固定LOS查询；保第二矩阵和清理。");
                case "M05": return Ui("RimLean.UI.Tip.M05", "Tier2默认关：同次字典命中后复用float，不改音频时钟。");
                case "M06": return Ui("RimLean.UI.Tip.M06", "缓存原120点温度结果；当前基温/振幅/世界层参与键。");
                case "M07": return Ui("RimLean.UI.Tip.M07", "Tier2默认关：原正序计数谓词内联，不删额外日志。");
                case "M08": return Ui("RimLean.UI.Tip.M08", "Text入口字符值缓存；完整native测量、字体、宽度和控件事件保留。");
                case "R06": return Ui("RimLean.UI.Tip.R06", "A0默认关：原同步完整资源账，204tick原扫；结构/公开字典变化原扫；关闭先对账。8图，每图256组/32768储格/65536物件出现/4096Def。");
                case "R22": return Ui("RimLean.UI.Tip.R22", "A0默认关：原种植协程类型位置索引，原序/回调/随机保持；每类8个List、每List最多65536项；关闭清位置表。");
                case "R12": return Ui("RimLean.UI.Tip.R12", "A0默认关：仅原组件查询的完整RuntimeType二元关系；8192对加最近槽，原Def/组件字段/循环现读，未知Type原路。");
                case "R15": return Ui("RimLean.UI.Tip.R15", "A0默认关：仅原GC通知的同批记忆稳定清理，不改保留集合；64至65536项私有缓冲，默认顺序后端，关闭释放派生引用。");
                case "R09": return Ui("RimLean.UI.Tip.R09", "A0默认关：改写点上移到技能追踪器的一次集中调用，只改道其中唯一一处；trait/午夜/升级降级仍走原版。基因兼容闸：探到有其他 Mod 的补丁在改技能衰减（如装了该类基因），本模块整条让路交还原链。");
                case "R03": return Ui("RimLean.UI.Tip.R03", "A0默认关：改在寻路主循环入口直读引擎当帧权威脏格集（8个只读前缀，脏格只来自直读、通知点降为计量与结构变更探测），只采集不发布增量、原版全量照跑；8图，脏格超4096或超全图八分之一即整表作废，无整表快照。");
                case "P10": return Ui("RimLean.UI.Tip.P10", "特敏探针（默认关）：随行只读诊断——激活身份/周期行/降级即时行/摘要，落 Config/RimLeanLogs/ 下日志；会话日志保留最近 8 个、单文件上限 8MB；自身故障静默自禁，宿主模块零影响。");
                case "G1": return Ui("RimLean.UI.Tip.G1", "细粒度计量，默认关：计量自身有开销；输入或执行合同失效时恢复原计算。时长是inclusive，不能相加为节省。");
                case "N1": return Ui("RimLean.UI.Tip.N1", "A0默认关：思考树优先级排序去重，复用同轮已算出的子节点优先级；本机核验只看被调方法自身指令，看不到再往下的调用，无实测收益数字。");
                case "N10": return Ui("RimLean.UI.Tip.N10", "A0默认关：纯网格核并行化粒度实测与宿主实测；零提速、不做任何优化，真实批量下并行多数档位是净亏损，该方向判定不做改造。");
                case "N11": return Ui("RimLean.UI.Tip.N11", "A0默认关：官方并行段竞态修复；涉及寻路，保守优先默认关。修正官方多线程代码里一处读写不同步。");
                case "N12": return Ui("RimLean.UI.Tip.N12", "A0默认关：悬停判定世界池支链消除；站上地图格子的pawn数量每时每刻在变，命中率低时只有开销。");
                case "N13": return Ui("RimLean.UI.Tip.N13", "A0默认关：GPU算力浪费检测与启用告知；零提速，只检测与告知。是否去掉启动参数是玩家自己的决定，本模块不代劳。");
                case "N14": return Ui("RimLean.UI.Tip.N14", "A0默认关：统计求值管线重复计费测量；零提速、净开销。实测统计值随所站格子光照而变，缓存不安全，故只测量不缓存。");
                case "N15": return Ui("RimLean.UI.Tip.N15", "A1默认关：检视面板检视字符串帧内复用；未到期时显示为上一次拼好的旧快照，鼠标一动或有键鼠输入立即重拼。");
                case "N16": return Ui("RimLean.UI.Tip.N16", "A0默认关：紧急与常规工作表去重测量；实测结论为否定——两表互斥、交集为0、不存在可去重的重复面，零加速。");
                case "N17": return Ui("RimLean.UI.Tip.N17", "A0默认关：存档压缩耗时测量（纯测量器，零挂载）。实测真实存档中仅2.0%~3.3%的字节经过压缩、序列化写入占72.8%~81.5%；方案卷所依据的官方并行压缩模板实测从未被实例化（外部引用=0），故判定放弃该方向，本模块只报告占比数据，不改动存档字节。");
                case "N2": return Ui("RimLean.UI.Tip.N2", "A0默认关：常驻思考树空转早退；本模块自己要跑一次前置条件检查，命中率低时只有开销没有收益。");
                case "N3": return Ui("RimLean.UI.Tip.N3", "A0默认关：需求排序器实质逻辑同轮复用；量级属微秒至亚毫秒候选，无实测数字。");
                case "N4": return Ui("RimLean.UI.Tip.N4", "A0默认关：最近物全局回退可达性去重；静态实测显示当前二进制下全部调用点都带业务回调，去重表实际命中为零，等于一台计量器。");
                case "N5": return Ui("RimLean.UI.Tip.N5", "A0默认关：HealthTick空转早退；实测51个伤病类型有37个通知方法不落在这两个空方法上，命中率天然偏低，收益存在为零的情形。");
                case "N6": return Ui("RimLean.UI.Tip.N6", "A0默认关：CanReserve重复全表查询合并；预订表条目少时，省下的翻表量小于新增开销，会比原版更慢。");
                case "N7": return Ui("RimLean.UI.Tip.N7", "A0默认关：消息背景判定帧内合并；窗口栈每增删一个非即时窗就作废重算，窗口频繁开关时命中率下降。");
                case "N8": return Ui("RimLean.UI.Tip.N8", "A0默认关：环境节拍重复求值去重；额外占用极少量内存，无实测收益。");
                case "N9": return Ui("RimLean.UI.Tip.N9", "A0默认关：加载期交叉引用三段并行；接管线设在2048，中小mod列表下从不接管，退化为纯测量器。");
                case "R01": return Ui("RimLean.UI.Tip.R01", "A2默认关：把一帧内最多推进45.45毫秒的固定线换成按目标帧率算的预算，只减不加；改善交互尾延迟，现实一秒完成的tick只减不增。");
                case "R02": return Ui("RimLean.UI.Tip.R02", "A1默认关：纯展示子段最多跳过3次绘制机会、100毫秒到期强刷；选中/输入/生命危险告警立即刷新。");
                case "R04": return Ui("RimLean.UI.Tip.R04", "A0默认关：网格作业逐格免重算 + 派发口拆掉K份网格之间的串行等待；派发口未生效时自动只留逐格路径，无法证明无别名即禁用。若worker已被占满则并行这一路收益为0。");
                case "R05": return Ui("RimLean.UI.Tip.R05", "候测默认关：可达性非空清表代际替换与重复纯查询合并；原版已有的空表早退不重复计功。");
                case "R08": return Ui("RimLean.UI.Tip.R08", "A2候测默认关：非紧急寻路请求最多延后2个游戏tick平峰；平均CPU节省理论上为0减H，不提TPS。");
                case "R10": return Ui("RimLean.UI.Tip.R10", "候测默认关：已封闭域内共享纯子计算；不推迟任何临床判定，量级为微秒至亚毫秒候选。");
                case "R13": return Ui("RimLean.UI.Tip.R13", "A1默认关：相邻且状态完全一致的不透明绘制提交合并；只做原顺序相邻，透明物与未知材质走原路。");
                case "R16": return Ui("RimLean.UI.Tip.R16", "A0默认关：只改存档XML排版表示层，保留全部元素属性与引用ID；不删任何世界内容，体积收益待测。");
                case "R17": return Ui("RimLean.UI.Tip.R17", "A0默认关：缓存非DDS图片解码压缩后的像素结果，上限512MB；按原图内容+压缩开关+引擎版本核签，读前逐字段校验并做SHA256摘要比对，缺失/截断/校验失败/配置变化一律回原加载并销毁半成品纹理；GPU快压分支输出无CPU副本、只计数不缓存。");
                case "R18": return Ui("RimLean.UI.Tip.R18", "A0默认关：只读XPath与名字查找结果复用，加载期纯查找加速；Def构造与PatchOperation维持原序，收益待测。");
                case "R19": return Ui("RimLean.UI.Tip.R19", "候测默认关：把I/O写入移到后台，需一致快照；崩溃前未完成的写入不会显示为保存成功。");
                case "R20": return Ui("RimLean.UI.Tip.R20", "A0默认关：纯核scratch按域私有化减少争锁与分配；不碰可变游戏对象与Unity建毁，GC收益待测。");
                default: return Ui("RimLean.UI.Tip.Default", "细粒度计量有自耗，默认关；输入或执行合同失效时恢复原计算。时长是inclusive，不能相加为节省。");
            }
        }
        public static void ProcessUi()
        {
            if (Config == null) return;
            if (desired.Length != Gate.Modules.Count)
            {
                desired = new bool[Gate.Modules.Count];
                changedFlags = new bool[Gate.Modules.Count];
                seenBlocked = new bool[Gate.Modules.Count];
                tips = new string[Gate.Modules.Count];
                for (int i = 0; i < tips.Length; i++) tips[i] = Tip(Gate.Modules[i].Id);
                RebuildOrder();
            }
            ready = true;
            if (!logDirUiInit)
            {
                logDirDraft = Config.CustomLogDir ?? "";
                RefreshLogDirStatus();
                logDirUiInit = true;
            }
            if (!Gate.ApplyPending && !Gate.ApplyInFlight && pendingPresetOutcome != null)
            {
                string cfgDir = null;
                try { cfgDir = GenFilePaths.ConfigFolderPath; } catch { }
                PresetEngine.ReadbackAndExport(pendingPresetOutcome, Config, Gate.Modules, cfgDir);
                notice = PresetEngine.SummaryLine(pendingPresetOutcome);
                pendingPresetOutcome = null;
            }
            bool anyFlag = false;
            for (int i = 0; i < changedFlags.Length; i++) if (changedFlags[i]) { anyFlag = true; break; }
            if (anyFlag || hudChanged)
            {
                var ids = new HashSet<string>(Config.EnabledIds.Split(','), StringComparer.Ordinal);
                for (int i = 0; i < desired.Length && i < changedFlags.Length; i++)
                {
                    if (changedFlags[i])
                    {
                        if (desired[i]) ids.Add(Gate.Modules[i].Id);
                        else ids.Remove(Gate.Modules[i].Id);
                        changedFlags[i] = false;
                    }
                }
                Commit(Canonical(ids), hudChanged ? desiredHud : Config.Hud);
                hudChanged = false;
            }
            if (probeChanged)
            { CommitProbe(desiredProbeCollect); probeChanged = false; }
            if (coexistChanged)
            { CommitCoexist(desiredCoexist); coexistChanged = false; }
            Request current = request; request = Request.None;
            try
            {
                if (current == Request.Conservative) ApplyDynamicPreset(PresetProfile.Conservative);
                else if (current == Request.Balanced) ApplyDynamicPreset(PresetProfile.Balanced);
                else if (current == Request.Aggressive) ApplyDynamicPreset(PresetProfile.Aggressive);
                else if (current == Request.AllRequest) ApplyDynamicPreset(PresetProfile.AllRequest);
                else if (current == Request.PureReset) PureReset();
                else if (current == Request.BenchmarkAB) StartBenchmark(false);
                else if (current == Request.BenchmarkCategories) StartBenchmark(true);
                else if (current == Request.BenchmarkStop) StopBenchmark();
                else if (current == Request.Export) Export();
                else if (current == Request.Import) Import();
                else if (current == Request.Diagnostic) Diagnostic();
                else if (current == Request.AllOff) AllOff();
                else if (current == Request.ReleaseKill) ReleaseKillSwitch();
                else if (current == Request.ToggleDebugForce) ConfirmEnableDebugForce();
                else if (current == Request.ExitDebugForce) ExitDebugForce();
                else if (current == Request.OpenLogDir)
                {
                    string openErr;
                    if (Probe.OpenLogDir(out openErr))
                        notice = UiF("RimLean.UI.Notice.LogsOpened", "已打开日志目录：{0}", Probe.CurrentLogDir());
                    else
                        notice = UiF("RimLean.UI.Notice.LogsOpenFailed", "无法打开日志目录：{0}", openErr);
                    RefreshLogDirStatus();
                }
                else if (current == Request.ClearLogs)
                {
                    int clearFailed;
                    int deleted = Probe.ClearOwnLogs(out clearFailed);
                    notice = UiF("RimLean.UI.Notice.LogsCleared", "已清空 {0} 个本模组日志文件（失败 {1} 个）；目录中其它文件未触碰。", deleted, clearFailed);
                    RefreshLogDirStatus();
                }
                else if (current == Request.ApplyLogDir)
                {
                    string applyMsg;
                    bool applyOk = Probe.SetCustomLogDir(logDirDraft, out applyMsg);
                    if (applyOk) { try { Instance.WriteSettings(); } catch { } }
                    logDirDraft = Config.CustomLogDir ?? "";
                    notice = applyMsg;
                    RefreshLogDirStatus();
                }
            }
            catch (Exception e) { notice = UiF("RimLean.UI.Notice.OperationFailed", "操作失败，原配置保留：{0} / {1}", Gate.Desc(e), e.Message); }
            for (int i = 0; i < desired.Length; i++)
            {
                desired[i] = Config.Wants(Gate.Modules[i].Id);
                if (Gate.Modules[i].Blocked && !seenBlocked[i])
                {
                    seenBlocked[i] = true;
                    Events[eventCursor] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + " observed " + Gate.Modules[i].Label;
                    eventCursor = (eventCursor + 1) % Events.Length; eventCount = Math.Min(eventCount + 1, Events.Length);
                }
            }
            desiredHud = Config.Hud;
            desiredProbeCollect = Config.ProbeCollect;
            desiredCoexist = Config.CoexistAdjudication;
            if (!Config.Guided && Current.ProgramState == ProgramState.Playing && Current.Game != null)
            {
                Find.LetterStack.ReceiveLetter(Ui("RimLean.UI.Letter.ReadyTitle", "边缘性能已就绪"), Ui("RimLean.UI.Letter.ReadyBody", "默认采用均衡预设。输入或执行合同失效时恢复原计算，原因可在Mod设置查看；HUD和细粒度计量默认关闭。"), LetterDefOf.NeutralEvent);
                Config.Guided = true;
                try { Instance.WriteSettings(); } catch (Exception e) { notice = UiF("RimLean.UI.Notice.GuidedWriteFailed", "引导状态写入失败：{0}", Gate.Desc(e)); }
            }
        }
        private static void ApplyDynamicPreset(PresetProfile profile)
        { ApplyDynamicPreset(profile, null, false); }

        private static void ApplyDynamicPreset(PresetProfile profile, HashSet<string> excludeIds, bool pureReset)
        {
            if (Config != null && Config.KillActive)
            {
                notice = Ui("RimLean.UI.Notice.BatchKillBlocked", "急停生效中，未处理任何启用请求。");
                return;
            }
            PresetOutcome plan = PresetEngine.ComputePlan(profile, Config, Gate.Modules);
            if (excludeIds != null && excludeIds.Count > 0)
            {
                plan.RequestedIds.ExceptWith(excludeIds);
                plan.RequestedCount = plan.RequestedIds.Count;
            }
            var pending = Gate.CollectPendingConsent(plan.RequestedIds);
            if (pending.Count > 0)
            {
                if (Find.WindowStack == null)
                {
                    notice = UiF("RimLean.UI.Notice.PresetCancelled", "已取消预设「{0}」，当前配置保持不变。", profile);
                    return;
                }
                if (!string.IsNullOrEmpty(Gate.ConsentWriteErrorState))
                    notice = UiF("RimLean.UI.Notice.ConsentWriteError", "同意写入未恢复：盘面可能未更新（{0}）。请勿反复确认，稍后重试或重启游戏。", Gate.ConsentWriteErrorState);
                if (Gate.ConsentWriteBackoffActive)
                {
                    notice = Ui("RimLean.UI.Notice.ConsentWriteBackoff", "上次保存未成功，退避期内暂不弹出确认窗，请稍后重试。");
                    return;
                }
                pureResetPendingProbeOff = pureReset;
                Gate.BatchConsentDialogOpen = true;
                try
                {
                    Find.WindowStack.Add(new BatchConsentWindow(pending, CountAlreadyApproved(plan.RequestedIds), delegate(BatchConsentDecision decision)
                    {
                        OnPresetBatchDecision(profile, plan, pending, decision);
                    }));
                }
                catch (Exception e)
                {
                    Gate.BatchConsentDialogOpen = false;
                    pureResetPendingProbeOff = false;
                    try { Log.Error("[RimLean] preset batch consent open failed: " + Gate.Desc(e)); } catch { }
                    notice = UiF("RimLean.UI.Notice.ConsentOpenFailed", "确认窗打开失败：{0}", Gate.Desc(e));
                }
                return;
            }

            pendingPresetOutcome = plan;
            if (!Commit(Canonical(plan.RequestedIds), Config.Hud)) return;
            bool probeStillOn = pureReset && Config != null && Config.ProbeCollect;
            if (probeStillOn) CommitProbe(false);
            if (!probeStillOn || !Config.ProbeCollect)
                notice = UiF("RimLean.UI.Notice.PresetApplied", "{0}：已请求 {1}，预计生效 {2}（本帧应用后回读实际状态）。", profile, plan.RequestedCount, plan.PredictedActiveCount);
        }

        // 纯净重置（T23 §2.3.4）：沿用智能均衡预设应用路径（ComputePlan→同意→Commit 同一事务），
        // 计算后剔除三集合与四停用模块；成功落盘后关探针（同意取消不关、直通/同意成功才走 CommitProbe 写盘路径）。
        private static void PureReset()
        {
            if (Config == null) return;
            if (Config.KillActive)
            {
                notice = Ui("RimLean.UI.Notice.BatchKillBlocked", "急停生效中，未处理任何启用请求。");
                return;
            }
            var exclude = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ModuleCatalog.PureMeterObserverIds) exclude.Add(id);
            foreach (string id in ModuleCatalog.BetaCandidateIds) exclude.Add(id);
            foreach (string id in ModuleCatalog.OriginalBugfixIds) exclude.Add(id);
            exclude.Add("R02"); exclude.Add("R13"); exclude.Add("G2308"); exclude.Add("G_NS018_12");
            ApplyDynamicPreset(PresetProfile.Balanced, exclude, true);
        }

        // 软旁路测速入口（契约 Gate.SoftBypassBenchmark）：仅游戏运行中可启；成功后关闭设置窗回地图（沿用 Window.Close 同族写法）。
        private static void StartBenchmark(bool categoryMode)
        {
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
            {
                notice = Ui("RimLean.UI.BenchmarkUnavailable", "游戏未在运行，无法开始测速。");
                return;
            }
            if (!Gate.SoftBypassBenchmark.Start(categoryMode))
            {
                notice = Ui("RimLean.UI.BenchmarkUnavailable", "游戏未在运行，无法开始测速。");
                return;
            }
            CloseSettingsWindow();
        }

        private static void StopBenchmark()
        {
            Gate.SoftBypassBenchmark.Abort();
            notice = null;
        }

        private static void CloseSettingsWindow()
        {
            try
            {
                var ws = Find.WindowStack;
                if (ws == null) return;
                for (int i = 0; i < ws.Windows.Count; i++)
                {
                    Window w = ws.Windows[i] as Window;
                    if (w != null && w.GetType() == typeof(Dialog_ModSettings)) { w.Close(); break; }
                }
            }
            catch { }
        }

        private static int CountAlreadyApproved(IEnumerable<string> requestedIds)
        {
            if (Config == null || requestedIds == null) return 0;
            var wanted = new HashSet<string>(requestedIds, StringComparer.Ordinal);
            int n = 0;
            for (int i = 0; i < Gate.Modules.Count; i++)
            {
                ModuleState s = Gate.Modules[i];
                if (s != null && wanted.Contains(s.Id) && !s.Blocked && s.ContractId != null && Config.Approved(s.ContractId)) n++;
            }
            return n;
        }

        private static void OnPresetBatchDecision(PresetProfile profile, PresetOutcome plan, List<PendingConsentItem> pending, BatchConsentDecision decision)
        {
            if (Config == null) return;
            bool pure = pureResetPendingProbeOff; pureResetPendingProbeOff = false;
            if (decision == BatchConsentDecision.Cancelled)
            {
                notice = UiF("RimLean.UI.Notice.PresetCancelled", "已取消预设「{0}」，当前配置保持不变。", profile);
                return;
            }
            var cids = new List<string>();
            var enabledIds = new HashSet<string>(plan.RequestedIds, StringComparer.Ordinal);
            int removedActual = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                if (decision == BatchConsentDecision.ApproveAll || pending[i].Group == 0) cids.Add(pending[i].ContractId);
                if (decision == BatchConsentDecision.StrictOnly && pending[i].Group != 0 && enabledIds.Remove(pending[i].Id)) removedActual++;
            }
            // T19 R1 B1：预设改走 Core 单次写事务（批准集+新启用表一次落盘、回读校验、失败补偿旧双快照），不再 Approve+Commit 两写。
            // 实际剔除以事务盘面增量为准（旧 EnabledIds 中未进入新串条目数，与 Pump 同口径）；上方本地计数仅为请求侧参考，下方以事务返回值覆盖。KillActive 由事务入口同口径拒写。
            int txRemoved;
            if (!Gate.TryConsentWriteTransaction(cids, Canonical(enabledIds), Config.Hud, out txRemoved))
            {
                notice = UiF("RimLean.UI.Notice.SettingsSaveFailed", "保存设置失败，盘面状态可能未更新（内存已恢复原值）：{0}", ConsentWriteFailureDetail());
                return;
            }
            Gate.ApplyPending = true;
            pendingPresetOutcome = plan;
            removedActual = txRemoved;
            bool probeStillOn = pure && Config.ProbeCollect;
            if (probeStillOn) CommitProbe(false);
            if (probeStillOn && Config.ProbeCollect) { }
            else if (decision == BatchConsentDecision.StrictOnly)
                notice = UiF("RimLean.UI.Notice.PresetAppliedStrictRemoved", "{0}：已保存；实际剔除 {1} 项，启用 {2} 项。", profile, removedActual, enabledIds.Count);
            else
                notice = UiF("RimLean.UI.Notice.PresetAppliedWithConsent", "{0}：已授权并请求 {1}，预计生效 {2}（本帧应用后回读实际状态）。", profile, plan.RequestedCount, plan.PredictedActiveCount);
        }

        public enum BatchConsentDecision { ApproveAll, StrictOnly, Cancelled }

        // T17: unified batch consent window. Preset / import / Pump (manual-check) paths share this
        // window; the window itself never writes Config — the onDecision callback executes the choice.
        public sealed class BatchConsentWindow : Window
        {
            private readonly List<PendingConsentItem> pending;
            private readonly int alreadyApprovedCount;
            private Action<BatchConsentDecision> onDecision;
            private bool decided;
            private Vector2 scrollPosition;

            public BatchConsentWindow(List<PendingConsentItem> pendingItems, int alreadyApproved, Action<BatchConsentDecision> callback)
            {
                pending = pendingItems ?? new List<PendingConsentItem>();
                alreadyApprovedCount = alreadyApproved;
                onDecision = callback;
                absorbInputAroundWindow = true;
            }

            protected override void SetInitialSizeAndPosition()
            {
                float w = Mathf.Min(840f, UI.screenWidth - 40f);
                float h = Mathf.Min(700f, UI.screenHeight - 40f);
                windowRect = new Rect((UI.screenWidth - w) / 2f, (UI.screenHeight - h) / 2f, w, h);
            }

            public override void DoWindowContents(Rect inRect)
            {
                try { DrawContents(inRect); }
                catch (Exception e)
                {
                    try { Log.Error("[RimLean] T17 batch consent render failed: " + Gate.Desc(e)); } catch { }
                    Decide(BatchConsentDecision.Cancelled);
                }
            }

            private static string RowText(PendingConsentItem item)
            {
                string title = item.Meta != null ? item.Meta.PlainTitle : (item.State != null && item.State.Name != null ? item.State.Name : item.Id);
                string row = item.Id + " " + title;
                if (item.Meta != null && !string.IsNullOrEmpty(item.Meta.RiskTag)) row += " [" + RiskTagDisplay(item.Meta.RiskTag) + "]";
                return row;
            }

            private void DrawContents(Rect inRect)
            {
                float y = inRect.y;
                Text.Font = GameFont.Medium;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 28f), UiF("RimLean.UI.Dialog.BatchConsentTitle", "新模块启用确认（待确认 {0} 项）", pending.Count));
                Text.Font = GameFont.Small;
                y += 32f;
                if (alreadyApprovedCount > 0)
                {
                    Widgets.Label(new Rect(inRect.x, y, inRect.width, 22f), UiF("RimLean.UI.Dialog.BatchConsentAlreadyApproved", "本次请求中有 {0} 个模块已获授权，将直接启用，不再重复确认。", alreadyApprovedCount));
                    y += 26f;
                }
                string explain = Ui("RimLean.UI.Dialog.BatchConsentExplain", "标红模块启用后行为将与原版不同，包括可能延迟（如 R01、G2184）与原版缺陷修复（VBF01、VBF02）。请逐条查看详情后再决定。弱等价模块单列一组，不属于标红组。所有模块随时可在设置中关闭，立即恢复原版计算。导入配置不会绕过本确认。");
                float explainH = MeasureTextHeight(explain, inRect.width - 16f) + 8f;
                Widgets.Label(new Rect(inRect.x, y, inRect.width - 16f, explainH), explain);
                y += explainH + 4f;

                float buttonsH = 32f;
                float gap = 8f;
                Rect scrollRect = new Rect(inRect.x, y, inRect.width, Mathf.Max(80f, inRect.yMax - y - buttonsH - gap));
                float viewW = scrollRect.width - 20f;
                var rowHeights = new List<float>(pending.Count);
                float contentH = 18f;
                for (int i = 0; i < pending.Count; i++)
                {
                    float prefixW = pending[i].Group == 2 ? 128f : 0f;
                    float textW = Mathf.Max(80f, viewW - prefixW - 96f);
                    float rh = Mathf.Max(24f, MeasureTextHeight(RowText(pending[i]), textW) + 2f);
                    rowHeights.Add(rh);
                    contentH += rh + 4f;
                }
                contentH += 3f * 34f;
                Rect viewRect2 = new Rect(0f, 0f, viewW, Mathf.Max(scrollRect.height, contentH));
                Widgets.BeginScrollView(scrollRect, ref scrollPosition, viewRect2);
                try
                {
                    float cy = 0f;
                    string[] groupKeys = { "RimLean.UI.Dialog.BatchConsentGroupStrict", "RimLean.UI.Dialog.BatchConsentGroupWeak", "RimLean.UI.Dialog.BatchConsentGroupVisible" };
                    string[] groupFallbacks = { "严格等价优化", "弱等价——请阅读详情", "行为将与原版不同" };
                    for (int g = 0; g < 3; g++)
                    {
                        Widgets.Label(new Rect(0f, cy, viewW, 24f), Ui(groupKeys[g], groupFallbacks[g]));
                        cy += 28f;
                        for (int i = 0; i < pending.Count; i++)
                        {
                            PendingConsentItem item = pending[i];
                            if (item.Group != g) continue;
                            float rh = rowHeights[i];
                            float textX = 0f;
                            if (g == 2)
                            {
                                Color oldC = GUI.color;
                                GUI.color = new Color(1f, 0.38f, 0.35f);
                                Widgets.Label(new Rect(textX, cy, 124f, rh), Ui("RimLean.UI.Dialog.BatchConsentRowDifferent", "与原版不同"));
                                GUI.color = oldC;
                                textX += 128f;
                            }
                            Widgets.Label(new Rect(textX, cy, Mathf.Max(60f, viewW - textX - 96f), rh), RowText(item));
                            Rect btnRect = new Rect(viewW - 88f, cy, 84f, 24f);
                            if (Widgets.ButtonText(btnRect, Ui("RimLean.UI.Button.DetailsCollapsed", "详情 ▾"))) ShowDetail(item);
                            cy += rh + 4f;
                        }
                        cy += 6f;
                    }
                }
                finally { Widgets.EndScrollView(); }

                float btnY = inRect.yMax - buttonsH;
                float btnW = (inRect.width - gap * 2f) / 3f;
                if (Widgets.ButtonText(new Rect(inRect.x, btnY, btnW, buttonsH), Ui("RimLean.UI.Button.BatchApproveAll", "全部确认启用"))) Decide(BatchConsentDecision.ApproveAll);
                bool hasBC = false;
                for (int i = 0; i < pending.Count; i++) if (pending[i].Group != 0) { hasBC = true; break; }
                GUI.enabled = hasBC;
                bool strictClicked = Widgets.ButtonText(new Rect(inRect.x + btnW + gap, btnY, btnW, buttonsH), Ui("RimLean.UI.Button.BatchStrictOnly", "仅启用严格等价项"));
                GUI.enabled = true;
                if (strictClicked) Decide(BatchConsentDecision.StrictOnly);
                if (Widgets.ButtonText(new Rect(inRect.x + 2f * (btnW + gap), btnY, btnW, buttonsH), Ui("RimLean.UI.Button.BatchCancel", "取消"))) Decide(BatchConsentDecision.Cancelled);
            }

            private static void ShowDetail(PendingConsentItem item)
            {
                string body = item.State != null && item.State.ContractDescription != null ? item.State.ContractDescription : "";
                if (item.HasCatalogNote && item.Meta != null)
                {
                    body += "\n\n" + item.Meta.PlainEffect + "\n\n" + item.Meta.TechSummary;
                }
                else
                {
                    body += "\n\n" + Ui("RimLean.UI.Dialog.BatchNoCatalog", "该模块暂无目录说明。");
                }
                try
                {
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(body, delegate { }, delegate { }, false, Ui("RimLean.UI.Dialog.BatchDetailTitle", "模块详情")));
                }
                catch (Exception e)
                {
                    // 主确认窗仍在窗栈中：不复位 BatchConsentDialogOpen（其 PreClose 负责复位），仅记日志并提示。
                    try { Log.Error("[RimLean] batch consent detail open failed: " + Gate.Desc(e)); } catch { }
                    notice = UiF("RimLean.UI.Notice.ConsentOpenFailed", "确认窗打开失败：{0}", Gate.Desc(e));
                }
            }

            private void Decide(BatchConsentDecision decision)
            {
                if (decided) return;
                decided = true;
                Action<BatchConsentDecision> cb = onDecision;
                onDecision = null;
                try { if (cb != null) cb(decision); }
                finally { Close(); }
            }

            public override void PreClose()
            {
                base.PreClose();
                Gate.BatchConsentDialogOpen = false;
                if (!decided)
                {
                    decided = true;
                    Action<BatchConsentDecision> cb = onDecision;
                    onDecision = null;
                    if (cb != null)
                    {
                        try { cb(BatchConsentDecision.Cancelled); } catch { }
                    }
                }
            }
        }

        private static void RevalidateNow()
        {
            if (Config == null) return;
            int before = 0;
            for (int i = 0; i < Gate.Modules.Count; i++) if (Gate.Modules[i].Blocked) before++;
            Gate.ManualRevalidate();
            int after = 0;
            for (int i = 0; i < Gate.Modules.Count; i++) if (Gate.Modules[i].Blocked) after++;
            // T19 R1 B2：三态分流——完成 / 急停跳过(skipped) / 未完整完成失败，不得再把 skipped 假报为完成。
            // skipped 与 incomplete 复用同一既有键（不新增 XML 键），简中回退文案分别明示「已跳过」与「未完整完成」，且附 Note 原文。
            string auditNote = Gate.LastAuditRoundNote ?? "";
            if (Gate.LastAuditRoundCompleted)
                notice = UiF("RimLean.UI.Dialog.ReauditDone", "重新校验完成。已禁用模块：{0} -> {1}。", before, after);
            else if (auditNote.StartsWith("skipped"))
                notice = UiF("RimLean.UI.Dialog.ReauditIncomplete", "重新校验已跳过（急停生效或诊断禁周期审计），本次未执行校验：{0}", auditNote);
            else
                notice = UiF("RimLean.UI.Dialog.ReauditIncomplete", "重新校验未完整完成：{0}", auditNote);
        }

        private static void ConfirmEnableDebugForce()
        {
            if (Config == null || Config.DebugForce) return;
            string msg = Ui("RimLean.UI.Dialog.DebugForceConfirm", "警告：是否仅在本次游戏进程开启「开发者强制模式」？\n\n• 跳过保护：已勾选模块的「软冲突」与「锚点/版本校验失败」降级保护，**完全无回退防线**，不具备长期游玩稳定性。\n• 绝不绕过：宿主代际、Harmony 主版本与急停开关。\n• 仅内存有效：绝不写入存档或配置，重启游戏自动恢复关闭。");
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(msg, delegate
            {
                if (Config == null) return;
                Config.DebugForce = true;
                Gate.ApplyPending = true;
                notice = Ui("RimLean.UI.Notice.DebugForceEnabled", "已开启开发者强制模式（仅本次进程有效，重启自动关闭）。");
            }, delegate
            {
                if (Config != null) Config.DebugForce = false;
                notice = Ui("RimLean.UI.Notice.DebugForceCancelled", "已取消，未进入强制模式。");
            }, true, Ui("RimLean.UI.Dialog.DebugForceConfirmTitle", "边缘性能：原序 - 开发者强制模式确认")));
        }
        private static void ExitDebugForce()
        {
            if (Config == null) return;
            Config.DebugForce = false;
            Gate.ApplyPending = true;
            notice = Ui("RimLean.UI.Notice.DebugForceExited", "已退出 Debug 强制模式；软冲突/锚点模块将在本帧恢复降级并卸载。");
        }
        private static string Canonical(HashSet<string> ids)
        { return string.Join(",", Gate.Modules.Where(m => ids.Contains(m.Id)).Select(m => m.Id).OrderBy(x => x).ToArray()); }
        private static void Preset(string ids)
        { if (Config.Wants("G1")) ids += ",G1"; Commit(ids, Config.Hud); }
        // T19 R1 B1：写失败明细（Kill 拒写优先，其次双失败错误态，再次为补偿已回写旧快照口径）。
        private static string ConsentWriteFailureDetail()
        {
            if (Config != null && Config.KillActive) return "KillActive";
            string es = Gate.ConsentWriteErrorState;
            return string.IsNullOrEmpty(es) ? "回读校验不一致，补偿已回写旧快照" : es;
        }
        private static bool Commit(string ids, bool hud)
        {
            // T19 R1 B1：Commit 本体并入同一单次写事务（批准集不变、整串置入新启用表+Hud、回读校验三字段、失败补偿旧快照）。
            // KillActive 由事务入口同口径拒写；成功才置 ApplyPending 并提示已保存，失败提示含明确明细且不置位。
            int txRemoved;
            if (!Gate.TryConsentWriteTransaction(null, ids, hud, out txRemoved))
            {
                notice = UiF("RimLean.UI.Notice.SettingsSaveFailed", "保存设置失败，盘面状态可能未更新（内存已恢复原值）：{0}", ConsentWriteFailureDetail());
                return false;
            }
            Gate.ApplyPending = true; notice = Ui("RimLean.UI.Notice.SettingsSaved", "设置已保存；模块状态在本帧Update更新。");
            return true;
        }
        // 采集开关独立于模块启用表，单独提交（失败回滚，绝不半写）
        private static void CommitProbe(bool on)
        {
            // 探针是全局必采项，⛔ 不受模块启用表管辖（Probe.cs:555 直接读本字段）。
            // 不改动 Probe.cs，改为拦住"急停期间把采集打开"这条唯一的写入路径：
            // 急停期间关闭采集不写盘（保留用户原值），解除急停后原样恢复。
            if (on && Config.KillActive)
            {
                notice = Ui("RimLean.UI.Notice.ProbeBlockedByKill", "急停生效期间不允许开启特敏探针采集：请先「解除急停」。");
                desiredProbeCollect = Config.ProbeCollect; probeChanged = false;
                return;
            }
            // T19 R1 M8：改走 Core 单字段事务（回读校验+失败补偿旧快照+双失败错误态），不再裸写后仅内存回滚。
            if (!Gate.TryProbeCollectWriteTransaction(on))
            {
                notice = UiF("RimLean.UI.Notice.ProbeSaveFailed", "保存采集开关失败，盘面状态可能未更新（内存已恢复原值）：{0}", ConsentWriteFailureDetail());
                return;
            }
            notice = on ? Ui("RimLean.UI.Notice.ProbeOn", "采集已开启：全局必采项开始写 JSONL，路径见诊断输出的 jsonl=。")
                        : Ui("RimLean.UI.Notice.ProbeOff", "采集已关闭：逐帧只剩一次静态 bool 分支，无文件写入。");
        }

        // 智能共存判定开关：独立于模块启用表；写盘后置 ApplyPending，让本帧 Update 重走共存裁决（W7 落盘该配置项）。
        private static void CommitCoexist(bool on)
        {
            // T19 R1 M8：改走 Core 单字段事务（回读校验+失败补偿旧快照+双失败错误态），不再裸写后仅内存回滚。
            if (!Gate.TryCoexistWriteTransaction(on))
            {
                notice = UiF("RimLean.UI.Notice.CoexistSaveFailed", "共存开关保存失败，盘面状态可能未更新（内存已恢复原值）：{0}", ConsentWriteFailureDetail());
                return;
            }
            Gate.ApplyPending = true;
            notice = on ? Ui("RimLean.UI.Notice.CoexistOn", "智能共存判定已开启。")
                        : Ui("RimLean.UI.Notice.CoexistOff", "智能共存判定已关闭：共存判定回退到既有行为。");
        }
        // ⛔ 不得复用 Preset("")：Preset 会把 ",G1" 重新拼回启用串，",G1" 经 Wants 判定仍为 true，
        // "全部关闭"就会漏掉 G1。这里直接提交空串，只动 EnabledIds，不碰急停 bit。
        private static void AllOff()
        {
            if (!Commit("", Config.Hud)) return;
            notice = Ui("RimLean.UI.Notice.AllOffDone", "已清空全部模块启用表：所有模块卸载、恢复原版计算（未动急停 bit，需要时可再开）。");
        }
        // 同意写入状态常显：错误态 > 退避态 > 上次实际剔除数（Gate 字段原值，Pump 事务路径置位）。
        private static string ConsentWriteStateText()
        {
            string errorState = Gate.ConsentWriteErrorState;
            if (!string.IsNullOrEmpty(errorState)) return UiF("RimLean.UI.Notice.ConsentWriteError", "同意写入未恢复：盘面可能未更新（{0}）。请勿反复确认，稍后重试或重启游戏。", errorState);
            if (Gate.ConsentWriteBackoffActive) return Ui("RimLean.UI.Notice.ConsentWriteBackoff", "上次保存未成功，退避期内暂不弹出确认窗，请稍后重试。");
            int removed = Gate.LastConsentRemovedCount;
            if (removed > 0) return UiF("RimLean.UI.Notice.ConsentLastRemoved", "上次批量确认实际剔除 {0} 项。", removed);
            return "";
        }

        // 急停状态常显：急停是"粘"的，不显形玩家会以为 mod 坏了。两条通道分别报出来。
        private static string KillStateText()
        {
            if (Config == null || !Config.KillActive) return Ui("RimLean.UI.Kill.NotTriggered", "急停：未触发");
            return Ui("RimLean.UI.Kill.Active", "急停：已生效（重启后才解除；运行期不热卸载）")
                + (Config.KillSwitch ? Ui("RimLean.UI.Kill.IncludesBit", " · 含 bit") : "")
                + (Config.SentinelPresent ? Ui("RimLean.UI.Kill.IncludesSentinel", " · 含哨兵文件") : "");
        }
        // 急停为启动级 debug 暗门（1.0.0 前内部排障）：放哨兵文件重启生效、删哨兵重启解除；运行期不热卸载已挂载模块。
        // 分流：哨兵在场时仅提示手动删除 <dll同目录>\RimLean.KILLSWITCH 后重启（本页不写盘、不自动删文件）；仅 KillSwitch 位在场且无哨兵时才清 bit 写盘并提示重启生效。
        private static void ReleaseKillSwitch()
        {
            if (Config == null || !Config.KillActive) { notice = Ui("RimLean.UI.Notice.KillNotActive", "急停未触发，无需解除。"); return; }
            string sentinelPath = null;
            try { string dir = LeanSettings.SentinelDirectory(); if (!string.IsNullOrEmpty(dir)) sentinelPath = Path.Combine(dir, LeanSettings.SentinelFileName); } catch { }
            if (Config.SentinelPresent)
            {
                notice = UiF("RimLean.UI.Notice.KillSentinelManualRemove", "急停哨兵仍在：请手动删除 {0} 后重启游戏；本页不会自动删除该文件，也不会在运行期热卸载已挂载模块。", sentinelPath ?? LeanSettings.SentinelFileName);
                return;
            }
            try
            {
                bool bitOld = Config.KillSwitch;
                try { Config.KillSwitch = false; Instance.WriteSettings(); }
                catch (Exception) { Config.KillSwitch = bitOld; throw; }
                notice = Ui("RimLean.UI.Notice.KillReleased", "急停标记已清除并写盘；请重启游戏后生效（运行期已挂载模块不会热卸载）。");
            }
            catch (Exception e)
            {
                notice = UiF("RimLean.UI.Notice.KillReleaseFailed", "解除急停失败：{0}", Gate.Desc(e))
                    + (sentinelPath != null ? UiF("RimLean.UI.Notice.KillReleaseFailedSentinel", "（若哨兵文件仍在，请手动删除 {0}）", sentinelPath) : "");
            }
        }
        private static void AtomicWrite(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak"); else File.Move(temp, path);
        }
        private static void Export()
        {
            var doc = new XmlDocument(); var root = doc.CreateElement("RimLeanConfig"); root.SetAttribute("version", "1"); doc.AppendChild(root);
            var ids = doc.CreateElement("Enabled"); ids.InnerText = Config.EnabledIds; root.AppendChild(ids);
            var hud = doc.CreateElement("Hud"); hud.InnerText = Config.Hud ? "true" : "false"; root.AppendChild(hud);
            AtomicWrite(ExportPath, doc.OuterXml); notice = UiF("RimLean.UI.Notice.ConfigExported", "配置已导出：{0}", ExportPath);
        }
        private static void Import()
        {
            if (Config != null && Config.KillActive)
            {
                notice = Ui("RimLean.UI.Notice.BatchKillBlocked", "急停生效中，未处理任何启用请求。");
                return;
            }
            if (!File.Exists(ExportPath) || new FileInfo(ExportPath).Length > 65536) throw new InvalidDataException(Ui("RimLean.UI.Error.ConfigMissingOrTooLarge", "配置缺失或超过64KiB"));
            var readerSettings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 };
            var doc = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(ExportPath, readerSettings)) doc.Load(reader);
            var root = doc.DocumentElement;
            if (root == null || root.Name != "RimLeanConfig" || root.GetAttribute("version") != "1" || root.ChildNodes.Count != 2 ||
                root.SelectNodes("Enabled").Count != 1 || root.SelectNodes("Hud").Count != 1) throw new InvalidDataException(Ui("RimLean.UI.Error.ConfigStructureMismatch", "配置结构或版本不符"));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            string enabled = root["Enabled"].InnerText;
            if (enabled.Length != 0) foreach (string id in enabled.Split(','))
                if (!Gate.Modules.Any(m => m.Id == id) || !ids.Add(id)) throw new InvalidDataException(Ui("RimLean.UI.Error.InvalidOrDuplicateModuleId", "非法或重复模块ID"));
            bool hud;
            if (!bool.TryParse(root["Hud"].InnerText, out hud)) throw new InvalidDataException(Ui("RimLean.UI.Error.InvalidHudBool", "HUD布尔值非法"));
            var pending = Gate.CollectPendingConsent(ids);
            if (pending.Count > 0)
            {
                if (Find.WindowStack == null)
                {
                    notice = Ui("RimLean.UI.Notice.BatchImportCancelled", "已取消导入，当前配置保持不变。");
                    return;
                }
                if (!string.IsNullOrEmpty(Gate.ConsentWriteErrorState))
                    notice = UiF("RimLean.UI.Notice.ConsentWriteError", "同意写入未恢复：盘面可能未更新（{0}）。请勿反复确认，稍后重试或重启游戏。", Gate.ConsentWriteErrorState);
                if (Gate.ConsentWriteBackoffActive)
                {
                    notice = Ui("RimLean.UI.Notice.ConsentWriteBackoff", "上次保存未成功，退避期内暂不弹出确认窗，请稍后重试。");
                    return;
                }
                Gate.BatchConsentDialogOpen = true;
                try
                {
                    Find.WindowStack.Add(new BatchConsentWindow(pending, CountAlreadyApproved(ids), delegate(BatchConsentDecision decision)
                    {
                        OnImportBatchDecision(ids, hud, pending, decision);
                    }));
                }
                catch (Exception e)
                {
                    Gate.BatchConsentDialogOpen = false;
                    try { Log.Error("[RimLean] import batch consent open failed: " + Gate.Desc(e)); } catch { }
                    notice = UiF("RimLean.UI.Notice.ConsentOpenFailed", "确认窗打开失败：{0}", Gate.Desc(e));
                }
                return;
            }
            Commit(Canonical(ids), hud);
        }

        private static void OnImportBatchDecision(HashSet<string> ids, bool hud, List<PendingConsentItem> pending, BatchConsentDecision decision)
        {
            if (Config == null) return;
            if (decision == BatchConsentDecision.Cancelled)
            {
                notice = Ui("RimLean.UI.Notice.BatchImportCancelled", "已取消导入，当前配置保持不变。");
                return;
            }
            var cids = new List<string>();
            var enabledIds = new HashSet<string>(ids, StringComparer.Ordinal);
            int removedActual = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                if (decision == BatchConsentDecision.ApproveAll || pending[i].Group == 0) cids.Add(pending[i].ContractId);
                if (decision == BatchConsentDecision.StrictOnly && pending[i].Group != 0 && enabledIds.Remove(pending[i].Id)) removedActual++;
            }
            // T19 R1 B1：导入改走 Core 单次写事务（批准集+新启用表+Hud 一次落盘、回读校验、失败补偿旧快照），不再两写。
            // 实际剔除以事务盘面增量为准（与 Pump 同口径）；KillActive 由事务入口同口径拒写。
            int txRemoved;
            if (!Gate.TryConsentWriteTransaction(cids, Canonical(enabledIds), hud, out txRemoved))
            {
                notice = UiF("RimLean.UI.Notice.SettingsSaveFailed", "保存设置失败，盘面状态可能未更新（内存已恢复原值）：{0}", ConsentWriteFailureDetail());
                return;
            }
            Gate.ApplyPending = true;
            removedActual = txRemoved;
            if (decision == BatchConsentDecision.StrictOnly)
                notice = UiF("RimLean.UI.Notice.ImportAppliedStrictRemoved", "导入已保存；实际剔除 {0} 项，启用 {1} 项。", removedActual, enabledIds.Count);
            else notice = Ui("RimLean.UI.Notice.SettingsSaved", "设置已保存；模块状态在本帧Update更新。");
        }

        private static void Diagnostic()
        {
            var text = new StringBuilder(16384);
            text.AppendLine("RimLean diagnostic v1 " + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            text.AppendLine("gameSha256=" + Gate.CachedGameSha256);
            text.AppendLine("harmonySha256=" + Gate.CachedHarmonySha256);
            text.AppendLine("[mods]");
            foreach (var mod in LoadedModManager.RunningModsListForReading) text.AppendLine(mod.PackageId + "\t" + mod.Name);
            text.AppendLine("[modules]"); foreach (var module in Gate.Modules) text.AppendLine(module.Label);
            text.AppendLine("[disabled-events-observed-utc]");
            for (int i = 0; i < eventCount; i++) text.AppendLine(Events[(eventCursor - eventCount + i + Events.Length) % Events.Length]);
            text.AppendLine("[metrics]"); text.AppendLine(Gate.Summary);
            text.AppendLine(Gate.CeYieldTableStats());   
            text.AppendLine(Gate.PerformanceNotice); text.AppendLine(Gate.DiagnosticHighPatchModsNote); text.AppendLine(Probe.Diagnostics()); text.AppendLine(R03.Diagnostics()); text.AppendLine(R09.Diagnostics()); text.AppendLine(R15.Diagnostics()); text.AppendLine(R12.Diagnostics()); text.AppendLine(R22.Diagnostics()); text.AppendLine(R06.Diagnostics()); text.AppendLine(N1.Diagnostics()); text.AppendLine(N10.Diagnostics()); text.AppendLine(N11.Diagnostics()); text.AppendLine(N12.Diagnostics()); text.AppendLine(N13.Diagnostics()); text.AppendLine(N14.Diagnostics()); text.AppendLine(N15.Diagnostics()); text.AppendLine(N16.Diagnostics()); text.AppendLine(N17.Diagnostics()); text.AppendLine(N2.Diagnostics()); text.AppendLine(N3.Diagnostics()); text.AppendLine(N4.Diagnostics()); text.AppendLine(N5.Diagnostics()); text.AppendLine(N6.Diagnostics()); text.AppendLine(N7.Diagnostics()); text.AppendLine(N8.Diagnostics()); text.AppendLine(N9.Diagnostics()); text.AppendLine(R01.Diagnostics()); text.AppendLine(R02.Diagnostics()); text.AppendLine(R04.Diagnostics()); text.AppendLine(R05.Diagnostics()); text.AppendLine(R08.Diagnostics()); text.AppendLine(R10.Diagnostics()); text.AppendLine(R13.Diagnostics()); text.AppendLine(R16.Diagnostics()); text.AppendLine(R17.Diagnostics()); text.AppendLine(R18.Diagnostics()); text.AppendLine(R19.Diagnostics()); text.AppendLine(R20.Diagnostics());
            text.AppendLine("[exception-report]"); text.AppendLine(Probe.ExceptionReportSummary());
            text.AppendLine("[log-dir]"); text.AppendLine(Probe.LogDirStatusLine());
            text.AppendLine("linkAccepted=" + System.Threading.Interlocked.Read(ref LinkEndpoint.Accepted));
            text.AppendLine("linkDropped=" + System.Threading.Interlocked.Read(ref LinkEndpoint.Dropped));
            text.AppendLine("[downgrade-digest-summary]");
            text.AppendLine("lettersSentTotal=" + DowngradeDigest.LettersSentTotal + " sessionLines=" + DowngradeDigest.SessionSummaryLines.Count);
            for (int i = 0; i < DowngradeDigest.SessionSummaryLines.Count; i++) text.AppendLine(DowngradeDigest.SessionSummaryLines[i]);
            text.AppendLine("[preset-last-result]");
            text.AppendLine(PresetEngine.LastOutcome == null ? "(none)" : PresetEngine.SummaryLine(PresetEngine.LastOutcome));
            text.AppendLine("[debug-force-bypass]");
            if (Config != null)
                text.AppendLine("debugForce=" + Config.DebugForce + " sessionId=" + Config.DebugForceSessionId + " bypassCount=" + Config.DebugBypassCount + " logFailed=" + Config.DebugBypassLogFailed);
            if (!string.IsNullOrEmpty(Gate.LastDebugRestoreNote)) text.AppendLine("lastRestore=" + Gate.LastDebugRestoreNote);
            for (int i = 0; i < Gate.DebugBypassRecords.Count; i++) text.AppendLine(Gate.DebugBypassRecords[i]);
            AppendUiSnapshot(text); // T21 2B 只读快照（整体/分节 try 隔离，失败不阻主导出）
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string diagDir = Path.Combine(GenFilePaths.ConfigFolderPath, "RimLeanDiagnostic");
            string path = Path.Combine(diagDir, "diagnostic_" + stamp + ".txt");
            int suffix = 1;
            while (File.Exists(path)) { path = Path.Combine(diagDir, "diagnostic_" + stamp + "_" + suffix.ToString(CultureInfo.InvariantCulture) + ".txt"); suffix++; }
            string content = text.ToString();
            AtomicWrite(path, content);
            AtomicWrite(Path.Combine(diagDir, "diagnostic_latest.txt"), content);
            notice = UiF("RimLean.UI.Notice.DiagnosticExported", "诊断已导出：{0}", Path.GetFileName(path));
        }

        // ===== T21 2B 只读快照（[ui-snapshot]）=====
        // 纪律：仅 Diagnostic() 手动导出时执行一次；纯读，不写宿主字段、不调 textGetter/FinalText、
        // 不增删窗口。整体与分节各自 try/catch，失败只写 snapshot-error[节]=异常类型名，绝不中断主导出。
        // 段头/键名全硬编码机读串（零新增 UI 键，与既有诊断段先例一致）。
        private static void AppendUiSnapshot(StringBuilder sb)
        {
            try
            {
                sb.AppendLine("[ui-snapshot]");
                sb.AppendLine("snapshot.utc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                AppendSnapshotWindows(sb);
                AppendSnapshotTips(sb);
                AppendSnapshotModules(sb);
                AppendSnapshotRefs(sb);
                sb.AppendLine("snapshot.done=1");
            }
            catch (Exception e)
            {
                try { sb.AppendLine("snapshot-error[ui-snapshot]=" + e.GetType().Name); } catch { }
            }
        }

        private static string SnapshotOneLine(string s)
        {
            if (s == null) return "";
            var c = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch < 0x20 || ch == 0x7F) ch = ' ';
                else if (ch == '"') ch = '\'';
                c.Append(ch);
            }
            return c.ToString().Replace('｜', '/');
        }

        private static string SnapshotTextHead40(string s)
        {
            if (s == null) return "";
            int n = s.Length < 40 ? s.Length : 40; // 只读 signal.text 原文前 40 字符，控制字符清洗（绝不触发 FinalText/textGetter）
            return SnapshotOneLine(s.Substring(0, n));
        }

        private static void AppendSnapshotWindows(StringBuilder sb)
        {
            try
            {
                Verse.WindowStack ws = null;
                try { ws = Find.WindowStack; } catch { ws = null; }
                int count = ws == null ? 0 : ws.Count;
                sb.AppendLine("windowStack.count=" + count + " windowStack.truncated=" + (count > 50 ? 1 : 0));
                int take = count < 50 ? count : 50;
                for (int i = 0; i < take; i++)
                {
                    object wObj = null;
                    try { wObj = ws.Windows[i]; } catch { wObj = null; }
                    Verse.Window w = wObj as Verse.Window;
                    if (w == null)
                        sb.AppendLine("window[" + i + "].type=(null) window[" + i + "].layer=? window[" + i + "].ID=-1");
                    else
                        sb.AppendLine("window[" + i + "].type=" + (w.GetType().FullName ?? "(null)") + " window[" + i + "].layer=" + w.layer + " window[" + i + "].ID=" + w.ID);
                }
            }
            catch (Exception e) { sb.AppendLine("snapshot-error[window]=" + e.GetType().Name); }
        }

        private static void AppendSnapshotTips(StringBuilder sb)
        {
            try
            {
                var activeTipsField = HarmonyLib.AccessTools.Field(typeof(TooltipHandler), "activeTips");
                var frameField = HarmonyLib.AccessTools.Field(typeof(TooltipHandler), "frame");
                var drawingField = HarmonyLib.AccessTools.Field(typeof(TooltipHandler), "drawingTips");
                int frame = -1;
                if (frameField != null) { object fv = frameField.GetValue(null); if (fv is int) frame = (int)fv; }
                int drawingCount = -1;
                if (drawingField != null) { object dv = drawingField.GetValue(null); var dl = dv as System.Collections.IList; if (dl != null) drawingCount = dl.Count; }
                Dictionary<int, ActiveTip> dict = null;
                if (activeTipsField != null) dict = activeTipsField.GetValue(null) as Dictionary<int, ActiveTip>;
                if (dict == null)
                {
                    sb.AppendLine("tooltip.frame=" + frame + " drawTooltipEdges=" + DebugViewSettings.drawTooltipEdges + " activeTips.count=-1 drawingTips.count=" + drawingCount + " drawingTipsNote=instantaneous-only tips.truncated=0");
                    sb.AppendLine("snapshot-error[tips]=FieldMissing");
                    return;
                }
                var keys = new List<int>(dict.Keys); // 先拷贝再排序（禁迭代中改字典，与 G2308 纪律同向）
                keys.Sort();
                sb.AppendLine("tooltip.frame=" + frame + " drawTooltipEdges=" + DebugViewSettings.drawTooltipEdges + " activeTips.count=" + dict.Count + " drawingTips.count=" + drawingCount + " drawingTipsNote=instantaneous-only tips.truncated=" + (dict.Count > 200 ? 1 : 0));
                int take = keys.Count < 200 ? keys.Count : 200;
                for (int i = 0; i < take; i++)
                {
                    int key = keys[i];
                    ActiveTip tip;
                    if (!dict.TryGetValue(key, out tip) || tip == null) continue;
                    TipSignal sig = tip.signal;
                    string text = sig.text;
                    int textLen = text == null ? 0 : text.Length;
                    sb.AppendLine("tip[key=" + key + "].uniqueId=" + sig.uniqueId
                        + " lastTriggerFrame=" + tip.lastTriggerFrame
                        + " tipAgeFrames=" + (frame - tip.lastTriggerFrame)
                        + " textLen=" + textLen
                        + " textNonEmpty=" + (textLen > 0 ? 1 : 0)
                        + " hasGetter=" + (sig.textGetter != null ? 1 : 0)
                        + " textHead40=" + '"' + SnapshotTextHead40(text) + '"');
                }
            }
            catch (Exception e) { sb.AppendLine("snapshot-error[tips]=" + e.GetType().Name); }
        }

        private static void AppendSnapshotModules(StringBuilder sb)
        {
            string[] ids = new string[] { "G2308", "G2309", "G2310", "G8020", "G1894" };
            for (int k = 0; k < ids.Length; k++)
            {
                string id = ids[k];
                try
                {
                    ModuleState st = null;
                    for (int i = 0; i < Gate.Modules.Count; i++)
                        if (Gate.Modules[i].Id == id) { st = Gate.Modules[i]; break; }
                    if (st == null)
                        sb.AppendLine("module." + id + ".state=NotFound module." + id + ".label=-");
                    else
                        sb.AppendLine("module." + id + ".state=" + (st.Active ? "Active" : (st.Blocked ? "Blocked" : "Inactive")) + " module." + id + ".label=" + SnapshotOneLine(st.Label));
                }
                catch (Exception e) { sb.AppendLine("snapshot-error[module-" + id + "]=" + e.GetType().Name); }
                try
                {
                    string rep = null;
                    if (id == "G2308") rep = G2308.Report();
                    else if (id == "G2309") rep = G2309.Report();
                    else if (id == "G2310") rep = G2310.Report();
                    else if (id == "G8020") rep = G8020.Report();
                    else if (id == "G1894") rep = G1894.Report();
                    sb.AppendLine("module." + id + ".report=" + '"' + SnapshotOneLine(rep) + '"' + (id == "G8020" ? " targetsNote=Resolve-at-export" : ""));
                }
                catch (Exception e) { sb.AppendLine("snapshot-error[report-" + id + "]=" + e.GetType().Name); }
            }
        }

        private static void AppendSnapshotRefs(StringBuilder sb)
        {
            try
            {
                var missing = new List<string>();
                int ok = 0; // 与 G2308.ResolveRefs() 同口径逐项重解析（11 项存在性，非模块私有缓存值）
                if (HarmonyLib.AccessTools.Field(typeof(TooltipHandler), "activeTips") != null) ok++; else missing.Add("TooltipHandler.activeTips");
                if (HarmonyLib.AccessTools.Field(typeof(TooltipHandler), "frame") != null) ok++; else missing.Add("TooltipHandler.frame");
                if (HarmonyLib.AccessTools.Field(typeof(DebugViewSettings), "drawTooltipEdges") != null) ok++; else missing.Add("DebugViewSettings.drawTooltipEdges");
                if (HarmonyLib.AccessTools.Method(typeof(Mouse), "IsOver", new Type[] { typeof(Rect) }) != null) ok++; else missing.Add("Mouse.IsOver(Rect)");
                if (HarmonyLib.AccessTools.Method(typeof(Widgets), "DrawBox", new Type[] { typeof(Rect), typeof(Texture2D) }) != null) ok++; else missing.Add("Widgets.DrawBox(Rect,Texture2D)");
                if (HarmonyLib.AccessTools.Field(typeof(TipSignal), "uniqueId") != null) ok++; else missing.Add("TipSignal.uniqueId");
                if (HarmonyLib.AccessTools.Field(typeof(TipSignal), "text") != null) ok++; else missing.Add("TipSignal.text");
                if (HarmonyLib.AccessTools.Field(typeof(TipSignal), "textGetter") != null) ok++; else missing.Add("TipSignal.textGetter");
                if (HarmonyLib.AccessTools.Field(typeof(ActiveTip), "lastTriggerFrame") != null) ok++; else missing.Add("ActiveTip.lastTriggerFrame");
                if (HarmonyLib.AccessTools.Field(typeof(ActiveTip), "signal") != null) ok++; else missing.Add("ActiveTip.signal");
                Type deck = Type.GetType("Verse.Steam.SteamDeck, Assembly-CSharp");
                if (deck == null)
                {
                    try { foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { if (deck != null) break; Type t = a.GetType("Verse.Steam.SteamDeck", false); if (t != null) deck = t; } } catch { }
                }
                if (deck != null && HarmonyLib.AccessTools.Field(deck, "keyboardShowing") != null) ok++; else missing.Add("SteamDeck.keyboardShowing");
                sb.AppendLine("g2308.refs ok=" + ok + "/11 missing=" + (missing.Count == 0 ? "(none)" : string.Join(",", missing.ToArray())) + " refsNote=re-resolved-at-export-not-cached");
            }
            catch (Exception e) { sb.AppendLine("snapshot-error[refs]=" + e.GetType().Name); }
        }
        // ===== T21 2B 只读快照结束 =====
    }
}
