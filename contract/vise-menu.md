# VISE Menu: C# port of upstream `plugins/vise-menu`

Source of truth: `git show 2b9fe256:plugins/vise-menu/<path>`. MIT; keep the
upstream credits (README.md, PREVIEW_NOTICES.md) in `src/Vise.Menu/NOTICES.md`.
Offline single-player only, same as upstream.

## Shape
- Project `src/Vise.Menu/`, assembly `ViseMenu`, installed as `dotnet/mods/ViseMenu/`.
  It is an ordinary mod: it uses only the public `Vise` API, so the manager can
  reload and disable it. Anything it needs that mods lack is added to that API.
- Keys follow upstream (F4/Insert open, arrows/numpad, Enter, Backspace, F6).
- Preferences (theme, width, position, toggle key, ...) use `ViseMod.Settings`.
  Saved data (garage, locations, favourites, bindings) goes under `dotnet/config/ViseMenu/`.
- Drawn with the public HUD API. No own D3D overlay.

## Public API the mod needs (added to `src/Vise`, documented in README)
HUD drawing submitted from the tick thread (snapshot rendered on the render
thread); input capture plus game-control suppression, shared safely with the
mod manager; held-key state; typed native calls (int, float, bool, string,
handle, vector out-params) and joaat. No mod code on the render or window thread.

## Code layout (so pages can be ported in parallel)
- `src/Vise.Menu/Framework/`: pages, rows (action, toggle, slider, choice,
  submenu, text input), search, toasts, themes, per-tick features that run while
  the menu is closed, restore-on-unload.
- `src/Vise.Menu/Pages/<Area>/`: one folder per upstream area, registering its
  own pages with no central switch.
- `src/Vise.Menu/Data/`: catalogs converted mechanically from upstream headers by
  a committed script in `src/Vise.Menu/tools/`, never retyped.
- Page ids and row labels match upstream, so parity can be checked.

## Rules
- Natives only on the tick thread; long operations are tick state machines.
- Every state a toggle changes is restored on disable, reload and unload.
- Keep upstream's safety behaviour (version gating, clamps, confirm-twice,
  crash-guard for persisted toggles).
- A feature that cannot be ported yet is left out of the menu, never shown as a
  dead row, and listed in the parity file `src/Vise.Menu/PARITY.md`.
