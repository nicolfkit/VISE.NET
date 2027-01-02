using System.Text.Json;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Shell;

// Shell options, quick hotkeys and row key bindings.
internal sealed partial class ShellArea
{
    private const string OptionsFile = "shell-options.json", BindingsFile = "row_bindings.json";
    private const string CapturePage = "row_key_capture";
    private const int MaxBindings = 64, DeleteKey = 46, Ctrl = 17, Shift = 16, Alt = 18;
    private static readonly string[] Conditions = ["always", "on_foot", "in_vehicle"];
    private static readonly string[] ConditionLabels = ["Always", "On foot only", "In a vehicle only"];
    private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();

    private sealed record Binding(string Row, int Key, KeyModifiers Modifiers, int Condition, string Label)
    {
        internal string Chord => ((Modifiers & KeyModifiers.Ctrl) != 0 ? "Ctrl+" : "") +
            ((Modifiers & KeyModifiers.Alt) != 0 ? "Alt+" : "") +
            ((Modifiers & KeyModifiers.Shift) != 0 ? "Shift+" : "") + KeyNames[Key];
    }

    private sealed class QuickKey(string name, string label, string help, Action run)
    {
        internal readonly string Name = name, Label = label, Help = help;
        internal readonly Action Run = run;
        internal int Choice;
        internal bool Down;
    }

    private readonly List<QuickKey> _quick = [];
    private readonly List<Binding> _bindings = [];
    private readonly HashSet<int> _held = [];
    private bool _gamepadShortcut = true;
    private bool _telemetry, _perf, _gamepad = true, _pipeEnabled, _bindingsEnabled;
    private int _speedometer, _combo;

    private string? _capture;
    private string _captureLabel = "";
    private bool _captureArmed, _draining, _captureKey;

    private static Dictionary<int, string> BuildKeyNames()
    {
        var names = new Dictionary<int, string>
        {
            [4] = "MouseMiddle", [5] = "Mouse4", [6] = "Mouse5", [8] = "Backspace", [9] = "Tab", [19] = "Pause",
            [20] = "CapsLock", [32] = "Space", [33] = "PageUp", [34] = "PageDown", [35] = "End", [36] = "Home",
            [37] = "Left", [38] = "Up", [39] = "Right", [40] = "Down", [45] = "Insert", [106] = "NumMultiply",
            [107] = "NumAdd", [109] = "NumSubtract", [110] = "NumDecimal", [111] = "NumDivide", [145] = "ScrollLock",
            [186] = "Semicolon", [187] = "Equals", [188] = "Comma", [189] = "Minus", [190] = "Period", [191] = "Slash",
            [192] = "Backtick", [219] = "LeftBracket", [220] = "Backslash", [221] = "RightBracket", [222] = "Quote",
        };
        for (int c = '0'; c <= '9'; c++) names[c] = ((char)c).ToString();
        for (int c = 'A'; c <= 'Z'; c++) names[c] = ((char)c).ToString();
        for (int i = 0; i <= 9; i++) names[96 + i] = "Num" + i;
        for (int i = 1; i <= 24; i++) names[111 + i] = "F" + i;
        return names;
    }

    // The same list as the waypoint key: Off, F5 to F12, Num 0 to Num 9.
    private static int ChoiceKey(int choice) => choice switch { <= 0 => 0, <= 8 => 115 + choice, _ => 96 + choice - 9 };

    private void LoadOptions()
    {
        _quick.Add(new("noclip", "Noclip Quick Hotkey",
            "Optional 1-key Noclip toggle (default Off to avoid Kerosene/vise-mnk key conflicts). Auto-saved.",
            () => RunRow("self/noclip")));
        _quick.Add(new("freecam", "Freecam Quick Hotkey",
            "Optional 1-key Freecam toggle (default Off to avoid Kerosene/vise-mnk key conflicts). Auto-saved.",
            () => RunRow("camera/freecam")));
        _quick.Add(new("heal", "Heal & Repair Quick Hotkey",
            "Optional 1-key Heal, 6-Zone Armor & Vehicle Repair hotkey (default Off). Auto-saved.", HealAndRepair));
        _quick.Add(new("first_person", "First-Person Quick Hotkey",
            "Optional 1-key First-Person View toggle (default Off; mutually exclusive with Freecam). Auto-saved.",
            () => RunRow("camera/first_person_view")));

        _menu.Store.Read(OptionsFile, ParseOptions, false);
        _menu.Store.Read(BindingsFile, ParseBindings, false);
    }

    // Each file is checked whole before any of it is used: the next save would drop what was skipped.
    private bool ParseOptions(JsonElement root)
    {
        var flags = new Dictionary<string, bool>
        {
            ["telemetry"] = false, ["perf"] = false, ["gamepad"] = true, ["gamepad_shortcut"] = true,
            ["control_pipe"] = false,
        };
        var numbers = new Dictionary<string, (int Value, int Max)> { ["speedometer"] = (0, 2), ["gamepad_combo"] = (0, Combos.Length - 1) };
        foreach (var key in _quick) numbers.Add(key.Name, (0, Preferences.WaypointKeys.Length - 1));
        foreach (var property in root.EnumerateObject())
        {
            if (flags.ContainsKey(property.Name))
                flags[property.Name] = property.Value.GetBoolean();
            else if (numbers.TryGetValue(property.Name, out var range) && property.Value.GetInt32() is var n &&
                n >= 0 && n <= range.Max)
                numbers[property.Name] = (n, range.Max);
            else throw new InvalidDataException("Bad option " + property.Name);
        }
        (_telemetry, _perf) = (flags["telemetry"], flags["perf"]);
        (_gamepad, _pipeEnabled, _gamepadShortcut) = (flags["gamepad"], flags["control_pipe"], flags["gamepad_shortcut"]);
        (_speedometer, _combo) = (numbers["speedometer"].Value, numbers["gamepad_combo"].Value);
        foreach (var key in _quick) key.Choice = numbers[key.Name].Value;
        return true;
    }

    private bool ParseBindings(JsonElement root)
    {
        JsonStore.Only(root, "enabled", "bindings");
        bool enabled = root.GetProperty("enabled").GetBoolean();
        var bindings = new List<Binding>();
        foreach (var item in root.GetProperty("bindings").EnumerateArray())
        {
            JsonStore.Only(item, "row", "key", "modifiers", "when", "label");
            var binding = new Binding(item.GetProperty("row").GetString()!, item.GetProperty("key").GetInt32(),
                (KeyModifiers)item.GetProperty("modifiers").GetInt32(), item.GetProperty("when").GetInt32(),
                item.GetProperty("label").GetString()!);
            if (binding.Row == null || binding.Label == null || binding.Row.LastIndexOf('/') <= 0 ||
                !KeyNames.ContainsKey(binding.Key) || (int)binding.Modifiers is < 0 or > 7 ||
                binding.Condition is < 0 or > 2 || bindings.Count >= MaxBindings ||
                bindings.Any(b => b.Row == binding.Row || b.Chord == binding.Chord))
                throw new InvalidDataException("Bad key binding.");
            bindings.Add(binding);
        }
        _bindingsEnabled = enabled;
        _bindings.AddRange(bindings);
        return true;
    }

    private void SaveOptions()
    {
        if (!_menu.Store.Write(OptionsFile, w =>
            {
                w.WriteStartObject();
                w.WriteBoolean("telemetry", _telemetry);
                w.WriteBoolean("perf", _perf);
                w.WriteBoolean("gamepad", _gamepad);
                w.WriteBoolean("gamepad_shortcut", _gamepadShortcut);
                w.WriteBoolean("control_pipe", _pipeEnabled);
                w.WriteNumber("speedometer", _speedometer);
                w.WriteNumber("gamepad_combo", _combo);
                foreach (var key in _quick) w.WriteNumber(key.Name, key.Choice);
                w.WriteEndObject();
            })) _menu.Toast("Could not save settings");
    }

    private void SaveBindings()
    {
        if (!_menu.Store.Write(BindingsFile, w =>
            {
                w.WriteStartObject();
                w.WriteBoolean("enabled", _bindingsEnabled);
                w.WriteStartArray("bindings");
                foreach (var b in _bindings)
                {
                    w.WriteStartObject();
                    w.WriteString("row", b.Row);
                    w.WriteNumber("key", b.Key);
                    w.WriteNumber("modifiers", (int)b.Modifiers);
                    w.WriteNumber("when", b.Condition);
                    w.WriteString("label", b.Label);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            })) _menu.Toast("Could not save key bindings");
    }

    private void PollInput(double seconds)
    {
        PollGamepad(seconds);
        PollCapture();
        _menu.CapturingKey = _capture != null || _draining;
        PollHotkeys();
        PollBindings();
        SyncPipe();
    }

    private void StopInput()
    {
        _capture = null;
        _menu.CapturingKey = false;
        StopPipe();
    }

    private void PollHotkeys()
    {
        bool typing = _menu.Open && _menu.SelectedRow == null;
        foreach (var key in _quick)
        {
            int vk = ChoiceKey(key.Choice);
            bool down = vk != 0 && Context.IsKeyDown(vk);
            bool menuKey = vk == _menu.Settings.ToggleVk || (_menu.Open && vk is 118 or 96 or 98 or 100 or 101 or 102 or 104);
            bool fire = down && !key.Down && !typing && !menuKey && _capture == null && !_draining;
            key.Down = down;
            if (fire) key.Run();
        }
    }

    private void HealAndRepair()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        int max = Math.Max(200, Context.Call(GET_PED_MAX_HEALTH, ped).Int32);
        Context.Call(SET_ENTITY_HEALTH, ped, max, default(NativeHandle), false, false);
        var zones = new float[6];
        for (int zone = 0; zone < zones.Length; zone++)
            zones[zone] = Context.Call(GET_PED_MAX_ARMOUR_BODY_PART, ped, zone).Float;
        bool any = zones.Any(a => float.IsFinite(a) && a > 0);
        for (int zone = 0; zone < zones.Length; zone++)
        {
            float amount = !any ? 100 : float.IsFinite(zones[zone]) ? zones[zone] : 0;
            if (amount > 0) Context.Call(FORCE_SET_PED_ARMOUR_ON_BODY_PART, ped, amount, zone, false);
        }
        var vehicle = _menu.Entities.Vehicle(ped);
        if (vehicle.IsValid)
        {
            Context.Call(SET_VEHICLE_FIXED, vehicle);
            for (int tyre = 0; tyre < 8; tyre++) Context.Call(SET_VEHICLE_TYRE_FIXED, vehicle, tyre);
            Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, 1f);
            Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, 1f);
            Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
        }
        _menu.Toast(vehicle.IsValid ? "Healed, Armor refilled & Vehicle repaired" : "Health & 6-Zone Armor refilled");
    }

    // Only a new press fires, never while the menu is open. Alt must match; the most specific chord wins.
    private void PollBindings()
    {
        if (_draining || _bindings.Count == 0)
        {
            _held.Clear();
            return;
        }
        var down = _bindings.Select(b => b.Key).Distinct().Where(Context.IsKeyDown).ToArray();
        var pressed = down.Where(k => !_held.Contains(k)).ToArray();
        _held.Clear();
        _held.UnionWith(down);
        if (!_bindingsEnabled || _menu.Open || _capture != null || pressed.Length == 0) return;
        bool ctrl = Context.IsKeyDown(Ctrl), alt = Context.IsKeyDown(Alt), shift = Context.IsKeyDown(Shift);
        bool? inVehicle = null;
        foreach (int key in pressed)
        {
            var binding = _bindings.Where(b => b.Key == key && (b.Modifiers & KeyModifiers.Alt) != 0 == alt &&
                    (ctrl || (b.Modifiers & KeyModifiers.Ctrl) == 0) && (shift || (b.Modifiers & KeyModifiers.Shift) == 0))
                .OrderByDescending(b => int.PopCount((int)b.Modifiers)).FirstOrDefault();
            if (binding == null) continue;
            if (binding.Condition != 0)
            {
                var ped = _menu.Player();
                inVehicle ??= ped.IsValid && _menu.Entities.Vehicle(ped).IsValid;
                if (inVehicle != (binding.Condition == 2)) continue;
            }
            if (RunRow(binding.Row) == null) _menu.Toast(binding.Label + " is not available right now");
        }
    }

    // Ctrl+K on a highlighted row opens the capture page.
    private void PollCapture()
    {
        bool combo = Context.IsKeyDown(Ctrl) && Context.IsKeyDown('K');
        bool trigger = combo && !_captureKey;
        _captureKey = combo;
        if (_draining)
        {
            _draining = KeyNames.Keys.Any(Context.IsKeyDown) || Context.IsKeyDown(DeleteKey);
            return;
        }
        if (_capture == null)
        {
            if (trigger) BeginCapture();
            return;
        }
        if (!_menu.Open || _menu.CurrentPage != CapturePage)
        {
            _capture = null;
            _draining = true;
            _menu.Toast("Key binding canceled");
            return;
        }
        int key = KeyNames.Keys.FirstOrDefault(Context.IsKeyDown);
        bool delete = Context.IsKeyDown(DeleteKey);
        if (!_captureArmed)
        {
            _captureArmed = key == 0 && !delete;
            return;
        }
        if (!delete && key == 0) return;
        if (delete) RemoveBinding(_capture);
        else
        {
            var modifiers = (Context.IsKeyDown(Ctrl) ? KeyModifiers.Ctrl : 0) |
                (Context.IsKeyDown(Alt) ? KeyModifiers.Alt : 0) | (Context.IsKeyDown(Shift) ? KeyModifiers.Shift : 0);
            Bind(new(_capture, key, modifiers, 0, _captureLabel));
        }
        _capture = null;
        _draining = true;
        // Back to the page the capture started on. A second Esc leaves a search the captured key opened.
        for (int i = 0; i < 2 && _menu.CurrentPage == CapturePage; i++) _menu.Key(new(27), false);
    }

    private void BeginCapture()
    {
        if (!_menu.Open || _menu.SelectedRow is not { } selected) return;
        string? stock = Menu.VersionsRow(selected);
        if (!Bindable(selected.Kind) && stock == null)
        {
            _menu.Toast("Highlight an action, toggle, slider, or choice to bind a key");
            return;
        }
        // A row on the bindings page rebinds the row it stands for.
        var existing = _menu.CurrentPage == "settings_key_bindings"
            ? _bindings.FirstOrDefault(b => selected.Help.EndsWith("Row id: " + b.Row, StringComparison.Ordinal)) : null;
        string id = existing?.Row ?? stock ?? "", label = existing?.Label ?? selected.Label;
        if (id.Length == 0 && _menu.Build(_menu.CurrentPage) is { } page)
            id = Menu.Identified(page).FirstOrDefault(r => r.Row.Label == selected.Label && r.Row.Help == selected.Help).Id ?? "";
        if (id.Length == 0)
        {
            _menu.Toast("This row cannot be bound");
            return;
        }
        if (_menu.Navigate(CapturePage)) (_capture, _captureLabel, _captureArmed) = (id, label, false);
    }

    private void Bind(Binding binding)
    {
        string name = KeyNames[binding.Key];
        bool alt = (binding.Modifiers & KeyModifiers.Alt) != 0;
        int toggle = _menu.Settings.ToggleVk;
        bool menuKey = binding.Key == toggle || (toggle == 115 && binding.Key == 45) ||
            (toggle == 45 && binding.Key == 115 && !_menu.Settings.Kerosene);
        string? refusal =
            alt && binding.Key == 115 ? "Alt+F4 closes the game"
            : menuKey && !alt ? name + " opens the menu"
            : binding.Key == _menu.Settings.WaypointVk || _quick.Any(q => ChoiceKey(q.Choice) == binding.Key)
                ? name + " is already a Quick Hotkey"
            : _bindings.FirstOrDefault(b => b.Chord == binding.Chord && b.Row != binding.Row) is { } other
                ? $"{binding.Chord} is already bound to {other.Label}"
            : _bindings.Count >= MaxBindings && _bindings.All(b => b.Row != binding.Row)
                ? $"All {MaxBindings} key bindings are in use" : null;
        if (refusal != null)
        {
            _menu.Toast("Not bound: " + refusal);
            return;
        }
        int index = _bindings.FindIndex(b => b.Row == binding.Row);
        if (index < 0) _bindings.Add(binding);
        else _bindings[index] = binding with { Condition = _bindings[index].Condition };
        SaveBindings();
        string warning = menuKey ? $" (without Alt, {name} opens the menu)"
            : binding.Modifiers != 0 ? ""
            : binding.Key == 113 ? " (vise-mnk also uses F2)"
            : binding.Key is 4 or 5 or 6 or 9 or 32 or (>= '0' and <= '9') or (>= 'A' and <= 'Z')
                ? " (the game still gets this key too)" : "";
        _menu.Toast($"{binding.Chord} -> {binding.Label}{warning}" +
            (_bindingsEnabled ? "" : " - turn on Settings > Key Bindings"));
    }

    private bool RemoveBinding(string row)
    {
        if (_bindings.RemoveAll(b => b.Row == row) == 0) return false;
        SaveBindings();
        _menu.Toast("Key binding removed");
        return true;
    }

    private void RegisterBindings()
    {
        var capture = Add(CapturePage, "PRESS A KEY TO BIND");
        capture.Status(() => _captureLabel);
        capture.Status(() => "Press a key or Ctrl/Alt/Shift + key");
        capture.Status(() => "Del: Remove binding  |  Esc: Cancel");
        _menu.Dynamic("settings_key_bindings", "KEY BINDINGS", (page, _) => KeyBindings(page));
    }

    private void KeyBindings(Page page)
    {
        page.Toggle("Enable Key Bindings",
            "Master switch (default Off). Bound keys never fire while the menu, a search or a text prompt is open. " +
            "One press runs the row once.", () => _bindingsEnabled, v =>
            {
                _bindingsEnabled = v;
                SaveBindings();
                _menu.Toast(v ? "Key Bindings ON" : "Key Bindings OFF");
            });
        page.Action("How to Bind a Row",
            "Highlight any action or toggle row and press Ctrl+K, then press a key or Ctrl/Alt/Shift + key. " +
            "Esc cancels; Delete removes that row's binding. A bound key does what Enter does on the row. " +
            "Submenus, text prompts and search rows cannot be bound.",
            () => _menu.Toast("Highlight a row, press Ctrl+K, then press a key"));
        page.Section("BOUND ROWS");
        if (_bindings.Count == 0)
            page.Action("No Key Bindings Yet", "Highlight a row anywhere in the menu and press Ctrl+K to bind it.", () => { });
        foreach (var binding in _bindings.ToArray())
        {
            bool available = _menu.FindRow(binding.Row) != null;
            string badge = binding.Chord + (binding.Condition == 1 ? " | Foot" : binding.Condition == 2 ? " | Vehicle" : "") +
                (available ? "" : " | N/A");
            string help = (available ? "" : "Unavailable: this row is not on its page right now. The binding is kept. ") +
                $"When: {ConditionLabels[binding.Condition]}. Enter cycles {string.Join(" / ", ConditionLabels)}. " +
                $"Ctrl+K rebinds. Secondary (F7, X) removes this binding. Row id: {binding.Row}";
            page.Action(binding.Label, help, () =>
            {
                int index = _bindings.FindIndex(b => b.Row == binding.Row);
                if (index < 0) return;
                int next = (_bindings[index].Condition + 1) % Conditions.Length;
                _bindings[index] = _bindings[index] with { Condition = next };
                SaveBindings();
                _menu.Toast("When: " + ConditionLabels[next]);
            }, badge: badge, secondary: () => RemoveBinding(binding.Row));
        }
        if (_bindings.Count > 0)
        {
            page.Section("MANAGE");
            page.Action("Remove All Key Bindings", "Removes every row key binding. Press twice within 3 seconds to confirm.", () =>
            {
                _bindings.Clear();
                SaveBindings();
                _menu.Toast("All key bindings removed");
            }, confirm: true);
        }
        page.Section("LOCAL CONTROL PIPE");
        page.Toggle("Local Control Pipe (Stream Deck)",
            "Opt-in local Windows Named Pipe (\\\\.\\pipe\\VISE-Menu-Control) for Stream Deck, macro pads, and local scripts. " +
            "Disabled by default. Limited to the current user, with zero open TCP ports.", () => _pipeEnabled, v =>
            {
                _pipeEnabled = v;
                SaveOptions();
                SyncPipe();
                _menu.Toast(v ? "Local Control Pipe ON" : "Local Control Pipe OFF");
            });
        page.Rows.Add(new("Control Pipe Status",
            "Line-delimited JSON commands (ping, status, list_rows, list_binds, invoke, toggle) on \\\\.\\pipe\\VISE-Menu-Control.",
            RowKind.Action,
            () => !_pipeEnabled ? "Disabled" : _pipeError.Length > 0 ? "Error" : _pipeThread != null ? "Active" : "Standby",
            _ => _menu.Toast(_pipeError.Length > 0 ? _pipeError : "Local Control Pipe: " + (_pipeEnabled ? "ON" : "OFF"))));
    }
}
