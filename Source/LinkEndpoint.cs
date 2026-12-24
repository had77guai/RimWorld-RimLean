using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Verse;

namespace RimLean
{
    [StaticConstructorOnStartup]
    public static class LinkEndpoint
    {
        public const int ApiVersion = 1;
        private const string ChannelA = "channel_a";
        private const string ChannelB = "channel_b";
        private struct Entry
        { public long Epoch, Sequence; public int Map; public string Source, Text; }
        private static readonly ConcurrentQueue<Entry> Pending = new ConcurrentQueue<Entry>();
        private static readonly List<Entry> History = new List<Entry>(128);
        private static readonly Dictionary<string, long> Last = new Dictionary<string, long>();
        private static Game game;
        private static long epoch;
        private static int queued;
        public static long Accepted, Dropped;
        static LinkEndpoint() { Gate.UiUpdate += Drain; }
        private static void Touch()
        {
            if (ReferenceEquals(game, Current.Game)) return;
            game = Current.Game;
            Interlocked.Increment(ref epoch);
            History.Clear(); Last.Clear();
            Entry discarded;
            while (Pending.TryDequeue(out discarded)) Interlocked.Decrement(ref queued);
        }
        public static long Session()
        {
            if (!Gate.MainThread) return 0;
            Touch(); return game == null ? 0 : Interlocked.Read(ref epoch);
        }
        public static string Tail(string text, int limit)
        {
            if (string.IsNullOrEmpty(text) || limit <= 0) return "";
            if (text.Length <= limit) return text;
            int start = text.Length - limit;
            if (start > 0 && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1])) start++;
            return text.Substring(start);
        }
        public static bool Publish(long session, string source, int mapId, long sequence, string text)
        {
            if (session == 0 || session != Interlocked.Read(ref epoch) || sequence < 1 ||
                (source != ChannelA && source != ChannelB) || string.IsNullOrEmpty(text)) return false;
            if (Interlocked.Increment(ref queued) > 128)
            { Interlocked.Decrement(ref queued); Interlocked.Increment(ref Dropped); return false; }
            Pending.Enqueue(new Entry { Epoch = session, Source = source, Map = mapId,
                Sequence = sequence, Text = Tail(text, 512) });
            Interlocked.Increment(ref Accepted);
            return true;
        }
        private static void Drain()
        {
            if (!Gate.MainThread) return;
            Touch();
            Entry e;
            for (int i = 0; i < 16 && Pending.TryDequeue(out e); i++)
            {
                Interlocked.Decrement(ref queued);
                if (game == null || e.Epoch != Interlocked.Read(ref epoch)) { Interlocked.Increment(ref Dropped); continue; }
                string key = e.Source + ":" + e.Map;
                long last;
                if (Last.TryGetValue(key, out last) && e.Sequence <= last) { Interlocked.Increment(ref Dropped); continue; }
                if (!Last.ContainsKey(key) && Last.Count >= 128) { Interlocked.Increment(ref Dropped); continue; }
                Last[key] = e.Sequence;
                if (History.Count == 128) History.RemoveAt(0);
                History.Add(e);
            }
        }
        public static string Read(long session, string source, int mapId, int maxChars)
        {
            if (!Gate.MainThread || session == 0 || session != Session() || (source != ChannelA && source != ChannelB)) return "";
            maxChars = Math.Max(0, Math.Min(maxChars, 1024));
            var text = new StringBuilder(1024);
            for (int i = 0; i < History.Count; i++)
                if (History[i].Source == source && History[i].Map == mapId)
                { text.Append(History[i].Text); text.Append('\n'); }
            return Tail(text.ToString(), maxChars);
        }
        public static string Performance()
        { return Gate.MainThread ? Gate.Summary : ""; }
    }
}
