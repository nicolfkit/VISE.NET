using ViseMenu.Framework;

namespace ViseMenu.Pages.Shell;

internal sealed partial class ShellArea
{
    private void StartPage(Page page)
    {
        page.Action("Add a Toggle",
            "Highlight any toggle in the menu and press F7 (X) to choose what happens to it at every start.", () => { });
        page.Action("Reset All", "Puts every toggle back to its default.", () =>
        {
            if (_menu.Starts.Reset()) _menu.Toast("Start settings reset");
        }, confirm: true);
        var entries = _menu.Starts.Entries;
        page.Section("MENU TOGGLES");
        foreach (var (row, label) in StartStates.Remembered) Add(row, label, 1);
        foreach (var e in entries.Where(e => !StartStates.IsRemembered(e.Row) && !StartStates.IsExtension(e.Row)).ToArray())
            Add(e.Row, e.Label, 1);
        var mods = entries.Where(e => StartStates.IsExtension(e.Row)).ToArray();
        if (mods.Length > 0) page.Section("MOD TOGGLES");
        foreach (var e in mods) Add(e.Row, e.Label, 0);

        void Add(string row, string label, int first)
        {
            string[] names = ["LEAVE", "OFF", "ON", "SAVE"];
            page.Choice(label, "OFF: always off. ON: always on. SAVE: the way you left it. LEAVE: the mod decides.",
                names[first..], () => (int)_menu.Starts.StateOf(row) - first,
                i => _menu.ChooseStart(row, label, (StartState)(i + first),
                    _menu.Starts.Entries.FirstOrDefault(e => e.Row == row)?.Target));
        }
    }

    private void RegisterSettings()
    {
        var s = _menu.Settings;
        var page = Root(150, "settings", "SETTINGS", "Settings", "Menu theme, layout position, toggle key, and persistence.");
        page.Section("APPEARANCE");
        // The choices are read again after a reload, so the row is rebuilt by hand.
        page.Rows.Add(new("Language", "Menu language. Files in the menu's locales folder add to or replace the built-in ones.",
            RowKind.Choice, () => _menu.Translator.Languages.FirstOrDefault(l => l.Code == s.Language).Name ?? "English", d =>
            {
                var languages = _menu.Translator.Languages;
                int index = Math.Max(0, languages.FindIndex(l => l.Code == s.Language));
                s.Language = languages[(index + (d == 0 ? 1 : d) + languages.Count) % languages.Count].Code;
                Menu.ShareLanguage(s.Language);
                _menu.Toast("Language: " + languages.First(l => l.Code == s.Language).Name);
            }));
        page.Action("Reload Locale Files", "Reads the .json files in the menu's locales folder again.", () =>
        {
            _menu.Translator.Reload();
            _menu.Toast($"Loaded {_menu.Translator.Languages.Count} languages");
        });
        page.Toggle("Picture Previews", "Show the game's own picture of the selected model or item beside the menu.",
            () => s.PicturePreviews, v => s.PicturePreviews = v);
        page.Choice("Theme", "Switches header banner and accent color palette.", Preferences.Themes,
            () => Array.IndexOf(Preferences.Themes, s.Theme), i => s.Theme = Preferences.Themes[i]);
        Presets("UI Scale", "Scales menu dimensions and typography.", [.85f, 1, 1.15f, 1.3f, 1.5f], () => s.Scale, v => s.Scale = v);
        Presets("Font Size", "Scales menu text on top of UI Scale, without changing the menu's size.",
            [.85f, 1, 1.15f, 1.3f], () => s.Font, v => s.Font = v);
        Presets("Menu Opacity", "Adjusts menu background opacity (80% to 100%).", [.8f, .9f, .95f, 1],
            () => s.Opacity, v => s.Opacity = v, percent: true);
        page.Slider("Menu Width", "Normalized menu width (0.18 to 0.30 of screen width).",
            () => s.Width, v => s.Width = v, .18f, .30f, .005f, "0.000");
        page.Slider("Position X", "Horizontal menu anchor (0.01 to 0.75).", () => s.X, v => s.X = v, .01f, .75f, .01f, "0.00");
        page.Slider("Position Y", "Vertical menu anchor (0.01 to 0.40).", () => s.Y, v => s.Y = v, .01f, .40f, .01f, "0.00");
        page.Choice("Toggle Key", "Primary hotkey to open or hide the menu.", Preferences.Keys,
            () => Array.IndexOf(Preferences.Keys, s.ToggleKey), i => s.ToggleKey = Preferences.Keys[i]);

        page.Section("CONTROLS & QUICK HOTKEYS (OPT-IN)");
        Hotkey(_quick[0]);
        Hotkey(_quick[1]);
        page.Choice("Waypoint TP Quick Hotkey",
            "Optional 1-key Teleport to Waypoint hotkey. Menu navigation takes priority over matching shortcuts.",
            Preferences.WaypointKeys, () => Array.IndexOf(Preferences.WaypointKeys, s.WaypointKey), i =>
            {
                s.WaypointKey = Preferences.WaypointKeys[i];
                _menu.Toast("Waypoint TP Hotkey: " + s.WaypointKey);
            });
        Hotkey(_quick[2]);
        Hotkey(_quick[3]);
        page.Submenu("Key Bindings",
            "Bind a key or Ctrl/Alt/Shift + key to any action or toggle row (default Off). " +
            "Highlight a row and press Ctrl+K to bind it.", "settings_key_bindings");

        page.Section("HUD, GAMEPAD & FEEDBACK");
        page.Toggle("Lock Game Input", "Block gameplay controls while the trainer is open. Turn off to move while browsing.",
            () => s.LockGameInput, v => s.LockGameInput = v);
        page.Toggle("Live Telemetry HUD", "Shows a compact corner HUD bar with XYZ coords, clock, wanted stars, and tick rate.",
            () => _telemetry, v =>
            {
                _telemetry = v;
                SaveOptions();
                _menu.Toast(v ? "Telemetry HUD ON" : "Telemetry HUD OFF");
            });
        page.Choice("Speedometer HUD", "Enables the digital vehicle speedometer and selects KM/H or MPH units (persisted).",
            ["Off", "KM/H", "MPH"], () => _speedometer, i =>
            {
                _speedometer = i;
                SaveOptions();
            });
        if (_padSupported)
        {
            page.Toggle("Xbox Gamepad Navigation", "Enables Xbox (XInput) controller navigation.", () => _gamepad, v =>
            {
                _gamepad = v;
                SaveOptions();
                _menu.Toast(v ? "Gamepad Nav ON" : "Gamepad Nav OFF");
            });
            page.Toggle("Gamepad Open Shortcut",
                "Allows the controller button chord to open and close the menu. Off, open it with the keyboard and browse with the pad.",
                () => _gamepadShortcut, v =>
                {
                    _gamepadShortcut = v;
                    SaveOptions();
                    _menu.Toast(v ? "Gamepad Shortcut ON" : "Gamepad Shortcut OFF");
                });
            page.Choice("Gamepad Open Combo", "Controller button chord to open or hide the menu.",
                Combos.Select(c => c.Label).ToArray(), () => _combo, i =>
                {
                    _combo = i;
                    SaveOptions();
                });
        }

        page.Section("DIAGNOSTICS");
        page.Submenu("Diagnostics", "Plugin performance timings and live telemetry diagnostics.", "settings_diagnostics");

        page.Section("PERSISTENCE");
        page.Submenu("At Start",
            "What happens to your toggles at every start: always on, always off, or the way you left them.",
            "settings_start");
        _menu.Dynamic("settings_start", "AT START", (start, _) => StartPage(start));
        page.Action("Reset Settings to Defaults", "Restores default theme, layout, hotkeys and HUD options (preserves saved spots).",
            () =>
            {
                s.Reset();
                bool starts = _menu.Starts.Reset();
                (_telemetry, _perf, _gamepad, _pipeEnabled, _speedometer, _combo) = (false, false, true, false, 0, 0);
                _gamepadShortcut = true;
                foreach (var key in _quick) key.Choice = 0;
                SaveOptions();
                _menu.Toast(starts ? "Settings reset to defaults" : "Could not reset the start settings");
            }, confirm: true);

        void Hotkey(QuickKey key) => page.Choice(key.Label, key.Help, Preferences.WaypointKeys, () => key.Choice, i =>
        {
            key.Choice = i;
            SaveOptions();
            _menu.Toast($"{key.Label.Replace(" Quick Hotkey", "")} Hotkey: {Preferences.WaypointKeys[i]}");
        });

        void Presets(string label, string help, float[] values, Func<float> get, Action<float> set, bool percent = false)
        {
            var labels = values.Select(v => percent ? $"{v * 100:0}%" : $"{v:0.0#}x").ToArray();
            page.Choice(label, help, labels, () => Array.IndexOf(values, values.MinBy(v => Math.Abs(get() - v))),
                i => set(values[i]));
        }
    }
}
