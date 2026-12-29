using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vise.Interop;

internal sealed record DrawCommand(string Op, float X, float Y, float W, float H, float[] Rgba,
    string Text = "", float Size = 0, int Weight = 0, int Align = 0, float Rounding = 0,
    float Thickness = 0, float[]? RgbaEnd = null, int Direction = 0, uint CanvasId = 0,
    int CanvasWidth = 0, int CanvasHeight = 0, int PixelHash = 0, uint Preset = 0);

internal static unsafe class Recorder
{
    [ThreadStatic] private static List<DrawCommand>? commands;
    [ThreadStatic] private static int backdropResult;
    private static readonly void* context = (void*)0x5678;
    private static readonly Dictionary<uint, CanvasSlot> canvases = [];
    private static uint nextCanvas;
    public static int Created, Updated, Drawn, Destroyed;

    private sealed class CanvasSlot
    {
        public int Width, Height, Hash;
        public byte[] Pixels = [];
    }

    public static void ResetCanvases()
    {
        canvases.Clear();
        nextCanvas = 0;
        Created = Updated = Drawn = Destroyed = 0;
    }

    public static int LiveCanvases => canvases.Count;

    public static DrawApiV1 Begin(float width, float height, bool legacy, BackdropSupport backdrop)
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
            table.Size = MockHost.AbiMinor == 10
                ? (uint)Marshal.OffsetOf<DrawApiV1>(nameof(DrawApiV1.DrawGameBackdrop))
                : (uint)sizeof(DrawApiV1);
            if (backdrop == BackdropSupport.PartialSlot)
                table.Size--;
            // Leave a callable sentinel past a short table to catch an unchecked read.
            if (backdrop != BackdropSupport.MissingSlot)
                table.DrawGameBackdrop = &GameBackdrop;
            backdropResult = backdrop == BackdropSupport.Unavailable ? 0 : 1;
            table.DrawTextPx = &TextPx;
            table.MeasureTextPx = &MeasurePx;
            table.DrawRectGradient = &Gradient;
            table.PushClipRect = &PushClip;
            table.PopClipRect = &PopClip;
            if (MockHost.CanvasSlots)
            {
                table.CreateCanvas = &CreateCanvas;
                table.UpdateCanvas = &UpdateCanvas;
                table.DrawCanvas = &DrawCanvas;
                table.DestroyCanvas = &DestroyCanvas;
            }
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
    private static int GameBackdrop(void* ctx, uint preset, float x, float y, float w, float h,
        float r, float g, float b, float a)
    {
        Guard(ctx, list => list.Add(new("backdrop", x, y, w, h, [r, g, b, a], Preset: preset)));
        return backdropResult;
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static uint CreateCanvas(void* ctx, uint width, uint height)
    {
        uint id = 0;
        Guard(ctx, _ =>
        {
            if (width is 0 or > 1024 || height is 0 or > 1024)
                throw new Exception($"Invalid canvas size {width}x{height}");
            id = ++nextCanvas;
            canvases.Add(id, new() { Width = (int)width, Height = (int)height });
            Created++;
        });
        return id;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int UpdateCanvas(void* ctx, uint id, byte* bytes, nuint length, uint stride)
    {
        int ok = 0;
        Guard(ctx, _ =>
        {
            if (!canvases.TryGetValue(id, out var slot) || bytes == null)
                throw new Exception($"Unknown canvas {id}");
            int row = slot.Width * 4;
            if (stride < row || length < (nuint)(stride * (slot.Height - 1) + row))
                throw new Exception("Canvas upload is shorter than the image");
            slot.Pixels = new byte[row * slot.Height];
            for (int y = 0; y < slot.Height; y++)
                new ReadOnlySpan<byte>(bytes + y * stride, row).CopyTo(slot.Pixels.AsSpan(y * row));
            slot.Hash = Hash(slot.Pixels);
            Updated++;
            ok = 1;
        });
        return ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int DrawCanvas(void* ctx, uint id, float x, float y, float w, float h,
        float r, float g, float b, float a)
    {
        int ok = 0;
        Guard(ctx, list =>
        {
            if (!canvases.TryGetValue(id, out var slot) || slot.Pixels.Length == 0)
                throw new Exception($"Canvas {id} was drawn before an upload");
            list.Add(new("canvas", x, y, w, h, [r, g, b, a], CanvasId: id,
                CanvasWidth: slot.Width, CanvasHeight: slot.Height, PixelHash: slot.Hash));
            Drawn++;
            ok = 1;
        });
        return ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DestroyCanvas(void* ctx, uint id) => Guard(ctx, _ =>
    {
        if (!canvases.Remove(id))
            throw new Exception($"Unknown or already destroyed canvas {id}");
        Destroyed++;
    });

    private static int Hash(byte[] pixels)
    {
        var hash = new HashCode();
        hash.AddBytes(pixels);
        return hash.ToHashCode();
    }
}
