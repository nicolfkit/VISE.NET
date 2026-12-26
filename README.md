# VISE.NET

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
| Handle shortcuts | `Context.OnKeyPressed` |
| Write to `vise.log` | `Context.Log` |
| Run code every game tick | `OnTick` |
| Spread work over ticks | `await` |
| Send and receive VISE events | `Context.Subscribe`, `Context.Emit` |
| Call game natives by hash or name | `Context.ResolveNativeName`, `Context.InvokeNative` |
| Check what the host supports | `Context.HasCapability`, `Context.GetTargetImage` |

Custom mod HUD drawing, pause menu entries, function hooks, typed native wrappers, and native Linux runners are outside the current API.

## Requirements

- Windows x64.
- A runner with VISE already installed (ABI 1.10 or later in the 1.x series).
- The .NET 10 x64 runtime. The installer includes it.

## Install

There is no published release yet, so [build the installer](#build-from-source) first.

1. Close the game.
2. Run `VISE.NET-<version>-Setup.exe` and choose your runner folder, the one holding `plugins\` and `vise_core.dll`.
3. Start the game and look in `vise.log` for `[HelloMod] Hello from .NET!`.

To install by hand, extract `VISE.NET-<version>-windows-x64.zip` into the runner folder. To uninstall, use Windows' installed apps list, or delete `plugins\vise-dotnet.asi` and the `dotnet` folder.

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

Create a folder called `ClockMod` and save this as `ClockMod.csproj`. Point `HintPath` at the `Vise.dll` from your install's `dotnet/host/` folder.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Vise" HintPath="../host/Vise.dll" Private="false" />
  </ItemGroup>
</Project>
```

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

**Build the installer and zip** from WSL. This also needs Inno Setup 6, and writes to `dist/`:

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
| `tools/` | Packaging and Windows build scripts |
| `third_party/vise/` | VISE's ABI header |

[AGENTS.md](AGENTS.md) and `.herdr/` set up the AI agents used to develop the project. You don't need them to build it.

## Credits and license

MIT, see [LICENSE](LICENSE).

VISE.NET is a hard fork of **[VISE](https://github.com/letilav0/VISE)** (*VI Script Extender*), Copyright (c) 2026 [letilav0](https://github.com/letilav0), MIT licensed. VISE is the modloader that makes this possible. The fork keeps its git history, so its authors stay credited on their commits.

VISE.NET is a separate project and not an official part of VISE. Report problems with .NET mods here, not to VISE.

- [`third_party/vise/vise.h`](third_party/vise/) is VISE's ABI header, unmodified, with its license.
- Release packages bundle Microsoft's .NET runtime under its own license and notices, included beside the runtime files.
