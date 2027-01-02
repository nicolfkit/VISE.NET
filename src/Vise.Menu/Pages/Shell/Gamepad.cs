using System.Runtime.InteropServices;
using Vise;

namespace ViseMenu.Pages.Shell;

// Xbox (XInput) navigation. The pad is turned into the same key events the keyboard sends.
internal sealed partial class ShellArea
{
    private const ushort DpadUp = 1, DpadDown = 2, DpadLeft = 4, DpadRight = 8, LeftShoulder = 0x100,
        RightShoulder = 0x200, ButtonA = 0x1000, ButtonB = 0x2000, ButtonX = 0x4000, ButtonY = 0x8000;

    private static readonly (string Label, ushort Modifier, ushort Key)[] Combos =
    [
        ("RB + D-Pad Left", RightShoulder, DpadLeft), ("RB + A", RightShoulder, ButtonA),
        ("LB + D-Pad Left", LeftShoulder, DpadLeft), ("LB + D-Pad Right", LeftShoulder, DpadRight),
    ];

    [StructLayout(LayoutKind.Sequential)]
    private struct PadState
    {
        internal uint Packet;
        internal ushort Buttons;
        internal byte LeftTrigger, RightTrigger;
        internal short LeftX, LeftY, RightX, RightY;
    }

    [DllImport("xinput1_4.dll", ExactSpelling = true)]
    private static extern uint XInputGetState(uint user, out PadState state);

    private bool _padSupported = OperatingSystem.IsWindows();
    private string _controller = "None";
    private int _pad = -1;
    private double _padSearch;
    private ushort _buttons, _suppressed;
    private readonly Dictionary<ushort, double> _repeat = [];

    private void PollGamepad(double seconds)
    {
        if (!_padSupported || !_gamepad) return;
        PadState state = default;
        try
        {
            if (_pad >= 0 && XInputGetState((uint)_pad, out state) != 0) _pad = -1;
            // Asking an empty slot is slow, so look for a new controller once a second.
            if (_pad < 0 && (_padSearch -= seconds) <= 0)
            {
                _padSearch = 1;
                for (uint user = 0; user < 4 && _pad < 0; user++)
                    if (XInputGetState(user, out state) == 0) _pad = (int)user;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _padSupported = false;
            return;
        }
        _controller = _pad < 0 ? "None" : "Xbox (XInput)";
        ApplyPad(_pad < 0 ? (ushort)0 : state.Buttons, seconds);
    }

    internal void ApplyPad(ushort buttons, double seconds)
    {
        ushort pressed = (ushort)(buttons & ~_buttons);
        _buttons = buttons;
        var combo = Combos[_combo];
        bool chord = _gamepadShortcut && (buttons & combo.Modifier) != 0 && (buttons & combo.Key) != 0;
        if (chord && (pressed & (combo.Modifier | combo.Key)) != 0)
        {
            _suppressed = combo.Key;
            _menu.Key(new(_menu.Settings.ToggleVk), false);
            return;
        }
        // Do not treat the chord's second button as navigation until it is released.
        _suppressed &= buttons;
        if (!_menu.Open)
        {
            _repeat.Clear();
            return;
        }
        Held(DpadUp, 38, 1);
        Held(DpadDown, 40, 1);
        Held(DpadLeft, 37, 1);
        Held(DpadRight, 39, 1);
        Held(LeftShoulder, 38, 8);
        Held(RightShoulder, 40, 8);
        if ((pressed & ~_suppressed & ButtonA) != 0) _menu.Key(new(13), false);
        if ((pressed & ButtonB) != 0) _menu.Key(new(27), false);
        if ((pressed & (ButtonX | ButtonY)) != 0) _menu.Key(new(118), false);

        void Held(ushort button, int key, int steps)
        {
            // Shoulders held for the open chord do not page.
            if ((buttons & button) == 0 || (_suppressed & button) != 0 ||
                _gamepadShortcut && button == combo.Modifier && (buttons & combo.Key) != 0)
            {
                _repeat.Remove(button);
                return;
            }
            bool repeat = _repeat.TryGetValue(button, out double wait);
            if (repeat && (wait -= seconds) > 0)
            {
                _repeat[button] = wait;
                return;
            }
            // A shoulder waits for the hold delay, so that starting the chord does not move the list.
            if (!repeat && steps > 1)
            {
                _repeat[button] = .35;
                return;
            }
            _repeat[button] = repeat ? .075 : .35;
            // A button held since before the menu opened was not pressed for it.
            repeat |= (pressed & button) == 0 && steps == 1;
            for (int i = 0; i < steps && _menu.Open; i++) _menu.Key(new(key), repeat);
        }
    }
}
