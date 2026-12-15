// Unit tests for TimelineCore — the "what just happened" digest store
// (Rose's 2026-12-14 playtest post-mortem: reconstructing a swallow meant log
// archaeology). Covers the category classifier, the bounded ring behavior
// (oldest evicted, newest-first snapshots, copy isolation), clear, and
// multi-thread record safety. Run via run_tests.sh (suite "timeline").
using System;
using System.Collections.Generic;
using System.Threading;
using KKLLMNPC;

internal static class TestTimeline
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

    public static void Main()
    {
        // ---- category classification ----
        Eq("sex", TimelineCore.CategoryOf("[sex] you are BEING PENETRATED — Kira entered your pussy"), "[sex] tag → sex");
        Eq("sex", TimelineCore.CategoryOf("[SEX] something something"), "tag is case-insensitive");
        Eq("vore", TimelineCore.CategoryOf("[vore-pen] CLARIFICATION: vore-insert:Yara is a VORE INSERT"), "[vore-pen] collapses to vore");
        Eq("vore", TimelineCore.CategoryOf("[vore] someone swallowed someone"), "[vore] → vore");
        Eq("grabbed", TimelineCore.CategoryOf("[grabbed] you were picked up"), "arbitrary tag passes through");
        Eq("contact", TimelineCore.CategoryOf("brief contact: Rosemary's DCHorseTop-model penis (pussy) snapped in and out within 0.2s"), "brief-contact bump → contact");
        Eq("event", TimelineCore.CategoryOf("Mugkin was swallowed by Rosemary"), "plain text → event");
        Eq("event", TimelineCore.CategoryOf(""), "empty → event");
        Eq("event", TimelineCore.CategoryOf(null), "null → event");
        Eq("event", TimelineCore.CategoryOf("[unclosed tag text"), "malformed bracket → event");

        // ---- bounded store: record, cap, eviction order ----
        TimelineCore.Clear();
        Eq(0, TimelineCore.Count, "clear leaves an empty store");
        for (int i = 0; i < TimelineCore.MaxEntries + 50; i++)
            TimelineCore.RecordEvent((float)i, "Kira", "[sex] event " + i);
        Eq(TimelineCore.MaxEntries, TimelineCore.Count, "store is bounded at MaxEntries");
        var snap = TimelineCore.Snapshot();
        Eq(TimelineCore.MaxEntries, snap.Count, "snapshot has every kept entry");
        Eq("[sex] event " + (TimelineCore.MaxEntries + 49), snap[0].Text, "newest first");
        // The oldest 50 were evicted: entry 0 is gone, entry 50 is the oldest kept.
        Eq("[sex] event 50", snap[snap.Count - 1].Text, "oldest entries evicted first");
        // Fields land on the entry.
        Eq("Kira", snap[0].Who, "who recorded");
        Eq("sex", snap[0].Category, "category recorded via RecordEvent");
        True(!string.IsNullOrEmpty(snap[0].Wall), "wall stamp filled");

        // ---- snapshot is a copy (isolated) ----
        var tampered = snap[0];
        tampered.Text = "tampered";
        snap[0] = tampered;
        Eq("[sex] event " + (TimelineCore.MaxEntries + 49), TimelineCore.Snapshot()[0].Text, "mutating a snapshot never touches the store");

        // ---- Record with an explicit category + empty text is a no-op ----
        TimelineCore.Clear();
        TimelineCore.Record(5f, "world", "custom", "something operator-level");
        Eq(1, TimelineCore.Count, "explicit-category record kept");
        Eq("custom", TimelineCore.Snapshot()[0].Category, "explicit category wins");
        TimelineCore.Record(6f, "world", "event", "");
        Eq(1, TimelineCore.Count, "empty text never recorded");
        TimelineCore.Record(7f, null, null, null);
        Eq(1, TimelineCore.Count, "null text never recorded");

        // ---- coalescing: consecutive identical records stack into a ×N counter
        // (2026-12-14 field report: ONE session produced 896 brief-contact
        // bumps — a stacking list would evict every real event from the ring) ----
        TimelineCore.Clear();
        for (int i = 0; i < 600; i++)
            TimelineCore.RecordEvent((float)i, "Maomi", "brief contact: the same bump, over and over");
        Eq(1, TimelineCore.Count, "600 identical records coalesce into ONE entry");
        Eq(600, TimelineCore.Snapshot()[0].Repeat, "the survivor counts all 600 (×N)");
        Eq((float)599, TimelineCore.Snapshot()[0].T, "the coalesced entry carries the LATEST time");
        // A different record breaks the run — both contact runs survive, each
        // with its own count, with the distinct event between them.
        TimelineCore.RecordEvent(601f, "Maomi", "[sex] something real happened");
        TimelineCore.RecordEvent(602f, "Maomi", "brief contact: the same bump, over and over");
        Eq(3, TimelineCore.Count, "a distinct event interleaved keeps both contact runs");
        var co = TimelineCore.Snapshot(); // newest first
        Eq(1, co[0].Repeat, "the new contact run starts its own count");
        Eq("sex", co[1].Category, "the distinct event sits between them");
        Eq(600, co[2].Repeat, "the interrupted run keeps its count");
        // Same text, DIFFERENT who/category — no coalescing (different stories).
        TimelineCore.Clear();
        TimelineCore.RecordEvent(1f, "Kira", "the same words");
        TimelineCore.RecordEvent(2f, "Drenna", "the same words");
        Eq(2, TimelineCore.Count, "different NPCs never coalesce");
        TimelineCore.Record(3f, "Kira", "sex", "the same words");
        Eq(3, TimelineCore.Count, "different categories never coalesce");
        // A single record is Repeat=1 (the WebUI's ×N hides it).
        TimelineCore.Clear();
        TimelineCore.RecordEvent(1f, "Kira", "once");
        Eq(1, TimelineCore.Snapshot()[0].Repeat, "a lone record counts 1");

        // ---- concurrent recorders: nothing lost, nothing escapes ----
        TimelineCore.Clear();
        const int threads = 4, perThread = 100; // total stays under MaxEntries
        Exception error = null;
        var done = new ManualResetEvent(false);
        int finished = 0;
        for (int t = 0; t < threads; t++)
        {
            int id = t;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    for (int i = 0; i < perThread; i++)
                        TimelineCore.RecordEvent((float)(id * 1000 + i), "T" + id, "[sex] concurrent " + id + "/" + i);
                }
                catch (Exception e) { error = e; }
                if (Interlocked.Increment(ref finished) == threads) done.Set();
            });
        }
        True(done.WaitOne(10000), "concurrent recorders finished");
        True(error == null, "no exception escaped a recorder: " + (error == null ? "" : error.Message));
        Eq(threads * perThread, TimelineCore.Count, "every record landed (total under the cap)");

        TimelineCore.Clear();
        Eq(0, TimelineCore.Count, "final clear");

        if (_failed == 0) Console.WriteLine("test_timeline: all OK");
        else Console.WriteLine("test_timeline: " + _failed + " failure(s)");
        Environment.Exit(_failed);
    }
}