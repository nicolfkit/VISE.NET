using System.Text.Json;

namespace ViseMenu.Framework;

// Port of upstream's start states (row_key_bindings.hpp): what happens to a toggle row at every game start.
internal enum StartState { Leave, Off, On, Save }

internal sealed class StartStates
{
    internal const string FileName = "start_states.json";
    internal const int Capacity = 128;
    private const double Delay = 5, Retry = 1, GiveUp = 60, ExtensionGap = 2.5;

    // Toggles that are SAVE until the player picks something else.
    internal static readonly (string Row, string Label)[] Remembered =
    [
        ("self/god_mode", "God Mode"), ("self/infinite_health", "Infinite Health"), ("self/bulletproof", "Bulletproof"),
        ("self/fireproof", "Fireproof"), ("self/explosionproof", "Explosionproof"), ("self/meleeproof", "Meleeproof"),
        ("self/no_critical_hits", "No Critical Hits"), ("self/no_ragdoll", "No Ragdoll"), ("self/super_jump", "Super Jump"),
        ("self/infinite_stamina", "Infinite Stamina"), ("self/sprint_indoors", "Sprint Indoors"),
        ("self/no_restricted_areas", "No Restricted Areas"), ("self/infinite_focus", "Infinite Focus"),
        ("self/never_drown", "Never Drown"), ("self/infinite_breath", "Infinite Breath"),
        ("wanted/never_wanted", "Never Wanted"), ("vehicle/vehicle_god_mode", "Vehicle God Mode"),
        ("vehicle/seatbelt_no_fly_thru_windscreen", "Seatbelt (No Fly Thru Windscreen)"),
        ("weapon/infinite_ammo", "Infinite Ammo"),
    ];

    // Rows whose value the manager's settings already keep (the "Saved ..." settings of 0.5.0 and older).
    private static readonly string[] SettingsBacked =
    [
        "self/god_mode", "self/infinite_focus", "wanted/never_wanted", "vehicle/vehicle_god_mode",
        "vehicle/seatbelt_no_fly_thru_windscreen", "weapon/infinite_ammo",
    ];

    // Already on in a fresh menu, so OFF has to be applied at start.
    private static readonly string[] OnAtStart =
    [
        "camera/freeze_player_in_freecam", "camera_freecam/freeze_player_in_freecam", "obj_spawner/place_on_ground",
        "obj_spawner/spawn_frozen", "self_anim_custom/loop_animation", "self_animations/loop_animation",
        "self_animations/play_enter_transition", "veh_live_presets/unlisted_standout_presets_only",
        "veh_spawn_opts/auto_warp_into_spawned_vehicle", "veh_spawn_opts/delete_previous_spawned_vehicle",
        "veh_spawn_opts/unlock_clear_hotwire", "wardrobe_strip/default_to_modeled_base_parts",
        "weap_loadouts/clear_existing_slots_before_loadout", "world_pop/random_boats", "world_pop/random_cops",
        "world_pop/random_trains", "world_pop/spare_story_mission_entities",
        "world_sandbox_blackhole/game_particle_fx_purple_light", "world_sandbox_blackhole/swallow_non_mission_entities",
        "world_sandbox_chaos/ignition_keep_player_fireproof", "world_sandbox_chaos/shake_own_vehicle",
        "world_sandbox_gravity/eject_safe_landing", "world_sandbox_tornado/game_particle_fx_funnel",
    ];

    // One toggle shown on several pages shares the start state of the row listed here.
    private static readonly string[] Shared =
    [
        "bg_spawn_hub/show_unshipped_unavailable_models", "camera/freeze_player_in_freecam", "misc/hide_hud",
        "self/animal_controls", "self_animations/loop_animation", "self_animations/upper_body_only",
        "vehicle/tag_spawned_vehicles_on_minimap", "wardrobe_cat_0/show_all_genders",
        "world/blackout_disable_far_lights", "world/reveal_full_map_hide_fog_of_war",
        "world/show_bookmark_blips_on_minimap", "world_pop/ghost_town_mode_0x_traffic_peds",
        "world_sandbox/chain_explosions", "world_sandbox/freeze_gun", "world_sandbox/gravity_gun",
        "world_sandbox/ignition_touch",
    ];

    private static readonly (string Other, string Row)[] OtherNames =
    [
        ("camera_freecam/free_cam_photo_mode", "camera/freecam"), ("camera/hide_game_hud", "misc/hide_hud"),
        ("world/hide_radar_minimap", "misc/hide_minimap"), ("camera/freeze_world_time", "world_time/freeze_time"),
        ("camera_freecam/freeze_world_pause_clock", "world_time/freeze_time"),
    ];

    private static readonly string[] BlockedPages =
    [
        "settings", "luau_", "self_criminal_profile", "self_training", "world_missions", "veh_mods", "veh_extras",
        "npc_spawned_anim_", "self_anim_zcd_",
    ];

    // One-off commands for the vehicle or entity of that moment, and settings the menu saves itself.
    private static readonly string[] BlockedRows =
    [
        "vehicle/engine_on_off", "vehicle/lock_doors", "vehicle/hazard_lights", "vehicle/interior_light",
        "vehicle/handbrake", "world_carry/carry_gravity_hold", "misc/pause_game", "model_changer/save_protection",
        "model_quick_picks/save_protection", "wardrobe_models/save_protection",
    ];

    // Target is the menu and item id a mod's row sends commands for. Its row id only follows the label.
    internal sealed class Entry(string row, string label, StartState state, bool last, string? target = null)
    {
        internal string? Target = target;
        internal readonly string Row = row;
        internal string Label = label;
        internal StartState State = state;
        internal bool Last = last;
        internal bool Wanted => State == StartState.On || State == StartState.Save && Last;
    }

    private sealed class Pending(Entry entry)
    {
        internal readonly Entry Entry = entry;
        internal int Sent;
        internal bool Reported;
    }

    private readonly Menu _menu;
    private readonly List<Entry> _entries;
    private readonly List<Pending> _pending = [];
    private bool _started, _readAll;
    private double _ready = -1, _nextTry, _nextExtension, _nextRead, _readAllAt;
    private int _nextRow;

    // Set when the last start did not finish: nothing is applied this session.
    internal bool Suppressed { get; set; }

    // Called before a start setting changes anything. False when the crash marker cannot be written.
    internal Func<bool> Arm { get; set; } = () => true;
    // A SAVE value that is in memory and not on disk.
    private bool _dirty, _warnedFull;

    internal StartStates(Menu menu)
    {
        _menu = menu;
        bool missing = !File.Exists(Path.Combine(menu.Context.ConfigDirectory, FileName));
        _entries = menu.Store.Read(FileName, Parse, []);
        // 0.5.0 and older: saving the core toggles was turned off. It never covered Super Jump.
        // Super Jump becomes OFF with the others, so that a toggle used once is not remembered after opting out.
        if (missing && !menu.Settings.PersistToggles)
            _entries.AddRange(Remembered.Select(r => new Entry(r.Row, r.Label, StartState.Off, false)));
    }

    // The whole file is refused when any part of it is wrong, and is then left as it is.
    private static List<Entry> Parse(JsonElement root)
    {
        JsonStore.Only(root, "version", "start_states");
        if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unknown version.");
        var list = new List<Entry>();
        foreach (var item in root.GetProperty("start_states").EnumerateArray())
        {
            JsonStore.Only(item, "row", "label", "state", "last", "target");
            string row = item.GetProperty("row").GetString()!;
            int state = Array.IndexOf(Names, item.GetProperty("state").GetString());
            if (state < 0 || !Allowed(row) || SharedRow(row) != row || list.Any(e => e.Row == row) ||
                list.Count >= Capacity || state == 0 && !IsExtension(row))
                throw new InvalidDataException("Bad start state for " + row);
            var label = item.GetProperty("label");
            if (label.ValueKind != JsonValueKind.String) throw new InvalidDataException("Bad label for " + row);
            // Exactly what the writer writes: a value that is guessed here could become a command.
            bool hasLast = item.TryGetProperty("last", out var last), hasTarget = item.TryGetProperty("target", out var target);
            if (hasLast != (state == (int)StartState.Save) || hasTarget != (state != 0 && IsExtension(row)) ||
                hasTarget && target.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Incomplete start state for " + row);
            list.Add(new(row, label.GetString()!, (StartState)state, hasLast && last.GetBoolean(),
                hasTarget ? target.GetString() : null));
        }
        return list;
    }

    private static readonly string[] Names = ["LEAVE", "OFF", "ON", "SAVE"];
    internal static string Name(StartState state) => Names[(int)state];

    internal static bool IsExtension(string row) =>
        row.StartsWith("ext_", StringComparison.Ordinal) || row.StartsWith("extensions/", StringComparison.Ordinal);

    internal static bool IsRemembered(string row) => Remembered.Any(r => r.Row == row);

    internal static string SharedRow(string row)
    {
        int slash = row.IndexOf('/');
        if (slash < 0 || IsExtension(row)) return row;
        foreach (var (other, shared) in OtherNames)
            if (row == other) return shared;
        foreach (string shared in Shared)
            if (shared.AsSpan(shared.IndexOf('/')).SequenceEqual(row.AsSpan(slash))) return shared;
        return row;
    }

    internal static bool Allowed(string row)
    {
        int slash = row.LastIndexOf('/');
        if (slash <= 0 || slash == row.Length - 1 || row.Length > 200) return false;
        string page = row[..slash];
        return !BlockedPages.Any(p => page.StartsWith(p, StringComparison.Ordinal)) && !BlockedRows.Contains(row);
    }

    internal static StartState Default(string row) => IsExtension(row) ? StartState.Leave
        : IsRemembered(row) ? StartState.Save : OnAtStart.Contains(row) ? StartState.On : StartState.Off;

    internal static StartState Next(string row, StartState state) => state switch
    {
        StartState.Leave => StartState.Off,
        StartState.Off => StartState.On,
        StartState.On => StartState.Save,
        _ => IsExtension(row) ? StartState.Leave : StartState.Off,
    };

    // Noclip and Freecam take over the controls or the camera. What a mod's toggle does is unknown.
    internal static bool NeedsConfirmation(string row, StartState state) => IsExtension(row)
        ? state != StartState.Leave
        : row is "self/noclip" or "camera/freecam" && state != StartState.Off;

    private Entry? Find(string row) => _entries.Find(e => e.Row == row);

    internal StartState StateOf(string row)
    {
        row = SharedRow(row);
        return Find(row)?.State ?? Default(row);
    }

    internal IReadOnlyList<Entry> Entries => _entries;

    // Rows in their default state are not stored, except the SAVE values of rows the settings do not keep.
    private bool Stored(Entry e) => e.State != Default(e.Row) ||
        e.State == StartState.Save && !SettingsBacked.Contains(e.Row);

    // Rows that are not in the fixed list leave room for it, so that its values always fit the file.
    private bool Room(string row) => _entries.Count(Stored) < Capacity &&
        (IsRemembered(row) || _entries.Count(e => Stored(e) && !IsRemembered(e.Row)) < Capacity - Remembered.Length);

    internal void Set(string row, string label, StartState state, string? target = null)
    {
        row = SharedRow(row);
        if (!Allowed(row)) return;
        var entry = Find(row);
        bool added = entry == null;
        entry ??= new(row, label, state, false);
        var before = (entry.State, entry.Label, entry.Last, entry.Target);
        // A mod's setting is for the item the caller showed or confirmed, and it is never looked up here:
        // another item may have taken over the label meanwhile.
        if (IsExtension(row) && state != StartState.Leave && target == null)
        {
            _menu.Toast("Start setting unavailable: " + label);
            return;
        }
        bool stored = !added && Stored(entry);
        entry.State = state;
        entry.Label = label;
        // LEAVE keeps the item, so that choosing again on At Start means the same one.
        if (IsExtension(row) && state != StartState.Leave) entry.Target = target;
        if (state == StartState.Save && Value(entry) is { } live) entry.Last = live;
        bool full = !stored && Stored(entry) && !Room(row);
        if (added) _entries.Add(entry);
        if (full || !Save())
        {
            (entry.State, entry.Label, entry.Last, entry.Target) = before;
            if (added) _entries.Remove(entry);
            if (full) _menu.Toast($"No more than {Capacity} toggles can have their own start setting");
            return;
        }
        _pending.RemoveAll(p => p.Entry.Row == row);
        _menu.Toast($"{label}: {Name(state)} at start");
    }

    internal bool Reset()
    {
        var before = _entries.ToArray();
        _entries.Clear();
        if (!Save())
        {
            _entries.AddRange(before);
            return false;
        }
        _pending.Clear();
        return true;
    }

    // The same parser checks the new file before it replaces the old one.
    private bool Save()
    {
        bool saved = _menu.Store.Write(FileName, w =>
        {
            w.WriteStartObject();
            w.WriteNumber("version", 1);
            w.WriteStartArray("start_states");
            foreach (var e in _entries.Where(Stored))
            {
                w.WriteStartObject();
                w.WriteString("row", e.Row);
                w.WriteString("label", e.Label);
                w.WriteString("state", Name(e.State));
                if (e.State == StartState.Save) w.WriteBoolean("last", e.Last);
                if (e.Target != null) w.WriteString("target", e.Target);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }, root => Parse(root));
        if (saved) _dirty = false;
        else _menu.Toast("Could not save start settings");
        return saved;
    }

    // Before the menu switches its effects off: store what the SAVE rows are set to now.
    internal void Flush()
    {
        if (!_started || Suppressed) return;
        bool changed = false;
        foreach (var r in SaveRows()) changed |= Read(r.Row, r.Label);
        if (changed || _dirty) Save();
    }

    // Remembered rows are SAVE without an entry.
    private List<(string Row, string Label)> SaveRows() => Remembered
        .Where(r => !SettingsBacked.Contains(r.Row) && StateOf(r.Row) == StartState.Save)
        .Select(r => (r.Row, r.Label))
        .Concat(_entries.Where(e => e.State == StartState.Save && !IsRemembered(e.Row)).Select(e => (e.Row, e.Label)))
        .ToList();

    // The live value of a toggle row. Null when the row does not exist right now.
    private bool? Value(string row) => _menu.FindRow(row) is { Kind: RowKind.Toggle, Value: { } value }
        ? value() == "ON" : null;

    // A mod's row counts only while it sends commands for the item the setting was chosen for.
    private bool? Value(Entry entry) => IsExtension(entry.Row) && _menu.FindRow(entry.Row)?.Identity != entry.Target
        ? null : Value(entry.Row);

    // True when the start will change something, for the crash marker.
    internal bool AppliesAnything => !Suppressed &&
        _entries.Any(e => e.State == StartState.On || e.State == StartState.Save && e.Last);

    internal bool Waiting => _pending.Count > 0;

    internal bool Started => _started;

    // A start setting switched on a toggle that acts on a vehicle.
    internal bool SwitchedOnVehicle { get; private set; }

    // What the remembered rows showed before any start setting, to leave alone what the player switched since.
    private Dictionary<string, bool>? _initial;

    // The remembered rows only set the menu's own switches, so they are applied as soon as there is a
    // player for them to act on.
    private void Start()
    {
        _started = true;
        if (Suppressed) return;
        foreach (var (row, label) in Remembered)
        {
            var e = Find(row);
            if (e == null && !SettingsBacked.Contains(row)) continue;
            var state = e?.State ?? StartState.Save;
            if (state == StartState.Save && SettingsBacked.Contains(row)) continue;
            bool wanted = state == StartState.On || state == StartState.Save && e!.Last;
            if (Value(row) is { } live && live != wanted && _initial!.GetValueOrDefault(row, live) == live && Arm())
            {
                _menu.FindRow(row)!.Change!(0);
                SwitchedOnVehicle |= wanted && row.StartsWith("veh", StringComparison.Ordinal);
            }
        }
        foreach (var e in _entries)
            if (!IsRemembered(e.Row) &&
                (IsExtension(e.Row) ? e.State != StartState.Leave : e.Wanted != (Default(e.Row) == StartState.On)))
                _pending.Add(new(e));
        _menu.ClearToast();
    }

    // Reads every SAVE row shortly after a row was used, on top of one row a second.
    internal void RowUsed() => _readAll = true;

    internal void Tick(double now, bool ready, bool player)
    {
        if (!_started)
        {
            _initial ??= Remembered.Select(r => (r.Row, Value: Value(r.Row))).Where(r => r.Value != null)
                .ToDictionary(r => r.Row, r => r.Value!.Value);
            if (!player) return;
            Start();
        }
        if (_readAll) (_readAll, _readAllAt) = (false, now + .25);
        Apply(now, ready);
        if (Suppressed) return;
        bool all = _readAllAt > 0 && now >= _readAllAt;
        if (!all && now < _nextRead) return;
        _nextRead = now + 1;
        var rows = SaveRows();
        if (all) _readAllAt = 0;
        bool changed = false;
        if (all) foreach (var r in rows) changed |= Read(r.Row, r.Label);
        else if (rows.Count > 0)
        {
            var r = rows[_nextRow++ % rows.Count];
            changed = Read(r.Row, r.Label);
        }
        if (changed && !Save()) _dirty = true;
    }

    private bool Read(string row, string label)
    {
        // A row that still waits for its start value must not have that value replaced.
        var e = Find(row);
        if (_pending.Any(p => p.Entry.Row == row) || (e == null ? Value(row) : Value(e)) is not { } live) return false;
        if (e == null)
        {
            if (!live) return false;
            e = new(row, label, StartState.Save, false);
            if (!Room(row))
            {
                if (!_warnedFull) _menu.Toast($"Not remembered, {Capacity} toggles already have a start setting: {label}");
                _warnedFull = true;
                return false;
            }
            _entries.Add(e);
        }
        if (e.Last == live) return false;
        e.Last = live;
        return true;
    }

    // Missing rows are retried for a minute and then reported. A mod's row stays pending after that.
    private void Apply(double now, bool ready)
    {
        if (_pending.Count == 0) return;
        if (!ready)
        {
            _ready = -1;
            return;
        }
        if (_ready < 0) (_ready, _nextTry) = (now, now + Delay);
        if (now < _nextTry) return;
        _nextTry = now + Retry;
        bool giveUp = now - _ready >= GiveUp;
        var missing = new List<string>();
        for (int i = 0; i < _pending.Count; i++)
        {
            var p = _pending[i];
            bool extension = IsExtension(p.Entry.Row);
            if (extension && now < _nextExtension) continue;
            if (Value(p.Entry) is not { } live)
            {
                if (giveUp && !p.Reported)
                {
                    p.Reported = true;
                    missing.Add(p.Entry.Label);
                }
                if (!extension && giveUp) _pending.RemoveAt(i--);
                continue;
            }
            if (live != p.Entry.Wanted)
            {
                if (p.Sent >= 3 || !Arm()) continue;
                _menu.FindRow(p.Entry.Row)!.Change!(0);
                SwitchedOnVehicle |= p.Entry.Wanted && p.Entry.Row.StartsWith("veh", StringComparison.Ordinal);
                p.Sent++;
                // Mods share one command file, so one row at a time.
                if (extension) _nextExtension = now + ExtensionGap;
                if (extension) continue;
            }
            _pending.RemoveAt(i--);
        }
        if (missing.Count > 0)
            _menu.Toast("Start setting unavailable: " + missing[0] +
                (missing.Count > 1 ? $" (+{missing.Count - 1})" : ""));
    }
}
