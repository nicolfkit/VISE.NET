using System.Runtime.Loader;
using Vise;
using Vise.Interop;

[ViseModInfo("FixtureMod", "1.0", "QA")]
public sealed class FixtureMod : ViseMod
{
    private int ticks;
    private string? lastEvent;

    public override void OnLoad()
    {
        if (AssemblyLoadContext.GetLoadContext(GetType().Assembly)?.IsCollectible != true)
            throw new Exception("Expected a collectible mod load context");
        if (!Context.HasCapability("events") || Context.HasCapability("unknown"))
            throw new Exception("Unexpected host capabilities");

        // Deliberately leave this registration to the loader at shutdown.
        Context.Subscribe("qa.é", (name, json) => lastEvent = $"{name} {json}");
        Context.Log("fixture loaded");
    }

    public override void OnTick(double dtSeconds)
    {
        if (dtSeconds != 0.125)
            throw new Exception($"Unexpected tick delta {dtSeconds}");

        Context.Log($"fixture tick {++ticks} received {lastEvent}");
        if (ticks == 1)
        {
            if (Context.Emit("qa.é", "42") != Status.Ok)
                throw new Exception("Event emission failed");
            _ = ResumeAsync();
        }
    }

    private async Task ResumeAsync()
    {
        await Task.Yield();
        Context.Log($"fixture resumed after {ticks} ticks");
    }

    public override void OnUnload() => Context.Log("fixture unloaded");
}
