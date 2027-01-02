using System.Numerics;
using System.Text.Json;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Pages.Vehicle;
using ViseMenu.Pages.Weapon;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Loadouts;

internal sealed class LoadoutsArea : IMenuArea
{
    private const string FileName = "loadouts.json";
    private const int Capacity = 32;
    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private readonly List<Preset> _presets = [];
    private Page _list = null!, _delete = null!;

    // Property names match the upstream file. Fields this port cannot apply are carried through unchanged.
    private sealed record Preset
    {
        public string name { get; init; } = "";
        public string vehicle_model { get; init; } = "";
        public string vehicle_display_name { get; init; } = "";
        public string paint_preset_name { get; init; } = "";
        public string plate_text { get; init; } = "";
        public bool vehicle_god_mode { get; init; }
        public bool bulletproof_tyres { get; init; }
        public bool infinite_nitrous { get; init; }
        public bool god_mode { get; init; }
        public bool never_wanted { get; init; }
        public bool super_jump { get; init; }
        public bool infinite_ammo { get; init; }
        public bool no_reload { get; init; }
        public uint paint_primary_mod_hash { get; init; }
        public uint paint_secondary_mod_hash { get; init; }
        public float fast_run_mult { get; init; } = 1;
        public uint primary_weapon_hash { get; init; }
        public Attachment[] primary_weapon_attachments { get; init; } = [];
        public bool has_position { get; init; }
        public float pos_x { get; init; }
        public float pos_y { get; init; }
        public float pos_z { get; init; }
        public float heading_rad { get; init; }
        // The entry as read. Saved entries never change, so it is written back whole.
        public JsonElement? Raw { get; init; }
    }

    private static string Clean(string? text, int length = 64) =>
        new string((text ?? "").Where(c => !char.IsControl(c)).Take(length).ToArray()).Trim();

    // Root properties this version does not know, written back as they were.
    private Dictionary<string, JsonElement> _rest = [];

    // The whole file is refused when any part of it is wrong. Entries are kept as written, and cleaned
    // up only when a preset is applied.
    private static List<Preset> ParseFile(JsonElement root)
    {
        if (root.TryGetProperty("version", out var version) && version.GetInt32() != 1)
            throw new InvalidDataException("Unknown version.");
        var presets = root.GetProperty("loadouts").EnumerateArray().Select(Parse).ToList();
        if (presets.Count > Capacity) throw new InvalidDataException("Too many loadouts.");
        return presets;
    }

    private static Preset Parse(JsonElement e)
    {
        var rest = e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        bool Take(string key, out JsonElement value) => rest.Remove(key, out value);
        string Text(string key)
        {
            if (!Take(key, out var v)) return "";
            return v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidDataException("Bad " + key);
        }
        bool Flag(string key) => Take(key, out var v) && v.GetBoolean();
        float Number(string key, float fallback = 0)
        {
            if (!Take(key, out var v)) return fallback;
            return v.GetSingle() is var f && float.IsFinite(f) ? f : throw new InvalidDataException("Bad " + key);
        }
        uint Hash(string key) => Take(key, out var v) ? v.GetUInt32() : 0;
        // Absent in files written before attachments were saved.
        Attachment[] Parts() => Take("primary_weapon_attachments", out var list)
            ? list.EnumerateArray().Select(a => new Attachment(a.GetProperty("item").GetUInt32(),
                a.GetProperty("slot").GetUInt32())).ToArray()
            : [];
        var preset = new Preset
        {
            name = Text("name"), vehicle_model = Text("vehicle_model"),
            vehicle_display_name = Text("vehicle_display_name"), paint_preset_name = Text("paint_preset_name"),
            plate_text = Text("plate_text"), vehicle_god_mode = Flag("vehicle_god_mode"),
            bulletproof_tyres = Flag("bulletproof_tyres"), infinite_nitrous = Flag("infinite_nitrous"),
            god_mode = Flag("god_mode"), never_wanted = Flag("never_wanted"), super_jump = Flag("super_jump"),
            infinite_ammo = Flag("infinite_ammo"), no_reload = Flag("no_reload"),
            paint_primary_mod_hash = Hash("paint_primary_mod_hash"),
            paint_secondary_mod_hash = Hash("paint_secondary_mod_hash"),
            fast_run_mult = Number("fast_run_mult", 1), primary_weapon_hash = Hash("primary_weapon_hash"),
            has_position = Flag("has_position"), pos_x = Number("pos_x"), pos_y = Number("pos_y"),
            pos_z = Number("pos_z"), heading_rad = Number("heading_rad"),
            primary_weapon_attachments = Parts()
        };
        if (Clean(preset.name).Length == 0) throw new InvalidDataException("A loadout has no name.");
        return preset with { Raw = e.Clone() };
    }

    private static Preset Sanitize(Preset p)
    {
        float Finite(float value) => float.IsFinite(value) ? Math.Clamp(value, -50000, 50000) : 0;
        string model = Clean(p.vehicle_model).ToLowerInvariant();
        string display = Clean(p.vehicle_display_name);
        return p with
        {
            name = Clean(p.name),
            primary_weapon_attachments = AttachmentLogic.Sanitize(p.primary_weapon_hash, p.primary_weapon_attachments),
            vehicle_model = model,
            vehicle_display_name = display.Length > 0 ? display : model,
            paint_preset_name = Clean(p.paint_preset_name, 48),
            plate_text = Clean(p.plate_text, 8),
            fast_run_mult = float.IsFinite(p.fast_run_mult) ? Math.Clamp(p.fast_run_mult, 1, 3) : 1,
            pos_x = Finite(p.pos_x), pos_y = Finite(p.pos_y), pos_z = Finite(p.pos_z),
            heading_rad = float.IsFinite(p.heading_rad) ? p.heading_rad % MathF.Tau : 0
        };
    }

    public void Register(Menu menu)
    {
        _menu = menu;
        _presets.AddRange(menu.Store.Read(FileName, root =>
        {
            var presets = ParseFile(root);
            _rest = root.EnumerateObject().Where(p => p.Name is not ("version" or "loadouts"))
                .ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
            return presets;
        }, []));
        _list = menu.Root(140, "loadouts", "LOADOUT PRESETS", "Loadout Presets",
            "Save, apply, and delete JSON-backed vehicle/player loadouts.");
        _delete = menu.Add("loadouts_delete", "DELETE LOADOUT");
        Rebuild();
    }

    private void Rebuild()
    {
        _list.Rows.Clear();
        _delete.Rows.Clear();
        Build(_list);
        BuildDelete(_delete);
    }

    // Written and read by hand so no serializer cache keeps the mod's types alive across a reload.
    // The list in memory changes only when the new one is on disk.
    private bool Commit(List<Preset> next)
    {
        if (!_menu.Store.Write(FileName, json =>
        {
            json.WriteStartObject();
            json.WriteNumber("version", 1);
            json.WriteStartArray("loadouts");
            foreach (var p in next)
            {
                if (p.Raw is { } raw)
                {
                    raw.WriteTo(json);
                    continue;
                }
                json.WriteStartObject();
                json.WriteString("name", p.name);
                json.WriteString("vehicle_model", p.vehicle_model);
                json.WriteString("vehicle_display_name", p.vehicle_display_name);
                json.WriteString("paint_preset_name", p.paint_preset_name);
                json.WriteString("plate_text", p.plate_text);
                foreach (var (key, value) in ((string, bool)[])
                [
                    ("vehicle_god_mode", p.vehicle_god_mode), ("bulletproof_tyres", p.bulletproof_tyres),
                    ("infinite_nitrous", p.infinite_nitrous), ("god_mode", p.god_mode), ("never_wanted", p.never_wanted),
                    ("super_jump", p.super_jump), ("infinite_ammo", p.infinite_ammo), ("no_reload", p.no_reload),
                    ("has_position", p.has_position)
                ])
                    json.WriteBoolean(key, value);
                json.WriteNumber("paint_primary_mod_hash", p.paint_primary_mod_hash);
                json.WriteNumber("paint_secondary_mod_hash", p.paint_secondary_mod_hash);
                json.WriteNumber("primary_weapon_hash", p.primary_weapon_hash);
                json.WriteStartArray("primary_weapon_attachments");
                foreach (var a in p.primary_weapon_attachments)
                {
                    json.WriteStartObject();
                    json.WriteNumber("item", a.Item);
                    json.WriteNumber("slot", a.Slot);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteNumber("fast_run_mult", p.fast_run_mult);
                json.WriteNumber("pos_x", p.pos_x);
                json.WriteNumber("pos_y", p.pos_y);
                json.WriteNumber("pos_z", p.pos_z);
                json.WriteNumber("heading_rad", p.heading_rad);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            foreach (var (key, value) in _rest)
            {
                json.WritePropertyName(key);
                value.WriteTo(json);
            }
            json.WriteEndObject();
        }, root => ParseFile(root))) return false;
        _presets.Clear();
        _presets.AddRange(next);
        return true;
    }

    private Preset Capture()
    {
        var vehicleState = VehicleToggles.Of(_menu);
        var ammo = AmmoToggles.Of(_menu);
        var snapshot = new Preset
        {
            never_wanted = _menu.Settings.NeverWanted,
            god_mode = _menu.Settings.GodMode, super_jump = _menu.Settings.SuperJump,
            fast_run_mult = _menu.Settings.FastRun,
            infinite_ammo = ammo.Infinite, no_reload = ammo.NoReload,
            vehicle_god_mode = vehicleState.God, bulletproof_tyres = vehicleState.Bulletproof,
            infinite_nitrous = vehicleState.Nitrous
        };
        var ped = _menu.Player();
        if (_menu.Entities.Position(ped, out var position))
        {
            snapshot = snapshot with
            {
                has_position = true, pos_x = position.X, pos_y = position.Y, pos_z = position.Z,
                heading_rad = _menu.Entities.Heading(ped)
            };
            var weapon = new NativeOut<uint>();
            if (Context.Call(GET_CURRENT_PED_WEAPON, ped, weapon, 0, false).Bool)
                snapshot = snapshot with
                {
                    primary_weapon_hash = weapon.Value,
                    primary_weapon_attachments = _menu.Calls.CaptureAttachments(ped, weapon.Value, true) ?? []
                };
        }
        var vehicle = _menu.Entities.Vehicle(ped);
        if (vehicle.IsValid)
        {
            if (VehicleModels.Find(Context.Call(GET_ENTITY_MODEL, vehicle).Low) is { } entry)
                snapshot = snapshot with { vehicle_model = entry.Model, vehicle_display_name = entry.Display };
            snapshot = snapshot with { plate_text = _menu.Calls.ReadPlate(vehicle) ?? "" };
            uint Paint(uint slot)
            {
                uint item = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, slot).UInt32;
                return item == uint.MaxValue ? 0 : item;
            }
            snapshot = snapshot with
            {
                paint_primary_mod_hash = Paint(0xFDB508CBu), paint_secondary_mod_hash = Paint(0x96853611u)
            };
        }
        string hint = snapshot.vehicle_display_name.Length > 0 ? snapshot.vehicle_display_name : "Loadout";
        int index = _presets.Count + 1;
        while (_presets.Exists(p => p.name.Equals($"{hint} #{index}", StringComparison.OrdinalIgnoreCase))) index++;
        return Sanitize(snapshot with { name = $"{hint} #{index}" });
    }

    private void SaveCurrent()
    {
        var snapshot = Capture();
        var next = _presets.ToList();
        if (next.Count >= Capacity) next.RemoveAt(0);
        next.Add(snapshot);
        _menu.Toast(Commit(next) ? "Saved loadout: " + snapshot.name : "Could not save the loadout: " + snapshot.name);
        Rebuild();
    }

    private void Apply(Preset saved)
    {
        var preset = Sanitize(saved);
        var ped = _menu.Player();
        if (!ped.IsValid)
        {
            _menu.Toast("Player ped unavailable");
            return;
        }
        // An acquisition still in the game's hands would change the weapons after this loadout did. Nothing
        // else of the preset is applied then.
        if (preset.primary_weapon_hash != 0 && WeaponArea.Acquirer(_menu)?.ReleaseWeapons() == false) return;
        _menu.Settings.NeverWanted = preset.never_wanted;
        (_menu.Settings.GodMode, _menu.Settings.SuperJump, _menu.Settings.FastRun) =
            (preset.god_mode, preset.super_jump, preset.fast_run_mult);
        var ammo = AmmoToggles.Of(_menu);
        (ammo.Infinite, ammo.NoReload) = (preset.infinite_ammo, preset.no_reload);
        var toggles = VehicleToggles.Of(_menu);
        (toggles.God, toggles.Bulletproof, toggles.Nitrous) =
            (preset.vehicle_god_mode, preset.bulletproof_tyres, preset.infinite_nitrous);
        if (preset.primary_weapon_hash != 0)
        {
            if (Context.Call(HAS_PED_GOT_WEAPON, ped, preset.primary_weapon_hash, 0, false).Bool)
            {
                Context.Call(SET_CURRENT_PED_WEAPON, ped, preset.primary_weapon_hash, true, 0, false, false, 0);
                WeaponArea.Acquirer(_menu)?.Reattach(ped, new(preset.primary_weapon_hash, preset.name + " weapon", 250,
                    preset.primary_weapon_attachments));
            }
            else WeaponArea.Acquirer(_menu)?.Acquire("", new LoadoutWeapon(preset.primary_weapon_hash,
                preset.name + " weapon", 250, preset.primary_weapon_attachments));
        }
        var vehicle = _menu.Entities.Vehicle(ped);
        if (vehicle.IsValid)
        {
            if (preset.paint_primary_mod_hash != 0)
                Context.Call(SET_VEHICLE_MOD_ADD, vehicle, preset.paint_primary_mod_hash, false);
            if (preset.paint_secondary_mod_hash != 0)
                Context.Call(SET_VEHICLE_MOD_ADD, vehicle, preset.paint_secondary_mod_hash, false);
            if (preset.plate_text.Length > 0) _menu.Calls.SetPlate(vehicle, preset.plate_text);
        }
        else if (preset.vehicle_model.Length > 0)
            VehicleArea.Spawner(_menu)?.SpawnByName(preset.vehicle_model, preset.vehicle_display_name,
                new(preset.name, preset.vehicle_model, preset.vehicle_display_name, preset.vehicle_god_mode,
                    preset.bulletproof_tyres, preset.infinite_nitrous, 1, 0, false));
        if (preset.has_position)
            _menu.Waypoint.Start(new Vector3(preset.pos_x, preset.pos_y, preset.pos_z),
                $"loadout '{preset.name}'", ground: true, heading: preset.heading_rad);
        _menu.Toast("Loaded preset: " + preset.name);
    }

    private void Delete(Preset preset)
    {
        var next = _presets.ToList();
        if (!next.Remove(preset)) return;
        _menu.Toast(Commit(next) ? "Deleted loadout: " + preset.name : "Could not delete loadout: " + preset.name);
        Rebuild();
    }

    private void Build(Page page)
    {
        page.Section("CAPTURE & MANAGE");
        page.Action("Save Current Loadout",
            "Snapshots current vehicle model, paint slot items, plate, toggles, equipped weapon, and position to loadouts.json.",
            SaveCurrent, badge: "SAVE");
        page.Submenu("Delete Loadout...", "Select any saved loadout preset to permanently remove from loadouts.json.",
            "loadouts_delete");
        page.Section("SAVED LOADOUTS");
        if (_presets.Count == 0)
            page.Status(() => "No Saved Loadouts Yet");
        foreach (var preset in _presets)
        {
            string help = $"Apply loadout '{preset.name}'";
            if (preset.paint_preset_name.Length > 0) help += " | Paint: " + preset.paint_preset_name;
            if (preset.has_position) help += " | Teleports to saved spot";
            help += " (Right/F7/X: Delete)";
            page.Action(preset.name, help, () => Apply(preset),
                badge: "LOAD", secondary: () => Delete(preset));
        }
    }

    private void BuildDelete(Page page)
    {
        if (_presets.Count == 0)
        {
            page.Status(() => "No Saved Loadouts");
            return;
        }
        foreach (var preset in _presets)
            page.Action("Delete: " + preset.name, $"Permanently deletes loadout '{preset.name}' from loadouts.json.",
                () => Delete(preset), badge: "DEL");
        page.Section("DANGER ZONE");
        page.Action("Clear All Loadouts", "Removes all saved loadout presets from loadouts.json.", () =>
        {
            _menu.Toast(Commit([]) ? "Cleared all saved loadouts" : "Could not clear the saved loadouts");
            Rebuild();
        }, confirm: true, badge: "CLEAR");
    }
}
