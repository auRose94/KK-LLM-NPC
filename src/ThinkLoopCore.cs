// ThinkLoopCore — pure helpers for the "model gets lost in thought" loop handling
// in the act-mode LLM loop.
//
// Three behaviors live here so they can be unit-tested standalone:
//   1. HasReasoningChannel — detect a raw response that carries hidden reasoning
//      (any reasoning channel: "reasoning_content", the "reasoning" message
//      field, or think-block markers). The think-only max_tokens boost used to
//      fire only on the literal "reasoning_content" substring, so models that
//      emit their CoT through another channel burned their whole token budget
//      with no action ever landing.
//   2. BoostMaxTokens — the think-only boost's token math (re-post with the
//      budget QUADRUPLED, capped).
//   3. NoActionDirective — the "must act now" instruction appended after N
//      consecutive no-action replies (empty / prose / reasoning-only with no
//      recoverable act), so a stuck model stops looping on the same
//      perception.
//
// Deliberately dependency-free (no Unity, no BepInEx) for the headless suite.

using System;

namespace KKLLMNPC
{
    internal static class ThinkLoopCore
    {
        // Consecutive no-action turns (empty / prose / reasoning-only with no
        // recoverable act) before the stuck-loop directive kicks in.
        public const int NoActionStreakThreshold = 2;

        // Marker hygiene: the raw reasoning markers must never appear contiguous
        // in this file (same rule as ModelFamilies) — assemble from fragments.
        private const string TkOpen = "<" + "think";
        private const string TgOpen = "<" + "thinking";

        // True when the raw response carries hidden reasoning through ANY known
        // channel: the Ollama/LM Studio "reasoning_content" field, the OpenAI
        // "reasoning" message field, or a think-block opener.
        public static bool HasReasoningChannel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            if (raw.IndexOf("reasoning_content", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (raw.IndexOf("\"reasoning\"", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return HasThinkMarker(raw);
        }

        // True when the string carries a think-block opener ("<think" or
        // "<thinking", case-insensitive).
        public static bool HasThinkMarker(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return s.IndexOf(TkOpen, StringComparison.OrdinalIgnoreCase) >= 0
                || s.IndexOf(TgOpen, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Think-only boost: the current budget quadrupled, capped at hardCap.
        public static int BoostMaxTokens(int curTok, int hardCap)
        {
            if (curTok < 1) curTok = 1;
            int next = curTok * 4;
            if (next > hardCap) next = hardCap;
            return next;
        }

        // The "must act now" directive for a given no-action streak length.
        public static string NoActionDirective(int streak)
        {
            return "Your last " + streak + " replies produced no action. Choose ONE immediate action now (status, look_around, or go_to a nearby object) and reply with ONLY the compact act JSON.";
        }
    }
}
