using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

// Grip, power, top speed, brake assist and stance (ride height, camber, track).
internal sealed partial class VehicleArea
{
    private const ulong BrakeInput = 0x0E83633C, ThrottleInput = 0xEA0151DC;

    private bool _drift, _handlingStale, _reverseSuspended, _brakeAssist, _handbrakePulsed;
    private float _power = 1, _topBoost, _brakeStrength = 1, _brakeBias, _estimatedTop = -1;
    private NativeHandle _handlingVehicle;

    private bool BrakeCustom => Math.Abs(_brakeStrength - 1) >= .02f || Math.Abs(_brakeBias) >= .05f;
    private bool HandlingWanted => _drift || Math.Abs(_power - 1) >= .01f || Math.Abs(_topBoost) >= .1f ||
        BrakeCustom || _topSpeed > 1.01f;
    private bool HandlingActive => HandlingWanted || StanceWanted || _handlingVehicle.IsValid || _stanceVehicle.IsValid;

    private int _frontHeight, _rearHeight, _frontTrack, _rearTrack;
    private float _frontCamber, _rearCamber;
    private Stance CurrentStance => new(_frontHeight, _rearHeight, _frontCamber, _rearCamber, _frontTrack, _rearTrack);
    private bool StanceWanted => _menu.Calls.Available && (HandlingTuning.Stock with { Stance = CurrentStance }).HasStance;
    private NativeHandle _stanceVehicle;
    private StanceResult _stanceResult = StanceResult.NoChange;
    private double _stanceTimer;

    private void SetStance(Stance stance)
    {
        (_frontHeight, _rearHeight, _frontCamber, _rearCamber, _frontTrack, _rearTrack) =
            (stance.FrontHeightMm, stance.RearHeightMm, stance.FrontCamberDeg, stance.RearCamberDeg,
                stance.FrontTrackMm, stance.RearTrackMm);
        _handlingStale = true;
    }

    private void ReleaseStance()
    {
        if (!_stanceVehicle.IsValid) return;
        _menu.Calls.RestoreStance();
        _stanceVehicle = default;
    }

    // Reapplied once a second, since the game rebuilds wheels after damage and repairs.
    private void TickStance(NativeHandle vehicle, bool changed, double seconds)
    {
        // A restored garage vehicle keeps its stance when you get out.
        if (_stanceVehicle != vehicle && _garageTuning.ContainsKey(_stanceVehicle)) _stanceVehicle = default;
        if (_stanceVehicle.IsValid && (_stanceVehicle != vehicle || !StanceWanted)) ReleaseStance();
        if (!vehicle.IsValid || !StanceWanted) return;
        if (!changed && _stanceVehicle == vehicle && (_stanceTimer += seconds) < 1) return;
        _stanceTimer = 0;
        _stanceResult = _menu.Calls.ApplyStance(vehicle, CurrentStance);
        _stanceVehicle = vehicle;
    }

    private string StanceStatus => !StanceWanted ? (_menu.Calls.Capabilities.HasFlag(GameCapabilities.Stance)
        ? "Ready" : "Unavailable") : _stanceResult switch
        {
            StanceResult.Applied => "Applied",
            StanceResult.NoChange => "Synced",
            StanceResult.Unsupported => "Unsupported Build",
            StanceResult.NotFourWheel => "4-Wheel Vehicles Only",
            StanceResult.NativeLoweredYield => "Native Lowered Mode Active",
            StanceResult.VerificationFailed => "Wheel State Changed",
            StanceResult.WriteFailed => "Write Failed",
            _ => "Unavailable"
        };

    private static float PowerBonus(float power, float top)
    {
        float bonus = power - 1 - Math.Max(0, top * .01f);
        return power >= 1 ? Math.Max(0, bonus) : Math.Clamp(bonus, -.99f, 4);
    }

    private void ResetHandling()
    {
        _drift = false;
        _power = _brakeStrength = _topSpeed = 1;
        _topBoost = _brakeBias = 0;
        SetStance(default);
    }

    private void RegisterHandling(Page page)
    {
        page.Section("RESET & DIAGNOSTICS");
        page.Action("Reset Handling & Stance to Stock",
            "Cleanly restores factory grip, power, top speed, brakes, and captured stock wheel height/camber/track baselines.",
            () =>
            {
                // First, as leaving a garage vehicle's tuning brings earlier slider values back.
                ResetGarageHandling();
                ResetHandling();
                var vehicle = Current();
                if (vehicle.IsValid) ReleaseHandling(vehicle);
                ReleaseStance();
                _menu.Toast("Handling reset to stock");
            }, badge: "RESET");
        if (_menu.Calls.Available)
            page.Action("Stance Backend Status",
                "Per-instance wheel rig status. Shared handling data is never changed.",
                () => _menu.Toast("Stance: " + StanceStatus), badge: "STATUS");
        page.Status(() => _menu.Calls.Available ? "Stance: " + StanceStatus : "Stance is unavailable");
        page.Status(() => _estimatedTop > 0
            ? FormattableString.Invariant($"Estimated Top Speed: {_estimatedTop * 3.6f:0} km/h") : "Estimated Top Speed: -");

        page.Section("HANDLING & DRIFT");
        page.Toggle("Drift Mode (Low Grip)",
            "Enables verified 1.0.2.1 SET_VEHICLE_REDUCE_GRIP low-grip physics for smooth tail-out drifting.",
            () => _drift, v =>
            {
                _drift = v;
                _handlingStale = true;
                _menu.Toast(v ? "Drift Mode ON" : "Drift Mode OFF");
            });
        void Tune(string label, string help, Func<float> get, Action<float> set, float min, float max, float step, string format) =>
            page.Slider(label, help, get, v =>
            {
                set(v);
                _handlingStale = true;
            }, min, max, step, format);
        Tune("Power / Torque Multiplier",
            "Scales engine drive torque via SET_VEHICLE_CHEAT_POWER_INCREASE (0.50x to 5.00x; 1.00x = Stock).",
            () => _power, v => _power = v, .5f, 5, .1f, "0.00x");
        Tune("Top Speed Boost (%)", "Adjusts vehicle top speed via MODIFY_VEHICLE_TOP_SPEED (-50% to +100%; 0% = Stock).",
            () => _topBoost, v => _topBoost = v, -50, 100, 5, "+0;-0;0");
        Tune("Brake Strength", "Multiplies braking force while braking (0.50x to 3.00x; 1.00x = Stock).",
            () => _brakeStrength, v => _brakeStrength = v, .5f, 3, .1f, "0.00x");
        Tune("Brake Bias (Rear <-> Front)",
            "Shifts braking feel between rear-biased drift entry (-1.0) and crisp front-biased stopping (+1.0).",
            () => _brakeBias, v => _brakeBias = v, -1, 1, .1f, "+0.00;-0.00;0.00");

        if (_menu.Calls.Available)
        {
            page.Section("STANCE");
            void Millimetres(string label, string help, Func<int> get, Action<int> set, int max, int step) =>
                Tune(label, help, () => get(), v => set((int)v), -120, max, step, "+0;-0;0");
            Millimetres("Suspension Height (All Wheels)",
                "Raises or slams both axles together (-120 mm slammed to +120 mm lifted).",
                () => (_frontHeight + _rearHeight) / 2, v => _frontHeight = _rearHeight = v, 120, 5);
            Millimetres("Front Suspension Height", "Front axle ride height in millimetres.",
                () => _frontHeight, v => _frontHeight = v, 120, 5);
            Millimetres("Rear Suspension Height", "Rear axle ride height in millimetres.",
                () => _rearHeight, v => _rearHeight = v, 120, 5);
            Tune("Front Wheel Camber", "Tilts front wheel tops inward (negative) or outward (positive), in degrees.",
                () => _frontCamber, v => _frontCamber = v, -15, 8, .5f, "+0.0;-0.0;0.0");
            Tune("Rear Wheel Camber", "Tilts rear wheel tops inward (negative) or outward (positive), in degrees.",
                () => _rearCamber, v => _rearCamber = v, -15, 8, .5f, "+0.0;-0.0;0.0");
            Millimetres("Front Track Width", "Widens or narrows the front axle (-120 mm to +200 mm).",
                () => _frontTrack, v => _frontTrack = v, 200, 10);
            Millimetres("Rear Track Width", "Widens or narrows the rear axle (-120 mm to +200 mm).",
                () => _rearTrack, v => _rearTrack = v, 200, 10);
        }

        page.Section("HANDLING PRESETS");
        void Preset(string name, string help, string badge, bool drift, float power, float top, float brake, float bias,
            Stance stance = default) =>
            page.Action("Preset: " + name, help, () =>
            {
                ResetHandling();
                (_drift, _power, _topBoost, _brakeStrength, _brakeBias) = (drift, power, top, brake, bias);
                if (_menu.Calls.Available) SetStance(stance);
                _menu.Toast("Applied handling preset: " + name);
            }, badge: badge);
        Preset("Stock", "Restores factory grip, power, top speed, brakes, ride height, camber, and track width.",
            "STOCK", false, 1, 0, 1, 0);
        Preset("Street Drift", "Low-grip drift tires, +50% torque, rear brake bias, lowered stance, and negative front camber.",
            "DRIFT", true, 1.5f, 20, 1.25f, -.5f, new(-40, -35, -6, -3, 60, 40));
        if (_menu.Calls.Available)
            Preset("Slammed Stance", "Slammed -95 mm drop, aggressive negative camber (-10/-12 deg), and wide flush track.",
                "STANCE", false, 1, 0, 1, 0, new(-95, -95, -10, -12, 80, 100));
        Preset("Track Grip", "High-power circuit setup: 1.75x power, +45% top speed, strong front-biased brakes, subtle stance.",
            "TRACK", false, 1.75f, 45, 1.8f, .25f, new(-30, -25, -2.5f, -1.5f, 40, 40));
        Preset("Drag Rocket", "Maximum launch power (3.5x), +100% top speed ceiling, crouched rear suspension, wide rear track.",
            "DRAG", false, 3.5f, 100, 2, .2f, new(15, -30, 0, 0, 0, 80));
        if (_menu.Calls.Available)
            Preset("Lifted Off-Road", "High clearance (+90 mm lift), wide +100 mm track stance, and 1.4x low-end torque.",
                "LIFT", false, 1.4f, 15, 1.3f, 0, new(90, 90, 0, 0, 100, 100));
    }

    private void StopBraking(NativeHandle vehicle)
    {
        if (_brakeAssist) Context.Call(SET_VEHICLE_BRAKE, vehicle, 0f);
        if (_handbrakePulsed && !_handbrake) Context.Call(SET_VEHICLE_HANDBRAKE, vehicle, false);
        _brakeAssist = _handbrakePulsed = false;
    }

    private void ReleaseHandling(NativeHandle vehicle)
    {
        if (vehicle != _handlingVehicle) return;
        // Getting out of a restored garage vehicle leaves its tuning on it.
        bool keep = _garageTuning.ContainsKey(vehicle) && vehicle != _activeGarage;
        if (_menu.Exists(vehicle))
        {
            StopBraking(vehicle);
        }
        if (!keep && _menu.Exists(vehicle))
        {
            Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, false);
            Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, 0f);
            Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, 0f);
        }
        _handlingVehicle = default;
        _brakeAssist = _handbrakePulsed = _reverseSuspended = false;
        _estimatedTop = -1;
    }

    private void RestoreHandling()
    {
        ReleaseHandling(_handlingVehicle);
        ReleaseStance();
        ResetGarageHandling();
    }

    private float Control(NativeHandle vehicle, ulong input)
    {
        var value = new NativeOut<float>();
        Context.Call(TRY_GET_VEHICLE_CONTROL_INPUT_VALUE, vehicle, input, value);
        return float.IsFinite(value.Value) ? value.Value : 0;
    }

    private void TickHandling(NativeHandle vehicle, double seconds)
    {
        TickStance(vehicle, _handlingStale, seconds);
        if (_handlingVehicle.IsValid && (_handlingVehicle != vehicle || !HandlingWanted))
            ReleaseHandling(_handlingVehicle);
        if (!vehicle.IsValid || !HandlingWanted)
        {
            _handlingStale = false;
            return;
        }

        float power = _power, top = _topBoost;
        if (_topSpeed > 1.01f)
        {
            power = Math.Max(power, _topSpeed);
            top = Math.Max(top, Math.Min((_topSpeed - 1) * 100, 100));
        }
        float bonus = PowerBonus(power, top);
        bool boosted = top > .1f || Math.Abs(bonus) > .0001f;

        float forward = 0, brake = 0, throttle = 0;
        if (boosted || BrakeCustom)
        {
            var speed = Context.Call(GET_ENTITY_SPEED_VECTOR, vehicle, true);
            forward = float.IsFinite(speed.Vector.Y) ? speed.Vector.Y : 0;
            brake = Control(vehicle, BrakeInput);
            throttle = Control(vehicle, ThrottleInput);
        }
        // Boosts are lifted while reversing so they do not fight the reverse gear.
        bool suspended = boosted && (_reverseSuspended
            ? !(forward > .75f || (forward >= -.15f && throttle > .1f && brake < .05f))
            : forward < -.25f || (forward < .6f && (throttle < -.05f || brake > .15f)));

        if (_handlingStale || _handlingVehicle != vehicle || suspended != _reverseSuspended)
        {
            Context.Call(SET_VEHICLE_REDUCE_GRIP, vehicle, _drift);
            Context.Call(MODIFY_VEHICLE_TOP_SPEED, vehicle, suspended ? 0f : top);
            Context.Call(SET_VEHICLE_CHEAT_POWER_INCREASE, vehicle, suspended ? 0f : bonus);
            (_handlingVehicle, _reverseSuspended, _handlingStale) = (vehicle, suspended, false);
            float estimate = Context.Call(GET_VEHICLE_ESTIMATED_MAX_SPEED, vehicle).Float;
            if (!suspended) _estimatedTop = float.IsFinite(estimate) && estimate > 0 ? estimate : -1;
        }
        BrakeAssist(vehicle, forward, brake, throttle, seconds);
    }

    private void BrakeAssist(NativeHandle vehicle, float forward, float brake, float throttle, double seconds)
    {
        float pedal = Math.Clamp(Math.Max(Math.Max(0, brake), Math.Max(0, -throttle)), 0, 1);
        if (!BrakeCustom || forward < 1.5f || pedal < .08f)
        {
            StopBraking(vehicle);
            return;
        }
        float bias = 1 + _brakeBias * .15f;
        Context.Call(SET_VEHICLE_BRAKE, vehicle, Math.Clamp(pedal * _brakeStrength * bias, 0, 3));
        _brakeAssist = true;
        float step = (float)Math.Clamp(seconds, 0, .1);
        if (_brakeStrength > 1.02f && step > 0)
        {
            float scale = Math.Clamp(MathF.Exp(-(_brakeStrength - 1) * bias * pedal * 2.2f * step), .72f, 1);
            var velocity = Context.Call(GET_ENTITY_VELOCITY, vehicle, -1);
            if (scale < .999f && velocity.Ok && Entities.Finite(velocity.Vector))
                Context.Call(SET_ENTITY_VELOCITY, vehicle,
                    new Vector3(velocity.Vector.X * scale, velocity.Vector.Y * scale, velocity.Vector.Z));
        }
        if (_brakeBias <= -.35f && pedal >= .45f && forward >= 8)
        {
            Context.Call(SET_VEHICLE_HANDBRAKE, vehicle, true);
            _handbrakePulsed = true;
        }
        else if (_handbrakePulsed && !_handbrake)
        {
            Context.Call(SET_VEHICLE_HANDBRAKE, vehicle, false);
            _handbrakePulsed = false;
        }
    }
}
