using ViseMenu.Data;
using System.Numerics;
using System.Runtime.CompilerServices;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Vehicle;

internal sealed record SpawnOrder(ulong Model, string Name, string Display)
{
    internal uint Factory { get; init; }
    internal CustomPreset? Custom { get; init; }
    internal GarageVehicle? Garage { get; init; }
    // Beside the current vehicle instead of ahead of the player.
    internal bool Beside { get; init; }
    // A garage copy without its saved tracker parts.
    internal bool StripTrackers { get; init; }
}

// Spawn sequencing: create, fit, unlock, seat, then retire the previous spawn.
internal sealed partial class VehicleArea
{
    private const uint BlipWhite = 0x41DD2EAF;
    private static readonly ConditionalWeakTable<Menu, VehicleArea> Areas = [];

    // Null when the game calls are unavailable.
    internal static VehicleArea? Spawner(Menu menu) =>
        menu.Calls.Available && Areas.TryGetValue(menu, out var area) ? area : null;

    private sealed class PendingSpawn(SpawnOrder order, SpawnJob job, NativeHandle owner)
    {
        internal readonly SpawnOrder Order = order;
        internal readonly SpawnJob Job = job;
        internal readonly NativeHandle Owner = owner;
        internal NativeHandle Vehicle, Previous;
        internal int Wait = -1;
        internal bool Fitted, Seating;
        internal double SeatTime;
        internal GarageRestore? Restore;
        // A clone leaves its source, and the previous spawn, alone.
        internal bool DirectClone => Order.Garage != null && Order.Beside;
        internal bool FromPreset;
    }

    private SpawnStore _spawn = null!;
    private PendingSpawn? _pending;
    private NativeHandle _lastSpawned;
    private string _lastSpawnedModel = "";
    private readonly Dictionary<NativeHandle, int> _spawnBlips = [];
    // Presets this session fitted, for vehicles whose applied preset the game no longer reports.
    private readonly Dictionary<NativeHandle, (ulong Model, uint Preset)> _spawnVersions = [];
    private readonly List<(NativeHandle Vehicle, double Left, bool Trackers, bool Unlock)> _strips = [];

    internal bool SpawnByName(string name, string display, CustomPreset? custom = null, uint factory = 0)
    {
        if (!VehicleModels.ParseSpawn(name, out ulong model, out string modelName, out uint typed))
        {
            _menu.Toast("Enter a vehicle model name or 0x... hash64 (optional :0xPresetHash)");
            return false;
        }
        return BeginSpawn(new(model, modelName, display.Length > 0 ? display : modelName)
        {
            Custom = custom, Factory = factory != 0 ? factory : typed
        });
    }

    private bool BeginSpawn(SpawnOrder order)
    {
        if (!_menu.Calls.Available)
        {
            _menu.Toast("Vehicle spawning is unavailable");
            return false;
        }
        if (_pending != null)
        {
            _menu.Toast("A vehicle spawn is already in progress");
            return false;
        }
        var ped = _menu.Player();
        if (!ped.IsValid || !_menu.Entities.Position(ped, out var position))
        {
            _menu.Toast("Local player not ready");
            return false;
        }
        if (!Context.Call(IS_MODEL_VALID, order.Model).Bool || !Context.Call(IS_MODEL_A_VEHICLE, order.Model).Bool)
        {
            _menu.Toast("Not a vehicle in this build: " + order.Display);
            return false;
        }
        var current = _menu.Entities.Vehicle(ped);
        var anchor = current.IsValid ? current : ped;
        _menu.Entities.Position(anchor, out position);
        float heading = _menu.Entities.Heading(anchor);
        float distance = current.IsValid ? 9 : 6;
        var point = order.Beside
            ? position + new Vector3(MathF.Cos(heading) * 5.5f, MathF.Sin(heading) * 5.5f, .6f)
            : position + new Vector3(-MathF.Sin(heading) * distance, MathF.Cos(heading) * distance, 1);
        Context.Call(REQUEST_COLLISION_AT_COORD, point);
        // A version built on another kit can only be created from its preset.
        bool fromPreset = order.Garage == null && OtherKit(order.Name, order.Factory);
        var job = _menu.Tasks.Spawn(new(EntityKind.Vehicle, fromPreset ? order.Factory : order.Model, point, heading,
            Flags: fromPreset ? SpawnPresetHash : 0));
        if (!job.Pending)
        {
            _menu.Toast("Could not spawn " + order.Display + SpawnProblem(job.State));
            return false;
        }
        _pending = new(order, job, ped) { FromPreset = fromPreset };
        _menu.Toast("Loading " + order.Display + "...");
        return true;
    }

    private string SpawnProblem(SpawnState state) => state switch
    {
        SpawnState.TimedOut => " (timed out)",
        SpawnState.Refused => " (the game refused)",
        _ => _menu.Calls.LastError.Length > 0 ? $" ({_menu.Calls.LastError})" : ""
    };

    private void EndSpawn(string message)
    {
        _pending = null;
        _menu.Toast(message);
        _menu.Refresh();
    }

    private void Delete(NativeHandle vehicle)
    {
        if (!_menu.Exists(vehicle)) return;
        RemoveSpawnBlip(vehicle);
        Context.Call(SET_ENTITY_AS_MISSION_ENTITY, vehicle, true, true);
        Context.Call(DELETE_ENTITY_DEFERRED, vehicle);
    }

    private void AbortSpawn(string message)
    {
        if (_pending is not { } pending) return;
        pending.Job.Dispose();
        // A half built garage vehicle is not worth keeping.
        if (pending.Order.Garage != null && !pending.Seating) Delete(pending.Vehicle);
        EndSpawn(message);
    }

    private void TickSpawner(double seconds)
    {
        TickStrips(seconds);
        if (_pending is not { } pending) return;
        var ped = _menu.Player();
        if (ped != pending.Owner)
        {
            AbortSpawn("Vehicle spawn cancelled (player changed)");
            return;
        }
        var order = pending.Order;
        if (!pending.Vehicle.IsValid)
        {
            if (pending.Job.Pending) return;
            if (pending.Job.State != SpawnState.Complete || !_menu.Exists(pending.Job.Entity))
            {
                EndSpawn("Could not spawn " + order.Display + SpawnProblem(pending.Job.State));
                return;
            }
            pending.Vehicle = pending.Job.Entity;
            Context.Call(SET_ENTITY_AS_MISSION_ENTITY, pending.Vehicle, true, true);
            // The mod kit needs a few ticks before it accepts a preset or tracker removal.
            pending.Wait = order.Factory != 0 || order.Garage != null || (_spawn.Inside && _spawn.Trackers) ? 4 : 0;
            return;
        }
        var vehicle = pending.Vehicle;
        if (!_menu.Exists(vehicle))
        {
            EndSpawn("Vehicle spawn lost: " + order.Display);
            return;
        }
        if (pending.Wait > 0)
        {
            pending.Wait--;
            return;
        }
        if (!pending.Fitted)
        {
            if (!Fit(pending, vehicle)) return;
            pending.Fitted = true;
            // Let the preset settle before the saved parts go on top of it.
            if (pending.Restore != null && order.Factory != 0)
            {
                pending.Wait = 4;
                return;
            }
        }
        if (!pending.Seating)
        {
            if (pending.Restore is { } restore)
            {
                if (!StepGarage(vehicle, restore, seconds)) return;
                if (restore.TrackerBlocked || restore.Unreadable)
                {
                    AbortSpawn(restore.TrackerBlocked ? "Garage copy cancelled: tracker still present"
                        : "Garage copy cancelled: could not verify installed parts");
                    return;
                }
            }
            Finish(pending, ped);
            return;
        }
        pending.SeatTime += seconds;
        if (_menu.Entities.Vehicle(ped) == vehicle)
        {
            RetirePrevious(pending, vehicle);
            EndSpawn(Done("Spawned & entered ", pending));
        }
        else if (pending.SeatTime >= 2) EndSpawn(Done("Spawned ", pending));
    }

    private static string Done(string prefix, PendingSpawn pending)
    {
        string message = prefix + pending.Order.Display;
        if (pending.Restore is not { Failed: true } copy) return message;
        if (copy.Missing.Count > 0 || copy.Extra > 0)
            return message + $" (missing: {copy.Missing.Count}, extra: {copy.Extra})";
        return message + (copy.PresetMismatch ? " (preset or kit not confirmed)" : " (check plate or stance)");
    }

    // Preset, trackers, lock and condition. False when the spawn was abandoned.
    private bool Fit(PendingSpawn pending, NativeHandle vehicle)
    {
        var order = pending.Order;
        if (order.Garage is { } wanted)
        {
            if (Context.Call(GET_ENTITY_MODEL, vehicle).Low != wanted.Model)
            {
                Delete(vehicle);
                EndSpawn("Garage copy cancelled: wrong vehicle model");
                return false;
            }
            // Some plate shaders only accept text at creation. It is checked again after the parts.
            if (wanted.PlateText.Length > 0) _menu.Calls.SetPlate(vehicle, wanted.PlateText);
        }
        if (pending.FromPreset)
        {
            ulong created = Context.Call(GET_ENTITY_MODEL, vehicle).Low;
            if (created != 0 && created != order.Model)
            {
                Delete(vehicle);
                EndSpawn("Vehicle spawn cancelled: wrong vehicle model");
                return false;
            }
        }
        if (order.Factory != 0 && !pending.FromPreset && !ApplyKit(vehicle, order.Factory))
        {
            Delete(vehicle);
            EndSpawn("Could not apply vehicle preset: " + order.Display);
            return false;
        }
        if (order.Garage is { } saved)
        {
            pending.Restore = new(saved, order.StripTrackers);
            if (_spawn.Unlock) Unlock(vehicle);
            return true;
        }
        if (_spawn.Trackers) _menu.Calls.RemoveTrackers(vehicle);
        if (_spawn.Unlock) Unlock(vehicle);
        if (!_spawn.Upgraded) return true;
        if (order.Factory == 0) Repair(vehicle);
        else
        {
            // SET_VEHICLE_FIXED would reset the preset.
            Context.Call(SET_VEHICLE_ENGINE_HEALTH, vehicle, 1f);
            Context.Call(SET_VEHICLE_BODY_HEALTH, vehicle, 1f);
            Context.Call(SET_VEHICLE_PETROL_TANK_HEALTH, vehicle, 1f);
        }
        Context.Call(SET_VEHICLE_TYRE_FIXED, vehicle, 6);
        Context.Call(SET_VEHICLE_TYRE_FIXED, vehicle, 7);
        Context.Call(RESET_VEHICLE_WHEELS, vehicle, true);
        Clean(vehicle);
        Context.Call(SET_VEHICLE_TYRES_CAN_BURST, vehicle, false);
        Refill(vehicle);
        return true;
    }

    private void Finish(PendingSpawn pending, NativeHandle ped)
    {
        var order = pending.Order;
        var vehicle = pending.Vehicle;
        var restore = pending.Restore;
        bool trackers = restore?.StripTrackers ?? _spawn.Trackers;
        // Do not move the player out of the original into a partial copy.
        bool inside = _spawn.Inside && restore is not { Partial: true };
        if (restore != null && trackers) _menu.Calls.RemoveTrackers(vehicle);
        if (_spawn.God)
        {
            Godmode(vehicle, true);
            Context.Call(SET_VEHICLE_TYRES_CAN_BURST, vehicle, false);
        }
        if (order.Custom is { } custom) ApplyCustom(vehicle, custom);
        _lastSpawnedModel = order.Name;
        _spawn.Record(order.Name, order.Display, order.Factory);
        foreach (var gone in _spawnVersions.Keys.Where(v => v == vehicle || !_menu.Exists(v)).ToList())
            _spawnVersions.Remove(gone);
        if (order.Factory != 0) _spawnVersions[vehicle] = (order.Model, order.Factory);
        if (inside)
        {
            Context.Call(TASK_WARP_PED_INTO_VEHICLE, ped, vehicle, -1);
            Context.Call(SET_VEHICLE_ENGINE_ON, vehicle, true, true, false);
        }
        if (_spawn.DeletePrevious && !pending.DirectClone && restore is not { Failed: true })
            pending.Previous = _lastSpawned;
        _lastSpawned = vehicle;
        if (trackers || _spawn.Unlock)
        {
            // The game can fit a tracker or lock the doors shortly after creation.
            _strips.Add((vehicle, 1, trackers, _spawn.Unlock));
            _strips.Add((vehicle, 3, trackers, _spawn.Unlock));
        }
        TagVehicle(vehicle);
        // The warp takes a while. Only retire the old car once the new seat is confirmed.
        if (inside)
        {
            pending.Seating = true;
            return;
        }
        RetirePrevious(pending, _menu.Entities.Vehicle(ped));
        EndSpawn(Done("Spawned ", pending));
    }

    private void RetirePrevious(PendingSpawn pending, NativeHandle current)
    {
        if (pending.Previous.IsValid && pending.Previous != current && pending.Previous != pending.Vehicle)
            Delete(pending.Previous);
    }

    private void TickStrips(double seconds)
    {
        for (int i = _strips.Count - 1; i >= 0; i--)
        {
            var (vehicle, left, trackers, unlock) = _strips[i];
            if ((left -= seconds) > 0)
            {
                _strips[i] = (vehicle, left, trackers, unlock);
                continue;
            }
            _strips.RemoveAt(i);
            if (!_menu.Exists(vehicle)) continue;
            if (trackers) _menu.Calls.RemoveTrackers(vehicle);
            if (unlock) Unlock(vehicle);
        }
    }

    private const uint SpawnPresetHash = 1; // VM_SPAWN_PRESET_HASH

    private static bool OtherKit(string model, uint preset)
    {
        if (preset == 0) return false;
        var entry = Catalogs.FactoryModels.FirstOrDefault(m => m.Model == model);
        for (int i = entry.First; i < entry.First + entry.Count; i++)
            if (Catalogs.FactoryVersions[i].Preset == preset) return (Catalogs.FactoryVersions[i].Flags & 4) != 0;
        return false;
    }

    // Body parts some presets would otherwise strip.
    private bool ApplyKit(NativeHandle vehicle, uint preset)
    {
        uint[] keep = preset switch
        {
            0x526BC3A0 or 0x6459677B =>
                [0xD4F4F125, 0x88201601, 0xF4E59FE4, 0x44FD5428, 0x41158B4C, 0x720D918D, 0xF53E76AD, 0xBE101AAD,
                    0xE2FFD230, 0x004DED54, 0x7633AF9D],
            0x691E2C3B => [0x5CB36189, 0xF4594156],
            _ => []
        };
        var installed = keep.Where(part => Context.Call(IS_MOD_INSTALLED_ON_VEHICLE, vehicle, part).Bool).ToArray();
        if (preset is 0x526BC3A0 or 0x6459677B && !installed.Contains(keep[0])) return false;
        if (!Context.Call(APPLY_VEHICLE_PRESET_BY_HASH, vehicle, preset).Ok) return false;
        foreach (uint part in installed) Context.Call(SET_VEHICLE_MOD_ADD, vehicle, part, false);
        return true;
    }

    private void ApplyCustom(NativeHandle vehicle, CustomPreset preset)
    {
        if (preset.God) Godmode(vehicle, true);
        if (preset.Tyres) Context.Call(SET_VEHICLE_TYRES_CAN_BURST, vehicle, false);
        if (preset.Clean) Clean(vehicle);
        if (preset.Lights is >= 1 and <= 3)
        {
            _headlights = preset.Lights == 1 ? 1 : 2;
            Context.Call(SET_VEHICLE_LIGHTS, vehicle, _headlights);
            if (preset.Lights == 3)
            {
                _fullbeam = true;
                Context.Call(SET_VEHICLE_FULLBEAM, vehicle, true);
            }
        }
        _topSpeed = preset.TopSpeed;
        _handlingStale = true;
        _toggles.Nitrous = preset.Nitrous;
        if (preset.God) _toggles.God = true;
        if (preset.Tyres) _toggles.Bulletproof = true;
    }

    private void TagVehicle(NativeHandle vehicle)
    {
        if (!_spawn.Tag || (_spawnBlips.TryGetValue(vehicle, out int old) && _menu.Blips.Exists(old))) return;
        int blip = _menu.Blips.Add(vehicle);
        if (blip == 0) return;
        Context.Call(BLIP_OVERRIDE_COLOUR, blip, true, BlipWhite);
        Context.Call(SET_BLIP_SCALE, blip, .9f);
        _spawnBlips[vehicle] = blip;
    }

    private void RemoveSpawnBlip(NativeHandle vehicle)
    {
        if (_spawnBlips.Remove(vehicle, out int blip)) _menu.Blips.Remove(blip);
    }

    private void ClearSpawnBlips()
    {
        foreach (int blip in _spawnBlips.Values) _menu.Blips.Remove(blip);
        _spawnBlips.Clear();
    }

    private void RestoreSpawner()
    {
        if (_pending is { } pending)
        {
            pending.Job.Dispose();
            if (pending.Order.Garage != null && !pending.Seating) Delete(pending.Vehicle);
            _pending = null;
        }
        _strips.Clear();
        ClearSpawnBlips();
    }
}
