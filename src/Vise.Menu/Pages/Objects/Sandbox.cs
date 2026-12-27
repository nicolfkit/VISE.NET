// VISE 2b9fe256 sandbox_toys.cpp (letilav0, MIT): pages and one-shot actions.
using System.Numerics;
using Vise;
using ViseMenu.Framework;
using ViseMenu.Pages.Npcs;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Objects;

internal sealed partial class Sandbox : IMenuArea
{
    private const int All = 0, PedsOnly = 1, VehiclesOnly = 2;
    private static readonly string[] Affects = ["Peds & Vehicles", "Peds Only", "Vehicles Only"];
    private static readonly string[] Moves = ["Wander Around You", "Follow You", "Stationary"];
    private static readonly string[] Scopes = ["Your Vehicle", "All Around You", "Others Only"];
    private static readonly uint Jolt = ViseContext.Joaat("JOLT_SHAKE");

    private Menu _menu = null!;
    private ViseContext C => _menu.Context;

    private float _waveRadius = 15, _waveStrength = 40, _fieldRadius = 6, _fieldStrength = 12,
        _invertRadius = 30, _invertCeiling = 15, _invertLift = 6,
        _tornadoRadius = 18, _tornadoHeight = 45, _tornadoSpin = 25, _tornadoLift = 12, _tornadoSpeed = 6,
        _holeRadius = 40, _holePull = 20, _holeSwirl = .3f, _holeCore = 3, _punchSpeed = 30, _punchUp = .4f,
        _slamSpeed = 40, _slamRadius = 12, _slamStrength = 50, _ejectSpeed = 35, _quakeStrength = 4, _quakeRadius = 60,
        _lowGravPercent = 25, _chainRadius = 8, _chainDelay = .5f, _meteorRadius = 60, _meteorSafe = 12,
        _meteorRate = 1.5f, _fireSpacing = 2.5f, _fireLifetime = 8, _dashDistance = 12, _gravLift = 4, _gravDuration = 6;
    private int _waveAffect, _fieldAffect, _invertAffect, _tornadoAffect, _tornadoMove, _holeAffect, _lowGravScope;
    private bool _waveBlast, _field, _inverter, _tornado, _tornadoFx = true, _hole, _holeSwallow = true,
        _holeFx = true, _punch, _punchWave, _slamBlast, _ejectSafe = true, _ejectExplode, _quake, _quakeOwn = true,
        _lowGrav, _chain, _meteor, _fire, _ignition, _fireproof = true, _freezeGun, _gravityGun;

    private int ActiveCount => new[]
    {
        _field, _inverter, _tornado, _hole, _punch, _quake, _lowGrav, _chain, _meteor, _fire, _ignition,
        _freezeGun, _gravityGun
    }.Count(on => on);

    public void Register(Menu menu)
    {
        _menu = menu;
        Hub(menu.Add("world_sandbox", "SANDBOX TOYS"));
        Wave(menu.Add("world_sandbox_wave", "SANDBOX: SHOCKWAVE & FORCE FIELD"));
        Tornado(menu.Add("world_sandbox_tornado", "SANDBOX: TORNADO"));
        BlackHole(menu.Add("world_sandbox_blackhole", "SANDBOX: BLACK HOLE"));
        Gravity(menu.Add("world_sandbox_gravity", "SANDBOX: GRAVITY & LAUNCH"));
        Combat(menu.Add("world_sandbox_combat", "SANDBOX: MELEE, SLAM & GUNS"));
        Disasters(menu.Add("world_sandbox_chaos", "SANDBOX: DISASTERS & FIRE"));
    }


    private static void Slide(Page page, string label, string help, Func<float> get, Action<float> set,
        float min, float max, float step, string format) => page.Slider(label, help, get, set, min, max, step, format);

    private void FreezeGun(Page page, string help) => page.Toggle("Freeze Gun", help, () => _freezeGun, v =>
    {
        _freezeGun = v;
        if (v) _gravityGun = false;
    });

    private void GravityGun(Page page, string help) => page.Toggle("Gravity Gun", help, () => _gravityGun, v =>
    {
        _gravityGun = v;
        if (v) _freezeGun = false;
    });

    private void Hub(Page page)
    {
        page.Status(() => ActiveCount > 0 ? $"Sandbox toys: {ActiveCount} ON" : "Sandbox toys: IDLE");
        page.Action("Disable All Sandbox Toys & Clean Up",
            "Turns off every active sandbox toggle, restores gravity, unfreezes entities, and stops all sandbox particle FX.",
            () =>
            {
                Shutdown();
                _menu.Toast("All Sandbox Toys disabled & cleaned up");
            });
        page.Section("QUICK TOGGLES & ACTIONS");
        page.Action("Shockwave", "Throws every nearby ped and vehicle radially away from you.", Shockwave, badge: "FIRE");
        page.Toggle("Force Field", "Continuously repels approaching peds and vehicles.", () => _field, v => _field = v);
        page.Toggle("Gravity Inverter", "Floats nearby peds and vehicles into the air; off restores gravity.",
            () => _inverter, v => _inverter = v);
        page.Toggle("Tornado", "Spawns a swirling funnel with particle FX that lifts and flings nearby entities.",
            () => _tornado, v => _tornado = v);
        page.Toggle("Black Hole", "Opens a gravity singularity where you look that pulls and swallows ambient entities.",
            () => _hole, v => _hole = v);
        page.Toggle("Super Punch", "Melee punches launch peds and vehicles across the street.", () => _punch, v => _punch = v);
        page.Action("Ground Slam", "While airborne or jumping on foot, slams down with a shockwave.", GroundSlam, badge: "SLAM");
        page.Action("Ejector Seat", "Launches you straight up out of your current vehicle.", EjectorSeat, badge: "EJECT");
        page.Action("Dash Forward", "Short forward warp along aim/heading, safely stopped before walls.", Dash, badge: "DASH");
        page.Toggle("Low-Gravity Cars", "Reduces vehicle gravity for moon jumps and hangtime.", () => _lowGrav, v => _lowGrav = v);
        page.Toggle("Earthquake", "Camera jolts, hopping vehicles, and stumbling pedestrians.", () => _quake, v => _quake = v);
        page.Toggle("Meteor Shower", "Random explosions around you outside a safe inner ring.", () => _meteor, v => _meteor = v);
        page.Toggle("Chain Explosions", "Wrecked vehicles trigger nearby vehicles to detonate.", () => _chain, v => _chain = v);
        page.Toggle("Fire Trail", "Leaves burning bonfire flames behind you as you move.", () => _fire, v => _fire = v);
        page.Toggle("Ignition Touch", "Peds you touch or tap with your vehicle catch fire.", () => _ignition, v => _ignition = v);
        FreezeGun(page, "Shoot any ped, vehicle, or prop to freeze/unfreeze it in place.");
        GravityGun(page, "Shoot any ped, vehicle, or prop to float it skyward.");
        page.Section("TOY SETTINGS & CONTROLS");
        page.Submenu("Shockwave & Force Field Settings", "Radius, impulse strength, entity filter, and blast FX.", "world_sandbox_wave");
        page.Submenu("Tornado Settings", "Place at aim, movement mode, funnel size, spin/lift, and PTFX toggle.", "world_sandbox_tornado");
        page.Submenu("Black Hole Settings", "Place at aim, collapse blast, swallow toggle, pull/swirl, and PTFX.", "world_sandbox_blackhole");
        page.Submenu("Gravity, Ejector & Dash Settings", "Gravity Inverter ceiling, Low-Gravity Cars %, Ejector Seat & Dash.", "world_sandbox_gravity");
        page.Submenu("Super Punch, Slam & Guns Settings", "Punch speed/wave, Ground Slam force, Freeze/Gravity Gun controls.", "world_sandbox_combat");
        page.Submenu("Disasters & Fire Settings", "Earthquake, Meteor Shower, Chain Explosions, Fire Trail & Ignition.", "world_sandbox_chaos");
    }

    private void Wave(Page page)
    {
        page.Section("SHOCKWAVE");
        page.Action("Trigger Shockwave Now", "Blasts nearby peds and vehicles radially away from you.", Shockwave, badge: "FIRE");
        Slide(page, "Shockwave Radius", "Reach around player (3-60 m).", () => _waveRadius, v => _waveRadius = v, 3, 60, 1, "0 m");
        Slide(page, "Shockwave Strength", "Mass-scaled impulse strength (5-150).", () => _waveStrength, v => _waveStrength = v, 5, 150, 5, "0");
        page.Choice("Shockwave Affects", "Filter entities pushed by Shockwave.", Affects, () => _waveAffect, v => _waveAffect = v);
        page.Toggle("Shockwave Blast FX", "Triggers a harmless underground explosion for sound and camera shake.",
            () => _waveBlast, v => _waveBlast = v);
        page.Section("FORCE FIELD");
        page.Toggle("Force Field Active", "Continuously repels approaching peds and vehicles (10 Hz).", () => _field, v => _field = v);
        Slide(page, "Force Field Radius", "Repulsion radius (2-30 m).", () => _fieldRadius, v => _fieldRadius = v, 2, 30, .5f, "0.0 m");
        Slide(page, "Force Field Strength", "Impulse per pulse (2-80).", () => _fieldStrength, v => _fieldStrength = v, 2, 80, 1, "0");
        page.Choice("Force Field Affects", "Filter entities pushed by Force Field.", Affects, () => _fieldAffect, v => _fieldAffect = v);
    }

    private void Tornado(Page page)
    {
        page.Toggle("Tornado Active", "Spawns a swirling vortex that lifts and flings nearby entities.", () => _tornado, v => _tornado = v);
        page.Action("Place Tornado Where Looking", "Moves (and enables) the tornado to your camera aim point.", PlaceTornado, badge: "PLACE");
        page.Toggle("Game Particle FX Funnel", "Draws smoke spiral arms and ground dirt downwash using 1.0.2.1 core PTFX.",
            () => _tornadoFx, v => _tornadoFx = v);
        page.Choice("Movement Mode", "How the funnel moves around the map.", Moves, () => _tornadoMove, v => _tornadoMove = v);
        page.Choice("Affects", "Entities swept up by the funnel.", Affects, () => _tornadoAffect, v => _tornadoAffect = v);
        Slide(page, "Funnel Radius", "Base capture radius (5-50 m).", () => _tornadoRadius, v => _tornadoRadius = v, 5, 50, 1, "0 m");
        Slide(page, "Funnel Height", "Height before entities are flung out (10-120 m).", () => _tornadoHeight, v => _tornadoHeight = v, 10, 120, 5, "0 m");
        Slide(page, "Spin Speed", "Tangential swirl speed (5-80 m/s).", () => _tornadoSpin, v => _tornadoSpin = v, 5, 80, 2, "0 m/s");
        Slide(page, "Lift Speed", "Upward vertical speed (2-40 m/s).", () => _tornadoLift, v => _tornadoLift = v, 2, 40, 1, "0 m/s");
        Slide(page, "Travel Speed", "Funnel ground movement speed (0-30 m/s).", () => _tornadoSpeed, v => _tornadoSpeed = v, 0, 30, 1, "0 m/s");
    }

    private void BlackHole(Page page)
    {
        page.Toggle("Black Hole Active", "Opens a gravity singularity that pulls and swallows non-mission entities.", () => _hole, v => _hole = v);
        page.Action("Place Black Hole Where Looking", "Opens or repositions the black hole where your camera aims.", () =>
        {
            _holePlaced = false;
            _hole = true;
            _menu.Toast("Black Hole placed at aim point");
        }, badge: "PLACE");
        page.Action("Collapse Black Hole (Blast)",
            "Closes the black hole in an explosion and flings remaining nearby entities outward.", CollapseHole, badge: "BLAST");
        page.Toggle("Swallow Non-Mission Entities",
            "Deletes ambient peds and vehicles that enter the core (never deletes mission entities).",
            () => _holeSwallow, v => _holeSwallow = v);
        page.Toggle("Game Particle FX & Purple Light", "Draws orbiting smoke/sparks accretion disc and flickering purple core light.",
            () => _holeFx, v => _holeFx = v);
        page.Choice("Affects", "Entities pulled by the Black Hole.", Affects, () => _holeAffect, v => _holeAffect = v);
        Slide(page, "Pull Radius", "Capture reach (10-100 m).", () => _holeRadius, v => _holeRadius = v, 10, 100, 2, "0 m");
        Slide(page, "Pull Strength", "Inward velocity strength (5-80).", () => _holePull, v => _holePull = v, 5, 80, 2, "0");
        Slide(page, "Swirl Factor", "Tangential orbital swirl (0.0-1.5).", () => _holeSwirl, v => _holeSwirl = v, 0, 1.5f, .05f, "0.00");
        Slide(page, "Core Radius", "Event horizon radius (1.5-15 m).", () => _holeCore, v => _holeCore = v, 1.5f, 15, .5f, "0.0 m");
    }

    private void Gravity(Page page)
    {
        page.Section("GRAVITY INVERTER");
        page.Toggle("Gravity Inverter Active", "Floats nearby peds and vehicles up to a ceiling; turning off restores gravity.",
            () => _inverter, v => _inverter = v);
        page.Action("Drop Everything Now", "Immediately restores gravity to all currently floating entities.", () =>
        {
            DropFloaters();
            _menu.Toast("Restored gravity to floating entities");
        });
        Slide(page, "Inverter Radius", "Lift radius around player (5-80 m).", () => _invertRadius, v => _invertRadius = v, 5, 80, 5, "0 m");
        Slide(page, "Float Ceiling", "Height above initial Z (3-80 m).", () => _invertCeiling, v => _invertCeiling = v, 3, 80, 1, "0 m");
        Slide(page, "Lift Speed", "Upward velocity (2-30 m/s).", () => _invertLift, v => _invertLift = v, 2, 30, 1, "0 m/s");
        page.Choice("Inverter Affects", "Filter floating entities.", Affects, () => _invertAffect, v => _invertAffect = v);
        page.Section("LOW-GRAVITY CARS");
        page.Toggle("Low-Gravity Cars Active", "Reduces vehicle gravity to a custom percentage (moon jumps over ramps).",
            () => _lowGrav, v => _lowGrav = v);
        Slide(page, "Vehicle Gravity %", "Fraction of normal 9.8 m/s^2 gravity kept (0-100%).",
            () => _lowGravPercent, v => _lowGravPercent = v, 0, 100, 5, "0'%'");
        page.Choice("Low-Gravity Scope", "Which vehicles receive low gravity.", Scopes, () => _lowGravScope, v => _lowGravScope = v);
        page.Section("EJECTOR SEAT & DASH");
        page.Action("Trigger Ejector Seat", "Launches you straight out of your vehicle roof.", EjectorSeat, badge: "EJECT");
        Slide(page, "Eject Speed", "Upward launch speed (15-100 m/s).", () => _ejectSpeed, v => _ejectSpeed = v, 15, 100, 5, "0 m/s");
        page.Toggle("Eject Safe Landing", "Grants temporary fall invincibility until you touch down.", () => _ejectSafe, v => _ejectSafe = v);
        page.Toggle("Explode Ejected Vehicle", "Detonates your vehicle 0.4 s after ejection.", () => _ejectExplode, v => _ejectExplode = v);
        page.Action("Trigger Dash Forward", "Short warp forward along aim/heading, safely stopped before walls.", Dash, badge: "DASH");
        Slide(page, "Dash Distance", "Forward dash distance (3-40 m).", () => _dashDistance, v => _dashDistance = v, 3, 40, 1, "0 m");
    }

    private void Combat(Page page)
    {
        page.Section("SUPER PUNCH");
        page.Toggle("Super Punch Active", "Melee punches throw targets far across the street (gunshots excluded).", () => _punch, v => _punch = v);
        page.Toggle("Punch Shockwave", "Each landed punch also blasts nearby peds and vehicles away.", () => _punchWave, v => _punchWave = v);
        Slide(page, "Punch Throw Speed", "Launch speed of punched target (10-100 m/s).", () => _punchSpeed, v => _punchSpeed = v, 10, 100, 5, "0 m/s");
        Slide(page, "Punch Upward Lift", "Vertical lift ratio (0.0-1.5).", () => _punchUp, v => _punchUp = v, 0, 1.5f, .05f, "0.00");
        page.Section("GROUND SLAM");
        page.Action("Trigger Ground Slam", "While airborne or jumping on foot, slams straight down with a radial shockwave.", GroundSlam, badge: "SLAM");
        Slide(page, "Slam Fall Speed", "Downward slam speed (15-100 m/s).", () => _slamSpeed, v => _slamSpeed = v, 15, 100, 5, "0 m/s");
        Slide(page, "Slam Radius", "Impact shockwave radius (3-40 m).", () => _slamRadius, v => _slamRadius = v, 3, 40, 1, "0 m");
        Slide(page, "Slam Strength", "Impact throw impulse (10-150).", () => _slamStrength, v => _slamStrength = v, 10, 150, 5, "0");
        page.Toggle("Slam Blast Effect", "Adds an explosion on landing impact.", () => _slamBlast, v => _slamBlast = v);
        page.Section("FREEZE & GRAVITY GUNS");
        FreezeGun(page, "Shooting a ped, vehicle, or prop toggles freezing it in place (even mid-air).");
        GravityGun(page, "Shooting a ped, vehicle, or prop disables its gravity and floats it skyward.");
        Slide(page, "Gravity Gun Lift", "Upward float speed (1-20 m/s).", () => _gravLift, v => _gravLift = v, 1, 20, 1, "0 m/s");
        Slide(page, "Gravity Gun Duration", "Seconds before gravity returns (1-20 s).", () => _gravDuration, v => _gravDuration = v, 1, 20, 1, "0 s");
        page.Action("Unfreeze All Entities", "Releases every entity frozen by the Freeze Gun.", () =>
        {
            Unfreeze();
            _menu.Toast("Unfroze all entities");
        });
    }

    private void Disasters(Page page)
    {
        page.Section("EARTHQUAKE");
        page.Toggle("Earthquake Active", "Jolts the camera, hops nearby vehicles, and knocks pedestrians off their feet.", () => _quake, v => _quake = v);
        Slide(page, "Quake Strength", "Shake & impulse intensity (1-15).", () => _quakeStrength, v => _quakeStrength = v, 1, 15, .5f, "0.0");
        Slide(page, "Quake Radius", "Affected radius (10-150 m).", () => _quakeRadius, v => _quakeRadius = v, 10, 150, 5, "0 m");
        page.Toggle("Shake Own Vehicle", "Applies quake hops to your own vehicle too.", () => _quakeOwn, v => _quakeOwn = v);
        page.Section("METEOR SHOWER & CHAIN EXPLOSIONS");
        page.Toggle("Meteor Shower Active", "Drops random explosions around you outside the safe inner radius.", () => _meteor, v => _meteor = v);
        Slide(page, "Meteor Radius", "Outer ring radius (15-150 m).", () => _meteorRadius, v =>
        {
            _meteorRadius = v;
            _meteorSafe = Math.Min(_meteorSafe, v - 5);
        }, 15, 150, 5, "0 m");
        Slide(page, "Meteor Safe Radius", "Inner safe zone around player (5-60 m).",
            () => _meteorSafe, v => _meteorSafe = Math.Min(v, _meteorRadius - 5), 5, 60, 1, "0 m");
        Slide(page, "Meteor Rate", "Impacts per second (0.2-8.0 /s).", () => _meteorRate, v => _meteorRate = v, .2f, 8, .2f, "0.0 /s");
        page.Toggle("Chain Explosions", "Wrecked vehicles ignite nearby vehicles after a short fuse (never your own).", () => _chain, v => _chain = v);
        Slide(page, "Chain Radius", "Distance for blast propagation (3-30 m).", () => _chainRadius, v => _chainRadius = v, 3, 30, 1, "0 m");
        Slide(page, "Chain Fuse Delay", "Average delay before neighbor explodes (0.1-3.0 s).", () => _chainDelay, v => _chainDelay = v, .1f, 3, .1f, "0.0 s");
        page.Section("FIRE TRAIL & IGNITION TOUCH");
        page.Toggle("Fire Trail Active", "Leaves burning bonfire flames behind you as you sprint or drive.", () => _fire, v => _fire = v);
        page.Action("Extinguish Fire Trail", "Immediately puts out all active fire trail flames.", () =>
        {
            Extinguish();
            _menu.Toast("Extinguished Fire Trail");
        });
        Slide(page, "Fire Spacing", "Distance between trail flames (1.0-10.0 m).", () => _fireSpacing, v => _fireSpacing = v, 1, 10, .5f, "0.0 m");
        Slide(page, "Fire Lifetime", "Seconds each flame burns (2-30 s).", () => _fireLifetime, v => _fireLifetime = v, 2, 30, 1, "0 s");
        page.Toggle("Ignition Touch", "Peds you brush past or tap with your vehicle burst into flames.", () => _ignition, v => _ignition = v);
        page.Toggle("Ignition Keep Player Fireproof", "Automatically extinguishes fire on the player while Ignition Touch is on.",
            () => _fireproof, v => _fireproof = v);
    }

    // Shared game helpers.

    private bool Live(NativeHandle entity) => _menu.Exists(entity);
    private bool Is(ulong native, NativeHandle entity) => C.Call(native, entity).Bool;
    private Vector3 Coords(NativeHandle entity) => C.Call(GET_ENTITY_COORDS, entity, true).Vector;
    private void Gravity(NativeHandle entity, bool on) => C.Call(SET_ENTITY_HAS_GRAVITY, entity, on);
    private void Velocity(NativeHandle entity, Vector3 velocity) => C.Call(SET_ENTITY_VELOCITY, entity, velocity);
    private void Explode(Vector3 at, int type, float scale, bool audible, bool invisible, float shake) =>
        C.Call(ADD_EXPLOSION, at, type, scale, audible, invisible, shake);

    private void Push(NativeHandle entity, Vector3 impulse)
    {
        if (Live(entity) && Entities.Finite(impulse))
            C.Call(APPLY_FORCE_TO_ENTITY, entity, 1, impulse, Vector3.Zero, 0, false, true, true, false, true);
    }

    private static Vector3 Away(Vector3 position, Vector3 center, float radius, float strength, float up)
    {
        var offset = position - center;
        float flat = MathF.Sqrt(offset.X * offset.X + offset.Y * offset.Y);
        var direction = flat < .05f ? Vector2.UnitY : new Vector2(offset.X, offset.Y) / flat;
        float magnitude = Math.Clamp(strength, 0, 300) *
            (1 - .5f * Math.Min(1, offset.Length() / Math.Max(radius, .1f)));
        return new(direction.X * magnitude, direction.Y * magnitude, magnitude * Math.Clamp(up, 0, 2));
    }

    private Vector3 CameraDirection()
    {
        var rotation = C.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector;
        float pitch = float.IsFinite(rotation.X) ? rotation.X : 0, yaw = float.IsFinite(rotation.Z) ? rotation.Z : 0;
        return new(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch));
    }

    private bool Probe(Vector3 from, Vector3 to, int flags, NativeHandle ignore, int options,
        out Vector3 hit, out NativeHandle entity)
    {
        hit = default;
        entity = default;
        int handle = C.Call(START_EXPENSIVE_SYNC_LOS_PROBE, from, to, flags, ignore, options).Int32;
        if (handle == 0) return false;
        var didHit = new NativeOut<int>();
        var position = new NativeOut<Vector4>();
        var normal = new NativeOut<Vector4>();
        var found = new NativeOut<NativeHandle>();
        if (C.Call(GET_SHAPE_TEST_RESULT, handle, didHit, position, normal, found, false).Int32 != 2 || didHit.Value == 0)
            return false;
        hit = new(position.Value.X, position.Value.Y, position.Value.Z);
        entity = found.Value;
        return Entities.Finite(hit);
    }

    private bool LineOfSight(Vector3 from, Vector3 to, NativeHandle ignore, out Vector3 hit) =>
        Probe(from, to, 1 | 2 | 16, ignore, 7, out hit, out _);

    private bool Aim(NativeHandle ped, out Vector3 hit, out NativeHandle entity)
    {
        var camera = C.Call(GET_GAMEPLAY_CAM_COORD).Vector;
        var direction = CameraDirection();
        return Probe(camera + direction * 1.25f, camera + direction * 300, -1, ped, 4, out hit, out entity);
    }

    private bool FloorUnder(Vector3 at, NativeHandle ignore, out float z)
    {
        bool found = LineOfSight(at + new Vector3(0, 0, 2), at - new Vector3(0, 0, 8), ignore, out var hit);
        z = hit.Z;
        return found;
    }

    private float GroundZ(Vector3 at, float fallback)
    {
        var z = new NativeOut<float>();
        var normal = new NativeOut<Vector4>();
        return C.Call(GET_GROUND_Z_AND_NORMAL, at + new Vector3(0, 0, 50), z, normal).Bool &&
            float.IsFinite(z.Value) && Math.Abs(z.Value - fallback) < 60 ? z.Value : fallback;
    }

    private bool Airborne(NativeHandle ped, Vector3 at) =>
        !LineOfSight(at, at - new Vector3(0, 0, 300), ped, out var floor) || at.Z - floor.Z > 1.5f ||
        Is(IS_ENTITY_IN_AIR, ped) || Is(IS_PED_FALLING, ped);

    // Nearby peds and vehicles around a point, excluding the player, their vehicle and bodyguards.
    private List<(NativeHandle Entity, Vector3 Position, float Distance)> Around(NativeHandle ped, Vector3 me,
        Vector3 center, float radius, float below, float above, int affect, bool flat)
    {
        var result = new List<(NativeHandle, Vector3, float)>();
        var own = _menu.Entities.Vehicle(ped);
        float reach = Math.Min(250, Vector3.Distance(me, center) + radius + above);
        var candidates = new List<NativeHandle>();
        if (affect != VehiclesOnly) candidates.AddRange(_menu.Nearby.Peds(ped, me, reach, 64).Select(n => n.Handle));
        if (affect != PedsOnly) candidates.AddRange(_menu.Nearby.Vehicles(ped, me, reach, 64).Select(n => n.Handle));
        foreach (var entity in candidates.Distinct())
        {
            if (!Live(entity) || entity == ped || entity == own || Bodyguards.Tracked(_menu, entity) ||
                !_menu.Entities.Position(entity, out var p)) continue;
            float distance = flat ? Vector2.Distance(new(p.X, p.Y), new(center.X, center.Y)) : Vector3.Distance(p, center);
            if (distance <= radius && (!flat || (p.Z >= center.Z - below && p.Z <= center.Z + above)))
                result.Add((entity, p, distance));
        }
        return result;
    }

    // One-shot actions.

    private void Shockwave()
    {
        var ped = _menu.Player();
        if (!_menu.Entities.Position(ped, out var center)) return;
        var found = Around(ped, center, center, _waveRadius, _waveRadius, _waveRadius, _waveAffect, false);
        foreach (var n in found) Push(n.Entity, Away(n.Position, center, _waveRadius, _waveStrength, .35f));
        if (_waveBlast) Explode(center - new Vector3(0, 0, 6), 2, .5f, true, true, 1);
        _menu.Toast($"Shockwave pushed {found.Count} entities");
    }

    private void PlaceTornado()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        _tornado = true;
        if (Aim(ped, out var hit, out _))
        {
            _tornadoPosition = _tornadoTarget = hit with { Z = GroundZ(hit, hit.Z) };
            _tornadoPlaced = true;
            _menu.Toast("Tornado placed at aim point");
        }
        else
        {
            _tornadoPlaced = false;
            _menu.Toast("Tornado spawned ahead");
        }
    }

    private void CollapseHole()
    {
        if (!_holePlaced)
        {
            _menu.Toast("No active Black Hole to collapse");
            return;
        }
        var center = _holePosition;
        ReleaseCaught(_holeCaught);
        StopEmitters(_holeEmitters);
        _holePlaced = _hole = false;
        Explode(center, 2, 3, true, false, 1.5f);
        var ped = _menu.Player();
        if (_menu.Entities.Position(ped, out var me))
            foreach (var n in Around(ped, me, center, _holeRadius, _holeRadius, _holeRadius, All, false))
                Push(n.Entity, Away(n.Position, center, _holeRadius, 80, .5f));
        _menu.Toast($"Black Hole collapsed ({_swallowed} swallowed)");
        _swallowed = 0;
    }

    private void Invincible(NativeHandle ped, bool on) => C.Call(SET_ENTITY_INVINCIBLE, ped, on);

    // GET_ENTITY_CAN_BE_DAMAGED is false when some other feature (god mode) already made the player invincible.
    private bool ProtectPlayer(NativeHandle ped)
    {
        if (!Is(GET_ENTITY_CAN_BE_DAMAGED, ped)) return false;
        Invincible(ped, true);
        return true;
    }

    private void BeginSlam(NativeHandle ped)
    {
        _slamArmedUntil = 0;
        _slamFrom = _clock;
        _slamSafeUntil = 0;
        if (!_slamInvincible) _slamInvincible = ProtectPlayer(ped);
    }

    private void GroundSlam()
    {
        var ped = _menu.Player();
        if (!_menu.Entities.Position(ped, out var at)) return;
        if (_menu.Entities.Vehicle(ped).IsValid) _menu.Toast("Ground Slam: exit your vehicle first");
        else if (Airborne(ped, at)) BeginSlam(ped);
        else if (Is(IS_PED_JUMPING, ped)) _slamArmedUntil = _clock + 1;
        else _menu.Toast("Ground Slam: jump first");
    }

    private void Collide(NativeHandle a, NativeHandle b, bool off)
    {
        C.Call(SET_ENTITY_NO_COLLISION_ENTITY, a, b, off);
        C.Call(SET_ENTITY_NO_COLLISION_ENTITY, b, a, off);
    }

    private void EjectorSeat()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        var vehicle = _menu.Entities.Vehicle(ped);
        if (!vehicle.IsValid)
        {
            _menu.Toast("Ejector Seat: enter a vehicle first");
            return;
        }
        var seat = Coords(ped);
        Collide(ped, vehicle, true);
        C.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
        C.Call(SET_ENTITY_COORDS_NO_OFFSET, ped, seat, false, false, false, -1f);
        Velocity(ped, new(0, 0, _ejectSpeed * .4f));
        (_ejectVehicle, _ejectFrom) = (vehicle, _clock);
        if (_ejectSafe)
        {
            if (!_ejectInvincible) _ejectInvincible = ProtectPlayer(ped);
            _ejectSafeFrom = _clock;
        }
        if (_ejectExplode) (_blowVehicle, _blowAt) = (vehicle, _clock + .4);
        _menu.Toast("Ejector Seat launched!");
    }

    private void Dash()
    {
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        var vehicle = _menu.Entities.Vehicle(ped);
        var mover = vehicle.IsValid ? vehicle : ped;
        var origin = Coords(mover);
        var direction = mover == ped ? CameraDirection()
            : C.Call(GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS, mover, Vector3.UnitY).Vector - origin;
        direction.Z = 0;
        if (!Entities.Finite(direction) || direction.Length() < .01f) return;
        direction = Vector3.Normalize(direction);
        var from = origin + direction * (mover == ped ? .4f : 2.8f) + new Vector3(0, 0, .3f);
        float distance = _dashDistance;
        if (LineOfSight(from, from + direction * _dashDistance, mover, out var wall))
            distance = Math.Min(distance, Vector2.Distance(new(wall.X, wall.Y), new(from.X, from.Y)) - .6f);
        if (distance < .5f)
        {
            _menu.Toast("Dash: obstacle directly ahead");
            return;
        }
        var destination = origin + direction * distance;
        if (!Is(IS_ENTITY_IN_AIR, mover) && FloorUnder(origin, mover, out float here) &&
            FloorUnder(destination, mover, out float there))
            destination.Z = there + (origin.Z - here);
        float speed = C.Call(GET_ENTITY_SPEED, mover).Float;
        C.Call(SET_ENTITY_COORDS_NO_OFFSET, mover, destination, false, false, false, -1f);
        if (mover != ped && speed > 1) C.Call(SET_VEHICLE_FORWARD_SPEED, vehicle, speed, false);
    }
}
