namespace Vise;

public enum TextAlign { Left, Center, Right }
public enum TextWeight { Regular, Semibold, Bold }

/// <summary>Game artwork available through <see cref="HudFrame.GameBackdrop"/>.</summary>
public enum BackdropPreset
{
    /// <summary>Settings screen plum gradient with three palms.</summary>
    Settings = 0,
    /// <summary>Alert screen palm silhouette.</summary>
    AlertPalms = 1,
    /// <summary>Barbed wire fence silhouette.</summary>
    Fence = 2,
    /// <summary>Pool float silhouette.</summary>
    Pool = 3,
    /// <summary>Flamingo silhouettes.</summary>
    Flamingos = 4
}

internal enum Primitive { Rect, Gradient, Line, Text, Canvas, GameBackdrop }
internal readonly record struct HudCommand(Primitive Kind, float X, float Y, float W, float H,
    SettingColor Color, SettingColor End = default, float Size = 0, string? Text = null,
    TextWeight Weight = default, TextAlign Align = default, CanvasImage? Image = null,
    BackdropPreset Preset = default, SettingColor? Fallback = null);

/// <summary>Tick-side draw list. Coordinates use a 1920x1080 design surface, scaled to fit the viewport.</summary>
public sealed class HudFrame
{
    private readonly List<HudCommand> _commands = [];
    internal HudCommand[] Snapshot() => _commands.ToArray();

    public void Rect(float x, float y, float width, float height, SettingColor color, float rounding = 0) =>
        _commands.Add(new(Primitive.Rect, x, y, width, height, color, Size: rounding));

    public void Gradient(float x, float y, float width, float height, SettingColor left, SettingColor right) =>
        _commands.Add(new(Primitive.Gradient, x, y, width, height, left, right));

    /// <summary>Draw a snapshot of a canvas, optionally multiplying its RGBA by a tint.</summary>
    public void Canvas(HudCanvas canvas, float x, float y, float width, float height, SettingColor? tint = null) =>
        _commands.Add(new(Primitive.Canvas, x, y, width, height, tint ?? new(255, 255, 255), Image: canvas.Image));

    /// <summary>Queue game artwork to cover a rectangle, preserving its aspect ratio and anchoring it at the bottom right.</summary>
    /// <remarks>Coordinates and the optional RGBA tint work as in <see cref="Canvas"/>.
    /// If the host lacks ABI 1.11 backdrop support or cannot draw the artwork during replay,
    /// the rectangle is filled with <paramref name="fallback"/> when supplied. Otherwise it is left unchanged.</remarks>
    public void GameBackdrop(float x, float y, float width, float height,
        BackdropPreset preset = BackdropPreset.Settings, SettingColor? tint = null, SettingColor? fallback = null) =>
        _commands.Add(new(Primitive.GameBackdrop, x, y, width, height, tint ?? new(255, 255, 255),
            Preset: preset, Fallback: fallback));

    public void Line(float x, float y, float x2, float y2, SettingColor color, float thickness = 1) =>
        _commands.Add(new(Primitive.Line, x, y, x2, y2, color, Size: thickness));

    public void Text(float x, float y, string text, float size, SettingColor color,
        TextWeight weight = TextWeight.Regular, TextAlign align = TextAlign.Left, float maxWidth = 1920) =>
        _commands.Add(new(Primitive.Text, x, y, maxWidth, 0, color, Size: size, Text: text, Weight: weight, Align: align));
}

internal interface IModInput
{
    bool Capture(ViseContext owner, KeyBind toggle, bool lockGameControls);
    void Release(ViseContext owner);
    bool Owns(ViseContext owner);
    bool Held(ViseContext owner, int key);
}

public sealed partial class ViseContext
{
    private IModInput? _input;
    internal HudCommand[] Frame { get; private set; } = [];

    /// <summary>Per-mod data directory under dotnet/config. Create it before writing files.</summary>
    public string ConfigDirectory { get; }

    /// <summary>Replace this tick's HUD with a copy. Frames expire at the next tick.</summary>
    public void SubmitHud(HudFrame frame)
    {
        if (s_scriptContext != this || _disabled)
            throw new InvalidOperationException("Submit HUD frames on the script tick.");
        Frame = frame.Snapshot();
    }

    /// <summary>Request exclusive keyboard input and game control suppression. The manager takes priority.</summary>
    public bool TryCaptureInput(KeyBind toggle) => TryCaptureInput(toggle, true);

    /// <summary>Request exclusive keyboard input, optionally leaving the game's controls enabled. The manager takes priority.</summary>
    /// <remarks>Call it again while owning capture to change <paramref name="lockGameControls"/>.</remarks>
    public bool TryCaptureInput(KeyBind toggle, bool lockGameControls = true) =>
        s_scriptContext == this && !_disabled && _input?.Capture(this, toggle, lockGameControls) == true;

    public bool HasInputCapture => s_scriptContext == this && _input?.Owns(this) == true;

    public void ReleaseInput()
    {
        if (s_callbackContext == this)
            _input?.Release(this);
    }

    public bool IsKeyDown(int virtualKey) => s_scriptContext == this && !_disabled &&
        virtualKey is > 0 and < 256 && _input?.Held(this, virtualKey) == true;
}
