using Vise;

using ViseMenu.Framework;

namespace ViseMenu;

public sealed class Preferences(bool kerosene)
{
    internal bool Kerosene { get; } = kerosene;
    internal static readonly string[] Themes = ["Classic Blue", "Vice Dusk", "Crimson", "Emerald", "Midnight"];
    internal static readonly string[] Keys = ["Insert", "F4", "F5", "F8", "F9", "Home"];
    internal int ToggleVk => ToggleKey switch { "F4" => 115, "F5" => 116, "F8" => 119, "F9" => 120, "Home" => 36, _ => 45 };
    internal static readonly string[] WaypointKeys = ["Off", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "Num 0", "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9"];
    internal int WaypointVk => Array.IndexOf(WaypointKeys, WaypointKey) switch
    {
        <= 0 => 0,
        <= 8 and var i => 115 + i,
        var i => 96 + i - 9
    };

    [Setting("Theme", Category = "Appearance"), SettingOptions("Classic Blue", "Vice Dusk", "Crimson", "Emerald", "Midnight")]
    public string Theme { get; set; } = "Classic Blue";

    [Setting("UI Scale", Category = "Appearance", Order = 1), SettingRange(.85, 1.5, Step = .05)]
    public float Scale { get; set; } = 1;

    [Setting("Language", Category = "Appearance", Order = 7,
        Description = "en, de, es, fr, pt-BR, ru, tr, vi, or the name of a file in the menu's locales folder.")]
    public string Language { get; set; } = "en";

    [Setting("Picture Previews", Category = "Appearance", Order = 8,
        Description = "Show the game's own picture of the selected model or item beside the menu.")]
    public bool PicturePreviews { get; set; } = true;

    [Setting("Font Size", Category = "Appearance", Order = 2), SettingRange(.85, 1.3, Step = .05)]
    public float Font { get; set; } = 1;

    [Setting("Menu Opacity", Category = "Appearance", Order = 3), SettingRange(.8, 1, Step = .05)]
    public float Opacity { get; set; } = .95f;

    [Setting("Menu Width", Category = "Appearance", Order = 4), SettingRange(.18, .30, Step = .005)]
    public float Width { get; set; } = .225f;

    [Setting("Position X", Category = "Appearance", Order = 5), SettingRange(.01, .75, Step = .01)]
    public float X { get; set; } = .024f;

    [Setting("Position Y", Category = "Appearance", Order = 6), SettingRange(.01, .40, Step = .01)]
    public float Y { get; set; } = .036f;

    [Setting("Toggle Key", Category = "Controls"), SettingOptions("Insert", "F4", "F5", "F8", "F9", "Home")]
    public string ToggleKey { get; set; } = "Insert";

    [Setting("Lock Game Input", Category = "Controls", Order = 2,
        Description = "Block gameplay controls while the trainer is open. Turn off to move while browsing.")]
    public bool LockGameInput { get; set; } = true;

    [Setting("Waypoint TP Quick Hotkey", Category = "Controls", Order = 1),
     SettingOptions("Off", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "Num 0", "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9")]
    public string WaypointKey { get; set; } = kerosene ? "Off" : "F6";

    [Setting("Flight Keys", Category = "Controls", Order = 3,
        Description = "Keyboard layout of the noclip and freecam movement keys. Auto follows the Windows keyboard.")]
    [SettingOptions("Auto", "WASD (QWERTY)", "ZQSD (AZERTY)", "WASD (QWERTZ)")]
    public string FlightKeys { get; set; } = "Auto";
    internal int FlightKeysIndex => Math.Max(0, Array.IndexOf(KeyLayout.Names, FlightKeys));

    [Setting("Persist Core Gameplay Toggles", Category = "Persistence",
        Description = "Keep the saved gameplay toggles below across restarts. See Settings > At Start in the menu.")]
    public bool PersistToggles { get; set; } = true;

    // Keep the live toggle independent of whether it should survive a reload.
    internal bool NeverWanted { get; set; }

    [Setting("Saved Never Wanted", Category = "Persistence", Order = 1,
        Description = "Requires Persist Core Gameplay Toggles. Also updates the live toggle.")]
    public bool SavedNeverWanted
    {
        get => PersistToggles && NeverWanted;
        set => NeverWanted = value;
    }

    // Live state that other areas read and set, such as saved loadouts.
    internal bool GodMode { get; set; }
    internal bool InfiniteFocus { get; set; }
    internal bool InfiniteAmmo { get; set; }
    internal bool VehicleGodMode { get; set; }
    internal bool Seatbelt { get; set; }
    internal bool SuperJump { get; set; }
    internal float FastRun { get; set; } = 1;

    [Setting("Saved God Mode", Category = "Persistence", Order = 2)]
    public bool SavedGodMode { get => PersistToggles && GodMode; set => GodMode = value; }

    [Setting("Saved Infinite Focus", Category = "Persistence", Order = 3)]
    public bool SavedInfiniteFocus { get => PersistToggles && InfiniteFocus; set => InfiniteFocus = value; }

    [Setting("Saved Infinite Ammo", Category = "Persistence", Order = 4)]
    public bool SavedInfiniteAmmo { get => PersistToggles && InfiniteAmmo; set => InfiniteAmmo = value; }

    [Setting("Saved Vehicle God Mode", Category = "Persistence", Order = 5)]
    public bool SavedVehicleGodMode { get => PersistToggles && VehicleGodMode; set => VehicleGodMode = value; }

    [Setting("Saved Seatbelt", Category = "Persistence", Order = 6)]
    public bool SavedSeatbelt { get => PersistToggles && Seatbelt; set => Seatbelt = value; }

    internal bool AnySavedToggle => NeverWanted || GodMode || InfiniteFocus || InfiniteAmmo || VehicleGodMode || Seatbelt;

    internal void ClearSavedToggles() =>
        NeverWanted = GodMode = InfiniteFocus = InfiniteAmmo = VehicleGodMode = Seatbelt = false;

    internal void Reset()
    {
        var defaults = new Preferences(Kerosene);
        foreach (var property in typeof(Preferences).GetProperties())
            property.SetValue(this, property.GetValue(defaults));
    }
}
