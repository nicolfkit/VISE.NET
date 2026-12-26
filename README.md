# VISE.NET

**Write [VISE](https://github.com/letilav0/VISE) mods in C#.**

VISE.NET is a .NET 10 API for the VISE modloader. You write an ordinary class library, drop the DLL into a folder, and it runs inside the game. It is for offline single-player only.

> [!IMPORTANT]
> VISE.NET is an early version (0.1). The plugin has loaded in the game, but most of its testing is against a simulated VISE host. Expect the API to change.
>
> Mods run inside the game process with your user's permissions. Install only mods you trust.

## What mods can do

| Feature | API |
| :-- | :-- |
| Write to `vise.log` | `Context.Log` |
| Run code every game tick | `OnTick` |
| Spread work over ticks | `await` |
| Send and receive VISE events | `Context.Subscribe`, `Context.Emit` |
| Call game natives by hash or name | `Context.ResolveNativeName`, `Context.InvokeNative` |
| Check what the host supports | `Context.HasCapability`, `Context.GetTargetImage` |

Not available yet: HUD drawing, keyboard input, pause menu entries, function hooks, hot reload, typed native wrappers, and native Linux runners.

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
    host/                    Vise.Host.dll, Vise.dll and their config
    runtime/                 private .NET runtime (optional)
    mods/
      HelloMod/HelloMod.dll  one folder per mod
```

A runtime in `dotnet/runtime/` is used before one installed on the machine.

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

Copy the contents of `out/` to `dotnet/mods/ClockMod/` in your runner folder and restart the game. The folder name must match the DLL name.

Each mod DLL holds exactly one `ViseMod` subclass with a public parameterless constructor. Keep a mod's own dependencies beside it. All mods share the host's `Vise.dll`. [HelloMod](samples/HelloMod/HelloMod.cs) shows how to call a game native.

## Rules for mod authors

- **Never block on a task.** `.Result`, `.Wait()` and `.GetAwaiter().GetResult()` can freeze the game, because the task may need the next tick to finish. Use `await`.
- **Keep callbacks short.** They run on the game's script thread.
- **Guard long async work.** The next tick can start before an earlier `await` has finished.
- **Call natives only from ticks, event handlers or their continuations.** The same applies to subscribing and to host queries.
- **Catch errors on background threads.** An unhandled exception there can end the game process.
- **Finish `OnUnload` synchronously.** Stop timers and background work there. It can also run after a failed `OnLoad`.
- **Never use VISE script fibers** (`register_script`, `script_wait`). .NET cannot run on them.

A mod whose callbacks fail three times is disabled; the others keep running.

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
| `src/` | `Vise` (mod API) and `Vise.Host` (loader) |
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
