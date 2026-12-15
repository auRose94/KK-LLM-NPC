// Written by @auRose94 (https://github.com/auRose94) under MIT license. See LICENSE.txt in this repo for details.
// SpeechBudgetCore — the chattiness dial, pure C# (unit-tested).
//
// Rose's 2026-12-14 playtest on a fast inference engine: "the experience [was]
// difficult to enjoy with all the text". The v1.15.0 pass removed the worst
// SPEECH SOURCES (FSM spam, leaked musings, refusal floods); this is the
// general guard so no engine speed can flood chat again:
//   - a per-NPC rolling-minute utterance budget (what an NPC actually SAYS —
//     chat + bubbles — not model tokens),
//   - a [Speech] Verbosity preset (quiet/normal/chatty) that scales the budget
//     AND the free-commentary cadence together,
//   - the calm-mode floor: while the operator has calm mode on, every budget
//     tightens to the quiet cap (idle chatter and muses are stopped outright
//     by the callers; this core only owns the numbers).
// Essentials (name/death announcements, swallowed-victim narration,
// trigger-driven replies) bypass the budget entirely — that gating lives in
// Chat.ToolSay, which flags its callers; the arithmetic is all here.
//
// Build: mcs -target:library -out:/tmp/t_sb.dll tests/test_speechbudget.cs src/SpeechBudgetCore.cs && mono /tmp/t_sb.exe
using System;
using System.Collections.Generic;

namespace KKLLMNPC
{
    /// <summary>The [Speech] Verbosity preset. Parsed leniently (case-insensitive,
    /// trimmed); anything unrecognized is Normal.</summary>
    public enum Verbosity
    {
        Quiet,
        Normal,
        Chatty,
    }

    public static class SpeechBudgetCore
    {
        // The rolling window the budget counts over, seconds.
        public const float WindowSec = 60f;

        // Hard sanity bounds on a configured per-minute cap (ResolvePerMinute clamps).
        public const int MinPerMinute = 1;
        public const int MaxPerMinute = 240;

        public static Verbosity ParseVerbosity(string s)
        {
            if (string.IsNullOrEmpty(s)) return Verbosity.Normal;
            string t = s.Trim().ToLowerInvariant();
            if (t == "quiet") return Verbosity.Quiet;
            if (t == "chatty") return Verbosity.Chatty;
            return Verbosity.Normal; // "normal", "", garbage — the default is normal
        }

        public static string VerbosityName(Verbosity v)
        {
            switch (v)
            {
                case Verbosity.Quiet: return "quiet";
                case Verbosity.Chatty: return "chatty";
                default: return "normal";
            }
        }

        // The preset's per-minute utterance cap. Quiet is a real silence floor
        // (a line every ~7s), normal is a lively-but-readable conversation,
        // chatty is effectively uncapped (a fast engine simply talks as much as
        // it wants — the operator asked for it).
        public static int UtterancesPerMinute(Verbosity v)
        {
            switch (v)
            {
                case Verbosity.Quiet: return 8;
                case Verbosity.Chatty: return 120;
                default: return 20;
            }
        }

        // How much the free-commentary cadence stretches: quiet multiplies the
        // configured CommentEveryNTicks by 3 (muses are flavor — first thing to
        // go when text volume is the complaint), normal/chatty keep it as set.
        public static int CommentTickMultiplier(Verbosity v)
        {
            return v == Verbosity.Quiet ? 3 : 1;
        }

        // The live cap for one NPC: an explicit [Speech] MaxUtterancesPerMinute
        // (> 0) overrides the preset; calm mode tightens to the quiet floor no
        // matter what was configured; result is clamped to sane bounds.
        public static int ResolvePerMinute(int configured, Verbosity v, bool calm)
        {
            int n = configured > 0 ? configured : UtterancesPerMinute(v);
            if (calm) n = Math.Min(n, UtterancesPerMinute(Verbosity.Quiet));
            if (n < MinPerMinute) n = MinPerMinute;
            if (n > MaxPerMinute) n = MaxPerMinute;
            return n;
        }

        // Utterance stamps inside the rolling window (no mutation — stamps older
        // than the window simply stop counting; pruning is memory hygiene the
        // caller may run via NoteUtterance).
        public static int CountRecent(List<float> stamps, float now)
        {
            if (stamps == null) return 0;
            int n = 0;
            float floor = now - WindowSec;
            for (int i = 0; i < stamps.Count; i++)
                if (stamps[i] > floor) n++;
            return n;
        }

        // True when the NPC may speak: fewer than `perMinute` utterances in the
        // rolling window. Pure check — it does not consume the slot (the caller
        // records the utterance via NoteUtterance once the say actually goes).
        public static bool CanSpeak(List<float> stamps, float now, int perMinute)
        {
            if (perMinute <= 0) return false;
            return CountRecent(stamps, now) < perMinute;
        }

        // Record an utterance that went through and keep the list bounded
        // (drop stamps outside the window). Mutates `stamps`.
        public static void NoteUtterance(List<float> stamps, float now)
        {
            if (stamps == null) return;
            stamps.Add(now);
            float floor = now - WindowSec;
            int keep = 0;
            for (int i = 0; i < stamps.Count; i++)
                if (stamps[i] > floor) stamps[keep++] = stamps[i];
            if (keep < stamps.Count) stamps.RemoveRange(keep, stamps.Count - keep);
        }
    }
}