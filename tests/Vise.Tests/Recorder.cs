using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise.Interop;

internal sealed record DrawCommand(string Op, float X, float Y, float W, float H, float[] Rgba,
    string Text = "", float Size = 0, int Weight = 0, int Align = 0, float Rounding = 0,
    float Thickness = 0, float[]? RgbaEnd = null, int Direction = 0);

internal static unsafe class Recorder
{
    [ThreadStatic] private static List<DrawCommand>? commands;
    private static readonly void* context = (void*)0x5678;

    public static DrawApiV1 Begin(float width, float height, bool legacy)
    {
        commands = [];
        DrawApiV1 table = new()
        {
            Size = (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.DrawTextPx)),
            Ctx = context,
            ViewportWidth = width,
            ViewportHeight = height,
            DrawRect = &Rect,
            DrawRectOutline = &Outline,
            DrawLine = &Line,
            DrawText = &Text,
            MeasureText = &Measure
        };
        if (!legacy)
        {
            table.Size = (uint)sizeof(DrawApiV1);
            table.DrawTextPx = &TextPx;
            table.MeasureTextPx = &MeasurePx;
            table.DrawRectGradient = &Gradient;
            table.PushClipRect = &PushClip;
            table.PopClipRect = &PopClip;
        }
        return table;
    }

    public static DrawCommand[] End()
    {
        var result = commands!.ToArray();
        commands = null;
        return result;
    }

    private static void Guard(void* ctx, Action<List<DrawCommand>> action)
    {
        try
        {
            if (ctx != context || commands == null)
                throw new Exception("Draw outside HUD callback or invalid draw context");
            action(commands);
        }
        catch (Exception ex) { MockHost.RecordFailure(ex); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Rect(void* ctx, float x, float y, float w, float h,
        float r, float g, float b, float a, float rounding) =>
        Guard(ctx, list => list.Add(new("rect", x, y, w, h, [r, g, b, a], Rounding: rounding)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Outline(void* ctx, float x, float y, float w, float h,
        float r, float g, float b, float a, float rounding, float thickness) =>
        Guard(ctx, list => list.Add(new("outline", x, y, w, h, [r, g, b, a],
            Rounding: rounding, Thickness: thickness)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Line(void* ctx, float x, float y, float x2, float y2,
        float r, float g, float b, float a, float thickness) =>
        Guard(ctx, list => list.Add(new("line", x, y, x2 - x, y2 - y, [r, g, b, a], Thickness: thickness)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Gradient(void* ctx, float x, float y, float w, float h,
        float r, float g, float b, float a, float r1, float g1, float b1, float a1, int direction) =>
        Guard(ctx, list => list.Add(new("gradient", x, y, w, h, [r, g, b, a],
            RgbaEnd: [r1, g1, b1, a1], Direction: direction)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PushClip(void* ctx, float x, float y, float w, float h) =>
        Guard(ctx, list => list.Add(new("pushClip", x, y, w, h, [])));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PopClip(void* ctx) =>
        Guard(ctx, list => list.Add(new("popClip", 0, 0, 0, 0, [])));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Text(void* ctx, float x, float y, StrView text, float scale,
        float r, float g, float b, float a, int align) =>
        Guard(ctx, list => list.Add(new("text", x, y, 0, 0, [r, g, b, a], text.ToString(), 16 * scale, 0, align)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TextPx(void* ctx, float x, float y, StrView text, float size, int weight,
        float r, float g, float b, float a, int align) =>
        Guard(ctx, list => list.Add(new("text", x, y, 0, 0, [r, g, b, a], text.ToString(), size, weight, align)));

    // Deterministic approximate font metrics for the offline renderer.
    private static void Metrics(StrView text, float size, float* width, float* height)
    {
        if (width != null) *width = text.ToString().EnumerateRunes().Count() * size * 0.53f;
        if (height != null) *height = size;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Measure(void* ctx, StrView text, float scale, float* width, float* height) =>
        Guard(ctx, _ => Metrics(text, 16 * scale, width, height));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MeasurePx(void* ctx, StrView text, float size, int weight, float* width, float* height) =>
        Guard(ctx, _ => Metrics(text, size, width, height));
}
