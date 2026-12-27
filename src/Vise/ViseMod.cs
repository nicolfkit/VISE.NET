namespace Vise;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ViseModInfoAttribute(string name, string version, string author) : Attribute
{
    public string Name { get; } = name;
    public string Version { get; } = version;
    public string Author { get; } = author;
}

/// <summary>
/// Derive one public, parameterless mod per assembly. Callbacks run with a per-mod
/// synchronization context. Await Task.Yield() to resume on the next tick pump.
/// Never block a callback with Task.Wait(), .Result or GetAwaiter().GetResult().
/// Waiting for a continuation that needs another tick deadlocks the script thread.
/// Finish cleanup synchronously in OnUnload, as no further ticks will run.
/// </summary>
public abstract class ViseMod
{
    public ViseContext Context { get; internal set; } = null!;

    /// <summary>Return the same settings instance each time. Saved values are applied before OnLoad.</summary>
    public virtual object? Settings => null;
    public virtual void OnSettingsChanged(string name) { }
    public virtual void OnLoad() { }
    /// <summary>Delivered on the tick thread, including repeats, respecting exclusive capture.</summary>
    public virtual void OnKeyPressed(KeyBind key, bool repeat) { }
    public virtual void OnTick(double dtSeconds) { }
    /// <summary>Clean up synchronously, including after a partially completed OnLoad.</summary>
    public virtual void OnUnload() { }
}

public enum LogLevel { Trace = 0, Debug = 1, Info = 2, Warn = 3, Error = 4 }

[Flags]
public enum EventFlags : uint
{
    None = 0,
    Deferred = 1,
    /// <summary>Skip the entire vise-dotnet plugin, including other managed mods.</summary>
    ExcludeSelf = 2
}

public readonly record struct TargetImageInfo(
    uint CoffTimestamp, ulong BaseAddress, ulong ImageSize, string Build);
