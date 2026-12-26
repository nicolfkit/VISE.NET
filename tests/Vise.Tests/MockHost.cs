using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise;
using Vise.Interop;

internal enum NativeSupport { Unavailable, Available, MissingSlot }

// One session at a time. Registration and shutdown happen with dispatch paused.
internal static unsafe class MockHost
{
    private delegate void Hud(DrawApiV1* draw);
    private static readonly Dictionary<Handle, Hud> hud = [];
    private static readonly Dictionary<Handle, Action<uint, int, uint>> keys = [];
    private static readonly Dictionary<Handle, Action<double>> ticks = [];
    private static readonly Dictionary<Handle, Action<StrView, StrView>> events = [];
    private static readonly void* context = (void*)0x1234;
    private static uint nextId;
    private static Exception? failure;
    [ThreadStatic] private static bool inTick;

    public static readonly ConcurrentQueue<string> Logs = new();
    public static bool MenuCapabilities = true;
    public static NativeSupport Natives;
    public static readonly List<(ulong Group, ulong Control)> DisabledControls = [];
    public static int HudCount => hud.Count;
    public static int KeyCount => keys.Count;
    public static int TickCount => ticks.Count;
    public static int EventCount => events.Count;

    public static HostApiV1 CreateApi() => new()
    {
        Size = (uint)sizeof(HostApiV1),
        AbiMajor = 1,
        AbiMinor = 10,
        Ctx = context,
        Log = &Log,
        QueryCapability = &QueryCapability,
        InvokeNative = Natives == NativeSupport.MissingSlot ? null : &InvokeNative,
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
        if (hash != 0xF863094301664992 || call == null || call->Size != sizeof(NativeCtxV1) ||
            call->ArgCount != 3 || call->ReturnCount != 0 || call->Flags != 0 || call->Args[2] != 1)
            throw new Exception($"Invalid disable-control invocation (native 0x{hash:X16})");
        DisabledControls.Add((call->Args[0], call->Args[1]));
        // Make reuse of the previous call's outputs observable.
        call->ReturnCount = 1;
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

    public static DrawCommand[] Render(float width = 1920, float height = 1080, bool legacy = false)
    {
        DrawApiV1 draw = Recorder.Begin(width, height, legacy);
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
