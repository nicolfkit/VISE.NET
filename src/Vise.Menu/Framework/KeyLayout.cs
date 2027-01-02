using System.Runtime.InteropServices;
using Vise;

namespace ViseMenu.Framework;

// Port of upstream keyboard_layout.hpp and filter_keyboard.hpp. Flight keys are chosen by where they
// sit on the keyboard, so W/A/S/D on QWERTY is Z/Q/S/D on AZERTY.
internal static class KeyLayout
{
    internal static readonly string[] Names = ["Auto", "WASD (QWERTY)", "ZQSD (AZERTY)", "WASD (QWERTZ)"];

    // Set 1 scan code of a key named by its US letter, 0 for a key that is not remapped.
    private static uint Scan(int key) => key switch
    {
        'Q' => 0x10, 'W' => 0x11, 'E' => 0x12, 'A' => 0x1E, 'S' => 0x1F, 'D' => 0x20, 'Z' => 0x2C, 'X' => 0x2D, _ => 0
    };

    // The virtual key for a US letter under the choice. Auto asks the layout through scanToKey.
    internal static int Map(int choice, int key, Func<uint, uint> scanToKey)
    {
        switch (choice)
        {
            case 1: return key;
            case 2: return key switch { 'W' => 'Z', 'A' => 'Q', 'Q' => 'A', 'Z' => 'W', _ => key };
            case 3: return key == 'Z' ? 'Y' : key;
            default:
                uint scan = Scan(key);
                uint mapped = scan == 0 ? 0 : scanToKey(scan);
                return mapped is > 0 and <= 255 ? (int)mapped : key;
        }
    }

    internal static int Map(int choice, int key) => Map(choice, key, CurrentLayout);

    private static uint CurrentLayout(uint scan) => OperatingSystem.IsWindows()
        ? MapVirtualKeyExW(scan, 1 /* MAPVK_VSC_TO_VK */, GameLayout()) : 0;

    private static nint GameLayout() => GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));

    // The text a key types in the game window's layout. Falls back to the manager's US table.
    internal static string Text(KeyBind key)
    {
        char us = key.ToCharacter();
        if (!OperatingSystem.IsWindows()) return us == '\0' ? "" : us.ToString();
        bool altGr = key.Modifiers == (KeyModifiers.Ctrl | KeyModifiers.Alt) ||
            key.Modifiers == (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift);
        if (!altGr && (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) != 0) return "";
        if (key.VirtualKey is >= 96 and <= 105 || key.VirtualKey < 32) return us == '\0' ? "" : us.ToString();
        var state = new byte[256];
        if ((key.Modifiers & KeyModifiers.Shift) != 0) state[0x10] = state[0xA0] = 0x80;
        if (altGr) state[0x11] = state[0xA2] = state[0x12] = state[0xA5] = 0x80;
        if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 1;
        nint layout = GameLayout();
        var text = new char[8];
        // Flag 4 keeps Windows' dead key state intact.
        int count = ToUnicodeEx((uint)key.VirtualKey, MapVirtualKeyExW((uint)key.VirtualKey, 0, layout), state, text,
            text.Length, 4, layout);
        if (count is < 0 or > 8) return "";
        if (count == 0) return altGr || us == '\0' ? "" : us.ToString();
        return Array.Exists(text[..count], char.IsControl) ? "" : new string(text, 0, count);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetKeyboardLayout(uint thread);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint MapVirtualKeyExW(uint code, uint type, nint layout);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] text, int size,
        uint flags, nint layout);
}
