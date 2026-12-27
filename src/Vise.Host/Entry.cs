using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vise.Interop;
using Vise.Manager;

namespace Vise.Host;

public static unsafe class Entry
{
    // One session per native plugin. VISE pauses dispatch during init and shutdown.
    private static volatile Session? s_session;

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
            session = new Session(host, modsDir);
            Handle tick = default;
            Status status = host->RegisterTick(host->Ctx, &Tick, (void*)session.Token, &tick);
            if (status != Status.Ok)
                return status;
            if (tick.Id == 0)
                return Status.Internal;

            session.TickHandle = tick;
            session.Start();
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
                session.Manager.Tick(session.Host, dtSeconds);
        }
        catch (Exception ex) { Fail("Tick failed", ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Shutdown()
    {
        var session = s_session;
        s_session = null;
        try { session?.Stop(); }
        catch (Exception ex) { ViseContext.Report(session == null ? null : session.Host, "Shutdown failed", ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Key(void* user, uint vk, int down, uint modifiers)
    {
        try
        {
            if (s_session is { } session && session.Token == (nint)user)
                session.Manager.Key(vk, down, modifiers);
        }
        catch (Exception ex) { Fail("Key callback failed", ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Hud(void* user, DrawApiV1* draw)
    {
        try
        {
            if (s_session is { } session && session.Token == (nint)user)
                session.Manager.Draw(draw);
        }
        catch (Exception ex) { Fail("HUD callback failed", ex); }
    }

    private static void Fail(string message, Exception ex)
    {
        var session = s_session;
        try { session?.Manager.Abort(); }
        catch { /* Do not unwind through VISE. */ }
        ViseContext.Report(session == null ? null : session.Host, message, ex);
    }

    private sealed class Session(HostApiV1* host, string modsDir)
    {
        private static nint s_nextToken;
        internal readonly nint Token = ++s_nextToken;
        internal readonly HostApiV1* Host = host;
        internal readonly ModManager Manager = new(host, modsDir);
        internal Handle TickHandle;
        private Handle _key;
        private Handle _hud;

        internal void Start()
        {
            Handle key = default, hud = default;
            if (Host->RegisterKey != null && Host->UnregisterKey != null &&
                ViseContext.QueryCapability(Host, "keyboard"u8) &&
                Host->RegisterKey(Host->Ctx, &Key, (void*)Token, &key) == Status.Ok)
                _key = key;

            if (Host->RegisterHud != null && Host->UnregisterHud != null &&
                ViseContext.QueryCapability(Host, "overlay_draw"u8) &&
                Host->RegisterHud(Host->Ctx, &Hud, (void*)Token, &hud) == Status.Ok)
                _hud = hud;

            Manager.MenuAvailable = _hud.Id != 0 && _key.Id != 0;
            if (!Manager.MenuAvailable)
                ViseContext.WriteLog(Host, LogLevel.Warn,
                    "[Vise.Manager] Menu unavailable. The host needs keyboard and overlay_draw support.");

            Manager.Start();
        }

        internal void Stop(bool quarantined = false)
        {
            Manager.Abort();
            if (!quarantined)
            {
                if (_key.Id != 0)
                    Host->UnregisterKey(Host->Ctx, _key);
                if (_hud.Id != 0)
                    Host->UnregisterHud(Host->Ctx, _hud);
                if (TickHandle.Id != 0)
                    Host->UnregisterTick(Host->Ctx, TickHandle);
            }
            Manager.Stop(quarantined);
        }
    }
}
