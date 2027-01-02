using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise;
using Vise.Interop;

internal enum NativeSupport { Unavailable, Available, MissingSlot }
internal enum BackdropSupport { Available, Unavailable, MissingSlot, PartialSlot }

// One session at a time. Registration and shutdown happen with dispatch paused.
internal static unsafe class MockHost
{
    public const ulong DisableControl = 0xF863094301664992;
    public const ulong TypedProbe = 0x51E5C0FFEE000001;
    public const ulong GetPlayerPed = 0x2DFE46C8D8A0DAA1;
    public const ulong PlayerPedId = 0x6471F11FF69D8A77;
    public const ulong DoesEntityExist = 0xD1F0E9882BD42914;
    public const ulong GetMaxWantedLevel = 0x1D4867B52FB3052E;
    public const ulong SetMaxWantedLevel = 0x11DC91E6D75B42D3;
    public const ulong SetPoliceIgnorePlayer = 0x3CDC5451252F7504;
    public const ulong GetNumLawPursuers = 0x6CD3654A4EA32D06;
    public const ulong PlayerPedLow = 23, PlayerPedHigh = 99;

    private delegate void Hud(DrawApiV1* draw);
    private static readonly Dictionary<Handle, Hud> hud = [];
    private static readonly Dictionary<Handle, Action<uint, int, uint>> keys = [];
    private static readonly Dictionary<Handle, Action<double>> ticks = [];
    private static readonly Dictionary<Handle, Action<StrView, StrView>> events = [];
    private static readonly void* context = (void*)0x1234;
    private static readonly byte[] BuildName = "1.0.2.1"u8.ToArray();
    private static readonly byte[] OtherBuild = "1.0.2.2"u8.ToArray();
    private static readonly GCHandle BuildPin = GCHandle.Alloc(BuildName, GCHandleType.Pinned);
    private static readonly GCHandle OtherPin = GCHandle.Alloc(OtherBuild, GCHandleType.Pinned);
    private static uint nextId;
    private static Exception? failure;
    [ThreadStatic] private static bool inTick;

    public static readonly ConcurrentQueue<string> Logs = new();
    public static bool MenuCapabilities = true;
    public static NativeSupport Natives;
    public static bool GameNatives;
    public static bool CanvasSlots = true;
    public static ushort AbiMinor = 10;
    public static string Build = "1.0.2.1";
    public static readonly List<(ulong Group, ulong Control)> DisabledControls = [];
    public static readonly Dictionary<ulong, int> NativeCounts = [];
    public static readonly List<(ulong Hash, ulong[] Args)> WatchedCalls = [];
    public static readonly HashSet<ulong> Watch = [];
    // Fixtures set these with a "qa.native" event carrying the hash and then each return slot.
    internal static readonly Dictionary<ulong, ulong[]> returns = [];
    public static int HudCount => hud.Count;
    public static int KeyCount => keys.Count;
    public static int TickCount => ticks.Count;
    public static int EventCount => events.Count;
    public static bool InTick => inTick;

    public static void ResetSession()
    {
        failure = null;
        GameNatives = false;
        CanvasSlots = true;
        Build = "1.0.2.1";
        NativeCounts.Clear();
        WatchedCalls.Clear();
        Watch.Clear();
        returns.Clear();
        Recorder.ResetCanvases();
    }

    public static HostApiV1 CreateApi() => new()
    {
        Size = (uint)sizeof(HostApiV1),
        AbiMajor = 1,
        AbiMinor = MockHost.AbiMinor,
        Ctx = context,
        Log = &Log,
        QueryCapability = &QueryCapability,
        InvokeNative = Natives == NativeSupport.MissingSlot ? null : &InvokeNative,
        ResolveNativeName = &ResolveNativeName,
        TargetImage = &TargetImage,
        RegisterTick = &RegisterTick,
        UnregisterTick = &UnregisterTick,
        SubscribeEvent = &SubscribeEvent,
        UnsubscribeEvent = &UnsubscribeEvent,
        EmitEvent = &EmitEvent,
        RegisterHud = &RegisterHud,
        UnregisterHud = &UnregisterHud,
        RegisterKey = &RegisterKey,
        UnregisterKey = &UnregisterKey
    };

    // Report mock failures from the managed test runner, never through an ABI frame.
    private static Status Guard(void* ctx, Action action)
    {
        try
        {
            if (ctx != context)
                throw new Exception("Host context was not passed back unchanged");
            action();
            return Status.Ok;
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            return Status.Internal;
        }
    }

    internal static void RecordFailure(Exception ex) => Interlocked.CompareExchange(ref failure, ex, null);

    public static void CheckCallbacks()
    {
        if (Volatile.Read(ref failure) is { } error)
            throw new Exception("Mock host callback failed", error);
    }

    private static string Read(StrView view) =>
        view.Len == 0 ? "" : Encoding.UTF8.GetString(view.Data, checked((int)view.Len));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Log(void* ctx, LogLevel level, StrView message) =>
        Guard(ctx, () => Logs.Enqueue(Read(message)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status QueryCapability(void* ctx, StrView name, int* present) =>
        Guard(ctx, () => *present = Read(name) switch
        {
            "events" or "script_tick" => 1,
            "keyboard" or "overlay_draw" when MenuCapabilities => 1,
            "natives" when Natives != NativeSupport.Unavailable => 1,
            _ => 0
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status InvokeNative(void* ctx, ulong hash, NativeCtxV1* call) => Guard(ctx, () =>
    {
        if (!inTick || Natives != NativeSupport.Available)
            throw new Exception("Native invocation outside a supported script tick");
        if (call == null || call->Size != sizeof(NativeCtxV1) || call->ReturnCount != 0 || call->Flags != 0)
            throw new Exception($"Invalid native context (native 0x{hash:X16})");
        if (hash == DisableControl)
        {
            if (call->ArgCount != 3 || call->Args[2] != 1)
                throw new Exception($"Invalid disable-control invocation (native 0x{hash:X16})");
            DisabledControls.Add((call->Args[0], call->Args[1]));
            // Make reuse of the previous call's outputs observable.
            call->ReturnCount = 1;
            return;
        }
        if (!GameNatives)
            throw new Exception($"Unexpected native 0x{hash:X16}");

        NativeCounts[hash] = NativeCounts.GetValueOrDefault(hash) + 1;
        var args = new ReadOnlySpan<ulong>(call->Args, (int)call->ArgCount).ToArray();
        if (Watch.Contains(hash))
        {
            if (WatchedCalls.Count == 64)
                WatchedCalls.RemoveAt(0);
            WatchedCalls.Add((hash, args));
        }

        call->ReturnCount = 1;
        call->Returns[0] = 0;
        if (returns.TryGetValue(hash, out ulong[]? canned))
        {
            call->ReturnCount = (uint)canned.Length;
            for (int i = 0; i < canned.Length; i++) call->Returns[i] = canned[i];
            return;
        }
        switch (hash)
        {
            case TypedProbe:
                ServeTypedProbe(call, args);
                break;
            case GetPlayerPed:
            case PlayerPedId:
                call->ReturnCount = 2;
                call->Returns[0] = PlayerPedLow;
                call->Returns[1] = PlayerPedHigh;
                break;
            case DoesEntityExist:
                call->Returns[0] = args.Length > 0 && args[0] == PlayerPedLow ? 1u : 0u;
                break;
            case GetMaxWantedLevel:
                call->Returns[0] = 5;
                break;
            case GetNumLawPursuers:
                call->Returns[0] = 3;
                break;
        }
    });

    private static void ServeTypedProbe(NativeCtxV1* call, ulong[] args)
    {
        if (args.Length != 10 || args[0] != uint.MaxValue || args[1] != BitConverter.SingleToUInt32Bits(2.25f) ||
            args[2] != 0 || args[3] != 1 || Marshal.PtrToStringUTF8((nint)args[4]) != "café 🌍" ||
            args[5] != 10 || args[6] != 11 || args[7] != 0x400000003f800000 || args[8] != 0x40400000 ||
            args[9] % 16 != 0)
            throw new Exception("Typed native probe received the wrong slots");
        *(System.Numerics.Vector3*)args[9] = new(1, 2, 3);
        call->Returns[0] = unchecked((uint)-100);
        call->ReturnCount = 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status ResolveNativeName(void* ctx, StrView name, ulong* hash) => Guard(ctx, () =>
    {
        if (hash == null)
            throw new Exception("Missing native hash output");
        string text = Read(name);
        *hash = text switch
        {
            "GET_PLAYER_PED" => GetPlayerPed,
            "PLAYER_PED_ID" => PlayerPedId,
            _ => 0
        };
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status TargetImage(void* ctx, TargetImageInfoV1* info) => Guard(ctx, () =>
    {
        if (info == null || info->Size < sizeof(TargetImageInfoV1))
            throw new Exception("Invalid target image request");
        byte[] build = Build == "1.0.2.1" ? BuildName : OtherBuild;
        info->CoffTimestamp = 1;
        info->BaseAddress = 0x140000000;
        info->ImageSize = 0x0AC00000;
        // GetTargetImage copies the build string after this callback returns.
        info->Build = new()
        {
            Data = (byte*)(Build == "1.0.2.1" ? BuildPin : OtherPin).AddrOfPinnedObject(),
            Len = (nuint)build.Length
        };
    });

    private static Handle NewHandle() => new() { Id = ++nextId, Generation = 17 };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status RegisterHud(void* ctx, delegate* unmanaged[Cdecl]<void*, DrawApiV1*, void> fn,
        void* user, Handle* handle) => Guard(ctx, () =>
    {
        if (fn == null || handle == null)
            throw new Exception("Invalid HUD registration");
        *handle = NewHandle();
        hud.Add(*handle, draw => fn(user, draw));
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status UnregisterHud(void* ctx, Handle handle) => Guard(ctx, () =>
    {
        if (!hud.Remove(handle))
            throw new Exception("Unknown or stale HUD handle");
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status RegisterKey(void* ctx, delegate* unmanaged[Cdecl]<void*, uint, int, uint, void> fn,
        void* user, Handle* handle) => Guard(ctx, () =>
    {
        if (fn == null || handle == null)
            throw new Exception("Invalid key registration");
        *handle = NewHandle();
        keys.Add(*handle, (vk, down, mods) => fn(user, vk, down, mods));
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status UnregisterKey(void* ctx, Handle handle) => Guard(ctx, () =>
    {
        if (!keys.Remove(handle))
            throw new Exception("Unknown or stale key handle");
    });

    public static void Key(uint vk, int down, uint modifiers = 0)
    {
        foreach (var callback in keys.Values)
            callback(vk, down, modifiers);
        CheckCallbacks();
    }

    public static DrawCommand[] Render(float width = 1920, float height = 1080, bool legacy = false,
        BackdropSupport backdrop = BackdropSupport.Available)
    {
        DrawApiV1 draw = Recorder.Begin(width, height, legacy, backdrop);
        foreach (var callback in hud.Values)
            callback(&draw);
        CheckCallbacks();
        return Recorder.End();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status RegisterTick(void* ctx, delegate* unmanaged[Cdecl]<void*, double, void> fn,
        void* user, Handle* handle) => Guard(ctx, () =>
    {
        if (fn == null || handle == null)
            throw new Exception("Invalid tick registration");
        *handle = NewHandle();
        ticks.Add(*handle, dt => fn(user, dt));
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status UnregisterTick(void* ctx, Handle handle) => Guard(ctx, () =>
    {
        if (!ticks.Remove(handle))
            throw new Exception("Unknown or stale tick handle");
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status SubscribeEvent(void* ctx, StrView name,
        delegate* unmanaged[Cdecl]<void*, StrView, StrView, void> fn, void* user, Handle* handle) =>
        Guard(ctx, () =>
        {
            if (fn == null || handle == null)
                throw new Exception("Invalid event registration");
            string filter = Read(name);
            *handle = NewHandle();
            events.Add(*handle, (topic, json) =>
            {
                if (filter == "*" || filter == Read(topic))
                    fn(user, topic, json);
            });
        });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status UnsubscribeEvent(void* ctx, Handle handle) => Guard(ctx, () =>
    {
        if (!events.Remove(handle))
            throw new Exception("Unknown or stale event handle");
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status EmitEvent(void* ctx, StrView name, StrView payload, uint flags) =>
        Guard(ctx, () =>
        {
            if (!inTick || flags != 0)
                throw new Exception("Fixture must emit synchronously during a tick");
            if (Read(name) == "qa.native")
            {
                var parts = Read(payload).Split(' ');
                returns[ulong.Parse(parts[0])] = Array.ConvertAll(parts[1..], ulong.Parse);
                return;
            }
            Dispatch(name, payload);
        });

    private static void Dispatch(StrView name, StrView payload)
    {
        // A callback may unregister itself or another mod during delivery.
        foreach (var key in events.Keys.ToArray())
            if (events.TryGetValue(key, out var callback))
                callback(name, payload);
    }

    public static void Send(string name, string json)
    {
        byte[] topic = Encoding.UTF8.GetBytes(name);
        byte[] payload = Encoding.UTF8.GetBytes(json);
        fixed (byte* n = topic, p = payload)
            Dispatch(new() { Data = n, Len = (nuint)topic.Length },
                     new() { Data = p, Len = (nuint)payload.Length });
        Array.Clear(topic);
        Array.Clear(payload);
        CheckCallbacks();
    }

    public static void Tick(double dt)
    {
        inTick = true;
        try
        {
            foreach (var key in ticks.Keys.ToArray())
                if (ticks.TryGetValue(key, out var callback))
                    callback(dt);
        }
        finally
        {
            inTick = false;
        }
        CheckCallbacks();
    }
}
