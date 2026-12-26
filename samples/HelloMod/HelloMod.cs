using Vise;
using Vise.Interop;

[ViseModInfo("HelloMod", "0.2.0", "VISE.NET")]
public sealed class HelloMod : ViseMod
{
    private long _ticks;

    public enum Style { Plain, Uppercase, Lowercase }

    // You can also return a separate settings object. Keep its identity stable.
    public override object Settings => this;

    [Setting("Greeting", Category = "Message", Order = 1, Description = "Text written to vise.log.")]
    public string Greeting { get; set; } = "Hello from .NET!";

    [Setting("Style", Category = "Message", Order = 2)]
    public Style LetterCase { get; set; }

    [Setting("Prefix", Category = "Message", Order = 3), SettingOptions("None", "Time", "Tick")]
    public string Prefix { get; set; } = "None";

    [Setting("Copies", Category = "Message", Order = 4), SettingRange(1, 5)]
    public int Copies { get; set; } = 1;

    [Setting("Shortcut", Category = "Message", Order = 5, Description = "Write the greeting while the menu is closed.")]
    public KeyBind Shortcut { get; set; } = new('H', KeyModifiers.Ctrl);

    [SettingAction("Write greeting", Category = "Message", Order = 6)]
    public void SayHello()
    {
        string prefix = Prefix switch
        {
            "Time" => $"[{DateTime.Now:HH:mm:ss}] ",
            "Tick" => $"[Tick {_ticks}] ",
            _ => ""
        };
        string message = LetterCase switch
        {
            Style.Uppercase => Greeting.ToUpperInvariant(),
            Style.Lowercase => Greeting.ToLowerInvariant(),
            _ => Greeting
        };
        for (int i = 0; i < Copies; ++i)
            Context.Log(prefix + message);
    }

    [Setting("Preview enabled", Category = "Palette", Description = "Log the swatch values when they change.")]
    public bool Preview { get; set; } = true;

    [Setting("Swatch", Category = "Palette", Order = 1)]
    public SettingColor Tint { get; set; } = new(97, 235, 197);

    [Setting("Brightness", Category = "Palette", Order = 2), SettingRange(0, 1, Step = .05)]
    public float Brightness { get; set; } = 1;

    [Setting("Opacity", Category = "Palette", Order = 3), SettingRange(0, 1, Step = .025)]
    public double Opacity { get; set; } = 1;

    [Setting("Palette ID", Category = "Palette", Order = 4), SettingRange(0, 5000000000, Step = 10)]
    public long PaletteId { get; set; } = 3000000000;

    public override void OnSettingsChanged(string name)
    {
        Context.Log($"Changed {name}");
        if (Preview && name is nameof(Tint) or nameof(Brightness) or nameof(Opacity) or nameof(PaletteId))
            Context.Log($"Palette {PaletteId} RGBA = {Tint.R * Brightness:F0}, {Tint.G * Brightness:F0}, " +
                $"{Tint.B * Brightness:F0}, {Tint.A * Opacity:F0}");
    }

    public override void OnLoad()
    {
        Context.OnKeyPressed(() => Shortcut, SayHello);
        SayHello();
    }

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
