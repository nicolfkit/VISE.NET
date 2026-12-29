using System.Runtime.InteropServices;
using System.Text;
using Vise.Interop;

namespace Vise.Manager;

// Design coordinates are relative to the panel. The borrowed table only lives for this frame.
internal readonly unsafe ref struct Hud(DrawApiV1* draw, float scale, float left, float top)
{
    private const float Width = 740, RowHeight = 54, GroupHeight = 28;
    private const int Center = 1, Right = 2;
    private static readonly SettingColor Panel = new(16, 23, 36, 248);
    private static readonly SettingColor Surface = new(34, 45, 62);
    private static readonly SettingColor Ink = new(10, 18, 30);
    private static readonly SettingColor TextColor = new(240, 246, 255);
    private static readonly SettingColor Muted = new(166, 184, 206);
    private static readonly SettingColor Mint = new(97, 235, 197);
    private static readonly SettingColor Blue = new(142, 194, 255);
    private static readonly SettingColor Red = new(255, 139, 151);
    private static readonly uint BaseSize = (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.MeasureText));
    private static readonly uint MeasureSize = (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.DrawTextPx));
    private static readonly uint PixelsSize = (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.DrawRectGradient));
    // The ABI 1.10 table ends after DestroyCanvas, just before the optional 1.11 slot.
    internal static readonly uint CanvasSize = (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.DrawGameBackdrop));
    private static readonly uint BackdropSize = CanvasSize + (uint)sizeof(void*);
    private bool Pixels => draw->Size >= PixelsSize && draw->DrawTextPx != null;

    internal static void Draw(DrawApiV1* draw, View? view, HudCommand[][] frames, Canvases canvases)
    {
        bool canDrawImages = canvases.Begin(draw, frames);
        if ((view == null && frames.Length == 0) || draw == null || draw->Size < BaseSize || draw->DrawRect == null ||
            (draw->DrawText == null && (draw->Size < PixelsSize || draw->DrawTextPx == null)))
            return;

        float w = draw->ViewportWidth, h = draw->ViewportHeight;
        if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0 || h <= 0)
            return;
        if (frames.Length != 0)
        {
            float fit = Math.Min(w / 1920, h / 1080);
            var canvas = new Hud(draw, fit, (w - 1920 * fit) / 2, (h - 1080 * fit) / 2);
            foreach (var frame in frames)
                foreach (var command in frame)
                    canvas.Render(command, canDrawImages ? canvases : null);
        }
        if (view == null)
            return;
        float height = 246 + view.Rows.Length * RowHeight;
        for (int i = 0; i < view.Rows.Length; ++i)
            if (StartsGroup(view, i))
                height += GroupHeight;
        float scale = Math.Min(w / 1120, h / Math.Max(1080, height + 64));
        new Hud(draw, scale, w * .06f, (h - height * scale) / 2).PanelView(view, height);
    }

    private void Render(in HudCommand command, Canvases? canvases)
    {
        var (kind, x, y, w, h, color, end, size, text, weight, align, image, preset, fallback) = command;
        if (!float.IsFinite(x + y + w + h + size))
            return;
        switch (kind)
        {
            case Primitive.Rect: Rect(x, y, w, h, color, size); break;
            case Primitive.Gradient: Gradient(x, y, w, h, color, end); break;
            case Primitive.Text when size > 0 && w > 0:
                Text(x, y, text!, color, size, (int)weight, (int)align, w);
                break;
            case Primitive.Canvas when w > 0 && h > 0 && image != null:
                canvases?.Draw(draw, image, left + x * scale, top + y * scale, w * scale, h * scale, color);
                break;
            case Primitive.GameBackdrop when w > 0 && h > 0:
                if (draw->Size >= BackdropSize && draw->DrawGameBackdrop != null &&
                    draw->DrawGameBackdrop(draw->Ctx, (uint)preset, left + x * scale, top + y * scale, w * scale, h * scale,
                        color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f) != 0)
                    break;
                if (fallback is { } fill)
                    Rect(x, y, w, h, fill);
                break;
            case Primitive.Line when draw->DrawLine != null:
                draw->DrawLine(draw->Ctx, left + x * scale, top + y * scale, left + w * scale, top + h * scale,
                    color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f, size * scale);
                break;
        }
    }

    private static bool StartsGroup(View view, int i) =>
        view.Rows[i].Category.Length > 0 && (i == 0 || view.Rows[i - 1].Category != view.Rows[i].Category);

    private void PanelView(View view, float height)
    {
        Rect(-7, 5, Width + 14, height + 8, new(0, 0, 0, 60), 17);
        Rect(0, 0, Width, height, Panel, 12);
        Gradient(1, 10, Width - 2, 102, new(23, 59, 71), new(26, 37, 61));
        Gradient(1, 8, Width - 2, 4, Mint, Blue);
        Text(32, 29, "VISE.NET    /    MOD MANAGER", Mint, 16, 2);
        Text(708, 29, $"{view.ToggleKey}   CLOSE", Muted, 16, 1, Right);
        Text(30, 58, view.Title, TextColor, 36, 2, limit: 375);
        Text(708, 72, view.Subtitle, Muted, 18, 1, Right, 300);

        float y = 124;
        for (int i = 0; i < view.Rows.Length; ++i)
        {
            Row row = view.Rows[i];
            if (StartsGroup(view, i))
            {
                Text(34, y + 6, row.Category.ToUpperInvariant(), Blue, 15, 2, limit: 665);
                y += GroupHeight;
            }

            bool selected = i + view.First == view.Selected;
            if (selected)
            {
                Gradient(18, y + 2, 700, 50, new(30, 83, 87), new(29, 51, 72));
                Rect(18, y + 2, 4, 50, Mint, 2);
            }
            else if (i > 0 && !StartsGroup(view, i))
                Rect(34, y, 664, 1, Surface);

            Text(36, y + 16, row.Label, selected ? TextColor : new(210, 221, 238), 21, selected ? 2 : 1, limit: 322);
            DrawControl(row, y, selected);
            y += RowHeight;
        }

        if (view.Count > view.Rows.Length)
        {
            float unit = (y - 124) / view.Count;
            Rect(726, 124, 4, y - 124, Surface, 2);
            Rect(726, 124 + view.First * unit, 4, view.Rows.Length * unit, Mint, 2);
        }
        Rect(24, y + 10, Width - 48, 1, Surface);
        Text(32, y + 27, view.Description.ReplaceLineEndings(" "), Muted, 17, limit: 573);
        Text(708, y + 27, $"{view.Selected + 1} / {view.Count}", Blue, 16, 1, Right);
        Rect(18, y + 67, 704, 40, Surface, 6);
        Text(370, y + 79, view.Hints, TextColor, 16, 1, Center, 682);
    }

    private void DrawControl(Row row, float y, bool selected)
    {
        var accent = selected ? Mint : Blue;
        switch (row.Kind)
        {
            case Control.Status:
                var color = row.Value switch { "Loaded" => Mint, "Failed" => Red, _ => Muted };
                Rect(574, y + 11, 126, 32, color with { A = 36 }, 16);
                Rect(588, y + 23, 8, 8, color, 4);
                Text(645, y + 18, row.Value, color, 17, 2, Center);
                break;
            case Control.Toggle:
                bool on = row.Value == "True";
                Text(633, y + 18, on ? "On" : "Off", on ? Mint : Muted, 17, 1, Right);
                Rect(646, y + 13, 54, 28, on ? Mint : Surface, 14);
                Rect(on ? 676 : 650, y + 17, 20, 20, on ? Ink : Muted, 10);
                break;
            case Control.Slider:
                if (row.Fraction >= 0)
                {
                    float fill = 156 * row.Fraction;
                    Rect(383, y + 24, 156, 6, Ink, 3);
                    if (fill > 0)
                        Rect(383, y + 24, fill, 6, accent, 3);
                    Rect(375 + fill, y + 19, 16, 16, TextColor, 8);
                }
                Text(700, y + 17, row.Value, accent, 19, 1, Right, row.Fraction >= 0 ? 145 : 310);
                break;
            case Control.Choice:
                Text(448, y + 16, "<", accent, 20, 2);
                Text(574, y + 17, row.Value, TextColor, 19, 1, Center, 208);
                Text(700, y + 16, ">", accent, 20, 2, Right);
                break;
            case Control.Color:
                Text(650, y + 18, row.Value, TextColor, 17, 1, Right, 290);
                Rect(662, y + 11, 38, 32, Muted, 5);
                Rect(664, y + 13, 34, 28, Ink, 4);
                Rect(664, y + 13, 34, 28, row.Color, 4);
                break;
            case Control.Key:
            case Control.Text:
                int width = row.Kind == Control.Key ? 212 : 310;
                Rect(700 - width, y + 9, width, 36, row.Editing ? Mint : Surface, 6);
                Rect(702 - width, y + 11, width - 4, 32, Ink, 5);
                Text(688, y + 17, row.Value, row.Editing ? Mint : TextColor, 18, 1, Right, width - 24, row.Editing);
                break;
            case Control.Button:
                Rect(594, y + 10, 106, 34, selected ? Mint : Surface, 6);
                Text(647, y + 18, row.Value, selected ? Ink : Blue, 17, 2, Center);
                break;
            default:
                Text(700, y + 17, row.Kind == Control.Link ? row.Value + "    >" : row.Value,
                    row.Kind == Control.Link ? accent : Muted, 18, 1, Right, 330);
                break;
        }
    }

    private void Rect(float x, float y, float w, float h, SettingColor c, float radius = 0) =>
        draw->DrawRect(draw->Ctx, left + x * scale, top + y * scale, w * scale, h * scale,
            c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f, radius * scale);

    private void Gradient(float x, float y, float w, float h, SettingColor a, SettingColor b)
    {
        if (draw->Size >= CanvasSize && draw->DrawRectGradient != null)
            draw->DrawRectGradient(draw->Ctx, left + x * scale, top + y * scale, w * scale, h * scale,
                a.R / 255f, a.G / 255f, a.B / 255f, a.A / 255f, b.R / 255f, b.G / 255f, b.B / 255f, b.A / 255f, 0);
        else
            Rect(x, y, w, h, a);
    }

    private void Text(float x, float y, string text, SettingColor c, float size, int weight = 0,
        int align = 0, float limit = 340, bool tail = false)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float px = size * scale;
        Span<byte> bytes = stackalloc byte[1024];
        int length = Math.Min(256, text.Length);
        fixed (byte* ptr = bytes)
        {
            StrView view;
            while (true)
            {
                var part = tail ? text.AsSpan(text.Length - length) : text.AsSpan(0, length);
                if (length < text.Length)
                    part = tail ? "..." + part.ToString() : part.ToString() + "...";
                view = new(ptr, Encoding.UTF8.GetBytes(part, bytes));
                float width = part.Length * px * .62f, height = px;
                if (Pixels && draw->MeasureTextPx != null)
                    draw->MeasureTextPx(draw->Ctx, view, px, weight, &width, &height);
                else if (draw->Size >= MeasureSize && draw->MeasureText != null)
                    draw->MeasureText(draw->Ctx, view, px / 16, &width, &height);
                if (width <= limit * scale || length == 0)
                    break;
                length = Math.Max(0, Math.Min(length - 1, (int)(length * limit * scale / width) - 3));
            }
            float tx = left + x * scale, ty = top + y * scale;
            if (Pixels)
                draw->DrawTextPx(draw->Ctx, tx, ty, view, px, weight, c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f, align);
            else
                draw->DrawText(draw->Ctx, tx, ty, view, px / 16, c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f, align);
        }
    }
}
