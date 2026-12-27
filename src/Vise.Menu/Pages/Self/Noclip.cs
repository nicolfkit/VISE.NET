using System.Numerics;
using Vise;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Pages.Self;

internal sealed partial class SelfArea
{
    private float _noclipSpeed = 35;
    private NativeHandle _noclipTarget, _noclipPed;
    private Vector3 _noclipPosition;
    private double _landGrace;
    private int _releaseTicks;

    private bool NoclipBusy => _motion.Noclip || _noclipTarget.IsValid || _releaseTicks > 0 || _landGrace > 0;

    private void SetNoclip(bool enabled, bool quiet = false)
    {
        bool stopped = enabled && _motion.Freecam;
        if (stopped) _motion.StopFreecam();
        _motion.Noclip = enabled;
        if (!enabled) StopNoclip();
        if (!quiet)
            _menu.Toast(!enabled ? "Noclip OFF" : stopped ? "Noclip ON (Freecam disabled)" : "Noclip ON (WASD / Space / Ctrl)");
    }

    // Puts the entity back on its feet near the ground and re-enables physics.
    private void ReleaseEntity(NativeHandle entity, NativeHandle ped)
    {
        if (!_menu.Exists(entity)) return;
        bool isPed = entity == ped;
        var position = Context.Coords(entity);
        var height = new NativeOut<float>();
        if (Entities.Finite(position) &&
            Context.Call(GET_GROUND_Z_AND_NORMAL, position + new Vector3(0, 0, 2.2f), height, new NativeOut<Vector3>()).Bool &&
            float.IsFinite(height.Value) && height.Value >= position.Z - .15f && height.Value <= position.Z + 1.95f)
            Context.Call(SET_ENTITY_COORDS_NO_OFFSET, entity,
                position with { Z = height.Value + (isPed ? 1.05f : 1.35f) }, false, false, false, 0f);
        Context.Call(SET_ENTITY_COLLISION, entity, true, true, false);
        Context.Call(FREEZE_ENTITY_POSITION, entity, false);
        Context.Call(SET_ENTITY_DYNAMIC, entity, true);
        if (isPed)
            Context.Call(SET_ENTITY_HAS_GRAVITY, entity, true);
        else
        {
            Context.Call(SET_VEHICLE_GRAVITY, entity, true);
            Context.Call(ACTIVATE_PHYSICS, entity);
        }
        Context.Call(SET_ENTITY_VELOCITY, entity, new Vector3(0, 0, -.05f));
    }

    private void StopNoclip()
    {
        if (!_noclipTarget.IsValid) return;
        ReleaseEntity(_noclipTarget, _noclipPed);
        // Game scripts can re-apply a lock on the same frame, so release again for a few ticks.
        _releaseTicks = 3;
        _landGrace = 4;
    }

    private void RestoreNoclip()
    {
        _motion.Noclip = false;
        StopNoclip();
        EndNoclip();
    }

    private void EndNoclip()
    {
        if (_menu.Exists(_noclipTarget) && !GodMode) Context.Call(SET_ENTITY_INVINCIBLE, _noclipTarget, false);
        if (_menu.Exists(_noclipPed) && !GodMode) Context.Call(SET_ENTITY_INVINCIBLE, _noclipPed, false);
        _noclipTarget = _noclipPed = default;
        _releaseTicks = 0;
        _landGrace = 0;
    }

    private void TickNoclip(NativeHandle ped, double seconds)
    {
        if (_motion.Noclip && ped.IsValid &&
            (Context.Call(IS_ENTITY_DEAD, ped).Bool || Context.Call(GET_ENTITY_HEALTH, ped).Int32 <= 0))
        {
            SetNoclip(false, quiet: true);
            _menu.Toast("Noclip disabled (player died)");
        }
        if (!_motion.Noclip)
        {
            if (!_noclipTarget.IsValid) return;
            if (_releaseTicks > 0 && _menu.Exists(_noclipTarget))
            {
                --_releaseTicks;
                Context.Call(SET_ENTITY_COLLISION, _noclipTarget, true, true, false);
                Context.Call(FREEZE_ENTITY_POSITION, _noclipTarget, false);
            }
            else _releaseTicks = 0;
            _landGrace -= seconds;
            if (_landGrace <= 0 && _releaseTicks == 0) EndNoclip();
            return;
        }
        if (!ped.IsValid || _menu.Waypoint.Active) return;

        var target = _menu.Entities.MoveTarget(ped);
        if (target != _noclipTarget)
        {
            if (_noclipTarget.IsValid)
            {
                ReleaseEntity(_noclipTarget, _noclipPed);
                EndNoclip();
            }
            if (!_menu.Entities.Position(target, out _noclipPosition)) return;
            _noclipTarget = target;
            _noclipPed = ped;
            Context.Call(SET_ENTITY_INVINCIBLE, target, true);
            Context.Call(SET_ENTITY_INVINCIBLE, ped, true);
            if (target != ped) Context.Call(FREEZE_ENTITY_POSITION, target, true);
            Context.Call(SET_ENTITY_COLLISION, target, false, false, false);
        }
        if (target == ped) Context.Call(SET_ENTITY_HAS_GRAVITY, target, false);
        else Context.Call(SET_VEHICLE_GRAVITY, target, false);
        Context.Call(SET_ENTITY_VELOCITY, target, Vector3.Zero);
        Batch3.DisableFlightControls(Context);

        // Something else moved the entity: fly on from there.
        if (_menu.Entities.Position(target, out var actual) && Vector3.Distance(actual, _noclipPosition) > 2.5f)
            _noclipPosition = actual;

        var rotation = Context.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector;
        if (!Entities.Finite(rotation)) return;
        var (sin, cos) = MathF.SinCos(rotation.Z);
        var forward = new Vector3(-sin * MathF.Cos(rotation.X), cos * MathF.Cos(rotation.X), MathF.Sin(rotation.X));
        var right = new Vector3(cos, sin, 0);
        var wish = Vector3.Zero;
        if (!_menu.Typing())
        {
            if (Context.IsKeyDown('W')) wish += forward;
            if (Context.IsKeyDown('S')) wish -= forward;
            if (Context.IsKeyDown('D')) wish += right;
            if (Context.IsKeyDown('A')) wish -= right;
            if (Context.IsKeyDown(32)) wish.Z += 1;
            if (Context.IsKeyDown(17)) wish.Z -= 1;
        }
        if (wish != Vector3.Zero)
        {
            float speed = _noclipSpeed * (Context.IsKeyDown(16) ? 2.5f : 1) * (Context.IsKeyDown(18) ? .35f : 1);
            _noclipPosition += wish * speed * (float)Math.Clamp(seconds, 0, .05);
            Context.Call(SET_ENTITY_HEADING, target, rotation.Z);
        }
        Context.Call(SET_ENTITY_COORDS_NO_OFFSET, target, _noclipPosition, false, false, false, 0f);
    }
}
