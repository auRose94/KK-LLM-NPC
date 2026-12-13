// Unit tests for ThinkLoopCore — hidden-reasoning channel detection, the
// think-only max_tokens boost math, and the stuck-loop "must act now"
// directive. Pure C#, no UnityEngine; compiled as part of run_tests.sh.
using System;
using KKLLMNPC;

internal static class TestThinkLoopCore
{
    private static int _passed;
    private static int _failed;

    private static void Assert(bool cond, string what)
    {
        if (cond)
        {
            _passed++;
            Console.WriteLine("PASS " + what);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL " + what);
        }
    }

    private static void TestHasReasoningChannel()
    {
        Assert(!ThinkLoopCore.HasReasoningChannel(null), "channel-null: false");
        Assert(!ThinkLoopCore.HasReasoningChannel(""), "channel-empty: false");
        Assert(!ThinkLoopCore.HasReasoningChannel("the kobold looks around."), "channel-plain: false");
        Assert(ThinkLoopCore.HasReasoningChannel("{\"choices\":[{\"delta\":{\"reasoning_content\":\"hmm\"}}]}"), "channel-reasoning_content: true");
        Assert(ThinkLoopCore.HasReasoningChannel("{\"choices\":[{\"message\":{\"reasoning\":\"hmm\"}}]}"), "channel-reasoning: true");
        Assert(!ThinkLoopCore.HasReasoningChannel("let me think about it"), "channel-word-think: false");
        string thinkOpen = "<" + "think";
        string thinkLongOpen = "<" + "thinking";
        Assert(ThinkLoopCore.HasReasoningChannel(thinkOpen + "plan"), "channel-think-open: true");
        Assert(ThinkLoopCore.HasReasoningChannel(thinkLongOpen + "plan"), "channel-thinking-open: true");
    }

    private static void TestHasThinkMarker()
    {
        Assert(!ThinkLoopCore.HasThinkMarker(null), "marker-null: false");
        Assert(!ThinkLoopCore.HasThinkMarker("plain reply"), "marker-plain: false");
        Assert(!ThinkLoopCore.HasThinkMarker("let me think about it"), "marker-word-think: false");
        string thinkOpen2 = "<" + "think";
        string thinkLongOpen2 = "<" + "thinking";
        Assert(ThinkLoopCore.HasThinkMarker(thinkOpen2 + "plan"), "marker-think: true");
        Assert(ThinkLoopCore.HasThinkMarker("<THINK>plan"), "marker-think-upper: true");
        Assert(ThinkLoopCore.HasThinkMarker(thinkLongOpen2 + "plan"), "marker-thinking: true");
    }

    private static void TestBoostMaxTokens()
    {
        Assert(ThinkLoopCore.BoostMaxTokens(1024, 16384) == 4096, "boost-1024: 4096");
        Assert(ThinkLoopCore.BoostMaxTokens(2048, 16384) == 8192, "boost-2048: 8192");
        Assert(ThinkLoopCore.BoostMaxTokens(8192, 16384) == 16384, "boost-cap: 16384");
        Assert(ThinkLoopCore.BoostMaxTokens(40960, 16384) == 16384, "boost-over-cap: 16384");
        Assert(ThinkLoopCore.BoostMaxTokens(0, 16384) == 4, "boost-zero: 4");
        Assert(ThinkLoopCore.BoostMaxTokens(1, 16384) == 4, "boost-one: 4");
    }

    private static void TestNoActionDirective()
    {
        string d = ThinkLoopCore.NoActionDirective(2);
        Assert(d.Contains("2"), "directive-streak: contains streak");
        Assert(d.Contains("no action"), "directive-streak: says no action");
        Assert(d.Contains("compact act JSON"), "directive-streak: act-json contract");
        Assert(d.Contains("status"), "directive-streak: suggests status");
        Assert(ThinkLoopCore.NoActionDirective(0).Contains("0"), "directive-zero: contains streak");
    }

    private static void TestThresholdConst()
    {
        Assert(ThinkLoopCore.NoActionStreakThreshold == 2, "threshold: 2");
    }

    internal static int Run()
    {
        TestHasReasoningChannel();
        TestHasThinkMarker();
        TestBoostMaxTokens();
        TestNoActionDirective();
        TestThresholdConst();

        if (_failed > 0)
        {
            Console.WriteLine("thinkloopcore: " + _failed + " assertion(s) failed");
            return 1;
        }
        Console.WriteLine("thinkloopcore: all OK");
        return 0;
    }

    internal static void Main()
    {
        int rc = Run();
        if (rc != 0) Environment.Exit(rc);
    }
}
