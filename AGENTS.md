# AGENTS.md — KK-LLM-NPC

Guidance for AI coding agents working in this repo. Read this first; go deeper
with the docs map at the bottom.

## What this is

A BepInEx 5 plugin (C#, compiled with `mcs`) for [KoboldKare](https://store.steampowered.com/app/1102930/KoboldKare/)
that possesses the game's AI kobolds and plays them through an OpenAI-compatible
chat-completions endpoint (Ollama, LM Studio, llama.cpp, vLLM, …). Each NPC
perceives, plans, moves, farms, talks in chat and reacts continuously. Default
mode is a **bash-like console REPL** the LLM polls with shell-style commands
(`ls`, `cd`, `cat`, `echo` = speak); a legacy push-perception / `act`-JSON loop
is kept intact behind `[Console] Enabled=false`.

**Content note, so you're not surprised:** KoboldKare is an adult game and the
mod works with the game's own content — expect NSFW domain terms in code and
prompts (penetration, vore, etc.). Treat them as ordinary game mechanics.
Consent/opt-in guardrails are a deliberate design pillar: swallow-vore and
spectate are double-gated and OFF by default; `[NonConsent]` detects a model
declining the adult content and (by default) steers it to SFW roleplay. Don't
weaken those gates casually; see `docs/VORE.md` before touching that area.

## Commands

```bash
./run_tests.sh                  # all 38 pure-C# suites + python linter selftest — THE gate (CI runs this)
./run_tests.sh json swallow     # subset by suite name (exact or prefix)
tools/lint_config.py            # lint the game's live cfg vs docs/CONFIG.md (--selftest, --strict)
./check_syntax.sh               # parse-only check, no game install needed
./check_build.sh                # FULL compile vs real game install — only check that
                                #   catches semantic errors; skips cleanly (exit 0) if
                                #   no game found; warnings are errors
./build.sh                      # compile KKLLMNPC.dll + deploy into the game's BepInEx/plugins/
./make_release.sh               # release zips into dist/ (BepInEx 5.4.22 bundled)
./make_release.sh --no-build    # package existing DLL only
BUNDLE_BEPINEX=0 ./make_release.sh --no-build   # offline packaging
```

Requires `mono-complete` (mcs + mono). The game install is resolved from
`KOBOLDKARE_DIR`, else `tools/find_koboldkare.py` (Steam library scan), else
`/mnt/gaming/SteamLibrary/steamapps/common/KoboldKare`.

`.bepinex-cache/` (repo root, untracked) is make_release.sh's BepInEx download
cache — ignore it, it's safe to delete.

Before any PR: `./run_tests.sh` AND `./check_build.sh` both pass. The unit
suites cannot catch a renamed/missing member (they compile only the pure-C#
subset), which is exactly why the full build check exists.

## Repo map

```
src/                 85 files; 28 of them declare `partial class NPCInstance`
  Main.cs            BepInEx plugin entry: config binding, instance lifecycle
  NPCInstance.cs     core per-NPC state; the rest of the class is split by subsystem:
  Llm.cs             decision loop, LLM query, tool extraction, plan chaining
  Body.cs            possession/teardown, camera, reagent/penetration listeners
  Senses.cs          perception: raycasts, clearance, north-up sonar
  Movement.cs        physics-frame movement, walk validation, obstacle steering
  Tools.cs           tool implementations (walk, go_to, grab/drop/throw, …)
  Console.cs         console REPL turn loop + command dispatch (wiring)
  ConsoleShell.cs    bash-like command vocabulary + lenient parser (pure C#, testable)
  Swallow.cs         vore/spectate runtime; SwallowLogic.cs = pure logic
  WebUI.cs           browser debug surface at http://127.0.0.1:8338/
  Json.cs            hand-rolled JSON parser/writer (no external deps)
  <Name>Core.cs      pure-C# extract of Unity-coupled logic (PathCore, ContextCore, ThinkLoopCore, …)
tests/               one self-contained suite per pure file; see tests/README.md
prompt_extras/       per-module system-prompt guidance (.txt, auto-concatenated)
system_prompt_*.txt  persona/world-rule prompt files, shipped to BepInEx/plugins/
tools/               find_koboldkare.py, install_bepinex.sh
wip/BASE-GAME-AI.md  reverse-engineered game API notes
docs/                ARCHITECTURE / CONFIG / MODELS / VORE / vision-dump-spec
```

## Architecture essentials

- **NPCInstance is one giant partial class** split by subsystem. Keep each file
  single-concern; don't create new top-level classes when a partial file is the
  local idiom.
- **Two loops**: the LLM decision loop runs on a background thread; Unity API
  access goes through `RunOnMainThread`. Never touch Unity objects from the LLM
  thread. `ResetMind`-style wipes are applied at the next turn boundary via
  volatile flags, not from the caller's thread.
- **ModuleRegistry**: new tools / physics ticks / perception keys register via
  reflection — no shared-file edits needed. Console tools additionally
  `ConsoleShell.RegisterExtra` into the command vocabulary.
- **Pure-core pattern**: logic you want to unit-test must be extracted into
  `src/<Name>Core.cs` free of `UnityEngine`/`BepInEx` (see `PathCore.cs`,
  `ContextCore.cs`, `SwallowLogic.cs`, `ConsoleShell.cs`). Suites compile with
  `mcs` against that file alone and run under `mono`.
- **All HTTP** (LLM, vision, probes) goes through `SafeHttp` — retries transient
  failures, fails fast on 4xx.
- **Harmony patches** (`Patches.cs`) neutralize the game's
  `CharacterControllerAnimator` rotation writes; Photon ownership of possessed
  bodies must be re-asserted (other mods can steal it).

## Project rules (what actually gates a change)

- **Zero warnings** — the real build must end with 0 warnings; remove dead code
  and unused locals.
- **New tests must call the real code** — suites that re-implement logic in the
  test body were audited and deleted; don't recreate them. Exit 0 = pass only
  (never "exit = failure count"; 256 wraps to 0).
- **Every new test file gets a `run_suite` line in `run_tests.sh`** — the script
  audits for orphaned test files and warns.
- **No new external dependencies**; no NuGet. The build is `mcs` against
  game-provided assemblies only.
- **New config keys go in `Main.cs`** with a dedicated `[Section]`, opt-in
  defaults, and a row in `README.md` + `docs/CONFIG.md`. No breaking config
  changes.
- **Update `CHANGELOG.md`** — follow its existing style (dated `### Added/Fixed`
  sections, not `[Unreleased]`).
- **Version bump** lives in the `[BepInPlugin]` attribute in `src/Main.cs`.
- Match surrounding style: `F()` for float formatting in LLM-facing strings,
  silent catches for expected failures, logged catches otherwise, comments
  explain *why*.

## Adding a module (the standing recipe)

1. `src/<Name>.cs` — partial class on `NPCInstance`, one concern.
2. Register via `ModuleRegistry` (`Tool` / `PhysicsTick` / `Perception`) in a
   `<Name>Module.Register()`; console commands via `ConsoleShell.RegisterExtra`.
3. `prompt_extras/<name>.txt` — system-prompt guidance for it.
4. Config entries in `Main.cs` under a dedicated section.
5. Pure logic → `src/<Name>Core.cs` + `tests/test_<name>.cs` + a `run_suite`
   line in `run_tests.sh` + a row in the `tests/README.md` table.

## Gotchas

- The plugin **cannot be compiled on CI** — BepInEx/UnityEngine/Photon/
  Assembly-CSharp are game-provided and not redistributable. That's why
  `check_build.sh` skips without a game and CI only syntax-checks.
- Verify in-game behavior for anything touching movement, possession, chat, or
  the game API — unit tests can't see it. Logs:
  `BepInEx/plugins/LogOutput.log`; AI bug reports:
  `BepInEx/config/kkllmnpc_ai_reports.log`; live debug:
  WebUI `http://127.0.0.1:8338/`.
- In-game F6 debug overlay was removed — the browser page is the debug surface.
- Prompt files are single-source: repo-root `system_prompt_*.txt` +
  `prompt_extras/*.txt` are compiled INTO the DLL (`KKLLMNPC.prompts.*`
  resources — mcs `-resource:` in check_build.sh/build.sh) and shipped
  alongside it; the shipped copy is the editable override, the embedded copy
  is the never-missing fallback (`PromptSource.Embedded`). Config holds only
  PATHS (`SystemPromptFile` etc.); the old inline `SystemPrompt` /
  `[Vision] Prompt` defaults are EMPTY now — old installs carry the blob as
  a stored value and must delete the line to switch to the file flow
  (`PromptSource.Choose` treats an inline value equal to the file/embedded
  copy as the untouched default and ignores it). Edit the repo copies.
- The console's command table, manual pages (`Manual.cs`), persona text, and
  `ConsoleShell` help must stay in sync — several past bugs were exactly one of
  these drifting from the others. `tests/test_console_shell.cs` covers part of
  this; extend it when you add commands.

## Docs map

- `docs/ARCHITECTURE.md` — full component breakdown, data flow, thread model
- `docs/STABILITY.md` — long-session testing guide (APU/driver-receipt incident, checklist, what the mod already patches)
- `docs/CONFIG.md` — complete config reference (the `tools/lint_config.py` source of truth)
- `docs/BEHAVIOR.md` — long-form behavior highlights (moved out of README 2026-11-15)
- `docs/VORE.md` — swallow-vore/spectate mechanics (opt-in features)
- `docs/MODHOOKS.md` — the public mod event API (`ModHooks`): vore/spectate/sex/possession events, the VR camera hand-off flag, threading + isolation contract
- `docs/MODELS.md` — model compatibility notes + benchmark plan
- `docs/changelog-archive.md` — pre-2026-10-14 changelog rounds (main CHANGELOG keeps the rest)
- `tests/README.md` — suite table, how to add a suite, deleted-fake-tests history
- `CONTRIBUTING.md` — style, PR checklist, game-API integration notes
- `wip/BASE-GAME-AI.md` — reverse-engineered game internals

## Current state (2026-12-14)

- **v1.16.0 (2026-12-14): the QoL trio — speech budget, world timeline,
  calm mode** (committed; version bumped in `src/Main.cs`). Rose approved
  all three proposed QoL features the same day. (1) **`[Speech]` chattiness
  dial**: `Verbosity = quiet|normal|chatty` (default normal) +
  `MaxUtterancesPerMinute` override (0 = follow preset); a per-NPC rolling-60s
  utterance budget in `ToolSay` (`src/Chat.cs`, stamps in `_sayStamps` — NOT
  reset by ResetMind; suppressed repeats/blocked lines never spend it).
  Essentials bypass: `essential: true` at the name-announce + rename-broadcast
  call sites, auto-essential via `Swallowed` (victim narration); a blocked
  line returns the usual say-nudge. Commentary cadence gets
  `SpeechBudgetCore.CommentTickMultiplier` (quiet = 3× rarer). Pure
  `src/SpeechBudgetCore.cs` + `tests/test_speechbudget.cs`. (2) **World
  timeline**: pure `src/TimelineCore.cs` (bounded 500, lock-guarded,
  auto-categorized from the leading `[tag]`) records every `PushWorldEvent`
  (`src/CarrySense.cs`) + the two brief-contact sites in `src/Body.cs`;
  served at WebUI `GET /api/timeline` + a **timeline** panel (clear button +
  the calm toggle live there). (3) **Calm mode**: `LLMNPCPlugin.CalmMode`
  (runtime volatile static, deliberately NOT config); `calm [on|off|state]`
  chat command (`Main.cs TryCalmCommandFromChat`, consumed like the vore
  command) + WebUI button; while on, idle chatter (`Console.cs` gate) and
  muses (`Llm.cs MaybeCreativeCommentary` gate) stop and every budget floors
  at quiet. Pure `tests/test_timeline.cs`.
  SAME DAY, the **adversarial hardening pass** (Rose: "unit tests trying to
  break key systems … I don't want people to use other people's API keys
  through unsanitized methods"): new pure `src/WebSecurityCore.cs` (Host-header
  loopback validation = DNS-rebinding guard; secret-shaped key detection —
  NARROW on purpose, `MaxTokens` is not a secret; redaction helpers;
  memory-file traversal guard moved out of WebUI; `SameOrigin` redirect
  vetting). Wired: WebUI refuses non-loopback Hosts + requires the `X-KK-UI: 1`
  header on every POST (CSRF guard — cross-origin scripts can't set custom
  headers without a preflight), masks ApiKey values in `GET /api/config`, never
  logs/echoes secret values, refuses marker round-trips; `SafeHttp` disables
  auto-redirect (follows same-origin hops manually, ≤3, hop ≠ retry) and
  scrubs the sent key from every error/retry string. Fuzz-battery finds fixed:
  `SpeechClean.IsMachineryLine(null)` NRE; `ChatSimilarity.LevenshteinDistance`
  unbounded O(n×m) matrix (now capped at 4096 chars/side). Suites: `websecurity`
  (77), `fuzz` (374, cross-core NO-THROW battery), `safehttp` +12 redirect/
  redaction cases. 38 C# suites.
  SAME DAY, Rose's **second playtest report** drove two more fixes: (a)
  **phantom sex was a LEAK, not a grace gap** — the log showed 12 penetration
  fires vs ZERO pull-out resolutions: the game drops some contacts WITHOUT
  the exit tick (magnetic release, destroy, teleport), so `_pen`/`_dickIn`
  entries leaked and perception stayed "being_penetrated" forever. New 1 Hz
  `SweepStalePenetrations` (`src/Body.cs`, PhysicsTick) resolves entries
  stale ≥ `ContactCore.StalePenAfterSec` (5 s) via pure
  `ContactCore.ResolveStaleContact` (Active / Withdrew = full withdrawal mirroring
  the live branch incl. ModHooks + vore labeling, / BriefContact = log +
  timeline only); `TimelineCore` coalesces consecutive identical records into
  a `Repeat` ×N counter (one session = 896 bumps). (b) **Commentary drift**:
  the console-mode commentary worker saw only the state anchor, so it
  hallucinated awake-time/gifts/dark-and-clammy musings contradicting the
  controlling agent — grounding instruction added ("never invent") + its
  prompt line "You were not gifted anything upon waking up" DELETED + the
  worker now receives the NPC's last 3 real timeline events
  (`Llm.cs RecentEventsForCommentary`). Release deferred pending Rose's test.
- **v1.15.0 (2026-12-14): the calm-session pass — FSM scrapped, penetration
  dwell grace, south-vore accident gate, commentary suppression** (committed
  4516eeb; version bumped in `src/Main.cs`). Rose's Dec-14 playtest report (fast
  inference engine, chaotic session) drove all four: (1) the v1.14.0 FSM is
  DELETED (`AgentStateMachine.cs`/`AgentStateMachineCore.cs`, `[AgentFSM]`,
  the `fsm` prompt extra, the `agentfsm` suite) — its timer rules spammed chat
  (~60× "quiet out here... I keep busy anyway"), it supplied unrelated canned
  dialog, and models couldn't adjust it (`fsm` was never in the manual);
  `ConsoleShell.SkillParseAdd` now requires REAL console-command steps
  (`IsStepLine` gone with the subsystem). (2) `[Sex] PenGraceSec` (default 2 s,
  clamped 0–10): sex semantics (`[sex]` events, ModHooks SexStarted/Ended,
  stim source, touch/partner perception) fire only after a penetration DWELLS
  through the window, once per contact (`graceFired` latch replaces the 30 s
  `lastEventT` throttle) — the game's magnetic auto-insert's split-second snaps
  are logged as brief game-physics contacts instead. Wired in `Body.cs` for
  both directions + every perception read (`PenEntryCounts`/`DickEntryCounts`);
  pure `ContactCore.PenGracePassed`; the vore-insert machinery keeps its
  immediate behavior. (3) `[LittleTreats] SwallowSouthAccidents` (default
  false) gates the south-vore ACCIDENT tier only — a jostled hard landing no
  longer eats anyone; the deliberate crouch-intent tier is unchanged
  (`SwallowLogic.SouthLandingAllowed`). (4) The commentary worker's musing is
  logged but never SPOKEN when it meta-leaks the prompt or refuses
  (`ConsentDetector.IsMetaLeak` markers + a "should/must/will decline"
  pattern). 34 C# suites.
- **v1.14.0 (2026-12-12): the FSM DSL redesign + hot-path opts** (version
  bumped in `src/Main.cs`). Full DSL redesign of the behavior machine
  (`src/AgentStateMachineCore.cs`): patterns are QUOTED STRINGS
  (`on chat "hello"`) matched as case-insensitive substrings (wildcards
  removed); multi-action rules chain with `then` (`;` always splits
  skill steps, so `;` cannot separate actions within one rule; `then` only splits OUTSIDE quoted strings).
  Bug fix: `ConsoleShell.SkillParseAdd` now keeps FSM DSL steps
  (`state`/`enter`/`on chat`/`on event`/`timer`/`machine`/`start`) via
  a new `IsStepLine` leniency — before, every non-console DSL step was
  silently dropped and the standard `fsm` machine never installed.
  New default machine (`StandardSteps`): greeting / idle / regrow
  basics (awake greeting, "hello" chat greeting, regrow hooks, idle
  dwell, busy state) — a sensible starter set the model extends.
  Hot paths (`src/Llm.cs`): `ParseChatResponse` only splits the
  response into SSE lines when the payload carries `data: ` chunks
  (plain JSON skips the array allocation); `QueryLLM` collects all
  appended `[INSTRUCTION]`/directive text in one StringBuilder and
  appends it once; the implicit-action word list and the small-model
  salvage tool list are hoisted to static readonly fields.
  Follow mode fixes: manual navigation (`go_to`/`walk`) now breaks
  follow mode automatically (new `ClearFollowMode()` in `Movement.cs`);
  swallowing the follow target (the player) clears the eater's follow
  mode (`SwallowManager.Begin()` checks `playerVictim`).
- **v1.13.4 (2026-12-12): the "stuck in thought" loop fixes — generalized
  reasoning-channel detection, no more speaking prose, last-thought carry,
  stuck-loop "must act now" escalation** (uncommitted; version bumped in
  `src/Main.cs`). New pure core `src/ThinkLoopCore.cs` (unit suite
  `tests/test_thinkloopcore.cs`, wired as the `thinkloop` suite): `HasReasoningChannel`
  detects any hidden-reasoning channel (`reasoning_content`, the `reasoning`
  message field, `<think`/`<thinking` markers), `BoostMaxTokens`
  (quadrupled, capped at hardCap), `NoActionDirective`. The think-only
  max_tokens boost now fires for ALL reasoning channels (was literal
  `reasoning_content` only); plain-text and reasoning-only replies are no
  longer broadcast via ToolSay (recorded as `_lastThought`, `_lastAction =
  "none"`), so rambling doesn't become chat speech; the previous turn's
  monologue flows into the next perception via the existing `last_thought`
  injection; consecutive no-action turns (`_noActionStreak`, threshold
  `ThinkLoopCore.NoActionStreakThreshold` = 2) trigger a one-shot
  `[INSTRUCTION] ...must act now...` directive in the next request, reset
  on a valid act.
- **v1.13.2 (2026-11-27): options tabs actually render their settings —
  committed d3985c4, pushed, tagged and RELEASED same day** (GitHub release
  "v1.13.2 — the in-game options menu actually works now", three platform
  zips; release notes lead with the settings-menu announcement). Root cause:
  the "GUID" localization table NEVER EXISTED: the game's LocalizeStringEvents
  serialize `m_TableCollectionName: GUID:7b0547…` — a GUID-mode reference to
  the string collection actually named **`StringDatabase`** (asset GUID
  `7b0547fe1d039e3448e29797d2fc4463`), which the original port misread as a
  table named "GUID". `GetTable("GUID")` returned null forever; the old Loc()
  swallowed it into an empty `LocalizedString`, and the game spawner's first
  `CreateTitle → GetLocalizedString()` threw `Empty Table Reference`, killing
  the spawn coroutine — KK tabs rendered only a raw opaque "Label" title with
  zero rows. Fix (jointly convicted with the VR rig's port, which had the
  identical defect): GUID-mode `TableReference` in `OptionsMenuTab.Loc/TryLoc`,
  Loc THROWS on an unusable table (Build → counted retry), injection defers
  uncounted until `LocalizationSettings.InitializationOperation` completes,
  and the build scripts reference game-provided `Unity.ResourceManager.dll`
  (where the handle type lives). Verified: check_build 0 errors 0 warnings.
- `main` is the PR target and is current. **v1.13.1 committed, pushed and
  RELEASED 2026-11-21** (80137e7; tag v1.13.1, GitHub release with the three
  platform zips — Rose-verified in-game, coexists with the VR rig's own
  options tabs). v1.13.0 (71baf3f) shipped earlier the same day: phantom-sex
  fix, ModHooks API, options tabs, localization, file prompts. v1.9.0
  regrow_player, v1.10.0 Endo non-fatal vore, v1.11.0 prey click-to-point +
  rolled vore personas, v1.12.0 AgentFSM before it.
  CI runs on every branch push plus a nightly deep-soak schedule
  (`workflow_dispatch` works too). `ws/*` branches are checked out in
  worktrees under `/mnt/Matrix/Work/KK-LLM-NPC-wt/<name>` — don't try to
  check them out here.
- **v1.13.0 (2026-11-21): phantom-sex fix + ModHooks + egg economy** —
  (1) the meal is never a lover: pure `ContactCore` decides the `touch`
  phrase vore-first (a body that just ate someone no longer reads
  "being_penetrated" — the swallow's PenetrationTech insert is labeled meal
  machinery end to end: listener gate `DickInIsMealMachinery`, perception
  `vore_insert` key split from `penetrated`, prompt exceptions in both
  personas); (2) `ModHooks` public event API for other mods
  (`docs/MODHOOKS.md`) — vore lifecycle, spectate hand-off (start pairs
  end OR hatch), REAL-sex-only Sex events, possession, plus
  `ExternalSpectateCamera` so Rose's VR rig can drive the spectate camera
  without the built-in writer fighting it; fires are main-thread,
  exception-isolated via pure `ModHooksCore` (test_modhooks.cs);
  (3) seeds are store goods and eggs need a STUD (no parthenogenesis) —
  prompt lore + `gender`/`penis` on ps/people entries so agents can find a
  breeder (`BodyHasPenis`/`BodyGender`); (4) the in-game options menu gains
  KKLLM category tabs (`OptionsMenuTab.cs`, `[OptionsMenu] Enabled`) — rides
  the game's UnityScriptableSettings framework (cloned views/buttons +
  `SettingsManager.AddSetting` config-backed proxies; NO Harmony) — the game
  SOURCE is at `/mnt/Matrix/Work/kodot-kare/KoboldKare` (decompile only when
  source is missing); (5) localization (`docs/L10N.md`): pure `L10nCore` +
  `L10n.cs` — English-text-key JSON files at
  `BepInEx/plugins/KKLLMNPC/lang/<code>.json` (en template auto-written,
  de complete, fr/es/pt-BR/ru/ja/zh-hans partial), options-tab labels inject
  per-locale into the game's "GUID" localization table, HUD translator
  overload, and `[LLM] Language` prompt steering makes kobolds SPEAK the
  player's language (protocol text stays English on purpose).
- **NEW PROJECT DIRECTION (2026-11-18, Rose): stability + QoL** — dissect the
  whole playthrough log (BepInEx + Unity player log) and fix the game itself
  via monkey-patching, fan-patch workshop-mod pain, speed up loading, and
  grow sandbox features (Garry's-Mod-style "make your own fun"). Shipped in
  v1.7.0: JigglePhysics Harmony guards (per-frame UpdateMesh NRE + the
  OnDisable NRE that aborted the game's EnsureModsAreLoadedThenChangePlayer
  player-model coroutine — the "player model resets every restart" bug) and
  an async ModelProbe (was blocking the chainloader up to ~12s). QUEUED from
  the log: 82 missing-script refs + GameEventSanitizer LogError spam
  (fan-patch module: per-mod summary instead of per-instance spam), Unity
  crash-reporter opt-out, mod-aware player-model persistence (re-apply the
  player's last model after EnsureModsAreLoadedThenChangePlayer), sandbox
  console command pack (spawn/god/time manipulation for players).
- 2026-11-18 night **v1.8.0: SceneKnowledge world gazetteer (deployed)** —
  ingests Rose's KodotKare port scene dumps (`[SceneKnowledge] DumpDir`,
  `*.full.json`, scene-matched, background parse: 24MB→~2700 entries in
  ~170ms) as a STATIC WORLD GAZETTEER: `find` falls back to map-wide dump
  search (distance/bearing/ready go_to coords), `go_to` falls back to dump
  coords before "unknown_place", boot "world intel" grounding event.
  Plus `walk <dir> <m>` (direction+distance QoL: left/right strafe, back
  turns, meters not seconds). Queued design in docs/VORE.md: player
  regrowth by egg (unbirth → egg → plant → grow, consent-gated chain).
- 2026-11-18 **v1.6.0: on-demand replicas (deployed)** — instances scale with
  the LIVE agent population (`min(Replicas, agents)`, both hosts): the Nth
  agent spawns its instance at thread creation (cold load lands while it
  shares the base; next query migrates), mod-loaded extras release VRAM when
  agents leave (3-poll hold); LM Studio user loads stay sovereign (adopted,
  never auto-unloaded, never scaled down). Hardware warning at Replicas ≥ 3 +
  docs: every instance takes FULL VRAM on the display GPU — 4× a multi-GB
  model black-screened Rose's machine; 2 + per-model server concurrency is
  the sweet spot, more wants a second machine or compute-only GPU.
- 2026-11-17 **OctreeNav — volumetric 3D pathfinding (v1.5.0, committed)** — `src/OctreeNav.cs` (pure): every sampled surface becomes a
  floor voxel in per-column Y-sorted sparse sets; true-3D A* with
  cross-column climb/drop edges + same-column fall shafts + door tolls.
  BUILT FROM THE .kkmap CACHE ARRAYS (background thread, ms) — a cached
  scene gets 3D routing with zero re-sampling. `[Movement].WorldMapRayDepthM`
  (default 150, was fixed 60) samples 2.5× deeper for caves; loader takes 24
  layers (was 8); straight-leg fusing is a 3D wall-voxel march (quadtree =
  fallback); layered A* stays the safety net (`WorldMap3D=false` for legacy).
  `test_octreenav.cs`: stacked tunnels/overpass asymmetry, shafts, 30m
  stepped caves, long-trek smoke. - 2026-11-18 night **v1.5.1: octree path straightening (deployed, uncommitted)** —
  the zig-zag pass: SegmentOpen got a latent VoxZ(x) typo fixed (the march read
  the wrong column) + a body-radius veto (wall voxel blocks only within 0.45m
  of the line — matches the ray lanes), and FindPathSmoothed gained a
  deviation-tolerant simplification pass (drop posts whose removal keeps rays
  clear and stays within a body width; steps straighten, cliffs don't).
34 C# suites.
- 2026-11-17 **LM Studio adoption (v1.4.0, committed in v1.5.0)** — the
  `[LMStudio]` section mirrors `[Ollama]`: watcher adopts an externally-running
  LM Studio via `/api/v0/models` (load state + REAL context window + quant in
  one payload), `AutoEndpoint` hand-off (an adopted Ollama OUTRANKS it),
  TTL keep-warm heartbeat (1-token completion; LM Studio's idle TTL resets on
  every request), and a WebUI picker that LOADS the model through
  `/api/v0/models/load` — something Ollama can't do. Pure `LMStudioArgs.cs` +
  `test_lmstudio.cs`; ModelProbe also probes `/api/v0/models` now. Added same day:
  `[Ollama].Replicas` (default 1) — N loaded instances via /api/copy shards
  (`model.kk2`…), one per agent round-robin, keep-alive pings all replicas,
  prewarm/unload lifecycle in the watcher, agents shard-route only while the
  Ollama hand-off is live. CORRECTION same day: LM Studio DOES support multiple
  loaded instances of one model (Nth = '<model>:N', Rose-verified live) —
  [LMStudio].Replicas mirrors it, verification-driven (instance routes agents
  only after a poll confirms it loaded); LM Studio server-auth (0.4+) needs the
  token in [LLM].ApiKey or probes 401.
- 2026-11-17 **gemma playtest dissection (committed in v1.5.0)** — five root
  causes fixed from the first `unseen_gemma_4_26b_nsfw` session: model swaps
  re-resolve family+tier (a stale `deepseek`/`small` profile had zero gemma
  mitigations; `<n>b` name heuristic sizes tier), vision circuit breaker
  (3 empty captions → 10-min pause + "eyes offline" perception note — the
  dead vision path burned 16–40s serial slots all session), JSON act-blobs
  are never spoken (IsRpResponseBlock excludes JSON shapes — gemma's ```json
  replies were voiced in chat), stuck-breaker replans cap at 5/goal with
  first-only NavOutcome (30+ replan storms at unmapped stations), and held
  buckets read their real mix (buckets are the game's FOOD vessels — a Burger
  got thrown away as an "endless water bucket"). `find <unknown>` now lists
  real places. Watch item: gemma empty-delta SSE replies ×2. Same evening (live session): fenced act-JSON with PHRASE actions ("look around") + plan queues salvaged to nothing — fence-tolerant bare path + phrase-action fallback + plan[] recursion now recover them (echo/speech included); regression r5/r6 in test_console_shell. Round 3 (Scamper): gemma switched to XML tool markup (<action>…</action>, truncated </> closes) — UnwrapActionTags salvage pass + IsRpResponseBlock rejects markup + name-prompt anti-restate + parenthetical-annotation salvage. Three dialects now handled: act-JSON, fenced act-JSON, XML tags.
- 2026-11-16 vore batches (all deployed, unreleased): size mechanics
  (capacity gates + scaled timing + throw-up + belly bulge, `SwallowSizeGates`),
  stretch band + kick training (bellySize gene growth) + the player SPACE-mash
  escape mini-game (the swallow-abort CHAT command is REMOVED),
  **churn phase 1** (swallowed victims ride the belly as real `LivePrey`
  reagent — level IS digestion, native bulge; see docs/VORE.md design section
  for the remaining milk/cum/substrate phases), and **reincarnation**
  (`SwallowReincarnateChance` soul eggs — Destroy-fate second chances).
  Also: who's-who legibility (ps ids, death announcements), eat-by-name
  (`swallow target=`), swift silence on absorb/sell (`MarkGone` +
  MailMachine prefix), own-appendage penetration guard, voluntary greetings.
- 2026-11-15: phantom-intimacy fix — perception `touch` field
  (`Body.ContactText`) states real physical contact (penetrated / penetrating /
  mounted / carrying / swallowed / none); arousal alone is never intimacy and
  the prompt says so. Plus a Harmony finalizer on `User.SortGrabbables` that
  swallows the game's per-physics-frame `BreedingStation.CanUse` NRE (null
  `station.info` after a body dies mid-mount) with a throttled log.
- 2026-11-15: Ollama keep-alive heartbeat — `[Ollama].KeepAlive` (default
  `30m`): the watcher pings `/api/generate` with an empty prompt + explicit
  `keep_alive` (Ollama's documented keep-warm call) roughly every half-window,
  so the model never unloads mid-session. `-1` pins, `off` disables; pure
  parse/cadence in `OllamaArgs.KeepAliveSeconds`/`KeepAlivePingSecs`.
- 2026-11-15: phantom-intimacy fix — perception `touch` field
  (`Body.ContactText`) states real physical contact (penetrated / penetrating /
  mounted / carrying / swallowed / none); arousal alone is never intimacy and
  the prompt says so. Plus a Harmony finalizer on `User.SortGrabbables` that
  swallows the game's per-physics-frame `BreedingStation.CanUse` NRE (null
  `station.info` after a body dies mid-mount) with a throttled log.
- 2026-11-15: Ollama keep-alive heartbeat — `[Ollama].KeepAlive` (default
  `30m`): the watcher pings `/api/generate` with an empty prompt + explicit
  `keep_alive` (Ollama's documented keep-warm call) roughly every half-window,
  so the model never unloads mid-session. `-1` pins, `off` disables; pure
  parse/cadence in `OllamaArgs.KeepAliveSeconds`/`KeepAlivePingSecs`.
- The console turn engine lives in pure `src/ConsoleTurnCore.cs` behind an
  `IConsoleTurnEnv` seam (`Console.cs` keeps only the game wiring), and
  `tests/test_turncore.cs` drives whole agent turns with a scripted fake LLM +
  fake world; `tests/test_soak.cs` is the long-horizon soak (3 agents ×
  `SOAK_ROUNDS` turns over pathological replies — CI's nightly schedule scales
  it to 2000). 34 C# suites total.
- v1.2.3 (2026-11-05): new default profile — rapid/immersive/Ollama-first.
  Shipped defaults now reflect a well-played setup (no existing config file is
  touched — BepInEx only writes a key on first launch). Ollama adoption
  (`[Ollama] Enabled` + `AutoEndpoint`) ships ON so the mod routes through your
  Ollama (idles harmlessly when none is running); `Model` stays the neutral
  `local-model`. Turn cadence/immediacy: `ThinkInterval` 0.4→0.1,
  `Temperature` 0.3→0.8, `PlanStepDelay` 0.35→2, `PlanMaxSteps` 8→2. Immersion:
  `MaxTokens` 1024→18096, `ImageEveryNTicks` 6→2, `[Vision] Stereo`→on,
  `RayCount` 9→18, `RayRange` 25→32, `RadarSize` 10→30, `RadarScale` 1.2→0.25.
  Console/concurrency: `[Console] MaxRounds` 3→5, `[Console] MaxTokens`
  256→4096, `ParallelCalls` 2→8, `MaxNPCs` 1→4. The opt-in adult features
  (`SwallowEnabled`/`SwallowAgentEat`/`SwallowPlayerVictims`) stay OFF by
  default — that safety pillar is unchanged. `ornith-1.5:35b` is recommended
  higher (🟡2) in docs/MODELS.md as the default-recommended model. NOTE:
  `IdentityBot` was deliberately left OFF (multiplayer safe default).
- v1.2.0 shipped: bundled-BepInEx releases, tiered console help + failure
  escalation, wired `skill` command + built-in navigation skills, README/INSTALL
  rework.
- v1.2.2 (2026-11-04): server-stability + console-log hardening. `ps` now lists
  every other kobold (player/agent/wild, classified) instead of silently
  dropping wild or not-yet-named bodies — a tasked target like "go eat Flint"
  was invisible when Flint was a wild NPC. Commentary worker got a busy guard
  (it had none, so threads stacked under a slow server) and the `model_unloaded`
  retry was cut from 3×4s re-POSTs to one quick retry + defer (it was hammering a
  reloading server). Console `now:` clock rebuilds every 5s and the state anchor
  is re-emitted only when it/its events changed — the per-tick "now" flood is gone.
- v1.2.1 (2026-11-04): `Json.Write` hardened into a depth-capped
  map/array/object builder — any `IDictionary`, `KeyValuePair`, struct fields —
  fixing the "System.Collections…" type-name leak that reached tool responses
  and logs. Same release: `Json.Parse` decodes `\uXXXX` string escapes (Go
  servers HTML-escape `<>&`; the gap registered the name "u003cthe" from a
  mangled template echo), the name prompt's final line uses a concrete
  example name instead of an angle-bracket placeholder, the salvage path's
  act-schema `params` dict flattens instead of ToString-ing (the
  "echo System.Collections…" parrot loop), the WebUI terminal renders
  multipart messages, the eater's swallow state got its own `Digesting` flag
  (it was set to `Swallowed` — the predator read victim text), and the
  name flow no longer names kobolds out of reasoning words. Next-up notes
  (if any) go in the repo's plan files or CHANGELOG, not here.
