using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Verse;

namespace RimLean
{
    public enum PresetProfile
    {
        Conservative,
        Balanced,
        Aggressive,
        AllRequest
    }

    public sealed class PresetEntry
    {
        public string ModuleId;
        public bool Requested;
        public bool Applied;
        public string BlockedCode;
        public string Reason;
    }

    public sealed class PresetOutcome
    {
        public PresetProfile Profile;
        public string TimestampUtc = "";
        public readonly HashSet<string> RequestedIds = new HashSet<string>(StringComparer.Ordinal);
        public int RequestedCount;
        public int PredictedActiveCount;
        public int ActualAppliedCount;
        public int BlockedCount;
        public bool ConservationOk;
        public string MismatchNote = "";
        public string XmlPath = "";
        public string CsvPath = "";
        public readonly Dictionary<string, int> BucketCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> BucketSamples = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> PredictedBlocks = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> PredictedReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<PresetEntry> Entries = new List<PresetEntry>();
    }

    public static class PresetEngine
    {
        public const string CodeKillSwitch = "KILL_SWITCH";
        public const string CodeHostGen = "HOST_GEN";
        public const string CodeValidateBlock = "VALIDATE_BLOCK";
        public const string CodeNoTarget = "NO_TARGET";
        public const string CodeDepBlocked = "DEP_BLOCKED";
        public const string CodeYield = "YIELD";
        public const string CodeRuntimeOther = "RUNTIME_OTHER";
        // T12-A §8.1：等待启用确认 / 共存拦截 / 共存让渡 三码（既有 7 码保留不变）
        public const string CodeWaitingConsent = "WAITING_CONSENT";
        public const string CodeCoexistBlock = "COEXIST_BLOCK";
        public const string CodeCoexistYield = "COEXIST_YIELD";

        private static readonly string[] AllCodes =
        {
            CodeKillSwitch, CodeHostGen, CodeValidateBlock, CodeNoTarget,
            CodeDepBlocked, CodeYield, CodeRuntimeOther,
            CodeWaitingConsent, CodeCoexistBlock, CodeCoexistYield
        };

        public static PresetOutcome LastOutcome;

        // 模块级依赖图（如 G6994 -> G344 等跨模块失效联动依赖），支持运行时探测扩展
        public static readonly Dictionary<string, string[]> ExtraModuleDeps =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "G6994", new[] { "G344" } }
            };

        // 预设结果文案统一走 Keyed 翻译；语言未激活时回退中文默认串（不抛）。
        private static string Ui(string key, string zhFallback)
        {
            try { string s = key.Translate(); return string.IsNullOrEmpty(s) || string.Equals(s, key, StringComparison.Ordinal) ? zhFallback : s; }
            catch { return zhFallback; }
        }

        private static string UiF(string key, string zhFallbackFormat, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, Ui(key, zhFallbackFormat), args);
        }

        public static PresetOutcome ComputePlan(PresetProfile profile, LeanSettings config, List<ModuleState> modules)
        {
            var outcome = new PresetOutcome
            {
                Profile = profile,
                TimestampUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)
            };
            if (modules == null) return outcome;

            bool killActive = LeanSettings.BuildForcedKillSwitch || (config != null && config.KillActive);
            // Preserve Gate.Modules initialization index so conflict winner order matches Gate.Initialize() identically (T0 == T1)
            var initRank = new Dictionary<string, int>(modules.Count, StringComparer.Ordinal);
            var candidates = new List<ModuleState>();
            var byId = new Dictionary<string, ModuleState>(modules.Count, StringComparer.Ordinal);
            var hardBlockedCode = new Dictionary<string, string>(StringComparer.Ordinal);
            var hardBlockedReason = new Dictionary<string, string>(StringComparer.Ordinal);
            var preYieldSet = new HashSet<string>(StringComparer.Ordinal);
            var preYieldReason = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int i = 0; i < modules.Count; i++)
            {
                ModuleState s = modules[i];
                if (s == null) continue;
                initRank[s.Id] = i;
                byId[s.Id] = s;
                ModuleMeta meta = ModuleCatalog.Get(s);
                string hcode = DetectHardGateCode(s, meta, killActive);
                if (hcode != null)
                {
                    hardBlockedCode[s.Id] = hcode;
                    hardBlockedReason[s.Id] = string.IsNullOrEmpty(s.Reason) ? hcode : s.Reason;
                }
                else if (s.Blocked && s.BlockSeverity == BlockKind.Soft &&
                         s.Reason != null && s.Reason.IndexOf("跨模块", StringComparison.Ordinal) >= 0)
                {
                    preYieldSet.Add(s.Id);
                    preYieldReason[s.Id] = s.Reason;
                }
                else
                {
                    candidates.Add(s);
                }
            }

            candidates.Sort((a, b) => CompareWinnerOrder(a, b, initRank));

            var selected = new HashSet<string>(StringComparer.Ordinal);
            var allRequestSet = new HashSet<string>(StringComparer.Ordinal);
            if (profile == PresetProfile.AllRequest)
            {
                for (int i = 0; i < modules.Count; i++)
                {
                    if (modules[i] != null) allRequestSet.Add(modules[i].Id);
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                ModuleState s = candidates[i];
                ModuleMeta meta = ModuleCatalog.Get(s);
                if (profile == PresetProfile.AllRequest)
                {
                    selected.Add(s.Id);
                    continue;
                }
                if (meta != null && (meta.IsRetired || meta.NotEffective || meta.IsOwnerSemantic))
                    continue;
                // T23 三分法硬闸：纯计量观察器 / 可选原版修复 / Beta 候选一律不进智能预设（AllRequest 已在上分支处理，不受影响；手动勾选不经本路径）。
                if (ModuleCatalog.PureMeterObserverIds.Contains(s.Id)
                    || ModuleCatalog.OriginalBugfixIds.Contains(s.Id)
                    || ModuleCatalog.BetaCandidateIds.Contains(s.Id))
                    continue;

                bool isWeak = meta != null && meta.IsWeakEquiv;
                bool isLowRisk = meta == null || meta.RiskTag == null || meta.RiskTag.StartsWith("低", StringComparison.Ordinal);
                bool hasFb = meta != null && meta.HasFallback;
                bool isCon = !isWeak && isLowRisk && (s.Tier <= 1 || hasFb);
                bool isBal = isCon || (!isWeak && isLowRisk);
                bool isAgg = isBal || !isWeak || hasFb;

                if (profile == PresetProfile.Conservative && isCon) selected.Add(s.Id);
                else if (profile == PresetProfile.Balanced && isBal) selected.Add(s.Id);
                else if (profile == PresetProfile.Aggressive && isAgg) selected.Add(s.Id);
            }

            // Dependency & Conflict closure to fixed point
            var yieldSet = new HashSet<string>(preYieldSet, StringComparer.Ordinal);
            var depBlockedSet = new HashSet<string>(StringComparer.Ordinal);
            var yieldReason = new Dictionary<string, string>(preYieldReason, StringComparer.Ordinal);

            bool changed = true;
            int guard = 0;
            while (changed && guard++ < 8)
            {
                changed = false;
                var currentList = new List<ModuleState>();
                foreach (string id in selected)
                {
                    ModuleState ms;
                    if (byId.TryGetValue(id, out ms)) currentList.Add(ms);
                }
                currentList.Sort((a, b) => CompareWinnerOrder(a, b, initRank));

                // 0) Dependency closure: if m depends on d and d is hard-blocked or yielded, m -> DEP_BLOCKED; else pull d into selected
                for (int i = 0; i < currentList.Count; i++)
                {
                    ModuleState m = currentList[i];
                    if (!selected.Contains(m.Id)) continue;
                    string[] deps;
                    if (!ExtraModuleDeps.TryGetValue(m.Id, out deps) || deps == null) continue;
                    for (int k = 0; k < deps.Length; k++)
                    {
                        string depId = deps[k];
                        if (string.IsNullOrEmpty(depId) || depId == m.Id) continue;
                        // T24 三集合硬守卫：非 AllRequest 预设严禁经依赖闭包把纯计量/原版修复/Beta 候选拉回 selected。
                        if (profile != PresetProfile.AllRequest
                            && (ModuleCatalog.PureMeterObserverIds.Contains(depId)
                                || ModuleCatalog.OriginalBugfixIds.Contains(depId)
                                || ModuleCatalog.BetaCandidateIds.Contains(depId)))
                        {
                            selected.Remove(m.Id);
                            depBlockedSet.Add(m.Id);
                            changed = true;
                            break;
                        }
                        if (hardBlockedCode.ContainsKey(depId) || yieldSet.Contains(depId) || depBlockedSet.Contains(depId) || !byId.ContainsKey(depId))
                        {
                            selected.Remove(m.Id);
                            depBlockedSet.Add(m.Id);
                            changed = true;
                            break;
                        }
                        if (!selected.Contains(depId))
                        {
                            selected.Add(depId);
                            changed = true;
                        }
                    }
                }

                // 1) Resolve pairwise non-coexistable conflicts among active candidates
                currentList.Clear();
                foreach (string id in selected)
                {
                    ModuleState ms;
                    if (byId.TryGetValue(id, out ms)) currentList.Add(ms);
                }
                currentList.Sort((a, b) => CompareWinnerOrder(a, b, initRank));

                for (int i = 0; i < currentList.Count; i++)
                {
                    ModuleState a = currentList[i];
                    if (!selected.Contains(a.Id)) continue;
                    for (int j = i + 1; j < currentList.Count; j++)
                    {
                        ModuleState b = currentList[j];
                        if (!selected.Contains(b.Id)) continue;
                        string c = Gate.CheckPresetConflict(a, b);
                        if (c != null)
                        {
                            selected.Remove(b.Id);
                            yieldSet.Add(b.Id);
                            yieldReason[b.Id] = UiF("RimLean.UI.Preset.ReasonYieldTarget", "同靶让渡给 {0}（{1}）", a.Id, c);
                            changed = true;
                        }
                    }
                }
            }
            if (changed)
            {
                // 兜底迭代上限耗尽仍未收敛：如实标注，避免把未定点的闭包结果当作已闭合结论。
                outcome.MismatchNote = string.IsNullOrEmpty(outcome.MismatchNote)
                    ? Ui("RimLean.UI.Preset.ReasonClosureUnconverged", "依赖/冲突闭包在迭代上限内未收敛")
                    : outcome.MismatchNote + "；" + Ui("RimLean.UI.Preset.ReasonClosureUnconverged", "依赖/冲突闭包在迭代上限内未收敛");
            }

            // Build RequestedIds:
            // - AllRequest requests |U| (including blocked/yielded items so players inspect full matrix).
            // - Conservative/Balanced/Aggressive request only surviving winners (+ depBlocked for honest accounting) so UI checkboxes don't select pre-yielded losers.
            if (profile == PresetProfile.AllRequest)
            {
                foreach (string id in allRequestSet) outcome.RequestedIds.Add(id);
            }
            else
            {
                foreach (string id in selected) outcome.RequestedIds.Add(id);
                foreach (string id in depBlockedSet) outcome.RequestedIds.Add(id);
            }

            outcome.RequestedCount = outcome.RequestedIds.Count;
            int predActive = 0;
            foreach (string id in outcome.RequestedIds)
            {
                string hc;
                if (hardBlockedCode.TryGetValue(id, out hc))
                {
                    outcome.PredictedBlocks[id] = hc;
                    outcome.PredictedReasons[id] = hardBlockedReason[id];
                }
                else if (depBlockedSet.Contains(id))
                {
                    outcome.PredictedBlocks[id] = CodeDepBlocked;
                    outcome.PredictedReasons[id] = Ui("RimLean.UI.Preset.ReasonDepBlocked", "依赖模块被硬门剔除");
                }
                else if (yieldSet.Contains(id))
                {
                    outcome.PredictedBlocks[id] = CodeYield;
                    string yr;
                    yieldReason.TryGetValue(id, out yr);
                    outcome.PredictedReasons[id] = yr ?? Ui("RimLean.UI.Preset.ReasonYield", "同靶让渡");
                }
                else if (selected.Contains(id))
                {
                    predActive++;
                }
                else
                {
                    outcome.PredictedBlocks[id] = CodeRuntimeOther;
                    outcome.PredictedReasons[id] = Ui("RimLean.UI.Preset.ReasonNotSelected", "未入选");
                }
            }
            outcome.PredictedActiveCount = predActive;
            return outcome;
        }

        public static void ReadbackAndExport(PresetOutcome outcome, LeanSettings config, List<ModuleState> modules, string configDir)
        {
            if (outcome == null || modules == null) return;
            outcome.BucketCounts.Clear();
            outcome.BucketSamples.Clear();
            outcome.Entries.Clear();
            foreach (string code in AllCodes)
            {
                outcome.BucketCounts[code] = 0;
                outcome.BucketSamples[code] = new List<string>();
            }

            bool killActive = LeanSettings.BuildForcedKillSwitch || (config != null && config.KillActive);
            var byId = new Dictionary<string, ModuleState>(modules.Count, StringComparer.Ordinal);
            for (int i = 0; i < modules.Count; i++)
                if (modules[i] != null) byId[modules[i].Id] = modules[i];

            int applied = 0, blocked = 0;
            var sortedReq = new List<string>(outcome.RequestedIds);
            sortedReq.Sort(StringComparer.Ordinal);

            for (int i = 0; i < sortedReq.Count; i++)
            {
                string id = sortedReq[i];
                ModuleState s;
                byId.TryGetValue(id, out s);
                bool ok = s != null && s.Active && s.Patched && !s.Blocked;
                if (ok)
                {
                    applied++;
                    outcome.Entries.Add(new PresetEntry
                    {
                        ModuleId = id, Requested = true, Applied = true, BlockedCode = "", Reason = ""
                    });
                }
                else
                {
                    blocked++;
                    string code = ClassifyActualBlockCode(s, id, killActive, outcome);
                    string reason;
                    if (code == CodeWaitingConsent && s != null)
                    {
                        // §8.1：等待启用确认（合同 xxx）；保留原 reason 尾注，不掩盖 R01/R02/R08 的 DEP 原因。
                        string contract = string.IsNullOrEmpty(s.ContractId) ? "-" : s.ContractId;
                        string tail = string.IsNullOrEmpty(s.Reason) ? "" : "；" + s.Reason;
                        reason = UiF("RimLean.UI.Preset.ReasonWaitingConsent", "等待启用确认（合同 {0}）", contract) + tail;
                    }
                    else
                    {
                        reason = s != null && !string.IsNullOrEmpty(s.Reason) ? s.Reason
                            : (outcome.PredictedReasons.ContainsKey(id) ? outcome.PredictedReasons[id] : code);
                    }
                    outcome.BucketCounts[code] = outcome.BucketCounts[code] + 1;
                    if (outcome.BucketSamples[code].Count < 5) outcome.BucketSamples[code].Add(id);
                    outcome.Entries.Add(new PresetEntry
                    {
                        ModuleId = id, Requested = true, Applied = false, BlockedCode = code, Reason = reason
                    });
                }
            }

            outcome.ActualAppliedCount = applied;
            outcome.BlockedCount = blocked;
            int sumB = 0;
            foreach (string code in AllCodes) sumB += outcome.BucketCounts[code];
            outcome.ConservationOk = (outcome.RequestedCount == applied + blocked) && (sumB == blocked);
            if (applied != outcome.PredictedActiveCount)
                outcome.MismatchNote = UiF("RimLean.UI.Preset.MismatchCounts", "T0预计={0} T1实测={1}", outcome.PredictedActiveCount, applied);

            if (!string.IsNullOrEmpty(configDir))
            {
                try
                {
                    WriteResultFiles(outcome, configDir);
                }
                catch (Exception e)
                {
                    outcome.MismatchNote = (string.IsNullOrEmpty(outcome.MismatchNote) ? "" : outcome.MismatchNote + "；")
                        + UiF("RimLean.UI.Preset.ExportFailed", "结果文件导出失败：{0}", Gate.Desc(e));
                }
            }
            LastOutcome = outcome;
        }

        private static string DetectHardGateCode(ModuleState s, ModuleMeta meta, bool killActive)
        {
            if (killActive) return CodeKillSwitch;
            object[] attrs = s.PatchClass != null ? s.PatchClass.GetCustomAttributes(typeof(LeanModuleAttribute), false) : null;
            if (attrs != null && attrs.Length > 0)
            {
                var pm = attrs[0] as LeanModuleAttribute;
                if (pm != null && (pm.Hosts & Gate.HostGeneration) == 0) return CodeHostGen;
            }
            // §8.1 优先级 3–5：等待启用确认 → 共存拦截 → 共存让渡；其后才走既有子串逻辑（与 ClassifyActualBlockCode 口径一致）。
            if (s.WaitingConsent) return CodeWaitingConsent;
            // T12-A：ComputePlan 读取新写入的共存码（BlockCode 由 Gate.BlockWithCode 落盘），
            // 口径与 ClassifyActualBlockCode 一致（HostGen 之后、既有子串判定之前）；既有路径不受影响。
            if (!string.IsNullOrEmpty(s.BlockCode))
            {
                if (s.BlockCode == CodeCoexistBlock) return CodeCoexistBlock;
                if (s.BlockCode == CodeCoexistYield) return CodeCoexistYield;
            }
            if (Gate.HostGeneration == HostGen.None) return CodeHostGen;
            if (s.Targets == null || s.Targets.Length == 0 || (meta != null && meta.IsRetired)) return CodeNoTarget;
            if (s.Blocked && s.BlockSeverity == BlockKind.Soft)
            {
                string r = s.Reason ?? "";
                if (r.IndexOf("跨模块", StringComparison.Ordinal) >= 0) return null; // handled as YIELD in soft closure
                return CodeValidateBlock;
            }
            if (s.Blocked)
            {
                string r = s.Reason ?? "";
                if (r.IndexOf("仅适配", StringComparison.Ordinal) >= 0 || r.IndexOf("未认证", StringComparison.Ordinal) >= 0)
                    return CodeHostGen;
                if (r.IndexOf("Targets()=0", StringComparison.Ordinal) >= 0 || r.IndexOf("退役", StringComparison.Ordinal) >= 0)
                    return CodeNoTarget;
                return CodeValidateBlock;
            }
            return null;
        }

        private static string ClassifyActualBlockCode(ModuleState s, string id, bool killActive, PresetOutcome outcome)
        {
            if (killActive) return CodeKillSwitch;
            if (s == null) return CodeNoTarget;
            ModuleMeta meta = ModuleCatalog.Get(s);
            object[] attrs = s.PatchClass != null ? s.PatchClass.GetCustomAttributes(typeof(LeanModuleAttribute), false) : null;
            if (attrs != null && attrs.Length > 0)
            {
                var pm = attrs[0] as LeanModuleAttribute;
                if (pm != null && (pm.Hosts & Gate.HostGeneration) == 0) return CodeHostGen;
            }
            // §8.1 优先级 3–5：等待启用确认 → 共存拦截 → 共存让渡；其后才走既有子串逻辑。
            if (s.WaitingConsent) return CodeWaitingConsent;
            if (!string.IsNullOrEmpty(s.BlockCode) && s.BlockCode == CodeCoexistBlock) return CodeCoexistBlock;
            if (!string.IsNullOrEmpty(s.BlockCode) && s.BlockCode == CodeCoexistYield) return CodeCoexistYield;
            string r = s.Reason ?? "";
            if (r.IndexOf("仅适配", StringComparison.Ordinal) >= 0 || r.IndexOf("游戏二进制", StringComparison.Ordinal) >= 0)
                return CodeHostGen;
            if (s.Targets == null || s.Targets.Length == 0 || (meta != null && meta.IsRetired) || r.IndexOf("Targets()=0", StringComparison.Ordinal) >= 0)
                return CodeNoTarget;
            string pcode;
            if (outcome.PredictedBlocks.TryGetValue(id, out pcode))
            {
                if (pcode == CodeDepBlocked || pcode == CodeYield || pcode == CodeValidateBlock) return pcode;
            }
            if (r.IndexOf("跨模块", StringComparison.Ordinal) >= 0 || r.IndexOf("让渡", StringComparison.Ordinal) >= 0)
                return CodeYield;
            if (r.IndexOf("锚点", StringComparison.Ordinal) >= 0 || r.IndexOf("Validate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                r.IndexOf("IL匹配数=", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("签名", StringComparison.Ordinal) >= 0 || r.IndexOf("对照", StringComparison.Ordinal) >= 0)
                return CodeValidateBlock;
            return CodeRuntimeOther;
        }

        private static int CompareWinnerOrder(ModuleState a, ModuleState b, Dictionary<string, int> initRank)
        {
            if (a == b) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            int ia = 0, ib = 0;
            bool ha = initRank != null && initRank.TryGetValue(a.Id, out ia);
            bool hb = initRank != null && initRank.TryGetValue(b.Id, out ib);
            if (ha && hb && ia != ib) return ia.CompareTo(ib);
            return string.CompareOrdinal(a.Id, b.Id);
        }

        public static string SummaryLine(PresetOutcome o)
        {
            if (o == null) return "";
            var parts = new List<string>();
            foreach (string c in AllCodes)
            {
                int n;
                if (o.BucketCounts.TryGetValue(c, out n) && n > 0) parts.Add(c + "=" + n);
            }
            string tail = parts.Count == 0 ? "" : "（" + string.Join(", ", parts.ToArray()) + "）";
            return UiF("RimLean.UI.Preset.SummaryLine", "{0}：请求 {1}｜实生效 {2}｜拦截 {3}{4}", o.Profile, o.RequestedCount, o.ActualAppliedCount, o.BlockedCount, tail);
        }

        private static void WriteResultFiles(PresetOutcome o, string configDir)
        {
            Directory.CreateDirectory(configDir);
            string xmlPath = Path.Combine(configDir, "RimLean.preset-result.xml");
            string csvPath = Path.Combine(configDir, "RimLean.preset-result.csv");
            // 路径先置空：写成功后再回填，失败路径不得被当成已导出。
            o.XmlPath = "";
            o.CsvPath = "";

            var xml = new StringBuilder(4096);
            xml.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            xml.AppendLine("<RimLeanPresetResult version=\"1\" profile=\"" + EscXml(o.Profile.ToString()) + "\" at=\"" + EscXml(o.TimestampUtc) + "\">");
            xml.AppendLine("  <Counts requested=\"" + o.RequestedCount + "\" applied=\"" + o.ActualAppliedCount + "\" blocked=\"" + o.BlockedCount + "\" conservation=\"" + (o.ConservationOk ? "true" : "false") + "\"/>");
            for (int i = 0; i < o.Entries.Count; i++)
            {
                PresetEntry e = o.Entries[i];
                if (!e.Applied)
                    xml.AppendLine("  <Blocked code=\"" + EscXml(e.BlockedCode) + "\" module=\"" + EscXml(e.ModuleId) + "\" reason=\"" + EscXml(e.Reason) + "\"/>");
            }
            xml.AppendLine("</RimLeanPresetResult>");
            AtomicWriteFile(xmlPath, xml.ToString());
            o.XmlPath = xmlPath;

            var csv = new StringBuilder(4096);
            csv.AppendLine("module,requested,applied,blocked_code,reason");
            for (int i = 0; i < o.Entries.Count; i++)
            {
                PresetEntry e = o.Entries[i];
                csv.AppendLine(Csv(e.ModuleId) + "," + (e.Requested ? "1" : "0") + "," + (e.Applied ? "1" : "0") + "," + Csv(e.BlockedCode) + "," + Csv(e.Reason));
            }
            AtomicWriteFile(csvPath, csv.ToString());
            o.CsvPath = csvPath;
        }

        private static void AtomicWriteFile(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }

        private static string EscXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static string Csv(string s)
        {
            if (s == null) s = "";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
