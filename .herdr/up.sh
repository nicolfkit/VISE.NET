#!/usr/bin/env bash
# Start the worker panes next to the calling (orchestrator) pane. Safe to re-run.
set -euo pipefail
[ "${HERDR_ENV:-}" = 1 ] || { echo "run this inside a herdr pane" >&2; exit 1; }
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
source "$ROOT/.herdr/env.sh"
mkdir -p "$ROOT/.tools/bin" "$ROOT/.herdr/reports"

split() { # <target-pane> <right|down> -> new pane id
  herdr pane split "$1" --direction "$2" --cwd "$ROOT" --no-focus \
    | python3 -c 'import json,sys; print(json.load(sys.stdin)["result"]["pane"]["pane_id"])'
}

start() { # <name> <kind> <target-pane> <direction>
  if herdr agent get "$1" >/dev/null 2>&1; then echo "$1 already running"; return; fi
  local pane; pane="$(split "$3" "$4")"
  herdr pane rename "$pane" "$1" >/dev/null
  herdr pane run "$pane" "source .herdr/env.sh" >/dev/null
  sleep 1
  if [ "$2" = claude ]; then
    herdr agent start "$1" --kind claude --pane "$pane" --timeout 90000 -- \
      --permission-mode auto \
      --disallowedTools AskUserQuestion EnterPlanMode ExitPlanMode >/dev/null
  else
    # never prompt; writes limited to the repo; network on for NuGet/tool downloads
    herdr agent start "$1" --kind codex --pane "$pane" --timeout 90000 -- \
      -a never -s workspace-write \
      -c model_reasoning_effort=high \
      -c sandbox_workspace_write.network_access=true \
      -c "projects={\"$ROOT\"={trust_level=\"trusted\"}}" >/dev/null
  fi
  herdr agent prompt "$1" "You are the worker '$1'. Read AGENTS.md and .herdr/roles/$1.md. Do not start work yet. Verify your environment with: source .herdr/env.sh && dotnet --version && touch .tools/.probe-$1 . Then reply READY or the exact error." --wait --timeout 180000 >/dev/null
  echo "$1 started in $pane"
}

pane_of() { herdr agent get "$1" | python3 -c 'import json,sys; r=json.load(sys.stdin)["result"]; print(r.get("agent",r)["pane_id"])'; }

# 2x2: orchestrator | managed  /  native | qa
start managed codex  "$HERDR_PANE_ID" right
start native  claude "$HERDR_PANE_ID" down
start qa      codex  "$(pane_of managed)" down
