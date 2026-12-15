// Adversarial fuzz battery — the "try to break the key systems" suite.
//
// Rose's ask (2026-12-14): unit tests that attack the parsers and text
// machinery with hostile input, so regressions in crash-safety are caught
// here instead of in a playtest. These inputs all reach the mod from places
// a model or a server controls: LLM replies (act JSON, tool-call markup,
// chat lines), endpoint error bodies, and WebUI payloads.
//
// Two kinds of assertion:
//   1. NO-THROW — every public entry point on every garbage shape must
//      return (or return null) without letting an exception escape. An
//      escaping exception in a Unity callback is a crash, so this is the
//      core invariant.
//   2. Bounded-work invariants — the quadratic-cost cases (Levenshtein on
//      tens-of-KB strings) must hit their caps and finish fast, not OOM or
//      stall the decision thread.
//
// Pure C# — compiles against the pure cores only (see run_tests.sh).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using KKLLMNPC;

static class FuzzTests
{
    static int _passed, _failed;

    static void Assert(bool cond, string name)
    {
        if (cond) { _passed++; Console.WriteLine("  PASS: " + name); }
        else { _failed++; Console.WriteLine("  FAIL: " + name); }
    }

    // Run one hostile call; ANY escaped exception is a failure.
    static void NoThrow(string name, Action a)
    {
        try { a(); _passed++; Console.WriteLine("  PASS: " + name); }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine("  FAIL: " + name + " — threw " + e.GetType().Name + ": " + e.Message);
        }
    }

    // The garbage vocabulary every string-facing entry point sees.
    static readonly string[] Garbage =
    {
        null,
        "",
        " ",
        "\t\n\r ",
        "\0",
        "a",
        new string('a', 10000),                       // long unbroken word
        "\"unterminated string",
        "echo 'he said \"hi\" to me'",                // quote soup
        "echo \"$(whoami)\" `id` ${X}",               // shell interpolation attempts
        "||||||||||",
        "<<<<<<<<<<<<<",
        "&&&&&&&",
        ";;;",
        "ls | | | cat",
        "cd && && ls",
        "../../etc/passwd",
        "rm -rf / --no-preserve-root",
        "\u202Eevil-rtl",                             // bidi override
        "\U0001F43A\U0001F49C emoji",
        "éèüñ中文\U0001F43A",
        "\x01\x02\x1F control chars",
        "1e999999",                                   // float overflow shape
        "[[[[[[[[",
        "{\"a\":",
        "null",
        new string('[', 5000),
    };

    // ---- Json: parser crash-safety + depth cap + writer termination ----

    static void JsonFuzz()
    {
        foreach (var g in Garbage)
        {
            string s = g;
            NoThrow("json.Parse survives " + Describe(s), () => { Json.Parse(s); });
        }

        // Depth cap: the parser must REFUSE deep nesting instead of
        // stack-overflowing the thread (uncatchable = game crash).
        Assert(Json.Parse(new string('[', 100000)) == null, "json: 100k-deep array refused (depth cap)");
        string deepObj = "";
        for (int i = 0; i < 100; i++) deepObj += "{\"a\":";
        deepObj += "1";
        for (int i = 0; i < 100; i++) deepObj += "}";
        Assert(Json.Parse(deepObj) == null, "json: 100-deep well-formed object refused");
        var ok = Json.Parse(new string('[', 60) + new string(']', 60)) as List<object>;
        Assert(ok != null, "json: 60-deep array still parses (cap is not too eager)");

        // A huge flat string is data, not a bomb — it must parse.
        var big = Json.Parse("\"" + new string('x', 1000000) + "\"") as string;
        Assert(big != null && big.Length == 1000000, "json: 1MB string value parses");

        // Malformed escapes and truncated shapes: null, never throw.
        foreach (var bad in new[] { "\"\\q\"", "\"\\u12\"", "\"\\uZZZZ\"", "[1,", "{\"a\":}", "{,}", "\"", "\"abc" })
        {
            string s = bad;
            NoThrow("json.Parse garbage shape " + Describe(s), () => { Json.Parse(s); });
        }

        // Writer termination on hostile graphs.
        NoThrow("json.Write terminates on a cyclic dictionary", () =>
        {
            var d = new Dictionary<string, object>();
            d["self"] = d;
            d["n"] = null;
            d["deep"] = new Dictionary<string, object> { { "x", 1 } };
            string outp = Json.Write(d);
            Assert(outp != null && outp.StartsWith("{"), "json: cyclic write produced an object");
        });
        NoThrow("json.Write terminates on deep nesting", () =>
        {
            object v = 1;
            for (int i = 0; i < 200; i++) v = new List<object> { v };
            string outp = Json.Write(v);
            Assert(outp != null && outp.StartsWith("["), "json: deep write produced an array");
        });
        NoThrow("json.Write survives hostile keys", () =>
        {
            var d = new Dictionary<string, object>
            {
                { "quo\"te", 1 }, { "new\nline", 2 }, { "tab\t", 3 }, { "é🐺", 4 }, { "", 5 },
            };
            string outp = Json.Write(d);
            Assert(outp != null && outp.Contains("quo"), "json: hostile keys written");
        });

        // Round-trip sanity after all that abuse.
        var rt = Json.Parse("{\"a\":[1,2,{\"b\":\"c\"}],\"d\":true,\"e\":null}") as Dictionary<string, object>;
        Assert(rt != null && rt.Count == 3, "json: ordinary round-trip still intact");
    }

    // ---- ConsoleShell + salvage + skill parser: model-output crash-safety ----

    static void ConsoleFuzz()
    {
        foreach (var g in Garbage)
        {
            string s = g;
            NoThrow("shell.Parse survives " + Describe(s), () => { ConsoleShell.Parse(s); });
            NoThrow("shell.ParseLine survives " + Describe(s), () => { ConsoleShell.ParseLine(s); });
            NoThrow("shell.ExplodePipeline survives " + Describe(s), () => { ConsoleShell.ExplodePipeline(s); });
            NoThrow("shell.ParseReply survives " + Describe(s), () => { ConsoleShell.ParseReply(s); });
            NoThrow("shell.Canonical survives " + Describe(s), () => { ConsoleShell.Canonical(s); });
            NoThrow("shell.CanonicalTight survives " + Describe(s), () => { ConsoleShell.CanonicalTight(s); });
            NoThrow("shell.IsCommandWord survives " + Describe(s), () => { ConsoleShell.IsCommandWord(s); });
            NoThrow("salvage.Clean survives " + Describe(s), () => { ConsoleSalvage.Clean(s); });
            NoThrow("salvage.UnwrapActionTags survives " + Describe(s), () => { ConsoleSalvage.UnwrapActionTags(s); });
            NoThrow("skill.SkillParseAdd survives " + Describe(s), () => { ConsoleShell.SkillParseAdd(s, 32, 8, 64); });
        }

        // Guarded invariants (the null paths the entry points promise).
        Assert(ConsoleShell.Parse(null) == null, "shell: Parse(null) is null");
        Assert(ConsoleShell.ParseLine("") == null, "shell: ParseLine(\"\") is null");
        var r = ConsoleShell.SkillParseAdd(null, 32, 8, 64);
        Assert(r != null && !string.IsNullOrEmpty(r.Error), "skill: null payload returns an error, not a crash");

        // Hostile markup shapes the salvage path exists for.
        foreach (var s in new[]
        {
            "<tool_call>{\"name\":\"say\",\"args\":{\"text\":\"hi\"}}</tool_call>",
            "<tool_call>truncated never closed",
            "<action>echo hi</action>",
            "```json\n{\"say\":\"x\"}\n```",
            "{{user}} nested {{{braces",
        })
        {
            string t = s;
            NoThrow("salvage markup " + Describe(t), () =>
            {
                ConsoleSalvage.Clean(t);
                ConsoleSalvage.UnwrapActionTags(t);
                ConsoleShell.ParseReply(t);
            });
        }
    }

    // ---- ChatSimilarity: the quadratic-cost caps ----

    static void SimilarityFuzz()
    {
        var sw = Stopwatch.StartNew();
        string bigA = new string('a', 20000);
        string bigB = new string('b', 20000);
        int dist = ChatSimilarity.LevenshteinDistance(bigA, bigB);
        Assert(dist == 20001, "sim: over-cap strings get the length sentinel distance (got " + dist + ")");
        double ratio = ChatSimilarity.LevenshteinRatio(bigA, bigB);
        Assert(ratio == 0.0, "sim: over-cap different strings ratio 0.0");
        Assert(ChatSimilarity.LevenshteinRatio(bigA, bigA) == 1.0, "sim: over-cap IDENTICAL strings ratio 1.0");
        Assert(ChatSimilarity.LevenshteinRatio(bigA, new string('A', 20000)) == 1.0, "sim: over-cap case-insensitive equality is 1.0");
        Assert(ChatSimilarity.LevenshteinRatio(new string('a', 4097), new string('a', 4096)) == 0.0, "sim: cap boundary (4097 vs 4096) takes the guard");
        Assert(sw.ElapsedMilliseconds < 2000, "sim: 20k×20k Levenshtein finishes fast (" + sw.ElapsedMilliseconds + "ms, cap hit)");

        // Jaccard is linear (HashSet) — huge inputs must complete, bounded result.
        sw.Restart();
        double j = ChatSimilarity.JaccardSimilarity(new string('x', 50000), new string('y', 50000));
        Assert(j >= 0.0 && j <= 1.0, "sim: 50k Jaccard bounded (" + j + ")");
        Assert(sw.ElapsedMilliseconds < 2000, "sim: 50k Jaccard fast (" + sw.ElapsedMilliseconds + "ms)");

        // Null/empty edges never throw and keep their documented values.
        NoThrow("sim: null/empty edges", () =>
        {
            Assert(ChatSimilarity.JaccardSimilarity(null, null) == 0.0, "sim: Jaccard(null,null)=0");
            Assert(ChatSimilarity.LevenshteinRatio(null, null) == 1.0, "sim: Ratio(null,null)=1");
            Assert(ChatSimilarity.LevenshteinDistance(null, null) == 0, "sim: Distance(null,null)=0");
            Assert(!ChatSimilarity.FuzzyMatchesChat(null, "hello there friend"), "sim: Fuzzy(null,x)=false");
        });

        NoThrow("sim: FuzzyMatchesChat on huge garbage", () =>
        {
            ChatSimilarity.FuzzyMatchesChat(new string('q', 30000), new string('q', 30000) + " tail");
        });
    }

    // ---- SpeechClean: nested-JSON adversarial shapes ----

    static void SpeechFuzz()
    {
        foreach (var s in new[]
        {
            "{\"say\":\"{\\\"say\\\":\\\"hi\\\"}\"}",       // the 2026-11-21 hole shape
            "{\"say\":\"{\\\"roleplay\\\":{\\\"line\\\":\\\"x\\\"}}\"}",
            "{\"say\":[1,2,3]}",
            "{\"say\":{\"a\":\"b\"}}",
            "{\"say\":\"" + new string('z', 100000) + "\"}",
            "{{{{not json at all",
            "{\"say\":\"}",
            null,
            "",
        })
        {
            string t = s;
            NoThrow("speech.CleanSpokenJson survives " + Describe(t), () => { SpeechClean.CleanSpokenJson(t); });
        }
        foreach (var s in Garbage)
        {
            string t = s;
            NoThrow("speech.IsMachineryLine survives " + Describe(t), () => { SpeechClean.IsMachineryLine(t); });
        }
    }

    static string Describe(string s)
    {
        if (s == null) return "null";
        if (s.Length <= 24) return "\"" + s.Replace("\0", "\\0").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        return s.Length + " chars";
    }

    static int RunAll()
    {
        Console.WriteLine("== Fuzz / adversarial battery ==");
        JsonFuzz();
        ConsoleFuzz();
        SimilarityFuzz();
        SpeechFuzz();
        Console.WriteLine();
        Console.WriteLine("Results: " + _passed + " passed, " + _failed + " failed");
        return _failed;
    }

    static int Main()
    {
        // 0 = pass, 1 = fail. (Not "exit code = failure count".)
        return RunAll() == 0 ? 0 : 1;
    }
}