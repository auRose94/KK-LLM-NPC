// Unit tests for SpeechBudgetCore — the [Speech] chattiness dial: the
// Verbosity preset parse/numbers, the calm-mode floor, and the rolling-window
// utterance budget arithmetic (Rose's 2026-12-14 field report: a fast engine
// made "all the text" the experience). Run via run_tests.sh (suite
// "speechbudget").
using System;
using System.Collections.Generic;
using KKLLMNPC;

internal static class TestSpeechBudget
{
    private static int _failed;

    private static void Eq(object expect, object got, string what)
    {
        if (!string.Equals(Convert.ToString(expect), Convert.ToString(got), StringComparison.Ordinal))
        {
            _failed++;
            Console.WriteLine("FAIL " + what + ": expected '" + expect + "' got '" + got + "'");
        }
    }

    private static void True(bool b, string what)
    {
        if (!b) { _failed++; Console.WriteLine("FAIL " + what); }
    }

    private static void False(bool b, string what)
    {
        if (b) { _failed++; Console.WriteLine("FAIL " + what); }
    }

    public static void Main()
    {
        // ---- preset parsing is lenient ----
        Eq(Verbosity.Quiet, SpeechBudgetCore.ParseVerbosity("quiet"), "'quiet' parses");
        Eq(Verbosity.Quiet, SpeechBudgetCore.ParseVerbosity("  QUIET "), "case/space-insensitive");
        Eq(Verbosity.Chatty, SpeechBudgetCore.ParseVerbosity("chatty"), "'chatty' parses");
        Eq(Verbosity.Normal, SpeechBudgetCore.ParseVerbosity("normal"), "'normal' parses");
        Eq(Verbosity.Normal, SpeechBudgetCore.ParseVerbosity(null), "null → normal");
        Eq(Verbosity.Normal, SpeechBudgetCore.ParseVerbosity(""), "empty → normal");
        Eq(Verbosity.Normal, SpeechBudgetCore.ParseVerbosity("turbo-deluxe"), "garbage → normal");
        Eq("quiet", SpeechBudgetCore.VerbosityName(Verbosity.Quiet), "name round-trip quiet");
        Eq("normal", SpeechBudgetCore.VerbosityName(Verbosity.Normal), "name round-trip normal");
        Eq("chatty", SpeechBudgetCore.VerbosityName(Verbosity.Chatty), "name round-trip chatty");

        // ---- preset numbers: quiet < normal < chatty ----
        True(SpeechBudgetCore.UtterancesPerMinute(Verbosity.Quiet) < SpeechBudgetCore.UtterancesPerMinute(Verbosity.Normal), "quiet < normal");
        True(SpeechBudgetCore.UtterancesPerMinute(Verbosity.Normal) < SpeechBudgetCore.UtterancesPerMinute(Verbosity.Chatty), "normal < chatty");
        Eq(3, SpeechBudgetCore.CommentTickMultiplier(Verbosity.Quiet), "quiet stretches commentary 3x");
        Eq(1, SpeechBudgetCore.CommentTickMultiplier(Verbosity.Normal), "normal keeps commentary cadence");
        Eq(1, SpeechBudgetCore.CommentTickMultiplier(Verbosity.Chatty), "chatty keeps commentary cadence");

        // ---- ResolvePerMinute: configured override, calm floor, clamps ----
        Eq(SpeechBudgetCore.UtterancesPerMinute(Verbosity.Normal), SpeechBudgetCore.ResolvePerMinute(0, Verbosity.Normal, false), "configured 0 follows the preset");
        Eq(5, SpeechBudgetCore.ResolvePerMinute(5, Verbosity.Normal, false), "configured > 0 overrides the preset");
        Eq(5, SpeechBudgetCore.ResolvePerMinute(5, Verbosity.Chatty, false), "override beats a chatty preset too");
        int quietCap = SpeechBudgetCore.UtterancesPerMinute(Verbosity.Quiet);
        Eq(quietCap, SpeechBudgetCore.ResolvePerMinute(0, Verbosity.Chatty, true), "calm floors an unconfigured chatty preset");
        Eq(quietCap, SpeechBudgetCore.ResolvePerMinute(200, Verbosity.Normal, true), "calm floors an explicit high cap");
        Eq(5, SpeechBudgetCore.ResolvePerMinute(5, Verbosity.Normal, true), "calm never RAISES a cap already below the floor");
        Eq(SpeechBudgetCore.UtterancesPerMinute(Verbosity.Quiet), SpeechBudgetCore.ResolvePerMinute(-7, Verbosity.Quiet, false), "negative configured falls back to the preset");
        Eq(SpeechBudgetCore.MaxPerMinute, SpeechBudgetCore.ResolvePerMinute(99999, Verbosity.Chatty, false), "absurd configured clamps to the ceiling");

        // ---- the rolling-window budget ----
        var stamps = new List<float>();
        True(SpeechBudgetCore.CanSpeak(stamps, 100f, 3), "empty window can speak");
        False(SpeechBudgetCore.CanSpeak(stamps, 100f, 0), "perMinute 0 never speaks (misconfiguration guard)");
        SpeechBudgetCore.NoteUtterance(stamps, 100f);
        SpeechBudgetCore.NoteUtterance(stamps, 99f);
        True(SpeechBudgetCore.CanSpeak(stamps, 100f, 3), "2 of 3 used — can speak");
        SpeechBudgetCore.NoteUtterance(stamps, 98f);
        False(SpeechBudgetCore.CanSpeak(stamps, 100f, 3), "3 of 3 used — budget spent");
        True(SpeechBudgetCore.CanSpeak(stamps, 161f, 3), "past the 60s window the first stamps age out — can speak again");
        // CanSpeak does NOT consume: the check is pure.
        False(SpeechBudgetCore.CanSpeak(stamps, 100f, 3), "spent stays spent without a NoteUtterance");
        // Stamps outside the window never count (no mutation needed for correctness).
        var old = new List<float> { 10f, 20f, 30f };
        True(SpeechBudgetCore.CanSpeak(old, 100f, 1), "only-old stamps don't block");
        // NoteUtterance prunes the list (memory hygiene) and keeps order.
        var mixed = new List<float> { 10f, 95f, 96f };
        SpeechBudgetCore.NoteUtterance(mixed, 100f);
        Eq(3, mixed.Count, "out-of-window stamps pruned on note");
        Eq(95f, mixed[0], "survivors keep order");
        Eq(100f, mixed[2], "new stamp appended");
        // The field-report shape: a chatty engine at the normal preset — exactly
        // 20 utterances fit in a minute, the 21st is refused.
        var flood = new List<float>();
        for (int i = 0; i < 20; i++) SpeechBudgetCore.NoteUtterance(flood, 100f - i * 0.1f);
        False(SpeechBudgetCore.CanSpeak(flood, 100f, SpeechBudgetCore.UtterancesPerMinute(Verbosity.Normal)), "21st utterance in a minute refused at normal");
        True(SpeechBudgetCore.CanSpeak(flood, 161f, SpeechBudgetCore.UtterancesPerMinute(Verbosity.Normal)), "the same flood can speak a minute later");

        if (_failed == 0) Console.WriteLine("test_speechbudget: all OK");
        else Console.WriteLine("test_speechbudget: " + _failed + " failure(s)");
        Environment.Exit(_failed);
    }
}