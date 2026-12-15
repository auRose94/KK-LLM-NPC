#!/usr/bin/env bash
# Run the unit test suites: the pure-C# ones (no Unity/BepInEx/game install
# required), plus the python config-linter selftest when python3 exists.
#
# Usage:
#   ./run_tests.sh              # run everything
#   ./run_tests.sh json path    # run only the named suites
#
# Exits 0 only if EVERY runnable suite passes. (Suites must not use
# "exit code = failure count": 256 failures wraps to 0 and reports success.)
#
# Adding a suite: add a line to the run_suite calls below. Suites must be
# self-contained pure C# (see tests/README.md).
set -uo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

OUT="${TMPDIR:-/tmp}/kkllmnpc-tests.$$"
mkdir -p "$OUT"
trap 'rm -rf "$OUT"' EXIT

if ! command -v mcs >/dev/null 2>&1; then
  echo "ERROR: mcs not found. Install mono-complete (Debian/Ubuntu: apt install mono-complete)." >&2
  exit 127
fi
if ! command -v mono >/dev/null 2>&1; then
  echo "ERROR: mono not found. Install mono-complete." >&2
  exit 127
fi

FAILED=0
PASSED=0
declare -a FAILED_SUITES=()

# Optional suite-name filters from the command line (exact or prefix match):
#   ./run_tests.sh json path   → runs only json + pathcore.
FILTERS=("$@")
want_suite() {
  [ ${#FILTERS[@]} -eq 0 ] && return 0
  local name="$1" f
  for f in "${FILTERS[@]}"; do
    case "$name" in
      "$f"|"$f"*) return 0 ;;
    esac
  done
  return 1
}

# run_suite <name> <test files...> -- <src files...>
run_suite() {
  local name="$1"; shift
  want_suite "$name" || return 0
  local tests=() srcs=()
  local seen_sep=0
  for arg in "$@"; do
    if [ "$arg" = "--" ]; then seen_sep=1; continue; fi
    if [ $seen_sep -eq 0 ]; then tests+=("$arg"); else srcs+=("$arg"); fi
  done

  printf '\n=== %s ===\n' "$name"

  # -warnaserror is deliberately OFF: legacy suites have unused-variable
  # warnings. Compile warnings are a separate concern from test failures.
  if ! mcs -target:exe -out:"$OUT/$name.exe" "${tests[@]}" "${srcs[@]}" 2>"$OUT/$name.build"; then
    echo "  BUILD FAILED"
    sed 's/^/    /' "$OUT/$name.build"
    FAILED=$((FAILED + 1))
    FAILED_SUITES+=("$name (build failed)")
    return
  fi
  # Surface compile warnings without failing the run.
  if [ -s "$OUT/$name.build" ]; then
    local warns
    warns=$(grep -c 'warning CS' "$OUT/$name.build" 2>/dev/null || echo 0)
    if [ "$warns" != "0" ]; then
      echo "  (${warns} compile warning(s) — see run_tests.sh output)"
      grep 'warning CS' "$OUT/$name.build" | sed 's/^/    /'
    fi
  fi

  mono "$OUT/$name.exe"
  local rc=$?
  if [ $rc -ne 0 ]; then
    echo "  => FAILED (exit $rc)"
    FAILED=$((FAILED + 1))
    FAILED_SUITES+=("$name")
  else
    PASSED=$((PASSED + 1))
  fi
}

# Suites that need no game assemblies — these are what CI runs.
run_headless_suites() {
  run_suite json        tests/test_json.cs tests/test_json_standalone.cs -- src/Json.cs
  run_suite textutil    tests/test_textutil.cs -- src/TextUtil.cs
  run_suite pathcore    tests/test_pathcore.cs -- src/PathCore.cs
  run_suite voxelqt     tests/test_voxelquadtree.cs -- src/VoxelQuadtree.cs
  run_suite goalresolver tests/test_goalresolver.cs -- src/PathCore.cs
  run_suite contextcore tests/test_contextcore.cs -- src/ContextCore.cs src/Json.cs src/Constants.cs
  run_suite chat        tests/test_chat_similarity.cs -- src/ChatSimilarity.cs
  run_suite console     tests/test_console_shell.cs -- src/ConsoleShell.cs src/ConsolePipe.cs src/Manual.cs src/Calc.cs src/DataRecord.cs src/ChatSimilarity.cs src/Json.cs
  run_suite turncore    tests/test_turncore.cs -- src/ConsoleTurnCore.cs src/ConsoleShell.cs src/ConsolePipe.cs src/Manual.cs src/Calc.cs src/DataRecord.cs src/ChatSimilarity.cs src/Json.cs src/ModelFamilies.cs src/TextUtil.cs src/Constants.cs
  run_suite soak        tests/test_soak.cs -- src/ConsoleTurnCore.cs src/ConsoleShell.cs src/ConsolePipe.cs src/Manual.cs src/Calc.cs src/DataRecord.cs src/ChatSimilarity.cs src/Json.cs src/ModelFamilies.cs src/TextUtil.cs src/Constants.cs
  run_suite consolepipe tests/test_consolepipe.cs -- src/ConsolePipe.cs src/ConsoleShell.cs src/DataRecord.cs src/ChatSimilarity.cs src/Json.cs
  run_suite datarecord  tests/test_datarecord.cs -- src/DataRecord.cs src/Json.cs
  run_suite decisionparse tests/test_decisionparse.cs -- src/DecisionParse.cs src/Guidance.cs src/Json.cs
  run_suite compass     tests/test_compass.cs -- src/Compass.cs
  run_suite swallow     tests/test_swallow.cs -- src/SwallowLogic.cs
  run_suite drunkcore   tests/test_drunkcore.cs -- src/DrunkCore.cs
  run_suite spectate    tests/test_spectate.cs -- src/SpectateLogic.cs src/L10nCore.cs src/Json.cs
  run_suite httpretry   tests/test_httpretry.cs -- src/HttpRetry.cs src/Json.cs
  run_suite safehttp    tests/test_safehttp.cs -- src/SafeHttp.cs src/WebSecurityCore.cs
  run_suite modelfamilies tests/test_modelfamilies.cs -- src/ModelFamilies.cs
  run_suite thinkloop tests/test_thinkloopcore.cs -- src/ThinkLoopCore.cs
  run_suite memory_compaction tests/test_memory_compaction.cs -- src/MemoryCompaction.cs src/TextUtil.cs
  run_suite truncatedargs tests/test_truncated_args.cs -- src/TruncatedArgs.cs src/Json.cs
  run_suite ollama tests/test_ollama.cs -- src/OllamaArgs.cs src/Json.cs
  run_suite lmstudio tests/test_lmstudio.cs -- src/LMStudioArgs.cs src/OllamaArgs.cs src/Json.cs
  run_suite octreenav tests/test_octreenav.cs -- src/OctreeNav.cs src/Constants.cs
  run_suite sceneknowledge tests/test_sceneknowledge.cs -- src/SceneKnowledgeCore.cs src/Json.cs
  run_suite vorepersona tests/test_vorepersona.cs -- src/VorePersonaCore.cs
  run_suite consent    tests/test_consent.cs -- src/ConsentDetector.cs
  run_suite contact    tests/test_contact.cs -- src/ContactCore.cs
  run_suite modhooks   tests/test_modhooks.cs -- src/ModHooksCore.cs
  run_suite l10n       tests/test_l10n.cs -- src/L10nCore.cs src/Json.cs
  run_suite promptresolve tests/test_promptresolve.cs -- src/PromptSource.cs
  run_suite speechclean tests/test_speechclean.cs -- src/SpeechClean.cs src/Json.cs
  run_suite speechbudget tests/test_speechbudget.cs -- src/SpeechBudgetCore.cs
  run_suite timeline   tests/test_timeline.cs -- src/TimelineCore.cs
  run_suite websecurity tests/test_websecurity.cs -- src/WebSecurityCore.cs
  run_suite fuzz       tests/test_fuzz.cs -- src/Json.cs src/ConsoleShell.cs src/ConsolePipe.cs src/Manual.cs src/Calc.cs src/DataRecord.cs src/ChatSimilarity.cs src/SpeechClean.cs
}

# Every *.cs in tests/ must be reachable from a run_suite line above, otherwise a
# new test file would silently never run. Suites needing game assemblies go in
# the skip list below instead.
audit_coverage() {
  local declared
  declared=$(grep -oE 'tests/test_[a-z0-9_]+\.cs' "$0" | sort -u)
  local orphan
  orphan=$(for f in tests/test_*.cs; do
             echo "$declared" | grep -q "$f" || echo "$f"
           done)
  if [ -n "$orphan" ]; then
    echo "  WARN: test file(s) not wired into run_tests.sh:"
    echo "$orphan" | sed 's/^/    /'
  fi
}

printf 'KK-LLM-NPC unit tests (pure C#)\n'
run_headless_suites "$@"
audit_coverage

# Python tooling gate: the config linter's parser selftest (stdlib only, so
# ubuntu-latest runners need no setup; skipped silently where python3 is absent).
if command -v python3 >/dev/null 2>&1; then
  if want_suite lint_config || [ ${#FILTERS[@]} -eq 0 ]; then
    printf '\n=== lint_config (python) ===\n'
    if python3 tools/lint_config.py --selftest; then
      PASSED=$((PASSED + 1))
    else
      FAILED=$((FAILED + 1))
      FAILED_SUITES+=("lint_config (python)")
    fi
  fi
fi

printf '\n========================================\n'
if [ $FAILED -eq 0 ]; then
  printf 'ALL SUITES PASSED (%d suite(s))\n' "$PASSED"
  exit 0
fi
printf '%d suite(s) FAILED: %s\n' "$FAILED" "${FAILED_SUITES[*]}"
exit 1
