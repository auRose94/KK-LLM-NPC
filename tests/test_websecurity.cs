// Tests for WebSecurityCore — the loopback WebUI's security primitives.
//
// Rose's ask (2026-12-14): adversarial unit tests around the key-handling
// surface — "I don't want people to use other people's API keys through
// unsanitized methods and functions while online." Each group maps to a real
// attack the wiring defends against:
//   IsLoopbackHost   → DNS rebinding (evil.com resolving to 127.0.0.1)
//   IsSensitiveKey   → secrets must be detectable by name, WITHOUT catching
//                      innocent config vocabulary (MaxTokens & friends)
//   RedactSecrets    → hostile endpoints echoing the Authorization header
//                      back into logged error bodies
//   SafeMemoryFileName → path traversal in the delete-one op
//   SameOrigin       → redirect pivots that would replay the Bearer key
//                      to another host
//
// Pure C# — compiles against src/WebSecurityCore.cs alone.
using System;
using KKLLMNPC;

static class WebSecurityTests
{
    static int _passed, _failed;

    static void Assert(bool cond, string name)
    {
        if (cond) { _passed++; Console.WriteLine("  PASS: " + name); }
        else { _failed++; Console.WriteLine("  FAIL: " + name); }
    }

    // ---- Host-header validation (DNS-rebinding guard) ----

    static void HostHeader()
    {
        Assert(WebSecurityCore.IsLoopbackHost("127.0.0.1:8338"), "host: 127.0.0.1:port accepted");
        Assert(WebSecurityCore.IsLoopbackHost("localhost:8338"), "host: localhost:port accepted");
        Assert(WebSecurityCore.IsLoopbackHost("127.0.0.1"), "host: bare 127.0.0.1 accepted");
        Assert(WebSecurityCore.IsLoopbackHost("LOCALHOST"), "host: case-insensitive");
        Assert(WebSecurityCore.IsLoopbackHost("  127.0.0.1:8338 "), "host: surrounding whitespace tolerated");
        // The rebinding itself:
        Assert(!WebSecurityCore.IsLoopbackHost("evil.com"), "host: attacker domain refused");
        Assert(!WebSecurityCore.IsLoopbackHost("evil.com:8338"), "host: attacker domain with port refused");
        Assert(!WebSecurityCore.IsLoopbackHost("127.0.0.1.evil.com"), "host: suffix trick refused");
        Assert(!WebSecurityCore.IsLoopbackHost("notlocalhost.com"), "host: lookalike refused");
        Assert(!WebSecurityCore.IsLoopbackHost("0.0.0.0:8338"), "host: wildcard bind name refused (never bound)");
        Assert(!WebSecurityCore.IsLoopbackHost("127.0.0.2:8338"), "host: other loopback alias refused (strict allowlist)");
        Assert(!WebSecurityCore.IsLoopbackHost("[::1]:8338"), "host: IPv6 literal refused (never bound)");
        Assert(!WebSecurityCore.IsLoopbackHost("127.0.0.1:abc"), "host: non-numeric port refused");
        Assert(!WebSecurityCore.IsLoopbackHost("127.0.0.1:"), "host: empty port refused");
        Assert(!WebSecurityCore.IsLoopbackHost(""), "host: empty refused");
        Assert(!WebSecurityCore.IsLoopbackHost(null), "host: null refused");
        Assert(!WebSecurityCore.IsLoopbackHost("   "), "host: whitespace-only refused");
    }

    // ---- Secret detection ----

    static void SensitiveKeys()
    {
        // The three real secret-bearing config ids:
        Assert(WebSecurityCore.IsSensitiveKey("LLM.ApiKey"), "sensitive: LLM.ApiKey");
        Assert(WebSecurityCore.IsSensitiveKey("VisionModel.ApiKey"), "sensitive: VisionModel.ApiKey");
        Assert(WebSecurityCore.IsSensitiveKey("Decision.ApiKey"), "sensitive: Decision.ApiKey");
        Assert(WebSecurityCore.IsSensitiveKey("ApiKey"), "sensitive: bare ApiKey");
        Assert(WebSecurityCore.IsSensitiveKey("General.Password"), "sensitive: password-shaped key");
        Assert(WebSecurityCore.IsSensitiveKey("X.ServerToken"), "sensitive: token-suffixed key");
        // The trap — innocent vocabulary must NOT be flagged, or the settings
        // list would mask (and the write path would refuse) ordinary knobs:
        Assert(!WebSecurityCore.IsSensitiveKey("LLM.MaxTokens"), "not sensitive: MaxTokens");
        Assert(!WebSecurityCore.IsSensitiveKey("LLM.Tokens"), "not sensitive: Tokens (plural)");
        Assert(!WebSecurityCore.IsSensitiveKey("LLM.TokenLimit"), "not sensitive: TokenLimit");
        Assert(!WebSecurityCore.IsSensitiveKey("LLM.Endpoint"), "not sensitive: Endpoint");
        Assert(!WebSecurityCore.IsSensitiveKey("LittleTreats.SwallowDestination"), "not sensitive: ordinary key");
        Assert(!WebSecurityCore.IsSensitiveKey(""), "not sensitive: empty");
        Assert(!WebSecurityCore.IsSensitiveKey(null), "not sensitive: null");
    }

    // ---- Masking + marker round-trip ----

    static void Masking()
    {
        Assert(WebSecurityCore.MaskValue("sk-1234567890") == WebSecurityCore.RedactionMarker, "mask: non-empty value becomes the marker");
        Assert(WebSecurityCore.MaskValue("") == "", "mask: empty stays empty");
        Assert(WebSecurityCore.MaskValue(null) == "", "mask: null stays empty");
        Assert(WebSecurityCore.IsRedactionMarker(WebSecurityCore.RedactionMarker), "marker: exact marker detected");
        Assert(!WebSecurityCore.IsRedactionMarker(WebSecurityCore.RedactionMarker + " "), "marker: trailing space is NOT the marker");
        Assert(!WebSecurityCore.IsRedactionMarker("<REDACTED>"), "marker: ordinal — case differs, not the marker");
        Assert(!WebSecurityCore.IsRedactionMarker(""), "marker: empty is not the marker");
        // The round-trip the settings UI would otherwise perform:
        Assert(WebSecurityCore.IsRedactionMarker(WebSecurityCore.MaskValue("real-key")), "round-trip: masked value is detected as the marker (write refused)");
    }

    // ---- Secret redaction in log/error text ----

    static void Redaction()
    {
        string key = "sk-1234567890abcdef";
        string out1 = WebSecurityCore.RedactSecrets("HTTP 401 — unauthorized: Bearer " + key + " rejected", key);
        Assert(out1.Contains(WebSecurityCore.RedactionMarker), "redact: the echoed key is replaced by the marker");
        Assert(!out1.Contains(key), "redact: the key itself is gone from the text");
        string out2 = WebSecurityCore.RedactSecrets(key + " and again " + key, key);
        Assert(out2.Split(new[] { WebSecurityCore.RedactionMarker }, StringSplitOptions.None).Length == 3, "redact: every occurrence is scrubbed");
        Assert(WebSecurityCore.RedactSecrets("nothing secret here", key) == "nothing secret here", "redact: text without the key is untouched");
        Assert(WebSecurityCore.RedactSecrets("SK-1234567890ABCDEF", key) == "SK-1234567890ABCDEF", "redact: ordinal — case differs, no scrub");
        Assert(WebSecurityCore.RedactSecrets("abc", "ab") == "abc", "redact: sub-minimum-length secret does not scrub (would hit ordinary words)");
        Assert(WebSecurityCore.RedactSecrets("text with key inside", null) == "text with key inside", "redact: null secret is a no-op");
        Assert(WebSecurityCore.RedactSecrets(null, key) == null, "redact: null text passes through");
        Assert(WebSecurityCore.RedactSecrets("", key) == "", "redact: empty text passes through");
    }

    // ---- Memory-file delete guard ----

    static void MemoryFileNames()
    {
        Assert(WebSecurityCore.SafeMemoryFileName("kira.json"), "memfile: plain name accepted");
        Assert(WebSecurityCore.SafeMemoryFileName("ab-cd_12.json"), "memfile: word chars accepted");
        Assert(!WebSecurityCore.SafeMemoryFileName("../../etc/passwd"), "memfile: traversal refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("a/b.json"), "memfile: slash refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("a\\b.json"), "memfile: backslash refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("..json"), "memfile: dot-dot refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("x.json.exe"), "memfile: non-.json extension refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("evil.exe"), "memfile: exe refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("sp ace.json"), "memfile: space refused");
        Assert(!WebSecurityCore.SafeMemoryFileName("nul\0.json"), "memfile: NUL byte refused");
        Assert(!WebSecurityCore.SafeMemoryFileName(""), "memfile: empty refused");
        Assert(!WebSecurityCore.SafeMemoryFileName(null), "memfile: null refused");
    }

    // ---- Redirect same-origin vetting ----

    static void SameOriginChecks()
    {
        const string Base = "http://127.0.0.1:8338/v1/chat/completions";
        // Allowed hops:
        Assert(WebSecurityCore.SameOrigin(Base, "/final") == "http://127.0.0.1:8338/final", "redirect: relative path stays same-origin");
        Assert(WebSecurityCore.SameOrigin(Base, "http://127.0.0.1:8338/other") == "http://127.0.0.1:8338/other", "redirect: absolute same host:port allowed");
        Assert(WebSecurityCore.SameOrigin(Base, "HTTP://127.0.0.1:8338/other") != null, "redirect: scheme case-insensitive");
        Assert(WebSecurityCore.SameOrigin("http://example.com/x", "http://example.com:80/y") != null, "redirect: default port equals unspecified port");
        Assert(WebSecurityCore.SameOrigin("http://example.com/x", "http://EXAMPLE.com/y") != null, "redirect: host case-insensitive");
        // Refused hops — every one of these is a potential key/content pivot:
        Assert(WebSecurityCore.SameOrigin(Base, "http://evil.com/x") == null, "redirect: cross-host refused");
        Assert(WebSecurityCore.SameOrigin(Base, "http://127.0.0.1:9999/x") == null, "redirect: cross-port refused");
        Assert(WebSecurityCore.SameOrigin(Base, "//evil.com/x") == null, "redirect: protocol-relative elsewhere refused");
        Assert(WebSecurityCore.SameOrigin(Base, "http://127.0.0.1:8338@evil.com/x") == null, "redirect: userinfo trick refused (real host is evil.com)");
        Assert(WebSecurityCore.SameOrigin(Base, "ftp://127.0.0.1:8338/x") == null, "redirect: non-http scheme refused");
        Assert(WebSecurityCore.SameOrigin(Base, "https://127.0.0.1:8338/x") == null, "redirect: scheme change refused");
        Assert(WebSecurityCore.SameOrigin(Base, "http://localhost:8338/x") == null, "redirect: host alias localhost vs 127.0.0.1 refused (strict)");
        // Garbage in, null out — never an exception:
        Assert(WebSecurityCore.SameOrigin(Base, "") == null, "redirect: empty location refused");
        Assert(WebSecurityCore.SameOrigin(Base, null) == null, "redirect: null location refused");
        Assert(WebSecurityCore.SameOrigin(Base, "http://[bad") == null, "redirect: malformed absolute URI refused");
        Assert(WebSecurityCore.SameOrigin("not a url", "/x") == null, "redirect: garbage base refused");
        Assert(WebSecurityCore.SameOrigin(null, "/x") == null, "redirect: null base refused");
        // A weird RELATIVE path is still same-origin by definition (the host
        // comes from the base) — that is safe, and must not throw:
        Assert(WebSecurityCore.SameOrigin(Base, "::::") == "http://127.0.0.1:8338/v1/chat/::::", "redirect: weird relative path stays same-origin");
    }

    static int RunAll()
    {
        Console.WriteLine("== WebSecurityCore Tests ==");
        HostHeader();
        SensitiveKeys();
        Masking();
        Redaction();
        MemoryFileNames();
        SameOriginChecks();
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