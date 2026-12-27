using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

// Port of world_chaos_logic.hpp and the chaos_* helpers. Arming is in ChaosWeapons.cs.
internal sealed partial class WorldArea
{
    [Flags]
    private enum Touch { Driver = 1, Chase = 2, Ambush = 4 }

    private const ulong IsPedHuman = 0x566D8862467FF9E2, IsPedInCombat = 0x9959D871B7A60E03,
        TaskCombatPed = 0xF8453B7B0E991B7B, SetDispatchCopsNative = 0x7042B9CCAD69C9EC,
        GetBestPedWeapon = 0x7477751D7B7C1671, IsWeaponLongarm = 0xDCA728E5A6798C28;
    private const uint Unarmed = 0xA2719263;
    private const uint DefaultDriveStyle = 0x00104083, AggressiveDriveStyle = 0x00184200;

    private bool _rageDrivers, _rageDamaged, _longarm;
    private float _trafficSpeed = 1;
    private int _ambush, _wantedFloor, _startingWanted, _copScale, _dispatch;

    private readonly Dictionary<NativeHandle, Touch> _touched = [];
    private bool _wantedLatched, _driveActive;
    private int _wantedRemembered, _wantedForced;
    private int _appliedCop, _appliedDispatch;
    private int? _copIncident, _dispatchIncident;
    private bool _copChase, _copResponse, _copForced, _dispatchChase, _dispatchResponse, _dispatchForced;
    private double _copTimer, _dispatchTimer, _sweepTimer, _ambushTimer;
    private (NativeHandle Ped, bool DoorIk, bool Entry)? _longarmSaved;

    private void RegisterChaos(Page page)
    {
        void Toggle(string label, string help, Func<bool> get, Action<bool> set) =>
            page.Toggle(label, help, get, v =>
            {
                set(v);
                _menu.Toast(label + (v ? " ON" : " OFF"));
            });
        string[] stars = ["Off", "1 Star", "2 Stars", "3 Stars", "4 Stars", "5 Stars", "6 Stars"];
        float[] speeds = [1, 1.5f, 2, 2.5f];
        void SetSpeed(float value)
        {
            _trafficSpeed = Clamp(value, 1, 3, 1);
            _menu.Toast(FormattableString.Invariant($"Traffic speed {_trafficSpeed:0.00}x"));
        }

        page.Section("CHAOS CONTROLS");
        Toggle("Rage Drivers", "Nearby ambient drivers ignore traffic and drive hot. Damaged cars surge forward.",
            () => _rageDrivers, v => _rageDrivers = v);
        ArmToggle(page, "Random Ped Weapons", "Give nearby ambient peds a random verified weapon and make them fight.",
            () => _randomWeapons, v => _randomWeapons = v);
        page.Slider("Traffic Speed Multiplier", "Scale ambient cruise speed and driver aggressiveness. 1.0x stays off.",
            () => _trafficSpeed, SetSpeed, 1, 3, .25f, "0.00x");
        page.Slider("Minimum Wanted Stars", "Hold wanted level at least this many stars. 0 releases the floor.",
            () => _wantedFloor, v =>
            {
                _wantedFloor = Math.Clamp((int)v, 0, 6);
                _menu.Toast(_wantedFloor == 0 ? "Wanted floor off" : $"Wanted floor {_wantedFloor} star{(_wantedFloor > 1 ? "s" : "")}");
            }, 0, 6, 1);
        string[] cops = ["Off", "Steady", "Heavy", "Maximum"];
        page.Choice("Cop Response Scale", "Scale police dispatch and pursuit pressure.", cops, () => _copScale, v =>
        {
            _copScale = v;
            _menu.Toast("Cop response " + cops[v].ToLowerInvariant());
        });
        Toggle("Rage Drivers When Damaged",
            "Damaged AI drivers stop fleeing and chase or ram. Undamaged traffic is left alone.",
            () => _rageDamaged, v => _rageDamaged = v);
        ArmToggle(page, "Arm All Nearby Peds",
            "Rate-limited pass that gives nearby unarmed AI peds one random verified weapon.",
            () => _armNearby, v => _armNearby = v);
        page.Choice("Traffic Speed Preset",
            "Preset ambient cruise scale. Normal (1.0x) stays off. The slider above still fine-tunes.",
            ["Normal (1.0x)", "Fast (1.5x)", "Reckless (2.0x)", "Highway Chaos (2.5x)"],
            () => Math.Max(0, Array.FindIndex(speeds, s => Math.Abs(s - _trafficSpeed) <= .001f)),
            v => SetSpeed(speeds[v]));
        string[] frequencies = ["Off", "Low", "Medium", "High"];
        page.Choice("Gang Ambush Frequency",
            "Periodically push nearby armed or hostile peds into a short fight. Off does no work.",
            frequencies, () => _ambush, v =>
            {
                _ambush = v;
                _menu.Toast("Gang ambush " + frequencies[v].ToLowerInvariant());
            });
        Toggle("Long-Arm Interaction Bypass",
            "Keep door and entry interactions usable while a long arm is in hand. Restores the previous flags when off.",
            () => _longarm, v => _longarm = v);
        page.Choice("Minimum Starting Wanted Level",
            "After a crime raises wanted above 0, lift it to at least this many stars. Clean (0) stays clean.",
            stars, () => _startingWanted, v =>
            {
                _startingWanted = v;
                _menu.Toast(v == 0 ? "Starting wanted off" : $"Starting wanted {v} star{(v > 1 ? "s" : "")}");
            });
        string[] rates = ["Normal", "Fast", "Instant", "Slow", "Disabled"];
        page.Choice("Cop Response / Dispatch Rate",
            "Tune police dispatch speed. Normal leaves the game alone and restores any earlier override.",
            rates, () => _dispatch, v =>
            {
                _dispatch = v;
                _menu.Toast("Dispatch rate " + rates[v].ToLowerInvariant());
            });
    }

    private static bool Sweep(ref double timer, double seconds, double interval = .75)
    {
        if ((timer += Math.Min(seconds, .25)) < interval) return false;
        timer = 0;
        return true;
    }

    private void TickChaos(double seconds)
    {
        bool drive = _rageDrivers || _rageDamaged || _trafficSpeed > 1.001f;
        bool wanted = _wantedFloor > 0 || _wantedLatched;
        if (!drive && !_driveActive && !wanted && _startingWanted == 0 && _copScale == 0 && _appliedCop == 0 &&
            _dispatch == 0 && _appliedDispatch == 0 && !_longarm && _longarmSaved == null && _ambush == 0 &&
            _touched.Count == 0 && !ArmingActive) return;
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        bool never = _menu.Settings.NeverWanted;
        if (wanted) HoldWanted(ped, never);
        if (_startingWanted > 0 && !never && !Context.Call(IS_ENTITY_DEAD, ped).Bool)
        {
            int current = Context.Call(GET_PLAYER_WANTED_LEVEL, ped).Int32;
            if (current > 0 && current < _startingWanted) Context.Call(SET_PLAYER_WANTED_LEVEL, ped, _startingWanted);
        }

        if (_copScale == 0)
        {
            if (_appliedCop != 0) RestoreCop(ped);
        }
        else if (Sweep(ref _copTimer, seconds) || _appliedCop != _copScale) ApplyCop(ped);

        if (_dispatch == 0)
        {
            if (_appliedDispatch != 0) RestoreDispatch(ped);
        }
        else if (Sweep(ref _dispatchTimer, seconds) || _appliedDispatch != _dispatch) ApplyDispatch(ped);

        if (_longarm || _longarmSaved != null) ApplyLongarm(ped);
        if (ArmingActive) TickArming(ped, seconds);
        if (!drive && _driveActive) RestoreDrivers();
        if (_ambush == 0 && _touched.Values.Any(t => t.HasFlag(Touch.Ambush))) RestoreAmbush();
        if (!drive) _sweepTimer = 1;
        else if (Sweep(ref _sweepTimer, seconds)) SweepDrivers(ped);
        double[] intervals = [0, 6, 3, 1.5];
        if (_ambush == 0) _ambushTimer = 6;
        else if (Sweep(ref _ambushTimer, seconds, intervals[_ambush])) SweepAmbush(ped);
    }

    private void HoldWanted(NativeHandle ped, bool never)
    {
        bool alive = !Context.Call(IS_ENTITY_DEAD, ped).Bool;
        if (never || !alive)
        {
            if (never || _wantedFloor == 0) _wantedLatched = false;
            return;
        }
        int current = Math.Clamp(Context.Call(GET_PLAYER_WANTED_LEVEL, ped).Int32, 0, 6);
        if (_wantedFloor == 0)
        {
            // Put the old level back only if nothing else changed it meanwhile.
            if (_wantedLatched && current == _wantedForced)
                Context.Call(SET_PLAYER_WANTED_LEVEL, ped, _wantedRemembered);
            _wantedLatched = false;
        }
        else if (current < _wantedFloor)
        {
            if (!_wantedLatched) (_wantedRemembered, _wantedLatched) = (current, true);
            _wantedForced = _wantedFloor;
            Context.Call(SET_PLAYER_WANTED_LEVEL, ped, _wantedFloor);
        }
    }

    private void ApplyCop(NativeHandle ped)
    {
        float[] difficulty = [.35f, .7f, 1];
        bool chase = _copScale >= 2, response = _copScale >= 3, max = _copScale >= 3;
        Context.Call(SET_WANTED_LEVEL_DIFFICULTY_FOR_PED, ped, difficulty[_copScale - 1]);
        Context.Call(SET_CREATE_RANDOM_COPS, true);
        int incident = Context.Call(GET_WANTED_INCIDENT_FOR_PED, ped, 0, false).Int32;
        _copIncident = incident >= 0 ? incident : null;
        if (_copIncident is int id)
        {
            Context.Call(SET_INCIDENT_DISPATCH_ENABLED, id, true);
            Context.Call(SET_USE_DISPATCH_RESPONSE, id, true);
            if (chase || _copChase) Context.Call(SET_WANTED_CHASE_ENABLED, id, chase);
            if (response || _copResponse) Context.Call(SET_WANTED_DISPATCH_RESPONSE_FLAG, id, response);
            (_copChase, _copResponse) = (chase, response);
            if (max && !_copForced)
            {
                Context.Call(SET_WANTED_FORCE_MAX_RESPONSE, id);
                _copForced = true;
            }
        }
        _appliedCop = _copScale;
    }

    private void RestoreCop(NativeHandle ped)
    {
        if (_appliedCop == 0) return;
        if (ped.IsValid) Context.Call(RESET_WANTED_LEVEL_DIFFICULTY, ped);
        Context.Call(SET_CREATE_RANDOM_COPS, true);
        if (_copIncident is int id)
        {
            Context.Call(SET_INCIDENT_DISPATCH_ENABLED, id, true);
            Context.Call(SET_USE_DISPATCH_RESPONSE, id, true);
            if (_copChase) Context.Call(SET_WANTED_CHASE_ENABLED, id, false);
            if (_copResponse) Context.Call(SET_WANTED_DISPATCH_RESPONSE_FLAG, id, false);
        }
        _appliedCop = 0;
        _copIncident = null;
        _copChase = _copResponse = _copForced = false;
    }

    private void ApplyDispatch(NativeHandle ped)
    {
        // Fast, Instant, Slow, Disabled.
        bool disabled = _dispatch == 4;
        bool chase = _dispatch is 1 or 2, response = _dispatch == 2, max = _dispatch == 2;
        float difficulty = _dispatch switch { 1 => .75f, 2 => 1, 3 => .2f, _ => 0 };
        if (!max) _dispatchForced = false;
        if (disabled) Context.Call(RESET_WANTED_LEVEL_DIFFICULTY, ped);
        else Context.Call(SET_WANTED_LEVEL_DIFFICULTY_FOR_PED, ped, difficulty);
        Context.Call(SET_CREATE_RANDOM_COPS, !disabled);
        int incident = Context.Call(GET_WANTED_INCIDENT_FOR_PED, ped, 0, false).Int32;
        _dispatchIncident = incident >= 0 ? incident : null;
        if (_dispatchIncident is int id)
        {
            Context.Call(SET_INCIDENT_DISPATCH_ENABLED, id, !disabled);
            Context.Call(SET_USE_DISPATCH_RESPONSE, id, !disabled);
            Context.Call(SetDispatchCopsNative, id, !disabled);
            if (chase || _dispatchChase) Context.Call(SET_WANTED_CHASE_ENABLED, id, chase);
            if (response || _dispatchResponse) Context.Call(SET_WANTED_DISPATCH_RESPONSE_FLAG, id, response);
            (_dispatchChase, _dispatchResponse) = (chase, response);
            if (max && !_dispatchForced)
            {
                Context.Call(SET_WANTED_FORCE_MAX_RESPONSE, id);
                _dispatchForced = true;
            }
        }
        _appliedDispatch = _dispatch;
    }

    private void RestoreDispatch(NativeHandle ped)
    {
        if (_appliedDispatch == 0) return;
        if (ped.IsValid) Context.Call(RESET_WANTED_LEVEL_DIFFICULTY, ped);
        Context.Call(SET_CREATE_RANDOM_COPS, true);
        if (_dispatchIncident is int id)
        {
            Context.Call(SET_INCIDENT_DISPATCH_ENABLED, id, true);
            Context.Call(SET_USE_DISPATCH_RESPONSE, id, true);
            Context.Call(SetDispatchCopsNative, id, true);
            if (_dispatchChase) Context.Call(SET_WANTED_CHASE_ENABLED, id, false);
            if (_dispatchResponse) Context.Call(SET_WANTED_DISPATCH_RESPONSE_FLAG, id, false);
        }
        _appliedDispatch = 0;
        _dispatchIncident = null;
        _dispatchChase = _dispatchResponse = _dispatchForced = false;
    }

    private void ApplyLongarm(NativeHandle ped)
    {
        const int DoorArmIk = 13, EntryInterrupt = 44;
        if (_longarmSaved is { } saved && saved.Ped != ped) RestoreLongarm();
        bool holding = false;
        if (_longarm)
        {
            var weapon = new NativeOut<uint>();
            holding = Context.Call(GET_CURRENT_PED_WEAPON, ped, weapon, 0, false).Bool &&
                weapon.Value is not (0 or Unarmed) && Context.Call(IsWeaponLongarm, weapon.Value).Bool;
        }
        if (!holding)
        {
            RestoreLongarm();
            return;
        }
        _longarmSaved ??= (ped, Context.Call(GET_PED_CONFIG_FLAG, ped, DoorArmIk).Bool,
            Context.Call(GET_PED_CONFIG_FLAG, ped, EntryInterrupt).Bool);
        Context.Call(SET_PED_CONFIG_FLAG, ped, DoorArmIk, true);
        Context.Call(SET_PED_CONFIG_FLAG, ped, EntryInterrupt, true);
    }

    private void RestoreLongarm()
    {
        if (_longarmSaved is not { } saved) return;
        if (_menu.Exists(saved.Ped))
        {
            Context.Call(SET_PED_CONFIG_FLAG, saved.Ped, 13, saved.DoorIk);
            Context.Call(SET_PED_CONFIG_FLAG, saved.Ped, 44, saved.Entry);
        }
        _longarmSaved = null;
    }

    private bool Note(NativeHandle ped, Touch flag)
    {
        if (!_touched.TryGetValue(ped, out var flags) && _touched.Count >= 32) return false;
        _touched[ped] = flags | flag;
        return true;
    }

    private void Forget(NativeHandle ped, Touch mask)
    {
        if (!_touched.TryGetValue(ped, out var flags)) return;
        if ((flags & ~mask) == 0) _touched.Remove(ped);
        else _touched[ped] = flags & ~mask;
    }

    private bool Ambient(NativeHandle ped) => !Context.Call(IS_PED_A_PLAYER, ped).Bool &&
        !Context.Call(IS_ENTITY_DEAD, ped).Bool && Context.Call(GET_ENTITY_POPULATION_TYPE, ped).UInt32 != 7;

    private void Calm(NativeHandle driver, Touch flags)
    {
        if (!_menu.Exists(driver)) return;
        if (flags.HasFlag(Touch.Driver))
        {
            Context.Call(SET_DRIVER_AGGRESSIVENESS, driver, .5f);
            Context.Call(SET_DRIVER_ABILITY, driver, .5f);
            Context.Call(SET_DRIVE_TASK_CRUISE_SPEED, driver, 12f);
            Context.Call(SET_DRIVE_TASK_DRIVING_STYLE, driver, DefaultDriveStyle);
        }
        if (flags.HasFlag(Touch.Chase)) Pacify(driver);
    }

    private void Pacify(NativeHandle ped)
    {
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 7, false);
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 8, true);
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 65, true);
        Context.Call(SET_PED_KEEP_TASK, ped, false);
    }

    private void Enrage(NativeHandle ped)
    {
        Context.Call(SET_PED_FLEE_ATTRIBUTES, ped, 0, false);
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 7, true);
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 8, false);
        Context.Call(SET_PED_COMBAT_ATTRIBUTES, ped, 65, false);
    }

    private void SweepDrivers(NativeHandle ped)
    {
        if (!_menu.Entities.Position(ped, out var position)) return;
        var own = _menu.Entities.Vehicle(ped);
        int applied = 0;
        foreach (var entry in _menu.Nearby.Vehicles(ped, position, 300, 24))
        {
            var vehicle = entry.Handle;
            if (applied >= 8) break;
            if (vehicle == own || !_menu.Exists(vehicle)) continue;
            var driver = Context.Call(GET_PED_IN_VEHICLE_SEAT, vehicle, -1).Handle;
            if (driver == ped || !_menu.Exists(driver) || !Ambient(driver)) continue;
            bool damaged = false;
            if (_rageDrivers || _rageDamaged)
            {
                int health = Context.Call(GET_ENTITY_HEALTH, vehicle).Int32;
                int max = Context.Call(GET_ENTITY_MAX_HEALTH, vehicle, false).Int32;
                damaged = max > 0 && health < max;
            }
            bool chase = _rageDamaged && damaged, rage = _rageDrivers || chase;
            bool fast = _trafficSpeed > 1.001f;
            if (!rage && !fast)
            {
                if (_touched.TryGetValue(driver, out var flags))
                {
                    Calm(driver, flags);
                    Forget(driver, Touch.Driver | Touch.Chase);
                }
                continue;
            }
            if (!Note(driver, Touch.Driver)) continue;
            float cruise = Math.Min((rage ? 32 : 15) * _trafficSpeed, 45);
            Context.Call(SET_DRIVER_AGGRESSIVENESS, driver, rage ? 1f : Math.Min(.5f + (_trafficSpeed - 1) * .25f, 1));
            Context.Call(SET_DRIVER_ABILITY, driver, rage ? 1f : .5f);
            Context.Call(SET_DRIVE_TASK_CRUISE_SPEED, driver, cruise);
            Context.Call(SET_DRIVE_TASK_DRIVING_STYLE, driver, rage ? AggressiveDriveStyle : DefaultDriveStyle);
            if (damaged && rage) Context.Call(SET_VEHICLE_FORWARD_SPEED, vehicle, cruise, true);
            if (chase && Note(driver, Touch.Chase))
            {
                Enrage(driver);
                Context.Call(SET_PED_KEEP_TASK, driver, true);
            }
            _driveActive = true;
            applied++;
        }
    }

    private void RestoreDrivers()
    {
        foreach (var (driver, flags) in _touched.ToArray())
        {
            if ((flags & (Touch.Driver | Touch.Chase)) == 0) continue;
            Calm(driver, flags);
            Forget(driver, Touch.Driver | Touch.Chase);
        }
        _driveActive = false;
    }

    private void SweepAmbush(NativeHandle ped)
    {
        if (!_menu.Entities.Position(ped, out var position)) return;
        int[] batches = [0, 1, 2, 4];
        uint own = Context.Call(GET_PED_RELATIONSHIP_GROUP_HASH, ped).UInt32;
        const uint PlayerGroup = 0x6F0783F5, Cop = 0xA49E591C, Military = 0xAD7B8C13, Law = 0x11CA4541,
            Companion = 0x880E50D5, None = 0x252FF97D;
        int applied = 0;
        foreach (var entry in _menu.Nearby.Peds(ped, position, 300, 24))
        {
            var other = entry.Handle;
            if (applied >= batches[_ambush]) break;
            if (other == ped || !_menu.Exists(other) || !Context.Call(IsPedHuman, other).Bool || !Ambient(other)) continue;
            uint relation = Context.Call(GET_PED_RELATIONSHIP_GROUP_HASH, other).UInt32;
            if (relation is PlayerGroup or Companion || (own != 0 && relation == own)) continue;
            // Law groups and anyone already fighting qualify; others need a weapon and a relationship.
            if (relation is not (Cop or Military or Law) && !Context.Call(IsPedInCombat, other, ped).Bool &&
                (relation is 0 or None ||
                 Context.Call(GetBestPedWeapon, other, false, false).UInt32 is 0 or Unarmed)) continue;
            if (!Note(other, Touch.Ambush)) continue;
            Enrage(other);
            Context.Call(SET_PED_COMBAT_ABILITY, other, 2);
            Context.Call(TaskCombatPed, other, ped, 0, 0, 12000, 0);
            Context.Call(SET_PED_KEEP_TASK, other, true);
            applied++;
        }
    }

    private void RestoreAmbush()
    {
        foreach (var (ped, flags) in _touched.ToArray())
        {
            if (!flags.HasFlag(Touch.Ambush)) continue;
            if (_menu.Exists(ped))
            {
                Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
                Pacify(ped);
            }
            Forget(ped, Touch.Ambush);
        }
    }

    private void RestoreChaos()
    {
        var ped = _menu.Player();
        _wantedFloor = 0;
        if (_wantedLatched && ped.IsValid) HoldWanted(ped, false);
        RestoreCop(ped);
        RestoreDispatch(ped);
        RestoreDrivers();
        RestoreAmbush();
        RestoreLongarm();
        RestoreArming();
        _rageDrivers = _rageDamaged = _longarm = false;
        _trafficSpeed = 1;
        _ambush = _startingWanted = _copScale = _dispatch = 0;
        _wantedLatched = false;
        _touched.Clear();
    }
}
