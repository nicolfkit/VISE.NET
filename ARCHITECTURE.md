# VISE.NET architecture (v0.1)

Mods are ordinary .NET 10 class libraries. One native VISE plugin hosts the
runtime and loads them.

    VISE core -> plugins/vise-dotnet.asi (C++, hostfxr)
                   -> Vise.Host.dll (loader)  -> mods, one AssemblyLoadContext each
                        \-> Vise.dll (public mod API + bindings; mods reference it)

Why hostfxr rather than NativeAOT: one host to install, mods are portable IL that
can be built on any OS, and they can be unloaded/reloaded. A NativeAOT library
can be neither cross-compiled from Linux to Windows nor unloaded.

## Install layout (relative to the runner folder)

    plugins/vise-dotnet.asi
    dotnet/host/      Vise.Host.dll, Vise.dll, Vise.Host.runtimeconfig.json, deps
    dotnet/runtime/   optional private .NET runtime (dotnet-root layout)
    dotnet/mods/<Name>/<Name>.dll

The runner folder is the parent of the folder holding the `.asi`. A private
`dotnet/runtime/` wins over a machine-wide install. Windows x64 first (also under
Wine/Proton); native Linux runners are later work.

## Rules that keep the process alive
1. **No managed code on a VISE script fiber.** CoreCLR does not support fibers.
   Never use `register_script` / `script_wait` from .NET. Managed code is entered
   from tick, event and other plain callbacks only. Events another plugin emits
   from a fiber are deferred to a tick by the native host (see the contract).
   Waiting is `async`/`await`,
   with continuations pumped on the script tick by our own SynchronizationContext.
2. **No exception leaves managed code.** Every `[UnmanagedCallersOnly]` method
   catches everything and logs it. A mod that keeps failing is disabled alone.
3. **Natives only on the script tick thread** (`invoke_native` rules in VISE's
   [ABI docs](https://github.com/letilav0/VISE/blob/main/docs/abi.md)).
4. **The host module is pinned** once CoreCLR starts: the runtime cannot unload.
5. Borrowed `vise_str_view_t` data is copied before the callback returns.
6. The host checks `size` / `abi_major` / `abi_minor` before using the table.

## v0.1 scope
Load mods; log; tick; events (subscribe/emit); capability query; target image;
raw native invocation plus name resolution; await on tick; clean shutdown.
Not yet: HUD, keyboard, pause menu, hooks, hot reload, typed native wrappers.

## Public mod API shape
`Vise.ViseMod` (abstract: `OnLoad`, `OnTick(double)`, `OnUnload`), a
`[ViseModInfo(name, version, author)]` attribute, and a per-mod context object
giving log, events, natives and capabilities. Registrations made through the
context are removed automatically when the mod is unloaded.
