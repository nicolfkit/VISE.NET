namespace Vise;

// Commands retain immutable pixel versions. The key is shared across updates, never a mod object.
internal sealed record CanvasImage(object Key, int Width, int Height, byte[] Pixels);

/// <summary>RGBA8 artwork for HudFrame.Canvas. Update copies the source on the calling thread.</summary>
public sealed class HudCanvas : IDisposable
{
    private readonly object _key = new();
    private CanvasImage? _image;
    internal CanvasImage Image => _image ?? throw new ObjectDisposedException(nameof(HudCanvas));
    public int Width { get; }
    public int Height { get; }

    public HudCanvas(int width, int height, ReadOnlySpan<byte> rgba, int strideBytes = 0)
    {
        if (width is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        _image = Copy(rgba, strideBytes);
    }

    private CanvasImage Copy(ReadOnlySpan<byte> source, int stride)
    {
        int row = Width * 4;
        if (stride == 0) stride = row;
        if (stride < row || (long)stride * (Height - 1) + row > source.Length)
            throw new ArgumentException("Expected a complete RGBA8 image with at least four bytes per pixel.");
        byte[] pixels = new byte[row * Height];
        for (int i = 0; i < Height; i++)
            source.Slice(i * stride, row).CopyTo(pixels.AsSpan(i * row));
        return new(_key, Width, Height, pixels);
    }

    public void Update(ReadOnlySpan<byte> rgba, int strideBytes = 0)
    {
        ObjectDisposedException.ThrowIf(_image == null, this);
        _image = Copy(rgba, strideBytes);
    }

    /// <summary>Releases the local image. Submitted snapshots remain valid until replaced.</summary>
    public void Dispose() => _image = null;
}
