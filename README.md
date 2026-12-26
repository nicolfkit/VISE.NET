# VISE.NET

A .NET API for the [VISE](https://github.com/letilav0/VISE) modloader: write VISE mods in C#.

VISE.NET is a separate project, hard-forked from [VISE](https://github.com/letilav0/VISE) by [letilav0](https://github.com/letilav0) and its contributors. VISE is the modloader and you still need it installed; this repository only holds the .NET layer on top of its public C ABI. VISE.NET is not an official part of VISE, so report .NET problems here. See [Credits and license](#credits-and-license).

It runs .NET 10 mods in the Windows x64 VISE runner. Use it for offline single-player only. Mods run inside the game process with its permissions. Install only mods you trust.

## Install

Use a runner with VISE ABI 1.10 or later in the 1.x series. Install the .NET 10 x64 runtime or unpack the Windows x64 runtime into `dotnet/runtime/`. The bridge looks there first. Keep the runtime's `host/fxr/` and `shared/Microsoft.NETCore.App/` directories intact.

Place the files relative to the runner folder, the parent of `plugins/`.

```text
plugins/
  vise-dotnet.asi
dotnet/
  host/
    Vise.Host.dll
    Vise.Host.deps.json
    Vise.Host.runtimeconfig.json
    Vise.dll
  mods/
    HelloMod/
      HelloMod.dll
      HelloMod.deps.json
  runtime/                      (optional)
```

Copy each project's full publish output into its own directory. Keep mod dependencies beside the mod. Every mod uses the same `Vise.dll` from the host. Restart the runner after installing or changing a mod. Look for `[HelloMod] Hello from .NET!` in the VISE log to confirm discovery.

### Build from this checkout

From the repository root in an x64 Visual Studio developer shell with MSVC, CMake, Ninja and the .NET 10 x64 SDK, run the following commands.

```powershell
cmake -S native -B build/vise-dotnet -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF
cmake --build build/vise-dotnet
dotnet publish src/Vise.Host -c Release -o build/host
dotnet publish samples/HelloMod -c Release -o build/HelloMod
```

Copy `build/vise-dotnet/vise-dotnet.asi` into `plugins/`, `build/host/` into `dotnet/host/` and `build/HelloMod/` into `dotnet/mods/HelloMod/`. The two managed projects can also be published on Linux. To build the installer instead, run `bash tools/package.sh` from WSL (needs Inno Setup 6). See the [offline harness](tests/README.md) for verification without a game.

## Write a mod

Start from [HelloMod](samples/HelloMod/HelloMod.cs) or create a folder called `ClockMod`. Save this as `ClockMod.csproj` and adjust the reference path to your copy of the host API.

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

Put exactly one concrete `ViseMod` subclass with a public parameterless constructor in the assembly. Save this example as `ClockMod.cs`.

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

Run `dotnet publish -c Release -o out` in the project directory. Copy the contents of `out/` to `dotnet/mods/ClockMod/`. The directory and DLL base name must match. The attribute supplies display metadata. The host gives each mod a collectible assembly load context.

## Threading and lifetime

- Use `Context` starting in `OnLoad`. A load failure triggers best-effort `OnUnload`, so cleanup must handle partially initialized state. Three callback failures disable that mod's ticks and subscriptions.
- Keep callbacks short. **Never block on `.Result`, `.Wait()` or `.GetAwaiter().GetResult()`**. A continuation waiting for the next tick cannot run while the callback blocks that tick.
- Each mod has a synchronization context. It pumps queued continuations before `OnTick`. A normal `await` captures the context. `Task.Yield()` inside `OnTick` resumes at the next pump. Later ticks can start before earlier asynchronous work finishes. Guard against overlapping operations.
- Never register a script fiber or call `script_wait` from .NET. The native bridge copies events arriving on a fiber and delivers them on a later tick. Direct events can overtake deferred ones.
- Query capabilities, resolve names, read the target image and subscribe from that mod's callbacks or tick continuations. Background queries return `false`, `Status.Unavailable` or `null`. Only invoke game natives during script ticks, event callbacks or tick continuations. Check `Context.HasCapability("natives")` and inspect the returned status and slot count as in HelloMod.
- Background workers can log and emit events while the mod is active. `Task.Run` and `ConfigureAwait(false)` can move work off the script thread. Observe task failures and catch worker exceptions. An unhandled exception on a thread or in a background `async void` callback can terminate the game.
- **Complete `OnUnload` synchronously.** Cancel background work, stop timers and release external registrations. The host drops pending continuations and warns when code attempts to post after the pump closes. Avoid waiting on anything that needs another tick. A live worker can keep the assembly loaded.

## Events

`Context.Subscribe("clock.reset", handler)` returns an `IDisposable`. Dispose it to stop listening early. The host removes remaining subscriptions automatically. Subscribe once instead of adding a listener every tick. Each registration receives the actual name and a copied JSON string, empty for no payload. A subscription to `"*"` receives every event, including names with separate exact subscriptions.

`Context.Emit("clock.reset", "{}")` can run handlers synchronously inside a script callback. Pass `EventFlags.Deferred` to queue delivery. `EventFlags.ExcludeSelf` skips **all** mods hosted by vise-dotnet because VISE sees one plugin. Inspect the returned `Vise.Interop.Status` for failures.

Listeners for the same name share a native registration. The bridge uses up to 31 exact registrations plus one wildcard for explicit wildcard listeners and additional names. This bounds managed use of the 64 slots shared by all VISE plugins. Registration can still fail if other plugins have filled the table.

## Credits and license

MIT, see [LICENSE](LICENSE).

- **[VISE](https://github.com/letilav0/VISE)**, the modloader this builds on, is Copyright (c) 2026 letilav0 and MIT licensed. Its history is kept in this repository, so its authors stay credited on their commits.
- [`third_party/vise/vise.h`](third_party/vise/) is VISE's ABI header, unmodified, with its license.
- Release packages bundle Microsoft's .NET runtime under its own license and notices, included beside the runtime files.
