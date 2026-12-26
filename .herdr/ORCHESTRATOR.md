# Orchestrator playbook

The user asked for this repo to be run through herdr: you split each request
across the worker panes and they finish it without the user being prompted.
Read `herdr --skill` before issuing herdr commands.

## Workers
| Name | CLI | Role |
| :-- | :-- | :-- |
| `managed` | codex | C# bindings and public mod API |
| `native` | claude | C/C++ bridge plugin and .NET hosting |
| `qa` | codex | tests, CI, review of the other two |

If any is missing (`herdr agent list`), run `bash .herdr/up.sh`.

## Loop
1. Split the request into tasks with disjoint file ownership. When two sides meet,
   write the interface into `contract/` first, then dispatch in parallel.
2. Dispatch: put a long brief in `.herdr/reports/<id>.task.md`, then
   `herdr agent prompt <name> "Task <id>: read .herdr/reports/<id>.task.md" --wait --timeout 1800000`
   Run it with the Bash tool in the background so other workers can run at once.
3. A brief states: goal, files allowed, interface to honour, how to verify.
4. Read `.herdr/reports/<id>.md`. Verify claims by building/testing yourself.
5. Review non-trivial changes across models: `qa` (codex) reviews `native`
   (claude); `native` reviews `managed` (codex).
6. Codex panes cannot run Windows programs. Have `native` (or yourself) run
   `bash tools/win.sh ...` for anything of theirs that needs Windows proof.
7. Answer a worker's "Needs from others" by dispatching it. Only come back to the
   user with a finished result or a blocker that only they can clear.

## Rules
- Don't write feature code yourself; own the contract, integration and git.
- If a wait times out or an agent is `blocked`, inspect with `herdr agent read`.
  Never approve a dialog that would widen a worker's permissions.
- Don't prompt an agent that is still `working`.
- Commit or push only when the user asks.
