using System.Runtime.InteropServices;
using Vise;

namespace ViseMenu.Previews;

// Decodes on a pool thread and draws on the script tick. The worker never touches mod callbacks.
// Without the game's texture pack the picture rows just have no panel.
internal sealed class PreviewPanel(ViseContext context)
{
    internal const int Width = 512, Height = 256;
    private const int Capacity = 20;
    private const string StorePath = "data/ttdb/ui/ttdb_ui.ttpf";

    private readonly record struct Job(ulong Texture, PictureStyle Style);

    private readonly List<(Job Job, byte[]? Frame)> _cache = [];
    private Task<byte[]?>? _task;
    private Job _working;
    private TextureStore? _store;
    private HudCanvas? _canvas;
    private Job _shown;
    private volatile bool _unavailable;

    // VISE_GAME_DIR, else the first of the mod's, process's and current folders (or a parent) with the pack.
    private string? Find()
    {
        string? game = Environment.GetEnvironmentVariable("VISE_GAME_DIR");
        IEnumerable<string?> roots = !string.IsNullOrEmpty(game) ? [game]
            : [context.ConfigDirectory, Path.GetDirectoryName(Environment.ProcessPath), Environment.CurrentDirectory];
        foreach (string? root in roots)
        {
            var folder = string.IsNullOrEmpty(root) ? null : new DirectoryInfo(root);
            for (int i = 0; i < 6 && folder != null; i++, folder = folder.Parent)
                if (Path.Combine(folder.FullName, StorePath) is var path && File.Exists(path)) return path;
        }
        return null;
    }

    // A 512x256 RGBA card: the picture centered on a gradient, light under tattoo ink.
    internal static byte[] Compose(TextureImage picture, PictureStyle style)
    {
        var frame = new byte[Width * Height * 4];
        int left = (Width - picture.Width) / 2, top = (Height - picture.Height) / 2;
        for (int y = 0; y < Height; y++)
        {
            int shade = style == PictureStyle.Ink ? 219 - y / 9 : 40 - y / 14;
            for (int x = 0; x < Width; x++)
            {
                int sx = x - left, sy = y - top;
                uint source = sx < 0 || sy < 0 || sx >= picture.Width || sy >= picture.Height
                    ? 0 : picture.Argb[sy * picture.Width + sx];
                uint a = source >> 24;
                var pixel = frame.AsSpan((y * Width + x) * 4, 4);
                pixel[0] = (byte)((((source >> 16) & 255) * a + (uint)shade * (255 - a) + 127) / 255);
                pixel[1] = (byte)((((source >> 8) & 255) * a + (uint)(shade + 2) * (255 - a) + 127) / 255);
                pixel[2] = (byte)(((source & 255) * a + (uint)(shade + 10) * (255 - a) + 127) / 255);
                pixel[3] = 255;
            }
        }
        return frame;
    }

    private byte[]? Load(Job job)
    {
        try
        {
            if (_store == null)
            {
                if (Find() is not { } path)
                {
                    _unavailable = true;
                    return null;
                }
                _store = new(path);
            }
            if (_store.Decode(job.Texture) is not { } picture || picture.Width > Width || picture.Height > Height ||
                job.Style == PictureStyle.Photo && (picture.Width != Width || picture.Height != Height)) return null;
            return Compose(picture, job.Style);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // A store that does not open is not tried again. A texture that does not decode is skipped.
            if (_store == null) _unavailable = true;
            return null;
        }
    }

    // The card for a picture, or null while it loads or when there is none.
    private HudCanvas? Card(Picture picture)
    {
        if (_task is { IsCompleted: true })
        {
            _cache.Insert(0, (_working, _task.IsCompletedSuccessfully ? _task.Result : null));
            if (_cache.Count > Capacity) _cache.RemoveAt(Capacity);
            _task = null;
        }
        if (picture.Texture == 0) return null;
        var job = new Job(picture.Texture, picture.Style);
        int at = _cache.FindIndex(e => e.Job == job);
        if (at < 0)
        {
            if (_task == null && !_unavailable)
            {
                _working = job;
                _task = Task.Run(() => Load(job));
            }
            return null;
        }
        var entry = _cache[at];
        _cache.RemoveAt(at);
        _cache.Insert(0, entry);
        if (entry.Frame == null) return null;
        if (_canvas == null) _canvas = new(Width, Height, entry.Frame);
        else if (_shown != job) _canvas.Update(entry.Frame);
        _shown = job;
        return _canvas;
    }

    // Beside the menu at (x, y, width), on whichever side has room.
    internal void Draw(HudFrame frame, Picture picture, string label, float x, float y, float width, float scale,
        SettingColor header, SettingColor accent)
    {
        if (picture.Style == PictureStyle.None) return;
        float gap = 12 * scale, leftSpace = x - 2 * gap, rightSpace = 1920 - x - width - 2 * gap;
        bool left = rightSpace < width && leftSpace > rightSpace;
        float w = MathF.Floor(Math.Min(width, left ? leftSpace : rightSpace)), h = MathF.Floor(w / 2);
        float bar = 38 * scale, px = left ? x - gap - w : x + width + gap, top = y + bar;
        if (w < 165 * scale || top + h + gap > 1080) return;
        if (picture.Style == PictureStyle.Paint)
        {
            float split = px + w * .63f;
            frame.Rect(px, top, split - px, h, picture.Primary);
            frame.Rect(split, top, px + w - split, h, picture.Secondary);
        }
        else if (Card(picture) is { } card) frame.Canvas(card, px, top, w, h);
        else return;
        SettingColor white = new(250, 251, 255);
        frame.Rect(px, y, w, bar, header);
        frame.Rect(px, top - 2, w, 2, accent);
        float badge = 0;
        if (picture.Badge is { } text)
        {
            badge = Math.Min(w * .46f, text.Length * 9 * scale + 12);
            frame.Text(px + w - 12 * scale, y + 11 * scale, text, 13 * scale, accent, TextWeight.Bold, TextAlign.Right, badge);
        }
        frame.Text(px + 12 * scale, y + 9 * scale, label, 16 * scale, white, TextWeight.Bold,
            maxWidth: Math.Max(1, w - 24 * scale - badge));
    }

    // The worker must be gone before the mod's load context unloads.
    internal void Close()
    {
        try { _task?.Wait(2000); }
        catch (AggregateException ex) { context.Log($"Preview decode failed: {ex.InnerException?.Message}", LogLevel.Warn); }
        _task = null;
        _cache.Clear();
        _canvas?.Dispose();
        _canvas = null;
        _store?.Dispose();
        _store = null;
        _unavailable = false;
    }
}
