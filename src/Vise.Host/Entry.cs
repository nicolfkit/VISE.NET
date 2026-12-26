using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vise.Interop;

namespace Vise.Host;

public static unsafe class Entry
{
    // One session per native plugin. VISE pauses dispatch during init and shutdown.
    private static Session? s_session;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static Status Initialize(BootV1* boot, ManagedV1* managed)
    {
        HostApiV1* host = null;
        Session? session = null;
        try
        {
            if (boot == null || managed == null)
                return Status.InvalidArg;
            if (boot->Size < sizeof(BootV1) || boot->Version != 1 || managed->Size < sizeof(ManagedV1))
                return Status.AbiMismatch;
            if (boot->Host == null || (boot->ModsDir.Len != 0 && boot->ModsDir.Data == null))
                return Status.InvalidArg;
            if (boot->Host->Size < sizeof(HostApiV1) || boot->Host->AbiMajor != 1 || boot->Host->AbiMinor < 10)
                return Status.AbiMismatch;

            host = boot->Host;
            if (host->RegisterTick == null || host->UnregisterTick == null)
                return Status.NotSupported;
            // A quarantined plugin loses all registrations without Shutdown.
            // The previous table may be gone or already bound to this new host.
            if (s_session is { } stale)
            {
                s_session = null;
                stale.Stop(quarantined: true);
            }

            string modsDir = boot->ModsDir.ToString();
            session = new Session(host);
            Handle tick = default;
            Status status = host->RegisterTick(host->Ctx, &Tick, (void*)session.Token, &tick);
            if (status != Status.Ok)
                return status;
            if (tick.Id == 0)
                return Status.Internal;

            session.TickHandle = tick;
            session.LoadMods(modsDir);
            s_session = session;
            managed->Shutdown = &Shutdown;
            return Status.Ok;
        }
        catch (Exception ex)
        {
            ViseContext.Report(host, "Vise.Host initialization failed", ex);
            try { session?.Stop(); }
            catch (Exception cleanup) { ViseContext.Report(host, "Initialization cleanup failed", cleanup); }
            return Status.Internal;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Tick(void* user, double dtSeconds)
    {
        try
        {
            if (s_session is { } session && session.Token == (nint)user)
                session.Tick(dtSeconds);
        }
        catch (Exception ex) { ViseContext.Report(s_session == null ? null : s_session.Host, "Tick failed", ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Shutdown()
    {
        var session = s_session;
        s_session = null;
        try { session?.Stop(); }
        catch (Exception ex) { ViseContext.Report(session == null ? null : session.Host, "Shutdown failed", ex); }
    }

    private sealed class Session(HostApiV1* host)
    {
        private readonly List<(ModLoadContext Loader, ViseMod Mod)> _mods = [];
        private static nint s_nextToken;
        internal readonly nint Token = ++s_nextToken;
        internal HostApiV1* Host { get; private set; } = host;
        internal Handle TickHandle;

        internal void LoadMods(string modsDir)
        {
            if (!Directory.Exists(modsDir))
                return;

            foreach (string dir in Directory.GetDirectories(Path.GetFullPath(modsDir)).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(dir);
                string path = Path.Combine(dir, name + ".dll");
                if (!File.Exists(path))
                    continue;

                ModLoadContext? loader = null;
                ViseContext? context = null;
                ViseMod? mod = null;
                try
                {
                    loader = new ModLoadContext(path);
                    mod = loader.CreateMod();
                    var info = mod.GetType().GetCustomAttribute<ViseModInfoAttribute>();
                    context = new ViseContext(Host, info?.Name ?? name);
                    context.Load(mod);
                    _mods.Add((loader, mod));
                }
                catch (Exception ex)
                {
                    ViseContext.Report(Host, $"Failed to load {path}", ex);
                    Unload(loader, context, mod);
                }
            }
        }

        internal void Tick(double dtSeconds)
        {
            foreach (var (_, mod) in _mods)
                mod.Context.Tick(mod, dtSeconds);
        }

        internal void Stop(bool quarantined = false)
        {
            if (quarantined)
            {
                Host = null;
                foreach (var (_, mod) in _mods)
                    mod.Context.Detach();
            }
            else if (TickHandle.Id != 0)
                Host->UnregisterTick(Host->Ctx, TickHandle);

            for (int i = _mods.Count - 1; i >= 0; --i)
            {
                var (loader, mod) = _mods[i];
                Unload(loader, mod.Context, mod);
            }
            _mods.Clear();
        }

        private void Unload(ModLoadContext? loader, ViseContext? context, ViseMod? mod)
        {
            try { context?.Close(mod); }
            catch (Exception ex) { ViseContext.Report(Host, "Mod cleanup failed", ex); }

            try { loader?.Unload(); }
            catch (Exception ex) { ViseContext.Report(Host, "Assembly unload failed", ex); }
        }
    }
}
