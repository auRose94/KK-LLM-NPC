// Written by @auRose94 (https://github.com/auRose94) under MIT license. See LICENSE.txt in this repo for details.
// SwallowLogic — the pure (no-Unity, no-NetStack) core of the swallow-vore feature:
// the trigger rule, the phase/scale math of a conversion, and the genes fingerprint
// formatting. Kept free of game types so tests/test_swallow.cs can compile it alone;
// src/Swallow.cs holds the runtime manager around it.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KKLLMNPC
{
    // WHERE a swallow takes its victim in (config [LittleTreats] SwallowDestination,
    // F7 hotkey cycles it, WebUI settings toggle it). OFF is the default and the
    // point: with OFF no swallow trigger arms at all — a grabbed kobold released
    // near a head (or the player's own look-up drop) just drops like normal, so a
    // PrecisionGrabber bump can never start a digestion by accident. Picking a hole
    // aims the entry at that hole and names it in every narration. Lives in the
    // PURE file so the swallow test suite can compile it.
    public enum SwallowDestination
    {
        Off = 0,
        Mouth = 1,
        Anal = 2,
        Pussy = 3,
        Nipple = 4,
        Dick = 5,    // urethral entry — the eater's own groin (cock vore)
    }

    // What a consumed kobold becomes at the end of the digestion (config
    // [LittleTreats] SwallowEffect, cycled by the player's F8, overridable
    // per-agent by `vore_mode`). The swallow/digest experience is identical for
    // every mode; only the completion differs. In the PURE file — the fate
    // parser/labels are unit-tested.
    public enum SwallowEffect
    {
        Egg = 0,     // an egg pops out at the player's feet (replantable → rebirth)
        BellyEgg = 1, // 'Egg' reagent + the victim's genes ride in the player's belly;
                     // sit on a nest to lay (vanilla oviposition flow) — the person is in THAT egg
        Grow = 2,    // no egg — the player absorbs them: bigger, stronger and/or curvier
        Destroy = 3, // no egg — they are simply gone
        Milk = 4,    // churn phase 2 (2026-11-16): they slowly convert into Milk reagent
                     // in the eater's belly — drinkable, milkable, spillable fluid that
                     // used to be a person (their genes ride it)
        Cum = 5,     // the same churn, ending as Cum reagent
        MilkHeld = 6, // held variant (2026-11-16, Rose's ghost-milk): the churn settles
                      // as a CHARGED warmth — released only when the holder is MILKED;
                      // the spray carries them (genes + memories) into whatever receives it
        CumHeld = 7,  // the held load: released only when the holder CUMS — the load
                      // carries them into whatever (or whoever) receives it
        Endo = 8,    // NON-FATAL HOLD (2026-11-18, RimVore-2 parity — the Hold goal):
                     // temporary storage, nothing more. The prey stays INTACT and
                     // unharmed the whole session — no conversion, no reagent, no
                     // damage — and walks out gently at the end (or the pred lets
                     // them out early). The bulge is the only souvenir.
    }

    internal static class SwallowLogic
    {
        // Camera-forward.y above this counts as "looking up" for the swallow trigger.
        // Default is deliberately steep — asin(0.94) ≈ 70°+, close to max up — so a
        // casual drop can never eat someone by accident. Config-tunable
        // ([LittleTreats] SwallowLookUpDot; 0.97 ≈ 76°, 0.87 ≈ 60°).
        internal const float DefaultLookUpDot = 0.94f;

        internal const float PullSeconds = 2.2f;
        internal const float SettleSeconds = 6f;
        internal const float ScalePullEnd = 0.3f;   // scale after the swallow-in
        internal const float ScaleDigestEnd = 0.22f;
        internal const float ScaleSettleEnd = 0.02f;

        // The gesture rule: enabled + actually looking up + the thing in hand is a
        // person. Player victims are filtered by the caller's grief guard.
        public static bool ShouldTrigger(bool enabled, float cameraForwardY, float lookUpDot,
            bool victimIsPerson)
        {
            if (!enabled || !victimIsPerson) return false;
            return IsLookUp(cameraForwardY, lookUpDot);
        }

        public static bool IsLookUp(float cameraForwardY, float threshold)
        {
            return cameraForwardY >= threshold;
        }

        // Phase of a swallow: 0 = pull, 1 = digest, 2 = settle, -1 = done.
        public static int PhaseFor(float pull, float digest, float settle, float seconds)
        {
            if (seconds < pull) return 0;
            if (seconds < pull + digest) return 1;
            if (seconds < pull + digest + settle) return 2;
            return -1;
        }

        // 0..1 progress inside the current phase (-1 → 1).
        public static float PhaseT(float pull, float digest, float settle, float seconds)
        {
            if (seconds < pull) return pull <= 0f ? 1f : seconds / pull;
            if (seconds < pull + digest) return digest <= 0f ? 1f : (seconds - pull) / digest;
            if (seconds < pull + digest + settle) return settle <= 0f ? 1f : (seconds - pull - digest) / settle;
            return 1f;
        }

        // Victim scale through the phases: full → compact → gone.
        public static float ScaleFor(int phase, float phaseT)
        {
            switch (phase)
            {
                case 0: return Lerp(1f, ScalePullEnd, Smooth01(phaseT));
                case 1: return Lerp(ScalePullEnd, ScaleDigestEnd, Smooth01(phaseT));
                case 2: return Lerp(ScaleDigestEnd, ScaleSettleEnd, Smooth01(phaseT));
                default: return ScaleSettleEnd;
            }
        }

        public static float Lerp(float a, float b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return a + (b - a) * t;
        }

        public static float Smooth01(float x)
        {
            if (x < 0f) x = 0f;
            if (x > 1f) x = 1f;
            return x * x * (3f - 2f * x);
        }

        // Digest progress milestones (0..1 fractions of the digest phase) that get
        // narrated to the swallowed NPC, plus their indexes. One-shot per mark.
        internal static readonly float[] DigestMarks = { 0.33f, 0.66f, 0.92f };
        internal const int MarkChurn = 0;
        internal const int MarkKnead = 1;
        internal const int MarkEggForming = 2;

        // Smallest mark index the progress has crossed but we haven't narrated yet
        // (marks before `lastNarrated` are already told); -1 when nothing new.
        public static int MilestoneFor(float digestT, int lastNarrated)
        {
            for (int i = lastNarrated + 1; i < DigestMarks.Length; i++)
                if (digestT >= DigestMarks[i]) return i;
            return -1;
        }

        // ---- digest-abort chat commands ----
        public static readonly string[] AbortCommands =
        {
            "swallowabort", "abortswallow", "swallowstop", "stopswallow",
            "abortdigest", "stopdigest", "coughup", "spitout", "regurgitate", "vomitup",
        };

        // Letters-only lowercase normalization: "Swallow abort!" and "swallow_abort"
        // both become "swallowabort", so the player can type the words naturally.
        public static string NormalizeLetters(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in s)
                if (char.IsLetter(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        public static bool MatchesAny(string normalized, string[] words)
        {
            if (string.IsNullOrEmpty(normalized) || words == null) return false;
            foreach (string w in words)
                if (w != null && normalized == w) return true;
            return false;
        }

        // ---- force-feed placement ----
        internal const float HeadAboveTolerance = 0.15f;

        // "Dropped on top of another's head": the victim must be at/above the
        // receiver's head bone (a shove from below isn't a face-shove).
        public static bool IsOnOrAboveHead(float victimY, float headY)
        {
            return victimY >= headY - HeadAboveTolerance;
        }

        // ---- south-vore landing tiers (2026-12-14, Rose's field report) ----
        // A CROUCHED fall is intent: holding crouch through the descent aims the
        // landing, so it always lands the swallow. A bare hard landing is the
        // ACCIDENT tier: the game's jostle physics (grabbed, flung, dropped)
        // produces real fall velocities with zero intent, and with the accident
        // tier live it accidentally ate two kobolds in one session. The accident
        // tier only runs when [LittleTreats] SwallowSouthAccidents is ON.
        public static bool SouthLandingAllowed(bool intent, bool accidentsEnabled)
        {
            return intent || accidentsEnabled;
        }

        // ---- Grow-mode sex genes ----
        // What absorbing a body does to the eater's curves and groin, computed from
        // the two bodies' numbers (no game types — src/Swallow.cs maps these onto
        // KoboldGenes). dickEquip != 0 means the body has a dick equipped (the game's
        // 1-based penis-database ID; 0 = none). Rules mirror the size/strength takes:
        //   breasts: eater's breastSize += victim's × frac (a flat meal adds nothing)
        //   an eater that ALREADY has a dick grows it by the victim's × frac (length
        //            and thickness together)
        //   a dickless eater that ate a dick-having victim GAINS that groin wholesale —
        //            equip id plus the victim's dick/ball sizes copied, not sampled
        //            (10% of a dick is invisible; absorbing it means owning it)
        // Null = nothing changed and the caller has no sex genes to apply.
        public sealed class GrowSexResult
        {
            public bool BreastsGrew;
            public bool DickGrew;         // eater's existing dick got bigger
            public bool DickGained;       // dickless eater took the victim's groin wholesale
            public float BreastSize;      // new breastSize (BreastsGrew)
            public float DickSize;        // new dickSize (DickGrew/DickGained)
            public float DickThickness;   // new dickThickness (DickGrew/DickGained)
            public float BallSize;        // new ballSize (DickGained — comes with the groin)
            public short DickEquip;       // new dickEquip (DickGained)
        }

        public static GrowSexResult GrowSexGenes(
            short eaterDickEquip, float eaterBreastSize, float eaterDickSize, float eaterDickThickness,
            short vicDickEquip, float vicBreastSize, float vicDickSize, float vicDickThickness,
            float vicBallSize, float frac)
        {
            if (frac < 0f) frac = 0f;
            if (frac > 1f) frac = 1f;
            var r = new GrowSexResult();
            if (vicBreastSize > 0f && frac > 0f)
            {
                r.BreastsGrew = true;
                r.BreastSize = eaterBreastSize + vicBreastSize * frac;
            }
            if (vicDickEquip != 0)
            {
                if (eaterDickEquip == 0)
                {
                    r.DickGained = true;
                    r.DickEquip = vicDickEquip;
                    r.DickSize = vicDickSize > 0f ? vicDickSize : 0f;
                    r.DickThickness = vicDickThickness > 0f ? vicDickThickness : 0f;
                    r.BallSize = vicBallSize > 0f ? vicBallSize : 0f;
                }
                else if (vicDickSize > 0f && frac > 0f)
                {
                    r.DickGrew = true;
                    r.DickSize = eaterDickSize + vicDickSize * frac;
                    r.DickThickness = eaterDickThickness + vicDickThickness * frac;
                }
            }
            return r.BreastsGrew || r.DickGrew || r.DickGained ? r : null;
        }

        // Stable string of a genes object's numbers, in a fixed field order — the
        // fingerprint the rebirth registry matches on. Floats must already be
        // normalized (half-precision round-tripped) or the serialization drift breaks
        // the match; the game-typed wrapper in src/Swallow.cs does that.
        // The button-mode the END key toggles between (see feature/decision-model-poc
        // vore redesign): what pressing INSERT as the LOCAL PLAYER does. OFF = no
        // button consumption (the safe default — the release/gesture path is gone, so
        // nothing swallows unless a button is pressed); SELF = the held person you are
        // looking at within InsertRange is teleported into YOUR mouth; FORCE = the held
        // person is teleported into the mouth of the nearest other live non-player
        // kobold within InsertRange. Kept pure so the mode toggle is unit-tested.
        public enum SwallowSwellMode
        {
            Off = 0,
            Self = 1,
            Force = 2,
        }

        // How far away the held target must be for INSERT to work (meters). The player
        // asked to be able to drop someone "from the sky" rather than bumping heads:
        // close enough to see the face, far enough that a PrecisionGrabber nudge is
        // never mistaken for a decision. InsertRangeMin is a hard inner bound and
        // InsertRangeMax the hard outer bound.
        internal const float DefaultInsertRangeMin = 0.5f;
        internal const float DefaultInsertRangeMax = 4.0f;

        // INSERT distance gate: is `dist` metres away from the target within the
        // (min,max) window that makes a deliberate button-press? Squared maths lets the
        // caller compare against a magnitude they already have cheaply.
        public static bool InsertInRange(float dist, float min, float max)
        {
            return dist >= min && dist <= max;
        }

        public static bool InsertInRangeSq(float distSq, float minSq, float maxSq)
        {
            return distSq >= minSq && distSq <= maxSq;
        }

        public static SwallowSwellMode NextSwallowSwellMode(SwallowSwellMode m)
        {
            switch (m)
            {
                case SwallowSwellMode.Off: return SwallowSwellMode.Self;
                case SwallowSwellMode.Self: return SwallowSwellMode.Force;
                default: return SwallowSwellMode.Off;
            }
        }

        public static string SwallowSwellModeLabel(SwallowSwellMode m)
        {
            switch (m)
            {
                case SwallowSwellMode.Self: return "SELF";
                case SwallowSwellMode.Force: return "FORCE";
                default: return "OFF";
            }
        }

        // Parse a mode word (used by the vore_status / chat surface so the player can
        // see + name the mode): self | force | off.
        public static SwallowSwellMode ParseSwellMode(string word)
        {
            if (string.IsNullOrEmpty(word)) return SwallowSwellMode.Off;
            word = NormalizeLetters(word);
            switch (word)
            {
                case "self": case "self-insert": case "selfeat": case "me":
                    return SwallowSwellMode.Self;
                case "force": case "forcefeed": case "force-feeding":
                    return SwallowSwellMode.Force;
                default: return SwallowSwellMode.Off;
            }
        }

        public static string FingerprintFromNumbers(float[] floats, byte[] bytes, int dickEquip)
        {
            if (floats == null || bytes == null) return null;
            var parts = new List<string>();
            foreach (float f in floats)
                parts.Add(f.ToString("0.####", CultureInfo.InvariantCulture));
            foreach (byte b in bytes)
                parts.Add(b.ToString(CultureInfo.InvariantCulture));
            parts.Add(dickEquip.ToString(CultureInfo.InvariantCulture));
            return string.Join("_", parts.ToArray());
        }

        // ------------------------------------------------------------------
        // Destination picker (config enum SwallowDestination): the F7/WebUI cycle
        // order, the human label, and the entry phrase per hole. Pure.
        // ------------------------------------------------------------------
        // Cycle: off -> mouth -> anal -> pussy -> dick -> nipple -> off.
        public static SwallowDestination NextDestination(SwallowDestination d)
        {
            switch (d)
            {
                case SwallowDestination.Off: return SwallowDestination.Mouth;
                case SwallowDestination.Mouth: return SwallowDestination.Anal;
                case SwallowDestination.Anal: return SwallowDestination.Pussy;
                case SwallowDestination.Pussy: return SwallowDestination.Dick;
                case SwallowDestination.Dick: return SwallowDestination.Nipple;
                default: return SwallowDestination.Off;
            }
        }

        public static string DestinationLabel(SwallowDestination d)
        {
            switch (d)
            {
                case SwallowDestination.Mouth: return "MOUTH";
                case SwallowDestination.Anal: return "ANAL";
                case SwallowDestination.Pussy: return "PUSSY";
                case SwallowDestination.Nipple: return "NIPPLE";
                case SwallowDestination.Dick: return "DICK";
                default: return "OFF";
            }
        }

        // REGROW GATE (player-regrowth-by-egg, v1.8.0): the consent + framing
        // checks specific to `regrow_player` — vore armed by the operator, the
        // agent-eats-player act enabled, and the player's own SwallowDestination
        // set to anything usable (v1.9.1 loosening, Rose: "the game's original
        // feature supersedes the mod" — male pregnancy routes eggs anally, so
        // anal etc. are all valid; only OFF does nothing and MOUTH is excluded
        // from the egg ritual by design). The destination is the player's
        // consent setting — the agent can never override it. Null = pass.
        // Pure + unit-tested.
        public static string RegrowGate(bool masterOn, bool agentEat, SwallowDestination dest)
        {
            if (!masterOn) return "vore is disabled by the operator ([LittleTreats] SwallowEnabled) — regrow_player needs it armed";
            if (!agentEat) return "regrow_player needs the agent-eats-player act enabled ([LittleTreats] SwallowAgentEat)";
            if (dest == SwallowDestination.Mouth)
                return "the regrow ritual skips the mouth (conversion eggs don't route that way) — the player's SwallowDestination is "
                    + DestinationLabel(dest) + "; theirs to choose";
            if (dest == SwallowDestination.Off)
                return "the player's SwallowDestination is off — nothing goes in anywhere; it is THEIR setting to change";
            return null;
        }

        // How a body "goes in" through each destination — the pull narration uses it.
        public static string EntryVerb(SwallowDestination d)
        {
            switch (d)
            {
                case SwallowDestination.Anal: return "pulled into their rear — taken in through the ass";
                case SwallowDestination.Pussy: return "drawn into their body — taken in through the pussy (unbirth)";
                case SwallowDestination.Nipple: return "drawn into their breast — taken in through the nipple";
                case SwallowDestination.Dick: return "drawn into their groin — taken in through the cock (urethra)";
                default: return "swallowed whole";
            }
        }

        // Where the victim RIDEs inside the eater — "stomach" only for a mouth entry.
        // Every other hole holds them deep inside the body; saying "stomach" there
        // confused the models ("a meal in my stomach" for an unbirth). Pure.
        public static string InsideNoun(SwallowDestination d)
        {
            return d == SwallowDestination.Mouth ? "stomach" : "body";
        }

        // ------------------------------------------------------------------
        // FATE mode (enum SwallowEffect) — the F8/WebUI cycle + labels, and the
        // per-agent word parsers for `vore_target` / `vore_mode`. Pure.
        // ------------------------------------------------------------------
        // Cycle: egg -> bellyegg -> grow -> destroy -> milk -> cum -> heldmilk -> heldcum -> egg.
        public static SwallowEffect NextEffect(SwallowEffect m)
        {
            switch (m)
            {
                case SwallowEffect.Egg: return SwallowEffect.BellyEgg;
                case SwallowEffect.BellyEgg: return SwallowEffect.Grow;
                case SwallowEffect.Grow: return SwallowEffect.Destroy;
                case SwallowEffect.Destroy: return SwallowEffect.Milk;
                case SwallowEffect.Milk: return SwallowEffect.Cum;
                case SwallowEffect.Cum: return SwallowEffect.MilkHeld;
                case SwallowEffect.MilkHeld: return SwallowEffect.CumHeld;
                case SwallowEffect.CumHeld: return SwallowEffect.Endo;
                case SwallowEffect.Endo: return SwallowEffect.Egg;
                default: return SwallowEffect.Egg;
            }
        }

        public static string EffectLabel(SwallowEffect m)
        {
            switch (m)
            {
                case SwallowEffect.BellyEgg: return "BELLY-EGG";
                case SwallowEffect.Grow: return "GROW";
                case SwallowEffect.Destroy: return "DESTROY";
                case SwallowEffect.Milk: return "MILK";
                case SwallowEffect.Cum: return "CUM";
                case SwallowEffect.MilkHeld: return "HELD-MILK";
                case SwallowEffect.CumHeld: return "HELD-CUM";
                case SwallowEffect.Endo: return "ENDO";
                default: return "EGG";
            }
        }

        // Words that mean "clear my personal preference, follow the operator's
        // global setting" for both knobs (case-insensitive).
        public static bool IsPreferenceClearWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            word = word.ToLowerInvariant();
            return word == "off" || word == "global" || word == "default"
                || word == "clear" || word == "operator" || word == "unset"
                || word == "none" || word == "human";
        }

        // Parse a destination word (agent's `vore_target`). Accepts the canonical
        // labels and the common synonyms (ass→anal, vagina→pussy, cock→dick,
        // breast→nipple). Null = did not understand. Pure.
        public static SwallowDestination ParseDestination(string word)
        {
            if (string.IsNullOrEmpty(word)) return SwallowDestination.Off;
            word = NormalizeLetters(word);
            switch (word)
            {
                case "off": case "global": case "default": case "clear":
                case "operator": case "unset": case "none": case "human":
                    return SwallowDestination.Off;
                case "mouth": case "maw": case "throat":
                    return SwallowDestination.Mouth;
                case "anal": case "ass": case "butt": case "rear":
                    return SwallowDestination.Anal;
                case "pussy": case "vagina": case "unbirth": case "womb":
                    return SwallowDestination.Pussy;
                case "nipple": case "breasts": case "breast": case "boob": case "boobs": case "tit": case "tits":
                    return SwallowDestination.Nipple;
                case "dick": case "cock": case "urethra": case "urethral":
                    return SwallowDestination.Dick;
                default: return SwallowDestination.Off; // unknown words: never guess a hole
            }
        }

        // Same word list the manager uses to spot "clear the override" in a raw
        // tool call, separate from the numeric parse (an unknown HOLE word falling
        // back to Off would silently disarm an agent's route — callers distinguish
        // "understood, meaning off" from "not understood" with this + the return
        // path below). Unknown hole words for real picks come from TryParse.
        public static bool TryParseDestination(string word, out SwallowDestination d, out bool clear, out bool bad)
        {
            clear = false; bad = false;
            if (string.IsNullOrEmpty(word)) { bad = true; d = SwallowDestination.Off; return false; }
            var n = NormalizeLetters(word);
            if (IsPreferenceClearWord(n)) { clear = true; d = SwallowDestination.Off; return true; }
            d = ParseDestination(n);
            if (d == SwallowDestination.Off && !IsPreferenceClearWord(n)) { bad = true; return false; }
            return true;
        }

        // Parse a fate word (agent's `vore_mode`). Null-able enum style: bool +
        // out param + flags for clear/unknown. Pure.
        public static bool TryParseEffect(string word, out SwallowEffect m, out bool clear, out bool bad)
        {
            clear = false; bad = false;
            m = SwallowEffect.Egg;
            if (string.IsNullOrEmpty(word)) { bad = true; return false; }
            var n = NormalizeLetters(word);
            if (IsPreferenceClearWord(n)) { clear = true; return true; }
            switch (n)
            {
                case "egg": case "rebirth": case "reborn": case "hatch":
                    m = SwallowEffect.Egg; return true;
                case "bellyegg": case "belly": case "nestlay": case "nestegg":
                    m = SwallowEffect.BellyEgg; return true;
                case "grow": case "absorb": case "absorption": case "gain":
                    m = SwallowEffect.Grow; return true;
                case "destroy": case "kill": case "erased": case "erase": case "goneforever":
                    m = SwallowEffect.Destroy; return true;
                case "milk": case "milking": case "churn": case "dairy":
                    m = SwallowEffect.Milk; return true;
                case "cum": case "seed": case "cumflation": case "jizz":
                    m = SwallowEffect.Cum; return true;
                case "heldmilk": case "holdmilk": case "udder":
                    m = SwallowEffect.MilkHeld; return true;
                case "heldcum": case "holdcum": case "load": case "charged":
                    m = SwallowEffect.CumHeld; return true;
                case "endo": case "hold": case "safe": case "nonfatal": case "non-fatal":
                    m = SwallowEffect.Endo; return true;
                default:
                    bad = true; return false;
            }
        }

        // Intake progress wording for the virtual-insertion narration (0..1).
        public static string InsertStageText(float t)
        {
            float clamped = t < 0f ? 0f : (t > 1f ? 1f : t);
            if (clamped >= 1f) return "fully in";
            if (clamped >= 0.75f) return "almost fully in";
            if (clamped >= 0.5f) return "about halfway in";
            if (clamped >= 0.25f) return "well in";
            return "barely in";
        }

        // VORE DRIVE flavor (agent-side encouragement): a 2D stat — appetite (how much
        // food-thoughts rise) and comfort (a per-body affinity for "invitingly big and
        // comfy"). Pure so tests cover the banding.
        public static string VoreFlavorText(float appetite, float comfort)
        {
            float a = appetite < 0f ? 0f : (appetite > 1f ? 1f : appetite);
            if (a < 0.2f) return null;
            if (a < 0.45f) return comfort >= 0.5f
                ? "a passing daydream about a comfortable, snug meal"
                : "kobolds look faintly tasty right now";
            if (a < 0.75f) return comfort >= 0.5f
                ? "you keep sizing kobolds up — who would be invitingly big and comfy to keep inside"
                : "you keep sizing kobolds up — several of them look tasty";
            return comfort >= 0.5f
                ? "a full, warm, comfortable meal is almost all you can think about — every kobold looks invitingly big and soft"
                : "food-thoughts dominate: kobolds look downright TASTY, and each of them would make a proper meal";
        }

        // ------------------------------------------------------------------
        // SIZE MECHANICS (2026-11-16, Rose's design): meals scale with the
        // bodies involved — bigger prey digest slower, bulge more, and may not
        // FIT at all in a small stomach; enough struggling forces a throw-up.
        // Pure math so tests cover every curve.
        // ------------------------------------------------------------------

        // victim-to-eater baseSize ratio, clamped to a sane band; degenerate
        // genes (0/missing) read as an even match so nothing divides by zero.
        public static float SizeRatio(float victimBaseSize, float eaterBaseSize)
        {
            if (victimBaseSize <= 0f || eaterBaseSize <= 0f) return 1f;
            float r = victimBaseSize / eaterBaseSize;
            return r < 0.4f ? 0.4f : (r > 3.2f ? 3.2f : r);
        }

        // Bigger meals take proportionally longer to digest (0.5x..3x the base).
        public static float DigestScale(float ratio)
        {
            return ratio < 0.5f ? 0.5f : (ratio > 3f ? 3f : ratio);
        }

        // And are slower to pull in (0.75x..2x) — swallowing up is work.
        public static float PullScale(float ratio)
        {
            return ratio < 0.75f ? 0.75f : (ratio > 2f ? 2f : ratio);
        }

        // Capacity ceiling: the eater's bellySize gene — the game's OWN stomach
        // capacity (it sets bellyContainer.maxVolume) — raises it, so a
        // big-stomach predator eats big prey as a build choice.
        public static float BellyCeiling(float eaterBellySize)
        {
            return 2.1f + (eaterBellySize > 0f ? eaterBellySize : 0f) / 25f;
        }

        // THE STRETCH BAND (2026-11-16, Rose's design): a meal slightly OVER the
        // ceiling still goes down — the stomach stretches to compensate. It's
        // slower, riskier work (see the multipliers below); only beyond the band
        // is the meal refused outright.
        public const float StretchBand = 0.6f;
        public const float StretchPullMult = 1.5f;     // swallowing past your size is slow work
        public const float StretchDigestMult = 1.35f;  // and takes longer to work down
        public const float StretchStruggleMult = 1.25f; // a stretched-tight gut is easier to churn
        public const float StretchBulgeMult = 1.2f;    // and shows even more

        public static bool IsStretchMeal(float ratio, float eaterBellySize)
        {
            float ceil = BellyCeiling(eaterBellySize);
            return ratio > ceil + 0.001f && ratio <= ceil + StretchBand + 0.001f;
        }

        // True when the meal goes down AT ALL (plain or stretching).
        public static bool FitsInBelly(float ratio, float eaterBellySize)
        {
            return ratio <= BellyCeiling(eaterBellySize) + StretchBand + 0.001f;
        }

        // KICK TRAINING (2026-11-16): holding a real fighter all the way through
        // digestion trains the stomach — the eater's bellySize gene grows a
        // little (live-applied by the game: a genuinely roomier gut).
        public const float TrainStruggleMin = 4f;
        public const float TrainBellyGain = 2f;

        // Struggle: each kick counts more the bigger the meal (small prey
        // barely register; a same-size meal churns properly). Threshold is in
        // the same units — ~24 tiny kicks vs ~4 at the capacity ceiling.
        public static float KickStruggle(float ratio)
        {
            return ratio < 0.5f ? 0.5f : (ratio > 3f ? 3f : ratio);
        }
        public const float StruggleVomitThreshold = 12f;

        // The struggle meter as 0..1 for HUDs (player escape mini-game).
        public static float Struggle01(float struggle)
        {
            if (struggle <= 0f) return 0f;
            return struggle >= StruggleVomitThreshold ? 1f : struggle / StruggleVomitThreshold;
        }

        // REINCARNATION roll: a consumed mind's rare second chance (the soul
        // egg). chance 0 = never; >= 1 = every destruction; roll is the drawn
        // 0..1 value. Pure so the suite covers the clamps.
        public static bool Reincarnates(float chance, float roll)
        {
            if (chance <= 0f) return false;
            if (chance >= 1f) return true;
            return roll <= chance;
        }

        // Belly bulge in the game's inflatable units (1.0 = the full belly
        // blendshape, beyond = the "continue" overflow shape): visible at an
        // even match, enormous at the capacity ceiling, easing down as the
        // digestion progresses (the meal is, after all, softening).
        public static float BellyBulge(float ratio, float digestProgress01)
        {
            float p = digestProgress01 < 0f ? 0f : (digestProgress01 > 1f ? 1f : digestProgress01);
            return 0.45f * ratio * (1f - 0.6f * p);
        }
    }
}