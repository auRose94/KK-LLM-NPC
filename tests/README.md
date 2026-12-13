# KK-LLM-NPC Tests

Unit tests for the KK-LLM-NPC plugin. These files compile with **pure C#** (no Unity/BepInEx
dependencies) and run via `mono`.

## Running

```bash
./run_tests.sh
```

That's the whole thing — it compiles and runs every suite, prints a per-suite summary, and exits
non-zero if any suite fails. Use it locally and in CI.

Requires `mono-complete` (`apt install mono-complete` / `brew install mono`).

`run_tests.sh` also audits `tests/` for any file not wired into a `run_suite` line, so a new test
file can't silently never run.

## Suites

| Suite | File | Tests | What it covers |
|-------|------|-------|----------------|
| `json` | `test_json.cs` + `test_json_standalone.cs` | 41 | Json parser/writer (null, bool, int, float, string, object, array, nested, truncated, whitespace, round-trip; `\uXXXX` escapes incl. surrogate pairs + malformed fallback, `\b`/`\f`, writer control-char round-trip; writer collection shapes, type-leak guard) |
| `pathcore` | `test_pathcore.cs` | 33 | A* solver, PathPolicy.ShouldReplan (14 cases), adaptive cell sizing, auto floor detection |
| `goalresolver` | `test_goalresolver.cs` | 30 | Goal snapping: fast path, expanding-ring search, MaxRadius cutoff, height tiebreak, tie-break order, bounds/edge cases |
| `contextcore` | `test_contextcore.cs` | 109 | Compaction escalation ladder, de-escalation, streak reset, per-budget dynamic limits + floors, token estimation, fact merging, history summarization |
| `chat` | `test_chat_similarity.cs` | 19 | Jaccard similarity, Levenshtein ratio, fuzzy matching (6+ significant words) |
| `console` | `test_console_shell.cs` | 108 | Console REPL parser: canonical/alias/fuzzy resolution, prose guard, prompt prefixes, headers, payload + quoted args, legacy call-style args, reply splitting (fences/bullets/mixed), help text, module `RegisterExtra`, skill add keeps FSM DSL steps (state/enter/on chat/on event/timer/machine/start) |
| `turncore` | `test_turncore.cs` | 99 | Headless agent sim: a scripted fake LLM + fake world drive WHOLE console turns through the real engine (`ConsoleTurnCore`) — rounds, anchor dedup, ENTER frames, prose nudges, identical-repeat guard, terminal-copy guard, rp blocks + star nudge, command budget (+ sleep honor, + echo refund), unknown escalation, stuck ladder, scratch-free commands, pipes/tee, multipart screenshots, endpoint gates, turn clock, salvage + think-strip integration |
| `soak` | `test_soak.cs` | 13 | Long-horizon soak of the same engine: 3 fake agents × `SOAK_ROUNDS` turns (default 40; CI's nightly job runs 2000) through a cycling pathological reply stream (normal, empty, whitespace, prose-as-thought, 120KB giant, identical parrot, JSON tool call, broken JSON, null endpoint failure) with cross-agent chat events — asserts zero escaped exceptions, query budget, linear transcript/history growth, bounded wall clock |
| `safehttp` | `test_safehttp.cs` | 23 | Retry/backoff against a real loopback `HttpListener`: transient 5xx actually re-hits the server, permanent 4xx fails fast, error bodies surfaced, response size caps |
| `lmstudio` | `test_lmstudio.cs` | 36 | LM Studio adoption logic: `/api/v0/models` parsing (load state, real context window, quant, arch) with the OpenAI `/v1/models` false-positive guard, loaded-model pick (JIT lists carry not-loaded entries), keep-alive duration + ping cadence (30-min cap, not Ollama's 60s) |
| `sceneknowledge` | `test_sceneknowledge.cs` | 17 | Scene-dump gazetteer: hierarchy flattening (inactive nodes skipped, `(Clone)` suffix ignored for matching, worldPosition extraction), scene-field probing, scored nearest-first map-wide search, grounding summary buckets |
| `octreenav` | `test_octreenav.cs` | 30 | Volumetric 3D nav core (`OctreeNav`): flat paths, wall/door tolls, stacked tunnels + over/under floors (drop OFF an overpass routes, climbing back doesn't), same-column fall shafts (≤ MaxDrop) vs over-drops (blocked), 30m stepped-cave descent, wall-voxel straight-leg checks at chest height, patch-by-proof flips, budget exhaustion, junk rejection, 200×200 long-trek smoke + repeat-query stability |
| `spectate` | `test_spectate.cs` | 57 | Agent-eats-player gate (every reason reachable, zero-range guard), north-up azimuth math, size-scaled follow distance + clamps, follow-pose geometry (behind the eater at every cardinal), first-person eye offset (AI-vision convention) + third-person wall boom clamp, frame-rate-independent smoothing, spectator HUD line (hatch/no-hatch variants + the SPACE-mash escape meter) |
| `drunkcore` | `test_drunkcore.cs` | 33 | Blood-alcohol tiers (tipsy/drunk/wasted thresholds), per-drink gain (potency-scaled, capped), 0.013/min metabolism (a full drunk ≈ 45 minutes), a bender walk through the tiers to sober, anchor lines (PLAY IT contract + minutes-to-sober), tier-hit events, hangover on the way down from wasted |
| `textutil` | `test_textutil.cs` | 110 | AsciiSafe, degenerate-say trimming (token/bigram runs), chat-template expansion, viewer-relative fact hygiene (the remember gate: junk flagged, name-anchored/anchored-events pass), surrogate-scrub `Sanitize` + one-line `Shorten` (moved here for the headless turn engine) |
| `contact` | `test_contact.cs` | 38 | Honest-contact decision (`ContactCore`): THE phantom-sex regression (a body that just ate someone never reads "being_penetrated" — the labeled vore insert is meal machinery), guest/insert/victim-as-shaft phrasing, real-sex phrasing + sex-and-guest coexistence with the guest disclaimed, plain states, both meal-prefix recognizers |
| `modhooks` | `test_modhooks.cs` | 16 | Mod event fire plumbing (`ModHooksCore`): null no-op, exact-arg delivery, multicast order, exception isolation (a throwing subscriber is counted, the rest still run, nothing escapes), `TargetInvocationException` unwrapping, all-bad chains, payload identity |
| `l10n` | `test_l10n.cs` | 20 | Localization core (`L10nCore`): English-text-key merge + nested flattening, exact→base→en→identity locale fallback chain (pt-BR→pt→en), locale normalization (`de_DE`→`de-de`, the chain resolves it), later-merge overrides, non-string warn-never-throw, garbage-json null, `{0}` formatting (missing placeholders stay literal, null template passthrough) |
| `speechclean` | `test_speechclean.cs` | 27 | ADVERSARIAL speech hygiene (`SpeechClean`): the field-report hole (roleplay JSON nested in the say field — voice fields clean RECURSIVELY, object-valued fields re-serialize), doubly/triply-nested unwraps, double-escaped payloads (the lenient parser's garbage-empty-key signature gates the unescape retry), arrays/nested fragments refused, mid-prose fragments STRIPPED not unwrapped (strip semantics pinned), the never-speak-JSON invariant over a wrong-usage battery, and what must survive ({{user}}, prose braces, ordinary sentences) |
| `promptresolve` | `test_promptresolve.cs` | 22 | Prompt provenance (`PromptSource`): THE legacy-blob migration (an inline value equal to the file/embedded copy is the untouched auto-written default and is ignored), genuinely-custom inline wins, file beats embedded, empty/missing chain → null, shipped-name guard (custom paths never resolve to embedded), embedded lookups fail safe on an assembly without the resources |
| `thinkloop` | `test_thinkloopcore.cs` | 26 | ThinkLoopCore: hidden-reasoning channel detection (reasoning_content / reasoning field / think markers), the think-only boost's quadrupled max_tokens math (cap clamp), the stuck-loop "must act now" directive, streak threshold |
| `agentfsm` | `test_agentfsm.cs` | 32 | AgentStateMachineCore: DSL parsing (quoted substring patterns, `then`-chained actions), tick semantics (one rule per tick, action budget, goto), the standard machine (greeting / idle / regrow basics), `then` inside quoted say text, round-trip safety |

**Total: run `./run_tests.sh` — every suite must pass; it audits that no test file is unwired.**

To run one suite by hand:

```bash
mcs -target:exe -out:/tmp/t.exe tests/test_json.cs tests/test_json_standalone.cs src/Json.cs && mono /tmp/t.exe
mcs -target:exe -out:/tmp/t_pf.exe tests/test_pathcore.cs src/PathCore.cs && mono /tmp/t_pf.exe
mcs -target:exe -out:/tmp/t_gr.exe tests/test_goalresolver.cs src/PathCore.cs && mono /tmp/t_gr.exe
mcs -target:exe -out:/tmp/t_cm.exe tests/test_contextcore.cs src/ContextCore.cs src/Json.cs src/Constants.cs && mono /tmp/t_cm.exe
mcs -target:exe -out:/tmp/t_chat.exe tests/test_chat_similarity.cs src/ChatSimilarity.cs && mono /tmp/t_chat.exe
mcs -target:exe -out:/tmp/t_cs.exe tests/test_console_shell.cs src/ConsoleShell.cs && mono /tmp/t_cs.exe
mcs -target:exe -out:/tmp/t_http.exe tests/test_safehttp.cs src/SafeHttp.cs && mono /tmp/t_http.exe
```

## Design

- Every suite is pure C# — no `UnityEngine`, no `BepInEx`, no external dependencies.
- Test files define a `Main()` entry point that runs all test cases.
- `mono` is the only runtime requirement.
- **Exit code 0 = pass, non-zero = fail.** Do not use "exit code = number of failures" —
  256 failures wraps to 0 and the suite reports success.

## A test must call the code it claims to test

Three files were deleted during a 2026-09 audit because they asserted against logic re-implemented
in the test body rather than against anything in `src/`. They were worse than no coverage: they
looked like tests, and one of them exited 0 while reporting failures.

- `test_horniness.cs` — reimplemented the horniness arithmetic in local variables.
- `test_contextmanager.cs` — reimplemented the compaction ladder ("simulate escalation without a
  real NPCInstance").
- `test_pathfinding.cs` — every method body was a `// Placeholder:` comment with no assertions and
  no `Main()`.

If the logic you want to test is coupled to Unity, extract the pure part into its own
`src/<Name>Core.cs` and test *that* — this is the established pattern (`PathCore`, `ContextCore`).

## Adding a suite

1. Write `tests/test_<name>.cs` that compiles against your `src/<Name>.cs` alone, and calls the
   real code.
2. Add a `run_suite <name> tests/test_<name>.cs -- src/<Name>.cs` line to `run_tests.sh`.
3. Update the table above. `run_tests.sh` will warn if you skip step 2.

### Existing pure cores to test against

| Core | Source | Covers |
|------|--------|--------|
| `PathCore` | `src/PathCore.cs` | `PathPolicy`, `AstarSolver`, `AdaptiveCell`, `AutoFloor`, `GoalResolver` |
| `ContextCore` | `src/ContextCore.cs` | `ContextPolicy`, `ContextMath`, `ContextCompaction` |
| `ChatSimilarity` | `src/ChatSimilarity.cs` | Jaccard + Levenshtein |
| `ConsoleShell` | `src/ConsoleShell.cs` | REPL command parsing |
| `Json` | `src/Json.cs` | JSON parse/write |
| `SafeHttp` | `src/SafeHttp.cs` | HTTP retry/backoff |
