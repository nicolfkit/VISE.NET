using System.Globalization;
using System.Text.Json;
using Vise;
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
    float InteriorDirt, float Engine, float Body, float Tank);

internal sealed class GarageRestore(GarageVehicle saved, List<uint> removals)
{
    internal readonly GarageVehicle Saved = saved;
    internal readonly List<uint> Removals = removals;
    internal int Next;
    internal double Elapsed, RemovalDeadline = 3, VerifyDeadline;
    internal bool Failed;
}

// The garage keeps upstream's file name and layout.
internal sealed partial class VehicleArea
{
    private const string GarageFile = "vise-menu-garage.json";
    private const int GarageCapacity = 256, MaxGarageMods = 256;
    private static readonly uint[] TrackerParts = [0x8BC8BE8D, 0x3A402C7E, 0xBCD8A25F, 0x2147F71C, 0x6CFDDD3E];
    private static readonly uint[] PaintSlots = [0xFDB508CB, 0x96853611, 0x32A87BF6, 0x5A3D8325];
    private static readonly string[] PaintKeys = ["primary_paint", "secondary_paint", "pearlescent_paint", "tertiary_paint"];

    // Entries keep a session id so their page survives a rename.
    private readonly List<(int Id, GarageVehicle Vehicle)> _garage = [];
    private int _garageId;
    private readonly List<NativeHandle> _garageHandling = [];

    private void RegisterGarage()
    {
        if (!_menu.Calls.Available) return;
        foreach (var vehicle in _menu.Store.Read(GarageFile, root => root.GetProperty("vehicles").EnumerateArray()
                     .Take(GarageCapacity).Select(ParseGarage).OfType<GarageVehicle>().ToList(), []))
            _garage.Add((++_garageId, vehicle));
        _menu.Dynamic("veh_garage", "MY GARAGE", (page, _) => BuildGarage(page));
        _menu.Dynamic("veh_garage/*", "SAVED VEHICLE", BuildGarageEntry);
    }

    private static string GarageName(string text) =>
        new string(text.Where(c => !char.IsControl(c)).Take(64).ToArray()).Trim();

    private static GarageVehicle? ParseGarage(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string Text(JsonElement from, string key) =>
            from.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        double Number(JsonElement from, string key, double fallback = 0) =>
            from.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) &&
            double.IsFinite(d) ? d : fallback;
        uint Hash(JsonElement from, string key) => (uint)Math.Clamp(Number(from, key), 0, uint.MaxValue);
        string name = GarageName(Text(e, "name"));
        if (name.Length == 0 || !e.TryGetProperty("model_hash", out var m) || m.ValueKind != JsonValueKind.Number ||
            !m.TryGetUInt64(out ulong model) || model == 0) return null;
        float Unit(string key, float fallback) => (float)Math.Clamp(Number(e, key, fallback), 0, 1);
        var mods = e.TryGetProperty("mods", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Take(MaxGarageMods)
                .Select(v => v.ValueKind == JsonValueKind.Number && v.TryGetUInt32(out uint u) ? u : 0)
                .Where(u => u != 0).Distinct().ToArray() : [];
        var lights = e.TryGetProperty("lights", out var groups) && groups.ValueKind == JsonValueKind.Array
            ? groups.EnumerateArray().Take(64).Where(v => v.ValueKind == JsonValueKind.Object)
                .Select(v => new GarageLight(Hash(v, "group"),
                    v.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True))
                .Where(l => l.Group != 0).ToArray() : [];
        var tuning = HandlingTuning.Stock;
        if (e.TryGetProperty("handling", out var h) && h.ValueKind == JsonValueKind.Object)
        {
            float F(string key, float fallback, float min, float max) =>
                (float)Math.Clamp(Number(h, key, fallback), min, max);
            int I(string key, int min, int max) => (int)Math.Clamp(Number(h, key), min, max);
            tuning = new(h.TryGetProperty("drift", out var d) && d.ValueKind == JsonValueKind.True,
                F("power", 1, .5f, 5), F("top_speed_pct", 0, -50, 100), F("brake_strength", 1, .5f, 3),
                F("brake_bias", 0, -1, 1), new(I("front_height_mm", -120, 120), I("rear_height_mm", -120, 120),
                    F("front_camber_deg", 0, -15, 8), F("rear_camber_deg", 0, -15, 8),
                    I("front_track_mm", -120, 200), I("rear_track_mm", -120, 200)));
        }
        return new(name, model, GarageName(Text(e, "model_name")), PaintKeys.Select(k => Hash(e, k)).ToArray(),
            GarageName(Text(e, "plate_text")), (int)Math.Clamp(Number(e, "plate_type", 3), 0, 3), Hash(e, "plate_style"),
            mods, lights, tuning, Unit("dirt", 0), Unit("interior_dirt", 0), Unit("engine_health", 1),
            Unit("body_health", 1), Unit("tank_health", 1));
    }

    private bool SaveGarage() => _menu.Store.Write(GarageFile, json =>
    {
        json.WriteStartObject();
        json.WriteStartArray("vehicles");
        foreach (var (_, v) in _garage)
        {
            json.WriteStartObject();
            json.WriteString("name", v.Name);
            json.WriteNumber("model_hash", v.Model);
            json.WriteString("model_name", v.ModelName);
            for (int i = 0; i < PaintKeys.Length; i++) json.WriteNumber(PaintKeys[i], v.Paints[i]);
            json.WriteString("plate_text", v.PlateText);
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
    });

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
        if (_menu.Calls.VehicleMods(vehicle) is not { } mods)
        {
            _menu.Toast("Could not read the vehicle's parts");
            return;
        }
        float Unit(ulong native, float fallback)
        {
            var result = Context.Call(native, vehicle);
            return result.Ok && float.IsFinite(result.Float) ? Math.Clamp(result.Float, 0, 1) : fallback;
        }
        ulong model = Context.Call(GET_ENTITY_MODEL, vehicle).Low;
        var paints = PaintSlots.Select(slot => Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, slot).UInt32)
            .Select(item => mods.Mods.Contains(item) ? item : 0).ToArray();
        var lights = new List<GarageLight>();
        foreach (uint group in _menu.Calls.LightGroups() ?? [])
        {
            // Brake lights and indicators are momentary.
            if (group is 0x6D5BC0DC or LeftIndicator or RightIndicator) continue;
            bool on = Context.Call(GET_LIGHTS_STATE, vehicle, group).Bool;
            bool cosmetic = group is 0xC6A2C4F2 or 0xE3A0BAC9 or 0x3EDD8F5C or 0xBD3F844B or 0x5D24F2B3;
            if (on || cosmetic || Context.Call(GET_LIGHTS_FLAG, vehicle, group).Bool) lights.Add(new(group, on));
        }
        float power = _power, top = _topBoost;
        if (_topSpeed > 1.01f)
        {
            power = Math.Max(power, _topSpeed);
            top = Math.Max(top, Math.Min((_topSpeed - 1) * 100, 100));
        }
        var saved = new GarageVehicle(name, model, VehicleModels.Find(model)?.Model ?? $"0x{model:x16}", paints,
            _menu.Calls.ReadPlate(vehicle) ?? "", Math.Clamp(Context.Call(GET_VEHICLE_PLATE_TYPE, vehicle).Int32, 0, 3),
            mods.PlateStyle, mods.Mods.Take(MaxGarageMods).ToArray(), lights.ToArray(),
            new(_drift, power, top, _brakeStrength, _brakeBias, CurrentStance), Unit(GET_VEHICLE_DIRT_LEVEL, 0),
            Unit(GET_INTERIOR_DIRT_LEVEL, 0), Unit(GET_VEHICLE_ENGINE_HEALTH, 1), Unit(GET_VEHICLE_BODY_HEALTH, 1),
            Unit(GET_VEHICLE_PETROL_TANK_HEALTH, 1));
        int index = _garage.FindIndex(g => g.Id == id);
        if (id != 0 && index < 0) return;
        if (index >= 0) _garage[index] = (id, saved);
        else _garage.Add((++_garageId, saved));
        _menu.Toast(SaveGarage() ? "Saved vehicle: " + name : "Could not save vehicle. Check the save file.");
        _menu.Refresh();
    }

    private bool NameTaken(string name, int except) =>
        _garage.Exists(g => g.Id != except && g.Vehicle.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void BuildGarage(Page page)
    {
        page.Section($"SAVED GARAGE ({_garage.Count} / {GarageCapacity})");
        page.Text("Save Current Vehicle", "Saves the vehicle you are in, with its parts, paint, plate and lights.",
            () => "", name => Capture(name));
        foreach (var (id, saved) in _garage)
        {
            page.Submenu(saved.Name, "Spawn, overwrite, rename or delete.",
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
            BeginSpawn(new(saved.Model, saved.ModelName, saved.Name) { Garage = saved }));
        page.Show(Picture.Vehicle(saved.Model));
        page.Action("Overwrite With Current Vehicle", "Replaces this entry with the vehicle you are in.",
            () => Capture(saved.Name, id), confirm: true);
        page.Text("Rename", "Gives this entry another name.", () => saved.Name, text =>
        {
            string name = GarageName(text);
            int at = _garage.FindIndex(g => g.Id == id);
            if (at < 0) return;
            if (name.Length == 0 || NameTaken(name, id))
            {
                _menu.Toast("Could not rename. The name is empty or taken.");
                return;
            }
            _garage[at] = (id, _garage[at].Vehicle with { Name = name });
            _menu.Toast(SaveGarage() ? "Renamed to " + name : "Could not save the garage");
            _menu.Refresh();
        });
        page.Action("Delete", "Removes this entry from the garage.", () =>
        {
            _garage.RemoveAll(g => g.Id == id);
            _menu.Toast(SaveGarage() ? "Deleted " + saved.Name : "Could not save the garage");
        }, confirm: true);
    }

    private bool Installed(NativeHandle vehicle, uint part) =>
        Context.Call(IS_MOD_INSTALLED_ON_VEHICLE, vehicle, part).Bool;

    private GarageRestore BeginGarage(NativeHandle vehicle, GarageVehicle saved)
    {
        if (_spawn.Trackers) saved = saved with { Mods = saved.Mods.Except(TrackerParts).ToArray() };
        var installed = _menu.Calls.VehicleMods(vehicle);
        var removals = installed?.Mods.Where(part => !saved.Mods.Contains(part)).ToList() ?? [];
        return new(saved, removals) { Failed = installed == null };
    }

    // Removes, adds and verifies parts over several ticks. True once finished.
    private bool StepGarage(NativeHandle vehicle, GarageRestore restore, double seconds)
    {
        const int Batch = 8;
        restore.Elapsed += seconds;
        var saved = restore.Saved;
        if (restore.Next < restore.Removals.Count)
        {
            for (int end = Math.Min(restore.Next + Batch, restore.Removals.Count); restore.Next < end; restore.Next++)
                Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, restore.Removals[restore.Next]);
            restore.RemovalDeadline = restore.Elapsed + 3;
            return false;
        }
        if (restore.Next == restore.Removals.Count)
        {
            bool pending = restore.Removals.Any(part => Installed(vehicle, part));
            if (pending && restore.Elapsed < restore.RemovalDeadline) return false;
            restore.Failed |= pending;
        }
        int total = restore.Removals.Count + saved.Mods.Length;
        if (restore.Next < total)
        {
            for (int end = Math.Min(restore.Next + Batch, total); restore.Next < end; restore.Next++)
            {
                uint part = saved.Mods[restore.Next - restore.Removals.Count];
                if (Installed(vehicle, part)) continue;
                if (Context.Call(GET_VEHICLE_MOD_ITEM_SLOT, part).UInt32 == uint.MaxValue) restore.Failed = true;
                else Context.Call(SET_VEHICLE_MOD_ADD, vehicle, part, false);
            }
            restore.VerifyDeadline = restore.Elapsed + 4;
            return false;
        }
        var mods = _menu.Calls.VehicleMods(vehicle);
        bool exact = mods != null && mods.Mods.Length == saved.Mods.Length && saved.Mods.All(mods.Mods.Contains);
        if (!exact && restore.Elapsed < restore.VerifyDeadline) return false;
        restore.Failed |= !exact || mods!.PlateStyle != saved.PlateStyle ||
            Context.Call(GET_VEHICLE_PLATE_TYPE, vehicle).Int32 != saved.PlateType;

        if (saved.PlateText.Length > 0) restore.Failed |= _menu.Calls.SetPlate(vehicle, saved.PlateText) == null;
        Context.Call(SET_VEHICLE_DIRT_LEVEL, vehicle, saved.Dirt);
        Context.Call(SET_INTERIOR_DIRT_LEVEL, vehicle, saved.InteriorDirt);
        Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, saved.Engine);
        Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, saved.Body);
        Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, saved.Tank);
        var known = _menu.Calls.LightGroups() ?? [];
        foreach (var light in saved.Lights)
            if (known.Contains(light.Group)) Context.Call(SET_LIGHTS_STATE, vehicle, light.Group, light.On, 0, 0);
        restore.Failed |= !ApplyGarageHandling(vehicle, saved.Handling);
        return true;
    }

    // Applied to that vehicle only, and undone on reset and unload.
    private bool ApplyGarageHandling(NativeHandle vehicle, HandlingTuning tuning)
    {
        if (tuning == HandlingTuning.Stock) return true;
        _garageHandling.RemoveAll(v => !_menu.Exists(v));
        _garageHandling.Add(vehicle);
        float bonus = tuning.Power - 1 - Math.Max(0, tuning.TopSpeed * .01f);
        bonus = tuning.Power >= 1 ? Math.Max(0, bonus) : Math.Clamp(bonus, -.99f, 4);
        Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, tuning.Drift);
        Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, tuning.TopSpeed);
        Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, bonus);
        return !tuning.HasStance ||
            _menu.Calls.ApplyStance(vehicle, tuning.Stance) is StanceResult.Applied or StanceResult.NoChange;
    }

    private void ResetGarageHandling()
    {
        if (_garageHandling.Count == 0) return;
        foreach (var vehicle in _garageHandling.Where(_menu.Exists))
        {
            Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, false);
            Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, 0f);
            Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, 0f);
        }
        _garageHandling.Clear();
        _menu.Calls.RestoreStance();
    }
}
