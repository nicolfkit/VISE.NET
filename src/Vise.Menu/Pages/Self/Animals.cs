using System.Numerics;
using Vise;
using ViseMenu.Data;
using ViseMenu.Framework;
using static ViseMenu.Data.Natives;
using L = ViseMenu.Pages.Self.AnimalLogic;

namespace ViseMenu.Pages.Self;

internal sealed partial class SelfArea
{
    private bool _animals, _attackPulse, _taskHeld, _latched, _biteValid;
    private bool _animalSpace, _animalLand, _animalAttack;
    private NativeHandle _animalPed, _animalTarget;
    private ulong _animalModel;
    private L.Kind _animalKind;
    private L.Session _session = new();
    private Vector3 _biteFrom;
    private double _animalTime, _classifyAge;
    private string _hint = "";
    private Dictionary<ulong, string>? _pedNames;

    private bool AnimalsBusy => _animals || _latched || _taskHeld;

    private void RegisterAnimalRows(Page page)
    {
        page.Section("ANIMAL CONTROLS");
        page.Toggle("Animal Controls", "Bird flight, water handling, and attacks while you are an animal. Idle while human.",
            () => _animals, v => _animals = v);
        page.Action("Trigger Animal Attack", "Pounce or bite the nearest target. Also press R while Animal Controls is on.",
            () => _attackPulse = true, badge: "R");
    }

    private void Disarm(NativeHandle ped)
    {
        _attackPulse = false;
        if (!_latched && !_taskHeld) return;
        if (_taskHeld && _menu.Exists(ped)) Context.Call(CLEAR_PED_TASKS, ped, false, false);
        _taskHeld = _latched = _biteValid = false;
        _session = new();
        _animalTarget = default;
        _hint = "";
    }

    private void RestoreAnimals(NativeHandle ped)
    {
        _animals = false;
        Disarm(ped);
    }

    private void Classify(NativeHandle ped, ulong model)
    {
        _pedNames ??= Catalogs.PedCatalog.GroupBy(p => p.ModelHash64).ToDictionary(g => g.Key, g => g.First().Name);
        _animalKind = L.Classify(_pedNames.GetValueOrDefault(model, ""));
        _animalModel = model;
        _animalPed = ped;
        _session = new();
        _biteValid = false;
        _animalTarget = default;
    }

    private void TickAnimals(NativeHandle ped, double seconds)
    {
        _animalTime += seconds;
        if (!_animals || !ped.IsValid)
        {
            Disarm(ped);
            return;
        }
        // The model changer keeps the handle on some swaps, so look at the model again now and then.
        if (_animalPed != ped || (_classifyAge += seconds) >= 1)
        {
            _classifyAge = 0;
            var result = Context.Call(GET_ENTITY_MODEL, ped);
            if (_animalPed != ped || result.Low != _animalModel) Classify(ped, result.Low);
        }
        if (_animalKind.Species == L.Species.Human || _menu.Entities.Vehicle(ped).IsValid ||
            _motion.Noclip || _motion.Freecam)
        {
            Disarm(ped);
            return;
        }

        bool Down(int key) => !_menu.Open && Context.IsKeyDown(key);
        bool Flight(int key) => !_menu.Open && _menu.FlightDown(key);
        bool w = Flight('W'), a = Flight('A'), s = Flight('S'), d = Flight('D'), space = Down(32), ctrl = Down(17),
            land = Flight('X'), attack = Down('R');
        var sense = new L.Sense
        {
            Forward = (w ? 1 : 0) - (s ? 1 : 0),
            Yaw = (d ? 1 : 0) - (a ? 1 : 0),
            Pitch = (space ? 1 : 0) - (ctrl ? 1 : 0),
            Boost = Down(16),
            TakeoffEdge = space && !_animalSpace,
            LandEdge = land && !_animalLand,
            AttackEdge = attack && !_animalAttack || _attackPulse,
            DriftInput = w || a || s || d || space || attack || ctrl
        };
        (_animalSpace, _animalLand, _animalAttack, _attackPulse) = (space, land, attack, false);

        var position = Context.Coords(ped);
        sense.Origin = position;
        sense.Heading = _menu.Entities.Heading(ped);
        if (_animalKind.CanFly)
        {
            var camera = Context.Call(GET_GAMEPLAY_CAM_ROT, 2).Vector;
            sense.CamYaw = Batch3.Finite(camera.Z, sense.Heading);
            sense.CamPitch = Batch3.Finite(camera.X);
            var ground = new NativeOut<float>();
            if (Context.Call(GET_GROUND_Z_AND_NORMAL, position + new Vector3(0, 0, 2.2f), ground,
                    new NativeOut<Vector3>()).Bool && float.IsFinite(ground.Value))
            {
                sense.GroundKnown = true;
                sense.GroundZ = ground.Value;
            }
        }
        sense.InAir = Context.Call(IS_ENTITY_IN_AIR, ped).Bool;
        sense.InWater = Context.Call(IS_ENTITY_IN_WATER, ped).Bool;
        sense.Swimming = Context.Call(IS_PED_SWIMMING, ped).Bool;
        sense.Ragdoll = Context.Call(IS_PED_RAGDOLL, ped).Bool;
        sense.Jumping = Context.Call(IS_PED_JUMPING, ped).Bool;
        var velocity = Context.Call(GET_ENTITY_VELOCITY, ped, -1).Vector;
        if (Entities.Finite(velocity))
        {
            sense.VerticalSpeed = velocity.Z;
            sense.HorizontalSpeed = float.Hypot(velocity.X, velocity.Y);
        }
        sense.PlayerMoving = sense.DriftInput || sense.HorizontalSpeed > .35f;
        if (_session.Attack == L.AttackPhase.Bite && _biteValid)
            sense.MovedSinceBite = Vector3.Distance(position, _biteFrom);
        else
        {
            _biteFrom = position;
            _biteValid = _session.Attack == L.AttackPhase.Bite;
        }

        if (sense.AttackEdge || _session.Attack != L.AttackPhase.Idle)
        {
            var aimed = new NativeOut<NativeHandle>();
            if (Context.Call(GET_PLAYER_TARGET_ENTITY, Context.Call(PLAYER_ID).Int32, aimed).Bool)
                Aim(aimed.Value, ped, position, ref sense);
            var closest = new NativeOut<NativeHandle>();
            if (!sense.TargetValid && Context.Call(GET_CLOSEST_PED, position, 18f, true, true, closest,
                    false, false, -1, false).Bool)
                Aim(closest.Value, ped, position, ref sense);
        }
        else _animalTarget = default;

        var orders = L.Evaluate(_session, _animalKind, sense, _animalTime);
        _latched = true;
        if (_session.Attack == L.AttackPhase.Bite && !_biteValid)
        {
            _biteFrom = position;
            _biteValid = true;
        }
        // The public HUD only draws with the menu open or as a toast, so hints are toasts on change.
        if (_hint != orders.Hint) _menu.Toast(_hint = orders.Hint);
        Run(ped, orders, sense);
    }

    private void Aim(NativeHandle candidate, NativeHandle ped, Vector3 from, ref L.Sense sense)
    {
        if (candidate == ped || !_menu.Exists(candidate) || Context.Call(IS_ENTITY_DEAD, candidate).Bool ||
            Context.Call(IS_PED_A_PLAYER, candidate).Bool || !_menu.Entities.Position(candidate, out var at))
            return;
        _animalTarget = candidate;
        sense.TargetValid = true;
        sense.TargetPosition = at;
        sense.TargetDistance = Vector3.Distance(at, from);
    }

    private void Run(NativeHandle ped, in L.Orders orders, in L.Sense sense)
    {
        if (orders.Drift == L.DriftAction.ClearImmediate)
        {
            Context.Call(CLEAR_PED_TASKS_IMMEDIATELY, ped, false, false);
            _taskHeld = false;
        }
        else if (orders.Drift == L.DriftAction.ClearTasks || orders.AttackClear || orders.FlightClear)
        {
            Context.Call(CLEAR_PED_TASKS, ped, false, false);
            _taskHeld = false;
        }
        if (orders.Face && float.IsFinite(orders.Heading))
            Context.Call(SET_PED_DESIRED_HEADING, ped, orders.Heading);
        if (orders.Velocity)
        {
            Context.Call(SET_ENTITY_VELOCITY, ped, orders.Impulse);
            _taskHeld = true;
        }
        if (orders.Charge && _animalTarget.IsValid)
        {
            Context.Call(TASK_COMBAT_ANIMAL_CHARGE_PED, ped, _animalTarget);
            _taskHeld = true;
        }
        if (orders.Damaged && _animalTarget.IsValid)
            Context.Call(APPLY_DAMAGE_TO_PED, _animalTarget, orders.Damage, 0, ped, false, 0u);
        if (orders.Snap) Context.Call(SET_PED_DESIRED_HEADING, ped, sense.Heading + .6f);
        if (orders.FlightIssue && Entities.Finite(orders.Target))
        {
            Context.Call(TASK_FLY_TO_COORD, ped, orders.Speed, orders.Target, false, false);
            _taskHeld = true;
        }
        if (_session.Flight != L.FlightPhase.Grounded) Batch3.DisableFlightControls(Context);
    }
}
