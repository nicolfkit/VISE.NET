# VISE.NET
[![BuyMeACoffee](https://raw.githubusercontent.com/pachadotdev/buymeacoffee-badges/main/bmc-donate-yellow.svg)](https://buymeacoffee.com/nicolfkit)

**Write [VISE](https://github.com/letilav0/VISE) mods in C#.**

VISE.NET is a .NET 10 API for the VISE modloader. You write an ordinary class library, drop the DLL into a folder, and it runs inside the game. It is for offline single-player only.

> [!IMPORTANT]
> VISE.NET is an early version. The plugin has loaded in the game, but most of its testing is against a simulated VISE host. Expect the API to change.
>
> Mods run inside the game process with your user's permissions. Install only mods you trust.

## What mods can do

| Feature | API |
| :-- | :-- |
| Edit settings in game | `Settings`, `[Setting]`, `[SettingAction]`, `OnSettingsChanged` |
| Handle shortcuts and held keys | `Context.OnKeyPressed`, `OnKeyPressed`, `Context.IsKeyDown` |
| Draw a HUD or open a menu | `HudFrame`, `Context.SubmitHud`, `Context.TryCaptureInput` |
| Write to `vise.log` | `Context.Log` |
| Run code every game tick | `OnTick` |
| Spread work over ticks | `await` |
| Send and receive VISE events | `Context.Subscribe`, `Context.Emit` |
| Call game natives by hash or name | `Context.ResolveNativeName`, `Context.Call`, `Context.InvokeNative` |
| Check what the host supports | `Context.HasCapability`, `Context.GetTargetImage` |

Pause menu entries, function hooks and native Linux runners are outside the current API.

## Requirements

- Windows x64.
- A runner with VISE already installed (ABI 1.10 or later in the 1.x series).
- The .NET 10 x64 runtime. The installer includes it.

VISE.NET has been checked against VISE 1.3.0, whose `vise.h` (ABI 1.11) is the one vendored here. It also still loads on VISE 1.1.0; features added in ABI 1.11, such as `HudFrame.GameBackdrop`, fall back there. A daily GitHub workflow compares the newest VISE release with `third_party/vise/` and opens an issue when there is something to review. Run `bash tools/check-upstream.sh` to check by hand. The check covers the plugin interface, not new VISE Menu features, which have to be ported separately.

## Install

Downloads are on the [releases page](https://github.com/nicolfkit/VISE.NET/releases). If none is listed yet, [build the installer](#build-from-source).

**Windows**

1. Close the game.
2. Run `VISE.NET-<version>-Setup.exe` and choose your runner folder, the one holding `plugins\` and `vise_core.dll`.
3. Start the game and look in `vise.log` for `[HelloMod] Hello from .NET!`.

To install by hand, extract `VISE.NET-<version>-windows-x64.zip` into the runner folder. To uninstall, use Windows' installed apps list, or delete `plugins\vise-dotnet.asi` and the `dotnet` folder.

**Linux, for runners under Wine or Proton**

Download `install.sh` from the release, then give it the runner folder:

```bash
bash install.sh "/path/to/runner"
bash install.sh --uninstall "/path/to/runner"
```

It downloads the latest release, checks its SHA-256 and extracts it. It needs `curl`, and `unzip` or Python 3. Native Linux runners are not supported, because the plugin is Windows only.

```text
<runner folder>/
  plugins/
    vise-dotnet.asi          the plugin VISE loads
  dotnet/
    host/                    Vise.Host.dll, Vise.Manager.dll, Vise.dll and their config
    config/                  manager.json and per-mod settings
    runtime/                 private .NET runtime (optional)
    mods/
      HelloMod/HelloMod.dll  one folder per mod
```

A runtime in `dotnet/runtime/` is used before one installed on the machine.

## In-game mod manager

Press **F3** to open or close the manager. Select a mod to see its version, author, and status. Enable or disable it, reload it, or open **Settings**. A failed mod stays listed with its error. Check `vise.log` for the full details.

| Key | Action |
| :-- | :-- |
| Up / Down | Move through the list |
| Left / Right | Adjust a number, switch a choice, toggle a setting, or change a colour channel |
| Enter | Open a page, toggle a switch, run a button, or cycle the selected RGBA channel |
| Enter on a text field | Edit with US-layout keys, use Backspace to erase, Enter to save, or Esc to cancel |
| Enter on a shortcut | Press the new key combination, Esc to cancel, or Delete to clear a mod shortcut |
| Delete on a setting | Restore its default. The last row resets the entire page |
| Esc / Backspace | Go back |

**Auto-reload is on by default.** You can replace a managed DLL while playing. The manager watches `dotnet/mods/` for added, removed or renamed mod folders and changes to DLLs and `.deps.json` files. It applies changes on a tick after a short delay. Writing a log beside a mod's DLL won't reload it. Restart the game after changing the shared `Vise.dll`, other host files or native libraries.

Select **Manager** at the end of the list to change the menu key, rescan folders, reload all enabled mods, or switch auto-reload off. The manager respects a previously saved choice.

The menu needs VISE's `keyboard` and `overlay_draw` capabilities. Mods still load without them. While open, the manager requests window input capture and disables movement, combat and menu controls each tick when the host supports `natives`. On hosts missing either feature, the game may also receive menu input.

- Use one overlay at a time. VISE shares a single capture switch between the manager and `vise-console`. Closing either releases window input for both.
- If ticks stop, wait half a second and press **F3**, your configured menu shortcut or **Esc** to close the manager. Prefer **F3** because **Esc** can also reach the game's pause menu. Queued key presses expire after half a second.

## Mod settings and shortcuts

Return the same object from `Settings` throughout the mod's lifetime. The manager reads public properties marked with `[Setting]` and applies saved values before `OnLoad`. A `[SettingAction]` button calls a public, parameterless `void` method on that object or the mod. Give each property a default value and a public setter to make it editable.

```csharp
public override object Settings => this;

[Setting("Tick interval", Category = "Clock", Order = 1, Description = "Ticks between messages.")]
[SettingRange(10, 600, Step = 10)]
public int Interval { get; set; } = 60;

[Setting("Log time", Category = "Clock", Order = 2)]
public KeyBind Shortcut { get; set; } = new('T', KeyModifiers.Ctrl);

[SettingAction("Show time", Category = "Clock", Order = 3)]
public void ShowTime() => Context.Log(System.DateTime.Now.ToString("T"));

public override void OnLoad() => Context.OnKeyPressed(() => Shortcut, ShowTime);
public override void OnSettingsChanged(string name) => Context.Log($"Changed {name}");
```

- The manager edits `bool`, `int`, `long`, `float`, `double`, `string`, non-flags enums, `KeyBind`, and `SettingColor`. Use `[SettingOptions("Low", "High")]` on a string for a list. Other types appear read-only. [HelloMod](samples/HelloMod/HelloMod.cs) demonstrates every control.
- Settings are checked on the tick thread. Keep getters cheap. Each change calls `OnSettingsChanged` with the property name. The manager saves isolated edits immediately to `dotnet/config/<ModFolder>.json`, batches rapid changes and saves pending edits before unload. Missing or invalid values leave defaults in place, and numeric values are clamped to their ranges. Check the log for details. Manager preferences live in `dotnet/config/manager.json`. A mod named `manager` shares that file under `ModSettings`.
- Key bindings use Windows virtual key codes and exact `Shift`, `Ctrl`, and `Alt` modifiers. `KeyBind.None` disables a shortcut. The host checks the binding on each press and calls the handler on the tick thread. It skips repeats and presses handled by the open menu. Dispose the returned registration to stop listening early.
- On reload the old mod receives `OnUnload`, and the host removes its registrations. Release external references and stop background work so the old assembly can be collected.

## Write your first mod

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Mods can be built on Windows or Linux.

Create a folder called `ClockMod` and save this as `ClockMod.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="VISE.NET" Version="0.6.0" />
  </ItemGroup>
</Project>
```

The `VISE.NET` package is attached to each release, not published on nuget.org. Download `VISE.NET.<version>.nupkg` into a folder and add that folder as a source once:

```bash
dotnet nuget add source /path/to/folder --name vise-net
```

To reference the DLL instead, replace the `PackageReference` with `<Reference Include="Vise" HintPath="path/to/Vise.dll" Private="false" />`. `Vise.dll` is attached to each release and installed in `dotnet/host/`.

Save this as `ClockMod.cs`:

```csharp
using System.Threading.Tasks;
using Vise;

[ViseModInfo("ClockMod", "1.0", "Example")]
public sealed class ClockMod : ViseMod
{
    private long _ticks;

    public override void OnLoad()
    {
        Context.Log("Clock started");
        if (Context.HasCapability("events"))
            Context.Subscribe("clock.reset", (_, _) => _ticks = 0);
    }

    public override async void OnTick(double dtSeconds)
    {
        if (++_ticks != 1)
            return;

        await Task.Yield();
        Context.Log("Running on the next tick");
    }

    public override void OnUnload() => Context.Log($"Stopped after {_ticks} ticks");
}
```

Then build it:

```bash
dotnet publish -c Release -o out
```

Copy the contents of `out/` to `dotnet/mods/ClockMod/` in your runner folder. The folder name must match the DLL name. With auto-reload enabled the manager picks up the mod while you play. If you switched it off, select **Manager** then **Rescan**, or restart the game.

Each mod DLL holds exactly one `ViseMod` subclass with a public parameterless constructor. Keep a mod's own dependencies beside it. All mods share the host's `Vise.dll`. [HelloMod](samples/HelloMod/HelloMod.cs) shows how to call a game native.

## Writing mods with an AI model

Give your assistant [llms.txt](llms.txt), one file with the project setup, the rules, every public type and member of the mod API, the VISE built-in natives and a full sample. The installer also puts it in `dotnet/llms.txt`. It is generated by `python3 tools/gen_llms.py`, and the tests fail when it falls behind the code.

## HUD and keyboard input

Build a new frame each tick. Coordinates use a 1920 × 1080 surface centered and scaled to fit the viewport.

```csharp
public override void OnTick(double dtSeconds)
{
    var frame = new HudFrame();
    frame.Rect(48, 48, 250, 48, new SettingColor(10, 20, 32, 230), 6);
    frame.Text(64, 60, Context.IsKeyDown('K') ? "K held" : "Ready", 20,
        new SettingColor(240, 248, 255), TextWeight.Semibold);
    Context.SubmitHud(frame);
}
```

`Gradient` and `Line` are also available. The last submission replaces the current tick's snapshot. Skip submission next tick to clear it. Rendering requires `overlay_draw`. Window and render callbacks never run mod code.

For images, create a `HudCanvas(width, height, rgba, strideBytes)` once and call `frame.Canvas(canvas, x, y, width, height)` each visible tick. Pixels are RGBA8, up to 1024 × 1024. The optional stride defaults to tightly packed rows. `canvas.Update(rgba)` copies new pixels. Existing draw commands retain their snapshot. Dispose the canvas when finished. The renderer creates, uploads and draws with the ABI 1.10 canvas slots. It frees unused ids on the next compatible HUD callback. Hosts missing the slots skip images.

Override `OnKeyPressed(KeyBind key, bool repeat)` for raw presses on the tick thread. `key.ToCharacter()` uses the US layout and returns `'\0'` for non-text keys. `Context.IsKeyDown(vk)` reads the last held state sampled at tick start. Both respect input capture.

Call `Context.TryCaptureInput(new KeyBind(0x73))` on a tick to request exclusive keyboard input for an F4 menu. Show it only on success, check `Context.HasInputCapture` each tick and call `Context.ReleaseInput()` when closing. Pass `lockGameControls: false` to keep the keyboard capture but leave the game's controls enabled; call it again to change that while open. Capture requires keyboard and HUD support. The manager shortcut takes priority. The host requests window capture where available and suppresses game controls once per captured tick with native support. Unloading releases capture.

## Typed natives

Check the target build and native signature before calling. `Context.Call(hash, ...)` accepts `int`, `uint`, `ulong`, `float`, `bool`, UTF-8 strings, two-cell `NativeHandle` values and `System.Numerics.Vector3`. Use `ViseContext.Joaat(name)` for case-insensitive game keys. A native's 64-bit identifier comes from its definition or `Context.ResolveNativeName`.

```csharp
// GET_GROUND_Z_AND_NORMAL on build 1.0.2.1, from a tick callback
if (Context.GetTargetImage()?.Build == "1.0.2.1")
{
    var height = new NativeOut<float>();
    var normal = new NativeOut<System.Numerics.Vector3>();
    var probe = new System.Numerics.Vector3(100, 100, 1000);
    var result = Context.Call(0x9CE61954D5D63565UL, probe, height, normal);
    if (result.Ok && result.Bool)
        Context.Log($"Ground {height.Value}, normal {normal.Value}");
}
```

Check `Status` and `Count` before reading `Int32`, `UInt32`, `Bool`, `Float`, `Handle` or `Vector`. Strings and aligned `NativeOut<T>` pointers live only through the synchronous call. Outputs must be unmanaged and fit in 16 bytes. Use `new NativeOut<int>(initialValue)` for an in/out integer. Read outputs only after a successful call. Use `InvokeNative` for raw cells. During tick-driven disable or reload, `OnUnload` can restore game state when `Context.CanInvokeNatives` is true. Shutdown and failed initialization cannot call natives.

## VISE Menu for .NET

Build the [menu mod](src/Vise.Menu/README.md) with `dotnet publish src/Vise.Menu -c Release -o out/ViseMenu`. Copy the contents to `dotnet/mods/ViseMenu/`. It requires target build 1.0.2.1 and natives. Use **Insert** or **F4**, arrow keys or numpad, **Enter**, **Backspace**, and **/** to search the current page. **F6** teleports to the map waypoint. With Kerosene installed the defaults are Insert alone and waypoint teleport off.

It follows upstream's VISE Menu 1.3.0, without what needs upstream's own overlay (see [parity](src/Vise.Menu/PARITY.md)); it has not been tested in the game. Settings include five themes, layout, keys, persistence and what each toggle does at start. The manager saves preferences to `dotnet/config/ViseMenu.json`. Additional per-mod files go under `Context.ConfigDirectory`, here `dotnet/config/ViseMenu/`. A leftover `config.applying` from an interrupted startup stops toggles from being switched on at start. See [parity](src/Vise.Menu/PARITY.md) and [credits](src/Vise.Menu/NOTICES.md).

## Rules for mod authors

- **Never block on a task.** `.Result`, `.Wait()` and `.GetAwaiter().GetResult()` can freeze the game, because the task may need the next tick to finish. Use `await`.
- **Keep callbacks short.** They run on the game's script thread.
- **Guard long async work.** The next tick can start before an earlier `await` has finished.
- **Call natives only on the script thread** from ticks, key handlers, settings actions, change callbacks, event handlers or their tick continuations. You can subscribe and query host capabilities in `OnLoad` too.
- **Catch errors on background threads.** An unhandled exception there can end the game process.
- **Finish `OnUnload` synchronously.** Stop timers and background work there. It can also run after a failed `OnLoad`.
- **Never use VISE script fibers** (`register_script`, `script_wait`). .NET cannot run on them.

A mod whose callbacks fail three times is disabled. The others keep running.

## Events

```csharp
IDisposable listener = Context.Subscribe("clock.reset", (name, json) => Context.Log(name));
Context.Emit("clock.reset", "{}");
listener.Dispose();
```

- Subscribe once, for example in `OnLoad`. Remaining listeners are removed when the mod unloads.
- `"*"` receives every event.
- `Emit` can run handlers immediately; pass `EventFlags.Deferred` to queue it instead.
- `EventFlags.ExcludeSelf` skips every .NET mod, because VISE sees them as one plugin.
- VISE has 64 event slots for all plugins. Mods listening for the same name share one.

## How it works

```text
VISE  ->  vise-dotnet.asi (C++)  ->  Vise.Host.dll (loader)  ->  your mods
                                                                    |
              VISE C ABI  <-------------  Vise.dll (mod API)  <-----+
```

The native plugin starts the .NET runtime. The loader gives each mod its own assembly load context. See [ARCHITECTURE.md](ARCHITECTURE.md) for the design.

## Build from source

**Check the managed code on Linux** (needs GCC and the .NET 10 SDK):

```bash
bash tests/run.sh
```

**Build the plugin and libraries on Windows**, in an x64 Visual Studio 2022 developer shell with CMake, Ninja and the .NET 10 SDK:

```powershell
cmake -S native -B build/native -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build/native
ctest --test-dir build/native
dotnet publish src/Vise.Host -c Release -o build/host
dotnet publish samples/HelloMod -c Release -o build/HelloMod
```

**Build every release asset** from WSL, or from Git Bash on Windows. This also needs Inno Setup 6, and writes to `dist/`:

```bash
bash tools/package.sh
```

| Folder | Contents |
| :-- | :-- |
| `src/` | `Vise` (mod API), `Vise.Host` (loader) and `Vise.Manager` (in-game manager) |
| `native/` | The `vise-dotnet.asi` plugin and its tests |
| `contract/` | The boundary between the two |
| `samples/` | Example mods |
| `tests/` | [Offline tests](tests/README.md) with a simulated VISE host |
| `tools/` | Packaging, Linux install and Windows build scripts |
| `third_party/vise/` | VISE's ABI header |

**Publish a release:** set `<Version>` in `Directory.Build.props`, then push a matching `v<version>` tag. The release workflow builds, tests and uploads the assets.

[AGENTS.md](AGENTS.md) and `.herdr/` set up the AI agents used to develop the project. You don't need them to build it.

## Credits and license

MIT, see [LICENSE](LICENSE).

VISE.NET is a hard fork of **[VISE](https://github.com/letilav0/VISE)** (*VI Script Extender*), Copyright (c) 2026 [letilav0](https://github.com/letilav0), MIT licensed. VISE is the modloader that makes this possible. The fork keeps its git history, so its authors stay credited on their commits.

VISE.NET is a separate project and not an official part of VISE. Report problems with .NET mods here, not to VISE.

- [`third_party/vise/vise.h`](third_party/vise/) is VISE's ABI header, unmodified, with its license.
- Release packages bundle Microsoft's .NET runtime under its own license and notices, included beside the runtime files.
