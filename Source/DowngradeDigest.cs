using System;
using System.Collections.Generic;
using System.Text;

namespace RimLean
{
    public enum DowngradeGroup
    {
        HostNotRecognized,
        HarmonyOrDependency,
        ValidateOrAnchor,
        ThirdPartyConflict,
        MountFailure,
        VoluntaryYield
    }

    public sealed class DowngradeItem
    {
        public string ModuleId;
        public string DisplayName;
        public string Reason;
        public DowngradeGroup Group;
    }

    public static class DowngradeDigest
    {
        public const int MaxNamesPerGroup = 6;
        public const int MaxSessionSummaryLines = 200;

        public static bool SentForThisAction;
        public static int LettersSentTotal;
        public static int SessionSummaryTotalEvents;
        public static bool DualCountVerified = true;
        public static string LastDigestTitle = "";
        public static string LastDigestBody = "";
        public static string LastMismatchNote = "";

        public static readonly List<DowngradeItem> Items = new List<DowngradeItem>();
        public static readonly Dictionary<DowngradeGroup, int> Counts = new Dictionary<DowngradeGroup, int>();
        public static readonly List<string> SessionSummaryLines = new List<string>();
        public static readonly HashSet<string> SeenIds = new HashSet<string>(StringComparer.Ordinal);

        private static readonly DowngradeGroup[] GroupOrder = new DowngradeGroup[]
        {
            DowngradeGroup.HostNotRecognized,
            DowngradeGroup.HarmonyOrDependency,
            DowngradeGroup.ValidateOrAnchor,
            DowngradeGroup.ThirdPartyConflict,
            DowngradeGroup.MountFailure,
            DowngradeGroup.VoluntaryYield
        };

        public static void ResetForNewAction()
        {
            SentForThisAction = false;
            Items.Clear();
            Counts.Clear();
            SeenIds.Clear();
            LastMismatchNote = "";
        }

        public static void ResetSession()
        {
            ResetForNewAction();
            LettersSentTotal = 0;
            SessionSummaryTotalEvents = 0;
            SessionSummaryLines.Clear();
            LastDigestTitle = "";
            LastDigestBody = "";
            DualCountVerified = true;
        }

        public static DowngradeGroup Classify(string reason, bool isYield)
        {
            if (isYield) return DowngradeGroup.VoluntaryYield;
            string r = reason ?? "";
            if (r.IndexOf("游戏二进制版本未认证", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("本模块仅适配", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("在宿主代际", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("宿主二进制未认证", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("宿主代际=未识别", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("HostGen", StringComparison.OrdinalIgnoreCase) >= 0)
                return DowngradeGroup.HostNotRecognized;

            if (r.IndexOf("Harmony二进制版本未认证", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("依赖效果不可解析", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("依赖效果核证失败", StringComparison.Ordinal) >= 0)
                return DowngradeGroup.HarmonyOrDependency;

            if (r.IndexOf("跨模块冲突", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("跨模块目标冲突", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("依赖合同变化", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("依赖合同未闭合", StringComparison.Ordinal) >= 0)
                return DowngradeGroup.ThirdPartyConflict;

            if (r.IndexOf("执行链观察器", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("挂载失败", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("强制挂载失败", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("启用合同保存失败", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("取消启用的设置保存失败", StringComparison.Ordinal) >= 0)
                return DowngradeGroup.MountFailure;

            if (r.IndexOf("初始化签名失败", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("输入域核证失败", StringComparison.Ordinal) >= 0 ||
                r.IndexOf("IL匹配数=", StringComparison.Ordinal) >= 0 ||
                r.Length > 0)
                return DowngradeGroup.ValidateOrAnchor;

            return DowngradeGroup.ValidateOrAnchor;
        }

        public static string GroupHeading(DowngradeGroup g)
        {
            switch (g)
            {
                case DowngradeGroup.HostNotRecognized: return "没认出当前游戏版本";
                case DowngradeGroup.HarmonyOrDependency: return "缺少依赖或组件版本不符";
                case DowngradeGroup.ValidateOrAnchor: return "版本核对或特征检查未通过";
                case DowngradeGroup.ThirdPartyConflict: return "与其它模块或外部补丁撞车";
                case DowngradeGroup.MountFailure: return "启动挂载或配置保存异常";
                case DowngradeGroup.VoluntaryYield: return "主动让路给已兼容的外部模组";
                default: return "其他";
            }
        }

        public static void Add(DowngradeItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.ModuleId)) return;
            string dedupKey = (item.Group == DowngradeGroup.VoluntaryYield ? "Y:" : "B:") + item.ModuleId;
            if (!SeenIds.Add(dedupKey)) return;

            Items.Add(item);
            int cur;
            Counts.TryGetValue(item.Group, out cur);
            Counts[item.Group] = cur + 1;
            SessionSummaryTotalEvents++;

            string name = string.IsNullOrEmpty(item.DisplayName) ? item.ModuleId : item.DisplayName;
            string line = "[" + GroupHeading(item.Group) + "] " + item.ModuleId + " " + name;
            if (SessionSummaryLines.Count < MaxSessionSummaryLines)
                SessionSummaryLines.Add(line);
            else if (SessionSummaryLines.Count == MaxSessionSummaryLines)
                SessionSummaryLines.Add("…后续摘要已达到会话展示上限（200 条），完整原因请导出诊断文件查看。");
        }

        public static string BuildBody(out string title, int independentBlockedCount)
        {
            int blockItems = 0, yieldItems = 0, totalCounted = 0;
            foreach (DowngradeGroup g in GroupOrder)
            {
                int c;
                if (Counts.TryGetValue(g, out c) && c > 0)
                {
                    totalCounted += c;
                    if (g == DowngradeGroup.VoluntaryYield) yieldItems += c;
                    else blockItems += c;
                }
            }

            DualCountVerified = (totalCounted == Items.Count);
            // blockItems 为本次动作新入账的拦截数，应不超过全量累计 Blocked 模块总数 independentBlockedCount
            if (independentBlockedCount >= 0 && blockItems > independentBlockedCount)
                LastMismatchNote = "ActionBlockItems=" + blockItems + " > ModulesBlocked=" + independentBlockedCount;
            else
                LastMismatchNote = "";

            int total = Items.Count;
            title = "边缘性能：有 " + total + " 个优化调整或未生效";
            var sb = new StringBuilder(1024);
            sb.AppendLine("本次共有 " + total + " 个优化模块未启用或主动让步，游戏可照常游玩，不受影响。按原因分类如下：");
            sb.AppendLine();

            foreach (DowngradeGroup g in GroupOrder)
            {
                int cnt;
                if (!Counts.TryGetValue(g, out cnt) || cnt <= 0) continue;
                sb.AppendLine("• " + GroupHeading(g) + "：" + cnt + " 个");
                var names = new List<string>(MaxNamesPerGroup);
                for (int i = 0; i < Items.Count && names.Count < MaxNamesPerGroup; i++)
                {
                    if (Items[i].Group == g)
                        names.Add(Items[i].ModuleId + (string.IsNullOrEmpty(Items[i].DisplayName) ? "" : " " + Items[i].DisplayName));
                }
                int rest = cnt - names.Count;
                sb.Append("  主要是：" + string.Join("、", names.ToArray()));
                if (rest > 0) sb.Append(" 等（另有 " + rest + " 个，详见诊断）");
                sb.AppendLine();
            }

            sb.AppendLine();
            sb.AppendLine("完整原因与每个模块的详细说明，可在「Mod 设置 → 诊断」中导出 diagnostic.txt 查看。");
            sb.Append("这封信右键即可关闭；本次运行后续如有新变化，只更新摘要，不再重复弹信。");
            return sb.ToString();
        }

        public static bool Flush(List<ModuleState> modules, bool canSendLetter, Func<ModuleState, string> plainNameLookup, Action<string, string> sendLetter)
        {
            if (modules == null) return false;
            int independentBlocked = 0;
            bool addedAny = false;
            for (int i = 0; i < modules.Count; i++)
            {
                ModuleState s = modules[i];
                if (s == null) continue;
                if (s.Blocked && s.Id != "N11") independentBlocked++;

                if (s.LetterPending)
                {
                    if (s.Id == "N11")
                    {
                        s.LetterPending = false;
                    }
                    else if (canSendLetter)
                    {
                        string disp = plainNameLookup != null ? plainNameLookup(s) : s.Name;
                        Add(new DowngradeItem
                        {
                            ModuleId = s.Id,
                            DisplayName = disp,
                            Reason = s.Reason ?? "",
                            Group = Classify(s.Reason, false)
                        });
                        s.LetterPending = false;
                        addedAny = true;
                    }
                }

                if (s.YieldLetterPending)
                {
                    if (s.Id == Gate.NoYieldLetterModule || !s.Active || s.Blocked)
                    {
                        s.YieldLetterPending = false;
                    }
                    else if (canSendLetter)
                    {
                        string disp = plainNameLookup != null ? plainNameLookup(s) : s.Name;
                        Add(new DowngradeItem
                        {
                            ModuleId = s.Id,
                            DisplayName = disp,
                            Reason = "主动让渡共存",
                            Group = DowngradeGroup.VoluntaryYield
                        });
                        s.YieldLetterPending = false;
                        addedAny = true;
                    }
                }
            }

            if (!canSendLetter || !addedAny || Items.Count == 0 || SentForThisAction)
                return false;

            string title;
            string body = BuildBody(out title, independentBlocked);
            LastDigestTitle = title;
            LastDigestBody = body;
            SentForThisAction = true;
            LettersSentTotal++;
            if (sendLetter != null) sendLetter(title, body);
            return true;
        }
    }
}
