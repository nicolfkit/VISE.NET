namespace Vise;

[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingAttribute(string label) : Attribute
{
    public string Label { get; } = label;
    public string Description { get; set; } = "";
    public string Category { get; set; } = "General";
    public int Order { get; set; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingRangeAttribute(double min, double max) : Attribute
{
    public double Min { get; } = min;
    public double Max { get; } = max;
    public double Step { get; set; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingOptionsAttribute(params string[] options) : Attribute
{
    public string[] Options { get; } = options;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class SettingActionAttribute(string label) : Attribute
{
    public string Label { get; } = label;
    public string Description { get; set; } = "";
    public string Category { get; set; } = "General";
    public int Order { get; set; }
}

[Flags]
public enum KeyModifiers { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>Windows virtual key and exact modifiers. Zero disables the binding.</summary>
public readonly record struct KeyBind(int VirtualKey, KeyModifiers Modifiers = KeyModifiers.None)
{
    public static KeyBind None => default;

    // The host supplies virtual keys, not text events. Use the same US layout as vise-console.
    public char ToCharacter()
    {
        if ((Modifiers & (KeyModifiers.Alt | KeyModifiers.Ctrl)) != 0)
            return '\0';
        bool shift = Modifiers == KeyModifiers.Shift;
        int vk = VirtualKey;
        return vk switch
        {
            >= 'A' and <= 'Z' => (char)(shift ? vk : vk + 32),
            >= '0' and <= '9' => shift ? ")!@#$%^&*("[vk - '0'] : (char)vk,
            >= 96 and <= 105 => (char)('0' + vk - 96),
            32 => ' ',
            >= 186 and <= 192 => (shift ? ":+<_>?~" : ";=,-./`")[vk - 186],
            >= 219 and <= 222 => (shift ? "{|}\"" : "[\\]'")[vk - 219],
            _ => '\0'
        };
    }
}

public readonly record struct SettingColor(byte R, byte G, byte B, byte A = 255);
