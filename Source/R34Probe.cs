// =====================================================================

// 命名空间跟 SettingsUI.cs 一致，免加 using。输出带 [R34P] 前缀，可 grep，可整类静默。
// =====================================================================
using System.Collections.Generic;

namespace RimLean
{
    public static class R34Probe
    {
        public const string Prefix = "[R34P]";
        public static bool Enabled = false;

        private static readonly HashSet<string> _fired = new HashSet<string>();
        private static readonly Dictionary<string, int> _count = new Dictionary<string, int>();

        public static void Once(string tag, string msg)
        {
            if (!Enabled) return;
            if (_fired.Contains(tag)) return;
            _fired.Add(tag);
            Verse.Log.Warning(Prefix + "[" + tag + "] " + msg);
        }

        public static void Count(string tag, string msg, int firstN = 3, int everyN = 10)
        {
            if (!Enabled) return;
            int n;
            _count.TryGetValue(tag, out n);
            n++;
            _count[tag] = n;
            if (n <= firstN || (everyN > 0 && n % everyN == 0))
                Verse.Log.Warning(Prefix + "[" + tag + "]#" + n + " " + msg);
        }

        public static void Gate(string tag, bool ok, string msg)
        {
            if (!Enabled) return;
            if (ok) Count(tag, "OK  " + msg);
            else { _fired.Add("BAD:" + tag); Verse.Log.Warning(Prefix + "[" + tag + "] !!BAD!! " + msg); }
        }

        public static void DumpCounts()
        {
            if (!Enabled) return;
            Verse.Log.Warning(Prefix + "[DUMP] 计数标签 " + _count.Count + " 个：");
            foreach (var kv in _count) Verse.Log.Warning(Prefix + "[DUMP]  " + kv.Key + "=" + kv.Value);
        }

        public static void DumpBad()
        {
            if (!Enabled) return;
            bool any = false;
            foreach (var t in _fired)
            {
                if (t.StartsWith("BAD:")) { Verse.Log.Warning(Prefix + "[BAD] " + t.Substring(4)); any = true; }
            }
            if (!any) Verse.Log.Warning(Prefix + "[BAD] 本轮探针**未报出任何 BAD 判定**");
        }

        public static void SetEnabled(bool on)
        {
            Enabled = on;
            Verse.Log.Warning(Prefix + " 探针已" + (on ? "开启" : "静默"));
        }
    }
}
