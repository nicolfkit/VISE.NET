// VISE 2b9fe256 trainer.cpp carry (letilav0, MIT).
using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Objects;

internal sealed class Carry : IMenuArea
{
    private Menu _menu = null!;
    private ViseContext C => _menu.Context;
    private NativeHandle _entity;
    private bool _vehicle, _hasPosition;
    private Vector3 _position;
    private float _throwSpeed = 35, _distance = 6;

    public void Register(Menu menu)
    {
        _menu = menu;
        var page = menu.Add("world_carry", "CARRY / TELEKINESIS");
        page.Section("TELEKINESIS / GRAVITY HOLD");
        page.Toggle("Carry / Gravity Hold",
            "Toggle OFF to release any held entity cleanly; toggle ON to grab the nearest NPC or vehicle.",
            () => _entity.IsValid, on =>
            {
                if (!on) DropGently();
                else if (_entity.IsValid) return;
                else if (PickUp(false)) menu.Toast("Carry Hold ON (NPC)");
                else if (PickUp(true)) menu.Toast("Carry Hold ON (Vehicle)");
                else menu.Toast("No nearby NPC or vehicle to carry");
            });
        page.Action("Pick Up Nearest NPC",
            "Grabs the closest non-protected NPC within 35m and floats them smoothly in front of your camera.",
            () => menu.Toast(PickUp(false) ? "Picked up nearest NPC" : "No valid NPC nearby to pick up"));
        page.Action("Pick Up Nearest Vehicle",
            "Grabs the closest non-protected vehicle within 45m and floats it smoothly in front of your camera (spares current player vehicle).",
            () => menu.Toast(PickUp(true) ? "Picked up nearest vehicle" : "No valid vehicle nearby to pick up"));
        page.Action("Drop Gently",
            "Safely lifts above ground geometry, restores collision & gravity, and sets down the carried entity gently.",
            DropGently);
        page.Action("Throw Forward!",
            "Restores collision & gravity cleanly and launches the carried entity along your camera forward vector.", () =>
            {
                if (!_entity.IsValid)
                {
                    menu.Toast("Not carrying any entity");
                    return;
                }
                Release(true);
                menu.Toast(FormattableString.Invariant($"Threw entity forward ({_throwSpeed:0} m/s)!"));
            });
        page.Section("TUNING");
        page.Slider("Throw Strength", "Forward launch speed applied by Throw Forward! (15 to 80 m/s).",
            () => _throwSpeed, v => _throwSpeed = v, 15, 80, 5, "0 m/s");
        page.Slider("Hold Distance",
            "Floating hold distance in front of the gameplay camera (3 to 15m; vehicles keep >= 7.5m clearance).",
            () => _distance, v => _distance = v, 3, 15, 1, "0 m");
    }

    private void DropGently()
    {
        if (!_entity.IsValid)
        {
            _menu.Toast("Not carrying any entity");
            return;
        }
        Release(false);
        _menu.Toast("Dropped entity gently");
    }

    private bool IsPlayer(NativeHandle entity) => C.Call(IS_PED_A_PLAYER, entity).Bool;

    private bool Protected(NativeHandle entity, NativeHandle ped, NativeHandle own)
    {
        if (!_menu.Exists(entity) || entity == ped || entity == own || IsPlayer(entity)) return true;
        if (!C.Call(IS_ENTITY_A_VEHICLE, entity).Bool) return false;
        for (int seat = -1; seat <= 2; seat++)
        {
            var occupant = C.Call(GET_PED_IN_VEHICLE_SEAT, entity, seat).Handle;
            if (_menu.Exists(occupant) && (occupant == ped || IsPlayer(occupant))) return true;
        }
        return false;
    }

    private bool PickUp(bool vehicle)
    {
        var ped = _menu.Player();
        if (!ped.IsValid || C.Call(IS_ENTITY_DEAD, ped).Bool || !_menu.Entities.Position(ped, out var center))
            return false;
        var own = _menu.Entities.Vehicle(ped);
        var found = vehicle ? _menu.Nearby.Vehicles(ped, center, 45, 64) : _menu.Nearby.Peds(ped, center, 35, 64);
        foreach (var candidate in found)
        {
            if (Protected(candidate.Handle, ped, own) || C.Call(IS_ENTITY_DEAD, candidate.Handle).Bool) continue;
            if (_entity.IsValid && _entity != candidate.Handle) Release(false);
            (_entity, _vehicle, _position, _hasPosition) = (candidate.Handle, vehicle, candidate.Position, true);
            C.Call(FREEZE_ENTITY_POSITION, _entity, true);
            C.Call(SET_ENTITY_COLLISION, _entity, false, false, false);
            C.Call(SET_ENTITY_VELOCITY, _entity, Vector3.Zero);
            return true;
        }
        return false;
    }

    private Vector3 CameraForward(NativeHandle ped)
    {
        var rotation = C.Call(GET_GAMEPLAY_CAM_ROT, 2);
        if (rotation.Count >= 3 && Entities.Finite(rotation.Vector))
        {
            float pitch = rotation.Vector.X, yaw = rotation.Vector.Z;
            return new(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch));
        }
        var forward = C.Call(GET_ENTITY_FORWARD_VECTOR, ped).Vector;
        return Entities.Finite(forward) && forward.Length() > .001f ? Vector3.Normalize(forward) : Vector3.UnitY;
    }

    private void Release(bool launch)
    {
        var entity = _entity;
        bool vehicle = _vehicle;
        _entity = default;
        if (!_menu.Exists(entity)) return;
        if (_menu.Entities.Position(entity, out var position))
        {
            var ground = new NativeOut<float>();
            var normal = new NativeOut<Vector4>();
            float z = C.Call(GET_GROUND_Z_AND_NORMAL, position + new Vector3(0, 0, 2.2f), ground, normal).Bool
                ? ground.Value : float.NaN;
            if (float.IsFinite(z) && z > -150 && z >= position.Z - .15f && z <= position.Z + 1.95f)
                C.Call(SET_ENTITY_COORDS_NO_OFFSET, entity, position with { Z = z + (vehicle ? 1.35f : 1.05f) },
                    false, false, false, 0f);
        }
        C.Call(SET_ENTITY_COLLISION, entity, true, true, false);
        C.Call(FREEZE_ENTITY_POSITION, entity, false);
        C.Call(vehicle ? SET_VEHICLE_GRAVITY : SET_ENTITY_HAS_GRAVITY, entity, true);
        C.Call(SET_ENTITY_VELOCITY, entity,
            launch ? CameraForward(_menu.Player()) * _throwSpeed : new Vector3(0, 0, -.05f));
    }

    public void Tick(double seconds)
    {
        if (!_entity.IsValid) return;
        var ped = _menu.Player();
        if (!ped.IsValid) return;
        string? lost = C.Call(IS_ENTITY_DEAD, ped).Bool ? "Carry released (player died)"
            : !_menu.Exists(_entity) ? "Carry released (target gone)"
            : Protected(_entity, ped, _menu.Entities.Vehicle(ped)) ? "Carry released (protected entity)" : null;
        if (lost != null)
        {
            Release(false);
            _menu.Toast(lost);
            return;
        }
        var camera = C.Call(GET_GAMEPLAY_CAM_COORD);
        var origin = camera.Vector;
        if (camera.Count < 3 || !Entities.Finite(origin))
        {
            if (!_menu.Entities.Position(ped, out origin)) return;
            origin.Z += .7f;
        }
        var target = origin + CameraForward(ped) * (_vehicle ? Math.Max(_distance, 7.5f) : _distance);
        if (!Entities.Finite(target)) return;
        float step = (float)Math.Clamp(seconds, 0, .1);
        _position = !_hasPosition || step <= 0 ? target : Vector3.Lerp(_position, target, 1 - MathF.Exp(-18 * step));
        _hasPosition = true;
        C.Call(FREEZE_ENTITY_POSITION, _entity, true);
        C.Call(SET_ENTITY_COLLISION, _entity, false, false, false);
        C.Call(SET_ENTITY_COORDS_NO_OFFSET, _entity, _position, false, false, false, 0f);
        C.Call(SET_ENTITY_VELOCITY, _entity, Vector3.Zero);
    }

    public void Restore()
    {
        if (C.CanInvokeNatives && _entity.IsValid) Release(false);
        _entity = default;
    }
}
