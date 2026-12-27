namespace Vise.Manager;

internal static class Keys
{
    internal const int Back = 8, Enter = 13, Escape = 27, Left = 37, Up = 38, Right = 39, Down = 40, Delete = 46;
    internal static bool IsModifier(int vk) => vk is 16 or 17 or 18 or >= 160 and <= 165;

    internal static bool CanToggle(KeyBind key) => key.VirtualKey != 0 && !IsModifier(key.VirtualKey)
        && (key.Modifiers != KeyModifiers.None || key.VirtualKey is not (Enter or Escape or Back or Up or Down or Left or Right or Delete));

    internal static string Name(KeyBind key)
    {
        if (key.VirtualKey == 0)
            return "Unbound";
        string text = key.VirtualKey switch
        {
            >= 112 and <= 135 => $"F{key.VirtualKey - 111}",
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key.VirtualKey).ToString(),
            >= 96 and <= 105 => $"Num {key.VirtualKey - 96}",
            32 => "Space", 9 => "Tab", Left => "Left", Right => "Right", Up => "Up", Down => "Down",
            Enter => "Enter", Delete => "Del", 36 => "Home", 35 => "End", 45 => "Insert",
            _ => $"VK {key.VirtualKey:X2}"
        };
        if ((key.Modifiers & KeyModifiers.Shift) != 0) text = "Shift+" + text;
        if ((key.Modifiers & KeyModifiers.Alt) != 0) text = "Alt+" + text;
        if ((key.Modifiers & KeyModifiers.Ctrl) != 0) text = "Ctrl+" + text;
        return text;
    }
}
