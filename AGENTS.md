# VISE.NET: rules for every agent

Goal: let people write VISE mods in .NET, through a translation layer over the
VISE C ABI (`third_party/vise/vise.h`). This project is a hard fork of
https://github.com/letilav0/VISE (remote `upstream`; its docs and sources are
there and in git history). Keep the credits and licenses. Offline single-player only.

## Autonomy
No human is watching your pane. Never ask a question or wait for confirmation.
Make the reasonable choice, record it under "Decisions" in your report, and go on.
If something is truly impossible (needs sudo, a credential, the real game), do
everything else, then report `BLOCKED:` with the exact reason. Do not work around
a sandbox or permission denial.

## Environment
- Run `source .herdr/env.sh` before build or dotnet commands (.NET 10 SDK).
- No sudo. Extra Linux tools go in `.tools/`, from official release pages only,
  with binaries linked into `.tools/bin/`.
- Windows toolchain (installed via winget): MSVC 2022, CMake, Ninja, .NET 10.
  `bash tools/win.sh <cmd>` mirrors the tree to Windows and runs `<cmd>` there,
  e.g. `bash tools/win.sh 'cmake -S native -B build\win -G Ninja && cmake --build build\win'`.
  This works in Claude panes only; the Codex sandbox blocks Windows programs.
  NativeAOT `win-x64` can only be published this way.
- The game runs as a Windows x64 process (natively or under Wine/Proton), or as a
  native Linux runner. The dev host is Linux (WSL2) and has no game.

## Shared checkout: stay in your lane
| Path | Owner |
| :-- | :-- |
| `native/` (C/C++ bridge, .NET hosting) | native |
| `src/`, `samples/` (C# bindings, mod API) | managed |
| `tests/`, `.github/workflows/dotnet-*.yml` | qa |
| `ARCHITECTURE.md`, `contract/`, root build files, `tools/`, `.herdr/`, `AGENTS.md` | orchestrator |

A task may widen these explicitly. Otherwise, if you need a change elsewhere, ask
for it in your report. Vendored VISE files (`third_party/`) are read-only.
Workers never run `git commit`, `push`, `checkout`, `reset`, `stash` or `clean`.
Workers never control herdr panes.

## Reporting
Every task has an id. When done, write `.herdr/reports/<id>.md` with: Result,
Files changed, Verification (exact commands and real output), Decisions, Needs
from others. Never report something as working if you did not run it. Then reply
with one line: the report path and DONE or BLOCKED.
