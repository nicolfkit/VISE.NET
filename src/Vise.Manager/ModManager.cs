using System.Runtime.InteropServices;
using Vise.Interop;

namespace Vise.Manager;

internal sealed unsafe class ModManager
{
    private readonly Catalog _catalog;
    private readonly Menu _menu;
    private readonly object _gate = new();
    private const int StallMs = 500;
    private const int InputCapacity = 1024;
    private readonly Queue<(KeyBind Key, bool Repeat, long Time)> _input = [];
    private readonly delegate* unmanaged[Cdecl]<int, void> _capture;
    private KeyBind _toggle;
    private bool _open;
    private long _lastTick;
    private volatile View? _view;
    internal bool HudAvailable { get; set; }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string name);

    internal ModManager(HostApiV1* host, string modsDir)
    {
        _catalog = new(host, modsDir);
        _menu = new(_catalog);
        nint core = OperatingSystem.IsWindows() ? GetModuleHandleW("vise_core.dll") : 0;
        if (core != 0 && NativeLibrary.TryGetExport(core, "vise_core_set_input_capture", out var address))
            _capture = (delegate* unmanaged[Cdecl]<int, void>)address;
    }

    internal void Start() => _catalog.Start();

    internal void Key(uint vk, int down, uint modifiers)
    {
        if (down == 0 || vk is 0 or > 255)
            return;
        var key = new KeyBind((int)vk, (KeyModifiers)(modifiers & 7));
        lock (_gate)
        {
            long now = Environment.TickCount64;
            if (_open && (vk is 0x72 or Keys.Escape || key == _toggle) && now - _lastTick >= StallMs)
            {
                Abort();
                return;
            }
            // Timestamps are ordered under _gate, so expired presses form a prefix.
            if (_input.Count == InputCapacity)
            {
                while (_input.TryPeek(out var oldest) && now - oldest.Time >= StallMs)
                    _input.Dequeue();
            }
            if (_input.Count < InputCapacity)
                _input.Enqueue((key, (modifiers & 8) != 0, now));
        }
    }

    // Only the capture state and the input queue are shared with the window thread.
    // Never hold this lock across file I/O, rendering or a call into a mod.
    internal void Abort()
    {
        lock (_gate)
        {
            _input.Clear();
            SetOpen(false);
        }
    }

    private void SetOpen(bool open)
    {
        if (!open)
            _view = null;
        if (_open == open)
            return;
        _open = open;
        if (_capture != null)
            _capture(open ? 1 : 0);
    }

    internal void Tick(HostApiV1* host, double dt)
    {
        int count;
        lock (_gate)
        {
            _lastTick = Environment.TickCount64;
            count = _input.Count;
        }
        _catalog.Poll();
        _menu.Reconcile();
        while (count-- > 0)
        {
            (KeyBind Key, bool Repeat, long Time) press;
            bool open;
            lock (_gate)
            {
                if (!_input.TryDequeue(out press))
                    break;
                // A pause or slow reload can leave a backlog of obsolete commands.
                if (Environment.TickCount64 - press.Time >= StallMs)
                    continue;
                open = _open;
                if (!open && HudAvailable && press.Key == _catalog.Preferences.MenuKey)
                {
                    if (!press.Repeat)
                    {
                        _toggle = press.Key;
                        _menu.Reset();
                        SetOpen(true);
                    }
                    continue;
                }
            }

            if (open)
            {
                if (!_menu.Input(press.Key, press.Repeat))
                    lock (_gate)
                        SetOpen(false);
            }
            else if (!press.Repeat)
                foreach (var mod in _catalog.Mods)
                    mod.Press(press.Key);
        }

        bool disableControls;
        lock (_gate)
            disableControls = _open;
        if (disableControls)
            GameControls.Disable(host);

        foreach (var mod in _catalog.Mods)
            mod.Tick(host, dt);

        lock (_gate)
            if (!_open)
                return;
        _menu.Reconcile();
        var view = _menu.Snapshot();
        lock (_gate)
        {
            // A stalled tick can lose capture while building the snapshot.
            if (_open)
            {
                _toggle = _catalog.Preferences.MenuKey;
                _view = view;
            }
        }
    }

    internal void Draw(DrawApiV1* draw)
    {
        if (_view is { } view)
            Hud.Draw(draw, view);
    }

    internal void Stop(bool quarantined)
    {
        _menu.Reset();
        _catalog.Stop(quarantined);
    }
}
