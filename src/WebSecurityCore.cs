// Written by @auRose94 (https://github.com/auRose94) under MIT license. See LICENSE.txt in this repo for details.
// WebSecurityCore — the loopback WebUI's security primitives, pure C# (unit-tested).
//
// Rose's ask (2026-12-14): "unit tests trying to break key systems... I don't
// want people to use other people's API keys through unsanitized methods and
// functions while online and using the mod." The WebUI binds 127.0.0.1 only,
// but loopback is not the same as trusted:
//
//  * DNS REBINDING — an attacker page can make evil.com resolve to
//    127.0.0.1, so the browser treats requests to it as SAME-ORIGIN and
//    CORS does not block reads. Every GET (including the config list, which
//    carries API keys) becomes readable. Defense: the Host header must be
//    loopback — a rebinding request sends Host: evil.com and is refused.
//  * BLIND CSRF — a cross-origin <form>/fetch CAN reach the listener (the
//    request goes out; only the response is blocked). A silent POST to
//    /api/config could point LLM.Endpoint at an attacker server, which then
//    receives every conversation plus the Bearer key. Defense: every POST
//    must carry the X-KK-UI header — scripts on other origins cannot set
//    custom headers without a CORS preflight, and none is allowed here.
//  * SECRET ECHO — server error bodies flow into logs (and the bug-report
//    log the WebUI serves); a hostile endpoint can echo the Authorization
//    header back. Defense: RedactSecrets scrubs the key we sent from any
//    error/retry text before it is logged.
//  * REDIRECT PIVOT — auto-redirect would replay a keyed request's
//    Authorization header to whichever host the server names. Defense:
//    SafeHttp follows redirects manually and SameOrigin vetoes any hop
//    that changes scheme, host or port.
//
// Everything here is pure System (no Unity/BepInEx) so tests can hammer it.
using System;

namespace KKLLMNPC
{
    internal static class WebSecurityCore
    {
        // ---- Host-header validation (DNS-rebinding guard) ----

        // Accepts ONLY the loopback names the listener actually binds:
        // "127.0.0.1" / "localhost", with or without a port. Everything
        // else — attacker-controlled Hosts (rebinding), IPv6 literals
        // (never bound), malformed ports — is refused.
        public static bool IsLoopbackHost(string hostHeader)
        {
            if (string.IsNullOrEmpty(hostHeader)) return false;
            string h = hostHeader.Trim().ToLowerInvariant();
            if (h.Length == 0) return false;
            if (h.StartsWith("[", StringComparison.Ordinal)) return false;
            string host = h;
            string port = null;
            int colon = h.IndexOf(':');
            if (colon >= 0)
            {
                host = h.Substring(0, colon);
                port = h.Substring(colon + 1);
            }
            if (port != null)
            {
                if (port.Length == 0) return false;
                foreach (char c in port)
                    if (c < '0' || c > '9') return false;
            }
            return host == "127.0.0.1" || host == "localhost";
        }

        // ---- Secret detection + redaction ----

        public const string RedactionMarker = "<redacted>";
        // A "secret" shorter than this would scrub ordinary words out of
        // error text; real API keys/tokens are never this short.
        public const int MinSecretChars = 4;

        // Deliberately NARROW: secret-shaped substrings only. The trap is
        // innocent vocabulary — "MaxTokens"/"TokenLimit"/"Tokens" are NOT
        // secrets (EndsWith("token") misses the plural), while ApiKey/
        // password/secret-suffixed keys are. Accepts a bare key name or a
        // full "Section.Key" id.
        public static bool IsSensitiveKey(string sectionOrKey)
        {
            if (string.IsNullOrEmpty(sectionOrKey)) return false;
            string k = sectionOrKey.ToLowerInvariant();
            if (k.Contains("apikey") || k.Contains("api_key")) return true;
            if (k.Contains("password") || k.Contains("passwd") || k.Contains("secret")) return true;
            if (k.EndsWith("token", StringComparison.Ordinal)) return true;
            return false;
        }

        // The value shown in place of a secret over HTTP (settings list).
        public static string MaskValue(string raw)
        {
            return string.IsNullOrEmpty(raw) ? "" : RedactionMarker;
        }

        // True when a submitted value is exactly the marker — the settings
        // UI round-trips what it displays, so writing the marker back would
        // ERASE the real secret. Callers refuse it instead.
        public static bool IsRedactionMarker(string value)
        {
            return string.Equals(value, RedactionMarker, StringComparison.Ordinal);
        }

        // Scrub every occurrence of a secret from log/error text. Ordinal
        // (keys are case-sensitive); no-op for null/empty/short secrets.
        public static string RedactSecrets(string text, string secret)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret)) return text;
            if (secret.Length < MinSecretChars) return text;
            if (text.IndexOf(secret, StringComparison.Ordinal) < 0) return text;
            return text.Replace(secret, RedactionMarker);
        }

        // ---- Memory-file delete guard (moved out of WebUI so it is testable) ----

        // Only safe names, no traversal: no separators, no "..", .json only,
        // word characters only.
        public static bool SafeMemoryFileName(string f)
        {
            if (string.IsNullOrEmpty(f)) return false;
            if (f.IndexOf('/', StringComparison.Ordinal) >= 0 || f.IndexOf('\\', StringComparison.Ordinal) >= 0) return false;
            if (f.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            if (!f.EndsWith(".json", StringComparison.Ordinal)) return false;
            foreach (char c in f)
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) return false;
            return true;
        }

        // ---- Redirect safety ----

        // Resolve a redirect Location against the current URL and return the
        // target ONLY when it is same-origin (same scheme, host, effective
        // port); anything else — cross-host, cross-port, scheme change,
        // protocol-relative to elsewhere, userinfo trickery, garbage — is
        // null and the caller refuses the hop. This is what keeps a keyed
        // request's Authorization header from ever being replayed to another
        // host. Returns the absolute target URI or null.
        public static string SameOrigin(string baseUrl, string location)
        {
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(location)) return null;
            Uri baseUri;
            try { baseUri = new Uri(baseUrl.Trim()); }
            catch (Exception) { return null; }
            if (!baseUri.IsAbsoluteUri) return null;
            Uri locUri;
            try { locUri = new Uri(baseUri, location.Trim()); }
            catch (Exception) { return null; }
            if (!locUri.IsAbsoluteUri) return null;
            string scheme = locUri.Scheme ?? "";
            if ((scheme != "http" && scheme != "https") ||
                !string.Equals(scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)) return null;
            // Strict host equality: "localhost" is NOT silently accepted as
            // an alias of "127.0.0.1" — an alias switch is exactly the kind
            // of hop that should be refused and re-configured deliberately.
            if (!string.Equals(locUri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)) return null;
            // Uri.Port resolves defaults (80/443), so this compares
            // effective ports: :80 vs unspecified are the same origin.
            if (locUri.Port != baseUri.Port) return null;
            return locUri.AbsoluteUri;
        }
    }
}