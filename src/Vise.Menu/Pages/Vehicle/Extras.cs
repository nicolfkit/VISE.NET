using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

// Sirens, lights and appearance.
internal sealed partial class VehicleArea
{
    private const uint LeftIndicator = 0xE91D4563, RightIndicator = 0xF9C8D7FC;

    private static readonly (uint Hash, string Name, string Help)[] LightGroups =
    [
        (0xC6A2C4F2, "Light Group: Headlights", "Overrides verified Headlights / Low Beams group (0xC6A2C4F2) via _SET_LIGHTS_STATE."),
        (0xE3A0BAC9, "Light Group: High Beams", "Overrides verified Fullbeam / High Beams group (0xE3A0BAC9) via _SET_LIGHTS_STATE."),
        (0x3EDD8F5C, "Light Group: DRL / Parking", "Overrides verified DRL / Parking Lights group (0x3EDD8F5C) via _SET_LIGHTS_STATE."),
        (0x6D5BC0DC, "Light Group: Brake Lights", "Overrides verified Brake Lights group (0x6D5BC0DC) via _SET_LIGHTS_STATE."),
        (LeftIndicator, "Light Group: Left Indicator", "Overrides verified Left Turn Indicator group (0xE91D4563) via _SET_LIGHTS_STATE."),
        (RightIndicator, "Light Group: Right Indicator", "Overrides verified Right Turn Indicator group (0xF9C8D7FC) via _SET_LIGHTS_STATE."),
        (0xBD3F844B, "Light Group: Interior Cabin", "Overrides verified Interior Cabin Light group (0xBD3F844B) via _SET_LIGHTS_STATE."),
        (0x5D24F2B3, "Light Group: Taxi Roof Light", "Overrides verified Taxi Roof Light group (0x5D24F2B3) via _SET_LIGHTS_STATE.")
    ];

    private bool _siren, _sirenMuted, _fullbeam, _leftSignal, _rightSignal;
    private float _interiorIntensity = 1, _dirt, _interiorDirt, _mud, _engineHealth = 1;
    private NativeHandle _lightVehicle, _hazardVehicle;
    private readonly HashSet<uint> _lightOverrides = [];
    private double _hazardTimer;

    private void Headlights(Page page, string label, string help) =>
        page.Choice(label, help, ["Off", "On"], () => _headlights - 1, index =>
        {
            _headlights = index + 1;
            if (_headlights == 1) _fullbeam = false;
            var vehicle = Current();
            if (!vehicle.IsValid) return;
            Context.Call(SET_VEHICLE_FULLBEAM, vehicle, false);
            Context.Call(SET_VEHICLE_LIGHTS, vehicle, _headlights);
        });

    private void Hazards(Page page) =>
        page.Toggle("Hazard Lights",
            "Turns on both indicators: _SET_VEHICLE_ALL_LIGHTS_ON, SET_VEHICLE_INDICATOR_LIGHTS per side, and the left (0xE91D4563) and right (0xF9C8D7FC) groups held on via _SET_LIGHTS_STATE while on. Release All Light Overrides also switches it off. (blinking unconfirmed on 1.0.2.1)",
            () => _hazardVehicle.IsValid, SetHazards);

    private void Indicator(NativeHandle vehicle, bool left, bool on) =>
        Context.Call(SET_VEHICLE_INDICATOR_LIGHTS, vehicle, left, on);

    private void Group(NativeHandle vehicle, uint hash, bool on)
    {
        Context.Call(SET_LIGHTS_STATE, vehicle, hash, on, 0, 0);
        if (!on) Context.Call(SET_LIGHTS_TO_CONTROL_INPUT_STATE, vehicle, hash, false, 0, 0);
    }

    private void SetHazards(bool on)
    {
        var vehicle = Current();
        ReleaseHazards();
        if (!vehicle.IsValid)
        {
            if (on) _menu.Toast("Not in a vehicle");
            return;
        }
        if (!on) return;
        Context.Call(SET_VEHICLE_ALL_LIGHTS_ON, vehicle, true);
        Indicator(vehicle, false, true);
        Indicator(vehicle, true, true);
        Group(vehicle, LeftIndicator, true);
        Group(vehicle, RightIndicator, true);
        (_hazardVehicle, _hazardTimer) = (vehicle, 0);
    }

    // Leaves turn signals and light overrides the player set on their own.
    private void ReleaseHazards()
    {
        var vehicle = _hazardVehicle;
        _hazardVehicle = default;
        if (!_menu.Exists(vehicle)) return;
        Context.Call(SET_VEHICLE_ALL_LIGHTS_ON, vehicle, false);
        Indicator(vehicle, true, _leftSignal);
        Indicator(vehicle, false, _rightSignal);
        foreach (uint hash in (uint[])[LeftIndicator, RightIndicator])
            if (vehicle != _lightVehicle || !_lightOverrides.Contains(hash))
                Group(vehicle, hash, false);
    }

    private void TickHazards(NativeHandle vehicle, double seconds)
    {
        if (!_hazardVehicle.IsValid || vehicle != _hazardVehicle)
        {
            _hazardTimer = 0;
            return;
        }
        if ((_hazardTimer += Math.Min(seconds, .25)) < .5) return;
        _hazardTimer = 0;
        Group(vehicle, LeftIndicator, true);
        Group(vehicle, RightIndicator, true);
    }

    private void RestoreLights()
    {
        ReleaseHazards();
        if (_menu.Exists(_lightVehicle))
            foreach (uint hash in _lightOverrides) Group(_lightVehicle, hash, false);
        _lightOverrides.Clear();
        _lightVehicle = default;
    }

    private void Dirt(Page page, string label, string help, Func<float> get, Action<float> set, ulong native) =>
        page.Slider(label, help, get, v =>
        {
            set(v);
            if (v > .01f) _autoClean = false;
            var vehicle = Current();
            if (vehicle.IsValid) Context.Call(native, vehicle, v);
        }, 0, 1, .05f, "0.00");

    private void RegisterExtras(Page page)
    {
        page.Section("EMERGENCY SIRENS");
        Switch(page, "Emergency Siren", "Toggles emergency vehicle siren via _SET_VEHICLE_SPECIAL_LIGHTS.", () => _siren, v => _siren = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_SPECIAL_LIGHTS, vehicle, v), "Siren ON", "Siren OFF");
        Switch(page, "Mute Siren Audio (Lights Only)",
            "Mutes siren audio while keeping emergency lightbar active via SET_VEHICLE_HAS_MUTED_SIRENS.",
            () => _sirenMuted, v => _sirenMuted = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_HAS_MUTED_SIRENS, vehicle, v), "Siren audio muted", "Siren audio unmuted");
        Act(page, "Inspect Siren Status", "Reads live IS_VEHICLE_SIREN_ON and IS_VEHICLE_SIREN_AUDIO_ON state.", vehicle =>
        {
            bool on = Context.Call(IS_VEHICLE_SIREN_ON, vehicle).Bool;
            bool audio = Context.Call(IS_VEHICLE_SIREN_AUDIO_ON, vehicle).Bool;
            _menu.Toast($"Siren: {(on ? "ON" : "OFF")} | Audio: {(audio ? "PLAYING" : "MUTED/OFF")}");
        });

        page.Section("LIGHTING CONTROLS");
        Headlights(page, "Headlights Mode",
            "Sets headlight mode via SET_VEHICLE_LIGHTS (1=Off, 2=On; 1.0.2.1 rejects >=3 and ignores 0).");
        Switch(page, "High Beams / Fullbeam", "Toggles high-beam headlights via SET_VEHICLE_FULLBEAM.",
            () => _fullbeam, v => _fullbeam = v, (vehicle, v) => Context.Call(SET_VEHICLE_FULLBEAM, vehicle, v));
        Hazards(page);
        Switch(page, "Left Turn Signal", "Toggles left turn indicator via SET_VEHICLE_INDICATOR_LIGHTS.",
            () => _leftSignal, v => _leftSignal = v, (vehicle, v) => Indicator(vehicle, true, v));
        Switch(page, "Right Turn Signal", "Toggles right turn indicator via SET_VEHICLE_INDICATOR_LIGHTS.",
            () => _rightSignal, v => _rightSignal = v, (vehicle, v) => Indicator(vehicle, false, v));
        Switch(page, "Interior Dome Light", "Toggles cabin interior light via SET_VEHICLE_INTERIORLIGHT.",
            () => _interiorLight, v => _interiorLight = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_INTERIOR_LIGHT, vehicle, v));
        page.Slider("Interior Light Intensity",
            "Modulates cabin interior light intensity (0.0 to 5.0) via _SHIFT_VEHICLE_INTERIOR_LIGHT_INTENSITY.",
            () => _interiorIntensity, v =>
            {
                _interiorIntensity = v;
                var vehicle = Current();
                if (vehicle.IsValid) Context.Call(SHIFT_VEHICLE_INTERIOR_LIGHT_INTENSITY, vehicle, v);
            }, 0, 5, .25f, "0.00x");

        page.Section("VERIFIED LIGHT-GROUP OVERRIDES");
        foreach (var (hash, name, help) in LightGroups)
            page.Toggle(name, help, () => _lightOverrides.Contains(hash), v => WithVehicle(vehicle =>
            {
                Group(vehicle, hash, v);
                if (v)
                {
                    if (_lightVehicle != vehicle) _lightOverrides.Clear();
                    _lightVehicle = vehicle;
                    _lightOverrides.Add(hash);
                }
                else _lightOverrides.Remove(hash);
                if (!v && vehicle == _hazardVehicle && hash is LeftIndicator or RightIndicator)
                    _menu.Toast("Hazard Lights still holds this indicator; switch Hazard Lights off to release it");
            }));
        page.Action("Release All Light Overrides",
            "Restores all overridden CVehicleECS_C1C light groups back to vehicle control input, and switches Hazard Lights off.",
            () =>
            {
                bool hazards = _hazardVehicle.IsValid;
                RestoreLights();
                var vehicle = Current();
                if (!vehicle.IsValid)
                {
                    _menu.Toast("Not in a vehicle");
                    return;
                }
                foreach (var group in LightGroups) Group(vehicle, group.Hash, false);
                _menu.Toast(hazards ? "Released all light-group overrides; Hazard Lights off"
                    : "Released all light-group overrides");
            });

        page.Section("LICENSE PLATE (8-CHAR MAX)");
        if (_menu.Calls.Available)
            foreach (string plate in (string[])["VISE", "LEONIDA", "VICE6", "JASON", "LUCIA", "OUTLAW"])
                Act(page, "Set Plate: " + plate, $"Writes the custom 8-char plate '{plate}' to your vehicle.", vehicle =>
                    _menu.Toast(_menu.Calls.SetPlate(vehicle, plate) is { } applied ? "License plate set to " + applied
                        : "Custom plates are unavailable"), plate);
        Act(page, "Reset License Plate",
            "Regenerates the vehicle's license plate text via _RESET_VEHICLE_NUMBER_PLATE_TEXT (0x03D45840).", vehicle =>
            {
                if (Context.Call(RESET_VEHICLE_NUMBER_PLATE_TEXT, vehicle).Ok) _menu.Toast("License plate reset");
            });

        page.Section("DIRT, ENGINE, NITROUS & DOORS");
        Dirt(page, "Exterior Dirt Level", "Sets exterior dirt level (0.00 spotless to 1.00 max) via SET_VEHICLE_DIRT_LEVEL.",
            () => _dirt, v => _dirt = v, SET_VEHICLE_DIRT_LEVEL);
        Dirt(page, "Interior Dirt Level", "Sets cabin interior dirt level (0.00 spotless to 1.00 max) via _SET_INTERIOR_DIRT_LEVEL.",
            () => _interiorDirt, v => _interiorDirt = v, SET_INTERIOR_DIRT_LEVEL);
        page.Action("Deep Wash (Exterior + Interior)", "Clears exterior and interior dirt, mud and vehicle decals.", () =>
        {
            CleanSliders();
            WithVehicle(vehicle =>
            {
                Clean(vehicle);
                _menu.Toast("Deep washed exterior & interior");
            });
        });
        page.Action("Max Dirt (Exterior + Interior)",
            "Applies maximum normalized dirt (1.0) to exterior & cabin via SET_VEHICLE_DIRT_LEVEL.", () =>
            {
                _dirt = _interiorDirt = 1;
                _autoClean = false;
                WithVehicle(vehicle =>
                {
                    Context.Call(SET_VEHICLE_DIRT_LEVEL, vehicle, 1f);
                    Context.Call(SET_INTERIOR_DIRT_LEVEL, vehicle, 1f);
                    _menu.Toast("Applied max dirt (1.00)");
                });
            });
        page.Slider("Engine Health",
            "Sets normalized engine health (0.00 = destroyed, 1.00 = pristine) via SET_VEHICLE_ENGINE_HEALTH.",
            () => _engineHealth, v =>
            {
                _engineHealth = v;
                var vehicle = Current();
                if (vehicle.IsValid) Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, v);
            }, 0, 1, .05f, "0.00");
        Act(page, "Enable Nitrous Capacity (Any Vehicle)",
            "Overrides nitrous tank capacity via _OVERRIDE_NITROUS_CAPACITY and fills to 100%.", vehicle =>
            {
                Context.Call(OVERRIDE_NITROUS_CAPACITY, vehicle, 100f);
                Context.Call(SET_NITROUS_LEVEL, vehicle, 1f);
                _menu.Toast(Context.Call(HAS_NITROUS, vehicle).Bool
                    ? "Nitrous capacity enabled & filled (100%)" : "Nitrous capacity override sent");
            });
        Act(page, "Inspect Fuel & Nitrous", "Reads live CVehicleECS_C12 fuel capacity/level and nitrous status.", vehicle =>
        {
            var capacity = new NativeOut<float>();
            var level = new NativeOut<float>();
            Context.Call(GET_VEHICLE_PETROL_CAPACITY_AND_LEVEL, vehicle, capacity, level);
            string nitrous = Context.Call(HAS_NITROUS, vehicle).Bool ? "INSTALLED" : "NONE";
            string state = Context.Call(IS_NITROUS_ACTIVE, vehicle).Bool ? "BOOSTING" : "IDLE";
            _menu.Toast(FormattableString.Invariant($"Fuel: {level.Value:0.0}/{capacity.Value:0.0} | Nitrous: {nitrous} ({state})"));
        });
        Act(page, "Inspect Vehicle Doors (0..5)",
            "Queries GET_NUMBER_OF_VEHICLE_DOORS and _DOES_VEHICLE_HAVE_DOOR / IS_VEHICLE_DOOR_DAMAGED (0..5).", vehicle =>
            {
                int count = Context.Call(GET_NUMBER_OF_VEHICLE_DOORS, vehicle).Int32, present = 0, damaged = 0;
                for (int door = 0; door < 6; door++)
                {
                    if (!Context.Call(DOES_VEHICLE_HAVE_DOOR, vehicle, door).Bool) continue;
                    present++;
                    if (Context.Call(IS_VEHICLE_DOOR_DAMAGED, vehicle, door).Bool) damaged++;
                }
                _menu.Toast($"Doors: {count} total ({present} script slots, {damaged} damaged)");
            });
    }
}
