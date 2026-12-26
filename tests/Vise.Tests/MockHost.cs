using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise;
using Vise.Interop;

// One offline plugin session. Only the script thread drives these callbacks.
internal static unsafe class MockHost
{
    private static readonly Dictionary<Handle, Action<double>> ticks = [];
    private static readonly Dictionary<Handle, Action<StrView, StrView>> events = [];
    private static readonly void* context = (void*)0x1234;
    private static uint nextId;
    private static Exception? failure;
    private static bool inTick;

    public static readonly List<string> Logs = [];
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
        RegisterTick = &RegisterTick,
        UnregisterTick = &UnregisterTick,
        SubscribeEvent = &SubscribeEvent,
        UnsubscribeEvent = &UnsubscribeEvent,
        EmitEvent = &EmitEvent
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
            failure ??= ex;
            return Status.Internal;
        }
    }

    public static void CheckCallbacks()
    {
        if (failure != null)
            throw new Exception("Mock host callback failed", failure);
    }

    private static string Read(StrView view) =>
        view.Len == 0 ? "" : Encoding.UTF8.GetString(view.Data, checked((int)view.Len));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Log(void* ctx, LogLevel level, StrView message) =>
        Guard(ctx, () => Logs.Add(Read(message)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static Status QueryCapability(void* ctx, StrView name, int* present) =>
        Guard(ctx, () => *present = Read(name) is "events" or "script_tick" ? 1 : 0);

    private static Handle NewHandle() => new() { Id = ++nextId, Generation = 17 };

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
