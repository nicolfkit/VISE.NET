using Vise;

[ViseModInfo("Trail Guide", "2.3.1", "QA Studio")]
public sealed class SettingsMod : ViseMod
{
#if UPDATED
    private const string Build = "B";
#else
    private const string Build = "A";
#endif

    public enum Style { Classic, Compact, Detailed }

    private readonly int scriptThread = Environment.CurrentManagedThreadId;
    private bool counting;

    private void CheckThread()
    {
        if (Environment.CurrentManagedThreadId != scriptThread)
            Trace("off-thread settings access");
    }

    public override object Settings
    {
        get { CheckThread(); return this; }
    }

    [Setting("Show trails", Category = "Display", Order = 1, Description = "Draw trails on the map.")]
    public bool Trails
    {
        get { CheckThread(); return field; }
        set { CheckThread(); field = value; }
    } = true;

    [Setting("Markers", Category = "Display", Order = 2), SettingRange(2, 20, Step = 2)]
    public int Markers { get; set; } = 8;

    [Setting("Distance", Category = "Display", Order = 3), SettingRange(0, 10000000000, Step = 5)]
    public long Distance { get; set; } = 3000000000;

    [Setting("Opacity", Category = "Display", Order = 4), SettingRange(0, 1, Step = 0.25)]
    public float Opacity { get; set; } = 0.5f;

    [Setting("Zoom", Category = "Display", Order = 5), SettingRange(1, 4, Step = 0.125)]
    public double Zoom { get; set; } = 1.5;

    [Setting("Layout", Category = "Display", Order = 6)]
    public Style Layout { get; set; } = Style.Classic;

    [Setting("Region", Category = "Display", Order = 7), SettingOptions("North", "South", "West")]
    public string Region { get; set; } = "North";

    [Setting("Label", Category = "Display", Order = 8)]
    public string Label { get; set; } = "";

    [Setting("Shortcut", Category = "Input", Order = 9)]
    public KeyBind Shortcut { get; set; } = new('K', KeyModifiers.Ctrl);

    [Setting("Trail colour", Category = "Input", Order = 10)]
    public SettingColor Tint { get; set; } = new(25, 140, 230, 240);

    [Setting("Scale factor", Category = "Input", Order = 11)]
    public decimal Scale { get; set; } = 1.25m;

    [SettingAction("Clear markers", Category = "Input", Order = 12)]
    public void Clear() => Trace("action");

    private void Trace(string message) =>
        Context.Log($"probe {Build} {message} thread={Environment.CurrentManagedThreadId}");

    private string Snapshot() => FormattableString.Invariant(
        $"{Trails}|{Markers}|{Distance}|{Opacity}|{Zoom}|{Layout}|{Region}|{Label}|{Shortcut.VirtualKey}+{(int)Shortcut.Modifiers}|{Tint.R},{Tint.G},{Tint.B},{Tint.A}|{Scale}");

    public override void OnLoad()
    {
        Trace("load " + Snapshot());
        Context.Subscribe("qa.probe", (_, _) => Trace("event"));
        Context.Subscribe("qa.count", (_, value) => counting = value == "true");
        Context.OnKeyPressed(() => Shortcut, () => Trace("pressed"));
        Context.OnKeyPressed(() => Shortcut, () => Trace("disposed")).Dispose();
    }

    public override void OnTick(double dtSeconds)
    {
        if (counting)
            Distance++;
    }

    public override void OnSettingsChanged(string name) => Trace($"change {name} {Snapshot()}");
    public override void OnUnload() => Trace("unload");
}
