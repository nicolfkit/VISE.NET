using System.Numerics;
using Vise;
using static ViseMenu.Data.Natives;

namespace ViseMenu.Framework;

// F6 streams the destination over several ticks, including while the menu is closed.
internal sealed class Waypoint(Menu menu)
{
    internal bool Active => _target.IsValid;
    private string _label = "";
    private bool _ground;
    private (Vector3 Position, float Heading)? _before, _undo;
    private ViseContext Context => menu.Context;
    private NativeHandle _ped, _target;
    private Vector3 _point;
    private float _heading;
    private double _elapsed, _settle;
    private bool _scene, _ready, _moved;
    private int _samples;
    private readonly NativeOut<float> _height = new();
    private readonly NativeOut<Vector3> _normal = new();

    private Vector3 At(float z) => new(_point.X, _point.Y, z);

    private NativeHandle Target() => menu.Entities.MoveTarget(_ped);

    internal bool Undo() => _undo is { } previous &&
        Start(previous.Position, "previous location", false, previous.Heading);

    private void Focus(float z)
    {
        Context.Call(SET_FOCUS_POS_AND_VEL, At(z), Vector3.Zero);
        Context.Call(REQUEST_COLLISION_AT_COORD, At(z));
    }

    internal void FromMap()
    {
        if (Active) return;
        if (!Context.Call(IS_WAYPOINT_ACTIVE).Bool)
        {
            menu.Toast("No waypoint set on map");
            return;
        }
        var result = Context.Call(GET_WAYPOINT_COORDS);
        if (result.Count < 2)
        {
            menu.Toast("Waypoint coordinates unavailable");
            return;
        }
        Start(result.Vector, "waypoint");
    }

    internal bool Start(Vector3 destination, string label, bool ground = true, float? heading = null)
    {
        if (Active) return false;
        _ped = menu.Player();
        if (!_ped.IsValid || !menu.GameplayReady())
        {
            menu.Toast("Local player not ready");
            return false;
        }
        _label = label;
        _point = destination;
        _ground = ground;
        if (!Entities.Finite(destination) || destination.X is < -10156 or > 4712 ||
            destination.Y is < -8574 or > 10742 || heading.HasValue && !float.IsFinite(heading.Value))
        {
            menu.Toast("Destination unavailable");
            return false;
        }
        if (Context.Call(IS_LOAD_SCENE_ACTIVE) is not { Ok: true, Count: > 0, Bool: false })
        {
            menu.Toast("Another scene is loading");
            return false;
        }

        _target = Target();
        float current = menu.Entities.Heading(_target);
        _before = menu.Entities.Position(_target, out var from) ? (from, current) : null;
        _heading = heading ?? current;
        _elapsed = _settle = 0;
        _samples = 0;
        _moved = false;
        if (!Context.Call(FREEZE_ENTITY_POSITION, _target, true).Ok)
        {
            _target = default;
            menu.Toast("Teleport cancelled");
            return false;
        }
        float focus = ground ? 200 : destination.Z;
        Focus(focus);
        _scene = Context.Call(LOAD_SCENE_START_SPHERE, At(focus), 60f, 0).Bool;
        _ready = !_scene;
        menu.Toast($"Loading terrain for {label}...");
        return true;
    }

    internal void Tick(double dt)
    {
        if (!_target.IsValid)
            return;
        _elapsed += dt;
        if (!menu.GameplayReady() || menu.Player() != _ped || Target() != _target)
        {
            Finish("Teleport cancelled");
            return;
        }
        if (_moved)
        {
            if ((_settle += dt) >= .15)
                Finish($"Teleported to {_label}");
            return;
        }
        if (_elapsed >= 10)
        {
            Finish("Teleport cancelled: terrain unavailable");
            return;
        }

        Context.Call(REQUEST_COLLISION_AT_COORD, _ground ? At(1000) : _point);
        if (_ground) Context.Call(REQUEST_COLLISION_AT_COORD, At(25));
        _ready = _ready || _elapsed >= 2.5 || Context.Call(IS_LOAD_SCENE_LOADED).Bool;
        if (!_ready)
            return;
        if (_ground && (!Context.Call(GET_GROUND_Z_AND_NORMAL, At(1000), _height, _normal).Bool ||
            !float.IsFinite(_height.Value) || _height.Value < -150))
        {
            _samples = 0;
            if (_elapsed >= 1.2)
            {
                ReadOnlySpan<float> bands = [40, 8, 140];
                Focus(bands[(int)(_elapsed / 1.5) % bands.Length]);
            }
            return;
        }
        var land = _ground ? Landing(_height.Value) : _point;
        if (!Context.Call(HAS_COLLISION_LOADED_AT_POS, land).Bool)
        {
            _samples = 0;
            return;
        }
        if (++_samples < 3 || _elapsed < .2)
            return;
        if (!menu.Entities.Teleport(_target, land, _heading))
        {
            Finish("Teleport failed");
            return;
        }
        _undo = _before;
        _moved = true;
    }

    private Vector3 Landing(float ground)
    {
        float surface = ground < -.5f ? 0 : ground;
        ReadOnlySpan<float> probes = [ground + 3, Math.Max(ground, 0) + 40];
        foreach (float z in probes)
        {
            if (Context.Call(GET_WATER_HEIGHT_NO_WAVES, At(z), _height).Bool &&
                _height.Value is > -20 and < 300 && _height.Value > ground + .3f && _height.Value < ground + 80)
            {
                surface = _height.Value;
                break;
            }
        }
        return At(surface + (_target != _ped ? 1.2f : surface > ground ? .5f : .6f));
    }

    private void Finish(string message)
    {
        Stop();
        menu.Toast(message);
    }

    internal void Stop()
    {
        if (!_target.IsValid || !Context.CanInvokeNatives)
            return;
        if (_scene) Context.Call(LOAD_SCENE_STOP);
        Context.Call(CLEAR_FOCUS);
        if (menu.Exists(_target))
            Context.Call(FREEZE_ENTITY_POSITION, _target, false);
        _target = default;
    }
}
