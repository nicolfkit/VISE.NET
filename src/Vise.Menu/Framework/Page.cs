using ViseMenu.Previews;

namespace ViseMenu.Framework;

// Areas are discovered once per load. No process-wide registry or retained mod types.
internal interface IMenuArea
{
    void Register(Menu menu);
    void Tick(double seconds) { }
    void Restore() { }
}

internal enum RowKind { Action, Toggle, Slider, Choice, Submenu, Text, Section, Status }

internal sealed record Row(string Label, string Help, RowKind Kind, Func<string>? Value = null,
    Action<int>? Change = null, string? Target = null, Action<string>? Commit = null,
    bool Confirm = false, Func<float>? Fraction = null, Action? Secondary = null, Favorite? Favorite = null,
    string Aliases = "")
{
    internal Picture Picture { get; init; }
    // What the row acts on, where its id, which follows the label, does not say it.
    internal string? Identity { get; init; }
    internal bool Selectable => Kind is not (RowKind.Section or RowKind.Status);
}

internal sealed class Page(string id, string title)
{
    internal string Id => id;
    internal string Title => title;
    internal List<Row> Rows { get; } = [];

    // The picture of the row added last.
    internal void Show(Picture picture) => Rows[^1] = Rows[^1] with { Picture = picture };

    internal void Section(string label) => Rows.Add(new(label, "", RowKind.Section));
    internal void Status(Func<string> label) => Rows.Add(new("", "", RowKind.Status, label));
    internal void Submenu(string label, string help, string target, Action? secondary = null, Favorite? favorite = null) =>
        Rows.Add(new(label, help, RowKind.Submenu, Target: target, Secondary: secondary, Favorite: favorite));
    internal void Action(string label, string help, Action run, bool confirm = false, string badge = "",
        Action? secondary = null, Favorite? favorite = null, string aliases = "") =>
        Rows.Add(new(label, help, RowKind.Action, () => badge, _ => run(), Confirm: confirm,
            Secondary: secondary, Favorite: favorite, Aliases: aliases));
    internal void Toggle(string label, string help, Func<bool> get, Action<bool> set) =>
        Rows.Add(new(label, help, RowKind.Toggle, () => get() ? "ON" : "OFF", _ => set(!get())));
    internal void Slider(string label, string help, Func<float> get, Action<float> set,
        float min, float max, float step, string format = "0")
    {
        if (min >= max || step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step));
        Rows.Add(new(label, help, RowKind.Slider, () => get().ToString(format, System.Globalization.CultureInfo.InvariantCulture),
            d => set(Math.Clamp(get() + d * step, min, max)),
            Fraction: () => Math.Clamp((get() - min) / (max - min), 0, 1)));
    }

    internal void Choice(string label, string help, string[] items, Func<int> get, Action<int> set)
    {
        ArgumentOutOfRangeException.ThrowIfZero(items.Length);
        int Index() => Math.Clamp(get(), 0, items.Length - 1);
        Rows.Add(new(label, help, RowKind.Choice, () => items[Index()],
            d => set((Index() + (d == 0 ? 1 : d) + items.Length) % items.Length)));
    }

    internal void Text(string label, string help, Func<string> get, Action<string> commit) =>
        Rows.Add(new(label, help, RowKind.Text, get, Commit: commit));
}
