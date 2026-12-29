using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

// Saved loadouts read and set these through this file.
internal static class VehicleToggles
{
    internal sealed class State(Menu menu)
    {
        internal bool God { get => !menu.Restoring && menu.Settings.VehicleGodMode; set => menu.Settings.VehicleGodMode = value; }
        internal bool Bulletproof, Nitrous;
    }
    private static readonly ConditionalWeakTable<Menu, State> States = [];
    internal static State Of(Menu menu) => States.GetValue(menu, m => new State(m));
}

// Spawning, the garage, stance and plates go through menu.Calls and are hidden without it.
internal sealed partial class VehicleArea : IMenuArea
{
    private const uint NitrousSlot = 0xCF237743, NitrousPart = 0x587B20F4;
    private const float Degenerate = .001f;

    private Menu _menu = null!;
    private ViseContext Context => _menu.Context;
    private VehicleToggles.State _toggles = null!;

    private bool _autoRepair, _noShuffle, _autoClean, _autoFlip, _noGravity, _hornBoost, _autoDrive,
        _rainbow, _invisible, _infiniteFuel, _engineOn = true, _doorsLocked, _handbrake, _burnout, _interiorLight;
    private bool SeatbeltOn => !_menu.Restoring && _menu.Settings.Seatbelt;
    private float _boostSpeed = 70, _topSpeed = 1;
    private int _headlights = 1, _rainbowIndex;

    // What each continuous feature has actually changed, so it can be put back.
    private NativeHandle _godVehicle, _gravityVehicle, _fuelVehicle, _burnoutVehicle, _invisibleVehicle,
        _seatbeltPed, _shufflePed, _nitrousVehicle, _driveVehicle;
    private uint _nitrousOriginal;
    private Vector3 _driveTarget;
    private double _repairTimer, _flipTimer, _burnoutTimer, _rainbowTimer;

    public void Register(Menu menu)
    {
        _menu = menu;
        _toggles = VehicleToggles.Of(menu);
        RegisterSpawner();
        RegisterGarage();
        var page = menu.Root(50, "vehicle", "VEHICLE MENU", "Vehicle Menu",
            "Spawn vehicles, unlock, warp, repair, boost, nitrous, doors.");
        QuickActions(page);
        Protection(page);
        Boost(page);
        Controls(page);
        RegisterMods(menu.Add("veh_mods", "MOD PARTS & COSMETICS (1.0.2.1)"));
        RegisterExtras(menu.Add("veh_extras", "SIRENS, LIGHTS & APPEARANCE"));
        RegisterHandling(menu.Add("veh_handling", "HANDLING & STANCE"));
    }

    private NativeHandle Current() => _menu.Entities.Vehicle(_menu.Player());

    private void WithVehicle(Action<NativeHandle> action)
    {
        var vehicle = Current();
        if (vehicle.IsValid) action(vehicle);
        else _menu.Toast("Not in a vehicle");
    }

    // A row that runs on the current vehicle.
    private void Act(Page page, string label, string help, Action<NativeHandle> run, string badge = "") =>
        page.Action(label, help, () => WithVehicle(run), badge: badge);

    // A switch applied to the current vehicle the moment it changes.
    private void Switch(Page page, string label, string help, Func<bool> get, Action<bool> remember,
        Action<NativeHandle, bool> apply, string on = "", string off = "") =>
        page.Toggle(label, help, get, v =>
        {
            remember(v);
            var vehicle = Current();
            if (!vehicle.IsValid) return;
            apply(vehicle, v);
            string message = v ? on : off;
            if (message.Length > 0) _menu.Toast(message);
        });

    private void Feature(Page page, string label, string help, Func<bool> get, Action<bool> set) =>
        page.Toggle(label, help, get, set);

    private void Repair(NativeHandle vehicle)
    {
        Context.Call(SET_VEHICLE_FIXED, vehicle);
        for (int tyre = 0; tyre < 8; tyre++) Context.Call(SET_VEHICLE_TYRE_FIXED, vehicle, tyre);
        Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, 1f);
        Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, 1f);
        Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
    }

    private void Clean(NativeHandle vehicle)
    {
        Context.Call(RESET_ALL_VEHICLE_DIRT, vehicle);
        Context.Call(WASH_DECALS_FROM_VEHICLE, vehicle, 1f);
        Context.Call(REMOVE_DECALS_FROM_VEHICLE, vehicle);
    }

    private void Refill(NativeHandle vehicle)
    {
        if (!Context.Call(HAS_NITROUS, vehicle).Bool) Context.Call(OVERRIDE_NITROUS_CAPACITY, vehicle, 100f);
        Context.Call(SET_NITROUS_LEVEL, vehicle, 1f);
        Context.Call(SET_PETROL_LEVEL_FRACTION, vehicle, 1f);
        Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
    }

    private void CleanSliders() => _dirt = _interiorDirt = _mud = 0;

    private bool Impulse(NativeHandle vehicle, float add, float cap, float lift = 0)
    {
        var forward = Context.Call(GET_ENTITY_FORWARD_VECTOR, vehicle);
        var velocity = Context.Call(GET_ENTITY_VELOCITY, vehicle, -1);
        if (!forward.Ok || !velocity.Ok || !Entities.Finite(forward.Vector) || !Entities.Finite(velocity.Vector) ||
            forward.Vector.Length() < Degenerate) return false;
        var next = velocity.Vector + Vector3.Normalize(forward.Vector) * add + new Vector3(0, 0, lift);
        float speed = next.Length();
        if (speed > cap && speed > Degenerate)
        {
            next *= cap / speed;
            speed = cap;
        }
        Context.Call(SET_VEHICLE_FORWARD_SPEED, vehicle, speed, false);
        Context.Call(SET_ENTITY_VELOCITY, vehicle, next);
        return true;
    }

    private void QuickActions(Page page)
    {
        page.Section("QUICK ACTIONS");
        Act(page, "Full Pit Stop (Repair + Wash + Refuel + Fix Wheels)",
            "One-click full service: repairs chassis & all 8 tyres, resets wheels, deep-washes dirt/mud, refills fuel & nitrous.",
            vehicle =>
            {
                CleanSliders();
                _engineHealth = 1;
                Repair(vehicle);
                Context.Call(RESET_VEHICLE_WHEELS, vehicle, true);
                Clean(vehicle);
                Refill(vehicle);
                _handlingStale = true;
                _menu.Toast("Full Pit Stop complete (Repaired, Washed, Refueled, Wheels Fixed)");
            }, "COMBO");
        Act(page, "Flip Vehicle Upright",
            "Rights overturned vehicle via 5-cell SET_VEHICLE_ON_GROUND_PROPERLY with heading-safe rotation fallback.",
            vehicle =>
            {
                if (!Context.Call(SET_VEHICLE_ON_GROUND_PROPERLY, vehicle, false, 0, false).Bool)
                    Context.Call(SET_ENTITY_ROTATION, vehicle,
                        new Vector3(0, 0, _menu.Entities.Heading(vehicle)), 2, true);
                _menu.Toast("Vehicle flipped upright");
            });
        Act(page, "Super Boost (Launch)", "Fires a high-impulse forward launch (+45 m/s) along vehicle heading.",
            vehicle =>
            {
                if (Impulse(vehicle, 45, 160, 3.5f)) _menu.Toast("Super Boost launched!");
            }, "LAUNCH");
        Act(page, "Seat Swap (Driver / Passenger)",
            "Swaps cleanly between driver (-1) and front passenger (0) seat via GET_PED_IN_VEHICLE_SEAT + TASK_WARP.",
            vehicle =>
            {
                var ped = _menu.Player();
                int seat = Context.Call(GET_PED_IN_VEHICLE_SEAT, vehicle, -1).Handle == ped ? 0 : -1;
                Context.Call(TASK_WARP_PED_INTO_VEHICLE, ped, vehicle, seat);
                _menu.Toast(seat == -1 ? "Swapped to Driver seat" : "Swapped to Passenger seat");
            }, "SWAP");
        if (_menu.Calls.Available)
            Act(page, "Clone Current Vehicle", "Copy this vehicle beside you using its installed parts, paint, plate and lights.", CloneCurrent, "CLONE");

        page.Section("SPAWNER & GARAGE");
        if (_menu.Calls.Available) SpawnRows(page);
        page.Submenu("Mod Parts (1.0.2.1)",
            "Install or remove binary-verified 1.0.2.1 nitrous boost and vehicle tracker mod items.", "veh_mods");
        page.Submenu("Sirens, Lights & Appearance",
            "Verified 1.0.2.1 sirens, fullbeam/all lights, dirt & interior sliders, engine health, nitrous, plate.",
            "veh_extras");
        page.Submenu("Handling & Stance",
            "Drift mode, engine power/torque, top speed boost, brake strength/bias, slammed suspension, camber, and track width (1.0.2.1).",
            "veh_handling");
        page.Action("Warp Into Nearest Vehicle", "Finds the closest empty vehicle within 75m and warps you into driver seat.",
            WarpNearest);
        Act(page, "Unlock & Clear Hotwire", "Unlocks doors and clears hotwire state on your current vehicle.", vehicle =>
        {
            Unlock(vehicle);
            _menu.Toast("Vehicle unlocked & hotwire cleared");
        });
    }

    private void Unlock(NativeHandle vehicle)
    {
        Context.Call(SET_VEHICLE_DOORS_LOCKED, vehicle, 1);
        Context.Call(SET_VEHICLE_HOTWIRE_A, vehicle, false);
        Context.Call(SET_VEHICLE_HOTWIRE_B, vehicle, false);
    }

    private void WarpNearest()
    {
        var ped = _menu.Player();
        if (!ped.IsValid || !_menu.Entities.Position(ped, out var position))
        {
            _menu.Toast("Local player not ready");
            return;
        }
        foreach (var entry in _menu.Nearby.Vehicles(ped, position, 75, 64))
        {
            if (Enumerable.Range(-1, 16).Any(seat =>
                Context.Call(GET_PED_IN_VEHICLE_SEAT, entry.Handle, seat).Handle.IsValid)) continue;
            Unlock(entry.Handle);
            Context.Call(TASK_WARP_PED_INTO_VEHICLE, ped, entry.Handle, -1);
            Context.Call(SET_VEHICLE_ENGINE_ON, entry.Handle, true, true, false);
            _menu.Toast("Warped into nearest vehicle");
            return;
        }
        _menu.Toast("No empty vehicle within 75m");
    }

    private void Protection(Page page)
    {
        page.Section("PROTECTION & HANDLING");
        Feature(page, "Vehicle God Mode", "Makes your current vehicle invincible.", () => _toggles.God, v => _toggles.God = v);
        Feature(page, "Auto-Repair Vehicle", "Silently repairs chassis, burst tyres, and part health every ~0.5s when damaged.",
            () => _autoRepair, v => _autoRepair = v);
        Feature(page, "Bulletproof Tyres", "Prevents your current vehicle's tyres from bursting.",
            () => _toggles.Bulletproof, v =>
            {
                _toggles.Bulletproof = v;
                if (!v) ReleaseTyres();
            });
        Feature(page, "Seatbelt (No Fly Thru Windscreen)",
            "Prevents flying through windscreen (PCF_DisableExitThroughWindscreen=6) and bike knock-off.",
            () => SeatbeltOn, v => _menu.Settings.Seatbelt = v);
        Feature(page, "Prevent Auto-Shuffle to Driver",
            "Stops passenger from sliding into driver seat (PCF_PreventAutoShuffleToDriversSeat=51).",
            () => _noShuffle, v => _noShuffle = v);
        Feature(page, "Auto-Clean", "Continuously keeps your current vehicle spotless.", () => _autoClean, v =>
        {
            _autoClean = v;
            if (v) CleanSliders();
        });
        Feature(page, "Auto-Flip Upright", "Automatically rights your vehicle when overturned.",
            () => _autoFlip, v => _autoFlip = v);
        Feature(page, "Vehicle No Gravity", "Disables gravity on your current vehicle.", () => _noGravity, v => _noGravity = v);
    }

    private void Boost(Page page)
    {
        page.Section("BOOST & NITROUS");
        Act(page, "Repair & Wash Now", "Repairs chassis, all 8 tyres, engine/body/petrol tank (1.0), and deep-washes dirt.",
            vehicle =>
            {
                CleanSliders();
                _engineHealth = 1;
                Repair(vehicle);
                Clean(vehicle);
                _handlingStale = true;
                _menu.Toast("Vehicle repaired & washed");
            });
        Act(page, "Speed Boost Now", "Adds forward velocity along vehicle heading (capped at Boost Speed).", vehicle =>
        {
            if (Impulse(vehicle, 22, _boostSpeed)) _menu.Toast("Speed boost!");
        });
        Act(page, "Instant Stop Vehicle", "Zeroes vehicle forward speed cleanly via 4-cell SET_VEHICLE_FORWARD_SPEED.",
            vehicle =>
            {
                Context.Call(SET_VEHICLE_FORWARD_SPEED, vehicle, 0f, false);
                Context.Call(SET_ENTITY_VELOCITY, vehicle, Vector3.Zero);
                _menu.Toast("Vehicle stopped");
            });
        page.Slider("Boost Speed Cap", "Maximum velocity for Speed Boost and Horn Boost (30-150 m/s).",
            () => _boostSpeed, v => _boostSpeed = v, 30, 150, 10, "0 m/s");
        Feature(page, "Horn Boost (Hold E)", "Hold Horn (E) while driving with menu closed for smooth forward boost.",
            () => _hornBoost, v => _hornBoost = v);
        Feature(page, "Auto Drive to Waypoint",
            "Drives the current vehicle to the map waypoint (TASK::_TASK_VEHICLE_DRIVE_TO_COORD_2). Set a pin first.",
            () => _autoDrive, v => _autoDrive = v);
        Feature(page, "Rainbow Paint Cycle", "Cycles through verified 1.0.2.1 curated paint presets every ~0.45s while driving.",
            () => _rainbow, v => _rainbow = v);
        Feature(page, "Vehicle Invisibility",
            "Hides your current vehicle via ENTITY::SET_ENTITY_ALPHA and resets cleanly on exit/toggle off.",
            () => _invisible, v => _invisible = v);
        Act(page, "Refill Nitrous & Fuel",
            "Enables nitrous capacity if missing and refills nitrous, all fuel tanks, and petrol tank health to 100%.",
            vehicle =>
            {
                Refill(vehicle);
                _menu.Toast("Nitrous & fuel refilled (100%)");
            });
        Feature(page, "Infinite Nitrous",
            "Ensures nitrous capacity via _OVERRIDE_NITROUS_CAPACITY and keeps level locked at 100%.",
            () => _toggles.Nitrous, v => _toggles.Nitrous = v);
        Feature(page, "Infinite Fuel", "Locks multi-tank fuel minimum fraction at 1.0 via _SET_MIN_PETROL_LEVEL_FRACTION.",
            () => _infiniteFuel, v => _infiniteFuel = v);
        page.Slider("Top Speed Multiplier", "Modifies current vehicle top speed (1.0x to 5.0x).", () => _topSpeed, v =>
        {
            _topSpeed = v;
            _handlingStale = true;
        }, 1, 5, .25f, "0.00x");
    }

    private void Controls(Page page)
    {
        page.Section("DOORS, LIGHTS & CONTROLS");
        Act(page, "Flip Upright Now", "Sets current vehicle upright on the ground via 5-cell SET_VEHICLE_ON_GROUND_PROPERLY.",
            vehicle =>
            {
                Context.Call(SET_VEHICLE_ON_GROUND_PROPERLY, vehicle, false, 0, false);
                _menu.Toast("Vehicle flipped upright");
            });
        Switch(page, "Engine On / Off", "Starts or kills the current vehicle's engine.", () => _engineOn, v => _engineOn = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_ENGINE_ON, vehicle, v, true, false), "Engine ON", "Engine OFF");
        Switch(page, "Lock Doors", "Locks or unlocks doors on your current vehicle.", () => _doorsLocked, v => _doorsLocked = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_DOORS_LOCKED, vehicle, v ? 2 : 1), "Doors locked", "Doors unlocked");
        Act(page, "Open All Doors", "Opens all doors, hood, and trunk on your current vehicle.", vehicle =>
        {
            for (int door = 0; door < 6; door++) Context.Call(SET_VEHICLE_DOOR_OPEN, vehicle, door, false, true);
            _menu.Toast("Opened all doors");
        });
        Act(page, "Close All Doors", "Shuts all doors on your current vehicle.", vehicle =>
        {
            Context.Call(SET_VEHICLE_DOORS_SHUT, vehicle, true);
            _menu.Toast("Closed all doors");
        });
        Headlights(page, "Headlights", "Sets headlight mode via SET_VEHICLE_LIGHTS (1=Off, 2=On).");
        Hazards(page);
        Switch(page, "Interior Light", "Toggles cabin interior dome light.", () => _interiorLight, v => _interiorLight = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_INTERIOR_LIGHT, vehicle, v));
        Switch(page, "Handbrake", "Locks or releases the vehicle handbrake.", () => _handbrake, v => _handbrake = v,
            (vehicle, v) => Context.Call(SET_VEHICLE_HANDBRAKE, vehicle, v));
        Feature(page, "Burnout Mode", "Holds vehicle in continuous tire burnout.", () => _burnout, v => _burnout = v);
        if (_menu.Calls.Available) TagOption(page);
        Act(page, "Delete Current Vehicle", "Removes your current vehicle from the world.", vehicle =>
        {
            var ped = _menu.Player();
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, true);
            RemoveSpawnBlip(vehicle);
            if (_lastSpawned == vehicle) _lastSpawned = default;
            Context.Call(SET_ENTITY_AS_MISSION_ENTITY, vehicle, true, true);
            if (Context.Call(DELETE_ENTITY_DEFERRED, vehicle).Ok) _menu.Toast("Vehicle deleted");
        });
    }

    private void ReleaseTyres()
    {
        var vehicle = Current();
        if (vehicle.IsValid) Context.Call(SET_VEHICLE_TYRES_CAN_BURST, vehicle, true);
    }

    private void Godmode(NativeHandle vehicle, bool on)
    {
        Context.Call(SET_ENTITY_INVINCIBLE, vehicle, on);
        Context.Call(SET_VEHICLE_STRONG, vehicle, on);
        Context.Call(SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED, vehicle, !on);
        Context.Call(SET_VEHICLE_DEFORMATION_DISABLED, vehicle, on);
        Context.Call(SHIELD_VEHICLE_PROOFS, vehicle, !on);
    }

    // Undo on the old target whenever the feature is switched off or the target changes.
    private void Release(ref NativeHandle applied, NativeHandle target, bool on, Action<NativeHandle> undo)
    {
        if (!applied.IsValid || (on && applied == target)) return;
        if (_menu.Exists(applied)) undo(applied);
        applied = default;
    }

    private void Seatbelt(NativeHandle ped, bool on)
    {
        foreach (var (flag, value) in (ReadOnlySpan<(int, bool)>)
            [(6, on), (3, on), (21, !on), (37, !on), (90, on), (125, on)])
            Context.Call(SET_PED_CONFIG_FLAG, ped, flag, value);
        Context.Call(SET_PED_CAN_BE_KNOCKED_OFF_VEHICLE, ped, on ? 1 : 0);
    }

    private void RemoveNitrous(NativeHandle vehicle)
    {
        if (_nitrousOriginal == NitrousPart) return;
        Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, NitrousPart);
        if (_nitrousOriginal is not (0 or uint.MaxValue))
            Context.Call(SET_VEHICLE_MOD_ADD, vehicle, _nitrousOriginal, false);
    }

    private void ReleaseStale(NativeHandle ped, NativeHandle vehicle)
    {
        Release(ref _godVehicle, vehicle, _toggles.God, v => Godmode(v, false));
        Release(ref _gravityVehicle, vehicle, _noGravity, v => Context.Call(SET_VEHICLE_GRAVITY, v, true));
        Release(ref _fuelVehicle, vehicle, _infiniteFuel, v => Context.Call(SET_MIN_PETROL_LEVEL_FRACTION, v, 0f));
        Release(ref _burnoutVehicle, vehicle, _burnout, v => Context.Call(SET_VEHICLE_BURNOUT, v, false));
        Release(ref _invisibleVehicle, vehicle, _invisible, v => Context.Call(RESET_ENTITY_ALPHA, v));
        Release(ref _nitrousVehicle, vehicle, _toggles.Nitrous, RemoveNitrous);
        Release(ref _seatbeltPed, ped, SeatbeltOn, p => Seatbelt(p, false));
        Release(ref _shufflePed, ped, _noShuffle, p => Context.Call(SET_PED_CONFIG_FLAG, p, 51, false));
    }

    private bool AnyContinuous => _toggles.God || _toggles.Bulletproof || _toggles.Nitrous || _autoRepair || SeatbeltOn ||
        _noShuffle || _autoClean || _autoFlip || _noGravity || _hornBoost || _autoDrive || _rainbow || _invisible ||
        _infiniteFuel || _burnout || _godVehicle.IsValid || _gravityVehicle.IsValid || _fuelVehicle.IsValid ||
        _burnoutVehicle.IsValid || _invisibleVehicle.IsValid || _seatbeltPed.IsValid || _shufflePed.IsValid ||
        _nitrousVehicle.IsValid || _driveVehicle.IsValid || HandlingActive || _garageTuning.Count > 0 ||
        _hazardVehicle.IsValid;

    public void Tick(double seconds)
    {
        TickSpawner(seconds);
        if (!AnyContinuous) return;
        var ped = _menu.Player();
        var vehicle = _menu.Entities.Vehicle(ped);
        ReleaseStale(ped, vehicle);
        if (!ped.IsValid) return;
        AutoDrive(ped, vehicle);
        if (SeatbeltOn)
        {
            Seatbelt(ped, true);
            _seatbeltPed = ped;
        }
        if (_noShuffle && Context.Call(SET_PED_CONFIG_FLAG, ped, 51, true).Ok) _shufflePed = ped;
        TickHazards(vehicle, seconds);
        ForgetGoneGarageVehicles();
        SelectGarageHandling(vehicle);
        TickHandling(vehicle, seconds);
        if (vehicle.IsValid) TickVehicle(vehicle, seconds);
    }

    private void TickVehicle(NativeHandle vehicle, double seconds)
    {
        bool god = _toggles.God;
        if (god)
        {
            if (_godVehicle != vehicle || Context.Call(GET_ENTITY_CAN_BE_DAMAGED, vehicle).Bool)
            {
                Godmode(vehicle, true);
                Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, 1f);
                Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, 1f);
                Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
            }
            _godVehicle = vehicle;
        }
        if ((_autoRepair || god) && (_repairTimer += seconds) >= .5)
        {
            _repairTimer = 0;
            AutoRepair(vehicle);
        }
        if (_toggles.Bulletproof) Context.Call(SET_VEHICLE_TYRES_CAN_BURST, vehicle, false);
        if (_autoClean) Clean(vehicle);
        if (_autoFlip && (_flipTimer += seconds) >= .35)
        {
            _flipTimer = 0;
            if (!Context.Call(IS_VEHICLE_ON_ALL_WHEELS, vehicle).Bool && Context.Call(GET_ENTITY_SPEED, vehicle).Float < 3)
                Context.Call(SET_VEHICLE_ON_GROUND_PROPERLY, vehicle, false, 0, false);
        }
        if (_noGravity && Context.Call(SET_VEHICLE_GRAVITY, vehicle, false).Ok) _gravityVehicle = vehicle;
        if (_burnout && (_burnoutVehicle != vehicle || (_burnoutTimer += seconds) >= .75))
        {
            _burnoutTimer = 0;
            if (Context.Call(SET_VEHICLE_BURNOUT, vehicle, true).Ok) _burnoutVehicle = vehicle;
        }
        if (_hornBoost && !_menu.Open && !Self.Motion.Of(_menu).Freecam && Context.IsKeyDown('E'))
            Impulse(vehicle, 45 * (float)seconds, _boostSpeed);
        if (!_rainbow) _rainbowTimer = 0;
        else if ((_rainbowTimer += seconds) >= .45)
        {
            _rainbowTimer = 0;
            Paint(vehicle, PaintPresets[_rainbowIndex++ % PaintPresets.Length]);
        }
        if (_invisible && Context.Call(SET_ENTITY_ALPHA, vehicle, 0, false).Ok) _invisibleVehicle = vehicle;
        if (_infiniteFuel)
        {
            Context.Call(SET_MIN_PETROL_LEVEL_FRACTION, vehicle, 1f);
            Context.Call(SET_PETROL_LEVEL_FRACTION, vehicle, 1f);
            _fuelVehicle = vehicle;
        }
        if (_toggles.Nitrous)
        {
            if (!Context.Call(HAS_NITROUS, vehicle).Bool) Context.Call(OVERRIDE_NITROUS_CAPACITY, vehicle, 100f);
            Context.Call(SET_NITROUS_LEVEL, vehicle, 1f);
            if (_nitrousVehicle != vehicle)
            {
                var original = Context.Call(GET_CURRENT_MOD_ITEM_IN_SLOT, vehicle, NitrousSlot);
                if (original.Ok)
                {
                    (_nitrousVehicle, _nitrousOriginal) = (vehicle, original.UInt32);
                    if (_nitrousOriginal != NitrousPart)
                    {
                        if (_nitrousOriginal is not (0 or uint.MaxValue))
                            Context.Call(SET_VEHICLE_MOD_REMOVE, vehicle, _nitrousOriginal);
                        Context.Call(SET_VEHICLE_MOD_ADD, vehicle, NitrousPart, false);
                    }
                }
            }
        }
    }

    private void AutoRepair(NativeHandle vehicle)
    {
        bool damaged = false;
        for (int tyre = 0; tyre < 8; tyre++)
            if (Context.Call(IS_VEHICLE_TYRE_BURST, vehicle, tyre, false).Bool)
            {
                damaged = true;
                Context.Call(SET_VEHICLE_TYRE_FIXED, vehicle, tyre);
            }
        if (!damaged && _autoRepair)
        {
            bool Hurt(ulong native) => Context.Call(native, vehicle).Float is var h && (!float.IsFinite(h) || h < .995f);
            damaged = Hurt(GET_VEHICLE_ENGINE_HEALTH) || Hurt(GET_VEHICLE_BODY_HEALTH) ||
                Hurt(GET_VEHICLE_PETROL_TANK_HEALTH) ||
                Context.Call(GET_VEHICLE_NUM_OF_BROKEN_OFF_PARTS, vehicle).Int32 > 0 ||
                Context.Call(GET_VEHICLE_BODY_DAMAGE_LEVEL, vehicle).Float > .005f ||
                Enumerable.Range(0, 6).Any(door => Context.Call(IS_VEHICLE_DOOR_DAMAGED, vehicle, door).Bool ||
                    Context.Call(IS_VEHICLE_DOOR_BROKEN, vehicle, door).Bool);
        }
        if (!damaged) return;
        Context.Call(SET_VEHICLE_FIXED, vehicle);
        Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, 1f);
        Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, 1f);
        Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
        if (_toggles.God) Godmode(vehicle, true);
        _handlingStale = true;
    }

    private void AutoDrive(NativeHandle ped, NativeHandle vehicle)
    {
        Vector3? waypoint = null;
        if (_autoDrive && vehicle.IsValid && Context.Call(IS_WAYPOINT_ACTIVE).Bool)
        {
            var coords = Context.Call(GET_WAYPOINT_COORDS);
            if (coords.Ok && coords.Count >= 2 && Entities.Finite(coords.Vector)) waypoint = coords.Vector;
        }
        if (waypoint is not { } target)
        {
            if (!_driveVehicle.IsValid) return;
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
            _driveVehicle = default;
            return;
        }
        if (_driveVehicle == vehicle && Vector2.Distance(new(target.X, target.Y), new(_driveTarget.X, _driveTarget.Y)) < 12)
            return;
        // Speed 20 m/s, forward mode, the default wander driving flags, 5 m stop range.
        if (Context.Call(TASK_VEHICLE_DRIVE_TO_COORD_2, vehicle, target, 20f, 0, 0x00104083, 5f, 8f).Ok)
            (_driveVehicle, _driveTarget) = (vehicle, target);
    }

    public void Restore()
    {
        bool tyres = _toggles.Bulletproof;
        _toggles.Bulletproof = _toggles.Nitrous = false;
        _autoRepair = _autoClean = _autoFlip = _hornBoost = _rainbow = false;
        _noShuffle = _noGravity = _invisible = _infiniteFuel = _burnout = _autoDrive = false;
        if (!Context.CanInvokeNatives) return;
        if (tyres) ReleaseTyres();
        var ped = _menu.Player();
        ReleaseStale(ped, default);
        if (_driveVehicle.IsValid && ped.IsValid) Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        _driveVehicle = default;
        RestoreSpawner();
        RestoreLights();
        RestoreHandling();
    }
}
