# VISE.NET {{VERSION}}: writing mods (reference for language models)

This file is generated and complete: it lists every type and member a mod can use.
If something is not here, it does not exist. Do not invent APIs, natives or hashes,
and say so when a request needs something VISE.NET does not offer.

## What it is

VISE is a modloader for offline single-player GTA VI runners. VISE.NET lets mods be
written in C# (.NET 10) instead of C++ or Luau. The only API is `Vise.dll`. Other VISE
languages' APIs (`vise.*` in Luau, `vise::` in C++) do not exist in C#.

## Project and install

The folder, DLL and project name must match. The `VISE.NET` package comes from the project's
GitHub releases (not nuget.org): put the `.nupkg` in a folder and run
`dotnet nuget add source <folder>` once. Without it, use
`<Reference Include="Vise" HintPath="<runner>/dotnet/host/Vise.dll" Private="false" />`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="VISE.NET" Version="{{VERSION}}" />
  </ItemGroup>
</Project>
```

`dotnet publish -c Release -o out`, then copy `out/` to `dotnet/mods/<Name>/`. The
in-game manager (F3) loads and hot-reloads it. Errors and `Context.Log` go to `vise.log`.
The sample below relies on `ImplicitUsings`. Add `using Vise;` in every mod file, and
`using Vise.Interop;` for `Status` and `NativeCtxV1`.

## Rules (breaking these freezes or crashes the game, or disables the mod)

- One public `ViseMod` subclass per DLL, with a public parameterless constructor.
- All callbacks run on the game's script thread. Keep them short.
- Never block on a task (`.Result`, `.Wait()`, `GetResult()`). `await` continues on a later tick.
- The next `OnTick` can start before an earlier `await` finishes: guard long work with a flag.
- Do not call natives from `Task.Run` or other threads, or from `OnLoad`. Check `Context.CanInvokeNatives`.
- Catch exceptions on background threads: an unhandled one ends the game process.
- `OnUnload` must finish synchronously, undo the mod's game changes and stop its timers and threads.
- A mod whose callbacks fail three times is disabled.
- Never use VISE script fibers.

## Settings (shown in the F3 manager, saved automatically)

Return the same object from `Settings` every time. Public properties with `[Setting]` and a
public setter are editable: `bool`, `int`, `long`, `float`, `double`, `string`, non-flags
enums, `KeyBind`, `SettingColor`. Others are read-only. `[SettingRange]` clamps numbers,
`[SettingOptions]` makes a string a list. `[SettingAction]` turns a public parameterless
`void` method into a button. Saved values are applied before `OnLoad`; later edits call
`OnSettingsChanged(propertyName)`. Saved to `dotnet/config/<ModFolder>.json`.

## Keys, HUD and input

- Virtual keys are Windows codes: `'A'`-`'Z'`, `'0'`-`'9'`, F1 = `0x70`, Esc = `0x1B`,
  Enter = `0x0D`, arrows = `0x25`-`0x28`. F3 belongs to the manager; F4 and Insert to VISE Menu.
- Shortcuts: `Context.OnKeyPressed(() => Shortcut, Handler)`. Raw keys: override `OnKeyPressed`.
- HUD: build a new `HudFrame` in `OnTick` and call `Context.SubmitHud(frame)` every tick it should
  show. Design surface 1920x1080. Text, rectangles, gradients, lines and RGBA canvases only.
  Needs the `overlay_draw` capability.
- Menus: `Context.TryCaptureInput(toggleKey)` on a tick, draw only while `Context.HasInputCapture`,
  `Context.ReleaseInput()` to close. `lockGameControls: false` captures keys but leaves game controls on. There is no built-in widget toolkit: draw your own.

## Events and capabilities

`Context.Subscribe(name, (name, json) => ...)` and `Context.Emit(name, json)`. `"*"` gets all.
VISE itself sends `vise:ped_spawn`, `vise:vehicle_spawn` and `vise:vehicle_shop` (payload
`{"vehicle":<joaat of "<model>_base_spec">,"shop_types":[..]}`, only if subscribed by name).
`Context.HasCapability` names: `overlay`, `overlay_draw`, `script_tick`, `natives`,
`target_image`, `events`, `fibers`, `keyboard`, `pause_menu`, `log_read`. A capability
existing in VISE does not mean VISE.NET has an API for it: there is none for pause menu
entries, function hooks, fibers or log reading.

## Calling the game

There is no typed wrapper for game functions: call natives by 64-bit hash.

```csharp
if (Context.CanInvokeNatives &&
    Context.ResolveNativeName("MISC::GET_GAME_TIMER", out ulong hash) == Status.Ok) // using Vise.Interop;
{
    NativeResult result = Context.Call(hash);
    if (result.Ok && result.Count > 0)
        Context.Log($"{result.UInt32} ms");
}
```

- Use only signatures verified for the running build (`Context.GetTargetImage()?.Build`,
  normally `1.0.2.1`). A wrong signature can crash the game. If you do not know a native's
  signature or hash, say so instead of guessing.
- Entity handles are two cells (`NativeHandle`), `Vector3` is two cells, strings are UTF-8.
  Pass `new NativeOut<T>()` for output pointers.
- `NativeResult` holds two return cells. For more, use `InvokeNative` with raw `ulong` cells
  and a `returns` span of at least `NativeCtxV1.MaxReturns`.
- `ViseContext.Joaat("name")` gives model and item hashes.

## VISE built-in natives

Added by VISE itself and called like any other native, by the hash below:
`Context.Call(0x5649534553554231UL, "Hello", 3000)`. Signatures are upstream's notes,
written for C++: `pos` is a `Vector3`, handles are `NativeHandle`, out parameters are
`NativeOut<T>`. They need a VISE release that has them, so check `Status`.

{{BUILTINS}}

## Complete public API

Bodies are omitted.

```csharp
{{API}}
```

## Full example: HelloMod

```csharp
{{HELLOMOD}}
```
