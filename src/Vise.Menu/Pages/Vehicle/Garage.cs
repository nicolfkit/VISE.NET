using System.Globalization;
using System.Text;
using System.Text.Json;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using ViseMenu.Previews;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

internal readonly record struct GarageLight(uint Group, bool On);
internal sealed record HandlingTuning(bool Drift, float Power, float TopSpeed, float Brake, float Bias, Stance Stance)
{
    internal static readonly HandlingTuning Stock = new(false, 1, 0, 1, 0, default);
    internal bool HasStance => Stance.FrontHeightMm != 0 || Stance.RearHeightMm != 0 || Stance.FrontTrackMm != 0 ||
        Stance.RearTrackMm != 0 || Math.Abs(Stance.FrontCamberDeg) >= .05f || Math.Abs(Stance.RearCamberDeg) >= .05f;
}

// Paints are the game's shop item hashes. Every installed item is kept, so finishes and tuning survive.
internal sealed record GarageVehicle(string Name, ulong Model, string ModelName, uint[] Paints, string PlateText,
    int PlateType, uint PlateStyle, uint[] Mods, GarageLight[] Lights, HandlingTuning Handling, float Dirt,
    float InteriorDirt, float Engine, float Body, float Tank)
{
    // Schema 2. Captured is what the game reported; FactoryPreset can be changed by the user afterwards.
    internal uint FactoryPreset { get; init; }
    internal uint CapturedKit { get; init; }
    internal uint CapturedPreset { get; init; }
    internal int RoofState { get; init; } = -1;
    internal int HasTracker { get; init; } = -1; // -1 in schema 1: inferred from the parts.
    internal bool Captured => CapturedKit != 0 && CapturedPreset != 0;
}

internal sealed class GarageRestore(GarageVehicle saved, bool stripTrackers)
{
    internal readonly GarageVehicle Saved = saved;
    internal readonly bool StripTrackers = stripTrackers;
    internal readonly List<uint> Missing = [], Surplus = [];
    internal readonly List<(uint Slot, uint Item)> PaintSwaps = [];
    internal int Next, Removed, Pass, TrackerChecks, Extra;
    internal double Elapsed, ReadyAt;
    internal bool Started, Loading, Cleaned, Settling, Failed, PresetMismatch, TrackerBlocked, Unreadable;
    internal bool Partial => Missing.Count > 0 || Extra > 0 || PresetMismatch;
}

// The garage keeps upstream's file name and layout.
internal sealed partial class VehicleArea
{
    private const string GarageFile = "vise-menu-garage.json", GarageBackup = "vise-menu-garage.v1.json";
    private const int GarageSchema = 2;
    // Streams a shop item in before it is fitted.
    private const ulong PreloadModItem = 0x813BB26FB97959B2;
    private const int GarageCapacity = 256, MaxGarageMods = 256;
    private static readonly uint[] TrackerParts = [0x8BC8BE8D, 0x3A402C7E, 0xBCD8A25F, 0x2147F71C, 0x6CFDDD3E];
    private static readonly uint[] PaintSlots = [0xFDB508CB, 0x96853611, 0x32A87BF6, 0x5A3D8325];
    private static readonly string[] PaintKeys = ["primary_paint", "secondary_paint", "pearlescent_paint", "tertiary_paint"];

    // Entries keep a session id so their page survives a rename.
    private readonly List<(int Id, GarageVehicle Vehicle)> _garage = [];
    private int _garageId;
    // The file on disk is older than this schema and has not been backed up yet.
    private bool _garageOld;
    // Upstream garage_handling_: the tuning of each restored vehicle, and the sliders it displaced.
    private readonly Dictionary<NativeHandle, HandlingTuning> _garageTuning = [];
    private NativeHandle _activeGarage;
    private (HandlingTuning Tuning, float Multiplier) _previousHandling;
    private const int MaxNameBytes = 64, MaxGarageLights = 64;

    private void RegisterGarage()
    {
        if (!_menu.Calls.Available) return;
        foreach (var vehicle in _menu.Store.Read(GarageFile, ParseGarageFile, []))
            _garage.Add((++_garageId, vehicle));
        _menu.Dynamic("veh_garage", "MY GARAGE", (page, _) => BuildGarage(page));
        _menu.Dynamic("veh_garage/*", "SAVED VEHICLE", BuildGarageEntry);
        _menu.Dynamic("veh_garage_presets/*", "FACTORY PRESET", BuildGaragePresets);
    }

    // Throwing marks the file unreadable, so a newer or damaged garage is never overwritten.
    private List<GarageVehicle> ParseGarageFile(JsonElement root)
    {
        var (version, vehicles) = ReadGarage(root);
        _garageOld = version < GarageSchema;
        return vehicles;
    }

    // Upstream accepts only complete documents. Schema 1 also covers what VISE.NET 0.4.0 wrote:
    // no version, a numeric model hash, and names and plates that upstream would have cleaned.
    private static (int Version, List<GarageVehicle> Vehicles) ReadGarage(JsonElement root)
    {
        Unique(root, 0);
        int version = root.TryGetProperty("version", out var v) ? Int(v) : 1;
        Valid(version is >= 1 and <= GarageSchema);
        JsonStore.Only(root, "version", "vehicles");
        var entries = root.GetProperty("vehicles");
        Valid(entries.GetArrayLength() <= GarageCapacity);
        var vehicles = entries.EnumerateArray().Select(e => ParseGarage(e, version == 1)).ToList();
        Valid(vehicles.Select(g => NameKey(g.Name)).Distinct().Count() == vehicles.Count);
        return (version, vehicles);
    }

    private static void Valid(bool ok)
    {
        if (!ok) throw new InvalidDataException("Invalid garage file.");
    }

    private static void Unique(JsonElement e, int depth)
    {
        Valid(depth <= 8);
        if (e.ValueKind == JsonValueKind.Array)
            foreach (var item in e.EnumerateArray()) Unique(item, depth + 1);
        if (e.ValueKind != JsonValueKind.Object) return;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in e.EnumerateObject())
        {
            Valid(keys.Add(member.Name) && keys.Count <= 64);
            Unique(member.Value, depth + 1);
        }
    }

    private static uint UInt(JsonElement e)
    {
        Valid(e.ValueKind == JsonValueKind.Number && e.TryGetUInt32(out _));
        return e.GetUInt32();
    }

    private static int Int(JsonElement e)
    {
        Valid(e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out _));
        return e.GetInt32();
    }

    private static float Real(JsonElement e)
    {
        Valid(e.ValueKind == JsonValueKind.Number && e.TryGetSingle(out float f) && float.IsFinite(f));
        return e.GetSingle();
    }

    private static string Text(JsonElement e)
    {
        Valid(e.ValueKind == JsonValueKind.String);
        return e.GetString()!;
    }

    private static bool Flag(JsonElement e)
    {
        Valid(e.ValueKind is JsonValueKind.True or JsonValueKind.False);
        return e.GetBoolean();
    }

    // Upstream sanitize_name, cut between characters: at most 64 bytes of UTF-8.
    private static string GarageName(string text)
    {
        var name = new StringBuilder();
        int used = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is < 0x20 or 0x7F) continue;
            if ((used += rune.Utf8SequenceLength) > MaxNameBytes) break;
            name.Append(rune.ToString());
        }
        return name.ToString().Trim(' ');
    }

    // Upstream compares names with only ASCII case folded.
    private static string NameKey(string name) =>
        string.Concat(name.Select(c => char.IsAsciiLetterUpper(c) ? (char)(c | 32) : c));

    private static string SanitizePlate(string text) => new string(text.Select(char.ToUpperInvariant)
        .Where(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == ' ').ToArray())
        .TrimStart(' ') is var plate ? plate[..Math.Min(8, plate.Length)].TrimEnd(' ') : "";

    private static GarageVehicle ParseGarage(JsonElement e, bool legacy)
    {
        // A field this version does not know would be lost by the next save.
        JsonStore.Only(e, [.. PaintKeys, "name", "model_hash", "model_name", "factory_preset", "captured_kit",
            "captured_preset", "roof_state", "has_tracker", "plate_text", "plate_type", "plate_style", "handling",
            "dirt", "interior_dirt", "engine_health", "body_health", "tank_health", "mods", "lights"]);
        JsonElement Field(string key) => e.GetProperty(key);
        string stored = Text(Field("name")), name = GarageName(stored);
        Valid(name.Length > 0 && (legacy || name == stored));

        var hash = Field("model_hash");
        ulong model = 0;
        if (legacy && hash.ValueKind == JsonValueKind.Number) hash.TryGetUInt64(out model);
        else if (Text(hash) is { Length: 18 } hex && hex.StartsWith("0x", StringComparison.Ordinal))
            ulong.TryParse(hex.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out model);
        string modelName = Text(Field("model_name"));
        Valid(model != 0 && modelName.Length > 0 && Encoding.UTF8.GetByteCount(modelName) <= 128);

        string plate = Text(Field("plate_text"));
        Valid(legacy || plate == SanitizePlate(plate));
        int plateType = Int(Field("plate_type"));
        Valid(plateType is >= 0 and <= 3);
        var paints = PaintKeys.Select(key => UInt(Field(key))).ToArray();
        uint plateStyle = UInt(Field("plate_style"));

        var list = Field("mods");
        Valid(list.ValueKind == JsonValueKind.Array && list.GetArrayLength() <= MaxGarageMods);
        var mods = list.EnumerateArray().Select(UInt).ToList();
        Valid(!mods.Contains(0) && mods.Distinct().Count() == mods.Count);
        // Every shop item on a vehicle is one of its parts. 0.4.0 did not list the plate style for sure.
        foreach (uint item in paints.Append(plateStyle))
        {
            if (item == 0 || mods.Contains(item)) continue;
            Valid(legacy && mods.Count < MaxGarageMods);
            mods.Add(item);
        }

        var groups = Field("lights");
        Valid(groups.ValueKind == JsonValueKind.Array && groups.GetArrayLength() <= MaxGarageLights);
        foreach (var group in groups.EnumerateArray()) JsonStore.Only(group, "group", "on");
        var lights = groups.EnumerateArray()
            .Select(g => new GarageLight(UInt(g.GetProperty("group")), Flag(g.GetProperty("on")))).ToArray();
        Valid(lights.All(l => l.Group != 0) && lights.Select(l => l.Group).Distinct().Count() == lights.Length);

        var h = Field("handling");
        JsonStore.Only(h, "drift", "power", "top_speed_pct", "brake_strength", "brake_bias", "front_height_mm",
            "rear_height_mm", "front_camber_deg", "rear_camber_deg", "front_track_mm", "rear_track_mm");
        float F(string key, float min, float max) => Math.Clamp(Real(h.GetProperty(key)), min, max);
        int I(string key, int min, int max) => Math.Clamp(Int(h.GetProperty(key)), min, max);
        var tuning = new HandlingTuning(Flag(h.GetProperty("drift")), F("power", .5f, 5), F("top_speed_pct", -50, 100),
            F("brake_strength", .5f, 3), F("brake_bias", -1, 1),
            new(I("front_height_mm", -120, 120), I("rear_height_mm", -120, 120), F("front_camber_deg", -15, 8),
                F("rear_camber_deg", -15, 8), I("front_track_mm", -120, 200), I("rear_track_mm", -120, 200)));

        float Fraction(string key)
        {
            float value = Real(Field(key));
            Valid(value is >= 0 and <= 1);
            return value;
        }
        uint Optional(string key) => e.TryGetProperty(key, out var value) ? UInt(value) : 0;
        int Choice(string key, params int[] allowed)
        {
            int choice = e.TryGetProperty(key, out var value) ? Int(value) : -1;
            Valid(allowed.Contains(choice));
            return choice;
        }
        uint kit = Optional("captured_kit"), captured = Optional("captured_preset");
        Valid(kit != uint.MaxValue && (captured == 0 || (kit != 0 && captured != uint.MaxValue)));

        return new GarageVehicle(name, model, modelName, paints, SanitizePlate(plate), plateType, plateStyle,
            mods.ToArray(), lights, tuning, Fraction("dirt"), Fraction("interior_dirt"), Fraction("engine_health"),
            Fraction("body_health"), Fraction("tank_health"))
        {
            FactoryPreset = Optional("factory_preset"), CapturedKit = kit, CapturedPreset = captured,
            RoofState = Choice("roof_state", -1, 0, 2), HasTracker = Choice("has_tracker", -1, 0, 1)
        };
    }

    // The garage in memory changes only once the file holds the change.
    private bool SaveGarage(List<(int Id, GarageVehicle Vehicle)> next)
    {
        // Checked before the backup too, which must hold the file that was loaded.
        if (!_menu.Store.Unchanged(GarageFile))
        {
            Context.Log($"Not saving {GarageFile}: it changed on disk. Reload the menu to use the new file.",
                LogLevel.Warn);
            return false;
        }
        // Version 0.6 and older cannot read schema 2, so keep their file once.
        if (_garageOld)
        {
            string file = Path.Combine(Context.ConfigDirectory, GarageFile);
            string backup = Path.Combine(Context.ConfigDirectory, GarageBackup);
            try
            {
                if (File.Exists(file) && !File.Exists(backup)) File.Copy(file, backup);
                _garageOld = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Context.Log($"Cannot back up {GarageFile}. {ex.Message}", LogLevel.Warn);
                return false;
            }
        }
        if (!WriteGarage(next)) return false;
        _garage.Clear();
        _garage.AddRange(next);
        return true;
    }

    private bool SaveGarageEntry(int id, Func<GarageVehicle, GarageVehicle> change) =>
        SaveGarage(_garage.Select(g => g.Id == id ? (id, change(g.Vehicle)) : g).ToList());

    // The upstream reader refuses \u escapes, so text is written as plain UTF-8 with upstream's escapes.
    private static void WriteText(Utf8JsonWriter json, string key, string value)
    {
        var quoted = new StringBuilder("\"");
        foreach (char c in value)
            if (c is '"' or '\\') quoted.Append('\\').Append(c);
            else if (c is '\t') quoted.Append("\\t");
            else if (c is '\r') quoted.Append("\\r");
            else if (c is '\n') quoted.Append("\\n");
            else if (c >= 0x20 && c != 0x7F) quoted.Append(c);
        json.WritePropertyName(key);
        json.WriteRawValue(quoted.Append('"').ToString());
    }

    private bool WriteGarage(List<(int Id, GarageVehicle Vehicle)> entries) => _menu.Store.Write(GarageFile, json =>
    {
        json.WriteStartObject();
        json.WriteNumber("version", GarageSchema);
        json.WriteStartArray("vehicles");
        foreach (var (_, v) in entries)
        {
            json.WriteStartObject();
            WriteText(json, "name", v.Name);
            json.WriteString("model_hash", $"0x{v.Model:x16}");
            WriteText(json, "model_name", v.ModelName);
            json.WriteNumber("factory_preset", v.FactoryPreset);
            json.WriteNumber("captured_kit", v.CapturedKit);
            json.WriteNumber("captured_preset", v.CapturedPreset);
            json.WriteNumber("roof_state", v.RoofState);
            json.WriteNumber("has_tracker", v.HasTracker);
            for (int i = 0; i < PaintKeys.Length; i++) json.WriteNumber(PaintKeys[i], v.Paints[i]);
            WriteText(json, "plate_text", v.PlateText);
            json.WriteNumber("plate_type", v.PlateType);
            json.WriteNumber("plate_style", v.PlateStyle);
            json.WriteStartObject("handling");
            var (h, s) = (v.Handling, v.Handling.Stance);
            json.WriteBoolean("drift", h.Drift);
            json.WriteNumber("power", h.Power);
            json.WriteNumber("top_speed_pct", h.TopSpeed);
            json.WriteNumber("brake_strength", h.Brake);
            json.WriteNumber("brake_bias", h.Bias);
            json.WriteNumber("front_height_mm", s.FrontHeightMm);
            json.WriteNumber("rear_height_mm", s.RearHeightMm);
            json.WriteNumber("front_camber_deg", s.FrontCamberDeg);
            json.WriteNumber("rear_camber_deg", s.RearCamberDeg);
            json.WriteNumber("front_track_mm", s.FrontTrackMm);
            json.WriteNumber("rear_track_mm", s.RearTrackMm);
            json.WriteEndObject();
            json.WriteNumber("dirt", v.Dirt);
            json.WriteNumber("interior_dirt", v.InteriorDirt);
            json.WriteNumber("engine_health", v.Engine);
            json.WriteNumber("body_health", v.Body);
            json.WriteNumber("tank_health", v.Tank);
            json.WriteStartArray("mods");
            foreach (uint mod in v.Mods) json.WriteNumberValue(mod);
            json.WriteEndArray();
            json.WriteStartArray("lights");
            foreach (var light in v.Lights)
            {
                json.WriteStartObject();
                json.WriteNumber("group", light.Group);
                json.WriteBoolean("on", light.On);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }, root => ReadGarage(root));

    // Everything a copy of this vehicle needs, or null with a message shown.
    private GarageVehicle? Snapshot(NativeHandle vehicle, string name)
    {
        var mods = _menu.Calls.VehicleMods(vehicle);
        ulong model = Context.Call(GET_ENTITY_MODEL, vehicle).Low;
        bool captured = mods is { Kit: not 0, Preset: not 0 };
        if (model == 0 || mods == null || (mods.Mods.Length == 0 && !captured))
        {
            _menu.Toast("Vehicle data not ready. Try again in a moment.");
            return null;
        }
        // The sliders hold this vehicle's own tuning if it came from the garage.
        SelectGarageHandling(vehicle);
        float Unit(ulong native, float fallback)
        {
            var result = Context.Call(native, vehicle);
            return result.Ok && float.IsFinite(result.Float) ? Math.Clamp(result.Float, 0, 1) : fallback;
        }
        var paints = PaintSlots.Select(slot => Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, slot).UInt32)
            .Select(item => mods.Mods.Contains(item) ? item : 0).ToArray();
        var lights = new List<GarageLight>();
        foreach (uint group in _menu.Calls.LightGroups() ?? [])
        {
            // Brake lights and indicators are momentary.
            if (group is 0x6D5BC0DC or LeftIndicator or RightIndicator) continue;
            bool on = Context.Call(GET_LIGHTS_STATE, vehicle, group).Bool;
            bool cosmetic = group is 0xC6A2C4F2 or 0xE3A0BAC9 or 0x3EDD8F5C or 0xBD3F844B or 0x5D24F2B3;
            if (group != 0 && lights.Count < MaxGarageLights && lights.All(l => l.Group != group) &&
                (on || cosmetic || Context.Call(GET_LIGHTS_FLAG, vehicle, group).Bool)) lights.Add(new(group, on));
        }
        uint preset = mods.Preset;
        if (preset == 0 && _spawnVersions.TryGetValue(vehicle, out var spawned) && spawned.Model == model)
            preset = spawned.Preset;
        bool Item(uint? part) => part is { } value && value != 0 && value != uint.MaxValue;
        bool tracked = Item(_menu.Calls.ModPart(vehicle, TrackerSlot)) ||
            Item(Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, TrackerSlot).UInt32) ||
            mods.Mods.Any(TrackerParts.Contains);
        int roof = -1;
        if (Context.Call(IS_VEHICLE_A_CONVERTIBLE, vehicle, false).Bool)
        {
            int state = Context.Call(GET_CONVERTIBLE_ROOF_STATE, vehicle).Int32;
            if (state is >= 0 and <= 3) roof = state is 1 or 2 ? 2 : 0;
        }
        return new GarageVehicle(name, model, VehicleModels.Find(model)?.Model ?? $"0x{model:x16}", paints,
            SanitizePlate(_menu.Calls.ReadPlate(vehicle) ?? ""), Math.Clamp(Context.Call(GET_VEHICLE_PLATE_TYPE, vehicle).Int32, 0, 3),
            mods.PlateStyle, mods.Mods.Where(part => part != 0).Distinct().Take(MaxGarageMods).ToArray(), lights.ToArray(),
            EffectiveHandling(), Unit(GET_VEHICLE_DIRT_LEVEL, 0),
            Unit(GET_INTERIOR_DIRT_LEVEL, 0), Unit(GET_VEHICLE_ENGINE_HEALTH, 1), Unit(GET_VEHICLE_BODY_HEALTH, 1),
            Unit(GET_VEHICLE_PETROL_TANK_HEALTH, 1))
        {
            FactoryPreset = preset, CapturedKit = mods.Kit, CapturedPreset = captured ? mods.Preset : 0,
            RoofState = roof, HasTracker = tracked ? 1 : 0
        };
    }

    // Saves the current vehicle, replacing the entry with this id or adding a new one when it is 0.
    private void Capture(string name, int id = 0)
    {
        name = GarageName(name);
        var vehicle = Current();
        if (!vehicle.IsValid)
        {
            _menu.Toast("Not in a vehicle");
            return;
        }
        if (name.Length == 0 || (id == 0 && (_garage.Count >= GarageCapacity || NameTaken(name, 0))))
        {
            _menu.Toast("Could not save vehicle. Check the name, space, and save file.");
            return;
        }
        if (Snapshot(vehicle, name) is not { } saved) return;
        if (id != 0 && _garage.All(g => g.Id != id)) return;
        bool stored = id != 0 ? SaveGarageEntry(id, _ => saved) : SaveGarage([.. _garage, (++_garageId, saved)]);
        _menu.Toast(stored ? $"Saved vehicle: {name} | {PresetLabel(saved)}"
            : "Could not save vehicle. Check the save file.");
        _menu.Refresh();
    }

    private void CloneCurrent(NativeHandle vehicle)
    {
        ulong model = Context.Call(GET_ENTITY_MODEL, vehicle).Low;
        string display = VehicleModels.Find(model)?.Display ?? $"0x{model:x16}";
        if (Snapshot(vehicle, display) is { } copy) SpawnGarage(copy, beside: true);
    }

    private static Data.FactoryVersion? FindVersion(string model, uint preset)
    {
        if (preset == 0) return null;
        foreach (var entry in Catalogs.FactoryModels)
        {
            if (entry.Model != model) continue;
            for (int i = entry.First; i < entry.First + entry.Count; i++)
                if (Catalogs.FactoryVersions[i].Preset == preset) return Catalogs.FactoryVersions[i];
        }
        return null;
    }

    // The model is identified by its hash, as it is spawned: the stored name is only for display.
    private static string CatalogModel(GarageVehicle car) => VehicleModels.Find(car.Model)?.Model ?? "";

    private static string PresetLabel(GarageVehicle car)
    {
        if (car.FactoryPreset == 0) return "Parts only";
        string name = FindVersion(CatalogModel(car), car.FactoryPreset) is { } version ? " | " + version.Display : "";
        return (car.FactoryPreset == car.CapturedPreset ? "Read: " : "Preset: ") + $"0x{car.FactoryPreset:X8}" + name;
    }

    private void SpawnGarage(GarageVehicle saved, bool beside)
    {
        bool tracked = saved.HasTracker < 0 ? saved.Mods.Any(TrackerParts.Contains) : saved.HasTracker == 1;
        // Decided once, as the toggle can change while the vehicle loads.
        bool strip = !tracked || _spawn.Trackers;
        if (strip) saved = saved with { Mods = saved.Mods.Except(TrackerParts).ToArray() };
        // A preset is applied only when something vouches that it belongs to this model.
        uint preset = saved.FactoryPreset;
        if (preset != 0 && preset != uint.MaxValue && FindVersion(CatalogModel(saved), preset) == null &&
            !(saved.Captured && saved.CapturedPreset == preset) &&
            !(saved.CapturedPreset == 0 && _spawnVersions.Values.Contains((saved.Model, preset))))
            preset = 0;
        string note = preset == saved.FactoryPreset ? "" : " (unverified preset, saved parts only)";
        if (BeginSpawn(new(saved.Model, CatalogModel(saved) is { Length: > 0 } model ? model : saved.ModelName, saved.Name)
            { Garage = saved, StripTrackers = strip, Factory = preset == uint.MaxValue ? 0 : preset, Beside = beside }) && note.Length > 0)
            _menu.Toast("Loading " + saved.Name + note);
    }

    private bool NameTaken(string name, int except) =>
        _garage.Exists(g => g.Id != except && NameKey(g.Vehicle.Name) == NameKey(name));

    private void BuildGarage(Page page)
    {
        page.Section($"SAVED GARAGE ({_garage.Count} / {GarageCapacity})");
        page.Text("Save Current Vehicle", "Save this vehicle with its current preset, kit and installed parts.",
            () => "", name => Capture(name));
        foreach (var (id, saved) in _garage)
        {
            page.Submenu(saved.Name, saved.ModelName + " | " + PresetLabel(saved),
                "veh_garage/" + id.ToString(CultureInfo.InvariantCulture));
            page.Show(Picture.Vehicle(saved.Model));
        }
    }

    private void BuildGarageEntry(Page page, string suffix)
    {
        int.TryParse(suffix, CultureInfo.InvariantCulture, out int id);
        int index = _garage.FindIndex(g => g.Id == id);
        if (index < 0)
        {
            page.Status(() => "Saved vehicle no longer exists");
            return;
        }
        var saved = _garage[index].Vehicle;
        page.Section(saved.Name);
        page.Action("Spawn", "Spawns this vehicle and restores its customization.", () =>
            SpawnGarage(saved, beside: false));
        page.Show(Picture.Vehicle(saved.Model));
        if (saved.Captured || Catalogs.FactoryModels.Any(m => m.Model == CatalogModel(saved)))
            page.Submenu("Factory Preset", PresetLabel(saved),
                "veh_garage_presets/" + id.ToString(CultureInfo.InvariantCulture));
        page.Action("Overwrite With Current Vehicle", "Replaces this entry with the vehicle you are in.",
            () => Capture(saved.Name, id), confirm: true);
        page.Text("Rename", "Gives this entry another name.", () => saved.Name, text =>
        {
            string name = GarageName(text);
            if (_garage.All(g => g.Id != id)) return;
            if (name.Length == 0 || NameTaken(name, id))
            {
                _menu.Toast("Could not rename. The name is empty or taken.");
                return;
            }
            _menu.Toast(SaveGarageEntry(id, car => car with { Name = name }) ? "Renamed to " + name : "Could not save the garage");
            _menu.Refresh();
        });
        page.Action("Delete", "Removes this entry from the garage.", () =>
        {
            _menu.Toast(SaveGarage(_garage.Where(g => g.Id != id).ToList()) ? "Deleted " + saved.Name : "Could not save the garage");
        }, confirm: true);
    }

    private void BuildGaragePresets(Page page, string suffix)
    {
        int.TryParse(suffix, CultureInfo.InvariantCulture, out int id);
        int index = _garage.FindIndex(g => g.Id == id);
        if (index < 0) return;
        var saved = _garage[index].Vehicle;
        page.Section("FACTORY PRESET | " + saved.Name);
        void Add(uint preset, string label)
        {
            if (preset == saved.FactoryPreset) label = "[Saved] " + label;
            page.Action(label, "Set the preset for the next spawn. Keep saved parts and paint.", () =>
            {
                if (_garage.All(g => g.Id != id)) return;
                _menu.Toast(SaveGarageEntry(id, car => car with { FactoryPreset = preset }) ? "Updated factory preset: " + saved.Name : "Could not update garage entry");
                _menu.Refresh();
            });
        }
        if (saved.Captured) Add(saved.CapturedPreset, $"Captured 0x{saved.CapturedPreset:X8}");
        Add(0, "No factory preset");
        foreach (var model in Catalogs.FactoryModels)
        {
            if (model.Model != CatalogModel(saved)) continue;
            for (int i = model.First; i < model.First + model.Count; i++)
                if (Catalogs.FactoryVersions[i].Preset != saved.CapturedPreset)
                    Add(Catalogs.FactoryVersions[i].Preset, Catalogs.FactoryVersions[i].Display);
        }
    }

    // Upstream advance_garage_restore. Adds the missing parts, retries dependents, then removes stock
    // leftovers once. True once finished; check TrackerBlocked and Unreadable.
    private bool StepGarage(NativeHandle vehicle, GarageRestore restore, double seconds)
    {
        restore.Elapsed += seconds;
        var saved = restore.Saved;
        bool strip = restore.StripTrackers;
        if (!restore.Started)
        {
            restore.Started = true;
            restore.Elapsed = 0;
            if (strip) _menu.Calls.RemoveTrackers(vehicle);
        }
        bool expired = restore.Elapsed >= 28;
        if (!expired && restore.Elapsed < restore.ReadyAt) return false;
        if (!expired && restore.Removed < restore.Surplus.Count)
        {
            for (int end = Math.Min(restore.Removed + 4, restore.Surplus.Count); restore.Removed < end; restore.Removed++)
                Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, restore.Surplus[restore.Removed]);
            restore.ReadyAt = restore.Elapsed + .35;
            return false;
        }
        if (!expired && restore.Next < restore.Missing.Count)
        {
            int batch = restore.Loading ? 12 : 6;
            for (int end = Math.Min(restore.Next + batch, restore.Missing.Count); restore.Next < end; restore.Next++)
            {
                uint part = restore.Missing[restore.Next];
                if (strip && TrackerParts.Contains(part)) continue;
                if (!restore.Loading) Context.Call(SET_VEHICLE_MOD_ADD, vehicle, part, false);
                else if (Context.Call(GET_VEHICLE_MOD_ITEM_SLOT, part).UInt32 != uint.MaxValue)
                    Context.Call(PreloadModItem, part);
            }
            if (restore.Next < restore.Missing.Count) return false;
            if (restore.Loading)
            {
                restore.Loading = false;
                restore.Next = 0;
                restore.ReadyAt = restore.Elapsed + .15;
            }
            else restore.ReadyAt = restore.Elapsed + (restore.Pass == 3 ? 1.5 : .45);
            return false;
        }
        var mods = _menu.Calls.VehicleMods(vehicle);
        var installed = mods?.Mods ?? [];
        if (!expired && (mods == null || (installed.Length == 0 && saved.Mods.Length > 0)) && restore.Elapsed < 1.5)
            return false;
        if (strip && mods != null && !expired && restore.TrackerChecks < 3 && _menu.Calls.RemoveTrackers(vehicle) > 0)
        {
            restore.TrackerChecks++;
            restore.ReadyAt = restore.Elapsed + .35;
            return false;
        }
        restore.Missing.Clear();
        restore.Missing.AddRange(saved.Mods.Where(part => !installed.Contains(part)));
        int extra = installed.Count(part => !saved.Mods.Contains(part));
        // Leftover default parts go only after the saved kit has taken effect.
        if (mods != null && !expired && !restore.Cleaned && extra > 0 && saved.Mods.Length > 0 &&
            (restore.Missing.Count == 0 || (restore.Pass > 0 && restore.Missing.Count <= 3)))
        {
            restore.Settling = false;
            restore.Cleaned = true;
            foreach (uint part in installed.Where(part => !saved.Mods.Contains(part)))
            {
                uint slot = Context.Call(GET_VEHICLE_MOD_ITEM_SLOT, part).UInt32;
                if (slot is not (0 or uint.MaxValue or 0xD418625E)) restore.Surplus.Add(part);
            }
            if (restore.Surplus.Count > 0)
            {
                restore.Next = 0;
                restore.Missing.Clear();
                return false;
            }
        }
        if (mods != null && !expired && restore.Missing.Count > 0 && restore.Pass < 3)
        {
            // Paint and plate style go after the parts they sit on.
            var ordered = restore.Missing.OrderBy(part =>
                saved.Paints.Contains(part) || part == saved.PlateStyle ? 1 : 0).ToList();
            restore.Missing.Clear();
            restore.Missing.AddRange(ordered);
            // Empty a paint slot only after a direct install failed, keeping the old item to put back.
            if (restore.Pass == 1)
                for (int i = 0; i < PaintSlots.Length; i++)
                {
                    uint desired = saved.Paints[i];
                    if (desired == 0 || !restore.Missing.Contains(desired)) continue;
                    uint old = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, PaintSlots[i]).UInt32;
                    if (old == 0 || old == desired || saved.Mods.Contains(old) || !installed.Contains(old)) continue;
                    restore.PaintSwaps.Add((PaintSlots[i], old));
                    Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, old);
                }
            restore.Settling = false;
            restore.Pass++;
            restore.Next = 0;
            restore.Loading = true;
            return false;
        }
        // Read once more: a late tracker or a dependent part can appear a few frames later.
        if (!restore.Settling && !expired)
        {
            restore.Settling = true;
            restore.ReadyAt = restore.Elapsed + .55;
            return false;
        }
        if (mods == null || (saved.Mods.Length > 0 && installed.Length == 0))
        {
            restore.Unreadable = true;
            return true;
        }
        if (strip)
        {
            uint native = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, TrackerSlot).UInt32;
            bool detected = native is not (0 or uint.MaxValue) ||
                _menu.Calls.ModPart(vehicle, TrackerSlot) is { } part && part is not (0 or uint.MaxValue) ||
                installed.Any(TrackerParts.Contains);
            if (detected)
            {
                if (!expired && restore.TrackerChecks < 6)
                {
                    restore.TrackerChecks++;
                    _menu.Calls.RemoveTrackers(vehicle);
                    restore.ReadyAt = restore.Elapsed + .5;
                    return false;
                }
                restore.TrackerBlocked = true;
                return true;
            }
        }
        restore.Extra = extra;
        if (saved.Captured && saved.FactoryPreset == saved.CapturedPreset)
            restore.PresetMismatch = mods.Kit != saved.CapturedKit || mods.Preset != saved.CapturedPreset;
        foreach (var (slot, old) in restore.PaintSwaps)
            if (Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, slot).UInt32 == 0)
                Context.Call(SET_VEHICLE_MOD_ADD, vehicle, old, false);
        restore.Failed |= restore.Partial || mods.PlateStyle != saved.PlateStyle ||
            Context.Call(GET_VEHICLE_PLATE_TYPE, vehicle).Int32 != saved.PlateType;

        if (saved.PlateText.Length > 0)
        {
            string? applied = _menu.Calls.SetPlate(vehicle, saved.PlateText);
            string? actual = _menu.Calls.ReadPlate(vehicle);
            restore.Failed |= applied == null ||
                actual != null && !actual.Trim().Equals(applied.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        Context.Call(SET_VEHICLE_DIRT_LEVEL, vehicle, saved.Dirt);
        Context.Call(SET_INTERIOR_DIRT_LEVEL, vehicle, saved.InteriorDirt);
        Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, saved.Engine);
        Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, saved.Body);
        Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, saved.Tank);
        var known = _menu.Calls.LightGroups() ?? [];
        foreach (var light in saved.Lights)
            if (known.Contains(light.Group)) Context.Call(SET_LIGHTS_STATE, vehicle, light.Group, light.On, 0, 0);
        restore.Failed |= !ApplyGarageHandling(vehicle, saved.Handling);
        if (saved.RoofState >= 0 && Context.Call(IS_VEHICLE_A_CONVERTIBLE, vehicle, false).Bool &&
            Context.Call(GET_CONVERTIBLE_ROOF_STATE, vehicle).Int32 != saved.RoofState)
            Context.Call(saved.RoofState == 2 ? LOWER_CONVERTIBLE_ROOF : RAISE_CONVERTIBLE_ROOF, vehicle, true);
        return true;
    }

    // Applied to that vehicle only, and undone on reset and unload.
    private bool ApplyGarageHandling(NativeHandle vehicle, HandlingTuning tuning)
    {
        ForgetGoneGarageVehicles();
        _garageTuning[vehicle] = tuning;
        if (tuning == HandlingTuning.Stock) return true;
        Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, tuning.Drift);
        Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, tuning.TopSpeed);
        Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, PowerBonus(tuning.Power, tuning.TopSpeed));
        return !tuning.HasStance ||
            _menu.Calls.ApplyStance(vehicle, tuning.Stance) is StanceResult.Applied or StanceResult.NoChange;
    }

    private void ForgetGoneGarageVehicles()
    {
        foreach (var gone in _garageTuning.Keys.Where(v => v != _activeGarage && !_menu.Exists(v)).ToList())
            _garageTuning.Remove(gone);
    }

    private HandlingTuning EffectiveHandling()
    {
        float power = _power, top = _topBoost;
        if (_topSpeed > 1.01f)
        {
            power = Math.Max(power, _topSpeed);
            top = Math.Max(top, Math.Min((_topSpeed - 1) * 100, 100));
        }
        return new(_drift, power, top, _brakeStrength, _brakeBias, CurrentStance);
    }

    private void UseHandling(HandlingTuning tuning, float multiplier)
    {
        (_drift, _power, _topBoost, _brakeStrength, _brakeBias, _topSpeed) =
            (tuning.Drift, tuning.Power, tuning.TopSpeed, tuning.Brake, tuning.Bias, multiplier);
        SetStance(tuning.Stance);
    }

    // Upstream select_garage_handling: getting in a restored vehicle loads its tuning into the
    // sliders, getting out keeps any changes with the vehicle and brings the old values back.
    private void SelectGarageHandling(NativeHandle vehicle)
    {
        bool known = _garageTuning.ContainsKey(vehicle);
        if (vehicle == _activeGarage || (!known && !_activeGarage.IsValid)) return;
        if (_activeGarage.IsValid)
        {
            _garageTuning[_activeGarage] = EffectiveHandling();
            UseHandling(_previousHandling.Tuning, _previousHandling.Multiplier);
            _activeGarage = default;
        }
        if (!known) return;
        _previousHandling = (new(_drift, _power, _topBoost, _brakeStrength, _brakeBias, CurrentStance), _topSpeed);
        UseHandling(_garageTuning[vehicle], 1);
        _activeGarage = vehicle;
    }

    private void ResetGarageHandling()
    {
        SelectGarageHandling(default);
        if (_garageTuning.Count == 0) return;
        foreach (var vehicle in _garageTuning.Keys.Where(_menu.Exists))
        {
            Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, false);
            Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, 0f);
            Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, 0f);
        }
        _garageTuning.Clear();
        _menu.Calls.RestoreStance();
    }
}
