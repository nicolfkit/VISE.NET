using Vise.Interop;

namespace Vise.Manager;

// Only touched inside HUD callbacks, apart from Abandon. Never store a borrowed draw table or call it from shutdown.
internal sealed unsafe class Canvases(string home)
{
    // Canvases left on screen when a session ended. VISE does not free them with the plugin, and only a HUD
    // callback can, so the next session of the same installation (mods folder) does. VISE takes ids from a
    // counter, so a stale one names nothing else.
    private static readonly List<(string Home, uint Id)> s_orphans = [];

    private readonly Dictionary<object, (uint Id, CanvasImage Image)> _live = [];
    private readonly HashSet<object> _visible = [];
    // VISE does not promise that unregister_hud waits for a callback that is already running.
    private readonly object _gate = new();
    private bool _over;

    internal bool Begin(DrawApiV1* draw, HudCommand[][] frames)
    {
        if (draw == null || draw->Size < sizeof(DrawApiV1) || draw->CreateCanvas == null ||
            draw->UpdateCanvas == null || draw->DrawCanvas == null || draw->DestroyCanvas == null)
            return false;

        lock (_gate)
        {
            if (_over) return false;
            Collect(draw, frames);
        }
        return true;
    }

    private void Collect(DrawApiV1* draw, HudCommand[][] frames)
    {
        lock (s_orphans)
            s_orphans.RemoveAll(orphan =>
            {
                if (orphan.Home != home) return false;
                draw->DestroyCanvas(draw->Ctx, orphan.Id);
                return true;
            });
        if (_live.Count > 0)
        {
            _visible.Clear();
            foreach (var frame in frames)
                foreach (ref readonly var command in frame.AsSpan())
                    if (command.Image != null)
                        _visible.Add(command.Image.Key);
            foreach (var pair in _live)
                if (!_visible.Contains(pair.Key))
                {
                    draw->DestroyCanvas(draw->Ctx, pair.Value.Id);
                    _live.Remove(pair.Key);
                }
        }
    }

    // The session is over: nothing is drawn or created from here on.
    internal void Abandon()
    {
        lock (_gate)
        {
            _over = true;
            lock (s_orphans)
                foreach (var (id, _) in _live.Values)
                    s_orphans.Add((home, id));
            _live.Clear();
        }
    }

    internal void Draw(DrawApiV1* draw, CanvasImage image, float x, float y, float w, float h, SettingColor tint)
    {
        lock (_gate)
            if (!_over)
                Paint(draw, image, x, y, w, h, tint);
    }

    private void Paint(DrawApiV1* draw, CanvasImage image, float x, float y, float w, float h, SettingColor tint)
    {
        if (!_live.TryGetValue(image.Key, out var current))
        {
            current.Id = draw->CreateCanvas(draw->Ctx, (uint)image.Width, (uint)image.Height);
            if (current.Id == 0) return;
        }
        if (!ReferenceEquals(current.Image, image))
        {
            fixed (byte* bytes = image.Pixels)
                if (draw->UpdateCanvas(draw->Ctx, current.Id, bytes, (nuint)image.Pixels.Length,
                        (uint)image.Width * 4) == 0)
                {
                    Drop(draw, image.Key, current.Id);
                    return;
                }
            _live[image.Key] = (current.Id, image);
        }
        if (draw->DrawCanvas(draw->Ctx, current.Id, x, y, w, h,
                tint.R / 255f, tint.G / 255f, tint.B / 255f, tint.A / 255f) == 0)
            Drop(draw, image.Key, current.Id);
    }

    private void Drop(DrawApiV1* draw, object key, uint id)
    {
        draw->DestroyCanvas(draw->Ctx, id);
        _live.Remove(key);
    }
}
