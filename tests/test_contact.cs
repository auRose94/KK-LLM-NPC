// Unit tests for ContactCore — the honest physical-contact decision behind the
// 'touch' perception field. The regression it pins (Rose's field report
// 2026-11-21): the swallow system rides PenetrationTech ("victim as a large
// penis"), so a body that had just EATEN someone read IsPenetrated()==true and
// 'touch' reported "being_penetrated" — the model believed it was having sex
// with its meal. The decision must name vore vore, FIRST, and reserve sex
// vocabulary for non-meal penetrations.
// Run via run_tests.sh (suite "contact").
using System;
using KKLLMNPC;

internal static class TestContact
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

    private static void Has(string got, string needle, string what)
    {
        if (got == null || !got.Contains(needle))
        {
            _failed++;
            Console.WriteLine("FAIL " + what + ": '" + got + "' lacks '" + needle + "'");
        }
    }

    public static void Main()
    {
        // ---- THE regression: just ate someone (guest present, the labeled insert
        // registered in _pen) must NEVER read as sex ----
        string ate = ContactCore.ContactPhrase(false, false, false, true, true, false, false);
        Has(ate, "carrying_a_guest", "ate someone → guest, not penetrated");
        Has(ate, "VORE INSERT", "ate someone → insert named vore");
        Has(ate, "NOT sex", "ate someone → explicitly not sex");
        True(!ate.Contains("being_penetrated"), "ate someone → NO 'being_penetrated' anywhere");
        // every mention of sex in the phrase must be the disclaimer ("NOT sex")
        bool bareSex = false;
        for (int i = ate.IndexOf("sex", StringComparison.Ordinal); i >= 0 && i >= 4; i = ate.IndexOf("sex", i + 1, StringComparison.Ordinal))
            if (!ate.Substring(i - 4, 4).Equals("NOT ", StringComparison.Ordinal)) bareSex = true;
        True(!bareSex, "ate someone → every 'sex' mention is the NOT-sex disclaimer");

        // Guest WITHOUT the insert visible yet (still pulling in / text not ready)
        string guest = ContactCore.ContactPhrase(false, false, false, true, false, false, false);
        Has(guest, "carrying_a_guest", "guest alone → carrying_a_guest");
        Has(guest, "vore", "guest alone → labeled vore");
        True(!guest.Contains("being_penetrated"), "guest alone → no sex phrase");

        // The insert visible BEFORE the belly text (timing window)
        string sliding = ContactCore.ContactPhrase(false, false, false, false, true, false, false);
        Has(sliding, "vore_insert_sliding", "insert-only → vore_insert_sliding");
        Has(sliding, "NOT sex", "insert-only → explicitly not sex");
        True(!sliding.Contains("being_penetrated"), "insert-only → no sex phrase");

        // ---- real sex still reads as real sex ----
        Eq("being_penetrated",
            ContactCore.ContactPhrase(false, true, false, false, false, false, false),
            "real penetration alone → being_penetrated");
        Eq("penetrating_something",
            ContactCore.ContactPhrase(false, false, true, false, false, false, false),
            "real dick-inside alone → penetrating_something");

        // Real sex COEXISTING with a swallowed guest: the sex phrase wins (it's the
        // interactive one) but must not credit the guest as the partner.
        string both = ContactCore.ContactPhrase(false, true, false, true, true, false, false);
        Has(both, "being_penetrated", "sex + guest → still being_penetrated");
        Has(both, "NOT the partner", "sex + guest → guest disclaimed");
        string bothTop = ContactCore.ContactPhrase(false, false, true, true, false, false, false);
        Has(bothTop, "penetrating_something", "topping + guest → still penetrating_something");
        Has(bothTop, "NOT involved", "topping + guest → guest disclaimed");

        // ---- victim side ----
        Eq("inside_a_stomach",
            ContactCore.ContactPhrase(true, false, false, false, false, false, false),
            "swallowed → inside_a_stomach");
        // Being the meal outranks everything, even a (nonsense) sex flag.
        Eq("inside_a_stomach",
            ContactCore.ContactPhrase(true, true, true, true, true, false, true),
            "swallowed outranks all flags");

        // Victim-as-shaft: our body registered as the meal's penetrator inside the
        // eater (pre-Swallowed-flag window) — meal machinery, never our dick.
        string shaft = ContactCore.ContactPhrase(false, false, false, false, false, true, false);
        Has(shaft, "meal_machinery", "victim-as-shaft → meal_machinery");
        Has(shaft, "NOT sex", "victim-as-shaft → explicitly not sex");
        True(!shaft.Contains("penetrating_something"), "victim-as-shaft → no sex phrase");

        // ---- plain states unchanged ----
        Eq("mounted_in_station",
            ContactCore.ContactPhrase(false, false, false, false, false, false, true),
            "station alone → mounted_in_station");
        Eq(ContactCore.TouchNone,
            ContactCore.ContactPhrase(false, false, false, false, false, false, false),
            "nothing → none");
        Eq("none — nothing is touching you", ContactCore.TouchNone, "TouchNone wording");

        // ---- label recognizers (the two prefixes that separate meal from lover) ----
        True(ContactCore.IsVoreInsertName("vore-insert:Yara"), "insert label recognized");
        True(ContactCore.IsVoreInsertName("vore-insert:someone with spaces"), "insert label with spaces");
        True(!ContactCore.IsVoreInsertName("KDEFuta-model penis"), "real shaft model NOT an insert");
        True(!ContactCore.IsVoreInsertName(null), "null name not an insert");
        True(!ContactCore.IsVoreInsertName("vore"), "bare 'vore' is not the insert label");

        True(ContactCore.IsVorePenGoName("vore:Yara"), "virtual pen go-name recognized");
        True(ContactCore.IsVorePenGoName("vore:Bobbie"), "virtual pen go-name other meal");
        True(!ContactCore.IsVorePenGoName("vore-insert:Yara"), "insert ENTRY name is not a go-name");
        True(!ContactCore.IsVorePenGoName("Penis_A"), "ordinary go-name not a virtual pen");
        True(!ContactCore.IsVorePenGoName(null), "null go-name");

        // ---- the penetration dwell grace (2026-12-14, Rose's field report): the
        // game's magnetic auto-insert snaps a shaft into a hole for a split second
        // when two bodies stand too close. Imperfect controls — NOT sex: a
        // penetration only carries sex semantics once it has DWELLED through the
        // [Sex] PenGraceSec window. (Body.cs applies this to BOTH directions and
        // to every perception read; the decision itself is pure, pinned here.)
        True(!ContactCore.PenGracePassed(10f, 10.2f, 2f), "0.2s magnetic snap — inside grace, does not count");
        True(!ContactCore.PenGracePassed(10f, 11.9f, 2f), "1.9s still inside grace — does not count");
        True(ContactCore.PenGracePassed(10f, 12f, 2f), "exactly at the window — counts");
        True(ContactCore.PenGracePassed(10f, 15f, 2f), "sustained contact — counts");
        // A snap-then-hold sequence (the real field-report shape): the entry and
        // the first tick are inside grace, the later tick flips it.
        bool countedEarly = ContactCore.PenGracePassed(100f, 100.3f, 2f);
        bool countedLate = ContactCore.PenGracePassed(100f, 102.5f, 2f);
        True(!countedEarly && countedLate, "snap-then-hold: inside grace early, past it late");
        // grace 0 = the old first-frame behavior; unknown firstT never stalls.
        True(ContactCore.PenGracePassed(100f, 100.001f, 0f), "grace 0 disables the grace (old behavior)");
        True(ContactCore.PenGracePassed(0f, 10.2f, 2f), "unknown firstT treated as passed");
        True(ContactCore.PenGracePassed(-1e9f, 10.2f, 2f), "sentinel firstT treated as passed");

        // ---- the leaked-contact sweep (2026-12-14, Rose's second playtest
        // report): the game drops some contacts WITHOUT the exit tick, so the
        // entry leaks and the agent stays "stuck being penetrated". The sweep
        // resolves stale entries through this pure function and mirrors the
        // live pull-out branch for each fate. ----
        float stale = ContactCore.StalePenAfterSec;
        True(ContactCore.ResolveStaleContact(100f, 100f + stale - 0.1f, false, 100f + stale - 0.05f, 2f) == ContactCore.PenFate.Active,
            "recent tick — Active (leave it alone)");
        True(ContactCore.ResolveStaleContact(100f, 100f, false, 100f + stale + 0.1f, 2f) == ContactCore.PenFate.BriefContact,
            "stale, never passed grace — BriefContact (log only, no sex semantics)");
        True(ContactCore.ResolveStaleContact(100f, 100f, true, 100f + stale + 0.1f, 2f) == ContactCore.PenFate.Withdrew,
            "stale, grace FIRED — Withdrew (full withdrawal: hook + event)");
        True(ContactCore.ResolveStaleContact(100f, 100f + 3f, false, 100f + 3f + stale + 0.1f, 2f) == ContactCore.PenFate.Withdrew,
            "stale, dwelled past grace but the latch never flipped — Withdrew (re-checks dwell at lastT)");
        True(ContactCore.ResolveStaleContact(100f, 100f + 0.2f, false, 100f + 0.2f + stale + 0.1f, 2f) == ContactCore.PenFate.BriefContact,
            "stale 0.2s dwell under a 2s grace — BriefContact");
        True(ContactCore.ResolveStaleContact(100f, 100f, false, 100f + stale + 0.1f, 0f) == ContactCore.PenFate.Withdrew,
            "grace disabled (0) — any stale contact resolves as Withdrew (old behavior)");
        True(ContactCore.ResolveStaleContact(0f, 100f, false, 100f + stale + 0.1f, 2f) == ContactCore.PenFate.Withdrew,
            "unknown firstT — Withdrew (never stalls, same bargain as PenGracePassed)");

        if (_failed == 0) Console.WriteLine("test_contact: all OK");
        else Console.WriteLine("test_contact: " + _failed + " failure(s)");
        Environment.Exit(_failed);
    }
}
