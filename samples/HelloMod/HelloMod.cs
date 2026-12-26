using Vise;
using Vise.Interop;

[ViseModInfo("HelloMod", "0.1.0", "VISE.NET")]
public sealed class HelloMod : ViseMod
{
    private long _ticks;

    public override void OnLoad() => Context.Log("Hello from .NET!");

    public override async void OnTick(double dtSeconds)
    {
        if (++_ticks != 1)
            return;

        if (Context.HasCapability("natives"))
            LogGameTimer();

        // The host pumps this continuation before the next OnTick.
        await Task.Yield();
        Context.Log("Resumed on the script thread.");
    }

    private void LogGameTimer()
    {
        const string name = "MISC::GET_GAME_TIMER";
        Status status = Context.ResolveNativeName(name, out ulong hash);
        if (status == Status.Ok)
        {
            Span<ulong> result = stackalloc ulong[NativeCtxV1.MaxReturns];
            status = Context.InvokeNative(hash, [], result, out int count);
            if (status == Status.Ok && count > 0)
            {
                Context.Log($"Game timer is {(uint)result[0]} ms.");
                return;
            }
        }

        Context.Log($"{name} returned no value ({status}).", LogLevel.Warn);
    }

    public override void OnUnload() => Context.Log($"Goodbye after {_ticks} ticks.");
}
