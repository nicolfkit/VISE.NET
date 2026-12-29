# Offline tests

On Linux x64 with GCC and the .NET 10 SDK, run from the repository root.

```bash
source .herdr/env.sh   # local agent checkout
bash tests/run.sh
```

The script compiles `layout.c` against both ABI headers and passes its output to
a Release console runner. The runner compares sizes and field offsets before
calling any function pointers. Add entries to `layout.c` when extending the ABI.

MSBuild stages the fixture DLLs outside the runner's default load context. Each
scenario installs its own copies in a temporary directory alongside an isolated
config directory. The mock calls the real cdecl entry point, delivers synchronous
events and ticks, and invokes keyboard and HUD callbacks from worker threads.
No game, native plugin, or external test packages are required.

The settings fixture logs its values from OnLoad and OnSettingsChanged. Its two
builds have the same assembly name and version but log different markers. The
runner overwrites the installed DLL during a session, checks registration cleanup
and forces collection of the previous load context. Watcher tests use real
filesystem events and pump ticks with a five-second timeout per operation.
They check the default auto-reload behavior, ignored log writes and directory
timestamps, manifest changes, and unload order when a folder is renamed.
The fixture can also increment a setting every tick to exercise batched writes,
periodic checkpoints, and flushing on reload or shutdown.

The mock records the native calls used to disable controls on each open tick.
The expected IDs come from `disableGameControlsWhileOpen` in
`2b9fe256:plugins/vise-console/src/plugin.cpp`. The suite checks the call
arguments, thread and timing. Actual game input suppression and the Windows
capture export require separate integration checks.

MenuProbeMod compiles VISE Menu's sources with fake game calls and fake process
memory, and runs the garage, tuning and training checks inside the host. It logs
`gp ok` or `gp FAIL` lines and changes native returns with a `qa.native` event.
Each test install has its own runner folder holding `dotnet/`.

HudMod and NativeMod cover the public HUD, canvas, held-key, capture, typed
native and joaat APIs. HudMod replays game backdrops on ABI 1.10 and 1.11,
including unavailable artwork and a missing or truncated callback.
ViseMenu is loaded as a real mod: F4 opens it, every
registered page is resolved, and a tick-driven disable restores wanted state.
Native fakes keep only counts and a 64-call watch list. `tests/run.sh` sets
`DOTNET_GCHeapHardLimit=0x80000000`.

## Menu captures

Each run writes ordered JSON arrays to `build/ui/` at 1920×1080. The main views
are `mods.json`, `mod.json`, `settings.json` and `manager.json`. Additional
captures show text entry, key capture and colour editing in `text.json`,
`key.json` and `color.json`.

Each command has `op,x,y,w,h,rgba,text,size,weight,align,rounding`. Coordinates
and text size are pixels, and colours are arrays of RGBA floats from 0 to 1.
The numeric alignment and weight match `vise.h`. Text measurements approximate
glyph widths, so these captures are for inspecting layout and draw order.

- `rect`, `outline` and `gradient` use the top-left corner and dimensions.
  Gradients also include `rgbaEnd` and `direction` (0 horizontal, 1 vertical).
- `line` ends at `(x + w, y + h)`. Lines and outlines use `thickness`.
- `text` uses `x,y` as its alignment anchor.
- `pushClip` and `popClip` delimit clipped drawing.
- `canvas` draws an uploaded RGBA8 image. Extra fields are `canvasId`,
  `canvasWidth`, `canvasHeight` and `pixelHash`.

`tests/upstream.sh` builds throwaway git repositories and checks
`tools/check-upstream.sh` for exit codes 0, 10 and 20, a missing header, and an
unreachable remote. `tests/run.sh` runs that script unless
`VISE_UPSTREAM_NESTED=1`, which the compatibility check sets when it re-runs the
suite against a copied tree.

A failing check prints the current session's host logs and returns a nonzero exit code.
