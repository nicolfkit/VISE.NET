using System.Runtime.InteropServices;
using Vise.Interop;

namespace Vise.Manager;

internal sealed unsafe class ModManager : IModInput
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
    private ViseContext? _owner;
    private readonly bool[] _down = new bool[256];
    private readonly bool[] _held = new bool[256];
    private volatile HudCommand[][] _frames = [];
    private int _aborts;
    private bool _ownerLocks = true;
    private bool Captured => _open || _owner != null;
    private long _lastTick;
    private volatile View? _view;
    internal bool MenuAvailable { get; set; }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string name);

    internal ModManager(HostApiV1* host, string modsDir)
    {
        _catalog = new(host, modsDir, this);
        _canvases = new(modsDir);
        _menu = new(_catalog);
        nint core = OperatingSystem.IsWindows() ? GetModuleHandleW("vise_core.dll") : 0;
        if (core != 0 && NativeLibrary.TryGetExport(core, "vise_core_set_input_capture", out var address))
            _capture = (delegate* unmanaged[Cdecl]<int, void>)address;
    }

    internal void Start() => _catalog.Start();

    internal void Key(uint vk, int down, uint modifiers)
    {
        if (vk is 0 or > 255)
            return;
        var key = new KeyBind((int)vk, (KeyModifiers)(modifiers & 7));
        lock (_gate)
        {
            _down[vk] = down != 0;
            if (down == 0)
                return;
            long now = Environment.TickCount64;
            if (Captured && (vk is 0x72 or Keys.Escape || key == _toggle) && now - _lastTick >= StallMs)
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

    // One exclusive owner. Moving directly from a mod to the manager must
    // leave window capture active without an intermediate release.
    private void SetCapture(bool manager, ViseContext? owner = null)
    {
        bool before = Captured;
        _open = manager;
        _owner = owner;
        if (!manager)
            _view = null;
        if (before != Captured && _capture != null)
            _capture(Captured ? 1 : 0);
    }

    public bool Capture(ViseContext owner, KeyBind toggle, bool lockGameControls)
    {
        lock (_gate)
        {
            if (!MenuAvailable || _open || (_owner != null && _owner != owner))
                return false;
            _toggle = toggle;
            _ownerLocks = lockGameControls;
            SetCapture(false, owner);
            return true;
        }
    }

    public void Release(ViseContext owner)
    {
        lock (_gate)
            if (_owner == owner)
                SetCapture(false);
    }

    public bool Owns(ViseContext owner)
    {
        lock (_gate)
            return _owner == owner;
    }

    public bool Held(ViseContext owner, int key)
    {
        lock (_gate)
            return !_open && (_owner == null || _owner == owner) && _held[key];
    }

    internal void Abort()
    {
        lock (_gate)
        {
            ++_aborts;
            _input.Clear();
            Array.Clear(_down);
            Array.Clear(_held);
            _frames = [];
            SetCapture(false);
        }
    }

    internal void Tick(HostApiV1* host, double dt)
    {
        int count, generation;
        lock (_gate)
        {
            _lastTick = Environment.TickCount64;
            count = _input.Count;
            generation = _aborts;
            _down.CopyTo(_held, 0);
        }
        foreach (var mod in _catalog.Mods)
            mod.Context?.BeginFrame();
        _catalog.Poll();
        _menu.Reconcile();
        while (count-- > 0)
        {
            (KeyBind Key, bool Repeat, long Time) press;
            bool open;
            ViseContext? owner;
            lock (_gate)
            {
                if (!_input.TryDequeue(out press))
                    break;
                // A pause or slow reload can leave a backlog of obsolete commands.
                if (Environment.TickCount64 - press.Time >= StallMs)
                    continue;
                open = _open;
                owner = _owner;
                if (!open && MenuAvailable && press.Key == _catalog.Preferences.MenuKey)
                {
                    if (!press.Repeat)
                    {
                        _toggle = press.Key;
                        _menu.Reset();
                        SetCapture(true);
                    }
                    continue;
                }
            }

            if (open)
            {
                if (!_menu.Input(press.Key, press.Repeat))
                    lock (_gate)
                        SetCapture(false);
            }
            else
            {
                foreach (var mod in _catalog.Mods)
                {
                    if (owner != null && owner != mod.Context)
                        continue;
                    mod.Press(press.Key, press.Repeat);
                    lock (_gate)
                        if (owner != null || _owner != null)
                            break;
                }
            }
        }

        List<HudCommand[]>? frames = null;
        foreach (var mod in _catalog.Mods)
        {
            mod.Tick(host, dt);
            if (mod.Context?.Frame is { Length: > 0 } frame)
                (frames ??= []).Add(frame);
        }

        bool suppress, manager;
        lock (_gate)
        {
            // The manager's own menu always locks; a mod may keep capture without it.
            manager = _open;
            suppress = manager || (_owner != null && _ownerLocks);
            if (generation == _aborts)
                _frames = frames?.ToArray() ?? [];
        }
        if (suppress)
            GameControls.Disable(host);
        if (!manager)
            return;
        _menu.Reconcile();
        var view = _menu.Snapshot();
        lock (_gate)
        {
            if (_open)
            {
                _toggle = _catalog.Preferences.MenuKey;
                _view = view;
            }
        }
    }

    private readonly Canvases _canvases;
    internal void Draw(DrawApiV1* draw) => Hud.Draw(draw, _view, _frames, _canvases);

    internal void Stop(bool quarantined)
    {
        _menu.Reset();
        _catalog.Stop(quarantined);
        _canvases.Abandon();
    }
}
