# Contract: built-in mod manager (v0.2)

## Placement
`src/Vise.Manager/` -> `Vise.Manager.dll`, shipped in `dotnet/host/` and driven by
`Vise.Host`. It is part of the host, not a mod in `mods/`.

## Public API (Vise.dll), what mod authors see

    public abstract class ViseMod {
        public virtual object? Settings => null;              // any object; same instance every call
        public virtual void OnSettingsChanged(string name) {} // property name, on the tick thread
    }
    [Setting(string label)]        property; optional Description, Category, Order
    [SettingRange(double min, double max)]  numbers; optional Step
    [SettingOptions(params string[])]       string picked from a list
    [SettingAction(string label)]  public parameterless void method: a button
    public readonly record struct KeyBind(int VirtualKey, KeyModifiers Modifiers); // None = 0
    [Flags] public enum KeyModifiers { None, Shift = 1, Ctrl = 2, Alt = 4 }
    public readonly record struct SettingColor(byte R, byte G, byte B, byte A = 255);
    Context.OnKeyPressed(Func<KeyBind> bind, Action handler) -> IDisposable  // on the tick thread;
                                   // not delivered while the menu is open

Editable types: bool, int, long, float, double, string, enum (non-[Flags]),
KeyBind, SettingColor. Any other [Setting] type is shown read-only, never an error.

## Persistence
`<runner>/dotnet/config/<ModFolder>.json`, applied before `OnLoad`, saved on
change (atomic replace, debounced is fine). Missing, extra, out-of-range or
corrupt values keep the default / clamp, and log; they never fail a mod.
Manager state (disabled mods, auto-reload, menu key): `dotnet/config/manager.json`.
Do not use serializers that cache mod types (that pins the load context).

## Hot reload
Mod assemblies are loaded from memory so files can be overwritten while running.
Reload = OnUnload, remove every registration, unload the context, load again; a
failed load leaves the mod listed as failed with its error. Auto-reload watches
`mods/` (on by default), debounced; only DLL and dependency-manifest changes and
folders appearing or disappearing count; watcher threads only set flags. New folders appear and removed
ones disappear without a restart. A changed `Vise.dll` needs a restart.
Old load contexts must actually be collectable.

## Menu
F3 toggles (key is a manager setting). Keyboard only: Up/Down, Left/Right adjust,
Enter select, Backspace/Esc back. Views: mod list with status (loaded, disabled,
failed + reason); mod page (version, author, enable/disable, reload, settings);
settings page (grouped by Category, description of the selected row, a control
per type, reset to default); manager page (reload all, rescan, auto-reload, key).
Long lists scroll. Scales with the viewport.

## Threads (hard rules)
- key callback (window thread): only enqueue input and do the capture safety below.
- tick thread: everything that touches mods, settings, files or menu state; it
  publishes an immutable view snapshot.
- HUD callback (render thread): draws the latest snapshot and nothing else.
- Every callback catches everything.

## Input capture
While open, call `vise_core_set_input_capture(1)` (export of vise_core.dll, see
`git show 2b9fe256:plugins/vise-console/src/plugin.cpp` for use and text input);
absent export = run without capture.
That capture only swallows window messages: while the menu is open also disable
game controls every tick, as vise-console does (native 0xF863094301664992, when
`natives` is present). ALWAYS release it on close, shutdown and
error. Ticks can stop (pause, loading): if the menu is open and no tick has run
for 500 ms, F3/Esc in the key callback closes and releases capture directly.

## Degraded hosts
Null register_hud/register_key or missing capability: log once, load mods anyway.
