using Vise;
using ViseMenu.Previews;

namespace ViseMenu.Framework;

internal static class Renderer
{
    private static readonly SettingColor White = new(250, 251, 255);
    private static readonly SettingColor Ink = new(16, 20, 27);
    private static readonly SettingColor Muted = new(190, 201, 216);

    private static SettingColor Blend(SettingColor a, SettingColor b, int i) =>
        new((byte)(a.R + (b.R - a.R) * i / 15), (byte)(a.G + (b.G - a.G) * i / 15),
            (byte)(a.B + (b.B - a.B) * i / 15), a.A);

    internal static void Draw(HudFrame f, Preferences s, Translator t, PreviewPanel? previews, string title, List<Row> rows, int index, string prompt, Favorites favorites,
        Func<Row, StartState?> mark, string? hint)
    {
        var p = Palette.For(s);
        float scale = s.Scale, width = s.Width * 1920 * scale;
        float pad = 15 * scale, rowHeight = 38 * scale;
        float font = 18 * scale * s.Font;
        float chrome = (prompt.Length > 0 ? 240 : 202) * scale;
        int count = Math.Min(Math.Max(1, rows.Count), (int)((1040 - chrome) / rowHeight));
        int start = Math.Clamp(index - count / 2, 0, Math.Max(0, rows.Count - count));
        float height = chrome + count * rowHeight;
        float x = Math.Min(s.X * 1920, 1900 - width), y = Math.Min(s.Y * 1080, 1060 - height);
        float left = x + pad, right = x + width - pad, interior = width - 2 * pad;
        // Not while typing, and only for the selected row: never the picture of the one before it.
        if (previews != null && prompt.Length == 0 && rows.Count > 0 && rows[index].Selectable)
            previews.Draw(f, rows[index].Picture, t.Text(rows[index].Label), x, y, width, scale, p.TopLeft, p.Accent);

        f.Rect(x + 4, y + 6, width, height, new(0, 0, 0, 72));
        f.Rect(x, y, width, height, new(10, 13, 19, (byte)(s.Opacity * 255)));
        for (int i = 0; i < 16; ++i)
            f.Gradient(x, y + i * 5 * scale, width, 5 * scale + .5f,
                Blend(p.TopLeft, p.BottomLeft, i), Blend(p.TopRight, p.BottomRight, i));
        f.Text(x + width / 2, y + 10 * scale, "VISE", 54 * scale, White, TextWeight.Bold, TextAlign.Center);
        y += 80 * scale;
        f.Rect(x, y, width, 3 * scale, p.Accent);
        f.Text(left, y + 12 * scale, t.Text(title), 16 * scale, p.Accent, TextWeight.Bold, maxWidth: interior - 82 * scale);
        f.Text(right, y + 12 * scale, $"{Math.Min(index + 1, rows.Count)} / {rows.Count}", 15 * scale,
            Muted, TextWeight.Semibold, TextAlign.Right);
        y += 40 * scale;
        if (prompt.Length > 0)
        {
            f.Rect(x, y, width, rowHeight, p.Footer);
            f.Text(left, y + 8 * scale, prompt, font, White, maxWidth: interior);
            y += rowHeight;
        }
        float top = y;
        if (rows.Count == 0)
        {
            f.Text(left, y + 8 * scale, t.Text("No matches"), font, Muted, maxWidth: interior);
            y += rowHeight;
        }
        for (int i = start; i < Math.Min(rows.Count, start + count); ++i, y += rowHeight)
        {
            var row = rows[i];
            bool selected = i == index && row.Selectable;
            if (selected)
            {
                f.Rect(x, y, width, rowHeight, White);
                f.Rect(x, y, 5 * scale, rowHeight, p.Accent);
            }
            var color = selected ? Ink : White;
            string value = row.Value?.Invoke() ?? "";
            // What the user typed is shown as it is.
            if (row.Kind != RowKind.Text) value = t.Text(value);
            float textY = y + (rowHeight - font) / 2;
            if (row.Kind is RowKind.Section or RowKind.Status)
            {
                bool section = row.Kind == RowKind.Section;
                f.Text(left, y + 10 * scale, section ? t.Text(row.Label) : value, 16 * scale, section ? p.Accent : Muted,
                    TextWeight.Semibold, maxWidth: interior);
                continue;
            }

            if (row.Kind == RowKind.Submenu) value = ">";
            if (row.Kind is RowKind.Choice or RowKind.Slider) value = "<  " + value + "  >";
            float reserved = value.Length == 0 ? 0 : Math.Min(interior * .55f, value.Length * font * .62f + pad);
            string label = t.Text(row.Label);
            if (row.Favorite is { } key && favorites.Contains(key)) label = "* " + label;
            f.Text(left, textY, label, font, color, selected ? TextWeight.Semibold : TextWeight.Regular,
                maxWidth: interior - reserved);
            if (row.Kind == RowKind.Toggle && row.Value!() == "ON")
                color = selected ? p.SelectedToggle : p.Toggle;
            f.Text(right, textY, value, font, color, TextWeight.Semibold, TextAlign.Right, reserved);
            // Start state: on looks like the toggle, save is amber, off is grey.
            if (mark(row) is { } atStart)
                f.Rect(right - reserved - 7 * scale, y + rowHeight / 2 - 4 * scale, 7 * scale, 7 * scale,
                    atStart == StartState.On ? (selected ? p.SelectedToggle : p.Toggle)
                    : atStart == StartState.Save ? new(232, 170, 40) : Muted, 4 * scale);
            if (row.Fraction != null)
                f.Rect(x, y + rowHeight - 3 * scale, width * row.Fraction(), 3 * scale, p.Accent);
        }
        if (rows.Count > count)
        {
            float step = count * rowHeight / rows.Count;
            f.Rect(x + width - 4 * scale, top + step * start, 4 * scale, step * count, p.Accent);
        }
        f.Rect(x, y, width, 82 * scale, p.Footer);
        f.Rect(x, y, width, 2 * scale, p.Dim);
        string help = t.Text(rows.Count == 0 ? "Backspace clears the filter." : rows[index].Help);
        int limit = (int)(interior / (15 * scale * .6f));
        int split = help.Length <= limit ? help.Length : help.LastIndexOf(' ', limit);
        if (split <= 0) split = help.Length;
        f.Text(left, y + 9 * scale, help[..split], 15 * scale, White, maxWidth: interior);
        f.Text(left, y + 27 * scale, help[split..].TrimStart(), 15 * scale, White, maxWidth: interior);
        f.Text(left, y + 55 * scale, hint ?? "Enter  Select     Backspace  Back     /  Search", 13 * scale, p.Accent,
            TextWeight.Semibold, maxWidth: interior);
    }

    internal static void Toast(HudFrame frame, Preferences preferences, string message)
    {
        var p = Palette.For(preferences);
        frame.Rect(1230, 972, 630, 54, p.Footer, 4);
        frame.Rect(1230, 972, 5, 54, p.Accent);
        frame.Text(1250, 987, message, 20, White, TextWeight.Semibold, maxWidth: 594);
    }
}
