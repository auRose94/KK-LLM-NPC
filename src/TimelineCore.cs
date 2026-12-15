// Written by @auRose94 (https://github.com/auRose94) under MIT license. See LICENSE.txt in this repo for details.
// TimelineCore — the "what just happened" digest, pure C# (unit-tested).
//
// Rose's 2026-12-14 playtest post-mortem: figuring out WHY Mugkin and Sselveth
// got swallowed meant reconstructing it from a 1700-line BepInEx log. This is
// the standing answer: a bounded, categorized rolling record of every world
// event (PushWorldEvent feed) plus the brief-contact bumps that deliberately
// produce NO event — served to the WebUI timeline panel so cause-and-effect is
// legible in seconds instead of log archaeology.
//
// The store lives here (a lock-guarded list is pure System — no Unity), with
// the clock injected by the caller (Time.unscaledTime from the game side) and
// the wall stamp taken at Record time for display. Newest-first snapshots,
// oldest evicted past MaxEntries.
//
// Build: mcs -target:library -out:/tmp/t_tl.dll tests/test_timeline.cs src/TimelineCore.cs && mono /tmp/t_tl.exe
using System;
using System.Collections.Generic;

namespace KKLLMNPC
{
    public static class TimelineCore
    {
        public struct Entry
        {
            /// <summary>Session-uptime seconds at Record (monotonic; ordering).</summary>
            public float T;
            /// <summary>Wall clock "HH:mm:ss" at Record (display).</summary>
            public string Wall;
            /// <summary>The NPC the event happened to ("" for world-level).</summary>
            public string Who;
            /// <summary>Category: sex / vore / contact / event / … (see CategoryOf).</summary>
            public string Category;
            /// <summary>The event text as the agent sees it.</summary>
            public string Text;
            /// <summary>How many consecutive identical records this entry
            /// represents (1 = once; 0 is treated as 1). Repeated identical
            /// records COALESCE into a ×N counter instead of stacking — one
            /// session produced 896 brief-contact bumps, and a stacking list
            /// would evict every real event out of the bounded ring.</summary>
            public int Repeat;
        }

        // Bounded memory: a long session evicts the oldest entries.
        public const int MaxEntries = 500;

        private static readonly List<Entry> _entries = new List<Entry>();
        private static readonly object _lock = new object();

        // The category of an event text. The agent-facing feed tags its big
        // moments with a leading bracket ("[sex]", "[vore-pen]", "[vore] …") —
        // the tag IS the category (vore-* collapse to "vore"); the quiet
        // brief-contact bumps are named "contact"; everything else is an
        // ordinary "event".
        public static string CategoryOf(string ev)
        {
            if (string.IsNullOrEmpty(ev)) return "event";
            string s = ev.TrimStart();
            if (s.Length > 2 && s[0] == '[')
            {
                int close = s.IndexOf(']');
                if (close > 1)
                {
                    string tag = s.Substring(1, close - 1).ToLowerInvariant();
                    if (tag.StartsWith("vore", StringComparison.Ordinal)) return "vore";
                    return tag;
                }
            }
            if (s.StartsWith("brief contact", StringComparison.OrdinalIgnoreCase)) return "contact";
            return "event";
        }

        // Record one entry (category derived from the text via CategoryOf).
        public static void RecordEvent(float t, string who, string text)
        {
            Record(t, who, CategoryOf(text), text);
        }

        // Record one entry with an explicit category. `wall` display stamp is
        // taken here (DateTime.Now) so callers stay one-argument simple.
        // Consecutive IDENTICAL records coalesce: the newest entry's Repeat
        // counter grows and its stamps move to the latest occurrence.
        public static void Record(float t, string who, string category, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            string wall;
            try { wall = DateTime.Now.ToString("HH:mm:ss"); }
            catch (Exception) { wall = ""; }
            string w = who ?? "";
            string c = string.IsNullOrEmpty(category) ? "event" : category;
            lock (_lock)
            {
                if (_entries.Count > 0)
                {
                    Entry last = _entries[_entries.Count - 1];
                    if (last.Text == text && last.Who == w && last.Category == c)
                    {
                        last.Repeat = Math.Max(1, last.Repeat) + 1;
                        last.T = t;
                        last.Wall = wall;
                        _entries[_entries.Count - 1] = last;
                        return;
                    }
                }
                _entries.Add(new Entry { T = t, Wall = wall, Who = w, Category = c, Text = text, Repeat = 1 });
                while (_entries.Count > MaxEntries) _entries.RemoveAt(0);
            }
        }

        /// <summary>Snapshot: a copy, NEWEST first (the panel reads top-down).</summary>
        public static List<Entry> Snapshot()
        {
            lock (_lock)
            {
                var copy = new List<Entry>(_entries);
                copy.Reverse();
                return copy;
            }
        }

        public static int Count
        {
            get { lock (_lock) return _entries.Count; }
        }

        public static void Clear()
        {
            lock (_lock) _entries.Clear();
        }
    }
}