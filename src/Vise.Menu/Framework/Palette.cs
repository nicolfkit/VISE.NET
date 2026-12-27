using Vise;

namespace ViseMenu.Framework;

// ThemeSource palettes in upstream menu_banner.hpp, in ThemeId order.
internal sealed record Palette(SettingColor TopLeft, SettingColor TopRight, SettingColor BottomLeft,
    SettingColor BottomRight, SettingColor Accent, SettingColor Dim, SettingColor Footer,
    SettingColor Toggle, SettingColor SelectedToggle)
{
    internal static Palette For(Preferences s) => Themes[Math.Max(0, Array.IndexOf(Preferences.Themes, s.Theme))];

    private static readonly Palette[] Themes =
    [
        new(new(26, 84, 184, 250), new(22, 72, 164, 250), new(13, 53, 128, 250),
            new(9, 38, 98, 250), new(78, 158, 255, 255), new(78, 158, 255, 115),
            new(9, 20, 38, 242), new(46, 230, 138, 255), new(13, 138, 78, 255)),
        new(new(27, 53, 136, 250), new(68, 42, 140, 250), new(114, 38, 126, 250),
            new(140, 44, 126, 250), new(46, 232, 255, 255), new(46, 232, 255, 110),
            new(22, 13, 36, 242), new(46, 232, 255, 255), new(0, 124, 148, 255)),
        new(new(186, 28, 42, 250), new(148, 20, 32, 250), new(102, 11, 20, 250),
            new(72, 7, 13, 250), new(255, 86, 102, 255), new(255, 86, 102, 110),
            new(34, 10, 14, 242), new(52, 232, 142, 255), new(13, 138, 78, 255)),
        new(new(26, 145, 88, 250), new(20, 118, 70, 250), new(11, 80, 47, 250),
            new(7, 56, 32, 250), new(60, 232, 146, 255), new(60, 232, 146, 110),
            new(9, 30, 20, 242), new(68, 242, 155, 255), new(12, 125, 68, 255)),
        new(new(36, 40, 50, 252), new(26, 30, 38, 252), new(16, 19, 25, 252),
            new(10, 12, 16, 252), new(240, 194, 84, 255), new(240, 194, 84, 110),
            new(13, 15, 20, 246), new(240, 194, 84, 255), new(158, 115, 18, 255)),
    ];
}
