using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable CS0649, CS0169 // fields mirror a native table

namespace Vise.Host;

internal struct StrView { public nint Data; public nuint Len; }
internal struct Handle { public uint Id; public uint Generation; }

// The prefix of vise_host_api_v1 that the stub calls.
internal unsafe struct HostApiV1
{
    public uint Size;
    public ushort AbiMajor, AbiMinor;
    public nint Ctx;
    public delegate* unmanaged[Cdecl]<nint, int, StrView, void> Log;
    public delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, double, void>, nint, Handle*, int> RegisterTick;
    public delegate* unmanaged[Cdecl]<nint, Handle, int> UnregisterTick;
    // query_capability .. target_image, unused here.
    private nint _s0, _s1, _s2, _s3, _s4, _s5, _s6, _s7;
    public delegate* unmanaged[Cdecl]<nint, StrView, delegate* unmanaged[Cdecl]<nint, StrView, StrView, void>, nint, Handle*, int> SubscribeEvent;
    public delegate* unmanaged[Cdecl]<nint, Handle, int> UnsubscribeEvent;
}

internal unsafe struct BootV1
{
    public uint Size, Version;
    public HostApiV1* Host;
    public StrView HostDir, ModsDir;
}

internal unsafe struct ManagedV1
{
    public uint Size, Reserved;
    public delegate* unmanaged[Cdecl]<void> Shutdown;
}

public static unsafe class Entry
{
    private static HostApiV1* _host;
    private static Handle _tick;
    private static int _ticks;

    // Subscription user values; the handles are indexed by them.
    private const int Echo = 1, Once = 2, Drop = 3, StopDrop = 4;
    private static readonly string[] Names = ["", "echo", "once", "drop", "stop-drop"];
    private static readonly Handle[] Subscriptions = new Handle[5];

    private static int Subscribe(int which, out Handle handle)
    {
        var bytes = Encoding.UTF8.GetBytes(Names[which]);
        Handle result = default;
        int status;
        fixed (byte* data = bytes)
            status = _host->SubscribeEvent(_host->Ctx, new StrView { Data = (nint)data, Len = (nuint)bytes.Length },
                &OnEvent, which, &result);
        handle = result;
        return status;
    }

    private static int Unsubscribe(int which) => _host->UnsubscribeEvent(_host->Ctx, Subscriptions[which]);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(nint user, StrView name, StrView payload)
    {
        try
        {
            Log($"event {Read(name)} {Read(payload)}");
            if (user == Once)
                Log($"unsubscribe once {Unsubscribe(Once)}, again {Unsubscribe(Once)}");
            if (user == StopDrop)
                Log($"unsubscribe drop {Unsubscribe(Drop)}");
        }
        catch
        {
        }
    }

    private static void Log(string text)
    {
        var bytes = Encoding.UTF8.GetBytes("stub: " + text);
        fixed (byte* data = bytes)
            _host->Log(_host->Ctx, 2, new StrView { Data = (nint)data, Len = (nuint)bytes.Length });
    }

    private static string Read(StrView view) => Encoding.UTF8.GetString((byte*)view.Data, (int)view.Len);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Initialize(BootV1* boot, ManagedV1* managed)
    {
        try
        {
            if (boot->Size != sizeof(BootV1) || boot->Version != 1 || managed->Size != sizeof(ManagedV1))
                return 2; // VISE_ERR_ABI_MISMATCH
            _host = boot->Host;
            _ticks = 0;
            Log("host_dir=" + Read(boot->HostDir));
            Log("mods_dir=" + Read(boot->ModsDir));
            Log("runtime=" + RuntimeEnvironment.GetRuntimeDirectory());
            if (Environment.GetEnvironmentVariable("VISE_STUB_FAIL") == "1")
                return 8; // VISE_ERR_INTERNAL

            // A managed fault and catch must work inside VISE's outer SEH guard.
            try { _ = ((string)null!).Length; }
            catch (NullReferenceException) { Log("caught NullReferenceException"); }

            Log($"table size={_host->Size} minor={_host->AbiMinor}");
            for (var which = Echo; which <= StopDrop; which++)
                if (Subscribe(which, out Subscriptions[which]) != 0)
                    return 8;
            Log($"duplicate subscribe {Subscribe(Echo, out _)}");

            if (Environment.GetEnvironmentVariable("VISE_STUB_FAIL") == "2")
                return 8; // leaves subscriptions behind for native to release

            Handle handle;
            var status = _host->RegisterTick(_host->Ctx, &Tick, 0, &handle);
            if (status != 0)
                return status;
            _tick = handle;
            managed->Shutdown = &Shutdown;
            return 0;
        }
        catch
        {
            return 8;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Tick(nint user, double dt)
    {
        try
        {
            _ticks++;
            try { throw new InvalidOperationException(); }
            catch (InvalidOperationException) { }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Shutdown()
    {
        try
        {
            _host->UnregisterTick(_host->Ctx, _tick);
            Log($"shutdown after {_ticks} ticks");
        }
        catch
        {
        }
    }
}
