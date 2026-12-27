using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.World;

// Zones, road warps, density and area cleanup.
internal sealed partial class WorldArea
{
    private enum ClearMode { Everything, Vehicles, Peds }

    private static readonly float[] ClearRadii = [25, 50, 100, 200];
    private const ulong kClearAreaAllFlagsMask = 0x00000007FF7FDD37;
    private bool _ghostTown, _disableRoads, _keepClear, _spareMission = true, _touchedDensity;
    private bool _boats = true, _trains = true, _cops = true;
    private float _traffic = 1, _parked = 1, _peds = 1, _scenario = 1, _densityCap = 1;
    private int _radius = 2;
    private double _keepClearTimer, _zoneTimer;
    private string _area = "-", _street = "None", _crossing = "None", _road = "-";

    private static float Density(float value) => Clamp(value, 0, 3, 1);

    private void RegisterZones(Page page)
    {
        page.Section("LIVE LOCATION & ROAD TELEMETRY");
        page.Status(() => "Current Area / Region: " + _area);
        page.Status(() => "Current Street Hash: " + _street);
        page.Status(() => "Crossing Road Hash: " + _crossing);
        page.Status(() => "On Road / Speed Limit: " + _road);
        page.Section("ROAD & PATHFIND UTILITIES");
        page.Action("Teleport to Nearest Road",
            "Warps cleanly to the closest vehicle node via PATH::GET_CLOSEST_VEHICLE_NODE_WITH_HEADING.",
            NearestRoad, badge: "ROAD");
        page.Action("Teleport to Safe Sidewalk",
            "Queries PATH::GET_SAFE_COORD_FOR_PED (navmesh within 25m) and warps you to safe ground.",
            SafeSidewalk, badge: "SAFE");
        page.Action("Teleport to Random Nearby Road (500m)",
            "Calls 8-cell PATH::GET_RANDOM_VEHICLE_NODE (+0x18/+0x28 padded 0) and streams you there.",
            RandomRoad, badge: "500m");
        page.Section("MAP ZONE & QUICK POPULATION");
        page.Action("Reset Minimap Zone to WORLD",
            "Calls MAP::_RESET_MINIMAP_CURRENT_ZONE (0xA880E58B7A250B3F -> JOAAT32(\"WORLD\") 0x9099ABE4).", () =>
            {
                if (Context.Call(MAP_RESET_MINIMAP_CURRENT_ZONE).Ok) _menu.Toast("Minimap zone reset to WORLD");
            }, badge: "WORLD");
        page.Toggle("Pausemap Zone Override",
            "Toggles MAP::_SET_PAUSEMAP_ZONE_OVERRIDE_ACTIVE (0x93987664031AED3F).", () => _pauseZone, v =>
            {
                if (!Context.Call(MAP_SET_PAUSEMAP_ZONE_OVERRIDE, v).Ok) return;
                _pauseZone = v;
                _menu.Toast(v ? "Pausemap Zone Override ON" : "Pausemap Zone Override OFF");
            });
        page.Toggle("Ghost Town Mode (0x Traffic & Peds)", "Quick toggle for 0.0x traffic & ped density + ambient sweep.",
            () => _ghostTown, SetGhostTown);
        page.Slider("Traffic Density Multiplier",
            "Ambient vehicle traffic density (0.0x..3.0x; raises persistent cap when > 1.0x).",
            () => _traffic, SetTraffic, 0, 3, .1f, "0.0x");
        page.Slider("Ped Crowd Density Multiplier",
            "Ambient pedestrian density (0.0x..3.0x unclamped via SET_PED_DENSITY_MULTIPLIER_THIS_FRAME).",
            () => _peds, SetPeds, 0, 3, .1f, "0.0x");
    }

    private void SetTraffic(float value)
    {
        _traffic = Density(value);
        if (_traffic > 0) _ghostTown = false;
    }

    private void SetPeds(float value)
    {
        _peds = Density(value);
        if (_peds > 0) _ghostTown = false;
    }

    private void SetCap(float cap)
    {
        if (!Context.Call(SET_VEHICLE_DENSITY_MULTIPLIER_CAP, cap).Ok) return;
        _densityCap = cap;
        _touchedDensity = true;
    }

    private void SetGhostTown(bool value)
    {
        _ghostTown = value;
        if (value)
        {
            SetCap(0);
            Context.Call(CLEAR_AMBIENT_VEHICLE_POPULATION);
            Context.Call(CLEAR_ALL_PED_POPULATION, true, true, true);
            _menu.Toast("Ghost Town Mode ON (0x Traffic & Peds)");
        }
        else
        {
            SetCap(Math.Max(1, Math.Max(_traffic, _parked)));
            _menu.Toast("Ghost Town Mode OFF");
        }
    }

    private void TickZones(double seconds)
    {
        if (!_menu.Open || _menu.CurrentPage != "world_zones" || (_zoneTimer -= seconds) > 0) return;
        _zoneTimer = .5;
        var ped = _menu.Player();
        if (!_menu.Entities.Position(ped, out var position)) return;
        _area = Region(position.X, position.Y);
        var street = new NativeOut<uint>();
        var crossing = new NativeOut<uint>();
        Context.Call(PATH_GET_STREET_NAME_AT_COORD, position, street, crossing);
        _street = street.Value == 0 ? "None" : $"0x{street.Value:X8}";
        _crossing = crossing.Value == 0 ? "None" : $"0x{crossing.Value:X8}";
        bool onRoad = Context.Call(PATH_IS_POINT_ON_ROAD, position).Bool;
        string limit = "N/A";
        var heading = new NativeOut<float>();
        var lanes = new NativeOut<int>();
        var node = Context.Call(PATH_GET_NTH_CLOSEST_NODE_ID_HDG, position, 1, heading, lanes, 1);
        if (node.Ok && node.Int32 != -1 && Context.Call(PATH_IS_VEHICLE_NODE_ID_VALID, node.Int32).Bool)
        {
            float mph = Context.Call(PATH_GET_ROAD_NODE_SPEED_LIMIT, node.Int32, true).Float;
            if (float.IsFinite(mph) && mph >= 0) limit = FormattableString.Invariant($"{mph:0} MPH");
        }
        _road = (onRoad ? "On Road | " : "Off Road | ") + limit;
    }

    // Same sector bounds as upstream leonida_landmarks.hpp.
    private static string Region(float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || x is < -10156 or > 4712 || y is < -8574 or > 10742)
            return "Out of Bounds";
        if ((y <= -4500 && x >= -4500) || (x >= 0 && y is >= -4500 and <= 2500)) return "Vice Beach / Keys";
        if (y < -2200) return "South Coast";
        if (x <= -5600) return "Port Gellhorn";
        return y >= 2400 ? "Leonida Highlands" : "Vice City";
    }

    private void NearestRoad()
    {
        var ped = ReadyPlayer();
        if (!ped.IsValid) return;
        var target = _menu.Entities.MoveTarget(ped);
        if (!_menu.Entities.Position(target, out var position)) return;
        var node = new NativeOut<Vector4>();
        var heading = new NativeOut<float>();
        var found = Context.Call(PATH_GET_CLOSEST_VEH_NODE_HEADING, position, node, heading, 1);
        var point = new Vector3(node.Value.X, node.Value.Y, node.Value.Z);
        if (!found.Bool || !Entities.Finite(point))
        {
            _menu.Toast("No road node found nearby");
            return;
        }
        float angle = float.IsFinite(heading.Value) ? heading.Value : _menu.Entities.Heading(target);
        bool near = point.Z > -100 && Vector2.Distance(new(point.X, point.Y), new(position.X, position.Y)) < 150;
        point.Z = near ? point.Z + .75f : point.Z > -100 ? point.Z + 1 : 100;
        _menu.Waypoint.Start(point, "nearest road", ground: !near, heading: angle);
    }

    private void SafeSidewalk()
    {
        var ped = ReadyPlayer();
        if (!ped.IsValid) return;
        var target = _menu.Entities.MoveTarget(ped);
        if (!_menu.Entities.Position(target, out var position)) return;
        var safe = new NativeOut<Vector4>();
        var found = Context.Call(PATH_GET_SAFE_COORD_FOR_PED, position, true, safe, 16);
        var point = new Vector3(safe.Value.X, safe.Value.Y, safe.Value.Z + .5f);
        if (!found.Bool || !Entities.Finite(point))
        {
            _menu.Toast("No safe ped coord found nearby");
            return;
        }
        _menu.Waypoint.Start(point, "safe sidewalk", ground: false, heading: _menu.Entities.Heading(target));
    }

    private void RandomRoad()
    {
        var ped = ReadyPlayer();
        if (!ped.IsValid) return;
        if (!_menu.Entities.Position(_menu.Entities.MoveTarget(ped), out var position)) return;
        var node = new NativeOut<Vector4>();
        var id = new NativeOut<int>();
        var found = Context.Call(PATH_GET_RANDOM_VEHICLE_NODE, position, 500f, 0UL, true, 0UL, node, id);
        var point = new Vector3(node.Value.X, node.Value.Y, node.Value.Z);
        if (!found.Bool || !Entities.Finite(point))
        {
            _menu.Toast("No random road node found within 500m");
            return;
        }
        point.Z = point.Z > -100 ? point.Z + 1 : 100;
        _menu.Waypoint.Start(point, "random road", ground: true);
    }

    private void RegisterPopulation(Page page)
    {
        page.Section("MODES & QUICK PRESETS");
        page.Toggle("Ghost Town Mode (0x Traffic & Peds)",
            "Per-frame sets 0.0x traffic, random/parked vehicles, and peds + sweeps ambient population.",
            () => _ghostTown, SetGhostTown);
        void Preset(float density, string toast)
        {
            _ghostTown = _disableRoads = false;
            _traffic = _parked = _peds = density;
            _scenario = 1;
            Context.Call(ENABLE_AMBIENT_ROAD_POPULATION);
            SetCap(density);
            if (density > 1) Repopulate();
            _menu.Toast(toast);
        }
        page.Action("Quick Preset: Rush Hour Chaos (3x Traffic & Crowds)",
            "Raises persistent vehicle density cap to 3.0x and maximizes traffic & ped crowds.",
            () => Preset(3, "Preset: Rush Hour Chaos (3x Traffic & Crowds)"));
        page.Action("Quick Preset: Normal Population (1x)",
            "Restores 1.0x traffic & ped density and resets persistent vehicle density cap to 1.0x.",
            () => Preset(1, "Preset: Normal Population (1x)"));
        page.Section("DENSITY MULTIPLIERS");
        page.Slider("Traffic Density Multiplier",
            "Ambient traffic density (0.0x..3.0x). Calls _SET_VEHICLE_DENSITY_MULTIPLIER_CAP when > 1.0x.",
            () => _traffic, SetTraffic, 0, 3, .1f, "0.0x");
        page.Slider("Parked Vehicle Density",
            "Parked vehicle density multiplier (0.0x..3.0x). Raises persistent cap when > 1.0x.",
            () => _parked, v =>
            {
                _parked = Density(v);
                if (_parked > 0) _ghostTown = false;
            }, 0, 3, .1f, "0.0x");
        page.Slider("Ped Crowd Density Multiplier",
            "Ambient ped density (0.0x..3.0x unclamped); scenario ped setter clamped to 0.0x..1.0x.",
            () => _peds, SetPeds, 0, 3, .1f, "0.0x");
        page.Slider("Scenario Ped Density",
            "Sidewalk scenario ped density (0.0x..1.0x; reduction-only vminss in 1.0.2.1).",
            () => _scenario, v => _scenario = Clamp(v, 0, 1, 1), 0, 1, .1f, "0.0x");

        page.Section("AREA CLEANUP");
        page.Choice("Clear Area Radius",
            "Radius around the player for Clear Everything, Clear Vehicles, Clear NPCs / Peds, and Keep Area Clear.",
            ["25 m", "50 m", "100 m", "200 m"], () => _radius, i => _radius = i);
        page.Toggle("Spare Story Mission Entities",
            "Skips story mission characters & vehicles (population type 7) during Clear Area sweeps so missions never break.",
            () => _spareMission, v => _spareMission = v);
        page.Action("Clear Everything (Radius)",
            "Removes non-protected vehicles, peds, fires, and decals within the selected radius. Never deletes player, current/last vehicle, bodyguards, or preserved protagonist.",
            () => ClearArea(ClearMode.Everything, ClearRadii[_radius]));
        page.Action("Clear Vehicles (Radius)",
            "Deletes non-protected vehicles (and their non-protected occupants) within the selected radius. Always spares your current and last vehicle.",
            () => ClearArea(ClearMode.Vehicles, ClearRadii[_radius]));
        page.Action("Clear NPCs / Peds (Radius)",
            "Deletes non-protected pedestrians within the selected radius. Always spares player, preserved protagonist, bodyguards, and passengers in your vehicle.",
            () => ClearArea(ClearMode.Peds, ClearRadii[_radius]));
        page.Toggle("Keep Area Clear",
            "Silently sweeps non-protected vehicles and peds within the selected radius every 1.5s while moving.",
            () => _keepClear, v =>
            {
                _keepClear = v;
                _menu.Toast(v ? "Keep Area Clear ON" : "Keep Area Clear OFF");
            });
        page.Action("Clear Area Around Player (100m)",
            "Clears non-protected vehicles, peds, fires, and decals within 100m via verified 1.0.2.1 pool sweeps + MISC::CLEAR_AREA.",
            () => ClearArea(ClearMode.Everything, 100));
        page.Action("Clear Ambient Traffic Now", "Clears ambient road & vehicle population immediately.", () =>
        {
            Context.Call(CLEAR_AMBIENT_VEHICLE_POPULATION);
            Context.Call(CLEAR_AMBIENT_ROAD_POPULATION);
            _menu.Toast("Ambient traffic cleared");
        });
        page.Action("Clear All Ambient Peds Now", "Clears all ambient pedestrians.", () =>
        {
            if (Context.Call(CLEAR_ALL_PED_POPULATION, true, true, true).Ok) _menu.Toast("Ambient peds cleared");
        });
        page.Action("Instantly Repopulate World", "Refills vehicle and pedestrian population around you.", () =>
        {
            Repopulate();
            _menu.Toast("Repopulating traffic & peds...");
        });
        page.Action("Reset Population Defaults",
            "Restores all density sliders & persistent caps to 1.0x and ambient spawners.", () =>
            {
                ResetPopulation();
                _menu.Toast("Population defaults restored");
            });

        page.Section("AMBIENT SPAWNERS");
        page.Toggle("Disable Road Population", "Disables ambient road traffic.", () => _disableRoads, v =>
        {
            bool ok = v ? Context.Call(DISABLE_AMBIENT_ROAD_POPULATION, true, true).Ok
                : Context.Call(ENABLE_AMBIENT_ROAD_POPULATION).Ok;
            if (!ok) return;
            _disableRoads = v;
            _menu.Toast(v ? "Ambient road population disabled" : "Ambient road population enabled");
        });
        page.Toggle("Random Boats", "Enables or disables ambient boat traffic.", () => _boats, v =>
        {
            if (Context.Call(SET_RANDOM_BOATS, v).Ok) _boats = v;
        });
        page.Toggle("Random Trains", "Enables or disables ambient trains.", () => _trains, v =>
        {
            if (Context.Call(SET_RANDOM_TRAINS, v).Ok) _trains = v;
        });
        page.Toggle("Random Cops", "Enables or disables ambient patrol cops.", () => _cops, v =>
        {
            if (Context.Call(SET_CREATE_RANDOM_COPS, v).Ok) _cops = v;
        });
    }

    private void Repopulate()
    {
        Context.Call(INSTANTLY_FILL_VEHICLE_POPULATION);
        Context.Call(INSTANTLY_FILL_PED_POPULATION);
    }

    private void ResetPopulation()
    {
        _ghostTown = _disableRoads = false;
        _boats = _trains = _cops = true;
        _traffic = _parked = _peds = _scenario = 1;
        SetCap(1);
        Context.Call(ENABLE_AMBIENT_ROAD_POPULATION);
        Context.Call(SET_RANDOM_BOATS, true);
        Context.Call(SET_RANDOM_TRAINS, true);
        Context.Call(SET_CREATE_RANDOM_COPS, true);
        _touchedDensity = false;
    }

    private void RestorePopulation()
    {
        _keepClear = false;
        if (_touchedDensity || _disableRoads || !_boats || !_trains || !_cops) ResetPopulation();
    }

    private void TickPopulation(double seconds)
    {
        if (!_keepClear) _keepClearTimer = 0;
        else if ((_keepClearTimer += seconds) >= 1.5)
        {
            _keepClearTimer = 0;
            ClearArea(ClearMode.Everything, ClearRadii[_radius], silent: true);
        }
        if (_ghostTown)
        {
            if (_densityCap != 0) SetCap(0);
            foreach (ulong native in (ulong[])
            [
                SET_VEHICLE_DENSITY_MULT_FRAME, SET_RANDOM_VEH_DENSITY_MULT_FRAME, SET_PARKED_VEH_DENSITY_MULT_FRAME,
                SET_VEHICLE_DENSITY_ON_ROADS_FRAME, SET_PED_DENSITY_MULT_FRAME, SET_SCENARIO_PED_DENSITY_FRAME,
                SET_WANDERING_PED_DENSITY_FRAME
            ])
                Context.Call(native, 0f);
            return;
        }
        float cap = Math.Max(1, Math.Max(_traffic, _parked));
        if (cap > 1.0001f || Math.Abs(cap - _densityCap) > .0001f) SetCap(cap);
        if (Math.Abs(_traffic - 1) > .01f)
        {
            Context.Call(SET_VEHICLE_DENSITY_MULT_FRAME, _traffic);
            Context.Call(SET_RANDOM_VEH_DENSITY_MULT_FRAME, _traffic);
            Context.Call(SET_VEHICLE_DENSITY_ON_ROADS_FRAME, _traffic);
        }
        if (Math.Abs(_parked - 1) > .01f || (_traffic > 1.01f && _parked < _traffic - .01f))
            Context.Call(SET_PARKED_VEH_DENSITY_MULT_FRAME, _parked);
        if (Math.Abs(_peds - 1) > .01f)
        {
            Context.Call(SET_PED_DENSITY_MULT_FRAME, _peds);
            Context.Call(SET_SCENARIO_PED_DENSITY_FRAME, Math.Clamp(Math.Min(_peds, _scenario), 0, 1));
            if (_peds < .99f) Context.Call(SET_WANDERING_PED_DENSITY_FRAME, _peds);
        }
        else if (Math.Abs(_scenario - 1) > .01f)
            Context.Call(SET_SCENARIO_PED_DENSITY_FRAME, _scenario);
    }

    private void ClearArea(ClearMode mode, float radius, bool silent = false)
    {
        var ped = _menu.Player();
        if (!ped.IsValid || !_menu.Entities.Position(ped, out var center)) return;
        var own = _menu.Entities.Vehicle(ped);
        var last = Context.Call(GET_PLAYERS_LAST_VEHICLE).Handle;
        var vehicles = _menu.Nearby.Vehicles(ped, center, radius, 256).Select(e => e.Handle).ToList();
        HashSet<NativeHandle> peds = mode == ClearMode.Vehicles ? []
            : _menu.Nearby.Peds(ped, center, radius, 256).Select(e => e.Handle).ToHashSet();

        List<NativeHandle> Occupants(NativeHandle vehicle) => Enumerable.Range(-1, 4)
            .Select(seat => Context.Call(GET_PED_IN_VEHICLE_SEAT, vehicle, seat).Handle)
            .Where(_menu.Exists).ToList();
        bool Mission(NativeHandle entity) => _spareMission && Context.Call(GET_ENTITY_POPULATION_TYPE, entity).UInt32 == 7;
        var ownOccupants = own.IsValid ? Occupants(own) : [];
        // The story protagonist Model Changer set aside is needed again before saving.
        var preserved = Wardrobe.ModelMorph.Original(_menu);
        bool Protected(NativeHandle p) => p == ped || p == preserved || Context.Call(IS_PED_A_PLAYER, p).Bool ||
            ownOccupants.Contains(p) || Mission(p) ||
            Npcs.Bodyguards.Tracked(_menu, p);

        var kept = new HashSet<NativeHandle>();
        var keptPeds = new HashSet<NativeHandle>();
        foreach (var vehicle in vehicles)
        {
            if (!_menu.Exists(vehicle)) continue;
            var occupants = Occupants(vehicle);
            if (vehicle != own && vehicle != last && !Mission(vehicle) && !occupants.Exists(Protected)) continue;
            kept.Add(vehicle);
            keptPeds.UnionWith(occupants);
        }

        int pedCount = 0, vehicleCount = 0;
        foreach (var target in peds)
            if (!keptPeds.Contains(target) && _menu.Exists(target) && !Protected(target) && _menu.Entities.DeleteNow(target, DELETE_PED))
                pedCount++;
        if (mode != ClearMode.Peds)
            foreach (var vehicle in vehicles)
            {
                if (kept.Contains(vehicle) || !_menu.Exists(vehicle)) continue;
                foreach (var occupant in Occupants(vehicle))
                    if (!Protected(occupant)) _menu.Entities.DeleteNow(occupant, DELETE_PED);
                if (_menu.Entities.DeleteNow(vehicle, DELETE_VEHICLE)) vehicleCount++;
            }

        if (mode == ClearMode.Everything)
        {
            Context.Call(CLEAR_AREA, center, radius, kClearAreaAllFlagsMask);
            Context.Call(CLEAR_AREA_OF_PEDS, center, radius, true, false, 0);
            Context.Call(STOP_FIRE_IN_RANGE, center, radius);
            Context.Call(REMOVE_DECALS_IN_RANGE, center, radius);
        }
        else if (mode == ClearMode.Peds)
            Context.Call(CLEAR_AREA_OF_PEDS, center, radius, true, false, 0);
        if (silent) return;
        _menu.Toast(mode switch
        {
            ClearMode.Vehicles => $"Cleared {radius:0}m: {vehicleCount} vehicle(s)",
            ClearMode.Peds => $"Cleared {radius:0}m: {pedCount} ped(s)",
            _ => $"Cleared {radius:0}m: {pedCount} ped(s), {vehicleCount} vehicle(s)"
        });
    }
}
