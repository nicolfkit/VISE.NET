using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Weapon;

// Weapon shots launch vehicles. At most eight live shells; the oldest is deleted first.
internal sealed partial class WeaponArea
{
    private const int MaxShells = 8;
    private static readonly string[] CannonNames =
        ["Declasse Akane", "Bravado Banshee", "Progen Emerus", "Pfister Comet S2", "Coquette D10", "Truffade Thrax"];
    private static readonly ulong[] CannonModels =
    [
        0x81C17FD1616D25F4, 0x4892BE1F9E76DE37, 0x9132B1FA6B156C7C, 0xF061C09618DF81F2, 0x96F79E5E3405B7E9,
        0x98616824B640027A
    ];

    private readonly record struct Shot(ulong Model, Vector3 Position, Vector3 Direction, float Heading);

    private bool _cannon;
    private int _cannonModel;
    private float _cannonSpeed = 70, _cannonLift = 8;
    private double _cannonCooldown;
    private Shot _shot;
    private Shot? _queuedShot;
    private SpawnJob? _shellJob;
    private AssetLease? _cannonLease;
    private ulong _cannonLeased;
    private readonly List<NativeHandle> _shells = [];

    private void RegisterCannon(Page page)
    {
        if (!_menu.Calls.Available) return;
        page.Toggle("Vehicle Cannon", "Your weapon shots fire vehicles along your aim.", () => _cannon, v =>
        {
            _cannon = v;
            if (!v) _queuedShot = null;
            _menu.Toast(v ? "Vehicle Cannon ON" : "Vehicle Cannon OFF");
        });
        page.Choice("Vehicle Cannon Ammo", "Which vehicle the cannon fires.", CannonNames,
            () => _cannonModel, v => _cannonModel = v);
        page.Slider("Vehicle Cannon Speed", "Launch speed.", () => _cannonSpeed, v => _cannonSpeed = v,
            20, 160, 5, "0 m/s");
        page.Slider("Vehicle Cannon Pitch Lift", "Extra upward speed.", () => _cannonLift, v => _cannonLift = v,
            0, 40, 1, "0 m/s");
    }

    private bool CannonBusy => _cannon || _shellJob != null || _cannonLease != null;

    private void TickCannon(NativeHandle ped, double seconds)
    {
        _cannonCooldown = Math.Max(0, _cannonCooldown - seconds);
        Preload();
        AdvanceShell();
        if (!_cannon || _cannonCooldown > 0 || !Context.Call(IS_PED_SHOOTING, ped).Bool) return;
        if (!Aim(ped, out var shot)) return;
        _cannonCooldown = .35;
        if (_shellJob == null) Launch(shot);
        else _queuedShot = shot;
    }

    // Keeps the chosen model streamed while the cannon is on.
    private void Preload()
    {
        ulong wanted = _cannon ? CannonModels[_cannonModel] : 0;
        if (wanted == _cannonLeased) return;
        _cannonLease?.Dispose();
        _cannonLease = wanted != 0 ? _menu.Assets.Request(AssetKind.Model, wanted) : null;
        _cannonLeased = wanted;
    }

    private void Launch(Shot shot)
    {
        Context.Call(REQUEST_COLLISION_AT_COORD, shot.Position);
        var job = _menu.Tasks.Spawn(new(EntityKind.Vehicle, shot.Model, shot.Position, shot.Heading));
        if (!job.Pending) return;
        (_shellJob, _shot) = (job, shot);
    }

    private void AdvanceShell()
    {
        if (_shellJob is not { Pending: false } job) return;
        // The wake waits for the tick after creation: velocity set in the same tick is lost.
        _shellJob = null;
        if (job.State == SpawnState.Complete && _menu.Exists(job.Entity)) Wake(job.Entity);
        if (_queuedShot is { } next && _cannon)
        {
            _queuedShot = null;
            Launch(next);
        }
    }

    private void DeleteShell(NativeHandle shell)
    {
        if (!_menu.Exists(shell)) return;
        Context.Call(SET_ENTITY_AS_MISSION_ENTITY, shell, true, true);
        Context.Call(DELETE_ENTITY_DEFERRED, shell);
    }

    private void Wake(NativeHandle shell)
    {
        _shells.RemoveAll(v => !_menu.Exists(v));
        while (_shells.Count >= MaxShells)
        {
            DeleteShell(_shells[0]);
            _shells.RemoveAt(0);
        }
        _shells.Add(shell);

        var direction = _shot.Direction with { Z = Math.Max(0, _shot.Direction.Z) };
        direction = direction.Length() > 1e-4f ? Vector3.Normalize(direction) : Vector3.UnitY;
        var velocity = direction * _cannonSpeed + new Vector3(0, 0, _cannonLift);
        Context.Call(SET_ENTITY_AS_MISSION_ENTITY, shell, true, true);
        Context.Call(SET_ENTITY_LOAD_COLLISION_FLAG, shell, true);
        Context.Call(SET_ENTITY_SHOULD_FREEZE_WAITING_ON_COLLISION, shell, false);
        Context.Call(SET_ENTITY_COLLISION, shell, true, true, false);
        Context.Call(FREEZE_ENTITY_POSITION, shell, false);
        Context.Call(SET_ENTITY_DYNAMIC, shell, true);
        Context.Call(SET_ENTITY_HAS_GRAVITY, shell, true);
        Context.Call(SET_VEHICLE_GRAVITY, shell, true);
        Context.Call(ACTIVATE_PHYSICS, shell);
        Context.Call(SET_VEHICLE_ENGINE_ON, shell, true, true, false);
        Context.Call(SET_VEHICLE_FORWARD_SPEED, shell, velocity.Length(), false);
        Context.Call(SET_ENTITY_VELOCITY, shell, velocity);
        Context.Call(APPLY_FORCE_TO_ENTITY, shell, 1, velocity, Vector3.Zero, 0, false, true, true, false, true);
    }

    // Spawn point along the aim, above the ground and short of anything in the way.
    private bool Aim(NativeHandle ped, out Shot shot)
    {
        const float Ahead = 10, Lift = 1, Hull = 4.5f, MinAhead = 6, Clearance = 3.5f;
        shot = default;
        var camera = Context.Call(GET_GAMEPLAY_CAM_COORD);
        var rotation = Context.Call(GET_GAMEPLAY_CAM_ROT, 2);
        if (!_menu.Entities.Position(ped, out var self) || !camera.Ok || !rotation.Ok ||
            !Entities.Finite(camera.Vector) || !Entities.Finite(rotation.Vector)) return false;
        var eye = camera.Vector;
        float yaw = rotation.Vector.Z, pitch = Math.Clamp(rotation.Vector.X, 0, 1.22f);
        var flat = new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0);
        var aim = Vector3.Normalize(flat * MathF.Cos(pitch) + new Vector3(0, 0, MathF.Sin(pitch)));
        float floor = self.Z + Lift;

        float travel = Math.Max(0, Vector3.Dot(self - eye, flat)) + Ahead;
        var point = eye + aim * travel;
        point.Z = Math.Max(point.Z, floor);
        if (Vector3.Dot(point - self, flat) < MinAhead && point.Z - self.Z < Clearance)
            point = (self + flat * Ahead) with { Z = Math.Max(floor, eye.Z + aim.Z * Ahead) };

        var vehicle = _menu.Entities.Vehicle(ped);
        if (Raycast(vehicle.IsValid ? vehicle : ped, out var impact, out _, out _))
        {
            float distance = Vector3.Distance(impact, eye), safe = Math.Max(.75f, distance - Hull);
            if (distance > 1 && Vector3.Dot(point - eye, aim) > safe)
            {
                var pulled = eye + aim * safe;
                pulled.Z = Math.Max(pulled.Z, floor);
                if (Vector3.Dot(pulled - self, flat) >= MinAhead || pulled.Z - self.Z >= Clearance) point = pulled;
                else
                {
                    var high = (self + flat * MinAhead) with
                    {
                        Z = Math.Max(self.Z + Clearance, eye.Z + aim.Z * MinAhead)
                    };
                    point = Vector3.Dot(high - eye, aim) > safe ? (eye + aim * safe) with { Z = high.Z } : high;
                }
            }
        }
        shot = new(CannonModels[_cannonModel], point, aim, MathF.Atan2(-flat.X, flat.Y));
        return true;
    }

    private void RestoreCannon()
    {
        _cannon = false;
        _queuedShot = null;
        _shellJob?.Dispose();
        _shellJob = null;
        _cannonLease?.Dispose();
        _cannonLease = null;
        _cannonLeased = 0;
        if (Context.CanInvokeNatives)
            foreach (var shell in _shells) DeleteShell(shell);
        _shells.Clear();
    }
}
